using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using BepInEx;
using ExtensibleSaveFormat;
using SPCRSkirt.Collider;
using SPCRSkirt.Compat;
using SPCRSkirt.Config;
using SPCRSkirt.Hooks;
using KKAPI;
using KKAPI.Chara;
using KKAPI.Maker;
using KKAPI.Studio;
using SPCR;
using UnityEngine;

namespace SPCRSkirt.Core
{
    public class SpcrSkirtCharaController : CharaCustomFunctionController
    {
        public static readonly List<SpcrSkirtCharaController> AllControllers = new List<SpcrSkirtCharaController>();
        private const string ExtDataKeyConfigXml = "ConfigXml";

        private SPCRSkirtConfig _config = new SPCRSkirtConfig();

        public SPCRSkirtConfig Config
        {
            get
            {
                if (_config == null) _config = new SPCRSkirtConfig();
                if (_config.GrabSlots == null) _config.EnsureGrabSlotsNormalized();
                return _config;
            }
            private set
            {
                _config = value;
                if (_config != null) _config.EnsureGrabSlotsNormalized();
            }
        }

        public IList<SkirtSpcrInstance> ActiveInstances => _instances;
        public IList<SkirtSlotInfo> DetectedSkirtSlots => _detectedSkirtSlots;
        public bool IsStudioSkirtFkActive { get; private set; }
        public bool HasModifiedData => _hasModifiedData;

        private readonly List<SkirtSpcrInstance> _instances = new List<SkirtSpcrInstance>();
        private readonly List<SkirtSlotInfo> _detectedSkirtSlots = new List<SkirtSlotInfo>();
        private readonly List<Transform> _watchedSkirtParents = new List<Transform>();
        private Vector3[] _watchedSkirtParentScales = CompatArray<Vector3>.Empty;
        private Vector3[] _watchedSkirtParentLocalPos = CompatArray<Vector3>.Empty;
        private readonly List<Transform> _watchedBodyShapeBones = new List<Transform>();
        private Vector3[] _watchedBodyShapeScales = CompatArray<Vector3>.Empty;
        private Vector3[] _watchedBodyShapeLocalPos = CompatArray<Vector3>.Empty;
        private int _bodyShapeCheckCounter;

        private static readonly HashSet<string> WatchedBodyShapeBoneNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "cf_s_thigh01_L", "cf_s_thigh01_R",
            "cf_s_thigh02_L", "cf_s_thigh02_R",
            "cf_s_thigh03_L", "cf_s_thigh03_R",
            "cf_s_leg01_L", "cf_s_leg01_R",
            "cf_s_leg02_L", "cf_s_leg02_R",
            "cf_s_siri_L", "cf_s_siri_R",
            "cf_s_waist02",
            "cf_s_forearm01_L", "cf_s_forearm01_R",
            "cf_s_forearm02_L", "cf_s_forearm02_R",
            "cf_s_hand_L", "cf_s_hand_R"
        };

        private bool _rebuildPending;
        private int _rebuildDelayFrames;
        private bool _hasModifiedData;
        private int _sceneConfigAppliedFrame = -100;
        private int _sceneConfigSettleFrames;

        private const int MaxGrabSlots = SPCRSkirtConfig.MaxGrabSlots;
        private const float GrabWeightEpsilon = 0.001f;
        private const int SceneRestoreSettleFrames = 30;
        private const float AccessoryReadyTimeout = 2.0f;
        private const int AccessoryRetryDelayFrames = 4;
        private bool _accessoryReadyWaitActive;
        private float _accessoryReadyWaitStart;
        private int _lastOutfitLogFrame = -1;
        private bool _lastOutfitLogSettling;
        private bool _lastOutfitLogSuppress;
        private readonly int[] _grabInstanceIndex = new int[MaxGrabSlots];
        private readonly int[] _grabPointIndex = new int[MaxGrabSlots];
        private readonly bool[] _grabLocked = new bool[MaxGrabSlots];
        private readonly Vector3[] _grabTargets = new Vector3[MaxGrabSlots];
        private readonly bool[] _grabActive = new bool[MaxGrabSlots];
        private readonly bool[] _grabRearmRequired = new bool[MaxGrabSlots];
        private bool _suppressGrabsOnNextRebuild;
        private Transform _grabLeftThumb;
        private Transform _grabLeftIndex;
        private Transform _grabLeftHand;
        private Transform _grabRightThumb;
        private Transform _grabRightIndex;
        private Transform _grabRightHand;

        public void ApplySceneConfig(SPCRSkirtConfig sceneConfig)
        {
            if (sceneConfig == null) return;
            _sceneConfigAppliedFrame = Time.frameCount;
            _sceneConfigSettleFrames = SceneRestoreSettleFrames;
            Config = sceneConfig.Clone();
            ClearGrabRearmFlags();
            _hasModifiedData = true;
            SaveConfigToClothesExtData();
            SpcrSkirtPlugin.Log?.LogInfo($"[SceneApply] '{ChaControl?.name}' {GetGrabConfigSummary()}");
            RebuildNow();
        }

        public void ApplyConfigAndRebuild(SPCRSkirtConfig newConfig, bool markDirty = true)
        {
            if (newConfig == null) return;
            if (markDirty)
            {
                _sceneConfigSettleFrames = 0;
            }
            Config = newConfig.Clone();
            if (markDirty)
            {
                _hasModifiedData = true;
                SaveConfigToClothesExtData();
            }
            RebuildNow();
        }

        public void ApplyParametersInPlace(bool markDirty = true)
        {
            if (markDirty)
            {
                _sceneConfigSettleFrames = 0;
                _hasModifiedData = true;
                SaveConfigToClothesExtData();
            }
            if (!Config.Enabled)
            {
                ReleaseAllSafe(true);
                return;
            }

            if (_instances.Count == 0)
            {
                RebuildNow();
                return;
            }

            for (int i = 0; i < _instances.Count; i++)
            {
                _instances[i].ApplyConfigInPlace(Config);
            }
        }

        public void ReleaseAllSafe(bool restoreDynamicBones = false)
        {
            for (int i = _instances.Count - 1; i >= 0; i--)
            {
                _instances[i].Teardown(restoreDynamicBones);
            }
            _instances.Clear();
            ClearBoneWatchers();
        }

        public void OnOutfitWillChange(bool restoreDynamicBones)
        {
            bool settling = IsSceneConfigSettling();
            if (!settling)
            {
                SuppressActiveGrabsUntilRearm();
                _suppressGrabsOnNextRebuild = true;
            }

            // Accessory-heavy outfits fire this many times per frame; log at most once per frame per state.
            if (_lastOutfitLogFrame != Time.frameCount ||
                _lastOutfitLogSettling != settling ||
                _lastOutfitLogSuppress != !settling)
            {
                _lastOutfitLogFrame = Time.frameCount;
                _lastOutfitLogSettling = settling;
                _lastOutfitLogSuppress = !settling;
                SpcrSkirtPlugin.Log?.LogInfo(
                    $"[Grab] Outfit change '{ChaControl?.name}' settling={settling}" +
                    $" settleFrames={_sceneConfigSettleFrames} sinceSceneFrame={Time.frameCount - _sceneConfigAppliedFrame} suppress={!settling}");
            }
            ReleaseAllSafe(restoreDynamicBones);
        }

        private bool IsSceneConfigSettling()
        {
            return (Time.frameCount - _sceneConfigAppliedFrame) <= 4 || _sceneConfigSettleFrames > 0;
        }

        public string GetGrabConfigSummary()
        {
            Config.EnsureGrabSlotsNormalized();
            var slots = Config.GrabSlots;
            if (slots == null) return "Grab: <null>";

            var sb = new StringBuilder(128);
            sb.Append("Grab:");
            for (int i = 0; i < MaxGrabSlots; i++)
            {
                var slot = i < slots.Count ? slots[i] : null;
                if (slot == null) continue;
                sb.Append(" S").Append(i)
                  .Append(":en=").Append(slot.Enabled ? 1 : 0)
                  .Append(",w=").Append(slot.Weight.ToString("F2", CultureInfo.InvariantCulture))
                  .Append(",c=").Append(slot.ChainIndex)
                  .Append(",d=").Append(slot.DepthRatio.ToString("F2", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        public bool IsGrabRearmRequired(int slotIndex)
        {
            return slotIndex >= 0 && slotIndex < MaxGrabSlots && _grabRearmRequired[slotIndex];
        }

        private void ClearGrabRearmFlags()
        {
            _suppressGrabsOnNextRebuild = false;
            for (int i = 0; i < MaxGrabSlots; i++)
            {
                _grabRearmRequired[i] = false;
            }
        }

        private void SuppressActiveGrabsUntilRearm()
        {
            var slots = Config.GrabSlots;
            for (int i = 0; i < MaxGrabSlots; i++)
            {
                bool configured = false;
                if (slots != null && i < slots.Count && slots[i] != null)
                {
                    configured = slots[i].Enabled && slots[i].Weight > GrabWeightEpsilon;
                }

                if (!_grabActive[i] && !configured) continue;

                _grabRearmRequired[i] = true;
                _grabActive[i] = false;
                _grabLocked[i] = false;
                _grabInstanceIndex[i] = -1;
                _grabPointIndex[i] = -1;
            }
        }

        public void RefreshDetectedSlots()
        {
            _detectedSkirtSlots.Clear();
            if (ChaControl == null) return;

            // Pass the DynamicBones that SPCR itself has parked so they are not misread as "originally disabled".
            HashSet<DynamicBone> managedDbs = null;
            if (_instances.Count > 0)
            {
                managedDbs = new HashSet<DynamicBone>();
                for (int i = 0; i < _instances.Count; i++)
                {
                    var inst = _instances[i];
                    if (inst != null) inst.CollectManagedDynamicBones(managedDbs);
                }
            }

            var catalog = SkirtDetector.BuildCatalog(ChaControl, Config, managedDbs);
            _detectedSkirtSlots.AddRange(catalog.GetAllSlots());
        }

        /// <summary>MoreAccessories builds accessory slots asynchronously; true while a populated slot is still a placeholder.</summary>
        private bool HasUnreadyAccessorySlots()
        {
            if (!AccessoriesApi.MoreAccessoriesInstalled) return false;
            if (ChaControl == null || ChaControl.objAccessory == null) return false;
            var parts = ChaControl.nowCoordinate != null && ChaControl.nowCoordinate.accessory != null
                ? ChaControl.nowCoordinate.accessory.parts
                : null;
            if (parts == null) return false;

            int count = Mathf.Min(parts.Length, ChaControl.objAccessory.Length);
            for (int i = 0; i < count; i++)
            {
                if (parts[i] == null || parts[i].type == 120) continue;
                var go = ChaControl.objAccessory[i];
                if (go == null) return true;
                // A MoreAccessories placeholder has <= 4 Transforms and no loaded Renderer/DynamicBone yet.
                // Simple real accessories (e.g. a 4-Transform ring/monocle) already have a Renderer, so do not stall on them.
                if (go.GetComponentsInChildren<Transform>(true).Length <= 4 &&
                    go.GetComponentInChildren<Renderer>(true) == null &&
                    go.GetComponentInChildren<DynamicBone>(true) == null)
                {
                    return true;
                }
            }
            return false;
        }

        public void ScheduleRebuild(int delayFrames = 2)
        {
            _rebuildPending = true;
            if (delayFrames > _rebuildDelayFrames)
            {
                _rebuildDelayFrames = delayFrames;
            }
        }

        protected override void Awake()
        {
            base.Awake();
            if (!AllControllers.Contains(this)) AllControllers.Add(this);
            ResolveGrabBones();
            ResetGrabLocks();
        }

        public void RebuildNow()
        {
            _rebuildPending = false;

            // MoreAccessories builds accessory slots asynchronously. Retry for up to 2 seconds before tearing anything down.
            if (HasUnreadyAccessorySlots())
            {
                if (!_accessoryReadyWaitActive)
                {
                    _accessoryReadyWaitActive = true;
                    _accessoryReadyWaitStart = Time.realtimeSinceStartup;
                }
                if (Time.realtimeSinceStartup - _accessoryReadyWaitStart < AccessoryReadyTimeout)
                {
                    _rebuildPending = true;
                    _rebuildDelayFrames = AccessoryRetryDelayFrames;
                    return;
                }
                SpcrSkirtPlugin.Log?.LogWarning(
                    $"[Detect] Accessory slots still not ready after {AccessoryReadyTimeout:F1}s on '{ChaControl?.name}'; rebuilding anyway.");
            }
            _accessoryReadyWaitActive = false;

            // Read the grab suppression only after the readiness retry, so an early return never loses it.
            bool outfitRearm = _suppressGrabsOnNextRebuild;
            _suppressGrabsOnNextRebuild = false;

            ReleaseAllSafe(true);
            RefreshDetectedSlots();
            ResolveGrabBones();
            ResetGrabLocks();

            if (outfitRearm && !IsSceneConfigSettling())
            {
                var slots = Config.GrabSlots;
                for (int i = 0; i < MaxGrabSlots; i++)
                {
                    if (slots == null || i >= slots.Count || slots[i] == null) continue;
                    if (slots[i].Enabled && slots[i].Weight > GrabWeightEpsilon)
                    {
                        _grabRearmRequired[i] = true;
                    }
                }
            }

            if (StudioAPI.InsideStudio)
            {
                IsStudioSkirtFkActive = LifecycleHooks.QueryStudioSkirtFkActive(ChaControl);
            }

            if (!Config.Enabled || ChaControl == null) return;

            var groups = SkirtDetector.Detect(ChaControl, Config);
            for (int i = 0; i < groups.Count; i++)
            {
                var inst = new SkirtSpcrInstance();
                if (inst.Build(ChaControl, groups[i], Config))
                {
                    if (IsStudioSkirtFkActive)
                    {
                        inst.SetPausedForFk(true);
                    }
                    _instances.Add(inst);
                }
            }

            InitializeBoneWatchers();
        }

        public void OnStudioSkirtFkChanged(bool active)
        {
            IsStudioSkirtFkActive = active;

            if (active)
            {
                ResetGrabLocks();
                for (int i = 0; i < _instances.Count; i++)
                {
                    _instances[i].ClearAllGrabSlots();
                }
            }

            if (!Config.Enabled) return;

            for (int i = 0; i < _instances.Count; i++)
            {
                _instances[i].SetPausedForFk(active);
            }
        }

        public void WarpAll()
        {
            for (int i = 0; i < _instances.Count; i++)
            {
                _instances[i].Warp();
            }
        }

        public void SettleAll()
        {
            for (int i = 0; i < _instances.Count; i++)
            {
                _instances[i].SettlePhysics(Config);
            }
        }

        public void ResetAllPhysics()
        {
            for (int i = 0; i < _instances.Count; i++)
            {
                _instances[i].ResetPhysics(Config);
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

        public bool Grab0Enabled
        {
            get { var slot = GetGrabSlot(0); return slot != null && slot.Enabled; }
            set { var slot = GetGrabSlot(0); if (slot == null || !GctValueGate.BoolChanged(slot.Enabled, value)) return; slot.Enabled = value; _hasModifiedData = true; }
        }

        public float Grab0Weight
        {
            get { var slot = GetGrabSlot(0); return slot != null ? slot.Weight : 0f; }
            set
            {
                var slot = GetGrabSlot(0);
                if (slot == null) return;
                float clamped = Mathf.Clamp01(value);
                if (!GctValueGate.FloatChanged(slot.Weight, clamped)) return;
                slot.Weight = clamped;
                _hasModifiedData = true;
            }
        }

        public int Grab0Chain
        {
            get { var slot = GetGrabSlot(0); return slot != null ? slot.ChainIndex : -1; }
            set
            {
                var slot = GetGrabSlot(0);
                if (slot == null) return;
                int clamped = Mathf.Clamp(value, -1, 63);
                if (!GctValueGate.IntChanged(slot.ChainIndex, clamped)) return;
                slot.ChainIndex = clamped;
                _hasModifiedData = true;
            }
        }

        public float Grab0Depth
        {
            get { var slot = GetGrabSlot(0); return slot != null ? slot.DepthRatio : 0.85f; }
            set
            {
                var slot = GetGrabSlot(0);
                if (slot == null) return;
                float clamped = Mathf.Clamp(value, 0.00f, 1.00f);
                if (!GctValueGate.FloatChanged(slot.DepthRatio, clamped)) return;
                slot.DepthRatio = clamped;
                _hasModifiedData = true;
            }
        }

        public Vector3 Grab0Offset
        {
            get
            {
                var slot = GetGrabSlot(0);
                return slot != null && slot.LocalOffset != null ? slot.LocalOffset.ToVector3() : Vector3.zero;
            }
            set
            {
                var slot = GetGrabSlot(0);
                if (slot == null) return;
                var offset = slot.LocalOffset;
                if (offset == null)
                {
                    offset = new Vector3Dto(0f, 0f, 0f);
                    slot.LocalOffset = offset;
                }
                float x = Mathf.Clamp(value.x, -0.30f, 0.30f);
                float y = Mathf.Clamp(value.y, -0.30f, 0.30f);
                float z = Mathf.Clamp(value.z, -0.30f, 0.30f);
                if (!GctValueGate.VectorChanged(offset.X, offset.Y, offset.Z, x, y, z)) return;
                offset.X = x;
                offset.Y = y;
                offset.Z = z;
                _hasModifiedData = true;
            }
        }

        public bool Grab1Enabled
        {
            get { var slot = GetGrabSlot(1); return slot != null && slot.Enabled; }
            set { var slot = GetGrabSlot(1); if (slot == null || !GctValueGate.BoolChanged(slot.Enabled, value)) return; slot.Enabled = value; _hasModifiedData = true; }
        }

        public float Grab1Weight
        {
            get { var slot = GetGrabSlot(1); return slot != null ? slot.Weight : 0f; }
            set
            {
                var slot = GetGrabSlot(1);
                if (slot == null) return;
                float clamped = Mathf.Clamp01(value);
                if (!GctValueGate.FloatChanged(slot.Weight, clamped)) return;
                slot.Weight = clamped;
                _hasModifiedData = true;
            }
        }

        public int Grab1Chain
        {
            get { var slot = GetGrabSlot(1); return slot != null ? slot.ChainIndex : -1; }
            set
            {
                var slot = GetGrabSlot(1);
                if (slot == null) return;
                int clamped = Mathf.Clamp(value, -1, 63);
                if (!GctValueGate.IntChanged(slot.ChainIndex, clamped)) return;
                slot.ChainIndex = clamped;
                _hasModifiedData = true;
            }
        }

        public float Grab1Depth
        {
            get { var slot = GetGrabSlot(1); return slot != null ? slot.DepthRatio : 0.85f; }
            set
            {
                var slot = GetGrabSlot(1);
                if (slot == null) return;
                float clamped = Mathf.Clamp(value, 0.00f, 1.00f);
                if (!GctValueGate.FloatChanged(slot.DepthRatio, clamped)) return;
                slot.DepthRatio = clamped;
                _hasModifiedData = true;
            }
        }

        public Vector3 Grab1Offset
        {
            get
            {
                var slot = GetGrabSlot(1);
                return slot != null && slot.LocalOffset != null ? slot.LocalOffset.ToVector3() : Vector3.zero;
            }
            set
            {
                var slot = GetGrabSlot(1);
                if (slot == null) return;
                var offset = slot.LocalOffset;
                if (offset == null)
                {
                    offset = new Vector3Dto(0f, 0f, 0f);
                    slot.LocalOffset = offset;
                }
                float x = Mathf.Clamp(value.x, -0.30f, 0.30f);
                float y = Mathf.Clamp(value.y, -0.30f, 0.30f);
                float z = Mathf.Clamp(value.z, -0.30f, 0.30f);
                if (!GctValueGate.VectorChanged(offset.X, offset.Y, offset.Z, x, y, z)) return;
                offset.X = x;
                offset.Y = y;
                offset.Z = z;
                _hasModifiedData = true;
            }
        }

        public Vector3 TimelineWindForce
        {
            get { var wind = Config.WindForce; return wind != null ? wind.ToVector3() : Vector3.zero; }
            set
            {
                var wind = Config.WindForce;
                if (wind == null)
                {
                    wind = new Vector3Dto(0f, 0f, 0f);
                    Config.WindForce = wind;
                }
                if (!GctValueGate.VectorChanged(wind.X, wind.Y, wind.Z, value.x, value.y, value.z)) return;
                wind.X = value.x;
                wind.Y = value.y;
                wind.Z = value.z;
                _hasModifiedData = true;
                for (int i = 0; i < _instances.Count; i++)
                {
                    if (_instances[i].UsesCustomSlotPhysics) continue;
                    _instances[i].SetRuntimeWind(value);
                }
            }
        }

        public Vector3 TimelineGravity
        {
            get { var gravity = Config.Gravity; return gravity != null ? gravity.ToVector3() : Vector3.zero; }
            set
            {
                var gravity = Config.Gravity;
                if (gravity == null)
                {
                    gravity = new Vector3Dto(0f, -9.8f, 0f);
                    Config.Gravity = gravity;
                }
                if (!GctValueGate.VectorChanged(gravity.X, gravity.Y, gravity.Z, value.x, value.y, value.z)) return;
                gravity.X = value.x;
                gravity.Y = value.y;
                gravity.Z = value.z;
                _hasModifiedData = true;
                for (int i = 0; i < _instances.Count; i++)
                {
                    if (_instances[i].UsesCustomSlotPhysics) continue;
                    _instances[i].SetRuntimeGravity(value);
                }
            }
        }

        public float TimelineBlendRatio
        {
            get { return Config.BlendRatio; }
            set
            {
                float clamped = Mathf.Clamp01(value);
                if (!GctValueGate.FloatChanged(Config.BlendRatio, clamped)) return;
                Config.BlendRatio = clamped;
                _hasModifiedData = true;
                for (int i = 0; i < _instances.Count; i++)
                {
                    if (_instances[i].UsesCustomSlotPhysics) continue;
                    _instances[i].SetRuntimeBlendRatio(clamped);
                }
            }
        }

        public bool TimelineSurfaceDeformEnabled
        {
            get { return Config.EnableSurfaceDeform; }
            set
            {
                if (!GctValueGate.BoolChanged(Config.EnableSurfaceDeform, value)) return;
                Config.EnableSurfaceDeform = value;
                _hasModifiedData = true;
                if (Config.Enabled && _instances.Count > 0) ApplyParametersInPlace(false);
            }
        }

        public float TimelineSurfaceDeformMaxOffset
        {
            get { return Config.SurfaceDeformMaxOffset; }
            set
            {
                float clamped = Mathf.Clamp(value, 0.005f, 0.08f);
                if (!GctValueGate.FloatChanged(Config.SurfaceDeformMaxOffset, clamped)) return;
                Config.SurfaceDeformMaxOffset = clamped;
                _hasModifiedData = true;
                for (int i = 0; i < _instances.Count; i++) _instances[i].SetSurfaceDeformMaxOffsetInPlace(clamped);
            }
        }

        public float TimelineSurfaceDeformMargin
        {
            get { return Config.SurfaceDeformMargin; }
            set
            {
                float clamped = Mathf.Clamp(value, 0f, 0.015f);
                if (!GctValueGate.FloatChanged(Config.SurfaceDeformMargin, clamped)) return;
                Config.SurfaceDeformMargin = clamped;
                _hasModifiedData = true;
                for (int i = 0; i < _instances.Count; i++) _instances[i].SetSurfaceDeformMarginInPlace(clamped);
            }
        }

        public float TimelineAllShrink
        {
            get { return Config.AllShrink; }
            set
            {
                if (!GctValueGate.FloatChanged(Config.AllShrink, value)) return;
                Config.AllShrink = value;
                _hasModifiedData = true;
                for (int i = 0; i < _instances.Count; i++)
                {
                    if (_instances[i].UsesCustomSlotPhysics) continue;
                    _instances[i].SetAllShrinkInPlace(value);
                }
            }
        }

        public float TimelineAllStretch
        {
            get { return Config.AllStretch; }
            set
            {
                if (!GctValueGate.FloatChanged(Config.AllStretch, value)) return;
                Config.AllStretch = value;
                _hasModifiedData = true;
                for (int i = 0; i < _instances.Count; i++)
                {
                    if (_instances[i].UsesCustomSlotPhysics) continue;
                    _instances[i].SetAllStretchInPlace(value);
                }
            }
        }

        public float TimelineFakeWavePower
        {
            get { return Config.FakeWavePower; }
            set
            {
                if (!GctValueGate.FloatChanged(Config.FakeWavePower, value)) return;
                Config.FakeWavePower = value;
                _hasModifiedData = true;
                for (int i = 0; i < _instances.Count; i++)
                {
                    if (_instances[i].UsesCustomSlotPhysics) continue;
                    _instances[i].SetFakeWavePowerInPlace(value);
                }
            }
        }

        public float TimelineFakeWaveSpeed
        {
            get { return Config.FakeWaveSpeed; }
            set
            {
                if (!GctValueGate.FloatChanged(Config.FakeWaveSpeed, value)) return;
                Config.FakeWaveSpeed = value;
                _hasModifiedData = true;
                for (int i = 0; i < _instances.Count; i++)
                {
                    if (_instances[i].UsesCustomSlotPhysics) continue;
                    _instances[i].SetFakeWaveSpeedInPlace(value);
                }
            }
        }

        private void ResetGrabLocks()
        {
            for (int i = 0; i < MaxGrabSlots; i++)
            {
                _grabInstanceIndex[i] = -1;
                _grabPointIndex[i] = -1;
                _grabLocked[i] = false;
                _grabActive[i] = false;
            }
        }

        private void ResolveGrabBones()
        {
            _grabLeftThumb = null;
            _grabLeftIndex = null;
            _grabLeftHand = null;
            _grabRightThumb = null;
            _grabRightIndex = null;
            _grabRightHand = null;

            if (ChaControl == null || ChaControl.objBodyBone == null) return;

            var transforms = ChaControl.objBodyBone.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < transforms.Length; i++)
            {
                var tr = transforms[i];
                if (tr == null) continue;
                switch (tr.name)
                {
                case "cf_j_thumb03_L": _grabLeftThumb = tr; break;
                case "cf_j_index03_L": _grabLeftIndex = tr; break;
                case "cf_j_hand_L": _grabLeftHand = tr; break;
                case "cf_j_thumb03_R": _grabRightThumb = tr; break;
                case "cf_j_index03_R": _grabRightIndex = tr; break;
                case "cf_j_hand_R": _grabRightHand = tr; break;
                }
            }
        }

        private bool TryGetGrabTarget(SkirtGrabTargetType targetType, out Vector3 target, out Transform basis)
        {
            target = Vector3.zero;
            basis = null;

            Transform thumb;
            Transform index;
            Transform hand;
            switch (targetType)
            {
            case SkirtGrabTargetType.SelfLeftHand:
                thumb = _grabLeftThumb;
                index = _grabLeftIndex;
                hand = _grabLeftHand;
                break;
            case SkirtGrabTargetType.SelfRightHand:
                thumb = _grabRightThumb;
                index = _grabRightIndex;
                hand = _grabRightHand;
                break;
            default:
                return false;
            }

            if (thumb != null && index != null)
            {
                target = (thumb.position + index.position) * 0.5f;
                basis = index;
                return true;
            }
            if (hand != null)
            {
                target = hand.position;
                basis = hand;
                return true;
            }
            return false;
        }

        private void UpdateGrabTargets()
        {
            var slots = Config.GrabSlots;
            for (int s = 0; s < MaxGrabSlots; s++)
            {
                var rearmSlot = slots != null && s < slots.Count ? slots[s] : null;

                bool nextRearmRequired;
                bool suppress = SkirtGrabMath.EvaluateGrabRearm(
                    _grabRearmRequired[s],
                    rearmSlot != null && rearmSlot.Enabled,
                    rearmSlot != null ? rearmSlot.Weight : 0f,
                    GrabWeightEpsilon,
                    out nextRearmRequired);
                _grabRearmRequired[s] = nextRearmRequired;

                if (suppress)
                {
                    _grabActive[s] = false;
                    _grabLocked[s] = false;
                    _grabInstanceIndex[s] = -1;
                    _grabPointIndex[s] = -1;
                    continue;
                }

                bool active = false;
                if (rearmSlot != null && rearmSlot.Enabled && rearmSlot.Weight > GrabWeightEpsilon)
                {
                    Vector3 target;
                    Transform basis;
                    if (TryGetGrabTarget(rearmSlot.TargetType, out target, out basis))
                    {
                        var offsetDto = rearmSlot.LocalOffset;
                        if (offsetDto != null)
                        {
                            Vector3 offset = offsetDto.ToVector3();
                            if (basis != null) offset = basis.rotation * offset;
                            target += offset;
                        }

                        if (TryResolveGrabSlot(s, rearmSlot, target))
                        {
                            _grabTargets[s] = target;
                            active = true;
                        }
                    }
                }

                _grabActive[s] = active;
                if (!active)
                {
                    _grabLocked[s] = false;
                    _grabInstanceIndex[s] = -1;
                    _grabPointIndex[s] = -1;
                }
            }

            ApplyGrabSlots();
        }

        public bool PickGrabSlot(int slotIndex)
        {
            var slot = GetGrabSlot(slotIndex);
            if (slot == null) return false;

            Vector3 target;
            Transform basis;
            if (!TryGetGrabTarget(slot.TargetType, out target, out basis)) return false;

            if (slot.LocalOffset != null)
            {
                Vector3 offset = slot.LocalOffset.ToVector3();
                if (basis != null) offset = basis.rotation * offset;
                target += offset;
            }

            int bestInstance = -1;
            int bestPoint = -1;
            float bestDistanceSq = float.MaxValue;
            bool bestIsSharedBody = false;
            for (int i = 0; i < _instances.Count; i++)
            {
                var inst = _instances[i];
                if (inst == null) continue;
                int pointIndex = inst.FindNearestGrabPointIndex(target, out float distanceSq);
                if (pointIndex < 0) continue;

                // System A (shared body skirt) wins ties so system B opt-ins never steal a skirt pick.
                bool isSharedBody = inst.Kind == SkirtSlotKind.SharedBodySkirt;
                bool better = distanceSq < bestDistanceSq ||
                              (isSharedBody && !bestIsSharedBody && distanceSq <= bestDistanceSq);
                if (!better) continue;
                bestDistanceSq = distanceSq;
                bestInstance = i;
                bestPoint = pointIndex;
                bestIsSharedBody = isSharedBody;
            }
            if (bestInstance < 0) return false;

            int chainIndex;
            float depthRatio;
            if (!_instances[bestInstance].TryGetGrabChainAndDepthForPoint(bestPoint, out chainIndex, out depthRatio))
                return false;

            slot.ChainIndex = chainIndex;
            slot.DepthRatio = depthRatio;
            slot.TargetSlotKey = _instances[bestInstance].SlotKey ?? string.Empty;
            if (slotIndex >= 0 && slotIndex < MaxGrabSlots)
            {
                _grabRearmRequired[slotIndex] = false;
            }
            _sceneConfigSettleFrames = 0;
            _hasModifiedData = true;
            return true;
        }

        private bool TryResolveGrabSlot(int slot, SkirtGrabSlotConfig cfg, Vector3 target)
        {
            if (cfg.ChainIndex >= 0)
            {
                _grabLocked[slot] = false;

                // Prefer the instance recorded at Pick time so system B opt-ins cannot rebind the slot on reload.
                if (!string.IsNullOrEmpty(cfg.TargetSlotKey))
                {
                    for (int i = 0; i < _instances.Count; i++)
                    {
                        var inst = _instances[i];
                        if (inst == null || cfg.ChainIndex >= inst.GrabChainCount) continue;
                        if (!inst.ContainsSlotKey(cfg.TargetSlotKey)) continue;
                        int pointIndex = inst.ResolveGrabPointIndexForChain(cfg.ChainIndex, cfg.DepthRatio);
                        if (!inst.IsValidGrabPoint(pointIndex)) continue;
                        _grabInstanceIndex[slot] = i;
                        _grabPointIndex[slot] = pointIndex;
                        return true;
                    }
                }

                for (int i = 0; i < _instances.Count; i++)
                {
                    var inst = _instances[i];
                    if (inst == null || cfg.ChainIndex >= inst.GrabChainCount) continue;
                    int pointIndex = inst.ResolveGrabPointIndexForChain(cfg.ChainIndex, cfg.DepthRatio);
                    if (!inst.IsValidGrabPoint(pointIndex)) continue;
                    _grabInstanceIndex[slot] = i;
                    _grabPointIndex[slot] = pointIndex;
                    return true;
                }
                return false;
            }

            int lockedInstance = _grabInstanceIndex[slot];
            if (_grabLocked[slot] && lockedInstance >= 0 && lockedInstance < _instances.Count)
            {
                var locked = _instances[lockedInstance];
                if (locked != null && locked.IsValidGrabPoint(_grabPointIndex[slot])) return true;
            }

            _grabLocked[slot] = false;
            int bestInstance = -1;
            int bestPoint = -1;
            float bestDistanceSq = float.MaxValue;
            for (int i = 0; i < _instances.Count; i++)
            {
                var inst = _instances[i];
                if (inst == null) continue;
                int pointIndex = inst.FindNearestGrabPointIndex(target, out float distanceSq);
                if (pointIndex < 0 || distanceSq >= bestDistanceSq) continue;
                bestDistanceSq = distanceSq;
                bestInstance = i;
                bestPoint = pointIndex;
            }

            if (bestInstance < 0) return false;

            _grabInstanceIndex[slot] = bestInstance;
            _grabPointIndex[slot] = bestPoint;
            _grabLocked[slot] = true;
            return true;
        }

        private void ApplyGrabSlots()
        {
            var slots = Config.GrabSlots;
            for (int i = 0; i < _instances.Count; i++)
            {
                var inst = _instances[i];
                if (inst == null) continue;

                for (int s = 0; s < MaxGrabSlots; s++)
                {
                    if (_grabActive[s] && _grabInstanceIndex[s] == i &&
                        slots != null && s < slots.Count && slots[s] != null)
                    {
                        var slot = slots[s];
                        inst.SetGrabSlot(s, _grabPointIndex[s], _grabTargets[s],
                            slot.Weight, slot.PinchSharpness, Config.GrabReleaseHardnessScale,
                            slot.ChainIndex >= 0);
                    }
                    else
                    {
                        inst.ClearGrabSlot(s);
                    }
                }
            }
        }

        internal static int TickAllLateUpdate()
        {
            int count = 0;
            for (int i = AllControllers.Count - 1; i >= 0; i--)
            {
                if (i >= AllControllers.Count) continue;
                var ctrl = AllControllers[i];
                if (ctrl == null || !ctrl.isActiveAndEnabled) continue;
                ctrl.TickLateUpdate();
                count++;
            }
            return count;
        }

        internal void TickLateUpdate()
        {
            if (_rebuildPending)
            {
                if (_rebuildDelayFrames > 0)
                {
                    _rebuildDelayFrames--;
                }
                else
                {
                    RebuildNow();
                }
            }

            if (Config.Enabled && !IsStudioSkirtFkActive)
            {
                if (Config.AutoTrackParentBoneEdits && _instances.Count > 0)
                {
                    TrackParentBoneEdits();
                }

                UpdateGrabTargets();

                for (int i = 0; i < _instances.Count; i++)
                {
                    _instances[i].SyncColliders(Config);
                }
            }

            if (_sceneConfigSettleFrames > 0)
            {
                _sceneConfigSettleFrames--;
            }
        }

        private void ClearBoneWatchers()
        {
            _watchedSkirtParents.Clear();
            _watchedSkirtParentScales = CompatArray<Vector3>.Empty;
            _watchedSkirtParentLocalPos = CompatArray<Vector3>.Empty;
            _watchedBodyShapeBones.Clear();
            _watchedBodyShapeScales = CompatArray<Vector3>.Empty;
            _watchedBodyShapeLocalPos = CompatArray<Vector3>.Empty;
            _bodyShapeCheckCounter = 0;
        }

        private void InitializeBoneWatchers()
        {
            ClearBoneWatchers();
            if (_instances.Count == 0 || ChaControl == null) return;

            var seenParents = new HashSet<Transform>();
            for (int i = 0; i < _instances.Count; i++)
            {
                _instances[i].CollectWatchedParentBones(_watchedSkirtParents, seenParents);
            }

            if (_watchedSkirtParents.Count > 0)
            {
                _watchedSkirtParentScales = new Vector3[_watchedSkirtParents.Count];
                _watchedSkirtParentLocalPos = new Vector3[_watchedSkirtParents.Count];
                for (int i = 0; i < _watchedSkirtParents.Count; i++)
                {
                    var tr = _watchedSkirtParents[i];
                    _watchedSkirtParentScales[i] = tr.localScale;
                    _watchedSkirtParentLocalPos[i] = tr.localPosition;
                }
            }

            if (ChaControl.objBodyBone != null)
            {
                var transforms = ChaControl.objBodyBone.GetComponentsInChildren<Transform>(true);
                for (int i = 0; i < transforms.Length; i++)
                {
                    var tr = transforms[i];
                    if (tr != null && WatchedBodyShapeBoneNames.Contains(tr.name))
                    {
                        _watchedBodyShapeBones.Add(tr);
                    }
                }
            }

            if (_watchedBodyShapeBones.Count > 0)
            {
                _watchedBodyShapeScales = new Vector3[_watchedBodyShapeBones.Count];
                _watchedBodyShapeLocalPos = new Vector3[_watchedBodyShapeBones.Count];
                for (int i = 0; i < _watchedBodyShapeBones.Count; i++)
                {
                    var tr = _watchedBodyShapeBones[i];
                    _watchedBodyShapeScales[i] = tr.localScale;
                    _watchedBodyShapeLocalPos[i] = tr.localPosition;
                }
            }
        }

        private void TrackParentBoneEdits()
        {
            bool skirtParentsChanged = false;
            for (int i = 0; i < _watchedSkirtParents.Count; i++)
            {
                var tr = _watchedSkirtParents[i];
                if (tr == null) continue;
                Vector3 ls = tr.localScale;
                Vector3 lp = tr.localPosition;
                if ((ls - _watchedSkirtParentScales[i]).sqrMagnitude > 1e-10f ||
                    (lp - _watchedSkirtParentLocalPos[i]).sqrMagnitude > 1e-10f)
                {
                    _watchedSkirtParentScales[i] = ls;
                    _watchedSkirtParentLocalPos[i] = lp;
                    skirtParentsChanged = true;
                }
            }

            if (skirtParentsChanged)
            {
                for (int i = 0; i < _instances.Count; i++)
                {
                    _instances[i].RequestRefreshConstraintLengths();
                }
            }

            if (_watchedBodyShapeBones.Count > 0 && ((_bodyShapeCheckCounter++ & 7) == 0))
            {
                bool bodyShapeChanged = false;
                for (int i = 0; i < _watchedBodyShapeBones.Count; i++)
                {
                    var tr = _watchedBodyShapeBones[i];
                    if (tr == null) continue;
                    Vector3 ls = tr.localScale;
                    Vector3 lp = tr.localPosition;
                    if ((ls - _watchedBodyShapeScales[i]).sqrMagnitude > 1e-10f ||
                        (lp - _watchedBodyShapeLocalPos[i]).sqrMagnitude > 1e-10f)
                    {
                        _watchedBodyShapeScales[i] = ls;
                        _watchedBodyShapeLocalPos[i] = lp;
                        bodyShapeChanged = true;
                    }
                }

                if (bodyShapeChanged)
                {
                    for (int i = 0; i < _instances.Count; i++)
                    {
                        _instances[i].RefitBodyMeshColliders(ChaControl, Config);
                    }
                }
            }
        }

        public void DumpDiagnosticsToLog()
        {
            if (ChaControl == null) return;
            var sb = new StringBuilder();
            string charaName = ChaFileControl != null ? ChaFileControl.parameter.fullname : ChaControl.name;
            sb.AppendLine($"=== SPCRSkirt Diagnostics for [{charaName}] ===");

            for (int slot = 0; slot <= 1; slot++)
            {
                var go = ChaControl.objClothes != null && ChaControl.objClothes.Length > slot ? ChaControl.objClothes[slot] : null;
                sb.AppendLine($"objClothes[{slot}]: {(go != null ? go.name : "<null>")}");
                if (go == null) continue;

                var dbs = go.GetComponentsInChildren<DynamicBone>(true);
                sb.AppendLine($"  DynamicBones count: {dbs.Length}");
                foreach (var db in dbs)
                {
                    sb.AppendLine($"  - DB on '{db.gameObject.name}' enabled={db.enabled}, m_Root={(db.m_Root != null ? db.m_Root.name : "<null>")}, children={(db.m_Root != null ? db.m_Root.childCount : 0)}, excl={(db.m_Exclusions != null ? db.m_Exclusions.Count : 0)}, colliders={(db.m_Colliders != null ? db.m_Colliders.Count : 0)}");
                }
            }

            var hairRoots = SkirtDetector.CollectHairTransforms(ChaControl);
            var allNonHairDbs = ChaControl.GetComponentsInChildren<DynamicBone>(true);
            sb.AppendLine($"All Non-Hair DynamicBones under ChaControl:");
            foreach (var db in allNonHairDbs)
            {
                if (db == null || SkirtDetector.IsUnderAnyRoot(db.transform, hairRoots)) continue;
                sb.AppendLine($"  - DB on '{db.gameObject.name}' enabled={db.enabled}, m_Root={(db.m_Root != null ? db.m_Root.name : "<null>")}, children={(db.m_Root != null ? db.m_Root.childCount : 0)}, colliders={(db.m_Colliders != null ? db.m_Colliders.Count : 0)}");
            }

            if (ChaControl.objBodyBone != null)
            {
                var cols = ChaControl.objBodyBone.GetComponentsInChildren<DynamicBoneCollider>(true);
                sb.AppendLine($"BodyBone DynamicBoneColliders count: {cols.Length}");
                foreach (var col in cols)
                {
                    ColliderBridge.ComputeWorldGeometry(col, Config, out Vector3 c, out _, out float wr, out float wh);
                    var region = ColliderBridge.ClassifyRegion(col);
                    sb.AppendLine($"  - '{col.gameObject.name}' [{region}] enabled={col.enabled} r={col.m_Radius:F4} h={col.m_Height:F4} dir={col.m_Direction} bound={col.m_Bound} center={col.m_Center} lossyScale={col.transform.lossyScale:F2} -> worldR={wr:F4} worldH={wh:F4}");
                }
            }

            var jm = SPCRJointDynamicsJobManager.Instance;
            sb.AppendLine($"JobManager: UpdateTicks={jm.UpdateTickCount} LateUpdateTicks={jm.LateUpdateTickCount} LastFrameMs={jm.LastFrameMs:F3} AvgFrameMs={jm.AvgFrameMs:F3} ForceMainThread={SPCRJointDynamicsJob.ForceMainThread}");
            SpcrSkirtPipelineRunner.AppendDiagnostics(sb, ChaControl);

            Camera targetCam = SPCRSkirt.UI.DebugDrawer.ResolveTargetCamera();
            Camera mainCam = Camera.main;
            var allCams = Camera.allCameras;
            sb.AppendLine($"Cameras: total={allCams.Length} target={(targetCam != null ? targetCam.name : "<null>")} main={(mainCam != null ? mainCam.name : "<null>")}");
            for (int i = 0; i < allCams.Length; i++)
            {
                var cam = allCams[i];
                if (cam == null) continue;
                sb.AppendLine($"  - '{cam.name}' depth={cam.depth:F1} ortho={cam.orthographic} clear={cam.clearFlags} mask=0x{cam.cullingMask:X} targetTex={(cam.targetTexture != null ? cam.targetTexture.name : "null")} isTarget={cam == targetCam}");
            }

            sb.AppendLine($"Detected Skirt Slots: {_detectedSkirtSlots.Count}");
            foreach (var slot in _detectedSkirtSlots)
            {
                var mode = Config.GetSlotMode(slot.SlotKey, slot.DefaultMode);
                string preset = Config.GetSlotPresetName(slot.SlotKey);
                sb.AppendLine($"  - [{slot.SlotKey}] '{slot.DisplayName}' kind={slot.Kind} default={slot.DefaultMode} current={mode}" +
                              $" attach={slot.AttachRegion} topo={slot.Topology} chains={slot.ChainCount} reason={slot.DiagnosticReason}" +
                              $" preset='{preset}' renderers={slot.SkirtRenderers.Count} bones={slot.ReferencedSkirtBones.Count} weights=({slot.WeightProfileSummary})");
            }

            sb.AppendLine($"Active SPCR Instances: {_instances.Count}");
            foreach (var inst in _instances)
            {
                bool active = inst.Controller != null && inst.Controller.isActiveAndEnabled;
                bool jobInit = inst.Controller != null && inst.Controller.IsJobInitialized;
                sb.AppendLine($"  - Group='{inst.GroupId}' slot='{inst.SlotKey ?? "Shared"}' kind={inst.Kind} attach={inst.AttachRegion}" +
                              $" detachedBones={inst.HasDetachedBones} customPhys={inst.UsesCustomSlotPhysics} std={inst.IsStandardSkirt}" +
                              $" autoLoop={inst.AutoIsLoop} pts={inst.PointCount} trimmed={inst.TrimmedBoneCount} constraints={inst.ConstraintCount}" +
                              $" colliders={inst.ColliderCount} active={active} jobInit={jobInit}");
                if (!string.IsNullOrEmpty(inst.RadialSortSummary))
                {
                    sb.AppendLine($"    Chains: {inst.RadialSortSummary}");
                }
                if (inst.Controller != null)
                {
                    sb.AppendLine($"    Telemetry: {inst.Controller.GetJobDebugTelemetry()}");
                }
                inst.AppendColliderDiagnostics(sb, Config);
                inst.AppendSurfaceDeformDiagnostics(sb);
            }

            sb.AppendLine("Grab Slots:");
            for (int i = 0; i < MaxGrabSlots; i++)
            {
                var slot = GetGrabSlot(i);
                if (slot == null) continue;

                sb.AppendLine(
                    $"  - Slot {i}: Enabled={slot.Enabled} Weight={slot.Weight:F3} Chain={slot.ChainIndex} Depth={slot.DepthRatio:F3}" +
                    $" SlotKey='{slot.TargetSlotKey}' Target={slot.TargetType} RearmRequired={_grabRearmRequired[i]}" +
                    $" Active={_grabActive[i]} Instance={_grabInstanceIndex[i]} Point={_grabPointIndex[i]}");
            }

            string text = sb.ToString();
            SpcrSkirtPlugin.Log?.LogInfo(text);
            try
            {
                string diagDir = Path.Combine(Paths.ConfigPath, "SPCRSkirt");
                Directory.CreateDirectory(diagDir);
                File.AppendAllText(Path.Combine(diagDir, "diagnostics.txt"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}]\n{text}\n");
            }
            catch (Exception ex)
            {
                SpcrSkirtPlugin.Log?.LogWarning($"Failed to write diagnostics.txt: {ex.Message}");
            }
        }

        protected override void OnReload(GameMode currentGameMode, bool maintainState)
        {
            OnOutfitWillChange(false);
            if (!maintainState && !IsSceneConfigSettling())
            {
                LoadConfigFromClothesExtData();
            }
            ScheduleRebuild(2);
        }

        protected override void OnCoordinateBeingLoaded(ChaFileCoordinate coordinate, bool maintainState)
        {
            OnOutfitWillChange(false);
            if (!maintainState && !IsSceneConfigSettling())
            {
                LoadConfigFromClothesExtData();
            }
            ScheduleRebuild(2);
        }

        protected override void OnCardBeingSaved(GameMode currentGameMode)
        {
            SaveConfigToClothesExtData();
        }

        protected override void OnCoordinateBeingSaved(ChaFileCoordinate coordinate)
        {
            SaveConfigToClothesExtData(coordinate);
        }

        protected override void OnDestroy()
        {
            AllControllers.Remove(this);
            ReleaseAllSafe(false);
            base.OnDestroy();
        }

        private void LoadConfigFromClothesExtData()
        {
            if (ChaControl == null || ChaControl.nowCoordinate == null) return;

            var data = GetClothesExtData();
            if (data != null && data.data.TryGetValue(ExtDataKeyConfigXml, out object raw) && raw is string xml && !string.IsNullOrEmpty(xml))
            {
                try
                {
                    var loaded = SPCRSkirtConfig.FromXml(xml);
                    if (loaded != null)
                    {
                        Config = loaded;
                        _hasModifiedData = true;
                        return;
                    }
                }
                catch (Exception ex)
                {
                    SpcrSkirtPlugin.Log?.LogWarning($"Failed to parse saved SPCRSkirtConfig XML: {ex.Message}");
                }
            }

            Config = new SPCRSkirtConfig();
            _hasModifiedData = false;
        }

        private void SaveConfigToClothesExtData(ChaFileCoordinate targetCoord = null)
        {
            if (targetCoord == null && (ChaControl == null || ChaControl.nowCoordinate == null))
                return;

            PluginData data = null;
            if (_hasModifiedData || Config.Enabled)
            {
                data = new PluginData { version = 1 };
                data.data[ExtDataKeyConfigXml] = Config.ToXml();
            }

            if (targetCoord != null)
            {
                if (targetCoord.clothes != null)
                {
                    ExtensibleSaveFormat.Extensions.SetExtendedDataById(targetCoord.clothes, ExtendedDataId, data);
                }
            }
            else
            {
                SetClothesExtData(data);
                if (ChaFileControl != null && ChaFileControl.coordinate != null && ChaFileControl.status != null)
                {
                    int coordIdx = ChaFileControl.status.coordinateType;
                    if (coordIdx >= 0 && coordIdx < ChaFileControl.coordinate.Length)
                    {
                        var slotCoord = ChaFileControl.coordinate[coordIdx];
                        if (slotCoord != null && slotCoord.clothes != null && !ReferenceEquals(slotCoord.clothes, ChaControl.nowCoordinate.clothes))
                        {
                            ExtensibleSaveFormat.Extensions.SetExtendedDataById(slotCoord.clothes, ExtendedDataId, data);
                        }
                    }
                }
            }
        }
    }
}
