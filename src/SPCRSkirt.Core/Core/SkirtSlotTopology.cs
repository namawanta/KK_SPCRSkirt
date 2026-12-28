using System;
using System.Collections.Generic;

namespace SPCRSkirt.Core
{
    /// <summary>スカート系スロットの所有形態（2 系統分離モデル）。</summary>
    public enum SkirtSlotKind
    {
        /// <summary>系統 A: 体側共用ボーンを参照するスロット。</summary>
        SharedBodySkirt = 0,     // 系統A: 体側共用 cf_j_sk_* / cm_j_sk_* を参照
        /// <summary>系統 B-1: 衣装側の独立ボーンを持つスロット。</summary>
        IndependentCloth = 1,    // 系統B-1: objClothes 配下の独立ボーン群
        /// <summary>系統 B-2: アクセサリ側の独立ボーンを持つスロット。</summary>
        IndependentAccessory = 2 // 系統B-2: アクセサリ枠配下の独立ボーン群
    }

    /// <summary>アタッチ先の体領域分類。</summary>
    public enum SkirtAttachRegion
    {
        /// <summary>分類できない、または未指定。</summary>
        Unknown = 0,
        /// <summary>腰から下の領域。</summary>
        WaistLowerBody = 1,  // 腰・股・脚・足首系アタッチ（スカート既定候補）
        /// <summary>頭部を除く上半身の領域。</summary>
        UpperBody = 2,       // 首・胸・背中・肩・腕・手系アタッチ（既定 Exclude）
        /// <summary>頭部の領域。</summary>
        Head = 3             // 頭・髪・顔・耳・鼻・口・眼鏡系アタッチ（既定 Exclude）
    }

    /// <summary>チェーン根の 2D 配置トポロジ。</summary>
    public enum SkirtChainTopology
    {
        /// <summary>未判別。</summary>
        Unknown = 0,
        /// <summary>リング状の配置。</summary>
        Ring = 1,       // 円周・筒状（2D 放射配置）
        /// <summary>開いたシート状の配置。</summary>
        OpenSheet = 2   // 直線・浅い弧・開いたシート状（1D 主軸配置）
    }

    /// <summary>Unity 非依存の簡易 3D ベクトル（オフラインテスト・.NET 3.5 互換）。</summary>
    public struct SkirtV3
    {
        /// <summary>X 成分。</summary>
        public float X;
        /// <summary>Y 成分。</summary>
        public float Y;
        /// <summary>Z 成分。</summary>
        public float Z;

        /// <summary>各成分を指定して生成する。</summary>
        public SkirtV3(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        /// <summary>成分ごとの差を返す。</summary>
        public static SkirtV3 operator -(SkirtV3 a, SkirtV3 b)
        {
            return new SkirtV3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        }

        /// <summary>ベクトルの長さ。</summary>
        public float Magnitude
        {
            get { return (float)Math.Sqrt(X * X + Y * Y + Z * Z); }
        }
    }

    /// <summary>Unity 非依存の簡易クォータニオン。</summary>
    public struct SkirtQuat
    {
        /// <summary>X 成分（虚部）。</summary>
        public float X;
        /// <summary>Y 成分（虚部）。</summary>
        public float Y;
        /// <summary>Z 成分（虚部）。</summary>
        public float Z;
        /// <summary>W 成分（実部）。</summary>
        public float W;

        /// <summary>各成分を指定して生成する。</summary>
        public SkirtQuat(float x, float y, float z, float w)
        {
            X = x;
            Y = y;
            Z = z;
            W = w;
        }

        /// <summary>無回転を表す単位クォータニオン。</summary>
        public static SkirtQuat Identity
        {
            get { return new SkirtQuat(0f, 0f, 0f, 1f); }
        }

        /// <summary>ベクトルに逆回転（共役）を適用する。入力は単位クォータニオンを仮定。</summary>
        public SkirtV3 InverseRotate(SkirtV3 v)
        {
            // 単位クォータニオンでは q^-1 = 共役なので、(-x,-y,-z,w) で v を回転する。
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
        /// <summary>初期状態で除外（Exclude）するか。</summary>
        public bool Exclude;
        /// <summary>判定理由を示す診断用の識別文字列。</summary>
        public string Reason;
    }

    /// <summary>取り付け先キー 1 件と、その分類済みの部位の組。</summary>
    /// <typeparam name="TKey">取り付け先キーの型（ゲーム側の列挙型）。</typeparam>
    public struct SkirtAttachKeyEntry<TKey>
    {
        /// <summary>取り付け先キー。</summary>
        public readonly TKey Key;
        /// <summary>キーを分類した部位。</summary>
        public readonly SkirtAttachRegion Region;

        /// <summary>キーと部位を指定して初期化する。</summary>
        public SkirtAttachKeyEntry(TKey key, SkirtAttachRegion region)
        {
            Key = key;
            Region = region;
        }
    }

    /// <summary>スロットのアタッチ先・腰との位置関係から、スカート候補としての初期状態を判定する純 C# ロジック。</summary>
    public static class SkirtSlotClassifier
    {
        /// <summary>体幹基準長を算出できない場合の既定値。</summary>
        public const float DefaultTrunkLength = 0.50f;
        /// <summary>腰近傍とみなす正規化高さの下限。</summary>
        public const float WindowYMin = -0.90f;
        /// <summary>腰近傍とみなす正規化高さの上限。</summary>
        public const float WindowYMax = 0.60f;
        /// <summary>腰近傍とみなす正規化水平距離の上限。</summary>
        public const float WindowHorizontalMax = 0.70f;
        /// <summary>腰近傍とみなす正規化 3D 距離の上限。</summary>
        public const float WindowDistanceMax = 0.95f;
        /// <summary>頭寄り判定の倍率。頭までの距離が「腰までの距離 × この値」未満なら腰近傍から除外する。</summary>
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

        /// <summary>
        /// 列挙型の全項目を部位へ分類し、部位が決まった項目だけを元の順序で並べた配列を作る。
        /// 名前で決まらない項目は、ゲーム側の頭判定に当たれば頭とし、それでも不明なら除く。
        /// 値をキーへ変換できない項目も除く。名前と値の数が違う場合は、短い方に合わせる。
        /// </summary>
        /// <typeparam name="TKey">取り付け先キーの型（列挙型）。</typeparam>
        /// <param name="names">項目の名前。<paramref name="values"/> と同じ順序で並べる。</param>
        /// <param name="values">
        /// 項目の値。他プラグインが <see cref="Enum.GetValues"/> の結果を差し替えることがあるため、
        /// <typeparamref name="TKey"/> の配列に限らず、基底整数型や object の配列も受け取る。
        /// </param>
        /// <param name="isPartsOfHead">ゲーム側の頭判定。null なら使わない。</param>
        public static SkirtAttachKeyEntry<TKey>[] BuildAttachKeyTable<TKey>(
            string[] names, Array values, Func<string, bool> isPartsOfHead)
        {
            if (names == null || values == null) return new SkirtAttachKeyEntry<TKey>[0];
            int count = Math.Min(names.Length, values.Length);
            var entries = new List<SkirtAttachKeyEntry<TKey>>(count);
            for (int i = 0; i < count; i++)
            {
                string n = names[i];
                SkirtAttachRegion region = n == "HeadParent" || n == "HairParent"
                    ? SkirtAttachRegion.Head
                    : ClassifyAttachKey(n);
                if (region == SkirtAttachRegion.Unknown && isPartsOfHead != null && isPartsOfHead(n))
                    region = SkirtAttachRegion.Head;
                TKey key;
                if (region != SkirtAttachRegion.Unknown && TryConvertAttachKey(values.GetValue(i), out key))
                    entries.Add(new SkirtAttachKeyEntry<TKey>(key, region));
            }
            return entries.ToArray();
        }

        /// <summary>
        /// ボックス化された列挙値または整数値をキーへ変換する。null やそれ以外の型では false。
        /// <see cref="Enum.ToObject(Type, object)"/> は実行環境によって小数なども受け付けるため、先に型を確かめる。
        /// </summary>
        private static bool TryConvertAttachKey<TKey>(object raw, out TKey key)
        {
            key = default(TKey);
            if (raw == null) return false;
            if (raw is TKey)
            {
                key = (TKey)raw;
                return true;
            }
            // 列挙値の TypeCode は基底整数型になる。SByte から UInt64 までが整数型。
            TypeCode code = Type.GetTypeCode(raw.GetType());
            if (code < TypeCode.SByte || code > TypeCode.UInt64) return false;
            try
            {
                key = (TKey)Enum.ToObject(typeof(TKey), raw);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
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

        /// <summary>領域の除外優先度を返す（値が大きいほど優先）。</summary>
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
