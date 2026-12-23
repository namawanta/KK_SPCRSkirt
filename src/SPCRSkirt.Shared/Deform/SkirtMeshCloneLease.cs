using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace SPCRSkirt.Deform
{
    // Also tracks D-only publications. No Cleaner owner or Wc is required for them.
    internal sealed class SkirtMeshCloneLease : MeshPublication<SkinnedMeshRenderer, Mesh>,
        SkirtMeshOwnershipLogic.IExchange<Mesh>
    {
        private static readonly Dictionary<SkinnedMeshRenderer, SkirtMeshCloneLease> Registry =
            new Dictionary<SkinnedMeshRenderer, SkirtMeshCloneLease>();
        private static readonly MeshPublicationPool<SkinnedMeshRenderer, Mesh, SkirtMeshCloneLease> Pool =
            new MeshPublicationPool<SkinnedMeshRenderer, Mesh, SkirtMeshCloneLease>();
        private static string _lastPurge = "none";
        private readonly float[] _blendWeights;
        public object CleanerOwner { get; private set; }
        public int CleanerPriority { get; private set; }
        public int DeformerRefCount { get; private set; }
        public Mesh Source => WeightClone != null ? WeightClone : OriginalMesh;
        public bool IsActive => Slot >= 0 && !Retired;
        public static bool HasFreeSlot => Pool.Active + Pool.Retired < MeshPublicationPool<SkinnedMeshRenderer, Mesh, SkirtMeshCloneLease>.Capacity;

        private SkirtMeshCloneLease(SkinnedMeshRenderer renderer, Mesh original, int generation)
        {
            Renderer = renderer;
            OriginalMesh = Expected = original;
            Generation = generation;
            _blendWeights = new float[original.blendShapeCount];
        }

        public static void AppendDiagnostics(StringBuilder sb)
        {
            sb.AppendLine($"    Mesh publications: slots={Pool.Active + Pool.Retired}/64 active={Pool.Active}" +
                $" retired={Pool.Retired} highWater={Pool.HighWater} oldestGeneration={Pool.OldestGeneration}" +
                $" refused={Pool.Refused} lastPurge={_lastPurge}");
        }

        public static void PurgeRetiredClonesIfSafe(string trigger = "Update")
        {
            if (Pool.Retired == 0) return;
            for (int i = 0; i < MeshPublicationPool<SkinnedMeshRenderer, Mesh, SkirtMeshCloneLease>.Capacity; i++)
            {
                var entry = Pool[i];
                if (entry == null || !entry.Retired || !entry.CanDestroyRetired()) continue;
                if (!entry.TryDestroyClones()) continue;
                Pool.Return(entry);
                _lastPurge = trigger;
            }
        }

        // External release notification is disabled: no integration proves owner, generation and target.
        private bool CanDestroyRetired() { return Renderer == null; }

        public static void PurgeDestroyed()
        {
            PurgeRetiredClonesIfSafe("Acquire");
            if (Registry.Count == 0) return;
            for (int i = 0; i < MeshPublicationPool<SkinnedMeshRenderer, Mesh, SkirtMeshCloneLease>.Capacity; i++)
            {
                var entry = Pool[i];
                if (entry == null || entry.Retired || entry.Renderer != null) continue;
                if (entry.TryDestroyClones()) entry.Close();
                else entry.Retire();
            }
        }

        // Every candidate path enters here. Only a live publication can attest to a displayed Wc/D.
        public static bool TrySource(SkinnedMeshRenderer renderer, int generation,
            out SkirtMeshCloneLease lease, out Mesh original, out string reason)
        {
            lease = null;
            original = null;
            reason = "ownership-lost";
            if (renderer == null) return false;
            Mesh display = renderer.sharedMesh;
            bool permitted = Pool.Allows(renderer, display, null);
            if (Registry.TryGetValue(renderer, out lease))
            {
                if (!lease.CheckOwnership() || generation != lease.Generation) return false;
                if (!permitted && !Pool.Allows(renderer, display, lease.Expected)) return false;
                original = lease.OriginalMesh;
                reason = string.Empty;
                return true;
            }
            if (!permitted || display == null) return false;
            var origin = SkirtMeshOwnershipLogic.ClassifyMeshName(display.name);
            if (origin == MeshOrigin.ExternalDeformer) reason = "external-deformer";
            if (origin != MeshOrigin.Original) return false;
            original = display;
            reason = string.Empty;
            return true;
        }

        public static SkirtMeshCloneLease Acquire(SkinnedMeshRenderer renderer, int generation,
            Mesh original, out string reason)
        {
            PurgeDestroyed();
            if (!TrySource(renderer, generation, out var lease, out var current, out reason)) return null;
            if (!ReferenceEquals(original, current)) { reason = "ownership-lost"; return null; }
            if (lease != null) return lease;
            lease = new SkirtMeshCloneLease(renderer, original, generation);
            if (!Pool.Reserve(lease)) { reason = "retired-queue-full"; return null; }
            try { Registry.Add(renderer, lease); }
            catch { Pool.Return(lease); throw; }
            return lease;
        }

        public bool MatchesDisplay()
        {
            return IsActive && Renderer != null && Expected != null && Renderer.sharedMesh == Expected;
        }

        public bool Owns(Mesh mesh)
        {
            if (!IsActive || mesh == null) return false;
            var kind = SkirtMeshOwnershipLogic.ClassifyMeshName(mesh.name);
            return (mesh == OriginalMesh && kind == MeshOrigin.Original) ||
                   (mesh == WeightClone && kind == MeshOrigin.WeightClone) ||
                   (mesh == DeformClone && kind == MeshOrigin.DeformClone);
        }

        public bool CheckOwnership()
        {
            if (!IsActive) return false;
            try
            {
                if (MatchesDisplay() && Owns(Expected) && Owns(OriginalMesh) &&
                    (ReferenceEquals(WeightClone, null) || Owns(WeightClone)) &&
                    (ReferenceEquals(DeformClone, null) || Owns(DeformClone))) return true;
            }
            catch (System.Exception) { /* Unknown display must be quarantined. */ }
            Retire();
            return false;
        }

        public void Retire()
        {
            if (!IsActive) return;
            Mesh display = null;
            try { if (Renderer != null) display = Renderer.sharedMesh; }
            catch (System.Exception) { /* No proof of release. */ }
            Registry.Remove(Renderer);
            CleanerOwner = null;
            CleanerPriority = 0;
            Pool.Retire(this, display);
        }

        Mesh SkirtMeshOwnershipLogic.IExchange<Mesh>.Display
        {
            get { return Renderer.sharedMesh; }
            set { Renderer.sharedMesh = value; }
        }
        public int Count(Mesh mesh) { return mesh.blendShapeCount; }
        public float Read(int index) { return Renderer.GetBlendShapeWeight(index); }
        public void Write(int index, float value) { Renderer.SetBlendShapeWeight(index, value); }

        public bool Swap(Mesh target)
        {
            if (!CheckOwnership()) return false;
            try
            {
                if (SkirtMeshOwnershipLogic.TrySwapSharedMeshPreservingBlendShapes(this, Expected, target, _blendWeights))
                {
                    Expected = target;
                    return true;
                }
            }
            catch (System.Exception) { /* Assignment or weight restoration may have partially succeeded. */ }
            Retire();
            return false;
        }

        public bool CanApply(object owner, int priority, out string reason)
        {
            reason = "ownership-lost";
            if (!CheckOwnership() || DeformerRefCount != 0) return false;
            if (CleanerOwner != null && !ReferenceEquals(CleanerOwner, owner) && priority <= CleanerPriority)
            { reason = "lower-priority"; return false; }
            reason = string.Empty;
            return true;
        }

        public bool Apply(object owner, int priority, BoneWeight[] weights, out string reason)
        {
            if (!CanApply(owner, priority, out reason)) return false;
            if (WeightClone == null)
            {
                var pending = UnityEngine.Object.Instantiate(OriginalMesh);
                try
                {
                    pending.name = OriginalMesh.name + " [SPCRWeightClean]";
                    pending.hideFlags = HideFlags.DontSave;
                    pending.boneWeights = weights;
                    WeightClone = pending;
                }
                catch
                {
                    UnityEngine.Object.Destroy(pending);
                    throw;
                }
            }
            else WeightClone.boneWeights = weights;
            if (!Swap(WeightClone)) { reason = "ownership-lost"; return false; }
            CleanerOwner = owner;
            CleanerPriority = priority;
            return true;
        }

        // Called only after the new candidate has passed full initialization against O/Wc.
        public static bool TryRegister(SkinnedMeshRenderer renderer, int generation, Mesh original,
            Mesh source, System.Func<bool> releasePrevious, System.Action<SkirtMeshCloneLease> register,
            out string reason)
        {
            reason = "release-uncertain";
            if (releasePrevious != null && !releasePrevious()) return false;
            var lease = Acquire(renderer, generation, original, out reason);
            if (lease == null) return false;
            if (lease.DeformerRefCount != 0 || !ReferenceEquals(lease.Source, source))
            {
                reason = "source-changed";
                lease.ReleaseIfUnused();
                return false;
            }
            lease.DeformerRefCount++;
            try { register(lease); }
            catch
            {
                lease.ReleaseDeformer(null);
                throw;
            }
            return true;
        }

        public bool PublishDeformer(Mesh clone)
        {
            DeformClone = clone;
            return Swap(clone);
        }

        public void ReleaseDeformer(Mesh clone)
        {
            if (DeformerRefCount > 0) DeformerRefCount--;
            if (!IsActive) return;
            if (ReferenceEquals(DeformClone, clone) && clone != null)
            {
                if (!Swap(Source)) return;
                try { UnityEngine.Object.Destroy(clone); }
                catch (System.Exception) { Retire(); return; }
                DeformClone = null;
            }
            ReleaseIfUnused();
        }

        public void ReleaseCleaner(object owner)
        {
            if (ReferenceEquals(CleanerOwner, owner))
            {
                CleanerOwner = null;
                CleanerPriority = 0;
            }
            ReleaseIfUnused();
        }

        public void ReleaseIfUnused()
        {
            if (!IsActive || CleanerOwner != null || DeformerRefCount != 0) return;
            RestoreAndDestroyWeightClone();
        }

        private void RestoreAndDestroyWeightClone()
        {
            if (!CheckOwnership() || (WeightClone != null && !Swap(OriginalMesh))) return;
            if (TryDestroyClones()) Close();
            else Retire();
        }

        private bool TryDestroyClones()
        {
            try
            {
                if (DeformClone != null) UnityEngine.Object.Destroy(DeformClone);
                DeformClone = null;
                if (WeightClone != null) UnityEngine.Object.Destroy(WeightClone);
                WeightClone = null;
                return true;
            }
            catch (System.Exception) { return false; }
        }

        private void Close()
        {
            Registry.Remove(Renderer);
            Pool.Return(this);
        }
    }
}
