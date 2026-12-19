using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Serialization;
using SPCR;
using SPCRSkirt.Compat;
using SPCRSkirt.Core;
using UnityEngine;

namespace SPCRSkirt.Config
{
    public enum SkirtLoopMode
    {
        Auto,
        ForceLoop,
        ForceOpen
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

    /// <summary>グループ内インスタンスの物理実行順。</summary>
    public enum SkirtExecutionOrder
    {
        Default = 0,
        AfterDefault = 1
    }

    /// <summary>物理グループの安定識別子（既定 "skirt"）。</summary>
    public static class PhysicsGroupIds
    {
        public const string Default = "skirt";
    }

    [Serializable]
    public class GrabInstanceAnchor
    {
        public string SlotKey = string.Empty;
        public int ChainIndex = -1;
        public float DepthRatio = 0.85f;

        public GrabInstanceAnchor Clone()
        {
            return new GrabInstanceAnchor
            {
                SlotKey = SlotKey ?? string.Empty,
                ChainIndex = ChainIndex,
                DepthRatio = DepthRatio
            };
        }
    }

    [Serializable]
    public class SkirtGrabSlotConfig
    {
        public bool Enabled = false;
        public SkirtGrabTargetType TargetType = SkirtGrabTargetType.None;
        public int TargetObjectKey = -1;
        public string TargetSubPath = string.Empty;

        /// <summary>
        /// Grab 対象グループの安定識別子。空文字 "" = Auto（AllowGrab == true の全グループから探索）。
        /// Auto 解決結果はこのフィールドへ書き戻さず、ランタイム volatile 配列でのみ保持する。
        /// </summary>
        public string TargetGroupId = string.Empty;

        public int ChainIndex = -1;
        /// <summary>Pick 実行時の代表チェーン index（Pick 基準値）。</summary>
        public int PickChainIndex = -1;
        /// <summary>Pick 実行時の代表深度比（Pick 基準値）。</summary>
        public float PickDepthRatio = 0.85f;
        public float DepthRatio = 0.85f;
        public float Weight = 1.00f;
        public Vector3Dto LocalOffset = new Vector3Dto(0f, 0f, 0f);
        public float PinchSharpness = 0.70f;

        // NOTE: Do not initialize this list inline. XmlSerializer appends deserialized
        // items to a non-null collection field, which would duplicate the defaults.
        // Build it lazily in Normalize() instead.
        [XmlArray("Anchors")]
        [XmlArrayItem("Anchor")]
        public List<GrabInstanceAnchor> Anchors;

        public static SkirtGrabTargetType GetDefaultTargetType(int slotIndex)
        {
            return slotIndex == 0 ? SkirtGrabTargetType.SelfLeftHand
                : slotIndex == 1 ? SkirtGrabTargetType.SelfRightHand
                : SkirtGrabTargetType.None;
        }

        public static SkirtGrabSlotConfig CreateDefault(int slotIndex)
        {
            return new SkirtGrabSlotConfig
            {
                TargetType = GetDefaultTargetType(slotIndex)
            };
        }

        public bool HasConfiguredState(int slotIndex)
        {
            var defaultTarget = GetDefaultTargetType(slotIndex);
            return Enabled
                || (TargetType != SkirtGrabTargetType.None && TargetType != defaultTarget)
                || ChainIndex >= 0
                || !string.IsNullOrEmpty(TargetGroupId)
                || (Anchors != null && Anchors.Count > 0);
        }

        public SkirtGrabSlotConfig Clone()
        {
            return new SkirtGrabSlotConfig
            {
                Enabled = Enabled,
                TargetType = TargetType,
                TargetObjectKey = TargetObjectKey,
                TargetSubPath = TargetSubPath ?? string.Empty,
                TargetGroupId = TargetGroupId ?? string.Empty,
                ChainIndex = ChainIndex,
                PickChainIndex = PickChainIndex,
                PickDepthRatio = PickDepthRatio,
                DepthRatio = DepthRatio,
                Weight = Weight,
                LocalOffset = LocalOffset != null ? LocalOffset.Clone() : new Vector3Dto(0f, 0f, 0f),
                PinchSharpness = PinchSharpness,
                Anchors = CloneAnchors(Anchors)
            };
        }

        private static List<GrabInstanceAnchor> CloneAnchors(List<GrabInstanceAnchor> src)
        {
            var list = new List<GrabInstanceAnchor>();
            if (src == null) return list;
            for (int i = 0; i < src.Count; i++)
            {
                if (src[i] != null) list.Add(src[i].Clone());
            }
            return list;
        }

        public void Normalize()
        {
            // enum 定義外の保存値（破損／将来 XML）は None へフォールバック。
            if (TargetType < SkirtGrabTargetType.None || TargetType > SkirtGrabTargetType.StudioItem)
            {
                TargetType = SkirtGrabTargetType.None;
            }

            if (TargetSubPath == null) TargetSubPath = string.Empty;
            if (TargetGroupId == null) TargetGroupId = string.Empty;

            // 外部ターゲット（他キャラ手・Studio アイテム/FK）でないスロットはシーン参照 ID /
            // FK サブパスを使わない。XML へ旧シーン ID が残らないよう正規化する。
            if (!SPCRSkirtConfig.IsExternalGrabTargetType(TargetType))
            {
                TargetObjectKey = -1;
                TargetSubPath = string.Empty;
            }
            ChainIndex = Mathf.Clamp(ChainIndex, -1, 63);
            PickChainIndex = Mathf.Clamp(PickChainIndex, -1, 63);
            PickDepthRatio = Mathf.Clamp(PickDepthRatio, 0.00f, 1.00f);
            DepthRatio = Mathf.Clamp(DepthRatio, 0.00f, 1.00f);
            Weight = Mathf.Clamp01(Weight);
            PinchSharpness = Mathf.Clamp01(PinchSharpness);
            if (LocalOffset == null) LocalOffset = new Vector3Dto(0f, 0f, 0f);
            LocalOffset.X = Mathf.Clamp(LocalOffset.X, -0.30f, 0.30f);
            LocalOffset.Y = Mathf.Clamp(LocalOffset.Y, -0.30f, 0.30f);
            LocalOffset.Z = Mathf.Clamp(LocalOffset.Z, -0.30f, 0.30f);
            if (Anchors == null) Anchors = new List<GrabInstanceAnchor>();
            else
            {
                for (int i = Anchors.Count - 1; i >= 0; i--)
                {
                    if (Anchors[i] == null) Anchors.RemoveAt(i);
                    else
                    {
                        if (Anchors[i].SlotKey == null) Anchors[i].SlotKey = string.Empty;
                        Anchors[i].ChainIndex = Mathf.Clamp(Anchors[i].ChainIndex, -1, 63);
                        Anchors[i].DepthRatio = Mathf.Clamp(Anchors[i].DepthRatio, 0.00f, 1.00f);
                    }
                }
            }
        }
    }

    /// <summary>
    /// ユーザー管理の物理グループ（統合単位）。未所属スロットは OFF として扱われる。
    /// </summary>
    [Serializable]
    public class PhysicsGroupConfig
    {
        public string GroupId = PhysicsGroupIds.Default;
        public string DisplayName = string.Empty;
        public string PresetName = string.Empty;

        /// <summary>
        /// 遅延生成のグループ固有物理スナップショット。null の間は <see cref="PresetName"/> か
        /// キャラ共通物理を参照し、ユーザーが実編集した瞬間のみ生成する。
        /// </summary>
        public SPCRSkirtConfig CustomPhysics = null;

        public bool AllowGrab = false;
        public bool EnableSurfaceDeform = false;
        public BodyColliderPartMask ColliderMask = BodyColliderPartMask.None;
        public bool UseHandArmOuterPusher = true;
        public float MovableLimitRadius = -1f;
        public int ExecutionOrder = 0;
        public float WeightCleanupStrength = 0.0f;

        public PhysicsGroupConfig Clone()
        {
            return new PhysicsGroupConfig
            {
                GroupId = GroupId ?? string.Empty,
                DisplayName = DisplayName ?? string.Empty,
                PresetName = PresetName ?? string.Empty,
                CustomPhysics = CustomPhysics != null ? CustomPhysics.ClonePhysicsSnapshot() : null,
                AllowGrab = AllowGrab,
                EnableSurfaceDeform = EnableSurfaceDeform,
                ColliderMask = ColliderMask,
                UseHandArmOuterPusher = UseHandArmOuterPusher,
                MovableLimitRadius = MovableLimitRadius,
                ExecutionOrder = ExecutionOrder,
                WeightCleanupStrength = WeightCleanupStrength
            };
        }

        public void Normalize()
        {
            if (GroupId == null) GroupId = string.Empty;
            if (DisplayName == null) DisplayName = string.Empty;
            if (PresetName == null) PresetName = string.Empty;
            if (MovableLimitRadius < 0f) MovableLimitRadius = -1f;
            else if (MovableLimitRadius > 0.50f) MovableLimitRadius = 0.50f;
            else if (MovableLimitRadius < 0.01f) MovableLimitRadius = 0.01f;
            if (ExecutionOrder != 1) ExecutionOrder = 0;
            if (float.IsNaN(WeightCleanupStrength) || float.IsInfinity(WeightCleanupStrength)) WeightCleanupStrength = 0f;
            else WeightCleanupStrength = Mathf.Clamp01(WeightCleanupStrength);
        }
    }

    /// <summary>スロット（経路ベース一意キー）の所属グループと深度上限。</summary>
    [Serializable]
    public class SlotGroupAssignment
    {
        /// <summary>Auto（自動深度）を表す MaxDepth 値。</summary>
        public const int AutoDepth = 0;
        /// <summary>手動指定の最小深度。0=Auto、1 は異常値として 2 へ正規化される。</summary>
        public const int MinManualDepth = 2;
        /// <summary>手動指定の最大深度（旧上限 6 から 16 へ拡張）。</summary>
        public const int MaxExplicitDepth = 16;

        public string SlotKey = string.Empty;
        /// <summary>所属先グループ ID。空文字 "" = 明示的 OFF（未所属）。</summary>
        public string GroupId = string.Empty;
        public int MaxDepth = 0;

        public SlotGroupAssignment Clone()
        {
            return new SlotGroupAssignment
            {
                SlotKey = SlotKey ?? string.Empty,
                GroupId = GroupId ?? string.Empty,
                MaxDepth = MaxDepth
            };
        }

        public void Normalize()
        {
            if (SlotKey == null) SlotKey = string.Empty;
            if (GroupId == null) GroupId = string.Empty;
            if (MaxDepth < 0) MaxDepth = AutoDepth;
            else if (MaxDepth == 1) MaxDepth = MinManualDepth;
            else if (MaxDepth > MaxExplicitDepth) MaxDepth = MaxExplicitDepth;
        }
    }

    /// <summary>1 部位（または左右対称ペア）分のコライダー形状・位置微調整パラメータ。</summary>
    [Serializable]
    public class ColliderPartTuning
    {
        public float RadiusScale = 1.0f;
        public float RadiusOffset = 0.0f;
        public float LengthScale = 1.0f;
        public Vector3Dto PositionOffset = new Vector3Dto(0f, 0f, 0f);

        public ColliderPartTuning Clone()
        {
            return new ColliderPartTuning
            {
                RadiusScale = RadiusScale,
                RadiusOffset = RadiusOffset,
                LengthScale = LengthScale,
                PositionOffset = PositionOffset != null ? PositionOffset.Clone() : new Vector3Dto(0f, 0f, 0f)
            };
        }

        public void Normalize()
        {
            RadiusScale = Mathf.Clamp(RadiusScale, 0.1f, 3.0f);
            RadiusOffset = Mathf.Clamp(RadiusOffset, -0.20f, 0.20f);
            LengthScale = Mathf.Clamp(LengthScale, 0.0f, 3.0f);
            if (PositionOffset == null) PositionOffset = new Vector3Dto(0f, 0f, 0f);
            PositionOffset.X = Mathf.Clamp(PositionOffset.X, -0.15f, 0.15f);
            PositionOffset.Y = Mathf.Clamp(PositionOffset.Y, -0.15f, 0.15f);
            PositionOffset.Z = Mathf.Clamp(PositionOffset.Z, -0.15f, 0.15f);
        }
    }

    /// <summary>キャラ共通 BodyMesh コライダーの形状パラメータ（部位別 14 系統・左右対称ミラー）。</summary>
    [Serializable]
    public class CharacterColliderConfig
    {
        public float GlobalRadiusScale = 1.0f;
        public float GlobalRadiusOffset = 0.0f;
        public float GlobalLengthScale = 1.0f;
        public float ColliderFriction = 0.12f;
        public SPCRJointDynamicsCollider.ColliderForce SurfaceColliderForce = SPCRJointDynamicsCollider.ColliderForce.Off;

        public ColliderPartTuning Head = new ColliderPartTuning();
        public ColliderPartTuning Neck = new ColliderPartTuning();
        public ColliderPartTuning Chest = new ColliderPartTuning();
        public ColliderPartTuning Bust = new ColliderPartTuning();
        public ColliderPartTuning UpperWaist = new ColliderPartTuning();
        public ColliderPartTuning Waist = new ColliderPartTuning();
        public ColliderPartTuning Pelvis = new ColliderPartTuning();
        public ColliderPartTuning Butt = new ColliderPartTuning();
        public ColliderPartTuning Shoulder = new ColliderPartTuning();
        public ColliderPartTuning UpperArm = new ColliderPartTuning();
        public ColliderPartTuning Forearm = new ColliderPartTuning();
        public ColliderPartTuning Hand = new ColliderPartTuning();
        public ColliderPartTuning Thigh = new ColliderPartTuning();
        public ColliderPartTuning Calf = new ColliderPartTuning();

        /// <summary>マスターミュート（キャラ全体の部位一括 OFF）。</summary>
        public BodyColliderPartMask DisabledParts = BodyColliderPartMask.None;

        public ColliderPartTuning GetPartTuning(BodyColliderPartMask part, out bool mirrorLeftX)
        {
            mirrorLeftX = false;
            switch (part)
            {
                case BodyColliderPartMask.Head: return Head;
                case BodyColliderPartMask.Neck: return Neck;
                case BodyColliderPartMask.Chest: return Chest;
                case BodyColliderPartMask.BustL: mirrorLeftX = true; return Bust;
                case BodyColliderPartMask.BustR: return Bust;
                case BodyColliderPartMask.UpperWaist: return UpperWaist;
                case BodyColliderPartMask.Waist: return Waist;
                case BodyColliderPartMask.Pelvis: return Pelvis;
                case BodyColliderPartMask.ButtL: mirrorLeftX = true; return Butt;
                case BodyColliderPartMask.ButtR: return Butt;
                case BodyColliderPartMask.ShoulderL: mirrorLeftX = true; return Shoulder;
                case BodyColliderPartMask.ShoulderR: return Shoulder;
                case BodyColliderPartMask.UpperArmL: mirrorLeftX = true; return UpperArm;
                case BodyColliderPartMask.UpperArmR: return UpperArm;
                case BodyColliderPartMask.ForearmL: mirrorLeftX = true; return Forearm;
                case BodyColliderPartMask.ForearmR: return Forearm;
                case BodyColliderPartMask.HandL: mirrorLeftX = true; return Hand;
                case BodyColliderPartMask.HandR: return Hand;
                case BodyColliderPartMask.ThighL: mirrorLeftX = true; return Thigh;
                case BodyColliderPartMask.ThighR: return Thigh;
                case BodyColliderPartMask.CalfL: mirrorLeftX = true; return Calf;
                case BodyColliderPartMask.CalfR: return Calf;
                default: return null;
            }
        }

        private static ColliderPartTuning ClonePart(ColliderPartTuning p)
        {
            return p != null ? p.Clone() : new ColliderPartTuning();
        }

        private static ColliderPartTuning NormalizePart(ColliderPartTuning p)
        {
            if (p == null) p = new ColliderPartTuning();
            p.Normalize();
            return p;
        }

        public CharacterColliderConfig Clone()
        {
            return new CharacterColliderConfig
            {
                GlobalRadiusScale = GlobalRadiusScale,
                GlobalRadiusOffset = GlobalRadiusOffset,
                GlobalLengthScale = GlobalLengthScale,
                ColliderFriction = ColliderFriction,
                SurfaceColliderForce = SurfaceColliderForce,
                Head = ClonePart(Head),
                Neck = ClonePart(Neck),
                Chest = ClonePart(Chest),
                Bust = ClonePart(Bust),
                UpperWaist = ClonePart(UpperWaist),
                Waist = ClonePart(Waist),
                Pelvis = ClonePart(Pelvis),
                Butt = ClonePart(Butt),
                Shoulder = ClonePart(Shoulder),
                UpperArm = ClonePart(UpperArm),
                Forearm = ClonePart(Forearm),
                Hand = ClonePart(Hand),
                Thigh = ClonePart(Thigh),
                Calf = ClonePart(Calf),
                DisabledParts = DisabledParts
            };
        }

        public void Normalize()
        {
            GlobalRadiusScale = Mathf.Clamp(GlobalRadiusScale, 0.1f, 3.0f);
            GlobalRadiusOffset = Mathf.Clamp(GlobalRadiusOffset, -0.20f, 0.20f);
            GlobalLengthScale = Mathf.Clamp(GlobalLengthScale, 0.1f, 3.0f);
            ColliderFriction = Mathf.Clamp(ColliderFriction, 0f, 1f);

            Head = NormalizePart(Head);
            Neck = NormalizePart(Neck);
            Chest = NormalizePart(Chest);
            Bust = NormalizePart(Bust);
            UpperWaist = NormalizePart(UpperWaist);
            Waist = NormalizePart(Waist);
            Pelvis = NormalizePart(Pelvis);
            Butt = NormalizePart(Butt);
            Shoulder = NormalizePart(Shoulder);
            UpperArm = NormalizePart(UpperArm);
            Forearm = NormalizePart(Forearm);
            Hand = NormalizePart(Hand);
            Thigh = NormalizePart(Thigh);
            Calf = NormalizePart(Calf);
        }
    }

    [Serializable]
    [XmlRoot("SPCRSkirtConfig")]
    public class SPCRSkirtConfig
    {
        public const int CurrentSchemaVersion = 13;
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

        // Collider Bridge (キャラ共通 BodyMesh 形状)
        // NOTE: 旧 ColliderSourceMode / LowerBodyCollidersOnly / IncludeCalfColliders /
        // IncludeWaistUpperColliders / IncludeHandArmColliders / IncludeFloorCollider /
        // ExcludedColliderNames は SchemaVersion 13 クリーンスタートで完全廃止。
        // 部位ごとの有効・無効は Colliders.DisabledParts と各グループの ColliderMask で表現する。
        public CharacterColliderConfig Colliders = new CharacterColliderConfig();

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

        // ユーザー管理の物理グループ。
        // NOTE: Do not initialize these lists inline. XmlSerializer appends deserialized
        // items to a non-null collection field, which would duplicate the defaults and
        // make EnsureGroupsNormalized() discard the loaded values. Build them lazily instead.
        [XmlArray("Groups")]
        [XmlArrayItem("Group")]
        public List<PhysicsGroupConfig> Groups;

        // スロット → グループの明示割当（エントリが無いスロットのみ初回自動振り分け）。
        [XmlArray("SlotAssignments")]
        [XmlArrayItem("Assignment")]
        public List<SlotGroupAssignment> SlotAssignments;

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

        public static bool HasAnyGrabSlotActivity(
            List<SkirtGrabSlotConfig> slots,
            bool[] grabActive = null,
            bool[] grabRearmRequired = null)
        {
            for (int i = 0; i < MaxGrabSlots; i++)
            {
                if (grabActive != null && i < grabActive.Length && grabActive[i]) return true;
                if (grabRearmRequired != null && i < grabRearmRequired.Length && grabRearmRequired[i]) return true;

                var slot = (slots != null && i < slots.Count) ? slots[i] : null;
                if (slot != null && slot.HasConfiguredState(i)) return true;
            }
            return false;
        }

        /// <summary>外部 Grab ターゲット種別（他キャラ左右手・Studio アイテム/FK）か。</summary>
        public static bool IsExternalGrabTargetType(SkirtGrabTargetType type)
        {
            return type == SkirtGrabTargetType.OtherCharaLeftHand
                || type == SkirtGrabTargetType.OtherCharaRightHand
                || type == SkirtGrabTargetType.StudioItem;
        }

        /// <summary>
        /// カード／コーデ単体読込・手動 XML Import 時に外部シーン参照 ID を孤立値として無効化する（D5/E6）。
        /// 外部 3 種スロットの TargetObjectKey=-1 / TargetSubPath="" のみクリアし、
        /// TargetType・Weight・LocalOffset・PinchSharpness・TargetGroupId・Enabled・Anchors 等は維持する。
        /// クリアしたスロット数を返す。
        /// </summary>
        public int SanitizeOrphanExternalGrabTargets()
        {
            if (GrabSlots == null) return 0;
            int cleared = 0;
            for (int i = 0; i < GrabSlots.Count; i++)
            {
                var s = GrabSlots[i];
                if (s == null || !IsExternalGrabTargetType(s.TargetType)) continue;
                if (s.TargetObjectKey >= 0 || !string.IsNullOrEmpty(s.TargetSubPath))
                {
                    s.TargetObjectKey = -1;
                    s.TargetSubPath = string.Empty;
                    cleared++;
                }
            }
            return cleared;
        }

        /// <summary>
        /// シーン Load/Import/複製で外部ターゲットの dicKey を新シーン ID へ一括リマップする純粋ヘルパー（Studio 非依存）。
        /// resolveNewSceneId: (スロットの TargetType, 旧 dicKey) を受け取りリマップ後の新 SceneId を返す。
        ///   Task 2.2 の OnSceneLoad / OnObjectsCopied では、このデリゲート内で TargetType ごとの
        ///   型整合（OtherChara* は OCIChar / StudioItem は OCIItem・OCIFolder 等）と自己参照チェックを
        ///   1 箇所で行い、解決不能・型不一致・自己参照・欠損なら -1 を返すこと。
        ///   -1 のスロットは Key=-1/SubPath="" へクリアする。
        /// 外部種別で Key>=0 のスロットのみ処理し、リマップ成功時は同一アイテム内 FK パスとして SubPath を維持する。
        /// 処理したスロット数を返す。
        /// </summary>
        public int RemapExternalGrabTargetKeys(Func<SkirtGrabTargetType, int, int> resolveNewSceneId)
        {
            if (GrabSlots == null || resolveNewSceneId == null) return 0;
            int processed = 0;
            for (int i = 0; i < GrabSlots.Count; i++)
            {
                var s = GrabSlots[i];
                if (s == null || !IsExternalGrabTargetType(s.TargetType)) continue;
                if (s.TargetObjectKey < 0) continue;

                int oldKey = s.TargetObjectKey;
                int newKey = resolveNewSceneId(s.TargetType, oldKey);
                if (newKey >= 0)
                {
                    s.TargetObjectKey = newKey;
                }
                else
                {
                    s.TargetObjectKey = -1;
                    s.TargetSubPath = string.Empty;
                }
                processed++;
            }
            return processed;
        }

        /// <summary>
        /// 指定 dicKey を参照する外部 Grab スロットを削除時に即クリアする（D4/E1: dicKey 即再利用による誤吸着防止）。
        /// 一致スロットは Key=-1/SubPath="" になり、onClearedSlot(slotIndex) でランタイムのロック/キャッシュ解放を通知する。
        /// TargetType/Enabled/Weight 等は維持する。クリアした件数を返す。
        /// </summary>
        public int ClearExternalGrabTargetsByKey(int deletedKey, Action<int> onClearedSlot = null)
        {
            if (GrabSlots == null || deletedKey < 0) return 0;
            int cleared = 0;
            for (int i = 0; i < GrabSlots.Count; i++)
            {
                var s = GrabSlots[i];
                if (s == null || !IsExternalGrabTargetType(s.TargetType)) continue;
                if (s.TargetObjectKey != deletedKey) continue;

                s.TargetObjectKey = -1;
                s.TargetSubPath = string.Empty;
                cleared++;
                if (onClearedSlot != null) onClearedSlot(i);
            }
            return cleared;
        }

        /// <summary>
        /// グループコレクションを遅延構築する（null 初期値規約の維持）。
        /// 既定グループ "skirt" は常に先頭で 1 つだけ存在する。
        /// </summary>
        public void EnsureGroupsNormalized()
        {
            if (Groups == null) Groups = new List<PhysicsGroupConfig>();

            for (int i = Groups.Count - 1; i >= 0; i--)
            {
                if (Groups[i] == null) Groups.RemoveAt(i);
            }

            // 既定グループを先頭へ寄せる（削除不可のアンカー）。
            int defaultIndex = -1;
            for (int i = 0; i < Groups.Count; i++)
            {
                if (Groups[i].GroupId == PhysicsGroupIds.Default)
                {
                    defaultIndex = i;
                    break;
                }
            }
            if (defaultIndex < 0)
            {
                Groups.Insert(0, CreateDefaultPhysicsGroup());
            }
            else if (defaultIndex > 0)
            {
                var def = Groups[defaultIndex];
                Groups.RemoveAt(defaultIndex);
                Groups.Insert(0, def);
            }

            // GroupId の重複を除去（後勝ちを保持）。
            // index 0 は既定グループ（削除不可アンカー）。その GroupId を seen へ登録し、
            // index 1 以降にある既定 "skirt" の重複も確実に除去する（監査 CRUX-AUDIT 2-A）。
            var seen = new HashSet<string>(StringComparer.Ordinal);
            seen.Add(Groups[0].GroupId ?? string.Empty);
            for (int i = Groups.Count - 1; i >= 1; i--)
            {
                var g = Groups[i];
                if (g.GroupId == null) g.GroupId = string.Empty;
                if (g.GroupId.Length == 0 || !seen.Add(g.GroupId))
                {
                    Groups.RemoveAt(i);
                }
            }

            for (int i = 0; i < Groups.Count; i++)
            {
                var g = Groups[i];
                g.Normalize();
                if (g.CustomPhysics != null)
                {
                    g.CustomPhysics.EnsureNonNullFields();
                }
            }

            if (SlotAssignments == null) SlotAssignments = new List<SlotGroupAssignment>();
            var seenSlots = new HashSet<string>(StringComparer.Ordinal);
            for (int i = SlotAssignments.Count - 1; i >= 0; i--)
            {
                var a = SlotAssignments[i];
                if (a == null)
                {
                    SlotAssignments.RemoveAt(i);
                    continue;
                }
                a.Normalize();
                if (a.SlotKey.Length == 0 || !seenSlots.Add(a.SlotKey))
                {
                    SlotAssignments.RemoveAt(i);
                }
            }

            if (Colliders == null) Colliders = new CharacterColliderConfig();
            Colliders.Normalize();
        }

        public static PhysicsGroupConfig CreateDefaultPhysicsGroup()
        {
            return new PhysicsGroupConfig
            {
                GroupId = PhysicsGroupIds.Default,
                DisplayName = "Skirt",
                PresetName = string.Empty,
                AllowGrab = true,
                EnableSurfaceDeform = true,
                ColliderMask = BodyColliderPartMask.LowerBodyPreset,
                UseHandArmOuterPusher = true,
                MovableLimitRadius = -1f,
                ExecutionOrder = 0
            };
        }

        public PhysicsGroupConfig FindGroup(string groupId)
        {
            if (string.IsNullOrEmpty(groupId) || Groups == null) return null;
            for (int i = 0; i < Groups.Count; i++)
            {
                var g = Groups[i];
                if (g != null && string.Equals(g.GroupId, groupId, StringComparison.Ordinal))
                    return g;
            }
            return null;
        }

        public PhysicsGroupConfig GetOrCreateGroup(string groupId)
        {
            EnsureGroupsNormalized();
            var existing = FindGroup(groupId);
            if (existing != null) return existing;
            var created = new PhysicsGroupConfig
            {
                GroupId = groupId ?? string.Empty,
                DisplayName = groupId ?? string.Empty
            };
            Groups.Add(created);
            return created;
        }

        public SlotGroupAssignment FindSlotAssignment(string slotKey)
        {
            if (string.IsNullOrEmpty(slotKey) || SlotAssignments == null) return null;
            for (int i = 0; i < SlotAssignments.Count; i++)
            {
                var a = SlotAssignments[i];
                if (a != null && string.Equals(a.SlotKey, slotKey, StringComparison.Ordinal))
                    return a;
            }
            return null;
        }

        public SlotGroupAssignment GetOrCreateSlotAssignment(string slotKey)
        {
            if (string.IsNullOrEmpty(slotKey)) return null;
            EnsureGroupsNormalized();
            var existing = FindSlotAssignment(slotKey);
            if (existing != null) return existing;
            var created = new SlotGroupAssignment { SlotKey = slotKey };
            SlotAssignments.Add(created);
            return created;
        }

        /// <summary>スロットの所属グループ ID（未所属なら空文字）。</summary>
        public string GetSlotGroupId(string slotKey)
        {
            var a = FindSlotAssignment(slotKey);
            return a != null ? a.GroupId : string.Empty;
        }

        /// <summary>
        /// スロットに割当エントリがあるか（＝ユーザーが所属を変更したか）。
        /// エントリが無いスロットのみ既定グループへの自動振り分けを行う。
        /// </summary>
        public bool HasSlotAssignment(string slotKey)
        {
            return FindSlotAssignment(slotKey) != null;
        }

        /// <summary>
        /// スロットの所属グループ ID を、既定の自動振り分けを含めて解決する。
        /// 割当エントリが無い場合のみ <paramref name="defaultGroupId"/> を採用する。
        /// </summary>
        public string ResolveSlotGroupId(string slotKey, string defaultGroupId)
        {
            var a = FindSlotAssignment(slotKey);
            if (a != null) return a.GroupId ?? string.Empty;
            return defaultGroupId ?? string.Empty;
        }

        public int GetSlotMaxDepth(string slotKey)
        {
            var a = FindSlotAssignment(slotKey);
            return a != null ? a.MaxDepth : 0;
        }

        /// <summary>割当済みだが現在のキャラに存在しないスロットキーを列挙する（掃除ボタン用）。</summary>
        public int RemoveUnusedSlotAssignments(HashSet<string> liveSlotKeys)
        {
            if (SlotAssignments == null || liveSlotKeys == null) return 0;
            int removed = 0;
            for (int i = SlotAssignments.Count - 1; i >= 0; i--)
            {
                var a = SlotAssignments[i];
                if (a == null || !liveSlotKeys.Contains(a.SlotKey))
                {
                    SlotAssignments.RemoveAt(i);
                    removed++;
                }
            }
            return removed;
        }

        /// <summary>
        /// グループ固有物理の遅延生成用スナップショット。グループ割当・Grab 設定は含めない。
        /// </summary>
        public SPCRSkirtConfig ClonePhysicsSnapshot()
        {
            var prevGroups = Groups;
            var prevAssignments = SlotAssignments;
            Groups = null;
            SlotAssignments = null;
            try
            {
                var snap = Clone();
                snap.SchemaVersion = CurrentSchemaVersion;
                snap.Groups = null;
                snap.SlotAssignments = null;
                return snap;
            }
            finally
            {
                Groups = prevGroups;
                SlotAssignments = prevAssignments;
            }
        }

#if !SPCRSKIRT_OFFLINE_TEST
        /// <summary>
        /// 読み取り専用表示用。グループの CustomPhysics が無ければプリセットまたはキャラ共通を返す
        /// （実体は生成しない）。
        /// </summary>
        public SPCRSkirtConfig GetEditablePhysicsReadOnly(string groupId)
        {
            if (string.IsNullOrEmpty(groupId)) return this;
            var group = FindGroup(groupId);
            if (group == null) return this;
            if (group.CustomPhysics != null) return group.CustomPhysics;
            var preset = !string.IsNullOrEmpty(group.PresetName) ? PresetManager.LoadPreset(group.PresetName) : null;
            return preset ?? this;
        }

        /// <summary>
        /// ユーザーが実際に物理値を編集する瞬間にだけ呼ぶこと。グループ固有 CustomPhysics を遅延生成する。
        /// </summary>
        public SPCRSkirtConfig GetOrCreateEditablePhysics(string groupId)
        {
            if (string.IsNullOrEmpty(groupId)) return this;
            EnsureGroupsNormalized();
            var group = GetOrCreateGroup(groupId);
            if (group.CustomPhysics == null)
            {
                var preset = !string.IsNullOrEmpty(group.PresetName) ? PresetManager.LoadPreset(group.PresetName) : null;
                group.CustomPhysics = (preset ?? this).ClonePhysicsSnapshot();
            }
            group.CustomPhysics.EnsureNonNullFields();
            return group.CustomPhysics;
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
            Colliders = src.Colliders != null ? src.Colliders.Clone() : new CharacterColliderConfig();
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
        public void ApplyTo(SPCRJointDynamicsController ctrl, bool resolvedLoop, float movableLimitRadius = -1f)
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
                float limitRadius = movableLimitRadius < 0f ? -1f : movableLimitRadius;
                for (int i = 0; i < ctrl.PointTbl.Length; i++)
                {
                    if (ctrl.PointTbl[i] != null)
                    {
                        ctrl.PointTbl[i]._PointRadius = Mathf.Max(0f, PointRadius);
                        ctrl.PointTbl[i]._MovableLimitRadius = limitRadius;
                    }
                }
            }
        }
#endif

        public string ToXml()
        {
            EnsureGrabSlotsNormalized();
            EnsureGroupsNormalized();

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

        /// <summary>
        /// XML から設定を読む。スキーマが古い（<see cref="CurrentSchemaVersion"/> 未満）場合は
        /// 既定オブジェクトではなく <c>null</c> を返す。クリーンスタート規約により旧 XML は破棄し、
        /// <c>PresetManager.Initialize()</c> の「旧スキーマの組み込みプリセットを再生成する」条件を
        /// 壊さない。
        /// </summary>
        public static SPCRSkirtConfig FromXml(string xml)
        {
            if (string.IsNullOrEmpty(xml)) return null;
            using (var sr = new StringReader(xml))
            {
                var cfg = Serializer.Deserialize(sr) as SPCRSkirtConfig;
                if (cfg == null) return null;
                if (cfg.SchemaVersion < CurrentSchemaVersion) return null;
                cfg.EnsureNonNullFields();
                return cfg;
            }
        }

        public void EnsureNonNullFields()
        {
            if (ExcludedBoneKeywords == null) ExcludedBoneKeywords = new List<string>();
            EnsureGrabSlotsNormalized();
            EnsureGroupsNormalized();
            DeduplicateIgnoreCase(ExcludedBoneKeywords);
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
            // 旧スキーマの値が残っていても Clone は現行スキーマとして往復させる。
            int prevVersion = SchemaVersion;
            try
            {
                SchemaVersion = CurrentSchemaVersion;
                return FromXml(ToXml()) ?? new SPCRSkirtConfig();
            }
            finally
            {
                SchemaVersion = prevVersion;
            }
        }
    }
}
