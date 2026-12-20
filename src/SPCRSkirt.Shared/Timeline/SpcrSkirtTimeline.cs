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
    public static class SpcrSkirtTimeline
    {
        public const string Owner = "SPCRSkirt";
        public const string IdBool = "skirt_bool";
        public const string IdInt = "skirt_int";
        public const string IdFloat = "skirt_float";
        public const string IdVector3 = "skirt_vector3";

        public const string ParamGrabEnabled = "grab.enabled";
        public const string ParamGrabWeight = "grab.weight";
        public const string ParamGrabChain = "grab.chain";
        public const string ParamGrabDepth = "grab.depth";
        public const string ParamGrabOffset = "grab.offset";
        public const string ParamPhysWind = "phys.wind";
        public const string ParamPhysGravity = "phys.gravity";
        public const string ParamPhysBlendRatio = "phys.blendRatio";
        public const string ParamPhysHorizontalTension = "phys.horizontalTension";
        public const string ParamPhysHorizontalCompression = "phys.horizontalCompression";
        public const string ParamPhysFakeWavePower = "phys.fakeWavePower";
        public const string ParamPhysFakeWaveSpeed = "phys.fakeWaveSpeed";
        public const string ParamDeformEnabled = "deform.enabled";
        public const string ParamDeformMaxOffset = "deform.maxOffset";
        public const string ParamDeformMargin = "deform.margin";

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

        public sealed class SelectedTargetInfo
        {
            public OCIChar Oci;
            public string SlotKey;
            public string GroupId;
            public string ParamId;
            public int SlotIndex;
            public string DisplayName;
            public Type ValueType;
        }

        private static SelectedTargetInfo _selectedTarget;
        private static bool _initialized;
        private static OCIChar _lastCachedOci;
        private static SpcrSkirtCharaController _lastCachedController;
        private static readonly Dictionary<OCIChar, SpcrSkirtCharaController> _controllerCache =
            new Dictionary<OCIChar, SpcrSkirtCharaController>(8);

        public static bool IsAvailable { get; private set; }

        public static SelectedTargetInfo SelectedTarget { get { return _selectedTarget; } }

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
            }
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

        public static void OnSceneChanged()
        {
            _selectedTarget = null;
            _lastCachedOci = null;
            _lastCachedController = null;
            _controllerCache.Clear();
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

        private static bool IsCompatible(ObjectCtrlInfo oci, Type valueType)
        {
            var target = _selectedTarget;
            return target != null &&
                   target.ValueType == valueType &&
                   oci is OCIChar &&
                   ReferenceEquals(target.Oci, oci);
        }

        private static SkirtTimelineParam GetParameter(ObjectCtrlInfo oci)
        {
            var target = _selectedTarget;
            if (target == null) return null;
            return new SkirtTimelineParam(target.SlotKey, target.ParamId, target.SlotIndex, target.GroupId);
        }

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

        private static void WriteParameterToXml(ObjectCtrlInfo oci, XmlTextWriter writer, SkirtTimelineParam parameter)
        {
            if (writer == null || parameter == null) return;
            writer.WriteAttributeString("slotKey", parameter.SlotKey ?? string.Empty);
            writer.WriteAttributeString("groupId", parameter.GroupId ?? string.Empty);
            writer.WriteAttributeString("paramId", parameter.ParamId ?? string.Empty);
            writer.WriteAttributeString("slotIndex", parameter.SlotIndex.ToString(CultureInfo.InvariantCulture));
        }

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

        private static void ApplyInt(OCIChar oci, SkirtTimelineParam parameter, int value)
        {
            var controller = GetController(oci);
            if (controller == null || parameter == null) return;

            switch (parameter.ParamId)
            {
            case ParamGrabChain:
                var grabSlot = GetGrabSlot(controller, parameter);
                if (grabSlot != null) grabSlot.ChainIndex = Mathf.Clamp(value, -1, 63);
                break;
            }
        }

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

        private static string GetDisplayName(SkirtTimelineParam parameter)
        {
            if (parameter == null) return string.Empty;
            return GetDisplayName(parameter.ParamId, parameter.SlotIndex);
        }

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
