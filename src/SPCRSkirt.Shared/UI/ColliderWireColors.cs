using SPCRSkirt.Collider;
using SPCRSkirt.Core;
using SPCRSkirt.Localization;
using UnityEngine;

namespace SPCRSkirt.UI
{
    /// <summary>
    /// 体コライダーのワイヤーフレーム色を一元管理する。
    /// <c>DebugDrawer</c>（3D 表示）、メインウィンドウ下部のデバッグバーの凡例（13 項目）、
    /// <c>ColliderPreviewTexture</c>（T-Pose プレビュー）がこの色を共有する。
    /// </summary>
    internal static class ColliderWireColors
    {
        /// <summary>凡例 1 項目分の翻訳キー・代替ラベル・表示色。</summary>
        internal struct LegendEntry
        {
            /// <summary>ラベルの翻訳キー。</summary>
            public readonly string Key;
            /// <summary>翻訳が見つからない場合に使うラベル。</summary>
            public readonly string FallbackLabel;
            /// <summary>ワイヤーフレームの表示色。</summary>
            public readonly Color Color;

            /// <summary>翻訳キー・代替ラベル・表示色を指定して凡例の項目を作る。</summary>
            public LegendEntry(string key, string fallbackLabel, Color color)
            {
                Key = key;
                FallbackLabel = fallbackLabel;
                Color = color;
            }

            /// <summary>現在の言語に翻訳したラベルを返す。</summary>
            public string GetLabel()
            {
                return Loc.T(Key, FallbackLabel);
            }
        }

        /// <summary>頭の色。</summary>
        public static readonly Color Head = new Color(1.00f, 1.00f, 1.00f, 0.90f);
        /// <summary>首の色。</summary>
        public static readonly Color Neck = new Color(1.00f, 0.55f, 0.75f, 0.90f);
        /// <summary>胸郭の色。</summary>
        public static readonly Color Chest = new Color(0.75f, 0.35f, 0.95f, 0.90f);
        /// <summary>胸（左右共通）の色。</summary>
        public static readonly Color Bust = new Color(1.00f, 0.35f, 0.65f, 0.90f);
        /// <summary>肩（左右共通）の色。</summary>
        public static readonly Color Shoulder = new Color(0.45f, 1.00f, 0.55f, 0.90f);
        /// <summary>上腕（左右共通）の色。</summary>
        public static readonly Color UpperArm = new Color(0.25f, 0.90f, 0.45f, 0.90f);
        /// <summary>前腕（左右共通）の色。</summary>
        public static readonly Color Forearm = new Color(0.10f, 0.80f, 0.75f, 0.90f);
        /// <summary>手（左右共通）の色。</summary>
        public static readonly Color Hand = new Color(0.20f, 1.00f, 0.85f, 0.90f);
        /// <summary>腰まわり（Waist カテゴリ）の色。</summary>
        public static readonly Color Waist = Color.cyan;
        /// <summary>尻の色。</summary>
        public static readonly Color Butt = new Color(1.00f, 0.45f, 0.10f, 0.95f);
        /// <summary>太ももとふくらはぎ（Thigh カテゴリ）の色。</summary>
        public static readonly Color Thigh = Color.yellow;
        /// <summary>内側に閉じ込める反転コライダーの色。</summary>
        public static readonly Color Inverse = Color.magenta;
        /// <summary>床など、ほかのどの分類にも当てはまらないコライダーの色。</summary>
        public static readonly Color Other = new Color(0.80f, 0.80f, 0.80f, 0.80f);

        /// <summary>凡例に表示する 13 項目。並び順がそのまま表示順になる。</summary>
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

        /// <summary>部位マスクに対応する表示色を返す。複数の部位を含む場合は、先に判定した部位の色になる。</summary>
        /// <param name="mask">色を調べる部位。</param>
        /// <param name="isInverse">反転コライダーか。true なら部位によらず <c>Inverse</c> の色を返す。</param>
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
