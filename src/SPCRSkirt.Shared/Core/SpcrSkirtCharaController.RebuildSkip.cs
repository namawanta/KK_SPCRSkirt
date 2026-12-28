namespace SPCRSkirt.Core
{
    // 予約された再構築の実行と、構成が変わっていない場合の省略。
    // RebuildNow() を直接呼ぶ経路（UI・シーン・FK・表示待ち）は、ここを通らず必ず再構築する。
    partial class SpcrSkirtCharaController
    {
        private SkirtRebuildReservation _rebuildReservation;
        /// <summary>最後に成功した構築の直後に採取した構成。インスタンスを解放すると無効になる。</summary>
        private SkirtBuildSignature _builtSignature;
        /// <summary>構成が同じだったため省略した再構築の回数（診断用）。</summary>
        private int _rebuildSkipCount;

        /// <summary>再構築が予約されているか。</summary>
        private bool _rebuildPending => _rebuildReservation.Pending;

        /// <summary>
        /// 再構築を予約する。予約済みの場合、残りの待ちは延ばさない。
        /// 状態フック以外の理由では、前回の構成を無効にして省略されないようにする。
        /// </summary>
        /// <param name="delayFrames">再構築までの待ちフレーム数。</param>
        /// <param name="reason">予約の理由。省略可能にするのは状態フックだけ。</param>
        public void ScheduleRebuild(int delayFrames = 2, SkirtRebuildReason reason = SkirtRebuildReason.General)
        {
            if (reason != SkirtRebuildReason.StateHook) _builtSignature = default(SkirtBuildSignature);
            _rebuildReservation.Reserve(delayFrames, reason);
        }

        /// <summary>期限が来た予約を実行する。状態フックだけが理由で構成も同じなら、再構築と Settle を省略する。</summary>
        private void RunReservedRebuild()
        {
            if (CanSkipReservedRebuild())
            {
                _rebuildReservation.Complete();
                _rebuildSkipCount++;
                return;
            }

            // RebuildNow は予約をすべて消すため、待ちの途中で来た要求の確認だけを引き継ぐ。
            int settleFrames = _rebuildReservation.SettleFrames;
            RebuildNow();
            _rebuildReservation.RestoreSettleFrames(settleFrames);
        }

        /// <summary>予約された再構築を省略できるか。判断できない場合は false。</summary>
        private bool CanSkipReservedRebuild()
        {
            return SkirtRebuildSkipLogic.CanCompare(_rebuildReservation.Reasons, CollectRebuildBlockers())
                && _builtSignature.Matches(SkirtBuildSignatureScanner.Capture(ChaControl, Config))
                // アクセサリの走査は重いため、ほかの条件がすべて揃ったときだけ行う。
                && !HasUnreadyAccessorySlots();
        }

        /// <summary>再構築を省略できない事情を集める。</summary>
        private SkirtRebuildBlocker CollectRebuildBlockers()
        {
            // 無効なキャラと非表示のキャラでは、Studio への FK の照会を行わない。
            if (!IsConfigEnabled) return SkirtRebuildBlocker.Disabled;
            if (!IsCharaHierarchyReadyForScan()) return SkirtRebuildBlocker.HierarchyNotReady;

            var blockers = SkirtRebuildBlocker.None;
            if (_rebuildDeferredUntilVisible) blockers |= SkirtRebuildBlocker.DeferredUntilVisible;
            if (_accessoryReadyWaitActive) blockers |= SkirtRebuildBlocker.AccessoryWait;
            if (_suppressGrabsOnNextRebuild) blockers |= SkirtRebuildBlocker.GrabSuppression;
            if (_suppressLiveGrabRemapOnNextRebuild || _pendingLiveGrabSnapshots != null)
                blockers |= SkirtRebuildBlocker.GrabRemap;
            if (_pendingFkResumeBuild || _fkLifecycle.PendingFullBuild || _fkLifecycle.PendingInPlaceConfig ||
                _fkLifecycle.PendingWeightCleanup || EnsureStudioFkStateCurrent(forceQueryInStudio: true))
                blockers |= SkirtRebuildBlocker.FkPending;
            return blockers;
        }
    }
}
