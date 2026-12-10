# CX Racers Kick relay

Kick only delivers chat through webhooks to a public HTTPS server. This small Node.js server
receives them and forwards each channel's chat to the games playing on that channel. **One
deployment serves every streamer**, and streamers only type their channel name in the game.

```
Kick ──webhook──▶ POST /kick/webhook ──┐
                                       ├─ relay (signature-checked, routed by channel)
game ◀──websocket── GET /ws?channel=x ─┘
```

- `GET /`: health check (`{"ok":true,"channels":N,"sockets":N}`).
- `GET /ws?channel=<slug>` (WebSocket): sends `status`, `chat`, `error` and `ping` messages as JSON.
- `POST /kick/webhook`: Kick's event webhook. Requests without a valid Kick signature get 401.

It only uses Kick's official public API, with an app access token (client credentials).

## 1. Kick app

On kick.com go to **Settings → Developer**, then create or edit your app:

- Redirect URL: anything, for example `https://docs.kick.com`. It isn't used.
- Scopes: tick **Subscribe to events**.
- **Enable webhooks** and set the webhook URL to `https://<your relay domain>/kick/webhook`.
  Do this only after step 2 works: Kick drops subscriptions whose webhook keeps failing.
- Copy the **Client ID** and **Client Secret**. The secret goes only into the server's
  environment variables. Never put it in the game, the repo, chat or on stream.

## 2. Deploy on Railway

1. Railway dashboard → **New → GitHub Repo** → pick this repository.
2. In the service's **Settings**:
   - **Root Directory**: `server/kick-relay`
   - **Healthcheck Path**: `/` (optional)
   - Railway detects Node and runs `npm start`. It sets `PORT` itself.
3. **Variables**: `KICK_CLIENT_ID` and `KICK_CLIENT_SECRET`.
4. **Settings → Networking → Generate Domain** gives you a `*.up.railway.app` address.
   Open it in a browser and you should see `{"ok":true,...}`.

Keep it to **one instance** (no horizontal scaling): each game socket and its channel
subscription live in that process's memory.

Optional variables: `MAX_CHANNELS` (default 900) and `RELEASE_AFTER_MS` (default 600000).

## 3. Custom domain (Namecheap)

1. Railway → service → **Settings → Networking → Custom Domain** → enter e.g. `kick.yourdomain.com`.
   Railway shows a CNAME target, and sometimes also a TXT verification record.
2. Namecheap → **Domain List → Manage → Advanced DNS → Add New Record**:
   - Type **CNAME**, Host `kick`, Value = the target Railway showed, TTL Automatic.
   - Add the TXT record too if Railway asked for one.
3. Wait for Railway to show the domain as verified (minutes, sometimes up to an hour). It
   issues the HTTPS certificate itself.
4. Put `https://kick.yourdomain.com/kick/webhook` into the Kick app (step 1) and enable webhooks.

## 4. Game

The game has the official relays built in (`DefaultKickRelayUrls` in `scripts/Core/GameSettings.cs`):
`https://kick.hydroponicz.wtf` first, then `https://cxracers-production.up.railway.app` if the
first can't be reached. Streamers only tick Enabled and enter their channel name.
**Relay (advanced)** in Settings overrides this, for anyone running their own relay; leave it blank otherwise.

## Limits and safety

- Kick allows an unverified app 1,000 `chat.message.sent` subscriptions (10,000 after
  verification; email developers@kick.com). The relay subscribes only while a game is
  connected and unsubscribes about 10 minutes after the last one leaves. On restart it
  takes over existing subscriptions and releases them unless a game reconnects.
- Per IP: up to 10 sockets. Per channel: up to 5 games.
- Webhooks are verified with Kick's public key, which the relay fetches from the API and
  refreshes when Kick rotates it. Webhooks older than 10 minutes and repeated deliveries are dropped.

## Local development

```bash
npm install
npm test
KICK_CLIENT_ID=... KICK_CLIENT_SECRET=... npm start
```

Kick can't reach `localhost`, so real chat only arrives once the relay is deployed. For
local tests, `KICK_API_BASE` / `KICK_ID_BASE` point the relay at a mock Kick API.
