// Thin client for Kick's official public API (https://docs.kick.com).
import crypto from 'node:crypto';

export const CHAT_EVENT = 'chat.message.sent';

export class KickApi {
  /**
   * @param {object} opts
   * @param {string} opts.clientId
   * @param {string} opts.clientSecret
   * @param {string} [opts.apiBase]  https://api.kick.com
   * @param {string} [opts.idBase]   https://id.kick.com
   * @param {typeof fetch} [opts.fetch]
   */
  constructor({ clientId, clientSecret, apiBase = 'https://api.kick.com', idBase = 'https://id.kick.com', fetch: f = fetch }) {
    this.clientId = clientId;
    this.clientSecret = clientSecret;
    this.apiBase = apiBase.replace(/\/$/, '');
    this.idBase = idBase.replace(/\/$/, '');
    this.fetch = f;
    this.token = null;
    this.tokenExpires = 0;
    this.publicKey = null;
    this.publicKeyFetched = 0;
  }

  async appToken() {
    if (this.token && Date.now() < this.tokenExpires - 60_000) return this.token;
    const body = new URLSearchParams({
      grant_type: 'client_credentials',
      client_id: this.clientId,
      client_secret: this.clientSecret,
    });
    const res = await this.fetch(`${this.idBase}/oauth/token`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/x-www-form-urlencoded' },
      body,
    });
    if (!res.ok) throw new Error(`Kick token request failed: HTTP ${res.status}`);
    const json = await res.json();
    this.token = json.access_token;
    this.tokenExpires = Date.now() + (Number(json.expires_in) || 3600) * 1000;
    return this.token;
  }

  async api(method, path, body) {
    const token = await this.appToken();
    const res = await this.fetch(`${this.apiBase}${path}`, {
      method,
      headers: {
        Authorization: `Bearer ${token}`,
        Accept: 'application/json',
        ...(body ? { 'Content-Type': 'application/json' } : {}),
      },
      body: body ? JSON.stringify(body) : undefined,
    });
    if (res.status === 401) this.token = null; // force a fresh token next time
    const text = await res.text();
    let json = null;
    try { json = text ? JSON.parse(text) : null; } catch { /* non-JSON error page */ }
    if (!res.ok) {
      const err = new Error(`Kick API ${method} ${path.split('?')[0]} failed: HTTP ${res.status} ${json?.message ?? ''}`.trim());
      err.status = res.status;
      throw err;
    }
    return json;
  }

  async tokenRequest(params) {
    const res = await this.fetch(`${this.idBase}/oauth/token`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/x-www-form-urlencoded' },
      body: new URLSearchParams({ client_id: this.clientId, client_secret: this.clientSecret, ...params }),
    });
    if (!res.ok) {
      const err = new Error(`Kick token request failed: HTTP ${res.status}`);
      err.status = res.status;
      throw err;
    }
    return res.json();
  }

  /** OAuth authorization-code exchange (PKCE). */
  exchangeCode(code, codeVerifier, redirectUri) {
    return this.tokenRequest({ grant_type: 'authorization_code', code, code_verifier: codeVerifier, redirect_uri: redirectUri });
  }

  refreshUserToken(refreshToken) {
    return this.tokenRequest({ grant_type: 'refresh_token', refresh_token: refreshToken });
  }

  async revokeToken(token) {
    await this.fetch(`${this.idBase}/oauth/revoke?${new URLSearchParams({ token, token_hint_type: 'refresh_token' })}`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/x-www-form-urlencoded' },
    });
  }

  /** Calls the API with a streamer's user token instead of the app token. */
  async userApi(userToken, method, path, body) {
    const res = await this.fetch(`${this.apiBase}${path}`, {
      method,
      headers: {
        Authorization: `Bearer ${userToken}`,
        Accept: 'application/json',
        ...(body ? { 'Content-Type': 'application/json' } : {}),
      },
      body: body ? JSON.stringify(body) : undefined,
    });
    const text = await res.text();
    let json = null;
    try { json = text ? JSON.parse(text) : null; } catch { /* ignore */ }
    if (!res.ok) {
      const err = new Error(`Kick API ${method} ${path} failed: HTTP ${res.status} ${json?.message ?? ''}`.trim());
      err.status = res.status;
      throw err;
    }
    return json;
  }

  /** @returns {Promise<{user_id:number, name:string}|null>} */
  async getCurrentUser(userToken) {
    const json = await this.userApi(userToken, 'GET', '/public/v1/users');
    return json?.data?.[0] ?? null;
  }

  /** Posts as the app's bot in the channel of the user who owns the token. Returns the message id. */
  async postBotMessage(userToken, content) {
    const json = await this.userApi(userToken, 'POST', '/public/v1/chat', { type: 'bot', content });
    return json?.data?.message_id ?? null;
  }

  /** @returns {Promise<{broadcaster_user_id:number, slug:string}|null>} */
  async getChannelBySlug(slug) {
    const json = await this.api('GET', `/public/v1/channels?slug=${encodeURIComponent(slug)}`);
    const channel = json?.data?.[0];
    return channel?.broadcaster_user_id ? { broadcaster_user_id: channel.broadcaster_user_id, slug: channel.slug ?? slug } : null;
  }

  async listChatSubscriptions(broadcasterUserId) {
    const query = broadcasterUserId ? `?broadcaster_user_id=${encodeURIComponent(broadcasterUserId)}` : '';
    const json = await this.api('GET', `/public/v1/events/subscriptions${query}`);
    return (json?.data ?? []).filter((s) => s.event === CHAT_EVENT);
  }

  /** Subscribes this app to a channel's chat; returns the subscription id. */
  async subscribeChat(broadcasterUserId) {
    const json = await this.api('POST', '/public/v1/events/subscriptions', {
      broadcaster_user_id: broadcasterUserId,
      events: [{ name: CHAT_EVENT, version: 1 }],
      method: 'webhook',
    });
    const result = json?.data?.[0];
    if (!result?.subscription_id) throw new Error(`Kick refused the chat subscription: ${result?.error ?? 'unknown error'}`);
    return result.subscription_id;
  }

  async unsubscribe(subscriptionId) {
    await this.api('DELETE', `/public/v1/events/subscriptions?id=${encodeURIComponent(subscriptionId)}`);
  }

  /** Kick's webhook signing key. Fetched, never hard-coded, because Kick may rotate it. */
  async getPublicKey(forceRefresh = false) {
    const stale = Date.now() - this.publicKeyFetched > 6 * 3600_000;
    if (this.publicKey && !forceRefresh && !stale) return this.publicKey;
    const res = await this.fetch(`${this.apiBase}/public/v1/public-key`, {
      headers: { Accept: 'application/json', Authorization: `Bearer ${await this.appToken()}` },
    });
    if (!res.ok) throw new Error(`Kick public key request failed: HTTP ${res.status}`);
    const json = await res.json();
    const pem = json?.data?.public_key;
    if (!pem) throw new Error('Kick public key response had no key');
    this.publicKey = pem;
    this.publicKeyFetched = Date.now();
    return pem;
  }

  /** Verifies Kick-Event-Signature, refreshing the key once in case Kick rotated it. */
  async verifyWebhook(headers, rawBody) {
    const id = headers['kick-event-message-id'];
    const timestamp = headers['kick-event-message-timestamp'];
    const signature = headers['kick-event-signature'];
    if (!id || !timestamp || !signature) return false;
    if (verifySignature(await this.getPublicKey(), id, timestamp, rawBody, signature)) return true;
    // At most one refresh a minute, so junk requests can't make us hammer Kick's key endpoint.
    if (Date.now() - this.publicKeyFetched < 60_000) return false;
    return verifySignature(await this.getPublicKey(true), id, timestamp, rawBody, signature);
  }
}

/** RSA-SHA256 (PKCS#1 v1.5) over "<message id>.<timestamp>.<raw body>", per docs.kick.com/events/webhook-security. */
export function verifySignature(publicKeyPem, messageId, timestamp, rawBody, signatureBase64) {
  try {
    const verifier = crypto.createVerify('RSA-SHA256');
    verifier.update(`${messageId}.${timestamp}.`);
    verifier.update(rawBody);
    verifier.end();
    return verifier.verify(publicKeyPem, Buffer.from(signatureBase64, 'base64'));
  } catch {
    return false;
  }
}

/** Turns a chat.message.sent payload into the small message the game reads. */
export function toGameMessage(payload) {
  const sender = payload?.sender ?? {};
  const badges = (sender.identity?.badges ?? []).map((b) => b.type).filter(Boolean);
  return {
    type: 'chat',
    message_id: payload?.message_id ?? '',
    user_id: sender.user_id != null ? String(sender.user_id) : '',
    username: sender.username ?? '',
    color: sender.identity?.username_color ?? '',
    badges,
    content: stripEmotes(payload?.content ?? ''),
  };
}

/** "[emote:37226:KEKW]" -> "KEKW" */
export function stripEmotes(content) {
  return content.replace(/\[emote:\d+:([^\]]+)\]/g, '$1');
}
