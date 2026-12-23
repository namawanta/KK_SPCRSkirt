using System;

namespace SPCRSkirt.Deform
{
    public enum MeshOrigin { Original, WeightClone, DeformClone, ExternalDeformer }

    public static class SkirtMeshOwnershipLogic
    {
        public static MeshOrigin ClassifyMeshName(string name)
        {
            if (string.IsNullOrEmpty(name)) return MeshOrigin.Original;
            const StringComparison cmp = StringComparison.OrdinalIgnoreCase;
            if (SkirtSurfaceSolver.IsExternalDeformerMeshName(name))
                return MeshOrigin.ExternalDeformer;
            if (name.IndexOf("[SPCRSurfaceDeform]", cmp) >= 0) return MeshOrigin.DeformClone;
            if (name.IndexOf("[SPCRWeightClean]", cmp) >= 0) return MeshOrigin.WeightClone;
            return MeshOrigin.Original;
        }

        public interface IExchange<T> where T : class
        {
            T Display { get; set; }
            bool Owns(T mesh);
            int Count(T mesh);
            float Read(int index);
            void Write(int index, float value);
        }

        // Both endpoints must belong to this live publication. Unknown origins never transfer by index.
        public static bool TrySwapSharedMeshPreservingBlendShapes<T>(IExchange<T> adapter,
            T expected, T target, float[] buffer) where T : class
        {
            T current = adapter.Display;
            if (!ReferenceEquals(current, expected) || !adapter.Owns(current) || !adapter.Owns(target))
                return false;
            if (ReferenceEquals(current, target)) return true;
            int count = adapter.Count(current);
            if (count > buffer.Length) return false;
            for (int i = 0; i < count; i++) buffer[i] = adapter.Read(i);
            if (!ReferenceEquals(adapter.Display, expected)) return false;
            adapter.Display = target;
            if (!ReferenceEquals(adapter.Display, target)) return false;
            count = Math.Min(count, adapter.Count(target));
            for (int i = 0; i < count; i++) adapter.Write(i, buffer[i]);
            return ReferenceEquals(adapter.Display, target);
        }
    }

    // The reservation itself becomes the retired record. No allocation or eviction on takeover.
    internal abstract class MeshPublication<TRenderer, TMesh>
        where TRenderer : class where TMesh : class
    {
        public TRenderer Renderer { get; protected set; }
        public TMesh OriginalMesh { get; protected set; }
        public TMesh WeightClone { get; protected set; }
        public TMesh DeformClone { get; protected set; }
        public TMesh Expected { get; protected set; }
        public TMesh External { get; internal set; }
        public long Generation { get; protected set; }
        public long Serial { get; internal set; }
        public bool Retired { get; internal set; }
        internal int Slot = -1;
    }

    internal sealed class MeshPublicationPool<R, M, T> where R : class where M : class
        where T : MeshPublication<R, M>
    {
        public const int Capacity = 64;
        private readonly T[] _slots = new T[Capacity];
        private long _next;
        public int Active { get; private set; }
        public int Retired { get; private set; }
        public int HighWater { get; private set; }
        public long Refused { get; private set; }
        public T this[int index] { get { return _slots[index]; } }

        public long OldestGeneration
        {
            get
            {
                long oldest = long.MaxValue;
                for (int i = 0; i < Capacity; i++)
                    if (_slots[i] != null) oldest = Math.Min(oldest, _slots[i].Generation);
                return oldest == long.MaxValue ? -1 : oldest;
            }
        }

        public bool Allows(R renderer, M displayed, M provenOriginal)
        {
            if (Retired == 0) return true;
            bool guarded = false, original = false;
            for (int i = 0; i < Capacity; i++)
            {
                T entry = _slots[i];
                if (entry == null || !entry.Retired) continue;
                if (ReferenceEquals(displayed, entry.DeformClone) || ReferenceEquals(displayed, entry.WeightClone)
                    || ReferenceEquals(displayed, entry.External)) return false;
                if (!ReferenceEquals(renderer, entry.Renderer)) continue;
                guarded = true;
                original |= ReferenceEquals(displayed, entry.OriginalMesh);
            }
            // A generation change alone provides no independent proof of a new original.
            return !guarded || original || ReferenceEquals(displayed, provenOriginal);
        }

        public bool Reserve(T entry)
        {
            for (int i = 0; i < Capacity; i++)
            {
                if (_slots[i] != null) continue;
                _slots[i] = entry;
                entry.Slot = i;
                entry.Serial = ++_next;
                Active++;
                HighWater = Math.Max(HighWater, Active + Retired);
                return true;
            }
            Refused++;
            return false;
        }

        public void Retire(T entry, M displayed)
        {
            if (entry.Slot < 0 || entry.Retired) return;
            if (!ReferenceEquals(displayed, entry.OriginalMesh)) entry.External = displayed;
            entry.Retired = true;
            Active--;
            Retired++;
        }

        public void Return(T entry)
        {
            if (entry.Slot < 0 || !ReferenceEquals(_slots[entry.Slot], entry)) return;
            _slots[entry.Slot] = null;
            entry.Slot = -1;
            if (entry.Retired) Retired--;
            else Active--;
        }
    }
}
