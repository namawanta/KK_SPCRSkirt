using System;
using System.Collections.Generic;
using SPCRSkirt.Config;
using UnityEngine;

namespace SPCRSkirt.Core
{
    /// <summary>
    /// <see cref="SpcrSkirtCharaController"/> のうち、Pick 時点の布長ヒントの評価・保持・失効と、
    /// 毎フレームの Grab 更新と共用する抑止判定を担当する部分。
    /// </summary>
    partial class SpcrSkirtCharaController
    {
        /// <summary>ヒントの失効判定に使う、Grab スロット 1 つ分の入力の控え。</summary>
        private struct GrabHintInput
        {
            /// <summary>有効か。</summary>
            public bool Enabled;
            /// <summary>Pick 失敗・再 Pick 待ち・再アーム待ちで抑止されているか。</summary>
            public bool Suppressed;
            /// <summary>重み。</summary>
            public float Weight;
            /// <summary>チェーン番号。</summary>
            public int Chain;
            /// <summary>深度比。</summary>
            public float Depth;
            /// <summary>ローカルオフセットの各軸。</summary>
            public float OffsetX, OffsetY, OffsetZ;
            /// <summary>ターゲット種別。</summary>
            public SkirtGrabTargetType TargetType;
            /// <summary>外部ターゲットの dicKey。</summary>
            public int TargetObjectKey;
            /// <summary>外部ターゲットの FK サブパス。</summary>
            public string TargetSubPath;
            /// <summary>設定された対象グループ ID。</summary>
            public string TargetGroupId;
            /// <summary>控えた時点の実効対象グループ ID。未解決なら null。比較には使わない。</summary>
            public string EffectiveGroupId;

            /// <summary>設定と抑止状態が、控えた時点と同じか。</summary>
            public bool Matches(ref GrabHintInput other)
            {
                return Enabled == other.Enabled && Suppressed == other.Suppressed && Weight == other.Weight &&
                    Chain == other.Chain && Depth == other.Depth && OffsetX == other.OffsetX &&
                    OffsetY == other.OffsetY && OffsetZ == other.OffsetZ && TargetType == other.TargetType &&
                    TargetObjectKey == other.TargetObjectKey &&
                    string.Equals(TargetSubPath, other.TargetSubPath, StringComparison.Ordinal) &&
                    string.Equals(TargetGroupId, other.TargetGroupId, StringComparison.Ordinal);
            }
        }

        /// <summary>ヒントに振る通し番号。UI が整形済みの文字列を使い回すための識別子で、全キャラで重複しない。</summary>
        private static int _grabClothHintSerialSource;

        private readonly SkirtClothHintResult[] _grabClothHints = new SkirtClothHintResult[MaxGrabSlots];
        private readonly int[] _grabClothHintSerials = new int[MaxGrabSlots];
        private readonly string[] _grabClothHintGroups = new string[MaxGrabSlots];
        private readonly GrabHintInput[] _grabHintInputs = new GrabHintInput[MaxGrabSlots];
        private bool _hasGrabClothHints;
        private float _grabHintReachScale;
        private int _grabHintRestGeneration;

        /// <summary>Grab スロットが有効で、適用対象となる重みを持つか。</summary>
        private static bool IsGrabSlotConfigured(SkirtGrabSlotConfig slot)
        {
            return slot != null && slot.Enabled && slot.Weight > GrabWeightEpsilon;
        }

        /// <summary>再アーム待ち、または直近の Pick 失敗により、Grab スロットの適用を抑止すべきか。</summary>
        /// <param name="slotIndex">Grab スロットの番号。</param>
        /// <param name="slot">スロットの設定。null の場合は無効として扱う。</param>
        /// <param name="nextRearmRequired">次回も再アーム待ちを続けるか。</param>
        private bool IsGrabSlotSuppressed(int slotIndex, SkirtGrabSlotConfig slot, out bool nextRearmRequired)
        {
            bool rearm = SkirtGrabMath.EvaluateGrabRearm(
                _grabRearmRequired[slotIndex],
                slot != null && slot.Enabled,
                slot != null ? slot.Weight : 0f,
                GrabWeightEpsilon,
                out nextRearmRequired);
            return rearm || _lastPickFailure[slotIndex] != SkirtGrabPickFailure.None;
        }

        /// <summary>手動指定のチェーン番号が、再構築後の再 Pick 待ちで使えない状態か。</summary>
        private bool IsGrabRePickPending(int slotIndex, int chainIndex)
        {
            return chainIndex >= 0 && _liveGrabNeedsPick[slotIndex];
        }

        /// <summary>
        /// 作業配列へ書き込み済みのインスタンスとアンカーを使い、手動指定のチェーンを全インスタンスへ写像する。
        /// 毎フレームの解決と布長ヒントの候補探索で共用し、結果は指定された出力配列だけへ書き込む。
        /// </summary>
        /// <param name="slotIndex">Grab スロットの番号。</param>
        /// <param name="cfg">スロットの設定。</param>
        /// <param name="chainIndex">写像するチェーン番号。候補探索では設定値と異なる番号を渡す。</param>
        /// <param name="instanceCount">作業配列に書き込み済みのインスタンス数。</param>
        /// <param name="anchorCount">作業配列に書き込み済みのアンカー数。</param>
        /// <param name="activeInstance">現在掴んでいる代表インスタンスの番号。なければ -1。</param>
        /// <param name="chains">インスタンスごとのチェーン番号の書き込み先。</param>
        /// <param name="depths">インスタンスごとの深度比の書き込み先。</param>
        /// <param name="groupId">解決した対象グループ ID。</param>
        /// <param name="cacheGroup">解決したグループを実行時の値として保持すべきか。</param>
        /// <param name="primary">代表インスタンスの番号。</param>
        /// <param name="reason">解決できなかった理由。</param>
        private bool TryMapManualGrabChain(int slotIndex, SkirtGrabSlotConfig cfg, int chainIndex,
            int instanceCount, int anchorCount, int activeInstance, int[] chains, float[] depths,
            out string groupId, out bool cacheGroup, out int primary, out SkirtGrabUnresolvedReason reason)
        {
            return SkirtGrabMath.TryResolveManualGrabSlot(
                cfg.TargetGroupId,
                _grabResolvedGroupId[slotIndex],
                chainIndex,
                cfg.PickChainIndex,
                cfg.DepthRatio,
                cfg.PickDepthRatio,
                cfg.PickOriginSlotKey,
                _grabAnchorViewsScratch,
                anchorCount,
                _grabInstanceViewsScratch,
                instanceCount,
                chains,
                depths,
                out groupId,
                out cacheGroup,
                out primary,
                out reason,
                activeInstance);
        }

        /// <summary>
        /// Pick 時点の布長ヒントを返す。設定・到達倍率・Rest 世代が変わっていれば、先に該当するヒントを失効させる。
        /// 布長の再計算は行わない。
        /// </summary>
        /// <param name="slotIndex">Grab スロットの番号（0 始まり）。</param>
        /// <param name="hint">評価結果。</param>
        /// <param name="serial">ヒントの通し番号。内容が変わると必ず別の値になる。</param>
        /// <returns>表示すべきヒントがある場合は true。</returns>
        internal bool TryGetGrabClothHint(int slotIndex, out SkirtClothHintResult hint, out int serial)
        {
            RefreshGrabClothHints();
            bool valid = _hasGrabClothHints && slotIndex >= 0 && slotIndex < MaxGrabSlots &&
                _grabClothHints[slotIndex].Kind != SkirtClothHintKind.None;
            hint = valid ? _grabClothHints[slotIndex] : default(SkirtClothHintResult);
            serial = valid ? _grabClothHintSerials[slotIndex] : 0;
            return valid;
        }

        /// <summary>全 Grab スロットの布長ヒントを失効させる。</summary>
        private void ClearGrabClothHints()
        {
            if (!_hasGrabClothHints) return;
            for (int s = 0; s < MaxGrabSlots; s++) ClearGrabClothHint(s);
            _hasGrabClothHints = false;
        }

        /// <summary>1 スロット分の布長ヒントを失効させる。</summary>
        private void ClearGrabClothHint(int slotIndex)
        {
            _grabClothHints[slotIndex] = default(SkirtClothHintResult);
            _grabClothHintSerials[slotIndex] = 0;
            _grabClothHintGroups[slotIndex] = null;
        }

        /// <summary>
        /// ヒントの根拠になった入力を現在値と比べ、変わったものを失効させる。ヒントがなければ何もしない。
        /// 到達倍率と Rest 世代の変化は全スロット、スロット設定の変化は対象スロットと同じグループのスロットへ及ぶ。
        /// </summary>
        private void RefreshGrabClothHints()
        {
            if (!_hasGrabClothHints) return;
            if (Config.GrabMaxReachScale != _grabHintReachScale || SumRestGenerations() != _grabHintRestGeneration)
            {
                ClearGrabClothHints();
                return;
            }
            for (int s = 0; s < MaxGrabSlots; s++)
            {
                var current = CaptureGrabHintInput(s);
                if (current.Matches(ref _grabHintInputs[s])) continue;
                ClearGrabClothHintsRelatedTo(s, _grabHintInputs[s].EffectiveGroupId);
                ClearGrabClothHintsRelatedTo(s, current.EffectiveGroupId);
                _grabHintInputs[s] = current;
            }
        }

        /// <summary>
        /// 指定スロットのヒントと、同じ対象グループを使うスロットのヒントを失効させる。
        /// グループが未解決の場合は、影響範囲を特定できないため全スロットを対象にする。
        /// </summary>
        private void ClearGrabClothHintsRelatedTo(int slotIndex, string groupId)
        {
            for (int s = 0; s < MaxGrabSlots; s++)
            {
                if (s == slotIndex || string.IsNullOrEmpty(groupId) ||
                    string.Equals(_grabClothHintGroups[s], groupId, StringComparison.Ordinal))
                    ClearGrabClothHint(s);
            }
        }

        /// <summary>失効判定に使う、スロットの現在の入力を採取する。</summary>
        private GrabHintInput CaptureGrabHintInput(int slotIndex)
        {
            var slot = GetGrabSlot(slotIndex);
            if (slot == null) return default(GrabHintInput);
            var offset = slot.LocalOffset;
            return new GrabHintInput
            {
                Enabled = slot.Enabled,
                Suppressed = IsGrabSlotSuppressed(slotIndex, slot, out _) || IsGrabRePickPending(slotIndex, slot.ChainIndex),
                Weight = slot.Weight,
                Chain = slot.ChainIndex,
                Depth = slot.DepthRatio,
                OffsetX = offset != null ? offset.X : 0f,
                OffsetY = offset != null ? offset.Y : 0f,
                OffsetZ = offset != null ? offset.Z : 0f,
                TargetType = slot.TargetType,
                TargetObjectKey = slot.TargetObjectKey,
                TargetSubPath = slot.TargetSubPath,
                TargetGroupId = slot.TargetGroupId,
                EffectiveGroupId = GetResolvedGroupId(slotIndex, slot)
            };
        }

        /// <summary>全インスタンスの Rest 世代の合計を返す。世代は増える一方なので、どれか 1 つの更新でも値が変わる。</summary>
        private int SumRestGenerations()
        {
            int sum = 0;
            for (int i = 0; i < _instances.Count; i++)
                if (_instances[i] != null) sum = unchecked(sum + _instances[i].RestGeneration);
            return sum;
        }

        /// <summary>Pick を始める前に、対象スロットと同じグループのヒントを失効させる。</summary>
        private void BeginGrabClothHintPick(int slotIndex, SkirtGrabSlotConfig slot)
        {
            RefreshGrabClothHints();
            if (_hasGrabClothHints) ClearGrabClothHintsRelatedTo(slotIndex, GetResolvedGroupId(slotIndex, slot));
        }

        /// <summary>
        /// 確定した Pick を 1 回だけ評価し、案内すべき問題があればヒントとして保持する。
        /// 拘束長が最新だと確認できない場合は、Pick の結果を変えずにヒントだけを保留する。
        /// </summary>
        /// <param name="slotIndex">Pick に成功したスロットの番号。</param>
        /// <param name="slot">スロットの設定。</param>
        /// <param name="target">オフセットを含む目標のワールド位置。</param>
        private void EvaluateGrabClothHint(int slotIndex, SkirtGrabSlotConfig slot, Vector3 target)
        {
            if (_hasGrabClothHints) ClearGrabClothHintsRelatedTo(slotIndex, GetResolvedGroupId(slotIndex, slot));
            if (!TryEvaluateGrabCloth(slotIndex, slot, target, out var result, out string groupId) ||
                result.Kind == SkirtClothHintKind.None) return;

            _grabClothHints[slotIndex] = result;
            _grabClothHintSerials[slotIndex] = ++_grabClothHintSerialSource;
            _grabClothHintGroups[slotIndex] = groupId;
            _grabHintReachScale = Config.GrabMaxReachScale;
            _grabHintRestGeneration = SumRestGenerations();
            for (int s = 0; s < MaxGrabSlots; s++) _grabHintInputs[s] = CaptureGrabHintInput(s);
            _hasGrabClothHints = true;
        }

        /// <summary>確定した新しいアンカーから実際のポイントを求め、布長と代替チェーンを評価する。評価できなければ false。</summary>
        private bool TryEvaluateGrabCloth(int slotIndex, SkirtGrabSlotConfig slot, Vector3 target,
            out SkirtClothHintResult result, out string groupId)
        {
            result = default(SkirtClothHintResult);
            groupId = null;
            if (IsStudioSkirtFkActive || !IsGrabSlotConfigured(slot) || SkirtGrabMath.IsAutoChainIndex(slot.ChainIndex) ||
                IsGrabSlotSuppressed(slotIndex, slot, out _)) return false;

            int count = _instances.Count;
            var chains = new int[count];
            var depths = new float[count];
            PopulateGrabInstanceViewsScratch(false, target);
            int anchorCount = PopulateGrabAnchorViewsScratch(slot.Anchors);
            if (!TryMapManualGrabChain(slotIndex, slot, slot.ChainIndex, count, anchorCount, -1, chains, depths,
                out groupId, out _, out int primary, out _)) return false;

            var inputs = new SkirtClothInstance[count];
            for (int i = 0; i < count; i++)
            {
                var inst = _instances[i];
                if (!IsInstanceGrabAllowed(inst, groupId) || inst.GrabChainCount <= 0) continue;
                if (inst.EvaluateRestFreshness() != SkirtRestFreshness.Fresh) return false;
                var graph = new SkirtClothPathGraph();
                if (!inst.TryFillClothPathGraph(graph, Config.GrabMaxReachScale)) return false;
                var rootRequired = new float[graph.PointCount];
                for (int p = 0; p < rootRequired.Length; p++)
                    if (graph.IsFixed(p)) rootRequired[p] = PointDistance(target, inst.GetGrabPointPosition(p));
                inputs[i] = new SkirtClothInstance { Graph = graph, RootRequired = rootRequired };
            }

            var points = new int[count];
            FillGrabPoints(inputs, groupId, chains, depths, points);
            var partners = CollectClothPartners(slotIndex, target, inputs);

            // 相手の解決で書き換えた作業配列を、候補探索のために対象スロットの内容へ戻す。
            PopulateGrabInstanceViewsScratch(false, target);
            anchorCount = PopulateGrabAnchorViewsScratch(slot.Anchors);
            string targetGroup = groupId;
            result = SkirtClothPathLogic.Evaluate(slotIndex, slot.Weight, points, inputs, partners,
                chains[primary], _instances[primary].GrabChainCount, SkirtGrabMath.MaxManualChainIndex,
                _instances[primary].IsGrabChainLoop,
                (chain, candidatePoints) =>
                {
                    if (!TryMapManualGrabChain(slotIndex, slot, chain, count, anchorCount, -1, chains, depths,
                        out string mappedGroup, out _, out _, out _) || mappedGroup != targetGroup) return false;
                    FillGrabPoints(inputs, targetGroup, chains, depths, candidatePoints);
                    return true;
                });
            return true;
        }

        /// <summary>
        /// 実際に掴みが適用される相手スロットだけを集める。
        /// 手動指定は現在の設定から求め、Auto は有効なロック中のポイントを使う。
        /// </summary>
        private SkirtClothPartner[] CollectClothPartners(int slotIndex, Vector3 target, SkirtClothInstance[] inputs)
        {
            int count = inputs.Length;
            var partners = new List<SkirtClothPartner>(MaxGrabSlots);
            for (int s = 0; s < MaxGrabSlots; s++)
            {
                if (s == slotIndex) continue;
                var slot = GetGrabSlot(s);
                if (!IsGrabSlotConfigured(slot) || IsGrabSlotSuppressed(s, slot, out _) ||
                    IsGrabRePickPending(s, slot.ChainIndex) ||
                    !TryGetOffsetGrabTarget(s, slot, out Vector3 partnerTarget, out _)) continue;

                var points = new int[count];
                if (SkirtGrabMath.IsAutoChainIndex(slot.ChainIndex))
                {
                    bool locked = _grabActive[s] && _grabLocked[s];
                    string autoGroup = GetResolvedGroupId(s, slot);
                    for (int i = 0; i < count; i++)
                        points[i] = locked && inputs[i] != null && IsInstanceGrabAllowed(_instances[i], autoGroup)
                            ? _instances[i].ResolveGrabPointIndexForSlot(s) : -1;
                }
                else
                {
                    int activeInstance = _grabActive[s] ? _grabInstanceIndex[s] : -1;
                    PopulateGrabInstanceViewsScratch(activeInstance < 0 && NeedsNearestGrab(slot, slot.ChainIndex), partnerTarget);
                    int anchorCount = PopulateGrabAnchorViewsScratch(slot.Anchors);
                    var chains = new int[count];
                    var depths = new float[count];
                    if (!TryMapManualGrabChain(s, slot, slot.ChainIndex, count, anchorCount, activeInstance, chains, depths,
                        out string partnerGroup, out _, out _, out _)) continue;
                    FillGrabPoints(inputs, partnerGroup, chains, depths, points);
                }

                bool shared = false;
                for (int i = 0; i < count; i++) shared |= points[i] >= 0;
                if (!shared) continue;
                partners.Add(new SkirtClothPartner
                {
                    Slot = s,
                    Weight = slot.Weight,
                    RequiredDistance = PointDistance(target, partnerTarget),
                    Points = points
                });
            }
            return partners.ToArray();
        }

        /// <summary>インスタンスごとのチェーン番号と深度比を、評価対象のインスタンスについてだけポイント番号へ変換する。</summary>
        private void FillGrabPoints(SkirtClothInstance[] inputs, string groupId, int[] chains, float[] depths, int[] points)
        {
            for (int i = 0; i < inputs.Length; i++)
                points[i] = inputs[i] != null && chains[i] >= 0 && IsInstanceGrabAllowed(_instances[i], groupId)
                    ? _instances[i].ResolveGrabPointIndexForChain(chains[i], depths[i]) : -1;
        }

        /// <summary>2 点間の直線距離（m）を返す。</summary>
        private static float PointDistance(Vector3 a, Vector3 b)
        {
            float x = a.x - b.x, y = a.y - b.y, z = a.z - b.z;
            return (float)Math.Sqrt(x * x + y * y + z * z);
        }
    }
}
