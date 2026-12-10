// CX Racers Kick relay.
//   POST /kick/webhook     <- Kick's official chat.message.sent webhooks (signature-checked)
//   GET  /ws?channel=slug  <- games connect here (WebSocket) and receive that channel's chat
//   GET  /                 <- health check
import http from 'node:http';
import { WebSocketServer } from 'ws';
import { KickApi } from './kick.js';
import { Relay } from './relay.js';
import { Bot } from './bot.js';
import { LinkStore } from './store.js';
import { YouTubeApi, YouTubeHub } from './youtube.js';

const PORT = Number(process.env.PORT) || 8080;
const { KICK_CLIENT_ID, KICK_CLIENT_SECRET } = process.env;
if (!KICK_CLIENT_ID || !KICK_CLIENT_SECRET) {
  console.error('Set KICK_CLIENT_ID and KICK_CLIENT_SECRET (from your Kick app in Kick > Settings > Developer).');
  process.exit(1);
}

const kick = new KickApi({
  clientId: KICK_CLIENT_ID,
  clientSecret: KICK_CLIENT_SECRET,
  apiBase: process.env.KICK_API_BASE || undefined, // overridable for local testing only
  idBase: process.env.KICK_ID_BASE || undefined,
});
// Public address Kick redirects back to after a streamer connects the bot. Must match the
// Redirect URL in the Kick app settings exactly, e.g. https://kick.example.com/kick/callback.
const PUBLIC_URL = (process.env.PUBLIC_URL || '').replace(/\/$/, '');
const store = new LinkStore({ secret: KICK_CLIENT_SECRET, dataDir: process.env.DATA_DIR || undefined });
const bot = new Bot(kick, store);
const relay = new Relay(kick, {
  bot,
  maxChannels: Number(process.env.MAX_CHANNELS) || undefined,
  releaseAfterMs: Number(process.env.RELEASE_AFTER_MS) || undefined,
});

// Webhook activity, shown on the health page so problems can be seen without reading logs.
const webhooks = { received: 0, rejected_signature: 0, chat_delivered: 0, chat_no_game: 0, errors: 0, last_received_at: null, last_rejected_at: null };
const firstChatLogged = new Set();
let lastRejectLog = 0;

// YouTube: optional. One API key for everyone; see README for the quota limits.
const youtube = process.env.YOUTUBE_API_KEY
  ? new YouTubeHub(new YouTubeApi({
    apiKey: process.env.YOUTUBE_API_KEY,
    dailyBudget: Number(process.env.YOUTUBE_DAILY_BUDGET) || undefined,
    base: process.env.YOUTUBE_API_BASE || undefined,        // overridable for local testing only
    streamBase: process.env.YOUTUBE_API_BASE || undefined,
  }))
  : null;

const MAX_BODY = 64 * 1024;
const MAX_AGE_MS = 10 * 60_000; // reject replays of old webhooks

const server = http.createServer(async (req, res) => {
  const url = new URL(req.url, 'http://relay');
  if (req.method === 'GET' && url.pathname === '/') {
    res.writeHead(200, { 'Content-Type': 'application/json' });
    res.end(JSON.stringify({ ok: true, service: 'cx-racers-kick-relay', ...relay.stats(), bot_login: Boolean(PUBLIC_URL), webhooks, youtube: youtube ? youtube.stats() : 'not configured' }));
    return;
  }
  if (req.method === 'GET' && url.pathname === '/kick/login') {
    if (!PUBLIC_URL) return page(res, 503, 'Bot not available', 'This relay has no PUBLIC_URL configured.');
    try {
      res.writeHead(302, { Location: bot.startLogin(url.searchParams.get('key_hash'), `${PUBLIC_URL}/kick/callback`) }).end();
    } catch (e) {
      page(res, 400, 'Could not start login', e.message);
    }
    return;
  }
  if (req.method === 'GET' && url.pathname === '/kick/callback') {
    if (url.searchParams.get('error')) return page(res, 400, 'Not connected', 'The Kick login was cancelled. You can close this tab.');
    try {
      const name = await bot.finishLogin(url.searchParams.get('code'), url.searchParams.get('state'));
      page(res, 200, 'Kick bot connected!',
        `The CX Racers bot can now post votes and results in ${name || 'your'}'s chat. Close this tab and go back to the game.`);
    } catch (e) {
      console.error('Bot login failed:', e.message);
      page(res, 400, 'Not connected', e.message);
    }
    return;
  }
  if (req.method === 'POST' && url.pathname === '/kick/webhook') {
    let size = 0;
    const chunks = [];
    for await (const chunk of req) {
      size += chunk.length;
      if (size > MAX_BODY) { res.writeHead(413).end(); return; }
      chunks.push(chunk);
    }
    const raw = Buffer.concat(chunks);
    webhooks.received++;
    webhooks.last_received_at = new Date().toISOString();
    try {
      if (!(await kick.verifyWebhook(req.headers, raw))) {
        webhooks.rejected_signature++;
        webhooks.last_rejected_at = webhooks.last_received_at;
        if (Date.now() - lastRejectLog > 60_000) {
          lastRejectLog = Date.now();
          console.error(`Webhook rejected: bad or missing Kick signature (type=${req.headers['kick-event-type'] ?? '-'})`);
        }
        res.writeHead(401).end();
        return;
      }
      const sentAt = Date.parse(req.headers['kick-event-message-timestamp']);
      if (Number.isFinite(sentAt) && Math.abs(Date.now() - sentAt) > MAX_AGE_MS) {
        console.error(`Webhook dropped: timestamp ${req.headers['kick-event-message-timestamp']} is too old (clock skew?)`);
        res.writeHead(200).end();
        return;
      }
      const payload = JSON.parse(raw.toString('utf8'));
      const delivered = relay.handleEvent(req.headers['kick-event-type'], req.headers['kick-event-message-id'], payload);
      if (delivered > 0) webhooks.chat_delivered++; else webhooks.chat_no_game++;
      const slug = payload?.broadcaster?.channel_slug ?? payload?.broadcaster?.user_id;
      if (!firstChatLogged.has(slug)) {
        firstChatLogged.add(slug);
        console.log(`First webhook since start for ${slug} (${req.headers['kick-event-type']}): sent to ${delivered} game(s)`);
      }
      res.writeHead(200).end();
    } catch (e) {
      webhooks.errors++;
      console.error('Webhook error:', e.message);
      res.writeHead(500).end();
    }
    return;
  }
  res.writeHead(404).end();
});

const wss = new WebSocketServer({ noServer: true, maxPayload: 4096 });
server.on('upgrade', (req, socket, head) => {
  const url = new URL(req.url, 'http://relay');
  if (url.pathname === '/ws') wss.handleUpgrade(req, socket, head, (ws) => onGame(ws, req, url));
  else if (url.pathname === '/yt/ws') wss.handleUpgrade(req, socket, head, (ws) => onYouTubeGame(ws, req, url));
  else socket.destroy();
});

function page(res, status, title, text) {
  const esc = (t) => String(t).replace(/[&<>"']/g, (c) => `&#${c.charCodeAt(0)};`);
  res.writeHead(status, { 'Content-Type': 'text/html; charset=utf-8', 'Cache-Control': 'no-store' });
  res.end(`<!doctype html><meta charset="utf-8"><meta name="viewport" content="width=device-width"><title>${esc(title)}</title>
<body style="font-family:system-ui,sans-serif;background:#14161f;color:#eee;display:grid;place-items:center;height:100vh;margin:0">
<div style="max-width:32rem;text-align:center"><h1 style="color:#53fc18">${esc(title)}</h1><p>${esc(text)}</p></div>`);
}

async function onGame(ws, req, url) {
  // Railway (and most hosts) put the real client address in X-Forwarded-For.
  const ip = String(req.headers['x-forwarded-for'] ?? req.socket.remoteAddress ?? '').split(',')[0].trim();
  ws.on('error', () => {});
  let ready;
  const joined = new Promise((r) => { ready = r; });
  ws.on('message', async (data) => {
    if (await joined) relay.handleGameMessage(ws, data).catch((e) => console.error('Game message failed:', e.message));
  });
  try {
    const info = await relay.addSocket(ws, url.searchParams.get('channel'), ip);
    ready(true);
    ws.send(JSON.stringify({ type: 'status', state: 'connected', ...info }));
  } catch (e) {
    ready(false);
    ws.send(JSON.stringify({ type: 'error', message: e.message }));
    ws.close(4000, 'rejected');
  }
}

async function onYouTubeGame(ws, req, url) {
  const ip = String(req.headers['x-forwarded-for'] ?? req.socket.remoteAddress ?? '').split(',')[0].trim();
  ws.on('error', () => {});
  try {
    if (!youtube) throw new Error("YouTube isn't set up on this relay.");
    const info = await youtube.addSocket(ws, url.searchParams.get('target'), ip);
    ws.send(JSON.stringify({ type: 'status', state: 'connected', slug: info.video_id }));
  } catch (e) {
    ws.send(JSON.stringify({ type: 'error', message: e.message }));
    ws.close(4000, 'rejected');
  }
}

// App-level heartbeat so games can detect a dead connection.
setInterval(() => {
  const ping = JSON.stringify({ type: 'ping' });
  for (const ws of wss.clients) if (ws.readyState === 1) ws.send(ping);
}, 30_000).unref();

server.listen(PORT, async () => {
  console.log(`Kick relay listening on :${PORT}`);
  try { await relay.adoptExistingSubscriptions(); } catch (e) { console.error('Could not list existing subscriptions:', e.message); }
});
