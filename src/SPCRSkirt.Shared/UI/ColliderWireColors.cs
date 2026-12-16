using SPCRSkirt.Collider;
using SPCRSkirt.Core;
using SPCRSkirt.Localization;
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
            public readonly string Key;
            public readonly string FallbackLabel;
            public readonly Color Color;

            public LegendEntry(string key, string fallbackLabel, Color color)
            {
                Key = key;
                FallbackLabel = fallbackLabel;
                Color = color;
            }

            public string GetLabel()
            {
                return Loc.T(Key, FallbackLabel);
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
            new LegendEntry("wire.head", "Head", Head),
            new LegendEntry("wire.neck", "Neck", Neck),
            new LegendEntry("wire.chest", "Chest", Chest),
            new LegendEntry("wire.bust", "Bust", Bust),
            new LegendEntry("wire.shoulder", "Shoulder", Shoulder),
            new LegendEntry("wire.upperArm", "UpperArm", UpperArm),
            new LegendEntry("wire.forearm", "Forearm", Forearm),
            new LegendEntry("wire.hand", "Hand", Hand),
            new LegendEntry("wire.waist", "Waist", Waist),
            new LegendEntry("wire.butt", "Butt", Butt),
            new LegendEntry("wire.thigh", "Thigh", Thigh),
            new LegendEntry("wire.inverse", "Inverse", Inverse),
            new LegendEntry("wire.other", "Other", Other)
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
