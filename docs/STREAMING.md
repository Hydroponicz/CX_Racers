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
| `boost` (also `!boost`, `Boost!`) | During a race you're driving in | Speed boost for your kart. Then wait for the cooldown (Settings → Viewer boost every, default 20 s; 0 = once per race). Messages during the cooldown are ignored. |
| `!level` (also `!lvl`, `!rank`, `!xp`) | Any time | Your level, XP, record and next unlock. The bot answers in chat (at most once per 30 s per viewer). |
| `!top` | Any time | The top 5 viewers by XP (once a minute). |
| `!color red` (or `!color #ff8800`) | Lv 2+ | Your kart's paint colour, kept between streams. |
| `!racer` / `!racer ice poseidon` | Lv 8+ to pick | Lists the roster; from Lv 8, drive as that racer (their kart, stats and signature item, your name). |

## Auto mode (AFK)

Pick **Auto mode** on the main menu and the game runs itself: track votes close on their timer,
races start, the director camera follows the action (viewer karts get priority) and results roll
straight into the next vote. The bot announces it once, so chat knows to `!join`. A bar at the
bottom of the screen shows who's on camera and rotates tips about the chat commands.

## Viewer levels

Every viewer has a level that carries over between streams (saved in `viewers.json` in the game's
user data folder, next to `settings.cfg`). XP comes from:

| Doing | XP |
|---|---|
| Chatting | 2 (at most once a minute) |
| Voting for a track / in a chaos vote | 5 / 3 (once per vote) |
| Racing in a kart | 15, plus 4 per kart beaten, +20 for a podium, +40 for a win |

Levels need 60, 180, 360, 600 … XP (30 × L × (L − 1)). Unlocks:

| Level | Unlock |
|---|---|
| 2 | `!color` kart paint |
| 3 | Level shown on your name tag |
| 4 | Start every race holding a Nitro |
| 6 | `boost` recharges 25% faster |
| 8 | `!racer`: drive as a roster racer |
| 10 | Gold name tag |
| 12 | Start every race holding a Mod Shield |

Titles: Rookie, Regular (Lv 5), Veteran (10), Pro (15), Legend (20). Level-ups are announced on
screen and, with the Kick bot connected, in chat. The XP each driver earned shows on the results
screen. Tuning lives in `scripts/Progression/ViewerProfiles.cs`.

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

- Needs: only your channel name. The game connects to the official relay
  (`kick.hydroponicz.wtf`, falling back to `cxracers-production.up.railway.app`).
  **Relay (advanced)** in Settings is only for people running their own relay; leave it blank.
- How: Kick's official API only delivers chat as **webhooks** to a public HTTPS server. The
  **Kick relay** (`server/kick-relay/`) is that server. One relay serves every streamer:
  1. The game opens `wss://<relay>/ws?channel=<name>`.
  2. The relay looks the channel up with Kick's API and subscribes its Kick app to that
     channel's `chat.message.sent` events (Kick lets an app subscribe to any public channel).
  3. Kick sends each chat message to the relay. The relay checks Kick's signature and
     forwards the message to every game connected for that channel.
  4. About 10 minutes after the last game for a channel disconnects, the relay unsubscribes.
- Streamers don't log in to Kick or enter any key in the game. The Kick app's client
  secret lives only on the relay server.
- Limits: Kick allows an unverified app 1,000 chat subscriptions at once (10,000 once
  verified). Only channels that are playing count, because idle ones are released.
- **Chat bot (optional):** press **Connect bot** in Settings → Kick and approve on Kick. The
  game then posts track votes, chaos votes and race results in your Kick chat, under the app's
  bot name. Untick **Bot posts votes & results** to pause it; **Disconnect** removes it. The
  status line shows "bot posts as CX Racers (…)" when it's active. The bot key in
  `settings.cfg` links this game to the bot, so don't share that file.
- Status messages: "Kick channel 'x' was not found" means the name is wrong. A connection
  timeout means the relay is down or the URL is wrong (check `https://<relay>/` in a browser).
- Files: `scripts/Streaming/KickChatSource.cs` (game side) and `server/kick-relay/` (server; see
  its README for deployment).
- History: the game used to read Kick's unofficial Pusher feed. Kick shut that down in
  December 2026 (error 4001); its website now uses a token-protected service that third
  parties shouldn't use.

## YouTube

- Needs: only your channel (`@yourhandle`) or your live stream link. Go live first.
- How: the official CX Racers relay reads YouTube live chat with its own API key
  (`liveChatMessages.streamList`) and forwards it to the game, so streamers don't need a Google
  account or key. File: `scripts/Streaming/YouTubeRelaySource.cs`.
- Finding the stream from an @handle uses the channel's uploads list. If your stream is
  **unlisted** it isn't there: paste the stream link instead.
- **Shared quota:** YouTube gives the relay a fixed daily API quota (about 5 hours of live chat
  per day for everyone, until Google grants more; see `server/kick-relay/README.md`). If the
  status says the shared quota is used up, add your own key:
- **Own API key (advanced):** with a key in Settings, the game reads chat directly on your own
  quota (`scripts/Streaming/YouTubeChatSource.cs`) and the relay isn't used. Get one in Google
  Cloud Console: create a project, enable "YouTube Data API v3", create an API key. With your own
  key, enter the stream link or channel ID (UC...); @handles need the relay. Each poll costs 5
  units of your 10,000 a day, so "seconds between polls" sets how long a day's stream lasts.
  **The key is stored in plain text in settings.cfg**, so don't show that file on stream.
- Members show as subscribers, the channel owner as broadcaster, moderators as moderators.

## Adding a platform or feature

- New platform: subclass `ChatSourceBase`, implement `RunSessionAsync` (connect, loop, `Emit`
  messages), add a `ChatPlatform` value, and connect it in `StreamHub.ConnectFromSettings`.
  Reconnects with backoff come for free. Throw `ChatConfigException` for problems that retrying
  won't fix.
- New chat command: subscribe to `StreamHub.Instance.ChatReceived` and use
  `ChatCommands.IsCommand(...)` / `ChatCommands.ParseVote(...)`. Unsubscribe in `_ExitTree`.
- New chaos event: add a line to `ChatChaos.Events` (`scripts/Race/ChatChaos.cs`).
- Any timed poll: `VoteSession` (`scripts/Voting/VoteSession.cs`).
