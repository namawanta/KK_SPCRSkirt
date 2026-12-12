using System;

namespace SPCRSkirt.Timeline
{
    public sealed class SkirtTimelineParam : IEquatable<SkirtTimelineParam>
    {
        public readonly string SlotKey;
        public readonly string ParamId;
        public readonly int SlotIndex;
        private readonly int _hashCode;

        public SkirtTimelineParam(string slotKey, string paramId, int slotIndex)
        {
            SlotKey = slotKey ?? string.Empty;
            ParamId = paramId ?? string.Empty;
            SlotIndex = slotIndex;
            _hashCode = SkirtTimelineKey.ComputeHash(SlotKey, ParamId, SlotIndex);
        }

        public bool Equals(SkirtTimelineParam other)
        {
            if (ReferenceEquals(other, null)) return false;
            return SkirtTimelineKey.Matches(
                SlotKey, ParamId, SlotIndex,
                other.SlotKey, other.ParamId, other.SlotIndex);
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as SkirtTimelineParam);
        }

        public override int GetHashCode()
        {
            return _hashCode;
        }
    }

    public static class SkirtTimelineKey
    {
        public static int ComputeHash(string slotKey, string paramId, int slotIndex)
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + (slotKey ?? string.Empty).GetHashCode();
                hash = hash * 31 + (paramId ?? string.Empty).GetHashCode();
                return hash * 31 + slotIndex;
            }
        }

        public static bool Matches(
            string slotKeyA, string paramIdA, int slotIndexA,
            string slotKeyB, string paramIdB, int slotIndexB)
        {
            return slotIndexA == slotIndexB &&
                   string.Equals(slotKeyA ?? string.Empty, slotKeyB ?? string.Empty, StringComparison.Ordinal) &&
                   string.Equals(paramIdA ?? string.Empty, paramIdB ?? string.Empty, StringComparison.Ordinal);
        }
    }
}
