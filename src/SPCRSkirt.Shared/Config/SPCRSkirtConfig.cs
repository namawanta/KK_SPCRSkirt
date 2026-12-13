using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Serialization;
using SPCR;
using SPCRSkirt.Compat;
using UnityEngine;

namespace SPCRSkirt.Config
{
    public enum SkirtLoopMode
    {
        Auto,
        ForceLoop,
        ForceOpen
    }

    public enum ColliderSourceMode
    {
        BodyMesh,
        OriginalColliders
    }

    public enum SkirtSlotMode
    {
        Shared,
        Detach,
        Exclude
    }

    public enum SkirtGrabTargetType
    {
        None = 0,
        SelfLeftHand = 1,
        SelfRightHand = 2,
        OtherCharaLeftHand = 3,
        OtherCharaRightHand = 4,
        StudioItem = 5
    }

    [Serializable]
    public class SkirtGrabSlotConfig
    {
        public bool Enabled = false;
        public SkirtGrabTargetType TargetType = SkirtGrabTargetType.None;
        public int TargetObjectKey = -1;
        public string TargetSubPath = string.Empty;
        public int ChainIndex = -1;
        // ChainIndex >= 0 を解決する際の優先インスタンス SlotKey（空文字＝従来のフォールバック検索）。
        public string TargetSlotKey = string.Empty;
        public float DepthRatio = 0.85f;
        public float Weight = 1.00f;
        public Vector3Dto LocalOffset = new Vector3Dto(0f, 0f, 0f);
        public float PinchSharpness = 0.70f;

        public static SkirtGrabSlotConfig CreateDefault(int slotIndex)
        {
            return new SkirtGrabSlotConfig
            {
                TargetType = slotIndex == 0 ? SkirtGrabTargetType.SelfLeftHand
                    : slotIndex == 1 ? SkirtGrabTargetType.SelfRightHand
                    : SkirtGrabTargetType.None
            };
        }

        public SkirtGrabSlotConfig Clone()
        {
            return new SkirtGrabSlotConfig
            {
                Enabled = Enabled,
                TargetType = TargetType,
                TargetObjectKey = TargetObjectKey,
                TargetSubPath = TargetSubPath ?? string.Empty,
                ChainIndex = ChainIndex,
                TargetSlotKey = TargetSlotKey ?? string.Empty,
                DepthRatio = DepthRatio,
                Weight = Weight,
                LocalOffset = LocalOffset != null ? LocalOffset.Clone() : new Vector3Dto(0f, 0f, 0f),
                PinchSharpness = PinchSharpness
            };
        }

        public void Normalize()
        {
            if (TargetSubPath == null) TargetSubPath = string.Empty;
            if (TargetSlotKey == null) TargetSlotKey = string.Empty;
            ChainIndex = Mathf.Clamp(ChainIndex, -1, 63);
            DepthRatio = Mathf.Clamp(DepthRatio, 0.00f, 1.00f);
            Weight = Mathf.Clamp01(Weight);
            PinchSharpness = Mathf.Clamp01(PinchSharpness);
            if (LocalOffset == null) LocalOffset = new Vector3Dto(0f, 0f, 0f);
            LocalOffset.X = Mathf.Clamp(LocalOffset.X, -0.30f, 0.30f);
            LocalOffset.Y = Mathf.Clamp(LocalOffset.Y, -0.30f, 0.30f);
            LocalOffset.Z = Mathf.Clamp(LocalOffset.Z, -0.30f, 0.30f);
        }
    }

    [Serializable]
    public class SkirtSlotOverride
    {
        public string SlotKey = string.Empty;
        public SkirtSlotMode Mode = SkirtSlotMode.Shared;
        public string PresetName = string.Empty;
        public int MaxDepth = 0;
        public SPCRSkirtConfig CustomPhysics = null;

        public SkirtSlotOverride Clone()
        {
            return new SkirtSlotOverride
            {
                SlotKey = SlotKey ?? string.Empty,
                Mode = Mode,
                PresetName = PresetName ?? string.Empty,
                MaxDepth = MaxDepth,
                CustomPhysics = CustomPhysics != null ? CustomPhysics.ClonePhysicsSnapshot() : null
            };
        }
    }

    [Serializable]
    [XmlRoot("SPCRSkirtConfig")]
    public class SPCRSkirtConfig
    {
        public const int CurrentSchemaVersion = 12;
        public const int MaxGrabSlots = 4;

        public int SchemaVersion = CurrentSchemaVersion;
        public bool Enabled = false;
        public string PresetName = "MMDD_PleatedSkirt";

        // Detection
        public bool IncludeTopClothes = true;
        public bool IncludeBotClothes = true;
        public bool IncludeAccessorySkirts = true;
        public bool EnableModHeuristic = true;
        public bool AutoTrimUnweightedTail = true;
        public bool AutoTrackParentBoneEdits = true;
        public int ModMinRadialChains = 4;
        [XmlArray("ExcludedBoneKeywords")]
        [XmlArrayItem("Keyword")]
        public List<string> ExcludedBoneKeywords = new List<string>(); // 既定は空（誤検出防止は構造判定へ一本化。ユーザー手動除外用に機能は存置）

        // Solver & Stability
        public int SubSteps = 2;
        public int Relaxation = 3;
        public int StabilizationFrameRate = 60;
        public int MaxLoopCount = 2;
        public float MaxDeltaTime = 0.05f;
        public bool UseExactCaptureStep = true;
        public float BlendRatio = 0.0f;
        public float RootSlideLimit = 2.0f;
        public float RootRotateLimit = 360.0f;
        public float ConstraintShrinkLimit = -1.0f;
        public float PointRadius = 0.008f;
        public float ResetDelaySeconds = 0.0f;

        // Settle & Pose Snap
        public bool AutoSettleOnInit = true;
        public bool AutoSettleOnPoseSnap = true;
        public int SettleSteps = 24;
        public float SettleFlareAngleDeg = 30.0f;
        public float SettleDamping = 0.82f;
        public float PoseSnapRootDistance = 0.25f;
        public float PoseSnapRootAngleDeg = 50.0f;
        public float PoseSnapColliderAngleDeg = 55.0f;

        // Forces & Physical Curves
        public Vector3Dto Gravity = new Vector3Dto(0.0f, -9.8f, 0.0f);
        public Vector3Dto WindForce = new Vector3Dto(0.0f, 0.0f, 0.0f);
        public bool EnableWindForcePowerToAnimationBlendRatio = false;
        public CurveDto WindForcePowerToAnimationBlendRatioCurve = CurveDto.Constant(0.0f);

        public CurveDto MassScaleCurve = CurveDto.Constant(1.0f);
        public CurveDto GravityScaleCurve = CurveDto.Constant(1.0f);
        public CurveDto WindForceScaleCurve = CurveDto.Constant(1.0f);
        public CurveDto ResistanceCurve = CurveDto.Linear(1.0f, 5.0f);
        public CurveDto HardnessCurve = CurveDto.Linear(3.0f, 0.15f);
        public CurveDto FrictionCurve = CurveDto.Constant(0.7f);
        public CurveDto SliderJointLengthCurve = CurveDto.Constant(0.0f);

        // Constraints Topology & Computation Flags
        public SkirtLoopMode LoopMode = SkirtLoopMode.Auto;
        public bool IsComputeStructuralVertical = true;
        public bool IsComputeStructuralHorizontal = true;
        public bool IsComputeShear = false;
        public float RingAntiTwist = 0.35f;
        public bool IsComputeBendingVertical = true;
        public bool IsComputeBendingHorizontal = true;

        // Global Shrink/Stretch
        public float AllShrink = 0.35f;
        public float AllStretch = 0.70f;
        public CurveDto AllShrinkScaleCurve = CurveDto.Linear(0.8f, 0.7f);
        public CurveDto AllStretchScaleCurve = CurveDto.Linear(0.8f, 0.7f);

        // Individual Shrink/Stretch
        public float StructuralShrinkVertical = 1.0f;
        public float StructuralStretchVertical = 1.0f;
        public float StructuralShrinkHorizontal = 1.0f;
        public float StructuralStretchHorizontal = 1.0f;
        public float ShearShrink = 1.0f;
        public float ShearStretch = 1.0f;
        public float BendingShrinkVertical = 1.0f;
        public float BendingStretchVertical = 1.0f;
        public float BendingShrinkHorizontal = 1.0f;
        public float BendingStretchHorizontal = 1.0f;

        public bool IsAllStructuralShrinkVertical = false;
        public bool IsAllStructuralStretchVertical = false;
        public bool IsAllStructuralShrinkHorizontal = true;
        public bool IsAllStructuralStretchHorizontal = true;
        public bool IsAllShearShrink = true;
        public bool IsAllShearStretch = true;
        public bool IsAllBendingShrinkVertical = true;
        public bool IsAllBendingStretchVertical = true;
        public bool IsAllBendingShrinkHorizontal = true;
        public bool IsAllBendingStretchHorizontal = true;

        public CurveDto StructuralShrinkVerticalScaleCurve = CurveDto.Constant(1.0f);
        public CurveDto StructuralStretchVerticalScaleCurve = CurveDto.Constant(1.0f);
        public CurveDto StructuralShrinkHorizontalScaleCurve = CurveDto.Constant(1.0f);
        public CurveDto StructuralStretchHorizontalScaleCurve = CurveDto.Constant(1.0f);
        public CurveDto ShearShrinkScaleCurve = CurveDto.Constant(1.0f);
        public CurveDto ShearStretchScaleCurve = CurveDto.Constant(1.0f);
        public CurveDto BendingShrinkVerticalScaleCurve = CurveDto.Constant(1.0f);
        public CurveDto BendingStretchVerticalScaleCurve = CurveDto.Constant(1.0f);
        public CurveDto BendingShrinkHorizontalScaleCurve = CurveDto.Constant(1.0f);
        public CurveDto BendingStretchHorizontalScaleCurve = CurveDto.Constant(1.0f);

        // Collision Flags
        public bool IsCollideStructuralVertical = true;
        public bool IsCollideStructuralHorizontal = true;
        public bool IsCollideShear = true;
        public bool IsEnableSurfaceCollision = true;
        public float CollisionReturnStart = 0.5f;
        public float CollisionReturnSpeed = 0.5f;

        // Angle Lock
        public bool UseLimitAngles = true;
        public int LimitAngle = 115;
        public bool LimitFromRoot = true;
        public CurveDto LimitPowerCurve = CurveDto.Constant(1.0f);

        // Fake Wave
        public bool IsFakeWave = false;
        public float FakeWaveSpeed = 10.0f;
        public float FakeWavePower = 0.02f;
        public CurveDto FakeWavePowerCurve = CurveDto.Linear(0.0f, 1.0f);
        public CurveDto FakeWaveFreqCurve = CurveDto.Linear(0.0f, 2.0f);

        // Collider Bridge
        public ColliderSourceMode ColliderSource = ColliderSourceMode.BodyMesh;
        public bool IncludeCalfColliders = true;
        public bool LowerBodyCollidersOnly = true;
        public bool IncludeHandArmColliders = false;
        public bool IncludeWaistUpperColliders = false;
        public float ColliderRadiusScale = 1.0f;
        public float ColliderRadiusOffset = 0.0f;
        public float ColliderLengthScale = 1.0f;
        public float ThighColliderRadiusScale = 1.0f;
        public float ThighColliderRadiusOffset = 0.0f;
        public float ThighColliderLengthScale = 1.0f;
        public float ButtColliderRadiusScale = 1.0f;
        public float ButtColliderRadiusOffset = 0.0f;
        public float WaistColliderRadiusScale = 1.0f;
        public float WaistColliderRadiusOffset = 0.0f;
        public float WaistColliderLengthScale = 1.0f;
        public float ColliderFriction = 0.12f;
        public SPCRJointDynamicsCollider.ColliderForce SurfaceColliderForce = SPCRJointDynamicsCollider.ColliderForce.Off;
        public bool IncludeFloorCollider = true;
        [XmlArray("ExcludedColliderNames")]
        [XmlArrayItem("Name")]
        public List<string> ExcludedColliderNames = new List<string>();

        // Surface Deform (second-layer mesh correction)
        public bool EnableSurfaceDeform = false;
        public float SurfaceDeformMargin = 0.003f;
        public float SurfaceDeformMaxOffset = 0.035f;
        public int SurfaceDeformSmoothPasses = 3;
        public float SurfaceDeformSmoothStrength = 0.50f;
        public float SurfaceDeformReturnSpeed = 12.0f;
        public bool SurfaceDeformUpdateTangents = false;

        // Skirt Grab (first-layer pin + second-layer vertex pinch)
        // NOTE: Do not initialize this list inline. XmlSerializer appends deserialized
        // items to a non-null collection field, which would duplicate the defaults and
        // make EnsureGrabSlotsNormalized() discard the loaded values. Initialize via
        // EnsureGrabSlotsNormalized() instead.
        [XmlArray("GrabSlots")]
        [XmlArrayItem("GrabSlot")]
        public List<SkirtGrabSlotConfig> GrabSlots;
        public float GrabReleaseHardnessScale = 0.15f;
        public float GrabExcludePushRadius = 0.06f;
        public float GrabMaxVertexOffset = 0.06f;

        [XmlArray("SlotOverrides")]
        [XmlArrayItem("Slot")]
        public List<SkirtSlotOverride> SlotOverrides = new List<SkirtSlotOverride>();

        public static List<SkirtGrabSlotConfig> CreateDefaultGrabSlots()
        {
            var slots = new List<SkirtGrabSlotConfig>(MaxGrabSlots);
            for (int i = 0; i < MaxGrabSlots; i++)
                slots.Add(SkirtGrabSlotConfig.CreateDefault(i));
            return slots;
        }

        public void EnsureGrabSlotsNormalized()
        {
            if (GrabSlots == null) GrabSlots = new List<SkirtGrabSlotConfig>(MaxGrabSlots);
            while (GrabSlots.Count < MaxGrabSlots)
                GrabSlots.Add(SkirtGrabSlotConfig.CreateDefault(GrabSlots.Count));
            while (GrabSlots.Count > MaxGrabSlots)
                GrabSlots.RemoveAt(GrabSlots.Count - 1);
            for (int i = 0; i < GrabSlots.Count; i++)
            {
                if (GrabSlots[i] == null) GrabSlots[i] = SkirtGrabSlotConfig.CreateDefault(i);
                GrabSlots[i].Normalize();
            }
            GrabReleaseHardnessScale = Mathf.Clamp01(GrabReleaseHardnessScale);
            GrabExcludePushRadius = Mathf.Clamp(GrabExcludePushRadius, 0f, 0.30f);
            GrabMaxVertexOffset = Mathf.Clamp(GrabMaxVertexOffset, 0.005f, 0.20f);
        }

        public SkirtSlotOverride FindSlotOverride(string slotKey)
        {
            if (string.IsNullOrEmpty(slotKey) || SlotOverrides == null) return null;
            for (int i = 0; i < SlotOverrides.Count; i++)
            {
                if (SlotOverrides[i] != null && string.Equals(SlotOverrides[i].SlotKey, slotKey, StringComparison.Ordinal))
                    return SlotOverrides[i];
            }
            return null;
        }

        public SkirtSlotOverride GetOrCreateSlotOverride(string slotKey)
        {
            if (string.IsNullOrEmpty(slotKey)) return null;
            if (SlotOverrides == null) SlotOverrides = new List<SkirtSlotOverride>();
            for (int i = 0; i < SlotOverrides.Count; i++)
            {
                var ov = SlotOverrides[i];
                if (ov != null && ov.CustomPhysics != null)
                {
                    ov.CustomPhysics.SlotOverrides = null;
                    ov.CustomPhysics.EnsureNonNullFields();
                }
            }
            var existing = FindSlotOverride(slotKey);
            if (existing != null) return existing;
            var created = new SkirtSlotOverride { SlotKey = slotKey };
            SlotOverrides.Add(created);
            return created;
        }

        public SkirtSlotMode GetSlotMode(string slotKey)
        {
            return GetSlotMode(slotKey, SkirtSlotMode.Shared);
        }

        /// <summary>SlotOverrides にエントリがあればその Mode、無ければ defaultMode を返す。</summary>
        public SkirtSlotMode GetSlotMode(string slotKey, SkirtSlotMode defaultMode)
        {
            var ov = FindSlotOverride(slotKey);
            return ov != null ? ov.Mode : defaultMode;
        }

        public string GetSlotPresetName(string slotKey)
        {
            var ov = FindSlotOverride(slotKey);
            if (ov != null && !string.IsNullOrEmpty(ov.PresetName))
                return ov.PresetName;
            return PresetName;
        }

        public int GetSlotMaxDepth(string slotKey)
        {
            return FindSlotOverride(slotKey)?.MaxDepth ?? 0;
        }

        public SPCRSkirtConfig ClonePhysicsSnapshot()
        {
            var prevOverrides = SlotOverrides;
            SlotOverrides = null;
            try
            {
                var snap = Clone();
                snap.SchemaVersion = CurrentSchemaVersion;
                snap.SlotOverrides = null;
                return snap;
            }
            finally
            {
                SlotOverrides = prevOverrides;
            }
        }

#if !SPCRSKIRT_OFFLINE_TEST
        public SPCRSkirtConfig GetOrCreateEditablePhysics(string slotKey)
        {
            return GetOrCreateEditablePhysics(slotKey, SkirtSlotMode.Shared);
        }

        /// <summary>
        /// 読み取り専用表示用。CustomPhysics の実体が無ければプリセットまたはキャラ共通を返す（実体は生成しない）。
        /// </summary>
        public SPCRSkirtConfig GetEditablePhysicsReadOnly(string slotKey, SkirtSlotMode defaultMode)
        {
            if (string.IsNullOrEmpty(slotKey)) return this;
            var ov = FindSlotOverride(slotKey);
            SkirtSlotMode mode = ov != null ? ov.Mode : defaultMode;
            if (mode == SkirtSlotMode.Shared) return this;
            if (mode == SkirtSlotMode.Exclude) return null;
            if (ov != null && ov.CustomPhysics != null) return ov.CustomPhysics;
            var preset = (ov != null && !string.IsNullOrEmpty(ov.PresetName)) ? PresetManager.LoadPreset(ov.PresetName) : null;
            return preset ?? this;
        }

        /// <summary>
        /// ユーザーが実際に物理値を編集する瞬間にだけ呼ぶこと。Custom(Detach) の CustomPhysics スナップショットを遅延生成する。
        /// </summary>
        public SPCRSkirtConfig GetOrCreateEditablePhysics(string slotKey, SkirtSlotMode defaultMode)
        {
            if (string.IsNullOrEmpty(slotKey)) return this;
            var ov = FindSlotOverride(slotKey);
            SkirtSlotMode mode = ov != null ? ov.Mode : defaultMode;
            if (mode == SkirtSlotMode.Shared) return this;
            if (mode == SkirtSlotMode.Exclude) return null;
            if (ov == null)
            {
                ov = GetOrCreateSlotOverride(slotKey);
                ov.Mode = mode;
            }

            if (ov.CustomPhysics == null)
            {
                var preset = !string.IsNullOrEmpty(ov.PresetName) ? PresetManager.LoadPreset(ov.PresetName) : null;
                ov.CustomPhysics = (preset ?? this).ClonePhysicsSnapshot();
            }
            ov.CustomPhysics.SlotOverrides = null;
            ov.CustomPhysics.EnsureNonNullFields();
            return ov.CustomPhysics;
        }
#endif

        public void CopyPhysicsFrom(SPCRSkirtConfig src)
        {
            if (src == null) return;
            PresetName = src.PresetName;

            SubSteps = src.SubSteps;
            Relaxation = src.Relaxation;
            StabilizationFrameRate = src.StabilizationFrameRate;
            MaxLoopCount = src.MaxLoopCount;
            MaxDeltaTime = src.MaxDeltaTime;
            BlendRatio = src.BlendRatio;
            RootSlideLimit = src.RootSlideLimit;
            RootRotateLimit = src.RootRotateLimit;
            ConstraintShrinkLimit = src.ConstraintShrinkLimit;
            PointRadius = src.PointRadius;
            ResetDelaySeconds = src.ResetDelaySeconds;

            AutoSettleOnInit = src.AutoSettleOnInit;
            AutoSettleOnPoseSnap = src.AutoSettleOnPoseSnap;
            SettleSteps = src.SettleSteps;
            SettleFlareAngleDeg = src.SettleFlareAngleDeg;
            SettleDamping = src.SettleDamping;
            PoseSnapRootDistance = src.PoseSnapRootDistance;
            PoseSnapRootAngleDeg = src.PoseSnapRootAngleDeg;
            PoseSnapColliderAngleDeg = src.PoseSnapColliderAngleDeg;

            Gravity = src.Gravity != null ? new Vector3Dto(src.Gravity.X, src.Gravity.Y, src.Gravity.Z) : new Vector3Dto(0f, -9.8f, 0f);
            WindForce = src.WindForce != null ? new Vector3Dto(src.WindForce.X, src.WindForce.Y, src.WindForce.Z) : new Vector3Dto(0f, 0f, 0f);
            EnableWindForcePowerToAnimationBlendRatio = src.EnableWindForcePowerToAnimationBlendRatio;
            WindForcePowerToAnimationBlendRatioCurve = src.WindForcePowerToAnimationBlendRatioCurve?.Clone() ?? CurveDto.Constant(0f);

            MassScaleCurve = src.MassScaleCurve?.Clone() ?? CurveDto.Constant(1f);
            GravityScaleCurve = src.GravityScaleCurve?.Clone() ?? CurveDto.Constant(1f);
            WindForceScaleCurve = src.WindForceScaleCurve?.Clone() ?? CurveDto.Constant(1f);
            ResistanceCurve = src.ResistanceCurve?.Clone() ?? CurveDto.Linear(1f, 5f);
            HardnessCurve = src.HardnessCurve?.Clone() ?? CurveDto.Linear(3f, 0.15f);
            FrictionCurve = src.FrictionCurve?.Clone() ?? CurveDto.Constant(0.7f);
            SliderJointLengthCurve = src.SliderJointLengthCurve?.Clone() ?? CurveDto.Constant(0f);

            LoopMode = src.LoopMode;
            IsComputeStructuralVertical = src.IsComputeStructuralVertical;
            IsComputeStructuralHorizontal = src.IsComputeStructuralHorizontal;
            IsComputeShear = src.IsComputeShear;
            RingAntiTwist = src.RingAntiTwist;
            IsComputeBendingVertical = src.IsComputeBendingVertical;
            IsComputeBendingHorizontal = src.IsComputeBendingHorizontal;

            AllShrink = src.AllShrink;
            AllStretch = src.AllStretch;
            AllShrinkScaleCurve = src.AllShrinkScaleCurve?.Clone() ?? CurveDto.Linear(0.8f, 0.7f);
            AllStretchScaleCurve = src.AllStretchScaleCurve?.Clone() ?? CurveDto.Linear(0.8f, 0.7f);

            StructuralShrinkVertical = src.StructuralShrinkVertical;
            StructuralStretchVertical = src.StructuralStretchVertical;
            StructuralShrinkHorizontal = src.StructuralShrinkHorizontal;
            StructuralStretchHorizontal = src.StructuralStretchHorizontal;
            ShearShrink = src.ShearShrink;
            ShearStretch = src.ShearStretch;
            BendingShrinkVertical = src.BendingShrinkVertical;
            BendingStretchVertical = src.BendingStretchVertical;
            BendingShrinkHorizontal = src.BendingShrinkHorizontal;
            BendingStretchHorizontal = src.BendingStretchHorizontal;

            IsAllStructuralShrinkVertical = src.IsAllStructuralShrinkVertical;
            IsAllStructuralStretchVertical = src.IsAllStructuralStretchVertical;
            IsAllStructuralShrinkHorizontal = src.IsAllStructuralShrinkHorizontal;
            IsAllStructuralStretchHorizontal = src.IsAllStructuralStretchHorizontal;
            IsAllShearShrink = src.IsAllShearShrink;
            IsAllShearStretch = src.IsAllShearStretch;
            IsAllBendingShrinkVertical = src.IsAllBendingShrinkVertical;
            IsAllBendingStretchVertical = src.IsAllBendingStretchVertical;
            IsAllBendingShrinkHorizontal = src.IsAllBendingShrinkHorizontal;
            IsAllBendingStretchHorizontal = src.IsAllBendingStretchHorizontal;

            StructuralShrinkVerticalScaleCurve = src.StructuralShrinkVerticalScaleCurve?.Clone() ?? CurveDto.Constant(1f);
            StructuralStretchVerticalScaleCurve = src.StructuralStretchVerticalScaleCurve?.Clone() ?? CurveDto.Constant(1f);
            StructuralShrinkHorizontalScaleCurve = src.StructuralShrinkHorizontalScaleCurve?.Clone() ?? CurveDto.Constant(1f);
            StructuralStretchHorizontalScaleCurve = src.StructuralStretchHorizontalScaleCurve?.Clone() ?? CurveDto.Constant(1f);
            ShearShrinkScaleCurve = src.ShearShrinkScaleCurve?.Clone() ?? CurveDto.Constant(1f);
            ShearStretchScaleCurve = src.ShearStretchScaleCurve?.Clone() ?? CurveDto.Constant(1f);
            BendingShrinkVerticalScaleCurve = src.BendingShrinkVerticalScaleCurve?.Clone() ?? CurveDto.Constant(1f);
            BendingStretchVerticalScaleCurve = src.BendingStretchVerticalScaleCurve?.Clone() ?? CurveDto.Constant(1f);
            BendingShrinkHorizontalScaleCurve = src.BendingShrinkHorizontalScaleCurve?.Clone() ?? CurveDto.Constant(1f);
            BendingStretchHorizontalScaleCurve = src.BendingStretchHorizontalScaleCurve?.Clone() ?? CurveDto.Constant(1f);

            IsCollideStructuralVertical = src.IsCollideStructuralVertical;
            IsCollideStructuralHorizontal = src.IsCollideStructuralHorizontal;
            IsCollideShear = src.IsCollideShear;
            IsEnableSurfaceCollision = src.IsEnableSurfaceCollision;
            CollisionReturnStart = src.CollisionReturnStart;
            CollisionReturnSpeed = src.CollisionReturnSpeed;

            UseLimitAngles = src.UseLimitAngles;
            LimitAngle = src.LimitAngle;
            LimitFromRoot = src.LimitFromRoot;
            LimitPowerCurve = src.LimitPowerCurve?.Clone() ?? CurveDto.Constant(1f);

            IsFakeWave = src.IsFakeWave;
            FakeWaveSpeed = src.FakeWaveSpeed;
            FakeWavePower = src.FakeWavePower;
            FakeWavePowerCurve = src.FakeWavePowerCurve?.Clone() ?? CurveDto.Linear(0f, 1f);
            FakeWaveFreqCurve = src.FakeWaveFreqCurve?.Clone() ?? CurveDto.Linear(0f, 2f);
        }

        public void CopyCharacterGlobalFrom(SPCRSkirtConfig src)
        {
            if (src == null) return;
            ColliderSource = src.ColliderSource;
            IncludeCalfColliders = src.IncludeCalfColliders;
            LowerBodyCollidersOnly = src.LowerBodyCollidersOnly;
            IncludeHandArmColliders = src.IncludeHandArmColliders;
            IncludeWaistUpperColliders = src.IncludeWaistUpperColliders;
            ColliderRadiusScale = src.ColliderRadiusScale;
            ColliderRadiusOffset = src.ColliderRadiusOffset;
            ColliderLengthScale = src.ColliderLengthScale;
            ThighColliderRadiusScale = src.ThighColliderRadiusScale;
            ThighColliderRadiusOffset = src.ThighColliderRadiusOffset;
            ThighColliderLengthScale = src.ThighColliderLengthScale;
            ButtColliderRadiusScale = src.ButtColliderRadiusScale;
            ButtColliderRadiusOffset = src.ButtColliderRadiusOffset;
            WaistColliderRadiusScale = src.WaistColliderRadiusScale;
            WaistColliderRadiusOffset = src.WaistColliderRadiusOffset;
            WaistColliderLengthScale = src.WaistColliderLengthScale;
            ColliderFriction = src.ColliderFriction;
            SurfaceColliderForce = src.SurfaceColliderForce;
            IncludeFloorCollider = src.IncludeFloorCollider;
            ExcludedColliderNames = src.ExcludedColliderNames != null
                ? new List<string>(src.ExcludedColliderNames)
                : new List<string>();
            AutoTrimUnweightedTail = src.AutoTrimUnweightedTail;
            AutoTrackParentBoneEdits = src.AutoTrackParentBoneEdits;
            UseExactCaptureStep = src.UseExactCaptureStep;
            IncludeTopClothes = src.IncludeTopClothes;
            IncludeBotClothes = src.IncludeBotClothes;
            IncludeAccessorySkirts = src.IncludeAccessorySkirts;
            EnableModHeuristic = src.EnableModHeuristic;
            ModMinRadialChains = src.ModMinRadialChains;
            ExcludedBoneKeywords = src.ExcludedBoneKeywords != null
                ? new List<string>(src.ExcludedBoneKeywords)
                : new List<string>();

            EnableSurfaceDeform = src.EnableSurfaceDeform;
            SurfaceDeformMargin = src.SurfaceDeformMargin;
            SurfaceDeformMaxOffset = src.SurfaceDeformMaxOffset;
            SurfaceDeformSmoothPasses = src.SurfaceDeformSmoothPasses;
            SurfaceDeformSmoothStrength = src.SurfaceDeformSmoothStrength;
            SurfaceDeformReturnSpeed = src.SurfaceDeformReturnSpeed;
            SurfaceDeformUpdateTangents = src.SurfaceDeformUpdateTangents;

            GrabSlots = CloneGrabSlots(src.GrabSlots);
            GrabReleaseHardnessScale = src.GrabReleaseHardnessScale;
            GrabExcludePushRadius = src.GrabExcludePushRadius;
            GrabMaxVertexOffset = src.GrabMaxVertexOffset;
        }

        private static List<SkirtGrabSlotConfig> CloneGrabSlots(List<SkirtGrabSlotConfig> src)
        {
            var slots = CreateDefaultGrabSlots();
            if (src == null) return slots;
            for (int i = 0; i < slots.Count; i++)
            {
                if (i < src.Count && src[i] != null)
                    slots[i] = src[i].Clone();
            }
            return slots;
        }

        private static readonly XmlSerializer Serializer = new XmlSerializer(typeof(SPCRSkirtConfig));

        public bool ResolveIsLoop(bool autoDetectedLoop)
        {
            switch (LoopMode)
            {
                case SkirtLoopMode.ForceLoop: return true;
                case SkirtLoopMode.ForceOpen: return false;
                default: return autoDetectedLoop;
            }
        }

#if !SPCRSKIRT_OFFLINE_TEST
        public void ApplyTo(SPCRJointDynamicsController ctrl, bool resolvedLoop)
        {
            if (ctrl == null) return;

            ctrl._SubSteps = Mathf.Max(1, SubSteps);
            ctrl._Relaxation = Mathf.Max(1, Relaxation);
            ctrl._StabilizationFrameRate = Mathf.Max(15, StabilizationFrameRate);
            ctrl._MaxLoopCount = Mathf.Max(1, MaxLoopCount);
            ctrl._MaxDeltaTime = Mathf.Max(0.01f, MaxDeltaTime);
            ctrl._UseExactCaptureStep = UseExactCaptureStep;
            ctrl._BlendRatio = Mathf.Clamp01(BlendRatio);
            ctrl._RootSlideLimit = RootSlideLimit;
            ctrl._RootRotateLimit = RootRotateLimit;
            ctrl._ConstraintShrinkLimit = ConstraintShrinkLimit;
            ctrl._ResetDelaySeconds = Mathf.Max(0f, ResetDelaySeconds);
            ctrl._AutoSettleOnInit = AutoSettleOnInit;
            ctrl._AutoSettleOnPoseSnap = AutoSettleOnPoseSnap;
            ctrl._SettleSteps = Mathf.Clamp(SettleSteps, 1, 60);
            ctrl._SettleFlareAngleDeg = Mathf.Clamp(SettleFlareAngleDeg, 0f, 45f);
            ctrl._SettleDamping = Mathf.Clamp(SettleDamping, 0.3f, 0.98f);
            ctrl._PoseSnapRootDistance = Mathf.Max(0f, PoseSnapRootDistance);
            ctrl._PoseSnapRootAngleDeg = Mathf.Max(0f, PoseSnapRootAngleDeg);
            ctrl._PoseSnapColliderAngleDeg = Mathf.Max(0f, PoseSnapColliderAngleDeg);

            ctrl._Gravity = Gravity != null ? Gravity.ToVector3() : new Vector3(0f, -9.8f, 0f);
            ctrl._WindForce = WindForce != null ? WindForce.ToVector3() : Vector3.zero;
            ctrl._EnableWindForcePowerToAnimationBlendRatio = EnableWindForcePowerToAnimationBlendRatio;
            ctrl._WindForcePowerToAnimationBlendRatioCurve = (WindForcePowerToAnimationBlendRatioCurve ?? CurveDto.Constant(0f)).ToAnimationCurve();

            ctrl._MassScaleCurve = (MassScaleCurve ?? CurveDto.Constant(1f)).ToAnimationCurve();
            ctrl._GravityScaleCurve = (GravityScaleCurve ?? CurveDto.Constant(1f)).ToAnimationCurve();
            ctrl._WindForceScaleCurve = (WindForceScaleCurve ?? CurveDto.Constant(1f)).ToAnimationCurve();
            ctrl._ResistanceCurve = (ResistanceCurve ?? CurveDto.Linear(1f, 5f)).ToAnimationCurve();
            ctrl._HardnessCurve = (HardnessCurve ?? CurveDto.Linear(5f, 0.1f)).ToAnimationCurve();
            ctrl._FrictionCurve = (FrictionCurve ?? CurveDto.Constant(0.7f)).ToAnimationCurve();
            ctrl._SliderJointLengthCurve = (SliderJointLengthCurve ?? CurveDto.Constant(0f)).ToAnimationCurve();

            ctrl._IsLoopRootPoints = resolvedLoop;
            ctrl._IsComputeStructuralVertical = IsComputeStructuralVertical;
            ctrl._IsComputeStructuralHorizontal = IsComputeStructuralHorizontal;
            ctrl._IsComputeShear = IsComputeShear;
            ctrl._RingAntiTwist = Mathf.Clamp01(RingAntiTwist);
            ctrl._IsComputeBendingVertical = IsComputeBendingVertical;
            ctrl._IsComputeBendingHorizontal = IsComputeBendingHorizontal;

            ctrl._AllShrink = AllShrink;
            ctrl._AllStretch = AllStretch;
            ctrl._AllShrinkScaleCurve = (AllShrinkScaleCurve ?? CurveDto.Linear(0.8f, 0.7f)).ToAnimationCurve();
            ctrl._AllStretchScaleCurve = (AllStretchScaleCurve ?? CurveDto.Linear(0.8f, 0.7f)).ToAnimationCurve();

            ctrl._StructuralShrinkVertical = StructuralShrinkVertical;
            ctrl._StructuralStretchVertical = StructuralStretchVertical;
            ctrl._StructuralShrinkHorizontal = StructuralShrinkHorizontal;
            ctrl._StructuralStretchHorizontal = StructuralStretchHorizontal;
            ctrl._ShearShrink = ShearShrink;
            ctrl._ShearStretch = ShearStretch;
            ctrl._BendingShrinkVertical = BendingShrinkVertical;
            ctrl._BendingStretchVertical = BendingStretchVertical;
            ctrl._BendingShrinkHorizontal = BendingShrinkHorizontal;
            ctrl._BendingStretchHorizontal = BendingStretchHorizontal;

            ctrl._IsAllStructuralShrinkVertical = IsAllStructuralShrinkVertical;
            ctrl._IsAllStructuralStretchVertical = IsAllStructuralStretchVertical;
            ctrl._IsAllStructuralShrinkHorizontal = IsAllStructuralShrinkHorizontal;
            ctrl._IsAllStructuralStretchHorizontal = IsAllStructuralStretchHorizontal;
            ctrl._IsAllShearShrink = IsAllShearShrink;
            ctrl._IsAllShearStretch = IsAllShearStretch;
            ctrl._IsAllBendingShrinkVertical = IsAllBendingShrinkVertical;
            ctrl._IsAllBendingStretchVertical = IsAllBendingStretchVertical;
            ctrl._IsAllBendingShrinkHorizontal = IsAllBendingShrinkHorizontal;
            ctrl._IsAllBendingStretchHorizontal = IsAllBendingStretchHorizontal;

            ctrl._StructuralShrinkVerticalScaleCurve = (StructuralShrinkVerticalScaleCurve ?? CurveDto.Constant(1f)).ToAnimationCurve();
            ctrl._StructuralStretchVerticalScaleCurve = (StructuralStretchVerticalScaleCurve ?? CurveDto.Constant(1f)).ToAnimationCurve();
            ctrl._StructuralShrinkHorizontalScaleCurve = (StructuralShrinkHorizontalScaleCurve ?? CurveDto.Constant(1f)).ToAnimationCurve();
            ctrl._StructuralStretchHorizontalScaleCurve = (StructuralStretchHorizontalScaleCurve ?? CurveDto.Constant(1f)).ToAnimationCurve();
            ctrl._ShearShrinkScaleCurve = (ShearShrinkScaleCurve ?? CurveDto.Constant(1f)).ToAnimationCurve();
            ctrl._ShearStretchScaleCurve = (ShearStretchScaleCurve ?? CurveDto.Constant(1f)).ToAnimationCurve();
            ctrl._BendingShrinkVerticalScaleCurve = (BendingShrinkVerticalScaleCurve ?? CurveDto.Constant(1f)).ToAnimationCurve();
            ctrl._BendingStretchVerticalScaleCurve = (BendingStretchVerticalScaleCurve ?? CurveDto.Constant(1f)).ToAnimationCurve();
            ctrl._BendingShrinkHorizontalScaleCurve = (BendingShrinkHorizontalScaleCurve ?? CurveDto.Constant(1f)).ToAnimationCurve();
            ctrl._BendingStretchHorizontalScaleCurve = (BendingStretchHorizontalScaleCurve ?? CurveDto.Constant(1f)).ToAnimationCurve();

            ctrl._IsCollideStructuralVertical = IsCollideStructuralVertical;
            ctrl._IsCollideStructuralHorizontal = IsCollideStructuralHorizontal;
            ctrl._IsCollideShear = IsCollideShear;
            ctrl._IsEnableSurfaceCollision = IsEnableSurfaceCollision;
            ctrl._CollisionReturn_Start = CollisionReturnStart;
            ctrl._CollisionReturn_Speed = CollisionReturnSpeed;

            ctrl._UseLimitAngles = UseLimitAngles;
            ctrl._LimitAngle = LimitAngle;
            ctrl._LimitFromRoot = LimitFromRoot;
            ctrl._LimitPowerCurve = (LimitPowerCurve ?? CurveDto.Constant(1f)).ToAnimationCurve();

            ctrl._IsFakeWave = IsFakeWave;
            ctrl._FakeWaveSpeed = FakeWaveSpeed;
            ctrl._FakeWavePower = FakeWavePower;
            ctrl._FakeWavePowerCurve = (FakeWavePowerCurve ?? CurveDto.Linear(0f, 1f)).ToAnimationCurve();
            ctrl._FakeWaveFreqCurve = (FakeWaveFreqCurve ?? CurveDto.Linear(0f, 2f)).ToAnimationCurve();

            if (ctrl.PointTbl != null)
            {
                for (int i = 0; i < ctrl.PointTbl.Length; i++)
                {
                    if (ctrl.PointTbl[i] != null)
                    {
                        ctrl.PointTbl[i]._PointRadius = Mathf.Max(0f, PointRadius);
                    }
                }
            }
        }
#endif

        public string ToXml()
        {
            EnsureGrabSlotsNormalized();

            var settings = new XmlWriterSettings
            {
                Indent = true,
                IndentChars = "  ",
                Encoding = new UTF8Encoding(false),
                OmitXmlDeclaration = false
            };

            using (var ms = new MemoryStream())
            {
                using (var xw = XmlWriter.Create(ms, settings))
                {
                    Serializer.Serialize(xw, this);
                }
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public static SPCRSkirtConfig FromXml(string xml)
        {
            if (string.IsNullOrEmpty(xml)) return null;
            using (var sr = new StringReader(xml))
            {
                var cfg = Serializer.Deserialize(sr) as SPCRSkirtConfig;
                cfg?.EnsureNonNullFields();
                return cfg;
            }
        }

        public void EnsureNonNullFields()
        {
            if (ExcludedBoneKeywords == null) ExcludedBoneKeywords = new List<string>();
            if (ExcludedColliderNames == null) ExcludedColliderNames = new List<string>();
            if (SlotOverrides == null) SlotOverrides = new List<SkirtSlotOverride>();
            EnsureGrabSlotsNormalized();
            for (int i = 0; i < SlotOverrides.Count; i++)
            {
                var ov = SlotOverrides[i];
                if (ov != null && ov.CustomPhysics != null)
                {
                    ov.CustomPhysics.SlotOverrides = null;
                    ov.CustomPhysics.EnsureNonNullFields();
                }
            }
            DeduplicateIgnoreCase(ExcludedBoneKeywords);
            DeduplicateIgnoreCase(ExcludedColliderNames);
            if (Gravity == null) Gravity = new Vector3Dto(0f, -9.8f, 0f);
            if (WindForce == null) WindForce = new Vector3Dto(0f, 0f, 0f);
            if (WindForcePowerToAnimationBlendRatioCurve == null) WindForcePowerToAnimationBlendRatioCurve = CurveDto.Constant(0f);
            if (MassScaleCurve == null) MassScaleCurve = CurveDto.Constant(1f);
            if (GravityScaleCurve == null) GravityScaleCurve = CurveDto.Constant(1f);
            if (WindForceScaleCurve == null) WindForceScaleCurve = CurveDto.Constant(1f);
            if (ResistanceCurve == null) ResistanceCurve = CurveDto.Linear(1f, 5f);
            if (HardnessCurve == null) HardnessCurve = CurveDto.Linear(5f, 0.1f);
            if (FrictionCurve == null) FrictionCurve = CurveDto.Constant(0.7f);
            if (SliderJointLengthCurve == null) SliderJointLengthCurve = CurveDto.Constant(0f);
            if (AllShrinkScaleCurve == null) AllShrinkScaleCurve = CurveDto.Linear(0.8f, 0.7f);
            if (AllStretchScaleCurve == null) AllStretchScaleCurve = CurveDto.Linear(0.8f, 0.7f);
            if (StructuralShrinkVerticalScaleCurve == null) StructuralShrinkVerticalScaleCurve = CurveDto.Constant(1f);
            if (StructuralStretchVerticalScaleCurve == null) StructuralStretchVerticalScaleCurve = CurveDto.Constant(1f);
            if (StructuralShrinkHorizontalScaleCurve == null) StructuralShrinkHorizontalScaleCurve = CurveDto.Constant(1f);
            if (StructuralStretchHorizontalScaleCurve == null) StructuralStretchHorizontalScaleCurve = CurveDto.Constant(1f);
            if (ShearShrinkScaleCurve == null) ShearShrinkScaleCurve = CurveDto.Constant(1f);
            if (ShearStretchScaleCurve == null) ShearStretchScaleCurve = CurveDto.Constant(1f);
            if (BendingShrinkVerticalScaleCurve == null) BendingShrinkVerticalScaleCurve = CurveDto.Constant(1f);
            if (BendingStretchVerticalScaleCurve == null) BendingStretchVerticalScaleCurve = CurveDto.Constant(1f);
            if (BendingShrinkHorizontalScaleCurve == null) BendingShrinkHorizontalScaleCurve = CurveDto.Constant(1f);
            if (BendingStretchHorizontalScaleCurve == null) BendingStretchHorizontalScaleCurve = CurveDto.Constant(1f);
            if (LimitPowerCurve == null) LimitPowerCurve = CurveDto.Constant(1f);
            if (FakeWavePowerCurve == null) FakeWavePowerCurve = CurveDto.Linear(0f, 1f);
            if (FakeWaveFreqCurve == null) FakeWaveFreqCurve = CurveDto.Linear(0f, 2f);

            SurfaceDeformMargin = Mathf.Clamp(SurfaceDeformMargin, 0f, 0.015f);
            SurfaceDeformMaxOffset = Mathf.Clamp(SurfaceDeformMaxOffset, 0.005f, 0.08f);
            SurfaceDeformSmoothPasses = Mathf.Clamp(SurfaceDeformSmoothPasses, 1, 6);
            SurfaceDeformSmoothStrength = Mathf.Clamp01(SurfaceDeformSmoothStrength);
            SurfaceDeformReturnSpeed = Mathf.Clamp(SurfaceDeformReturnSpeed, 2f, 30f);
        }

        private static void DeduplicateIgnoreCase(List<string> items)
        {
            if (items == null || items.Count <= 1) return;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < items.Count;)
            {
                string s = items[i];
                if (CompatString.IsNullOrWhiteSpace(s) || !seen.Add(s))
                {
                    items.RemoveAt(i);
                }
                else
                {
                    i++;
                }
            }
        }

        public SPCRSkirtConfig Clone()
        {
            return FromXml(ToXml()) ?? new SPCRSkirtConfig();
        }
    }
}
