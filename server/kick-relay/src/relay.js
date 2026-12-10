// Channel registry: which games are listening to which Kick channel, and the
// Kick chat subscription that feeds each channel.
import { toGameMessage } from './kick.js';

const SLUG = /^[a-zA-Z0-9_-]{1,25}$/;

export class Relay {
  /**
   * @param {import('./kick.js').KickApi} kick
   * @param {object} [opts]
   */
  constructor(kick, {
    bot = null,                     // optional Bot, for streamers who connected the chat bot
    releaseAfterMs = 10 * 60_000,   // keep a subscription this long after the last game disconnects
    maxChannels = 900,              // Kick allows 1,000 chat subscriptions for unverified apps
    maxSocketsPerChannel = 5,
    maxSocketsPerIp = 10,
    verifyEveryMs = 60_000,         // re-check with Kick that a reused subscription still exists
    log = console.log,
  } = {}) {
    this.kick = kick;
    this.bot = bot;
    if (bot) bot.onLinkChanged = (id) => this.sendBotStatus(id);
    this.opts = { releaseAfterMs, maxChannels, maxSocketsPerChannel, maxSocketsPerIp, verifyEveryMs };
    this.log = log;
    /** @type {Map<number, {slug:string, sockets:Set<any>, subscriptionId:string|null, releaseTimer:any, pending:Promise<void>|null}>} */
    this.channels = new Map();
    this.socketsPerIp = new Map();
    this.seenMessages = new Map(); // message id -> time, to drop Kick's retries
  }

  stats() {
    let sockets = 0;
    for (const c of this.channels.values()) sockets += c.sockets.size;
    return { channels: this.channels.size, sockets };
  }

  /** Adopts chat subscriptions left over from a previous run, releasing them unless a game reconnects. */
  async adoptExistingSubscriptions() {
    const subs = await this.kick.listChatSubscriptions();
    for (const sub of subs) {
      if (this.channels.has(sub.broadcaster_user_id)) {
        await this.kick.unsubscribe(sub.id).catch(() => {}); // duplicate
        continue;
      }
      const entry = this.entry(sub.broadcaster_user_id, '');
      entry.subscriptionId = sub.id;
      this.scheduleRelease(sub.broadcaster_user_id);
    }
    if (subs.length) this.log(`Adopted ${subs.length} existing chat subscription(s)`);
  }

  entry(broadcasterUserId, slug) {
    let entry = this.channels.get(broadcasterUserId);
    if (!entry) {
      entry = { slug, sockets: new Set(), subscriptionId: null, releaseTimer: null, pending: null };
      this.channels.set(broadcasterUserId, entry);
    }
    if (slug) entry.slug = slug;
    return entry;
  }

  /** Called when a game connects. Throws a user-facing Error if it can't be served. */
  async addSocket(socket, rawSlug, ip) {
    const slug = String(rawSlug ?? '').trim().toLowerCase();
    if (!SLUG.test(slug)) throw new Error('Invalid Kick channel name.');

    const perIp = this.socketsPerIp.get(ip) ?? 0;
    if (perIp >= this.opts.maxSocketsPerIp) throw new Error('Too many connections from this address.');

    const channel = await this.kick.getChannelBySlug(slug);
    if (!channel) throw new Error(`Kick channel '${slug}' was not found.`);
    const id = channel.broadcaster_user_id;

    const existing = this.channels.get(id);
    if (!existing && this.channels.size >= this.opts.maxChannels) {
      throw new Error('The relay is at its channel limit right now. Try again later.');
    }
    if (existing && existing.sockets.size >= this.opts.maxSocketsPerChannel) {
      throw new Error('Too many games are already connected to this channel.');
    }

    const entry = this.entry(id, channel.slug);
    clearTimeout(entry.releaseTimer);
    entry.releaseTimer = null;
    await this.ensureSubscribed(id, entry);

    entry.sockets.add(socket);
    socket.broadcasterId = id;
    this.socketsPerIp.set(ip, perIp + 1);
    socket.on('close', () => this.removeSocket(socket, id, ip));
    this.log(`+ ${entry.slug} (${id}): ${entry.sockets.size} game(s)`);
    return { broadcaster_user_id: id, slug: entry.slug };
  }

  async ensureSubscribed(id, entry) {
    // Kick drops subscriptions on its own (webhooks switched off in the app, or a webhook failing
    // for a day), so when a game connects, check that a subscription we made earlier still exists.
    if (entry.subscriptionId && Date.now() - (entry.verifiedAt ?? 0) > this.opts.verifyEveryMs) {
      try {
        const subs = await this.kick.listChatSubscriptions(id);
        if (!subs.some((sub) => sub.id === entry.subscriptionId)) {
          this.log(`Kick no longer has the chat subscription for ${entry.slug} (${id}); subscribing again`);
          entry.subscriptionId = null;
        } else {
          entry.verifiedAt = Date.now();
        }
      } catch (e) {
        this.log(`Could not check the chat subscription for ${entry.slug}: ${e.message}`);
      }
    }
    if (entry.subscriptionId) return;
    if (!entry.pending) {
      entry.pending = this.kick.subscribeChat(id)
        .then((subId) => { entry.subscriptionId = subId; entry.verifiedAt = Date.now(); this.log(`Subscribed to chat of ${entry.slug} (${id})`); })
        .finally(() => { entry.pending = null; });
    }
    try {
      await entry.pending;
    } catch (e) {
      if (entry.sockets.size === 0) this.channels.delete(id);
      throw e;
    }
  }

  removeSocket(socket, id, ip) {
    const n = (this.socketsPerIp.get(ip) ?? 1) - 1;
    if (n <= 0) this.socketsPerIp.delete(ip); else this.socketsPerIp.set(ip, n);
    const entry = this.channels.get(id);
    if (!entry) return;
    entry.sockets.delete(socket);
    this.log(`- ${entry.slug} (${id}): ${entry.sockets.size} game(s)`);
    if (entry.sockets.size === 0) this.scheduleRelease(id);
  }

  scheduleRelease(id) {
    const entry = this.channels.get(id);
    if (!entry) return;
    clearTimeout(entry.releaseTimer);
    entry.releaseTimer = setTimeout(async () => {
      if (entry.sockets.size > 0) return;
      this.channels.delete(id);
      if (entry.subscriptionId) {
        await this.kick.unsubscribe(entry.subscriptionId).catch((e) => this.log(`Unsubscribe failed: ${e.message}`));
        this.log(`Released chat subscription of ${entry.slug || id}`);
      }
    }, this.opts.releaseAfterMs);
    entry.releaseTimer.unref?.();
  }

  /** Handles a verified webhook. Returns how many games it was sent to. */
  handleEvent(eventType, messageId, payload) {
    if (eventType !== 'chat.message.sent') return 0;
    if (messageId) {
      if (this.seenMessages.has(messageId)) return 0;
      this.seenMessages.set(messageId, Date.now());
      if (this.seenMessages.size > 5000) {
        // Map keeps insertion order: drop the oldest half.
        let drop = this.seenMessages.size / 2;
        for (const key of this.seenMessages.keys()) { if (drop-- <= 0) break; this.seenMessages.delete(key); }
      }
    }
    if (this.bot?.isOwnMessage(payload?.message_id)) return 0; // the game's own announcement
    const entry = this.channels.get(payload?.broadcaster?.user_id);
    if (!entry) return 0;
    const text = JSON.stringify(toGameMessage(payload));
    for (const socket of entry.sockets) {
      if (socket.readyState === 1) socket.send(text);
    }
    return entry.sockets.size;
  }

  // ---- messages from games ----

  /**
   * {"type":"auth","key":"..."}  proves this game owns the channel's bot link (if any)
   * {"type":"say","text":"..."}  posts an announcement as the bot (needs auth)
   * {"type":"unlink"}            disconnects the bot from the channel (needs auth)
   */
  async handleGameMessage(socket, raw) {
    let msg;
    try { msg = JSON.parse(String(raw)); } catch { return; }
    const id = socket.broadcasterId;
    if (!this.bot || !id || typeof msg?.type !== 'string') return;
    switch (msg.type) {
      case 'auth':
        socket.botKey = typeof msg.key === 'string' ? msg.key : '';
        this.sendBotStatusTo(socket);
        break;
      case 'say':
        if (this.bot.linkFor(id, socket.botKey) && !this.bot.say(id, msg.text)) {
          send(socket, { type: 'notice', message: 'Bot message dropped (too many at once).' });
        }
        break;
      case 'unlink':
        if (this.bot.linkFor(id, socket.botKey)) await this.bot.unlink(id);
        break;
    }
  }

  sendBotStatusTo(socket) {
    if (!this.bot || socket.botKey === undefined) return;
    const link = this.bot.linkFor(socket.broadcasterId, socket.botKey);
    send(socket, link ? { type: 'bot', linked: true, name: link.name } : { type: 'bot', linked: false });
  }

  sendBotStatus(broadcasterId) {
    const entry = this.channels.get(broadcasterId);
    if (entry) for (const socket of entry.sockets) this.sendBotStatusTo(socket);
  }
}

function send(socket, obj) {
  if (socket.readyState === 1) socket.send(JSON.stringify(obj));
}
