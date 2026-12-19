using System.Collections.Generic;
using UnityEngine;

namespace SPCRSkirt.Deform
{
    public sealed class SkirtMeshCloneLease
    {
        private static readonly Dictionary<SkinnedMeshRenderer, SkirtMeshCloneLease> Registry = new Dictionary<SkinnedMeshRenderer, SkirtMeshCloneLease>();
        public SkinnedMeshRenderer Renderer { get; private set; }
        public Mesh OriginalMesh { get; private set; }
        public Mesh WeightClone { get; private set; }
        public object CleanerOwner { get; private set; }
        public int CleanerPriority { get; private set; }
        public int DeformerRefCount { get; private set; }

        private SkirtMeshCloneLease(SkinnedMeshRenderer renderer)
        {
            Renderer = renderer;
            OriginalMesh = renderer.sharedMesh;
        }

        public static SkirtMeshCloneLease Find(SkinnedMeshRenderer renderer)
        {
            SkirtMeshCloneLease lease;
            return renderer != null && Registry.TryGetValue(renderer, out lease) ? lease : null;
        }

        public static void PurgeDestroyed()
        {
            if (Registry.Count == 0) return;
            List<SkinnedMeshRenderer> dead = null;
            foreach (var kv in Registry)
            {
                if (kv.Key == null)
                {
                    if (dead == null) dead = new List<SkinnedMeshRenderer>();
                    dead.Add(kv.Key);
                }
            }
            if (dead == null) return;
            for (int i = 0; i < dead.Count; i++)
            {
                SkirtMeshCloneLease lease;
                if (Registry.TryGetValue(dead[i], out lease))
                {
                    if (lease != null && lease.WeightClone != null)
                    {
                        UnityEngine.Object.Destroy(lease.WeightClone);
                        lease.WeightClone = null;
                    }
                    Registry.Remove(dead[i]);
                }
            }
        }

        public static SkirtMeshCloneLease Acquire(SkinnedMeshRenderer renderer, out string skippedReason)
        {
            PurgeDestroyed();
            skippedReason = string.Empty;
            if (renderer == null) { skippedReason = "renderer-null"; return null; }
            if (renderer.sharedMesh == null) { skippedReason = "mesh-null"; return null; }
            if (SkirtSurfaceSolver.IsExternalDeformerMeshName(renderer.sharedMesh.name))
            { skippedReason = "external-deformer"; return null; }
            var lease = Find(renderer);
            if (lease != null) return lease;
            if (SkirtSurfaceSolver.IsOwnPluginMeshName(renderer.sharedMesh.name))
            { skippedReason = "ownership-lost"; return null; }
            lease = new SkirtMeshCloneLease(renderer);
            Registry.Add(renderer, lease);
            return lease;
        }

        public bool CanApply(object owner, int priority, out string skippedReason)
        {
            skippedReason = string.Empty;
            if (CleanerOwner != null && !ReferenceEquals(CleanerOwner, owner) && priority <= CleanerPriority)
            { skippedReason = "lower-priority"; return false; }
            if (Renderer == null || Renderer.sharedMesh == null ||
                (WeightClone != null ? Renderer.sharedMesh != WeightClone : Renderer.sharedMesh != OriginalMesh))
            { skippedReason = "ownership-lost"; return false; }
            return true;
        }

        public bool Apply(object owner, int priority, BoneWeight[] weights, out string skippedReason)
        {
            if (!CanApply(owner, priority, out skippedReason)) return false;
            CleanerOwner = owner;
            CleanerPriority = priority;
            if (WeightClone == null)
            {
                WeightClone = UnityEngine.Object.Instantiate(OriginalMesh);
                WeightClone.name = OriginalMesh.name + " [SPCRWeightClean]";
                WeightClone.hideFlags = HideFlags.DontSave;
            }
            WeightClone.boneWeights = weights;
            Renderer.sharedMesh = WeightClone;
            return true;
        }

        public void AddDeformerRef() { DeformerRefCount++; }

        public void ReleaseDeformer()
        {
            if (DeformerRefCount > 0) DeformerRefCount--;
            if (CleanerOwner == null && DeformerRefCount == 0) RestoreAndDestroyWeightClone();
        }

        public void ReleaseCleaner(object owner)
        {
            if (ReferenceEquals(CleanerOwner, owner))
            {
                CleanerOwner = null;
                CleanerPriority = 0;
            }
            if (CleanerOwner == null && DeformerRefCount == 0) RestoreAndDestroyWeightClone();
        }

        private void RestoreAndDestroyWeightClone()
        {
            if (WeightClone != null)
            {
                if (Renderer != null && Renderer.sharedMesh == WeightClone) Renderer.sharedMesh = OriginalMesh;
                UnityEngine.Object.Destroy(WeightClone);
                WeightClone = null;
            }
            SkirtMeshCloneLease current;
            if (!ReferenceEquals(Renderer, null) && Registry.TryGetValue(Renderer, out current) && ReferenceEquals(current, this)) Registry.Remove(Renderer);
        }
    }
}
