using Godot;

namespace CXRacers.Race;

/// <summary>
/// Sits a rigged humanoid (Meshy and Mixamo rigs use mixamorig_* bone names) down in a kart:
/// thighs forward, knees slightly bent, hands on the wheel. Works out which way the model faces
/// from its feet, so it doesn't matter how it was exported.
/// </summary>
public static class SeatedPose
{
    /// <summary>The posed model's hips, in <paramref name="art"/>'s own space, or null when it has no usable rig.</summary>
    public static Vector3? Apply(Node3D art)
    {
        if (art.FindChildren("*", "Skeleton3D", true, false) is not { Count: > 0 } found) return null;
        var skel = (Skeleton3D)found[0];

        int Bone(string name)
        {
            int i = skel.FindBone("mixamorig_" + name);
            if (i < 0) i = skel.FindBone("mixamorig:" + name);
            return i >= 0 ? i : skel.FindBone(name);
        }
        int hips = Bone("Hips");
        if (hips < 0 || Bone("LeftUpLeg") < 0 || Bone("LeftLeg") < 0 || Bone("LeftFoot") < 0) return null;

        // Skeleton space -> the art root's space.
        var toArt = Transform3D.Identity;
        for (Node n = skel; n != null && n != art; n = n.GetParent())
            if (n is Node3D n3) toArt = n3.Transform * toArt;

        // Worked out from the local poses: the skeleton's own global cache isn't refreshed
        // until it is in the scene tree, which it isn't yet.
        Transform3D Global(int bone)
        {
            var local = skel.GetBonePose(bone);
            int parent = skel.GetBoneParent(bone);
            return parent >= 0 ? Global(parent) * local : local;
        }
        Vector3 At(int bone) => toArt * Global(bone).Origin;

        // Facing: the way the toes point from the feet.
        var forward = Vector3.Zero;
        foreach (var side in new[] { "Left", "Right" })
            if (Bone(side + "ToeBase") is int toe and >= 0) forward += At(toe) - At(Bone(side + "Foot"));
        forward.Y = 0;
        forward = forward.LengthSquared() > 1e-12f ? forward.Normalized() : Vector3.Back;
        var up = Vector3.Up;
        var hipsAt = At(hips);

        Vector3 Out(int bone)
        {
            var d = At(bone) - hipsAt;
            d -= d.Dot(forward) * forward;
            d.Y = 0;
            return d.LengthSquared() > 1e-12f ? d.Normalized() : Vector3.Zero;
        }

        // Turns `bone` so the line to `child` points along `target` (art space).
        void Aim(string boneName, string childName, Vector3 target)
        {
            int b = Bone(boneName), c = Bone(childName);
            if (b < 0 || c < 0) return;
            var basisInv = toArt.Basis.Inverse();
            var g = Global(b);
            var cur = (Global(c).Origin - g.Origin).Normalized();
            var want = (basisInv * target).Normalized();
            if (cur.LengthSquared() < 0.5f || cur.Dot(want) > 0.9999f) return;
            var turn = new Quaternion(cur, want);
            var newGlobal = new Basis(turn) * g.Basis.Orthonormalized();
            int parent = skel.GetBoneParent(b);
            var parentBasis = parent >= 0 ? Global(parent).Basis.Orthonormalized() : Basis.Identity;
            skel.SetBonePoseRotation(b, (parentBasis.Inverse() * newGlobal).GetRotationQuaternion());
        }

        foreach (var side in new[] { "Left", "Right" })
        {
            var outward = Out(Bone(side + "UpLeg"));
            Aim(side + "UpLeg", side + "Leg", forward - up * 0.12f + outward * 0.12f);
            Aim(side + "Leg", side + "Foot", forward * 0.9f - up * 0.45f);

            int arm = Bone(side + "Arm");
            if (arm < 0) continue;
            var armOut = Out(arm);
            Aim(side + "Arm", side + "ForeArm", forward * 0.5f - up * 0.8f + armOut * 0.2f);
            Aim(side + "ForeArm", side + "Hand", forward - up * 0.15f - armOut * 0.35f);
        }
        return At(hips);
    }
}
