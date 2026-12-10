import test from 'node:test';
import assert from 'node:assert/strict';
import { EventEmitter } from 'node:events';
import { YouTubeApi, YouTubeHub, JsonObjectScanner, parseTarget, toGameMessage, QuotaError } from '../src/youtube.js';

const quiet = () => {};
const CHAT = 'Cg0KC2xpdmVjaGF0aWQ';
const CHANNEL = 'UCabcdefghijklmnopqrstuv';

test('parses what streamers type', () => {
  assert.deepEqual(parseTarget('@CoolStreamer'), { kind: 'handle', handle: '@CoolStreamer' });
  assert.deepEqual(parseTarget('coolstreamer'), { kind: 'handle', handle: '@coolstreamer' });
  assert.deepEqual(parseTarget('https://www.youtube.com/@cool.streamer/live'), { kind: 'handle', handle: '@cool.streamer' });
  assert.deepEqual(parseTarget('https://youtube.com/watch?v=dQw4w9WgXcQ&t=1'), { kind: 'video', id: 'dQw4w9WgXcQ' });
  assert.deepEqual(parseTarget('youtu.be/dQw4w9WgXcQ'), { kind: 'video', id: 'dQw4w9WgXcQ' });
  assert.deepEqual(parseTarget('https://www.youtube.com/live/dQw4w9WgXcQ?si=x'), { kind: 'video', id: 'dQw4w9WgXcQ' });
  assert.deepEqual(parseTarget('dQw4w9WgXcQ'), { kind: 'video', id: 'dQw4w9WgXcQ' });
  assert.deepEqual(parseTarget(`https://youtube.com/channel/${CHANNEL}`), { kind: 'channel', id: CHANNEL });
  assert.deepEqual(parseTarget(CHANNEL), { kind: 'channel', id: CHANNEL });
  assert.equal(parseTarget('https://evil.example.com/watch?v=dQw4w9WgXcQ'), null);
  assert.equal(parseTarget(''), null);
});

test('scans JSON objects out of any stream framing, split anywhere', () => {
  const body = '[{"items":[{"id":"a","x":"}{\\"]"}],"nextPageToken":"t1"}\n,{"nextPageToken":"t2"}]';
  for (let cut = 1; cut < body.length; cut++) {
    const s = new JsonObjectScanner();
    const got = [...s.push(body.slice(0, cut)), ...s.push(body.slice(cut))];
    assert.deepEqual(got.map((o) => o.nextPageToken), ['t1', 't2'], `cut at ${cut}`);
    assert.equal(got[0].items[0].x, '}{"]');
  }
  const nd = new JsonObjectScanner().push('{"a":1}\n{"a":2}\n');
  assert.deepEqual(nd, [{ a: 1 }, { a: 2 }]);
});

test('converts chat messages', () => {
  const item = { id: 'm1', snippet: { type: 'textMessageEvent', publishedAt: '2026-12-10T00:00:00Z', textMessageDetails: { messageText: '2' } },
    authorDetails: { channelId: 'UCx', displayName: 'Viewer', isChatModerator: true, isChatSponsor: true } };
  assert.deepEqual(toGameMessage(item), { type: 'chat', message_id: 'm1', user_id: 'UCx', username: 'Viewer', color: '', badges: ['moderator', 'subscriber'], content: '2' });
  assert.equal(toGameMessage({ snippet: { type: 'newSponsorEvent' } }), null);
  assert.equal(toGameMessage({ id: 's', snippet: { type: 'superChatEvent', superChatDetails: { userComment: '!join' } }, authorDetails: {} }).content, '!join');
});

function fakeYouTube({ live = true } = {}) {
  const calls = [];
  let streams = 0;
  const json = (o, status = 200) => ({ ok: status < 400, status, json: async () => o });
  const f = async (url) => {
    const u = new URL(url);
    const path = u.pathname.replace(/^\/youtube\/v3\//, '');
    calls.push(path);
    assert.equal(u.searchParams.get('key'), 'k');
    if (path === 'channels') return json({ items: u.searchParams.get('forHandle') === '@cool' ? [{ id: CHANNEL }] : [] });
    if (path === 'playlistItems') { assert.equal(u.searchParams.get('playlistId'), 'UU' + CHANNEL.slice(2)); return json({ items: [{ contentDetails: { videoId: 'vid00000001' } }, { contentDetails: { videoId: 'vid00000002' } }] }); }
    if (path === 'videos') return json({ items: live ? [{ id: 'vid00000001', liveStreamingDetails: { actualEndTime: 'x', activeLiveChatId: 'old' } }, { id: 'vid00000002', liveStreamingDetails: { activeLiveChatId: CHAT } }] : [] });
    if (path === 'liveChat/messages/stream') {
      assert.deepEqual(u.searchParams.getAll('part'), ['id', 'snippet', 'authorDetails']);
      streams++;
      const now = new Date().toISOString();
      const old = '2020-01-01T00:00:00Z';
      const resp = streams === 1
        ? [{ items: [{ id: 'old1', snippet: { type: 'textMessageEvent', publishedAt: old, textMessageDetails: { messageText: '1' } }, authorDetails: { channelId: 'UCa', displayName: 'Old' } },
                     { id: 'n1', snippet: { type: 'textMessageEvent', publishedAt: now, textMessageDetails: { messageText: '!join' } }, authorDetails: { channelId: 'UCb', displayName: 'New' } }], nextPageToken: 'p1' }]
        : [{ items: [{ id: 'n1', snippet: { type: 'textMessageEvent', publishedAt: now, textMessageDetails: { messageText: '!join' } }, authorDetails: {} }], nextPageToken: 'p' + streams }];
      const text = '[' + resp.map((r) => JSON.stringify(r)).join(',\n') + ']';
      return { ok: true, status: 200, body: (async function* () { yield new TextEncoder().encode(text.slice(0, 20)); yield new TextEncoder().encode(text.slice(20)); })() };
    }
    throw new Error('unexpected ' + path);
  };
  return { calls, fetch: f, streams: () => streams };
}

class FakeSocket extends EventEmitter {
  constructor() { super(); this.readyState = 1; this.sent = []; }
  send(t) { this.sent.push(JSON.parse(t)); }
  close() { this.readyState = 3; this.emit('close'); }
}

test('finds the live stream cheaply, shares one stream per chat, skips history, stops when idle', async () => {
  const yt = fakeYouTube();
  const api = new YouTubeApi({ apiKey: 'k', fetch: yt.fetch, base: 'https://y.test/youtube/v3', streamBase: 'https://y.test/youtube/v3' });
  const hub = new YouTubeHub(api, { idleStopMs: 10, minStreamGapMs: 30, log: quiet });
  const a = new FakeSocket(), b = new FakeSocket();
  assert.deepEqual(await hub.addSocket(a, '@cool', '1'), { video_id: 'vid00000002' });
  await hub.addSocket(b, 'youtube.com/@cool', '2');
  assert.deepEqual(yt.calls.slice(0, 3), ['channels', 'playlistItems', 'videos'], 'no search.list; second game uses the cache');
  await new Promise((r) => setTimeout(r, 100));
  assert.deepEqual(a.sent.map((m) => m.content), ['!join'], 'old history and repeats are skipped');
  assert.equal(b.sent.length, 1);
  assert.equal(api.usage.units, 3 + 5 * yt.streams());
  a.close(); b.close();
  await new Promise((r) => setTimeout(r, 80));
  const n = yt.streams();
  await new Promise((r) => setTimeout(r, 100));
  assert.equal(yt.streams(), n, 'no more streams once idle');
  assert.equal(hub.stats().chats, 0);
});

test('not-live answers are cached and the daily budget is enforced', async () => {
  const yt = fakeYouTube({ live: false });
  const api = new YouTubeApi({ apiKey: 'k', fetch: yt.fetch, base: 'https://y.test/youtube/v3', dailyBudget: 4 });
  const hub = new YouTubeHub(api, { log: quiet });
  await assert.rejects(hub.addSocket(new FakeSocket(), '@cool', '1'), /isn't live/);
  await assert.rejects(hub.addSocket(new FakeSocket(), '@cool', '1'), /isn't live/);
  assert.equal(yt.calls.length, 3, 'second try answered from the cache');
  await assert.rejects(hub.addSocket(new FakeSocket(), '@nobody', '1'), /not found/);
  assert.throws(() => api.spend(1), QuotaError);
});
