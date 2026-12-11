# CX Racers

A 3D arcade kart racer for **Godot 4.7 (.NET / C#)**, built for streaming: chat on
**Twitch, Kick and YouTube** votes on the next track, votes on chaos events mid-race,
and can `!join` to drive the other karts.

All visuals are code-built placeholders until the real art lands (see [`art/`](art/README.md)).

## Running it

1. Install **Godot 4.7.2 .NET** and the **.NET 8 SDK** (or newer).
2. Open `project.godot` in Godot. The first time, click **Build** (top right) or press Alt+B.
3. Press F5.

| Action | Keyboard | Controller (Xbox / PlayStation) |
|---|---|---|
| Accelerate | W / ↑ | A / RT (Cross / R2) |
| Brake & reverse | S / ↓ | B / LT (Circle / L2) |
| Steer | A D / ← → | Left stick / D-pad |
| Hop & drift | Shift / Space | RB (R1) |
| Use item | E / Ctrl / Enter | X / LB (Square / L1) |
| Look back | C | Y (Triangle) |
| Respawn | R | Back / Select |
| Pause | Esc | Start |

**Drifting:** tap hop, and hold it while steering as you land to start a drift. The kart swings
out and slides; steer *into* the turn to tighten the line and charge faster, *out* to widen it.
Sparks go **blue → orange → purple**, each with a chime and a rumble; let go for a mini-turbo
(longer and faster the hotter the sparks). **Tricks:** tap hop in the air after a ramp, land it
for a boost.

### Items

Drive through the floating **?** boxes to spin for an item. Karts near the back get the comeback items.

| Item | What it does |
|---|---|
| Nitro / Triple Nitro | Speed boost (one or three) |
| Oil Drop | Drops a slick behind you that spins people out |
| Hype Rocket | Follows the track to the kart one place ahead and blows up |
| Mod Shield | Blocks the next hit, oil slick or lag spike for 10 s |
| Ban Hammer | Flies over everyone and smashes the leader |
| Lag Spike | Everyone ahead of you stutters and slows down for a moment |
| Donation Train | Long boost; you can't be hit, and you knock karts aside |
| Ad Break | Everyone else slows down while "the ad plays" |
| Sub Bomb | Lobbed about 30 m ahead; explodes where it lands |
| Emote Spam | Three slippery puddles with a random emote floating over each (images in `art/emotes/`) |

Items can be turned off in Settings → Race.

## Tracks

| Track | Length | Hazards |
|---|---|---|
| Sunset Speedway | 0.85 km | — |
| Pine Hills | 0.85 km | — |
| Harbor Hairpins | 1.1 km | — |
| Crater Loop | 1.0 km | — |
| Neon Serpent | 1.2 km | — |
| Live Studio | 0.85 km | — |
| Railyard Run | 2.3 km | Two level crossings |
| Canyon Express | 2.8 km | Three rock falls, a level crossing |
| Volcano Vents (night) | 2.0 km | Four pairs of steam vents, a rock fall |
| Demolition Downtown | 2.7 km | Three wrecking balls, a burst water main |
| Timberline Rally | 2.7 km | Two rock falls, a hot spring, a level crossing |

The long tracks run fewer laps than the Laps setting (3 laps becomes 2 on a 2–3 km track), so
every race takes about the same time.

**Hazards** all warn you first:
- **Level crossing:** lights flash, the bell rings and the gates drop about 3.5 s before a freight
  train rolls out of its shed. Get caught on the rails and you're spun out and knocked back. AI
  drivers wait at the gates; you don't have to.
- **Rock fall:** the cliff rumbles and puffs dust, then a boulder bounces over the wall and rolls
  across the road.
- **Steam vent / geyser:** a glowing grate in the road hisses, then blasts a column of steam that
  throws you high into the air (you can trick off it). Vents come in pairs, one each side, taking turns.
- **Wrecking ball:** swings across the road under a crane gantry. Time your run through the gap.

Hazards are a list on each track in `scripts/Tracks/TrackLibrary.cs`
(`Hazards = [new(HazardKind.TrainCrossing, 0.1f)]`, position as a fraction of the lap). Ramps and
item boxes keep clear of them automatically. After changing a layout, run
`godot --headless --path . -- --check-tracks`: it checks every track for overlapping sections,
corners tighter than the road, and hazards with no room.

## Game loop

Main menu → **track vote** (chat votes, streamer can override) → race (3-2-1-GO, laps, AI,
boost pads, ramps, item boxes, chat chaos votes, viewer karts) → results → back to the track vote.

### Picking your racer

Main menu → **Your racer** opens a racer select screen: a spinning preview of each racer's kart and
driver, their stats and signature item. Pick one and you drive it (under your own name).

### Auto mode (AFK)

Main menu → **Auto mode** lets races run by themselves while you're away. Every seat is an AI or a
viewer kart (`!join`), and a director camera cuts between the most exciting karts: viewers, the
leader, close battles, crashes, big air. Now and then it cuts to a trackside camera. The loop
(vote → race → results → vote) never waits for you. Chaos events that target the streamer are
skipped. Press Esc → Quit, or Back on the track vote, to stop auto mode. Dev flag: `-- --auto`.

## Project layout

```
scenes/Main.tscn              Entry scene; Main.cs swaps screens in code
scripts/Core/                 Game (autoload), settings, input map, scene flow
scripts/Streaming/            Twitch / Kick / YouTube chat clients, StreamHub (autoload), parsers
scripts/Voting/               VoteSession: timed polls, one vote per viewer
scripts/Tracks/               Track definitions + procedural track builder
scripts/Tracks/Hazards/       Level crossings, rock falls, steam vents, wrecking balls
scripts/Race/                 Kart physics, AI, camera, race rules, HUD, chat chaos
scripts/Race/Items/           Item boxes, items, rockets/hammers/bombs, explosions
scripts/Audio/                Sound effects, all synthesized in code
scripts/Progression/          Viewer levels, XP and unlocks
scripts/Roster/               Racer roster loader (data/racers.json)
scripts/UI/                   Menus, settings, track vote screen
data/racers.json              The racers: names, colours, stats, signature items
art/                          Drop-in art (replaces placeholders automatically)
docs/STREAMING.md             How each platform connects, chat commands, viewer levels
docs/RACERS.md                Adding racers and their (Meshy) models
docs/ART_PIPELINE.md          What your kart and track scenes need to contain
tests/CXRacers.Tests/         Unit tests for chat, voting, items, sounds, levels, roster (no Godot needed)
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
