using System.Collections.Generic;
using System.Text;
using CXRacers.Tracks.Hazards;
using Godot;

namespace CXRacers.Tracks;

/// <summary>
/// Checks the built-in layouts: no corner tighter than the road, no two parts of the track (walls
/// included) overlapping, and every hazard's rails, cliffs and gantries clear of other sections.
/// Run with <c>godot -- --check-tracks</c>; prints a report and exits non-zero on a problem.
/// </summary>
public static class TrackCheck
{
    public const float MinRadius = 15f;

    public static bool Run(out string report)
    {
        var sb = new StringBuilder();
        bool allOk = true;
        foreach (var def in TrackLibrary.All)
        {
            bool ok = Check(def, sb);
            allOk &= ok;
        }
        report = sb.ToString();
        return allOk;
    }

    private static bool Check(TrackDefinition def, StringBuilder sb)
    {
        var curve = TrackBuilder.MakeCurve(def.Points);
        float length = curve.GetBakedLength();
        const float step = 2f;
        int n = (int)(length / step);
        var pts = new Vector3[n];
        for (int i = 0; i < n; i++) pts[i] = curve.SampleBaked(i * step, true);
        float wall = def.Width / 2f + TrackBuilder.KerbWidth + 0.8f; // wall offset + wall thickness
        var problems = new List<string>();

        // Tightest corner, from the turn over 8 m chords.
        float minR = float.MaxValue; float minRAt = 0;
        for (int i = 0; i < n; i++)
        {
            var a = pts[(i - 4 + n) % n]; var b = pts[i]; var c = pts[(i + 4) % n];
            var d1 = new Vector2(b.X - a.X, b.Z - a.Z); var d2 = new Vector2(c.X - b.X, c.Z - b.Z);
            float r = 8f / Mathf.Max(Mathf.Abs(d1.AngleTo(d2)), 1e-5f);
            if (r < minR) { minR = r; minRAt = i * step; }
        }
        if (minR < MinRadius) problems.Add($"corner radius {minR:0.0} m at {minRAt:0} m (min {MinRadius})");

        // Separate sections: anything more than 70 m apart along the track must be two walls apart.
        float need = wall * 2f + 4f, minSep = float.MaxValue;
        (float, float) sepAt = default;
        for (int i = 0; i < n; i += 2)
        for (int j = i + 1; j < n; j += 2)
        {
            int arc = Mathf.Min(j - i, n - (j - i));
            if (arc * step < 70f) continue;
            float d = new Vector2(pts[i].X - pts[j].X, pts[i].Z - pts[j].Z).Length();
            if (d < minSep) { minSep = d; sepAt = (i * step, j * step); }
        }
        if (minSep < need) problems.Add($"sections {minSep:0.0} m apart at {sepAt.Item1:0}/{sepAt.Item2:0} m (need {need:0})");

        // Hazard footprints (rails and sheds, cliffs, gantry towers) must stay off other sections.
        foreach (var spec in def.Hazards)
        {
            float offset = Mathf.PosMod(spec.At, 1f) * length;
            int at = (int)(offset / step) % n;
            var p = pts[at];
            var fwd = (pts[(at + 1) % n] - pts[(at - 1 + n) % n]).Normalized();
            var right = new Vector3(-fwd.Z, 0, fwd.X).Normalized();
            fwd = new Vector3(fwd.X, 0, fwd.Z).Normalized();
            var footprint = new List<Vector3>();
            if (spec.Kind == HazardKind.TrainCrossing)
            {
                for (float x = -(TrainCrossing.RailHalf + TrainCrossing.ShedLength); x <= TrainCrossing.RailHalf + TrainCrossing.ShedLength; x += 3f)
                    if (Mathf.Abs(x) > wall + 1f) footprint.Add(p + right * x);
            }
            else
            {
                for (float z = -16f; z <= 16f; z += 4f)
                for (float x = wall + 2f; x <= wall + 26f; x += 4f)
                {
                    if (spec.Kind == HazardKind.RockFall) footprint.Add(p + fwd * z + right * x * (spec.Side >= 0 ? 1 : -1));
                    else if (spec.Kind == HazardKind.WreckingBall && x < wall + 4f) { footprint.Add(p + fwd * z + right * x); footprint.Add(p + fwd * z - right * x); }
                }
            }
            float clearance = spec.Kind == HazardKind.TrainCrossing ? wall + 5f : wall + 1f;
            float worst = float.MaxValue;
            for (int k = 0; k < n; k++)
            {
                int arc = Mathf.Min(Mathf.Abs(k - at), n - Mathf.Abs(k - at));
                if (arc * step < 40f) continue;
                foreach (var f in footprint)
                    worst = Mathf.Min(worst, new Vector2(pts[k].X - f.X, pts[k].Z - f.Z).Length());
            }
            if (worst < clearance) problems.Add($"{spec.Kind} at {spec.At:0.###} is {worst:0.0} m from another section (need {clearance:0})");
            float slope = Mathf.Abs(pts[(at + 8) % n].Y - pts[(at - 8 + n) % n].Y) / 32f;
            if (spec.Kind == HazardKind.TrainCrossing && slope > 0.03f) problems.Add($"train crossing at {spec.At:0.###} is on a {slope:P0} slope");
        }

        sb.AppendLine($"{(problems.Count == 0 ? "OK  " : "BAD ")} {def.Id,-22} {length,6:0} m  tightest corner {minR,5:0.0} m  closest sections {minSep,5:0.0} m  hazards {def.Hazards.Length}");
        foreach (var pr in problems) sb.AppendLine("       - " + pr);
        return problems.Count == 0;
    }
}
