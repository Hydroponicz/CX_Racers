import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import crypto from 'node:crypto';
import { EventEmitter } from 'node:events';
import { Bot } from '../src/bot.js';
import { LinkStore, hashKey, keyMatches } from '../src/store.js';
import { Relay } from '../src/relay.js';

const KEY = crypto.randomBytes(32).toString('hex');
const quiet = () => {};

function fakeKick() {
  const calls = [];
  let n = 0;
  return {
    calls, clientId: 'cid', idBase: 'https://id.kick.test',
    async exchangeCode(code, verifier, redirect) { calls.push(['exchange', code, verifier.length > 40, redirect]); return { access_token: 'ua1', refresh_token: 'ur1', expires_in: 3600 }; },
    async getCurrentUser(token) { calls.push(['me', token]); return { user_id: 341723, name: 'hydroponicz' }; },
    async refreshUserToken(rt) { calls.push(['refresh', rt]); if (rt === 'dead') throw new Error('HTTP 400'); return { access_token: 'ua2', refresh_token: 'ur2', expires_in: 3600 }; },
    async revokeToken(t) { calls.push(['revoke', t]); },
    async postBotMessage(token, content) { calls.push(['post', token, content]); return 'bot-msg-' + (++n); },
    async getChannelBySlug(slug) { return { broadcaster_user_id: 341723, slug }; },
    async subscribeChat() { return 'sub-1'; },
    async unsubscribe() {},
  };
}

class FakeSocket extends EventEmitter {
  constructor() { super(); this.readyState = 1; this.sent = []; }
  send(t) { this.sent.push(JSON.parse(t)); }
}

async function linkedBot() {
  const kick = fakeKick();
  const bot = new Bot(kick, new LinkStore({ secret: 's', log: quiet }), { log: quiet });
  const url = new URL(bot.startLogin(hashKey(KEY), 'https://relay.test/kick/callback'));
  assert.equal(url.origin + url.pathname, 'https://id.kick.test/oauth/authorize');
  assert.equal(url.searchParams.get('scope'), 'user:read chat:write');
  assert.equal(url.searchParams.get('code_challenge_method'), 'S256');
  assert.equal(await bot.finishLogin('the-code', url.searchParams.get('state')), 'hydroponicz');
  return { kick, bot, state: url.searchParams.get('state') };
}

test('login links the Kick account to the game key, once', async () => {
  const { kick, bot, state } = await linkedBot();
  assert.deepEqual(kick.calls[0], ['exchange', 'the-code', true, 'https://relay.test/kick/callback']);
  assert.ok(bot.linkFor(341723, KEY));
  assert.equal(bot.linkFor(341723, 'x'.repeat(64)), null, 'another key cannot use the link');
  await assert.rejects(bot.finishLogin('the-code', state), /expired/, 'state is single-use');
  assert.throws(() => bot.startLogin('not-a-hash', 'r'), /invalid key/);
});

test('posts are rate-limited, remembered and refreshed when the token expires', async () => {
  const { kick, bot } = await linkedBot();
  for (let i = 0; i < 7; i++) bot.say(341723, `msg ${i}`);
  await new Promise((r) => setTimeout(r, 50));
  assert.deepEqual(kick.calls.filter((c) => c[0] === 'post').map((c) => c[2]), ['msg 0'], 'one message at a time');
  assert.equal(bot.queues.get(341723).items.length, 5, 'at most 5 waiting; the 7th was dropped');
  assert.ok(bot.isOwnMessage('bot-msg-1'));

  bot.queues.clear();
  bot.store.get(341723).expiresAt = Date.now(); // expired
  await bot.post(341723, 'after refresh');
  assert.deepEqual(kick.calls.at(-2), ['refresh', 'ur1']);
  assert.deepEqual(kick.calls.at(-1), ['post', 'ua2', 'after refresh']);
});

test('a dead refresh token unlinks, and unlink revokes', async () => {
  const { kick, bot } = await linkedBot();
  const changed = [];
  bot.onLinkChanged = (id) => changed.push(id);
  bot.store.get(341723).expiresAt = 0;
  bot.store.get(341723).refreshToken = 'dead';
  await bot.post(341723, 'x');
  assert.equal(bot.store.get(341723), null);
  assert.deepEqual(changed, [341723]);

  const again = await linkedBot();
  await again.bot.unlink(341723);
  assert.equal(again.bot.store.get(341723), null);
  assert.deepEqual(again.kick.calls.at(-1), ['revoke', 'ur1']);
});

test('games must authenticate before the bot posts; own messages are not relayed back', async () => {
  const { kick, bot } = await linkedBot();
  const relay = new Relay(kick, { bot, log: quiet });
  const game = new FakeSocket(), stranger = new FakeSocket();
  await relay.addSocket(game, 'hydroponicz', 'a');
  await relay.addSocket(stranger, 'hydroponicz', 'b');

  await relay.handleGameMessage(stranger, JSON.stringify({ type: 'auth', key: 'y'.repeat(64) }));
  assert.deepEqual(stranger.sent.at(-1), { type: 'bot', linked: false });
  await relay.handleGameMessage(stranger, JSON.stringify({ type: 'say', text: 'spam' }));
  await relay.handleGameMessage(stranger, JSON.stringify({ type: 'unlink' }));
  assert.equal(kick.calls.filter((c) => c[0] === 'post').length, 0);
  assert.ok(bot.store.get(341723), 'stranger cannot unlink');

  await relay.handleGameMessage(game, JSON.stringify({ type: 'auth', key: KEY }));
  assert.deepEqual(game.sent.at(-1), { type: 'bot', linked: true, name: 'hydroponicz' });
  await relay.handleGameMessage(game, JSON.stringify({ type: 'say', text: 'Vote now:   1) Pine Hills' }));
  await new Promise((r) => setTimeout(r, 20));
  assert.deepEqual(kick.calls.at(-1), ['post', 'ua1', 'Vote now: 1) Pine Hills']);

  const echo = { message_id: 'bot-msg-1', broadcaster: { user_id: 341723 }, sender: { user_id: 5, username: 'CX_KartBot' }, content: 'Vote now: 1) Pine Hills' };
  assert.equal(relay.handleEvent('chat.message.sent', 'w1', echo), 0);

  await relay.handleGameMessage(game, JSON.stringify({ type: 'unlink' }));
  assert.deepEqual(game.sent.at(-1), { type: 'bot', linked: false }, 'game told the bot is gone');
  relay.bot.queues.clear();
});

test('link store survives a restart, encrypted', () => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'links-'));
  const a = new LinkStore({ secret: 'secret', dataDir: dir, log: quiet });
  a.set(42, { name: 'n', keyHash: hashKey(KEY), accessToken: 'tok-abc', refreshToken: 'r', expiresAt: 1 });
  const raw = fs.readFileSync(path.join(dir, 'bot-links.enc'));
  assert.ok(!raw.includes('tok-abc'), 'tokens are not stored in plain text');
  const b = new LinkStore({ secret: 'secret', dataDir: dir, log: quiet });
  assert.equal(b.get(42).accessToken, 'tok-abc');
  const wrong = new LinkStore({ secret: 'other', dataDir: dir, log: quiet });
  assert.equal(wrong.get(42), null);
  assert.ok(keyMatches(KEY, hashKey(KEY)) && !keyMatches('short', hashKey('short')));
});
