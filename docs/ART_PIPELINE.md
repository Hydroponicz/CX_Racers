# Art pipeline

All visuals in the repo right now are placeholders built from code (boxes, cylinders, generated
road meshes). Drop your own scenes into `art/` and they replace the placeholders. Import models
as `.glb`/`.gltf`, then make an inherited scene (or a new scene that instances the model) and
save it at the path below.

## Kart: `res://art/karts/kart.tscn`

- Root: any `Node3D`. Origin at ground level between the wheels. **-Z is forward**, +Y is up.
- Scale: about 1.4 m wide, 2.2 m long. The collision capsule is fixed in code (`Kart.cs`).
- Optional nodes the game looks for:
  - `Wheel*` (any `Node3D` whose name starts with "Wheel"): spun around X by speed.
    Names containing `Front` (e.g. `WheelFrontLeft`) are also steered around Y.
    Put the wheel mesh under a pivot node at the wheel centre.
  - `Body` (`MeshInstance3D`): tinted with each racer's colour so karts can be told apart.
- Boost flames and drift sparks are added by code on top of your model.

## Track: `res://art/tracks/<id>.tscn`

Track ids: `sunset_speedway`, `pine_hills`, `harbor_hairpins`, `crater_loop`, `neon_serpent`
(see `scripts/Tracks/TrackLibrary.cs`; add new entries there for brand new tracks).

- Root: any `Node3D`, which gets your road, walls and scenery **with collision**
  (`StaticBody3D` on physics layer 1 "Track").
- **Required:** a `Path3D` named `RacingLine` that follows the middle of the road as a closed
  loop, in the direction of travel. It is used for AI steering, lap counting, positions and
  respawns. Point 0 is the start/finish line; karts are gridded behind it.
- Optional: a `WorldEnvironment` node. If there isn't one, the track's sky, sun and fog from
  `TrackDefinition` are used.
- Boost pads from `TrackDefinition.BoostPads` are still placed along `RacingLine`, and a
  ground plane is added at y = -0.1 as a safety net.
- Keep the road at least as wide as the definition's `Width` (default 14 m) and avoid corners
  tighter than about 12 m radius on the racing line, or the AI will struggle.

## UI

All UI is built in code with `scripts/UI/UiKit.cs`. To restyle everything at once, replace
`UiKit.Theme` with a `.tres` Theme you made in the editor (`GD.Load<Theme>("res://art/ui/theme.tres")`).
