# CX Racers relay (Kick + YouTube)

Kick only delivers chat through webhooks to a public HTTPS server. This small Node.js server
receives them and forwards each channel's chat to the games playing on that channel. It also
reads YouTube live chat with one server-side API key. **One deployment serves every streamer**,
and streamers only type their channel name in the game.

```
Kick ──webhook──▶ POST /kick/webhook ──┐
                                       ├─ relay (signature-checked, routed by channel)
game ◀──websocket── GET /ws?channel=x ─┘
```

- `GET /`: health check (`{"ok":true,"channels":N,"sockets":N}`).
- `GET /ws?channel=<slug>` (WebSocket): sends `status`, `chat`, `error` and `ping` messages as JSON.
- `POST /kick/webhook`: Kick's event webhook. Requests without a valid Kick signature get 401.
- `GET /yt/ws?target=<@handle | stream link | video id | UC… channel id>` (WebSocket): the same
  messages, for that channel's current YouTube live chat.
- `GET /kick/login?key_hash=…` and `GET /kick/callback`: a streamer connects the chat bot (see "Chat bot" below).

It only uses Kick's official public API, with an app access token (client credentials).

## 1. Kick app

On kick.com go to **Settings → Developer**, then create or edit your app:

- Redirect URL: `https://<your relay domain>/kick/callback` (used when a streamer connects the chat bot).
- Scopes: tick the ones for reading user info (`user:read`), writing to the chat feed (`chat:write`) and subscribing to events.
- **Create a BOT for this App**: the bot's announcements are posted under the app's name.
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
3. **Variables**: `KICK_CLIENT_ID`, `KICK_CLIENT_SECRET`, and for the chat bot
   `PUBLIC_URL` (e.g. `https://kick.yourdomain.com`, no trailing slash) and `DATA_DIR=/data`.
4. **Volume** (for the chat bot): right-click the service → **Attach Volume**, mount path `/data`.
   The relay keeps the streamers' bot logins there, encrypted with the client secret. Without a
   volume they're lost on every redeploy and streamers have to press "Connect bot" again.
5. **Settings → Networking → Generate Domain** gives you a `*.up.railway.app` address.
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

## YouTube

Set `YOUTUBE_API_KEY` on Railway: in Google Cloud Console create a project, enable **YouTube Data
API v3**, create an **API key** and restrict it to that API. Without the variable, YouTube via the
relay is off (the health page says `"youtube": "not configured"`).

**Quota is the hard limit.** A Google project gets 10,000 units a day by default (reset at
midnight Pacific), for everyone using the relay together:

| Call | Units | When |
|---|---|---|
| `channels.list` (forHandle) | 1 | streamer enters an @handle |
| `playlistItems.list` + `videos.list` | 2 | find the channel's live video (instead of `search.list`, 100 units) |
| `liveChatMessages.streamList` | 5 | per connection; YouTube closes each after ~10 s |

So one live chat costs about **1,800 units per hour**: the default quota covers roughly 5 hours
of streaming per day across all streamers. To keep within it:

- One stream per live chat, however many games read it; it stops 20 s after the last game leaves.
- Lookups are cached (live: 10 min, not live: 2 min), so retrying games don't cost more.
- `YOUTUBE_DAILY_BUDGET` (default 9500) stops the relay before Google does. When it's used up,
  games show "the shared YouTube quota for today is used up".
- Streamers can put their **own API key** in the game's Settings (YouTube → Own API key). Their
  game then reads chat directly on their own quota and doesn't use the relay at all.

To serve more streamers, ask Google for more quota: Google Cloud Console → YouTube Data API v3 →
Quotas → apply for an increase (the "YouTube API Services - Audit and Quota Extension Form").
It's free, but Google reviews the app against the YouTube API terms first and that can take weeks.

The health page (`GET /`) shows `youtube.units_used` for the current day.

## Chat bot

Streamers who want the bot to post track votes, chaos votes and race results in their Kick chat
press **Connect bot** in the game's Settings:

1. The game opens `https://<relay>/kick/login?key_hash=…` in the browser. The hash is of a random
   secret the game created on first run (`bot_key` in `settings.cfg`). The secret itself
   never leaves the game except over the relay's WebSocket.
2. The relay sends them to Kick's login (OAuth with PKCE, scopes `user:read chat:write`).
3. Kick redirects back to `/kick/callback`. The relay stores the user's tokens for their channel
   together with the key hash, and tells their connected game "bot connected".
4. The game proves it holds the key on every connection (`{"type":"auth","key":…}`), then sends
   `{"type":"say","text":…}`. The relay posts it as the app's bot, at most one message per 1.2 s
   per channel with a backlog of 5. The bot's own messages are not relayed back as chat.
5. **Disconnect** in Settings (`{"type":"unlink"}`) forgets and revokes the tokens. If a token
   can't be refreshed any more (the streamer revoked access on Kick), the relay forgets it too.

Kick only lets a bot post in the channel of the account that approved it, so a stolen key could
at most post the game's announcements in that one channel.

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
