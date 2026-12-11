using System.Collections.Generic;
using System.Linq;
using CXRacers.Tracks.Hazards;
using Godot;

namespace CXRacers.Tracks;

/// <summary>
/// The built-in placeholder tracks. The layouts were checked so no corner is tighter than
/// the road and separate sections never overlap: run the game with <c>-- --check-tracks</c>.
/// </summary>
public static class TrackLibrary
{
    public static readonly IReadOnlyList<TrackDefinition> All = new List<TrackDefinition>
    {
        new()
        {
            GroundTexture = "desert",
            Id = "sunset_speedway",
            Name = "Sunset Speedway",
            Description = "Flat-out oval. Draft, drift, repeat.",
            Points = Stadium(220, 65, 7),
            Width = 16,
            BoostPads = [0.1f, 0.6f],
            RoadColor = new("44403f"),
            GroundColor = new("c08a4a"),
            SkyTop = new("4b3a8c"),
            SkyHorizon = new("ff9d5c"),
            SunColor = new("ffb37a"),
            SunAngleDeg = -15,
            SceneryColor = new("8a5a2b"),
            Scenery = SceneryKind.Rocks,
        },
        new()
        {
            GroundTexture = "grass",
            Id = "pine_hills",
            Name = "Pine Hills",
            Description = "Rolling forest roads with climbs and dips.",
            Points = V((0, 0, 0), (80, 2, -10), (150, 8, 10), (190, 12, 70), (170, 10, 140), (110, 6, 175),
                (65, 4, 145), (20, 6, 165), (-50, 10, 180), (-110, 6, 140), (-120, 2, 70), (-80, 0, 20)),
            BoostPads = [0.33f, 0.8f],
            SceneryCount = 260,
        },
        new()
        {
            Id = "harbor_hairpins",
            Name = "Harbor Hairpins",
            Description = "Technical docks circuit. Brake late, drift hard.",
            Points = V((0, 0, 0), (120, 0, 0), (170, 0, -30), (160, 0, -80), (100, 0, -90), (60, 0, -120),
                (80, 0, -170), (150, 0, -190), (205, 0, -235), (150, 0, -285), (40, 0, -270), (-40, 0, -220),
                (-60, 0, -140), (-45, 0, -80), (-45, 0, -25)),
            BoostPads = [0.25f, 0.55f, 0.9f],
            RoadColor = new("50545c"),
            GroundColor = new("2c5d7c"),
            WallColor = new("f2c14e"),
            SkyHorizon = new("d8e6ef"),
            SceneryColor = new("8f4b3a"),
            Scenery = SceneryKind.Buildings,
        },
        new()
        {
            GroundTexture = "rocky",
            Id = "crater_loop",
            Name = "Crater Loop",
            Description = "Elevated ring around an old impact crater.",
            Points = Crater(),
            Width = 15,
            BoostPads = [0.15f, 0.48f, 0.82f],
            RoadColor = new("3b3433"),
            GroundColor = new("6e5b52"),
            WallColor = new("ff6b3d"),
            SkyTop = new("1d2a44"),
            SkyHorizon = new("c9a68a"),
            SceneryColor = new("5a4a44"),
            Scenery = SceneryKind.Rocks,
            SceneryCount = 90,
        },
        new()
        {
            Id = "neon_serpent",
            Name = "Neon Serpent",
            Description = "Night-time S-bends under the city lights.",
            Points = V((0, 0, 0), (55, 0, -75), (0, 0, -150), (55, 0, -225), (10, 0, -300), (80, 0, -355),
                (170, 0, -340), (220, 0, -265), (195, 0, -175), (225, 0, -90), (195, 0, -10), (120, 0, 45), (40, 0, 50)),
            BoostPads = [0.45f, 0.7f, 0.92f],
            RoadColor = new("1d1b2e"),
            GroundColor = new("15131f"),
            WallColor = new("ff3df2"),
            SkyTop = new("05030f"),
            SkyHorizon = new("2a1856"),
            SunColor = new("8fa8ff"),
            SunAngleDeg = -35,
            SceneryColor = new("26e0ff"),
            Scenery = SceneryKind.Buildings,
            SceneryCount = 180,
            Night = true,
        },
        new()
        {
            Id = "live_studio",
            Name = "Live Studio",
            Description = "Race through a giant streaming setup. Play button shaped. Chat is watching.",
            Points = PlayButton(200, 45),
            Width = 15,
            BoostPads = [0.2f, 0.53f, 0.86f],
            RoadColor = new("1e1a33"),
            GroundColor = new("120e22"),
            WallColor = new("9146ff"),
            SkyTop = new("06040f"),
            SkyHorizon = new("3a1c70"),
            SunColor = new("c9b8ff"),
            SunAngleDeg = -40,
            SceneryColor = new("53fc18"),
            Scenery = SceneryKind.Studio,
            SceneryCount = 70,
            Night = true,
        },
        // ---------------------------------------------------------------- long tracks with hazards
        new()
        {
            GroundTexture = "concrete",
            Id = "railyard_run",
            Name = "Railyard Run",
            Description = "2.3 km through a freight yard. Two level crossings: beat the train or wait for it.",
            Points = V((0, 0, 0), (150, 0, 0), (300, 0, 0), (400, 0, -30), (430, 0, -110), (400, 0, -190), (330, 0, -220),
                (260, 0, -200), (200, 0, -230), (180, 0, -300), (220, 0, -370), (300, 0, -400), (380, 0, -430), (400, 0, -500),
                (340, 0, -560), (220, 0, -560), (100, 0, -540), (0, 0, -500), (-60, 0, -430), (-40, 0, -350), (-80, 0, -280),
                (-140, 0, -230), (-150, 0, -150), (-110, 0, -60), (-60, 0, -10)),
            Width = 15,
            BoostPads = [0.3f, 0.47f, 0.8f],
            Hazards = [new(HazardKind.TrainCrossing, 0.1f), new(HazardKind.TrainCrossing, 0.625f)],
            AutoRamps = 3,
            RoadColor = new("3f4148"),
            GroundColor = new("8a8580"),
            WallColor = new("f59f00"),
            SkyTop = new("4d7fb8"),
            SkyHorizon = new("d6dde4"),
            SunAngleDeg = -40,
            SceneryColor = new("9a5b46"),
            Scenery = SceneryKind.Buildings,
            SceneryCount = 120,
        },
        new()
        {
            GroundTexture = "desert",
            Id = "canyon_express",
            Name = "Canyon Express",
            Description = "2.8 km of desert canyon. Falling rocks, and a freight line at the bottom.",
            Points = V((0, 0, 0), (120, 0, -20), (220, 4, -80), (260, 10, -180), (230, 14, -280), (160, 16, -330),
                (140, 14, -420), (200, 10, -500), (300, 8, -520), (390, 10, -480), (450, 14, -400), (520, 12, -330),
                (600, 8, -340), (640, 4, -430), (600, 2, -540), (500, 4, -620), (380, 6, -660), (250, 8, -650),
                (130, 8, -620), (30, 6, -560), (-60, 4, -480), (-110, 2, -380), (-100, 0, -270), (-140, 0, -170),
                (-120, 0, -70), (-60, 0, -10)),
            Width = 15,
            BoostPads = [0.08f, 0.56f, 0.82f],
            Hazards = [new(HazardKind.RockFall, 0.21f, 1f), new(HazardKind.RockFall, 0.44f, -1f),
                new(HazardKind.RockFall, 0.7f, 1f), new(HazardKind.TrainCrossing, 0.925f)],
            AutoRamps = 3,
            RoadColor = new("4a4038"),
            GroundColor = new("c98d55"),
            WallColor = new("e8590c"),
            SkyTop = new("3d7cc9"),
            SkyHorizon = new("f7d9a8"),
            SunColor = new("ffe0b0"),
            SunAngleDeg = -30,
            SceneryColor = new("a0603a"),
            Scenery = SceneryKind.Rocks,
            SceneryCount = 160,
        },
        new()
        {
            GroundTexture = "rocky",
            Id = "volcano_vents",
            Name = "Volcano Vents",
            Description = "Night ride round a live volcano. Steam vents blow karts sky-high. Trick off them!",
            Points = Polar(26, 260, [(70, 3, 0), (30, 5, 1)], t => 12 + 10 * Mathf.Sin(2 * t)),
            Width = 15,
            BoostPads = [0.05f, 0.52f, 0.75f],
            Hazards = [new(HazardKind.Geyser, 0.15f, 1f), new(HazardKind.RockFall, 0.29f, 1f), new(HazardKind.Geyser, 0.4f, -1f),
                new(HazardKind.Geyser, 0.63f, 1f), new(HazardKind.Geyser, 0.87f, -1f)],
            RoadColor = new("2a2324"),
            GroundColor = new("3a2a28"),
            WallColor = new("ff5a1f"),
            SkyTop = new("0b0508"),
            SkyHorizon = new("5a1a10"),
            SunColor = new("ff9a6a"),
            SunAngleDeg = -30,
            SceneryColor = new("ff6a2a"),
            Scenery = SceneryKind.Rocks,
            SceneryCount = 110,
            Night = true,
        },
        new()
        {
            GroundTexture = "concrete",
            Id = "demolition_downtown",
            Name = "Demolition Downtown",
            Description = "2.7 km of city blocks being knocked down. Time your run past the wrecking balls.",
            Points = V((0, 0, 0), (160, 0, 0), (260, 0, 0), (300, 0, -40), (300, 0, -160), (300, 0, -260), (260, 0, -300),
                (160, 0, -300), (120, 0, -340), (120, 0, -440), (160, 0, -480), (300, 0, -480), (400, 0, -480), (440, 0, -520),
                (440, 0, -620), (400, 0, -660), (200, 0, -660), (0, 0, -660), (-40, 0, -620), (-40, 0, -480), (-80, 0, -440),
                (-160, 0, -440), (-200, 0, -400), (-200, 0, -260), (-160, 0, -220), (-80, 0, -220), (-40, 0, -180), (-40, 0, -40)),
            Width = 15,
            BoostPads = [0.03f, 0.47f, 0.7f],
            Hazards = [new(HazardKind.WreckingBall, 0.16f), new(HazardKind.WreckingBall, 0.39f),
                new(HazardKind.WreckingBall, 0.59f), new(HazardKind.Geyser, 0.83f, 1f)],
            AutoRamps = 3,
            RoadColor = new("383a40"),
            GroundColor = new("9a958d"),
            WallColor = new("fab005"),
            SkyTop = new("5b8fd1"),
            SkyHorizon = new("dfe8f0"),
            SceneryColor = new("6c7a89"),
            Scenery = SceneryKind.Buildings,
            SceneryCount = 220,
        },
        new()
        {
            GroundTexture = "grass",
            Id = "timberline_rally",
            Name = "Timberline Rally",
            Description = "The long one: 2.7 km of forest hills, a rock slide, a hot spring and a logging train.",
            Points = Polar(34, 380, [(90, 2, 0), (40, 5, 0.5f)], t => 10 + 9 * Mathf.Sin(3 * t)),
            BoostPads = [0.1f, 0.48f, 0.72f],
            Hazards = [new(HazardKind.RockFall, 0.25f, -1f), new(HazardKind.Geyser, 0.41f, 1f),
                new(HazardKind.TrainCrossing, 0.583f), new(HazardKind.RockFall, 0.86f, 1f)],
            AutoRamps = 3,
            SceneryCount = 420,
        },
    };

    public static TrackDefinition Get(string id) => All.FirstOrDefault(t => t.Id == id) ?? All[0];

    private static Vector3[] V(params (float X, float Y, float Z)[] p) =>
        p.Select(q => new Vector3(q.X, q.Y, q.Z)).ToArray();

    /// <summary>
    /// A wobbly loop: radius <paramref name="radius"/> plus sine harmonics (amplitude, frequency, phase),
    /// elevation from <paramref name="height"/>. Star-shaped, so it can never cross itself.
    /// </summary>
    private static Vector3[] Polar(int count, float radius, (float Amp, int Freq, float Phase)[] harmonics, System.Func<float, float> height)
    {
        var pts = new Vector3[count];
        for (int i = 0; i < count; i++)
        {
            float t = Mathf.Tau * i / count;
            float r = radius + harmonics.Sum(h => h.Amp * Mathf.Sin(h.Freq * t + h.Phase));
            pts[i] = new Vector3(r * Mathf.Cos(t), height(t), r * Mathf.Sin(t));
        }
        return pts;
    }

    /// <summary>Stadium oval with evenly spaced points so the spline has no kinks.</summary>
    private static Vector3[] Stadium(float straight, float radius, int arcSteps)
    {
        var pts = new List<Vector3>();
        float h = straight / 2;
        var zs = Enumerable.Range(0, 8).Select(k => h - straight * k / 7f).ToArray();
        foreach (float z in zs) pts.Add(new Vector3(radius, 0, z));
        for (int i = 1; i < arcSteps; i++)
        {
            float a = Mathf.Pi * i / arcSteps;
            pts.Add(new Vector3(radius * Mathf.Cos(a), 0, -h - radius * Mathf.Sin(a)));
        }
        foreach (float z in zs.Reverse()) pts.Add(new Vector3(-radius, 0, z));
        for (int i = 1; i < arcSteps; i++)
        {
            float a = Mathf.Pi + Mathf.Pi * i / arcSteps;
            pts.Add(new Vector3(radius * Mathf.Cos(a), 0, h - radius * Mathf.Sin(a)));
        }
        return pts.ToArray();
    }

    /// <summary>
    /// A rounded triangle pointing +X, like a play button. Starts halfway along the flat back edge.
    /// </summary>
    private static Vector3[] PlayButton(float circumradius, float cornerRadius)
    {
        var loop = new List<Vector3>();
        for (int k = 0; k < 3; k++)
        {
            float theta = Mathf.Tau * k / 3f;
            var vertex = new Vector2(Mathf.Cos(theta), Mathf.Sin(theta)) * circumradius;
            var centre = vertex - vertex.Normalized() * cornerRadius * 2f;
            // Corner: 120 degrees of arc around the outward direction.
            for (int i = 0; i <= 4; i++)
            {
                float a = theta - Mathf.Pi / 3f + (Mathf.Tau / 3f) * i / 4f;
                var p = centre + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * cornerRadius;
                loop.Add(new Vector3(p.X, 0, p.Y));
            }
            // Straight to the next corner, with points every ~35 m so the spline stays straight.
            float nextTheta = Mathf.Tau * (k + 1) / 3f;
            var nextVertex = new Vector2(Mathf.Cos(nextTheta), Mathf.Sin(nextTheta)) * circumradius;
            var nextCentre = nextVertex - nextVertex.Normalized() * cornerRadius * 2f;
            var from = new Vector2(loop[^1].X, loop[^1].Z);
            float a2 = nextTheta - Mathf.Pi / 3f;
            var to = nextCentre + new Vector2(Mathf.Cos(a2), Mathf.Sin(a2)) * cornerRadius;
            int steps = Mathf.Max(2, Mathf.RoundToInt(from.DistanceTo(to) / 35f));
            for (int i = 1; i < steps; i++)
            {
                var p = from.Lerp(to, i / (float)steps);
                loop.Add(new Vector3(p.X, 0, p.Y));
            }
        }
        // Start on the flat back edge (the one at negative X), and give it gentle hills.
        int start = loop.Select((p, i) => (p, i)).Where(q => q.p.X < 0).OrderBy(q => Mathf.Abs(q.p.Z)).First().i;
        var pts = loop.Skip(start).Concat(loop.Take(start)).ToList();
        for (int i = 0; i < pts.Count; i++)
            pts[i] = new Vector3(pts[i].X, 5f - 5f * Mathf.Cos(Mathf.Tau * i / pts.Count * 2f), pts[i].Z);
        return pts.ToArray();
    }

    private static Vector3[] Crater()
    {
        var pts = new Vector3[14];
        for (int i = 0; i < pts.Length; i++)
        {
            float t = Mathf.Tau * i / pts.Length;
            float r = 140 + 35 * Mathf.Sin(3 * t);
            pts[i] = new Vector3(r * Mathf.Cos(t), 6 + 6 * Mathf.Sin(2 * t), r * Mathf.Sin(t));
        }
        return pts;
    }
}
