using System;
using System.Collections.Generic;
using SPCRSkirt.Config;
using SPCRSkirt.Core;

internal static partial class Program
{
    private static void TestFkLifecycleAd5()
    {
        Ad5.StudioBothHooksAndSameValueNotifications();
        Ad5.InitialDeferSyncAsyncNoNotificationAndRestDeltaReset();
        Ad5.ParentHierarchyInactiveDeferAndCancel();
        Ad5.FkInPlaceDeferralAndSixStepSingleReconnectR07();
        Ad5.FkHideShowFullBuildSeparationAndB5ImmediateReleaseR07();
        Ad5.InvalidPointsAndInitFailureRollbackRetryAndDestroy();
        Ad5.NormalActiveIntentionalReinitVsInactiveNoInit();
        Ad5.RebuildNowWideCatchLogPrefixLog1();
        Ad5.ProtectedDbMixedInStudioSkirtDynamicP101();
        Ad5.AccessoryWaitDuplicateFalseKeepsSingleNewBuildP102();
        Ad5.FkResumeMixedFalseAndExceptionRollbackP104();
        Ad5.FkReleaseBuildZeroesRestDeltaTimeP207();
    }

    private static class Ad5
    {
        private const int BoneGroupHair = 1 << 0;
        private const int BoneGroupNeck = 1 << 1;
        private const int BoneGroupBreast = 1 << 2;
        private const int BoneGroupBody = 1 << 3;
        private const int BoneGroupRightHand = 1 << 4;
        private const int BoneGroupLeftHand = 1 << 5;
        private const int BoneGroupSkirt = 1 << 6;

        private const int KinematicModeNone = 0;
        private const int KinematicModeFk = 1;
        private const int KinematicModeIk = 2;

        private static readonly int[] StudioFkParts =
        {
            BoneGroupHair,
            BoneGroupNeck,
            BoneGroupBreast,
            BoneGroupBody,
            BoneGroupRightHand,
            BoneGroupLeftHand,
            BoneGroupSkirt
        };

        private const int SkirtPartIndex = 6;

        private sealed class SimVanillaDb
        {
            public readonly string Name;
            public bool Enabled;
            public int DisableWriteCount;
            public int EnableWriteCount;
            public int PluginDisableWriteCount;
            public int PluginEnableWriteCount;
            public int StudioDisableWriteCount;
            public int StudioEnableWriteCount;

            public SimVanillaDb(string name, bool enabled = true)
            {
                Name = name;
                Enabled = enabled;
            }

            public void SetEnabled(bool value)
            {
                Record(value, ref DisableWriteCount, ref EnableWriteCount);
            }

            public void SetEnabledFromPlugin(bool value)
            {
                Record(value, ref DisableWriteCount, ref EnableWriteCount);
                Record(value, ref PluginDisableWriteCount, ref PluginEnableWriteCount);
            }

            public void SetEnabledFromStudio(bool value)
            {
                Record(value, ref DisableWriteCount, ref EnableWriteCount);
                Record(value, ref StudioDisableWriteCount, ref StudioEnableWriteCount);
            }

            private void Record(bool value, ref int disable, ref int enable)
            {
                if (value) enable++;
                else disable++;
                Enabled = value;
            }
        }

        private sealed class SimJobManager
        {
            private readonly List<SimDynamicsController> _registered = new List<SimDynamicsController>();
            public int AddCount;
            public int RemoveCount;
            public int DuplicateAddIgnoredCount;
            public int EarlyUpdateTicks;
            public int LateUpdateTicks;

            public int RegisteredCount
            {
                get { return _registered.Count; }
            }

            public void Push(SimDynamicsController ctrl)
            {
                if (ctrl == null) return;
                for (int i = 0; i < _registered.Count; i++)
                {
                    if (ReferenceEquals(_registered[i], ctrl))
                    {
                        DuplicateAddIgnoredCount++;
                        return;
                    }
                }
                _registered.Add(ctrl);
                AddCount++;
            }

            public void Pop(SimDynamicsController ctrl)
            {
                if (ctrl == null) return;
                if (_registered.Remove(ctrl))
                {
                    RemoveCount++;
                }
            }

            public void RunEarlyUpdate()
            {
                bool anyActive = false;
                for (int i = _registered.Count - 1; i >= 0; i--)
                {
                    if (_registered[i].IsActiveAndEnabled) { anyActive = true; break; }
                }
                if (!anyActive) return;

                EarlyUpdateTicks++;
                for (int i = _registered.Count - 1; i >= 0; i--)
                {
                    _registered[i].InitializeBonePose();
                }
            }

            public void RunLateUpdate(float dt)
            {
                bool anyActive = false;
                for (int i = _registered.Count - 1; i >= 0; i--)
                {
                    if (_registered[i].IsActiveAndEnabled) { anyActive = true; break; }
                }
                if (!anyActive) return;

                LateUpdateTicks++;
                for (int i = _registered.Count - 1; i >= 0; i--)
                {
                    _registered[i].StepLateUpdate(dt);
                }
            }
        }

        private sealed class SimDynamicsController
        {
            public readonly string Name;
            public readonly SimJobManager JobManager;
            public SkirtControllerRuntimeState State;

            public bool DeferAutoInitialize = true;
            public bool SynchronousCallbacks = true;
            public bool ParentActive = true;
            public bool GameObjectActiveSelf = false;
            public bool ComponentEnabled = true;

            public bool HasValidPoints = true;
            public bool HasRootTransform = true;
            public bool FailNextJobInitialize = false;

            public bool IsJobInitialized = false;
            public bool AwaitingEarlyUpdate = false;
            public float RestDeltaTime = 0f;
            public int InitialRestDeltaTimeAccumulateCount = 0;
            public float FrameDeltaTime = 1f / 60f;
            public float TimeScale = 1f;
            public float FixedSubStep = 1f / 120f;
            public int MaxSubSteps = 4;

            public bool IsLoopRootPoints = true;
            public bool IsComputeStructuralHorizontal = true;

            public int InitialPoseCaptureCount = 0;
            public bool InitialPoseCaptured = false;
            public int BonePoseWriteCount = 0;
            public int JointConnectionUpdateCount = 0;
            public int RealIntegrationStepCount = 0;
            public int EarlyPoseInitCount = 0;
            public float LastBonePoseMarker = 0f;

            public bool IsActiveInHierarchy
            {
                get { return ParentActive && GameObjectActiveSelf; }
            }

            public bool IsActiveAndEnabled
            {
                get { return IsActiveInHierarchy && ComponentEnabled; }
            }

            public SimDynamicsController(string name, SimJobManager jobManager)
            {
                Name = name;
                JobManager = jobManager;
            }

            private struct RuntimeHost : ISkirtControllerRuntimeHost
            {
                public SimDynamicsController Owner;

                public bool HasValidPointsAndRoot()
                {
                    return Owner.HasValidPoints && Owner.HasRootTransform;
                }

                public void CaptureInitialPointLocalsIfNeeded()
                {
                    if (!Owner.InitialPoseCaptured)
                    {
                        Owner.InitialPoseCaptured = true;
                        Owner.InitialPoseCaptureCount++;
                    }
                }

                public bool IsGameObjectActiveSelf
                {
                    get { return Owner.GameObjectActiveSelf; }
                }

                public bool IsActiveInHierarchy
                {
                    get { return Owner.IsActiveInHierarchy; }
                }

                public bool IsComponentEnabled
                {
                    get { return Owner.ComponentEnabled; }
                }

                public void SetGameObjectActive(bool active)
                {
                    Owner.SetGameObjectActive(active);
                }

                public void SetComponentEnabled(bool enabled)
                {
                    Owner.SetComponentEnabled(enabled);
                }

                public bool TryInitializeJobCore()
                {
                    if (!Owner.HasValidPoints || !Owner.HasRootTransform) return false;
                    // InitializeAll writes initial local pose onto point transforms before capturing rest.
                    Owner.BonePoseWriteCount++;
                    Owner.LastBonePoseMarker = 0f;
                    if (Owner.FailNextJobInitialize)
                    {
                        return false;
                    }
                    Owner.IsJobInitialized = true;
                    return true;
                }

                public void UninitializeJobCore()
                {
                    if (!Owner.IsJobInitialized) return;
                    Owner.IsJobInitialized = false;
                    // SPCRJointDynamicsJob.Uninitialize restores initial local pose once when retiring an active job.
                    Owner.BonePoseWriteCount++;
                    Owner.LastBonePoseMarker = 0f;
                }

                public void ResetRestDeltaTimeToZero()
                {
                    Owner.RestDeltaTime = 0f;
                }

                public void AccumulateInitialRestDeltaTime()
                {
                    Owner.InitialRestDeltaTimeAccumulateCount++;
                    Owner.RestDeltaTime += Owner.FrameDeltaTime * Owner.TimeScale;
                }

                public void ResetActivationTimingState()
                {
                    Owner.AwaitingEarlyUpdate = true;
                }

                public void PushToJobManager()
                {
                    Owner.JobManager.Push(Owner);
                }

                public void PopFromJobManager()
                {
                    Owner.JobManager.Pop(Owner);
                }
            }

            public void SetParentActive(bool active)
            {
                bool wasActiveAndEnabled = IsActiveAndEnabled;
                ParentActive = active;
                bool nowActiveAndEnabled = IsActiveAndEnabled;
                if (SynchronousCallbacks)
                {
                    if (!wasActiveAndEnabled && nowActiveAndEnabled) OnEnable();
                    else if (wasActiveAndEnabled && !nowActiveAndEnabled) OnDisable();
                }
            }

            public void SetGameObjectActive(bool active)
            {
                bool wasActiveAndEnabled = IsActiveAndEnabled;
                GameObjectActiveSelf = active;
                bool nowActiveAndEnabled = IsActiveAndEnabled;
                if (SynchronousCallbacks)
                {
                    if (!wasActiveAndEnabled && nowActiveAndEnabled) OnEnable();
                    else if (wasActiveAndEnabled && !nowActiveAndEnabled) OnDisable();
                }
            }

            public void SetComponentEnabled(bool enabled)
            {
                bool wasActiveAndEnabled = IsActiveAndEnabled;
                ComponentEnabled = enabled;
                bool nowActiveAndEnabled = IsActiveAndEnabled;
                if (SynchronousCallbacks)
                {
                    if (!wasActiveAndEnabled && nowActiveAndEnabled) OnEnable();
                    else if (wasActiveAndEnabled && !nowActiveAndEnabled) OnDisable();
                }
            }

            public SkirtControllerStartResult OnEnable()
            {
                var host = new RuntimeHost { Owner = this };
                return State.TryStart(
                    ref host,
                    forceReinit: false,
                    resetRestDeltaTime: false,
                    fromOnEnable: true,
                    deferAutoInitialize: DeferAutoInitialize);
            }

            public void OnDisable()
            {
                DeactivateRuntime();
            }

            public void OnDestroy()
            {
                DeactivateRuntime();
            }

            public bool ActivateRuntime(bool resetRestDeltaTime = false)
            {
                var host = new RuntimeHost { Owner = this };
                State.TryStart(
                    ref host,
                    forceReinit: false,
                    resetRestDeltaTime: resetRestDeltaTime,
                    fromOnEnable: false,
                    deferAutoInitialize: DeferAutoInitialize);
                return State.IsActive;
            }

            public bool ForceReinitializeRuntime()
            {
                var host = new RuntimeHost { Owner = this };
                return State.TryStart(
                    ref host,
                    forceReinit: true,
                    resetRestDeltaTime: false,
                    fromOnEnable: false,
                    deferAutoInitialize: DeferAutoInitialize) == SkirtControllerStartResult.Activated;
            }

            public void PauseRuntimeForFk()
            {
                var host = new RuntimeHost { Owner = this };
                State.PauseForFk(ref host);
                AwaitingEarlyUpdate = false;
            }

            public bool ResumeRuntimeFromFk()
            {
                var host = new RuntimeHost { Owner = this };
                var res = State.ResumeFromFk(ref host, DeferAutoInitialize);
                return res == SkirtControllerStartResult.Activated || State.IsActive;
            }

            public void DeactivateRuntime()
            {
                var host = new RuntimeHost { Owner = this };
                State.Deactivate(ref host);
                AwaitingEarlyUpdate = false;
            }

            public bool ImmediateParameterReflection()
            {
                var host = new RuntimeHost { Owner = this };
                return State.ReflectParametersImmediate(ref host, DeferAutoInitialize);
            }

            public void UpdateJointConnection(bool loop, bool horizontal)
            {
                IsLoopRootPoints = loop;
                IsComputeStructuralHorizontal = horizontal;
                JointConnectionUpdateCount++;
            }

            public void InitializeBonePose()
            {
                if (!IsActiveAndEnabled) return;
                AwaitingEarlyUpdate = false;
                EarlyPoseInitCount++;
            }

            public void StepLateUpdate(float dt)
            {
                if (!IsActiveAndEnabled || AwaitingEarlyUpdate) return;

                RestDeltaTime += dt * TimeScale;
                int subSteps = (int)Math.Floor(RestDeltaTime / FixedSubStep);
                if (subSteps > MaxSubSteps)
                {
                    subSteps = MaxSubSteps;
                    RestDeltaTime = 0f;
                }
                else if (subSteps > 0)
                {
                    RestDeltaTime -= subSteps * FixedSubStep;
                }

                if (subSteps > 0)
                {
                    RealIntegrationStepCount += subSteps;
                    BonePoseWriteCount++;
                    LastBonePoseMarker = 1f;
                }
            }
        }

        private sealed class SimInstance
        {
            public readonly string GroupId;
            public readonly string SlotKey;
            public readonly List<string> SlotKeys = new List<string>();
            public readonly bool IsStandardSkirt;
            public readonly bool HasDetachedHandle;
            public readonly int DeformerPriority;
            public readonly SimDynamicsController Controller;
            public readonly List<SimVanillaDb> OwnedDbs = new List<SimVanillaDb>();
            public readonly SkirtSharedDbLeaseRegistry<SimVanillaDb> LeaseRegistry;

            public bool TornDown;
            public bool PausedForFk;
            public bool HasPendingFkConfig;
            public bool ThrowOnFkResumeActivate;
            public bool AutoSettleOnInit = true;

            public bool DetachedSmrBoundToClone;
            public int DetachedSmrSwapCount;
            public bool DetachedDisposed;

            public float AppliedCleanupStrength = float.NaN;
            public int CleanupApplyCount;
            public bool DeformersBuilt;
            public bool DeformersPaused;
            public int DeformerBuildCount;
            public int DeformerDisposeCount;
            public int DeformerResyncResumeCount;
            public int UnpausedDeformerRegistrationCount;

            public bool GrabSlotPinned;

            public SimInstance(
                string groupId,
                string slotKey,
                bool isStandardSkirt,
                bool hasDetachedHandle,
                int priority,
                SimJobManager jm,
                SkirtSharedDbLeaseRegistry<SimVanillaDb> leaseRegistry,
                params SimVanillaDb[] ownedDbs)
            {
                GroupId = groupId;
                SlotKey = slotKey;
                SlotKeys.Add(slotKey);
                IsStandardSkirt = isStandardSkirt;
                HasDetachedHandle = hasDetachedHandle;
                DeformerPriority = priority;
                LeaseRegistry = leaseRegistry;
                Controller = new SimDynamicsController("Ctrl_" + groupId, jm);

                if (ownedDbs != null)
                {
                    for (int i = 0; i < ownedDbs.Length; i++)
                    {
                        if (ownedDbs[i] != null) OwnedDbs.Add(ownedDbs[i]);
                    }
                }
            }

            public bool Build(bool loop, bool horizontal, float cleanupStrength, bool enableL2, bool failJobInit = false, bool resetRestDeltaTime = false)
            {
                for (int i = 0; i < OwnedDbs.Count; i++)
                {
                    LeaseRegistry.Acquire(OwnedDbs[i]);
                }

                if (HasDetachedHandle)
                {
                    DetachedSmrBoundToClone = true;
                    DetachedSmrSwapCount++;
                }

                Controller.UpdateJointConnection(loop, horizontal);
                Controller.FailNextJobInitialize = failJobInit;
                // P2-07: FK 解除由来の Build のみ残時間を 0 にする（通常の初回起動は加算）。
                Controller.ActivateRuntime(resetRestDeltaTime: resetRestDeltaTime);
                if (!Controller.IsJobInitialized || !Controller.State.IsActive)
                {
                    Teardown(true);
                    return false;
                }

                // SettlePhysics on init resets _RestDeltaTime = 0f and writes settled pose once.
                if (AutoSettleOnInit)
                {
                    Controller.RestDeltaTime = 0f;
                    Controller.BonePoseWriteCount++;
                }

                ApplyWeightCleanup(cleanupStrength);
                if (enableL2)
                {
                    RebuildDeformers();
                }
                return true;
            }

            public void CollectOwnedDbs(HashSet<SimVanillaDb> target)
            {
                if (target == null) return;
                for (int i = 0; i < OwnedDbs.Count; i++)
                {
                    if (OwnedDbs[i] != null) target.Add(OwnedDbs[i]);
                }
            }

            public void ApplyWeightCleanup(float strength)
            {
                if (TornDown) return;
                AppliedCleanupStrength = strength;
                CleanupApplyCount++;
            }

            public bool HasPendingWeightCleanupChange(float targetStrength)
            {
                if (TornDown) return false;
                if (float.IsNaN(AppliedCleanupStrength)) return true;
                return GctValueGate.FloatChanged(AppliedCleanupStrength, targetStrength);
            }

            public void RebuildDeformers()
            {
                DisposeDeformers();
                if (TornDown) return;
                DeformersBuilt = true;
                DeformersPaused = PausedForFk;
                DeformerBuildCount++;
                if (!DeformersPaused)
                {
                    UnpausedDeformerRegistrationCount++;
                }
            }

            public void DisposeDeformers()
            {
                if (!DeformersBuilt) return;
                DeformersBuilt = false;
                DeformersPaused = false;
                DeformerDisposeCount++;
            }

            public void EnterFkPause()
            {
                if (TornDown) return;
                PausedForFk = true;
                if (DeformersBuilt) DeformersPaused = true;
                Controller.PauseRuntimeForFk();
                if (HasDetachedHandle && DetachedSmrBoundToClone)
                {
                    DetachedSmrBoundToClone = false;
                    DetachedSmrSwapCount++;
                }
            }

            public void RefreshFkPauseIdempotent()
            {
                if (TornDown) return;
                if (!PausedForFk)
                {
                    EnterFkPause();
                    return;
                }
                if (DeformersBuilt) DeformersPaused = true;
                if (Controller.State.IsActive) Controller.PauseRuntimeForFk();
                if (HasDetachedHandle && DetachedSmrBoundToClone)
                {
                    DetachedSmrBoundToClone = false;
                    DetachedSmrSwapCount++;
                }
            }

            public void ReconnectDetachedBonesForFkResume()
            {
                if (TornDown) return;
                if (HasDetachedHandle && !DetachedSmrBoundToClone)
                {
                    DetachedSmrBoundToClone = true;
                    DetachedSmrSwapCount++;
                }
            }

            public void ApplyConfigWithoutInitBeforeFkResume(bool loop, bool horizontal, bool forceRefresh)
            {
                if (TornDown) return;
                if (!forceRefresh && !HasPendingFkConfig) return;
                HasPendingFkConfig = false;
                if (!Controller.HasValidPoints) return;

                bool topologyChanged =
                    Controller.IsLoopRootPoints != loop ||
                    Controller.IsComputeStructuralHorizontal != horizontal;
                if (topologyChanged)
                {
                    Controller.UpdateJointConnection(loop, horizontal);
                }
            }

            public void ReapplyOwnedDynamicBonesDisable()
            {
                if (TornDown) return;
                for (int i = 0; i < OwnedDbs.Count; i++)
                {
                    LeaseRegistry.ReapplyDisableIfManaged(OwnedDbs[i]);
                }
            }

            public bool TryActivateControllerForFkResume()
            {
                if (TornDown || !Controller.HasValidPoints || !Controller.HasRootTransform)
                    return false;
                // P1-04: Step 4 の Job 初期化例外を注入する（1 回限り）。
                if (ThrowOnFkResumeActivate)
                {
                    ThrowOnFkResumeActivate = false;
                    throw new InvalidOperationException("simulated Step 4 initialization failure on " + GroupId);
                }
                bool ok = Controller.ResumeRuntimeFromFk();
                if (!ok || !Controller.IsJobInitialized || !Controller.State.IsActive)
                    return false;
                PausedForFk = false;
                HasPendingFkConfig = false;
                return true;
            }

            public void CompleteDeformersAfterFkResume(bool enableL2, bool forceRebuild)
            {
                if (TornDown) return;
                if (!enableL2)
                {
                    DisposeDeformers();
                    return;
                }
                if (forceRebuild || !DeformersBuilt)
                {
                    RebuildDeformers();
                    return;
                }
                DeformersPaused = false;
                DeformerResyncResumeCount++;
            }

            public void ApplyConfigInPlaceNormal(bool loop, bool horizontal, bool enableL2)
            {
                if (TornDown) return;
                if (PausedForFk)
                {
                    HasPendingFkConfig = true;
                    return;
                }

                bool topologyChanged =
                    Controller.IsLoopRootPoints != loop ||
                    Controller.IsComputeStructuralHorizontal != horizontal;
                if (topologyChanged)
                {
                    Controller.UpdateJointConnection(loop, horizontal);
                    Controller.ImmediateParameterReflection();
                }

                if (!enableL2) DisposeDeformers();
                else if (!DeformersBuilt) RebuildDeformers();
            }

            public void Teardown(bool restoreDynamicBones)
            {
                if (TornDown) return;
                TornDown = true;
                HasPendingFkConfig = false;
                GrabSlotPinned = false;
                DisposeDeformers();

                // Non-detached, non-FK teardown restores bone initial poses; FK-paused teardown NEVER overwrites FK poses.
                if (!HasDetachedHandle && !PausedForFk && Controller.HasValidPoints)
                {
                    Controller.BonePoseWriteCount++;
                    Controller.LastBonePoseMarker = 0f;
                }

                Controller.DeactivateRuntime();

                if (HasDetachedHandle && !DetachedDisposed)
                {
                    DetachedDisposed = true;
                    if (DetachedSmrBoundToClone)
                    {
                        DetachedSmrBoundToClone = false;
                        DetachedSmrSwapCount++;
                    }
                }

                for (int i = 0; i < OwnedDbs.Count; i++)
                {
                    LeaseRegistry.Release(OwnedDbs[i], restoreDynamicBones);
                }
            }
        }

        private sealed class SimCharaHarness
        {
            public readonly SimJobManager JobManager = new SimJobManager();
            public readonly SkirtSharedDbLeaseRegistry<SimVanillaDb> DbLeaseRegistry =
                new SkirtSharedDbLeaseRegistry<SimVanillaDb>(
                    db => db != null,
                    db => db.Enabled,
                    (db, en) => db.SetEnabledFromPlugin(en));

            public readonly List<SimInstance> Instances = new List<SimInstance>();
            public readonly List<string> StepTrace = new List<string>();
            public readonly List<string> ErrorLogs = new List<string>();

            public SkirtCharaFkLifecycleState FkState;
            public bool StudioFkDirty = true;
            public bool IsStudioSkirtFkActive = false;

            public bool ConfigEnabled = true;
            public bool IncludeTop = true;
            public bool IncludeBot = true;
            public bool IncludeAcc = true;
            public bool Loop = true;
            public bool Horizontal = true;
            public float CleanupStrength = 0.85f;
            public bool EnableL2 = false;
            public bool GrabConfigured = false;

            public bool IsVisibleAndActive = true;
            public bool RebuildPending = false;
            public int RebuildDelayFrames = 0;
            public bool RebuildDeferredUntilVisible = false;
            public bool ThrowInRebuildNowCore = false;
            public bool FailNextBuildJobInit = false;

            // P1-02: MoreAccessories 待機モデル
            public const float AccessoryReadyTimeout = 2f;
            public const int AccessoryRetryDelayFrames = 3;
            public bool HasUnreadyAccessorySlots = false;
            public bool AccessoryReadyWaitActive = false;
            public float AccessoryWaitStartTime = 0f;
            public float RealTime = 0f;

            // P2-07: FK 解除由来の Build フラグ（待機中も保持）
            public bool PendingFkResumeBuild = false;
            public bool BuildResetRestDeltaTime = false;
            public bool AutoSettleOnInit = true;

            public Func<bool> StudioFkQuerySource;
            public Action<SimCharaHarness> BuildTemplate;
            public SimVanillaDb[] StudioSkirtDynamicDbs = new SimVanillaDb[0];

            public int FullBuildExecutionCount;
            public int ReleaseAllCount;
            public bool LastReleaseRestoreDbArg;
            public int GrabLockAcquireCount;
            public int GrabLockClearCount;
            public bool GrabCurrentlyActive;

            private SkirtIncludeFlags _builtIncludeFlags = SkirtIncludeFlags.AllIncluded;
            private bool _hasBuiltIncludeFlags;

            private struct CharaFkHost : ISkirtCharaFkHost
            {
                public SimCharaHarness Owner;

                public bool IsConfigEnabled { get { return Owner.ConfigEnabled; } }
                public bool IsCharaHierarchyReadyForScan { get { return Owner.IsVisibleAndActive; } }
                public bool IsRebuildDeferredUntilVisible { get { return Owner.RebuildDeferredUntilVisible; } }
                public int InstanceCount { get { return Owner.Instances.Count; } }

                public bool IsFullBuildDeferredByAccessoryWait
                {
                    get { return Owner.RebuildPending && Owner.AccessoryReadyWaitActive; }
                }

                public void LogError(string message)
                {
                    Owner.ErrorLogs.Add(message);
                }

                public bool HasAnyFkPausedInstance()
                {
                    for (int i = 0; i < Owner.Instances.Count; i++)
                    {
                        if (Owner.Instances[i].PausedForFk) return true;
                    }
                    return false;
                }

                public bool HasAnyPendingWeightCleanup()
                {
                    for (int i = 0; i < Owner.Instances.Count; i++)
                    {
                        if (Owner.Instances[i].HasPendingWeightCleanupChange(Owner.CleanupStrength)) return true;
                    }
                    return false;
                }

                public void ResetGrabLocksAndClearAllSlots()
                {
                    Owner.ResetGrabLocks();
                }

                public void EnterFkPauseAllInstances()
                {
                    Owner.StepTrace.Add("EnterFkPause");
                    for (int i = 0; i < Owner.Instances.Count; i++)
                    {
                        Owner.Instances[i].EnterFkPause();
                    }
                }

                public void RefreshFkPauseIdempotent()
                {
                    Owner.StepTrace.Add("RefreshFkPauseIdempotent");
                    for (int i = 0; i < Owner.Instances.Count; i++)
                    {
                        Owner.Instances[i].RefreshFkPauseIdempotent();
                    }
                }

                public void ReapplyOwnedDynamicBonesDisableAll()
                {
                    Owner.StepTrace.Add("SameFalse:ReapplyOwnedDbs");
                    for (int i = 0; i < Owner.Instances.Count; i++)
                    {
                        Owner.Instances[i].ReapplyOwnedDynamicBonesDisable();
                    }
                }

                public void DeferResumeUntilVisible()
                {
                    Owner.StepTrace.Add("DeferResumeUntilVisible");
                    Owner.ReleaseAllSafe(true);
                    Owner.RebuildDeferredUntilVisible = true;
                }

                public void ExecuteSingleFullBuild()
                {
                    Owner.StepTrace.Add("ExecuteSingleFullBuild");
                    Owner.RebuildDeferredUntilVisible = false;
                    // P2-07: FK 解除由来の Build フラグは待機中も保持し、Build 実行時に消費する。
                    Owner.PendingFkResumeBuild = true;
                    Owner.RebuildNow();
                }

                public void Step1ReconnectDetachedBones(int instanceIndex)
                {
                    var inst = Owner.Instances[instanceIndex];
                    Owner.StepTrace.Add("1:ReconnectDetached:" + inst.GroupId);
                    inst.ReconnectDetachedBonesForFkResume();
                }

                public void Step2ApplyConfigWithoutInit(int instanceIndex, bool forceRefreshConfig)
                {
                    var inst = Owner.Instances[instanceIndex];
                    Owner.StepTrace.Add("2:ApplyConfigNoInit:" + inst.GroupId);
                    inst.ApplyConfigWithoutInitBeforeFkResume(Owner.Loop, Owner.Horizontal, forceRefreshConfig);
                }

                public void Step3ReapplyOwnedDynamicBonesDisable(int instanceIndex)
                {
                    var inst = Owner.Instances[instanceIndex];
                    Owner.StepTrace.Add("3:DisableOwnedDbs:" + inst.GroupId);
                    inst.ReapplyOwnedDynamicBonesDisable();
                }

                public bool Step4TryActivateControllerOnce(int instanceIndex)
                {
                    var inst = Owner.Instances[instanceIndex];
                    bool ok = inst.TryActivateControllerForFkResume();
                    Owner.StepTrace.Add("4:ActivateOnce:" + inst.GroupId + ":" + (ok ? "ok" : "fail"));
                    return ok;
                }

                public bool IsInstanceActiveAfterFkResume(int instanceIndex)
                {
                    var inst = Owner.Instances[instanceIndex];
                    return inst != null
                        && !inst.PausedForFk
                        && inst.Controller.State.IsActive
                        && inst.Controller.IsJobInitialized;
                }

                public void RollbackFailedInstanceOnFkResume(int instanceIndex)
                {
                    var inst = Owner.Instances[instanceIndex];
                    Owner.StepTrace.Add("4b:RollbackFailed:" + inst.GroupId);
                    inst.DisposeDeformers();
                    inst.Teardown(true);
                    Owner.Instances.RemoveAt(instanceIndex);
                }

                public void ScheduleFallbackRebuildAfterResumeFailure()
                {
                    Owner.StepTrace.Add("4c:ScheduleFallbackRebuild");
                    Owner.ResetGrabLocks();
                    Owner.ScheduleRebuild(1);
                }

                public void Step5ApplyCharacterWeightCleanupByPriority()
                {
                    for (int i = 0; i < Owner.Instances.Count; i++)
                    {
                        Owner.Instances[i].DisposeDeformers();
                    }
                    if (Owner.CleanupStrength <= 0f)
                    {
                        for (int i = 0; i < Owner.Instances.Count; i++)
                        {
                            Owner.StepTrace.Add("5:CleanupZero:" + Owner.Instances[i].GroupId + ":p" + Owner.Instances[i].DeformerPriority);
                            Owner.Instances[i].ApplyWeightCleanup(0f);
                        }
                        return;
                    }
                    for (int priority = 3; priority >= 1; priority--)
                    {
                        for (int i = 0; i < Owner.Instances.Count; i++)
                        {
                            var inst = Owner.Instances[i];
                            if (inst.DeformerPriority == priority)
                            {
                                Owner.StepTrace.Add("5:Cleanup:" + inst.GroupId + ":p" + priority);
                                inst.ApplyWeightCleanup(Owner.CleanupStrength);
                            }
                        }
                    }
                }

                public void Step6ResumeOrRebuildLayer2ByPriority(bool forceRebuildDeformers)
                {
                    for (int priority = 3; priority >= 1; priority--)
                    {
                        for (int i = 0; i < Owner.Instances.Count; i++)
                        {
                            var inst = Owner.Instances[i];
                            if (inst.DeformerPriority == priority)
                            {
                                Owner.StepTrace.Add("6:Layer2:" + inst.GroupId + ":p" + priority);
                                inst.CompleteDeformersAfterFkResume(Owner.EnableL2, forceRebuildDeformers);
                            }
                        }
                    }
                }
            }

            private struct RebuildErrorHost : ISkirtRebuildErrorHost
            {
                public SimCharaHarness Owner;

                public void RebuildNowCore()
                {
                    Owner.RebuildNowCore();
                }

                public void LogError(string message)
                {
                    Owner.ErrorLogs.Add(message);
                }

                public void ReleaseAllSafe(bool restoreDynamicBones)
                {
                    Owner.ReleaseAllSafe(restoreDynamicBones);
                }
            }

            public bool EnsureStudioFkStateCurrent(bool forceQuery = false)
            {
                if ((forceQuery || StudioFkDirty) && StudioFkQuerySource != null)
                {
                    IsStudioSkirtFkActive = StudioFkQuerySource();
                    StudioFkDirty = false;
                }
                FkState.SyncQueriedFkState(IsStudioSkirtFkActive);
                return IsStudioSkirtFkActive;
            }

            public void ResetGrabLocks()
            {
                if (GrabCurrentlyActive)
                {
                    GrabLockClearCount++;
                }
                GrabCurrentlyActive = false;
                for (int i = 0; i < Instances.Count; i++)
                {
                    Instances[i].GrabSlotPinned = false;
                }
            }

            public void ScheduleRebuild(int delayFrames)
            {
                RebuildPending = true;
                if (delayFrames > RebuildDelayFrames) RebuildDelayFrames = delayFrames;
            }

            public void ReleaseAllSafe(bool restoreDynamicBones)
            {
                ReleaseAllCount++;
                LastReleaseRestoreDbArg = restoreDynamicBones;
                FkState.OnImmediateRelease(invalidatePendingFullBuild: false);

                // P1-01: FK 中の再停止は「今回実際に復元した管理対象 DB」だけに限定する。
                HashSet<SimVanillaDb> restoredManagedDbs = null;
                if (restoreDynamicBones && IsStudioSkirtFkActive)
                {
                    restoredManagedDbs = new HashSet<SimVanillaDb>();
                    for (int i = 0; i < Instances.Count; i++) Instances[i].CollectOwnedDbs(restoredManagedDbs);
                }

                for (int i = 0; i < Instances.Count; i++) Instances[i].DisposeDeformers();
                for (int i = Instances.Count - 1; i >= 0; i--) Instances[i].Teardown(restoreDynamicBones);
                Instances.Clear();
                if (!restoreDynamicBones) DbLeaseRegistry.ClearWithoutRestore();
                else if (restoredManagedDbs != null) ReapplyStudioSkirtDynamicDisableIfFkActive(restoredManagedDbs);
                _hasBuiltIncludeFlags = false;
                ResetGrabLocks();
            }

            /// <summary>P1-01: 管理対象 DB のうち、まだ true のものだけを再停止する（保護 DB・未所有 DB は 0 回）。</summary>
            private void ReapplyStudioSkirtDynamicDisableIfFkActive(HashSet<SimVanillaDb> restoredManagedDbs)
            {
                if (StudioSkirtDynamicDbs == null) return;
                for (int i = 0; i < StudioSkirtDynamicDbs.Length; i++)
                {
                    var db = StudioSkirtDynamicDbs[i];
                    if (db == null || !restoredManagedDbs.Contains(db) || !db.Enabled) continue;
                    db.SetEnabledFromPlugin(false);
                }
            }

            public void OnOutfitWillChange(bool restoreDynamicBones)
            {
                FkState.OnImmediateRelease(invalidatePendingFullBuild: true);
                ReleaseAllSafe(restoreDynamicBones);
            }

            private void ReleaseExcludedInstancesBeforeWait(SkirtIncludeFlags currentFlags)
            {
                if (!_hasBuiltIncludeFlags || Instances.Count == 0) return;
                if (!currentFlags.HasExclusionChangeFrom(_builtIncludeFlags)) return;

                bool releasedAny = false;
                var restoredManagedDbs = new HashSet<SimVanillaDb>();
                for (int i = Instances.Count - 1; i >= 0; i--)
                {
                    var inst = Instances[i];
                    if (!SkirtDetectionMergeLogic.ShouldReleaseInstanceOnIncludeExclusion(
                            _builtIncludeFlags,
                            currentFlags,
                            inst.IsStandardSkirt,
                            inst.SlotKey,
                            inst.SlotKeys))
                    {
                        continue;
                    }
                    inst.CollectOwnedDbs(restoredManagedDbs);
                    inst.DisposeDeformers();
                    inst.Teardown(true);
                    Instances.RemoveAt(i);
                    releasedAny = true;
                }

                if (!releasedAny) return;
                FkState.OnImmediateRelease(invalidatePendingFullBuild: false);
                if (restoredManagedDbs.Count > 0 && IsStudioSkirtFkActive)
                {
                    ReapplyStudioSkirtDynamicDisableIfFkActive(restoredManagedDbs);
                }
                ResetGrabLocks();
                _builtIncludeFlags = currentFlags;
                _hasBuiltIncludeFlags = Instances.Count > 0;
            }

            public void RebuildNow()
            {
                var host = new RebuildErrorHost { Owner = this };
                SkirtFkLifecycleState.ExecuteRebuildWithCatch(ref host);
            }

            private void RebuildNowCore()
            {
                RebuildPending = false;
                RebuildDelayFrames = 0;

                if (ThrowInRebuildNowCore)
                {
                    throw new InvalidOperationException("simulated mesh/detect failure during RebuildNowCore");
                }

                if (!ConfigEnabled)
                {
                    RebuildDeferredUntilVisible = false;
                    PendingFkResumeBuild = false;
                    FkState.OnImmediateRelease(invalidatePendingFullBuild: true);
                    ReleaseAllSafe(true);
                    return;
                }

                if (!IsVisibleAndActive)
                {
                    PendingFkResumeBuild = false;
                    FkState.OnImmediateRelease(invalidatePendingFullBuild: false);
                    ReleaseAllSafe(true);
                    RebuildDeferredUntilVisible = true;
                    return;
                }

                RebuildDeferredUntilVisible = false;

                var currentFlags = new SkirtIncludeFlags(IncludeTop, IncludeBot, IncludeAcc);
                ReleaseExcludedInstancesBeforeWait(currentFlags);

                if (FkState.TryDeferFullBuildIfFkActive(EnsureStudioFkStateCurrent(forceQuery: true)))
                {
                    StepTrace.Add("DeferredFullBuildInFk");
                    return;
                }

                // P1-02: MoreAccessories 待機。待機中は新規 Build の選択を維持したまま何も解放しない。
                if (HasUnreadyAccessorySlots)
                {
                    if (!AccessoryReadyWaitActive)
                    {
                        AccessoryReadyWaitActive = true;
                        AccessoryWaitStartTime = RealTime;
                    }
                    if (RealTime - AccessoryWaitStartTime < AccessoryReadyTimeout)
                    {
                        RebuildPending = true;
                        RebuildDelayFrames = AccessoryRetryDelayFrames;
                        StepTrace.Add("AccessoryWaitDeferred");
                        return;
                    }
                }
                AccessoryReadyWaitActive = false;

                ReleaseAllSafe(true);
                FkState.ConsumePendingFullBuild();
                BuildResetRestDeltaTime = PendingFkResumeBuild;
                PendingFkResumeBuild = false;
                FullBuildExecutionCount++;
                StepTrace.Add("FullBuildExecuted");

                if (BuildTemplate != null)
                {
                    BuildTemplate(this);
                }

                _builtIncludeFlags = currentFlags;
                _hasBuiltIncludeFlags = Instances.Count > 0;
            }

            public void ApplyParametersInPlace()
            {
                if (!ConfigEnabled)
                {
                    RebuildDeferredUntilVisible = false;
                    FkState.OnImmediateRelease(invalidatePendingFullBuild: true);
                    ReleaseAllSafe(true);
                    return;
                }

                bool fkActive = EnsureStudioFkStateCurrent(forceQuery: false);
                bool cleanupChanged = false;
                for (int i = 0; i < Instances.Count; i++)
                {
                    cleanupChanged |= Instances[i].HasPendingWeightCleanupChange(CleanupStrength);
                }

                if (FkState.TryDeferApplyInPlaceIfFkActive(fkActive, Instances.Count > 0, cleanupChanged))
                {
                    StepTrace.Add("DeferredInPlaceInFk:cleanup=" + (cleanupChanged ? "1" : "0"));
                    return;
                }

                if (Instances.Count == 0)
                {
                    RebuildNow();
                    return;
                }

                if (cleanupChanged)
                {
                    for (int i = 0; i < Instances.Count; i++) Instances[i].DisposeDeformers();
                    for (int priority = 3; priority >= 1; priority--)
                    {
                        for (int i = 0; i < Instances.Count; i++)
                        {
                            var inst = Instances[i];
                            if (inst.DeformerPriority == priority && CleanupStrength > 0f)
                            {
                                inst.ApplyWeightCleanup(CleanupStrength);
                            }
                        }
                    }
                    for (int priority = 3; priority >= 1; priority--)
                    {
                        for (int i = 0; i < Instances.Count; i++)
                        {
                            var inst = Instances[i];
                            if (inst.DeformerPriority == priority)
                            {
                                inst.ApplyConfigInPlaceNormal(Loop, Horizontal, EnableL2);
                            }
                        }
                    }
                    return;
                }

                for (int i = 0; i < Instances.Count; i++)
                {
                    Instances[i].ApplyConfigInPlaceNormal(Loop, Horizontal, EnableL2);
                }
            }

            public SkirtFkNotificationDecision OnStudioSkirtFkChanged(bool active)
            {
                IsStudioSkirtFkActive = active;
                StudioFkDirty = false;
                var host = new CharaFkHost { Owner = this };
                return SkirtFkLifecycleState.HandleStudioSkirtFkNotification(ref FkState, ref host, active);
            }

            public void TickFrame(float dt = 1f / 60f)
            {
                RealTime += dt;
                JobManager.RunEarlyUpdate();

                if (RebuildPending)
                {
                    if (RebuildDelayFrames > 0) RebuildDelayFrames--;
                    else RebuildNow();
                }

                if (RebuildDeferredUntilVisible)
                {
                    if (!ConfigEnabled)
                    {
                        RebuildDeferredUntilVisible = false;
                    }
                    else if (!RebuildPending && IsVisibleAndActive)
                    {
                        RebuildDeferredUntilVisible = false;
                        if (!FkState.TryDeferFullBuildIfFkActive(EnsureStudioFkStateCurrent(forceQuery: false)))
                        {
                            RebuildNow();
                        }
                        else
                        {
                            StepTrace.Add("DeferredVisibleRebuildInFk");
                        }
                    }
                }

                if (ConfigEnabled && !IsStudioSkirtFkActive && Instances.Count > 0)
                {
                    if (GrabConfigured && !GrabCurrentlyActive)
                    {
                        GrabCurrentlyActive = true;
                        GrabLockAcquireCount++;
                        for (int i = 0; i < Instances.Count; i++)
                        {
                            Instances[i].GrabSlotPinned = true;
                        }
                    }
                }

                JobManager.RunLateUpdate(dt);
            }
        }

        private sealed class SimStudioOciChar
        {
            public bool HasCharInfo = true;
            public bool EnableFk = false;
            public readonly bool[] ActiveFk = new bool[StudioFkParts.Length];
            public SimVanillaDb[] SkirtDynamic = new SimVanillaDb[0];
            public SimCharaHarness Chara;

            private struct HookSink : ISkirtStudioFkNotificationSink
            {
                public SimCharaHarness Target;
                public void OnStudioSkirtFkChanged(bool active)
                {
                    if (Target != null) Target.OnStudioSkirtFkChanged(active);
                }
            }

            public bool QueryIsSkirtFkEnabled()
            {
                return SkirtStudioFkHookLogic.ComputeIsSkirtFkEnabled(
                    HasCharInfo,
                    EnableFk,
                    SkirtPartIndex,
                    ActiveFk);
            }

            // Mirrors decompiled Studio.OCIChar.ActiveFK + LifecycleHooks.StudioHooks.ActiveFKPostfix
            public void ActiveFK(int groupMask, bool active, bool force = false)
            {
                for (int i = 0; i < StudioFkParts.Length; i++)
                {
                    int part = StudioFkParts[i];
                    if ((groupMask & part) == 0) continue;

                    bool changed = ActiveFk[i] != active;
                    if (!force)
                    {
                        ActiveFk[i] = active;
                        if (!changed || !EnableFk) continue;
                    }

                    if (part == BoneGroupSkirt && SkirtDynamic != null)
                    {
                        for (int d = 0; d < SkirtDynamic.Length; d++)
                        {
                            if (SkirtDynamic[d] != null) SkirtDynamic[d].SetEnabledFromStudio(!active);
                        }
                    }
                }

                var sink = new HookSink { Target = Chara };
                SkirtStudioFkHookLogic.TryDispatchActiveFkHook(
                    groupMask,
                    BoneGroupSkirt,
                    HasCharInfo,
                    EnableFk,
                    SkirtPartIndex,
                    ActiveFk,
                    ref sink);
            }

            // Mirrors decompiled Studio.OCIChar.ActiveKinematicMode + LifecycleHooks.StudioHooks.ActiveKinematicModePostfix
            public void ActiveKinematicMode(int mode, bool active, bool force = false)
            {
                if (mode == KinematicModeFk)
                {
                    EnableFk = active;
                    for (int i = 0; i < StudioFkParts.Length; i++)
                    {
                        ActiveFK(StudioFkParts[i], active && ActiveFk[i], force: true);
                    }
                }

                var sink = new HookSink { Target = Chara };
                SkirtStudioFkHookLogic.TryDispatchActiveKinematicModeHook(
                    mode,
                    KinematicModeFk,
                    HasCharInfo,
                    EnableFk,
                    SkirtPartIndex,
                    ActiveFk,
                    ref sink);
            }
        }

        // =========================================================================
        // 1. 両フック通知（ActiveFK / ActiveKinematicMode）・同値 true/false・保護 DB 非干渉
        // =========================================================================
        public static void StudioBothHooksAndSameValueNotifications()
        {
            var ownedDb = new SimVanillaDb("db_skirt_owned", enabled: true);
            var protectedDb = new SimVanillaDb("db_top_off_protected", enabled: true);

            var chara = new SimCharaHarness();
            var oci = new SimStudioOciChar
            {
                Chara = chara,
                SkirtDynamic = new[] { ownedDb }
            };
            oci.ActiveFk[SkirtPartIndex] = true; // Skirt FK sub-part checked in Studio UI
            chara.StudioSkirtDynamicDbs = oci.SkirtDynamic;
            chara.StudioFkQuerySource = oci.QueryIsSkirtFkEnabled;
            chara.GrabConfigured = true;
            chara.BuildTemplate = h =>
            {
                var inst = new SimInstance("skirt", "Cloth:1", true, true, 3, h.JobManager, h.DbLeaseRegistry, ownedDb);
                if (inst.Build(h.Loop, h.Horizontal, h.CleanupStrength, h.EnableL2, h.FailNextBuildJobInit, h.BuildResetRestDeltaTime))
                {
                    h.Instances.Add(inst);
                }
            };

            // Initial build while FK is OFF
            chara.RebuildNow();
            chara.TickFrame();
            var ctrl = chara.Instances[0].Controller;

            Check("ad5-hook-initial-build",
                chara.FullBuildExecutionCount == 1 &&
                chara.JobManager.AddCount == 1 &&
                chara.JobManager.RemoveCount == 0 &&
                chara.JobManager.RegisteredCount == 1 &&
                ctrl.State.InitializeSuccessCount == 1 &&
                !ownedDb.Enabled &&
                protectedDb.Enabled &&
                chara.GrabCurrentlyActive,
                "add=" + chara.JobManager.AddCount + " rem=" + chara.JobManager.RemoveCount +
                " ownedDb=" + ownedDb.Enabled + " protDb=" + protectedDb.Enabled);

            // Non-skirt BoneGroup (Hair/Breast) and non-FK KinematicMode (IK) must NOT notify
            int notifBeforeFilter = chara.FkState.NotificationTrueCount + chara.FkState.NotificationFalseCount;
            oci.ActiveFK(BoneGroupHair | BoneGroupBreast, true, force: true);
            oci.ActiveKinematicMode(KinematicModeIk, true, force: true);
            bool nullBoundaryFalse =
                !SkirtStudioFkHookLogic.ComputeIsSkirtFkEnabled(false, true, 0, new[] { true }) &&
                !SkirtStudioFkHookLogic.ComputeIsSkirtFkEnabled(true, true, -1, new[] { true }) &&
                !SkirtStudioFkHookLogic.ComputeIsSkirtFkEnabled(true, true, 2, new[] { true }) &&
                !SkirtStudioFkHookLogic.ComputeIsSkirtFkEnabled(true, true, 0, null);
            Check("ad5-hook-non-skirt-and-ik-filtered",
                (chara.FkState.NotificationTrueCount + chara.FkState.NotificationFalseCount) == notifBeforeFilter &&
                nullBoundaryFalse,
                "non-skirt ActiveFK and IK ActiveKinematicMode ignored");

            // Seed non-zero _RestDeltaTime (e.g. 6.944 ms leftover from 144 Hz frame) before entering FK
            ctrl.RestDeltaTime = 0.006944f;

            // Master FK ON via Studio ActiveKinematicMode(FK, true):
            // Fires ActiveFK(Skirt, true) -> Hook 1 (EnterFkPause) AND ActiveKinematicModePostfix -> Hook 2 (SameValueTrue)!
            oci.ActiveKinematicMode(KinematicModeFk, true, force: true);

            Check("ad5-hook-master-fk-on-both-hooks",
                chara.IsStudioSkirtFkActive &&
                chara.FkState.NotificationTrueCount == 2 &&
                chara.FkState.SameValueTrueCount == 1 &&
                chara.JobManager.AddCount == 1 &&
                chara.JobManager.RemoveCount == 1 &&
                chara.JobManager.RegisteredCount == 0 &&
                !ctrl.State.IsActive &&
                !ctrl.ComponentEnabled &&
                !chara.Instances[0].DetachedSmrBoundToClone &&
                !chara.GrabCurrentlyActive,
                "notifT=" + chara.FkState.NotificationTrueCount +
                " sameT=" + chara.FkState.SameValueTrueCount +
                " rem=" + chara.JobManager.RemoveCount);

            // Simulate user hand-posing skirt bones in Studio FK
            int poseWritesAtFkEntry = ctrl.BonePoseWriteCount;
            ctrl.LastBonePoseMarker = 42.5f;
            chara.TickFrame();

            Check("ad5-fk-active-zero-pose-writes",
                ctrl.BonePoseWriteCount == poseWritesAtFkEntry &&
                ctrl.LastBonePoseMarker == 42.5f,
                "poseWritesDelta=" + (ctrl.BonePoseWriteCount - poseWritesAtFkEntry));

            // Master FK OFF via Studio ActiveKinematicMode(FK, false):
            // Inside OCIChar: ActiveFK(Skirt, false) re-enables ownedDb.Enabled = true, then Hook 1 resumes SPCR ONCE
            // (Init +1, Add +1, Remove +0, RestDeltaTime = 0f, ownedDb disabled), then Hook 2 fires same-value false
            // (Init +0, Add +0, Remove +0, ownedDb stays disabled, protectedDb stays untouched)!
            int reentryBeforeFkOff = ctrl.State.ReentryBlockedCount;
            oci.ActiveKinematicMode(KinematicModeFk, false, force: true);

            Check("ad5-hook-master-fk-off-idempotent-and-rest-zero",
                !chara.IsStudioSkirtFkActive &&
                chara.FkState.NotificationFalseCount == 2 &&
                chara.FkState.SameValueFalseCount == 1 &&
                chara.FkState.ResumeReconnectCount == 1 &&
                chara.FkState.ResumeFullBuildCount == 0 &&
                ctrl.State.InitializeSuccessCount == 2 &&
                (ctrl.State.ReentryBlockedCount - reentryBeforeFkOff) == 1 &&
                ctrl.State.RestDeltaTimeResetCount == 1 &&
                ctrl.RestDeltaTime == 0f &&
                chara.JobManager.AddCount == 2 &&
                chara.JobManager.RemoveCount == 1 &&
                chara.JobManager.DuplicateAddIgnoredCount == 0 &&
                chara.JobManager.RegisteredCount == 1 &&
                !ownedDb.Enabled &&
                protectedDb.Enabled &&
                protectedDb.DisableWriteCount == 0 &&
                chara.Instances[0].DetachedSmrBoundToClone,
                "initOk=" + ctrl.State.InitializeSuccessCount +
                " add=" + chara.JobManager.AddCount +
                " rem=" + chara.JobManager.RemoveCount +
                " restDt=" + ctrl.RestDeltaTime +
                " reentryDelta=" + (ctrl.State.ReentryBlockedCount - reentryBeforeFkOff) +
                " ownedDb=" + ownedDb.Enabled +
                " protDbDisables=" + protectedDb.DisableWriteCount);

            // Studio re-enables skirtDynamic[i].enabled = true followed by another duplicate false notification (ActiveFK(Skirt, false))
            ownedDb.SetEnabled(true);
            oci.ActiveFK(BoneGroupSkirt, false, force: true);

            Check("ad5-same-value-false-rechecks-owned-db-zero-init",
                chara.FkState.NotificationFalseCount == 3 &&
                chara.FkState.SameValueFalseCount == 2 &&
                ctrl.State.InitializeSuccessCount == 2 &&
                ctrl.State.RestDeltaTimeResetCount == 1 &&
                chara.JobManager.AddCount == 2 &&
                chara.JobManager.RemoveCount == 1 &&
                !ownedDb.Enabled &&
                protectedDb.Enabled &&
                protectedDb.DisableWriteCount == 0,
                "sameFalse=" + chara.FkState.SameValueFalseCount +
                " initOk=" + ctrl.State.InitializeSuccessCount +
                " ownedDb=" + ownedDb.Enabled);
        }

        // =========================================================================
        // 2. 初回遅延 vs 非遅延・同期/遅延 OnEnable・外側有効化＋明示起動・通知なし初期 FK・Early 待ち実積分
        // =========================================================================
        public static void InitialDeferSyncAsyncNoNotificationAndRestDeltaReset()
        {
            var jm = new SimJobManager();

            // (2a) DeferAutoInitialize = true: initial SetActive/enabled OnEnable is deferred; explicit ActivateRuntime starts once
            var deferredCtrl = new SimDynamicsController("deferred", jm) { DeferAutoInitialize = true };
            deferredCtrl.SetGameObjectActive(true);
            bool beforeExplicit = !deferredCtrl.State.IsActive &&
                                  deferredCtrl.State.DeferredInitialOnEnableCount == 1 &&
                                  jm.AddCount == 0;
            bool explicitOk = deferredCtrl.ActivateRuntime();
            Check("ad5-initial-defer-auto-init",
                beforeExplicit && explicitOk &&
                deferredCtrl.State.InitializeSuccessCount == 1 &&
                jm.AddCount == 1 && jm.RemoveCount == 0,
                "deferredOnEnable=" + deferredCtrl.State.DeferredInitialOnEnableCount +
                " initOk=" + deferredCtrl.State.InitializeSuccessCount +
                " add=" + jm.AddCount);

            // (2b) Outer enabled = true (firing synchronous OnEnable) followed by explicit ActivateRuntime(resetRestDeltaTime: true)
            // Must NOT Pop + re-Initialize + re-Push! Cumulative Add must increase by +1 and Remove by +0!
            deferredCtrl.DeactivateRuntime();
            deferredCtrl.SetComponentEnabled(false);
            deferredCtrl.RestDeltaTime = 0.005f;
            int addBeforeOuter = jm.AddCount;
            int remBeforeOuter = jm.RemoveCount;
            int initBeforeOuter = deferredCtrl.State.InitializeSuccessCount;

            deferredCtrl.SetComponentEnabled(true); // fires OnEnable -> activates once
            deferredCtrl.ActivateRuntime(resetRestDeltaTime: true); // already active -> idempotent no-op + restDt=0f

            Check("ad5-outer-enable-then-explicit-activate-no-pop-repush",
                (deferredCtrl.State.InitializeSuccessCount - initBeforeOuter) == 1 &&
                (jm.AddCount - addBeforeOuter) == 1 &&
                (jm.RemoveCount - remBeforeOuter) == 0 &&
                deferredCtrl.RestDeltaTime == 0f,
                "deltaInit=" + (deferredCtrl.State.InitializeSuccessCount - initBeforeOuter) +
                " deltaAdd=" + (jm.AddCount - addBeforeOuter) +
                " deltaRem=" + (jm.RemoveCount - remBeforeOuter) +
                " restDt=" + deferredCtrl.RestDeltaTime);

            // (2c) Delayed / non-synchronous OnEnable callback environment + EarlyUpdate waiting vs real integration
            var delayedJm = new SimJobManager();
            var asyncCtrl = new SimDynamicsController("async", delayedJm)
            {
                DeferAutoInitialize = false,
                SynchronousCallbacks = false,
                GameObjectActiveSelf = true,
                ComponentEnabled = true
            };
            // Delayed OnEnable arrives
            var onEnableRes = asyncCtrl.OnEnable();
            // Before EarlyUpdate runs on the activation frame, LateUpdate must NOT integrate yet (awaitingEarlyUpdate),
            // but controller IS active & registered once.
            delayedJm.RunLateUpdate(1f / 60f);
            int stepsBeforeEarly = asyncCtrl.RealIntegrationStepCount;
            // Next frame: EarlyUpdate clears awaitingEarlyUpdate -> LateUpdate integrates cleanly
            asyncCtrl.RestDeltaTime = 0f;
            delayedJm.RunEarlyUpdate();
            delayedJm.RunLateUpdate(1f / 60f); // 16.667 ms / 8.333 ms = 2 substeps

            Check("ad5-non-deferred-delayed-onenable-and-early-wait-integration",
                onEnableRes == SkirtControllerStartResult.Activated &&
                asyncCtrl.State.InitializeSuccessCount == 1 &&
                delayedJm.AddCount == 1 &&
                stepsBeforeEarly == 0 &&
                asyncCtrl.EarlyPoseInitCount == 1 &&
                asyncCtrl.RealIntegrationStepCount == 2,
                "stepsBeforeEarly=" + stepsBeforeEarly +
                " stepsAfterEarly=" + asyncCtrl.RealIntegrationStepCount);

            // (2d) Studio load with FK ALREADY active and 0 hook notifications fired yet ("通知なし")
            var ownedDb = new SimVanillaDb("db_pre_fk", enabled: false);
            var preFkChara = new SimCharaHarness
            {
                StudioFkQuerySource = () => true, // FK already ON in Studio scene before any hook fires
                StudioSkirtDynamicDbs = new[] { ownedDb }
            };
            preFkChara.BuildTemplate = h =>
            {
                var inst = new SimInstance("skirt", "Cloth:1", true, true, 3, h.JobManager, h.DbLeaseRegistry, ownedDb);
                if (inst.Build(h.Loop, h.Horizontal, h.CleanupStrength, h.EnableL2, false, h.BuildResetRestDeltaTime)) h.Instances.Add(inst);
            };
            preFkChara.RebuildNow();

            Check("ad5-no-notification-initial-fk-active-defers-build",
                preFkChara.FullBuildExecutionCount == 0 &&
                preFkChara.Instances.Count == 0 &&
                preFkChara.FkState.PendingFullBuild &&
                preFkChara.JobManager.AddCount == 0,
                "fullBuilds=" + preFkChara.FullBuildExecutionCount +
                " pendingBuild=" + preFkChara.FkState.PendingFullBuild);

            // Now Studio exits FK (first notification is false): builds ONCE
            preFkChara.StudioFkQuerySource = () => false;
            var exitDecision = preFkChara.OnStudioSkirtFkChanged(false);
            Check("ad5-no-notification-fk-exit-builds-once",
                exitDecision == SkirtFkNotificationDecision.ExitFkFullBuild &&
                preFkChara.FullBuildExecutionCount == 1 &&
                preFkChara.JobManager.AddCount == 1 &&
                preFkChara.JobManager.RemoveCount == 0,
                "decision=" + exitDecision + " fullBuilds=" + preFkChara.FullBuildExecutionCount);
        }

        // =========================================================================
        // 3. 親非活性（!IsActiveInHierarchy）保留 → 親活性化 OnEnable 単一起動 ＆ 活性化前破棄
        // =========================================================================
        public static void ParentHierarchyInactiveDeferAndCancel()
        {
            var jm = new SimJobManager();
            var ctrl = new SimDynamicsController("parent_inactive", jm)
            {
                DeferAutoInitialize = true,
                ParentActive = false,
                GameObjectActiveSelf = false,
                ComponentEnabled = false,
                RestDeltaTime = 0.007f
            };

            // Request FK-style resume while parent hierarchy is inactive
            bool activeYet = ctrl.ResumeRuntimeFromFk();
            // Duplicate call while parent still inactive must remain deferred with 0 init & 0 Push
            bool activeYet2 = ctrl.ActivateRuntime(resetRestDeltaTime: true);

            Check("ad5-parent-inactive-defers-activation",
                !activeYet && !activeYet2 &&
                ctrl.State.Phase == SkirtControllerRuntimePhase.PendingHierarchy &&
                ctrl.State.HierarchyDeferredCount == 2 &&
                ctrl.State.InitializeSuccessCount == 0 &&
                jm.AddCount == 0 && jm.RemoveCount == 0,
                "phase=" + ctrl.State.Phase + " add=" + jm.AddCount);

            // Activate parent hierarchy -> Unity fires OnEnable -> starts ONCE and honors PendingResetRestDeltaTime!
            ctrl.SetParentActive(true);

            Check("ad5-parent-activated-starts-once-with-rest-reset",
                ctrl.State.IsActive &&
                ctrl.State.InitializeSuccessCount == 1 &&
                ctrl.State.RestDeltaTimeResetCount == 1 &&
                ctrl.RestDeltaTime == 0f &&
                jm.AddCount == 1 && jm.RemoveCount == 0,
                "initOk=" + ctrl.State.InitializeSuccessCount +
                " add=" + jm.AddCount + " restDt=" + ctrl.RestDeltaTime);

            // Cancel / destroy while in PendingHierarchy before parent ever activates -> 0 Push, 0 Pop
            var ctrlCancel = new SimDynamicsController("parent_cancel", jm)
            {
                DeferAutoInitialize = true,
                ParentActive = false
            };
            int addBefore = jm.AddCount;
            int remBefore = jm.RemoveCount;
            ctrlCancel.ActivateRuntime();
            ctrlCancel.OnDestroy();
            ctrlCancel.SetParentActive(true); // destroyed/deactivated before parent became active

            Check("ad5-parent-inactive-destroy-cancels-cleanly",
                ctrlCancel.State.InitializeSuccessCount == 0 &&
                jm.AddCount == addBefore &&
                jm.RemoveCount == remBefore,
                "deltaAdd=" + (jm.AddCount - addBefore) + " deltaRem=" + (jm.RemoveCount - remBefore));
        }

        // =========================================================================
        // 4. R07/FK2: FK 中の Cleanup＋構造変更＋L2 ON 連続操作保留と 6 段階単一再接続（優先順 3->2->1）
        // =========================================================================
        public static void FkInPlaceDeferralAndSixStepSingleReconnectR07()
        {
            var dbA = new SimVanillaDb("db_detached_p3", true);
            var dbB = new SimVanillaDb("db_shared_p2", true);
            var dbC = new SimVanillaDb("db_acc_p1", true);
            var dbProtected = new SimVanillaDb("db_protected_off", true);

            var chara = new SimCharaHarness
            {
                CleanupStrength = 0.85f,
                Loop = true,
                Horizontal = true,
                EnableL2 = true,
                GrabConfigured = true,
                StudioSkirtDynamicDbs = new[] { dbA, dbB }
            };
            // Deliberately add instances in 1, 3, 2 order to verify priority 3 -> 2 -> 1 execution!
            chara.BuildTemplate = h =>
            {
                var i1 = new SimInstance("acc_mod", "Mod:Acc:0", false, false, 1, h.JobManager, h.DbLeaseRegistry, dbC);
                var i3 = new SimInstance("bot_det", "Cloth:1", true, true, 3, h.JobManager, h.DbLeaseRegistry, dbA);
                var i2 = new SimInstance("top_shr", "Cloth:0", true, false, 2, h.JobManager, h.DbLeaseRegistry, dbB);
                if (i1.Build(h.Loop, h.Horizontal, h.CleanupStrength, h.EnableL2, false, h.BuildResetRestDeltaTime)) h.Instances.Add(i1);
                if (i3.Build(h.Loop, h.Horizontal, h.CleanupStrength, h.EnableL2, false, h.BuildResetRestDeltaTime)) h.Instances.Add(i3);
                if (i2.Build(h.Loop, h.Horizontal, h.CleanupStrength, h.EnableL2, false, h.BuildResetRestDeltaTime)) h.Instances.Add(i2);
            };

            chara.RebuildNow();
            chara.TickFrame();

            // Enter FK
            var enterDec = chara.OnStudioSkirtFkChanged(true);
            int totalPoseWritesAtFkStart = 0;
            int totalDeformerDisposesAtFkStart = 0;
            int totalUnpausedL2AtFkStart = 0;
            int totalCleanupAppliesAtFkStart = 0;
            int totalSmrSwapsAtFkStart = 0;
            for (int i = 0; i < chara.Instances.Count; i++)
            {
                var inst = chara.Instances[i];
                inst.Controller.RestDeltaTime = 0.004f;
                inst.Controller.LastBonePoseMarker = 99f;
                totalPoseWritesAtFkStart += inst.Controller.BonePoseWriteCount;
                totalDeformerDisposesAtFkStart += inst.DeformerDisposeCount;
                totalUnpausedL2AtFkStart += inst.UnpausedDeformerRegistrationCount;
                totalCleanupAppliesAtFkStart += inst.CleanupApplyCount;
                totalSmrSwapsAtFkStart += inst.DetachedSmrSwapCount;
            }
            int addAtFkStart = chara.JobManager.AddCount;
            int remAtFkStart = chara.JobManager.RemoveCount;

            // Continuous operations DURING FK:
            // (1) Weight Cleanup strength change (0.85 -> 0.40)
            chara.CleanupStrength = 0.40f;
            chara.ApplyParametersInPlace();
            // (2) Topology changes (Loop -> false, Horizontal -> false)
            chara.Loop = false;
            chara.Horizontal = false;
            chara.ApplyParametersInPlace();
            // (3) L2 toggle OFF -> ON during FK
            chara.EnableL2 = false;
            chara.ApplyParametersInPlace();
            chara.EnableL2 = true;
            chara.ApplyParametersInPlace();
            // (4) Duplicate true notification + frame ticks + manual Warp/Settle/Reset calls
            var dupTrueDec = chara.OnStudioSkirtFkChanged(true);
            chara.TickFrame();

            int totalPoseWritesDuringFk = 0;
            int totalDeformerDisposesDuringFk = 0;
            int totalUnpausedL2DuringFk = 0;
            int totalCleanupAppliesDuringFk = 0;
            int totalSmrSwapsDuringFk = 0;
            bool allFkPoseMarkersIntact = true;
            for (int i = 0; i < chara.Instances.Count; i++)
            {
                var inst = chara.Instances[i];
                totalPoseWritesDuringFk += inst.Controller.BonePoseWriteCount;
                totalDeformerDisposesDuringFk += inst.DeformerDisposeCount;
                totalUnpausedL2DuringFk += inst.UnpausedDeformerRegistrationCount;
                totalCleanupAppliesDuringFk += inst.CleanupApplyCount;
                totalSmrSwapsDuringFk += inst.DetachedSmrSwapCount;
                if (inst.Controller.LastBonePoseMarker != 99f) allFkPoseMarkersIntact = false;
            }

            Check("ad5-r07-during-fk-zero-pose-zero-deformer-dispose-zero-l2",
                enterDec == SkirtFkNotificationDecision.EnterFkPause &&
                dupTrueDec == SkirtFkNotificationDecision.SameValueTrueRefreshPause &&
                totalPoseWritesDuringFk == totalPoseWritesAtFkStart &&
                allFkPoseMarkersIntact &&
                totalDeformerDisposesDuringFk == totalDeformerDisposesAtFkStart &&
                totalUnpausedL2DuringFk == totalUnpausedL2AtFkStart &&
                totalCleanupAppliesDuringFk == totalCleanupAppliesAtFkStart &&
                totalSmrSwapsDuringFk == totalSmrSwapsAtFkStart &&
                chara.JobManager.AddCount == addAtFkStart &&
                chara.JobManager.RemoveCount == remAtFkStart &&
                !chara.GrabCurrentlyActive,
                "poseDelta=" + (totalPoseWritesDuringFk - totalPoseWritesAtFkStart) +
                " dispDelta=" + (totalDeformerDisposesDuringFk - totalDeformerDisposesAtFkStart) +
                " l2UnpausedDelta=" + (totalUnpausedL2DuringFk - totalUnpausedL2AtFkStart));

            // Studio re-enables standard skirt DBs right before FK exit notification
            dbA.SetEnabled(true);
            dbB.SetEnabled(true);
            chara.StepTrace.Clear();

            // Exit FK -> must take ONLY ExitFkReconnectExisting (FullBuildExecutionCount stays 1!)
            var exitDec = chara.OnStudioSkirtFkChanged(false);

            // Verify strict 6-step ordering & priority 3 -> 2 -> 1 for Cleanup and Layer 2!
            string expectedOrder = string.Join("|", new[]
            {
                "1:ReconnectDetached:acc_mod",
                "1:ReconnectDetached:bot_det",
                "1:ReconnectDetached:top_shr",
                "2:ApplyConfigNoInit:acc_mod",
                "2:ApplyConfigNoInit:bot_det",
                "2:ApplyConfigNoInit:top_shr",
                "3:DisableOwnedDbs:acc_mod",
                "3:DisableOwnedDbs:bot_det",
                "3:DisableOwnedDbs:top_shr",
                "4:ActivateOnce:acc_mod:ok",
                "4:ActivateOnce:bot_det:ok",
                "4:ActivateOnce:top_shr:ok",
                "5:Cleanup:bot_det:p3",
                "5:Cleanup:top_shr:p2",
                "5:Cleanup:acc_mod:p1",
                "6:Layer2:bot_det:p3",
                "6:Layer2:top_shr:p2",
                "6:Layer2:acc_mod:p1"
            });
            string actualOrder = string.Join("|", chara.StepTrace.ToArray());

            bool allControllersSingleInitAndRestZero = true;
            for (int i = 0; i < chara.Instances.Count; i++)
            {
                var inst = chara.Instances[i];
                if (inst.Controller.State.InitializeSuccessCount != 2 ||
                    inst.Controller.RestDeltaTime != 0f ||
                    inst.Controller.IsLoopRootPoints != false ||
                    inst.Controller.IsComputeStructuralHorizontal != false ||
                    Math.Abs(inst.AppliedCleanupStrength - 0.40f) > 1e-6f ||
                    !inst.DeformersBuilt ||
                    inst.DeformersPaused)
                {
                    allControllersSingleInitAndRestZero = false;
                }
            }

            // Next frame re-acquires Grab lock and integrates
            int grabAcqBefore = chara.GrabLockAcquireCount;
            chara.TickFrame();

            Check("ad5-r07-fk-exit-six-step-single-reconnect-order-and-priority",
                exitDec == SkirtFkNotificationDecision.ExitFkReconnectExisting &&
                chara.FullBuildExecutionCount == 1 &&
                actualOrder == expectedOrder &&
                allControllersSingleInitAndRestZero &&
                (chara.JobManager.AddCount - addAtFkStart) == 3 &&
                (chara.JobManager.RemoveCount - remAtFkStart) == 0 &&
                !dbA.Enabled && !dbB.Enabled && !dbC.Enabled &&
                dbProtected.Enabled &&
                chara.Instances[1].DetachedSmrBoundToClone &&
                chara.GrabCurrentlyActive &&
                chara.GrabLockAcquireCount == grabAcqBefore + 1,
                "decision=" + exitDec +
                " fullBuilds=" + chara.FullBuildExecutionCount +
                " orderMatch=" + (actualOrder == expectedOrder));
        }

        // =========================================================================
        // 5. FK 中の非表示→再表示（新規 Build 単一化 vs 再表示分離）＆ B5 / OFF / 着替え即時解放と旧世代失効
        // =========================================================================
        public static void FkHideShowFullBuildSeparationAndB5ImmediateReleaseR07()
        {
            var dbStd = new SimVanillaDb("db_std", true);
            var dbModBot = new SimVanillaDb("db_mod_bot", true);
            var dbAcc = new SimVanillaDb("db_acc", true);

            var chara = new SimCharaHarness
            {
                CleanupStrength = 0.85f,
                EnableL2 = false,
                GrabConfigured = true,
                StudioSkirtDynamicDbs = new[] { dbStd }
            };
            chara.BuildTemplate = h =>
            {
                if (h.IncludeBot)
                {
                    var std = new SimInstance("skirt", "Cloth:1", true, true, 3, h.JobManager, h.DbLeaseRegistry, dbStd);
                    if (std.Build(h.Loop, h.Horizontal, h.CleanupStrength, h.EnableL2, false, h.BuildResetRestDeltaTime)) h.Instances.Add(std);
                    var modBot = new SimInstance("mod_bot", "Mod:Cloth:1", false, false, 1, h.JobManager, h.DbLeaseRegistry, dbModBot);
                    if (modBot.Build(h.Loop, h.Horizontal, h.CleanupStrength, h.EnableL2, false, h.BuildResetRestDeltaTime)) h.Instances.Add(modBot);
                }
                if (h.IncludeAcc)
                {
                    var acc = new SimInstance("acc", "Mod:Acc:0", false, false, 1, h.JobManager, h.DbLeaseRegistry, dbAcc);
                    if (acc.Build(h.Loop, h.Horizontal, h.CleanupStrength, h.EnableL2, false, h.BuildResetRestDeltaTime)) h.Instances.Add(acc);
                }
            };

            chara.RebuildNow();
            chara.TickFrame();

            // (5a) Enter FK -> Cleanup edit -> Hide (releases safely with 0 FK pose writes) -> Show while STILL in FK ->
            // Structure edit + L2 ON while STILL in FK -> Exit FK => Single FullBuild (1), Reconnect (0)!
            chara.OnStudioSkirtFkChanged(true);
            var oldStdCtrl = chara.Instances[0].Controller;
            var oldModCtrl = chara.Instances[1].Controller;
            var oldAccCtrl = chara.Instances[2].Controller;
            int poseBeforeHide = oldStdCtrl.BonePoseWriteCount + oldModCtrl.BonePoseWriteCount + oldAccCtrl.BonePoseWriteCount;

            chara.CleanupStrength = 0.50f;
            chara.ApplyParametersInPlace();

            // Hide character & trigger RebuildNow while hidden in FK
            chara.IsVisibleAndActive = false;
            chara.RebuildNow();
            int poseAfterHideRelease = oldStdCtrl.BonePoseWriteCount + oldModCtrl.BonePoseWriteCount + oldAccCtrl.BonePoseWriteCount;

            // Show character while STILL in FK! Must NOT Detect / swap SMR / Build / Settle during FK!
            chara.IsVisibleAndActive = true;
            chara.TickFrame();

            // Further Loop/Horizontal + L2 ON changes while still in FK
            chara.Loop = false;
            chara.Horizontal = false;
            chara.EnableL2 = true;
            chara.ApplyParametersInPlace();

            bool zeroBuildWhileStillInFk =
                chara.FullBuildExecutionCount == 1 &&
                chara.Instances.Count == 0 &&
                chara.JobManager.RegisteredCount == 0 &&
                poseAfterHideRelease == poseBeforeHide &&
                chara.FkState.PendingFullBuild &&
                !chara.FkState.PendingInPlaceConfig &&
                !chara.FkState.PendingWeightCleanup;

            // Exit FK -> executes FullBuild ONCE (and Reconnect 0 times)
            int addBeforeExit = chara.JobManager.AddCount;
            int remBeforeExit = chara.JobManager.RemoveCount;
            var exitAfterHideShow = chara.OnStudioSkirtFkChanged(false);
            chara.TickFrame();

            Check("ad5-r07-fk-cleanup-hide-show-structure-l2-single-fullbuild",
                zeroBuildWhileStillInFk &&
                exitAfterHideShow == SkirtFkNotificationDecision.ExitFkFullBuild &&
                chara.FullBuildExecutionCount == 2 &&
                chara.FkState.ResumeFullBuildCount == 1 &&
                chara.FkState.ResumeReconnectCount == 0 &&
                chara.Instances.Count == 3 &&
                (chara.JobManager.AddCount - addBeforeExit) == 3 &&
                (chara.JobManager.RemoveCount - remBeforeExit) == 0 &&
                chara.Instances[0].DeformersBuilt &&
                !chara.Instances[0].DeformersPaused &&
                chara.GrabCurrentlyActive,
                "zeroBuildInFk=" + zeroBuildWhileStillInFk +
                " exit=" + exitAfterHideShow +
                " fullBuilds=" + chara.FullBuildExecutionCount +
                " reconnects=" + chara.FkState.ResumeReconnectCount);

            // (5b) Distinguish FK exit while STILL hidden vs subsequent visibility show (while FK is OFF)
            chara.OnStudioSkirtFkChanged(true);
            chara.IsVisibleAndActive = false;
            chara.RebuildNow();
            int buildsBeforeHiddenExit = chara.FullBuildExecutionCount;
            var hiddenExitDec = chara.OnStudioSkirtFkChanged(false);
            bool zeroBuildWhileHidden =
                hiddenExitDec == SkirtFkNotificationDecision.ExitFkDeferUntilVisible &&
                chara.FullBuildExecutionCount == buildsBeforeHiddenExit &&
                chara.RebuildDeferredUntilVisible;
            chara.IsVisibleAndActive = true;
            chara.TickFrame(); // Now visible while FK is OFF -> builds once!

            Check("ad5-fk-exit-while-hidden-defers-to-later-visible-build",
                zeroBuildWhileHidden &&
                chara.FullBuildExecutionCount == buildsBeforeHiddenExit + 1 &&
                !chara.RebuildDeferredUntilVisible &&
                chara.Instances.Count == 3,
                "hiddenExit=" + hiddenExitDec + " buildsAfterVisible=" + chara.FullBuildExecutionCount);

            // (5c) B5 Include exclusion, Outfit change, and Plugin OFF during FK:
            // Excluded/released immediately (0 FK pose writes) and invalidates stale generation resume flags!
            chara.OnStudioSkirtFkChanged(true);
            chara.CleanupStrength = 0.25f;
            chara.ApplyParametersInPlace(); // queues in-place + cleanup on generation G
            int genBeforeB5 = chara.FkState.Generation;
            var stdCtrlBeforeB5 = chara.Instances[0].Controller;
            var modCtrlBeforeB5 = chara.Instances[1].Controller;
            var accCtrlBeforeB5 = chara.Instances[2].Controller;
            int poseBeforeB5 = stdCtrlBeforeB5.BonePoseWriteCount + modCtrlBeforeB5.BonePoseWriteCount + accCtrlBeforeB5.BonePoseWriteCount;

            // B5: IncludeAcc -> false during FK: acc instance & shared standard component released IMMEDIATELY,
            // independent Mod:Cloth:1 remains paused, dbAcc restored IMMEDIATELY, standard skirt dbStd stays disabled for Studio FK,
            // 0 pose writes and 0 new builds during FK!
            chara.IncludeAcc = false;
            chara.RebuildNow();
            int poseAfterB5 = stdCtrlBeforeB5.BonePoseWriteCount + modCtrlBeforeB5.BonePoseWriteCount + accCtrlBeforeB5.BonePoseWriteCount;
            bool b5ImmediateOk =
                chara.Instances.Count == 1 &&
                chara.Instances[0].SlotKey == "Mod:Cloth:1" &&
                poseAfterB5 == poseBeforeB5 &&
                dbAcc.Enabled &&
                !dbModBot.Enabled &&
                !dbStd.Enabled &&
                chara.FkState.Generation > genBeforeB5 &&
                chara.FkState.PendingFullBuild &&
                !chara.FkState.PendingInPlaceConfig &&
                chara.FullBuildExecutionCount == buildsBeforeHiddenExit + 1;

            // Next, Plugin OFF (ConfigEnabled = false) during FK -> immediate full release + invalidates PendingFullBuild!
            int modPoseBeforeOff = modCtrlBeforeB5.BonePoseWriteCount;
            chara.ConfigEnabled = false;
            chara.ApplyParametersInPlace();
            bool offImmediateOk =
                chara.Instances.Count == 0 &&
                modCtrlBeforeB5.BonePoseWriteCount == modPoseBeforeOff &&
                dbModBot.Enabled &&
                !dbStd.Enabled && // Studio FK still active so skirtDynamic kept disabled
                !chara.FkState.PendingFullBuild &&
                !chara.FkState.PendingInPlaceConfig &&
                !chara.FkState.PendingWeightCleanup;

            // Exit FK while Plugin is OFF -> 0 builds, 0 reconnects!
            var exitWhileOff = chara.OnStudioSkirtFkChanged(false);

            // Re-enable Plugin, build, enter FK, queue changes, then OnOutfitWillChange -> invalidates stale pending
            chara.ConfigEnabled = true;
            chara.IncludeAcc = true;
            chara.RebuildNow();
            chara.OnStudioSkirtFkChanged(true);
            chara.CleanupStrength = 0.70f;
            chara.ApplyParametersInPlace();
            int genBeforeOutfit = chara.FkState.Generation;
            chara.OnOutfitWillChange(true);
            bool outfitInvalidated =
                chara.Instances.Count == 0 &&
                chara.FkState.Generation > genBeforeOutfit &&
                !chara.FkState.PendingFullBuild &&
                !chara.FkState.PendingInPlaceConfig &&
                !chara.FkState.PendingWeightCleanup;

            Check("ad5-b5-off-and-outfit-immediate-release-and-stale-invalidation",
                b5ImmediateOk &&
                offImmediateOk &&
                exitWhileOff == SkirtFkNotificationDecision.IgnoredPluginDisabled &&
                outfitInvalidated,
                "b5=" + b5ImmediateOk + " off=" + offImmediateOk + " outfit=" + outfitInvalidated);
        }

        // =========================================================================
        // 6. 無効点（!HasValidPoints）と初期化失敗の安全ロールバック・再試行・破棄
        // =========================================================================
        public static void InvalidPointsAndInitFailureRollbackRetryAndDestroy()
        {
            // (6a) Standalone controller initialization failure: 0 Push, 0 RestDeltaTime addition, Failed phase, 0 Pop on destroy
            var standaloneJm = new SimJobManager();
            var failCtrl = new SimDynamicsController("fail_init", standaloneJm)
            {
                FailNextJobInitialize = true,
                RestDeltaTime = 0.003f
            };
            bool started = failCtrl.ActivateRuntime(resetRestDeltaTime: false);
            var phaseAfterFail = failCtrl.State.Phase;
            float restAfterFail = failCtrl.RestDeltaTime;
            failCtrl.OnDestroy();

            Check("ad5-init-failure-zero-push-zero-rest-add-zero-pop",
                !started &&
                phaseAfterFail == SkirtControllerRuntimePhase.Failed &&
                failCtrl.State.Phase == SkirtControllerRuntimePhase.Stopped &&
                failCtrl.State.InitializeFailureCount == 1 &&
                failCtrl.State.InitializeSuccessCount == 0 &&
                Math.Abs(restAfterFail - 0.003f) < 1e-7f &&
                !failCtrl.ComponentEnabled &&
                standaloneJm.AddCount == 0 &&
                standaloneJm.RemoveCount == 0,
                "initFail=" + failCtrl.State.InitializeFailureCount +
                " restAfterFail=" + restAfterFail +
                " add=" + standaloneJm.AddCount + " rem=" + standaloneJm.RemoveCount);

            // (6b) Invalid points discovered on FK resume (bone destroyed while paused in FK):
            // Must NOT early-return leaving zombie detached/DB/L2 state; must rollback DB/detached/L2 and schedule retry rebuild!
            var ownedDb = new SimVanillaDb("db_invalid_pt", true);
            var chara = new SimCharaHarness
            {
                EnableL2 = true,
                StudioSkirtDynamicDbs = new[] { ownedDb }
            };
            chara.BuildTemplate = h =>
            {
                var inst = new SimInstance("skirt", "Cloth:1", true, true, 3, h.JobManager, h.DbLeaseRegistry, ownedDb);
                if (inst.Build(h.Loop, h.Horizontal, h.CleanupStrength, h.EnableL2, h.FailNextBuildJobInit, h.BuildResetRestDeltaTime))
                {
                    h.Instances.Add(inst);
                }
            };
            chara.RebuildNow();
            chara.OnStudioSkirtFkChanged(true);

            var brokenInst = chara.Instances[0];
            brokenInst.Controller.HasValidPoints = false; // point destroyed during FK
            int addBeforeInvalidResume = chara.JobManager.AddCount;

            var invalidResumeDec = chara.OnStudioSkirtFkChanged(false);
            bool rolledBackOnInvalidPoints =
                invalidResumeDec == SkirtFkNotificationDecision.ExitFkReconnectExisting &&
                chara.FkState.ResumeFailureFallbackBuildCount == 1 &&
                chara.Instances.Count == 0 &&
                brokenInst.TornDown &&
                brokenInst.DetachedDisposed &&
                !brokenInst.DetachedSmrBoundToClone &&
                !brokenInst.DeformersBuilt &&
                ownedDb.Enabled &&
                chara.JobManager.AddCount == addBeforeInvalidResume &&
                chara.RebuildPending;

            // Next tick runs scheduled fallback rebuild -> recovers cleanly!
            chara.TickFrame(); // decrements delay 1 -> 0
            chara.TickFrame(); // executes RebuildNow -> succeeds!

            Check("ad5-invalid-points-on-fk-resume-rolls-back-and-retries",
                rolledBackOnInvalidPoints &&
                chara.Instances.Count == 1 &&
                chara.Instances[0].Controller.State.IsActive &&
                !ownedDb.Enabled &&
                chara.JobManager.RegisteredCount == 1,
                "rolledBack=" + rolledBackOnInvalidPoints +
                " recoveredInstances=" + chara.Instances.Count);

            // (6c) Job.Initialize failure on FK resume -> safe rollback + retry recovery
            chara.OnStudioSkirtFkChanged(true);
            var failResumeInst = chara.Instances[0];
            failResumeInst.Controller.FailNextJobInitialize = true;
            failResumeInst.Controller.RestDeltaTime = 0.002f;
            int addBeforeFailResume = chara.JobManager.AddCount;

            chara.OnStudioSkirtFkChanged(false);
            bool rolledBackOnInitFail =
                chara.FkState.ResumeFailureFallbackBuildCount == 2 &&
                chara.Instances.Count == 0 &&
                failResumeInst.TornDown &&
                failResumeInst.DetachedDisposed &&
                Math.Abs(failResumeInst.Controller.RestDeltaTime - 0.002f) < 1e-7f &&
                ownedDb.Enabled &&
                chara.JobManager.AddCount == addBeforeFailResume &&
                chara.RebuildPending;

            chara.TickFrame();
            chara.TickFrame();

            Check("ad5-job-init-failure-on-fk-resume-rolls-back-and-retries",
                rolledBackOnInitFail &&
                chara.Instances.Count == 1 &&
                chara.Instances[0].Controller.State.IsActive &&
                chara.JobManager.RegisteredCount == 1,
                "rolledBack=" + rolledBackOnInitFail +
                " recovered=" + (chara.Instances.Count == 1));
        }

        // =========================================================================
        // 7. 通常稼働中（非 FK）の意図的再初期化（ImmediateParameterReflection）維持 vs 非稼働時 InitializeAll 抑止
        // =========================================================================
        public static void NormalActiveIntentionalReinitVsInactiveNoInit()
        {
            var jm = new SimJobManager();
            var ctrl = new SimDynamicsController("normal_reinit", jm);
            ctrl.ActivateRuntime();

            Check("ad5-normal-active-start",
                ctrl.State.InitializeSuccessCount == 1 &&
                jm.AddCount == 1 && jm.RemoveCount == 0 && jm.RegisteredCount == 1,
                "add=" + jm.AddCount);

            // Intentional topology change while normally active -> Pop 1 + Init 1 + Push 1
            ctrl.UpdateJointConnection(loop: false, horizontal: true);
            bool reflected = ctrl.ImmediateParameterReflection();

            Check("ad5-normal-active-intentional-force-reinit",
                reflected &&
                ctrl.State.ForceReinitCount == 1 &&
                ctrl.State.InitializeSuccessCount == 2 &&
                jm.AddCount == 2 &&
                jm.RemoveCount == 1 &&
                jm.RegisteredCount == 1,
                "forceReinit=" + ctrl.State.ForceReinitCount +
                " initOk=" + ctrl.State.InitializeSuccessCount +
                " add=" + jm.AddCount + " rem=" + jm.RemoveCount);

            // While paused/stopped, calling ImmediateParameterReflection must NOT run InitializeAll, Push, or write poses!
            ctrl.PauseRuntimeForFk();
            int initWhileStopped = ctrl.State.InitializeSuccessCount;
            int poseWhileStopped = ctrl.BonePoseWriteCount;
            int addWhileStopped = jm.AddCount;
            float restWhileStopped = ctrl.RestDeltaTime;

            bool inactiveReflected = ctrl.ImmediateParameterReflection();

            Check("ad5-inactive-immediate-reflection-does-not-init-or-write-pose",
                !inactiveReflected &&
                ctrl.State.InitializeSuccessCount == initWhileStopped &&
                ctrl.BonePoseWriteCount == poseWhileStopped &&
                jm.AddCount == addWhileStopped &&
                ctrl.RestDeltaTime == restWhileStopped &&
                !ctrl.IsJobInitialized,
                "inactiveReflected=" + inactiveReflected +
                " poseDelta=" + (ctrl.BonePoseWriteCount - poseWhileStopped));
        }

        // =========================================================================
        // 8. LOG1: RebuildNow 広い catch の [Rebuild] Rebuild failed: 接頭辞（Apply failed と非混同）と全解放
        // =========================================================================
        public static void RebuildNowWideCatchLogPrefixLog1()
        {
            var ownedDb = new SimVanillaDb("db_log1", true);
            var chara = new SimCharaHarness();
            chara.BuildTemplate = h =>
            {
                var inst = new SimInstance("skirt", "Cloth:1", true, true, 3, h.JobManager, h.DbLeaseRegistry, ownedDb);
                if (inst.Build(h.Loop, h.Horizontal, h.CleanupStrength, h.EnableL2, false, h.BuildResetRestDeltaTime)) h.Instances.Add(inst);
            };
            chara.RebuildNow();

            int releasesBefore = chara.ReleaseAllCount;
            chara.ThrowInRebuildNowCore = true;
            chara.RebuildNow();

            string logged = chara.ErrorLogs.Count == 1 ? chara.ErrorLogs[0] : string.Empty;
            bool prefixExact =
                chara.ErrorLogs.Count == 1 &&
                logged.StartsWith("[Rebuild] Rebuild failed: ", StringComparison.Ordinal) &&
                logged.IndexOf("[WeightCleanup]", StringComparison.Ordinal) < 0 &&
                logged.IndexOf("simulated mesh/detect failure during RebuildNowCore", StringComparison.Ordinal) >= 0 &&
                SkirtFkLifecycleState.WeightCleanupApplyFailedLogPrefix == "[WeightCleanup] Apply failed: ";

            bool releasedSafely =
                chara.ReleaseAllCount == releasesBefore + 1 &&
                chara.LastReleaseRestoreDbArg &&
                chara.Instances.Count == 0 &&
                ownedDb.Enabled;

            Check("ad5-log1-rebuild-failed-prefix-and-safe-release",
                prefixExact && releasedSafely,
                "log=" + (logged.Length > 72 ? logged.Substring(0, 72) + "..." : logged) +
                " released=" + releasedSafely);
        }

        // =========================================================================
        // 9. P1-01: FK 中の解放で保護 DB・未所有 DB へプラグインから 0 回も書き込まない
        // =========================================================================
        public static void ProtectedDbMixedInStudioSkirtDynamicP101()
        {
            var ownedDb = new SimVanillaDb("db_owned_bot", enabled: true);
            var unownedAlreadyFalseDb = new SimVanillaDb("db_unowned_already_false", enabled: false);
            var protectedDb = new SimVanillaDb("db_protected_top_off", enabled: true);
            var foreignDb = new SimVanillaDb("db_foreign_other_slot", enabled: true);

            var chara = new SimCharaHarness
            {
                StudioSkirtDynamicDbs = new[] { ownedDb, unownedAlreadyFalseDb, protectedDb, foreignDb }
            };
            chara.StudioFkQuerySource = () => chara.IsStudioSkirtFkActive;
            chara.BuildTemplate = h =>
            {
                var inst = new SimInstance("skirt", "Cloth:1", true, true, 3, h.JobManager, h.DbLeaseRegistry, ownedDb);
                if (inst.Build(h.Loop, h.Horizontal, h.CleanupStrength, h.EnableL2)) h.Instances.Add(inst);
            };

            chara.RebuildNow();

            // FK ON のまま Include 除外・全解放・同値 false を通す。
            chara.OnStudioSkirtFkChanged(true);

            int protPluginWritesAtFk = protectedDb.PluginDisableWriteCount + protectedDb.PluginEnableWriteCount;
            int foreignPluginWritesAtFk = foreignDb.PluginDisableWriteCount + foreignDb.PluginEnableWriteCount;
            int alreadyFalsePluginWritesAtFk =
                unownedAlreadyFalseDb.PluginDisableWriteCount + unownedAlreadyFalseDb.PluginEnableWriteCount;

            // (9a) 実体数 0 での ReleaseAllSafe(true)
            chara.ReleaseAllSafe(true);

            bool finalValuesOk =
                !ownedDb.Enabled &&                 // 復元された管理対象は FK 中のため再停止
                !unownedAlreadyFalseDb.Enabled &&   // 未所有かつ既に false は元のまま
                protectedDb.Enabled &&              // 保護 DB は元のまま
                foreignDb.Enabled;                  // 未所有 DB は元のまま

            bool setterCountsOk =
                (protectedDb.PluginDisableWriteCount + protectedDb.PluginEnableWriteCount) == protPluginWritesAtFk &&
                (foreignDb.PluginDisableWriteCount + foreignDb.PluginEnableWriteCount) == foreignPluginWritesAtFk &&
                (unownedAlreadyFalseDb.PluginDisableWriteCount + unownedAlreadyFalseDb.PluginEnableWriteCount)
                    == alreadyFalsePluginWritesAtFk;

            Check("ad5-p101-release-all-safe-protected-db-zero-plugin-writes",
                chara.Instances.Count == 0 && finalValuesOk && setterCountsOk,
                "final(owned=" + ownedDb.Enabled + " unownedFalse=" + unownedAlreadyFalseDb.Enabled +
                " protected=" + protectedDb.Enabled + " foreign=" + foreignDb.Enabled + ")" +
                " pluginWriteDelta(protected=" +
                (protectedDb.PluginDisableWriteCount + protectedDb.PluginEnableWriteCount - protPluginWritesAtFk) +
                " foreign=" +
                (foreignDb.PluginDisableWriteCount + foreignDb.PluginEnableWriteCount - foreignPluginWritesAtFk) +
                " unownedFalse=" +
                (unownedAlreadyFalseDb.PluginDisableWriteCount + unownedAlreadyFalseDb.PluginEnableWriteCount
                    - alreadyFalsePluginWritesAtFk) + ")");

            // (9b) B5 Include 除外: 解放した実体の管理対象だけを再停止し、残存実体の DB には書かない。
            var b5OwnedDb = new SimVanillaDb("db_b5_owned", enabled: true);
            var b5KeptDb = new SimVanillaDb("db_b5_kept", enabled: true);
            var b5ProtectedDb = new SimVanillaDb("db_b5_protected", enabled: true);
            var b5Chara = new SimCharaHarness
            {
                StudioSkirtDynamicDbs = new[] { b5OwnedDb, b5KeptDb, b5ProtectedDb }
            };
            b5Chara.StudioFkQuerySource = () => b5Chara.IsStudioSkirtFkActive;
            b5Chara.BuildTemplate = h =>
            {
                if (h.IncludeAcc)
                {
                    var acc = new SimInstance("acc", "Mod:Acc:0", false, false, 1, h.JobManager, h.DbLeaseRegistry, b5OwnedDb);
                    if (acc.Build(h.Loop, h.Horizontal, h.CleanupStrength, h.EnableL2)) h.Instances.Add(acc);
                }
                var modBot = new SimInstance("mod_bot", "Mod:Cloth:1", false, false, 2, h.JobManager, h.DbLeaseRegistry, b5KeptDb);
                if (modBot.Build(h.Loop, h.Horizontal, h.CleanupStrength, h.EnableL2)) h.Instances.Add(modBot);
            };

            b5Chara.RebuildNow();
            b5Chara.OnStudioSkirtFkChanged(true);

            int keptPluginWritesAtFk = b5KeptDb.PluginDisableWriteCount + b5KeptDb.PluginEnableWriteCount;
            int b5ProtPluginWritesAtFk = b5ProtectedDb.PluginDisableWriteCount + b5ProtectedDb.PluginEnableWriteCount;

            b5Chara.IncludeAcc = false;
            b5Chara.RebuildNow(); // B5: 除外実体だけを即時解放（待機前）

            Check("ad5-p101-b5-exclusion-only-restored-managed-dbs",
                b5Chara.Instances.Count == 1 &&
                b5Chara.Instances[0].SlotKey == "Mod:Cloth:1" &&
                !b5OwnedDb.Enabled &&
                !b5KeptDb.Enabled &&
                b5ProtectedDb.Enabled &&
                (b5KeptDb.PluginDisableWriteCount + b5KeptDb.PluginEnableWriteCount) == keptPluginWritesAtFk &&
                (b5ProtectedDb.PluginDisableWriteCount + b5ProtectedDb.PluginEnableWriteCount) == b5ProtPluginWritesAtFk,
                "keptPluginWriteDelta=" +
                (b5KeptDb.PluginDisableWriteCount + b5KeptDb.PluginEnableWriteCount - keptPluginWritesAtFk) +
                " protectedPluginWriteDelta=" +
                (b5ProtectedDb.PluginDisableWriteCount + b5ProtectedDb.PluginEnableWriteCount - b5ProtPluginWritesAtFk) +
                " owned=" + b5OwnedDb.Enabled + " kept=" + b5KeptDb.Enabled);
        }

        // =========================================================================
        // 10. P1-02: アクセサリー待機中の重複 false で旧実体を再起動しない（準備後に新規 Build 1 回のみ）
        // =========================================================================
        public static void AccessoryWaitDuplicateFalseKeepsSingleNewBuildP102()
        {
            var ownedDb = new SimVanillaDb("db_acc_wait", enabled: true);
            var chara = new SimCharaHarness
            {
                EnableL2 = true,
                StudioSkirtDynamicDbs = new[] { ownedDb }
            };
            chara.StudioFkQuerySource = () => chara.IsStudioSkirtFkActive;
            chara.BuildTemplate = h =>
            {
                var inst = new SimInstance("skirt", "Cloth:1", true, true, 3, h.JobManager, h.DbLeaseRegistry, ownedDb);
                if (inst.Build(h.Loop, h.Horizontal, h.CleanupStrength, h.EnableL2, false, h.BuildResetRestDeltaTime))
                {
                    h.Instances.Add(inst);
                }
            };

            chara.RebuildNow();
            chara.TickFrame();

            // FK ON で実体を残したまま最大深度を変更 -> 新規 Build が保留される。
            chara.OnStudioSkirtFkChanged(true);
            chara.RebuildNow();

            var oldInst = chara.Instances[0];
            var oldCtrl = oldInst.Controller;
            int initAtFk = oldCtrl.State.InitializeSuccessCount;
            int pushAtFk = oldCtrl.State.PushCount;
            int restResetAtFk = oldCtrl.State.RestDeltaTimeResetCount;
            int addAtFk = chara.JobManager.AddCount;
            int remAtFk = chara.JobManager.RemoveCount;

            // アクセサリー未準備のまま FK 解除 -> 1 回目の false は新規 Build を選び待機へ入る。
            chara.HasUnreadyAccessorySlots = true;
            var firstFalse = chara.OnStudioSkirtFkChanged(false);

            bool firstFalseWaitOk =
                firstFalse == SkirtFkNotificationDecision.ExitFkFullBuild &&
                chara.FullBuildExecutionCount == 1 &&
                chara.FkState.ResumeFullBuildCount == 1 &&
                chara.FkState.ResumeReconnectCount == 0 &&
                chara.FkState.PendingFullBuild &&
                chara.AccessoryReadyWaitActive &&
                chara.RebuildPending &&
                chara.Instances.Count == 1 &&
                ReferenceEquals(chara.Instances[0], oldInst);

            // 待機中に届いた同値 false（内外両 postfix の 2 回目）。
            var secondFalse = chara.OnStudioSkirtFkChanged(false);

            bool duplicateFalseNoReconnect =
                secondFalse == SkirtFkNotificationDecision.ExitFkFullBuild &&
                chara.FkState.ResumeReconnectCount == 0 &&
                chara.FkState.ResumeFullBuildCount == 1 &&
                chara.FullBuildExecutionCount == 1 &&
                ReferenceEquals(chara.Instances[0], oldInst) &&
                oldCtrl.State.InitializeSuccessCount == initAtFk &&
                oldCtrl.State.PushCount == pushAtFk &&
                oldCtrl.State.RestDeltaTimeResetCount == restResetAtFk &&
                chara.JobManager.AddCount == addAtFk &&
                chara.JobManager.RemoveCount == remAtFk &&
                oldInst.PausedForFk;

            // 準備完了後の新規 Build は 1 回だけ。
            chara.HasUnreadyAccessorySlots = false;
            chara.TickFrame();
            chara.TickFrame();
            chara.TickFrame();
            chara.TickFrame();

            Check("ad5-p102-accessory-wait-duplicate-false-keeps-single-new-build",
                firstFalseWaitOk && duplicateFalseNoReconnect &&
                chara.FullBuildExecutionCount == 2 &&
                chara.FkState.ResumeFullBuildCount == 1 &&
                chara.FkState.ResumeReconnectCount == 0 &&
                !chara.FkState.PendingFullBuild &&
                chara.Instances.Count == 1 &&
                !ReferenceEquals(chara.Instances[0], oldInst),
                "firstWait=" + firstFalseWaitOk + " dupNoReconnect=" + duplicateFalseNoReconnect +
                " fullBuilds=" + chara.FullBuildExecutionCount +
                " reconnects=" + chara.FkState.ResumeReconnectCount);
        }

        // =========================================================================
        // 11. P1-04: 複数実体の途中で false と例外を別々に注入 -> ロールバック＋再試行 1 回
        // =========================================================================
        public static void FkResumeMixedFalseAndExceptionRollbackP104()
        {
            var dbP3 = new SimVanillaDb("db_mix_p3", enabled: true);
            var dbP2 = new SimVanillaDb("db_mix_p2", enabled: true);
            var dbP1 = new SimVanillaDb("db_mix_p1", enabled: true);

            var chara = new SimCharaHarness
            {
                EnableL2 = true,
                StudioSkirtDynamicDbs = new[] { dbP3, dbP2, dbP1 }
            };
            chara.StudioFkQuerySource = () => chara.IsStudioSkirtFkActive;
            chara.BuildTemplate = h =>
            {
                var i0 = new SimInstance("bot_det", "Cloth:1", true, true, 3, h.JobManager, h.DbLeaseRegistry, dbP3);
                var i1 = new SimInstance("top_shr", "Cloth:0", true, true, 2, h.JobManager, h.DbLeaseRegistry, dbP2);
                var i2 = new SimInstance("acc_mod", "Mod:Acc:0", false, true, 1, h.JobManager, h.DbLeaseRegistry, dbP1);
                if (i0.Build(h.Loop, h.Horizontal, h.CleanupStrength, h.EnableL2)) h.Instances.Add(i0);
                if (i1.Build(h.Loop, h.Horizontal, h.CleanupStrength, h.EnableL2)) h.Instances.Add(i1);
                if (i2.Build(h.Loop, h.Horizontal, h.CleanupStrength, h.EnableL2)) h.Instances.Add(i2);
            };

            chara.RebuildNow();
            chara.TickFrame();
            chara.OnStudioSkirtFkChanged(true);

            var okInst = chara.Instances[0];
            var falseInst = chara.Instances[1];
            var throwInst = chara.Instances[2];
            falseInst.Controller.FailNextJobInitialize = true;  // Step 4 が false を返す
            throwInst.ThrowOnFkResumeActivate = true;           // Step 4 が例外を投げる
            chara.ErrorLogs.Clear();

            bool propagated = false;
            SkirtFkNotificationDecision decision = SkirtFkNotificationDecision.IgnoredPluginDisabled;
            try
            {
                decision = chara.OnStudioSkirtFkChanged(false);
            }
            catch (Exception)
            {
                propagated = true;
            }

            string logged = chara.ErrorLogs.Count == 1 ? chara.ErrorLogs[0] : string.Empty;
            bool logOk =
                chara.ErrorLogs.Count == 1 &&
                logged.StartsWith(SkirtFkLifecycleState.FkResumeFailedLogPrefix, StringComparison.Ordinal) &&
                logged.IndexOf("simulated Step 4 initialization failure", StringComparison.Ordinal) >= 0;

            bool rolledBack =
                !propagated &&
                decision == SkirtFkNotificationDecision.ExitFkReconnectExisting &&
                chara.FkState.ResumeFailureFallbackBuildCount == 1 &&
                chara.RebuildPending &&
                chara.Instances.Count == 1 &&
                ReferenceEquals(chara.Instances[0], okInst) &&
                !okInst.PausedForFk &&
                falseInst.TornDown && falseInst.DetachedDisposed && !falseInst.DetachedSmrBoundToClone && !falseInst.DeformersBuilt &&
                throwInst.TornDown && throwInst.DetachedDisposed && !throwInst.DetachedSmrBoundToClone && !throwInst.DeformersBuilt &&
                !dbP3.Enabled && dbP2.Enabled && dbP1.Enabled;

            chara.TickFrame();
            chara.TickFrame();

            Check("ad5-p104-mixed-false-and-exception-rollback-and-single-retry",
                rolledBack && logOk &&
                chara.Instances.Count == 3 &&
                chara.FullBuildExecutionCount == 2 &&
                !chara.RebuildPending,
                "propagated=" + propagated + " logOk=" + logOk + " rolledBack=" + rolledBack +
                " recovered=" + chara.Instances.Count + " fullBuilds=" + chara.FullBuildExecutionCount);
        }

        // =========================================================================
        // 12. P2-07: FK 解除由来の Build は AutoSettleOnInit OFF でも残時間を 0 にする
        // =========================================================================
        public static void FkReleaseBuildZeroesRestDeltaTimeP207()
        {
            var ownedDb = new SimVanillaDb("db_rest_dt", enabled: true);
            var chara = new SimCharaHarness
            {
                AutoSettleOnInit = false,
                StudioSkirtDynamicDbs = new[] { ownedDb }
            };
            chara.StudioFkQuerySource = () => chara.IsStudioSkirtFkActive;
            chara.BuildTemplate = h =>
            {
                var inst = new SimInstance("skirt", "Cloth:1", true, true, 3, h.JobManager, h.DbLeaseRegistry, ownedDb)
                {
                    AutoSettleOnInit = h.AutoSettleOnInit
                };
                if (inst.Build(h.Loop, h.Horizontal, h.CleanupStrength, h.EnableL2, false, h.BuildResetRestDeltaTime))
                {
                    h.Instances.Add(inst);
                }
            };

            // (12a) 通常の初回起動: 初期時間を加算し、ゼロ化しない。
            chara.RebuildNow();
            var firstCtrl = chara.Instances[0].Controller;
            float firstRest = firstCtrl.RestDeltaTime;
            bool normalFirstStartOk =
                Math.Abs(firstRest - (1f / 60f)) < 1e-6f &&
                firstCtrl.InitialRestDeltaTimeAccumulateCount == 1 &&
                firstCtrl.State.RestDeltaTimeResetCount == 0;

            // (12b) FK 解除由来の新規 Build: AutoSettleOnInit OFF でも残時間を 0 にする。
            chara.OnStudioSkirtFkChanged(true);
            chara.RebuildNow(); // FK 中は保留
            var exitDecision = chara.OnStudioSkirtFkChanged(false);
            var resumeCtrl = chara.Instances[0].Controller;

            Check("ad5-p207-fk-release-build-zeroes-rest-delta-time",
                normalFirstStartOk &&
                exitDecision == SkirtFkNotificationDecision.ExitFkFullBuild &&
                !chara.BuildResetRestDeltaTime == false &&
                resumeCtrl.RestDeltaTime == 0f &&
                resumeCtrl.State.RestDeltaTimeResetCount == 1 &&
                resumeCtrl.InitialRestDeltaTimeAccumulateCount == 0 &&
                !ReferenceEquals(resumeCtrl, firstCtrl),
                "normalFirstRest=" + firstRest +
                " normalAccumulates=" + firstCtrl.InitialRestDeltaTimeAccumulateCount +
                " fkReleaseRest=" + resumeCtrl.RestDeltaTime +
                " fkReleaseResets=" + resumeCtrl.State.RestDeltaTimeResetCount);
        }
    }
}
