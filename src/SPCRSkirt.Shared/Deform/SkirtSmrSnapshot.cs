using System.Collections.Generic;
using SPCRSkirt.Core;
using UnityEngine;

namespace SPCRSkirt.Deform
{
    // Unity array getters return copies. Keep one validated copy per operation, never across rebinds.
    internal sealed class SkirtSmrSnapshot
    {
        public Mesh Mesh;
        public Transform[] Bones;
        public Matrix4x4[] Bindposes;
        public Vector3[] Vertices, Normals;
        public Vector4[] Tangents;
        public BoneWeight[] Weights;
        public int[] Triangles;
        public bool[] Used;

        public static bool Finite(Matrix4x4 m)
        {
            for (int i = 0; i < 16; i++)
                if (!SkirtSmrValidationLogic.Finite(m[i])) return false;
            return true;
        }

        private static bool Finite(Vector3 v)
        {
            return SkirtSmrValidationLogic.Finite(v.x) && SkirtSmrValidationLogic.Finite(v.y)
                && SkirtSmrValidationLogic.Finite(v.z);
        }

        public static bool ValidPose(Transform[] bones, Matrix4x4[] poses)
        {
            if (bones == null || poses == null) return false;
            bool finite = true;
            for (int i = 0; i < poses.Length && finite; i++) finite = Finite(poses[i]);
            return SkirtSmrValidationLogic.ValidatePose(bones.Length, poses.Length, finite);
        }

        public static void CollectPose(SkinnedMeshRenderer smr, Dictionary<Transform, Matrix4x4> target)
        {
            try
            {
                if (smr == null || smr.sharedMesh == null) return;
                var bones = smr.bones;
                var poses = smr.sharedMesh.bindposes;
                if (!ValidPose(bones, poses)) return;
                for (int i = 0; i < bones.Length; i++)
                    if (bones[i] != null && !target.ContainsKey(bones[i])) target.Add(bones[i], poses[i]);
            }
            catch (System.Exception) { /* A failed SMR read supplies no pose. */ }
        }

        public static bool[] LiveBones(Transform[] bones)
        {
            var live = new bool[bones.Length];
            for (int i = 0; i < bones.Length; i++) live[i] = bones[i] != null;
            return live;
        }

        public static CleanupBoneWeight ToCore(BoneWeight w)
        {
            return new CleanupBoneWeight {
                BoneIndex0 = w.boneIndex0, BoneIndex1 = w.boneIndex1, BoneIndex2 = w.boneIndex2, BoneIndex3 = w.boneIndex3,
                Weight0 = w.weight0, Weight1 = w.weight1, Weight2 = w.weight2, Weight3 = w.weight3 };
        }

        public static BoneWeight ToUnity(CleanupBoneWeight w)
        {
            return new BoneWeight {
                boneIndex0 = w.BoneIndex0, boneIndex1 = w.BoneIndex1, boneIndex2 = w.BoneIndex2, boneIndex3 = w.BoneIndex3,
                weight0 = w.Weight0, weight1 = w.Weight1, weight2 = w.Weight2, weight3 = w.Weight3 };
        }

        // A null weights result means genuinely unreadable, never a corrupt readable array.
        public static bool TryReadDepth(SkinnedMeshRenderer smr, out Transform[] bones, out BoneWeight[] weights)
        {
            bones = null;
            weights = null;
            try
            {
                if (smr == null) return false;
                var mesh = smr.sharedMesh;
                bones = smr.bones;
                if (mesh == null || bones == null || bones.Length == 0) return false;
                if (!mesh.isReadable) return true;
                weights = mesh.boneWeights;
                if (weights == null || weights.Length == 0 || weights.Length != mesh.vertexCount) return false;
                var live = LiveBones(bones);
                for (int v = 0; v < weights.Length; v++)
                    if (SkirtSmrValidationLogic.ValidateWeight(ToCore(weights[v]), live, false) != null) return false;
                return true;
            }
            catch (System.Exception) { return false; }
        }

        public static SkirtSmrSnapshot ReadLayer2(SkinnedMeshRenderer renderer, Mesh original, Mesh source,
            out string reason)
        {
            var bones = renderer.bones;
            var snapshot = Read(original, bones, out reason);
            if (snapshot == null || ReferenceEquals(original, source)) return snapshot;
            return Read(source, bones, out reason);
        }

        private static SkirtSmrSnapshot Read(Mesh mesh, Transform[] bones, out string reason)
        {
            reason = "invalid-mesh";
            if (mesh == null || !mesh.isReadable || mesh.vertexCount < 3 || mesh.vertexCount > 65535) return null;
            var poses = mesh.bindposes;
            if (!ValidPose(bones, poses)) return null;
            var positions = mesh.vertices;
            var normals = mesh.normals;
            var weights = mesh.boneWeights;
            var triangles = mesh.triangles;
            if (positions == null || normals == null || weights == null ||
                !SkirtSmrValidationLogic.ValidateForLayer2(mesh.vertexCount, positions.Length, normals.Length,
                    weights.Length, triangles)) return null;

            var live = LiveBones(bones);
            var used = new bool[bones.Length];
            for (int v = 0; v < positions.Length; v++)
            {
                if (!Finite(positions[v]) || !Finite(normals[v])) { reason = "non-finite-attributes"; return null; }
                var w = ToCore(weights[v]);
                reason = SkirtSmrValidationLogic.ValidateWeight(w, live, true);
                if (reason != null) return null;
                if (w.Weight0 > 0f) used[w.BoneIndex0] = true;
                if (w.Weight1 > 0f) used[w.BoneIndex1] = true;
                if (w.Weight2 > 0f) used[w.BoneIndex2] = true;
                if (w.Weight3 > 0f) used[w.BoneIndex3] = true;
                weights[v] = ToUnity(SkirtSmrValidationLogic.NormalizeValidated(w));
            }
            for (int i = 0; i < bones.Length; i++)
                if (used[i] && !Finite(bones[i].localToWorldMatrix * poses[i]))
                { reason = "non-finite-bone-matrix"; return null; }
            reason = string.Empty;
            return new SkirtSmrSnapshot { Mesh = mesh, Bones = bones, Bindposes = poses, Vertices = positions,
                Normals = normals, Tangents = mesh.tangents, Weights = weights, Triangles = triangles, Used = used };
        }
    }
}
