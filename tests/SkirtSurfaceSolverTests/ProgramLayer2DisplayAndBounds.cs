using System;
using System.Collections.Generic;
using SPCRSkirt.Core;
using SPCRSkirt.Deform;
using UnityEngine;

internal static partial class Program
{
    private const float Ae3SettleSkipThreshold = 5e-5f;
    private const float Ae3ResidualZeroEpsilonSq = 1e-20f;

    /// <summary>
    /// Recording host adapter that drives the production <see cref="SkirtDeformDisplayState"/>
    /// and production <see cref="SkirtMeshCloneLease"/> with the same transition sequence as
    /// <c>SkirtMeshDeformer</c> (bounds ownership, dirty-vertex work array restore, tangent upload,
    /// BlendShape preservation, and stats).
    /// </summary>
    private sealed class RecordingDeformDisplayHarness : ISkirtDeformDisplayHost
    {
        public readonly SkinnedMeshRenderer Smr;
        public readonly Mesh OriginalMesh;
        public SkirtMeshCloneLease Lease;
        public Mesh Clone;
        public readonly SkirtDeformDisplayState State = new SkirtDeformDisplayState();

        public readonly int GroupCount;
        public readonly bool HasTangents;
        public readonly Vec3f[] LocalDelta;
        public readonly Vec3f[] PrevLocalDelta;
        public readonly Vec3f[] UploadedLocalDelta;

        public readonly Vec3f[] OrigVertices;
        public readonly Vec3f[] WorkVertices;
        public readonly Vec3f[] DisplayedVertices;
        public readonly float[] OrigTangents;
        public readonly float[] WorkTangents;
        public readonly float[] DisplayedTangents;

        private readonly List<int> _dirtyPrev = new List<int>();
        private readonly List<int> _dirtyCur = new List<int>();

        public float OriginalBounds = 1.0f;
        public float WrittenBounds;
        public float SmrLocalBounds = 1.0f;
        public bool BoundsOwned;
        public bool BoundsForeign;

        public float MaxWorldOffsetMm;
        public int InverseFallbackCount;
        public int ActiveVertexCount;

        private int _pendingFinalCount;
        private float _pendingMaxWorldMm;
        private int _pendingFallbackCount;
        private float _pendingMaxOffset;

        public bool FailOwnershipBeforeWorkUpload;
        public bool ObservedTangentUploadedBeforeFailedUpload;

        public int OriginalUploadCalls;
        public int WorkUploadCalls;
        public int TangentUploadCalls;
        public int ClearResidualCalls;
        public int ClearAllDeltaCalls;
        public int SwapToOriginalCalls;
        public int SwapToCloneCalls;
        public int BoundsWriteCalls;
        public int ExternalMeshWriteCalls;
        public int ExternalBoundsWriteCalls;
        public int GrabClearCalls;

        public float MaxLocalOffsetMm
        {
            get
            {
                float maxSq = 0f;
                for (int g = 0; g < GroupCount; g++)
                {
                    float sq = LocalDelta[g].SqrMagnitude;
                    if (sq > maxSq) maxSq = sq;
                }
                return (float)Math.Sqrt(maxSq) * 1000f;
            }
        }

        public RecordingDeformDisplayHarness(int groupCount, bool hasTangents, bool withWeightClone = false)
        {
            GroupCount = groupCount;
            HasTangents = hasTangents;
            Smr = new SkinnedMeshRenderer();
            if (withWeightClone)
            {
                var cleaner = new SkirtMeshWeightCleaner();
                if (!CleanAe(Smr, cleaner, 1))
                    throw new InvalidOperationException("Failed to create WeightClone for ae3");
            }

            Lease = AttachAe(Smr, withWeightClone ? FindOriginal(Smr) : Smr.sharedMesh, 1);
            if (Lease == null)
                throw new InvalidOperationException("Failed to attach lease for ae3");
            OriginalMesh = Lease.Source;

            LocalDelta = new Vec3f[groupCount];
            PrevLocalDelta = new Vec3f[groupCount];
            UploadedLocalDelta = new Vec3f[groupCount];

            OrigVertices = new Vec3f[groupCount];
            WorkVertices = new Vec3f[groupCount];
            DisplayedVertices = new Vec3f[groupCount];
            for (int g = 0; g < groupCount; g++)
            {
                OrigVertices[g] = new Vec3f(g, 0f, 0f);
                WorkVertices[g] = OrigVertices[g];
                DisplayedVertices[g] = OrigVertices[g];
            }

            if (hasTangents)
            {
                OrigTangents = new float[groupCount];
                WorkTangents = new float[groupCount];
                DisplayedTangents = new float[groupCount];
                for (int g = 0; g < groupCount; g++)
                {
                    OrigTangents[g] = 1f;
                    WorkTangents[g] = 1f;
                    DisplayedTangents[g] = 1f;
                }
            }

            State.InitializeReady();
        }

        private static Mesh FindOriginal(SkinnedMeshRenderer smr)
        {
            SkirtMeshCloneLease.TrySource(smr, 1, out _, out var orig, out _);
            return orig;
        }

        public void SimulateExternalTakeover(string extName = "skirt [soft body garment follow]", bool matchWrittenBounds = false)
        {
            var ext = new Mesh { name = extName };
            Smr.sharedMesh = ext;
            if (matchWrittenBounds)
            {
                SmrLocalBounds = WrittenBounds;
            }
        }

        public StepGateOutcome StepFrame(
            bool visible,
            bool forceResetResidual,
            bool hasCandidate,
            Vec3f[] frameLocalDeltas,
            float worldScale = 1f,
            bool wantTangents = false,
            bool blendShapeChanged = false,
            int fallbackCount = 0,
            float maxOffset = 0.05f)
        {
            StepGateOutcome gate = State.BeginStep(this, visible, forceResetResidual);
            if (gate != StepGateOutcome.Proceed && gate != StepGateOutcome.ProceedAfterPendingReset)
                return gate;

            bool resetJustRan = gate == StepGateOutcome.ProceedAfterPendingReset;

            if (blendShapeChanged)
            {
                State.NoteBlendShapeChanged();
            }

            if (!hasCandidate && !State.HasResidual)
            {
                if (!resetJustRan)
                {
                    State.ResetDisplayToOriginalIfNeeded(this, true);
                }
                return gate;
            }

            int finalCount = 0;
            float maxLocalSq = 0f;
            for (int g = 0; g < GroupCount; g++)
            {
                Vec3f d = frameLocalDeltas != null && g < frameLocalDeltas.Length
                    ? frameLocalDeltas[g]
                    : Vec3f.Zero;
                if (d.SqrMagnitude > Ae3ResidualZeroEpsilonSq)
                {
                    LocalDelta[g] = d;
                    PrevLocalDelta[g] = d;
                    finalCount++;
                    if (d.SqrMagnitude > maxLocalSq) maxLocalSq = d.SqrMagnitude;
                }
                else
                {
                    LocalDelta[g] = Vec3f.Zero;
                    PrevLocalDelta[g] = Vec3f.Zero;
                }
            }

            _pendingFinalCount = finalCount;
            _pendingMaxWorldMm = (float)Math.Sqrt(maxLocalSq) * worldScale * 1000f;
            _pendingFallbackCount = fallbackCount;
            _pendingMaxOffset = maxOffset;

            State.EvaluateFinalize(
                this,
                finalCount,
                HasTangents,
                wantTangents,
                LocalDelta,
                UploadedLocalDelta,
                GroupCount,
                Ae3SettleSkipThreshold,
                !resetJustRan);

            return gate;
        }

        public void SetPaused(bool paused)
        {
            State.SetPaused(this, paused);
        }

        public bool ReleasePublication()
        {
            var lease = Lease;
            var clone = Clone;
            if (lease == null)
            {
                BoundsOwned = false;
                State.MarkPublicationReleased();
                return true;
            }
            bool restored = false;
            try
            {
                restored = SwapToOriginalMesh();
            }
            catch (Exception)
            {
                lease.Retire();
                return false;
            }
            finally
            {
                Lease = null;
                Clone = null;
                BoundsOwned = false;
                State.MarkPublicationReleased();
                lease.ReleaseDeformer(clone);
            }
            return restored && !lease.Retired;
        }

        private bool IsExternalDisplayed()
        {
            return Lease == null || !Lease.MatchesDisplay();
        }

        public bool HasDisplayOwnership()
        {
            return Lease != null && Lease.MatchesDisplay();
        }

        public bool VerifyOwnershipStrict()
        {
            return Lease != null && Lease.CheckOwnership();
        }

        public bool HasOwnedBounds
        {
            get { return BoundsOwned; }
        }

        public bool EnsureClonePublished()
        {
            if (Lease == null || !Lease.CheckOwnership()) return false;
            var d = OriginalMesh.Copy();
            d.name = OriginalMesh.name + " [SPCRSurfaceDeform]";
            Clone = d;
            if (!Lease.PublishDeformer(d)) return false;
            BoundsOwned = false;
            BoundsForeign = false;
            return true;
        }

        public bool UploadOriginalMesh()
        {
            if (Clone == null || !HasDisplayOwnership())
                return false;
            if (IsExternalDisplayed()) ExternalMeshWriteCalls++;
            for (int g = 0; g < GroupCount; g++)
            {
                DisplayedVertices[g] = OrigVertices[g];
                if (HasTangents) DisplayedTangents[g] = OrigTangents[g];
            }
            OriginalUploadCalls++;
            return true;
        }

        public bool PrepareAndUploadWork(bool computeTangents, bool uploadTangents)
        {
            if (!HasDisplayOwnership()) return false;

            // Restore previously dirty entries in work arrays (just like SkirtMeshDeformer.ExpandToVertices)
            for (int i = 0; i < _dirtyPrev.Count; i++)
            {
                int g = _dirtyPrev[i];
                WorkVertices[g] = OrigVertices[g];
                if (HasTangents) WorkTangents[g] = OrigTangents[g];
            }
            _dirtyCur.Clear();

            for (int g = 0; g < GroupCount; g++)
            {
                if (LocalDelta[g].SqrMagnitude <= Ae3ResidualZeroEpsilonSq) continue;
                WorkVertices[g] = OrigVertices[g] + LocalDelta[g];
                if (HasTangents && computeTangents)
                {
                    WorkTangents[g] = 2.5f; // rotated tangent sentinel
                }
                _dirtyCur.Add(g);
            }

            _dirtyPrev.Clear();
            for (int i = 0; i < _dirtyCur.Count; i++) _dirtyPrev.Add(_dirtyCur[i]);

            if (FailOwnershipBeforeWorkUpload)
            {
                ObservedTangentUploadedBeforeFailedUpload = State.TangentUploaded;
                SimulateExternalTakeover();
            }

            if (Clone == null || !HasDisplayOwnership())
                return false;
            if (IsExternalDisplayed()) ExternalMeshWriteCalls++;

            for (int g = 0; g < GroupCount; g++)
            {
                DisplayedVertices[g] = WorkVertices[g];
            }
            if (HasTangents && uploadTangents)
            {
                for (int g = 0; g < GroupCount; g++)
                {
                    DisplayedTangents[g] = WorkTangents[g];
                }
                TangentUploadCalls++;
            }
            WorkUploadCalls++;
            return true;
        }

        public bool SwapToOriginalMesh()
        {
            if (Lease == null || !Lease.Swap(OriginalMesh)) return false;
            SwapToOriginalCalls++;
            RestoreBoundsIfOwned();
            return true;
        }

        public bool SwapToCloneMesh()
        {
            if (Clone == null || Lease == null || !Lease.Swap(Clone)) return false;
            SwapToCloneCalls++;
            return true;
        }

        public void RestoreBoundsIfOwned()
        {
            bool owned = HasDisplayOwnership();
            BoundsWriteDecision decision = SkirtDeformDisplayState.EvaluateBoundsRestore(
                owned,
                BoundsOwned,
                BoundsForeign,
                owned && Math.Abs(SmrLocalBounds - WrittenBounds) <= 1e-5f);

            switch (decision)
            {
                case BoundsWriteDecision.DiscardOwnership:
                    BoundsOwned = false;
                    return;
                case BoundsWriteDecision.MarkForeign:
                    BoundsForeign = true;
                    BoundsOwned = false;
                    return;
                case BoundsWriteDecision.WriteOriginal:
                    if (!owned) ExternalBoundsWriteCalls++;
                    SmrLocalBounds = OriginalBounds;
                    BoundsWriteCalls++;
                    BoundsOwned = false;
                    return;
            }
        }

        public void UpdateBoundsIfOwned()
        {
            bool owned = HasDisplayOwnership();
            BoundsWriteDecision decision = SkirtDeformDisplayState.EvaluateBoundsUpdate(
                owned,
                BoundsOwned,
                BoundsForeign,
                owned && Math.Abs(SmrLocalBounds - WrittenBounds) <= 1e-5f,
                owned && Math.Abs(SmrLocalBounds - OriginalBounds) <= 1e-5f);

            switch (decision)
            {
                case BoundsWriteDecision.DiscardOwnership:
                    BoundsOwned = false;
                    return;
                case BoundsWriteDecision.MarkForeign:
                    BoundsForeign = true;
                    BoundsOwned = false;
                    return;
                case BoundsWriteDecision.WriteExpanded:
                    if (!owned) ExternalBoundsWriteCalls++;
                    BoundsOwned = true;
                    WrittenBounds = OriginalBounds + _pendingMaxOffset * 2f;
                    SmrLocalBounds = WrittenBounds;
                    BoundsWriteCalls++;
                    return;
            }
        }

        public void ClearResidualArray()
        {
            Array.Clear(PrevLocalDelta, 0, GroupCount);
            ClearResidualCalls++;
        }

        public void ClearAllDeltaArrays()
        {
            Array.Clear(LocalDelta, 0, GroupCount);
            Array.Clear(PrevLocalDelta, 0, GroupCount);
            Array.Clear(UploadedLocalDelta, 0, GroupCount);
            ClearAllDeltaCalls++;
        }

        public void ClearGrabInputs()
        {
            GrabClearCalls++;
        }

        public void CommitUploadedDeltasAndStats()
        {
            MaxWorldOffsetMm = _pendingMaxWorldMm;
            InverseFallbackCount = _pendingFallbackCount;
            Array.Copy(LocalDelta, UploadedLocalDelta, GroupCount);
            ActiveVertexCount = _pendingFinalCount;
        }

        public void ResetStatsForRest()
        {
            MaxWorldOffsetMm = 0f;
            InverseFallbackCount = 0;
            ActiveVertexCount = 0;
        }

        public void OnSuspendReleasePublication()
        {
            ClearGrabInputs();
            ReleasePublication();
            ClearAllDeltaArrays();
            ResetStatsForRest();
            BoundsOwned = false;
        }
    }

    private static void TestDisplayAndResetAe3()
    {
        // 1) L2-1: 11 mm contact -> far forceResetResidual -> re-contact 11 mm (frame 1 & 60F) + steady zero name reads
        {
            var h = new RecordingDeformDisplayHarness(2, hasTangents: false);
            var delta11 = new[] { new Vec3f(0.011f, 0f, 0f), Vec3f.Zero };

            h.StepFrame(visible: true, forceResetResidual: false, hasCandidate: true, frameLocalDeltas: delta11, fallbackCount: 1);
            bool frame1Ok =
                h.State.WorkUploads == 1 && h.WorkUploadCalls == 1 &&
                h.State.OriginalUploads == 0 &&
                h.State.Phase == DeformDisplayPhase.Active &&
                Math.Abs((h.DisplayedVertices[0].X - h.OrigVertices[0].X) - 0.011f) <= 1e-6f &&
                Math.Abs(h.MaxLocalOffsetMm - 11f) <= 1e-3f &&
                Math.Abs(h.MaxWorldOffsetMm - 11f) <= 1e-3f &&
                h.InverseFallbackCount == 1 && h.ActiveVertexCount == 1;

            // Far away + forceResetResidual -> restores display & clears stats including MaxLocalOffsetMm
            h.StepFrame(visible: true, forceResetResidual: true, hasCandidate: false, frameLocalDeltas: null);
            bool resetOk =
                h.State.OriginalUploads == 1 && h.OriginalUploadCalls == 1 &&
                h.State.Phase == DeformDisplayPhase.Rest &&
                !h.State.MeshHasNonZeroUpload &&
                Math.Abs(h.DisplayedVertices[0].X - h.OrigVertices[0].X) <= 1e-6f &&
                h.MaxLocalOffsetMm == 0f && h.MaxWorldOffsetMm == 0f &&
                h.InverseFallbackCount == 0 && h.ActiveVertexCount == 0 &&
                Math.Abs(h.SmrLocalBounds - h.OriginalBounds) <= 1e-6f;

            // Re-contact at exact same 11 mm -> must display 11 mm on frame 1 (NOT stuck at 0 mm)
            h.StepFrame(visible: true, forceResetResidual: false, hasCandidate: true, frameLocalDeltas: delta11);
            bool recontactFirstOk =
                h.State.WorkUploads == 2 && h.WorkUploadCalls == 2 &&
                h.State.Phase == DeformDisplayPhase.Active &&
                Math.Abs((h.DisplayedVertices[0].X - h.OrigVertices[0].X) - 0.011f) <= 1e-6f;

            // Hold 60 frames: 0 additional uploads, 60 settle skips, 0 steady-state sharedMesh.name reads
            int nameReadsBefore = h.Clone.NameReads + h.OriginalMesh.NameReads;
            for (int f = 0; f < 60; f++)
            {
                h.StepFrame(visible: true, forceResetResidual: false, hasCandidate: true, frameLocalDeltas: delta11);
            }
            int nameReadsAfter = h.Clone.NameReads + h.OriginalMesh.NameReads;
            bool hold60Ok =
                h.State.WorkUploads == 2 && h.State.SettleSkips == 60 &&
                h.State.Phase == DeformDisplayPhase.Settled &&
                Math.Abs((h.DisplayedVertices[0].X - h.OrigVertices[0].X) - 0.011f) <= 1e-6f &&
                nameReadsAfter == nameReadsBefore;

            Ae("ae3-l2-1-recontact-11mm-first-and-60f", frame1Ok && resetOk && recontactFirstOk && hold60Ok);
            h.ReleasePublication();
        }

        // 2) P1-6: Initial tiny deformation local 4e-5 (world 0.4 mm with 10x skin matrix) after Rest with existing clone
        {
            var h = new RecordingDeformDisplayHarness(2, hasTangents: false);
            var initial = new[] { new Vec3f(0.01f, 0f, 0f), Vec3f.Zero };
            h.StepFrame(true, false, true, initial);
            h.StepFrame(true, true, false, null); // back to Rest with clone retained

            long uploadsBefore = h.State.WorkUploads;
            long skipsBefore = h.State.SettleSkips;
            var tiny = new[] { new Vec3f(4e-5f, 0f, 0f), Vec3f.Zero };

            // Frame 1: must NOT SettleSkip despite 4e-5 < 5e-5!
            h.StepFrame(true, false, true, tiny, worldScale: 10f);
            bool tinyFirstOk =
                h.State.HasClone &&
                h.State.MeshHasNonZeroUpload &&
                h.State.WorkUploads == uploadsBefore + 1 &&
                h.State.SettleSkips == skipsBefore &&
                h.State.Phase == DeformDisplayPhase.Active &&
                Math.Abs((h.DisplayedVertices[0].X - h.OrigVertices[0].X) - 4e-5f) <= 1e-7f &&
                Math.Abs(h.MaxWorldOffsetMm - 0.4f) <= 1e-3f;

            // Frames 2..61: settles cleanly for 60 frames with 0 additional uploads, display stays 0.4 mm
            for (int f = 0; f < 60; f++)
            {
                h.StepFrame(true, false, true, tiny, worldScale: 10f);
            }
            bool tiny60Ok =
                h.State.WorkUploads == uploadsBefore + 1 &&
                h.State.SettleSkips == skipsBefore + 60 &&
                h.State.Phase == DeformDisplayPhase.Settled &&
                Math.Abs((h.DisplayedVertices[0].X - h.OrigVertices[0].X) - 4e-5f) <= 1e-7f;

            Ae("ae3-p1-6-tiny-4e-5-no-permanent-settle-skip", tinyFirstOk && tiny60Ok);
            h.ReleasePublication();
        }

        // 3) L2-2: Clone exists + candidate exists + final deformation 0 -> 1 OriginalUpload, then 60F 0 uploads / 0 clears
        {
            var h = new RecordingDeformDisplayHarness(2, hasTangents: false);
            var delta = new[] { new Vec3f(0.01f, 0f, 0f), Vec3f.Zero };
            h.StepFrame(true, false, true, delta);

            // Transition into Rest via finalCount == 0 (candidate present, zero deformation)
            h.StepFrame(true, false, hasCandidate: true, frameLocalDeltas: null);
            int clearsAfterEnter = h.ClearAllDeltaCalls;
            int boundsAfterEnter = h.BoundsWriteCalls;
            bool enterOk =
                h.State.Phase == DeformDisplayPhase.Rest &&
                h.State.OriginalUploads == 1 && h.OriginalUploadCalls == 1 &&
                h.State.WorkUploads == 1 &&
                !h.State.MeshHasNonZeroUpload &&
                h.MaxLocalOffsetMm == 0f && h.MaxWorldOffsetMm == 0f;

            for (int f = 0; f < 60; f++)
            {
                h.StepFrame(true, false, hasCandidate: true, frameLocalDeltas: null);
            }
            bool quiet60Ok =
                h.State.WorkUploads == 1 && h.WorkUploadCalls == 1 &&
                h.State.OriginalUploads == 1 && h.OriginalUploadCalls == 1 &&
                h.State.RestSkips == 60 &&
                h.ClearAllDeltaCalls == clearsAfterEnter &&
                h.BoundsWriteCalls == boundsAfterEnter &&
                h.State.Phase == DeformDisplayPhase.Rest;

            Ae("ae3-l2-2-zero-final-single-original-then-60f-zero-upload", enterOk && quiet60Ok);
            h.ReleasePublication();
        }

        // 4) Natural residual decay -> single OriginalUpload on reaching 0 -> 60F Rest 0 uploads / 0 clears
        {
            var h = new RecordingDeformDisplayHarness(2, hasTangents: false);
            float mag = 0.01f;
            h.StepFrame(true, false, true, new[] { new Vec3f(mag, 0f, 0f), Vec3f.Zero });
            int decaySteps = 0;
            while (mag > 1e-10f)
            {
                mag *= 0.25f;
                var d = mag > 1e-10f ? new[] { new Vec3f(mag, 0f, 0f), Vec3f.Zero } : null;
                h.StepFrame(true, false, hasCandidate: false, frameLocalDeltas: d);
                decaySteps++;
            }
            int clearsAtRest = h.ClearAllDeltaCalls;
            long worksAtRest = h.State.WorkUploads;
            bool decayedToRest =
                decaySteps > 1 &&
                h.State.Phase == DeformDisplayPhase.Rest &&
                !h.State.HasResidual &&
                h.State.OriginalUploads == 1 &&
                h.MaxLocalOffsetMm == 0f && h.MaxWorldOffsetMm == 0f && h.ActiveVertexCount == 0;

            for (int f = 0; f < 60; f++)
            {
                h.StepFrame(true, false, hasCandidate: false, frameLocalDeltas: null);
            }
            bool afterDecayQuiet =
                h.State.WorkUploads == worksAtRest &&
                h.State.OriginalUploads == 1 &&
                h.State.RestSkips == 60 &&
                h.ClearAllDeltaCalls == clearsAtRest;

            Ae("ae3-natural-residual-decay", decayedToRest && afterDecayQuiet);
            h.ReleasePublication();
        }

        // 5a) Hidden forceResetResidual -> external takeover X while pending -> 0 external mesh/bounds writes
        {
            var h = new RecordingDeformDisplayHarness(2, hasTangents: false);
            h.StepFrame(true, false, true, new[] { new Vec3f(0.01f, 0f, 0f), Vec3f.Zero });
            int origBefore = h.OriginalUploadCalls;
            int boundsBefore = h.BoundsWriteCalls;

            // Hidden reset: clears internal residual, sets PendingDisplayReset, 0 uploads while hidden
            StepGateOutcome hiddenGate = h.StepFrame(visible: false, forceResetResidual: true, hasCandidate: false, frameLocalDeltas: null);
            bool hiddenPendingOk =
                hiddenGate == StepGateOutcome.ReturnHidden &&
                !h.State.HasResidual &&
                h.State.PendingDisplayReset &&
                h.OriginalUploadCalls == origBefore &&
                h.BoundsWriteCalls == boundsBefore;

            // External X takes over while pending, with localBounds equal to our WrittenBounds!
            h.SimulateExternalTakeover("skirt [soft body garment follow]", matchWrittenBounds: true);
            StepGateOutcome takeoverGate = h.StepFrame(visible: false, forceResetResidual: false, hasCandidate: false, frameLocalDeltas: null);
            // Re-show and FK notifications after takeover must NOT write or return to Rest
            h.StepFrame(visible: true, forceResetResidual: false, hasCandidate: false, frameLocalDeltas: null);
            h.SetPaused(true);
            h.SetPaused(false);

            bool revokedCleanly =
                takeoverGate == StepGateOutcome.ReturnInvalidOrSuspended &&
                !h.State.IsValid &&
                h.State.Phase == DeformDisplayPhase.Suspended &&
                !h.State.PendingDisplayReset &&
                h.OriginalUploadCalls == origBefore &&
                h.BoundsWriteCalls == boundsBefore &&
                h.ExternalMeshWriteCalls == 0 &&
                h.ExternalBoundsWriteCalls == 0 &&
                h.SwapToOriginalCalls == 0 &&
                h.SwapToCloneCalls == 0;

            Ae("ae3-hidden-reset-then-external-x-zero-writes", hiddenPendingOk && revokedCleanly);
            SkirtMeshCloneLease.PurgeRetiredClonesIfSafe("ae3");
        }

        // 5b) Hidden forceResetResidual -> self-owned FK pause (<=1 restore, clears pending, detaches D) -> resume (0 double-restore) -> re-show
        {
            var h = new RecordingDeformDisplayHarness(2, hasTangents: false);
            h.StepFrame(true, false, true, new[] { new Vec3f(0.01f, 0f, 0f), Vec3f.Zero });

            h.StepFrame(visible: false, forceResetResidual: true, hasCandidate: false, frameLocalDeltas: null);
            bool pendingSet = h.State.PendingDisplayReset && h.State.OriginalUploads == 0;

            h.SetPaused(true);
            bool pausedRestoredOnce =
                h.State.IsPaused &&
                !h.State.PendingDisplayReset &&
                !h.State.MeshHasNonZeroUpload &&
                !h.State.DisplayingClone &&
                h.State.OriginalUploads == 1 && h.OriginalUploadCalls == 1 &&
                h.SwapToOriginalCalls == 1 &&
                ReferenceEquals(h.Smr.sharedMesh, h.OriginalMesh) &&
                Math.Abs(h.SmrLocalBounds - h.OriginalBounds) <= 1e-6f;

            h.SetPaused(false);
            bool resumedNoDoubleRestore =
                !h.State.IsPaused &&
                h.State.DisplayingClone &&
                h.State.OriginalUploads == 1 && h.OriginalUploadCalls == 1 &&
                h.SwapToCloneCalls == 1 &&
                ReferenceEquals(h.Smr.sharedMesh, h.Clone);

            h.StepFrame(visible: true, forceResetResidual: false, hasCandidate: false, frameLocalDeltas: null);
            bool reshowNoDoubleRestore =
                h.State.Phase == DeformDisplayPhase.Rest &&
                h.State.OriginalUploads == 1 && h.OriginalUploadCalls == 1 &&
                h.MaxLocalOffsetMm == 0f;

            Ae("ae3-hidden-reset-self-owned-fk-pause-no-double-restore",
                pendingSet && pausedRestoredOnce && resumedNoDoubleRestore && reshowNoDoubleRestore);
            h.ReleasePublication();
        }

        // 5c) Hidden forceResetResidual -> normal re-show restores once after ownership verification
        {
            var h = new RecordingDeformDisplayHarness(2, hasTangents: false);
            h.StepFrame(true, false, true, new[] { new Vec3f(0.01f, 0f, 0f), Vec3f.Zero });

            h.StepFrame(visible: false, forceResetResidual: true, hasCandidate: false, frameLocalDeltas: null);
            h.StepFrame(visible: false, forceResetResidual: false, hasCandidate: false, frameLocalDeltas: null);
            bool stillPending = h.State.PendingDisplayReset && h.State.OriginalUploads == 0;

            StepGateOutcome reshowGate = h.StepFrame(visible: true, forceResetResidual: false, hasCandidate: false, frameLocalDeltas: null);
            bool reshowRestored =
                reshowGate == StepGateOutcome.ProceedAfterPendingReset &&
                !h.State.PendingDisplayReset &&
                h.State.Phase == DeformDisplayPhase.Rest &&
                h.State.OriginalUploads == 1 && h.OriginalUploadCalls == 1 &&
                h.State.RestSkips == 0 &&
                Math.Abs(h.SmrLocalBounds - h.OriginalBounds) <= 1e-6f &&
                h.MaxLocalOffsetMm == 0f;

            h.StepFrame(visible: true, forceResetResidual: false, hasCandidate: false, frameLocalDeltas: null);
            bool nextFrameRestSkip = h.State.OriginalUploads == 1 && h.State.RestSkips == 1;

            Ae("ae3-hidden-reset-normal-reshow", stillPending && reshowRestored && nextFrameRestSkip);
            h.ReleasePublication();
        }

        // 6) FK double-notify, resume distinctions (no-D / Wc / already resumed / X during pause), post-loss FK, external matching Bounds
        {
            // 6a: Double pause & double resume with D created
            var h = new RecordingDeformDisplayHarness(2, hasTangents: false);
            h.StepFrame(true, false, true, new[] { new Vec3f(0.01f, 0f, 0f), Vec3f.Zero });
            h.SetPaused(false); // resume when not paused -> no-op
            bool noOpResumeBeforePause = !h.State.IsPaused && h.SwapToCloneCalls == 0 && h.OriginalUploadCalls == 0;
            h.SetPaused(true);
            h.SetPaused(true); // double pause -> single restore, single swap
            int boundsAfterPause = h.BoundsWriteCalls;
            bool doublePauseOk = h.State.IsPaused && h.OriginalUploadCalls == 1 && h.SwapToOriginalCalls == 1;
            h.SetPaused(false);
            h.SetPaused(false); // double resume -> single swap
            bool doubleResumeOk = !h.State.IsPaused && h.SwapToCloneCalls == 1 && h.OriginalUploadCalls == 1 && h.BoundsWriteCalls == boundsAfterPause;
            h.ReleasePublication();

            // 6b: No-D with Wc displayed -> pause & resume keep Wc with 0 swaps & 0 uploads
            var hw = new RecordingDeformDisplayHarness(2, hasTangents: false, withWeightClone: true);
            Mesh wc = hw.OriginalMesh;
            hw.SetPaused(true);
            hw.SetPaused(false);
            bool wcNoCloneOk =
                !hw.State.HasClone && !hw.State.IsPaused && hw.State.IsValid &&
                hw.SwapToOriginalCalls == 0 && hw.SwapToCloneCalls == 0 &&
                hw.OriginalUploadCalls == 0 && ReferenceEquals(hw.Smr.sharedMesh, wc);
            hw.ReleasePublication();

            // 6c: External X arrives during FK pause with matching WrittenBounds -> resume suspends with 0 external writes
            var hx = new RecordingDeformDisplayHarness(2, hasTangents: false);
            hx.StepFrame(true, false, true, new[] { new Vec3f(0.01f, 0f, 0f), Vec3f.Zero });
            hx.SetPaused(true);
            int boundsBeforeX = hx.BoundsWriteCalls;
            hx.SimulateExternalTakeover("skirt [C2 external]", matchWrittenBounds: true);
            hx.SetPaused(false);
            hx.SetPaused(true);
            bool xDuringPauseOk =
                !hx.State.IsValid && hx.State.Phase == DeformDisplayPhase.Suspended &&
                hx.SwapToCloneCalls == 0 && hx.BoundsWriteCalls == boundsBeforeX &&
                hx.ExternalBoundsWriteCalls == 0 && hx.ExternalMeshWriteCalls == 0;

            // 6d: External X before ReleasePublication with matching WrittenBounds -> 0 bounds writes, stays Suspended
            var hb = new RecordingDeformDisplayHarness(2, hasTangents: false);
            hb.StepFrame(true, false, true, new[] { new Vec3f(0.01f, 0f, 0f), Vec3f.Zero });
            int hbBoundsBefore = hb.BoundsWriteCalls;
            hb.SimulateExternalTakeover("skirt [soft body]", matchWrittenBounds: true);
            bool releasedClean = hb.ReleasePublication();
            hb.SetPaused(true);
            hb.SetPaused(false);
            hb.StepFrame(true, false, false, null);
            bool externalMatchingBoundsProtected =
                !releasedClean &&
                !hb.State.IsValid && hb.State.Phase == DeformDisplayPhase.Suspended &&
                hb.BoundsWriteCalls == hbBoundsBefore && hb.ExternalBoundsWriteCalls == 0;

            Ae("ae3-fk-double-notify-wc-no-d-and-bounds-protection",
                noOpResumeBeforePause && doublePauseOk && doubleResumeOk && wcNoCloneOk &&
                xDuringPauseOk && externalMatchingBoundsProtected);
            SkirtMeshCloneLease.PurgeRetiredClonesIfSafe("ae3");
        }

        // 7) BlendShape change during Rest: no contact => no clone & 0 uploads; contact => creates clone & uploads
        {
            var h = new RecordingDeformDisplayHarness(2, hasTangents: false);
            // Rest + BlendShape change, no contact
            h.StepFrame(true, false, hasCandidate: false, frameLocalDeltas: null, blendShapeChanged: true);
            bool restBlendNoContact =
                !h.State.HasClone && h.Clone == null &&
                h.State.WorkUploads == 0 && h.State.OriginalUploads == 0 &&
                !h.State.ForceUploadOnce && h.State.Phase == DeformDisplayPhase.Rest;

            // Rest + BlendShape change, candidate exists but final deformation == 0
            h.StepFrame(true, false, hasCandidate: true, frameLocalDeltas: null, blendShapeChanged: true);
            bool restBlendZeroFinal =
                !h.State.HasClone && h.Clone == null &&
                h.State.WorkUploads == 0 && h.State.OriginalUploads == 0 &&
                h.State.Phase == DeformDisplayPhase.Rest;

            // Rest + BlendShape shifts vertex into contact -> creates clone and uploads once
            var delta = new[] { new Vec3f(0.005f, 0f, 0f), Vec3f.Zero };
            h.StepFrame(true, false, hasCandidate: true, frameLocalDeltas: delta, blendShapeChanged: true);
            bool restBlendWithContact =
                h.State.HasClone && h.Clone != null &&
                h.State.WorkUploads == 1 && h.State.Phase == DeformDisplayPhase.Active &&
                Math.Abs((h.DisplayedVertices[0].X - h.OrigVertices[0].X) - 0.005f) <= 1e-6f;

            Ae("ae3-rest-blendshape-no-contact-vs-contact", restBlendNoContact && restBlendZeroFinal && restBlendWithContact);
            h.ReleasePublication();
        }

        // 8) Settled BlendShape change, Tangent ON->OFF (prev dirty 1 restore then settle)->ON, failed upload keeps TangentUploaded, dirty retention across Rest, no-tangent mesh
        {
            // 8a: Settled BlendShape change uploads once then settles
            var h = new RecordingDeformDisplayHarness(2, hasTangents: true);
            var delta0 = new[] { new Vec3f(0.008f, 0f, 0f), Vec3f.Zero };
            h.StepFrame(true, false, true, delta0, wantTangents: true);
            h.StepFrame(true, false, true, delta0, wantTangents: true); // Settled
            bool settledStart = h.State.Phase == DeformDisplayPhase.Settled && h.State.WorkUploads == 1 && h.State.TangentUploaded;

            h.StepFrame(true, false, true, delta0, wantTangents: true, blendShapeChanged: true);
            bool blendForcedOnce = h.State.WorkUploads == 2 && h.State.Phase == DeformDisplayPhase.Active && !h.State.ForceUploadOnce;
            h.StepFrame(true, false, true, delta0, wantTangents: true, blendShapeChanged: false);
            bool blendResettled = h.State.WorkUploads == 2 && h.State.Phase == DeformDisplayPhase.Settled;

            // 8b: Settled Tangent ON -> OFF restores previous dirty tangent to original & uploads once, then settles
            int tanBeforeOff = h.TangentUploadCalls;
            h.StepFrame(true, false, true, delta0, wantTangents: false);
            bool tangentOffOnce =
                h.State.WorkUploads == 3 &&
                h.TangentUploadCalls == tanBeforeOff + 1 &&
                !h.State.TangentUploaded &&
                Math.Abs(h.DisplayedTangents[0] - h.OrigTangents[0]) <= 1e-6f &&
                Math.Abs(h.DisplayedTangents[1] - h.OrigTangents[1]) <= 1e-6f;

            h.StepFrame(true, false, true, delta0, wantTangents: false);
            bool tangentOffSettled =
                h.State.WorkUploads == 3 &&
                h.TangentUploadCalls == tanBeforeOff + 1 &&
                h.State.Phase == DeformDisplayPhase.Settled;

            // 8c: Tangent OFF -> ON uploads rotated tangents once, then settles
            h.StepFrame(true, false, true, delta0, wantTangents: true);
            bool tangentOnOnce =
                h.State.WorkUploads == 4 &&
                h.TangentUploadCalls == tanBeforeOff + 2 &&
                h.State.TangentUploaded &&
                Math.Abs(h.DisplayedTangents[0] - 2.5f) <= 1e-6f;
            h.StepFrame(true, false, true, delta0, wantTangents: true);
            bool tangentOnSettled = h.State.WorkUploads == 4 && h.State.Phase == DeformDisplayPhase.Settled;

            // 8d: Dirty vertex list retained across Rest -> next deformation on vertex 1 clears stale vertex 0
            h.StepFrame(true, true, false, null, wantTangents: true); // Rest via UploadOriginalMesh
            bool dirtyRetainedAcrossRest = h.State.DirtyVertsPendingRestore && h.State.Phase == DeformDisplayPhase.Rest;
            var delta1 = new[] { Vec3f.Zero, new Vec3f(0.006f, 0f, 0f) };
            h.StepFrame(true, false, true, delta1, wantTangents: false);
            bool vertex0RestoredCleanly =
                Math.Abs(h.DisplayedVertices[0].X - h.OrigVertices[0].X) <= 1e-6f &&
                Math.Abs(h.DisplayedTangents[0] - h.OrigTangents[0]) <= 1e-6f &&
                Math.Abs((h.DisplayedVertices[1].X - h.OrigVertices[1].X) - 0.006f) <= 1e-6f;
            h.ReleasePublication();

            // 8e: Failed upload during ON->OFF keeps old TangentUploaded until upload succeeds
            var hf = new RecordingDeformDisplayHarness(2, hasTangents: true);
            hf.StepFrame(true, false, true, delta0, wantTangents: true);
            hf.StepFrame(true, false, true, delta0, wantTangents: true);
            hf.FailOwnershipBeforeWorkUpload = true;
            hf.StepFrame(true, false, true, delta0, wantTangents: false);
            bool failedUploadKeptOldTangent =
                hf.ObservedTangentUploadedBeforeFailedUpload &&
                hf.State.Phase == DeformDisplayPhase.Suspended &&
                hf.ExternalMeshWriteCalls == 0;

            // 8f: Mesh WITHOUT tangents -> toggling wantTangents ON/OFF never forces uploads
            var hnt = new RecordingDeformDisplayHarness(2, hasTangents: false);
            hnt.StepFrame(true, false, true, delta0, wantTangents: false);
            hnt.StepFrame(true, false, true, delta0, wantTangents: false); // Settled
            long worksBeforeToggle = hnt.State.WorkUploads;
            hnt.StepFrame(true, false, true, delta0, wantTangents: true);
            hnt.StepFrame(true, false, true, delta0, wantTangents: false);
            hnt.StepFrame(true, false, true, delta0, wantTangents: true);
            bool noTangentMeshZeroToggleUploads =
                hnt.State.WorkUploads == worksBeforeToggle &&
                hnt.TangentUploadCalls == 0 &&
                hnt.State.Phase == DeformDisplayPhase.Settled &&
                !hnt.State.TangentUploaded;
            hnt.ReleasePublication();

            Ae("ae3-settled-blendshape-tangent-on-off-on-dirty-and-no-tangent",
                settledStart && blendForcedOnce && blendResettled &&
                tangentOffOnce && tangentOffSettled && tangentOnOnce && tangentOnSettled &&
                dirtyRetainedAcrossRest && vertex0RestoredCleanly &&
                failedUploadKeptOldTangent && noTangentMeshZeroToggleUploads);
            SkirtMeshCloneLease.PurgeRetiredClonesIfSafe("ae3");
        }

        // 9) Grab release, 60F static post-upload 0 extra uploads, stats consistency, and section (i) non-regression
        {
            var h = new RecordingDeformDisplayHarness(2, hasTangents: false);
            var grabDelta = new[] { new Vec3f(0.008f, 0f, 0f), Vec3f.Zero };
            h.StepFrame(true, false, true, grabDelta, fallbackCount: 2);
            h.StepFrame(true, false, true, grabDelta, fallbackCount: 2); // Settled

            // Grab cleared with slight sub-threshold shift -> ForceUploadOnce ensures 1 refresh
            h.State.NoteGrabCleared();
            var postGrabDelta = new[] { new Vec3f(0.00802f, 0f, 0f), Vec3f.Zero };
            h.StepFrame(true, false, true, postGrabDelta, fallbackCount: 0);
            bool grabReleaseRefreshed =
                h.State.WorkUploads == 2 &&
                !h.State.ForceUploadOnce &&
                h.State.Phase == DeformDisplayPhase.Active &&
                h.InverseFallbackCount == 0 &&
                Math.Abs((h.DisplayedVertices[0].X - h.OrigVertices[0].X) - 0.00802f) <= 1e-6f;

            // 60F static hold after initial/grab upload -> 0 extra uploads
            for (int f = 0; f < 60; f++)
            {
                h.StepFrame(true, false, true, postGrabDelta);
            }
            bool static60ZeroExtra =
                h.State.WorkUploads == 2 &&
                h.State.Phase == DeformDisplayPhase.Settled;

            // Grab release to 0 -> 1 OriginalUpload, all stats zeroed
            h.State.NoteGrabCleared();
            h.StepFrame(true, false, hasCandidate: true, frameLocalDeltas: null);
            bool grabToRestOk =
                h.State.OriginalUploads == 1 &&
                h.State.Phase == DeformDisplayPhase.Rest &&
                h.MaxLocalOffsetMm == 0f && h.MaxWorldOffsetMm == 0f &&
                h.InverseFallbackCount == 0 && h.ActiveVertexCount == 0;

            // Section (i) ShouldSkipUpload compatibility non-regression
            var local = new[] { new Vec3f(0.02f, 0f, 0f), new Vec3f(0f, -0.01f, 0f) };
            var uploaded = new[] { new Vec3f(0.02f - 4e-5f, 0f, 0f), new Vec3f(0f, -0.01f, 0f) };
            bool compatSkipBelow = SkirtSurfaceSolver.ShouldSkipUpload(local, uploaded, 2, Ae3SettleSkipThreshold);
            local[0] = new Vec3f(0.02f + 6e-5f, 0f, 0f);
            uploaded[0] = new Vec3f(0.02f, 0f, 0f);
            bool compatNoSkipAbove = !SkirtSurfaceSolver.ShouldSkipUpload(local, uploaded, 2, Ae3SettleSkipThreshold);

            Ae("ae3-grab-release-60f-static-stats-and-compat-i",
                grabReleaseRefreshed && static60ZeroExtra && grabToRestOk &&
                compatSkipBelow && compatNoSkipAbove);
            h.ReleasePublication();
        }
    }
}
