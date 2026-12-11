using CXRacers.Tracks.Hazards;
using Godot;

namespace CXRacers.Tracks;

public enum SceneryKind { Trees, Rocks, Buildings, Studio }

/// <summary>
/// Data for one track. Placeholder tracks are generated from <see cref="Points"/>;
/// if <see cref="ArtScenePath"/> exists, that scene is used instead (see docs/ART_PIPELINE.md).
/// </summary>
public sealed class TrackDefinition
{
    public string Id = "";
    public string Name = "";
    public string Description = "";

    /// <summary>Control points of the closed racing line (smoothed with Catmull-Rom). Y is elevation.</summary>
    public Vector3[] Points = [];

    public float Width = 14f;

    /// <summary>Boost pad positions as fractions of a lap (0..1).</summary>
    public float[] BoostPads = [];

    /// <summary>Rows of item boxes, as fractions of a lap. Empty = three rows placed automatically.</summary>
    public float[] ItemBoxRows = [];

    /// <summary>Jump ramps, as fractions of a lap. Empty = placed automatically on the straightest stretches.</summary>
    public float[] Ramps = [];

    /// <summary>How many ramps to place automatically when <see cref="Ramps"/> is empty.</summary>
    public int AutoRamps = 2;

    /// <summary>Track hazards (train crossings, rock falls, geysers, wrecking balls), placed by lap fraction.</summary>
    public HazardSpec[] Hazards = [];

    public Color RoadColor = new("3a3d46");
    public Color GroundColor = new("4f8a3c");
    /// <summary>Folder under art/textures/ for the ground (grass, desert, rocky); empty = procedural.</summary>
    public string GroundTexture = "";
    public Color WallColor = new("e8e8e8");
    public Color SkyTop = new("3a78c9");
    public Color SkyHorizon = new("b9d6f2");
    public Color SunColor = new("fff4e0");
    public float SunAngleDeg = -50f;
    public Color SceneryColor = new("2f6b2a");
    public SceneryKind Scenery = SceneryKind.Trees;
    public int SceneryCount = 140;
    public bool Night;

    public string ArtScenePath => $"res://art/tracks/{Id}.tscn";
}
