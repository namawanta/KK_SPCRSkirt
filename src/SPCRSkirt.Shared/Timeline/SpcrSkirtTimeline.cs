using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
using SPCRSkirt.Localization;
using KKAPI.Utilities;
using Studio;
using UnityEngine;

namespace SPCRSkirt.Timeline
{
    /// <summary>
    /// Timeline プラグインとの連携を管理するクラス。
    /// Grab、物理、Surface Deform のパラメータを、bool / int / float / Vector3 の 4 種類の補間モデルとして登録する。
    /// </summary>
    public static partial class SpcrSkirtTimeline
    {
        /// <summary>Timeline に登録する所有者名。シーンに保存されるため変更しないこと。</summary>
        public const string Owner = "SPCRSkirt";
        /// <summary>bool 型の補間モデルの ID。</summary>
        public const string IdBool = "skirt_bool";
        /// <summary>int 型の補間モデルの ID。</summary>
        public const string IdInt = "skirt_int";
        /// <summary>float 型の補間モデルの ID。</summary>
        public const string IdFloat = "skirt_float";
        /// <summary>Vector3 型の補間モデルの ID。</summary>
        public const string IdVector3 = "skirt_vector3";

        /// <summary>Grab スロットの有効状態を表すパラメータ ID。</summary>
        public const string ParamGrabEnabled = "grab.enabled";
        /// <summary>Grab の強さを表すパラメータ ID。</summary>
        public const string ParamGrabWeight = "grab.weight";
        /// <summary>Grab するチェーン上の深度比を表すパラメータ ID。</summary>
        public const string ParamGrabDepth = "grab.depth";
        /// <summary>Grab 位置のローカルオフセットを表すパラメータ ID。</summary>
        public const string ParamGrabOffset = "grab.offset";
        /// <summary>風力を表すパラメータ ID。</summary>
        public const string ParamPhysWind = "phys.wind";
        /// <summary>重力を表すパラメータ ID。</summary>
        public const string ParamPhysGravity = "phys.gravity";
        /// <summary>元のアニメーションとのブレンド率を表すパラメータ ID。</summary>
        public const string ParamPhysBlendRatio = "phys.blendRatio";
        /// <summary>横方向の伸びに対する拘束の強さを表すパラメータ ID。</summary>
        public const string ParamPhysHorizontalTension = "phys.horizontalTension";
        /// <summary>横方向の縮みに対する拘束の強さを表すパラメータ ID。</summary>
        public const string ParamPhysHorizontalCompression = "phys.horizontalCompression";
        /// <summary>擬似的な波の強さを表すパラメータ ID。</summary>
        public const string ParamPhysFakeWavePower = "phys.fakeWavePower";
        /// <summary>擬似的な波の速さを表すパラメータ ID。</summary>
        public const string ParamPhysFakeWaveSpeed = "phys.fakeWaveSpeed";
        /// <summary>Surface Deform（L2）の有効状態を表すパラメータ ID。</summary>
        public const string ParamDeformEnabled = "deform.enabled";
        /// <summary>Surface Deform（L2）の最大変位を表すパラメータ ID。</summary>
        public const string ParamDeformMaxOffset = "deform.maxOffset";
        /// <summary>Surface Deform（L2）のマージンを表すパラメータ ID。</summary>
        public const string ParamDeformMargin = "deform.margin";

        /// <summary>対応しているパラメータ ID か。</summary>
        public static bool IsSupportedParamId(string paramId)
        {
            switch (paramId)
            {
                case ParamGrabEnabled:
                case ParamGrabWeight:
                case ParamGrabChain:
                case ParamGrabDepth:
                case ParamGrabOffset:
                case ParamPhysWind:
                case ParamPhysGravity:
                case ParamPhysBlendRatio:
                case ParamPhysHorizontalTension:
                case ParamPhysHorizontalCompression:
                case ParamPhysFakeWavePower:
                case ParamPhysFakeWaveSpeed:
                case ParamDeformEnabled:
                case ParamDeformMaxOffset:
                case ParamDeformMargin:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Timeline への送信対象として UI で選択されたパラメータの情報。</summary>
        public sealed class SelectedTargetInfo
        {
            /// <summary>対象キャラ。</summary>
            public OCIChar Oci;
            /// <summary>対象スロットのキー。グループ単位のパラメータではグループ ID が入る。</summary>
            public string SlotKey;
            /// <summary>対象の物理グループ ID。指定がなければ空文字。</summary>
            public string GroupId;
            /// <summary>対象のパラメータ ID。</summary>
            public string ParamId;
            /// <summary>対象の Grab スロット番号（0 始まり）。</summary>
            public int SlotIndex;
            /// <summary>選択時の表示名。言語の切り替え時に更新する。</summary>
            public string DisplayName;
            /// <summary>パラメータの値の型。この型に対応する補間モデルだけが選択対象になる。</summary>
            public Type ValueType;
        }

        private static SelectedTargetInfo _selectedTarget;
        private static bool _initialized;
        private static OCIChar _lastCachedOci;
        private static SpcrSkirtCharaController _lastCachedController;
        private static readonly Dictionary<OCIChar, SpcrSkirtCharaController> _controllerCache =
            new Dictionary<OCIChar, SpcrSkirtCharaController>(8);

        private static readonly SkirtTimelineClock _playbackClock = new SkirtTimelineClock();

        /// <summary>Timeline を利用でき、補間モデルの登録に成功したか。</summary>
        public static bool IsAvailable { get; private set; }

        /// <summary>選択中の送信対象。未選択なら null。</summary>
        public static SelectedTargetInfo SelectedTarget { get { return _selectedTarget; } }

        /// <summary>
        /// Timeline の再生状態を返す。Timeline が未導入、または時計を取得できない場合は <see cref="TimelinePlaybackState.Unknown"/>。
        /// </summary>
        internal static TimelinePlaybackState GetPlaybackState()
        {
            return _playbackClock.ReadState();
        }

        /// <summary>Timeline の再生状態と再生時刻（秒）を返す。取得できない場合は <see cref="TimelinePlaybackState.Unknown"/> と 0。</summary>
        internal static TimelinePlaybackState ReadPlaybackClock(out float playbackTime)
        {
            return _playbackClock.Read(out playbackTime);
        }

        /// <summary>診断ダンプに表示する、再生時計の取得状況。</summary>
        internal static string PlaybackClockStatus
        {
            get { return _playbackClock.IsReady ? "ready" : "unavailable(" + (_playbackClock.Error ?? "Timeline not registered") + ")"; }
        }

        /// <summary>
        /// Timeline が利用できる場合に補間モデルを登録し、続けて再生時計を準備する。2 回目以降の呼び出しでは何もしない。
        /// 再生時計の準備に失敗しても、モデルの登録は維持する。
        /// </summary>
        public static void Initialize()
        {
            if (_initialized) return;
            _initialized = true;

            try
            {
                if (!TimelineCompatibility.IsTimelineAvailable()) return;

                RegisterModels();
                IsAvailable = true;
                SpcrSkirtPlugin.Log?.LogInfo("[Timeline] Interpolable models registered.");
            }
            catch (Exception ex)
            {
                IsAvailable = false;
                SpcrSkirtPlugin.Log?.LogWarning("[Timeline] Failed to initialize: " + ex.Message);
                return;
            }

            if (!_playbackClock.Prepare(() => HarmonyLib.AccessTools.TypeByName("Timeline.Timeline")))
                SpcrSkirtPlugin.Log?.LogWarning("[Timeline] Playback clock unavailable: " + _playbackClock.Error);
        }

        /// <summary>
        /// 選択中の Timeline 送信対象か。
        /// <paramref name="slotKey"/> はグループ ID として運用されるため（6.3 節）、
        /// <see cref="SelectedTargetInfo.GroupId"/> とも突き合わせる。
        /// これにより groupId 付き選択でもハイライトと再クリック解除が一致する。
        /// </summary>
        public static bool IsSelected(OCIChar oci, string slotKey, string paramId, int slotIndex)
        {
            var target = _selectedTarget;
            if (target == null || !ReferenceEquals(target.Oci, oci)) return false;

            string key = slotKey ?? string.Empty;
            return SkirtTimelineKey.Matches(
                target.SlotKey, target.ParamId, target.SlotIndex, target.GroupId,
                key, paramId, slotIndex, key);
        }

        /// <summary>パラメータを Timeline への送信対象として選択し、Timeline 側の一覧を更新する。キャラ、ID、型のいずれかがなければ何もしない。</summary>
        public static void SelectTarget(OCIChar oci, string slotKey, string paramId, int slotIndex, string displayName, Type valueType, string groupId = null)
        {
            if (oci == null || string.IsNullOrEmpty(paramId) || valueType == null) return;

            _selectedTarget = new SelectedTargetInfo
            {
                Oci = oci,
                SlotKey = slotKey ?? string.Empty,
                GroupId = groupId ?? string.Empty,
                ParamId = paramId,
                SlotIndex = slotIndex,
                DisplayName = displayName ?? string.Empty,
                ValueType = valueType
            };

            if (IsAvailable)
            {
                try
                {
                    TimelineCompatibility.RefreshInterpolablesList();
                }
                catch (Exception ex)
                {
                    SpcrSkirtPlugin.Log?.LogWarning("[Timeline] RefreshInterpolablesList failed: " + ex.Message);
                }
            }
        }

        /// <summary>送信対象の選択を解除し、Timeline 側の一覧を更新する。</summary>
        public static void ClearSelection()
        {
            _selectedTarget = null;
            if (!IsAvailable) return;
            try
            {
                TimelineCompatibility.RefreshInterpolablesList();
            }
            catch (Exception ex)
            {
                SpcrSkirtPlugin.Log?.LogWarning("[Timeline] RefreshInterpolablesList failed: " + ex.Message);
            }
        }

        /// <summary>シーンの切り替わりに合わせて、選択状態とコントローラのキャッシュ、診断用の前回の再生時刻を破棄する。</summary>
        public static void OnSceneChanged()
        {
            _selectedTarget = null;
            _lastCachedOci = null;
            _lastCachedController = null;
            _controllerCache.Clear();
            SkirtPipelineDiagnostics.NotifySceneChanged();
            if (!IsAvailable) return;
            try
            {
                TimelineCompatibility.RefreshInterpolablesList();
            }
            catch (Exception ex)
            {
                SpcrSkirtPlugin.Log?.LogWarning("[Timeline] RefreshInterpolablesList failed: " + ex.Message);
            }
        }

        /// <summary>言語の切り替えに合わせて、選択中の表示名と Timeline 側の一覧を更新する。</summary>
        public static void NotifyLanguageChanged()
        {
            if (!IsAvailable || _selectedTarget == null) return;
            _selectedTarget.DisplayName = GetDisplayName(_selectedTarget.ParamId, _selectedTarget.SlotIndex);
            try
            {
                TimelineCompatibility.RefreshInterpolablesList();
            }
            catch (Exception ex)
            {
                SpcrSkirtPlugin.Log?.LogWarning("[Timeline] RefreshInterpolablesList failed: " + ex.Message);
            }
        }

        /// <summary>
        /// 値の型ごとに補間モデルを登録する。
        /// bool は補間せずに左のキーの値を使い、int は線形補間した結果を四捨五入する。float と Vector3 は線形補間する。
        /// </summary>
        private static void RegisterModels()
        {
            TimelineCompatibility.AddInterpolableModelDynamic<bool, SkirtTimelineParam>(
                owner: Owner,
                id: IdBool,
                name: "SPCR Skirt Bool",
                interpolateBefore: (oci, parameter, leftValue, rightValue, factor) => ApplyBool((OCIChar)oci, parameter, leftValue),
                interpolateAfter: null,
                isCompatibleWithTarget: oci => IsCompatible(oci, typeof(bool)),
                getValue: (oci, parameter) => GetBool((OCIChar)oci, parameter),
                getParameter: GetParameter,
                readParameterFromXml: ReadParameterFromXml,
                writeParameterToXml: WriteParameterToXml,
                checkIntegrity: (oci, parameter, leftValue, rightValue) =>
                    parameter != null && IsSupportedParamId(parameter.ParamId) && GetController(oci) != null,
                useOciInHash: true,
                getFinalName: (currentName, oci, parameter) => currentName + ": " + GetDisplayName(parameter));

            TimelineCompatibility.AddInterpolableModelDynamic<int, SkirtTimelineParam>(
                owner: Owner,
                id: IdInt,
                name: "SPCR Skirt Int",
                interpolateBefore: (oci, parameter, leftValue, rightValue, factor) =>
                    ApplyInt((OCIChar)oci, parameter, Mathf.RoundToInt(Mathf.LerpUnclamped(leftValue, rightValue, factor))),
                interpolateAfter: null,
                isCompatibleWithTarget: oci => IsCompatible(oci, typeof(int)),
                getValue: (oci, parameter) => GetInt((OCIChar)oci, parameter),
                getParameter: GetParameter,
                readParameterFromXml: ReadParameterFromXml,
                writeParameterToXml: WriteParameterToXml,
                checkIntegrity: (oci, parameter, leftValue, rightValue) =>
                    parameter != null && IsSupportedParamId(parameter.ParamId) && GetController(oci) != null,
                useOciInHash: true,
                getFinalName: (currentName, oci, parameter) => currentName + ": " + GetDisplayName(parameter));

            TimelineCompatibility.AddInterpolableModelDynamic<float, SkirtTimelineParam>(
                owner: Owner,
                id: IdFloat,
                name: "SPCR Skirt Float",
                interpolateBefore: (oci, parameter, leftValue, rightValue, factor) =>
                    ApplyFloat((OCIChar)oci, parameter, Mathf.LerpUnclamped(leftValue, rightValue, factor)),
                interpolateAfter: null,
                isCompatibleWithTarget: oci => IsCompatible(oci, typeof(float)),
                getValue: (oci, parameter) => GetFloat((OCIChar)oci, parameter),
                getParameter: GetParameter,
                readParameterFromXml: ReadParameterFromXml,
                writeParameterToXml: WriteParameterToXml,
                checkIntegrity: (oci, parameter, leftValue, rightValue) =>
                    parameter != null && IsSupportedParamId(parameter.ParamId) && GetController(oci) != null,
                useOciInHash: true,
                getFinalName: (currentName, oci, parameter) => currentName + ": " + GetDisplayName(parameter));

            TimelineCompatibility.AddInterpolableModelDynamic<Vector3, SkirtTimelineParam>(
                owner: Owner,
                id: IdVector3,
                name: "SPCR Skirt Vector3",
                interpolateBefore: (oci, parameter, leftValue, rightValue, factor) =>
                    ApplyVector3((OCIChar)oci, parameter, Vector3.LerpUnclamped(leftValue, rightValue, factor)),
                interpolateAfter: null,
                isCompatibleWithTarget: oci => IsCompatible(oci, typeof(Vector3)),
                getValue: (oci, parameter) => GetVector3((OCIChar)oci, parameter),
                getParameter: GetParameter,
                readParameterFromXml: ReadParameterFromXml,
                writeParameterToXml: WriteParameterToXml,
                checkIntegrity: (oci, parameter, leftValue, rightValue) =>
                    parameter != null && IsSupportedParamId(parameter.ParamId) && GetController(oci) != null,
                useOciInHash: true,
                getFinalName: (currentName, oci, parameter) => currentName + ": " + GetDisplayName(parameter));
        }

        /// <summary>UI で選択中のキャラと値の型に一致するか。一致する補間モデルだけが Timeline の一覧に表示される。</summary>
        private static bool IsCompatible(ObjectCtrlInfo oci, Type valueType)
        {
            var target = _selectedTarget;
            return target != null &&
                   target.ValueType == valueType &&
                   oci is OCIChar &&
                   ReferenceEquals(target.Oci, oci);
        }

        /// <summary>UI で選択中の対象から、補間対象を識別するキーを作る。未選択なら null。</summary>
        private static SkirtTimelineParam GetParameter(ObjectCtrlInfo oci)
        {
            var target = _selectedTarget;
            if (target == null) return null;
            return new SkirtTimelineParam(target.SlotKey, target.ParamId, target.SlotIndex, target.GroupId);
        }

        /// <summary>シーンの XML から補間対象のキーを復元する。欠けている属性は、空文字または 0 として扱う。</summary>
        private static SkirtTimelineParam ReadParameterFromXml(ObjectCtrlInfo oci, XmlNode node)
        {
            string slotKey = string.Empty;
            string groupId = string.Empty;
            string paramId = string.Empty;
            int slotIndex = 0;

            if (node != null && node.Attributes != null)
            {
                var slotAttr = node.Attributes["slotKey"];
                if (slotAttr != null) slotKey = slotAttr.Value ?? string.Empty;

                var groupAttr = node.Attributes["groupId"];
                if (groupAttr != null) groupId = groupAttr.Value ?? string.Empty;

                var paramAttr = node.Attributes["paramId"];
                if (paramAttr != null) paramId = paramAttr.Value ?? string.Empty;

                var indexAttr = node.Attributes["slotIndex"];
                if (indexAttr != null)
                {
                    int parsed;
                    if (int.TryParse(indexAttr.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                        slotIndex = parsed;
                }
            }

            return new SkirtTimelineParam(slotKey, paramId, slotIndex, groupId);
        }

        /// <summary>補間対象のキーを XML の属性として書き出す。</summary>
        private static void WriteParameterToXml(ObjectCtrlInfo oci, XmlTextWriter writer, SkirtTimelineParam parameter)
        {
            if (writer == null || parameter == null) return;
            writer.WriteAttributeString("slotKey", parameter.SlotKey ?? string.Empty);
            writer.WriteAttributeString("groupId", parameter.GroupId ?? string.Empty);
            writer.WriteAttributeString("paramId", parameter.ParamId ?? string.Empty);
            writer.WriteAttributeString("slotIndex", parameter.SlotIndex.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// キャラに対応するコントローラを返す。
        /// 毎フレーム呼ばれるため、直前の結果と辞書の 2 段階でキャッシュし、キャラの実体が差し替わっていれば取得し直す。
        /// </summary>
        private static SpcrSkirtCharaController GetController(ObjectCtrlInfo oci)
        {
            var ociChar = oci as OCIChar;
            if (ociChar == null || ociChar.charInfo == null) return null;

            if (ReferenceEquals(ociChar, _lastCachedOci))
            {
                if (_lastCachedController != null && _lastCachedController.ChaControl == ociChar.charInfo)
                {
                    return _lastCachedController;
                }
                _lastCachedOci = null;
                _lastCachedController = null;
                _controllerCache.Remove(ociChar);
            }
            else if (_controllerCache.TryGetValue(ociChar, out var cached))
            {
                if (cached != null && cached.ChaControl == ociChar.charInfo)
                {
                    _lastCachedOci = ociChar;
                    _lastCachedController = cached;
                    return cached;
                }
                _controllerCache.Remove(ociChar);
            }

            var ctrl = ociChar.charInfo.GetComponent<SpcrSkirtCharaController>();
            if (ctrl != null)
            {
                _lastCachedOci = ociChar;
                _lastCachedController = ctrl;
                _controllerCache[ociChar] = ctrl;
            }
            return ctrl;
        }

        /// <summary>パラメータが指す Grab スロットの設定を返す。未構築なら設定を正規化して補い、番号が範囲外なら null を返す。</summary>
        private static SkirtGrabSlotConfig GetGrabSlot(SpcrSkirtCharaController controller, SkirtTimelineParam parameter)
        {
            if (controller == null || parameter == null) return null;

            var slots = controller.Config.GrabSlots;
            if (slots == null)
            {
                controller.Config.EnsureGrabSlotsNormalized();
                slots = controller.Config.GrabSlots;
            }
            if (slots == null || parameter.SlotIndex < 0 || parameter.SlotIndex >= slots.Count) return null;

            var slot = slots[parameter.SlotIndex];
            if (slot == null)
            {
                controller.Config.EnsureGrabSlotsNormalized();
                slot = controller.Config.GrabSlots[parameter.SlotIndex];
            }
            return slot;
        }

        /// <summary>bool の値をキャラへ適用する。</summary>
        private static void ApplyBool(OCIChar oci, SkirtTimelineParam parameter, bool value)
        {
            var controller = GetController(oci);
            if (controller == null || parameter == null) return;

            switch (parameter.ParamId)
            {
            case ParamGrabEnabled:
                var grabSlot = GetGrabSlot(controller, parameter);
                if (grabSlot != null) grabSlot.Enabled = value;
                break;
            case ParamDeformEnabled:
                controller.TimelineSurfaceDeformEnabled = value;
                break;
            }
        }

        /// <summary>補間後の float の値をキャラへ適用する。Grab の値は 0〜1 に制限し、物理と Surface Deform の値はグループ単位で反映する。</summary>
        private static void ApplyFloat(OCIChar oci, SkirtTimelineParam parameter, float value)
        {
            var controller = GetController(oci);
            if (controller == null || parameter == null) return;

            switch (parameter.ParamId)
            {
            case ParamGrabWeight:
                var grabSlot = GetGrabSlot(controller, parameter);
                if (grabSlot != null) grabSlot.Weight = Mathf.Clamp01(value);
                break;
            case ParamGrabDepth:
                var depthSlot = GetGrabSlot(controller, parameter);
                if (depthSlot != null) depthSlot.DepthRatio = Mathf.Clamp(value, 0.00f, 1.00f);
                break;
            case ParamPhysBlendRatio:
            case ParamPhysHorizontalTension:
            case ParamPhysHorizontalCompression:
            case ParamPhysFakeWavePower:
            case ParamPhysFakeWaveSpeed:
            case ParamDeformMaxOffset:
            case ParamDeformMargin:
                // ISSUE-004: グループ単位で反映する。
                // SlotKey はグループ ID として運用する（6.3 節）。
                controller.ApplyTimelineGroupFloat(parameter.SlotKey, parameter.ParamId, value);
                break;
            }
        }

        /// <summary>補間後の Vector3 の値をキャラへ適用する。Grab のオフセットは各軸 ±0.30 に制限し、風力と重力はグループ単位で反映する。</summary>
        private static void ApplyVector3(OCIChar oci, SkirtTimelineParam parameter, Vector3 value)
        {
            var controller = GetController(oci);
            if (controller == null || parameter == null) return;

            switch (parameter.ParamId)
            {
            case ParamGrabOffset:
                var grabSlot = GetGrabSlot(controller, parameter);
                var offset = grabSlot != null ? grabSlot.LocalOffset : null;
                if (offset != null)
                {
                    offset.X = Mathf.Clamp(value.x, -0.30f, 0.30f);
                    offset.Y = Mathf.Clamp(value.y, -0.30f, 0.30f);
                    offset.Z = Mathf.Clamp(value.z, -0.30f, 0.30f);
                }
                break;
            case ParamPhysWind:
            case ParamPhysGravity:
                // ISSUE-004: グループ単位で反映する（6.3 節）。
                controller.ApplyTimelineGroupVector(parameter.SlotKey, parameter.ParamId, value);
                break;
            }
        }

        /// <summary>現在の bool の値を読み出す。取得できなければ false。</summary>
        private static bool GetBool(OCIChar oci, SkirtTimelineParam parameter)
        {
            var controller = GetController(oci);
            if (controller == null || parameter == null) return false;

            switch (parameter.ParamId)
            {
            case ParamGrabEnabled:
                var grabSlot = GetGrabSlot(controller, parameter);
                return grabSlot != null && grabSlot.Enabled;
            case ParamDeformEnabled:
                return controller.Config.EnableSurfaceDeform;
            }
            return false;
        }

        /// <summary>現在の int の値を読み出す。対象の Grab スロットがなければ -1、コントローラやパラメータが無効なら 0。</summary>
        private static int GetInt(OCIChar oci, SkirtTimelineParam parameter)
        {
            var controller = GetController(oci);
            if (controller == null || parameter == null) return 0;

            switch (parameter.ParamId)
            {
            case ParamGrabChain:
                var grabSlot = GetGrabSlot(controller, parameter);
                return grabSlot != null ? grabSlot.ChainIndex : -1;
            }
            return 0;
        }

        /// <summary>現在の float の値を読み出す。物理と Surface Deform の値はグループ単位で取得する。</summary>
        private static float GetFloat(OCIChar oci, SkirtTimelineParam parameter)
        {
            var controller = GetController(oci);
            if (controller == null || parameter == null) return 0f;

            switch (parameter.ParamId)
            {
            case ParamGrabWeight:
                var grabSlot = GetGrabSlot(controller, parameter);
                return grabSlot != null ? grabSlot.Weight : 0f;
            case ParamGrabDepth:
                var depthSlot = GetGrabSlot(controller, parameter);
                return depthSlot != null ? depthSlot.DepthRatio : 0.85f;
            case ParamPhysBlendRatio:
            case ParamPhysHorizontalTension:
            case ParamPhysHorizontalCompression:
            case ParamPhysFakeWavePower:
            case ParamPhysFakeWaveSpeed:
            case ParamDeformMaxOffset:
            case ParamDeformMargin:
                // ISSUE-004: グループ単位で読み出す（F3: 稼働インスタンスのランタイム実値を優先）。
                float groupValue;
                if (controller.TryGetTimelineGroupFloat(parameter.SlotKey, parameter.ParamId, out groupValue))
                    return groupValue;
                return 0f;
            }
            return 0f;
        }

        /// <summary>現在の Vector3 の値を読み出す。取得できなければゼロベクトル。</summary>
        private static Vector3 GetVector3(OCIChar oci, SkirtTimelineParam parameter)
        {
            var controller = GetController(oci);
            if (controller == null || parameter == null) return Vector3.zero;

            switch (parameter.ParamId)
            {
            case ParamGrabOffset:
                var grabSlot = GetGrabSlot(controller, parameter);
                return grabSlot != null && grabSlot.LocalOffset != null ? grabSlot.LocalOffset.ToVector3() : Vector3.zero;
            case ParamPhysWind:
            case ParamPhysGravity:
                // ISSUE-004: グループ単位で読み出す（F3: 稼働インスタンスのランタイム実値を優先）。
                Vector3 groupValue;
                if (controller.TryGetTimelineGroupVector(parameter.SlotKey, parameter.ParamId, out groupValue))
                    return groupValue;
                return Vector3.zero;
            }
            return Vector3.zero;
        }

        /// <summary>補間対象の表示名を、現在の言語で返す。</summary>
        private static string GetDisplayName(SkirtTimelineParam parameter)
        {
            if (parameter == null) return string.Empty;
            return GetDisplayName(parameter.ParamId, parameter.SlotIndex);
        }

        /// <summary>パラメータ ID に対応する表示名を、現在の言語で返す。未知の ID はそのまま返す。</summary>
        /// <param name="paramId">パラメータ ID。</param>
        /// <param name="slotIndex">Grab スロット番号（0 始まり）。表示では 1 始まりにする。</param>
        internal static string GetDisplayName(string paramId, int slotIndex)
        {
            if (string.IsNullOrEmpty(paramId)) return string.Empty;
            int slot = slotIndex + 1;

            switch (paramId)
            {
            case ParamGrabEnabled: return Loc.F("timeline.grabEnabled", "Grab {0} Enabled", slot);
            case ParamGrabWeight: return Loc.F("timeline.grabWeight", "Grab {0} Weight", slot);
            case ParamGrabChain: return Loc.F("timeline.grabChain", "Grab {0} Chain", slot);
            case ParamGrabDepth: return Loc.F("timeline.grabDepth", "Grab {0} Depth", slot);
            case ParamGrabOffset: return Loc.F("timeline.grabOffset", "Grab {0} Offset", slot);
            case ParamPhysWind: return Loc.T("timeline.physWind", "Wind Force");
            case ParamPhysGravity: return Loc.T("timeline.physGravity", "Gravity");
            case ParamPhysBlendRatio: return Loc.T("timeline.physBlendRatio", "Blend Ratio");
            case ParamPhysHorizontalTension: return Loc.T("timeline.physHorizontalTension", "Horizontal Tension");
            case ParamPhysHorizontalCompression: return Loc.T("timeline.physHorizontalCompression", "Horizontal Compression");
            case ParamPhysFakeWavePower: return Loc.T("timeline.physFakeWavePower", "Fake Wave Power");
            case ParamPhysFakeWaveSpeed: return Loc.T("timeline.physFakeWaveSpeed", "Fake Wave Speed");
            case ParamDeformEnabled: return Loc.T("timeline.deformEnabled", "Surface Deform Enabled");
            case ParamDeformMaxOffset: return Loc.T("timeline.deformMaxOffset", "Surface Deform Max Offset");
            case ParamDeformMargin: return Loc.T("timeline.deformMargin", "Surface Deform Margin");
            }
            return paramId;
        }
    }
}
