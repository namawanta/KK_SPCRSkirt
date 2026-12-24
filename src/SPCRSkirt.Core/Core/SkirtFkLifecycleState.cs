using System;

namespace SPCRSkirt.Core
{
    /// <summary>
    /// Studio スカート FK フック通知受信シンク（ゼロボクシング構造体ディスパッチ用）。
    /// </summary>
    public interface ISkirtStudioFkNotificationSink
    {
        /// <summary>スカート FK の有効状態が通知されたときに呼ばれる。</summary>
        void OnStudioSkirtFkChanged(bool active);
    }

    /// <summary>
    /// Studio <c>OCIChar.ActiveFK</c> / <c>OCIChar.ActiveKinematicMode</c> 両フックの純 C# 判定・通知ディスパッチ（FK1/FK2/ad5）。
    /// </summary>
    public static class SkirtStudioFkHookLogic
    {
        /// <summary>キャラ情報があり、FK 全体とスカート部位の FK がともに有効か（部位番号が範囲外なら false）。</summary>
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

        /// <summary><c>ActiveFK</c> の対象部位フラグにスカートが含まれ、通知が必要か。</summary>
        public static bool ShouldNotifyOnActiveFk(int boneGroupFlags, int skirtGroupBit, bool hasCharInfo)
        {
            return hasCharInfo && skirtGroupBit != 0 && (boneGroupFlags & skirtGroupBit) != 0;
        }

        /// <summary><c>ActiveKinematicMode</c> の対象が FK モードで、通知が必要か。</summary>
        public static bool ShouldNotifyOnActiveKinematicMode(int kinematicMode, int fkModeValue, bool hasCharInfo)
        {
            return hasCharInfo && kinematicMode == fkModeValue;
        }

        /// <summary><c>ActiveFK</c> フックを判定し、必要ならスカート FK の実効状態を通知する。</summary>
        /// <returns>通知した場合は true。</returns>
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

        /// <summary><c>ActiveKinematicMode</c> フックを判定し、必要ならスカート FK の実効状態を通知する。</summary>
        /// <returns>通知した場合は true。</returns>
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
        /// <summary>停止中。</summary>
        Stopped = 0,
        /// <summary>親階層が非アクティブのため起動を保留中。</summary>
        PendingHierarchy = 1,
        /// <summary>起動処理中（同期再入ガード）。</summary>
        Activating = 2,
        /// <summary>稼働中。</summary>
        Active = 3,
        /// <summary>初期化に失敗して停止中。</summary>
        Failed = 4
    }

    /// <summary>
    /// <c>SPCRJointDynamicsController</c> 開始試行の結果分類（FK1/ad5）。
    /// </summary>
    public enum SkirtControllerStartResult
    {
        /// <summary>既に稼働中のため再初期化せず終了した。</summary>
        AlreadyActiveNoOp = 0,
        /// <summary>初回の <c>OnEnable</c> による自動起動を見送った。</summary>
        DeferredInitialOnEnable = 1,
        /// <summary>FK 一時停止中のため <c>OnEnable</c> からの起動を拒否した。</summary>
        BlockedFkPauseOnEnable = 2,
        /// <summary>起動・停止処理中の同期再入を拒否した。</summary>
        BlockedSynchronousReentry = 3,
        /// <summary>親階層がアクティブになるまで起動を保留した。</summary>
        DeferredUntilHierarchyActive = 4,
        /// <summary>初期化と登録が完了し、稼働を開始した。</summary>
        Activated = 5,
        /// <summary>起動に失敗した。</summary>
        Failed = 6
    }

    /// <summary>
    /// <c>SPCRJointDynamicsController</c> と純 C# 状態機械の境界アダプタ（値型実装によりゼロ GC）。
    /// </summary>
    public interface ISkirtControllerRuntimeHost
    {
        /// <summary>有効なポイントとルート Transform があるか。</summary>
        bool HasValidPointsAndRoot();
        /// <summary>未採取のポイントについて、初期ローカル姿勢を記録する。</summary>
        void CaptureInitialPointLocalsIfNeeded();
        /// <summary>GameObject 自身のアクティブ指定が有効か。</summary>
        bool IsGameObjectActiveSelf { get; }
        /// <summary>親を含む階層全体でアクティブか。</summary>
        bool IsActiveInHierarchy { get; }
        /// <summary>コンポーネントが有効か。</summary>
        bool IsComponentEnabled { get; }
        /// <summary>GameObject のアクティブ状態を設定する。</summary>
        void SetGameObjectActive(bool active);
        /// <summary>コンポーネントの有効状態を設定する。</summary>
        void SetComponentEnabled(bool enabled);
        /// <summary>ジョブを初期化する。成功時は true。</summary>
        bool TryInitializeJobCore();
        /// <summary>ジョブを終了して資源を解放する。</summary>
        void UninitializeJobCore();
        /// <summary><c>_RestDeltaTime</c> を 0 に戻す。</summary>
        void ResetRestDeltaTimeToZero();
        /// <summary>起動フレームの経過時間を <c>_RestDeltaTime</c> へ加算する。</summary>
        void AccumulateInitialRestDeltaTime();
        /// <summary>フェードや開始遅延など、起動時の時間状態を初期化する。</summary>
        void ResetActivationTimingState();
        /// <summary>ジョブマネージャへ登録する。</summary>
        void PushToJobManager();
        /// <summary>ジョブマネージャから登録解除する。</summary>
        void PopFromJobManager();
    }

    /// <summary>
    /// <c>SPCRJointDynamicsController</c> の冪等起動・同期再入遮断・<c>_RestDeltaTime = 0f</c> リセット状態機械（FK1）。
    /// </summary>
    public struct SkirtControllerRuntimeState
    {
        /// <summary>現在の稼働フェーズ。</summary>
        public SkirtControllerRuntimePhase Phase;
        /// <summary>一度でも稼働開始に成功したか。</summary>
        public bool HasActivatedOnce;
        /// <summary>FK による一時停止中か。</summary>
        public bool IsFkPaused;
        /// <summary>保留中の起動が完了したとき、<c>_RestDeltaTime</c> を 0 に戻すか。</summary>
        public bool PendingResetRestDeltaTime;
        private bool _isDeactivating;

        // 診断・オフライン検証用カウンタ（ゼロ GC 値型フィールド）
        /// <summary>起動要求として受け付けた回数（再入拒否と <c>OnEnable</c> の見送りは含まない）。</summary>
        public int ActivationRequestCount;
        /// <summary>初回 <c>OnEnable</c> の自動起動を見送った回数。</summary>
        public int DeferredInitialOnEnableCount;
        /// <summary>同期再入を拒否した回数。</summary>
        public int ReentryBlockedCount;
        /// <summary>親階層が非アクティブのため保留した回数。</summary>
        public int HierarchyDeferredCount;
        /// <summary>初期化に成功した回数。</summary>
        public int InitializeSuccessCount;
        /// <summary>起動に失敗した回数。</summary>
        public int InitializeFailureCount;
        /// <summary>ジョブマネージャへ登録した回数。</summary>
        public int PushCount;
        /// <summary>ジョブマネージャから登録解除した回数。</summary>
        public int PopCount;
        /// <summary><c>_RestDeltaTime</c> を 0 に戻した回数。</summary>
        public int RestDeltaTimeResetCount;
        /// <summary>稼働中に強制再初期化した回数。</summary>
        public int ForceReinitCount;

        /// <summary>稼働中か。</summary>
        public bool IsActive
        {
            get { return Phase == SkirtControllerRuntimePhase.Active; }
        }

        /// <summary>起動処理中か。</summary>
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

        /// <summary>起動失敗時の後始末。稼働中なら登録解除し、ジョブを解放してコンポーネントを無効化する。</summary>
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
        /// <summary>プラグインが無効のため、実体の一時停止・復帰を行わなかった。</summary>
        IgnoredPluginDisabled = 0,
        /// <summary>FK 一時停止へ入った。</summary>
        EnterFkPause = 1,
        /// <summary>同値の true 再通知のため、一時停止状態を冪等に更新した。</summary>
        SameValueTrueRefreshPause = 2,
        /// <summary>キャラの階層が準備できていないため、表示されるまで復帰を延期した。</summary>
        ExitFkDeferUntilVisible = 3,
        /// <summary>新規 Build で復帰する（アクセサリ待機による保留を含む）。</summary>
        ExitFkFullBuild = 4,
        /// <summary>既存実体の再接続で復帰する経路を通った（失敗して再構築を予約した場合を含む）。</summary>
        ExitFkReconnectExisting = 5,
        /// <summary>同値の false 再通知のため、所有 DB の再停止だけを行った。</summary>
        SameValueFalseRecheckOwnedDbs = 6
    }

    /// <summary>
    /// <c>SpcrSkirtCharaController</c> とキャラ単位 FK 保留・復帰状態機械の境界アダプタ（値型実装によりゼロ GC）。
    /// </summary>
    public interface ISkirtCharaFkHost
    {
        /// <summary>設定でプラグインが有効か。</summary>
        bool IsConfigEnabled { get; }
        /// <summary>キャラの階層を走査できる状態か。</summary>
        bool IsCharaHierarchyReadyForScan { get; }
        /// <summary>再構築が表示時まで延期されているか。</summary>
        bool IsRebuildDeferredUntilVisible { get; }
        /// <summary>現在の実体数。</summary>
        int InstanceCount { get; }
        /// <summary>FK 一時停止中の実体が 1 つでもあるか。</summary>
        bool HasAnyFkPausedInstance();
        /// <summary>未適用の Weight Cleanup 変更を持つ実体が 1 つでもあるか。</summary>
        bool HasAnyPendingWeightCleanup();

        /// <summary>新規 Build を選択済みだが MoreAccessories 待機中で、まだ一度も Build していないか。</summary>
        bool IsFullBuildDeferredByAccessoryWait { get; }
        /// <summary>エラーログを出力する。</summary>
        void LogError(string message);

        /// <summary>Grab のロックを解除し、全実体の Grab スロットを消去する。</summary>
        void ResetGrabLocksAndClearAllSlots();
        /// <summary>全実体を FK 一時停止へ移す。</summary>
        void EnterFkPauseAllInstances();
        /// <summary>全実体の FK 一時停止状態を冪等に更新する。</summary>
        void RefreshFkPauseIdempotent();
        /// <summary>全実体が所有する DynamicBone を再停止する。</summary>
        void ReapplyOwnedDynamicBonesDisableAll();
        /// <summary>全実体を解放し、再構築を表示時まで延期する。</summary>
        void DeferResumeUntilVisible();
        /// <summary>新規 Build を 1 回要求する。</summary>
        void ExecuteSingleFullBuild();

        // 既存実体再接続の厳密 6 段階（FK2 / R07）
        /// <summary>段階 1: 複製ボーンを再接続する。</summary>
        void Step1ReconnectDetachedBones(int instanceIndex);
        /// <summary>段階 2: ジョブを初期化せずに設定と接続を反映する。</summary>
        void Step2ApplyConfigWithoutInit(int instanceIndex, bool forceRefreshConfig);
        /// <summary>段階 3: 所有する DynamicBone を再停止する。</summary>
        void Step3ReapplyOwnedDynamicBonesDisable(int instanceIndex);
        /// <summary>段階 4: Controller を 1 回だけ起動する。成功時は true。</summary>
        bool Step4TryActivateControllerOnce(int instanceIndex);
        /// <summary>FK 復帰後の実体が正常に稼働しているか。</summary>
        bool IsInstanceActiveAfterFkResume(int instanceIndex);
        /// <summary>復帰に失敗した実体を元の状態へ戻し、一覧から取り除く。</summary>
        void RollbackFailedInstanceOnFkResume(int instanceIndex);
        /// <summary>復帰失敗後の再構築を予約する。</summary>
        void ScheduleFallbackRebuildAfterResumeFailure();
        /// <summary>段階 5: キャラ全体の Weight Cleanup を優先順に適用する。</summary>
        void Step5ApplyCharacterWeightCleanupByPriority();
        /// <summary>段階 6: L2 を優先順に再開または再構築する。</summary>
        void Step6ResumeOrRebuildLayer2ByPriority(bool forceRebuildDeformers);
    }

    /// <summary>
    /// <c>RebuildNow()</c> の広い <c>catch</c> 境界（LOG1）。
    /// </summary>
    public interface ISkirtRebuildErrorHost
    {
        /// <summary>再構築の本体を実行する。</summary>
        void RebuildNowCore();
        /// <summary>エラーログを出力する。</summary>
        void LogError(string message);
        /// <summary>全実体を安全に解放する。</summary>
        void ReleaseAllSafe(bool restoreDynamicBones);
    }

    /// <summary>
    /// キャラ先頭での FK 中変更保留・B5/OFF/着替え即時解放による旧世代失効・
    /// FK 解除時の「新規 Build（1 回）」vs「既存実体再接続（6 段階 1 回）」単一経路固定・同値再通知制御（FK2/R07/LOG1）。
    /// </summary>
    public struct SkirtCharaFkLifecycleState
    {
        /// <summary>スカート FK が有効か（最後に通知・照会された値）。</summary>
        public bool IsFkActive;
        /// <summary>FK 状態を一度でも通知・照会で取得したか。</summary>
        public bool HasKnownFkState;
        /// <summary>新規 Build を保留中か。</summary>
        public bool PendingFullBuild;
        /// <summary>既存実体への設定反映を保留中か。</summary>
        public bool PendingInPlaceConfig;
        /// <summary>Weight Cleanup の適用を保留中か。</summary>
        public bool PendingWeightCleanup;
        /// <summary>即時解放のたびに進む世代番号。</summary>
        public int Generation;

        // 診断・オフライン検証用カウンタ
        /// <summary>FK 有効の通知回数。</summary>
        public int NotificationTrueCount;
        /// <summary>FK 無効の通知回数。</summary>
        public int NotificationFalseCount;
        /// <summary>同値 true の再通知回数。</summary>
        public int SameValueTrueCount;
        /// <summary>同値 false の再通知回数。</summary>
        public int SameValueFalseCount;
        /// <summary>新規 Build を保留した回数。</summary>
        public int DeferredBuildCount;
        /// <summary>設定反映を保留した回数。</summary>
        public int DeferredInPlaceCount;
        /// <summary>Weight Cleanup の変更を保留した回数。</summary>
        public int DeferredCleanupCount;
        /// <summary>FK 復帰時に新規 Build を選んだ回数。</summary>
        public int ResumeFullBuildCount;
        /// <summary>FK 復帰時に既存実体の再接続を選んだ回数。</summary>
        public int ResumeReconnectCount;
        /// <summary>再接続に失敗し、再構築を予約した回数。</summary>
        public int ResumeFailureFallbackBuildCount;
        /// <summary>即時解放で世代を進めた回数。</summary>
        public int GenerationInvalidationCount;

        /// <summary>照会した FK 状態を記録する。</summary>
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
        /// <summary>再構築失敗ログの接頭辞。</summary>
        public const string RebuildFailedLogPrefix = "[Rebuild] Rebuild failed: ";
        /// <summary>Weight Cleanup 適用失敗ログの接頭辞。</summary>
        public const string WeightCleanupApplyFailedLogPrefix = "[WeightCleanup] Apply failed: ";
        /// <summary>FK 復帰時の再接続失敗ログの接頭辞。</summary>
        public const string FkResumeFailedLogPrefix = "[FK] Resume reconnect failed: ";

        /// <summary>再構築失敗のログ文言を組み立てる。</summary>
        public static string FormatRebuildFailedMessage(Exception ex)
        {
            return RebuildFailedLogPrefix + ex;
        }

        /// <summary>FK 復帰失敗のログ文言を組み立てる。</summary>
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
