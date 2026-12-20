using System;
using System.Collections.Generic;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
using SPCRSkirt.Timeline;

/// <summary>
/// オフライン回帰テスト セクション (u)。
/// GROUP_AND_COLLIDER_ARCHITECTURE_PLAN.md Section 8.2 の検証範囲 6 項目に対応する。
/// </summary>
internal static partial class Program
{
    private static void TestGroupColliderArchitecture()
    {
        Console.WriteLine("== (u) Group &amp; collider architecture: shared-body plan / L1-L2 mask / single chain / chain mapping / timeline key / schema v14 ==");

        TestU1_ResolveSharedBodyPlan();
        TestU2_EvaluateColliderPartState();
        TestU3_SingleChainConstraintGates();
        TestU4_MapChainAcrossTopology();
        TestU5_TimelineGroupKey();
        TestU6_SchemaV14Config();
        TestU7_DefaultGroupDedup();
    }

    // ---- (u)-7: EnsureGroupsNormalized の既定 "skirt" 重複除去（監査 CRUX-AUDIT 2-A 回帰） ----
    private static void TestU7_DefaultGroupDedup()
    {
        // 3 個の "skirt"（先頭既定 + 中間重複 + 末尾重複）と非重複 hair。
        var cfg3 = new SPCRSkirtConfig();
        cfg3.EnsureGroupsNormalized();
        cfg3.Groups.Add(new PhysicsGroupConfig { GroupId = PhysicsGroupIds.Default, DisplayName = "DupMid" });
        cfg3.Groups.Add(new PhysicsGroupConfig { GroupId = "hair", DisplayName = "Hair" });
        cfg3.Groups.Add(new PhysicsGroupConfig { GroupId = PhysicsGroupIds.Default, DisplayName = "DupTail" });
        cfg3.EnsureGroupsNormalized();

        int skirt3 = 0;
        bool hair3 = false;
        for (int i = 0; i < cfg3.Groups.Count; i++)
        {
            if (cfg3.Groups[i].GroupId == PhysicsGroupIds.Default) skirt3++;
            if (cfg3.Groups[i].GroupId == "hair") hair3 = true;
        }
        Check("u7-dedup-three-skirt-keeps-one",
            cfg3.Groups.Count == 2 && skirt3 == 1 && hair3 &&
            cfg3.Groups[0].GroupId == PhysicsGroupIds.Default,
            "groups=" + cfg3.Groups.Count + " skirt=" + skirt3 + " hair=" + hair3);

        // 2 個の "skirt"（既定 + 末尾）と cape。
        var cfg2 = new SPCRSkirtConfig();
        cfg2.EnsureGroupsNormalized();
        cfg2.Groups.Add(new PhysicsGroupConfig { GroupId = "cape", DisplayName = "Cape" });
        cfg2.Groups.Add(new PhysicsGroupConfig { GroupId = PhysicsGroupIds.Default, DisplayName = "DupTail" });
        cfg2.EnsureGroupsNormalized();

        int skirt2 = 0;
        bool cape2 = false;
        for (int i = 0; i < cfg2.Groups.Count; i++)
        {
            if (cfg2.Groups[i].GroupId == PhysicsGroupIds.Default) skirt2++;
            if (cfg2.Groups[i].GroupId == "cape") cape2 = true;
        }
        Check("u7-dedup-two-skirt-keeps-one",
            cfg2.Groups.Count == 2 && skirt2 == 1 && cape2 &&
            cfg2.Groups[0].GroupId == PhysicsGroupIds.Default,
            "groups=" + cfg2.Groups.Count + " skirt=" + skirt2 + " cape=" + cape2);
    }

    // ---- (u)-1: ResolveSharedBodyPlan ---------------------------------------------------
    private static void TestU1_ResolveSharedBodyPlan()
    {
        // 全スロットが同一グループ -> クローン不要、共有ドライブ。
        var sameGroup = SkirtGroupLogic.ResolveSharedBodyPlan(new[] { "skirt", "skirt", "skirt" });
        Check("u1-shared-same-group-no-clone",
            !sameGroup.RequiresCloneSeparation && sameGroup.PrimaryGroupId == "skirt" &&
            sameGroup.ActiveSlotCount == 3 && sameGroup.UnassignedSlotCount == 0 && sameGroup.DistinctGroupCount == 1,
            "clone=" + sameGroup.RequiresCloneSeparation + " primary='" + sameGroup.PrimaryGroupId + "'");

        // 未所属（OFF）が混在 -> グループ別クローン分離。
        var mixed = SkirtGroupLogic.ResolveSharedBodyPlan(new[] { "skirt", "skirt", "" });
        Check("u1-shared-unassigned-mixed-requires-clone",
            mixed.RequiresCloneSeparation && mixed.PrimaryGroupId == string.Empty &&
            mixed.ActiveSlotCount == 2 && mixed.UnassignedSlotCount == 1,
            "clone=" + mixed.RequiresCloneSeparation + " unassigned=" + mixed.UnassignedSlotCount);

        // 複数グループに分散 -> グループ別クローン分離。
        var spread = SkirtGroupLogic.ResolveSharedBodyPlan(new[] { "skirt", "hair", "cape" });
        Check("u1-shared-multi-group-requires-clone",
            spread.RequiresCloneSeparation && spread.PrimaryGroupId == string.Empty &&
            spread.ActiveSlotCount == 3 && spread.DistinctGroupCount == 3,
            "clone=" + spread.RequiresCloneSeparation + " groups=" + spread.DistinctGroupCount);

        // 所属スロット 0 件（系統 A なし）-> クローン不要・対象なし。
        var none = SkirtGroupLogic.ResolveSharedBodyPlan(new[] { "", "" });
        Check("u1-shared-none-assigned",
            !none.RequiresCloneSeparation && none.PrimaryGroupId == string.Empty && none.ActiveSlotCount == 0,
            "clone=" + none.RequiresCloneSeparation + " active=" + none.ActiveSlotCount);

        // null / 空リストは安全。
        var empty = SkirtGroupLogic.ResolveSharedBodyPlan(null);
        Check("u1-shared-null-input", !empty.RequiresCloneSeparation && empty.ActiveSlotCount == 0, "null -> safe");
    }

    // ---- (u)-2: EvaluateColliderPartState ----------------------------------------------
    private static void TestU2_EvaluateColliderPartState()
    {
        var fullMask = BodyColliderPartMask.FullBodyPreset;
        var disabled = BodyColliderPartMask.None;

        // UpperArm は OuterPusher ではない（R3 / B4: "arm" 誤爆の根絶）。
        var upperArm = SkirtGroupLogic.EvaluateColliderPartState(
            BodyColliderPartMask.UpperArmL, fullMask, disabled, true, true, true, true);
        Check("u2-upperarm-not-outer-pusher",
            !upperArm.IsOuterPusherPart && !upperArm.TreatAsOuterPusher && upperArm.Layer1Enabled,
            "isOuter=" + upperArm.IsOuterPusherPart + " l1=" + upperArm.Layer1Enabled);

        var upperArmR = SkirtGroupLogic.EvaluateColliderPartState(
            BodyColliderPartMask.UpperArmR, fullMask, disabled, true, true, true, true);
        Check("u2-upperarmr-not-outer-pusher",
            !upperArmR.IsOuterPusherPart && upperArmR.Layer1Enabled, "isOuter=" + upperArmR.IsOuterPusherPart);

        // Forearm / Hand のみ、L2 有効 + UseHandArmOuterPusher で L1 OFF / L2 OuterPusher ON。
        var forearm = SkirtGroupLogic.EvaluateColliderPartState(
            BodyColliderPartMask.ForearmL, fullMask, disabled, true, true, true, true);
        Check("u2-forearm-outer-pusher-l2",
            forearm.IsOuterPusherPart && forearm.TreatAsOuterPusher &&
            !forearm.Layer1Enabled && forearm.Layer2OuterPusherEnabled,
            "l1=" + forearm.Layer1Enabled + " l2=" + forearm.Layer2OuterPusherEnabled);

        var hand = SkirtGroupLogic.EvaluateColliderPartState(
            BodyColliderPartMask.HandR, fullMask, disabled, true, true, true, true);
        Check("u2-hand-outer-pusher-l2",
            hand.IsOuterPusherPart && hand.TreatAsOuterPusher && !hand.Layer1Enabled && hand.Layer2OuterPusherEnabled,
            "l1=" + hand.Layer1Enabled + " l2=" + hand.Layer2OuterPusherEnabled);

        // L2 無効なら Forearm は OuterPusher 扱いにせず L1 のまま。
        var forearmNoL2 = SkirtGroupLogic.EvaluateColliderPartState(
            BodyColliderPartMask.ForearmL, fullMask, disabled, true, false, true, true);
        Check("u2-forearm-l1-only-when-l2-off",
            !forearmNoL2.TreatAsOuterPusher && forearmNoL2.Layer1Enabled && !forearmNoL2.Layer2OuterPusherEnabled,
            "l1=" + forearmNoL2.Layer1Enabled);

        // グループ側 L2 無効（EnableSurfaceDeform=false）も同様。
        var forearmGroupL2Off = SkirtGroupLogic.EvaluateColliderPartState(
            BodyColliderPartMask.HandL, fullMask, disabled, true, true, false, true);
        Check("u2-hand-l1-only-when-group-l2-off",
            !forearmGroupL2Off.TreatAsOuterPusher && forearmGroupL2Off.Layer1Enabled,
            "l1=" + forearmGroupL2Off.Layer1Enabled);

        // UseHandArmOuterPusher=false の場合は L1 のまま。
        var forearmNoPusher = SkirtGroupLogic.EvaluateColliderPartState(
            BodyColliderPartMask.ForearmR, fullMask, disabled, true, true, true, false);
        Check("u2-outer-pusher-toggle-off",
            forearmNoPusher.IsOuterPusherPart && !forearmNoPusher.TreatAsOuterPusher && forearmNoPusher.Layer1Enabled,
            "l1=" + forearmNoPusher.Layer1Enabled);

        // DisabledParts はマスターミュートとして L1 / L2 双方を落とす。
        var muted = SkirtGroupLogic.EvaluateColliderPartState(
            BodyColliderPartMask.ThighL, BodyColliderPartMask.LowerBodyPreset,
            BodyColliderPartMask.ThighL, true, true, true, true);
        Check("u2-disabled-parts-mute",
            !muted.ActiveInGroup && !muted.Layer1Enabled && !muted.Layer2OuterPusherEnabled,
            "active=" + muted.ActiveInGroup);

        // マスク外 / ホスト骨非活性。
        var outOfMask = SkirtGroupLogic.EvaluateColliderPartState(
            BodyColliderPartMask.Head, BodyColliderPartMask.LowerBodyPreset, disabled, true, true, true, true);
        var inactiveHost = SkirtGroupLogic.EvaluateColliderPartState(
            BodyColliderPartMask.ThighL, BodyColliderPartMask.LowerBodyPreset, disabled, false, true, true, true);
        Check("u2-mask-and-host-activity",
            !outOfMask.ActiveInGroup && !outOfMask.Layer1Enabled && !inactiveHost.ActiveInGroup && !inactiveHost.Layer1Enabled,
            "outOfMask=" + outOfMask.ActiveInGroup + " inactiveHost=" + inactiveHost.ActiveInGroup);

        // OuterPusherParts 定義が Forearm/Hand のみであること。
        Check("u2-outer-pusher-parts-definition",
            BodyColliderPartMask.OuterPusherParts ==
                (BodyColliderPartMask.ForearmL | BodyColliderPartMask.ForearmR |
                 BodyColliderPartMask.HandL | BodyColliderPartMask.HandR),
            "OuterPusherParts=" + (uint)BodyColliderPartMask.OuterPusherParts);
    }

    // ---- (u)-3: ShouldDisableHorizontalConstraints ------------------------------------
    private static void TestU3_SingleChainConstraintGates()
    {
        Check("u3-single-chain-disables-horizontal",
            SkirtGroupLogic.ShouldDisableHorizontalConstraints(1) && !SkirtGroupLogic.ShouldDisableHorizontalConstraints(2),
            "chainCount 1 -> true, 2 -> false");

        var single = SkirtGroupLogic.ResolveChainConstraintFlags(1);
        Check("u3-single-chain-full-gates",
            single.DisableHorizontal && single.DisableLoop && single.DisableRingAntiTwist && single.DisableSurfaceFace,
            "h=" + single.DisableHorizontal + " loop=" + single.DisableLoop +
            " twist=" + single.DisableRingAntiTwist + " face=" + single.DisableSurfaceFace);

        var multi = SkirtGroupLogic.ResolveChainConstraintFlags(8);
        Check("u3-multi-chain-no-gates",
            !multi.DisableHorizontal && !multi.DisableLoop && !multi.DisableRingAntiTwist && !multi.DisableSurfaceFace,
            "all gates open");

        // 1 本鎖の RootBone 解決（チェーン根の親を使う）。
        Check("u3-single-chain-rootbone-from-parent",
            SkirtGroupLogic.ShouldUseChainParentAsRootBone(1, true) &&
            !SkirtGroupLogic.ShouldUseChainParentAsRootBone(1, false) &&
            !SkirtGroupLogic.ShouldUseChainParentAsRootBone(2, true),
            "1 chain + parent -> true; no parent / multi chain -> false");
    }

    // ---- (u)-4: MapChainAcrossTopology ------------------------------------------------
    private static void TestU4_MapChainAcrossTopology()
    {
        // Ring: 8ch の 0 番（0rad）-> 12ch の 0rad チェーン。
        var angles12 = new float[12];
        for (int i = 0; i < 12; i++) angles12[i] = (float)(Math.PI * 2.0 * i / 12.0);
        int mapped12 = SkirtGrabMath.MapChainAcrossTopology(SkirtChainTopology.Ring, 0, 8, 12, angles12, 0f);
        Check("u4-ring-8to12-angle-match", mapped12 == 0, "mapped=" + mapped12);

        // Ring: 8ch の 2 番（90deg）-> 12ch では 90deg 付近 = index 3。
        int mapped12b = SkirtGrabMath.MapChainAcrossTopology(SkirtChainTopology.Ring, 2, 8, 12, angles12, (float)(Math.PI * 0.5));
        Check("u4-ring-angle-nearest", mapped12b == 3, "mapped=" + mapped12b + " (expect 3)");

        // Ring: 12ch -> 8ch の逆方向マッピング（90deg は index 1 と 2 の中間 -> tie-break で 2）。
        var angles8 = new float[8];
        for (int i = 0; i < 8; i++) angles8[i] = (float)(Math.PI * 2.0 * i / 8.0);
        int mapped8 = SkirtGrabMath.MapChainAcrossTopology(SkirtChainTopology.Ring, 3, 12, 8, angles8, (float)(Math.PI * 2.0 * 3 / 12.0));
        Check("u4-ring-12to8-angle-match", mapped8 == 2, "mapped=" + mapped8 + " (expect 2)");

        // Ring: 12ch -> 8ch で厳密に 45deg（index 6 of 12 -> 180deg -> 8ch index 4）。
        int mapped8b = SkirtGrabMath.MapChainAcrossTopology(SkirtChainTopology.Ring, 6, 12, 8, angles8, (float)(Math.PI * 2.0 * 6 / 12.0));
        Check("u4-ring-12to8-exact-half", mapped8b == 4, "mapped=" + mapped8b + " (expect 4)");

        // OpenSheet: 正規化比率マップ。primary 2/4 -> ratio 0.6667 -> target 7 -> index 4.
        int sheet = SkirtGrabMath.MapChainAcrossTopology(SkirtChainTopology.OpenSheet, 2, 4, 7, null, 0f);
        Check("u4-opensheet-ratio-map", sheet == 4, "mapped=" + sheet + " (expect 4)");

        // OpenSheet: 両端は厳密に 0 / last へクランプ。
        int sheetFirst = SkirtGrabMath.MapChainAcrossTopology(SkirtChainTopology.OpenSheet, 0, 4, 7, null, 0f);
        int sheetLast = SkirtGrabMath.MapChainAcrossTopology(SkirtChainTopology.OpenSheet, 3, 4, 7, null, 0f);
        Check("u4-opensheet-clamped-ends", sheetFirst == 0 && sheetLast == 6,
            "first=" + sheetFirst + " last=" + sheetLast);

        // 1 本鎖（primaryChainCount == 1）は index 0。
        int single = SkirtGrabMath.MapChainAcrossTopology(SkirtChainTopology.OpenSheet, 0, 1, 5, null, 0f);
        Check("u4-opensheet-single-chain", single == 0, "mapped=" + single);

        // 不正入力は -1。
        int badCount = SkirtGrabMath.MapChainAcrossTopology(SkirtChainTopology.OpenSheet, 0, 4, 0, null, 0f);
        int badIndex = SkirtGrabMath.MapChainAcrossTopology(SkirtChainTopology.OpenSheet, -1, 4, 4, null, 0f);
        int badAngles = SkirtGrabMath.MapChainAcrossTopology(SkirtChainTopology.Ring, 0, 4, 4, null, 0f);
        Check("u4-invalid-inputs", badCount == -1 && badIndex == -1 && badAngles == -1,
            "count=" + badCount + " index=" + badIndex + " angles=" + badAngles);

        // Pick 基準値一致判定。
        Check("u4-pick-anchor-unchanged",
            SkirtGrabMath.IsPickAnchorUnchanged(3, 3, 0.85f, 0.85f, 1e-4f) &&
            !SkirtGrabMath.IsPickAnchorUnchanged(3, 4, 0.85f, 0.85f, 1e-4f) &&
            !SkirtGrabMath.IsPickAnchorUnchanged(3, 3, 0.80f, 0.85f, 1e-4f),
            "equal -> true, differing chain/depth -> false");
    }

    // ---- (u)-5: SkirtTimelineKey (GroupId 別) -------------------------------------------
    private static void TestU5_TimelineGroupKey()
    {
        // GroupId ごとにハッシュが衝突しないこと（slotKey を固定し groupId のみ変える）。
        var groupIds = new[] { "skirt", "hair", "cape", "grp_1", "grp_2", "skirt2" };
        var seen = new Dictionary<int, string>();
        bool noCollision = true;
        string collision = string.Empty;
        for (int i = 0; i < groupIds.Length; i++)
        {
            int h = SkirtTimelineKey.ComputeHash("slot", "WindForce", 0, groupIds[i]);
            if (seen.ContainsKey(h))
            {
                noCollision = false;
                collision = seen[h] + " vs " + groupIds[i];
                break;
            }
            seen[h] = groupIds[i];
        }
        Check("u5-timeline-hash-no-collision", noCollision, collision.Length > 0 ? collision : groupIds.Length + " group ids distinct");

        // groupId 未指定（既存 Timeline 仕様）と空文字指定は同一ハッシュ（後方互換）。
        int hLegacy = SkirtTimelineKey.ComputeHash("slot", "WindForce", 0);
        int hEmpty = SkirtTimelineKey.ComputeHash("slot", "WindForce", 0, string.Empty);
        Check("u5-timeline-hash-legacy-compat", hLegacy == hEmpty, "legacy 3-arg == empty groupId");

        // Matches は SlotKey / GroupId / ParamId / SlotIndex の一致で決まる。
        bool m1 = SkirtTimelineKey.Matches("slot", "WindForce", 0, "skirt", "slot", "WindForce", 0, "skirt");
        bool m2 = SkirtTimelineKey.Matches("slot", "WindForce", 0, "skirt", "slot", "WindForce", 0, "hair");
        bool m3 = SkirtTimelineKey.Matches("slot", "WindForce", 0, "skirt", "slot", "Gravity", 0, "skirt");
        bool m4 = SkirtTimelineKey.Matches("slot", "WindForce", 0, "skirt", "slot", "WindForce", 1, "skirt");
        bool m5 = SkirtTimelineKey.Matches("slotA", "WindForce", 0, "skirt", "slotB", "WindForce", 0, "skirt");
        Check("u5-timeline-matches", m1 && !m2 && !m3 && !m4 && !m5,
            "same -> true, group/param/slot/slotKey differ -> false");

        // null / 空文字は空文字として同等扱い。
        bool m6 = SkirtTimelineKey.Matches(null, null, 0, null, string.Empty, string.Empty, 0, string.Empty);
        Check("u5-timeline-null-normalized", m6, "null == empty");

        // SkirtTimelineParam の等価性とハッシュ一致。
        var a = new SkirtTimelineParam("slot", "WindForce", 0, "skirt");
        var b = new SkirtTimelineParam("slot", "WindForce", 0, "skirt");
        var c = new SkirtTimelineParam("slot", "WindForce", 0, "hair");
        var legacy = new SkirtTimelineParam("slot", "WindForce", 0);
        Check("u5-timeline-param-equality",
            a.Equals(b) && a.GetHashCode() == b.GetHashCode() && !a.Equals(c) &&
            legacy.GetHashCode() == new SkirtTimelineParam("slot", "WindForce", 0, string.Empty).GetHashCode(),
            "equal + same hash + group differs + legacy compat");
    }

    // ---- (u)-6: SPCRSkirtConfig (SchemaVersion 14) --------------------------------------
    private static void TestU6_SchemaV14Config()
    {
        Check("u6-schema-version-14", SPCRSkirtConfig.CurrentSchemaVersion == 14,
            "CurrentSchemaVersion=" + SPCRSkirtConfig.CurrentSchemaVersion);

        // --- null 初期値規約（追記重複なし） ---
        var fresh = new SPCRSkirtConfig();
        bool nullInit = fresh.Groups == null && fresh.SlotAssignments == null && fresh.GrabSlots == null;
        Check("u6-null-init-collections", nullInit,
            "Groups/SlotAssignments/GrabSlots start null (XmlSerializer append 防止)");

        fresh.EnsureGroupsNormalized();
        fresh.EnsureGrabSlotsNormalized();
        bool normalized = fresh.Groups != null && fresh.Groups.Count == 1 &&
                          fresh.SlotAssignments != null && fresh.SlotAssignments.Count == 0 &&
                          fresh.GrabSlots != null && fresh.GrabSlots.Count == SPCRSkirtConfig.MaxGrabSlots;
        Check("u6-lazy-normalization", normalized,
            "groups=" + (fresh.Groups != null ? fresh.Groups.Count : -1) +
            " assignments=" + (fresh.SlotAssignments != null ? fresh.SlotAssignments.Count : -1) +
            " slots=" + (fresh.GrabSlots != null ? fresh.GrabSlots.Count : -1));

        // --- XML 往復（Groups / SlotAssignments / Colliders / GrabSlots(Anchors 含む)） ---
        var cfg = new SPCRSkirtConfig();
        cfg.EnsureNonNullFields();

        var hair = cfg.GetOrCreateGroup("hair");
        hair.DisplayName = "Hair";
        hair.PresetName = "MMDD_PleatedSkirt";
        hair.AllowGrab = false;
        hair.EnableSurfaceDeform = true;
        hair.ColliderMask = BodyColliderPartMask.UpperHeadPreset;
        hair.UseHandArmOuterPusher = false;
        hair.MovableLimitRadius = 0.12f;
        hair.ExecutionOrder = 1;

        cfg.GetOrCreateSlotAssignment("Cloth:1").GroupId = "hair";
        cfg.GetOrCreateSlotAssignment("Cloth:1").MaxDepth = 4;
        cfg.GetOrCreateSlotAssignment("Mod:Cloth:0:dress").GroupId = PhysicsGroupIds.Default;
        cfg.GetOrCreateSlotAssignment("Off:1").GroupId = string.Empty;

        cfg.Colliders.GlobalRadiusScale = 1.15f;
        cfg.Colliders.GlobalRadiusOffset = 0.002f;
        cfg.Colliders.GlobalLengthScale = 0.9f;
        cfg.Colliders.Head.RadiusScale = 1.2f;
        cfg.Colliders.UpperArm.LengthScale = 0.8f;
        cfg.Colliders.Forearm.LengthScale = 1.1f;
        cfg.Colliders.Thigh.RadiusOffset = 0.003f;
        cfg.Colliders.Calf.RadiusScale = 0.95f;
        cfg.Colliders.Bust.PositionOffset.Z = 0.015f;
        cfg.Colliders.DisabledParts = BodyColliderPartMask.CalfL | BodyColliderPartMask.CalfR;

        cfg.GrabSlots[0].Enabled = true;
        cfg.GrabSlots[0].TargetGroupId = "hair";
        cfg.GrabSlots[0].ChainIndex = 7;
        cfg.GrabSlots[0].PickChainIndex = 7;
        cfg.GrabSlots[0].PickDepthRatio = 0.8f;
        cfg.GrabSlots[0].DepthRatio = 0.8f;
        cfg.GrabSlots[0].Anchors.Add(new GrabInstanceAnchor { SlotKey = "Cloth:1", ChainIndex = 7, DepthRatio = 0.8f });
        cfg.GrabSlots[0].Anchors.Add(new GrabInstanceAnchor { SlotKey = "Mod:Cloth:0:dress", ChainIndex = 12, DepthRatio = 0.6f });

        string xml = cfg.ToXml();
        var loaded = SPCRSkirtConfig.FromXml(xml);
        bool loadedOk = loaded != null &&
                        loaded.SchemaVersion == 14 &&
                        loaded.Groups.Count == 2 &&
                        loaded.SlotAssignments.Count == 3 &&
                        loaded.GrabSlots.Count == SPCRSkirtConfig.MaxGrabSlots;
        Check("u6-xml-roundtrip-counts", loadedOk,
            loaded != null ? ("groups=" + loaded.Groups.Count + " assignments=" + loaded.SlotAssignments.Count +
                              " slots=" + loaded.GrabSlots.Count) : "loaded null");

        if (loaded != null)
        {
            var lhair = loaded.FindGroup("hair");
            bool groupOk = lhair != null && lhair.DisplayName == "Hair" &&
                           lhair.PresetName == "MMDD_PleatedSkirt" &&
                           lhair.AllowGrab == false && lhair.EnableSurfaceDeform == true &&
                           lhair.ColliderMask == BodyColliderPartMask.UpperHeadPreset &&
                           lhair.UseHandArmOuterPusher == false &&
                           Math.Abs(lhair.MovableLimitRadius - 0.12f) < 1e-5f &&
                           lhair.ExecutionOrder == 1 &&
                           lhair.CustomPhysics == null;
            Check("u6-group-roundtrip", groupOk,
                lhair != null ? ("name=" + lhair.DisplayName + " mask=" + lhair.ColliderMask +
                                 " r=" + lhair.MovableLimitRadius + " order=" + lhair.ExecutionOrder) : "group missing");

            bool assignmentOk = loaded.GetSlotGroupId("Cloth:1") == "hair" &&
                                loaded.GetSlotMaxDepth("Cloth:1") == 4 &&
                                loaded.GetSlotGroupId("Mod:Cloth:0:dress") == PhysicsGroupIds.Default &&
                                loaded.GetSlotGroupId("Off:1") == string.Empty &&
                                loaded.GetSlotGroupId("Unknown:9") == string.Empty;
            Check("u6-slot-assignment-roundtrip", assignmentOk, "explicit + unassigned(OFF) + unknown");

            bool colliderOk = Math.Abs(loaded.Colliders.GlobalRadiusScale - 1.15f) < 1e-5f &&
                              Math.Abs(loaded.Colliders.Head.RadiusScale - 1.2f) < 1e-5f &&
                              Math.Abs(loaded.Colliders.UpperArm.LengthScale - 0.8f) < 1e-5f &&
                              Math.Abs(loaded.Colliders.Forearm.LengthScale - 1.1f) < 1e-5f &&
                              Math.Abs(loaded.Colliders.Thigh.RadiusOffset - 0.003f) < 1e-5f &&
                              Math.Abs(loaded.Colliders.Calf.RadiusScale - 0.95f) < 1e-5f &&
                              Math.Abs(loaded.Colliders.Bust.PositionOffset.Z - 0.015f) < 1e-5f &&
                              loaded.Colliders.DisabledParts == (BodyColliderPartMask.CalfL | BodyColliderPartMask.CalfR);
            Check("u6-collider-config-roundtrip", colliderOk,
                "disabled=" + loaded.Colliders.DisabledParts);

            var slot = loaded.GrabSlots[0];
            bool grabOk = slot.Enabled && slot.TargetGroupId == "hair" &&
                          slot.ChainIndex == 7 && slot.PickChainIndex == 7 &&
                          Math.Abs(slot.PickDepthRatio - 0.8f) < 1e-5f &&
                          slot.Anchors != null && slot.Anchors.Count == 2 &&
                          slot.Anchors[0].SlotKey == "Cloth:1" && slot.Anchors[0].ChainIndex == 7 &&
                          slot.Anchors[1].SlotKey == "Mod:Cloth:0:dress" && slot.Anchors[1].ChainIndex == 12 &&
                          loaded.GrabSlots[2].TargetGroupId == string.Empty;
            Check("u6-grab-slot-roundtrip", grabOk,
                "anchors=" + (slot.Anchors != null ? slot.Anchors.Count : -1));

            // Clone() は TargetGroupId / Anchors を複製し、元のリストと共有しない。
            var clone = loaded.Clone();
            bool cloneOk = clone != null &&
                           clone.GrabSlots[0].TargetGroupId == "hair" &&
                           clone.GrabSlots[0].Anchors.Count == 2 &&
                           clone.GrabSlots[0].Anchors[0].SlotKey == "Cloth:1" &&
                           clone.Groups.Count == loaded.Groups.Count &&
                           clone.SlotAssignments.Count == loaded.SlotAssignments.Count;
            if (cloneOk)
            {
                clone.GrabSlots[0].Anchors[0].SlotKey = "Mutated";
                clone.Groups[0].DisplayName = "Mutated";
                cloneOk = loaded.GrabSlots[0].Anchors[0].SlotKey == "Cloth:1" &&
                          loaded.Groups[0].DisplayName != "Mutated";
            }
            Check("u6-clone-deep-copy", cloneOk, "TargetGroupId/Anchors/Groups copied, not shared");
        }

        // --- SchemaVersion < 14 は FromXml() が null を返す（N1） ---
        foreach (int version in new[] { 13, 12 })
        {
            string legacy = xml.Replace("<SchemaVersion>14</SchemaVersion>", $"<SchemaVersion>{version}</SchemaVersion>");
            var legacyLoaded = SPCRSkirtConfig.FromXml(legacy);
            Check("u6-legacy-schema-null", legacy != xml && legacyLoaded == null,
                $"SchemaVersion {version} -> null");

            // 旧スキーマのプリセット再生成条件（PresetManager.Initialize）相当の判定。
            bool needsRegen = legacyLoaded == null || legacyLoaded.SchemaVersion < SPCRSkirtConfig.CurrentSchemaVersion;
            Check("u6-preset-regeneration-condition", legacy != xml && needsRegen,
                "existing == null || existing.SchemaVersion < Current -> regenerate");
        }

        // --- ClonePhysicsSnapshot はグループ割当を含めず Grab 設定を保持する ---
        var snap = cfg.ClonePhysicsSnapshot();
        bool snapOk = snap != null && snap.Groups == null && snap.SlotAssignments == null &&
                      snap.SchemaVersion == 14;
        Check("u6-physics-snapshot-excludes-groups", snapOk,
            "groups=" + (snap != null && snap.Groups != null ? snap.Groups.Count : -1));

        // --- GetOrCreateEditablePhysics は遅延生成（未編集なら null） ---
        var lazy = cfg.FindGroup("hair");
        Check("u6-lazy-custom-physics", lazy != null && lazy.CustomPhysics == null,
            "CustomPhysics stays null until edited");
    }
}
