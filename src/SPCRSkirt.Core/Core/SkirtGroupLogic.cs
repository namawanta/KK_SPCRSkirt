using System;
using System.Collections.Generic;

namespace SPCRSkirt.Core
{
    /// <summary>
    /// キャラ共通 BodyMesh コライダーの部位ビット集合。
    /// 名前文字列による部位判定（"arm" / "hand" Containing 検索）は禁止とし、
    /// OuterPusher 判定は本型の一意な真実とする。
    /// </summary>
    [Flags]
    public enum BodyColliderPartMask : uint
    {
        /// <summary>対象部位なし。</summary>
        None = 0,
        /// <summary>頭。</summary>
        Head = 1u << 0,
        /// <summary>首。</summary>
        Neck = 1u << 1,
        /// <summary>胸郭・背中。</summary>
        Chest = 1u << 2,          // 胸郭・背中 (spine02 / spine03)
        /// <summary>左胸。</summary>
        BustL = 1u << 3,         // 左胸 (cf_j_bust01_L)
        /// <summary>右胸。</summary>
        BustR = 1u << 4,         // 右胸 (cf_j_bust01_R)
        /// <summary>上腰。</summary>
        UpperWaist = 1u << 5,    // 上腰 (spine01)
        /// <summary>腰。</summary>
        Waist = 1u << 6,         // 腰 (waist01)
        /// <summary>骨盤。</summary>
        Pelvis = 1u << 7,        // 骨盤 (waist02)
        /// <summary>左尻。</summary>
        ButtL = 1u << 8,
        /// <summary>右尻。</summary>
        ButtR = 1u << 9,
        /// <summary>左肩。</summary>
        ShoulderL = 1u << 10,
        /// <summary>右肩。</summary>
        ShoulderR = 1u << 11,
        /// <summary>左上腕。</summary>
        UpperArmL = 1u << 12,
        /// <summary>右上腕。</summary>
        UpperArmR = 1u << 13,
        /// <summary>左前腕。</summary>
        ForearmL = 1u << 14,
        /// <summary>右前腕。</summary>
        ForearmR = 1u << 15,
        /// <summary>左手。</summary>
        HandL = 1u << 16,
        /// <summary>右手。</summary>
        HandR = 1u << 17,
        /// <summary>左腿。</summary>
        ThighL = 1u << 18,
        /// <summary>右腿。</summary>
        ThighR = 1u << 19,
        /// <summary>左ふくらはぎ。</summary>
        CalfL = 1u << 20,
        /// <summary>右ふくらはぎ。</summary>
        CalfR = 1u << 21,
        /// <summary>床。</summary>
        Floor = 1u << 22,        // 半径 100m の床球 (cf_j_root / cm_j_root ホスト)

        // OuterPusher（第2層片面押し込み対象）は明示ビット集合で定義（名前文字列検索は禁止）
        /// <summary>OuterPusher の対象部位（両前腕・両手）。</summary>
        OuterPusherParts = ForearmL | ForearmR | HandL | HandR,

        // ワンクリックプリセット（UpperWaist を LowerBodyPreset に含めないのは前屈時干渉回避のため意図的）
        /// <summary>下半身と床のプリセット（上腰は含まない）。</summary>
        LowerBodyPreset = Waist | Pelvis | ButtL | ButtR | ThighL | ThighR | CalfL | CalfR | Floor,
        /// <summary>上半身と頭のプリセット（前腕・手・上腰は含まない）。</summary>
        UpperHeadPreset = Head | Neck | Chest | BustL | BustR | ShoulderL | ShoulderR | UpperArmL | UpperArmR,
        /// <summary>前腕と手のプリセット。</summary>
        ArmsHandsPreset = ForearmL | ForearmR | HandL | HandR,
        /// <summary>全部位のプリセット。</summary>
        FullBodyPreset = LowerBodyPreset | UpperHeadPreset | UpperWaist | ArmsHandsPreset
    }

    /// <summary>系統 A（体側共用 sk_*）の自動共有／クローン分離判定結果。</summary>
    public struct SharedBodyPlan
    {
        /// <summary>true ならグループごとのクローン分離が必要。</summary>
        public bool RequiresCloneSeparation;
        /// <summary>クローン不要時の共有ドライブ対象グループ（空文字＝対象なし）。</summary>
        public string PrimaryGroupId;
        /// <summary>所属グループが存在する系統 A スロット数。</summary>
        public int ActiveSlotCount;
        /// <summary>未所属（OFF）の系統 A スロット数。</summary>
        public int UnassignedSlotCount;
        /// <summary>所属先グループの種類数。</summary>
        public int DistinctGroupCount;
    }

    /// <summary>部位 1 件の L1 / L2 有効判定結果。</summary>
    public struct ColliderPartState
    {
        /// <summary>部位自体が OuterPusher 対象（前腕・手のみ true）。</summary>
        public bool IsOuterPusherPart;
        /// <summary>グループマスク・マスターミュート・ホスト骨活性のすべてを満たすか。</summary>
        public bool ActiveInGroup;
        /// <summary>第 2 層（メッシュ変形）がグループ単位で実効か。</summary>
        public bool EffectiveLayer2;
        /// <summary>第 2 層片面押し込みとして扱うか。</summary>
        public bool TreatAsOuterPusher;
        /// <summary>第 1 層（ボーン物理）で有効か。</summary>
        public bool Layer1Enabled;
        /// <summary>第 2 層片面押し込みとして有効か。</summary>
        public bool Layer2OuterPusherEnabled;
    }

    /// <summary>1 本鎖など横拘束を抑止すべき場合の拘束ゲート。</summary>
    public struct ChainConstraintFlags
    {
        /// <summary>横拘束（構造横・曲げ横・せん断）を無効にするか。</summary>
        public bool DisableHorizontal;
        /// <summary>ループ接続を無効にするか。</summary>
        public bool DisableLoop;
        /// <summary>リングの AntiTwist を無効にするか。</summary>
        public bool DisableRingAntiTwist;
        /// <summary>SurfaceFace を無効にするか。</summary>
        public bool DisableSurfaceFace;
    }

    /// <summary>
    /// グループ管理・共有コライダー判定の純 C# コア（Unity 非依存・.NET 3.5 互換）。
    /// オフラインテスト（セクション (u)）の対象。
    /// </summary>
    public static class SkirtGroupLogic
    {
        /// <summary>BodyMesh コライダーの部位数（全 23 部位）。</summary>
        public const int BodyPartCount = 23;

        /// <summary>固定インデックス順の部位配列（プール・マスク UI 共通）。</summary>
        private static readonly BodyColliderPartMask[] OrderedParts =
        {
            BodyColliderPartMask.Head,
            BodyColliderPartMask.Neck,
            BodyColliderPartMask.Chest,
            BodyColliderPartMask.BustL,
            BodyColliderPartMask.BustR,
            BodyColliderPartMask.UpperWaist,
            BodyColliderPartMask.Waist,
            BodyColliderPartMask.Pelvis,
            BodyColliderPartMask.ButtL,
            BodyColliderPartMask.ButtR,
            BodyColliderPartMask.ShoulderL,
            BodyColliderPartMask.ShoulderR,
            BodyColliderPartMask.UpperArmL,
            BodyColliderPartMask.UpperArmR,
            BodyColliderPartMask.ForearmL,
            BodyColliderPartMask.ForearmR,
            BodyColliderPartMask.HandL,
            BodyColliderPartMask.HandR,
            BodyColliderPartMask.ThighL,
            BodyColliderPartMask.ThighR,
            BodyColliderPartMask.CalfL,
            BodyColliderPartMask.CalfR,
            BodyColliderPartMask.Floor
        };

        /// <summary>固定インデックス順で部位を取得する（範囲外は <see cref="BodyColliderPartMask.None"/>）。</summary>
        public static BodyColliderPartMask GetPartAtIndex(int index)
        {
            if (index < 0 || index >= OrderedParts.Length) return BodyColliderPartMask.None;
            return OrderedParts[index];
        }

        /// <summary>固定インデックス順の部位配列をコピーして返す（呼び出し側が所有）。</summary>
        public static BodyColliderPartMask[] CreateOrderedParts()
        {
            var copy = new BodyColliderPartMask[OrderedParts.Length];
            Array.Copy(OrderedParts, copy, OrderedParts.Length);
            return copy;
        }

        /// <summary>
        /// 系統 A（体側共用 cf_j_sk_* / cm_j_sk_*）の自動共有／クローン分離を判定する。
        /// </summary>
        /// <param name="slotGroupIds">系統 A スロットごとの所属グループ ID（null / 空文字＝未所属＝OFF）。</param>
        public static SharedBodyPlan ResolveSharedBodyPlan(IList<string> slotGroupIds)
        {
            var plan = new SharedBodyPlan();
            plan.PrimaryGroupId = string.Empty;

            if (slotGroupIds == null || slotGroupIds.Count == 0) return plan;

            int unassigned = 0;
            string primary = null;
            var distinct = new List<string>();

            for (int i = 0; i < slotGroupIds.Count; i++)
            {
                string gid = slotGroupIds[i];
                if (string.IsNullOrEmpty(gid))
                {
                    unassigned++;
                    continue;
                }
                plan.ActiveSlotCount++;
                if (primary == null) primary = gid;
                if (!distinct.Contains(gid)) distinct.Add(gid);
            }

            plan.UnassignedSlotCount = unassigned;
            plan.DistinctGroupCount = distinct.Count;

            if (plan.ActiveSlotCount == 0)
            {
                // 系統 A に所属スロットが 1 つも無い＝駆動対象自体が無い（クローン不要）。
                return plan;
            }

            // A_off が 1 つ以上、または A_active が複数グループに分散 → グループ別クローン分離。
            plan.RequiresCloneSeparation = unassigned > 0 || distinct.Count > 1;
            plan.PrimaryGroupId = plan.RequiresCloneSeparation ? string.Empty : (primary ?? string.Empty);
            return plan;
        }

        /// <summary>
        /// グループ g・部位 part の L1 / L2 有効判定。
        /// </summary>
        public static ColliderPartState EvaluateColliderPartState(
            BodyColliderPartMask part,
            BodyColliderPartMask groupMask,
            BodyColliderPartMask disabledParts,
            bool hostBoneActive,
            bool globalEnableSurfaceDeform,
            bool groupEnableSurfaceDeform,
            bool useHandArmOuterPusher)
        {
            var state = new ColliderPartState();
            state.IsOuterPusherPart = (part & BodyColliderPartMask.OuterPusherParts) != 0;

            // グループマスクからマスターミュート部位を差し引く。
            BodyColliderPartMask effective = groupMask & ~disabledParts;
            state.ActiveInGroup = (part & effective) != 0 && hostBoneActive;

            state.EffectiveLayer2 = globalEnableSurfaceDeform && groupEnableSurfaceDeform;
            state.TreatAsOuterPusher = state.EffectiveLayer2 && useHandArmOuterPusher && state.IsOuterPusherPart;
            state.Layer1Enabled = state.ActiveInGroup && !state.TreatAsOuterPusher;
            state.Layer2OuterPusherEnabled = state.ActiveInGroup && state.TreatAsOuterPusher;
            return state;
        }

        /// <summary>1 本鎖では横拘束（構造横・曲げ横・せん断）を抑止する。</summary>
        public static bool ShouldDisableHorizontalConstraints(int chainCount)
        {
            return chainCount < 2;
        }

        /// <summary>1 本鎖の拘束ゲート一式（横拘束・ループ・AntiTwist・SurfaceFace を強制 OFF）。</summary>
        public static ChainConstraintFlags ResolveChainConstraintFlags(int chainCount)
        {
            var flags = new ChainConstraintFlags();
            bool single = ShouldDisableHorizontalConstraints(chainCount);
            flags.DisableHorizontal = single;
            flags.DisableLoop = single;
            flags.DisableRingAntiTwist = single;
            flags.DisableSurfaceFace = single;
            return flags;
        }

        /// <summary>
        /// 1 本鎖時の RootBone 解決（純 C# 判定部）。
        /// 実 Transform の解決は Unity 側（<c>SkirtDetector</c>）で行うため、ここでは
        /// 「1 本鎖ならチェーン根の親を RootBone とする」ルールの妥当性のみを返す。
        /// </summary>
        /// <param name="chainCount">グループのチェーン本数。</param>
        /// <param name="hasParentBone">チェーン根に親ボーンがあるか。</param>
        public static bool ShouldUseChainParentAsRootBone(int chainCount, bool hasParentBone)
        {
            if (chainCount < 2) return hasParentBone;
            return false;
        }

        /// <summary>
        /// 外部 DynamicBoneCollider の GameObject 名から部位マスクへの純 C# 分類。
        /// 半径による Floor 判定は <see cref="ResolveExternalColliderPart"/> 側で行う。
        /// 判定順・キーワードは旧 ColliderBridge.ClassifyPart(string,float) の名前分岐と完全一致させる。
        /// </summary>
        public static BodyColliderPartMask ClassifyExternalColliderPartByName(string goName)
        {
            if (string.IsNullOrEmpty(goName)) return BodyColliderPartMask.None;
            if (goName.IndexOf("cf_j_root", StringComparison.OrdinalIgnoreCase) >= 0 ||
                goName.IndexOf("cm_j_root", StringComparison.OrdinalIgnoreCase) >= 0 ||
                goName.IndexOf("Floor", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return BodyColliderPartMask.Floor;
            }

            // 長い名称から先に判定する（"forearm" は "arm" より優先、UpperArm は OuterPusher ではない）。
            if (goName.IndexOf("forearm", StringComparison.OrdinalIgnoreCase) >= 0) return BodyColliderPartMask.ForearmL | BodyColliderPartMask.ForearmR;
            if (goName.IndexOf("hand", StringComparison.OrdinalIgnoreCase) >= 0) return BodyColliderPartMask.HandL | BodyColliderPartMask.HandR;
            if (goName.IndexOf("upperarm", StringComparison.OrdinalIgnoreCase) >= 0 ||
                goName.IndexOf("arm00", StringComparison.OrdinalIgnoreCase) >= 0 ||
                goName.IndexOf("arm01", StringComparison.OrdinalIgnoreCase) >= 0) return BodyColliderPartMask.UpperArmL | BodyColliderPartMask.UpperArmR;
            if (goName.IndexOf("shoulder", StringComparison.OrdinalIgnoreCase) >= 0) return BodyColliderPartMask.ShoulderL | BodyColliderPartMask.ShoulderR;
            if (goName.IndexOf("bust", StringComparison.OrdinalIgnoreCase) >= 0) return BodyColliderPartMask.BustL | BodyColliderPartMask.BustR;
            if (goName.IndexOf("thigh", StringComparison.OrdinalIgnoreCase) >= 0 ||
                goName.IndexOf("leg", StringComparison.OrdinalIgnoreCase) >= 0 ||
                goName.IndexOf("knee", StringComparison.OrdinalIgnoreCase) >= 0 ||
                goName.IndexOf("calf", StringComparison.OrdinalIgnoreCase) >= 0) return BodyColliderPartMask.ThighL | BodyColliderPartMask.ThighR;
            if (goName.IndexOf("siri", StringComparison.OrdinalIgnoreCase) >= 0 ||
                goName.IndexOf("hip", StringComparison.OrdinalIgnoreCase) >= 0 ||
                goName.IndexOf("butt", StringComparison.OrdinalIgnoreCase) >= 0) return BodyColliderPartMask.ButtL | BodyColliderPartMask.ButtR;
            if (goName.IndexOf("waist", StringComparison.OrdinalIgnoreCase) >= 0 ||
                goName.IndexOf("berry", StringComparison.OrdinalIgnoreCase) >= 0 ||
                goName.IndexOf("spine", StringComparison.OrdinalIgnoreCase) >= 0 ||
                goName.IndexOf("dan", StringComparison.OrdinalIgnoreCase) >= 0 ||
                goName.IndexOf("pelvis", StringComparison.OrdinalIgnoreCase) >= 0) return BodyColliderPartMask.Waist | BodyColliderPartMask.Pelvis | BodyColliderPartMask.UpperWaist;
            return BodyColliderPartMask.None;
        }

        /// <summary>
        /// 名前分類済みマスクと実行時半径から最終部位を確定する。
        /// rawRadius &gt;= 50 の床球は名前によらず Floor。それ以外は名前分類結果を維持する。
        /// </summary>
        public static BodyColliderPartMask ResolveExternalColliderPart(BodyColliderPartMask cachedNamePart, float rawRadius)
        {
            if (rawRadius >= 50f) return BodyColliderPartMask.Floor;
            return cachedNamePart;
        }
    }
}
