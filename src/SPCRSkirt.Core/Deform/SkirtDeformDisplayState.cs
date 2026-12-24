using System;

namespace SPCRSkirt.Deform
{
    public enum DeformDisplayPhase
    {
        Rest = 0,
        Active = 1,
        Settled = 2,
        Suspended = 3,
        Invalid = 4
    }

    public enum StepGateOutcome
    {
        Proceed = 0,
        ProceedAfterPendingReset = 1,
        ReturnInvalidOrSuspended = 2,
        ReturnPaused = 3,
        ReturnHidden = 4
    }

    public enum FinalizeOutcome
    {
        ResetToRest = 0,
        SettledSkip = 1,
        UploadedActive = 2,
        Suspended = 3
    }

    public enum BoundsWriteDecision
    {
        None = 0,
        DiscardOwnership = 1,
        MarkForeign = 2,
        WriteOriginal = 3,
        WriteExpanded = 4
    }

    /// <summary>
    /// Shared execution contract driven by <see cref="SkirtDeformDisplayState"/>.
    /// Implemented directly by <c>SkirtMeshDeformer</c> (zero GC) and by offline recording adapters.
    /// </summary>
    public interface ISkirtDeformDisplayHost
    {
        bool HasDisplayOwnership();
        bool VerifyOwnershipStrict();
        bool HasOwnedBounds { get; }
        bool EnsureClonePublished();
        bool UploadOriginalMesh();
        bool PrepareAndUploadWork(bool computeTangents, bool uploadTangents);
        bool SwapToOriginalMesh();
        bool SwapToCloneMesh();
        void RestoreBoundsIfOwned();
        void UpdateBoundsIfOwned();
        void ClearResidualArray();
        void ClearAllDeltaArrays();
        void ClearGrabInputs();
        void CommitUploadedDeltasAndStats();
        void ResetStatsForRest();
        void OnSuspendReleasePublication();
    }

    /// <summary>
    /// Pure C# 3-axis display/upload/ownership state machine for Layer 2 mesh deformation (Task 1B-3).
    /// Separates:
    /// 1) Internal residual (<see cref="HasResidual"/>),
    /// 2) Last uploaded clone content (<see cref="MeshHasNonZeroUpload"/>, <see cref="TangentUploaded"/>,
    ///    <see cref="PendingDisplayReset"/>, <see cref="DirtyVertsPendingRestore"/>, <see cref="ForceUploadOnce"/>),
    /// 3) Display/ownership/pause lifecycle (<see cref="IsValid"/>, <see cref="Phase"/>, <see cref="IsPaused"/>,
    ///    <see cref="HasClone"/>, <see cref="DisplayingClone"/>, <see cref="DisplayGeneration"/>).
    /// </summary>
    public sealed class SkirtDeformDisplayState
    {
        // Axis 1: Internal residual
        public bool HasResidual { get; private set; }

        // Axis 2: Last uploaded mesh content & pending work state
        public bool MeshHasNonZeroUpload { get; private set; }
        public bool TangentUploaded { get; private set; }
        public bool PendingDisplayReset { get; private set; }
        public bool DirtyVertsPendingRestore { get; private set; }
        public bool ForceUploadOnce { get; private set; }

        // Axis 3: Display, ownership, and pause lifecycle
        public bool IsValid { get; private set; }
        public DeformDisplayPhase Phase { get; private set; }
        public bool IsPaused { get; private set; }
        public bool HasClone { get; private set; }
        public bool DisplayingClone { get; private set; }
        public int DisplayGeneration { get; private set; }

        // Transfer counters
        public long WorkUploads { get; private set; }
        public long OriginalUploads { get; private set; }
        public long SettleSkips { get; private set; }
        public long RestSkips { get; private set; }

        public SkirtDeformDisplayState()
        {
            Phase = DeformDisplayPhase.Invalid;
        }

        public void InitializeReady()
        {
            HasResidual = false;
            MeshHasNonZeroUpload = false;
            TangentUploaded = false;
            PendingDisplayReset = false;
            DirtyVertsPendingRestore = false;
            ForceUploadOnce = false;

            IsValid = true;
            Phase = DeformDisplayPhase.Rest;
            IsPaused = false;
            HasClone = false;
            DisplayingClone = false;
            DisplayGeneration = 0;

            WorkUploads = 0;
            OriginalUploads = 0;
            SettleSkips = 0;
            RestSkips = 0;
        }

        public void MarkDisposed()
        {
            HasResidual = false;
            MeshHasNonZeroUpload = false;
            TangentUploaded = false;
            PendingDisplayReset = false;
            DirtyVertsPendingRestore = false;
            ForceUploadOnce = false;

            IsValid = false;
            Phase = DeformDisplayPhase.Invalid;
            IsPaused = false;
            HasClone = false;
            DisplayingClone = false;
        }

        /// <summary>
        /// Marks publication released/revoked without re-entering the host release hook.
        /// Never returns to Rest until a fresh <see cref="InitializeReady"/> succeeds.
        /// </summary>
        public void MarkPublicationReleased()
        {
            HasResidual = false;
            MeshHasNonZeroUpload = false;
            TangentUploaded = false;
            PendingDisplayReset = false;
            ForceUploadOnce = false;
            DirtyVertsPendingRestore = false;

            IsValid = false;
            Phase = DeformDisplayPhase.Suspended;
            IsPaused = false;
            HasClone = false;
            DisplayingClone = false;
        }

        public void MarkSuspended(ISkirtDeformDisplayHost host)
        {
            bool alreadySuspended = !IsValid && Phase == DeformDisplayPhase.Suspended;
            MarkPublicationReleased();
            if (!alreadySuspended && host != null)
            {
                host.OnSuspendReleasePublication();
            }
        }

        public void NoteBlendShapeChanged()
        {
            // During Rest (!MeshHasNonZeroUpload), contact re-evaluation runs normally without
            // forcing an upload; any non-zero contact is already prevented from settle-skipping.
            if (MeshHasNonZeroUpload)
            {
                ForceUploadOnce = true;
            }
        }

        public void NoteGrabCleared()
        {
            if (MeshHasNonZeroUpload)
            {
                ForceUploadOnce = true;
            }
        }

        public void NoteWorkArraysRestored()
        {
            DirtyVertsPendingRestore = false;
        }

        public bool CanSettleSkip(
            bool hasTangents,
            bool wantTangents,
            Vec3f[] localDelta,
            Vec3f[] uploadedLocalDelta,
            int groupCount,
            float settleSkipThreshold)
        {
            if (!HasClone || !MeshHasNonZeroUpload || ForceUploadOnce)
                return false;
            if (hasTangents && wantTangents != TangentUploaded)
                return false;
            return SkirtSurfaceSolver.ShouldSkipUpload(
                localDelta, uploadedLocalDelta, groupCount, settleSkipThreshold);
        }

        /// <summary>
        /// Step entry gate: always enforces ownership check first (including while hidden/paused),
        /// retains <see cref="PendingDisplayReset"/> on hidden forceResetResidual, and executes
        /// deferred display restoration upon re-show after ownership verification.
        /// </summary>
        public StepGateOutcome BeginStep(ISkirtDeformDisplayHost host, bool visible, bool forceResetResidual)
        {
            if (!IsValid || Phase == DeformDisplayPhase.Suspended || Phase == DeformDisplayPhase.Invalid)
                return StepGateOutcome.ReturnInvalidOrSuspended;

            if (host == null || !host.HasDisplayOwnership())
            {
                MarkSuspended(host);
                return StepGateOutcome.ReturnInvalidOrSuspended;
            }

            if (IsPaused)
            {
                if (forceResetResidual && HasResidual)
                {
                    host.ClearResidualArray();
                    HasResidual = false;
                }
                return StepGateOutcome.ReturnPaused;
            }

            if (!visible)
            {
                if (forceResetResidual)
                {
                    if (HasResidual)
                    {
                        host.ClearResidualArray();
                        HasResidual = false;
                    }
                    if (MeshHasNonZeroUpload || host.HasOwnedBounds || Phase != DeformDisplayPhase.Rest)
                    {
                        PendingDisplayReset = true;
                    }
                }
                return StepGateOutcome.ReturnHidden;
            }

            if (forceResetResidual && HasResidual)
            {
                host.ClearResidualArray();
                HasResidual = false;
            }

            if (PendingDisplayReset)
            {
                if (!ResetDisplayToOriginalIfNeeded(host, false))
                    return StepGateOutcome.ReturnInvalidOrSuspended;
                return StepGateOutcome.ProceedAfterPendingReset;
            }

            return StepGateOutcome.Proceed;
        }

        /// <summary>
        /// Single unified display-restoration helper for:
        /// - Step() early rest (activeCount == 0 &amp;&amp; !HasResidual),
        /// - FinalizeUpload() zero deformation (finalCount == 0),
        /// - SetPaused(true),
        /// - Re-show after hidden forceResetResidual (PendingDisplayReset).
        /// </summary>
        public bool ResetDisplayToOriginalIfNeeded(ISkirtDeformDisplayHost host, bool countRestSkipWhenAlreadyClean)
        {
            if (!IsValid || Phase == DeformDisplayPhase.Suspended || Phase == DeformDisplayPhase.Invalid)
                return false;

            if (host == null || !host.HasDisplayOwnership())
            {
                MarkSuspended(host);
                return false;
            }

            // Continued clean Rest: 0 uploads, 0 bounds writes, 0 array clears.
            if (Phase == DeformDisplayPhase.Rest &&
                !MeshHasNonZeroUpload &&
                !PendingDisplayReset &&
                !HasResidual &&
                !host.HasOwnedBounds)
            {
                ForceUploadOnce = false;
                host.ResetStatsForRest();
                if (countRestSkipWhenAlreadyClean)
                {
                    RestSkips++;
                    SkirtLayer2Diagnostics.Recorder.Count(Layer2Counter.RestSkips);
                }
                return true;
            }

            if (HasClone && MeshHasNonZeroUpload)
            {
                if (!host.HasDisplayOwnership())
                {
                    MarkSuspended(host);
                    return false;
                }
                if (!host.UploadOriginalMesh())
                {
                    MarkSuspended(host);
                    return false;
                }
                OriginalUploads++;
                SkirtLayer2Diagnostics.Recorder.Count(Layer2Counter.OriginalUploads);
            }

            MeshHasNonZeroUpload = false;
            TangentUploaded = false;
            PendingDisplayReset = false;
            ForceUploadOnce = false;
            HasResidual = false;
            // DirtyVertsPendingRestore is intentionally preserved until the work arrays
            // themselves are restored to original on the next ExpandToVertices pass.

            if (host.HasOwnedBounds)
            {
                if (!host.HasDisplayOwnership())
                {
                    MarkSuspended(host);
                    return false;
                }
                host.RestoreBoundsIfOwned();
            }

            host.ClearAllDeltaArrays();
            host.ResetStatsForRest();
            Phase = DeformDisplayPhase.Rest;
            return true;
        }

        public FinalizeOutcome EvaluateFinalize(
            ISkirtDeformDisplayHost host,
            int finalCount,
            bool hasTangents,
            bool wantTangents,
            Vec3f[] localDelta,
            Vec3f[] uploadedLocalDelta,
            int groupCount,
            float settleSkipThreshold,
            bool countRestSkipWhenAlreadyClean)
        {
            if (!IsValid || Phase == DeformDisplayPhase.Suspended || Phase == DeformDisplayPhase.Invalid)
                return FinalizeOutcome.Suspended;

            if (host == null || !host.HasDisplayOwnership())
            {
                MarkSuspended(host);
                return FinalizeOutcome.Suspended;
            }

            HasResidual = finalCount > 0;

            if (finalCount <= 0)
            {
                if (!ResetDisplayToOriginalIfNeeded(host, countRestSkipWhenAlreadyClean))
                    return FinalizeOutcome.Suspended;
                return FinalizeOutcome.ResetToRest;
            }

            if (CanSettleSkip(hasTangents, wantTangents, localDelta, uploadedLocalDelta, groupCount, settleSkipThreshold))
            {
                SettleSkips++;
                SkirtLayer2Diagnostics.Recorder.Count(Layer2Counter.SettleSkips);
                Phase = DeformDisplayPhase.Settled;
                return FinalizeOutcome.SettledSkip;
            }

            if (!HasClone)
            {
                if (!host.EnsureClonePublished())
                {
                    MarkSuspended(host);
                    return FinalizeOutcome.Suspended;
                }
                HasClone = true;
                DisplayingClone = true;
                DisplayGeneration++;
                MeshHasNonZeroUpload = false;
                TangentUploaded = false;
            }

            if (!host.HasDisplayOwnership())
            {
                MarkSuspended(host);
                return FinalizeOutcome.Suspended;
            }

            bool computeTangents = hasTangents && wantTangents;
            bool uploadTangents = hasTangents && (wantTangents || TangentUploaded);
            if (!host.PrepareAndUploadWork(computeTangents, uploadTangents))
            {
                MarkSuspended(host);
                return FinalizeOutcome.Suspended;
            }

            // Commit upload history & tangent/force flags ONLY after upload succeeded.
            MeshHasNonZeroUpload = true;
            TangentUploaded = computeTangents;
            ForceUploadOnce = false;
            DirtyVertsPendingRestore = true;
            WorkUploads++;
            SkirtLayer2Diagnostics.Recorder.Count(Layer2Counter.WorkUploads);
            Phase = DeformDisplayPhase.Active;

            host.CommitUploadedDeltasAndStats();
            if (!host.HasDisplayOwnership())
            {
                MarkSuspended(host);
                return FinalizeOutcome.Suspended;
            }
            host.UpdateBoundsIfOwned();
            return FinalizeOutcome.UploadedActive;
        }

        public void SetPaused(ISkirtDeformDisplayHost host, bool paused)
        {
            if (!IsValid || Phase == DeformDisplayPhase.Suspended || Phase == DeformDisplayPhase.Invalid)
                return;

            if (host == null || !host.VerifyOwnershipStrict())
            {
                MarkSuspended(host);
                return;
            }

            if (paused)
            {
                if (IsPaused) return;

                host.ClearGrabInputs();
                if (!ResetDisplayToOriginalIfNeeded(host, false))
                    return;

                if (DisplayingClone)
                {
                    if (!host.SwapToOriginalMesh())
                    {
                        MarkSuspended(host);
                        return;
                    }
                    DisplayingClone = false;
                }
                IsPaused = true;
            }
            else
            {
                // Resume is strictly limited to paused -> active-display transition while valid and not suspended.
                if (!IsPaused) return;

                if (HasClone && !DisplayingClone)
                {
                    if (!host.SwapToCloneMesh())
                    {
                        MarkSuspended(host);
                        return;
                    }
                    DisplayingClone = true;
                }
                IsPaused = false;
            }
        }

        /// <summary>
        /// Pure bounds-restore decision enforcing display ownership BEFORE comparing external bounds values.
        /// </summary>
        public static BoundsWriteDecision EvaluateBoundsRestore(
            bool hasDisplayOwnership,
            bool boundsOwned,
            bool boundsForeign,
            bool matchesWrittenBounds)
        {
            if (!boundsOwned || boundsForeign)
                return BoundsWriteDecision.None;
            if (!hasDisplayOwnership)
                return BoundsWriteDecision.DiscardOwnership;
            if (!matchesWrittenBounds)
                return BoundsWriteDecision.MarkForeign;
            return BoundsWriteDecision.WriteOriginal;
        }

        /// <summary>
        /// Pure bounds-update decision enforcing display ownership BEFORE inspecting or writing bounds.
        /// </summary>
        public static BoundsWriteDecision EvaluateBoundsUpdate(
            bool hasDisplayOwnership,
            bool boundsOwned,
            bool boundsForeign,
            bool matchesWrittenBounds,
            bool matchesOriginalBounds)
        {
            if (boundsForeign)
                return BoundsWriteDecision.None;
            if (!hasDisplayOwnership)
                return BoundsWriteDecision.DiscardOwnership;
            if (boundsOwned)
                return matchesWrittenBounds ? BoundsWriteDecision.WriteExpanded : BoundsWriteDecision.MarkForeign;
            return matchesOriginalBounds ? BoundsWriteDecision.WriteExpanded : BoundsWriteDecision.MarkForeign;
        }
    }
}
