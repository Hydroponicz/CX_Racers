// Lets a streamer connect the app's Kick bot to their channel (OAuth with PKCE), then posts the
// game's announcements there. Each streamer's game holds a secret key; only a game with the key
// that started the login can make the bot post in that channel.
import crypto from 'node:crypto';
import { hashKey, keyMatches } from './store.js';

export const BOT_SCOPES = 'user:read chat:write';
const SEND_INTERVAL_MS = 1200;   // at most one bot message per channel every 1.2 s
const MAX_QUEUE = 5;             // drop announcements beyond this backlog
const LOGIN_TTL_MS = 10 * 60_000;

const b64url = (buf) => buf.toString('base64url');

export class Bot {
  /**
   * @param {import('./kick.js').KickApi} kick
   * @param {import('./store.js').LinkStore} store
   */
  constructor(kick, store, { log = console.log } = {}) {
    this.kick = kick;
    this.store = store;
    this.log = log;
    this.pending = new Map();   // state -> {verifier, keyHash, redirectUri, created}
    this.queues = new Map();    // broadcasterId -> {items: string[], timer}
    this.ownMessages = new Set(); // ids of messages the bot posted, so they aren't relayed back as chat
    this.onLinkChanged = () => {}; // (broadcasterId) => void, set by the server
  }

  /** Builds the Kick authorize URL for a login started by a game. */
  startLogin(keyHash, redirectUri) {
    if (!/^[a-f0-9]{64}$/.test(keyHash ?? '')) throw new Error('Missing or invalid key.');
    const now = Date.now();
    for (const [state, p] of this.pending) if (now - p.created > LOGIN_TTL_MS) this.pending.delete(state);
    if (this.pending.size > 2000) throw new Error('Too many logins in progress, try again in a minute.');

    const state = b64url(crypto.randomBytes(24));
    const verifier = b64url(crypto.randomBytes(48));
    const challenge = b64url(crypto.createHash('sha256').update(verifier).digest());
    this.pending.set(state, { verifier, keyHash, redirectUri, created: now });

    const url = new URL(`${this.kick.idBase}/oauth/authorize`);
    url.search = new URLSearchParams({
      response_type: 'code',
      client_id: this.kick.clientId,
      redirect_uri: redirectUri,
      scope: BOT_SCOPES,
      code_challenge: challenge,
      code_challenge_method: 'S256',
      state,
    }).toString();
    return url.toString();
  }

  /** Finishes a login: returns the linked Kick account's name. */
  async finishLogin(code, state) {
    const p = this.pending.get(state);
    this.pending.delete(state);
    if (!p || Date.now() - p.created > LOGIN_TTL_MS) throw new Error('This login link has expired. Start again from the game.');
    if (!code) throw new Error('Kick did not approve the login.');

    const tokens = await this.kick.exchangeCode(code, p.verifier, p.redirectUri);
    const user = await this.kick.getCurrentUser(tokens.access_token);
    if (!user?.user_id) throw new Error('Could not read your Kick account.');
    this.store.set(user.user_id, {
      name: user.name ?? '',
      keyHash: p.keyHash,
      accessToken: tokens.access_token,
      refreshToken: tokens.refresh_token,
      expiresAt: Date.now() + (Number(tokens.expires_in) || 3600) * 1000,
    });
    this.log(`Bot linked for ${user.name} (${user.user_id})`);
    this.onLinkChanged(user.user_id);
    return user.name ?? '';
  }

  /** The bot link for this channel if the game's key matches it. */
  linkFor(broadcasterId, key) {
    const link = this.store.get(broadcasterId);
    return link && keyMatches(key, link.keyHash) ? link : null;
  }

  async unlink(broadcasterId) {
    const link = this.store.get(broadcasterId);
    if (!link) return;
    this.store.delete(broadcasterId);
    this.queues.delete(broadcasterId);
    await this.kick.revokeToken(link.refreshToken).catch(() => {});
    this.log(`Bot unlinked for ${broadcasterId}`);
    this.onLinkChanged(broadcasterId);
  }

  /** Queues a message; sends are spaced out so a busy game can't flood chat. Returns false if dropped. */
  say(broadcasterId, text) {
    const content = String(text ?? '').replace(/\s+/g, ' ').trim().slice(0, 450);
    if (!content || !this.store.get(broadcasterId)) return false;
    let q = this.queues.get(broadcasterId);
    if (!q) { q = { items: [], timer: null }; this.queues.set(broadcasterId, q); }
    if (q.items.length >= MAX_QUEUE) return false;
    q.items.push(content);
    if (!q.timer) this.pump(broadcasterId, q);
    return true;
  }

  pump(broadcasterId, q) {
    const content = q.items.shift();
    if (content === undefined) { q.timer = null; this.queues.delete(broadcasterId); return; }
    this.post(broadcasterId, content).catch((e) => this.log(`Bot message failed for ${broadcasterId}: ${e.message}`));
    q.timer = setTimeout(() => this.pump(broadcasterId, q), SEND_INTERVAL_MS);
    q.timer.unref?.();
  }

  async post(broadcasterId, content) {
    let link = this.store.get(broadcasterId);
    if (!link) return;
    if (Date.now() > link.expiresAt - 60_000) link = await this.refresh(broadcasterId, link);
    if (!link) return;
    try {
      const id = await this.kick.postBotMessage(link.accessToken, content);
      this.remember(id);
    } catch (e) {
      if (e.status !== 401) throw e;
      link = await this.refresh(broadcasterId, link);
      if (link) this.remember(await this.kick.postBotMessage(link.accessToken, content));
    }
  }

  remember(messageId) {
    if (!messageId) return;
    this.ownMessages.add(messageId);
    if (this.ownMessages.size > 1000) this.ownMessages.delete(this.ownMessages.values().next().value);
  }

  isOwnMessage(messageId) { return this.ownMessages.has(messageId); }

  async refresh(broadcasterId, link) {
    try {
      const t = await this.kick.refreshUserToken(link.refreshToken);
      const updated = {
        ...link,
        accessToken: t.access_token,
        refreshToken: t.refresh_token || link.refreshToken,
        expiresAt: Date.now() + (Number(t.expires_in) || 3600) * 1000,
      };
      this.store.set(broadcasterId, updated);
      return updated;
    } catch (e) {
      // The streamer revoked access or the token is dead: forget the link so the game shows "not connected".
      this.log(`Bot token refresh failed for ${broadcasterId} (${e.message}); unlinking`);
      this.store.delete(broadcasterId);
      this.onLinkChanged(broadcasterId);
      return null;
    }
  }
}

export { hashKey };
