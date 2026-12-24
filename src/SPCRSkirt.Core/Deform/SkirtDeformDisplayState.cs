using System;

namespace SPCRSkirt.Deform
{
    /// <summary>変形表示の段階。</summary>
    public enum DeformDisplayPhase
    {
        /// <summary>変形なし。元の形状を表示している。</summary>
        Rest = 0,
        /// <summary>変形をアップロードして表示している。</summary>
        Active = 1,
        /// <summary>変形が前回のアップロード内容からほぼ変わらず、転送を省略している。</summary>
        Settled = 2,
        /// <summary>所有権の喪失などで公開を解放した状態。再初期化するまで復帰しない。</summary>
        Suspended = 3,
        /// <summary>未初期化または破棄済み。</summary>
        Invalid = 4
    }

    /// <summary>ステップ開始時の判定結果。</summary>
    public enum StepGateOutcome
    {
        /// <summary>通常どおり処理を続ける。</summary>
        Proceed = 0,
        /// <summary>保留していた表示の復元を済ませてから、処理を続ける。</summary>
        ProceedAfterPendingReset = 1,
        /// <summary>無効または停止済みのため終了する。</summary>
        ReturnInvalidOrSuspended = 2,
        /// <summary>一時停止中のため終了する。</summary>
        ReturnPaused = 3,
        /// <summary>非表示のため終了する。</summary>
        ReturnHidden = 4
    }

    /// <summary>ステップ終了時の確定処理の結果。</summary>
    public enum FinalizeOutcome
    {
        /// <summary>変形がなく、元の表示（Rest）へ戻した。</summary>
        ResetToRest = 0,
        /// <summary>変化が小さいためアップロードを省略した。</summary>
        SettledSkip = 1,
        /// <summary>変形結果をアップロードした。</summary>
        UploadedActive = 2,
        /// <summary>無効または停止済み、あるいは処理中に停止した。</summary>
        Suspended = 3
    }

    /// <summary>SMR のローカル Bounds に対する書き込み判断。</summary>
    public enum BoundsWriteDecision
    {
        /// <summary>何もしない。</summary>
        None = 0,
        /// <summary>表示の所有権がないため、Bounds の所有状態だけを破棄する。</summary>
        DiscardOwnership = 1,
        /// <summary>外部で変更されたと判断し、以後は書き込まない。</summary>
        MarkForeign = 2,
        /// <summary>元の Bounds を書き戻す。</summary>
        WriteOriginal = 3,
        /// <summary>拡張した Bounds を書き込む。</summary>
        WriteExpanded = 4
    }

    /// <summary>
    /// <see cref="SkirtDeformDisplayState"/> が駆動する、共通の実行契約。
    /// <c>SkirtMeshDeformer</c>（ゼロ GC）と、オフラインテスト用の記録アダプタが直接実装する。
    /// </summary>
    public interface ISkirtDeformDisplayHost
    {
        /// <summary>期待どおりのメッシュを表示しているか（毎フレーム用の軽量な確認）。</summary>
        bool HasDisplayOwnership();
        /// <summary>複製メッシュの由来まで含めて所有権を厳密に確認する。</summary>
        bool VerifyOwnershipStrict();
        /// <summary>Bounds を自分で書き換えた状態か。</summary>
        bool HasOwnedBounds { get; }
        /// <summary>変形用の複製メッシュを作成し、表示へ公開する。</summary>
        bool EnsureClonePublished();
        /// <summary>元の頂点・法線・接線を複製メッシュへ書き戻す。</summary>
        bool UploadOriginalMesh();
        /// <summary>
        /// 作業配列へ変形結果を展開し、複製メッシュへアップロードする。
        /// </summary>
        /// <param name="computeTangents">接線を再計算するか。</param>
        /// <param name="uploadTangents">接線を転送するか。再計算しない場合も、元の接線へ戻すために true になり得る。</param>
        bool PrepareAndUploadWork(bool computeTangents, bool uploadTangents);
        /// <summary>表示を元のメッシュへ切り替える。</summary>
        bool SwapToOriginalMesh();
        /// <summary>表示を複製メッシュへ切り替える。</summary>
        bool SwapToCloneMesh();
        /// <summary>自分で書き換えた Bounds を元へ戻す。</summary>
        void RestoreBoundsIfOwned();
        /// <summary>所有権を確認したうえで、Bounds を変形量に合わせて拡張する。</summary>
        void UpdateBoundsIfOwned();
        /// <summary>前フレームからの残留変位をクリアする。</summary>
        void ClearResidualArray();
        /// <summary>残留・現在・アップロード済み・目標の変位をすべてクリアする。</summary>
        void ClearAllDeltaArrays();
        /// <summary>Grab 入力をクリアする。</summary>
        void ClearGrabInputs();
        /// <summary>アップロードした変位を比較用に保存し、統計を更新する。</summary>
        void CommitUploadedDeltasAndStats();
        /// <summary>統計を変形なしの状態へ戻す。</summary>
        void ResetStatsForRest();
        /// <summary>停止時に公開を解放し、入力・変位・統計を初期化する。</summary>
        void OnSuspendReleasePublication();
    }

    /// <summary>
    /// 第 2 層（L2）メッシュ変形の、表示・アップロード・所有権を 3 軸で管理する純 C# の状態機械（Task 1B-3）。
    /// 次の 3 つを分離して扱う。
    /// 1) 内部の残留変位（<see cref="HasResidual"/>）
    /// 2) 複製メッシュへ最後にアップロードした内容（<see cref="MeshHasNonZeroUpload"/>, <see cref="TangentUploaded"/>,
    /// <see cref="PendingDisplayReset"/>, <see cref="DirtyVertsPendingRestore"/>, <see cref="ForceUploadOnce"/>）
    /// 3) 表示・所有権・一時停止のライフサイクル（<see cref="IsValid"/>, <see cref="Phase"/>, <see cref="IsPaused"/>,
    /// <see cref="HasClone"/>, <see cref="DisplayingClone"/>, <see cref="DisplayGeneration"/>）
    /// </summary>
    public sealed class SkirtDeformDisplayState
    {
        // 軸 1: 内部の残留変位
        /// <summary>前回の確定時点で変形が残っているか。</summary>
        public bool HasResidual { get; private set; }

        // 軸 2: 最後にアップロードしたメッシュ内容と、保留中の処理
        /// <summary>複製メッシュに変形済みの内容が入っているか。</summary>
        public bool MeshHasNonZeroUpload { get; private set; }
        /// <summary>最後のアップロードで、再計算した接線を転送したか。</summary>
        public bool TangentUploaded { get; private set; }
        /// <summary>非表示中のリセット要求により、再表示時の表示復元を保留しているか。</summary>
        public bool PendingDisplayReset { get; private set; }
        /// <summary>作業配列に前回の変形が残り、次の展開時に元の値へ戻す必要があるか。</summary>
        public bool DirtyVertsPendingRestore { get; private set; }
        /// <summary>変化が小さくても、次回のアップロードを省略しないか。</summary>
        public bool ForceUploadOnce { get; private set; }

        // 軸 3: 表示・所有権・一時停止のライフサイクル
        /// <summary>初期化済みで、公開が有効か。</summary>
        public bool IsValid { get; private set; }
        /// <summary>現在の表示段階。</summary>
        public DeformDisplayPhase Phase { get; private set; }
        /// <summary>一時停止中か。</summary>
        public bool IsPaused { get; private set; }
        /// <summary>変形用の複製メッシュを公開済みか。</summary>
        public bool HasClone { get; private set; }
        /// <summary>複製メッシュを表示しているか。一時停止中は元メッシュを表示する。</summary>
        public bool DisplayingClone { get; private set; }
        /// <summary>複製メッシュを公開した回数（初期化で 0 に戻る）。</summary>
        public int DisplayGeneration { get; private set; }

        // 転送回数のカウンタ（初期化からの累計）
        /// <summary>変形結果をアップロードした回数。</summary>
        public long WorkUploads { get; private set; }
        /// <summary>元の形状を複製メッシュへ書き戻した回数。</summary>
        public long OriginalUploads { get; private set; }
        /// <summary>変化が小さくアップロードを省略した回数。</summary>
        public long SettleSkips { get; private set; }
        /// <summary>変形のない状態が続き、表示の復元を省略した回数。</summary>
        public long RestSkips { get; private set; }

        /// <summary>未初期化（<see cref="DeformDisplayPhase.Invalid"/>）の状態で生成する。</summary>
        public SkirtDeformDisplayState()
        {
            Phase = DeformDisplayPhase.Invalid;
        }

        /// <summary>全状態とカウンタを初期化し、変形なしの有効な状態にする。</summary>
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

        /// <summary>破棄済みとして無効化する。カウンタは保持する。</summary>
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
        /// 公開が解放または取り消されたことを記録する。ホストの解放フックは再入させない。
        /// 新たに <see cref="InitializeReady"/> が成功するまで、Rest へは戻らない。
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

        /// <summary>停止状態へ移行し、公開の解放をホストへ通知する。すでに停止済みなら通知しない。</summary>
        public void MarkSuspended(ISkirtDeformDisplayHost host)
        {
            bool alreadySuspended = !IsValid && Phase == DeformDisplayPhase.Suspended;
            MarkPublicationReleased();
            if (!alreadySuspended && host != null)
            {
                host.OnSuspendReleasePublication();
            }
        }

        /// <summary>BlendShape の変化を記録し、変形を表示中なら次回のアップロードを強制する。</summary>
        public void NoteBlendShapeChanged()
        {
            // Rest 中（!MeshHasNonZeroUpload）は、アップロードを強制しなくても接触の再評価が通常どおり行われる。
            // 0 でない接触は、もともと転送省略（SettleSkip）の対象にならない。
            if (MeshHasNonZeroUpload)
            {
                ForceUploadOnce = true;
            }
        }

        /// <summary>Grab の解除を記録し、変形を表示中なら次回のアップロードを強制する。</summary>
        public void NoteGrabCleared()
        {
            if (MeshHasNonZeroUpload)
            {
                ForceUploadOnce = true;
            }
        }

        /// <summary>作業配列を元の値へ戻し終えたことを記録する。</summary>
        public void NoteWorkArraysRestored()
        {
            DirtyVertsPendingRestore = false;
        }

        /// <summary>
        /// 前回のアップロードから変化が小さく、転送を省略できるか。
        /// 変形をまだアップロードしていない場合、強制アップロードが必要な場合、接線の更新設定が前回と異なる場合は省略しない。
        /// </summary>
        /// <param name="hasTangents">メッシュが接線を持つか。</param>
        /// <param name="wantTangents">接線の更新が設定で有効か。</param>
        /// <param name="localDelta">今回のローカル変位。</param>
        /// <param name="uploadedLocalDelta">前回アップロードしたローカル変位。</param>
        /// <param name="groupCount">比較するグループ数。</param>
        /// <param name="settleSkipThreshold">変化なしとみなす成分差の上限（この値以上なら転送する）。</param>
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
        /// ステップの入口判定。非表示中や一時停止中も含め、必ず最初に所有権を確認する。
        /// 非表示中の forceResetResidual は <see cref="PendingDisplayReset"/> として保持し、
        /// 再表示時に所有権を確認してから、保留していた表示の復元を実行する。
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
        /// 次の場面で共通に使う、表示の復元処理。
        /// - Step() の早期 Rest（activeCount == 0 &amp;&amp; !HasResidual）
        /// - FinalizeUpload() の変形なし（finalCount == 0）
        /// - SetPaused(true)
        /// - 非表示中の forceResetResidual 後の再表示（PendingDisplayReset）
        /// </summary>
        /// <param name="host">操作対象のホスト。</param>
        /// <param name="countRestSkipWhenAlreadyClean">すでに復元済みだった場合に、<see cref="RestSkips"/> へ計上するか。</param>
        /// <returns>変形のない状態になった場合は true。無効または停止した場合は false。</returns>
        public bool ResetDisplayToOriginalIfNeeded(ISkirtDeformDisplayHost host, bool countRestSkipWhenAlreadyClean)
        {
            if (!IsValid || Phase == DeformDisplayPhase.Suspended || Phase == DeformDisplayPhase.Invalid)
                return false;

            if (host == null || !host.HasDisplayOwnership())
            {
                MarkSuspended(host);
                return false;
            }

            // 変形のない Rest が続く場合: アップロード 0 回・Bounds 書き込み 0 回・配列クリア 0 回。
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
            // DirtyVertsPendingRestore は意図的に残す。次の ExpandToVertices で
            // 作業配列自体を元の値へ戻すまで保持する。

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

        /// <summary>
        /// ステップの変形結果を確定し、元の表示への復元・転送の省略・アップロードのいずれかを実行する。
        /// ホストの処理が失敗した場合や所有権を失った場合は、停止状態へ移行する。
        /// </summary>
        /// <param name="host">操作対象のホスト。</param>
        /// <param name="finalCount">変形が残るグループ数。0 以下なら元の表示へ戻す。</param>
        /// <param name="hasTangents">メッシュが接線を持つか。</param>
        /// <param name="wantTangents">接線の更新が設定で有効か。</param>
        /// <param name="localDelta">今回のローカル変位。</param>
        /// <param name="uploadedLocalDelta">前回アップロードしたローカル変位。</param>
        /// <param name="groupCount">比較するグループ数。</param>
        /// <param name="settleSkipThreshold">変化なしとみなす成分差の上限（この値以上なら転送する）。</param>
        /// <param name="countRestSkipWhenAlreadyClean">すでに復元済みだった場合に、<see cref="RestSkips"/> へ計上するか。</param>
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

            // アップロード履歴と、接線・強制フラグは、アップロードが成功した後にだけ確定する。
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

        /// <summary>
        /// 一時停止を切り替える。所有権を厳密に確認し、確認できない場合は停止状態へ移行する。
        /// 一時停止時は Grab 入力と変形を消して元メッシュを表示し、再開時は公開済みの複製メッシュへ戻す。
        /// </summary>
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
                // 再開は、有効かつ停止していない状態での「一時停止 → 表示中」の遷移に限定する。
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

        /// <summary>Bounds を元へ戻すかの純粋な判断。外部の Bounds 値を比較する前に、必ず表示の所有権を確認する。</summary>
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

        /// <summary>Bounds を更新するかの純粋な判断。Bounds を調べたり書き込んだりする前に、必ず表示の所有権を確認する。</summary>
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
