using System;
using System.Collections.Generic;

namespace SPCRSkirt.Core
{
    /// <summary>スカート系スロットの所有形態（2 系統分離モデル）。</summary>
    public enum SkirtSlotKind
    {
        SharedBodySkirt = 0,     // 系統A: 体側共用 cf_j_sk_* / cm_j_sk_* を参照
        IndependentCloth = 1,    // 系統B-1: objClothes 配下の独立ボーン群
        IndependentAccessory = 2 // 系統B-2: アクセサリ枠配下の独立ボーン群
    }

    /// <summary>アタッチ先の体領域分類。</summary>
    public enum SkirtAttachRegion
    {
        Unknown = 0,
        WaistLowerBody = 1,  // 腰・股・脚・足首系アタッチ（スカート既定候補）
        UpperBody = 2,       // 首・胸・背中・肩・腕・手系アタッチ（既定 Exclude）
        Head = 3             // 頭・髪・顔・耳・鼻・口・眼鏡系アタッチ（既定 Exclude）
    }

    /// <summary>チェーン根の 2D 配置トポロジ。</summary>
    public enum SkirtChainTopology
    {
        Unknown = 0,
        Ring = 1,       // 円周・筒状（2D 放射配置）
        OpenSheet = 2   // 直線・浅い弧・開いたシート状（1D 主軸配置）
    }

    /// <summary>Unity 非依存の簡易 3D ベクトル（オフラインテスト・.NET 3.5 互換）。</summary>
    public struct SkirtV3
    {
        public float X;
        public float Y;
        public float Z;

        public SkirtV3(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static SkirtV3 operator -(SkirtV3 a, SkirtV3 b)
        {
            return new SkirtV3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        }

        public float Magnitude
        {
            get { return (float)Math.Sqrt(X * X + Y * Y + Z * Z); }
        }
    }

    /// <summary>Unity 非依存の簡易クォータニオン。</summary>
    public struct SkirtQuat
    {
        public float X;
        public float Y;
        public float Z;
        public float W;

        public SkirtQuat(float x, float y, float z, float w)
        {
            X = x;
            Y = y;
            Z = z;
            W = w;
        }

        public static SkirtQuat Identity
        {
            get { return new SkirtQuat(0f, 0f, 0f, 1f); }
        }

        /// <summary>ベクトルに逆回転（共役）を適用する。入力は単位クォータニオンを仮定。</summary>
        public SkirtV3 InverseRotate(SkirtV3 v)
        {
            // q^-1 = conjugate for unit quaternion; rotate v by (-x,-y,-z,w).
            float qx = -X, qy = -Y, qz = -Z, qw = W;
            float tx = 2f * (qy * v.Z - qz * v.Y);
            float ty = 2f * (qz * v.X - qx * v.Z);
            float tz = 2f * (qx * v.Y - qy * v.X);
            return new SkirtV3(
                v.X + qw * tx + (qy * tz - qz * ty),
                v.Y + qw * ty + (qz * tx - qx * tz),
                v.Z + qw * tz + (qx * ty - qy * tx));
        }
    }

    /// <summary>初期状態判定の結果（Unity / Config 非依存）。</summary>
    public struct SkirtDefaultModeDecision
    {
        public bool Exclude;
        public string Reason;
    }

    public static class SkirtSlotClassifier
    {
        public const float DefaultTrunkLength = 0.50f;
        public const float WindowYMin = -0.90f;
        public const float WindowYMax = 0.60f;
        public const float WindowHorizontalMax = 0.70f;
        public const float WindowDistanceMax = 0.95f;
        public const float HeadCloserFactor = 1.15f;

        // ---- アタッチキー分類 -------------------------------------------------------------

        private static readonly string[] HeadPrefixes =
        {
            "a_n_hair", "a_n_head", "a_n_earrings", "a_n_megane", "a_n_nose", "a_n_mouth", "a_n_face"
        };

        private static readonly string[] UpperPrefixes =
        {
            "a_n_neck", "a_n_bust", "a_n_nip", "a_n_back", "a_n_shoulder", "a_n_elbo", "a_n_arm",
            "a_n_wrist", "a_n_hand", "a_n_ind_", "a_n_mid_", "a_n_ring_",
            "k_f_hand", "k_f_shoulder"
        };

        private static readonly string[] LowerPrefixes =
        {
            "a_n_waist", "a_n_leg", "a_n_knee", "a_n_ankle", "a_n_heel", "a_n_dan", "a_n_kokan", "a_n_ana"
        };

        // cf_/cm_ + {j,s,d,...}_ を除去した後の骨格名プレフィックス。
        private static readonly string[] BoneHeadPrefixes = { "head", "face", "hair" };
        private static readonly string[] BoneUpperPrefixes =
        {
            "neck", "spine02", "spine03", "shoulder", "arm", "forearm", "hand", "bust", "clavicle"
        };
        private static readonly string[] BoneLowerPrefixes =
        {
            "waist", "hips", "thigh", "leg", "foot", "toes", "kokan", "ana", "siri"
        };

        /// <summary>
        /// AccessoryParentKey（a_n_*）・標準ボーン名（cf_j_* / cm_j_*）を体領域へ分類する純関数。
        /// </summary>
        public static SkirtAttachRegion ClassifyAttachKey(string keyName)
        {
            if (string.IsNullOrEmpty(keyName)) return SkirtAttachRegion.Unknown;

            string n = keyName;
            if (StartsWithAny(n, HeadPrefixes)) return SkirtAttachRegion.Head;
            if (StartsWithAny(n, UpperPrefixes)) return SkirtAttachRegion.UpperBody;
            if (StartsWithAny(n, LowerPrefixes)) return SkirtAttachRegion.WaistLowerBody;

            // cf_j_head / cm_j_neck / cf_s_bust など
            if (n.Length > 5 && n[2] == '_' && n[4] == '_' &&
                (n[1] == 'f' || n[1] == 'm') && n[0] == 'c')
            {
                string bone = n.Substring(5);
                if (StartsWithAny(bone, BoneHeadPrefixes)) return SkirtAttachRegion.Head;
                if (StartsWithAny(bone, BoneUpperPrefixes)) return SkirtAttachRegion.UpperBody;
                if (StartsWithAny(bone, BoneLowerPrefixes)) return SkirtAttachRegion.WaistLowerBody;
            }

            return SkirtAttachRegion.Unknown;
        }

        private static bool StartsWithAny(string s, string[] prefixes)
        {
            for (int i = 0; i < prefixes.Length; i++)
            {
                if (s.StartsWith(prefixes[i], StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>
        /// 複数の領域のうち最も除外優先度が高いものを返す（Head &gt; UpperBody &gt; WaistLowerBody &gt; Unknown）。
        /// </summary>
        public static SkirtAttachRegion Merge(SkirtAttachRegion a, SkirtAttachRegion b)
        {
            return Priority(a) >= Priority(b) ? a : b;
        }

        private static int Priority(SkirtAttachRegion r)
        {
            switch (r)
            {
                case SkirtAttachRegion.Head: return 3;
                case SkirtAttachRegion.UpperBody: return 2;
                case SkirtAttachRegion.WaistLowerBody: return 1;
                default: return 0;
            }
        }

        // ---- 体幹基準長 -------------------------------------------------------------------

        /// <summary>体幹基準長 L = |head - waist01|。取得不能・極小値は <see cref="DefaultTrunkLength"/>。</summary>
        public static float ComputeTrunkLength(bool hasHead, SkirtV3 head, SkirtV3 waist)
        {
            if (!hasHead) return DefaultTrunkLength;
            float l = (head - waist).Magnitude;
            if (float.IsNaN(l) || float.IsInfinity(l) || l < 0.05f) return DefaultTrunkLength;
            return l;
        }

        // ---- スケール正規化 3D 腰近傍判定 --------------------------------------------------

        /// <summary>
        /// ワールド空間＋体幹基準長で正規化した 3D 腰近傍判定。
        /// 腰基準ベクトルを waistRotation の逆回転でローカル化（スケール除算なし）し、L で正規化する。
        /// </summary>
        public static bool IsNearWaist3DNormalized(
            SkirtV3 centerWorld,
            SkirtV3 waistPos,
            SkirtQuat waistRotation,
            float trunkLength,
            bool hasHead,
            SkirtV3 headPos,
            out string reason)
        {
            reason = string.Empty;
            float L = trunkLength > 1e-4f ? trunkLength : DefaultTrunkLength;

            SkirtV3 d = centerWorld - waistPos;
            SkirtV3 local = waistRotation.InverseRotate(d);
            float nx = local.X / L;
            float ny = local.Y / L;
            float nz = local.Z / L;
            float horiz = (float)Math.Sqrt(nx * nx + nz * nz);
            float dist = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);

            if (ny < WindowYMin || ny > WindowYMax)
            {
                reason = "FarFromWaist(y=" + ny.ToString("F2") + ")";
                return false;
            }
            if (horiz > WindowHorizontalMax)
            {
                reason = "FarFromWaist(h=" + horiz.ToString("F2") + ")";
                return false;
            }
            if (dist > WindowDistanceMax)
            {
                reason = "FarFromWaist(d=" + dist.ToString("F2") + ")";
                return false;
            }

            if (hasHead)
            {
                float toHead = (centerWorld - headPos).Magnitude;
                float toWaist = d.Magnitude;
                if (toHead < toWaist * HeadCloserFactor)
                {
                    reason = "FarFromWaist(nearHead)";
                    return false;
                }
            }

            return true;
        }

        // ---- 初期状態（DefaultMode）判定 ---------------------------------------------------

        /// <summary>
        /// 計画書 4.5 の判定テーブル（ユーザー設定未指定時）。上から順に評価。
        /// <paramref name="nearWaist"/> は系統 B-2 でのみ参照される。
        /// </summary>
        public static SkirtDefaultModeDecision ResolveDefaultMode(
            SkirtSlotKind kind,
            bool enableModHeuristic,
            bool dbEnabled,
            SkirtAttachRegion region,
            int chainCount,
            int minChains,
            bool nearWaist,
            string nearWaistReason)
        {
            var d = new SkirtDefaultModeDecision();
            if (kind == SkirtSlotKind.SharedBodySkirt)
            {
                d.Exclude = false;
                d.Reason = "SharedBodySkirt";
                return d;
            }

            if (!enableModHeuristic)
            {
                d.Exclude = true;
                d.Reason = "ModHeuristicDisabled";
                return d;
            }
            if (!dbEnabled)
            {
                d.Exclude = true;
                d.Reason = "DisabledDB(noShake/DBDE)";
                return d;
            }
            if (region == SkirtAttachRegion.Head || region == SkirtAttachRegion.UpperBody)
            {
                d.Exclude = true;
                d.Reason = "Attach(" + region + ")";
                return d;
            }
            if (chainCount < minChains)
            {
                d.Exclude = true;
                d.Reason = "BelowMinChains(" + chainCount + "<" + minChains + ")";
                return d;
            }
            if (kind == SkirtSlotKind.IndependentCloth)
            {
                d.Exclude = false;
                d.Reason = "ClothModDefault";
                return d;
            }
            if (!nearWaist)
            {
                d.Exclude = true;
                d.Reason = string.IsNullOrEmpty(nearWaistReason) ? "FarFromWaist" : nearWaistReason;
                return d;
            }
            d.Exclude = false;
            d.Reason = "WaistAccessorySkirt";
            return d;
        }
    }
}
