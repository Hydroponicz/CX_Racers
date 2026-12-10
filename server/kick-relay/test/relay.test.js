import test from 'node:test';
import assert from 'node:assert/strict';
import crypto from 'node:crypto';
import { EventEmitter } from 'node:events';
import { KickApi, verifySignature, toGameMessage, stripEmotes } from '../src/kick.js';
import { Relay } from '../src/relay.js';

const { publicKey, privateKey } = crypto.generateKeyPairSync('rsa', { modulusLength: 2048 });
const PEM = publicKey.export({ type: 'spki', format: 'pem' });

function sign(id, ts, body) {
  return crypto.createSign('RSA-SHA256').update(`${id}.${ts}.${body}`).sign(privateKey, 'base64');
}

const PAYLOAD = {
  message_id: 'm1',
  broadcaster: { user_id: 341723, username: 'hydroponicz', channel_slug: 'hydroponicz' },
  sender: {
    user_id: 987654321, username: 'sender_name',
    identity: { username_color: '#FF5733', badges: [{ text: 'Moderator', type: 'moderator' }, { text: 'Subscriber', type: 'subscriber', count: 3 }] },
  },
  content: '2 [emote:37226:KEKW]',
  created_at: '2026-12-10T22:00:00Z',
};

test('verifies Kick signatures and rejects tampering', () => {
  const body = JSON.stringify(PAYLOAD);
  const sig = sign('01ABC', '2026-12-10T22:00:00Z', body);
  assert.equal(verifySignature(PEM, '01ABC', '2026-12-10T22:00:00Z', Buffer.from(body), sig), true);
  assert.equal(verifySignature(PEM, '01ABC', '2026-12-10T22:00:00Z', Buffer.from(body.replace('2 ', '3 ')), sig), false);
  assert.equal(verifySignature(PEM, '01ABD', '2026-12-10T22:00:00Z', Buffer.from(body), sig), false);
  assert.equal(verifySignature(PEM, '01ABC', '2026-12-10T22:00:00Z', Buffer.from(body), 'garbage'), false);
});

test('converts chat payloads for the game', () => {
  assert.deepEqual(toGameMessage(PAYLOAD), {
    type: 'chat', message_id: 'm1', user_id: '987654321', username: 'sender_name',
    color: '#FF5733', badges: ['moderator', 'subscriber'], content: '2 KEKW',
  });
  assert.equal(stripEmotes('[emote:1:A] hi [emote:22:B_b]'), 'A hi B_b');
});

function fakeKick() {
  const calls = [];
  return {
    calls,
    async getChannelBySlug(slug) { calls.push(['lookup', slug]); return slug === 'missing' ? null : { broadcaster_user_id: 341723, slug }; },
    async subscribeChat(id) { calls.push(['subscribe', id]); return 'sub-1'; },
    async unsubscribe(id) { calls.push(['unsubscribe', id]); },
    async listChatSubscriptions() { return []; },
  };
}

class FakeSocket extends EventEmitter {
  constructor() { super(); this.readyState = 1; this.sent = []; }
  send(t) { this.sent.push(JSON.parse(t)); }
  close() { this.readyState = 3; this.emit('close'); }
}

test('subscribes once per channel, routes chat, and releases when idle', async () => {
  const kick = fakeKick();
  const relay = new Relay(kick, { releaseAfterMs: 20, log: () => {} });
  const a = new FakeSocket(), b = new FakeSocket();
  await relay.addSocket(a, 'Hydroponicz', '1.1.1.1');
  await relay.addSocket(b, 'hydroponicz', '2.2.2.2');
  assert.equal(kick.calls.filter((c) => c[0] === 'subscribe').length, 1);

  assert.equal(relay.handleEvent('chat.message.sent', 'm1', PAYLOAD), 2);
  assert.equal(relay.handleEvent('chat.message.sent', 'm1', PAYLOAD), 0, 'duplicate delivery is dropped');
  assert.equal(relay.handleEvent('channel.followed', 'm2', PAYLOAD), 0);
  assert.equal(a.sent[0].content, '2 KEKW');

  a.close(); b.close();
  await new Promise((r) => setTimeout(r, 60));
  assert.deepEqual(kick.calls.at(-1), ['unsubscribe', 'sub-1']);
  assert.equal(relay.stats().channels, 0);
});

test('rejects bad channel names, unknown channels and floods', async () => {
  const relay = new Relay(fakeKick(), { maxSocketsPerIp: 1, log: () => {} });
  await assert.rejects(relay.addSocket(new FakeSocket(), 'bad name!', 'ip'), /Invalid/);
  await assert.rejects(relay.addSocket(new FakeSocket(), 'missing', 'ip'), /not found/);
  await relay.addSocket(new FakeSocket(), 'hydroponicz', 'ip');
  await assert.rejects(relay.addSocket(new FakeSocket(), 'hydroponicz', 'ip'), /Too many/);
});

test('KickApi gets an app token and refreshes the public key on a failed check', async () => {
  const requests = [];
  let keyCalls = 0;
  const fakeFetch = async (url, init = {}) => {
    requests.push([init.method ?? 'GET', url]);
    const json = (obj) => ({ ok: true, status: 200, json: async () => obj, text: async () => JSON.stringify(obj) });
    if (url.endsWith('/oauth/token')) return json({ access_token: 'tok', expires_in: 3600 });
    if (url.endsWith('/public-key')) { keyCalls++; return json({ data: { public_key: keyCalls === 1 ? 'not-a-key' : PEM } }); }
    if (url.includes('/channels?slug=')) return json({ data: [{ broadcaster_user_id: 341723, slug: 'hydroponicz' }] });
    throw new Error('unexpected ' + url);
  };
  const api = new KickApi({ clientId: 'id', clientSecret: 'secret', fetch: fakeFetch });
  assert.deepEqual(await api.getChannelBySlug('hydroponicz'), { broadcaster_user_id: 341723, slug: 'hydroponicz' });
  const body = Buffer.from(JSON.stringify(PAYLOAD));
  const headers = { 'kick-event-message-id': 'x', 'kick-event-message-timestamp': 't', 'kick-event-signature': sign('x', 't', body) };
  // The first key is bad and was just fetched: no refetch within a minute.
  assert.equal(await api.verifyWebhook(headers, body), false);
  assert.equal(keyCalls, 1);
  // Once the key is over a minute old, a failed check refetches it (Kick rotated it).
  api.publicKeyFetched = Date.now() - 120_000;
  assert.equal(await api.verifyWebhook(headers, body), true);
  assert.equal(keyCalls, 2);
});

test('re-subscribes when Kick has dropped a subscription', async () => {
  const kick = fakeKick();
  let kickHas = true;
  kick.listChatSubscriptions = async () => (kickHas ? [{ id: 'sub-1' }] : []);
  const relay = new Relay(kick, { verifyEveryMs: -1, log: () => {} });
  await relay.addSocket(new FakeSocket(), 'hydroponicz', 'a');
  await relay.addSocket(new FakeSocket(), 'hydroponicz', 'b');
  assert.equal(kick.calls.filter((c) => c[0] === 'subscribe').length, 1, 'still there: reused');
  kickHas = false; // e.g. webhooks were switched off and on in the Kick app
  await relay.addSocket(new FakeSocket(), 'hydroponicz', 'c');
  assert.equal(kick.calls.filter((c) => c[0] === 'subscribe').length, 2);
});
