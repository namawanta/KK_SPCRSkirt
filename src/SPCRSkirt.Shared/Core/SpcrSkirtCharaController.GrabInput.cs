using System;
using System.Collections.Generic;
using System.Globalization;
using SPCRSkirt.Config;

namespace SPCRSkirt.Core
{
    partial class SpcrSkirtCharaController
    {
        /// <summary>単一 Grab スロットのロック・解決グループ・全インスタンスのピンを解除する（TargetGroupId 切替時の旧解決キャッシュ残留を防ぐ）。</summary>
        public void ResetGrabSlotLock(int slot)
        {
            if (slot < 0 || slot >= MaxGrabSlots) return;

            _grabInstanceIndex[slot] = -1;
            _grabPointIndex[slot] = -1;
            _grabLocked[slot] = false;
            _grabActive[slot] = false;
            _grabResolvedGroupId[slot] = null;

            for (int i = 0; i < _instances.Count; i++)
            {
                var inst = _instances[i];
                if (inst == null) continue;
                inst.ResetGrabSlotLock(slot);
            }
        }

        private SkirtGrabSlotConfig GetGrabSlot(int index)
        {
            if (Config.GrabSlots == null) Config.EnsureGrabSlotsNormalized();
            if (Config.GrabSlots == null || index < 0 || index >= Config.GrabSlots.Count) return null;
            var slot = Config.GrabSlots[index];
            if (slot == null)
            {
                Config.EnsureGrabSlotsNormalized();
                slot = Config.GrabSlots[index];
            }
            return slot;
        }

        /// <summary>
        /// P1-03: [P] 貼付 / [R] リセットでスロット設定を置換した際、対象スロットの保留中対応を失効させる。
        /// 旧個別深度が貼付値を上書き復活させるのを防ぐ（保護対象外の通常解決へ流す）。
        /// </summary>
        public void InvalidatePendingLiveGrabForAllSlots()
        {
            _pendingLiveGrabSnapshots = null;
            Array.Clear(_liveGrabNeedsPick, 0, MaxGrabSlots);
            Array.Clear(_grabUnresolvedReasons, 0, MaxGrabSlots);
        }

        /// <summary>
        /// P2-06: 保留中に鎖番号が編集されたとき、旧実体が生存中なら最新編集鎖で再採取し、
        /// 破棄済みなら保留スナップショットを失効させる。
        /// </summary>
        private void RefreshPendingLiveGrabSnapshotsAfterChainEdit()
        {
            if (_pendingLiveGrabSnapshots == null) return;
            _pendingLiveGrabSnapshots = _instances.Count > 0
                ? CaptureLiveGrabSnapshotsFromCurrentInstances()
                : null;
        }

        /// <summary>
        /// R05: Timeline ApplyInt・GCT・UI 入力/貼付の全入口で [-1, 63] クランプ前に元値を検査する共通適用関数。
        /// 範囲外・構築鎖数以上・可動点なしの場合は 64-&gt;63 や -2-&gt;-1(Auto) へ化けさせず、既存アンカーを温存したまま旧ピンを即クリアする。
        /// </summary>
        internal bool TryApplyGrabChainInput(int slotIndex, int rawValue, bool markModified, out SkirtGrabChainInputStatus status)
        {
            status = SkirtGrabChainInputStatus.RejectedOutOfDomain;
            if (slotIndex < 0 || slotIndex >= MaxGrabSlots) return false;
            var slot = GetGrabSlot(slotIndex);
            if (slot == null) return false;

            _lastPickWasOutOfRange[slotIndex] = false;
            bool hasBuiltRep = false;
            var repReason = SkirtGrabUnresolvedReason.None;
            int builtCount = 0;
            bool hasMovable = false;
            if (rawValue >= 0 && rawValue <= SkirtGrabMath.MaxManualChainIndex && _instances.Count > 0)
            {
                SkirtSpcrInstance rep;
                if (TrySelectSlotRepresentativeInstance(slotIndex, out rep, out repReason, rawValue) && rep != null)
                {
                    hasBuiltRep = true;
                    builtCount = rep.GrabChainCount;
                    hasMovable = rawValue < builtCount && rep.HasMovableGrabPointOnChain(rawValue);
                }
            }

            status = SkirtGrabMath.ValidateChainInput(rawValue, hasBuiltRep, builtCount, hasMovable, out int nextValue);
            bool accepted = status == SkirtGrabChainInputStatus.AcceptedAuto || status == SkirtGrabChainInputStatus.AcceptedManual;

            if (GctValueGate.IntChanged(slot.ChainIndex, nextValue))
            {
                slot.ChainIndex = nextValue;
                if (markModified) _hasModifiedData = true;
                RefreshPendingLiveGrabSnapshotsAfterChainEdit();
            }

            // 構築前は保存域のみ検査。代表を特定できない編集値は保持し、ピンは解除する。
            if (accepted && repReason != SkirtGrabUnresolvedReason.None)
            {
                ResetGrabSlotLock(slotIndex);
                _grabUnresolvedReasons[slotIndex] = repReason;
                return false;
            }

            if (!accepted)
            {
                ResetGrabSlotLock(slotIndex);
                _grabUnresolvedReasons[slotIndex] = status == SkirtGrabChainInputStatus.RejectedNoMovablePoint
                    ? SkirtGrabUnresolvedReason.NoMovablePoint
                    : SkirtGrabUnresolvedReason.OutOfRangeChain;
                return false;
            }

            _grabUnresolvedReasons[slotIndex] = SkirtGrabUnresolvedReason.None;
            return true;
        }

        public int Grab0Chain
        {
            get { var slot = GetGrabSlot(0); return slot != null ? slot.ChainIndex : -1; }
            set { TryApplyGrabChainInput(0, value, markModified: true, out _); }
        }

        public int Grab1Chain
        {
            get { var slot = GetGrabSlot(1); return slot != null ? slot.ChainIndex : -1; }
            set { TryApplyGrabChainInput(1, value, markModified: true, out _); }
        }

        public int Grab2Chain
        {
            get { var slot = GetGrabSlot(2); return slot != null ? slot.ChainIndex : -1; }
            set { TryApplyGrabChainInput(2, value, markModified: true, out _); }
        }

        public int Grab3Chain
        {
            get { var slot = GetGrabSlot(3); return slot != null ? slot.ChainIndex : -1; }
            set { TryApplyGrabChainInput(3, value, markModified: true, out _); }
        }

        // 手入力と貼付の整数を先に読み、貼付のみ従来の浮動小数表記も許す。
        internal bool TryApplyGrabChainText(int slotIndex, string text, bool paste, out int? parsed)
        {
            parsed = null;
            int raw;
            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out raw) &&
                !int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out raw))
            {
                float value;
                if (!paste || (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                               !float.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value)) ||
                    !SkirtGrabMath.IsFinite(value)) return false;
                raw = value < -1f || value > SkirtGrabMath.MaxManualChainIndex
                    ? SkirtGrabMath.InvalidChainIndex : (int)System.Math.Round(value);
            }
            parsed = raw;
            return TryApplyGrabChainInput(slotIndex, raw, true, out _);
        }

        // 代表と全アンカーが保存可能と確認できた時点でのみ、旧 Pick をまとめて置き換える。
        private bool TryCommitGrabPick(int slotIndex, SkirtGrabSlotConfig slot, int count)
        {
            int best = SkirtGrabMath.SelectRepresentativeInstance(slot.TargetGroupId,
                SkirtGrabMath.AutoChainIndex, -1, 0f, 0f, null, null, 0,
                _grabInstanceViewsScratch, count, -1, false, out _);
            if (best < 0) return false;
            string groupId = _grabInstanceViewsScratch[best].PhysicsGroupId;
            var anchors = new List<GrabInstanceAnchor>();
            GrabInstanceAnchor origin = null;
            for (int i = 0; i < count; i++)
            {
                ref var view = ref _grabInstanceViewsScratch[i];
                if (!view.AllowGrab || view.PhysicsGroupId != groupId || view.NearestPointIndex < 0) continue;
                var inst = _instances[i];
                int point = view.NearestPointIndex;
                if (!inst.TryGetGrabChainAndDepthForPoint(point, out int chain, out float depth) ||
                    !SkirtGrabMath.CanCommitPickedChain(chain, view.BuiltChainCount, inst.IsValidGrabPoint(point)))
                {
                    ResetGrabSlotLock(slotIndex);
                    _lastPickWasOutOfRange[slotIndex] = true;
                    _grabUnresolvedReasons[slotIndex] = SkirtGrabUnresolvedReason.OutOfRangeChain;
                    return false;
                }
                var anchor = new GrabInstanceAnchor { SlotKey = view.OriginSlotKey, ChainIndex = chain, DepthRatio = depth };
                anchors.Add(anchor);
                if (i == best) origin = anchor;
            }
            if (origin == null) return false;

            slot.ChainIndex = slot.PickChainIndex = origin.ChainIndex;
            slot.DepthRatio = slot.PickDepthRatio = origin.DepthRatio;
            slot.PickOriginSlotKey = origin.SlotKey;
            slot.Anchors = anchors;
            _liveGrabNeedsPick[slotIndex] = false;
            if (_pendingLiveGrabSnapshots != null) _pendingLiveGrabSnapshots[slotIndex] = null;
            _lastPickWasOutOfRange[slotIndex] = false;
            _grabRearmRequired[slotIndex] = false;
            _grabUnresolvedReasons[slotIndex] = SkirtGrabUnresolvedReason.None;
            _grabResolvedGroupId[slotIndex] = groupId;
            _sceneConfigSettleFrames = 0;
            _hasModifiedData = true;
            return true;
        }
    }
}
