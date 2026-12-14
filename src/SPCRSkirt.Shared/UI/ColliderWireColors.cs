using SPCRSkirt.Collider;
using SPCRSkirt.Core;
using UnityEngine;

namespace SPCRSkirt.UI
{
    /// <summary>
    /// Single source of truth for body collider wireframe colors shared across
    /// DebugDrawer (3D), Main bottom Debug bar legend (13 entries), and ColliderPreviewTexture (T-Pose).
    /// </summary>
    internal static class ColliderWireColors
    {
        internal struct LegendEntry
        {
            public readonly string Label;
            public readonly Color Color;

            public LegendEntry(string label, Color color)
            {
                Label = label;
                Color = color;
            }
        }

        public static readonly Color Head = new Color(1.00f, 1.00f, 1.00f, 0.90f);
        public static readonly Color Neck = new Color(1.00f, 0.55f, 0.75f, 0.90f);
        public static readonly Color Chest = new Color(0.75f, 0.35f, 0.95f, 0.90f);
        public static readonly Color Bust = new Color(1.00f, 0.35f, 0.65f, 0.90f);
        public static readonly Color Shoulder = new Color(0.45f, 1.00f, 0.55f, 0.90f);
        public static readonly Color UpperArm = new Color(0.25f, 0.90f, 0.45f, 0.90f);
        public static readonly Color Forearm = new Color(0.10f, 0.80f, 0.75f, 0.90f);
        public static readonly Color Hand = new Color(0.20f, 1.00f, 0.85f, 0.90f);
        public static readonly Color Waist = Color.cyan;
        public static readonly Color Butt = new Color(1.00f, 0.45f, 0.10f, 0.95f);
        public static readonly Color Thigh = Color.yellow;
        public static readonly Color Inverse = Color.magenta;
        public static readonly Color Other = new Color(0.80f, 0.80f, 0.80f, 0.80f);

        public static readonly LegendEntry[] LegendEntries =
        {
            new LegendEntry("Head", Head),
            new LegendEntry("Neck", Neck),
            new LegendEntry("Chest", Chest),
            new LegendEntry("Bust", Bust),
            new LegendEntry("Shoulder", Shoulder),
            new LegendEntry("UpperArm", UpperArm),
            new LegendEntry("Forearm", Forearm),
            new LegendEntry("Hand", Hand),
            new LegendEntry("Waist", Waist),
            new LegendEntry("Butt", Butt),
            new LegendEntry("Thigh", Thigh),
            new LegendEntry("Inverse", Inverse),
            new LegendEntry("Other", Other)
        };

        public static Color GetPartColor(BodyColliderPartMask mask, bool isInverse = false)
        {
            if (isInverse) return Inverse;

            if ((mask & BodyColliderPartMask.Head) != 0) return Head;
            if ((mask & BodyColliderPartMask.Neck) != 0) return Neck;
            if ((mask & BodyColliderPartMask.Chest) != 0) return Chest;
            if ((mask & (BodyColliderPartMask.BustL | BodyColliderPartMask.BustR)) != 0) return Bust;
            if ((mask & (BodyColliderPartMask.ShoulderL | BodyColliderPartMask.ShoulderR)) != 0) return Shoulder;
            if ((mask & (BodyColliderPartMask.UpperArmL | BodyColliderPartMask.UpperArmR)) != 0) return UpperArm;
            if ((mask & (BodyColliderPartMask.ForearmL | BodyColliderPartMask.ForearmR)) != 0) return Forearm;
            if ((mask & (BodyColliderPartMask.HandL | BodyColliderPartMask.HandR)) != 0) return Hand;

            switch (BodyMeshColliderFitter.GetCategory(mask))
            {
                case BodyMeshColliderFitter.ColliderCategory.Thigh: return Thigh;
                case BodyMeshColliderFitter.ColliderCategory.Butt: return Butt;
                case BodyMeshColliderFitter.ColliderCategory.Waist: return Waist;
                default: return Other;
            }
        }
    }
}
