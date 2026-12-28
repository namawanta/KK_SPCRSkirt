using System;
using SPCRSkirt.Config;
using SPCRSkirt.Deform;
using SPCRSkirt.Timeline;
using UnityEngine;

namespace SPCRSkirt.Core
{
    /// <summary>
    /// <see cref="SpcrSkirtCharaController"/> のうち、Timeline の上書き値の記録と反映、UI・GCT との優先順位の調停を担当する部分。
    /// 補間通知は記録だけを行い、設定への要求確定（Stage A）と実体への反映（Stage B）を <c>TickLateUpdate</c>・再構築・FK 復帰の各経路から呼び出す。
    /// どちらの段階も冪等で、変更済みの印や保護データの上書き許可は発行しない。
    /// </summary>
    partial class SpcrSkirtCharaController
    {
        private readonly SkirtTimelineOverrideState _timelineOverrides = new SkirtTimelineOverrideState();
        private readonly SkirtConfirmedCleanupStrengths _confirmedCleanup = new SkirtConfirmedCleanupStrengths();

        // ---- 記録 -----------------------------------------------------------------------------

        /// <summary>Timeline の bool の補間通知を記録する。</summary>
        internal void RecordTimelineBool(SkirtTimelineParam parameter, bool value)
        {
            _timelineOverrides.RecordBool(parameter.ParamId, parameter.SlotIndex, value, Time.frameCount);
        }

        /// <summary>
        /// Timeline の int の補間通知を記録する。
        /// 再構築の待機中に掴むチェーンが変わった場合は、そのスロットの古い引き継ぎ情報だけを失効させる。
        /// </summary>
        internal void RecordTimelineInt(SkirtTimelineParam parameter, int value)
        {
            int slot = parameter.SlotIndex;
            if (!_timelineOverrides.RecordInt(parameter.ParamId, slot, value, Time.frameCount)) return;
            if (_pendingLiveGrabSnapshots == null || _pendingLiveGrabSnapshots[slot] == null) return;
            var config = GetGrabSlot(slot);
            if (config != null && config.ChainIndex != value) _pendingLiveGrabSnapshots[slot] = null;
        }

        /// <summary>Timeline の float の補間通知を記録する。</summary>
        internal void RecordTimelineFloat(SkirtTimelineParam parameter, float value)
        {
            _timelineOverrides.RecordFloat(parameter.SlotKey, parameter.ParamId, parameter.SlotIndex, value, Time.frameCount);
        }

        /// <summary>Timeline の Vector3 の補間通知を記録する。</summary>
        internal void RecordTimelineVector(SkirtTimelineParam parameter, Vector3 value)
        {
            _timelineOverrides.RecordVector(parameter.SlotKey, parameter.ParamId, parameter.SlotIndex,
                value.x, value.y, value.z, Time.frameCount);
        }

        // ---- 読み出し -------------------------------------------------------------------------

        /// <summary>Timeline に渡す bool の現在値を返す。未反映の上書き値を優先し、なければ設定値を返す。</summary>
        internal bool GetTimelineBool(SkirtTimelineParam parameter)
        {
            bool value;
            if (parameter.ParamId == "deform.enabled")
                return _timelineOverrides.TryGetDeformEnabled(out value) ? value : Config.EnableSurfaceDeform;
            if (parameter.ParamId != "grab.enabled") return false;
            if (_timelineOverrides.TryGetGrabEnabled(parameter.SlotIndex, out value)) return value;
            var slot = GetGrabSlot(parameter.SlotIndex);
            return slot != null && slot.Enabled;
        }

        /// <summary>
        /// Timeline に渡すチェーン番号の現在値を返す。対象のスロットがなければ -1。
        /// 上書き中は、現在の構築世代で検査する前なら入力値、検査後なら拒否（-2）を含む実効値になる。
        /// </summary>
        internal int GetTimelineInt(SkirtTimelineParam parameter)
        {
            if (parameter.ParamId != "grab.chain") return 0;
            if (_timelineOverrides.TryGetGrabChain(parameter.SlotIndex, out int value)) return value;
            var slot = GetGrabSlot(parameter.SlotIndex);
            return slot != null ? slot.ChainIndex : -1;
        }

        /// <summary>Timeline に渡す float の現在値を返す。未反映の上書き値を優先し、なければ実体または設定の値を返す。</summary>
        internal float GetTimelineFloat(SkirtTimelineParam parameter)
        {
            float value;
            switch (parameter.ParamId)
            {
            case "grab.weight":
                if (_timelineOverrides.TryGetGrabFloat(parameter.SlotIndex, SkirtTimelineGrabField.Weight, out value)) return value;
                var weightSlot = GetGrabSlot(parameter.SlotIndex);
                return weightSlot != null ? weightSlot.Weight : 0f;
            case "grab.depth":
                if (_timelineOverrides.TryGetGrabFloat(parameter.SlotIndex, SkirtTimelineGrabField.Depth, out value)) return value;
                var depthSlot = GetGrabSlot(parameter.SlotIndex);
                return depthSlot != null ? depthSlot.DepthRatio : 0.85f;
            }
            return TryGetTimelineGroupFloat(parameter.SlotKey, parameter.ParamId, out value) ? value : 0f;
        }

        /// <summary>Timeline に渡す Vector3 の現在値を返す。未反映の上書き値を優先し、なければ実体または設定の値を返す。</summary>
        internal Vector3 GetTimelineVector(SkirtTimelineParam parameter)
        {
            if (parameter.ParamId == "grab.offset")
            {
                if (_timelineOverrides.TryGetGrabOffset(parameter.SlotIndex, out float x, out float y, out float z))
                    return new Vector3(x, y, z);
                var offset = GetGrabSlot(parameter.SlotIndex)?.LocalOffset;
                return offset != null ? offset.ToVector3() : default(Vector3);
            }
            return TryGetTimelineGroupVector(parameter.SlotKey, parameter.ParamId, out Vector3 value) ? value : default(Vector3);
        }

        /// <summary>
        /// グループ指定の float の実効値を読み出す（F3 反映）。
        /// Timeline の上書き値を最優先する。物理項目は、稼働インスタンスの実値、グループ設定、キャラ共通物理の順に参照する。
        /// L2 の数値はキャラ共通のため、上書きがなければ常にルートの設定を返す。
        /// </summary>
        /// <param name="groupId">グループ ID。空の場合、物理項目では既定グループ、L2 の数値ではキャラ全体を指す。</param>
        /// <param name="paramId">パラメータ ID。</param>
        /// <param name="value">読み出した値。</param>
        public bool TryGetTimelineGroupFloat(string groupId, string paramId, out float value)
        {
            value = 0f;
            if (!SkirtTimelineOverrideState.TryParseField(paramId, out var field) || SkirtTimelineOverrideState.IsVector(field))
                return false;
            if (_timelineOverrides.TryGetField(groupId, field, out value, out _, out _)) return true;

            if (field == SkirtTimelineField.DeformMargin || field == SkirtTimelineField.DeformMaxOffset)
            {
                ReadPhysicsField(Config, field, out value, out _, out _);
                return true;
            }

            ResolveTimelineGroupId(ref groupId);
            for (int i = 0; i < _instances.Count; i++)
            {
                var inst = _instances[i];
                if (inst == null || !string.Equals(inst.PhysicsGroupId, groupId, StringComparison.Ordinal)) continue;
                return inst.TryGetRuntimeFloat(paramId, out value);
            }

            var physics = Config.GetEditablePhysicsReadOnly(groupId);
            if (physics == null) return false;
            ReadPhysicsField(physics, field, out value, out _, out _);
            return true;
        }

        /// <summary>
        /// グループ指定のベクトル値（風力・重力）の実効値を読み出す。
        /// 参照順は <see cref="TryGetTimelineGroupFloat"/> の物理項目と同じ。
        /// </summary>
        public bool TryGetTimelineGroupVector(string groupId, string paramId, out Vector3 value)
        {
            value = default(Vector3);
            if (!SkirtTimelineOverrideState.TryParseField(paramId, out var field) || !SkirtTimelineOverrideState.IsVector(field))
                return false;
            if (_timelineOverrides.TryGetField(groupId, field, out float x, out float y, out float z))
            {
                value = new Vector3(x, y, z);
                return true;
            }

            ResolveTimelineGroupId(ref groupId);
            for (int i = 0; i < _instances.Count; i++)
            {
                var inst = _instances[i];
                if (inst == null || !string.Equals(inst.PhysicsGroupId, groupId, StringComparison.Ordinal)) continue;
                return inst.TryGetRuntimeVector(paramId, out value);
            }

            var physics = Config.GetEditablePhysicsReadOnly(groupId);
            if (physics == null) return false;
            ReadPhysicsField(physics, field, out x, out y, out z);
            value = new Vector3(x, y, z);
            return true;
        }

        /// <summary>グループ ID が null または空文字なら、既定グループ（"skirt"）の ID に置き換える。</summary>
        private static void ResolveTimelineGroupId(ref string groupId)
        {
            if (string.IsNullOrEmpty(groupId)) groupId = PhysicsGroupIds.Default;
        }

        // ---- Stage A / Stage B ----------------------------------------------------------------

        /// <summary>
        /// Stage A: Timeline が所有する L2 の有効状態と、チェーン番号を除く Grab の項目を設定へ反映する。
        /// 再構築の判定、同期 FK 復帰、再構築本体の前に呼ぶ。変更済みの印と上書き許可は発行しない。
        /// </summary>
        private void ConfirmTimelineRequests()
        {
            if (!_timelineOverrides.HasConfigRequests) return;

            if (_timelineOverrides.TryGetDeformEnabled(out bool deformEnabled)) Config.EnableSurfaceDeform = deformEnabled;
            for (int s = 0; s < MaxGrabSlots; s++)
            {
                BakeTimelineGrab(s, SkirtTimelineGrabField.Enabled);
                BakeTimelineGrab(s, SkirtTimelineGrabField.Weight);
                BakeTimelineGrab(s, SkirtTimelineGrabField.Depth);
                BakeTimelineGrab(s, SkirtTimelineGrabField.Offset);
            }
            _timelineOverrides.CommitConfigRequests();
        }

        /// <summary>
        /// Stage B: 上書き値を稼働中の実体へ反映する。
        /// L2 の有効状態は設定との同値ではなく実体の適用済みの状態と比べ、差がある場合だけ切り替える。
        /// 再構築の待機中は、作り直しで番号が変わり得るチェーン番号だけを保留する。
        /// </summary>
        private void ApplyTimelineToInstances()
        {
            if (_instances.Count == 0) return;
            SyncSurfaceDeformGate();

            bool newBuild = _timelineOverrides.AppliedBuildGeneration != _timelineOverrides.BuildGeneration;
            if (newBuild || _timelineOverrides.HasPendingFields)
            {
                for (int i = 0; i < _instances.Count; i++)
                {
                    var inst = _instances[i];
                    if (inst == null) continue;
                    inst.ApplyTimelineFields(newBuild
                        ? _timelineOverrides.GetActiveFields(inst.PhysicsGroupId)
                        : _timelineOverrides.GetPendingFields(inst.PhysicsGroupId));
                }
                _timelineOverrides.CommitFields();
            }

            if (_rebuildPending || _rebuildDeferredUntilVisible) return;
            for (int s = 0; s < MaxGrabSlots; s++)
            {
                var slot = GetGrabSlot(s);
                if (slot == null || !_timelineOverrides.NeedsGrabChainApply(s, slot.ChainIndex, out int raw)) continue;
                TryApplyGrabChainInput(s, raw, markModified: false, out _);
                _timelineOverrides.CommitGrabChain(s, slot.ChainIndex);
            }
        }

        /// <summary>
        /// 構築に成功した実体の世代を進め、Stage B を完了する。
        /// Grab の引き継ぎと L2 の構築より後、最終コライダー同期と初回 Settle より前に呼ぶ。
        /// </summary>
        private void CompleteTimelineAfterBuild()
        {
            if (_instances.Count == 0) return;
            for (int i = 0; i < _instances.Count; i++) _timelineOverrides.EnsureGroup(_instances[i].PhysicsGroupId);
            _timelineOverrides.NotifyBuilt();
            ApplyTimelineToInstances();
        }

        /// <summary>同期 FK 復帰の前に Stage A を実行し、FK 中に届いた変更がある実体へ設定の再合成を要求する。</summary>
        private void PrepareTimelineForFkResume()
        {
            ConfirmTimelineRequests();
            bool deformEnabled = Config.EnableSurfaceDeform;
            for (int i = 0; i < _instances.Count; i++)
            {
                var inst = _instances[i];
                if (inst != null && (_timelineOverrides.GetPendingFields(inst.PhysicsGroupId) != 0 ||
                    inst.NeedsSurfaceDeformGate(deformEnabled)))
                {
                    inst.RequestFkResumeConfig();
                }
            }
        }

        /// <summary>
        /// 設定の L2 の有効状態を、設定の複製やカーブの再生成をせずに稼働中の実体へ反映する。
        /// 優先度の高い順に、同じ優先度では Weight Cleanup を使わない実体から切り替える。Weight Cleanup は適用し直さない。
        /// 自キャラの L2 が無効でも、他キャラ向けのコライダー供給は維持する。
        /// </summary>
        private void SyncSurfaceDeformGate()
        {
            if (!IsConfigEnabled || IsStudioSkirtFkActive || _instances.Count == 0) return;
            bool enabled = Config.EnableSurfaceDeform;
            bool needed = false;
            for (int i = 0; i < _instances.Count && !needed; i++) needed = CanSwitchSurfaceDeform(_instances[i], enabled);
            if (!needed) return;

            bool measured = SkirtPipelineDiagnostics.Enabled;
            if (measured) SkirtPipelineDiagnostics.StartDeformSwitch();
            try
            {
                for (int priority = 3; priority >= 1; priority--)
                    for (int pass = 0; pass < 2; pass++)
                        for (int i = 0; i < _instances.Count; i++)
                        {
                            var inst = _instances[i];
                            if (inst == null || inst.DeformerPriority != priority ||
                                ConfirmedCleanupStrength(inst) <= 0f != (pass == 0)) continue;
                            if (CanSwitchSurfaceDeform(inst, enabled)) inst.SetSurfaceDeformGateInPlace(enabled);
                        }
                for (int i = 0; i < _instances.Count; i++) _instances[i]?.SyncColliders(Config);
                SkirtSurfaceDeformManager.SyncCharacterSupplier(this);
            }
            finally
            {
                if (measured) SkirtPipelineDiagnostics.EndDeformSwitch();
            }
        }

        /// <summary>実体の L2 を今切り替えるべきか。Weight Cleanup の強度を編集中のグループでは、新規構築だけを確定まで保留する。</summary>
        private bool CanSwitchSurfaceDeform(SkirtSpcrInstance inst, bool enabled)
        {
            return inst != null && inst.NeedsSurfaceDeformGate(enabled) && !(enabled && IsCleanupStrengthEditing(inst));
        }

        // ---- 確定済みの Weight Cleanup 強度 ---------------------------------------------------

        /// <summary>
        /// 設定にある Weight Cleanup 強度を、現在の衣装世代の確定値として記録する。
        /// 設定の読込・差し替え時と、UI の編集が確定した時だけ呼ぶ。
        /// </summary>
        internal void ConfirmWeightCleanupStrengths()
        {
            _confirmedCleanup.Begin(Outfit.Generation);
            var groups = Config.Groups;
            if (groups == null) return;
            for (int i = 0; i < groups.Count; i++)
                if (groups[i] != null) _confirmedCleanup.Confirm(groups[i].GroupId, groups[i].WeightCleanupStrength);
        }

        /// <summary>実体のグループについて、確定済みの Weight Cleanup 強度を返す。</summary>
        private float ConfirmedCleanupStrength(SkirtSpcrInstance inst)
        {
            if (!_confirmedCleanup.IsCurrent(Outfit.Generation)) ConfirmWeightCleanupStrengths();
            return _confirmedCleanup.Get(inst.PhysicsGroupId);
        }

        /// <summary>実体のグループに、まだ確定していない Weight Cleanup 強度の編集があるか。</summary>
        private bool IsCleanupStrengthEditing(SkirtSpcrInstance inst)
        {
            var group = Config.FindGroup(inst.PhysicsGroupId);
            return group != null && GctValueGate.FloatChanged(ConfirmedCleanupStrength(inst), group.WeightCleanupStrength);
        }

        // ---- 消去 -----------------------------------------------------------------------------

        /// <summary>設定にある全グループの領域を確保する。補間通知の記録中にメモリを確保しないよう、構成の変更時に呼ぶ。</summary>
        private void RegisterTimelineGroups()
        {
            var groups = _config != null ? _config.Groups : null;
            if (groups == null) return;
            for (int i = 0; i < groups.Count; i++)
                if (groups[i] != null) _timelineOverrides.EnsureGroup(groups[i].GroupId);
        }

        /// <summary>このキャラの Timeline の上書きをすべて消去する。設定の全置換、衣装の読み直し、キャラの破棄で使う。</summary>
        internal void ClearTimelineOverrides()
        {
            _timelineOverrides.ClearAll();
            RegisterTimelineGroups();
        }

        /// <summary>全キャラの Timeline の上書きを消去する。シーンの置換と消去で使う。</summary>
        internal static void ClearAllTimelineOverrides()
        {
            for (int i = 0; i < AllControllers.Count; i++) AllControllers[i]?.ClearTimelineOverrides();
        }

        /// <summary>削除したグループの上書きを失効させる。同じ ID で作り直しても以前の値は復活しない。</summary>
        internal void RemoveTimelineGroup(string groupId)
        {
            _timelineOverrides.RemoveGroup(groupId);
        }

        // ---- 手動編集との調停 -----------------------------------------------------------------

        /// <summary>現在、UI や GCT の入力より Timeline を優先するか。</summary>
        private bool IsTimelinePrioritized()
        {
            return _timelineOverrides.IsTimelinePrioritized(SpcrSkirtTimeline.GetPlaybackState(), Time.frameCount);
        }

        /// <summary>
        /// グループの物理項目の手動編集を始める。
        /// 上書き中の値を 3 軸とも編集先へ確定してから解除するため、編集しない軸の表示値も失われない。
        /// </summary>
        /// <param name="physics">編集先の物理設定。</param>
        /// <param name="groupId">編集するグループ。</param>
        /// <param name="field">編集する項目。</param>
        /// <returns>編集してよい場合は true。Timeline が優先され、所有権を維持する場合は false。</returns>
        internal bool BeginTimelinePhysicsEdit(SPCRSkirtConfig physics, string groupId, SkirtTimelineField field)
        {
            if (!_timelineOverrides.IsGroupActive(groupId, field)) return true;
            if (IsTimelinePrioritized()) return false;
            if (_timelineOverrides.TryGetField(groupId, field, out float x, out float y, out float z))
                WritePhysicsField(physics, field, x, y, z);
            _timelineOverrides.ReleaseGroupFields(groupId, 1 << (int)field);
            return true;
        }

        /// <summary>キャラ共通の L2 の数値の手動編集を始める。停止中は全体の上書きを設定へ確定し、グループ指定の上書きも解除する。</summary>
        /// <returns>編集してよい場合は true。Timeline が優先され、所有権を維持する場合は false。</returns>
        internal bool BeginTimelineDeformEdit(SkirtTimelineField field)
        {
            return BeginTimelineDeformEdit(field, out _);
        }

        /// <summary>L2 の数値の手動編集を始め、解除した上書きがあったかも返す。</summary>
        private bool BeginTimelineDeformEdit(SkirtTimelineField field, out bool released)
        {
            released = false;
            bool character = _timelineOverrides.IsCharacterActive(field);
            if (IsTimelinePrioritized()) return !character;
            if (character && _timelineOverrides.TryGetField(string.Empty, field, out float x, out _, out _))
                WritePhysicsField(Config, field, x, 0f, 0f);
            released = _timelineOverrides.ReleaseDeformField(field);
            return true;
        }

        /// <summary>L2 の有効状態の手動編集を始める。停止中は上書き値を設定へ確定してから解除する。</summary>
        /// <returns>編集してよい場合は true。Timeline が優先され、所有権を維持する場合は false。</returns>
        internal bool BeginTimelineDeformEnabledEdit()
        {
            return BeginTimelineDeformEnabledEdit(out _);
        }

        /// <summary>L2 の有効状態の手動編集を始め、解除した上書きがあったかも返す。</summary>
        private bool BeginTimelineDeformEnabledEdit(out bool released)
        {
            released = false;
            if (!_timelineOverrides.TryGetDeformEnabled(out bool value)) return true;
            if (IsTimelinePrioritized()) return false;
            Config.EnableSurfaceDeform = value;
            _timelineOverrides.ReleaseDeformEnabled();
            released = true;
            return true;
        }

        /// <summary>Grab の 1 項目の手動編集を始める。停止中は上書き値を設定へ確定してから解除する。</summary>
        /// <returns>編集してよい場合は true。Timeline が優先され、所有権を維持する場合は false。</returns>
        internal bool BeginTimelineGrabEdit(int slotIndex, SkirtTimelineGrabField field)
        {
            if (!_timelineOverrides.IsGrabActive(slotIndex, field)) return true;
            if (IsTimelinePrioritized()) return false;
            BakeTimelineGrab(slotIndex, field);
            _timelineOverrides.ReleaseGrab(slotIndex, field);
            return true;
        }

        /// <summary>プリセットの読込で置き換える前に、グループの物理項目の上書きを解除する。Timeline が優先される間は維持する。</summary>
        internal void ReleaseTimelineGroupPhysics(string groupId)
        {
            if (!IsTimelinePrioritized()) _timelineOverrides.ReleaseGroupFields(groupId, SkirtTimelineOverrideState.PhysicsMask);
        }

        /// <summary>
        /// 全 Grab スロットの設定を置き換える。
        /// 停止中は全スロットの上書きを解除する。Timeline が優先される間は、所有中の項目だけを元の値へ戻す。
        /// </summary>
        /// <param name="replace">Grab の設定を置き換える処理。</param>
        internal void ReplaceGrabSettings(Action replace)
        {
            if (!IsTimelinePrioritized())
            {
                _timelineOverrides.ReleaseAllGrab();
                replace();
                return;
            }

            var chains = new int[MaxGrabSlots];
            for (int s = 0; s < MaxGrabSlots; s++) chains[s] = GetGrabSlot(s)?.ChainIndex ?? -1;
            replace();
            ConfirmTimelineRequests();
            for (int s = 0; s < MaxGrabSlots; s++)
            {
                var slot = GetGrabSlot(s);
                if (slot != null && _timelineOverrides.IsGrabActive(s, SkirtTimelineGrabField.Chain)) slot.ChainIndex = chains[s];
            }
        }

        /// <summary>
        /// カードの貼り付け・リセットを、Timeline の所有権に従って実行する。
        /// 停止中は表示値を貼り付け先へ確定して上書きを解除し、その後で <paramref name="copy"/> を実行する。
        /// Timeline が優先される間は、所有中の項目だけを貼り付け前の値へ戻す。
        /// </summary>
        /// <param name="source">貼り付け元の設定。</param>
        /// <param name="target">貼り付け先の設定。</param>
        /// <param name="groupId">物理項目の対象グループ。</param>
        /// <param name="fields">カードに含まれる数値項目のマスク。</param>
        /// <param name="includeDeformEnabled">カードが L2 の有効状態を含むか。</param>
        /// <param name="copy">第 1 引数から第 2 引数へカードの項目を複製する処理。</param>
        internal void PasteTimelineSection(SPCRSkirtConfig source, SPCRSkirtConfig target, string groupId,
            int fields, bool includeDeformEnabled, Action<SPCRSkirtConfig, SPCRSkirtConfig> copy)
        {
            var saved = new float[SkirtTimelineOverrideState.FieldCount * SkirtTimelineOverrideState.AxisCount];
            int keep = 0;
            for (int f = 0; f < SkirtTimelineOverrideState.FieldCount; f++)
            {
                int bit = 1 << f;
                if ((fields & bit) == 0) continue;
                var field = (SkirtTimelineField)f;
                bool editable = (bit & SkirtTimelineOverrideState.DeformMask) != 0
                    ? BeginTimelineDeformEdit(field)
                    : BeginTimelinePhysicsEdit(target, groupId, field);
                if (editable) continue;
                keep |= bit;
                int at = f * SkirtTimelineOverrideState.AxisCount;
                ReadPhysicsField(target, field, out saved[at], out saved[at + 1], out saved[at + 2]);
            }
            bool keepDeformEnabled = includeDeformEnabled && !BeginTimelineDeformEnabledEdit();
            bool deformEnabled = target.EnableSurfaceDeform;

            copy(source, target);

            for (int f = 0; f < SkirtTimelineOverrideState.FieldCount; f++)
            {
                if ((keep & (1 << f)) == 0) continue;
                int at = f * SkirtTimelineOverrideState.AxisCount;
                WritePhysicsField(target, (SkirtTimelineField)f, saved[at], saved[at + 1], saved[at + 2]);
            }
            if (keepDeformEnabled) target.EnableSurfaceDeform = deformEnabled;
        }

        /// <summary>カードのコピー用に、表示中の上書き値を設定の複製へ書き込む。所有権は変更しない。</summary>
        /// <param name="copy">書き込み先の複製。</param>
        /// <param name="groupId">物理項目の対象グループ。</param>
        /// <param name="fields">カードに含まれる数値項目のマスク。</param>
        internal void WriteTimelineDisplayValues(SPCRSkirtConfig copy, string groupId, int fields)
        {
            for (int f = 0; f < SkirtTimelineOverrideState.FieldCount; f++)
            {
                if ((fields & (1 << f)) == 0) continue;
                var field = (SkirtTimelineField)f;
                string key = ((1 << f) & SkirtTimelineOverrideState.DeformMask) != 0 ? string.Empty : groupId;
                if (_timelineOverrides.TryGetField(key, field, out float x, out float y, out float z))
                    WritePhysicsField(copy, field, x, y, z);
            }
        }

        /// <summary>チェーン番号以外の Grab の上書き値を、所有している場合だけ設定へ書き込む。</summary>
        private void BakeTimelineGrab(int slotIndex, SkirtTimelineGrabField field)
        {
            if (field == SkirtTimelineGrabField.Chain || !_timelineOverrides.IsGrabActive(slotIndex, field)) return;
            var slot = GetGrabSlot(slotIndex);
            if (slot == null) return;

            switch (field)
            {
            case SkirtTimelineGrabField.Enabled:
                _timelineOverrides.TryGetGrabEnabled(slotIndex, out slot.Enabled);
                break;
            case SkirtTimelineGrabField.Weight:
                _timelineOverrides.TryGetGrabFloat(slotIndex, field, out slot.Weight);
                break;
            case SkirtTimelineGrabField.Depth:
                _timelineOverrides.TryGetGrabFloat(slotIndex, field, out slot.DepthRatio);
                break;
            case SkirtTimelineGrabField.Offset:
                if (slot.LocalOffset == null) slot.LocalOffset = new Vector3Dto(0f, 0f, 0f);
                _timelineOverrides.TryGetGrabOffset(slotIndex,
                    out slot.LocalOffset.X, out slot.LocalOffset.Y, out slot.LocalOffset.Z);
                break;
            }
        }

        /// <summary>設定から数値項目を読み出す。スカラーの項目は <paramref name="x"/> だけを使う。</summary>
        private static void ReadPhysicsField(SPCRSkirtConfig config, SkirtTimelineField field, out float x, out float y, out float z)
        {
            x = y = z = 0f;
            switch (field)
            {
            case SkirtTimelineField.BlendRatio: x = config.BlendRatio; break;
            case SkirtTimelineField.HorizontalTension: x = config.HorizontalTension; break;
            case SkirtTimelineField.HorizontalCompression: x = config.HorizontalCompression; break;
            case SkirtTimelineField.FakeWavePower: x = config.FakeWavePower; break;
            case SkirtTimelineField.FakeWaveSpeed: x = config.FakeWaveSpeed; break;
            case SkirtTimelineField.DeformMargin: x = config.SurfaceDeformMargin; break;
            case SkirtTimelineField.DeformMaxOffset: x = config.SurfaceDeformMaxOffset; break;
            case SkirtTimelineField.Wind:
            case SkirtTimelineField.Gravity:
                var vector = field == SkirtTimelineField.Wind ? config.WindForce : config.Gravity;
                if (vector == null) break;
                x = vector.X;
                y = vector.Y;
                z = vector.Z;
                break;
            }
        }

        /// <summary>設定へ数値項目を書き込む。スカラーの項目は <paramref name="x"/> だけを使う。</summary>
        private static void WritePhysicsField(SPCRSkirtConfig config, SkirtTimelineField field, float x, float y, float z)
        {
            switch (field)
            {
            case SkirtTimelineField.BlendRatio: config.BlendRatio = x; break;
            case SkirtTimelineField.HorizontalTension: config.HorizontalTension = x; break;
            case SkirtTimelineField.HorizontalCompression: config.HorizontalCompression = x; break;
            case SkirtTimelineField.FakeWavePower: config.FakeWavePower = x; break;
            case SkirtTimelineField.FakeWaveSpeed: config.FakeWaveSpeed = x; break;
            case SkirtTimelineField.DeformMargin: config.SurfaceDeformMargin = x; break;
            case SkirtTimelineField.DeformMaxOffset: config.SurfaceDeformMaxOffset = x; break;
            case SkirtTimelineField.Wind:
            case SkirtTimelineField.Gravity:
                var vector = field == SkirtTimelineField.Wind ? config.WindForce : config.Gravity;
                if (vector == null)
                {
                    vector = new Vector3Dto(0f, 0f, 0f);
                    if (field == SkirtTimelineField.Wind) config.WindForce = vector;
                    else config.Gravity = vector;
                }
                vector.X = x;
                vector.Y = y;
                vector.Z = z;
                break;
            }
        }

        // ---- GCT 用プロパティ -----------------------------------------------------------------

        /// <summary>
        /// GCT による物理項目の編集を、同値判定より前に始める。個別の物理設定の有無を問わず全グループを対象とする。
        /// 停止中は全グループの上書きを解除する。Timeline が優先される間は所有中のグループを維持する。
        /// </summary>
        /// <param name="field">編集する項目。</param>
        /// <param name="released">解除した上書きがあるか。true なら設定値が同じでも実体へ配布し直す。</param>
        /// <returns>対象グループのすべてを Timeline が所有し続ける場合だけ false。</returns>
        private bool BeginGctPhysicsEdit(SkirtTimelineField field, out bool released)
        {
            released = false;
            bool anyTarget = false;
            bool anyFree = false;
            bool keep = IsTimelinePrioritized();
            var groups = Config.Groups;
            int count = groups != null ? groups.Count : 0;
            for (int i = -1; i < count; i++)
            {
                // -1 は、設定に定義がない既定グループを表す。
                string groupId;
                if (i < 0)
                {
                    if (Config.FindGroup(PhysicsGroupIds.Default) != null) continue;
                    groupId = PhysicsGroupIds.Default;
                }
                else
                {
                    if (groups[i] == null) continue;
                    groupId = groups[i].GroupId;
                }

                anyTarget = true;
                if (!_timelineOverrides.IsGroupActive(groupId, field))
                {
                    anyFree = true;
                }
                else if (!keep)
                {
                    _timelineOverrides.ReleaseGroupFields(groupId, 1 << (int)field);
                    released = anyFree = true;
                }
            }
            return anyFree || !anyTarget;
        }

        /// <summary>
        /// GCT の値をルート設定へ書き込み、Timeline が所有し続けていない全実体へ直ちにランタイム配布する。
        /// 各グループの個別物理設定（CustomPhysics）自体は書き換えない。
        /// ルート設定と同値でも実体の現在値と異なる場合（個別物理やプリセット由来）はその実体へ配布し、全実体とも一致していればスキップする。
        /// </summary>
        /// <param name="field">編集した項目。</param>
        /// <param name="released">この編集で上書きを解除したか。</param>
        /// <param name="x">X 成分、またはスカラー値。</param>
        /// <param name="y">Y 成分。</param>
        /// <param name="z">Z 成分。</param>
        private void CommitGctField(SkirtTimelineField field, bool released, float x, float y = 0f, float z = 0f)
        {
            ReadPhysicsField(Config, field, out float currentX, out float currentY, out float currentZ);
            bool changed = GctValueGate.VectorChanged(currentX, currentY, currentZ, x, y, z);
            if (changed)
            {
                WritePhysicsField(Config, field, x, y, z);
                _hasModifiedData = true;
            }

            bool forceDistribute = changed || released;
            for (int i = 0; i < _instances.Count; i++)
            {
                var inst = _instances[i];
                if (inst == null || _timelineOverrides.IsGroupActive(inst.PhysicsGroupId, field)) continue;
                if (!forceDistribute &&
                    inst.TryGetRuntimeField(field, out float rx, out float ry, out float rz) &&
                    !GctValueGate.VectorChanged(rx, ry, rz, x, y, z))
                {
                    continue;
                }
                inst.SetRuntimeField(field, x, y, z);
            }
        }

        /// <summary>
        /// GCT へ返す物理項目の実効値を、ヒープ確保なしで読み出す。
        /// 稼働中の実体の実行時の値を、既定グループ、その他のグループの先頭の順に優先する。
        /// 稼働中の実体から取得できない場合（SPCR OFF・FK による一時停止中・構築前など）は、既定グループの個別物理設定、ルート設定の順に参照する。
        /// 名前で指定されたプリセットは、読み込みでヒープ確保やファイル読込が起こり得るため、この代替経路では参照しない。
        /// </summary>
        /// <param name="field">読み出す項目。</param>
        /// <param name="x">X 成分、またはスカラー値。</param>
        /// <param name="y">Y 成分。</param>
        /// <param name="z">Z 成分。</param>
        private void ReadGctPhysics(SkirtTimelineField field, out float x, out float y, out float z)
        {
            x = y = z = 0f;
            bool found = false;
            for (int i = 0; i < _instances.Count; i++)
            {
                var inst = _instances[i];
                // FK による一時停止中は設定の反映が保留され、実行時の値が古い場合があるため使わない。
                if (inst == null || inst.IsPausedForFk) continue;
                bool isDefault = string.Equals(inst.PhysicsGroupId, PhysicsGroupIds.Default, StringComparison.Ordinal);
                if (found && !isDefault) continue;
                if (!inst.TryGetRuntimeField(field, out float rx, out float ry, out float rz)) continue;
                x = rx;
                y = ry;
                z = rz;
                if (isDefault) return;
                found = true;
            }
            if (found) return;

            var config = Config;
            var group = config.FindGroup(PhysicsGroupIds.Default);
            ReadPhysicsField(group != null && group.CustomPhysics != null ? group.CustomPhysics : config, field, out x, out y, out z);
        }

        /// <summary>GCT のスカラーの物理項目の実効値を返す。</summary>
        private float GetGctFloat(SkirtTimelineField field)
        {
            ReadGctPhysics(field, out float x, out _, out _);
            return x;
        }

        /// <summary>GCT の 3 軸の物理項目の実効値を返す。</summary>
        private Vector3 GetGctVector(SkirtTimelineField field)
        {
            ReadGctPhysics(field, out float x, out float y, out float z);
            return new Vector3(x, y, z);
        }

        /// <summary>GCT のスカラーの物理項目を適用する。</summary>
        private void SetGctPhysics(SkirtTimelineField field, float value)
        {
            if (BeginGctPhysicsEdit(field, out bool released)) CommitGctField(field, released, value);
        }

        /// <summary>GCT の 3 軸の物理項目を適用する。</summary>
        private void SetGctPhysics(SkirtTimelineField field, Vector3 value)
        {
            if (BeginGctPhysicsEdit(field, out bool released)) CommitGctField(field, released, value.x, value.y, value.z);
        }

        /// <summary>GCT の L2 の数値を適用する。</summary>
        private void SetGctDeform(SkirtTimelineField field, float value)
        {
            if (BeginTimelineDeformEdit(field, out bool released)) CommitGctField(field, released, value);
        }

        /// <summary>GCT 用の風力。読み出しは既定グループを優先した実効値を返し、書き込みは全グループへランタイム反映する（各グループの個別物理設定自体は書き換えない）。</summary>
        public Vector3 TimelineWindForce
        {
            get { return GetGctVector(SkirtTimelineField.Wind); }
            set { SetGctPhysics(SkirtTimelineField.Wind, value); }
        }

        /// <summary>GCT 用の重力。読み出しは既定グループを優先した実効値を返し、書き込みは全グループへランタイム反映する（各グループの個別物理設定自体は書き換えない）。</summary>
        public Vector3 TimelineGravity
        {
            get { return GetGctVector(SkirtTimelineField.Gravity); }
            set { SetGctPhysics(SkirtTimelineField.Gravity, value); }
        }

        /// <summary>GCT 用のアニメーションへのブレンド率（0..1 に制限）。読み出しは既定グループを優先した実効値を返し、書き込みは全グループへランタイム反映する（各グループの個別物理設定自体は書き換えない）。</summary>
        public float TimelineBlendRatio
        {
            get { return GetGctFloat(SkirtTimelineField.BlendRatio); }
            set { SetGctPhysics(SkirtTimelineField.BlendRatio, Mathf.Clamp01(value)); }
        }

        /// <summary>GCT 用の Surface Deform（L2）の有効状態。変更時は稼働中のインスタンスの L2 だけを直ちに切り替える。FK 中は復帰時に反映する。</summary>
        public bool TimelineSurfaceDeformEnabled
        {
            get { return Config.EnableSurfaceDeform; }
            set
            {
                bool prevConfig = Config.EnableSurfaceDeform;
                if (!BeginTimelineDeformEnabledEdit(out bool released)) return;
                bool changed = GctValueGate.BoolChanged(prevConfig, value);
                if (!changed && !released) return;
                Config.EnableSurfaceDeform = value;
                if (changed) _hasModifiedData = true;
                SyncSurfaceDeformGate();
            }
        }

        /// <summary>GCT 用の Surface Deform の最大変位（0.005..0.08 に制限）。全インスタンスへ反映する。</summary>
        public float TimelineSurfaceDeformMaxOffset
        {
            get { return Config.SurfaceDeformMaxOffset; }
            set { SetGctDeform(SkirtTimelineField.DeformMaxOffset, Mathf.Clamp(value, 0.005f, 0.08f)); }
        }

        /// <summary>GCT 用の Surface Deform の余白（0..0.015 に制限）。全インスタンスへ反映する。</summary>
        public float TimelineSurfaceDeformMargin
        {
            get { return Config.SurfaceDeformMargin; }
            set { SetGctDeform(SkirtTimelineField.DeformMargin, Mathf.Clamp(value, 0f, 0.015f)); }
        }

        /// <summary>GCT 用の横方向の伸び剛性（0..1 に制限）。非有限値は 0.65 とみなす。読み出しは既定グループを優先した実効値を返し、書き込みは全グループへランタイム反映する（各グループの個別物理設定自体は書き換えない）。</summary>
        public float TimelineHorizontalTension
        {
            get { return GetGctFloat(SkirtTimelineField.HorizontalTension); }
            set
            {
                SetGctPhysics(SkirtTimelineField.HorizontalTension,
                    float.IsNaN(value) || float.IsInfinity(value) ? 0.65f : Mathf.Clamp01(value));
            }
        }

        /// <summary>GCT 用の横方向の縮み剛性（0..1 に制限）。非有限値は 0.45 とみなす。読み出しは既定グループを優先した実効値を返し、書き込みは全グループへランタイム反映する（各グループの個別物理設定自体は書き換えない）。</summary>
        public float TimelineHorizontalCompression
        {
            get { return GetGctFloat(SkirtTimelineField.HorizontalCompression); }
            set
            {
                SetGctPhysics(SkirtTimelineField.HorizontalCompression,
                    float.IsNaN(value) || float.IsInfinity(value) ? 0.45f : Mathf.Clamp01(value));
            }
        }

        /// <summary>GCT 用の擬似波の振幅。読み出しは既定グループを優先した実効値を返し、書き込みは全グループへランタイム反映する（各グループの個別物理設定自体は書き換えない）。</summary>
        public float TimelineFakeWavePower
        {
            get { return GetGctFloat(SkirtTimelineField.FakeWavePower); }
            set { SetGctPhysics(SkirtTimelineField.FakeWavePower, value); }
        }

        /// <summary>GCT 用の擬似波の速さ。読み出しは既定グループを優先した実効値を返し、書き込みは全グループへランタイム反映する（各グループの個別物理設定自体は書き換えない）。</summary>
        public float TimelineFakeWaveSpeed
        {
            get { return GetGctFloat(SkirtTimelineField.FakeWaveSpeed); }
            set { SetGctPhysics(SkirtTimelineField.FakeWaveSpeed, value); }
        }
    }
}
