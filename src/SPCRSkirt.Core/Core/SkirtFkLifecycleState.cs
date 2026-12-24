using System;

namespace SPCRSkirt.Core
{
    /// <summary>
    /// Studio スカート FK フック通知受信シンク（ゼロボクシング構造体ディスパッチ用）。
    /// </summary>
    public interface ISkirtStudioFkNotificationSink
    {
        void OnStudioSkirtFkChanged(bool active);
    }

    /// <summary>
    /// Studio <c>OCIChar.ActiveFK</c> / <c>OCIChar.ActiveKinematicMode</c> 両フックの純 C# 判定・通知ディスパッチ（FK1/FK2/ad5）。
    /// </summary>
    public static class SkirtStudioFkHookLogic
    {
        public static bool ComputeIsSkirtFkEnabled(
            bool hasCharInfo,
            bool enableFk,
            int skirtPartIndex,
            bool[] activeFk)
        {
            return hasCharInfo
                && enableFk
                && activeFk != null
                && skirtPartIndex >= 0
                && skirtPartIndex < activeFk.Length
                && activeFk[skirtPartIndex];
        }

        public static bool ShouldNotifyOnActiveFk(int boneGroupFlags, int skirtGroupBit, bool hasCharInfo)
        {
            return hasCharInfo && skirtGroupBit != 0 && (boneGroupFlags & skirtGroupBit) != 0;
        }

        public static bool ShouldNotifyOnActiveKinematicMode(int kinematicMode, int fkModeValue, bool hasCharInfo)
        {
            return hasCharInfo && kinematicMode == fkModeValue;
        }

        public static bool TryDispatchActiveFkHook<TSink>(
            int boneGroupFlags,
            int skirtGroupBit,
            bool hasCharInfo,
            bool enableFk,
            int skirtPartIndex,
            bool[] activeFk,
            ref TSink sink)
            where TSink : struct, ISkirtStudioFkNotificationSink
        {
            if (!ShouldNotifyOnActiveFk(boneGroupFlags, skirtGroupBit, hasCharInfo))
                return false;

            bool active = ComputeIsSkirtFkEnabled(true, enableFk, skirtPartIndex, activeFk);
            sink.OnStudioSkirtFkChanged(active);
            return true;
        }

        public static bool TryDispatchActiveKinematicModeHook<TSink>(
            int kinematicMode,
            int fkModeValue,
            bool hasCharInfo,
            bool enableFk,
            int skirtPartIndex,
            bool[] activeFk,
            ref TSink sink)
            where TSink : struct, ISkirtStudioFkNotificationSink
        {
            if (!ShouldNotifyOnActiveKinematicMode(kinematicMode, fkModeValue, hasCharInfo))
                return false;

            bool active = ComputeIsSkirtFkEnabled(true, enableFk, skirtPartIndex, activeFk);
            sink.OnStudioSkirtFkChanged(active);
            return true;
        }
    }

    /// <summary>
    /// <c>SPCRJointDynamicsController</c> の稼働状態フェーズ（FK1）。
    /// 初回遅延・階層非アクティブ時保留・起動中同期再入ガード・稼働中・停止・失敗を厳密に分離する。
    /// </summary>
    public enum SkirtControllerRuntimePhase
    {
        Stopped = 0,
        PendingHierarchy = 1,
        Activating = 2,
        Active = 3,
        Failed = 4
    }

    /// <summary>
    /// <c>SPCRJointDynamicsController</c> 開始試行の結果分類（FK1/ad5）。
    /// </summary>
    public enum SkirtControllerStartResult
    {
        AlreadyActiveNoOp = 0,
        DeferredInitialOnEnable = 1,
        BlockedFkPauseOnEnable = 2,
        BlockedSynchronousReentry = 3,
        DeferredUntilHierarchyActive = 4,
        Activated = 5,
        Failed = 6
    }

    /// <summary>
    /// <c>SPCRJointDynamicsController</c> と純 C# 状態機械の境界アダプタ（値型実装によりゼロ GC）。
    /// </summary>
    public interface ISkirtControllerRuntimeHost
    {
        bool HasValidPointsAndRoot();
        void CaptureInitialPointLocalsIfNeeded();
        bool IsGameObjectActiveSelf { get; }
        bool IsActiveInHierarchy { get; }
        bool IsComponentEnabled { get; }
        void SetGameObjectActive(bool active);
        void SetComponentEnabled(bool enabled);
        bool TryInitializeJobCore();
        void UninitializeJobCore();
        void ResetRestDeltaTimeToZero();
        void AccumulateInitialRestDeltaTime();
        void ResetActivationTimingState();
        void PushToJobManager();
        void PopFromJobManager();
    }

    /// <summary>
    /// <c>SPCRJointDynamicsController</c> の冪等起動・同期再入遮断・<c>_RestDeltaTime = 0f</c> リセット状態機械（FK1）。
    /// </summary>
    public struct SkirtControllerRuntimeState
    {
        public SkirtControllerRuntimePhase Phase;
        public bool HasActivatedOnce;
        public bool IsFkPaused;
        public bool PendingResetRestDeltaTime;
        private bool _isDeactivating;

        // 診断・オフライン検証用カウンタ（ゼロ GC 値型フィールド）
        public int ActivationRequestCount;
        public int DeferredInitialOnEnableCount;
        public int ReentryBlockedCount;
        public int HierarchyDeferredCount;
        public int InitializeSuccessCount;
        public int InitializeFailureCount;
        public int PushCount;
        public int PopCount;
        public int RestDeltaTimeResetCount;
        public int ForceReinitCount;

        public bool IsActive
        {
            get { return Phase == SkirtControllerRuntimePhase.Active; }
        }

        public bool IsActivating
        {
            get { return Phase == SkirtControllerRuntimePhase.Activating; }
        }

        /// <summary>
        /// <c>OnEnable()</c> と明示 <c>ActivateRuntime()</c> / <c>ForceReinitializeRuntime()</c> を統合した単一の冪等開始関数。
        /// <c>SetGameObjectActive(true)</c> / <c>enabled = true</c> より前に <see cref="SkirtControllerRuntimePhase.Activating"/>
        /// ガードを立てることで、同期 <c>OnEnable()</c> 再入による二重初期化・二重 <c>Push</c> を構造的に遮断する。
        /// </summary>
        public SkirtControllerStartResult TryStart<THost>(
            ref THost host,
            bool forceReinit,
            bool resetRestDeltaTime,
            bool fromOnEnable,
            bool deferAutoInitialize)
            where THost : struct, ISkirtControllerRuntimeHost
        {
            if (Phase == SkirtControllerRuntimePhase.Activating || _isDeactivating)
            {
                ReentryBlockedCount++;
                return SkirtControllerStartResult.BlockedSynchronousReentry;
            }

            if (fromOnEnable)
            {
                if (IsFkPaused)
                {
                    return SkirtControllerStartResult.BlockedFkPauseOnEnable;
                }
                if (Phase != SkirtControllerRuntimePhase.PendingHierarchy &&
                    deferAutoInitialize &&
                    !HasActivatedOnce)
                {
                    DeferredInitialOnEnableCount++;
                    return SkirtControllerStartResult.DeferredInitialOnEnable;
                }
            }

            ActivationRequestCount++;

            if (Phase == SkirtControllerRuntimePhase.Active)
            {
                if (!forceReinit)
                {
                    // 既に稼働中（外側 enabled = true で先に OnEnable が起動完了した直後の明示 ActivateRuntime 等）は
                    // Pop/再初期化/再 Push を行わず冪等に終了する。FK 復帰指定があれば _RestDeltaTime = 0f のみ保証する。
                    if (resetRestDeltaTime)
                    {
                        host.ResetRestDeltaTimeToZero();
                        RestDeltaTimeResetCount++;
                    }
                    PendingResetRestDeltaTime = false;
                    return SkirtControllerStartResult.AlreadyActiveNoOp;
                }

                ForceReinitCount++;
                Deactivate(ref host);
            }

            bool effectiveResetRestDt = resetRestDeltaTime || PendingResetRestDeltaTime;
            if (!fromOnEnable)
            {
                IsFkPaused = false;
            }

            if (!host.HasValidPointsAndRoot())
            {
                FailAndEnsureStopped(ref host);
                return SkirtControllerStartResult.Failed;
            }

            // 有効化（SetActive / enabled = true）より前に「起動中」ガードを立てる（FK1 絶対条件）。
            Phase = SkirtControllerRuntimePhase.Activating;
            host.CaptureInitialPointLocalsIfNeeded();

            if (!fromOnEnable)
            {
                if (!host.IsGameObjectActiveSelf) host.SetGameObjectActive(true);
                if (!host.IsComponentEnabled) host.SetComponentEnabled(true);
            }

            // 親階層が非アクティブな場合は初期化・Push を行わず保留し、親有効化時の OnEnable で 1 回だけ起動する。
            if (!host.IsActiveInHierarchy)
            {
                PendingResetRestDeltaTime = effectiveResetRestDt;
                Phase = SkirtControllerRuntimePhase.PendingHierarchy;
                HierarchyDeferredCount++;
                return SkirtControllerStartResult.DeferredUntilHierarchyActive;
            }

            bool initOk = false;
            try
            {
                initOk = host.TryInitializeJobCore();
            }
            finally
            {
                if (!initOk)
                {
                    FailAndEnsureStopped(ref host);
                }
            }

            if (!initOk)
            {
                return SkirtControllerStartResult.Failed;
            }

            PendingResetRestDeltaTime = false;
            if (effectiveResetRestDt)
            {
                host.ResetRestDeltaTimeToZero();
                RestDeltaTimeResetCount++;
            }
            else
            {
                host.AccumulateInitialRestDeltaTime();
            }

            host.ResetActivationTimingState();
            host.PushToJobManager();
            PushCount++;
            InitializeSuccessCount++;
            HasActivatedOnce = true;
            Phase = SkirtControllerRuntimePhase.Active;
            return SkirtControllerStartResult.Activated;
        }

        /// <summary>
        /// 稼働停止（<c>Pop</c> は稼働中だった場合の最大 1 回のみ）。保留中状態も安全に解除する。
        /// </summary>
        public void Deactivate<THost>(ref THost host)
            where THost : struct, ISkirtControllerRuntimeHost
        {
            if (_isDeactivating) return;
            _isDeactivating = true;
            try
            {
                bool wasActive = Phase == SkirtControllerRuntimePhase.Active;
                PendingResetRestDeltaTime = false;
                Phase = SkirtControllerRuntimePhase.Stopped;
                if (wasActive)
                {
                    host.PopFromJobManager();
                    PopCount++;
                }
                host.UninitializeJobCore();
            }
            finally
            {
                _isDeactivating = false;
            }
        }

        /// <summary>
        /// FK 一時停止へ入る：自動 <c>OnEnable</c> 再開をブロックし、稼働中なら 1 回だけ <c>Pop</c>＋解放して無効化する。
        /// </summary>
        public void PauseForFk<THost>(ref THost host)
            where THost : struct, ISkirtControllerRuntimeHost
        {
            IsFkPaused = true;
            Deactivate(ref host);
            _isDeactivating = true;
            try
            {
                if (host.IsComponentEnabled) host.SetComponentEnabled(false);
            }
            finally
            {
                _isDeactivating = false;
            }
        }

        /// <summary>
        /// FK 復帰（<c>true -&gt; false</c>）：冪等に 1 回だけ初期化・<c>Push</c> し、成功時に <c>_RestDeltaTime = 0f</c> へリセットする。
        /// </summary>
        public SkirtControllerStartResult ResumeFromFk<THost>(ref THost host, bool deferAutoInitialize)
            where THost : struct, ISkirtControllerRuntimeHost
        {
            IsFkPaused = false;
            return TryStart(
                ref host,
                forceReinit: false,
                resetRestDeltaTime: true,
                fromOnEnable: false,
                deferAutoInitialize: deferAutoInitialize);
        }

        /// <summary>
        /// <c>ImmediateParameterReflection()</c> 用：通常稼働中のみ意図的な強制再初期化（<c>Pop</c> 1 → <c>Init</c> 1 → <c>Push</c> 1）を行い、
        /// 非稼働時（FK 休止・停止中）は <c>InitializeAll()</c> を呼ばず未稼働状態を維持する（R07/FK2）。
        /// </summary>
        public bool ReflectParametersImmediate<THost>(ref THost host, bool deferAutoInitialize)
            where THost : struct, ISkirtControllerRuntimeHost
        {
            if (!host.HasValidPointsAndRoot())
            {
                FailAndEnsureStopped(ref host);
                return false;
            }

            if (Phase == SkirtControllerRuntimePhase.Active)
            {
                return TryStart(
                    ref host,
                    forceReinit: true,
                    resetRestDeltaTime: false,
                    fromOnEnable: false,
                    deferAutoInitialize: deferAutoInitialize) == SkirtControllerStartResult.Activated;
            }

            host.UninitializeJobCore();
            return false;
        }

        private void FailAndEnsureStopped<THost>(ref THost host)
            where THost : struct, ISkirtControllerRuntimeHost
        {
            PendingResetRestDeltaTime = false;
            InitializeFailureCount++;
            _isDeactivating = true;
            try
            {
                bool wasActive = Phase == SkirtControllerRuntimePhase.Active;
                Phase = SkirtControllerRuntimePhase.Failed;
                if (wasActive)
                {
                    host.PopFromJobManager();
                    PopCount++;
                }
                host.UninitializeJobCore();
                if (host.IsComponentEnabled)
                {
                    host.SetComponentEnabled(false);
                }
            }
            finally
            {
                _isDeactivating = false;
            }
        }
    }

    /// <summary>
    /// キャラ単位の Studio FK 通知に対する確定アクション分類（FK2/R07）。
    /// </summary>
    public enum SkirtFkNotificationDecision
    {
        IgnoredPluginDisabled = 0,
        EnterFkPause = 1,
        SameValueTrueRefreshPause = 2,
        ExitFkDeferUntilVisible = 3,
        ExitFkFullBuild = 4,
        ExitFkReconnectExisting = 5,
        SameValueFalseRecheckOwnedDbs = 6
    }

    /// <summary>
    /// <c>SpcrSkirtCharaController</c> とキャラ単位 FK 保留・復帰状態機械の境界アダプタ（値型実装によりゼロ GC）。
    /// </summary>
    public interface ISkirtCharaFkHost
    {
        bool IsConfigEnabled { get; }
        bool IsCharaHierarchyReadyForScan { get; }
        bool IsRebuildDeferredUntilVisible { get; }
        int InstanceCount { get; }
        bool HasAnyFkPausedInstance();
        bool HasAnyPendingWeightCleanup();

        /// <summary>新規 Build を選択済みだが MoreAccessories 待機中で、まだ一度も Build していないか。</summary>
        bool IsFullBuildDeferredByAccessoryWait { get; }
        void LogError(string message);

        void ResetGrabLocksAndClearAllSlots();
        void EnterFkPauseAllInstances();
        void RefreshFkPauseIdempotent();
        void ReapplyOwnedDynamicBonesDisableAll();
        void DeferResumeUntilVisible();
        void ExecuteSingleFullBuild();

        // 既存実体再接続の厳密 6 段階（FK2 / R07）
        void Step1ReconnectDetachedBones(int instanceIndex);
        void Step2ApplyConfigWithoutInit(int instanceIndex, bool forceRefreshConfig);
        void Step3ReapplyOwnedDynamicBonesDisable(int instanceIndex);
        bool Step4TryActivateControllerOnce(int instanceIndex);
        bool IsInstanceActiveAfterFkResume(int instanceIndex);
        void RollbackFailedInstanceOnFkResume(int instanceIndex);
        void ScheduleFallbackRebuildAfterResumeFailure();
        void Step5ApplyCharacterWeightCleanupByPriority();
        void Step6ResumeOrRebuildLayer2ByPriority(bool forceRebuildDeformers);
    }

    /// <summary>
    /// <c>RebuildNow()</c> の広い <c>catch</c> 境界（LOG1）。
    /// </summary>
    public interface ISkirtRebuildErrorHost
    {
        void RebuildNowCore();
        void LogError(string message);
        void ReleaseAllSafe(bool restoreDynamicBones);
    }

    /// <summary>
    /// キャラ先頭での FK 中変更保留・B5/OFF/着替え即時解放による旧世代失効・
    /// FK 解除時の「新規 Build（1 回）」vs「既存実体再接続（6 段階 1 回）」単一経路固定・同値再通知制御（FK2/R07/LOG1）。
    /// </summary>
    public struct SkirtCharaFkLifecycleState
    {
        public bool IsFkActive;
        public bool HasKnownFkState;
        public bool PendingFullBuild;
        public bool PendingInPlaceConfig;
        public bool PendingWeightCleanup;
        public int Generation;

        // 診断・オフライン検証用カウンタ
        public int NotificationTrueCount;
        public int NotificationFalseCount;
        public int SameValueTrueCount;
        public int SameValueFalseCount;
        public int DeferredBuildCount;
        public int DeferredInPlaceCount;
        public int DeferredCleanupCount;
        public int ResumeFullBuildCount;
        public int ResumeReconnectCount;
        public int ResumeFailureFallbackBuildCount;
        public int GenerationInvalidationCount;

        public void SyncQueriedFkState(bool queriedActive)
        {
            IsFkActive = queriedActive;
            HasKnownFkState = true;
        }

        /// <summary>
        /// OFF・着替え・破棄・非表示解放・B5 除外解放などの即時安全解放時に呼び出し、旧世代の既存実体再開要求を失効させる。
        /// </summary>
        public void OnImmediateRelease(bool invalidatePendingFullBuild)
        {
            Generation++;
            GenerationInvalidationCount++;
            PendingInPlaceConfig = false;
            PendingWeightCleanup = false;
            if (invalidatePendingFullBuild)
            {
                PendingFullBuild = false;
            }
        }

        /// <summary>
        /// <c>RebuildNowCore()</c> または再表示トリガ先頭で FK 中なら新規 Build を保留する（R07）。
        /// </summary>
        public bool TryDeferFullBuildIfFkActive(bool isFkActive)
        {
            SyncQueriedFkState(isFkActive);
            if (!isFkActive) return false;

            PendingFullBuild = true;
            // 新規 Build が既存実体への in-place 変更をすべて包含するため、単一経路に一本化する。
            PendingInPlaceConfig = false;
            PendingWeightCleanup = false;
            DeferredBuildCount++;
            return true;
        }

        /// <summary>保留していた新規 Build が実際に実行された時点で選択を消費する。</summary>
        public void ConsumePendingFullBuild()
        {
            PendingFullBuild = false;
        }

        /// <summary>
        /// <c>ApplyParametersInPlace()</c> 先頭で FK 中ならデフォーマ破棄・Cleanup・構造変更・L2 ON を保留する（R07）。
        /// </summary>
        public bool TryDeferApplyInPlaceIfFkActive(
            bool isFkActive,
            bool hasExistingInstances,
            bool cleanupChanged)
        {
            SyncQueriedFkState(isFkActive);
            if (!isFkActive) return false;

            DeferredInPlaceCount++;
            if (cleanupChanged)
            {
                DeferredCleanupCount++;
            }

            if (!hasExistingInstances || PendingFullBuild)
            {
                if (!PendingFullBuild)
                {
                    PendingFullBuild = true;
                    DeferredBuildCount++;
                }
                PendingInPlaceConfig = false;
                PendingWeightCleanup = false;
                return true;
            }

            PendingInPlaceConfig = true;
            if (cleanupChanged)
            {
                PendingWeightCleanup = true;
            }
            return true;
        }
    }

    /// <summary>
    /// FK 通知オーケストレータおよび <c>LOG1</c> エラーハンドラ（純 C#・ゼロ GC）。
    /// </summary>
    public static class SkirtFkLifecycleState
    {
        public const string RebuildFailedLogPrefix = "[Rebuild] Rebuild failed: ";
        public const string WeightCleanupApplyFailedLogPrefix = "[WeightCleanup] Apply failed: ";
        public const string FkResumeFailedLogPrefix = "[FK] Resume reconnect failed: ";

        public static string FormatRebuildFailedMessage(Exception ex)
        {
            return RebuildFailedLogPrefix + ex;
        }

        public static string FormatFkResumeFailedMessage(Exception ex)
        {
            return FkResumeFailedLogPrefix + ex;
        }

        /// <summary>
        /// <c>LOG1</c>: <c>SpcrSkirtCharaController.RebuildNow()</c> の広い <c>catch</c> を
        /// <c>[Rebuild] Rebuild failed:</c> として報告し全実体を安全解放する（<c>[WeightCleanup] Apply failed:</c> と厳密区別）。
        /// </summary>
        public static void ExecuteRebuildWithCatch<THost>(ref THost host)
            where THost : struct, ISkirtRebuildErrorHost
        {
            try
            {
                host.RebuildNowCore();
            }
            catch (Exception ex)
            {
                host.LogError(FormatRebuildFailedMessage(ex));
                host.ReleaseAllSafe(true);
            }
        }

        /// <summary>
        /// <c>OnStudioSkirtFkChanged(bool active)</c> の全遷移を単一規則で実行する（FK1/FK2/R07）。
        /// </summary>
        public static SkirtFkNotificationDecision HandleStudioSkirtFkNotification<THost>(
            ref SkirtCharaFkLifecycleState state,
            ref THost host,
            bool active)
            where THost : struct, ISkirtCharaFkHost
        {
            if (active)
            {
                state.NotificationTrueCount++;
                bool wasActive = state.HasKnownFkState && state.IsFkActive;
                state.IsFkActive = true;
                state.HasKnownFkState = true;

                host.ResetGrabLocksAndClearAllSlots();

                if (!host.IsConfigEnabled)
                {
                    return SkirtFkNotificationDecision.IgnoredPluginDisabled;
                }

                if (wasActive)
                {
                    state.SameValueTrueCount++;
                    host.RefreshFkPauseIdempotent();
                    return SkirtFkNotificationDecision.SameValueTrueRefreshPause;
                }

                host.EnterFkPauseAllInstances();
                return SkirtFkNotificationDecision.EnterFkPause;
            }

            state.NotificationFalseCount++;
            bool hadPending = state.PendingFullBuild || state.PendingInPlaceConfig || state.PendingWeightCleanup;
            bool hadPausedInstances = host.HasAnyFkPausedInstance();
            bool wasFkActive = (state.HasKnownFkState && state.IsFkActive) || hadPausedInstances || hadPending;

            state.IsFkActive = false;
            state.HasKnownFkState = true;

            if (!host.IsConfigEnabled)
            {
                state.PendingFullBuild = false;
                state.PendingInPlaceConfig = false;
                state.PendingWeightCleanup = false;
                return SkirtFkNotificationDecision.IgnoredPluginDisabled;
            }

            // 同値 false 再通知：Controller 再初期化・_RestDeltaTime リセットは 0 回とし、所有 DB（保護集合外）のみ軽量再停止する。
            if (!wasFkActive)
            {
                state.SameValueFalseCount++;
                host.ReapplyOwnedDynamicBonesDisableAll();
                return SkirtFkNotificationDecision.SameValueFalseRecheckOwnedDbs;
            }

            bool needFullBuild = state.PendingFullBuild || host.IsRebuildDeferredUntilVisible || host.InstanceCount == 0;
            bool applyInPlaceConfig = state.PendingInPlaceConfig;
            bool applyWeightCleanup = state.PendingWeightCleanup;

            state.PendingFullBuild = false;
            state.PendingInPlaceConfig = false;
            state.PendingWeightCleanup = false;

            if (!host.IsCharaHierarchyReadyForScan)
            {
                host.DeferResumeUntilVisible();
                return SkirtFkNotificationDecision.ExitFkDeferUntilVisible;
            }

            // 単一経路①：新規 Build（1 回）。MoreAccessories 待機中は選択を維持し、
            // 待機中に届いた同値 false で旧実体を再接続・初期化・Push しない（P1-02）。
            if (host.IsFullBuildDeferredByAccessoryWait)
            {
                state.PendingFullBuild = true;
                return SkirtFkNotificationDecision.ExitFkFullBuild;
            }

            if (needFullBuild)
            {
                // 待機へ入った場合に備えて、Build が実際に走るまで選択を保持する。
                state.PendingFullBuild = true;
                state.ResumeFullBuildCount++;
                host.ExecuteSingleFullBuild();
                if (!host.IsFullBuildDeferredByAccessoryWait) state.PendingFullBuild = false;
                return SkirtFkNotificationDecision.ExitFkFullBuild;
            }

            // 単一経路②：既存実体の再接続（厳密 6 段階・1 回）
            state.ResumeReconnectCount++;
            int count = host.InstanceCount;
            bool resumeAborted = false;

            try
            {
                // 1. 複製再接続（DetachedSlotHandle）
                for (int i = 0; i < count; i++)
                {
                    host.Step1ReconnectDetachedBones(i);
                }

                // 2. 保留していた接続更新（非稼働時の ImmediateParameterReflection / InitializeAll を呼ばず設定・接続だけ反映）
                for (int i = 0; i < count; i++)
                {
                    host.Step2ApplyConfigWithoutInit(i, applyInPlaceConfig);
                }

                // 3. 所有 DB 再停止（B2 保護対象外のみ）
                for (int i = 0; i < count; i++)
                {
                    host.Step3ReapplyOwnedDynamicBonesDisable(i);
                }

                // 4. 1 回限りの冪等起動成功（初期化・Push 各 1・_RestDeltaTime = 0f）
                bool anyFailed = false;
                for (int i = 0; i < count; i++)
                {
                    if (!host.Step4TryActivateControllerOnce(i))
                    {
                        anyFailed = true;
                    }
                }

                if (anyFailed)
                {
                    for (int i = count - 1; i >= 0; i--)
                    {
                        if (!host.IsInstanceActiveAfterFkResume(i))
                        {
                            host.RollbackFailedInstanceOnFkResume(i);
                        }
                    }
                    state.ResumeFailureFallbackBuildCount++;
                    host.ScheduleFallbackRebuildAfterResumeFailure();
                    if (host.InstanceCount == 0)
                    {
                        return SkirtFkNotificationDecision.ExitFkReconnectExisting;
                    }
                }
            }
            catch (Exception ex)
            {
                // P1-04: 初期化例外で後続実体・Teardown・再構築予約へ到達しなくなるのを防ぐ。
                // 例外詳細を残し、未復帰実体の SMR・DB・L2 をロールバックして再試行を 1 回予約する。
                host.LogError(FormatFkResumeFailedMessage(ex));
                for (int i = host.InstanceCount - 1; i >= 0; i--)
                {
                    if (!host.IsInstanceActiveAfterFkResume(i))
                    {
                        host.RollbackFailedInstanceOnFkResume(i);
                    }
                }
                state.ResumeFailureFallbackBuildCount++;
                host.ScheduleFallbackRebuildAfterResumeFailure();
                resumeAborted = true;
            }

            if (resumeAborted || host.InstanceCount == 0)
            {
                return SkirtFkNotificationDecision.ExitFkReconnectExisting;
            }

            // 5. キャラ全体の Cleanup 優先順適用（3 -> 2 -> 1）
            bool needCleanup = applyWeightCleanup || host.HasAnyPendingWeightCleanup();
            if (needCleanup)
            {
                host.Step5ApplyCharacterWeightCleanupByPriority();
            }

            // 6. L2 再構築または Resync＋再開（優先順 3 -> 2 -> 1）
            host.Step6ResumeOrRebuildLayer2ByPriority(forceRebuildDeformers: needCleanup);

            return SkirtFkNotificationDecision.ExitFkReconnectExisting;
        }
    }
}
