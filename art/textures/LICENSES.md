# Texture sources

All textures here are **CC0 (public domain)** from [Poly Haven](https://polyhaven.com/license):
free for commercial use, no credit required. 1k JPG maps: albedo, normal (OpenGL), roughness.

| Folder | Poly Haven asset | Used for |
|---|---|---|
| `road/` | [asphalt_track](https://polyhaven.com/a/asphalt_track) | every road (tinted per track) |
| `desert/` | [dry_ground_rocks](https://polyhaven.com/a/dry_ground_rocks) | Sunset Speedway ground |
| `grass/` | [leafy_grass](https://polyhaven.com/a/leafy_grass) | Pine Hills ground |
| `rocky/` | [coast_sand_04](https://polyhaven.com/a/coast_sand_04) | Crater Loop ground |
| `concrete/` | [concrete_slab_wall](https://polyhaven.com/a/concrete_slab_wall) | walls, kerbs, ramps |

Delete a folder and the game falls back to its procedural texture. A track uses a ground folder
through `GroundTexture` in `scripts/Tracks/TrackLibrary.cs`.
