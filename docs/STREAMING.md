# Stream chat integration

The game reads chat from **Twitch, Kick and YouTube at the same time** and treats all three as
one audience. Everything goes through `StreamHub` (autoload), which hands game code a
platform-neutral `ChatMessage` on the main thread.

Set it up in-game: **Settings & stream connections**, fill in a platform, tick *Enabled*,
press **Save & reconnect**. The status line under each platform shows what's happening.
Settings are saved to `user://settings.cfg` (on Windows:
`%APPDATA%\Godot\app_userdata\CX Racers\settings.cfg`). **The YouTube API key is stored there in
plain text**, so don't share that file or show it on stream.

## What chat can do

| Command | When | Effect |
|---|---|---|
| `1`, `2`, `3`… (also `!1`, `#1`, `!vote 1`, `!v 1`) | Track vote screen | Vote for the next track. One vote per viewer; voting again changes it. |
| `1`, `2`, `3` | During a chaos vote in a race | Vote for a chaos event (oil spill, turbo for everyone, moon gravity, anchor the streamer, ...) |
| `!join` | Any time | Queue up to drive one of the AI karts. Your name shows over the kart. Seats rotate each race. |
| `!boost` | During a race you're driving in | Boost your kart once per race. |

The streamer can press number keys on the vote screen to vote, click a track card to pick it
outright, end the vote early, or add 15 s.

To try it all without going live, use **Settings → Test without a stream**: typing
`alice: 2`, `bob: 2`, `carol: !join` simulates different viewers.

## Twitch

- Needs: just your channel name.
- How: anonymous read-only IRC over WebSocket (`wss://irc-ws.chat.twitch.tv`). No login or
  token, because the game only reads chat.
- File: `scripts/Streaming/TwitchChatSource.cs`

## Kick

- Needs: your channel name. If the automatic lookup fails, also the chatroom ID.
- How: Kick's official public API only delivers chat as **webhooks**, which need a public
  HTTPS server, and a game on your PC isn't one. So the game connects to the Pusher
  WebSocket that kick.com's website has used for chat. That feed is unofficial, and Kick changes it.
- **Known issue (December 2026):** the built-in key `32cbd69e4b950bf97679` / cluster `us2` is
  rejected (`4001: App key ... not in this cluster`). Kick's website no longer hard-codes the
  key. It fetches the chat server details from its own API when the page loads, and may be
  moving off Pusher to a different service ("centrifugo").
  To find the current values in your browser:
  1. Open your channel on kick.com, press F12, go to **Network**, filter by **WS**, reload.
  2. If there is a connection to `wss://ws-<cluster>.pusher.com/app/<key>?...`, copy `<cluster>`
     and `<key>` into **Pusher cluster** and **Pusher key** in Settings, then Save & reconnect.
  3. If there is no `pusher.com` connection (for example only `centrifugo` or `websockets.kick.com`),
     Kick has switched providers and the game needs new connection code. Report what you see.
- Chatroom ID: the game looks it up at `https://kick.com/api/v2/channels/<channel>`. If that's
  blocked, open that URL in your browser, find `"chatroom":{"id": ...}` and paste the number into Settings.
- Official, stable alternative: run a small relay server that subscribes to the
  `chat.message.sent` webhook (Kick Dev → Events) and forwards messages to the game over a
  WebSocket. Implement it as another `IChatSource`.
- File: `scripts/Streaming/KickChatSource.cs`

## YouTube

- Needs: a **YouTube Data API v3 key** and either the live stream's URL/video ID or your
  channel ID (`UC...`).
  1. Google Cloud Console → create a project → enable *YouTube Data API v3*.
  2. Credentials → Create credentials → API key. Restrict it to the YouTube Data API.
  3. Paste it into Settings.
- How: polls `liveChat/messages`. Messages sent before the game connected are skipped so old
  chat can't vote.
- **Quota:** every poll spends API quota (projects get 10,000 units/day by default), and looking
  a stream up by channel ID uses a search call, which costs much more than a video lookup.
  Use the live video URL when you can, and raise *Min seconds between polls* if you run out.
  The game shows "quota used up" when it happens.
- File: `scripts/Streaming/YouTubeChatSource.cs`

## Adding a platform or feature

- New platform: subclass `ChatSourceBase`, implement `RunSessionAsync` (connect, loop, `Emit`
  messages), add a `ChatPlatform` value, and connect it in `StreamHub.ConnectFromSettings`.
  Reconnects with backoff come for free. Throw `ChatConfigException` for problems that retrying
  won't fix.
- New chat command: subscribe to `StreamHub.Instance.ChatReceived` and use
  `ChatCommands.IsCommand(...)` / `ChatCommands.ParseVote(...)`. Unsubscribe in `_ExitTree`.
- New chaos event: add a line to `ChatChaos.Events` (`scripts/Race/ChatChaos.cs`).
- Any timed poll: `VoteSession` (`scripts/Voting/VoteSession.cs`).
