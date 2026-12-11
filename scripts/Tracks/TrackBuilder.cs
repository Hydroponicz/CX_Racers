using System;
using System.Collections.Generic;
using CXRacers.Race;
using CXRacers.Race.Items;
using CXRacers.Tracks.Hazards;
using Godot;

namespace CXRacers.Tracks;

/// <summary>
/// Builds a playable track: the racing line curve (used for AI, lap progress and respawns),
/// and, for placeholder tracks, the road, kerbs, walls, start gantry, scenery and lighting.
/// </summary>
public partial class TrackBuilder : Node3D
{
    public const uint TrackLayer = 1;
    public const float KerbWidth = 1.2f;
    private const float SampleStep = 2f;

    public TrackDefinition Definition { get; private set; }
    public Curve3D Curve { get; private set; }
    public float Length { get; private set; }
    public float HalfWidth => Definition.Width / 2f;

    /// <summary>Height of the ground plane: just below the lowest point of the road (splines can dip below their control points).</summary>
    public float GroundY { get; private set; } = -0.1f;

    /// <summary>Distance from the centre line to the inside face of the walls.</summary>
    public float WallOffset => HalfWidth + KerbWidth;

    /// <summary>Boost pad trigger areas, so the race can hook them up.</summary>
    public List<Area3D> BoostPads { get; } = new();
    public List<ItemBox> ItemBoxes { get; } = new();
    /// <summary>Launch triggers at the lip of each ramp.</summary>
    public List<Area3D> RampLips { get; } = new();
    /// <summary>Lap offsets (metres) of the ramps, for the AI.</summary>
    public List<float> RampOffsets { get; } = new();
    /// <summary>Trains, boulders, geysers and wrecking balls.</summary>
    public List<Hazard> Hazards { get; } = new();

    public void Build(TrackDefinition def)
    {
        Definition = def;
        Name = "Track_" + def.Id;

        bool usedArt = TryBuildFromArt(def);
        if (!usedArt)
        {
            Curve = MakeCurve(def.Points);
            Length = Curve.GetBakedLength();
            ComputeGroundY();
            BuildHazards();
            BuildRoad();
            BuildStartLine();
            BuildScenery();
        }
        if (usedArt) BuildHazards();
        BuildGround();
        BuildBoostPads();
        BuildRamps();
        BuildItemBoxes();
        if (FindChild("WorldEnvironment", true, false) == null) BuildEnvironment();
    }

    // ------------------------------------------------------------------ racing line

    /// <summary>A transform on the racing line: -Z points along the track, X to the right.</summary>
    public Transform3D GetFrame(float offset, float lateral = 0f, float lift = 0f)
    {
        offset = Mathf.PosMod(offset, Length);
        var p = Curve.SampleBaked(offset, true);
        var ahead = Curve.SampleBaked(Mathf.PosMod(offset + 1.5f, Length), true);
        var behind = Curve.SampleBaked(Mathf.PosMod(offset - 1.5f, Length), true);
        var fwd = (ahead - behind).Normalized();
        var right = fwd.Cross(Vector3.Up).Normalized();
        var up = right.Cross(fwd).Normalized();
        return new Transform3D(new Basis(right, up, -fwd), p + right * lateral + up * lift);
    }

    public float GetClosestOffset(Vector3 globalPosition) => Curve.GetClosestOffset(ToLocal(globalPosition));

    private void ComputeGroundY()
    {
        float minY = float.MaxValue;
        foreach (var p in Curve.GetBakedPoints()) minY = Mathf.Min(minY, p.Y);
        GroundY = Mathf.Min(-0.1f, minY - 0.3f);
    }

    public static Curve3D MakeCurve(Vector3[] pts)
    {
        // Bezier handles of (next - prev) / 6 make the curve a uniform Catmull-Rom spline through every point.
        var curve = new Curve3D { BakeInterval = 0.5f };
        int n = pts.Length;
        for (int i = 0; i <= n; i++)
        {
            var p = pts[i % n];
            var tangent = (pts[(i + 1) % n] - pts[(i - 1 + n) % n]) / 6f;
            curve.AddPoint(p, -tangent, tangent);
        }
        return curve;
    }

    private bool TryBuildFromArt(TrackDefinition def)
    {
        if (!ResourceLoader.Exists(def.ArtScenePath)) return false;
        var scene = GD.Load<PackedScene>(def.ArtScenePath);
        var root = scene?.Instantiate<Node3D>();
        if (root == null) return false;
        AddChild(root);

        if (root.FindChild("RacingLine", true, false) is not Path3D path || path.Curve == null || path.Curve.PointCount < 3)
        {
            GD.PushError($"{def.ArtScenePath} needs a Path3D named 'RacingLine' (closed loop). Falling back to the placeholder track.");
            root.QueueFree();
            return false;
        }

        // Copy the path into track space so its transform doesn't matter.
        var xf = GetRelativeTransform(root, path);
        Curve = new Curve3D { BakeInterval = 0.5f };
        for (int i = 0; i < path.Curve.PointCount; i++)
        {
            Curve.AddPoint(xf * path.Curve.GetPointPosition(i),
                xf.Basis * path.Curve.GetPointIn(i), xf.Basis * path.Curve.GetPointOut(i));
        }
        if (Curve.GetPointPosition(0).DistanceTo(Curve.GetPointPosition(Curve.PointCount - 1)) > 0.5f)
            Curve.AddPoint(Curve.GetPointPosition(0), Curve.GetPointIn(0), Curve.GetPointOut(0));
        Length = Curve.GetBakedLength();
        ComputeGroundY();
        return true;
    }

    private static Transform3D GetRelativeTransform(Node3D root, Node3D node)
    {
        var t = Transform3D.Identity;
        for (Node n = node; n != null && n != root.GetParent(); n = n.GetParent())
            if (n is Node3D n3) t = n3.Transform * t;
        return t;
    }

    // ------------------------------------------------------------------ geometry

    private struct Sample
    {
        public Vector3 Pos, Right, Up;
    }

    private List<Sample> SampleCurve(out int count, out float step)
    {
        count = Mathf.Max(16, Mathf.CeilToInt(Length / SampleStep));
        step = Length / count;
        var samples = new List<Sample>(count);
        for (int i = 0; i < count; i++)
        {
            var f = GetFrame(i * step);
            samples.Add(new Sample { Pos = f.Origin, Right = f.Basis.X, Up = f.Basis.Y });
        }
        return samples;
    }

    private void BuildRoad()
    {
        var s = SampleCurve(out int n, out float step);
        float hw = HalfWidth, wall = WallOffset;
        const float wallHeight = 1.1f, wallThickness = 0.8f;
        float groundY = GroundY;

        var road = new SurfaceTool();
        road.Begin(Mesh.PrimitiveType.Triangles);
        var marks = new SurfaceTool(); // kerbs + centre dashes, vertex coloured
        marks.Begin(Mesh.PrimitiveType.Triangles);
        var walls = new SurfaceTool();
        walls.Begin(Mesh.PrimitiveType.Triangles);

        var roadCollision = new List<Vector3>();
        var wallCollision = new List<Vector3>();

        var kerbA = new Color("e03131");
        var kerbB = new Color("f8f9fa");
        var wallA = Definition.WallColor;
        var wallB = Definition.WallColor.Darkened(0.35f);
        var lift = Vector3.Up * 0.02f;

        for (int i = 0; i < n; i++)
        {
            var a = s[i];
            var b = s[(i + 1) % n];
            float v0 = i * step / Definition.Width, v1 = (i + 1) * step / Definition.Width;

            // Road surface.
            Quad(road, a.Pos - a.Right * hw, b.Pos - b.Right * hw, b.Pos + b.Right * hw, a.Pos + a.Right * hw,
                new Vector2(0, v0), new Vector2(0, v1), new Vector2(1, v1), new Vector2(1, v0), a.Up);
            // Collision covers road + kerbs right up to the walls.
            AddQuadTris(roadCollision, a.Pos - a.Right * wall, b.Pos - b.Right * wall, b.Pos + b.Right * wall, a.Pos + a.Right * wall);

            // Kerbs.
            var kerb = (i / 2) % 2 == 0 ? kerbA : kerbB;
            ColorQuad(marks, a.Pos - a.Right * wall + lift, b.Pos - b.Right * wall + lift, b.Pos - b.Right * hw + lift, a.Pos - a.Right * hw + lift, kerb, a.Up);
            ColorQuad(marks, a.Pos + a.Right * hw + lift, b.Pos + b.Right * hw + lift, b.Pos + b.Right * wall + lift, a.Pos + a.Right * wall + lift, kerb, a.Up);

            // Centre dashes.
            if (i % 4 < 2)
            {
                var dash = Definition.Night ? Definition.SceneryColor : new Color(1, 1, 1, 1);
                ColorQuad(marks, a.Pos - a.Right * 0.15f + lift, b.Pos - b.Right * 0.15f + lift, b.Pos + b.Right * 0.15f + lift, a.Pos + a.Right * 0.15f + lift, dash, a.Up);
            }

            // Walls on both sides: inner face, top, and an outer skirt down to the ground (embankment look).
            // At a level crossing the wall is left open so the train can pass; the collision stays.
            var wc = (i / 3) % 2 == 0 ? wallA : wallB;
            bool gap = InWallGap((i + 0.5f) * step);
            foreach (float side in new[] { -1f, 1f })
            {
                var ia = a.Pos + a.Right * wall * side;
                var ib = b.Pos + b.Right * wall * side;
                var oa = a.Pos + a.Right * (wall + wallThickness) * side;
                var ob = b.Pos + b.Right * (wall + wallThickness) * side;
                var up = Vector3.Up * wallHeight;
                var down = Vector3.Up * -0.3f;

                AddQuadTris(wallCollision, ia + down, ib + down, ib + up * 1.8f, ia + up * 1.8f);
                if (gap) continue;
                ColorQuad(walls, ia + down, ib + down, ib + up, ia + up, wc, -a.Right * side);
                ColorQuad(walls, ia + up, ib + up, ob + up, oa + up, wc.Lightened(0.15f), Vector3.Up);
                var ga = new Vector3(oa.X, Mathf.Min(groundY, oa.Y - 0.3f), oa.Z);
                var gb = new Vector3(ob.X, Mathf.Min(groundY, ob.Y - 0.3f), ob.Z);
                ColorQuad(walls, oa + up, ob + up, gb, ga, wc.Darkened(0.5f), a.Right * side);
            }
        }

        var roadMat = TrackLook.Road(Definition);
        var colorMat = TrackLook.Painted(0.7f);
        var wallMat = TrackLook.Painted(0.8f);
        if (Definition.Night)
        {
            wallMat.EmissionEnabled = true;
            wallMat.Emission = Definition.WallColor;
            wallMat.EmissionEnergyMultiplier = 0.6f;
        }

        AddMesh("Road", road, roadMat);
        AddMesh("Markings", marks, colorMat);
        AddMesh("Walls", walls, wallMat);
        AddStaticCollision("RoadCollision", roadCollision);
        AddStaticCollision("WallCollision", wallCollision);
    }

    private void BuildStartLine()
    {
        var f = GetFrame(0f);
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        const int cols = 10, rows = 2;
        float w = HalfWidth * 2 / cols, depth = 1.2f;
        var up = f.Basis.Y * 0.03f;
        for (int c = 0; c < cols; c++)
        for (int r = 0; r < rows; r++)
        {
            var o = f.Origin - f.Basis.X * HalfWidth + f.Basis.X * (c * w) + f.Basis.Z * (r * depth - depth) + up;
            var col = (c + r) % 2 == 0 ? Colors.White : new Color("111111");
            ColorQuad(st, o, o + f.Basis.Z * depth, o + f.Basis.Z * depth + f.Basis.X * w, o + f.Basis.X * w, col, f.Basis.Y);
        }
        AddMesh("StartLine", st, new StandardMaterial3D { VertexColorUseAsAlbedo = true, CullMode = BaseMaterial3D.CullModeEnum.Disabled });

        // Gantry over the line.
        var gantry = new Node3D { Name = "StartGantry", Transform = f };
        AddChild(gantry);
        var mat = new StandardMaterial3D { AlbedoColor = new Color("222831"), Metallic = 0.4f, Roughness = 0.5f };
        float span = WallOffset + 1.2f;
        foreach (float side in new[] { -1f, 1f })
            gantry.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.6f, 7f, 0.6f), Material = mat }, Position = new Vector3(side * span, 3.5f, 0) });
        gantry.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(span * 2 + 0.6f, 1.4f, 0.5f), Material = mat }, Position = new Vector3(0, 6.6f, 0) });
        foreach (float facing in new[] { 0f, Mathf.Pi })
        {
            gantry.AddChild(new Label3D
            {
                Text = "CX RACERS",
                FontSize = 160,
                PixelSize = 0.01f,
                Modulate = new Color("ffd43b"),
                OutlineSize = 0,
                Position = new Vector3(0, 6.6f, facing == 0 ? 0.3f : -0.3f),
                Rotation = new Vector3(0, facing, 0),
            });
        }
    }

    private void BuildGround()
    {
        var ground = new StaticBody3D { Name = "Ground", CollisionLayer = TrackLayer, CollisionMask = 0 };
        ground.AddChild(new CollisionShape3D { Shape = new WorldBoundaryShape3D { Plane = new Plane(Vector3.Up, GroundY) } });
        ground.AddChild(new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = new Vector2(4000, 4000), Material = TrackLook.Ground(Definition) },
            Position = new Vector3(0, GroundY, 0),
        });
        AddChild(ground);
    }

    private void BuildBoostPads()
    {
        var mat = new StandardMaterial3D
        {
            AlbedoColor = new Color("ff9f1c"),
            EmissionEnabled = true,
            Emission = new Color("ff7b00"),
            EmissionEnergyMultiplier = 1.5f,
        };
        int idx = 0;
        foreach (float frac in Definition.BoostPads)
        {
            float lateral = (idx++ % 3 - 1) * HalfWidth * 0.45f;
            var pad = new Area3D
            {
                Name = $"BoostPad{idx}",
                Transform = GetFrame(frac * Length, lateral, 0.05f),
                CollisionLayer = 0,
                CollisionMask = 2, // karts
                Monitorable = false,
            };
            pad.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(4, 2, 5) }, Position = new Vector3(0, 1, 0) });
            pad.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(4, 0.06f, 5), Material = mat } });
            pad.AddChild(new Label3D
            {
                Text = "^^^",
                FontSize = 200,
                PixelSize = 0.01f,
                Modulate = new Color("fff3bf"),
                Rotation = new Vector3(-Mathf.Pi / 2, 0, 0),
                Position = new Vector3(0, 0.05f, 0),
            });
            AddChild(pad);
            BoostPads.Add(pad);
        }
    }

    // ------------------------------------------------------------------ ramps & item boxes

    /// <summary>How much the track turns (radians) over ±<paramref name="span"/> metres around an offset.</summary>
    public float TurnAround(float offset, float span = 30f)
    {
        float total = 0;
        var prev = -GetFrame(offset - span).Basis.Z;
        for (float d = -span + 5f; d <= span; d += 5f)
        {
            var dir = -GetFrame(offset + d).Basis.Z;
            total += Mathf.Abs(new Vector2(prev.X, prev.Z).AngleTo(new Vector2(dir.X, dir.Z)));
            prev = dir;
        }
        return total;
    }

    private bool NearAny(float offset, IEnumerable<float> others, float distance)
    {
        foreach (float o in others)
        {
            float d = Mathf.Abs(Mathf.PosMod(offset - o + Length / 2, Length) - Length / 2);
            if (d < distance) return true;
        }
        return false;
    }

    // ------------------------------------------------------------------ hazards

    private void BuildHazards()
    {
        int i = 0;
        foreach (var spec in Definition.Hazards)
        {
            var hazard = Hazard.Create(spec, this, Mathf.PosMod(spec.At, 1f) * Length, i++);
            AddChild(hazard);
            Hazards.Add(hazard);
        }
    }

    /// <summary>True if <paramref name="offset"/> is within a hazard's reach (plus <paramref name="margin"/>).</summary>
    public bool NearHazard(float offset, float margin = 0f)
    {
        foreach (var h in Hazards)
            if (NearAny(offset, [h.Offset], h.Reach + margin)) return true;
        return false;
    }

    /// <summary>A ramp lip here would fling karts onto (or launch them from inside) a hazard.</summary>
    private bool RampHitsHazard(float lip)
    {
        foreach (var h in Hazards)
        {
            float ahead = Mathf.PosMod(h.Offset - lip, Length);  // hazard this far past the lip
            float behind = Mathf.PosMod(lip - h.Offset, Length); // lip this far past the hazard
            if (ahead < RampFlight + h.Reach || behind < h.Reach + 10f) return true;
        }
        return false;
    }

    /// <summary>Scenery and foliage stay off rails, cliffs and gantries.</summary>
    private bool InHazardZone(Vector3 trackLocal)
    {
        foreach (var h in Hazards)
            if (h.KeepsClear(trackLocal)) return true;
        return false;
    }

    /// <summary>Wall segments to leave out (visually) so trains can run through.</summary>
    private bool InWallGap(float offset)
    {
        foreach (var h in Hazards)
            if (h is TrainCrossing && NearAny(offset, [h.Offset], TrainCrossing.TrainHalfWidth + 1f)) return true;
        return false;
    }

    private List<float> Occupied()
    {
        var taken = new List<float> { 0f };
        foreach (float f in Definition.BoostPads) taken.Add(f * Length);
        taken.AddRange(RampOffsets);
        return taken;
    }

    private void BuildRamps()
    {
        var offsets = new List<float>();
        if (Definition.Ramps.Length > 0)
        {
            foreach (float f in Definition.Ramps) offsets.Add(f * Length);
        }
        else if (Definition.AutoRamps > 0 && Length > 300)
        {
            // Straightest stretches, away from the start line, pads and each other.
            var candidates = new List<(float Offset, float Turn)>();
            for (float o = 130f; o < Length - 60f; o += 10f) candidates.Add((o, TurnAround(o)));
            candidates.Sort((a, b) => a.Turn.CompareTo(b.Turn));
            var taken = Occupied();
            foreach (var c in candidates)
            {
                if (offsets.Count >= Definition.AutoRamps) break;
                if (c.Turn > 0.6f) break;
                if (NearAny(c.Offset, taken, 40f) || NearAny(c.Offset, offsets, Length / 4f) || RampHitsHazard(c.Offset)) continue;
                offsets.Add(c.Offset);
            }
        }

        var top = TrackLook.Painted(0.6f);
        int i = 0;
        foreach (float offset in offsets)
        {
            RampOffsets.Add(offset);
            BuildRamp(offset, i++, top);
        }
    }

    private void BuildRamp(float offset, int index, Material material)
    {
        const float length = 7f, height = 1.3f;
        float width = HalfWidth * 1.3f;
        // Centre of the ramp sits half a ramp before `offset`; the lip is at `offset`.
        var frame = GetFrame(offset + length / 2f);
        var root = new StaticBody3D { Name = $"Ramp{index}", Transform = frame, CollisionLayer = TrackLayer, CollisionMask = 0 };
        AddChild(root);

        float hw = width / 2f, zBack = length / 2f, zLip = -length / 2f;
        var pts = new[]
        {
            new Vector3(-hw, 0, zBack), new Vector3(hw, 0, zBack),
            new Vector3(-hw, 0, zLip), new Vector3(hw, 0, zLip),
            new Vector3(-hw, height, zLip), new Vector3(hw, height, zLip),
        };
        root.AddChild(new CollisionShape3D { Shape = new ConvexPolygonShape3D { Points = pts } });

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        var slopeNormal = new Vector3(0, length, height).Normalized();
        // Top: orange with yellow chevron stripes.
        const int bands = 6;
        for (int b = 0; b < bands; b++)
        {
            float t0 = b / (float)bands, t1 = (b + 1) / (float)bands;
            var a0 = new Vector3(-hw, height * t0, Mathf.Lerp(zBack, zLip, t0));
            var a1 = new Vector3(-hw, height * t1, Mathf.Lerp(zBack, zLip, t1));
            var c = b % 2 == 0 ? new Color("ff8c1a") : new Color("ffd43b");
            ColorQuad(st, a0, a1, a1 + Vector3.Right * width, a0 + Vector3.Right * width, c, slopeNormal);
        }
        // Sides and lip face in hazard black.
        var dark = new Color("23262d");
        ColorQuad(st, pts[0], pts[2], pts[4], pts[4], dark, Vector3.Left);
        ColorQuad(st, pts[1], pts[5], pts[3], pts[3], dark, Vector3.Right);
        ColorQuad(st, pts[2], pts[3], pts[5], pts[4], dark, Vector3.Forward);
        st.SetMaterial(material);
        root.AddChild(new MeshInstance3D { Mesh = st.Commit() });
        foreach (float x in new[] { -hw * 0.5f, hw * 0.5f })
        {
            root.AddChild(new Label3D
            {
                Text = "▲", FontSize = 160, PixelSize = 0.01f, Modulate = new Color("fff3bf"),
                Position = new Vector3(x, height * 0.5f + 0.05f, 0),
                Rotation = new Vector3(-Mathf.Pi / 2 + Mathf.Atan2(height, length), 0, 0),
            });
        }

        // The lip trigger: launches anything that reaches the top edge.
        var lip = new Area3D
        {
            Name = $"RampLip{index}",
            Transform = GetFrame(offset + 0.6f),
            CollisionLayer = 0,
            CollisionMask = 2,
            Monitorable = false,
        };
        lip.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(width, 3f, 1.6f) }, Position = new Vector3(0, height + 0.6f, 0) });
        AddChild(lip);
        RampLips.Add(lip);
    }

    /// <summary>
    /// How far a kart flies off a ramp lip at full boost (~52 m), plus margin: item boxes in this
    /// stretch would sit under the jump where nobody can reach them.
    /// </summary>
    public const float RampFlight = 62f;
    public const float RampRunUp = 18f;

    /// <summary>True when an item box row at <paramref name="offset"/> is reachable: not on a ramp's run-up or under its flight.</summary>
    public bool ClearOfRamps(float offset)
    {
        foreach (float lip in RampOffsets)
        {
            float ahead = Mathf.PosMod(offset - lip, Length); // metres past the lip
            if (ahead < RampFlight || ahead > Length - RampRunUp) return false;
        }
        return true;
    }

    /// <summary>The nearest spot to <paramref name="offset"/> that is clear of ramps and boost pads (prefers just after a landing).</summary>
    private float ClearSpotForBoxes(float offset)
    {
        var pads = new List<float> { 0f };
        foreach (float f in Definition.BoostPads) pads.Add(f * Length);
        bool Clear(float o) => ClearOfRamps(o) && !NearAny(o, pads, 20f) && !NearHazard(o, 14f);
        for (float step = 0; step < Length / 2; step += 6f)
        {
            if (Clear(offset + step)) return Mathf.PosMod(offset + step, Length);
            if (Clear(offset - step)) return Mathf.PosMod(offset - step, Length);
        }
        return offset;
    }

    private void BuildItemBoxes()
    {
        var rows = new List<float>();
        var wanted = Definition.ItemBoxRows.Length > 0 ? Definition.ItemBoxRows : [0.18f, 0.5f, 0.8f];
        foreach (float frac in wanted) rows.Add(ClearSpotForBoxes(frac * Length));

        int count = HalfWidth > 8 ? 5 : 4;
        foreach (float offset in rows)
        {
            for (int i = 0; i < count; i++)
            {
                float lateral = Mathf.Lerp(-HalfWidth * 0.75f, HalfWidth * 0.75f, i / (float)(count - 1));
                var box = ItemBox.Create(GetFrame(offset, lateral, 0.1f), i * 0.7f + offset);
                AddChild(box);
                ItemBoxes.Add(box);
            }
        }
    }

    private void BuildScenery()
    {
        if (Definition.SceneryCount <= 0) return;
        if (Definition.Scenery == SceneryKind.Studio) { BuildStudio(); return; }
        // string.GetHashCode is randomised per run, so derive a stable seed to keep scenery identical every race.
        int seed = 17;
        foreach (char c in Definition.Id) seed = unchecked(seed * 31 + c);
        var rng = new Random(seed & 0x7fffffff);

        var min = new Vector3(float.MaxValue, 0, float.MaxValue);
        var max = new Vector3(float.MinValue, 0, float.MinValue);
        foreach (var p in Definition.Points)
        {
            min = new Vector3(Mathf.Min(min.X, p.X), 0, Mathf.Min(min.Z, p.Z));
            max = new Vector3(Mathf.Max(max.X, p.X), 0, Mathf.Max(max.Z, p.Z));
        }
        min -= new Vector3(140, 0, 140);
        max += new Vector3(140, 0, 140);

        bool trees = Definition.Scenery == SceneryKind.Trees;
        Mesh mesh = Definition.Scenery switch
        {
            SceneryKind.Trees => PineCanopy(),
            SceneryKind.Rocks => new SphereMesh { Radius = 2.5f, Height = 3.5f, RadialSegments = 7, Rings = 4 },
            _ => new BoxMesh { Size = new Vector3(8, 1, 8) },
        };
        var material = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.9f };
        if (Definition.Night)
        {
            material.EmissionEnabled = true;
            material.Emission = Definition.SceneryColor;
            material.EmissionEnergyMultiplier = 0.35f;
        }
        mesh.SurfaceSetMaterial(0, material);

        var transforms = new List<Transform3D>();
        int attempts = 0;
        float clearance = WallOffset + 8f;
        while (transforms.Count < Definition.SceneryCount && attempts++ < Definition.SceneryCount * 20)
        {
            var pos = new Vector3(Mathf.Lerp(min.X, max.X, rng.NextSingle()), 0, Mathf.Lerp(min.Z, max.Z, rng.NextSingle()));
            var closest = Curve.GetClosestPoint(pos);
            if (new Vector2(closest.X - pos.X, closest.Z - pos.Z).Length() < clearance) continue;
            if (InHazardZone(pos)) continue;

            float scale = 0.7f + rng.NextSingle() * 0.9f;
            var basis = Basis.Identity.Rotated(Vector3.Up, rng.NextSingle() * Mathf.Tau);
            float height = Definition.Scenery switch
            {
                SceneryKind.Trees => 0f, // tree meshes sit on their base
                SceneryKind.Rocks => 3.5f * scale,
                _ => 6f + rng.NextSingle() * 40f,
            };
            basis = Definition.Scenery switch
            {
                SceneryKind.Buildings => basis.Scaled(new Vector3(scale, height, scale)),
                SceneryKind.Rocks => basis.Scaled(new Vector3(scale * (0.8f + rng.NextSingle() * 0.6f), scale * (0.6f + rng.NextSingle() * 0.5f), scale)),
                _ => basis.Scaled(Vector3.One * scale),
            };
            pos.Y = GroundY + height / 2f * (Definition.Scenery == SceneryKind.Rocks ? 0.45f : 1f);
            transforms.Add(new Transform3D(basis, pos));
        }

        AddChild(new MultiMeshInstance3D { Name = "Scenery", Multimesh = MakeMultiMesh(mesh, transforms, rng, Definition.SceneryColor, 0.75f, 0.5f) });
        if (trees)
        {
            var trunk = new CylinderMesh { TopRadius = 0.28f, BottomRadius = 0.42f, Height = 2.6f, RadialSegments = 6 };
            trunk.SurfaceSetMaterial(0, new StandardMaterial3D { AlbedoColor = new Color("6b4a2f"), Roughness = 1f });
            var trunkTransforms = transforms.ConvertAll(t => t.TranslatedLocal(new Vector3(0, 1.3f, 0)));
            AddChild(new MultiMeshInstance3D { Name = "Trunks", Multimesh = MakeMultiMesh(trunk, trunkTransforms, null, Colors.White, 1, 0) });
        }
        BuildFoliage(rng);
    }

    /// <summary>Three stacked, slightly rotated cones: a chunky storybook pine. Base at y = 0.</summary>
    private static Mesh PineCanopy()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        (float Radius, float Height, float Y)[] tiers = [(2.6f, 4.2f, 4.0f), (2.0f, 3.6f, 6.0f), (1.3f, 3.0f, 7.9f)];
        int i = 0;
        foreach (var (r, h, y) in tiers)
        {
            var cone = new CylinderMesh { TopRadius = 0f, BottomRadius = r, Height = h, RadialSegments = 7, Rings = 1 };
            st.AppendFrom(cone, 0, new Transform3D(Basis.Identity.Rotated(Vector3.Up, i++ * 0.45f), new Vector3(0, y, 0)));
        }
        st.GenerateNormals(); // flat-ish faceted shading reads as hand-made
        return st.Commit();
    }

    private static MultiMesh MakeMultiMesh(Mesh mesh, List<Transform3D> transforms, Random rng, Color tint, float shadeMin, float shadeRange)
    {
        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = rng != null,
            Mesh = mesh,
            InstanceCount = transforms.Count,
        };
        for (int i = 0; i < transforms.Count; i++)
        {
            mm.SetInstanceTransform(i, transforms[i]);
            if (rng == null) continue;
            float shade = shadeMin + shadeRange * rng.NextSingle();
            mm.SetInstanceColor(i, tint * new Color(shade, shade, shade, 1));
        }
        return mm;
    }

    /// <summary>Bushes, flowers and grass tufts hugging the outside of the walls: small things that make a place feel lived in.</summary>
    private void BuildFoliage(Random rng)
    {
        if (Definition.Night || Definition.Scenery == SceneryKind.Buildings) return;

        List<Transform3D> Scatter(int count, float near, float far, float minScale, float maxScale, float sink)
        {
            var list = new List<Transform3D>();
            for (int i = 0; i < count; i++)
            {
                float offset = rng.NextSingle() * Length;
                float side = rng.NextSingle() < 0.5f ? -1 : 1;
                var f = GetFrame(offset, side * (WallOffset + 1.2f + near + rng.NextSingle() * (far - near)));
                var p = f.Origin;
                p.Y = GroundY - sink;
                var c = Curve.GetClosestPoint(p);
                if (new Vector2(c.X - p.X, c.Z - p.Z).Length() < WallOffset + 1f) continue; // inside a bend: would be on the road
                if (InHazardZone(p)) continue;
                float s = minScale + rng.NextSingle() * (maxScale - minScale);
                list.Add(new Transform3D(Basis.Identity.Rotated(Vector3.Up, rng.NextSingle() * Mathf.Tau).Scaled(new Vector3(s, s * 0.75f, s)), p));
            }
            return list;
        }

        var leafy = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.95f };
        // Bushes: lumpy squashed spheres, a shade darker and greener than the ground.
        var bushColor = Definition.GroundColor.Darkened(0.25f).Lerp(new Color("3d6b2a"), 0.35f);
        var bush = new SphereMesh { Radius = 1f, Height = 1.6f, RadialSegments = 8, Rings = 5 };
        bush.SurfaceSetMaterial(0, leafy);
        AddChild(new MultiMeshInstance3D { Name = "Bushes", Multimesh = MakeMultiMesh(bush, Scatter(Mathf.RoundToInt(Length / 6f), 0.5f, 14f, 0.8f, 1.9f, 0.3f), rng, bushColor, 0.8f, 0.4f) });

        // Flowers on green tracks: tiny bright dots in clumps.
        if (Definition.GroundColor.G > Definition.GroundColor.R)
        {
            var flower = new SphereMesh { Radius = 0.22f, Height = 0.44f, RadialSegments = 6, Rings = 3 };
            flower.SurfaceSetMaterial(0, new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.6f, EmissionEnabled = true, Emission = new Color(0.15f, 0.12f, 0.1f) });
            var spots = Scatter(Mathf.RoundToInt(Length / 2.5f), 0.2f, 10f, 0.7f, 1.3f, -0.12f);
            Color[] petals = [new("ff8fab"), new("ffd43b"), new("ffffff"), new("b197fc"), new("ff922b")];
            var mm = MakeMultiMesh(flower, spots, rng, Colors.White, 1f, 0f);
            for (int i = 0; i < spots.Count; i++) mm.SetInstanceColor(i, petals[rng.Next(petals.Length)]);
            AddChild(new MultiMeshInstance3D { Name = "Flowers", Multimesh = mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }
    }

    // ------------------------------------------------------------------ Live Studio props

    private const string GlowShader = @"
shader_type spatial;
render_mode cull_disabled;
uniform float glow = 1.6;
void fragment() {
    ALBEDO = COLOR.rgb * 0.35;
    EMISSION = COLOR.rgb * glow;
    ROUGHNESS = 0.4;
}";

    /// <summary>
    /// A giant streamer's desk: glowing RGB keycaps scattered like rocks, huge monitors showing
    /// the stream, microphones on boom arms and floating chat bubbles.
    /// </summary>
    private void BuildStudio()
    {
        int seed = 23;
        foreach (char c in Definition.Id) seed = unchecked(seed * 31 + c);
        var rng = new Random(seed & 0x7fffffff);

        // Keycaps: one MultiMesh, colour per instance through a tiny emissive shader.
        var keyMat = new ShaderMaterial { Shader = new Shader { Code = GlowShader } };
        var key = new BoxMesh { Size = new Vector3(6, 3, 6) };
        key.SurfaceSetMaterial(0, keyMat);
        var placed = new List<Transform3D>();
        int attempts = 0;
        while (placed.Count < Definition.SceneryCount && attempts++ < 3000)
        {
            float offset = rng.NextSingle() * Length;
            float side = rng.NextSingle() < 0.5f ? -1 : 1;
            var p = GetFrame(offset, side * (WallOffset + 6f + rng.NextSingle() * 60f)).Origin;
            var c = Curve.GetClosestPoint(p);
            if (new Vector2(c.X - p.X, c.Z - p.Z).Length() < WallOffset + 5f) continue;
            float s = 0.7f + rng.NextSingle() * 0.8f;
            p.Y = GroundY + 1.5f * s;
            placed.Add(new Transform3D(Basis.Identity.Rotated(Vector3.Up, rng.NextSingle() * Mathf.Tau).Scaled(Vector3.One * s), p));
        }
        Color[] rgb = [new("9146ff"), new("53fc18"), new("ff3b3b"), new("26e0ff"), new("ff3df2"), new("ffd43b")];
        var mm = MakeMultiMesh(key, placed, rng, Colors.White, 1, 0);
        for (int i = 0; i < placed.Count; i++) mm.SetInstanceColor(i, rgb[rng.Next(rgb.Length)]);
        AddChild(new MultiMeshInstance3D { Name = "Keycaps", Multimesh = mm });

        string[] screens = ["● LIVE", "CHAT: GG", "SUB HYPE", "!join", "POG", "RAID INCOMING", "BOOST!", "W CHAT"];
        var frameMat = new StandardMaterial3D { AlbedoColor = new Color("15131f"), Metallic = 0.5f, Roughness = 0.35f };
        for (int i = 0; i < 9; i++)
        {
            float offset = Length * (i + 0.5f) / 9f;
            float side = i % 2 == 0 ? -1 : 1;
            var f = GetFrame(offset, side * (WallOffset + 30f));
            var facing = Basis.LookingAt(new Vector3(-f.Basis.X.X * side, 0, -f.Basis.X.Z * side).Normalized() * -1f, Vector3.Up);
            var root = new Node3D { Name = $"Monitor{i}", Transform = new Transform3D(facing, new Vector3(f.Origin.X, GroundY, f.Origin.Z)) };
            AddChild(root);
            var colour = rgb[i % rgb.Length];
            root.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(30, 17, 1.2f), Material = frameMat }, Position = new Vector3(0, 16, 0) });
            root.AddChild(new MeshInstance3D
            {
                Mesh = new QuadMesh { Size = new Vector2(28, 15) },
                MaterialOverride = new StandardMaterial3D { AlbedoColor = colour.Darkened(0.7f), EmissionEnabled = true, Emission = colour.Darkened(0.4f), EmissionEnergyMultiplier = 1.2f },
                Position = new Vector3(0, 16, 0.62f),
            });
            root.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(2, 7.5f, 2), Material = frameMat }, Position = new Vector3(0, 3.75f, -0.5f) });
            root.AddChild(new Label3D
            {
                Text = screens[i % screens.Length], FontSize = 300, PixelSize = 0.02f, OutlineSize = 0,
                Modulate = colour.Lightened(0.5f), Position = new Vector3(0, 16, 0.7f), DoubleSided = false,
            });
        }

        // Microphones on stands near the corners, and chat bubbles hanging in the air.
        var metal = new StandardMaterial3D { AlbedoColor = new Color("2b2838"), Metallic = 0.8f, Roughness = 0.3f };
        var grille = new StandardMaterial3D { AlbedoColor = new Color("6c6a80"), Metallic = 0.9f, Roughness = 0.5f };
        for (int i = 0; i < 4; i++)
        {
            var f = GetFrame(Length * (0.12f + i * 0.25f), (i % 2 == 0 ? 1 : -1) * (WallOffset + 14f));
            var root = new Node3D { Name = $"Mic{i}", Position = new Vector3(f.Origin.X, GroundY, f.Origin.Z) };
            AddChild(root);
            root.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.6f, BottomRadius = 0.6f, Height = 14f, Material = metal }, Position = new Vector3(0, 7, 0) });
            root.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 3f, BottomRadius = 3.5f, Height = 0.8f, Material = metal }, Position = new Vector3(0, 0.4f, 0) });
            root.AddChild(new MeshInstance3D { Mesh = new CapsuleMesh { Radius = 2.4f, Height = 7f, Material = grille }, Position = new Vector3(0, 17.5f, 0) });
            root.AddChild(new OmniLight3D { LightColor = rgb[i], LightEnergy = 3f, OmniRange = 22f, Position = new Vector3(0, 12, 0) });
        }
        string[] chat = ["GG", "W", "LETS GO", "KEKW", "!join", "first", "boost pls", "o7"];
        for (int i = 0; i < 12; i++)
        {
            var f = GetFrame(Length * i / 12f + 20f, (rng.NextSingle() * 2 - 1) * HalfWidth * 0.6f, 9f + rng.NextSingle() * 4f);
            AddChild(new Label3D
            {
                Text = chat[rng.Next(chat.Length)], FontSize = 160, PixelSize = 0.012f, OutlineSize = 30,
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, Position = f.Origin,
                Modulate = Colors.White, OutlineModulate = rgb[rng.Next(rgb.Length)],
            });
        }
    }


    private void BuildEnvironment()
    {
        AddChild(new WorldEnvironment { Name = "WorldEnvironment", Environment = TrackLook.MakeEnvironment(Definition) });
        TrackLook.AddLights(this, Definition);
    }

    // ------------------------------------------------------------------ mesh helpers

    private static void Quad(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 d,
        Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud, Vector3 normal)
    {
        st.SetNormal(normal);
        st.SetUV(ua); st.AddVertex(a);
        st.SetUV(ub); st.AddVertex(b);
        st.SetUV(uc); st.AddVertex(c);
        st.SetUV(ua); st.AddVertex(a);
        st.SetUV(uc); st.AddVertex(c);
        st.SetUV(ud); st.AddVertex(d);
    }

    private static void ColorQuad(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color, Vector3 normal)
    {
        st.SetNormal(normal);
        st.SetColor(color);
        st.AddVertex(a); st.AddVertex(b); st.AddVertex(c);
        st.AddVertex(a); st.AddVertex(c); st.AddVertex(d);
    }

    private static void AddQuadTris(List<Vector3> tris, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        tris.Add(a); tris.Add(b); tris.Add(c);
        tris.Add(a); tris.Add(c); tris.Add(d);
    }

    private void AddMesh(string name, SurfaceTool st, Material material)
    {
        st.SetMaterial(material);
        AddChild(new MeshInstance3D { Name = name, Mesh = st.Commit() });
    }

    private void AddStaticCollision(string name, List<Vector3> tris)
    {
        var body = new StaticBody3D { Name = name, CollisionLayer = TrackLayer, CollisionMask = 0 };
        body.AddChild(new CollisionShape3D { Shape = new ConcavePolygonShape3D { Data = tris.ToArray(), BackfaceCollision = true } });
        AddChild(body);
    }
}
