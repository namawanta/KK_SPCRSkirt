using System.Collections.Generic;
using System.Text;
using UnityEngine;
using SPCRSkirt.Core;
using SPCRSkirt.Deform;

namespace SPCRSkirt.Deform
{
    public sealed class SkirtMeshWeightCleaner
    {
        public bool LastApplied { get; private set; }
        public string LastSkippedReason { get; private set; } = string.Empty;
        public int LastModifiedCount { get; private set; }
        public int LastWeldGroupCount { get; private set; }
        public float LastMaxExternalDrop { get; private set; }
        public int LastSkippedNonBody { get; private set; }
        public int VertexCount { get; private set; }
        public bool L2Incompatible { get; private set; }
        public string OwnerName { get; private set; } = string.Empty;
        public int LeaseRefCount => _lease != null ? _lease.DeformerRefCount : 0;

        private SkirtMeshCloneLease _lease;
        private SkinnedMeshRenderer _smr;
        private object _owner;
        public SkinnedMeshRenderer Renderer => _smr;

        public bool Apply(
            SkinnedMeshRenderer smr,
            object owner,
            string ownerName,
            int priority,
            HashSet<Transform> movableBones,
            Dictionary<Transform, int> boneDepths,
            HashSet<Transform> protectedSisterBones,
            GameObject objBodyBone,
            float strength,
            int generation,
            out string skippedReason)
        {
            skippedReason = string.Empty;
            LastApplied = false;
            LastSkippedReason = string.Empty;
            LastModifiedCount = 0;
            LastWeldGroupCount = 0;
            LastMaxExternalDrop = 0f;
            LastSkippedNonBody = 0;
            L2Incompatible = false;
            OwnerName = ownerName ?? string.Empty;
            _smr = smr;

            if (smr == null || owner == null)
            {
                return Skip("smr-or-owner-null", out skippedReason);
            }

            _owner = owner;
            if (strength <= 0f)
            {
                return Skip("strength-zero", out skippedReason);
            }

            if (!SkirtMeshCloneLease.TrySource(smr, generation, out var existingLease, out var mesh, out skippedReason) ||
                (existingLease != null && !existingLease.CanApply(owner, priority, out skippedReason)))
                return Skip(skippedReason, out skippedReason);
            if (!mesh.isReadable)
            {
                return Skip("not-readable", out skippedReason);
            }
            Transform[] bones = smr.bones;
            var bindposes = mesh.bindposes;
            if (!SkirtSmrSnapshot.ValidPose(bones, bindposes))
            {
                return Skip("bones-bindposes-mismatch", out skippedReason);
            }
            var originalWeights = mesh.boneWeights;
            int vertexCount = mesh.vertexCount;
            if (originalWeights == null || originalWeights.Length != vertexCount)
            {
                return Skip("boneWeights-length-mismatch", out skippedReason);
            }
            VertexCount = vertexCount;
            if (vertexCount > 65535) L2Incompatible = true;
            if (objBodyBone == null || objBodyBone.transform == null)
            {
                return Skip("objBodyBone-null", out skippedReason);
            }

            Transform bodyRoot = objBodyBone.transform;
            var roles = new BoneCleanupRole[bones.Length];
            var depths = new int[bones.Length];
            int skippedNonBody = 0;
            bool hasMovable = false;
            bool hasExternal = false;
            for (int b = 0; b < bones.Length; b++)
            {
                var bone = bones[b];
                if (bone != null && movableBones != null && movableBones.Contains(bone))
                {
                    roles[b] = BoneCleanupRole.Movable;
                    hasMovable = true;
                    int d;
                    if (boneDepths != null && boneDepths.TryGetValue(bone, out d) && d >= 1)
                        depths[b] = d;
                    else
                        depths[b] = 0;
                }
                else if (bone != null && protectedSisterBones != null && protectedSisterBones.Contains(bone))
                {
                    roles[b] = BoneCleanupRole.FixedRoot;
                    depths[b] = -1;
                }
                else if (bone == null || !IsSelfOrDescendantOf(bone, bodyRoot))
                {
                    roles[b] = BoneCleanupRole.FixedRoot;
                    depths[b] = -1;
                    skippedNonBody++;
                }
                else
                {
                    roles[b] = BoneCleanupRole.External;
                    hasExternal = true;
                    depths[b] = -1;
                }
            }
            LastSkippedNonBody = skippedNonBody;
            if (!hasMovable)
            {
                return Skip("no-movable-bones", out skippedReason);
            }
            if (!hasExternal)
            {
                return Skip("no-external-bones", out skippedReason);
            }

            Vector3[] positions = mesh.vertices;
            Vector3[] normals = mesh.normals;
            if (positions == null || positions.Length != vertexCount ||
                normals == null || normals.Length != vertexCount)
            {
                return Skip("attribute-length-mismatch", out skippedReason);
            }

            var live = SkirtSmrSnapshot.LiveBones(bones);
            var cleanWeights = new CleanupBoneWeight[vertexCount];
            for (int v = 0; v < vertexCount; v++)
            {
                cleanWeights[v] = SkirtSmrSnapshot.ToCore(originalWeights[v]);
                string error = SkirtSmrValidationLogic.ValidateWeight(cleanWeights[v], live, false);
                if (error != null) return Skip(error, out skippedReason);
            }

            var corePositions = new Vec3f[vertexCount];
            var coreNormals = new Vec3f[vertexCount];
            for (int v = 0; v < vertexCount; v++)
            {
                corePositions[v] = new Vec3f(positions[v].x, positions[v].y, positions[v].z);
                coreNormals[v] = new Vec3f(normals[v].x, normals[v].y, normals[v].z);
                if (!SkirtSurfaceSolver.IsFinite(corePositions[v]) || !SkirtSurfaceSolver.IsFinite(coreNormals[v]))
                {
                    return Skip("non-finite-attributes", out skippedReason);
                }
            }
            WeightCleanupStats stats;
            var result = SkirtWeightCleanupLogic.Apply(
                corePositions, coreNormals, cleanWeights, roles, depths, strength, out stats);

            LastWeldGroupCount = stats.WeldGroupCount;
            LastModifiedCount = stats.ModifiedCount;
            LastMaxExternalDrop = stats.MaxExternalDrop;

            if (stats.ModifiedCount == 0)
            {
                return Skip("no-modified-verts", out skippedReason);
            }

            var lease = SkirtMeshCloneLease.Acquire(smr, generation, mesh, out skippedReason);
            if (lease == null) return Skip(skippedReason, out skippedReason);
            try
            {
                if (_lease != null && !ReferenceEquals(_lease, lease)) _lease.ReleaseCleaner(_owner);
                _lease = lease;
                string error = SkirtSmrValidationLogic.ValidateCleanupOutput(result, vertexCount, live);
                if (error != null) return Skip(error, out skippedReason);
                var unityWeights = new BoneWeight[vertexCount];
                for (int v = 0; v < vertexCount; v++) unityWeights[v] = SkirtSmrSnapshot.ToUnity(result[v]);
                if (!lease.Apply(owner, priority, unityWeights, out skippedReason)) return Skip(skippedReason, out skippedReason);
                LastApplied = true;
                return true;
            }
            finally
            {
                if (!LastApplied) lease.ReleaseCleaner(owner);
            }
        }

        private bool Skip(string reason, out string skippedReason)
        {
            if (_lease != null)
            {
                _lease.ReleaseCleaner(_owner);
                _lease = null;
            }
            skippedReason = reason ?? string.Empty;
            LastSkippedReason = skippedReason;
            return false;
        }

        public void Dispose()
        {
            if (_lease != null)
            {
                _lease.ReleaseCleaner(_owner);
                _lease = null;
            }
            _smr = null;
        }

        public void AppendDiagnostics(StringBuilder sb)
        {
            if (sb == null) return;
            string smrName = _smr != null && _smr.gameObject != null ? _smr.gameObject.name : "?";
            sb.AppendLine($"      * '{smrName}' verts={VertexCount} modified={LastModifiedCount}" +
                          $" weldGroups={LastWeldGroupCount} maxExternalDrop={LastMaxExternalDrop:F3}" +
                          $" skippedNonBody={LastSkippedNonBody} owner='{OwnerName}' leaseRefs={LeaseRefCount}" +
                          $" l2Incompatible={(L2Incompatible ? "true" : "false")} skippedReason='{LastSkippedReason}'");
        }

        private static bool IsSelfOrDescendantOf(Transform node, Transform ancestor)
        {
            Transform cur = node;
            while (cur != null)
            {
                if (ReferenceEquals(cur, ancestor)) return true;
                cur = cur.parent;
            }
            return false;
        }
    }
}
