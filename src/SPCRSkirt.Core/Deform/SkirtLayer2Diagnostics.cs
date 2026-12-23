using System;
using SPCRSkirt.Core;

namespace SPCRSkirt.Deform
{
    public enum Layer2AvailabilityState
    {
        Disabled = 0,
        Undetermined = 1,
        ConfirmedZero = 2,
        Operational = 3
    }

    public struct OuterPusherResolution
    {
        public Layer2AvailabilityState Availability;
        public int OperationalDeformerCount;
        public bool EffectiveLayer2Enabled;
        public bool HasOperationalDeformer;
        public bool EffectiveUseHandArmOuterPusher;
        public bool FallbackToLayer1;
    }

    public enum OtherCharacterSupplyMode
    {
        None = 0,
        SharedPool = 1,
        VanillaDynamicBone = 2
    }

    public struct PoolGeometryFreshnessKey : IEquatable<PoolGeometryFreshnessKey>
    {
        public int FrameCount;
        public int InitGeneration;
        public int FitGeneration;

        public PoolGeometryFreshnessKey(int frameCount, int initGeneration, int fitGeneration)
        {
            FrameCount = frameCount;
            InitGeneration = initGeneration;
            FitGeneration = fitGeneration;
        }

        public static PoolGeometryFreshnessKey Invalid
        {
            get { return new PoolGeometryFreshnessKey(-1, 0, 0); }
        }

        public bool IsFreshFor(int currentFrame, int currentInitGeneration, int currentFitGeneration)
        {
            return currentFrame >= 0
                && currentInitGeneration > 0
                && currentFitGeneration > 0
                && FrameCount == currentFrame
                && InitGeneration == currentInitGeneration
                && FitGeneration == currentFitGeneration;
        }

        public bool Equals(PoolGeometryFreshnessKey other)
        {
            return FrameCount == other.FrameCount
                && InitGeneration == other.InitGeneration
                && FitGeneration == other.FitGeneration;
        }

        public override bool Equals(object obj)
        {
            return obj is PoolGeometryFreshnessKey && Equals((PoolGeometryFreshnessKey)obj);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = FrameCount;
                hash = (hash * 397) ^ InitGeneration;
                hash = (hash * 397) ^ FitGeneration;
                return hash;
            }
        }
    }

    /// <summary>
    /// Pure C# core logic for Layer 2 operational readiness, L1 hand/arm outer-pusher fallback,
    /// initial Settle gating, and cross-character limb collider supply resolution (Task 1B-5).
    /// Zero Unity dependencies and zero steady-state heap allocations.
    /// </summary>
    public static class SkirtLayer2Diagnostics
    {
        public const BodyColliderPartMask SharedLimbNormalParts =
            BodyColliderPartMask.ThighL |
            BodyColliderPartMask.ThighR |
            BodyColliderPartMask.CalfL |
            BodyColliderPartMask.CalfR;

        public const BodyColliderPartMask SharedLimbOuterParts =
            BodyColliderPartMask.OuterPusherParts;

        public const BodyColliderPartMask SharedLimbAllParts =
            SharedLimbNormalParts | SharedLimbOuterParts;

        public const int MaxSharedLimbColliderCount = 8;
        public const float SharedLimbCollisionScale = 1.0f;

        /// <summary>
        /// Unified operational predicate matching <c>SkirtMeshDeformer.Step</c> execution gates
        /// plus active manager registration, held publication-series reservation slot, and alive used bones.
        /// </summary>
        public static bool IsDeformerOperational(
            bool effectiveLayer2Enabled,
            bool isRegistered,
            bool hasActiveReservation,
            bool isValid,
            bool isPaused,
            DeformDisplayPhase phase,
            bool smrAlive,
            bool smrEnabled,
            bool smrActiveInHierarchy,
            bool characterNullOrVisible,
            bool hasAllUsedBonesAlive)
        {
            return effectiveLayer2Enabled
                && isRegistered
                && hasActiveReservation
                && isValid
                && !isPaused
                && phase != DeformDisplayPhase.Suspended
                && phase != DeformDisplayPhase.Invalid
                && smrAlive
                && smrEnabled
                && smrActiveInHierarchy
                && characterNullOrVisible
                && hasAllUsedBonesAlive;
        }

        /// <summary>
        /// Diagnostic-only reason classifier for non-operational deformers (not called on steady-state hot path).
        /// </summary>
        public static string DescribeNonOperationalReason(
            bool effectiveLayer2Enabled,
            bool isRegistered,
            bool hasActiveReservation,
            bool isValid,
            bool isPaused,
            DeformDisplayPhase phase,
            bool smrAlive,
            bool smrEnabled,
            bool smrActiveInHierarchy,
            bool characterNullOrVisible,
            bool hasAllUsedBonesAlive,
            string suspendReason)
        {
            if (!effectiveLayer2Enabled) return "effective-l2-off";
            if (!isRegistered) return "unregistered";
            if (!hasActiveReservation)
            {
                if (!string.IsNullOrEmpty(suspendReason)) return suspendReason;
                return "no-reservation";
            }
            if (!isValid || phase == DeformDisplayPhase.Suspended)
            {
                return !string.IsNullOrEmpty(suspendReason) ? suspendReason : "suspended";
            }
            if (phase == DeformDisplayPhase.Invalid) return "invalid";
            if (isPaused) return "paused";
            if (!smrAlive) return "smr-destroyed";
            if (!smrEnabled) return "smr-disabled";
            if (!smrActiveInHierarchy) return "smr-inactive";
            if (!characterNullOrVisible) return "chara-hidden";
            if (!hasAllUsedBonesAlive) return "missing-used-bone";
            return string.Empty;
        }

        /// <summary>
        /// Resolves L2 availability (separating Disabled, Undetermined, ConfirmedZero, and Operational)
        /// and effective hand/arm outer-pusher ownership (L2 wins on mix; falls back to L1 only when
        /// operational L2 count is 0).
        /// </summary>
        public static OuterPusherResolution ResolveOuterPusher(
            bool globalEnableSurfaceDeform,
            bool groupEnableSurfaceDeform,
            bool configuredUseHandArmOuterPusher,
            bool builtForCurrentConfig,
            int operationalDeformerCount)
        {
            bool effectiveL2 = globalEnableSurfaceDeform && groupEnableSurfaceDeform;
            var result = new OuterPusherResolution();
            result.EffectiveLayer2Enabled = effectiveL2;

            if (!effectiveL2)
            {
                result.Availability = Layer2AvailabilityState.Disabled;
                result.OperationalDeformerCount = 0;
                result.HasOperationalDeformer = false;
                result.EffectiveUseHandArmOuterPusher = false;
                result.FallbackToLayer1 = false;
                return result;
            }

            if (!builtForCurrentConfig)
            {
                result.Availability = Layer2AvailabilityState.Undetermined;
                result.OperationalDeformerCount = 0;
                result.HasOperationalDeformer = false;
                result.EffectiveUseHandArmOuterPusher = false;
                result.FallbackToLayer1 = false;
                return result;
            }

            int count = operationalDeformerCount > 0 ? operationalDeformerCount : 0;
            result.OperationalDeformerCount = count;
            if (count > 0)
            {
                result.Availability = Layer2AvailabilityState.Operational;
                result.HasOperationalDeformer = true;
                result.EffectiveUseHandArmOuterPusher = configuredUseHandArmOuterPusher;
                result.FallbackToLayer1 = false;
                return result;
            }

            result.Availability = Layer2AvailabilityState.ConfirmedZero;
            result.HasOperationalDeformer = false;
            result.EffectiveUseHandArmOuterPusher = false;
            result.FallbackToLayer1 = configuredUseHandArmOuterPusher;
            return result;
        }

        public static bool ShouldRunInitialSettle(
            bool buildSucceeded,
            bool isTornDown,
            bool isFkActive,
            bool isPausedForFk,
            bool effectiveAutoSettleOnInit)
        {
            return buildSucceeded
                && !isTornDown
                && !isFkActive
                && !isPausedForFk
                && effectiveAutoSettleOnInit;
        }

        /// <summary>
        /// Collapses post-registration SettleGeneration delta (including post-registration Initial Settle)
        /// and explicit ForceResetResidual into a single per-step reset flag.
        /// </summary>
        public static bool ConsumeSettleAndForceReset(
            ref bool forceResetResidual,
            ref int lastObservedSettleGeneration,
            bool hasController,
            int currentSettleGeneration)
        {
            bool reset = forceResetResidual;
            forceResetResidual = false;
            if (hasController && currentSettleGeneration != lastObservedSettleGeneration)
            {
                lastObservedSettleGeneration = currentSettleGeneration;
                reset = true;
            }
            return reset;
        }

        /// <summary>
        /// Strict 3-way classification for cross-character limb supply:
        /// 1. Alive + visible + SPCR enabled + built active runtime + initialized alive pool -> SharedPool
        /// 2. Alive + visible + (SPCR OFF or awaiting build / 0 instances, even if leftover pool exists) -> VanillaDynamicBone
        /// 3. Destroyed/null or hidden -> None
        /// </summary>
        public static OtherCharacterSupplyMode ResolveOtherCharacterSupplyMode(
            bool characterAlive,
            bool characterVisible,
            bool isSpcrEnabled,
            bool hasBuiltRuntime,
            bool hasInitializedPool)
        {
            if (!characterAlive || !characterVisible)
            {
                return OtherCharacterSupplyMode.None;
            }

            if (isSpcrEnabled && hasBuiltRuntime && hasInitializedPool)
            {
                return OtherCharacterSupplyMode.SharedPool;
            }

            return OtherCharacterSupplyMode.VanillaDynamicBone;
        }

        /// <summary>
        /// Determines whether a supplier mode or pool-init transition requires immediate vanilla DB rescan
        /// (<c>_studioScanCountdown = 0</c>) prior to scanning/filtering.
        /// </summary>
        public static bool RequiresDbRescanOnSupplyTransition(
            OtherCharacterSupplyMode previousMode,
            OtherCharacterSupplyMode currentMode,
            int previousPoolInitGeneration,
            int currentPoolInitGeneration)
        {
            if (currentMode == OtherCharacterSupplyMode.VanillaDynamicBone &&
                previousMode != OtherCharacterSupplyMode.VanillaDynamicBone)
            {
                return true;
            }

            if (currentMode == OtherCharacterSupplyMode.SharedPool &&
                (previousMode != OtherCharacterSupplyMode.SharedPool ||
                 previousPoolInitGeneration != currentPoolInitGeneration))
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// Determines whether an on-demand <c>TickGeometry</c> should execute for a SharedPool supplier
        /// (e.g. while the supplier is paused in Studio Skirt FK). Suppresses duplicate ticks in the same
        /// frame for the same <c>(InitGeneration, FitGeneration)</c>, while treating <c>RefitInPlace</c>
        /// (<c>FitGeneration</c> bump) or pool re-init (<c>InitGeneration</c> bump) as a distinct version.
        /// </summary>
        public static bool ShouldTickSupplierPoolOnDemand(
            OtherCharacterSupplyMode supplyMode,
            bool hasAliveDistinctExternalConsumer,
            PoolGeometryFreshnessKey lastTickKey,
            int currentFrame,
            int currentInitGeneration,
            int currentFitGeneration)
        {
            if (supplyMode != OtherCharacterSupplyMode.SharedPool || !hasAliveDistinctExternalConsumer)
            {
                return false;
            }

            if (currentFrame < 0 || currentInitGeneration <= 0 || currentFitGeneration <= 0)
            {
                return false;
            }

            return !lastTickKey.IsFreshFor(currentFrame, currentInitGeneration, currentFitGeneration);
        }

        /// <summary>
        /// Classifies a pool entry for <c>SharedLimbColliders</c>:
        /// L/R Thigh &amp; Calf -> normal pushout (<c>isOuterPusher = false</c>);
        /// L/R Forearm &amp; Hand -> outer pusher (<c>isOuterPusher = true</c>);
        /// independent of per-group <c>ColliderMask</c>, <c>EnableSurfaceDeform</c>, and <c>_CollisionScale</c>.
        /// </summary>
        public static bool TryClassifySharedLimbPart(
            BodyColliderPartMask part,
            BodyColliderPartMask disabledParts,
            bool usable,
            bool hostBoneActive,
            out bool isOuterPusher)
        {
            isOuterPusher = false;
            if (!usable || !hostBoneActive)
            {
                return false;
            }

            if ((part & disabledParts) != 0)
            {
                return false;
            }

            if ((part & SharedLimbOuterParts) != 0)
            {
                isOuterPusher = true;
                return true;
            }

            if ((part & SharedLimbNormalParts) != 0)
            {
                isOuterPusher = false;
                return true;
            }

            return false;
        }
    }
}
