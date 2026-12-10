// YouTube live chat for every streamer, read with ONE server-side API key.
//
// Quota is the limit: a Google project gets 10,000 units a day by default and streamList costs
// 5 units per connection (YouTube closes each after ~10 s), so ~1,800 units per hour of chat.
// To make that go as far as possible: one stream per live chat however many games read it,
// nothing runs while no game is connected, finding a channel's live video uses the cheap
// uploads-playlist route (3 units, not search.list), and a daily budget stops us before Google does.

export class QuotaError extends Error {}
export class ChatEndedError extends Error {}

/** Midnight Pacific is when YouTube quotas reset. */
const quotaDay = (now = new Date()) => now.toLocaleDateString('en-CA', { timeZone: 'America/Los_Angeles' });

export class YouTubeApi {
  constructor({ apiKey, dailyBudget = 9500, base = 'https://www.googleapis.com/youtube/v3', streamBase = 'https://youtube.googleapis.com/youtube/v3', fetch: f = fetch }) {
    this.apiKey = apiKey;
    this.dailyBudget = dailyBudget;
    this.base = base.replace(/\/$/, '');
    this.streamBase = streamBase.replace(/\/$/, '');
    this.fetch = f;
    this.usage = { day: quotaDay(), units: 0 };
  }

  spend(units) {
    const day = quotaDay();
    if (this.usage.day !== day) this.usage = { day, units: 0 };
    if (this.usage.units + units > this.dailyBudget) {
      throw new QuotaError("The game's shared YouTube quota for today is used up (it resets at midnight Pacific).");
    }
    this.usage.units += units;
  }

  url(base, path, params) {
    const q = new URLSearchParams();
    for (const [k, v] of Object.entries(params)) {
      if (Array.isArray(v)) v.forEach((x) => q.append(k, x)); else if (v != null && v !== '') q.append(k, v);
    }
    q.append('key', this.apiKey);
    return `${base}/${path}?${q}`;
  }

  async get(path, params, cost) {
    this.spend(cost);
    const res = await this.fetch(this.url(this.base, path, params), { headers: { Accept: 'application/json' } });
    const json = await res.json().catch(() => null);
    if (!res.ok) throw apiError(res.status, json);
    return json;
  }

  /** @handle or UC… id -> channel id (1 unit for a handle). */
  async resolveChannelId(target) {
    if (target.kind === 'channel') return target.id;
    const json = await this.get('channels', { part: 'id', forHandle: target.handle }, 1);
    return json?.items?.[0]?.id ?? null;
  }

  /**
   * The channel's current live video, from its uploads playlist (live streams appear there once
   * they start). 2 units, instead of 100 for search.list.
   */
  async findLiveVideo(channelId) {
    const uploads = 'UU' + channelId.slice(2);
    const list = await this.get('playlistItems', { part: 'contentDetails', playlistId: uploads, maxResults: 10 }, 1);
    const ids = (list?.items ?? []).map((i) => i.contentDetails?.videoId).filter(Boolean);
    if (ids.length === 0) return null;
    const videos = await this.get('videos', { part: 'liveStreamingDetails', id: ids.join(',') }, 1);
    const live = (videos?.items ?? []).find((v) => v.liveStreamingDetails?.activeLiveChatId && !v.liveStreamingDetails.actualEndTime);
    return live ? { videoId: live.id, liveChatId: live.liveStreamingDetails.activeLiveChatId } : null;
  }

  async liveChatForVideo(videoId) {
    const json = await this.get('videos', { part: 'liveStreamingDetails', id: videoId }, 1);
    const id = json?.items?.[0]?.liveStreamingDetails?.activeLiveChatId;
    return id ? { videoId, liveChatId: id } : null;
  }

  /**
   * One liveChatMessages.streamList connection (5 units). Calls onResponse for each streamed
   * response; returns the last nextPageToken. YouTube closes the stream after ~10 s.
   */
  async streamOnce(liveChatId, pageToken, onResponse, signal) {
    this.spend(5);
    const url = this.url(this.streamBase, 'liveChat/messages/stream', { liveChatId, part: ['id', 'snippet', 'authorDetails'], pageToken });
    const res = await this.fetch(url, { headers: { Accept: 'application/json' }, signal });
    if (!res.ok) throw apiError(res.status, await res.json().catch(() => null));
    let next = pageToken;
    const scanner = new JsonObjectScanner();
    const decoder = new TextDecoder();
    for await (const chunk of res.body) {
      for (const obj of scanner.push(decoder.decode(chunk, { stream: true }))) {
        if (obj.error) throw apiError(obj.error.code ?? 500, obj);
        if (obj.nextPageToken) next = obj.nextPageToken;
        onResponse(obj);
      }
    }
    return next;
  }
}

function apiError(status, json) {
  const reason = json?.error?.errors?.[0]?.reason ?? json?.error?.status ?? '';
  const message = json?.error?.message ?? `HTTP ${status}`;
  if (/quota|rateLimit/i.test(reason)) return new QuotaError("The game's shared YouTube quota is used up for now.");
  if (/liveChatEnded|liveChatNotFound|liveChatDisabled/i.test(reason)) return new ChatEndedError('The YouTube live chat has ended.');
  const err = new Error(`YouTube API error: ${message}${reason ? ` (${reason})` : ''}`);
  err.status = status;
  return err;
}

/**
 * Pulls complete top-level JSON objects out of a text stream, whatever the framing
 * (a streamed JSON array "[{..},{..}]", newline-delimited objects, or a single object).
 */
export class JsonObjectScanner {
  constructor() { this.buf = ''; this.depth = 0; this.inString = false; this.escape = false; this.start = -1; this.pos = 0; }

  push(text) {
    this.buf += text;
    const out = [];
    for (; this.pos < this.buf.length; this.pos++) {
      const c = this.buf[this.pos];
      if (this.inString) {
        if (this.escape) this.escape = false;
        else if (c === '\\') this.escape = true;
        else if (c === '"') this.inString = false;
        continue;
      }
      if (c === '"') { if (this.depth > 0) this.inString = true; continue; }
      if (c === '{') { if (this.depth++ === 0) this.start = this.pos; continue; }
      if (c === '}' && this.depth > 0 && --this.depth === 0) {
        try { out.push(JSON.parse(this.buf.slice(this.start, this.pos + 1))); } catch { /* skip a malformed object */ }
        this.buf = this.buf.slice(this.pos + 1);
        this.pos = -1;
        this.start = -1;
      }
    }
    if (this.depth === 0) { this.buf = ''; this.pos = 0; }
    return out;
  }
}

/**
 * What the streamer typed -> what to look up.
 * Video: a youtube.com/watch?v=, youtu.be/, /live/ link or an 11-character id.
 * Channel: @handle, a youtube.com/@handle or /channel/UC… link, or a UC… id.
 */
export function parseTarget(input) {
  let s = String(input ?? '').trim();
  if (!s || s.length > 200) return null;
  if (/^[\w-]{11}$/.test(s) && !s.startsWith('@')) return { kind: 'video', id: s };
  if (/^UC[\w-]{22}$/.test(s)) return { kind: 'channel', id: s };
  if (/^@?[\w.-]{3,30}$/.test(s)) return { kind: 'handle', handle: s.startsWith('@') ? s : '@' + s };
  if (!/^https?:\/\//i.test(s)) s = 'https://' + s;
  let url;
  try { url = new URL(s); } catch { return null; }
  const host = url.hostname.replace(/^(www|m)\./, '');
  const parts = url.pathname.split('/').filter(Boolean);
  if (host === 'youtu.be' && /^[\w-]{11}$/.test(parts[0] ?? '')) return { kind: 'video', id: parts[0] };
  if (host !== 'youtube.com' && host !== 'studio.youtube.com') return null;
  const v = url.searchParams.get('v');
  if (v && /^[\w-]{11}$/.test(v)) return { kind: 'video', id: v };
  if (['live', 'shorts', 'embed', 'video'].includes(parts[0]) && /^[\w-]{11}$/.test(parts[1] ?? '')) return { kind: 'video', id: parts[1] };
  if (parts[0] === 'channel' && /^UC[\w-]{22}$/.test(parts[1] ?? '')) return { kind: 'channel', id: parts[1] };
  if (parts[0]?.startsWith('@') && /^@[\w.-]{3,30}$/.test(parts[0])) return { kind: 'handle', handle: parts[0] };
  return null;
}

/** liveChatMessage -> the game's chat message, or null for events that aren't chat. */
export function toGameMessage(item) {
  const sn = item?.snippet ?? {};
  const author = item?.authorDetails ?? {};
  let text = '';
  if (sn.type === 'textMessageEvent') text = sn.textMessageDetails?.messageText ?? sn.displayMessage ?? '';
  else if (sn.type === 'superChatEvent') text = sn.superChatDetails?.userComment ?? '';
  else if (sn.type === 'superStickerEvent' || sn.type === 'memberMilestoneChatEvent') text = sn.memberMilestoneChatDetails?.userComment ?? '';
  if (!text) return null;
  const badges = [];
  if (author.isChatOwner) badges.push('broadcaster');
  if (author.isChatModerator) badges.push('moderator');
  if (author.isChatSponsor) badges.push('subscriber');
  return {
    type: 'chat',
    message_id: item.id ?? '',
    user_id: author.channelId ?? sn.authorChannelId ?? '',
    username: author.displayName ?? '',
    color: '',
    badges,
    content: text,
  };
}

const send = (socket, obj) => { if (socket.readyState === 1) socket.send(JSON.stringify(obj)); };

export class YouTubeHub {
  constructor(api, { maxChats = 50, maxSocketsPerChat = 5, maxSocketsPerIp = 10, idleStopMs = 20_000, minStreamGapMs = 2000, log = console.log } = {}) {
    this.api = api;
    this.opts = { maxChats, maxSocketsPerChat, maxSocketsPerIp, idleStopMs, minStreamGapMs };
    this.log = log;
    this.chats = new Map();     // liveChatId -> entry
    this.targets = new Map();   // normalized target -> {result, until}
    this.socketsPerIp = new Map();
  }

  stats() {
    let sockets = 0;
    for (const c of this.chats.values()) sockets += c.sockets.size;
    return { chats: this.chats.size, sockets, quota_day: this.api.usage.day, units_used: this.api.usage.units, daily_budget: this.api.dailyBudget };
  }

  /** Resolves what the streamer typed to a live chat, caching so reconnects cost nothing. */
  async resolve(input) {
    const target = parseTarget(input);
    if (!target) throw new Error('Enter your YouTube channel (@handle) or your live stream link.');
    const key = JSON.stringify(target).toLowerCase();
    const cached = this.targets.get(key);
    if (cached && cached.until > Date.now()) {
      if (!cached.result) throw new Error(cached.message);
      return cached.result;
    }
    let result = null, message = '';
    if (target.kind === 'video') {
      result = await this.api.liveChatForVideo(target.id);
      message = "That video isn't live, or its chat is off.";
    } else {
      const channelId = await this.api.resolveChannelId(target);
      if (!channelId) message = `YouTube channel ${target.handle ?? target.id} was not found.`;
      else {
        result = await this.api.findLiveVideo(channelId);
        message = `${target.handle ?? 'That channel'} isn't live right now (or the stream is unlisted: then paste the stream link). Checking again in 2 minutes.`;
      }
    }
    if (this.targets.size > 5000) this.targets.clear();
    // Live: remember for 10 min. Not live: don't look again for 2 min, however often the game retries.
    this.targets.set(key, { result, message, until: Date.now() + (result ? 10 : 2) * 60_000 });
    if (!result) throw new Error(message);
    return result;
  }

  async addSocket(socket, input, ip) {
    const perIp = this.socketsPerIp.get(ip) ?? 0;
    if (perIp >= this.opts.maxSocketsPerIp) throw new Error('Too many connections from this address.');
    const { videoId, liveChatId } = await this.resolve(input);

    let entry = this.chats.get(liveChatId);
    if (!entry && this.chats.size >= this.opts.maxChats) throw new Error('The relay is reading too many YouTube chats right now. Try again later.');
    if (entry && entry.sockets.size >= this.opts.maxSocketsPerChat) throw new Error('Too many games are already reading this chat.');
    if (!entry) {
      entry = { videoId, liveChatId, sockets: new Set(), pageToken: '', seen: new Set(), since: Date.now() - 10_000, running: false, abort: null, idleTimer: null };
      this.chats.set(liveChatId, entry);
    }
    clearTimeout(entry.idleTimer);
    entry.sockets.add(socket);
    this.socketsPerIp.set(ip, perIp + 1);
    socket.on('close', () => this.removeSocket(socket, entry, ip));
    this.log(`+ YouTube ${videoId}: ${entry.sockets.size} game(s)`);
    if (!entry.running) this.run(entry);
    return { video_id: videoId };
  }

  removeSocket(socket, entry, ip) {
    const n = (this.socketsPerIp.get(ip) ?? 1) - 1;
    if (n <= 0) this.socketsPerIp.delete(ip); else this.socketsPerIp.set(ip, n);
    entry.sockets.delete(socket);
    this.log(`- YouTube ${entry.videoId}: ${entry.sockets.size} game(s)`);
    if (entry.sockets.size > 0) return;
    // Short grace period for a game that is just reconnecting; then stop spending quota.
    entry.idleTimer = setTimeout(() => {
      if (entry.sockets.size > 0) return;
      entry.abort?.abort();
      this.chats.delete(entry.liveChatId);
    }, this.opts.idleStopMs);
    entry.idleTimer.unref?.();
  }

  async run(entry) {
    entry.running = true;
    let failures = 0;
    try {
      while (entry.sockets.size > 0 && this.chats.get(entry.liveChatId) === entry) {
        const started = Date.now();
        entry.abort = new AbortController();
        const timeout = setTimeout(() => entry.abort.abort(), 45_000);
        try {
          entry.pageToken = await this.api.streamOnce(entry.liveChatId, entry.pageToken, (r) => this.deliver(entry, r), entry.abort.signal);
          failures = 0;
        } catch (e) {
          if (e instanceof QuotaError || e instanceof ChatEndedError) throw e;
          if (e.name === 'AbortError' && entry.sockets.size === 0) break;
          failures++;
          this.log(`YouTube stream error for ${entry.videoId}: ${e.message}`);
          if (failures >= 5) throw new Error(`Lost the YouTube chat connection (${e.message}).`);
        } finally {
          clearTimeout(timeout);
        }
        // A stream normally lasts ~10 s. Never reconnect faster than this, so a misbehaving
        // stream can't burn the day's quota in minutes.
        const gap = Math.max(this.opts.minStreamGapMs, failures ? 2000 * 2 ** failures : 0) - (Date.now() - started);
        if (gap > 0) await new Promise((r) => setTimeout(r, gap));
      }
    } catch (e) {
      this.log(`YouTube chat ${entry.videoId} stopped: ${e.message}`);
      if (e instanceof ChatEndedError) this.targets.clear(); // a new stream may follow; look it up again
      for (const socket of entry.sockets) { send(socket, { type: 'error', message: e.message }); socket.close?.(4000, 'stopped'); }
      this.chats.delete(entry.liveChatId);
    } finally {
      entry.running = false;
    }
  }

  deliver(entry, response) {
    if (response.offlineAt) throw new ChatEndedError('The YouTube live stream has ended.');
    for (const item of response.items ?? []) {
      if (item.snippet?.type === 'chatEndedEvent') throw new ChatEndedError('The YouTube live chat has ended.');
      if (!item.id || entry.seen.has(item.id)) continue;
      entry.seen.add(item.id);
      if (entry.seen.size > 5000) entry.seen.delete(entry.seen.values().next().value);
      // The first response replays recent history: don't let old messages vote.
      if (Date.parse(item.snippet?.publishedAt ?? '') < entry.since) continue;
      const msg = toGameMessage(item);
      if (!msg) continue;
      const text = JSON.stringify(msg);
      for (const socket of entry.sockets) if (socket.readyState === 1) socket.send(text);
    }
  }
}
