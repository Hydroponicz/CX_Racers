# CX Racers

A 3D arcade kart racer for **Godot 4.7 (.NET / C#)**, built for streaming: chat on
**Twitch, Kick and YouTube** votes on the next track, votes on chaos events mid-race,
and can `!join` to drive the other karts.

All visuals are code-built placeholders until the real art lands (see [`art/`](art/README.md)).

## Running it

1. Install **Godot 4.7.2 .NET** and the **.NET 8 SDK** (or newer).
2. Open `project.godot` in Godot. The first time, click **Build** (top right) or press Alt+B.
3. Press F5.

Controls: WASD/arrows or a gamepad · **Drift**: hold Shift/Space (or a shoulder button) while
turning, then release for a mini-turbo (blue → orange → purple sparks) · **Respawn**: R ·
**Look back**: C · **Pause**: Esc.

## Game loop

Main menu → **track vote** (chat votes, streamer can override) → race (3-2-1-GO, laps, AI,
boost pads, chat chaos votes, viewer karts) → results → back to the track vote.

## Project layout

```
scenes/Main.tscn              Entry scene; Main.cs swaps screens in code
scripts/Core/                 Game (autoload), settings, input map, scene flow
scripts/Streaming/            Twitch / Kick / YouTube chat clients, StreamHub (autoload), parsers
scripts/Voting/               VoteSession: timed polls, one vote per viewer
scripts/Tracks/               Track definitions + procedural track builder
scripts/Race/                 Kart physics, AI, camera, race rules, HUD, chat chaos
scripts/UI/                   Menus, settings, track vote screen
art/                          Drop-in art (replaces placeholders automatically)
docs/STREAMING.md             How each platform connects, chat commands, quotas
docs/ART_PIPELINE.md          What your kart and track scenes need to contain
tests/CXRacers.Tests/         Unit tests for chat parsing and voting (no Godot needed)
server/kick-relay/            Node.js server that turns Kick chat webhooks into a WebSocket feed
```

Most of the game is built in code rather than in `.tscn` files, so it works with no art at all.
When your art arrives, scenes in `art/` take over (see the art pipeline doc).

## Tests

```bash
dotnet test tests/CXRacers.Tests
```

## Tuning

- Kart feel: constants at the top of `scripts/Race/Kart.cs` (top speed, acceleration, turn rate, drift).
- AI: `scripts/Race/KartControllers.cs`; skill spread and rubber-banding in `RaceManager.UpdateModifiers`.
- Tracks: control points in `scripts/Tracks/TrackLibrary.cs`. Keep corners wider than about 12 m radius.
