using System;
using System.Collections.Generic;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
using SPCRSkirt.Timeline;

internal static partial class Program
{
    private static void TestGrabMappingAd4()
    {
        Ad4.PreNormalizationInputValidationR05();
        Ad4.GrabInputPaths();
        Ad4.WaistLocalCoordinatesAndInvarianceC1();
        Ad4.ZeroDegreeSeamAndMidAnglesC1();
        Ad4.CentroidDegeneracyAndChildFallbackC1();
        Ad4.TopologyAndBuiltCountSeparationC1();
        Ad4.RepresentativeSelectionAndGroupGuardsC2();
        Ad4.MergeSplitAndAnchorReversalR06();
        Ad4.LegacyV14CompatibilityAndPickOriginRoundtripC3();
        Ad4.DepthToleranceBoundaryAndSeekHistoryInvarianceC2();
        Ad4.PendingPasteKeepsPastedDepthP103();
        Ad4.PendingChainEditReCaptureAndSeekReturnP206();
    }

    private static class Ad4
    {
        private sealed class FakeBone
        {
            public readonly string Name;
            public FakeBone(string name) { Name = name; }
            public override string ToString() { return Name; }
        }

        private struct ArrayChainPointSource : ISkirtGrabChainPointSource
        {
            public float[][][] Paths; // [chain][depth][3]

            public int GetChainPathLength(int chainIndex)
            {
                if (Paths == null || chainIndex < 0 || chainIndex >= Paths.Length || Paths[chainIndex] == null)
                    return 0;
                return Paths[chainIndex].Length;
            }

            public bool TryGetChainPointWorldPosition(int chainIndex, int depthIndex, out float wx, out float wy, out float wz)
            {
                wx = 0f;
                wy = 0f;
                wz = 0f;
                if (Paths == null || chainIndex < 0 || chainIndex >= Paths.Length) return false;
                var chain = Paths[chainIndex];
                if (chain == null || depthIndex < 0 || depthIndex >= chain.Length) return false;
                var pt = chain[depthIndex];
                if (pt == null || pt.Length < 3) return false;
                wx = pt[0];
                wy = pt[1];
                wz = pt[2];
                return true;
            }
        }

        private static void TransformLocalPoint(
            float lx, float ly, float lz,
            float tx, float ty, float tz,
            float yawDeg,
            float sx, float sy, float sz,
            out float wx, out float wy, out float wz)
        {
            double rad = yawDeg * Math.PI / 180.0;
            double c = Math.Cos(rad);
            double s = Math.Sin(rad);
            double x1 = lx * sx;
            double y1 = ly * sy;
            double z1 = lz * sz;
            // Unity Y-axis rotation: x' = c*x + s*z, z' = -s*x + c*z
            wx = (float)(c * x1 + s * z1 + tx);
            wy = (float)(y1 + ty);
            wz = (float)(-s * x1 + c * z1 + tz);
        }

        private static SkirtMatrix3x4 BuildWaistWorldToLocal(
            float tx, float ty, float tz,
            float yawDeg,
            float sx, float sy, float sz,
            out bool ok)
        {
            // Inverse of the fixture's Y rotation, scale and translation.
            double yaw = yawDeg * Math.PI / 180.0;
            float c = (float)Math.Cos(yaw), s = (float)Math.Sin(yaw);
            var m = new SkirtMatrix3x4
            {
                M00 = c / sx, M02 = -s / sx, M03 = (s * tz - c * tx) / sx,
                M11 = 1f / sy, M13 = -ty / sy,
                M20 = s / sz, M22 = c / sz, M23 = -(s * tx + c * tz) / sz
            };
            ok = m.IsValidNonSingular();
            return m;
        }

        private static ArrayChainPointSource BuildRingSource(
            int n,
            float radius,
            float rootOffsetX,
            float rootOffsetZ,
            float tx, float ty, float tz,
            float yawDeg,
            float waistSx, float waistSy, float waistSz,
            bool mirrorRingLocalX = false,
            double startAngleDeg = 0.0)
        {
            var paths = new float[n][][];
            for (int i = 0; i < n; i++)
            {
                double deg = startAngleDeg + 360.0 * i / n;
                double rad = deg * Math.PI / 180.0;
                float lx = rootOffsetX + (float)(Math.Cos(rad) * radius);
                float lz = rootOffsetZ + (float)(Math.Sin(rad) * radius);
                if (mirrorRingLocalX) lx = -lx;

                float wx0, wy0, wz0;
                TransformLocalPoint(lx, 0f, lz, tx, ty, tz, yawDeg, waistSx, waistSy, waistSz, out wx0, out wy0, out wz0);

                float wx1, wy1, wz1;
                TransformLocalPoint(lx * 1.1f, -0.25f, lz * 1.1f, tx, ty, tz, yawDeg, waistSx, waistSy, waistSz, out wx1, out wy1, out wz1);

                paths[i] = new float[][]
                {
                    new[] { wx0, wy0, wz0 },
                    new[] { wx1, wy1, wz1 }
                };
            }
            return new ArrayChainPointSource { Paths = paths };
        }

        private static SkirtGrabInstanceView MakeRingView(
            string slotKey,
            string originSlotKey,
            string[] slotKeys,
            string groupId,
            bool allowGrab,
            bool isShared,
            double[] anglesDeg,
            int nearestPoint = -1,
            float nearestDistSq = float.MaxValue)
        {
            int n = anglesDeg.Length;
            var rads = new float[n];
            var valid = new bool[n];
            for (int i = 0; i < n; i++)
            {
                double a = anglesDeg[i] * Math.PI / 180.0;
                a = Math.Atan2(Math.Sin(a), Math.Cos(a));
                rads[i] = (float)a;
                valid[i] = true;
            }
            return new SkirtGrabInstanceView
            {
                SlotKey = slotKey,
                OriginSlotKey = originSlotKey,
                SlotKeys = slotKeys,
                PhysicsGroupId = groupId,
                AllowGrab = allowGrab,
                IsSharedBody = isShared,
                BuiltChainCount = n,
                Topology = n >= 2 ? SkirtChainTopology.Ring : SkirtChainTopology.OpenSheet,
                InitialAnglesRad = rads,
                InitialAnglesValid = valid,
                NearestPointIndex = nearestPoint,
                NearestDistanceSq = nearestDistSq
            };
        }

        // =========================================================================
        // 1. R05: 全入口の正規化前検査（XML / Timeline / GCT / UI / Pick）＆ -1 3意味分離
        // =========================================================================
        public static void PreNormalizationInputValidationR05()
        {
            // (1a) -1 の 3 意味分離と無効センチネル (-2)
            bool meaningsSeparated =
                SkirtGrabMath.IsAutoChainIndex(-1) &&
                !SkirtGrabMath.IsAutoChainIndex(-2) &&
                SkirtGrabMath.IsUnsetPickChainIndex(-1) &&
                !SkirtGrabMath.IsUnsetPickChainIndex(-2) &&
                SkirtGrabMath.IsUnresolvableAnchorChainIndex(-1) &&
                !SkirtGrabMath.IsValidManualChainDomain(-1) &&
                !SkirtGrabMath.IsValidManualChainDomain(-2) &&
                SkirtGrabMath.IsValidManualChainDomain(0) &&
                SkirtGrabMath.IsValidManualChainDomain(63) &&
                !SkirtGrabMath.IsValidManualChainDomain(64) &&
                !SkirtGrabMath.IsPickAnchorUnchanged(-1, -1, 0.85f, 0.85f, SkirtGrabMath.PickDepthEpsilon) &&
                SkirtGrabMath.ClassifyGrabSlotMode(-1, -1, 0.85f, 0.85f, SkirtGrabMath.PickDepthEpsilon) == SkirtGrabSlotMode.Auto &&
                SkirtGrabMath.ClassifyGrabSlotMode(-2, -1, 0.85f, 0.85f, SkirtGrabMath.PickDepthEpsilon) == SkirtGrabSlotMode.InvalidChain &&
                SkirtGrabMath.ClassifyGrabSlotMode(64, 64, 0.85f, 0.85f, SkirtGrabMath.PickDepthEpsilon) == SkirtGrabSlotMode.InvalidChain;
            Check("ad4-r05-three-minus-one-meanings", meaningsSeparated,
                "ChainIndex=-1 Auto / PickChainIndex=-1 Unset / Anchor=-1 Unresolvable / -2 & 64 Invalid");

            // (1b) XML 読込・保存・Clone の全境界値 (-2 / -1 / 0 / 末尾 / 本数 / 63 / 64)
            int[] probeVals = { -2, -1, 0, 7, 8, 63, 64, 65 };
            int[] expectSlotNorm = { -2, -1, 0, 7, 8, 63, -2, -2 };
            int[] expectPickNorm = { -2, -1, 0, 7, 8, 63, -2, -2 };
            int[] expectAnchorNorm = { -1, -1, 0, 7, 8, 63, -1, -1 };

            bool xmlPreNormOk = true;
            string xmlDetail = string.Empty;
            for (int i = 0; i < probeVals.Length; i++)
            {
                int v = probeVals[i];
                var baseCfg = new SPCRSkirtConfig();
                baseCfg.EnsureNonNullFields();
                string baseXml = baseCfg.ToXml();

                // Inject raw values directly into XML (bypassing ToXml normalization) to test FromXml pre-normalization
                string injected = baseXml.Replace(
                    "<ChainIndex>-1</ChainIndex>\r\n      <PickChainIndex>-1</PickChainIndex>",
                    "<ChainIndex>" + v + "</ChainIndex>\r\n      <PickChainIndex>" + v + "</PickChainIndex>");
                if (injected == baseXml)
                {
                    injected = baseXml.Replace(
                        "<ChainIndex>-1</ChainIndex>\n      <PickChainIndex>-1</PickChainIndex>",
                        "<ChainIndex>" + v + "</ChainIndex>\n      <PickChainIndex>" + v + "</PickChainIndex>");
                }
                injected = injected.Replace(
                    "<Anchors />",
                    "<Anchors><Anchor><SlotKey>Cloth:0</SlotKey><ChainIndex>" + v + "</ChainIndex><DepthRatio>0.85</DepthRatio></Anchor></Anchors>");

                var loaded = SPCRSkirtConfig.FromXml(injected);
                var rawSlot = new SkirtGrabSlotConfig { ChainIndex = v, PickChainIndex = v };
                rawSlot.Anchors = new List<GrabInstanceAnchor> { new GrabInstanceAnchor { ChainIndex = v } };
                var direct = rawSlot.Clone();
                if (direct.ChainIndex != expectSlotNorm[i] || direct.PickChainIndex != expectPickNorm[i] ||
                    direct.Anchors[0].ChainIndex != expectAnchorNorm[i]) xmlPreNormOk = false;
                var cloned = loaded != null ? loaded.Clone() : null;
                var reSaved = cloned != null ? SPCRSkirtConfig.FromXml(cloned.ToXml()) : null;

                bool ok = loaded != null && cloned != null && reSaved != null &&
                          loaded.GrabSlots[0].ChainIndex == expectSlotNorm[i] &&
                          loaded.GrabSlots[0].PickChainIndex == expectPickNorm[i] &&
                          loaded.GrabSlots[0].Anchors.Count == 1 &&
                          loaded.GrabSlots[0].Anchors[0].ChainIndex == expectAnchorNorm[i] &&
                          cloned.GrabSlots[0].ChainIndex == expectSlotNorm[i] &&
                          cloned.GrabSlots[0].PickChainIndex == expectPickNorm[i] &&
                          cloned.GrabSlots[0].Anchors[0].ChainIndex == expectAnchorNorm[i] &&
                          reSaved.GrabSlots[0].ChainIndex == expectSlotNorm[i] &&
                          reSaved.GrabSlots[0].PickChainIndex == expectPickNorm[i] &&
                          reSaved.GrabSlots[0].Anchors[0].ChainIndex == expectAnchorNorm[i];
                if (!ok)
                {
                    xmlPreNormOk = false;
                    xmlDetail = "raw=" + v + " got slot=" + (loaded != null ? loaded.GrabSlots[0].ChainIndex : -999) +
                                " pick=" + (loaded != null ? loaded.GrabSlots[0].PickChainIndex : -999) +
                                " anc=" + (loaded != null && loaded.GrabSlots[0].Anchors.Count > 0 ? loaded.GrabSlots[0].Anchors[0].ChainIndex : -999);
                    break;
                }
            }
            Check("ad4-r05-xml-clone-save-all-boundaries", xmlPreNormOk,
                xmlPreNormOk ? "-2/-1/0/7/8/63/64 rejected without 64->63 or -2->-1 clamping across FromXml/Clone/ToXml" : xmlDetail);

            // (1c) Timeline ApplyInt / GCT / UI 入力・貼付 共通ゲート（ValidateChainInput）
            // 8 本構築時: -2(拒否), -1(Auto), 0(許可), 7(末尾・許可), 8(本数・拒否), 63(拒否), 64(拒否)
            int outVal;
            bool gate8Ok =
                SkirtGrabMath.ValidateChainInput(-2, true, 8, true, out outVal) == SkirtGrabChainInputStatus.RejectedOutOfDomain && outVal == -2 &&
                SkirtGrabMath.ValidateChainInput(-1, true, 8, true, out outVal) == SkirtGrabChainInputStatus.AcceptedAuto && outVal == -1 &&
                SkirtGrabMath.ValidateChainInput(0, true, 8, true, out outVal) == SkirtGrabChainInputStatus.AcceptedManual && outVal == 0 &&
                SkirtGrabMath.ValidateChainInput(7, true, 8, true, out outVal) == SkirtGrabChainInputStatus.AcceptedManual && outVal == 7 &&
                SkirtGrabMath.ValidateChainInput(8, true, 8, true, out outVal) == SkirtGrabChainInputStatus.RejectedExceedsBuiltCount && outVal == -2 &&
                SkirtGrabMath.ValidateChainInput(63, true, 8, true, out outVal) == SkirtGrabChainInputStatus.RejectedExceedsBuiltCount && outVal == -2 &&
                SkirtGrabMath.ValidateChainInput(64, true, 8, true, out outVal) == SkirtGrabChainInputStatus.RejectedOutOfDomain && outVal == -2 &&
                SkirtGrabMath.ValidateChainInput(3, true, 8, false, out outVal) == SkirtGrabChainInputStatus.RejectedNoMovablePoint && outVal == -2;
            Check("ad4-r05-input-gate-8-chains", gate8Ok,
                "8-chain gate accepts -1/0/7 and rejects -2/8/63/64/no-movable without clamping");

            // (1d) 64 本で 63 成功・64 拒否 / 65 本で 64 の Pick 拒否・保存時 63 化 0
            bool gate64Ok =
                SkirtGrabMath.ValidateChainInput(63, true, 64, true, out outVal) == SkirtGrabChainInputStatus.AcceptedManual && outVal == 63 &&
                SkirtGrabMath.ValidateChainInput(64, true, 64, true, out outVal) == SkirtGrabChainInputStatus.RejectedOutOfDomain && outVal == -2 &&
                SkirtGrabMath.CanCommitPickedChain(63, 64, true) &&
                !SkirtGrabMath.CanCommitPickedChain(64, 64, true);

            bool ring65Ok =
                SkirtGrabMath.ValidateChainInput(63, true, 65, true, out outVal) == SkirtGrabChainInputStatus.AcceptedManual && outVal == 63 &&
                SkirtGrabMath.ValidateChainInput(64, true, 65, true, out outVal) == SkirtGrabChainInputStatus.RejectedOutOfDomain && outVal == -2 &&
                SkirtGrabMath.CanCommitPickedChain(63, 65, true) &&
                !SkirtGrabMath.CanCommitPickedChain(64, 65, true) &&
                !SkirtGrabMath.CanCommitPickedChain(10, 65, false);

            // 65 本環の添字 64 が直接設定されて保存・Clone されても 63 へ化けないこと（0 回）
            var cfg65 = new SPCRSkirtConfig();
            cfg65.EnsureNonNullFields();
            cfg65.GrabSlots[0].ChainIndex = 64;
            cfg65.GrabSlots[0].PickChainIndex = 64;
            cfg65.GrabSlots[0].Anchors.Add(new GrabInstanceAnchor { SlotKey = "Mod:Acc:0:big65", ChainIndex = 64, DepthRatio = 0.7f });
            var saved65 = SPCRSkirtConfig.FromXml(cfg65.ToXml());
            var cloned65 = cfg65.Clone();
            bool no64To63Conversion =
                saved65 != null && cloned65 != null &&
                saved65.GrabSlots[0].ChainIndex != 63 && saved65.GrabSlots[0].ChainIndex == SkirtGrabMath.InvalidChainIndex &&
                saved65.GrabSlots[0].PickChainIndex != 63 && saved65.GrabSlots[0].PickChainIndex == SkirtGrabMath.InvalidChainIndex &&
                saved65.GrabSlots[0].Anchors[0].ChainIndex != 63 && saved65.GrabSlots[0].Anchors[0].ChainIndex == SkirtGrabMath.UnresolvableAnchorChainIndex &&
                cloned65.GrabSlots[0].ChainIndex == SkirtGrabMath.InvalidChainIndex &&
                cloned65.GrabSlots[0].PickChainIndex == SkirtGrabMath.InvalidChainIndex &&
                cloned65.GrabSlots[0].Anchors[0].ChainIndex == SkirtGrabMath.UnresolvableAnchorChainIndex;
            Check("ad4-r05-64-and-65-chain-boundaries", gate64Ok && ring65Ok && no64To63Conversion,
                "64-chain: 63 ok / 64 rejected; 65-chain: Pick 64 aborted before overwrite & 0 conversions to 63 on save/clone");

            // (1e) 範囲外検証を自己返却より前に置き、無効時の旧ピン残留 0・既存アンカー無傷を確認
            var inst8 = MakeRingView("Cloth:0", "Cloth:0", new[] { "Cloth:0" }, "skirt", true, true,
                new double[] { 0, 45, 90, 135, 180, 225, 270, 315 });
            var views = new[] { inst8 };
            var anchors = new[] { new SkirtGrabAnchorView { SlotKey = "Cloth:0", ChainIndex = 2, DepthRatio = 0.85f } };
            var outChains = new[] { 99 };
            var outDepths = new[] { 0.5f };

            // First establish a valid pin on chain 2
            string resGrp;
            bool cacheGrp;
            int repIdx;
            SkirtGrabUnresolvedReason reason;
            bool okValid = SkirtGrabMath.TryResolveManualGrabSlot(
                "skirt", "", 2, 2, 0.85f, 0.85f, "Cloth:0", anchors, 1, views, 1,
                outChains, outDepths, out resGrp, out cacheGrp, out repIdx, out reason);

            // Now feed invalid inputs (8 = builtCount, 64, -2): must clear outChains to -1 (no stale pin 2) and keep anchors intact
            bool clearedOn8 = !SkirtGrabMath.TryResolveManualGrabSlot(
                "skirt", "skirt", 8, 2, 0.85f, 0.85f, "Cloth:0", anchors, 1, views, 1,
                outChains, outDepths, out resGrp, out cacheGrp, out repIdx, out reason) &&
                outChains[0] == -1 && reason == SkirtGrabUnresolvedReason.OutOfRangeChain;

            outChains[0] = 2; // simulate prior pin
            bool clearedOn64 = !SkirtGrabMath.TryResolveManualGrabSlot(
                "skirt", "skirt", 64, 2, 0.85f, 0.85f, "Cloth:0", anchors, 1, views, 1,
                outChains, outDepths, out resGrp, out cacheGrp, out repIdx, out reason) &&
                outChains[0] == -1 && reason == SkirtGrabUnresolvedReason.OutOfRangeChain;

            outChains[0] = 2;
            bool clearedOnNeg2 = !SkirtGrabMath.TryResolveManualGrabSlot(
                "skirt", "skirt", -2, 2, 0.85f, 0.85f, "Cloth:0", anchors, 1, views, 1,
                outChains, outDepths, out resGrp, out cacheGrp, out repIdx, out reason) &&
                outChains[0] == -1 && reason == SkirtGrabUnresolvedReason.OutOfRangeChain;

            bool anchorUnchanged = anchors[0].SlotKey == "Cloth:0" && anchors[0].ChainIndex == 2 && anchors[0].DepthRatio == 0.85f;
            Check("ad4-r05-range-before-self-and-no-stale-pin",
                okValid && clearedOn8 && clearedOn64 && clearedOnNeg2 && anchorUnchanged,
                "out-of-range (8/64/-2) checked before self-return, clears pin to -1, preserves anchors");
        }

        // =========================================================================
        public static void GrabInputPaths()
        {
            foreach (int count in new[] { 8, 64, 65 })
            {
                var oci = new Studio.OCIChar();
                var controller = oci.charInfo.Controller;
                controller.Config.EnsureNonNullFields();
                var inst = controller.AddGrabInstance("A", count);
                var parameter = new SkirtTimelineParam("", SpcrSkirtTimeline.ParamGrabChain, 0);
                Action<int>[] apply =
                {
                    raw =>
                    {
                        // The callback only records; the next tick validates and applies.
                        UnityEngine.Time.frameCount++;
                        SpcrSkirtTimeline.ApplyInt(oci, parameter, raw);
                        controller.TimelineTick();
                        UnityEngine.Time.frameCount++;
                    },
                    raw => controller.Grab0Chain = raw,
                    raw => controller.Grab1Chain = raw,
                    raw => controller.Grab2Chain = raw,
                    raw => controller.Grab3Chain = raw,
                    raw => controller.TryApplyGrabChainText(0, raw.ToString(), false, out _),
                    raw => controller.TryApplyGrabChainText(0, raw.ToString(), true, out _),
                    raw => controller.TryApplyGrabChainText(0, raw + ".0", true, out _)
                };
                string[] paths = { "timeline", "gct0", "gct1", "gct2", "gct3", "input", "paste", "paste-float" };
                int[] probes = { -2, -1, 0, count - 1, count, 63, 64 };
                for (int i = 0; i < apply.Length; i++)
                {
                    var slot = controller.Config.GrabSlots[i >= 1 && i <= 4 ? i - 1 : 0];
                    bool pass = true;
                    foreach (int raw in probes)
                    {
                        slot.ChainIndex = 2;
                        inst.Pinned = true;
                        var anchors = slot.Anchors;
                        apply[i](raw);
                        bool valid = raw >= -1 && raw < count && raw <= 63;
                        pass &= slot.ChainIndex == (valid ? raw : -2) && (valid || !inst.Pinned) &&
                            ReferenceEquals(anchors, slot.Anchors);
                    }
                    inst.Movable = false;
                    inst.Pinned = true;
                    apply[i](0);
                    pass &= slot.ChainIndex == -2 && !inst.Pinned;
                    inst.Movable = true;
                    Check("ad4-r05-" + paths[i] + "-" + count, pass, "raw boundaries and no movable point");
                }
                var pick = controller.Config.GrabSlots[0];
                bool pickOk = true;
                foreach (int raw in probes)
                {
                    inst.PickedChain = raw;
                    inst.Pinned = true;
                    pick.ChainIndex = pick.PickChainIndex = 2;
                    pick.PickOriginSlotKey = "old";
                    var anchors = pick.Anchors;
                    bool expected = raw >= 0 && raw < count && raw <= 63;
                    pickOk &= controller.CommitPick() == expected && pick.TargetGroupId == "" &&
                        pick.ChainIndex == (expected ? raw : 2) && pick.PickChainIndex == pick.ChainIndex &&
                        (expected ? pick.PickOriginSlotKey == "A" && pick.Anchors[0].ChainIndex == raw :
                            !inst.Pinned && pick.PickOriginSlotKey == "old" && ReferenceEquals(pick.Anchors, anchors));
                }
                inst.PickedChain = 0;
                var second = controller.AddGrabInstance("B", 65);
                second.PickedChain = 64;
                second.Pinned = inst.Pinned = true;
                var previous = pick.Anchors;
                pickOk &= !controller.CommitPick() && !inst.Pinned && !second.Pinned &&
                    pick.PickOriginSlotKey == "old" && ReferenceEquals(previous, pick.Anchors);
                Check("ad4-r05-pick-" + count, pickOk, "atomic Pick including unrepresentable secondary");
                SpcrSkirtCharaController.AllControllers.Remove(controller);
            }
        }

        // 2. C1: 8↔12 写像、異なる RootBone、±2m・90°・共通親鏡映・片方衣装鏡映
        public static void WaistLocalCoordinatesAndInvarianceC1()
        {
            // Baseline at origin: Skirt A (8 chains, root offset +0.05/+0.03), Skirt B (12 chains, different root offset -0.07/+0.04)
            bool matOk;
            var wBase = BuildWaistWorldToLocal(0f, 0f, 0f, 0f, 1f, 1f, 1f, out matOk);
            var src8Base = BuildRingSource(8, 0.16f, 0.05f, 0.03f, 0f, 0f, 0f, 0f, 1f, 1f, 1f);
            var src12Base = BuildRingSource(12, 0.22f, -0.07f, 0.04f, 0f, 0f, 0f, 0f, 1f, 1f, 1f);

            var ang8Base = new float[8]; var val8Base = new bool[8]; int d8Base;
            var ang12Base = new float[12]; var val12Base = new bool[12]; int d12Base;
            bool comp8 = SkirtGrabMath.TryComputeWaistLocalChainAngles(wBase, 8, ref src8Base, ang8Base, val8Base, out d8Base);
            bool comp12 = SkirtGrabMath.TryComputeWaistLocalChainAngles(wBase, 12, ref src12Base, ang12Base, val12Base, out d12Base);

            var baseMap8to12 = new int[8];
            for (int i = 0; i < 8; i++)
                baseMap8to12[i] = SkirtGrabMath.MapChainAcrossTopology(SkirtChainTopology.Ring, i, 8, 12, ang12Base, val12Base, ang8Base[i], val8Base[i]);

            var baseMap12to8 = new int[12];
            for (int i = 0; i < 12; i++)
                baseMap12to8[i] = SkirtGrabMath.MapChainAcrossTopology(SkirtChainTopology.Ring, i, 12, 8, ang8Base, val8Base, ang12Base[i], val12Base[i]);

            // Check exact expected baseline: 0->0, 2(90°)->3(90°), 4(180°)->6(180°), 6(270°)->9(270°)
            bool baselineExact = matOk && comp8 && comp12 && d8Base == 0 && d12Base == 0 &&
                baseMap8to12[0] == 0 && baseMap8to12[2] == 3 && baseMap8to12[4] == 6 && baseMap8to12[6] == 9 &&
                baseMap12to8[0] == 0 && baseMap12to8[3] == 2 && baseMap12to8[6] == 4 && baseMap12to8[9] == 6;

            // Test transforms: ±2m translation, 90°/-90°/180° rotation, common-parent mirror (-1,1,1) and (1,1,-1) + combined
            float[][] transforms =
            {
                new[] {  2.0f,  0.5f, -2.0f,   0f,  1f, 1f,  1f }, // +2m, -2m
                new[] { -2.0f, -1.2f,  2.0f,   0f,  1f, 1f,  1f }, // -2m, +2m
                new[] {  0.0f,  0.0f,  0.0f,  90f,  1f, 1f,  1f }, // 90 deg
                new[] {  2.0f,  0.3f,  2.0f, -90f,  1f, 1f,  1f }, // +2m + -90 deg
                new[] { -2.0f,  1.0f, -2.0f, 180f,  1f, 1f,  1f }, // -2m + 180 deg
                new[] {  2.0f,  0.0f, -2.0f,  90f, -1f, 1f,  1f }, // common-parent X mirror + translate + rotate
                new[] { -2.0f,  0.0f,  2.0f,  37f,  1f, 1f, -1f }, // common-parent Z mirror + arbitrary yaw
            };

            bool allInvariant = baselineExact;
            string diffDetail = string.Empty;
            for (int t = 0; t < transforms.Length && allInvariant; t++)
            {
                var tr = transforms[t];
                bool okM;
                var w = BuildWaistWorldToLocal(tr[0], tr[1], tr[2], tr[3], tr[4], tr[5], tr[6], out okM);
                var s8 = BuildRingSource(8, 0.16f, 0.05f, 0.03f, tr[0], tr[1], tr[2], tr[3], tr[4], tr[5], tr[6]);
                var s12 = BuildRingSource(12, 0.22f, -0.07f, 0.04f, tr[0], tr[1], tr[2], tr[3], tr[4], tr[5], tr[6]);
                var a8 = new float[8]; var v8 = new bool[8]; int d8;
                var a12 = new float[12]; var v12 = new bool[12]; int d12;
                if (!okM ||
                    !SkirtGrabMath.TryComputeWaistLocalChainAngles(w, 8, ref s8, a8, v8, out d8) ||
                    !SkirtGrabMath.TryComputeWaistLocalChainAngles(w, 12, ref s12, a12, v12, out d12))
                {
                    allInvariant = false;
                    diffDetail = "transform[" + t + "] failed to compute angles";
                    break;
                }
                for (int i = 0; i < 8; i++)
                {
                    int m = SkirtGrabMath.MapChainAcrossTopology(SkirtChainTopology.Ring, i, 8, 12, a12, v12, a8[i], v8[i]);
                    if (m != baseMap8to12[i])
                    {
                        allInvariant = false;
                        diffDetail = "transform[" + t + "] 8->12 chain " + i + " expected " + baseMap8to12[i] + " got " + m;
                        break;
                    }
                }
                for (int i = 0; i < 12 && allInvariant; i++)
                {
                    int m = SkirtGrabMath.MapChainAcrossTopology(SkirtChainTopology.Ring, i, 12, 8, a8, v8, a12[i], v12[i]);
                    if (m != baseMap12to8[i])
                    {
                        allInvariant = false;
                        diffDetail = "transform[" + t + "] 12->8 chain " + i + " expected " + baseMap12to8[i] + " got " + m;
                        break;
                    }
                }
            }
            Check("ad4-c1-8-12-diff-root-translate-rotate-common-mirror", allInvariant,
                allInvariant ? "8<->12 mapping with distinct RootBone offsets is 100% invariant under +-2m, 90deg, common-parent mirror" : diffDetail);

            // One-sided costume mirror: waist unmirrored, Skirt A normal 8-chain, Skirt B X-mirrored 8-chain.
            // Bone 0 of A is at (+r, 0) = 0 deg; bone 0 of B is mirrored to (-r, 0) = 180 deg, while bone 4 of B is at (+r, 0) = 0 deg!
            // Bone 1 of A is at (+0.707r, +0.707r) = 45 deg; bone 3 of B is at (+0.707r, +0.707r) = 45 deg (same waist direction, NOT same index 1!).
            var srcAMirrorTest = BuildRingSource(8, 0.16f, 0f, 0f, 2f, 0f, -2f, 90f, 1f, 1f, 1f, mirrorRingLocalX: false);
            var srcBMirrorTest = BuildRingSource(8, 0.16f, 0f, 0f, 2f, 0f, -2f, 90f, 1f, 1f, 1f, mirrorRingLocalX: true);
            bool okWm;
            var wm = BuildWaistWorldToLocal(2f, 0f, -2f, 90f, 1f, 1f, 1f, out okWm);
            var angA = new float[8]; var valA = new bool[8]; int dA;
            var angB = new float[8]; var valB = new bool[8]; int dB;
            bool okA = SkirtGrabMath.TryComputeWaistLocalChainAngles(wm, 8, ref srcAMirrorTest, angA, valA, out dA);
            bool okB = SkirtGrabMath.TryComputeWaistLocalChainAngles(wm, 8, ref srcBMirrorTest, angB, valB, out dB);

            // Expected same-waist-direction mapping for X-mirrored 8-chain: 0->4, 1->3, 2->2, 3->1, 4->0, 5->7, 6->6, 7->5
            int[] expectOneSidedMirror = { 4, 3, 2, 1, 0, 7, 6, 5 };
            bool oneSidedOk = okWm && okA && okB;
            for (int i = 0; i < 8 && oneSidedOk; i++)
            {
                int mapped = SkirtGrabMath.MapChainAcrossTopology(SkirtChainTopology.Ring, i, 8, 8, angB, valB, angA[i], valA[i]);
                if (mapped != expectOneSidedMirror[i]) oneSidedOk = false;
            }
            Check("ad4-c1-one-sided-costume-mirror-same-waist-direction", oneSidedOk,
                "one-sided X-mirrored skirt maps to same waist direction bone (0->4, 1->3, 2->2, ...), not same index");
        }

        // =========================================================================
        // 3. C1: 0° 境界 (±10^-8) & 45° 中間角タイブレーク & ±π 最短角差
        // =========================================================================
        public static void ZeroDegreeSeamAndMidAnglesC1()
        {
            // (3a) 0° 境界 ±10^-8 揺らぎ: SkirtChainSorter が鎖 0 を末尾へ飛ばさず先頭に維持
            float[] epsZ = { -1e-8f, 0f, +1e-8f };
            bool sorterSeamOk = true;
            for (int e = 0; e < epsZ.Length; e++)
            {
                var u = new float[8];
                var v = new float[8];
                for (int i = 0; i < 8; i++)
                {
                    double rad = (Math.PI * 2.0 * i) / 8.0;
                    u[i] = (float)(Math.Cos(rad) * 0.15);
                    v[i] = (float)(Math.Sin(rad) * 0.15);
                }
                v[0] += epsZ[e]; // ±1e-8 perturbation at 0° seam
                var res = SkirtChainSorter.Sort(u, v);
                if (res.Order[0] != 0 || res.Order[7] != 7)
                {
                    sorterSeamOk = false;
                    break;
                }
            }

            // Also verify TryComputeWaistLocalChainAngles snaps ±1e-8 at 0° cleanly to 0 rad
            bool wOk;
            var wId = BuildWaistWorldToLocal(0f, 0f, 0f, 0f, 1f, 1f, 1f, out wOk);
            var pathsNeg = new float[8][][];
            var pathsPos = new float[8][][];
            for (int i = 0; i < 8; i++)
            {
                double rad = (Math.PI * 2.0 * i) / 8.0;
                float x = (float)(Math.Cos(rad) * 0.15);
                float z = (float)(Math.Sin(rad) * 0.15);
                pathsNeg[i] = new[] { new[] { x, 0f, i == 0 ? -1e-8f : z } };
                pathsPos[i] = new[] { new[] { x, 0f, i == 0 ? +1e-8f : z } };
            }
            var srcNeg = new ArrayChainPointSource { Paths = pathsNeg };
            var srcPos = new ArrayChainPointSource { Paths = pathsPos };
            var aNeg = new float[8]; var vNeg = new bool[8]; int dNeg;
            var aPos = new float[8]; var vPos = new bool[8]; int dPos;
            bool okNeg = SkirtGrabMath.TryComputeWaistLocalChainAngles(wId, 8, ref srcNeg, aNeg, vNeg, out dNeg);
            bool okPos = SkirtGrabMath.TryComputeWaistLocalChainAngles(wId, 8, ref srcPos, aPos, vPos, out dPos);
            bool angleSeamOk = wOk && okNeg && okPos && aNeg[0] == 0f && aPos[0] == 0f;

            Check("ad4-c1-zero-degree-seam-1e-8", sorterSeamOk && angleSeamOk,
                "±1e-8 jitter at 0° seam keeps chain 0 first in sorter and exact 0 rad in waist-local angles");

            // (3b) 45° 中間角（8本 45/135/225/315° -> 12本 30/60, 120/150, 210/240, 300/330°）
            // 等距離タイブレークが移動・回転の微少丸め差で揺れないこと
            var src12 = BuildRingSource(12, 0.20f, 0f, 0f, 2f, 0f, -2f, 90f, 1f, 1f, 1f);
            bool okW;
            var w90 = BuildWaistWorldToLocal(2f, 0f, -2f, 90f, 1f, 1f, 1f, out okW);
            var ang12 = new float[12]; var val12 = new bool[12]; int d12;
            bool ok12 = SkirtGrabMath.TryComputeWaistLocalChainAngles(w90, 12, ref src12, ang12, val12, out d12);

            float[] midAnglesDeg = { 45f, 135f, 225f, 315f };
            int[] expectStableIdx = { 1, 4, 7, 10 }; // deterministic first index among equidistant pair (30°, 120°, 210°, 300°)
            bool midStable = okW && ok12;
            for (int k = 0; k < midAnglesDeg.Length && midStable; k++)
            {
                double baseRad = midAnglesDeg[k] * Math.PI / 180.0;
                // Test exact and ±1e-6 rad micro-jitter (simulating transform rounding)
                double[] jitters = { -1e-6, 0.0, +1e-6 };
                for (int j = 0; j < jitters.Length; j++)
                {
                    float r = (float)(baseRad + jitters[j]);
                    int mapped = SkirtGrabMath.MapChainAcrossTopology(SkirtChainTopology.Ring, k * 2 + 1, 8, 12, ang12, val12, r, true);
                    if (mapped != expectStableIdx[k]) midStable = false;
                }
            }

            // ±π wrap-around shortest angle distance
            double piDelta = SkirtGrabMath.ShortestAngleDistanceRad((float)(179.0 * Math.PI / 180.0), (float)(-179.0 * Math.PI / 180.0));
            bool piWrapOk = Math.Abs(piDelta - (2.0 * Math.PI / 180.0)) < 1e-5;
            Check("ad4-c1-45deg-mid-angle-and-pi-wrap", midStable && piWrapOk,
                "45/135/225/315° equidistant pairs tie-break deterministically under ±1e-6 rad noise; ±π wrap exact");
        }

        // =========================================================================
        // 4. C1: 重心退化 → 子点再計算 → 全退化失敗 / 中心上の点 / 特異スケール
        // =========================================================================
        public static void CentroidDegeneracyAndChildFallbackC1()
        {
            bool wOk;
            var wId = BuildWaistWorldToLocal(0f, 0f, 0f, 0f, 1f, 1f, 1f, out wOk);

            // (4a) 根 (depth 0) がすべて原点に重なり、子点 (depth 1) が円周展開 -> depth 1 で成功
            var pathsChildOk = new float[8][][];
            for (int i = 0; i < 8; i++)
            {
                double rad = (Math.PI * 2.0 * i) / 8.0;
                pathsChildOk[i] = new float[][]
                {
                    new[] { 0.01f, 0.5f, -0.02f }, // all roots coincident!
                    new[] { 0.01f + (float)(Math.Cos(rad) * 0.15), 0.3f, -0.02f + (float)(Math.Sin(rad) * 0.15) }
                };
            }
            var srcChild = new ArrayChainPointSource { Paths = pathsChildOk };
            var angChild = new float[8]; var valChild = new bool[8]; int usedDepth;
            bool childFallbackOk = SkirtGrabMath.TryComputeWaistLocalChainAngles(wId, 8, ref srcChild, angChild, valChild, out usedDepth);
            bool allChildValid = childFallbackOk && usedDepth == 1;
            for (int i = 0; i < 8 && allChildValid; i++)
            {
                double expect = Math.Atan2(Math.Sin(Math.PI * 2.0 * i / 8.0), Math.Cos(Math.PI * 2.0 * i / 8.0));
                if (!valChild[i] || SkirtGrabMath.ShortestAngleDistanceRad(angChild[i], (float)expect) > 1e-4)
                    allChildValid = false;
            }
            Check("ad4-c1-degenerate-root-child-fallback", allChildValid,
                "coincident roots fall back to _RefChildPoint depth=1 with exact angles");

            // (4b) 全深さ退化 -> 失敗（角度 0 黙代用なし・全 false / NaN）
            var pathsAllDegen = new float[6][][];
            for (int i = 0; i < 6; i++)
            {
                pathsAllDegen[i] = new float[][]
                {
                    new[] { 0f, 0.5f, 0f },
                    new[] { 0f, 0.3f, 0f },
                    new[] { 0f, 0.1f, 0f }
                };
            }
            var srcAllDegen = new ArrayChainPointSource { Paths = pathsAllDegen };
            var angDegen = new float[6]; var valDegen = new bool[6]; int depthDegen;
            bool degenReturnedFalse = !SkirtGrabMath.TryComputeWaistLocalChainAngles(wId, 6, ref srcAllDegen, angDegen, valDegen, out depthDegen);
            bool degenNoZeroSub = degenReturnedFalse && depthDegen == -1;
            for (int i = 0; i < 6 && degenNoZeroSub; i++)
            {
                if (valDegen[i] || !float.IsNaN(angDegen[i])) degenNoZeroSub = false;
            }
            Check("ad4-c1-all-depths-degenerate-fails-no-zero", degenNoZeroSub,
                "all-degenerate ring returns false with valid=false and NaN (no silent 0 rad)");

            // (4c) 1 点だけ重心上（r=0） -> その鎖のみ valid=false / NaN、写像は -1（角度 0 代用なし）
            var pathsCenterPt = new float[5][][];
            pathsCenterPt[0] = new[] { new[] { 0.15f, 0f, 0f } };
            pathsCenterPt[1] = new[] { new[] { 0f, 0f, 0.15f } };
            pathsCenterPt[2] = new[] { new[] { -0.15f, 0f, 0f } };
            pathsCenterPt[3] = new[] { new[] { 0f, 0f, -0.15f } };
            pathsCenterPt[4] = new[] { new[] { 0f, 0f, 0f } }; // sits on exact centroid (0,0)
            var srcCenterPt = new ArrayChainPointSource { Paths = pathsCenterPt };
            var angCp = new float[5]; var valCp = new bool[5]; int depthCp;
            bool cpOk = SkirtGrabMath.TryComputeWaistLocalChainAngles(wId, 5, ref srcCenterPt, angCp, valCp, out depthCp) &&
                        valCp[0] && valCp[1] && valCp[2] && valCp[3] &&
                        !valCp[4] && float.IsNaN(angCp[4]);
            int mapFromCenter = SkirtGrabMath.MapChainAcrossTopology(SkirtChainTopology.Ring, 4, 5, 5, angCp, valCp, angCp[4], valCp[4]);
            Check("ad4-c1-point-on-centroid-invalid-no-zero", cpOk && mapFromCenter == -1,
                "point on ring centroid marked invalid/NaN and fails mapping (-1) without 0 rad substitution");

            // (4d) 特異スケール (sx=0 / 1e-6) と非有限座標 (NaN) -> 失敗
            var singular = new SkirtMatrix3x4 { M00 = 1f, M11 = 1f };
            bool singularRejected = !SkirtGrabMath.TryComputeWaistLocalChainAngles(
                singular, 5, ref srcCenterPt, angCp, valCp, out depthCp) && depthCp == -1 && !valCp[0];
            var pathsNan = new float[4][][];
            pathsNan[0] = new[] { new[] { float.NaN, 0f, 0f } };
            pathsNan[1] = new[] { new[] { 0f, 0f, 0.15f } };
            pathsNan[2] = new[] { new[] { -0.15f, 0f, 0f } };
            pathsNan[3] = new[] { new[] { 0f, 0f, -0.15f } };
            var srcNan = new ArrayChainPointSource { Paths = pathsNan };
            var angNan = new float[4]; var valNan = new bool[4]; int depthNan;
            bool nanFailed = !SkirtGrabMath.TryComputeWaistLocalChainAngles(wId, 4, ref srcNan, angNan, valNan, out depthNan);
            Check("ad4-c1-singular-scale-and-nonfinite", singularRejected && nanFailed,
                "singular scale & NaN positions cleanly fail without angle 0 fallback");

            // (4e) TryResolveManualGrabSlot: 代表有効・副 Ring 実体退化 -> 代表のみ解決し、副実体は -1 + DegenerateGeometry 通知
            var primaryRing = MakeRingView("Cloth:0", "Cloth:0", new[] { "Cloth:0" }, "skirt", true, true,
                new double[] { 0, 90, 180, 270 });
            var degenSecondary = new SkirtGrabInstanceView
            {
                SlotKey = "Mod:Acc:0:degen",
                OriginSlotKey = "Mod:Acc:0:degen",
                SlotKeys = new[] { "Mod:Acc:0:degen" },
                PhysicsGroupId = "skirt",
                AllowGrab = true,
                BuiltChainCount = 6,
                Topology = SkirtChainTopology.Ring,
                InitialAnglesRad = angDegen,
                InitialAnglesValid = valDegen
            };
            var pairViews = new[] { primaryRing, degenSecondary };
            var outC = new int[2];
            var outD = new float[2];
            string rGrp; bool rCache; int rRep; SkirtGrabUnresolvedReason rReason;
            bool partialOk = SkirtGrabMath.TryResolveManualGrabSlot(
                "skirt", "", 2, 1, 0.7f, 0.85f, "Cloth:0", null, 0, pairViews, 2,
                outC, outD, out rGrp, out rCache, out rRep, out rReason);
            Check("ad4-c1-degenerate-secondary-ring-no-angle0",
                partialOk && rRep == 0 && outC[0] == 2 && outC[1] == -1 && rReason == SkirtGrabUnresolvedReason.DegenerateGeometry,
                "valid primary resolves (ch=2), degenerate secondary stays -1 (never 0) with DegenerateGeometry reason");
        }

        // =========================================================================
        // 5. C1: OpenSheet / 単鎖 / Ring 間写像 ＆ 構築鎖数検証
        // =========================================================================
        public static void TopologyAndBuiltCountSeparationC1()
        {
            // OpenSheet (4) -> OpenSheet (7) ratio mapping
            int os0 = SkirtGrabMath.MapChainAcrossTopology(SkirtChainTopology.OpenSheet, 0, 4, 7, null, null, float.NaN, false);
            int os2 = SkirtGrabMath.MapChainAcrossTopology(SkirtChainTopology.OpenSheet, 2, 4, 7, null, null, float.NaN, false);
            int os3 = SkirtGrabMath.MapChainAcrossTopology(SkirtChainTopology.OpenSheet, 3, 4, 7, null, null, float.NaN, false);

            // Ring (8) -> Single chain (1) -> 0
            int ringToSingle = SkirtGrabMath.MapChainAcrossTopology(SkirtChainTopology.OpenSheet, 5, 8, 1, null, null, 1.5f, true);

            // Single chain (1) -> Ring (8): primary has no valid angle -> MUST return -1 (never 0!)
            var ring8Angles = new float[8];
            var ring8Valid = new bool[8];
            for (int i = 0; i < 8; i++) { ring8Angles[i] = (float)(Math.PI * 2.0 * i / 8.0); ring8Valid[i] = true; }
            int singleToRingInvalid = SkirtGrabMath.MapChainAcrossTopology(SkirtChainTopology.Ring, 0, 1, 8, ring8Angles, ring8Valid, float.NaN, false);

            // OpenSheet (4, invalid angle) -> Ring (8): MUST return -1 (never 0!)
            int openToRingInvalid = SkirtGrabMath.MapChainAcrossTopology(SkirtChainTopology.Ring, 2, 4, 8, ring8Angles, ring8Valid, float.NaN, false);

            // BuiltChainCount (4) < detected (e.g., 8): chainIndex=4 must fail even though < 8
            int builtCountExceeded = SkirtGrabMath.MapChainAcrossTopology(SkirtChainTopology.OpenSheet, 4, 4, 7, null, null, float.NaN, false);

            Check("ad4-c1-opensheet-single-ring-and-builtcount",
                os0 == 0 && os2 == 4 && os3 == 6 && ringToSingle == 0 &&
                singleToRingInvalid == -1 && openToRingInvalid == -1 && builtCountExceeded == -1,
                "OpenSheet ratio / Ring->Single=0 / Single|Open(invalid)->Ring=-1 / builtCount strictly enforced");
        }

        // =========================================================================
        // 6. C2: 統一代表選択・同距離・Auto・AllowGrab OFF・対象再割当・鎖数変更
        // =========================================================================
        public static void RepresentativeSelectionAndGroupGuardsC2()
        {
            // (6a) 同距離タイブレーク: SharedBodySkirt 優先 -> Ordinal 最小安定キー
            var modA = MakeRingView("Mod:Acc:0:a", "Mod:Acc:0:a", new[] { "Mod:Acc:0:a" }, "skirt", true, false,
                new double[] { 0, 90, 180, 270 }, nearestPoint: 1, nearestDistSq: 0.04f);
            var shared = MakeRingView("Cloth:1", "Cloth:1", new[] { "Cloth:1" }, "skirt", true, true,
                new double[] { 0, 90, 180, 270 }, nearestPoint: 1, nearestDistSq: 0.04f);
            var modB = MakeRingView("Mod:Acc:0:b", "Mod:Acc:0:b", new[] { "Mod:Acc:0:b" }, "skirt", true, false,
                new double[] { 0, 90, 180, 270 }, nearestPoint: 1, nearestDistSq: 0.04f);

            int tieShared = SkirtGrabMath.SelectNearestPermittedInstance(new[] { modA, shared, modB }, 3, "skirt");
            int tieOrdinal = SkirtGrabMath.SelectNearestPermittedInstance(new[] { modB, modA }, 2, "skirt");
            Check("ad4-c2-equal-distance-tiebreak", tieShared == 1 && tieOrdinal == 1,
                "equal distance prefers SharedBodySkirt first, then Ordinal-minimal OriginSlotKey");

            // (6b) Auto mode selects locked -> nearest -> canonical without mutating TargetGroupId
            SkirtGrabUnresolvedReason autoReason;
            int autoLocked = SkirtGrabMath.SelectRepresentativeInstance(
                "skirt", -1, -1, 0.85f, 0.85f, "", null, 0, new[] { modA, shared }, 2, 0, true, out autoReason);
            int autoNearest = SkirtGrabMath.SelectRepresentativeInstance(
                "skirt", -1, -1, 0.85f, 0.85f, "", null, 0, new[] { modA, shared }, 2, -1, true, out autoReason);
            Check("ad4-c2-auto-representative-unified", autoLocked == 0 && autoNearest == 1 && autoReason == SkirtGrabUnresolvedReason.None,
                "Auto prefers active locked instance, else nearest permitted (SharedBody tie-break)");

            var other = modA;
            other.PhysicsGroupId = "other";
            other.NearestDistanceSq = 0.001f;
            var across = new[] { other, shared, modB };
            string savedGroup = SkirtGrabMath.ResolveEffectiveTargetGroup("", "", -1, 1, modB.SlotKey,
                null, 0, across, 3, true, out bool cache, out autoReason);
            int saved = SkirtGrabMath.SelectRepresentativeInstance(savedGroup, -1, 1, 0, 0, modB.SlotKey,
                null, 0, across, 3, -1, false, out autoReason);
            string nearestGroup = SkirtGrabMath.ResolveEffectiveTargetGroup("", "", 0, -1, "",
                null, 0, across, 3, true, out _, out _);
            Check("ad4-c2-auto-origin-before-nearest", savedGroup == "skirt" && cache && saved == 2 &&
                nearestGroup == "other", "saved origin wins, unpicked uses nearest allowed group");

            // (6c) AllowGrab OFF: Auto TargetGroupId ("") must NOT repurpose old anchor to another AllowGrab=true group
            var skirtDisallowed = MakeRingView("Cloth:0", "Cloth:0", new[] { "Cloth:0" }, "skirt", allowGrab: false, isShared: true,
                new double[] { 0, 90, 180, 270 });
            var ribbonAllowed = MakeRingView("Mod:Acc:1:rib", "Mod:Acc:1:rib", new[] { "Mod:Acc:1:rib" }, "ribbon", allowGrab: true, isShared: false,
                new double[] { 0, 90, 180, 270 });
            var viewsDisallowed = new[] { skirtDisallowed, ribbonAllowed };
            var ancSkirt = new[] { new SkirtGrabAnchorView { SlotKey = "Cloth:0", ChainIndex = 1, DepthRatio = 0.85f } };
            var outC = new int[2]; var outD = new float[2];
            string rGrp; bool rCache; int rRep; SkirtGrabUnresolvedReason rReason;
            bool disallowedBlocked = !SkirtGrabMath.TryResolveManualGrabSlot(
                "", "", 1, 1, 0.85f, 0.85f, "Cloth:0", ancSkirt, 1, viewsDisallowed, 2,
                outC, outD, out rGrp, out rCache, out rRep, out rReason) &&
                outC[0] == -1 && outC[1] == -1 &&
                rReason == SkirtGrabUnresolvedReason.GroupDisallowedOrMissing;

            // (6d) 対象再割当: PickOriginSlotKey="Cloth:0" を "ribbon" へ再割当、明示 TargetGroupId="skirt" には別実体 "Mod:Acc:2:other" が残る -> 転用禁止
            var movedOrigin = MakeRingView("Cloth:0", "Cloth:0", new[] { "Cloth:0" }, "ribbon", allowGrab: true, isShared: true,
                new double[] { 0, 90, 180, 270 });
            var remainingInSkirt = MakeRingView("Mod:Acc:2:other", "Mod:Acc:2:other", new[] { "Mod:Acc:2:other" }, "skirt", allowGrab: true, isShared: false,
                new double[] { 0, 90, 180, 270 });
            bool reassignBlocked = !SkirtGrabMath.TryResolveManualGrabSlot(
                "skirt", "", 1, 1, 0.85f, 0.85f, "Cloth:0", ancSkirt, 1, new[] { movedOrigin, remainingInSkirt }, 2,
                outC, outD, out rGrp, out rCache, out rRep, out rReason) &&
                outC[0] == -1 && outC[1] == -1 &&
                rReason == SkirtGrabUnresolvedReason.GroupDisallowedOrMissing;

            // (6e) 鎖数変更: Pick 時 12 本で ChainIndex=10、現在 8 本 -> 7 へ丸めず OutOfRangeChain で停止
            var shrunk8 = MakeRingView("Cloth:0", "Cloth:0", new[] { "Cloth:0" }, "skirt", true, true,
                new double[] { 0, 45, 90, 135, 180, 225, 270, 315 });
            var anc10 = new[] { new SkirtGrabAnchorView { SlotKey = "Cloth:0", ChainIndex = 10, DepthRatio = 0.85f } };
            bool shrunkBlocked = !SkirtGrabMath.TryResolveManualGrabSlot(
                "skirt", "", 10, 10, 0.85f, 0.85f, "Cloth:0", anc10, 1, new[] { shrunk8 }, 1,
                outC, outD, out rGrp, out rCache, out rRep, out rReason) &&
                outC[0] == -1 && rReason == SkirtGrabUnresolvedReason.OutOfRangeChain;

            Check("ad4-c2-allowgrab-off-reassign-shrink-guards",
                disallowedBlocked && reassignBlocked && shrunkBlocked,
                "AllowGrab=false, group reassignment, and shrunk chain count all refuse cross-group/clamped grabs");
        }

        // =========================================================================
        // 7. C3 / R06: 合併 (A 0/90/180/270° + B ±45/±135° + 橋 C) & 逆分割 × アンカー列反転
        // =========================================================================
        public static void MergeSplitAndAnchorReversalR06()
        {
            // Real bone identities (Astra v2 R06 exact geometry)
            var a0 = new FakeBone("A_0deg");
            var a1 = new FakeBone("A_90deg");  // Picked bone! Old A index 1 -> Merged index 2 -> Split A index 1
            var a2 = new FakeBone("A_180deg"); // Edited bone! Old A index 2 -> Merged index 4
            var a3 = new FakeBone("A_270deg");
            var b0 = new FakeBone("B_45deg");
            var b1 = new FakeBone("B_135deg"); // Edited bone during merged! Merged index 3 -> Split B index 1
            var b2 = new FakeBone("B_225deg");
            var b3 = new FakeBone("B_315deg");

            var sepDescriptors = new List<SkirtLiveInstanceDescriptor<FakeBone>>
            {
                new SkirtLiveInstanceDescriptor<FakeBone>
                {
                    SlotKey = "A", OriginSlotKey = "A", SlotKeys = new[] { "A" },
                    PhysicsGroupId = "skirt", AllowGrab = true,
                    OriginalChainRoots = new[] { a0, a1, a2, a3 }
                },
                new SkirtLiveInstanceDescriptor<FakeBone>
                {
                    SlotKey = "B", OriginSlotKey = "B", SlotKeys = new[] { "B" },
                    PhysicsGroupId = "skirt", AllowGrab = true,
                    OriginalChainRoots = new[] { b0, b1, b2, b3 }
                }
            };

            string mergedOriginKey = SkirtGrabMath.BuildOriginSlotKey(new[] { "C", "A", "B" }, "A"); // "A|B|C"
            var mergedDescriptors = new List<SkirtLiveInstanceDescriptor<FakeBone>>
            {
                new SkirtLiveInstanceDescriptor<FakeBone>
                {
                    SlotKey = "A", OriginSlotKey = mergedOriginKey, SlotKeys = new[] { "A", "B", "C" },
                    PhysicsGroupId = "skirt", AllowGrab = true,
                    OriginalChainRoots = new[] { a0, b0, a1, b1, a2, b2, a3, b3 }
                }
            };

            var mergedView = MakeRingView("A", mergedOriginKey, new[] { "A", "B", "C" }, "skirt", true, true,
                new double[] { 0, 45, 90, 135, 180, 225, 270, 315 });
            var sepViewA = MakeRingView("A", "A", new[] { "A" }, "skirt", true, true,
                new double[] { 0, 90, 180, 270 });
            var sepViewB = MakeRingView("B", "B", new[] { "B" }, "skirt", true, false,
                new double[] { 45, 135, 225, 315 });

            // Cross with both anchor orders: [A, B] and reversed [B, A]
            bool liveMergeSplitOk = true;
            string liveDetail = string.Empty;
            for (int rev = 0; rev < 2 && liveMergeSplitOk; rev++)
            {
                // (7a) Live merge with exact Pick (and depth 0.0f edge case!) + depth-only edit + return to Pick
                var slot = new SkirtLiveGrabSlotState
                {
                    TargetGroupId = "skirt",
                    ChainIndex = 1,
                    PickChainIndex = 1,
                    PickOriginSlotKey = "A",
                    PickDepthRatio = 0.0f, // edge case: valid 0.0f depth must be preserved, not treated as unset!
                    DepthRatio = 0.5f      // depth-only edited
                };
                if (rev == 0)
                {
                    slot.Anchors.Add(new SkirtGrabAnchorView { SlotKey = "A", ChainIndex = 1, DepthRatio = 0.0f });
                    slot.Anchors.Add(new SkirtGrabAnchorView { SlotKey = "B", ChainIndex = 1, DepthRatio = 0.80f });
                }
                else
                {
                    slot.Anchors.Add(new SkirtGrabAnchorView { SlotKey = "B", ChainIndex = 1, DepthRatio = 0.80f });
                    slot.Anchors.Add(new SkirtGrabAnchorView { SlotKey = "A", ChainIndex = 1, DepthRatio = 0.0f });
                }

                var snapMerge = SkirtGrabMath.CaptureLiveGrabSlotSnapshot(slot, sepDescriptors);
                bool remappedMerge = SkirtGrabMath.RemapLiveGrabSlotAfterRebuild(slot, snapMerge, mergedDescriptors);

                // Must point to merged index 2 (A_90deg), NEVER index 1 (B_45deg), and preserve 0.0f anchor depth
                var outC = new int[2]; var outD = new float[2];
                string g; bool c; int rep; SkirtGrabUnresolvedReason r;
                var ancArr = slot.Anchors.ToArray();
                bool resolveDepthOnly = SkirtGrabMath.TryResolveManualGrabSlot(
                    slot.TargetGroupId, "", slot.ChainIndex, slot.PickChainIndex, slot.DepthRatio, slot.PickDepthRatio,
                    slot.PickOriginSlotKey, ancArr, ancArr.Length, new[] { mergedView }, 1,
                    outC, outD, out g, out c, out rep, out r);
                FakeBone resolvedBoneDepthOnly = (resolveDepthOnly && outC[0] >= 0) ? mergedDescriptors[0].OriginalChainRoots[outC[0]] : null;

                // Return to Pick baseline depth (0.0f) -> exact anchor reproduces 0.0f depth & A_90deg
                bool resolveExactReturn = SkirtGrabMath.TryResolveManualGrabSlot(
                    slot.TargetGroupId, "", slot.ChainIndex, slot.PickChainIndex, 0.0f, slot.PickDepthRatio,
                    slot.PickOriginSlotKey, ancArr, ancArr.Length, new[] { mergedView }, 1,
                    outC, outD, out g, out c, out rep, out r);
                FakeBone resolvedBoneReturn = (resolveExactReturn && outC[0] >= 0) ? mergedDescriptors[0].OriginalChainRoots[outC[0]] : null;

                if (!remappedMerge || slot.PickOriginSlotKey != "A|B|C" || slot.PickChainIndex != 2 || slot.ChainIndex != 2 ||
                    !ReferenceEquals(resolvedBoneDepthOnly, a1) || !ReferenceEquals(resolvedBoneReturn, a1) ||
                    Math.Abs(outD[0] - 0.0f) > 1e-6f)
                {
                    liveMergeSplitOk = false;
                    liveDetail = "live merge rev=" + rev + " bone=" + resolvedBoneDepthOnly + " ch=" + slot.ChainIndex + " depth=" + outD[0];
                    break;
                }

                // (7b) Live reverse split (A|B|C -> A, B): A_90deg must remap back to A index 1!
                var snapSplit = SkirtGrabMath.CaptureLiveGrabSlotSnapshot(slot, mergedDescriptors);
                bool remappedSplit = SkirtGrabMath.RemapLiveGrabSlotAfterRebuild(slot, snapSplit, sepDescriptors);
                var ancSplit = slot.Anchors.ToArray();
                bool resolveAfterSplit = SkirtGrabMath.TryResolveManualGrabSlot(
                    slot.TargetGroupId, "", slot.ChainIndex, slot.PickChainIndex, slot.DepthRatio, slot.PickDepthRatio,
                    slot.PickOriginSlotKey, ancSplit, ancSplit.Length, new[] { sepViewA, sepViewB }, 2,
                    outC, outD, out g, out c, out rep, out r);
                FakeBone splitBone = (resolveAfterSplit && outC[0] >= 0) ? sepDescriptors[0].OriginalChainRoots[outC[0]] : null;
                if (!remappedSplit || slot.PickOriginSlotKey != "A" || slot.PickChainIndex != 1 || slot.ChainIndex != 1 ||
                    !ReferenceEquals(splitBone, a1))
                {
                    liveMergeSplitOk = false;
                    liveDetail = "live split rev=" + rev + " bone=" + splitBone + " origin=" + slot.PickOriginSlotKey + " ch=" + slot.ChainIndex;
                    break;
                }
            }

            // (7c) Live reverse split when ChainEdited onto B_135deg (merged index 3) while Pick was A_90deg (merged index 2)
            var slotChainEditedMerged = new SkirtLiveGrabSlotState
            {
                TargetGroupId = "skirt",
                ChainIndex = 3,     // B_135deg
                PickChainIndex = 2, // A_90deg
                PickOriginSlotKey = "A|B|C",
                PickDepthRatio = 0.85f,
                DepthRatio = 0.60f
            };
            slotChainEditedMerged.Anchors.Add(new SkirtGrabAnchorView { SlotKey = "A", ChainIndex = 2, DepthRatio = 0.85f });
            var snapEditedSplit = SkirtGrabMath.CaptureLiveGrabSlotSnapshot(slotChainEditedMerged, mergedDescriptors);
            bool remappedEditedSplit = SkirtGrabMath.RemapLiveGrabSlotAfterRebuild(slotChainEditedMerged, snapEditedSplit, sepDescriptors);
            // B_135deg is B index 1; PickOriginSlotKey becomes "B", PickChainIndex becomes Unset (-1) so it stays ChainEdited (never falsely ExactPickAnchor)
            bool editedSplitOk = remappedEditedSplit &&
                slotChainEditedMerged.PickOriginSlotKey == "B" &&
                slotChainEditedMerged.ChainIndex == 1 &&
                slotChainEditedMerged.PickChainIndex == SkirtGrabMath.UnsetPickChainIndex &&
                ReferenceEquals(sepDescriptors[1].OriginalChainRoots[slotChainEditedMerged.ChainIndex], b1);

            Check("ad4-r06-live-merge-and-reverse-split-both-anchor-orders",
                liveMergeSplitOk && editedSplitOk,
                liveMergeSplitOk && editedSplitOk ? "live merge & reverse split follow real bone A_90deg/B_135deg across anchor reversal" : liveDetail);

            // (7d) Scene reload (NO live snapshot): merge A+B -> A|B|C and reverse split A|B|C -> A,B MUST fail explicitly (never grab 45° or 180°!)
            bool reloadMergeBlocked = true;
            for (int rev = 0; rev < 2; rev++)
            {
                var anc = rev == 0
                    ? new[] { new SkirtGrabAnchorView { SlotKey = "A", ChainIndex = 1, DepthRatio = 0.85f }, new SkirtGrabAnchorView { SlotKey = "B", ChainIndex = 1, DepthRatio = 0.80f } }
                    : new[] { new SkirtGrabAnchorView { SlotKey = "B", ChainIndex = 1, DepthRatio = 0.80f }, new SkirtGrabAnchorView { SlotKey = "A", ChainIndex = 1, DepthRatio = 0.85f } };
                var outC = new int[1]; var outD = new float[1];
                string g; bool c; int rep; SkirtGrabUnresolvedReason r;

                // Both with PickOriginSlotKey="A" (new v14) and "" (legacy v14), for ExactPickAnchor / DepthOnlyEdited / ChainEdited
                string[] origins = { "A", "" };
                float[] depths = { 0.85f, 0.50f, 0.50f };
                for (int oi = 0; oi < origins.Length; oi++)
                {
                    for (int di = 0; di < depths.Length; di++)
                    {
                        bool ok = SkirtGrabMath.TryResolveManualGrabSlot(
                            "skirt", "", di == 2 ? 2 : 1, 1, depths[di], 0.85f, origins[oi], anc, 2, new[] { mergedView }, 1,
                            outC, outD, out g, out c, out rep, out r);
                        if (ok || outC[0] != -1 || r != SkirtGrabUnresolvedReason.MergedOrSplitRePickRequired)
                        {
                            reloadMergeBlocked = false;
                        }
                    }
                }
            }

            // Reload reverse split: saved while merged (PickOriginSlotKey="A|B|C", ChainIndex=2), reloaded after C removed (A & B separate)
            var mergedSavedAnc = new[] { new SkirtGrabAnchorView { SlotKey = "A", ChainIndex = 2, DepthRatio = 0.85f } };
            var outSplit = new int[2]; var outSplitD = new float[2];
            string sg; bool sc; int srep; SkirtGrabUnresolvedReason sr;
            bool reloadSplitBlocked = !SkirtGrabMath.TryResolveManualGrabSlot(
                "skirt", "", 2, 2, 0.85f, 0.85f, "A|B|C", mergedSavedAnc, 1, new[] { sepViewA, sepViewB }, 2,
                outSplit, outSplitD, out sg, out sc, out srep, out sr) &&
                outSplit[0] == -1 && outSplit[1] == -1 &&
                sr == SkirtGrabUnresolvedReason.MergedOrSplitRePickRequired;

            Check("ad4-r06-reload-merge-and-split-explicit-unresolved",
                reloadMergeBlocked && reloadSplitBlocked,
                "reload after merge or reverse split refuses wrong bone (45°/180°) with MergedOrSplitRePickRequired");

            var live = new SkirtLiveGrabSlotState { ChainIndex = 2, PickChainIndex = 1, PickOriginSlotKey = "A" };
            live.Anchors.Add(new SkirtGrabAnchorView { SlotKey = "A", ChainIndex = 1, DepthRatio = 0.85f });
            var capture = SkirtGrabMath.CaptureLiveGrabSlotSnapshot(live, sepDescriptors);
            var duplicate = new[] { sepDescriptors[0], sepDescriptors[0] };
            bool guarded = capture.HasValidSnapshot &&
                !SkirtGrabMath.RemapLiveGrabSlotAfterRebuild(live, capture, duplicate);
            var replacement = new SkirtLiveInstanceDescriptor<FakeBone>
            {
                SlotKey = "A", OriginSlotKey = "A", AllowGrab = true, PhysicsGroupId = "skirt",
                OriginalChainRoots = new[] { a0, a1, b0, a3 }
            };
            guarded &= !SkirtGrabMath.RemapLiveGrabSlotAfterRebuild(live, capture, new[] { replacement });
            replacement.OriginalChainRoots = new FakeBone[65];
            replacement.OriginalChainRoots[1] = a1;
            replacement.OriginalChainRoots[64] = a2;
            guarded &= !SkirtGrabMath.RemapLiveGrabSlotAfterRebuild(live, capture, new[] { replacement }) &&
                live.ChainIndex == 2 && live.PickChainIndex == 1 && live.Anchors[0].ChainIndex == 1;
            guarded &= SkirtGrabMath.RemapLiveGrabSlotAfterRebuild(live, capture, mergedDescriptors) &&
                live.ChainIndex == 4 && live.PickChainIndex == 2 && live.TargetGroupId == "" &&
                ReferenceEquals(mergedDescriptors[0].OriginalChainRoots[live.ChainIndex], a2);
            Check("ad4-r06-live-edited-atomic", guarded, "missing, duplicate and index 64 rejected before remap");

            var legacy = new SkirtLiveGrabSlotState { ChainIndex = 2, PickChainIndex = 1 };
            legacy.Anchors.Add(new SkirtGrabAnchorView { SlotKey = "A", ChainIndex = 1 });
            legacy.Anchors.Add(new SkirtGrabAnchorView { SlotKey = "B", ChainIndex = 1 });
            var unknown = SkirtGrabMath.CaptureLiveGrabSlotSnapshot(legacy, sepDescriptors);
            Check("ad4-r06-legacy-no-promotion", !unknown.HasValidSnapshot &&
                !SkirtGrabMath.RemapLiveGrabSlotAfterRebuild(legacy, unknown, mergedDescriptors) &&
                legacy.PickOriginSlotKey == "" && legacy.Anchors.Count == 2,
                "rebuild cannot manufacture a Pick origin for legacy edits");
        }

        // =========================================================================
        // 8. C3: 旧 v14 互換（未編集/深度のみ維持・鎖編集済み停止）& PickOriginSlotKey 往復
        // =========================================================================
        public static void LegacyV14CompatibilityAndPickOriginRoundtripC3()
        {
            var instA8 = MakeRingView("Cloth:0", "Cloth:0", new[] { "Cloth:0" }, "skirt", true, true,
                new double[] { 0, 45, 90, 135, 180, 225, 270, 315 });
            var instB12 = MakeRingView("Mod:Acc:0:outer", "Mod:Acc:0:outer", new[] { "Mod:Acc:0:outer" }, "skirt", true, false,
                new double[] { 0, 30, 60, 90, 120, 150, 180, 210, 240, 270, 300, 330 });
            var pair = new[] { instA8, instB12 };
            var anchorsFwd = new[]
            {
                new SkirtGrabAnchorView { SlotKey = "Cloth:0", ChainIndex = 2, DepthRatio = 0.85f },
                new SkirtGrabAnchorView { SlotKey = "Mod:Acc:0:outer", ChainIndex = 3, DepthRatio = 0.70f }
            };
            var anchorsRev = new[] { anchorsFwd[1], anchorsFwd[0] };

            var outC = new int[2]; var outD = new float[2];
            string g; bool c; int rep; SkirtGrabUnresolvedReason r;

            // (8a) Legacy v14 (PickOriginSlotKey="") ExactPickAnchor & DepthOnlyEdited remain valid in both anchor orders
            bool legacyExactFwd = SkirtGrabMath.TryResolveManualGrabSlot(
                "skirt", "", 2, 2, 0.85f, 0.85f, "", anchorsFwd, 2, pair, 2,
                outC, outD, out g, out c, out rep, out r) &&
                outC[0] == 2 && outC[1] == 3 && Math.Abs(outD[0] - 0.85f) < 1e-6f && Math.Abs(outD[1] - 0.70f) < 1e-6f;

            bool legacyDepthRev = SkirtGrabMath.TryResolveManualGrabSlot(
                "skirt", "", 2, 2, 0.40f, 0.85f, "", anchorsRev, 2, pair, 2,
                outC, outD, out g, out c, out rep, out r) &&
                outC[0] == 2 && outC[1] == 3 && Math.Abs(outD[0] - 0.40f) < 1e-6f && Math.Abs(outD[1] - 0.40f) < 1e-6f;

            // (8b) Legacy v14 ChainEdited on load (PickChainIndex=2, ChainIndex=5, PickOriginSlotKey="") -> MUST stop with AmbiguousOriginRePickRequired!
            bool legacyChainEditedStopped = !SkirtGrabMath.TryResolveManualGrabSlot(
                "skirt", "", 5, 2, 0.85f, 0.85f, "", anchorsFwd, 2, pair, 2,
                outC, outD, out g, out c, out rep, out r) &&
                outC[0] == -1 && outC[1] == -1 &&
                r == SkirtGrabUnresolvedReason.AmbiguousOriginRePickRequired;

            // (8c) Legacy v14 single-instance ChainEdited -> unambiguous, succeeds!
            var singleAnc = new[] { anchorsFwd[0] };
            bool legacySingleEditedOk = SkirtGrabMath.TryResolveManualGrabSlot(
                "skirt", "", 5, 2, 0.85f, 0.85f, "", singleAnc, 1, new[] { instA8 }, 1,
                outC, outD, out g, out c, out rep, out r) &&
                outC[0] == 5 && r == SkirtGrabUnresolvedReason.None;

            // (8d) Legacy v14 high-chain secondary (PickChainIndex=10 on 12-chain B, depth slightly shifted) -> unique chain index match succeeds
            var ancHighB = new[]
            {
                new SkirtGrabAnchorView { SlotKey = "Cloth:0", ChainIndex = 6, DepthRatio = 0.80f },
                new SkirtGrabAnchorView { SlotKey = "Mod:Acc:0:outer", ChainIndex = 10, DepthRatio = 0.75f }
            };
            bool legacyHighBExact = SkirtGrabMath.TryResolveManualGrabSlot(
                "skirt", "", 10, 10, 0.85f, 0.85f, "", ancHighB, 2, pair, 2,
                outC, outD, out g, out c, out rep, out r) &&
                outC[0] == 6 && outC[1] == 10;

            Check("ad4-c3-legacy-v14-compat-and-edited-stop",
                legacyExactFwd && legacyDepthRev && legacyChainEditedStopped && legacySingleEditedOk && legacyHighBExact,
                "legacy v14 keeps exact/depth-only/single-instance edits and blocks multi-instance ChainEdited with AmbiguousOriginRePickRequired");

            // Load an edited v14 document which lost its origin during a legacy save.
            var oldConfig = new SPCRSkirtConfig();
            oldConfig.EnsureNonNullFields();
            var oldSlot = oldConfig.GrabSlots[0];
            oldSlot.PickChainIndex = 2;
            oldSlot.ChainIndex = 5;
            oldSlot.PickOriginSlotKey = "Cloth:0";
            foreach (var a in anchorsRev)
                oldSlot.Anchors.Add(new GrabInstanceAnchor { SlotKey = a.SlotKey, ChainIndex = a.ChainIndex, DepthRatio = a.DepthRatio });
            string missingOrigin = oldConfig.ToXml().Replace("<PickOriginSlotKey>Cloth:0</PickOriginSlotKey>", "");
            var loaded = SPCRSkirtConfig.FromXml(missingOrigin).GrabSlots[0];
            var savedAnchors = loaded.Anchors.ConvertAll(a => new SkirtGrabAnchorView
                { SlotKey = a.SlotKey, ChainIndex = a.ChainIndex, DepthRatio = a.DepthRatio }).ToArray();
            Check("ad4-c3-edited-v14-xml", !SkirtGrabMath.TryResolveManualGrabSlot(
                loaded.TargetGroupId, "", loaded.ChainIndex, loaded.PickChainIndex, loaded.DepthRatio, loaded.PickDepthRatio,
                loaded.PickOriginSlotKey, savedAnchors, savedAnchors.Length, pair, 2, outC, outD, out g, out c, out rep, out r)
                && r == SkirtGrabUnresolvedReason.AmbiguousOriginRePickRequired && outC[0] == -1 && outC[1] == -1,
                "old build resave cannot silently resolve edited chain 5 from Pick 2");

            // (8e) PickOriginSlotKey XML roundtrip / Clone / CopyCharacterGlobalFrom / legacy XML missing tag (old-build resave simulation)
            var cfg = new SPCRSkirtConfig();
            cfg.EnsureNonNullFields();
            cfg.GrabSlots[0].Enabled = true;
            cfg.GrabSlots[0].ChainIndex = 2;
            cfg.GrabSlots[0].PickChainIndex = 2;
            cfg.GrabSlots[0].PickOriginSlotKey = "Cloth:0|Cloth:1";
            cfg.GrabSlots[1].PickOriginSlotKey = "Mod:Acc:3:frill";

            string xml = cfg.ToXml();
            var fromXml = SPCRSkirtConfig.FromXml(xml);
            var cloned = fromXml != null ? fromXml.Clone() : null;
            var copied = new SPCRSkirtConfig();
            if (cloned != null) copied.CopyCharacterGlobalFrom(cloned);
            var slotClone = cfg.GrabSlots[0].Clone();

            // Simulate old v14 build stripping <PickOriginSlotKey> element on resave
            string legacyResavedXml = xml
                .Replace("<PickOriginSlotKey>Cloth:0|Cloth:1</PickOriginSlotKey>", "")
                .Replace("<PickOriginSlotKey>Mod:Acc:3:frill</PickOriginSlotKey>", "");
            var fromLegacyResave = SPCRSkirtConfig.FromXml(legacyResavedXml);

            bool roundtripOk =
                fromXml != null && cloned != null && fromLegacyResave != null &&
                fromXml.GrabSlots[0].PickOriginSlotKey == "Cloth:0|Cloth:1" &&
                fromXml.GrabSlots[1].PickOriginSlotKey == "Mod:Acc:3:frill" &&
                cloned.GrabSlots[0].PickOriginSlotKey == "Cloth:0|Cloth:1" &&
                cloned.GrabSlots[1].PickOriginSlotKey == "Mod:Acc:3:frill" &&
                copied.GrabSlots[0].PickOriginSlotKey == "Cloth:0|Cloth:1" &&
                copied.GrabSlots[1].PickOriginSlotKey == "Mod:Acc:3:frill" &&
                slotClone.PickOriginSlotKey == "Cloth:0|Cloth:1" &&
                fromLegacyResave.GrabSlots[0].PickOriginSlotKey == string.Empty &&
                fromLegacyResave.GrabSlots[1].PickOriginSlotKey == string.Empty;

            Check("ad4-c3-pick-origin-slot-key-roundtrip-clone-copy-legacy", roundtripOk,
                "PickOriginSlotKey survives ToXml/FromXml/Clone/CopyCharacterGlobalFrom/Slot.Clone and defaults to \"\" when omitted by old v14 build");
        }

        // =========================================================================
        // 9. C2: 許容差直前/一致/直後 ＆ 深度変更→鎖変更→基準復帰・前後 Seek 履歴非依存
        // =========================================================================
        public static void DepthToleranceBoundaryAndSeekHistoryInvarianceC2()
        {
            // Exact binary-representable epsilon (1/8192 = 0.0001220703125f) and PickDepthEpsilon (1e-4f)
            const float binEps = 1f / 8192f;
            const float pickD = 0.5f;
            float justBeforeBin = pickD + (binEps * 0.5f); // diff < eps
            float exactBin = pickD + binEps;               // diff == eps
            float justAfterBin = pickD + (binEps * 1.5f);  // diff > eps

            bool binBoundaryOk =
                SkirtGrabMath.IsPickAnchorUnchanged(2, 2, justBeforeBin, pickD, binEps) &&
                SkirtGrabMath.ClassifyGrabSlotMode(2, 2, justBeforeBin, pickD, binEps) == SkirtGrabSlotMode.ExactPickAnchor &&
                !SkirtGrabMath.IsPickAnchorUnchanged(2, 2, exactBin, pickD, binEps) &&
                SkirtGrabMath.ClassifyGrabSlotMode(2, 2, exactBin, pickD, binEps) == SkirtGrabSlotMode.DepthOnlyEdited &&
                !SkirtGrabMath.IsPickAnchorUnchanged(2, 2, justAfterBin, pickD, binEps) &&
                SkirtGrabMath.ClassifyGrabSlotMode(2, 2, justAfterBin, pickD, binEps) == SkirtGrabSlotMode.DepthOnlyEdited;

            // Default PickDepthEpsilon (1e-4f) with 0.85f: verify just-before (<1e-4f) vs >=1e-4f
            float pick85 = 0.85f;
            float belowDefault = pick85 + 0.5e-4f;
            float aboveDefault = pick85 + 1.5e-4f;
            bool defaultEpsOk =
                SkirtGrabMath.ClassifyGrabSlotMode(2, 2, belowDefault, pick85, SkirtGrabMath.PickDepthEpsilon) == SkirtGrabSlotMode.ExactPickAnchor &&
                SkirtGrabMath.ClassifyGrabSlotMode(2, 2, aboveDefault, pick85, SkirtGrabMath.PickDepthEpsilon) == SkirtGrabSlotMode.DepthOnlyEdited;

            // Using Pick depth 0 allows exact equality with the production float epsilon.
            const float epsilon = SkirtGrabMath.PickDepthEpsilon;
            float[] adjacent = { MathF.BitDecrement(epsilon), epsilon, MathF.BitIncrement(epsilon) };
            for (int i = 0; i < adjacent.Length; i++)
            {
                bool exact = i == 0;
                defaultEpsOk &= SkirtGrabMath.IsPickAnchorUnchanged(2, 2, adjacent[i], 0f, epsilon) == exact &&
                    SkirtGrabMath.ClassifyGrabSlotMode(2, 2, adjacent[i], 0f, epsilon) ==
                    (exact ? SkirtGrabSlotMode.ExactPickAnchor : SkirtGrabSlotMode.DepthOnlyEdited);
            }
            Check("ad4-c2-depth-epsilon-before-exact-after", binBoundaryOk && defaultEpsOk,
                "strict < epsilon -> ExactPickAnchor; == epsilon and > epsilon -> DepthOnlyEdited");

            // Forward & reverse seek across: K0(Pick baseline) -> K1(DepthOnly) -> K2(ChainEdited) -> K3(Return to Pick baseline)
            var instA = MakeRingView("Cloth:0", "Cloth:0", new[] { "Cloth:0" }, "skirt", true, true,
                new double[] { 0, 45, 90, 135, 180, 225, 270, 315 });
            var instB = MakeRingView("Mod:Acc:0:sub", "Mod:Acc:0:sub", new[] { "Mod:Acc:0:sub" }, "skirt", true, false,
                new double[] { 0, 30, 60, 90, 120, 150, 180, 210, 240, 270, 300, 330 });
            var views = new[] { instA, instB };
            // Individual anchors: A at chain 2 (90°), depth 0.85; B at chain 4 (120° - offset from 90°!), depth 0.65
            var anchors = new[]
            {
                new SkirtGrabAnchorView { SlotKey = "Mod:Acc:0:sub", ChainIndex = 4, DepthRatio = 0.65f }, // reversed order
                new SkirtGrabAnchorView { SlotKey = "Cloth:0", ChainIndex = 2, DepthRatio = 0.85f }
            };

            // Keyframes (chainIndex, depthRatio)
            int[] kfChains = { 2, 2, 4, 2 };
            float[] kfDepths = { 0.85f, 0.35f, 0.35f, 0.85f };
            // Expected per keyframe:
            // K0 (Pick):        A=(2, 0.85), B=(4, 0.65) [individual anchors & depths!]
            // K1 (DepthOnly):   A=(2, 0.35), B=(4, 0.35) [individual chains kept, edited depth applied!]
            // K2 (ChainEdited): A=(4=180°, 0.35), B=(6=180°, 0.35) [angle-mapped from rep A!]
            // K3 (Return Pick): A=(2, 0.85), B=(4, 0.65) [exact individual anchors & depths restored!]
            int[] expA = { 2, 2, 4, 2 };
            int[] expB = { 4, 4, 6, 4 };
            float[] expDA = { 0.85f, 0.35f, 0.35f, 0.85f };
            float[] expDB = { 0.65f, 0.35f, 0.35f, 0.65f };

            bool seekOk = true;
            string seekDetail = string.Empty;
            // Forward (0->1->2->3) then Reverse (3->2->1->0) then random jump (0->2->1->3)
            int[] visitOrder = { 0, 1, 2, 3, 2, 1, 0, 2, 1, 3 };
            string cachedGrp = string.Empty;
            for (int step = 0; step < visitOrder.Length; step++)
            {
                int k = visitOrder[step];
                var outC = new int[2]; var outD = new float[2];
                string g; bool shouldCache; int rep; SkirtGrabUnresolvedReason r;
                bool ok = SkirtGrabMath.TryResolveManualGrabSlot(
                    "", cachedGrp, kfChains[k], 2, kfDepths[k], 0.85f, "Cloth:0", anchors, 2, views, 2,
                    outC, outD, out g, out shouldCache, out rep, out r);
                if (shouldCache) cachedGrp = g;

                if (!ok || rep != 0 ||
                    outC[0] != expA[k] || outC[1] != expB[k] ||
                    Math.Abs(outD[0] - expDA[k]) > 1e-6f || Math.Abs(outD[1] - expDB[k]) > 1e-6f)
                {
                    seekOk = false;
                    seekDetail = "step=" + step + " kf=" + k + " got A=(" + outC[0] + "," + outD[0] + ") B=(" + outC[1] + "," + outD[1] + ")";
                    break;
                }
            }
            Check("ad4-c2-forward-reverse-seek-history-invariant", seekOk,
                seekOk ? "Pick -> DepthOnly -> ChainEdited -> Return matches identically on forward/reverse/random seek with reversed anchors" : seekDetail);
        }

        // =========================================================================
        // 10. P1-03: 保留中の [P] 貼付 / [R] リセットは保留対応を陳腐化させ、旧個別深度を復活させない
        // =========================================================================
        public static void PendingPasteKeepsPastedDepthP103()
        {
            var a0 = new FakeBone("A_0");
            var a1 = new FakeBone("A_1");
            var a2 = new FakeBone("A_2");
            var descriptors = new List<SkirtLiveInstanceDescriptor<FakeBone>>
            {
                new SkirtLiveInstanceDescriptor<FakeBone>
                {
                    SlotKey = "A", OriginSlotKey = "A", SlotKeys = new[] { "A" },
                    PhysicsGroupId = "skirt", AllowGrab = true,
                    OriginalChainRoots = new[] { a0, a1, a2 }
                }
            };
            var view = MakeRingView("A", "A", new[] { "A" }, "skirt", true, true, new double[] { 0, 120, 240 });

            // 採取: 原根 3 本、代表 A、現鎖 = Pick 鎖 = 1、個別深度 0.85
            var slot = new SkirtLiveGrabSlotState
            {
                TargetGroupId = "skirt",
                ChainIndex = 1,
                PickChainIndex = 1,
                PickOriginSlotKey = "A",
                DepthRatio = 0.85f,
                PickDepthRatio = 0.85f
            };
            slot.Anchors.Add(new SkirtGrabAnchorView { SlotKey = "A", ChainIndex = 1, DepthRatio = 0.85f });

            var snap = SkirtGrabMath.CaptureLiveGrabSlotSnapshot(slot, descriptors);
            bool capturedOk = snap.HasValidSnapshot &&
                !SkirtGrabMath.IsLiveGrabSnapshotInputStale(slot, snap) &&
                ReferenceEquals(snap.CurrentChainBone, a1) &&
                ReferenceEquals(snap.PickOriginBone, a1) &&
                Math.Abs(snap.AnchorDepths[0] - 0.85f) < 1e-6f;

            // 待機中に [P] 貼付: 同じキーで現深度・Pick 深度・個別深度を 0.30 へ置換
            slot.DepthRatio = 0.30f;
            slot.PickDepthRatio = 0.30f;
            slot.Anchors[0] = new SkirtGrabAnchorView { SlotKey = "A", ChainIndex = 1, DepthRatio = 0.30f };

            // 陳腐化を検出して保留スナップショットを失効させる（原根同定の失敗ではない）。
            bool staleDetected = SkirtGrabMath.IsLiveGrabSnapshotInputStale(slot, snap);

            // 失効させなかった場合に旧深度が復活する経路（陳腐化ゲートが必要な理由）。
            var wouldResurrect = new SkirtLiveGrabSlotState
            {
                TargetGroupId = slot.TargetGroupId,
                ChainIndex = slot.ChainIndex,
                PickChainIndex = slot.PickChainIndex,
                PickOriginSlotKey = slot.PickOriginSlotKey,
                DepthRatio = slot.DepthRatio,
                PickDepthRatio = slot.PickDepthRatio
            };
            wouldResurrect.Anchors.Add(new SkirtGrabAnchorView { SlotKey = "A", ChainIndex = 1, DepthRatio = 0.30f });
            bool remapWouldApply = SkirtGrabMath.RemapLiveGrabSlotAfterRebuild(wouldResurrect, snap, descriptors);
            float resurrectedDepth = wouldResurrect.Anchors[0].DepthRatio;

            // 失効後は再構築後も貼付値 0.30 がそのまま維持される。
            var outC = new int[1];
            var outD = new float[1];
            string g; bool shouldCache; int rep; SkirtGrabUnresolvedReason r;
            var ancArr = slot.Anchors.ToArray();
            bool resolved = SkirtGrabMath.TryResolveManualGrabSlot(
                slot.TargetGroupId, "", slot.ChainIndex, slot.PickChainIndex, slot.DepthRatio, slot.PickDepthRatio,
                slot.PickOriginSlotKey, ancArr, ancArr.Length, new[] { view }, 1,
                outC, outD, out g, out shouldCache, out rep, out r);

            Check("ad4-p103-pending-paste-keeps-0.30-and-does-not-resurrect-0.85",
                capturedOk && staleDetected && resolved &&
                outC[0] == 1 && Math.Abs(outD[0] - 0.30f) < 1e-6f &&
                Math.Abs(slot.Anchors[0].DepthRatio - 0.30f) < 1e-6f,
                "captured=" + capturedOk + " staleDetected=" + staleDetected +
                " keptDepth=" + outD[0] +
                " (unguarded remap would resurrect " + resurrectedDepth + " via remap=" + remapWouldApply + ")");
        }

        // =========================================================================
        // 11. P2-06: 保留中の鎖編集は原根同定失敗に固定せず、最新編集鎖で再採取して Seek 復帰できる
        // =========================================================================
        public static void PendingChainEditReCaptureAndSeekReturnP206()
        {
            var a0 = new FakeBone("A_0");
            var a1 = new FakeBone("A_1");
            var a2 = new FakeBone("A_2");
            var descriptors = new List<SkirtLiveInstanceDescriptor<FakeBone>>
            {
                new SkirtLiveInstanceDescriptor<FakeBone>
                {
                    SlotKey = "A", OriginSlotKey = "A", SlotKeys = new[] { "A" },
                    PhysicsGroupId = "skirt", AllowGrab = true,
                    OriginalChainRoots = new[] { a0, a1, a2 }
                }
            };
            var view = MakeRingView("A", "A", new[] { "A" }, "skirt", true, true, new double[] { 0, 120, 240 });

            var slot = new SkirtLiveGrabSlotState
            {
                TargetGroupId = "skirt",
                ChainIndex = 1,
                PickChainIndex = 1,
                PickOriginSlotKey = "A",
                DepthRatio = 0.85f,
                PickDepthRatio = 0.85f
            };
            slot.Anchors.Add(new SkirtGrabAnchorView { SlotKey = "A", ChainIndex = 1, DepthRatio = 0.85f });

            var snapAt1 = SkirtGrabMath.CaptureLiveGrabSlotSnapshot(slot, descriptors);
            bool baselineOk = snapAt1.HasValidSnapshot &&
                ReferenceEquals(snapAt1.CurrentChainBone, a1) &&
                ReferenceEquals(snapAt1.PickOriginBone, a1);

            // 保留中に Timeline / GCT / UI から 1 -> 2 へ編集
            slot.ChainIndex = 2;
            bool staleAfterEdit = SkirtGrabMath.IsLiveGrabSnapshotInputStale(slot, snapAt1);

            // 旧実体が生存中なので最新編集鎖で再採取する（MergedOrSplitRePickRequired に固定しない）。
            var snapAt2 = SkirtGrabMath.CaptureLiveGrabSlotSnapshot(slot, descriptors);
            bool reCapturedOk = snapAt2.HasValidSnapshot &&
                !SkirtGrabMath.IsLiveGrabSnapshotInputStale(slot, snapAt2) &&
                ReferenceEquals(snapAt2.CurrentChainBone, a2) &&
                ReferenceEquals(snapAt2.PickOriginBone, a1);

            // Seek で 2 -> 1 へ戻す
            slot.ChainIndex = 1;
            var snapBackAt1 = SkirtGrabMath.CaptureLiveGrabSlotSnapshot(slot, descriptors);
            bool seekReturnOk = snapBackAt1.HasValidSnapshot &&
                !SkirtGrabMath.IsLiveGrabSnapshotInputStale(slot, snapBackAt1) &&
                ReferenceEquals(snapBackAt1.CurrentChainBone, a1) &&
                ReferenceEquals(snapBackAt1.PickOriginBone, a1);

            // 再構築後も同じ実骨へ戻る。
            var remapState = new SkirtLiveGrabSlotState
            {
                TargetGroupId = slot.TargetGroupId,
                ChainIndex = slot.ChainIndex,
                PickChainIndex = slot.PickChainIndex,
                PickOriginSlotKey = slot.PickOriginSlotKey,
                DepthRatio = slot.DepthRatio,
                PickDepthRatio = slot.PickDepthRatio
            };
            remapState.Anchors.Add(new SkirtGrabAnchorView { SlotKey = "A", ChainIndex = 1, DepthRatio = 0.85f });
            bool remapped = SkirtGrabMath.RemapLiveGrabSlotAfterRebuild(remapState, snapBackAt1, descriptors);

            var outC = new int[1];
            var outD = new float[1];
            string g; bool shouldCache; int rep; SkirtGrabUnresolvedReason r;
            var ancArr = remapState.Anchors.ToArray();
            bool resolved = SkirtGrabMath.TryResolveManualGrabSlot(
                remapState.TargetGroupId, "", remapState.ChainIndex, remapState.PickChainIndex,
                remapState.DepthRatio, remapState.PickDepthRatio, remapState.PickOriginSlotKey,
                ancArr, ancArr.Length, new[] { view }, 1,
                outC, outD, out g, out shouldCache, out rep, out r);
            FakeBone resolvedBone = resolved && outC[0] >= 0
                ? descriptors[0].OriginalChainRoots[outC[0]]
                : null;

            Check("ad4-p206-pending-chain-edit-recapture-and-seek-return",
                baselineOk && staleAfterEdit && reCapturedOk && seekReturnOk && remapped && resolved &&
                ReferenceEquals(resolvedBone, a1) &&
                r == SkirtGrabUnresolvedReason.None,
                "baseline=" + baselineOk + " staleAfterEdit=" + staleAfterEdit +
                " reCapturedAt2=" + reCapturedOk + " seekReturn=" + seekReturnOk +
                " remapped=" + remapped + " bone=" + resolvedBone + " reason=" + r);
        }
    }
}
