# Art drop-in folder

Put your assets here and the game picks them up automatically, with no code changes.
Anything missing falls back to the built-in placeholder.

| Path | What it replaces |
|---|---|
| `art/karts/kart.tscn` | The kart model used by every racer |
| `art/tracks/<track_id>.tscn` | A whole track (road, scenery, lighting) |
| `art/audio/` | Reserved for engine/music/SFX (not wired up yet) |

See `docs/ART_PIPELINE.md` for the node names each scene needs.
