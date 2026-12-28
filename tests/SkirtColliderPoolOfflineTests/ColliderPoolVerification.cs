using System;
using System.Collections.Generic;
using SPCR;
using SPCRSkirt.Collider;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
using SPCRSkirt.Deform;
using UnityEngine;

namespace SPCRSkirt.ColliderPoolOfflineTests
{
    public sealed class PoolCheckResult
    {
        public string Name;
        public bool Passed;
        public string Detail;
    }

    /// <summary>
    /// Wave 2B-B2 (P-3b / N09): drives the real CharacterColliderPool, ColliderBridge and
    /// SkirtSurfaceDeformManager. Configurations are named "P3aP3b" (00 / 10 / 01 / 11).
    /// </summary>
    public static class ColliderPoolVerification
    {
        public const int ExpectedCheckCount = 17;

        private static readonly string[] Configurations = { "00", "10", "01", "11" };

        public static PoolCheckResult[] RunAll()
        {
            var results = new List<PoolCheckResult>();
            Run(results, "ae5-p3b-real-shared-slot-reuse", SharedSlotReuse);
            Run(results, "ae5-p3b-real-one-ulp-and-signed-zero-not-shared", OneBitScaleNotShared);
            Run(results, "ae5-p3b-real-overflow-keeps-existing-readers", OverflowKeepsReaders);
            Run(results, "ae5-p3b-real-slot-recycling-revokes-old-readers", SlotRecyclingRevokesReaders);
            Run(results, "ae5-p3b-real-refit-blocks-publication", RefitBlocksPublication);
            Run(results, "ae5-p3b-real-partial-tick-blocks-publication", PartialTickBlocksPublication);
            Run(results, "ae5-p3b-real-reinit-dispose-attach-revoke", LifecycleRevokes);
            Run(results, "ae5-p3b-real-manager-resync-before-consumption", ManagerResync);
            Run(results, "ae5-p3b-real-manager-resync-not-double-timed", ManagerResyncTiming);
            Run(results, "ae5-p3b-real-manager-resync-guards", ManagerResyncGuards);
            Run(results, "ae5-p3b-real-zero-reg-manager-frame-recorded", ZeroRegManagerTiming);
            Run(results, "ae5-p3b-real-resync-uses-controller-config-two-charas", TwoCharaResyncControllerConfig);
            Run(results, "ae5-p3b-real-supplier-and-resync-exception-isolation", SupplierAndResyncExceptionIsolation);
            Run(results, "ae5-p3b-real-four-config-equivalence-forward", delegate { return FourConfigurations(false); });
            Run(results, "ae5-p3b-real-four-config-equivalence-reverse", delegate { return FourConfigurations(true); });
            Run(results, "ae5-p3b-real-mid-frame-toggle-all-transitions", MidFrameToggles);
            Run(results, "ae5-p3b-real-four-config-steady-256f-zero-gc", SteadyZeroGc);
            return results.ToArray();
        }

        /// <summary>
        /// af6 only (not part of RunAll, whose count is fixed): the real manager binds each deformer to the clock
        /// of the controller that owns it, once per (session, job generation, frame), and never while recording is OFF.
        /// </summary>
        public static PoolCheckResult RunLayerClockWiring()
        {
            var results = new List<PoolCheckResult>();
            int frame = Time.frameCount;
            try { Run(results, "af6-real-manager-layer-clock-owner-and-dedup", LayerClockWiring); }
            finally { Time.frameCount = frame; }
            return results[0];
        }

        /// <summary>af6 only: what every deformer actually receives from the real manager, with seconds that differ from the frame time.</summary>
        public static PoolCheckResult[] RunLayerClockSupply()
        {
            var results = new List<PoolCheckResult>();
            int frame = Time.frameCount, capture = Time.captureFramerate;
            float delta = Time.deltaTime;
            try
            {
                Run(results, "af6-real-manager-supplies-l1-seconds-unchanged", delegate { return LayerClockSupply(false); });
                Run(results, "af6-real-manager-supplies-l1-seconds-while-recording-diagnostics", delegate { return LayerClockSupply(true); });
                Run(results, "af6-real-manager-missing-l1-clock-holds-and-counts", LayerClockMissing);
                Run(results, "af6-real-manager-standalone-keeps-own-clock", LayerClockStandalone);
                Run(results, "af6-real-pool-refit-rebases-pose-snap-once", RefitRebasesPoseSnap);
                Run(results, "af6-real-manager-clock-supply-256f-zero-gc", LayerClockSupplyZeroGc);
            }
            finally
            {
                Time.frameCount = frame;
                Time.captureFramerate = capture;
                Time.deltaTime = delta;
            }
            return results.ToArray();
        }

        private static string LayerClockSupply(bool diagnostics)
        {
            var c = NewCharacter();
            var a = AddInstance(c);
            var b = AddInstance(c);
            var second = new SkirtMeshDeformer();
            SkirtSurfaceDeformManager.Register(a, second, a.Bridge, a.Controller, c.Config, c.ChaControl, 1);
            TickCharacter(c);
            if (diagnostics) StartRecording(31);
            var manager = SkirtSurfaceDeformManager.Instance;
            Time.deltaTime = 1f / 60f;
            long missing = manager.L1ClockMissingCount;
            foreach (int capture in new[] { 0, 60, 5 })
            foreach (float seconds in new[] { 0f, .0125f, .2f })
            {
                Time.captureFramerate = capture;
                Time.frameCount++;
                a.Controller.RuntimeClockSample.Publish(SkirtRuntimeClockKind.Normal, Time.frameCount, 1, seconds);
                b.Controller.RuntimeClockSample.Publish(SkirtRuntimeClockKind.Normal, Time.frameCount, 1, seconds + .001f);
                a.Controller.SettleGeneration++;
                SkirtSurfaceDeformManager.TickLateUpdateIfAlive();
                string at = " capture=" + capture + " seconds=" + seconds;
                if (!a.Deformer.ReceivedL1Time || a.Deformer.ReceivedSeconds != seconds) return "first renderer" + at;
                if (!second.ReceivedL1Time || second.ReceivedSeconds != seconds) return "second renderer of the same controller" + at;
                if (b.Deformer.ReceivedSeconds != seconds + .001f) return "other controller" + at;
                if (!a.Deformer.ReceivedReset || !second.ReceivedReset || b.Deformer.ReceivedReset) return "reset is consumed per registration" + at;
                if (!a.Controller.RuntimeClockSample.Valid || a.Controller.RuntimeClockSample.Seconds != seconds) return "sample was consumed" + at;
            }
            if (manager.L1ClockMissingCount != missing) return "counted a synchronized frame as missing";
            if (!diagnostics && (a.Controller.OpenCalls != 0 || a.Deformer.LayerClock != null || SkirtLayer2Diagnostics.Recorder.Enabled))
                return "diagnostics were touched while OFF";
            return null;
        }

        private static string LayerClockMissing()
        {
            var c = NewCharacter();
            var a = AddInstance(c);
            var second = new SkirtMeshDeformer();
            SkirtSurfaceDeformManager.Register(a, second, a.Bridge, a.Controller, c.Config, c.ChaControl, 1);
            TickCharacter(c);
            var manager = SkirtSurfaceDeformManager.Instance;
            string[] cases = { "never published", "previous frame", "old generation", "invalid", "invalidated" };
            for (int i = 0; i < cases.Length; i++)
            {
                Time.frameCount++;
                var sample = new SkirtRuntimeClockSample();
                if (i == 1) sample.Publish(SkirtRuntimeClockKind.Normal, Time.frameCount - 1, 1, .2f);
                else if (i == 2) sample.Publish(SkirtRuntimeClockKind.Normal, Time.frameCount, 0, .2f);
                else if (i == 3) sample.Publish(SkirtRuntimeClockKind.Normal, Time.frameCount, 1, float.NaN);
                else if (i == 4)
                {
                    sample.Publish(SkirtRuntimeClockKind.Normal, Time.frameCount, 1, .2f);
                    sample.Invalidate();
                }
                a.Controller.RuntimeClockSample = sample;
                long before = manager.L1ClockMissingCount;
                SkirtSurfaceDeformManager.TickLateUpdateIfAlive();
                foreach (var d in new[] { a.Deformer, second })
                    if (!d.ReceivedL1Time || d.ReceivedSeconds != 0f) return cases[i] + " was replaced by another clock";
                if (manager.L1ClockMissingCount != before + 2) return cases[i] + " count=" + (manager.L1ClockMissingCount - before);
            }
            if (a.Controller.OpenCalls != 0) return "diagnostics were called while OFF";
            // A skipped frame is a published 0 s, not a missing one.
            Time.frameCount++;
            a.Controller.RuntimeClockSample.Publish(SkirtRuntimeClockKind.Skipped, Time.frameCount, 1, 0f);
            long total = manager.L1ClockMissingCount;
            SkirtSurfaceDeformManager.TickLateUpdateIfAlive();
            return manager.L1ClockMissingCount == total && a.Deformer.ReceivedL1Time ? null : "a skipped frame was counted as missing";
        }

        private static string LayerClockStandalone()
        {
            var c = NewCharacter();
            var a = AddInstance(c);
            TickCharacter(c);
            a.Registration.Controller = null;
            Time.deltaTime = .0125f;
            Time.frameCount++;
            var manager = SkirtSurfaceDeformManager.Instance;
            SkirtSurfaceDeformManager.TickLateUpdateIfAlive();
            return a.Deformer.StepCalls == 1 && !a.Deformer.ReceivedL1Time && a.Deformer.ReceivedDelta == .0125f && manager.L1ClockMissingCount == 0
                ? null : "standalone clock";
        }

        private static string RefitRebasesPoseSnap()
        {
            var c = NewCharacter();
            var a = AddInstance(c);
            TickCharacter(c);
            TickCharacter(c);
            int syncs = a.Controller.FitSyncs;
            if (syncs != 1) return "initial shape syncs=" + syncs;
            c.ColliderPool.RefitInPlace(c.ChaControl, c.Config);
            a.SyncColliders(c.Config);
            if (a.Controller.FitSyncs != syncs) return "rebased before the new shape was applied";
            TickCharacter(c);
            TickCharacter(c);
            return a.Controller.FitSyncs == syncs + 1 && a.Controller.FitGeneration == c.ColliderPool.FitGeneration ? null : "refit syncs=" + a.Controller.FitSyncs;
        }

        private static string LayerClockSupplyZeroGc()
        {
            var c = NewCharacter();
            var a = AddInstance(c);
            TickCharacter(c);
            long start = 0;
            for (int f = 0; f < 320; f++)
            {
                if (f == 64) start = GC.GetAllocatedBytesForCurrentThread();
                Time.frameCount++;
                if (f % 3 != 0) a.Controller.RuntimeClockSample.Publish(SkirtRuntimeClockKind.Normal, Time.frameCount, 1, .008f);
                SkirtSurfaceDeformManager.TickLateUpdateIfAlive();
            }
            long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            return bytes == 0 ? null : "bytes=" + bytes;
        }

        private static string LayerClockWiring()
        {
            var c = NewCharacter();
            var a = AddInstance(c);
            var b = AddInstance(c);
            var second = new SkirtMeshDeformer();
            SkirtSurfaceDeformManager.Register(a, second, a.Bridge, a.Controller, c.Config, c.ChaControl, 1);

            TickCharacter(c);
            SkirtSurfaceDeformManager.TickLateUpdateIfAlive();
            if (a.Controller.OpenCalls != 0 || a.Deformer.LayerClock != null) return "clock was touched while OFF";

            StartRecording(21);
            var clockA = a.Controller.LayerClock = new SkirtLayerClock(21);
            var clockB = b.Controller.LayerClock = new SkirtLayerClock(20); // stale session
            float dt = SkirtSurfaceSolver.ResolveEffectiveDt(Time.captureFramerate, Time.deltaTime);

            for (int i = 0; i < 2; i++)
            {
                Time.frameCount++;
                clockA.NoteL1Normal(Time.frameCount, a.Controller.InitializationGeneration, dt);
                a.Controller.RuntimeClockSample.Publish(SkirtRuntimeClockKind.Normal, Time.frameCount, a.Controller.InitializationGeneration, dt);
                SkirtSurfaceDeformManager.TickLateUpdateIfAlive();
                clockA.Commit(21, Time.frameCount, false);
                clockB.Commit(21, Time.frameCount, false);
            }
            if (!ReferenceEquals(a.Deformer.LayerClock, clockA) || !ReferenceEquals(second.LayerClock, clockA)) return "owner clock not shared";
            if (b.Deformer.LayerClock != null) return "stale session clock was handed out";
            var t = clockA.Totals;
            if (t.CommonFrames != 2 || t.L2Seconds != (double)dt + dt || t.DriftSeconds != 0) return "two SMRs were double counted: " + t.L2Seconds;

            // First SMR hidden: the second one still supplies the frame. Everything hidden: nothing is recorded.
            a.Deformer.AppliesDt = false;
            Time.frameCount++;
            SkirtSurfaceDeformManager.TickLateUpdateIfAlive();
            clockA.Commit(21, Time.frameCount, false);
            second.AppliesDt = false;
            Time.frameCount++;
            SkirtSurfaceDeformManager.TickLateUpdateIfAlive();
            clockA.Commit(21, Time.frameCount, false);
            t = clockA.Totals;
            if (t.L2OnlyFrames != 1 || t.CommonFrames != 2 || t.L1OnlyFrames != 0) return "hidden SMR accounting";
            return null;
        }

        private static void Run(List<PoolCheckResult> results, string name, Func<string> body)
        {
            string failure;
            try
            {
                Reset();
                failure = body();
            }
            catch (Exception ex)
            {
                failure = ex.ToString();
            }
            finally
            {
                Reset();
            }
            results.Add(new PoolCheckResult { Name = name, Passed = failure == null, Detail = failure ?? "real pool/bridge/manager" });
        }

        private static void Reset()
        {
            SkirtSurfaceDeformManager.DestroyInstance();
            for (int i = SpcrSkirtCharaController.AllControllers.Count - 1; i >= 0; i--)
                SkirtSurfaceDeformManager.UnregisterCharacterSupplier(SpcrSkirtCharaController.AllControllers[i]);
            SpcrSkirtCharaController.AllControllers.Clear();
            BodyMeshColliderFitter.FitScale = 1f;
            BodyMeshColliderFitter.Pose = Vector3.zero;
            BodyMeshColliderFitter.ThrowAtIndex = -1;
            SkirtPipelineDiagnostics.Enabled = false;
            Configure("00");
            SkirtLayer2Diagnostics.Recorder.Disable();
        }

        private static void Configure(string name)
        {
            SkirtPipelineDiagnostics.SkipUnusedSurfaceBuild = name[0] == '1';
            SkirtPipelineDiagnostics.ShareSurfaceColliderCache = name[1] == '1';
        }

        private static void StartRecording(int session)
        {
            SkirtPipelineDiagnostics.Enabled = true;
            SkirtPipelineDiagnostics.Session = session;
            SkirtLayer2Diagnostics.Recorder.ResetForSession(session, 0, 0, 0);
        }

        private static string Counters()
        {
            Layer2Counters c = SkirtLayer2Diagnostics.Recorder.Counters;
            return c.SurfaceBuildCount + "/" + c.SurfaceCopyCount + "/" + c.SharedCacheHits + "/" + c.SharedCacheOverflows;
        }

        // ---------------------------------------------------------------- scene helpers

        private static SpcrSkirtCharaController NewCharacter()
        {
            var controller = new SpcrSkirtCharaController();
            controller.ColliderPool.Initialize(controller.ChaControl, controller.Config);
            SpcrSkirtCharaController.AllControllers.Add(controller);
            return controller;
        }

        private static SkirtSpcrInstance AddInstance(
            SpcrSkirtCharaController c, float scale = 1f,
            BodyColliderPartMask mask = BodyColliderPartMask.FullBodyPreset, bool outer = true, bool operational = true)
        {
            var inst = new SkirtSpcrInstance { Mask = mask, Outer = outer, Deformer = new SkirtMeshDeformer { Operational = operational } };
            inst.Controller.CurrentCollisionScale = scale;
            inst.Bridge.AttachPool(c.ColliderPool);
            inst.Registration = SkirtSurfaceDeformManager.Register(
                inst, inst.Deformer, inst.Bridge, inst.Controller, c.Config, c.ChaControl, 1);
            c.Instances.Add(inst);
            return inst;
        }

        private static void TickCharacter(SpcrSkirtCharaController c, bool reverse = false)
        {
            c.ColliderPool.TickGeometry(c.ChaControl, c.Config);
            int n = c.Instances.Count;
            for (int i = 0; i < n; i++) c.Instances[reverse ? n - 1 - i : i].SyncColliders(c.Config);
        }

        private static bool TryGet(SkirtSpcrInstance inst, out SurfaceColliderInfo[] colliders, out int count)
        {
            bool[] limb;
            bool ok = inst.Bridge.TryGetPublishedSurfaceColliders(out colliders, out limb, out count);
            if (ok ? colliders == null || limb == null || limb.Length != colliders.Length || count > colliders.Length
                   : colliders != null || limb != null || count != 0)
            {
                throw new InvalidOperationException("inconsistent published snapshot");
            }
            return ok;
        }

        private static SurfaceColliderInfo[] Published(SkirtSpcrInstance inst)
        {
            SurfaceColliderInfo[] colliders;
            int count;
            return TryGet(inst, out colliders, out count) ? colliders : null;
        }

        private static SurfaceColliderInfo[] Copy(SurfaceColliderInfo[] source, int count)
        {
            var copy = new SurfaceColliderInfo[count];
            Array.Copy(source, copy, count);
            return copy;
        }

        private static SurfaceColliderInfo[] PublishedCopy(SkirtSpcrInstance inst)
        {
            SurfaceColliderInfo[] colliders;
            int count;
            return TryGet(inst, out colliders, out count) ? Copy(colliders, count) : new SurfaceColliderInfo[0];
        }

        private static bool Same(Vector3 a, Vector3 b)
        {
            return a.x == b.x && a.y == b.y && a.z == b.z; // exact: the stub's == is approximate like Unity's
        }

        private static bool Same(SurfaceColliderInfo[] a, SurfaceColliderInfo[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (!Same(a[i].Head, b[i].Head) || !Same(a[i].Tail, b[i].Tail) || !Same(a[i].AxisDir, b[i].AxisDir) ||
                    !Same(a[i].AabbMin, b[i].AabbMin) || !Same(a[i].AabbMax, b[i].AabbMax) ||
                    a[i].LengthSq != b[i].LengthSq || a[i].RadiusHead != b[i].RadiusHead ||
                    a[i].RadiusTail != b[i].RadiusTail || a[i].IsOuterPusher != b[i].IsOuterPusher)
                {
                    return false;
                }
            }
            return true;
        }

        private static float NextUp(float value) { return BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(value) + 1); }

        // ---------------------------------------------------------------- pool / bridge

        private static string SharedSlotReuse()
        {
            Configure("11");
            for (int groups = 2; groups <= 4; groups++)
            {
                var c = NewCharacter();
                for (int i = 0; i < groups; i++) AddInstance(c);
                StartRecording(groups);
                TickCharacter(c);
                if (Counters() != "1/0/" + (groups - 1) + "/0") return groups + " groups: " + Counters();
                var first = Published(c.Instances[0]);
                if (first == null) return "not published";
                for (int i = 0; i < groups; i++)
                {
                    if (!ReferenceEquals(first, Published(c.Instances[i]))) return "array not shared";
                    if (c.Instances[i].Controller.UpdateCalls != SkirtGroupLogic.BodyPartCount) return "L1 distribution skipped on a hit";
                }
                // Same-frame resync of an unchanged group is a hit and revokes nobody.
                c.Instances[0].SyncColliders(c.Config);
                if (Counters() != "1/0/" + groups + "/0" || !ReferenceEquals(first, Published(c.Instances[1]))) return "resync: " + Counters();
            }
            return null;
        }

        private static string OneBitScaleNotShared()
        {
            Configure("01");
            var c = NewCharacter();
            AddInstance(c, 1f);
            AddInstance(c, NextUp(1f));
            AddInstance(c, 0f);
            AddInstance(c, -0f);
            StartRecording(1);
            TickCharacter(c);
            if (Counters() != "4/0/0/0") return Counters();
            for (int i = 0; i < 4; i++)
                for (int k = i + 1; k < 4; k++)
                    if (ReferenceEquals(Published(c.Instances[i]), Published(c.Instances[k]))) return "shared " + i + "," + k;
            return null;
        }

        private static string OverflowKeepsReaders()
        {
            Configure("01");
            var c = NewCharacter();
            for (int i = 0; i < 6; i++) AddInstance(c, 1f - i * 0.1f);
            c.ColliderPool.TickGeometry(c.ChaControl, c.Config);
            StartRecording(1);
            var before = new SurfaceColliderInfo[4][];
            for (int i = 0; i < 4; i++)
            {
                c.Instances[i].SyncColliders(c.Config);
                before[i] = PublishedCopy(c.Instances[i]);
            }
            c.Instances[4].SyncColliders(c.Config);
            var fifth = PublishedCopy(c.Instances[4]);
            c.Instances[5].SyncColliders(c.Config);
            if (Counters() != "6/2/0/2") return Counters();
            for (int i = 0; i < 4; i++)
                if (!Same(before[i], PublishedCopy(c.Instances[i]))) return "slot reader " + i + " changed";
            if (fifth.Length == 0 || !Same(fifth, PublishedCopy(c.Instances[4]))) return "fifth reader changed by the sixth";
            for (int i = 0; i < 6; i++)
                for (int k = i + 1; k < 6; k++)
                    if (ReferenceEquals(Published(c.Instances[i]), Published(c.Instances[k]))) return "aliased " + i + "," + k;

            // The overflow result equals what the unshared path builds.
            Configure("00");
            c.Instances[4].SyncColliders(c.Config);
            return Same(fifth, PublishedCopy(c.Instances[4])) ? null : "overflow differs from the unshared build";
        }

        private static string SlotRecyclingRevokesReaders()
        {
            Configure("01");
            var c = NewCharacter();
            var old = AddInstance(c, 1f);
            var other = AddInstance(c, 0.5f);
            c.ColliderPool.TickGeometry(c.ChaControl, c.Config);
            old.SyncColliders(c.Config);
            var oldArray = Published(old);
            if (oldArray == null) return "not published";

            // Same-frame resync with another key takes a new slot; the first reader keeps its own.
            var before = PublishedCopy(old);
            other.SyncColliders(c.Config);
            if (ReferenceEquals(Published(other), oldArray) || !Same(before, PublishedCopy(old))) return "same-frame resync";

            // Next tick: the same physical slot is reused by the other key while "old" was not resynced.
            c.ColliderPool.TickGeometry(c.ChaControl, c.Config);
            if (Published(old) != null || Published(other) != null) return "tick did not revoke";
            other.SyncColliders(c.Config);
            if (!ReferenceEquals(Published(other), oldArray)) return "slot was not reused (test premise)";
            if (Published(old) != null) return "stale reader sees the recycled slot";

            // The unshared path is revoked by the same generation check.
            Configure("00");
            old.SyncColliders(c.Config);
            if (Published(old) == null) return "private not published";
            c.ColliderPool.TickGeometry(c.ChaControl, c.Config);
            return Published(old) == null ? null : "private publication survived a tick";
        }

        private static string RefitBlocksPublication()
        {
            for (int n = 0; n < Configurations.Length; n++)
            {
                Configure(Configurations[n]);
                BodyMeshColliderFitter.FitScale = 1f;
                var c = NewCharacter();
                var inst = AddInstance(c);
                if (c.ColliderPool.GeometryCompleted) return "completed before the first tick";
                inst.SyncColliders(c.Config);
                if (Published(inst) != null) return "published before the first tick";
                TickCharacter(c);
                var before = PublishedCopy(inst);
                long generation = c.ColliderPool.CompletedGeometryGeneration;
                if (before.Length == 0 || generation <= 0) return "not published";

                BodyMeshColliderFitter.FitScale = 2f;
                c.ColliderPool.RefitInPlace(c.ChaControl, c.Config);
                if (Published(inst) != null || c.ColliderPool.CompletedGeometryGeneration != 0) return "refit did not revoke";
                int l1 = inst.Controller.UpdateCalls;
                inst.SyncColliders(c.Config);
                if (Published(inst) != null) return "old coordinates published after refit";
                if (inst.Controller.UpdateCalls != l1 + SkirtGroupLogic.BodyPartCount) return "L1 distribution skipped";

                TickCharacter(c);
                var after = PublishedCopy(inst);
                if (c.ColliderPool.CompletedGeometryGeneration <= generation) return "generation not increasing";
                if (after.Length != before.Length || !(after[0].RadiusHead > before[0].RadiusHead * 1.9f)) return "new shape not published";
            }
            return null;
        }

        private static string PartialTickBlocksPublication()
        {
            Configure("11");
            var c = NewCharacter();
            var inst = AddInstance(c);
            TickCharacter(c);
            BodyMeshColliderFitter.ThrowAtIndex = 10;
            bool threw = false;
            try { c.ColliderPool.TickGeometry(c.ChaControl, c.Config); }
            catch (InvalidOperationException) { threw = true; }
            if (!threw || c.ColliderPool.GeometryCompleted || Published(inst) != null) return "partial tick stayed published";
            inst.SyncColliders(c.Config);
            if (Published(inst) != null) return "mixed geometry published";
            BodyMeshColliderFitter.ThrowAtIndex = -1;
            TickCharacter(c);
            return Published(inst) != null ? null : "did not recover";
        }

        private static string LifecycleRevokes()
        {
            for (int n = 0; n < Configurations.Length; n++)
            {
                Configure(Configurations[n]);
                var c = NewCharacter();
                var inst = AddInstance(c);
                TickCharacter(c);
                if (Published(inst) == null) return "not published";
                c.ColliderPool.Initialize(c.ChaControl, c.Config);
                if (Published(inst) != null) return "re-initialize";
                TickCharacter(c);
                if (Published(inst) == null) return "not republished";
                inst.Bridge.AttachPool(c.ColliderPool);
                if (Published(inst) != null) return "attach";
                TickCharacter(c);
                c.ColliderPool.Dispose();
                if (Published(inst) != null) return "pool dispose";
                c.ColliderPool.Initialize(c.ChaControl, c.Config);
                TickCharacter(c);
                inst.Bridge.Dispose();
                if (Published(inst) != null) return "bridge dispose";
            }
            return null;
        }

        // ---------------------------------------------------------------- manager

        private static string ManagerResync()
        {
            for (int n = 0; n < Configurations.Length; n++)
            {
                Reset();
                Configure(Configurations[n]);
                var c = NewCharacter();
                for (int i = 0; i < 3; i++) AddInstance(c, i == 2 ? 0.9f : 1f);
                TickCharacter(c);
                SkirtSurfaceDeformManager.TickLateUpdateIfAlive();
                var stale = Copy(c.Instances[0].Deformer.SteppedColliders, c.Instances[0].Deformer.SteppedCount);

                // The refit lands between the character sync and the manager tick.
                BodyMeshColliderFitter.FitScale = 1.5f;
                BodyMeshColliderFitter.Pose = new Vector3(3f, 0f, 0f);
                TickCharacter(c);
                c.ColliderPool.RefitInPlace(c.ChaControl, c.Config);
                int calls = BodyMeshColliderFitter.GeometryCalls;
                SkirtSurfaceDeformManager.TickLateUpdateIfAlive();
                if (BodyMeshColliderFitter.GeometryCalls != calls + SkirtGroupLogic.BodyPartCount) return "geometry was not completed exactly once";

                var resynced = new SurfaceColliderInfo[3][];
                for (int i = 0; i < 3; i++)
                {
                    if (c.Instances[i].ResyncCalls != 1) return "resync calls " + c.Instances[i].ResyncCalls;
                    resynced[i] = Copy(c.Instances[i].Deformer.SteppedColliders, c.Instances[i].Deformer.SteppedCount);
                }
                TickCharacter(c);
                SkirtSurfaceDeformManager.TickLateUpdateIfAlive();
                for (int i = 0; i < 3; i++)
                {
                    var expected = Copy(c.Instances[i].Deformer.SteppedColliders, c.Instances[i].Deformer.SteppedCount);
                    if (expected.Length == 0 || !Same(expected, resynced[i])) return Configurations[n] + ": group " + i + " consumed stale data";
                    if (c.Instances[i].ResyncCalls != 1) return "resync on the regular path";
                }
                if (Same(stale, resynced[0])) return "geometry did not change (test premise)";
            }
            return null;
        }

        private static string ManagerResyncTiming()
        {
            Configure("11");
            var c = NewCharacter();
            AddInstance(c);
            AddInstance(c, 0.9f);
            var r = SkirtLayer2Diagnostics.Recorder;
            StartRecording(5);

            // Control frame: the regular path is timed as chara sync.
            r.BeginFrame(5);
            TickCharacter(c);
            SkirtSurfaceDeformManager.TickLateUpdateIfAlive();
            r.CommitFrame(5);
            if (r.Summarize(Layer2Series.CharaColliderSync).MaxTicks <= 0) return "control frame not timed";

            StartRecording(6);
            r.BeginFrame(6);
            c.ColliderPool.RefitInPlace(c.ChaControl, c.Config);
            SkirtSurfaceDeformManager.TickLateUpdateIfAlive();
            r.CommitFrame(6);
            long chara = r.Summarize(Layer2Series.CharaColliderSync).MaxTicks;
            long manager = r.Summarize(Layer2Series.Manager).MaxTicks;
            long total = r.Summarize(Layer2Series.L2Total).MaxTicks;
            Layer2Breakdown b = r.Breakdown;
            if (c.Instances[0].ResyncCalls != 1 || Counters() != "2/0/0/0") return "resync did not run: " + Counters();
            if (chara != 0 || b.L1Distribute != 0 || b.SurfaceBuild != 0 || b.SurfaceCopy != 0) return "resync added to CharaColliderSync";
            if (manager <= 0 || total != manager || b.BuildCache <= 0 || b.BuildCache > manager) return "manager interval does not own the resync";
            return null;
        }

        private static string ManagerResyncGuards()
        {
            Configure("11");
            var c = NewCharacter();
            var paused = AddInstance(c, 1f, BodyColliderPartMask.FullBodyPreset, true, false);
            c.ColliderPool.RefitInPlace(c.ChaControl, c.Config);
            SkirtSurfaceDeformManager.TickLateUpdateIfAlive();
            if (paused.ResyncCalls != 0 || paused.Deformer.SteppedCount != 0) return "non-operational registration was resynced";

            var active = AddInstance(c);
            c.ChaControl.visibleAll = false;
            SkirtSurfaceDeformManager.TickLateUpdateIfAlive();
            if (active.ResyncCalls != 0 || active.Deformer.SteppedCount != 0) return "hidden character was resynced";
            c.ChaControl.visibleAll = true;

            // Operational, but every body part is masked: an empty publication is valid and must not loop.
            var masked = AddInstance(c, 1f, BodyColliderPartMask.None, false);
            TickCharacter(c);
            SkirtSurfaceDeformManager.TickLateUpdateIfAlive();
            SurfaceColliderInfo[] colliders;
            int count;
            if (!TryGet(masked, out colliders, out count) || count != 0 || masked.ResyncCalls != 0) return "empty publication treated as stale";

            c.ColliderPool.Dispose();
            SkirtSurfaceDeformManager.TickLateUpdateIfAlive();
            return active.ResyncCalls == 0 && active.Deformer.SteppedCount == 0 ? null : "disposed pool still supplied colliders";
        }

        private static string ZeroRegManagerTiming()
        {
            // P2-1: 0-registration TickLateUpdate must still record a valid non-negative Manager sample.
            Configure("11");
            SkirtSurfaceDeformManager.EnsureCreated();
            var r = SkirtLayer2Diagnostics.Recorder;
            StartRecording(11);
            r.BeginFrame(11);
            SkirtSurfaceDeformManager.TickLateUpdateIfAlive();
            r.CommitFrame(11);
            Layer2SeriesSummary m = r.Summarize(Layer2Series.Manager);
            Layer2SeriesSummary t = r.Summarize(Layer2Series.L2Total);
            if (m.Samples != 1 || t.Samples != 1) return "0-reg frame not sampled";
            if (m.MaxTicks < 0 || t.MaxTicks != m.MaxTicks) return "0-reg timing invalid";
            return null;
        }

        private static string TwoCharaResyncControllerConfig()
        {
            // P2-1 / P3-5: 2 characters / 2 pools where controller.Config != registration.Config.
            // TryResyncBeforeConsumption must select the matching controller's Config without touching the other pool.
            Configure("11");
            var a = NewCharacter();
            var b = NewCharacter();
            var instA = AddInstance(a);
            var instB = AddInstance(b);
            var regCfgA = new SPCRSkirtConfig { EnableSurfaceDeform = true };
            var regCfgB = new SPCRSkirtConfig { EnableSurfaceDeform = true };
            instA.Registration.Config = regCfgA;
            instB.Registration.Config = regCfgB;

            TickCharacter(a);
            TickCharacter(b);
            SkirtSurfaceDeformManager.TickLateUpdateIfAlive();

            // Invalidate only character B via RefitInPlace; A stays valid.
            b.ColliderPool.RefitInPlace(b.ChaControl, b.Config);
            SkirtSurfaceDeformManager.TickLateUpdateIfAlive();
            if (instA.ResyncCalls != 0) return "healthy character A was resynced";
            if (instB.ResyncCalls != 1) return "character B resync calls=" + instB.ResyncCalls;
            if (!ReferenceEquals(instB.LastSyncedConfig, b.Config)) return "resync did not use matching controller.Config";
            if (ReferenceEquals(instB.LastSyncedConfig, regCfgB)) return "resync fell back to registration.Config";
            return null;
        }

        private static string SupplierAndResyncExceptionIsolation()
        {
            // P3-4: throwing during supplier tick or pre-consumption resync must isolate only the failing entry.
            Configure("11");
            var a = NewCharacter();
            var b = NewCharacter();
            var instA = AddInstance(a);
            var instB = AddInstance(b);
            TickCharacter(a);
            TickCharacter(b);
            SkirtSurfaceDeformManager.TickLateUpdateIfAlive();

            // 1) Registration resync exception on A must not block B's Step.
            int stepsBBefore = instB.Deformer.StepCalls;
            a.ColliderPool.RefitInPlace(a.ChaControl, a.Config);
            instA.ThrowOnResync = true;
            SkirtSurfaceDeformManager.TickLateUpdateIfAlive();
            instA.ThrowOnResync = false;
            if (instB.Deformer.StepCalls != stepsBBefore + 1) return "resync exception blocked healthy character B";

            // Recover A and test supplier on-demand TickGeometry exception on A while B is healthy.
            TickCharacter(a);
            TickCharacter(b);
            Time.frameCount++;
            a.ColliderPool.RefitInPlace(a.ChaControl, a.Config);
            BodyMeshColliderFitter.ThrowAtIndex = 0;
            stepsBBefore = instB.Deformer.StepCalls;
            SkirtSurfaceDeformManager.TickLateUpdateIfAlive();
            BodyMeshColliderFitter.ThrowAtIndex = -1;
            if (instB.Deformer.StepCalls != stepsBBefore + 1) return "supplier tick exception blocked healthy character B";
            return null;
        }

        // ---------------------------------------------------------------- 00 / 10 / 01 / 11

        private sealed class World
        {
            public SpcrSkirtCharaController A, B;
            public readonly List<SkirtSpcrInstance> All = new List<SkirtSpcrInstance>();

            public World()
            {
                A = NewCharacter();
                AddInstance(A);                                                      // 0: K0
                AddInstance(A);                                                      // 1: K0
                AddInstance(A, 1f, BodyColliderPartMask.FullBodyPreset, true, false); // 2: no consumer, falls back to the outer=OFF key
                AddInstance(A, NextUp(1f));                                          // 3: K0 + 1 bit
                AddInstance(A, 1f, BodyColliderPartMask.LowerBodyPreset);            // 4: other mask
                AddInstance(A, 1f, BodyColliderPartMask.FullBodyPreset, false);      // 5: outer OFF
                AddInstance(A, 0.9f);                                                // 6
                AddInstance(A, 0.8f);                                                // 7
                AddInstance(A);                                                      // 8: K0 again
                B = NewCharacter();
                AddInstance(B);
                AddInstance(B);
                All.AddRange(A.Instances);
                All.AddRange(B.Instances);
            }

            public void TickCharacters(bool reverse)
            {
                Pose(Vector3.zero);
                TickCharacter(A, reverse);
                Pose(new Vector3(10f, 0f, 0f));
                TickCharacter(B, reverse);
            }

            private static void Pose(Vector3 p) { BodyMeshColliderFitter.Pose = p + new Vector3(0f, Time.frameCount * 0.01f, 0f); }
        }

        private sealed class Snapshot
        {
            public string Counters;
            public int[] PublishedCount;
            public SPCRJointDynamicsController.RuntimeParams[][] L1;
            public int[] L1Calls;
            public SurfaceColliderInfo[][] Stepped;
            public int[] SteppedOuter;
            public SurfaceColliderInfo[] LimbsA, LimbsB;
            public int Resyncs;
        }

        private static Snapshot Capture(World w)
        {
            int n = w.All.Count;
            var s = new Snapshot
            {
                PublishedCount = new int[n], L1 = new SPCRJointDynamicsController.RuntimeParams[n][], L1Calls = new int[n],
                Stepped = new SurfaceColliderInfo[n][], SteppedOuter = new int[n],
                LimbsA = Copy(w.A.ColliderPool.SharedLimbColliders, w.A.ColliderPool.SharedLimbColliderCount),
                LimbsB = Copy(w.B.ColliderPool.SharedLimbColliders, w.B.ColliderPool.SharedLimbColliderCount)
            };
            for (int i = 0; i < n; i++)
            {
                var inst = w.All[i];
                s.PublishedCount[i] = PublishedCopy(inst).Length;
                s.L1[i] = (SPCRJointDynamicsController.RuntimeParams[])inst.Controller.Runtime.Clone();
                s.L1Calls[i] = inst.Controller.UpdateCalls;
                s.Resyncs += inst.ResyncCalls;
                if (!inst.Deformer.Operational) continue;
                s.Stepped[i] = Copy(inst.Deformer.SteppedColliders, inst.Deformer.SteppedCount);
                s.SteppedOuter[i] = inst.Deformer.SteppedOuterCount;
            }
            return s;
        }

        private static string Compare(Snapshot expected, Snapshot actual)
        {
            if (!Same(expected.LimbsA, actual.LimbsA) || !Same(expected.LimbsB, actual.LimbsB) || expected.LimbsB.Length == 0) return "other-character limbs";
            for (int i = 0; i < expected.L1.Length; i++)
            {
                if (expected.L1Calls[i] != actual.L1Calls[i]) return "L1 calls of group " + i;
                for (int p = 0; p < expected.L1[i].Length; p++)
                    if (!expected.L1[i][p].Equals(actual.L1[i][p]) || expected.L1[i][p].Radius <= 0f) return "L1 params of group " + i;
                if ((expected.Stepped[i] == null) != (actual.Stepped[i] == null)) return "operational set";
                if (expected.Stepped[i] == null) continue;
                if (expected.Stepped[i].Length == 0 || !Same(expected.Stepped[i], actual.Stepped[i])) return "consumed colliders of group " + i;
                if (expected.SteppedOuter[i] != actual.SteppedOuter[i]) return "outer boundary of group " + i;
            }
            return actual.Resyncs == 0 ? null : "unexpected resync on the regular path";
        }

        private static Snapshot RunWorld(string start, bool reverse, string midFrame)
        {
            Reset();
            Time.frameCount = 100;
            var w = new World();
            Configure(start);
            w.TickCharacters(reverse);
            SkirtSurfaceDeformManager.TickLateUpdateIfAlive();

            Time.frameCount++;
            StartRecording(1);
            w.TickCharacters(reverse);
            string counters = Counters();
            int idle = PublishedCopy(w.All[2]).Length;

            // Consumer transitions inside the frame, each followed by the product's resync.
            if (midFrame != null) Configure(midFrame);
            var gained = w.All[2];
            var lost = w.All[1];
            if (reverse)
            {
                lost.Deformer.Operational = false;
                lost.SyncColliders(w.A.Config);
            }
            gained.Deformer.Operational = true;
            gained.SyncColliders(w.A.Config);
            if (!reverse)
            {
                lost.Deformer.Operational = false;
                lost.SyncColliders(w.A.Config);
            }
            SkirtSurfaceDeformManager.TickLateUpdateIfAlive();

            var s = Capture(w);
            s.Counters = counters;
            if (midFrame == null)
            {
                bool skip = start[0] == '1';
                if ((idle > 0) == skip) throw new InvalidOperationException("idle group published " + idle);
                if ((s.PublishedCount[1] > 0) == skip) throw new InvalidOperationException("lost consumer published " + s.PublishedCount[1]);
            }
            return s;
        }

        private static string FourConfigurations(bool reverse)
        {
            // build / copy / hit / overflow of the regular part of the frame (A: 9 groups, B: 2 groups).
            string[] expectedCounters = { "11/11/0/0", "10/10/0/0", "7/2/4/2", "7/2/3/2" };
            Snapshot baseline = null;
            for (int n = 0; n < Configurations.Length; n++)
            {
                var s = RunWorld(Configurations[n], reverse, null);
                if (s.Counters != expectedCounters[n]) return Configurations[n] + " counters " + s.Counters;
                if (baseline == null) baseline = s;
                string difference = Compare(baseline, s);
                if (difference != null) return Configurations[n] + ": " + difference;
            }
            return null;
        }

        private static string MidFrameToggles()
        {
            var baseline = RunWorld("00", false, null);
            for (int from = 0; from < Configurations.Length; from++)
                for (int to = 0; to < Configurations.Length; to++)
                {
                    if (from == to) continue;
                    string difference = Compare(baseline, RunWorld(Configurations[from], false, Configurations[to]));
                    if (difference != null) return Configurations[from] + "->" + Configurations[to] + ": " + difference;
                }
            return null;
        }

        private static string SteadyZeroGc()
        {
            string[] expected = { "2816/2816/0/0", "2560/2560/0/0", "1792/512/1024/512", "1792/512/768/512" }; // 256 x per-frame
            for (int n = 0; n < Configurations.Length; n++)
            {
                Reset();
                Time.frameCount = 1000;
                Configure(Configurations[n]);
                var w = new World();
                StartRecording(7);
                var r = SkirtLayer2Diagnostics.Recorder;
                for (int f = 0; f < 4; f++) Frame(w, r);
                r.ResetForSession(7, 0, 0, 0);

                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int f = 0; f < 256; f++) Frame(w, r);
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                if (allocated != 0) return Configurations[n] + " allocated " + allocated;
                if (Counters() != expected[n]) return Configurations[n] + " counters " + Counters();
            }

            // The resync path must not allocate either.
            Reset();
            Configure("11");
            var world = new World();
            Frame(world, SkirtLayer2Diagnostics.Recorder);
            Frame(world, SkirtLayer2Diagnostics.Recorder);
            long resyncBytes = 0;
            for (int f = 0; f < 16; f++)
            {
                world.A.ColliderPool.RefitInPlace(world.A.ChaControl, world.A.Config); // allocates in the body fit
                long before = GC.GetAllocatedBytesForCurrentThread();
                SkirtSurfaceDeformManager.TickLateUpdateIfAlive();
                if (f > 0) resyncBytes += GC.GetAllocatedBytesForCurrentThread() - before;
            }
            if (world.All[0].ResyncCalls != 16) return "resync calls " + world.All[0].ResyncCalls;
            return resyncBytes == 0 ? null : "resync allocated " + resyncBytes;
        }

        private static void Frame(World w, Layer2DiagnosticsRecorder r)
        {
            Time.frameCount++;
            r.BeginFrame(7);
            w.TickCharacters(false);
            SkirtSurfaceDeformManager.TickLateUpdateIfAlive();
            r.CommitFrame(7);
        }
    }
}
