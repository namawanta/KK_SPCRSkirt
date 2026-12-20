namespace SPCRSkirt.Config
{
    internal static class BuiltInSkirtPresets
    {
        internal static SPCRSkirtConfig Create(string name)
        {
            switch (name)
            {
                case "MMDD_PleatedSkirt":
                    // 1. MMDD_PleatedSkirt: balanced SubSteps=2, lower-body colliders only, auto-settle for seated starts
                    return new SPCRSkirtConfig
                    {
                        SchemaVersion = SPCRSkirtConfig.CurrentSchemaVersion,
                        PresetName = "MMDD_PleatedSkirt",
                        Enabled = true,
                        SubSteps = 2,
                        Relaxation = 3,
                        MaxLoopCount = 2,
                        HardnessCurve = CurveDto.Linear(3.0f, 0.15f),
                        ResistanceCurve = CurveDto.Linear(1.5f, 4.5f),
                        HorizontalTension = 0.65f,
                        HorizontalCompression = 0.45f,
                        ShearStiffness = 0.30f,
                        BendingVertical = 0.40f,
                        BendingHorizontal = 0.35f,
                        HorizontalSlackCurve = CurveDto.Linear(0f, 0.015f),
                        VerticalStiffness = 1f,
                        IsComputeShear = true,
                        IsCollideShear = false,
                        RingAntiTwist = 0.35f,
                        IsEnableSurfaceCollision = true,
                        PointRadius = 0.008f,
                        UseLimitAngles = true,
                        LimitAngle = 115,
                        LimitFromRoot = true,
                        Colliders = new CharacterColliderConfig { ColliderFriction = 0.12f },
                        AutoSettleOnInit = true,
                        AutoSettleOnPoseSnap = true
                    };
                case "MMDD_FlareSkirt":
                    // 2. MMDD_FlareSkirt: lighter resistance & softer hem for wide flowing skirts
                    return new SPCRSkirtConfig
                    {
                        SchemaVersion = SPCRSkirtConfig.CurrentSchemaVersion,
                        PresetName = "MMDD_FlareSkirt",
                        Enabled = true,
                        SubSteps = 2,
                        Relaxation = 3,
                        MaxLoopCount = 2,
                        HardnessCurve = CurveDto.Linear(2.0f, 0.10f),
                        ResistanceCurve = CurveDto.Linear(0.8f, 2.5f),
                        HorizontalTension = 0.55f,
                        HorizontalCompression = 0.35f,
                        ShearStiffness = 0.25f,
                        BendingVertical = 0.25f,
                        BendingHorizontal = 0.25f,
                        HorizontalSlackCurve = CurveDto.Linear(0f, 0.030f),
                        VerticalStiffness = 1f,
                        IsComputeShear = true,
                        IsCollideShear = false,
                        RingAntiTwist = 0.35f,
                        IsEnableSurfaceCollision = true,
                        PointRadius = 0.008f,
                        UseLimitAngles = true,
                        LimitAngle = 120,
                        LimitFromRoot = true,
                        Colliders = new CharacterColliderConfig { ColliderFriction = 0.10f },
                        AutoSettleOnInit = true,
                        AutoSettleOnPoseSnap = true
                    };
                case "TightSkirt":
                    // 3. TightSkirt: firmer horizontal & bending constraints
                    return new SPCRSkirtConfig
                    {
                        SchemaVersion = SPCRSkirtConfig.CurrentSchemaVersion,
                        PresetName = "TightSkirt",
                        Enabled = true,
                        SubSteps = 2,
                        Relaxation = 3,
                        MaxLoopCount = 2,
                        HardnessCurve = CurveDto.Linear(5.0f, 0.30f),
                        ResistanceCurve = CurveDto.Linear(3.0f, 6.0f),
                        HorizontalTension = 0.85f,
                        HorizontalCompression = 0.60f,
                        ShearStiffness = 0.50f,
                        BendingVertical = 0.50f,
                        BendingHorizontal = 0.55f,
                        HorizontalSlackCurve = CurveDto.Linear(0f, 0.005f),
                        VerticalStiffness = 1f,
                        IsComputeShear = true,
                        IsCollideShear = false,
                        RingAntiTwist = 0.45f,
                        IsEnableSurfaceCollision = true,
                        PointRadius = 0.008f,
                        UseLimitAngles = true,
                        LimitAngle = 95,
                        LimitFromRoot = true,
                        Colliders = new CharacterColliderConfig { ColliderFriction = 0.12f },
                        AutoSettleOnInit = true,
                        AutoSettleOnPoseSnap = true
                    };
                case "SoftCloth":
                    // 4. SoftCloth: silky, low hardness & smooth damping
                    return new SPCRSkirtConfig
                    {
                        SchemaVersion = SPCRSkirtConfig.CurrentSchemaVersion,
                        PresetName = "SoftCloth",
                        Enabled = true,
                        SubSteps = 2,
                        Relaxation = 2,
                        MaxLoopCount = 2,
                        HardnessCurve = CurveDto.Linear(1.5f, 0.10f),
                        ResistanceCurve = CurveDto.Linear(1.0f, 3.0f),
                        HorizontalTension = 0.45f,
                        HorizontalCompression = 0.20f,
                        ShearStiffness = 0.15f,
                        BendingVertical = 0.15f,
                        BendingHorizontal = 0.15f,
                        HorizontalSlackCurve = CurveDto.Linear(0f, 0.035f),
                        VerticalStiffness = 1f,
                        IsComputeShear = true,
                        IsCollideShear = false,
                        RingAntiTwist = 0.35f,
                        IsEnableSurfaceCollision = true,
                        PointRadius = 0.008f,
                        UseLimitAngles = true,
                        LimitAngle = 115,
                        LimitFromRoot = true,
                        Colliders = new CharacterColliderConfig { ColliderFriction = 0.10f },
                        AutoSettleOnInit = true,
                        AutoSettleOnPoseSnap = true
                    };
                default:
                    return null;
            }
        }
    }
}
