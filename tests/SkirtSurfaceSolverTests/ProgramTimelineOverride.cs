extern alias JobOffline;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using ExtensibleSaveFormat;
using KKAPI.Studio.SaveLoad;
using KKAPI.Utilities;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
using SPCRSkirt.Deform;
using SPCRSkirt.Timeline;
using Studio;
using UnityEngine;
using F = SPCRSkirt.Timeline.SkirtTimelineField;
using G = SPCRSkirt.Timeline.SkirtTimelineGrabField;
using Objects = KKAPI.Utilities.ReadOnlyDictionary<int, Studio.ObjectCtrlInfo>;

internal static partial class Program
{
    private static void TestTimelineOverrideAf1Af2Af3Af5()
    {
        // The clock cannot be read before Initialize, so the Unknown rows run first.
        _afChecks = 0;
        AfT.UnknownPriority();
        SpcrSkirtTimeline.Initialize();
        FakeStudioTimeline.Playing = false;
        int unknownRows = _afChecks;

        _afChecks = 0;
        AfT.OrderIndependence();
        AfT.NormalAndDeferredFrames();
        AfT.BuildFrame();
        AfT.FkResume();
        AfT.GateSwitch();
        AfT.ConfirmedCleanup();
        AfT.Keys();
        AfT.Highlight();
        AfT.JobParity();
        AfT.Af1SourceContracts();
        Console.WriteLine("af1 checks=" + _afChecks);

        _afChecks = unknownRows;
        AfT.GetValue();
        AfT.PriorityAndEdits();
        AfT.Cards();
        AfT.Gct();
        AfT.GctGet();
        AfT.Lifecycle();
        AfT.Guards();
        AfT.SnapshotCapture();
        AfT.Allocations();
        AfT.Af2SourceContracts();
        Console.WriteLine("af2 checks=" + _afChecks);

        _afChecks = 0;
        AfT.LeftHold();
        AfT.PauseAndStop();
        AfT.ChainRebuild();
        AfT.Af3SourceContracts();
        Console.WriteLine("af3 checks=" + _afChecks);

        _afChecks = 0;
        Persistence.TimelineProtection();
        Console.WriteLine("af5 checks=" + _afChecks);
        SpcrSkirtCharaController.AllControllers.Clear();
    }

    /// <summary>One Studio character driven through the delegates that the product registered with Timeline.</summary>
    private sealed class TimelineRig
    {
        public readonly OCIChar Oci = new OCIChar();
        public SpcrSkirtCharaController C => Oci.charInfo.Controller;
        public SPCRSkirtConfig Cfg => C.Config;

        public TimelineRig(int chains = 8)
        {
            Cfg.EnsureNonNullFields();
            Cfg.EnsureGrabSlotsNormalized();
            C.RegisterGroups();
            if (chains > 0) C.AddRuntime("a", "skirt", chains);
            C.CallLog.Clear();
            NextFrame();
        }

        public SkirtSpcrInstance Inst => C.Instances[0];
        public static void NextFrame() { Time.frameCount++; }
        public static SkirtTimelineParam Key(string id, string key = "", int slot = -1) => new SkirtTimelineParam(key, id, slot, key);

        public void Bool(string id, bool v, int slot = -1)
            => TimelineCompatibility.Model<bool>("skirt_bool").Before(Oci, Key(id, "", slot), v, !v, 0.5f);
        public void Float(string id, float v, string key = "", int slot = -1)
            => TimelineCompatibility.Model<float>("skirt_float").Before(Oci, Key(id, key, slot), v, v, 0f);
        public void Vec(string id, float x, float y, float z, string key = "", int slot = -1)
        {
            var v = new Vector3(x, y, z);
            TimelineCompatibility.Model<Vector3>("skirt_vector3").Before(Oci, Key(id, key, slot), v, v, 0f);
        }
        public void Chain(int v, int slot = 0)
            => TimelineCompatibility.Model<int>("skirt_int").Before(Oci, Key("grab.chain", "", slot), v, v, 0f);

        public bool GetBool(string id, int slot = -1) => TimelineCompatibility.Model<bool>("skirt_bool").GetValue(Oci, Key(id, "", slot));
        public float GetFloat(string id, string key = "", int slot = -1) => TimelineCompatibility.Model<float>("skirt_float").GetValue(Oci, Key(id, key, slot));
        public Vector3 GetVec(string id, string key = "", int slot = -1) => TimelineCompatibility.Model<Vector3>("skirt_vector3").GetValue(Oci, Key(id, key, slot));
        public int GetChain(int slot = 0) => TimelineCompatibility.Model<int>("skirt_int").GetValue(Oci, Key("grab.chain", "", slot));

        public void Tick() { C.TimelineTick(); NextFrame(); }
    }

    private static class AfT
    {
        private static bool Is(Vector3 v, float x, float y, float z) => v.x == x && v.y == y && v.z == z;
        private static bool Order(List<string> log, params string[] expected)
        {
            int at = 0;
            foreach (string e in expected)
            {
                at = log.IndexOf(e, at);
                if (at < 0) return false;
                at++;
            }
            return true;
        }

        // ---- af1 -------------------------------------------------------------------------------

        public static void OrderIndependence()
        {
            bool ok = true;
            foreach (bool enable in new[] { true, false })
            foreach (bool physicsFirst in new[] { true, false })
            {
                var r = new TimelineRig();
                r.Cfg.EnableSurfaceDeform = !enable;
                r.Inst.ApplyConfig(r.Cfg);
                if (physicsFirst) r.Float("phys.blendRatio", 0.92f);
                r.Bool("deform.enabled", enable);
                if (!physicsFirst) r.Float("phys.blendRatio", 0.92f);
                ok &= r.Inst[F.BlendRatio] != 0.92f && r.Inst.Gate != enable && r.Cfg.EnableSurfaceDeform != enable;
                r.Tick();
                ok &= r.Inst[F.BlendRatio] == 0.92f && r.Inst.Gate == enable && r.Cfg.EnableSurfaceDeform == enable &&
                    r.Cfg.BlendRatio != 0.92f && !r.C._hasModifiedData;
            }
            Af("af1-blend-and-l2-both-orders", ok, "callbacks only record; one tick applies both");

            var g = new TimelineRig();
            g.Cfg.GetOrCreateGroup("grp_1");
            g.C.RegisterGroups();
            var b = g.C.AddRuntime("b", "grp_1");
            // Two instances of one group and one of another receive only their own scope.
            g.Float("phys.fakeWavePower", 0.3f, "grp_1");
            g.Float("phys.fakeWavePower", 0.2f);
            g.Tick();
            Af("af1-group-scopes", g.Inst[F.FakeWavePower] == 0.2f && b[F.FakeWavePower] == 0.3f);
        }

        public static void NormalAndDeferredFrames()
        {
            var r = new TimelineRig();
            // Config already matches the request, only the applied gate is behind.
            r.Cfg.EnableSurfaceDeform = true;
            r.Inst.Gate = false;
            r.Bool("deform.enabled", true);
            r.Tick();
            Af("af1-normal-frame-uses-applied-gate-not-config", r.Inst.Gate);

            r.Cfg.GrabSlots[0].ChainIndex = 1;
            r.C._rebuildPending = r.C.AccessoryWait = true;
            r.Bool("deform.enabled", false);
            r.Chain(5);
            r.Float("grab.weight", 0.4f, "", 0);
            int generation = r.C.Overrides.BuildGeneration;
            r.Tick();
            Af("af1-deferred-frame-syncs-l2-and-holds-chain", !r.Inst.Gate && r.Cfg.GrabSlots[0].ChainIndex == 1 &&
                r.Cfg.GrabSlots[0].Weight == 0.4f && r.GetChain() == 5 && r.C.Overrides.BuildGeneration == generation);

            r.C.AccessoryWait = false;
            r.Tick();
            Af("af1-held-chain-applied-by-build", r.Cfg.GrabSlots[0].ChainIndex == 5 && r.C.Overrides.BuildGeneration == generation + 1);

            var empty = new TimelineRig(0);
            empty.Bool("deform.enabled", false);
            empty.Float("phys.blendRatio", 0.7f);
            empty.Chain(3);
            empty.Tick();
            bool carried = !empty.Cfg.EnableSurfaceDeform && empty.C.Overrides.HasPendingFields && empty.GetChain() == 3 &&
                empty.Cfg.GrabSlots[0].ChainIndex == -1;
            empty.C.RebuildNow(8);
            Af("af1-no-instance-carries-over", carried && empty.Inst[F.BlendRatio] == 0.7f && empty.Cfg.GrabSlots[0].ChainIndex == 3 &&
                !empty.C.Overrides.HasAnyPending);
        }

        public static void BuildFrame()
        {
            var r = new TimelineRig();
            r.Cfg.EnableSurfaceDeform = true;
            r.Bool("deform.enabled", false);
            r.Float("phys.horizontalTension", 0.31f);
            r.Float("deform.margin", 0.011f);
            r.Chain(4);
            r.C._rebuildPending = true;
            int seenGeneration = -1;
            int before = r.C.Overrides.BuildGeneration;
            r.C.RemapDuringBuild = () =>
            {
                seenGeneration = r.C.Overrides.BuildGeneration;
                r.C.CallLog.Add("remap");
                r.Cfg.GrabSlots[0].ChainIndex = 2;
            };
            r.C.CallLog.Clear();
            r.C.TimelineTick();
            var o = r.C.Overrides;
            Af("af1-build-completes-stage-b-after-remap-before-settle",
                Order(r.C.CallLog, "build", "remap", "colliders", "supplier", "settle") && seenGeneration == before &&
                o.BuildGeneration == before + 1 && o.AppliedBuildGeneration == o.BuildGeneration && !o.HasAnyPending &&
                !r.Inst.Gate && r.Inst[F.HorizontalTension] == 0.31f && r.Inst[F.DeformMargin] == 0.011f &&
                r.Cfg.GrabSlots[0].ChainIndex == 4);

            int writes = r.Inst.FieldWrites, calls = r.C.CallLog.Count;
            r.C.TimelineTick();
            Af("af1-applied-generation-is-not-repeated", r.Inst.FieldWrites == writes && r.C.CallLog.Count == calls);
        }

        public static void FkResume()
        {
            var r = new TimelineRig();
            r.Cfg.EnableSurfaceDeform = true;
            r.Inst.ApplyConfig(r.Cfg);
            r.C.SetFk(true);
            r.Bool("deform.enabled", false);
            r.Float("phys.blendRatio", 0.92f);
            r.Float("grab.depth", 0.25f, "", 1);
            r.C.SetFk(false); // synchronous, before any tick
            Af("af1-sync-fk-resume-confirms-requests-first", !r.Cfg.EnableSurfaceDeform && !r.Inst.Gate &&
                r.Inst[F.BlendRatio] == 0.92f && r.Cfg.GrabSlots[1].DepthRatio == 0.25f);

            var quiet = new TimelineRig();
            quiet.C.SetFk(true);
            int writes = quiet.Inst.FieldWrites;
            quiet.C.SetFk(false);
            Af("af1-fk-resume-without-changes-is-untouched", quiet.Inst.FieldWrites == writes);
        }

        public static void GateSwitch()
        {
            var r = new TimelineRig(0);
            r.Cfg.EnableSurfaceDeform = false;
            r.Cfg.GetOrCreateGroup("strong").WeightCleanupStrength = 0.5f;
            r.C.RegisterGroups();
            r.C.ConfirmWeightCleanupStrengths();
            r.C.AddRuntime("low", "skirt", 8, 1);
            r.C.AddRuntime("high", "strong", 8, 3);
            r.C.CallLog.Clear();
            r.Bool("deform.enabled", true);
            int suppliers = SkirtSurfaceDeformManager.SupplierSyncs;
            SkirtPipelineDiagnostics.Enabled = true;
            SkirtPipelineDiagnostics.Started = SkirtPipelineDiagnostics.Ended = 0;
            r.Tick();
            Af("af1-switch-priority-then-colliders-then-supplier",
                Order(r.C.CallLog, "gate:high", "gate:low", "colliders", "colliders", "supplier") &&
                SkirtSurfaceDeformManager.SupplierSyncs == suppliers + 1 &&
                SkirtPipelineDiagnostics.Started == 1 && SkirtPipelineDiagnostics.Ended == 1);
            r.Tick();
            Af("af1-switch-runs-once", SkirtPipelineDiagnostics.Started == 1);

            r.Bool("deform.enabled", false);
            r.C.CallLog.Clear();
            r.Tick();
            Af("af1-own-l2-off-keeps-supplying-others", r.C.CallLog.Contains("supplier"));

            r.C.Instances[0].ThrowOnSwitch = true;
            r.Bool("deform.enabled", true);
            bool threw = false;
            try { r.Tick(); }
            catch (InvalidOperationException) { threw = true; }
            Af("af1-switch-measurement-ends-on-exception", threw && SkirtPipelineDiagnostics.Started == SkirtPipelineDiagnostics.Ended);
            SkirtPipelineDiagnostics.Enabled = false;

            // Same priority: instances without weight cleanup switch first.
            var s = new TimelineRig(0);
            s.Cfg.EnableSurfaceDeform = false;
            s.Cfg.GetOrCreateGroup("strong").WeightCleanupStrength = 0.5f;
            s.C.RegisterGroups();
            s.C.ConfirmWeightCleanupStrengths();
            s.C.AddRuntime("cleaned", "strong", 8, 2);
            s.C.AddRuntime("plain", "skirt", 8, 2);
            s.C.CallLog.Clear();
            s.Bool("deform.enabled", true);
            s.Tick();
            Af("af1-switch-zero-strength-first", Order(s.C.CallLog, "gate:plain", "gate:cleaned"));
        }

        public static void ConfirmedCleanup()
        {
            var r = new TimelineRig();
            var group = r.Cfg.GetOrCreateGroup("skirt");
            group.WeightCleanupStrength = 0.2f;
            r.C.ConfirmWeightCleanupStrengths();
            group.WeightCleanupStrength = 0.9f; // slider drag before the flush
            Af("af1-retry-strength-is-the-confirmed-one", r.C.CleanupStrength(r.Inst) == 0.2f && r.C.CleanupEditing(r.Inst));

            r.Cfg.EnableSurfaceDeform = false;
            r.Inst.Gate = true;
            r.Bool("deform.enabled", false);
            r.Tick();
            bool released = !r.Inst.Gate;
            r.Bool("deform.enabled", true);
            r.Tick();
            bool held = !r.Inst.Gate;
            r.C.ConfirmWeightCleanupStrengths(); // flush
            r.Tick();
            Af("af1-editing-group-releases-now-builds-after-flush", released && held && r.Inst.Gate && r.C.CleanupStrength(r.Inst) == 0.9f);

            group.WeightCleanupStrength = 0.6f;
            r.C.Outfit.Change();
            Af("af1-confirmed-strength-follows-outfit-generation", r.C.CleanupStrength(r.Inst) == 0.6f);

            var c = new SkirtConfirmedCleanupStrengths();
            bool fresh = !c.IsCurrent(0);
            c.Begin(3);
            c.Confirm("a", 0.4f);
            bool stored = c.IsCurrent(3) && !c.IsCurrent(4) && c.Get("a") == 0.4f && c.Get("b") == 0f && c.Get(null) == 0f;
            c.Begin(4);
            Af("af1-confirmed-strength-store", fresh && stored && c.Get("a") == 0f);
        }

        private static SkirtTimelineParam RoundTrip(SkirtTimelineParam key, string drop = null)
        {
            var model = TimelineCompatibility.Model<float>("skirt_float");
            var text = new StringWriter();
            using (var writer = new XmlTextWriter(text))
            {
                writer.WriteStartElement("k");
                model.Write(null, writer, key);
                writer.WriteEndElement();
            }
            var doc = new XmlDocument();
            doc.LoadXml(text.ToString());
            if (drop != null) doc.DocumentElement.RemoveAttribute(drop);
            return model.Read(null, doc.DocumentElement);
        }

        public static void Keys()
        {
            bool same = true;
            foreach (var key in new[]
            {
                new SkirtTimelineParam("", "deform.margin", -1, ""), new SkirtTimelineParam("grp_1", "phys.wind", -1, "grp_1"),
                new SkirtTimelineParam("grp_1", "phys.wind", -1, "other")
            })
            {
                var back = RoundTrip(key);
                same &= back.Equals(key) && back.GetHashCode() == key.GetHashCode() && back.SlotKey == key.SlotKey && back.GroupId == key.GroupId;
            }
            var noGroup = RoundTrip(new SkirtTimelineParam("grp_1", "phys.blendRatio", -1, "grp_1"), "groupId");
            var noSlot = RoundTrip(new SkirtTimelineParam("grp_1", "phys.blendRatio", -1, "grp_1"), "slotKey");
            Af("af1-xml-round-trip-keeps-raw-keys", same && noGroup.SlotKey == "grp_1" && noGroup.GroupId == "" &&
                noSlot.SlotKey == "" && noSlot.GroupId == "grp_1");

            var r = new TimelineRig();
            r.Cfg.GetOrCreateGroup("grp_1");
            r.C.RegisterGroups();
            var b = r.C.AddRuntime("b", "grp_1");
            var model = TimelineCompatibility.Model<float>("skirt_float");
            void Send(SkirtTimelineParam key, float v) { model.Before(r.Oci, key, v, v, 0f); r.Tick(); }

            float skirt = r.Inst[F.BlendRatio];
            Send(noGroup, 0.11f);
            bool slotOnly = b[F.BlendRatio] == 0.11f && r.Inst[F.BlendRatio] == skirt;
            Send(noSlot, 0.22f);
            bool groupOnly = r.Inst[F.BlendRatio] == 0.22f && b[F.BlendRatio] == 0.11f;
            Send(new SkirtTimelineParam("grp_1", "phys.blendRatio", -1, "skirt"), 0.33f);
            Af("af1-slotkey-wins-over-missing-or-conflicting-groupid", slotOnly && groupOnly &&
                b[F.BlendRatio] == 0.33f && r.Inst[F.BlendRatio] == 0.22f);

            float root = r.Cfg.SurfaceDeformMargin;
            Send(TimelineRig.Key("deform.margin"), 0.010f);
            bool all = r.Inst[F.DeformMargin] == 0.010f && b[F.DeformMargin] == 0.010f;
            Send(TimelineRig.Key("deform.margin", "grp_1"), 0.004f);
            bool layered = r.Inst[F.DeformMargin] == 0.010f && b[F.DeformMargin] == 0.004f &&
                r.GetFloat("deform.margin", "grp_1") == 0.004f && r.GetFloat("deform.margin", "skirt") == 0.010f &&
                r.GetFloat("deform.margin") == 0.010f;
            r.C.Overrides.ReleaseDeformField(F.DeformMargin);
            r.Float("deform.margin", 0.006f, "skirt"); // explicit override of the first instance
            r.Tick();
            Af("af1-l2-explicit-then-character-then-root", all && layered && r.Cfg.SurfaceDeformMargin == root &&
                r.GetFloat("deform.margin") == root && r.GetFloat("deform.margin", "grp_1") == root && r.GetFloat("deform.margin", "skirt") == 0.006f);
            Af("af1-default-group-constant", SkirtTimelineOverrideState.DefaultGroupId == PhysicsGroupIds.Default);
        }

        public static void Highlight()
        {
            var r = new TimelineRig();
            // The Settings card sends margin with an empty key and asks the highlight with the same key.
            SpcrSkirtTimeline.SelectTarget(r.Oci, "", "deform.margin", -1, "Margin", typeof(float), "");
            var model = TimelineCompatibility.Model<float>("skirt_float");
            bool on = SpcrSkirtTimeline.IsSelected(r.Oci, "", "deform.margin", -1) && !SpcrSkirtTimeline.IsSelected(r.Oci, "skirt", "deform.margin", -1) &&
                model.IsCompatible(r.Oci) && model.GetParameter(r.Oci).SlotKey == "" && model.GetParameter(r.Oci).GroupId == "";
            SpcrSkirtTimeline.ClearSelection();
            bool off = !SpcrSkirtTimeline.IsSelected(r.Oci, "", "deform.margin", -1);
            SpcrSkirtTimeline.SelectTarget(r.Oci, "skirt", "phys.wind", -1, "Wind", typeof(Vector3), "skirt");
            Af("af1-highlight-and-second-click", on && off && SpcrSkirtTimeline.IsSelected(r.Oci, "skirt", "phys.wind", -1) &&
                !SpcrSkirtTimeline.IsSelected(r.Oci, "", "phys.wind", -1));
            SpcrSkirtTimeline.ClearSelection();
        }

        public static void JobParity()
        {
            var parity = JobOffline::SPCRSkirt.JobOfflineTests.JobOfflineVerification.RunTimelineComposeParity();
            Af(parity.Name, parity.Passed, parity.Detail);
        }

        private const string Chara = "Core/SpcrSkirtCharaController.cs";
        private const string CharaTimeline = "Core/SpcrSkirtCharaController.Timeline.cs";
        private const string Instance = "Core/SkirtSpcrInstance.cs";

        public static void Af1SourceContracts()
        {
            string tick = Af6.Body(Chara, "internal void TickLateUpdate()");
            Af("af1-tick-order-source-contract", Af6.InOrder(tick, "ConfirmTimelineRequests();", "if (_rebuildReservation.Tick()) RunReservedRebuild();",
                "if (_rebuildDeferredUntilVisible)", "ApplyTimelineToInstances();", "UpdateGrabTargets();",
                "RetryPendingMeshReservationsIfSlotAvailable();", ".SyncColliders(Config);"));

            string build = Af6.Body(Chara, "private void RebuildNowCore()");
            Af("af1-rebuild-order-source-contract", Af6.InOrder(build, "ConfirmTimelineRequests();", "_rebuildReservation.Clear();", "EnsureLiveGrabSnapshotsCaptured();",
                "HasUnreadyAccessorySlots()", "TimelineOverrides = _timelineOverrides", "ApplyLiveGrabRemapAfterBuild(liveGrabSnapshots);",
                "ApplyAllWeightCleanup();", "RebuildDeformersCore();", "CompleteTimelineAfterBuild();", ".SyncColliders(Config);",
                "SkirtSurfaceDeformManager.SyncCharacterSupplier(this);", "TryRunInitialSettle(false);") &&
                Af6.Occurrences(build, "CompleteTimelineAfterBuild") == 1 && Af6.Occurrences(build, "SyncCharacterSupplier") == 1);

            string fk = Af6.Body(Chara, "public void OnStudioSkirtFkChanged(bool active)");
            string prepare = Af6.Body(CharaTimeline, "private void PrepareTimelineForFkResume()");
            string resume = Af6.Body(Instance, "internal void ApplyConfigWithoutInitBeforeFkResume(");
            Af("af1-fk-resume-source-contract", Af6.InOrder(fk, "if (!active) PrepareTimelineForFkResume();", "HandleStudioSkirtFkNotification(") &&
                Af6.InOrder(prepare, "ConfirmTimelineRequests();", "RequestFkResumeConfig();") &&
                Af6.InOrder(resume, "!_hasPendingFkConfig) return;", "ApplyConfigToControllerCore("));

            string instBuild = Af6.Body(Instance, "public bool Build(");
            string core = Af6.Body(Instance, "private void ApplyConfigToControllerCore(");
            string running = Af6.Body(Instance, "private void ComposeTimelineWhileRunning()");
            string init = Af6.Body(Instance, "private void ComposeTimelineBeforeInit()");
            Af("af1-compose-after-applyto-source-contract",
                Af6.InOrder(instBuild, "_effectiveConfig.ApplyTo(", "ComposeTimelineBeforeInit();", "Controller.UpdateJointConnection();", "Controller.ActivateRuntime(") &&
                Af6.InOrder(core, "cfg.ApplyTo(", "ComposeTimelineWhileRunning();") &&
                running.Contains("Controller.SetGravityInPlace(") && running.Contains("Controller.SetHorizontalTensionInPlace(x)") &&
                running.Contains("Controller.SetHorizontalCompressionInPlace(x)") && !init.Contains("InPlace("));

            string resolve = Af6.Body(Instance, "private static SPCRSkirtConfig ResolveEffectiveConfig(");
            Af("af1-effective-config-is-independent-source-contract", resolve.Contains("return baseConfig.ClonePhysicsSnapshot();") &&
                Af6.Occurrences(resolve, "return baseConfig;") == 1);

            string light = Af6.Body(CharaTimeline, "private void SyncSurfaceDeformGate()");
            string gate = Af6.Body(Instance, "internal void SetSurfaceDeformGateInPlace(bool enabled)");
            string all = CleanupSource("src/SPCRSkirt.Shared/" + CharaTimeline);
            Af("af1-light-switch-source-contract", !all.Contains("ApplyAllWeightCleanup") && !all.Contains("ApplyParametersInPlace") &&
                !light.Contains("Clone") && Af6.InOrder(light, "StartDeformSwitch();", "try", "priority = 3", "SetSurfaceDeformGateInPlace(enabled)",
                    "SyncColliders(Config)", "SyncCharacterSupplier(this)", "finally", "EndDeformSwitch();") &&
                Af6.InOrder(gate, "_baseEnableSurfaceDeform = enabled;", "if (_groupConfig == null) _appliedGroupEnableSurfaceDeform = enabled;",
                    "_effectiveConfig.EnableSurfaceDeform = enabled && _appliedGroupEnableSurfaceDeform;", "SyncDeformerConfig(_effectiveConfig);") &&
                !gate.Contains("FindGroup") && !gate.Contains("Clone"));

            string cleanup = Af6.Body(Chara, "private void ApplyAllWeightCleanup()");
            string retry = Af6.Body(Chara, "private void RetryPendingMeshReservationsIfSlotAvailable()");
            string flush = Af6.Body("UI/SpcrSkirtGui.cs", "private void FlushPendingWeightCleanupApply()");
            Af("af1-confirmed-strength-source-contract", Af6.Occurrences(cleanup, "ConfirmedCleanupStrength(") == 2 && !cleanup.Contains("WeightCleanupStrength(") &&
                Af6.InOrder(retry, "IsCleanupStrengthEditing(inst)", "RebuildDeformersCore();") &&
                Af6.InOrder(flush, "CanFlush(", "ConfirmWeightCleanupStrengths();", "ApplyParametersInPlace(false);"));
        }

        // ---- af2 -------------------------------------------------------------------------------

        public static void UnknownPriority()
        {
            var state = new SkirtTimelineOverrideState();
            bool idle = !state.IsTimelinePrioritized(TimelinePlaybackState.Unknown, 10) && !state.IsTimelinePrioritized(TimelinePlaybackState.Stopped, 10);
            state.RecordFloat("", "phys.blendRatio", -1, 0.5f, 10);
            Af("af2-three-state-priority", idle && state.IsTimelinePrioritized(TimelinePlaybackState.Playing, 99) &&
                state.IsTimelinePrioritized(TimelinePlaybackState.Unknown, 10) && !state.IsTimelinePrioritized(TimelinePlaybackState.Unknown, 11) &&
                !state.IsTimelinePrioritized(TimelinePlaybackState.Stopped, 10));
            state.RecordFloat("", "phys.blendRatio", -1, float.NaN, 12);
            state.RecordFloat("nobody", "phys.blendRatio", -1, 0.5f, 12);
            Af("af2-rejected-notification-is-not-valid", !state.IsTimelinePrioritized(TimelinePlaybackState.Unknown, 12));

            // Real path while the clock is unreadable.
            var c = new OCIChar().charInfo.Controller;
            c.Config.EnsureNonNullFields();
            Time.frameCount++;
            c.Overrides.RecordFloat("", "phys.blendRatio", -1, 0.5f, Time.frameCount);
            c.TimelineBlendRatio = 0.1f;
            bool kept = c.Overrides.IsGroupActive("skirt", F.BlendRatio);
            Time.frameCount++;
            c.TimelineBlendRatio = 0.1f;
            Af("af2-unknown-same-frame-then-released", kept && SpcrSkirtTimeline.GetPlaybackState() == TimelinePlaybackState.Unknown &&
                !c.Overrides.IsGroupActive("skirt", F.BlendRatio) && c.Config.BlendRatio == 0.1f);
        }

        public static void GetValue()
        {
            var r = new TimelineRig(4);
            r.Bool("deform.enabled", !r.Cfg.EnableSurfaceDeform);
            r.Bool("grab.enabled", true, 2);
            r.Float("grab.weight", 0.3f, "", 2);
            r.Float("phys.fakeWaveSpeed", 7f);
            r.Vec("phys.wind", 1, 2, 3);
            r.Vec("grab.offset", 0.1f, 0.2f, -0.1f, "", 2);
            r.Chain(7);
            bool before = r.GetBool("deform.enabled") != r.Cfg.EnableSurfaceDeform && r.GetBool("grab.enabled", 2) && !r.Cfg.GrabSlots[2].Enabled &&
                r.GetFloat("grab.weight", "", 2) == 0.3f && r.GetFloat("phys.fakeWaveSpeed") == 7f && Is(r.GetVec("phys.wind"), 1, 2, 3) &&
                Is(r.GetVec("grab.offset", "", 2), 0.1f, 0.2f, -0.1f) && r.GetChain() == 7;
            Af("af2-getvalue-before-apply", before);
            r.Tick();
            Af("af2-getvalue-after-rejection-is-effective", r.GetChain() == -2 && r.Cfg.GrabSlots[0].ChainIndex == -2 && r.GetChain(3) == -1);
            r.C.RebuildNow(8);
            Af("af2-raw-chain-revalidated-in-next-generation", r.GetChain() == 7 && r.Cfg.GrabSlots[0].ChainIndex == 7);

            var fallback = new TimelineRig();
            fallback.Inst.SetRuntimeField(F.FakeWavePower, 0.44f, 0, 0);
            Af("af2-getvalue-falls-back-to-runtime-and-config", fallback.GetFloat("phys.fakeWavePower") == 0.44f &&
                fallback.GetFloat("grab.depth", "", 0) == fallback.Cfg.GrabSlots[0].DepthRatio &&
                fallback.GetFloat("deform.maxOffset") == fallback.Cfg.SurfaceDeformMaxOffset);
        }

        public static void PriorityAndEdits()
        {
            // Saved 0, displayed Y=2: moving Y back to 0 must reach the runtime although it equals the saved value.
            var r = new TimelineRig();
            r.Vec("phys.wind", 1, 2, 3);
            r.Tick();
            bool started = Is(r.GetVec("phys.wind"), 1, 2, 3) && r.Cfg.WindForce.Y == 0f;
            bool edit = r.C.BeginTimelinePhysicsEdit(r.Cfg, "skirt", F.Wind);
            r.Cfg.WindForce.Y = 0f;
            r.C.ApplyEdit();
            Af("af2-stopped-same-as-saved-edit-redistributes", started && edit && r.Inst[F.Wind, 0] == 1 && r.Inst[F.Wind, 1] == 0 &&
                r.Inst[F.Wind, 2] == 3 && !r.C.Overrides.IsGroupActive("skirt", F.Wind));

            r.Vec("phys.gravity", 4, -5, 6);
            r.Tick();
            r.C.BeginTimelinePhysicsEdit(r.Cfg, "skirt", F.Gravity);
            r.Cfg.Gravity.X = 9;
            r.C.ApplyEdit();
            Af("af2-gravity-axis-edit-keeps-displayed-axes", r.Inst[F.Gravity, 0] == 9 && r.Inst[F.Gravity, 1] == -5 && r.Inst[F.Gravity, 2] == 6);

            r.Vec("grab.offset", 0.1f, 0.2f, 0.3f, "", 1);
            r.C.BeginTimelineGrabEdit(1, G.Offset); // still unapplied
            r.Cfg.GrabSlots[1].LocalOffset.Y = 0f;
            r.Tick();
            var off = r.Cfg.GrabSlots[1].LocalOffset;
            Af("af2-offset-axis-edit-keeps-displayed-axes", off.X == 0.1f && off.Y == 0f && off.Z == 0.3f);

            // Playing: every manual path is refused and the runtime keeps the Timeline values.
            var p = new TimelineRig();
            FakeStudioTimeline.Playing = true;
            p.Bool("deform.enabled", false);
            p.Vec("phys.wind", 1, 2, 3);
            p.Float("deform.margin", 0.01f);
            p.Bool("grab.enabled", true, 0);
            p.Float("grab.weight", 0.6f, "", 0);
            p.Float("grab.depth", 0.7f, "", 0);
            p.Vec("grab.offset", 0.1f, 0, 0, "", 0);
            p.Chain(5);
            p.Tick();
            var slot = p.Cfg.GrabSlots[0];
            bool refused = !p.C.BeginTimelinePhysicsEdit(p.Cfg, "skirt", F.Wind) && !p.C.BeginTimelineDeformEdit(F.DeformMargin) &&
                !p.C.BeginTimelineDeformEnabledEdit() && !p.C.BeginTimelineGrabEdit(0, G.Weight) &&
                !p.C.TryApplyGrabChainInput(0, 1, true, out _) && slot.ChainIndex == 5 && p.Cfg.WindForce.X == 0f;
            // Items the Timeline does not own stay editable.
            refused &= p.C.BeginTimelinePhysicsEdit(p.Cfg, "skirt", F.Gravity) && p.C.BeginTimelineGrabEdit(1, G.Weight);
            Af("af2-playing-ui-refused", refused);

            p.Inst.PickedChain = 3;
            bool picked = p.C.CommitPick();
            Af("af2-playing-pick-keeps-chain-and-depth", picked && slot.ChainIndex == 5 && slot.DepthRatio == 0.7f && slot.PickChainIndex == 3);

            p.C.ReleaseTimelineGroupPhysics("skirt");
            p.Cfg.WindForce.X = 8;
            p.C.ApplyEdit();
            p.C.ReplaceGrabSettings(() =>
            {
                for (int i = 0; i < 4; i++) p.Cfg.GrabSlots[i] = new SkirtGrabSlotConfig { Weight = 0.05f, ChainIndex = 0 };
            });
            slot = p.Cfg.GrabSlots[0];
            Af("af2-playing-load-and-grab-paste-refused", p.Inst[F.Wind, 0] == 1 && slot.Weight == 0.6f && slot.DepthRatio == 0.7f && slot.Enabled &&
                slot.ChainIndex == 5 && slot.LocalOffset.X == 0.1f && p.Cfg.GrabSlots[1].Weight == 0.05f);

            FakeStudioTimeline.Playing = false;
            p.C.CommitPick();
            bool pickOwned = slot.ChainIndex == 3 && slot.DepthRatio == 0.5f && !p.C.Overrides.IsGrabActive(0, G.Chain) &&
                !p.C.Overrides.IsGrabActive(0, G.Depth) && p.C.Overrides.IsGrabActive(0, G.Weight);
            p.Tick();
            Af("af2-stopped-pick-takes-only-chain-and-depth", pickOwned && slot.ChainIndex == 3 && slot.DepthRatio == 0.5f && slot.Weight == 0.6f);

            p.C.ReleaseTimelineGroupPhysics("skirt");
            p.C.ReplaceGrabSettings(() => { for (int i = 0; i < 4; i++) p.Cfg.GrabSlots[i] = new SkirtGrabSlotConfig { Weight = 0.05f }; });
            p.C.ApplyEdit();
            p.Tick();
            Af("af2-stopped-load-and-grab-paste-win", p.Inst[F.Wind, 0] == 8 && p.Cfg.GrabSlots[0].Weight == 0.05f &&
                p.C.Overrides.IsCharacterActive(F.DeformMargin));
        }

        public static void Cards()
        {
            int core = (1 << (int)F.Gravity) | (1 << (int)F.HorizontalTension) | (1 << (int)F.HorizontalCompression);
            // Same field set as CopySection_CorePhysics: gravity Y only.
            Action<SPCRSkirtConfig, SPCRSkirtConfig> copyCore = (s, d) => { d.Gravity.Y = s.Gravity.Y; d.HorizontalTension = s.HorizontalTension; };
            var baseline = new SPCRSkirtConfig();
            baseline.EnsureNonNullFields();

            var r = new TimelineRig();
            r.Vec("phys.gravity", 4, -5, 6);
            r.Float("phys.horizontalTension", 0.1f);
            r.Float("phys.blendRatio", 0.77f);
            r.Tick();
            var clip = r.Cfg.ClonePhysicsSnapshot();
            r.C.WriteTimelineDisplayValues(clip, "skirt", core);
            Af("af2-card-copy-takes-displayed-values", clip.Gravity.X == 4 && clip.Gravity.Y == -5 && clip.HorizontalTension == 0.1f &&
                clip.BlendRatio == r.Cfg.BlendRatio && r.Cfg.Gravity.X == 0 && r.C.Overrides.IsGroupActive("skirt", F.Gravity));

            r.C.PasteTimelineSection(baseline, r.Cfg, "skirt", core, false, copyCore);
            r.C.ApplyEdit();
            Af("af2-core-reset-protects-displayed-x-z", r.Inst[F.Gravity, 0] == 4 && r.Inst[F.Gravity, 1] == baseline.Gravity.Y && r.Inst[F.Gravity, 2] == 6 &&
                r.Inst[F.HorizontalTension] == baseline.HorizontalTension && r.Inst[F.BlendRatio] == 0.77f &&
                r.C.Overrides.GetActiveFields("skirt") == 1 << (int)F.BlendRatio);

            FakeStudioTimeline.Playing = true;
            r.Vec("phys.gravity", 1, 1, 1);
            r.Float("deform.margin", 0.009f);
            r.Bool("deform.enabled", false);
            r.Tick();
            float savedY = r.Cfg.Gravity.Y;
            r.C.PasteTimelineSection(clip, r.Cfg, "skirt", core, false, copyCore);
            var global = new SPCRSkirtConfig { EnableSurfaceDeform = true, SurfaceDeformMargin = 0.001f, SurfaceDeformMaxOffset = 0.06f };
            r.C.PasteTimelineSection(global, r.Cfg, null, SkirtTimelineOverrideState.DeformMask, true, (s, d) =>
            {
                d.EnableSurfaceDeform = s.EnableSurfaceDeform;
                d.SurfaceDeformMargin = s.SurfaceDeformMargin;
                d.SurfaceDeformMaxOffset = s.SurfaceDeformMaxOffset;
            });
            r.C.ApplyEdit();
            Af("af2-playing-card-paste-keeps-owned-items", r.Cfg.Gravity.Y == savedY && r.Inst[F.Gravity, 1] == 1 && r.Cfg.HorizontalTension == 0.1f &&
                !r.Cfg.EnableSurfaceDeform && r.Cfg.SurfaceDeformMargin != 0.001f && r.Inst[F.DeformMargin] == 0.009f && r.Inst[F.DeformMaxOffset] == 0.06f);
            FakeStudioTimeline.Playing = false;
        }

        public static void Gct()
        {
            var r = new TimelineRig();
            var customPhys = r.Cfg.ClonePhysicsSnapshot();
            customPhys.BlendRatio = 0.7f;
            customPhys.WindForce = new Vector3Dto(2f, 0f, 0f);
            r.Cfg.GetOrCreateGroup("custom").CustomPhysics = customPhys;
            r.C.RegisterGroups();
            var custom = r.C.AddRuntime("c", "custom");
            r.Float("phys.blendRatio", 0.9f);
            r.Float("phys.blendRatio", 0.8f, "custom");
            r.Tick();

            FakeStudioTimeline.Playing = true;
            r.C.TimelineBlendRatio = 0.2f;
            bool kept = r.Inst[F.BlendRatio] == 0.9f && custom[F.BlendRatio] == 0.8f &&
                r.C.Overrides.IsGroupActive("skirt", F.BlendRatio) && r.C.Overrides.IsGroupActive("custom", F.BlendRatio) &&
                !r.C._hasModifiedData;
            FakeStudioTimeline.Playing = false;
            // Equal to the saved config: ownership is resolved for all groups (including CustomPhysics) before the same-value gate,
            // and saved CustomPhysics itself is not overwritten.
            r.C.TimelineBlendRatio = r.Cfg.BlendRatio;
            Af("af2-gct-same-value-takes-over-when-stopped", kept && r.Inst[F.BlendRatio] == r.Cfg.BlendRatio &&
                custom[F.BlendRatio] == r.Cfg.BlendRatio && customPhys.BlendRatio == 0.7f &&
                !r.C.Overrides.IsGroupActive("custom", F.BlendRatio) && !r.C._hasModifiedData);

            int writes = r.Inst.FieldWrites + custom.FieldWrites;
            r.C.TimelineBlendRatio = r.Cfg.BlendRatio;
            Af("af2-gct-repeated-same-value-is-skipped", r.Inst.FieldWrites + custom.FieldWrites == writes);

            // Root wind equals GCT input (0,0,0), while custom runtime wind is (2,0,0): first call updates custom without dirtying root,
            // saved CustomPhysics stays (2,0,0), and second call is skipped with zero writes.
            r.C._hasModifiedData = false;
            r.C.TimelineWindForce = new Vector3(0f, 0f, 0f);
            int windWritesAfterFirst = r.Inst.FieldWrites + custom.FieldWrites;
            bool customWindSynced = custom[F.Wind, 0] == 0f && customPhys.WindForce.X == 2f && !r.C._hasModifiedData;
            r.C.TimelineWindForce = new Vector3(0f, 0f, 0f);
            Af("af2-gct-applies-to-custom-physics-and-skips-repeat", customWindSynced &&
                r.Inst.FieldWrites + custom.FieldWrites == windWritesAfterFirst);

            r.Float("deform.margin", 0.010f);
            r.Float("deform.margin", 0.004f, "custom");
            r.Tick();
            r.C.TimelineSurfaceDeformMargin = 0.006f;
            Af("af2-gct-l2-number-releases-character-and-explicit", r.Inst[F.DeformMargin] == 0.006f && custom[F.DeformMargin] == 0.006f &&
                r.Cfg.SurfaceDeformMargin == 0.006f && r.C._hasModifiedData);

            r.C._hasModifiedData = false;
            r.Bool("deform.enabled", false);
            r.Tick();
            r.C.TimelineSurfaceDeformEnabled = true;
            Af("af2-gct-l2-switch-is-immediate", r.Inst.Gate && custom.Gate && r.Cfg.EnableSurfaceDeform && r.C._hasModifiedData);

            // Stopped pending Timeline L2 switch + same-value GCT before Stage A must still sync instances and mark modified.
            r.C._hasModifiedData = false;
            r.Bool("deform.enabled", false);
            r.C.TimelineSurfaceDeformEnabled = false;
            Af("af2-gct-l2-switch-pending-same-value-syncs",
                !r.Inst.Gate && !custom.Gate && !r.Cfg.EnableSurfaceDeform && !r.C.Overrides.IsDeformEnabledActive && r.C._hasModifiedData);

            // Two groups (including CustomPhysics), one owned while playing: the free one still follows GCT.
            var two = new TimelineRig();
            two.Cfg.GetOrCreateGroup("grp_1").CustomPhysics = two.Cfg.ClonePhysicsSnapshot();
            two.C.RegisterGroups();
            var free = two.C.AddRuntime("b", "grp_1");
            FakeStudioTimeline.Playing = true;
            two.Vec("phys.wind", 1, 0, 0);
            two.Tick();
            two.C.TimelineWindForce = new Vector3(0, 0, 5);
            FakeStudioTimeline.Playing = false;
            Af("af2-gct-playing-skips-only-owned-group", two.Inst[F.Wind, 0] == 1 && two.Inst[F.Wind, 2] == 0 && free[F.Wind, 2] == 5);
        }

        /// <summary>Distinct values for all seven items; every value is inside the range of its setter.</summary>
        private static SPCRSkirtConfig FillGct(SPCRSkirtConfig c, float wind, float scalar)
        {
            c.WindForce = new Vector3Dto(wind, wind + 1f, wind + 2f);
            c.Gravity = new Vector3Dto(wind + 3f, wind + 4f, wind + 5f);
            c.BlendRatio = scalar;
            c.HorizontalTension = scalar + 0.01f;
            c.HorizontalCompression = scalar + 0.02f;
            c.FakeWavePower = scalar + 0.03f;
            c.FakeWaveSpeed = scalar + 0.04f;
            return c;
        }

        /// <summary>All seven GCT getters return the values written by <see cref="FillGct"/>.</summary>
        private static bool GctIs(SpcrSkirtCharaController c, float wind, float scalar)
            => Is(c.TimelineWindForce, wind, wind + 1f, wind + 2f) && Is(c.TimelineGravity, wind + 3f, wind + 4f, wind + 5f) &&
                c.TimelineBlendRatio == scalar && c.TimelineHorizontalTension == scalar + 0.01f &&
                c.TimelineHorizontalCompression == scalar + 0.02f && c.TimelineFakeWavePower == scalar + 0.03f &&
                c.TimelineFakeWaveSpeed == scalar + 0.04f;

        /// <summary>GCT getters follow the effective values instead of the character-wide settings.</summary>
        public static void GctGet()
        {
            // Reported case: only the "skirt" group has its own physics, the character-wide wind stays 0.
            var r = new TimelineRig(0);
            var own = r.Cfg.ClonePhysicsSnapshot();
            own.WindForce = new Vector3Dto(12.21f, 0f, 0f);
            r.Cfg.GetOrCreateGroup("skirt").CustomPhysics = own;
            r.C.AddRuntime("a", "skirt");
            r.C._hasModifiedData = false;
            bool shown = r.Cfg.WindForce.X == 0f && Is(r.C.TimelineWindForce, 12.21f, 0f, 0f) && !r.C._hasModifiedData;
            r.C.TimelineWindForce = new Vector3(0f, 0f, 0f);
            Af("af2-gct-get-follows-custom-physics-and-set", shown && Is(r.C.TimelineWindForce, 0f, 0f, 0f) &&
                r.Inst[F.Wind] == 0f && own.WindForce.X == 12.21f && r.Cfg.FindGroup("skirt").CustomPhysics == own);

            // Root, "skirt", "grp_1" and "grp_2" all differ in all seven items; "skirt" is built last.
            var m = new TimelineRig(0);
            FillGct(m.Cfg, 10f, 0.1f);
            m.Cfg.GetOrCreateGroup("skirt").CustomPhysics = FillGct(m.Cfg.ClonePhysicsSnapshot(), 20f, 0.2f);
            m.Cfg.GetOrCreateGroup("grp_1").CustomPhysics = FillGct(m.Cfg.ClonePhysicsSnapshot(), 30f, 0.3f);
            m.Cfg.GetOrCreateGroup("grp_2").CustomPhysics = FillGct(m.Cfg.ClonePhysicsSnapshot(), 40f, 0.4f);
            m.C.RegisterGroups();
            var first = m.C.AddRuntime("b", "grp_1");
            var second = m.C.AddRuntime("c", "grp_2");
            Af("af2-gct-get-first-instance-without-default-group", GctIs(m.C, 30f, 0.3f));
            first.RuntimeUnavailable = true;
            Af("af2-gct-get-skips-unreadable-instance", GctIs(m.C, 40f, 0.4f));
            first.RuntimeUnavailable = false;

            var skirt = m.C.AddRuntime("a", "skirt");
            bool preferred = GctIs(m.C, 20f, 0.2f);
            // The runtime value wins over the saved one, including a value held by Timeline.
            m.Float("phys.blendRatio", 0.9f);
            m.Tick();
            preferred &= m.C.TimelineBlendRatio == 0.9f && m.Cfg.FindGroup("skirt").CustomPhysics.BlendRatio == 0.2f;
            Af("af2-gct-get-prefers-default-group-instance", preferred);
            skirt.RuntimeUnavailable = true;
            Af("af2-gct-get-unreadable-default-uses-first-other", GctIs(m.C, 30f, 0.3f));
            skirt.RuntimeUnavailable = false;

            // Paused instances keep stale runtime values, so FK reads the saved settings.
            m.C.SetFk(true);
            bool fk = GctIs(m.C, 20f, 0.2f);
            m.C.SetFk(false);
            Af("af2-gct-get-fk-uses-saved-settings", fk && m.C.TimelineBlendRatio == 0.9f);

            m.C.Instances.Clear();
            bool off = GctIs(m.C, 20f, 0.2f);
            m.Cfg.FindGroup("skirt").CustomPhysics = null;
            off &= GctIs(m.C, 10f, 0.1f);
            m.Cfg.Groups.Clear();
            off &= GctIs(m.C, 10f, 0.1f);
            m.Cfg.WindForce = null;
            Af("af2-gct-get-without-instances-custom-then-root", off && Is(m.C.TimelineWindForce, 0f, 0f, 0f));
        }

        public static void Lifecycle()
        {
            var r = new TimelineRig();
            var other = new TimelineRig();
            foreach (var x in new[] { r, other })
            {
                x.Float("phys.blendRatio", 0.9f);
                x.Float("grab.weight", 0.4f, "", 0);
                x.Tick();
            }
            r.C.RebuildNow(8);
            Af("af2-rebuild-keeps-overrides", r.Inst[F.BlendRatio] == 0.9f && r.C.Overrides.IsGrabActive(0, G.Weight));

            var imported = new SPCRSkirtConfig();
            imported.EnsureNonNullFields();
            var scene = new SpcrSkirtSceneController();
            r.C.ApplySceneConfig(imported);
            scene.Load(SceneOperationKind.Import, null, new Objects());
            Af("af2-import-clears-target-only", r.C.Overrides.GetActiveFields("skirt") == 0 && !r.C.Overrides.IsGrabActive(0, G.Weight) &&
                other.C.Overrides.IsGroupActive("skirt", F.BlendRatio) && other.C.Overrides.IsGrabActive(0, G.Weight));
            scene.Load(SceneOperationKind.Clear, null, null);
            Af("af2-scene-clear-clears-everyone", other.C.Overrides.GetActiveFields("skirt") == 0 && !other.C.Overrides.HasConfigRequests);

            var g = new TimelineRig();
            g.Cfg.GetOrCreateGroup("grp_1");
            g.C.RegisterGroups();
            g.Float("phys.blendRatio", 0.9f, "grp_1");
            g.Float("deform.margin", 0.009f, "grp_1");
            g.Float("phys.blendRatio", 0.8f);
            g.C.RemoveTimelineGroup("grp_1");
            bool gone = g.C.Overrides.GetActiveFields("grp_1") == 0;
            g.Float("phys.blendRatio", 0.7f, "grp_1"); // late notification for the deleted group
            bool ignored = g.C.Overrides.UnknownGroupNotifications == 1 && g.C.Overrides.GetActiveFields("grp_1") == 0;
            g.C.RegisterGroups(); // same id created again
            Af("af2-delete-group-and-same-id-again", gone && ignored && g.C.Overrides.GetActiveFields("grp_1") == 0 &&
                g.GetFloat("phys.blendRatio", "grp_1") == g.Cfg.BlendRatio && g.C.Overrides.IsGroupActive("skirt", F.BlendRatio));
        }

        public static void Guards()
        {
            var r = new TimelineRig();
            r.Vec("phys.wind", 1, 2, 3);
            r.Vec("phys.gravity", 4, 5, 6);
            r.Vec("grab.offset", 0.1f, 0.2f, 0.3f, "", 0);
            r.Float("phys.fakeWavePower", 0.2f);
            r.Float("grab.weight", 0.5f, "", 0);
            r.Tick();
            foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                r.Vec("phys.wind", 9, bad, 9);
                r.Vec("phys.gravity", bad, 9, 9);
                r.Vec("grab.offset", 0, 0, bad, "", 0);
                r.Float("phys.fakeWavePower", bad);
                r.Float("grab.weight", bad, "", 0);
                r.Vec("phys.gravity", 9, 9, bad, "skirt");
            }
            bool clean = !r.C.Overrides.HasAnyPending;
            r.Tick();
            Af("af2-non-finite-rejects-whole-value", clean && Is(r.GetVec("phys.wind"), 1, 2, 3) && Is(r.GetVec("phys.gravity"), 4, 5, 6) &&
                Is(r.GetVec("grab.offset", "", 0), 0.1f, 0.2f, 0.3f) && r.GetFloat("phys.fakeWavePower") == 0.2f && r.GetFloat("grab.weight", "", 0) == 0.5f);
            var none = new TimelineRig();
            none.Float("phys.blendRatio", float.NaN);
            Af("af2-non-finite-does-not-take-ownership", none.C.Overrides.GetActiveFields("skirt") == 0);

            r.Float("phys.blendRatio", 1.7f);
            r.Float("phys.horizontalTension", -1f);
            r.Float("deform.margin", 1f);
            r.Float("deform.maxOffset", 0f);
            r.Float("grab.depth", 2f, "", 0);
            r.Vec("grab.offset", 1, -1, 0, "", 0);
            r.Tick();
            Af("af2-ranges", r.Inst[F.BlendRatio] == 1f && r.Inst[F.HorizontalTension] == 0f && r.Inst[F.DeformMargin] == 0.015f &&
                r.Inst[F.DeformMaxOffset] == 0.005f && r.Cfg.GrabSlots[0].DepthRatio == 1f && r.Cfg.GrabSlots[0].LocalOffset.X == 0.3f &&
                r.Cfg.GrabSlots[0].LocalOffset.Y == -0.3f);

            var s = r.C.Overrides;
            int unknown = s.UnknownGroupNotifications;
            bool rejected = !s.RecordFloat("nobody", "phys.blendRatio", -1, 0.5f, 1) && !s.RecordInt("grab.chain", 4, 1, 1) &&
                !s.RecordInt("grab.chain", -1, 1, 1) && !s.RecordBool("grab.enabled", 9, true, 1) && !s.RecordFloat("", "nope", 0, 1f, 1) &&
                !s.RecordFloat("", "phys.wind", -1, 1f, 1) && !s.RecordVector("", "phys.blendRatio", -1, 1, 1, 1, 1);
            Af("af2-unknown-group-and-bad-keys", rejected && s.UnknownGroupNotifications == unknown + 1);
        }

        public static void SnapshotCapture()
        {
            var r = new TimelineRig();
            r.C.CaptureResult = null; // every slot is Auto without a Pick
            r.C.Captures = 0;
            r.C._rebuildPending = r.C.AccessoryWait = true;
            for (int i = 0; i < 40; i++) r.Tick();
            bool once = r.C.Captures == 1 && r.C.PendingSnapshots == null;
            r.C.AccessoryWait = false;
            r.Tick();
            r.C._rebuildPending = true;
            r.Tick();
            Af("af2-empty-snapshot-captured-once-per-request", once && r.C.Captures == 2, "captures=" + r.C.Captures);

            var c = new TimelineRig();
            var snaps = new SkirtLiveGrabSlotSnapshot<object>[4];
            for (int i = 0; i < 4; i++) snaps[i] = new SkirtLiveGrabSlotSnapshot<object>();
            c.C.CaptureResult = snaps;
            c.Cfg.GrabSlots[0].ChainIndex = 2;
            c.C._rebuildPending = c.C.AccessoryWait = true;
            c.Tick();
            c.Chain(2); // same as the captured chain
            c.Tick();
            bool untouched = c.C.PendingSnapshots[0] != null;
            c.Chain(5);
            c.Tick();
            Af("af2-chain-change-expires-only-its-snapshot", untouched && c.C.PendingSnapshots[0] == null &&
                c.C.PendingSnapshots[1] != null && c.C.PendingSnapshots[3] != null && c.C.Captures == 1 && c.Cfg.GrabSlots[0].ChainIndex == 2);
        }

        public static void Allocations()
        {
            var probe = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", Type.EmptyTypes);
            if (probe == null)
            {
                Console.WriteLine("NOT MEASURED af2-zero-gc :: GC.GetAllocatedBytesForCurrentThread is unavailable");
                return;
            }
            var allocated = (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), probe);

            long start = allocated();
            var r = new TimelineRig();
            r.Cfg.GetOrCreateGroup("grp_1");
            r.C.RegisterGroups();
            r.C.AddRuntime("b", "grp_1");
            long setup = allocated() - start;

            var bools = TimelineCompatibility.Model<bool>("skirt_bool").Before;
            var ints = TimelineCompatibility.Model<int>("skirt_int").Before;
            var floats = TimelineCompatibility.Model<float>("skirt_float").Before;
            var vectors = TimelineCompatibility.Model<Vector3>("skirt_vector3").Before;
            var getFloat = TimelineCompatibility.Model<float>("skirt_float").GetValue;
            var getInt = TimelineCompatibility.Model<int>("skirt_int").GetValue;
            var floatKeys = new[] { "phys.blendRatio", "phys.horizontalTension", "phys.horizontalCompression", "phys.fakeWavePower", "phys.fakeWaveSpeed", "deform.margin", "deform.maxOffset" }
                .SelectMany(id => new[] { TimelineRig.Key(id), TimelineRig.Key(id, "grp_1") }).ToArray();
            var vectorKeys = new[] { TimelineRig.Key("phys.wind"), TimelineRig.Key("phys.gravity", "grp_1"), TimelineRig.Key("grab.offset", "", 3) };
            var enabled = TimelineRig.Key("grab.enabled", "", 1);
            var chains = new[] { TimelineRig.Key("grab.chain", "", 0), TimelineRig.Key("grab.chain", "", 1), TimelineRig.Key("grab.chain", "", 2), TimelineRig.Key("grab.chain", "", 3) };
            var weight = TimelineRig.Key("grab.weight", "", 2);
            var deform = TimelineRig.Key("deform.enabled");
            float sink = 0;

            long Frames(int from, int count, bool chainEveryFrame, bool switchL2)
            {
                long at = allocated();
                for (int f = from; f < from + count; f++)
                {
                    float t = (f % 100) * 0.01f;
                    foreach (var k in floatKeys) floats(r.Oci, k, t, 1f - t, 0.3f);
                    foreach (var k in vectorKeys) vectors(r.Oci, k, new Vector3(t, 0, 0), new Vector3(0, t, 0), 0.5f);
                    foreach (var k in chains) ints(r.Oci, k, chainEveryFrame ? f % 7 : 1, 7, 0.5f);
                    bools(r.Oci, enabled, f % 2 == 0, true, 0f);
                    bools(r.Oci, deform, !switchL2 || f % 2 == 0, true, 0f);
                    floats(r.Oci, weight, t, t, 0f);
                    r.Tick();
                    sink += getFloat(r.Oci, floatKeys[0]) + getInt(r.Oci, chains[0]);
                }
                return allocated() - at;
            }

            Frames(0, 32, true, true); // JIT and the call log's fixed list
            r.C.CallLog.Clear();
            long steady = Frames(32, 256, false, false);
            Af("af2-steady-256f-zero-gc", steady == 0, "bytes=" + steady + " setup=" + setup);
            long moving = Frames(288, 256, true, false);
            Af("af2-chain-changes-zero-gc", moving == 0, "bytes=" + moving);

            r.C.CaptureResult = null;
            r.C._rebuildPending = r.C.AccessoryWait = true;
            Frames(544, 8, true, false);
            long waiting = Frames(552, 256, true, false);
            Af("af2-accessory-wait-empty-snapshot-zero-gc", waiting == 0, "bytes=" + waiting);
            r.C._rebuildPending = r.C.AccessoryWait = false;

            r.C.CallLog.Clear();
            long switching = Frames(808, 64, false, true);
            Af("af2-l2-switch-path-zero-gc", switching == 0,
                "bytes=" + switching + " for 64 switches; deformer construction itself is outside this offline measurement");

            // GCT getters: running instances, then the "skirt" CustomPhysics, then the character-wide settings.
            long Reads(int count)
            {
                long at = allocated();
                for (int f = 0; f < count; f++)
                {
                    sink += r.C.TimelineWindForce.x + r.C.TimelineGravity.y + r.C.TimelineBlendRatio + r.C.TimelineHorizontalTension +
                        r.C.TimelineHorizontalCompression + r.C.TimelineFakeWavePower + r.C.TimelineFakeWaveSpeed;
                }
                return allocated() - at;
            }
            Reads(32);
            long running = Reads(256);
            r.Cfg.GetOrCreateGroup("skirt").CustomPhysics = r.Cfg.ClonePhysicsSnapshot();
            r.C.Instances.Clear();
            Reads(32);
            long custom = Reads(256);
            r.Cfg.FindGroup("skirt").CustomPhysics = null;
            long root = Reads(256);
            Af("af2-gct-get-zero-gc", running == 0 && custom == 0 && root == 0, "running=" + running + " custom=" + custom + " root=" + root);
            if (float.IsNaN(sink)) throw new InvalidOperationException();
        }

        public static void Af2SourceContracts()
        {
            // The offline config has no preset files, so the product rules that the stubs cannot show are pinned here.
            const string TimelinePart = "Core/SpcrSkirtCharaController.Timeline.cs";
            string read = Af6.Body(TimelinePart, "private void ReadGctPhysics(");
            string runtime = Af6.Body("Core/SkirtSpcrInstance.cs", "internal bool TryGetRuntimeField(");
            string gct = CleanupSource("src/SPCRSkirt.Shared/" + TimelinePart);
            bool getters = gct.Contains("get { return GetGctVector(SkirtTimelineField.Wind); }") &&
                gct.Contains("get { return GetGctVector(SkirtTimelineField.Gravity); }");
            foreach (string f in new[] { "BlendRatio", "HorizontalTension", "HorizontalCompression", "FakeWavePower", "FakeWaveSpeed" })
                getters &= gct.Contains("get { return GetGctFloat(SkirtTimelineField." + f + "); }") &&
                    runtime.Contains("case SkirtTimelineField." + f + ": x = Controller._" + f + "; return true;");
            Af("af2-gct-get-source-contract", getters && read.Contains("inst.IsPausedForFk") && !read.Contains("Preset") &&
                !read.Contains("GetEditablePhysics") && !read.Contains("GetOrCreate") &&
                Af6.InOrder(runtime, "if (_tornDown || Controller == null) return false;", "Controller._WindForce", "Controller._Gravity"));

            string load = Af6.Body(Chara, "private void LoadConfigFromClothesExtData()");
            string scene = Af6.Body(Chara, "public void ApplySceneConfig(SPCRSkirtConfig sceneConfig)");
            string manual = Af6.Body(Chara, "internal void RebuildManualEdit(");
            string destroy = Af6.Body(Chara, "protected override void OnDestroy()");
            string outfit = Af6.Body(Chara, "public void OnOutfitWillChange(bool restoreDynamicBones)");
            string rebuild = Af6.Body(Chara, "private void RebuildNowCore()");
            Af("af2-clear-triggers-source-contract", Af6.Occurrences(load, "ClearTimelineOverrides();") == 2 &&
                Af6.InOrder(scene, "Config = sceneConfig.Clone();", "ClearTimelineOverrides();", "RebuildNow();") &&
                manual.Contains("if (action == ManualAction.ImportXml) ClearTimelineOverrides();") && Af6.Occurrences(manual, "ClearTimelineOverrides") == 1 &&
                destroy.Contains("_timelineOverrides.ClearAll();") && !outfit.Contains("ClearTimelineOverrides") && !rebuild.Contains("ClearTimelineOverrides"));

            string tabs = CleanupSource("src/SPCRSkirt.Shared/UI/SpcrSkirtGui.MainTabs.cs");
            string grab = CleanupSource("src/SPCRSkirt.Shared/UI/SpcrSkirtGui.GrabWindow.cs");
            string left = CleanupSource("src/SPCRSkirt.Shared/UI/SpcrSkirtGui.LeftPane.cs");
            string gui = CleanupSource("src/SPCRSkirt.Shared/UI/SpcrSkirtGui.cs");
            Af("af2-ui-ownership-source-contract", Af6.Occurrences(tabs, "BeginTimelinePhysicsEdit(") == 11 &&
                tabs.Contains("ResolveRuntimeFloat(target, string.Empty, SpcrSkirtTimeline.ParamDeformMargin") &&
                tabs.Contains("ResolveRuntimeFloat(target, string.Empty, SpcrSkirtTimeline.ParamDeformMaxOffset") &&
                Af6.Occurrences(tabs, "BeginTimelineDeformEdit(") == 2 && tabs.Contains("BeginTimelineDeformEnabledEdit()") &&
                Af6.Occurrences(tabs, "timelineGroupId: groupId") == 4 && Af6.InOrder(tabs, "if (DeleteGroup(cfg, removedId))", "target.RemoveTimelineGroup(removedId);") &&
                Af6.Occurrences(grab, "BeginTimelineGrabEdit(") == 6 && !grab.Contains("ref slot.Weight") && !grab.Contains("ref slot.LocalOffset") &&
                Af6.InOrder(left, "ReleaseTimelineGroupPhysics(_selectedGroupId);", "grp.CustomPhysics = null;", "CommitManualEdit(ManualAction.LoadPreset);") &&
                gui.Contains("target.ReplaceGrabSettings(() => CopySection_GrabSettings(src, dst));") &&
                Af6.Occurrences(gui, "PasteSection(timelineTarget, ") == 2 && gui.Contains("WriteTimelineDisplayValues(_sectionClipboard"));

            string chara = CleanupSource("src/SPCRSkirt.Shared/" + Chara);
            bool setters = true;
            for (int i = 0; i < 4; i++)
                foreach (string f in new[] { "Enabled", "Weight", "Depth", "Offset" })
                    setters &= chara.Contains("!BeginTimelineGrabEdit(" + i + ", SkirtTimelineGrabField." + f + ")");
            Af("af2-gct-grab-ownership-source-contract", setters);
        }

        // ---- af3 -------------------------------------------------------------------------------

        /// <summary>Key selection of Timeline.dll 1.6.0.0: the last key at or before the time is the left key; the curve result is the factor.</summary>
        private static void Evaluate(TimelineRig r, float[] times, int[] values, float t, Func<float, float> curve)
        {
            int left = -1;
            for (int i = 0; i < times.Length; i++) if (times[i] <= t) left = i;
            if (left < 0) left = 0;
            int right = left + 1 < times.Length && t >= times[left] ? left + 1 : left;
            float factor = right == left ? 0f : curve((t - times[left]) / (times[right] - times[left]));
            TimelineCompatibility.Model<int>("skirt_int").Before(r.Oci, TimelineRig.Key("grab.chain", "", 0), values[left], values[right], factor);
            r.Tick();
        }

        public static void LeftHold()
        {
            var model = TimelineCompatibility.Model<int>("skirt_int");
            var key = TimelineRig.Key("grab.chain", "", 0);
            bool held = true;
            foreach (var pair in new[] { new[] { 7, 0 }, new[] { 0, 7 }, new[] { -1, 3 }, new[] { 3, -1 } })
            foreach (float factor in new[] { 0f, 0.5f, 0.9999999f, 1f, 1.1f, -0.2f, 0.8f, float.NaN })
            {
                var r = new TimelineRig();
                model.Before(r.Oci, key, pair[0], pair[1], factor);
                r.Tick();
                held &= r.Cfg.GrabSlots[0].ChainIndex == pair[0] && r.GetChain() == pair[0];
            }
            Af("af3-left-value-for-every-factor", held);

            var curves = new Func<float, float>[]
            {
                x => x, x => x < 0.5f ? x * 2.2f : 1.1f - (x - 0.5f) * 0.6f, x => 1f, x => x < 0.2f ? 1f : 0.3f
            };
            float[] times = { 1f, 2f, 3f };
            int[] values = { 7, 0, 3 };
            bool timeline = true;
            foreach (var curve in curves)
            {
                var r = new TimelineRig();
                int At(float t) { Evaluate(r, times, values, t, curve); return r.Cfg.GrabSlots[0].ChainIndex; }
                timeline &= At(0.2f) == 7 && At(1f) == 7 && At(1.5f) == 7 && At(1.9999f) == 7 && At(2f) == 0 && At(2.0001f) == 0 &&
                    At(2.7f) == 0 && At(3f) == 3 && At(99f) == 3 && At(1.6f) == 7 && At(0f) == 7;
            }
            Af("af3-key-boundaries-curves-and-reverse-seek", timeline);

            var single = new TimelineRig();
            bool alone = true;
            foreach (float t in new[] { 0f, 5f, 9f })
            {
                Evaluate(single, new[] { 5f }, new[] { 2 }, t, x => x);
                alone &= single.Cfg.GrabSlots[0].ChainIndex == 2;
            }
            Af("af3-single-key", alone);
        }

        public static void PauseAndStop()
        {
            var r = new TimelineRig();
            float[] times = { 0f, 2f };
            int[] values = { 1, 6 };
            FakeStudioTimeline.Playing = true;
            Evaluate(r, times, values, 3f, x => x);
            r.Vec("phys.wind", 5, 0, 0);
            r.Tick();
            FakeStudioTimeline.Playing = false; // Pause: no further notification
            for (int i = 0; i < 5; i++) r.Tick();
            bool paused = r.Cfg.GrabSlots[0].ChainIndex == 6 && r.Inst[F.Wind, 0] == 5;
            r.C.RebuildNow(8);
            paused &= r.Cfg.GrabSlots[0].ChainIndex == 6 && r.Inst[F.Wind, 0] == 5;

            // Stop: time 0 is interpolated while still playing, then the flag drops.
            FakeStudioTimeline.Playing = true;
            r.Vec("phys.wind", 2, 0, 0);
            TimelineCompatibility.Model<int>("skirt_int").Before(r.Oci, TimelineRig.Key("grab.chain", "", 0), values[0], values[1], 0f);
            FakeStudioTimeline.Playing = false;
            r.Tick();
            Af("af3-pause-keeps-last-and-stop-accepts-t0", paused && r.Cfg.GrabSlots[0].ChainIndex == 1 && r.Inst[F.Wind, 0] == 2);
        }

        public static void ChainRebuild()
        {
            var r = new TimelineRig(4);
            r.Chain(7);
            r.Tick();
            bool rejected = r.Cfg.GrabSlots[0].ChainIndex == -2 && !r.C.ChainPinned(0);
            for (int i = 0; i < 3; i++) { r.Chain(7); r.Tick(); }
            rejected &= r.Cfg.GrabSlots[0].ChainIndex == -2 && !r.C.ChainPinned(0);
            r.C.RebuildNow(8);
            bool revived = r.Cfg.GrabSlots[0].ChainIndex == 7 && r.C.ChainPinned(0);
            r.C.RebuildNow(4);
            Af("af3-4-8-4-chains-revalidate-raw", rejected && revived && r.Cfg.GrabSlots[0].ChainIndex == -2 && r.GetChain() == -2);

            r.C.RearmRequired = r.C.NeedsRePick = true;
            r.Chain(1);
            r.Tick();
            Af("af3-rearm-and-repick-latches-survive", r.C.RearmRequired && r.C.NeedsRePick && r.Cfg.GrabSlots[0].ChainIndex == 1);

            r.Inst.PickedChain = 2;
            bool picked = r.C.CommitPick();
            r.Tick();
            Af("af3-stopped-pick-ends-hold", picked && r.Cfg.GrabSlots[0].ChainIndex == 2 && r.GetChain() == 2 && !r.C.NeedsRePick);
        }

        public static void Af3SourceContracts()
        {
            string timeline = CleanupSource("src/SPCRSkirt.Shared/Timeline/SpcrSkirtTimeline.cs");
            Af("af3-int-model-left-value-source-contract", timeline.Contains("ApplyInt((OCIChar)oci, parameter, leftValue),") &&
                !timeline.Contains("RoundToInt") && !timeline.Contains("factor >="));
        }
    }

    private static partial class Persistence
    {
        private static void Replay(TimelineRig r)
        {
            r.Bool("deform.enabled", false);
            for (int s = 0; s < 4; s++)
            {
                r.Bool("grab.enabled", true, s);
                r.Chain(s, s);
                r.Float("grab.weight", 0.25f, "", s);
                r.Float("grab.depth", 0.35f, "", s);
                r.Vec("grab.offset", 0.1f, 0, 0, "", s);
            }
            r.Float("phys.blendRatio", 0.91f);
            r.Float("phys.horizontalTension", 0.12f);
            r.Float("phys.horizontalCompression", 0.13f);
            r.Float("phys.fakeWavePower", 0.14f);
            r.Float("phys.fakeWaveSpeed", 15f);
            r.Vec("phys.wind", 16, 0, 0);
            r.Vec("phys.gravity", 17, 0, 0);
            r.Float("deform.margin", 0.0123f);
            r.Float("deform.maxOffset", 0.0777f);
            r.Tick();
        }

        /// <summary>af5: a Timeline replay alone neither marks the character modified nor permits replacing unsupported data.</summary>
        internal static void TimelineProtection()
        {
            const string Broken = "<broken";
            // What SaveConfigToClothesExtData passes: nothing unless modified or enabled.
            string Output(TimelineRig r) => r.C._hasModifiedData || r.Cfg.Enabled ? r.Cfg.ToXml() : null;

            bool flags = true, protectedOk = true, currentOk = true, permitted = true, staleOk = true;
            foreach (bool enabled in new[] { false, true })
            foreach (bool dirty in new[] { false, true })
            {
                var r = new TimelineRig();
                r.Cfg.Enabled = enabled;
                r.Cfg.EnableSurfaceDeform = true;
                r.C._hasModifiedData = dirty;
                Replay(r);
                Replay(r);
                r.C.RebuildNow(8);
                flags &= r.C._hasModifiedData == dirty;

                foreach (string original in new[] { Alpha, Beta, Broken })
                foreach (bool single in new[] { false, true }) // single = card / coordinate target
                {
                    var current = Make(original);
                    var slot = Make(original);
                    ClothesPersistence.Save(current, single ? null : slot, single, Id, Output(r), r.C.Outfit.Generation, null, (n, p) => { });
                    protectedOk &= current.Writes == 0 && slot.Writes == 0 && Preserved(current, original) && Preserved(slot, original);

                    if (Output(r) == null) continue;
                    var edited = Make(original);
                    var stale = new ClothesPersistence(edited, null, r.C.Outfit.Generation, ManualAction.Edit, Id);
                    int captured = r.C.Outfit.Generation;
                    r.C.Outfit.Change();
                    ClothesPersistence.Save(edited, null, false, Id, Output(r), r.C.Outfit.Generation, stale, (n, p) => { });
                    staleOk &= edited.Writes == 0 && Preserved(edited, original);
                    var edit = new ClothesPersistence(edited, null, r.C.Outfit.Generation, ManualAction.Edit, Id);
                    ClothesPersistence.Save(edited, null, false, Id, Output(r), r.C.Outfit.Generation, edit, (n, p) => { });
                    permitted &= edited.Writes == 1 && !Preserved(edited, original);
                }

                var v14 = Make(Current);
                ClothesPersistence.Save(v14, null, false, Id, Output(r), r.C.Outfit.Generation, null, (n, p) => { });
                if (Output(r) == null)
                {
                    currentOk &= v14.Writes == 0;
                    continue;
                }
                var map = v14.GetAllExtendedData();
                var loaded = SPCRSkirtConfig.FromXml((string)map[Id].data[SkirtPersistenceGuard.ConfigKey]);
                var defaults = new SPCRSkirtConfig();
                defaults.EnsureNonNullFields();
                currentOk &= v14.Writes == 1 && loaded != null && loaded.SchemaVersion == 14 && !loaded.EnableSurfaceDeform;
                for (int s = 0; s < 4; s++)
                {
                    var g = loaded.GrabSlots[s];
                    currentOk &= g.Enabled && g.ChainIndex == s && g.Weight == 0.25f && g.DepthRatio == 0.35f && g.LocalOffset.X == 0.1f;
                }
                currentOk &= loaded.BlendRatio == defaults.BlendRatio && loaded.HorizontalTension == defaults.HorizontalTension &&
                    loaded.HorizontalCompression == defaults.HorizontalCompression && loaded.FakeWavePower == defaults.FakeWavePower &&
                    loaded.FakeWaveSpeed == defaults.FakeWaveSpeed && loaded.WindForce.X == defaults.WindForce.X && loaded.Gravity.X == defaults.Gravity.X &&
                    loaded.SurfaceDeformMargin == defaults.SurfaceDeformMargin && loaded.SurfaceDeformMaxOffset == defaults.SurfaceDeformMaxOffset &&
                    loaded.Groups.TrueForAll(x => x.CustomPhysics == null);
            }
            Af("af5-replay-never-marks-modified", flags);
            Af("af5-unsupported-clothes-data-untouched", protectedOk, "v13 / v15 / broken, current + slot + single target, dirty and enabled both ways");
            Af("af5-manual-permit-still-works-and-expires", permitted && staleOk);
            Af("af5-v14-saves-applied-config-items-only", currentOk);

            // A value that has not been applied yet is not saved.
            var pending = new TimelineRig();
            pending.Cfg.Enabled = true;
            pending.Cfg.EnableSurfaceDeform = true;
            pending.Bool("deform.enabled", false);
            pending.Float("grab.weight", 0.33f, "", 0);
            var unapplied = SPCRSkirtConfig.FromXml(pending.Cfg.ToXml());
            Af("af5-unapplied-input-is-not-saved", unapplied.EnableSurfaceDeform && unapplied.GrabSlots[0].Weight != 0.33f);

            // Scene and Import: the protected originals survive a replay on the same character.
            var scene = new SpcrSkirtSceneController();
            var world = Studio.Studio.Instance.dicObjectCtrl;
            world.Clear();
            var owner = new TimelineRig();
            var target = new TimelineRig();
            world[7] = owner.Oci;
            world[81] = target.Oci;
            owner.Oci.dicKey = 7;
            target.Oci.dicKey = 81;
            PluginData Input(int version, string xml)
            {
                var data = new PluginData { version = version };
                data.data[SkirtPersistenceGuard.SceneKey] = new Dictionary<int, string> { [7] = xml };
                return data;
            }
            string Saved(int id) => (string)((System.Collections.IDictionary)scene.Save().data[SkirtPersistenceGuard.SceneKey])[id];
            scene.Load(SceneOperationKind.Load, Input(7, Alpha), new Objects { [7] = owner.Oci });
            scene.Load(SceneOperationKind.Import, Input(8, Beta), new Objects { [7] = target.Oci });
            bool sceneOk = true;
            foreach (bool dirty in new[] { false, true })
            {
                foreach (var r in new[] { owner, target })
                {
                    r.C.HasModifiedData = dirty;
                    r.Cfg.Enabled = dirty;
                    Replay(r);
                }
                sceneOk &= Saved(7) == Alpha && Saved(81) == Beta;
            }
            SpcrSkirtSceneController.Authorize(owner.C, ManualAction.Edit);
            sceneOk &= SPCRSkirtConfig.FromXml(Saved(7)) != null && Saved(81) == Beta;
            Af("af5-scene-and-import-originals-survive-replay", sceneOk);
            scene.Load(SceneOperationKind.Clear, null, null);
            world.Clear();

            string timeline = CleanupSource("src/SPCRSkirt.Shared/Core/SpcrSkirtCharaController.Timeline.cs");
            string stageA = Af6.Body("Core/SpcrSkirtCharaController.Timeline.cs", "private void ConfirmTimelineRequests()");
            string stageB = Af6.Body("Core/SpcrSkirtCharaController.Timeline.cs", "private void ApplyTimelineToInstances()");
            string build = Af6.Body("Core/SpcrSkirtCharaController.Timeline.cs", "private void CompleteTimelineAfterBuild()");
            Af("af5-automatic-path-issues-no-permit-source-contract", stageB.Contains("markModified: false") &&
                !(stageA + stageB + build).Contains("_hasModifiedData") && !timeline.Contains("SaveManualEdit") && !timeline.Contains("CommitManualEdit") &&
                !timeline.Contains("SaveConfigToClothesExtData") && !timeline.Contains("Authorize"));
        }
    }
}
