# Racers and models

The racers in the game come from [`data/racers.json`](../data/racers.json). Add, edit or remove
entries there; no code changes needed. A streamer can also put their own copy at
`user://racers.json` (the game's user data folder), which wins over the built-in one.

```jsonc
{ "id": "sub_sonic", "name": "Sub Sonic", "tagline": "Gifted subs, gifted speed.",
  "color": "0ca678", "speed": 2, "acceleration": -1, "handling": -1,
  "signatureItem": "SubBomb", "modelYaw": 180, "enabled": true }
```

| Field | Meaning |
|---|---|
| `id` | Lower-case, digits and `_`. Also the model file name. |
| `name` | Name tag, standings, chat. |
| `color` | Kart paint (hex). |
| `speed`, `acceleration`, `handling` | Small nudges, -2 to +2 (±4% top speed, ±16% acceleration, ±12% turning). |
| `signatureItem` | 2.5× as likely from item boxes for this racer. Any item name from the README. |
| `modelYaw` | Turn (degrees) so the model faces forward. 180 suits most glTF/Meshy exports. |
| `enabled` | `false` keeps a racer out of races and `!racer` without deleting them. |

Where racers show up:

- **Opponents**: the AI karts are filled with roster racers (Settings → Race → Roster racers as opponents).
- **You**: Settings → Race → Your racer.
- **Viewers**: from level 8, `!racer <name>` in chat. Their name stays on the tag.

## Models (Meshy or anything else)

Put a model at `art/racers/<id>.glb` and the game seats it in the kart, replacing the placeholder
driver. It is scaled to about 1.2 m tall and centred on the seat whatever size it was exported at,
so a Meshy export works as it comes. Open the project in the Godot editor once so it imports the
file.

**Formats:** `.glb`, `.gltf`, `.fbx` or `.obj` all work (also `.tscn`). For `.obj`, copy the
`.mtl` file and the texture images next to it with the same names Meshy gave them, or the model
comes in grey. `.fbx` keeps textures more reliably than `.obj` if you have both.

- **Just a character**: `art/racers/<id>.glb`. **Rig it in Meshy** (the "animate" export): the game
  finds the skeleton and bends it into a driving pose itself (legs forward, hands on the wheel),
  then sits the hips on the seat. An unrigged model is scaled to fit the seat as it is, so a
  standing one pokes out of the kart.
- **Their own kart**: `art/racers/<id>_kart.glb`. Replaces the whole kart and is
  scaled to 2.4 m long. If there is also an `art/racers/<id>.glb` character, it is seated in this
  kart, so a character and a kart can be separate files. A mesh named `Body` gets the racer's paint colour; nodes named `Wheel*`
  spin (names with `Front` also steer).
- **Facing the wrong way?** Change `modelYaw` (try 0, 90 or -90).
- Keep models light: a few thousand triangles per racer is plenty for 12 karts on screen.
  Meshy's "low poly" or remesh option helps.

## Real people

The roster includes real streamers (Ice Poseidon, OnlyUseMeBlade, Ac7ionMan, xQc, Trainwreckstv and the other "Guest streamer" entries) because the game is
made for that community. Using a real person's name or likeness in a game you sell or publish
needs their permission (right of publicity). Get a yes from each streamer before a public
release; until then you can set `"enabled": false` on anyone who hasn't agreed. A short written
OK (a DM or an email) is worth keeping.
