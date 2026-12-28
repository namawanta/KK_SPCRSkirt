using System;
using System.Collections.Generic;

namespace SPCRSkirt.Timeline
{
    /// <summary>Timeline がグループ単位で上書きする数値項目。値は <see cref="SkirtTimelineOverrideState"/> のマスクのビット番号を兼ねる。</summary>
    internal enum SkirtTimelineField
    {
        /// <summary>アニメーションとのブレンド率。</summary>
        BlendRatio,
        /// <summary>横方向の伸び剛性。</summary>
        HorizontalTension,
        /// <summary>横方向の縮み剛性。</summary>
        HorizontalCompression,
        /// <summary>擬似的な波の強さ。</summary>
        FakeWavePower,
        /// <summary>擬似的な波の速さ。</summary>
        FakeWaveSpeed,
        /// <summary>風力（3 軸）。</summary>
        Wind,
        /// <summary>重力（3 軸）。</summary>
        Gravity,
        /// <summary>Surface Deform（L2）の余白。</summary>
        DeformMargin,
        /// <summary>Surface Deform（L2）の最大変位。</summary>
        DeformMaxOffset
    }

    /// <summary>Timeline が Grab スロット単位で上書きする項目。値はマスクのビット番号を兼ねる。</summary>
    internal enum SkirtTimelineGrabField
    {
        /// <summary>有効状態。</summary>
        Enabled,
        /// <summary>チェーン番号。</summary>
        Chain,
        /// <summary>掴む強さ。</summary>
        Weight,
        /// <summary>掴む位置の深度比。</summary>
        Depth,
        /// <summary>目標からのオフセット（3 軸）。</summary>
        Offset
    }

    /// <summary>
    /// 1 キャラ分の Timeline 上書き値を保持する層。
    /// 生の入力値と所有中の項目、未反映の項目、検証済みのチェーン番号、実体の構築世代を分けて管理する。
    /// 反映した後も入力値を保持するため、設定の再適用や再構築の後に合成し直せる。
    /// 領域はグループの登録時に確保し、記録・読み出し・解除ではメモリを確保しない。
    /// </summary>
    internal sealed class SkirtTimelineOverrideState
    {
        /// <summary>Grab スロットの数。</summary>
        internal const int GrabSlotCount = 4;
        /// <summary><see cref="SkirtTimelineField"/> の項目数。</summary>
        internal const int FieldCount = 9;
        /// <summary>1 項目あたりの成分数。スカラーの項目は先頭の成分だけを使う。</summary>
        internal const int AxisCount = 3;
        /// <summary>空のキーを物理項目に使った場合の対象グループ。<c>PhysicsGroupIds.Default</c> と同じ値。</summary>
        internal const string DefaultGroupId = "skirt";
        /// <summary>物理 7 項目のマスク。</summary>
        internal const int PhysicsMask = (1 << (int)SkirtTimelineField.DeformMargin) - 1;
        /// <summary>L2 数値 2 項目のマスク。</summary>
        internal const int DeformMask = (1 << (int)SkirtTimelineField.DeformMargin) | (1 << (int)SkirtTimelineField.DeformMaxOffset);

        private const int NoFrame = int.MinValue;

        /// <summary>1 つの適用範囲（キャラ全体、または 1 グループ）の入力値と状態。</summary>
        private sealed class Scope
        {
            /// <summary>グループ ID。キャラ全体の範囲では空文字。</summary>
            internal readonly string GroupId;
            /// <summary>Timeline が所有している項目。</summary>
            internal int ActiveMask;
            /// <summary>稼働中の実体へまだ反映していない項目。</summary>
            internal int PendingMask;
            /// <summary>項目番号 × 成分数で並べた入力値。</summary>
            internal readonly float[] RawValue = new float[FieldCount * AxisCount];

            /// <summary>グループ ID を指定して領域を確保する。</summary>
            internal Scope(string groupId)
            {
                GroupId = groupId;
            }

            /// <summary>指定した項目の所有と未反映の印を取り消す。</summary>
            internal void Release(int mask)
            {
                ActiveMask &= ~mask;
                PendingMask &= ~mask;
            }
        }

        private readonly Scope _character = new Scope(string.Empty);
        private readonly List<Scope> _groups = new List<Scope>(8);

        private readonly int[] _grabActiveMask = new int[GrabSlotCount];
        private readonly int[] _grabPendingMask = new int[GrabSlotCount];
        private readonly bool[] _grabEnabled = new bool[GrabSlotCount];
        private readonly int[] _grabChain = new int[GrabSlotCount];
        private readonly float[] _grabWeight = new float[GrabSlotCount];
        private readonly float[] _grabDepth = new float[GrabSlotCount];
        private readonly float[] _grabOffset = new float[GrabSlotCount * AxisCount];

        /// <summary>構築済みのチェーン数で検査した後のチェーン番号。拒否された場合は -2。</summary>
        private readonly int[] _effectiveGrabChain = new int[GrabSlotCount];
        /// <summary><see cref="_effectiveGrabChain"/> を検査した構築世代。</summary>
        private readonly int[] _grabChainGeneration = new int[GrabSlotCount];

        private bool _deformEnabledActive;
        private bool _deformEnabledPending;
        private bool _deformEnabled;
        private int _lastNotificationFrame = NoFrame;

        /// <summary>既定グループの領域を確保する。</summary>
        internal SkirtTimelineOverrideState()
        {
            _groups.Add(new Scope(DefaultGroupId));
        }

        /// <summary>実体の構築に成功するたびに進む世代番号。</summary>
        internal int BuildGeneration { get; private set; }

        /// <summary>上書き値の反映を終えた構築世代。</summary>
        internal int AppliedBuildGeneration { get; private set; }

        /// <summary>登録されていないグループ宛ての通知を無視した回数（診断用）。</summary>
        internal int UnknownGroupNotifications { get; private set; }

        /// <summary>L2 の有効状態を Timeline が所有しているか。</summary>
        internal bool IsDeformEnabledActive => _deformEnabledActive;

        /// <summary>設定へ反映する項目（L2 の有効状態と Grab）を 1 つでも所有しているか。</summary>
        internal bool HasConfigRequests =>
            _deformEnabledActive ||
            (_grabActiveMask[0] | _grabActiveMask[1] | _grabActiveMask[2] | _grabActiveMask[3]) != 0;

        /// <summary>稼働中の実体へ反映していない数値項目があるか。</summary>
        internal bool HasPendingFields
        {
            get
            {
                if (_character.PendingMask != 0) return true;
                for (int i = 0; i < _groups.Count; i++)
                    if (_groups[i].PendingMask != 0) return true;
                return false;
            }
        }

        // ---- グループの登録と消去 -------------------------------------------------------------

        /// <summary>グループの領域を確保する。登録済みなら何もしない。</summary>
        internal void EnsureGroup(string groupId)
        {
            if (string.IsNullOrEmpty(groupId) || FindGroup(groupId) != null) return;
            _groups.Add(new Scope(groupId));
        }

        /// <summary>削除されたグループの上書きを失効させる。既定グループは値だけを消去する。</summary>
        internal void RemoveGroup(string groupId)
        {
            for (int i = _groups.Count - 1; i >= 0; i--)
            {
                if (!string.Equals(_groups[i].GroupId, groupId, StringComparison.Ordinal)) continue;
                if (i == 0) _groups[i].Release(~0);
                else _groups.RemoveAt(i);
            }
        }

        /// <summary>すべての上書きと、既定以外のグループの登録を消去する。構築世代は維持する。</summary>
        internal void ClearAll()
        {
            _character.Release(~0);
            _groups[0].Release(~0);
            if (_groups.Count > 1) _groups.RemoveRange(1, _groups.Count - 1);
            ReleaseAllGrab();
            ReleaseDeformEnabled();
            _lastNotificationFrame = NoFrame;
        }

        // ---- 記録 -----------------------------------------------------------------------------

        /// <summary>bool の補間通知を記録する。</summary>
        /// <returns>対象の項目として受理した場合は true。</returns>
        internal bool RecordBool(string paramId, int slotIndex, bool value, int frame)
        {
            if (paramId == "deform.enabled")
            {
                if (!_deformEnabledActive || _deformEnabled != value) _deformEnabledPending = true;
                _deformEnabledActive = true;
                _deformEnabled = value;
            }
            else
            {
                if (paramId != "grab.enabled" || !IsGrabSlot(slotIndex)) return false;
                MarkGrab(slotIndex, SkirtTimelineGrabField.Enabled, _grabEnabled[slotIndex] != value);
                _grabEnabled[slotIndex] = value;
            }
            _lastNotificationFrame = frame;
            return true;
        }

        /// <summary>int の補間通知を記録する。チェーン番号は範囲外でも丸めず、採否は反映時の検査に任せる。</summary>
        /// <returns>対象の項目として受理した場合は true。</returns>
        internal bool RecordInt(string paramId, int slotIndex, int value, int frame)
        {
            if (paramId != "grab.chain" || !IsGrabSlot(slotIndex)) return false;
            MarkGrab(slotIndex, SkirtTimelineGrabField.Chain, _grabChain[slotIndex] != value);
            _grabChain[slotIndex] = value;
            _lastNotificationFrame = frame;
            return true;
        }

        /// <summary>float の補間通知を、項目ごとの有効範囲へ制限して記録する。非有限値は拒否し、以前の値を維持する。</summary>
        /// <param name="slotKey">Timeline のキーに保存されているスロットキー。グループ ID として解釈する。</param>
        /// <param name="paramId">パラメータ ID。</param>
        /// <param name="slotIndex">Grab スロットの番号。</param>
        /// <param name="value">補間後の値。</param>
        /// <param name="frame">通知を受けたフレーム番号。</param>
        /// <returns>対象の項目として受理した場合は true。</returns>
        internal bool RecordFloat(string slotKey, string paramId, int slotIndex, float value, int frame)
        {
            if (!IsFinite(value)) return false;

            if (TryParseField(paramId, out var field))
                return !IsVector(field) && RecordField(slotKey, field, ClampField(field, value), 0f, 0f, frame);

            if (!IsGrabSlot(slotIndex)) return false;
            float clamped = Clamp(value, 0f, 1f);
            switch (paramId)
            {
            case "grab.weight":
                MarkGrab(slotIndex, SkirtTimelineGrabField.Weight, _grabWeight[slotIndex] != clamped);
                _grabWeight[slotIndex] = clamped;
                break;
            case "grab.depth":
                MarkGrab(slotIndex, SkirtTimelineGrabField.Depth, _grabDepth[slotIndex] != clamped);
                _grabDepth[slotIndex] = clamped;
                break;
            default:
                return false;
            }
            _lastNotificationFrame = frame;
            return true;
        }

        /// <summary>3 軸の補間通知を記録する。1 軸でも非有限なら全体を拒否し、以前の値を維持する。</summary>
        /// <param name="slotKey">Timeline のキーに保存されているスロットキー。グループ ID として解釈する。</param>
        /// <param name="paramId">パラメータ ID。</param>
        /// <param name="slotIndex">Grab スロットの番号。</param>
        /// <param name="x">X 成分。</param>
        /// <param name="y">Y 成分。</param>
        /// <param name="z">Z 成分。</param>
        /// <param name="frame">通知を受けたフレーム番号。</param>
        /// <returns>対象の項目として受理した場合は true。</returns>
        internal bool RecordVector(string slotKey, string paramId, int slotIndex, float x, float y, float z, int frame)
        {
            if (!IsFinite(x) || !IsFinite(y) || !IsFinite(z)) return false;

            if (TryParseField(paramId, out var field))
                return IsVector(field) && RecordField(slotKey, field, x, y, z, frame);

            if (paramId != "grab.offset" || !IsGrabSlot(slotIndex)) return false;
            x = Clamp(x, -0.30f, 0.30f);
            y = Clamp(y, -0.30f, 0.30f);
            z = Clamp(z, -0.30f, 0.30f);
            int at = slotIndex * AxisCount;
            MarkGrab(slotIndex, SkirtTimelineGrabField.Offset,
                _grabOffset[at] != x || _grabOffset[at + 1] != y || _grabOffset[at + 2] != z);
            _grabOffset[at] = x;
            _grabOffset[at + 1] = y;
            _grabOffset[at + 2] = z;
            _lastNotificationFrame = frame;
            return true;
        }

        /// <summary>数値項目を適用範囲へ記録する。未登録のグループ宛てなら件数だけを数える。</summary>
        private bool RecordField(string slotKey, SkirtTimelineField field, float x, float y, float z, int frame)
        {
            Scope scope = ResolveScope(slotKey, field);
            if (scope == null)
            {
                UnknownGroupNotifications++;
                return false;
            }

            int bit = 1 << (int)field;
            int at = (int)field * AxisCount;
            float[] raw = scope.RawValue;
            if ((scope.ActiveMask & bit) == 0 || raw[at] != x || raw[at + 1] != y || raw[at + 2] != z)
                scope.PendingMask |= bit;
            scope.ActiveMask |= bit;
            raw[at] = x;
            raw[at + 1] = y;
            raw[at + 2] = z;
            _lastNotificationFrame = frame;
            return true;
        }

        /// <summary>Grab の項目を所有中にし、値が変わった場合だけ未反映の印を付ける。</summary>
        private void MarkGrab(int slot, SkirtTimelineGrabField field, bool changed)
        {
            int bit = 1 << (int)field;
            if (changed || (_grabActiveMask[slot] & bit) == 0) _grabPendingMask[slot] |= bit;
            _grabActiveMask[slot] |= bit;
        }

        // ---- 読み出し -------------------------------------------------------------------------

        /// <summary>
        /// 数値項目の上書き値を返す。L2 の数値は、明示されたグループ、キャラ全体の順に探す。
        /// 空のキーは、物理項目では既定グループ、L2 の数値ではキャラ全体を指す。
        /// </summary>
        /// <returns>上書きがあれば true。</returns>
        internal bool TryGetField(string slotKey, SkirtTimelineField field, out float x, out float y, out float z)
        {
            int bit = 1 << (int)field;
            Scope scope = ResolveScope(slotKey, field);
            if ((scope == null || (scope.ActiveMask & bit) == 0) && (bit & DeformMask) != 0) scope = _character;
            if (scope == null || (scope.ActiveMask & bit) == 0)
            {
                x = y = z = 0f;
                return false;
            }
            int at = (int)field * AxisCount;
            x = scope.RawValue[at];
            y = scope.RawValue[at + 1];
            z = scope.RawValue[at + 2];
            return true;
        }

        /// <summary>グループに効いている上書き項目のマスクを返す。L2 の数値はキャラ全体の上書きも含む。</summary>
        internal int GetActiveFields(string groupId)
        {
            Scope scope = FindGroup(groupId);
            return (scope != null ? scope.ActiveMask : 0) | (_character.ActiveMask & DeformMask);
        }

        /// <summary>グループの実体へ反映していない項目のマスクを返す。L2 の数値はキャラ全体の未反映も含む。</summary>
        internal int GetPendingFields(string groupId)
        {
            Scope scope = FindGroup(groupId);
            return (scope != null ? scope.PendingMask : 0) | (_character.PendingMask & DeformMask);
        }

        /// <summary>グループ自身が項目を所有しているか。キャラ全体の上書きは含めない。</summary>
        internal bool IsGroupActive(string groupId, SkirtTimelineField field)
        {
            Scope scope = FindGroup(string.IsNullOrEmpty(groupId) ? DefaultGroupId : groupId);
            return scope != null && (scope.ActiveMask & (1 << (int)field)) != 0;
        }

        /// <summary>キャラ全体の範囲で L2 の数値を所有しているか。</summary>
        internal bool IsCharacterActive(SkirtTimelineField field)
        {
            return (_character.ActiveMask & (1 << (int)field)) != 0;
        }

        /// <summary>L2 の有効状態の上書き値を返す。</summary>
        internal bool TryGetDeformEnabled(out bool value)
        {
            value = _deformEnabled;
            return _deformEnabledActive;
        }

        /// <summary>Grab の項目を Timeline が所有しているか。</summary>
        internal bool IsGrabActive(int slot, SkirtTimelineGrabField field)
        {
            return IsGrabSlot(slot) && (_grabActiveMask[slot] & (1 << (int)field)) != 0;
        }

        /// <summary>Grab の有効状態の上書き値を返す。</summary>
        internal bool TryGetGrabEnabled(int slot, out bool value)
        {
            bool active = IsGrabActive(slot, SkirtTimelineGrabField.Enabled);
            value = active && _grabEnabled[slot];
            return active;
        }

        /// <summary>Grab の強さまたは深度比の上書き値を返す。</summary>
        internal bool TryGetGrabFloat(int slot, SkirtTimelineGrabField field, out float value)
        {
            bool active = IsGrabActive(slot, field);
            value = !active ? 0f : field == SkirtTimelineGrabField.Weight ? _grabWeight[slot] : _grabDepth[slot];
            return active;
        }

        /// <summary>Grab のオフセットの上書き値を返す。</summary>
        internal bool TryGetGrabOffset(int slot, out float x, out float y, out float z)
        {
            if (!IsGrabActive(slot, SkirtTimelineGrabField.Offset))
            {
                x = y = z = 0f;
                return false;
            }
            int at = slot * AxisCount;
            x = _grabOffset[at];
            y = _grabOffset[at + 1];
            z = _grabOffset[at + 2];
            return true;
        }

        /// <summary>
        /// 上書き中のチェーン番号を返す。
        /// 現在の構築世代で検査する前は入力値を、検査した後は拒否（-2）を含む実効値を返す。
        /// </summary>
        internal bool TryGetGrabChain(int slot, out int value)
        {
            bool active = IsGrabActive(slot, SkirtTimelineGrabField.Chain);
            value = !active ? -1 : IsChainValidated(slot) ? _effectiveGrabChain[slot] : _grabChain[slot];
            return active;
        }

        /// <summary>
        /// チェーン番号の入力値を実体へ適用し直す必要があるか。
        /// 未反映、別の世代で検査した値、設定側が実効値から変わった場合のいずれかで true。
        /// </summary>
        /// <param name="slot">Grab スロットの番号。</param>
        /// <param name="current">設定にある現在のチェーン番号。</param>
        /// <param name="raw">適用する入力値。</param>
        internal bool NeedsGrabChainApply(int slot, int current, out int raw)
        {
            raw = _grabChain[slot];
            return IsGrabActive(slot, SkirtTimelineGrabField.Chain) &&
                (!IsChainValidated(slot) || _effectiveGrabChain[slot] != current);
        }

        /// <summary>現在の構築世代で検査した結果のチェーン番号を記録する。入力値は次の世代の再検査に備えて残す。</summary>
        internal void CommitGrabChain(int slot, int effective)
        {
            _effectiveGrabChain[slot] = effective;
            _grabChainGeneration[slot] = BuildGeneration;
            _grabPendingMask[slot] &= ~(1 << (int)SkirtTimelineGrabField.Chain);
        }

        /// <summary>チェーン番号の入力値が、現在の構築世代で検査済みか。</summary>
        private bool IsChainValidated(int slot)
        {
            return (_grabPendingMask[slot] & (1 << (int)SkirtTimelineGrabField.Chain)) == 0 &&
                _grabChainGeneration[slot] == BuildGeneration;
        }

        // ---- 反映の完了と構築世代 -------------------------------------------------------------

        /// <summary>実体の構築に成功したことを記録し、世代を進める。</summary>
        internal void NotifyBuilt()
        {
            BuildGeneration++;
        }

        /// <summary>数値項目を稼働中の全実体へ反映したことを記録する。</summary>
        internal void CommitFields()
        {
            _character.PendingMask = 0;
            for (int i = 0; i < _groups.Count; i++) _groups[i].PendingMask = 0;
            AppliedBuildGeneration = BuildGeneration;
        }

        /// <summary>チェーン番号以外の Grab の項目と L2 の有効状態を、設定へ反映したことを記録する。</summary>
        internal void CommitConfigRequests()
        {
            _deformEnabledPending = false;
            for (int i = 0; i < GrabSlotCount; i++)
                _grabPendingMask[i] &= 1 << (int)SkirtTimelineGrabField.Chain;
        }

        /// <summary>まだ反映していない項目が 1 つでもあるか（診断・検証用）。</summary>
        internal bool HasAnyPending =>
            _deformEnabledPending || HasPendingFields || AppliedBuildGeneration != BuildGeneration ||
            (_grabPendingMask[0] | _grabPendingMask[1] | _grabPendingMask[2] | _grabPendingMask[3]) != 0;

        // ---- 所有権の判定と解除 ---------------------------------------------------------------

        /// <summary>
        /// UI や GCT の入力より Timeline を優先するか。
        /// 再生中は常に優先する。状態が不明な場合は、同じフレームに有効な補間通知があったときだけ優先する。
        /// </summary>
        /// <param name="state">Timeline の再生状態。</param>
        /// <param name="frame">現在のフレーム番号。</param>
        internal bool IsTimelinePrioritized(TimelinePlaybackState state, int frame)
        {
            return state == TimelinePlaybackState.Playing ||
                (state == TimelinePlaybackState.Unknown && _lastNotificationFrame == frame);
        }

        /// <summary>グループの数値項目の上書きを解除する。空のキーは既定グループを指す。</summary>
        internal void ReleaseGroupFields(string groupId, int mask)
        {
            FindGroup(string.IsNullOrEmpty(groupId) ? DefaultGroupId : groupId)?.Release(mask);
        }

        /// <summary>L2 の数値の上書きを、キャラ全体と全グループから解除する。</summary>
        /// <returns>解除した上書きが 1 つでもあれば true。</returns>
        internal bool ReleaseDeformField(SkirtTimelineField field)
        {
            int bit = (1 << (int)field) & DeformMask;
            bool released = (_character.ActiveMask & bit) != 0;
            _character.Release(bit);
            for (int i = 0; i < _groups.Count; i++)
            {
                released |= (_groups[i].ActiveMask & bit) != 0;
                _groups[i].Release(bit);
            }
            return released;
        }

        /// <summary>L2 の有効状態の上書きを解除する。</summary>
        internal void ReleaseDeformEnabled()
        {
            _deformEnabledActive = false;
            _deformEnabledPending = false;
        }

        /// <summary>Grab の 1 項目の上書きを解除する。</summary>
        internal void ReleaseGrab(int slot, SkirtTimelineGrabField field)
        {
            if (!IsGrabSlot(slot)) return;
            _grabActiveMask[slot] &= ~(1 << (int)field);
            _grabPendingMask[slot] &= ~(1 << (int)field);
        }

        /// <summary>全 Grab スロットの上書きを解除する。</summary>
        internal void ReleaseAllGrab()
        {
            for (int i = 0; i < GrabSlotCount; i++) _grabActiveMask[i] = _grabPendingMask[i] = 0;
        }

        // ---- 補助 -----------------------------------------------------------------------------

        /// <summary>パラメータ ID を数値項目へ変換する。Grab や有効状態の ID では false。</summary>
        internal static bool TryParseField(string paramId, out SkirtTimelineField field)
        {
            switch (paramId)
            {
            case "phys.blendRatio": field = SkirtTimelineField.BlendRatio; return true;
            case "phys.horizontalTension": field = SkirtTimelineField.HorizontalTension; return true;
            case "phys.horizontalCompression": field = SkirtTimelineField.HorizontalCompression; return true;
            case "phys.fakeWavePower": field = SkirtTimelineField.FakeWavePower; return true;
            case "phys.fakeWaveSpeed": field = SkirtTimelineField.FakeWaveSpeed; return true;
            case "phys.wind": field = SkirtTimelineField.Wind; return true;
            case "phys.gravity": field = SkirtTimelineField.Gravity; return true;
            case "deform.margin": field = SkirtTimelineField.DeformMargin; return true;
            case "deform.maxOffset": field = SkirtTimelineField.DeformMaxOffset; return true;
            }
            field = SkirtTimelineField.BlendRatio;
            return false;
        }

        /// <summary>3 軸の値を持つ項目か。</summary>
        internal static bool IsVector(SkirtTimelineField field)
        {
            return field == SkirtTimelineField.Wind || field == SkirtTimelineField.Gravity;
        }

        /// <summary>キーと項目から記録先の範囲を決める。未登録のグループなら null。</summary>
        private Scope ResolveScope(string slotKey, SkirtTimelineField field)
        {
            if (!string.IsNullOrEmpty(slotKey)) return FindGroup(slotKey);
            return ((1 << (int)field) & DeformMask) != 0 ? _character : _groups[0];
        }

        /// <summary>登録済みのグループを探す。</summary>
        private Scope FindGroup(string groupId)
        {
            for (int i = 0; i < _groups.Count; i++)
                if (string.Equals(_groups[i].GroupId, groupId, StringComparison.Ordinal)) return _groups[i];
            return null;
        }

        /// <summary>スカラーの項目を、実体側と同じ有効範囲に制限する。</summary>
        private static float ClampField(SkirtTimelineField field, float value)
        {
            switch (field)
            {
            case SkirtTimelineField.BlendRatio:
            case SkirtTimelineField.HorizontalTension:
            case SkirtTimelineField.HorizontalCompression:
                return Clamp(value, 0f, 1f);
            case SkirtTimelineField.DeformMargin:
                return Clamp(value, 0f, 0.015f);
            case SkirtTimelineField.DeformMaxOffset:
                return Clamp(value, 0.005f, 0.08f);
            default:
                return value;
            }
        }

        private static bool IsGrabSlot(int slot)
        {
            return slot >= 0 && slot < GrabSlotCount;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static float Clamp(float value, float min, float max)
        {
            return value < min ? min : value > max ? max : value;
        }
    }
}
