using SPCRSkirt.Core;

internal static partial class Program
{
    // ---------------------------------------------------------------------------------------------
    // (w) Idle overhead fix: external collider name classification cache, dynamic Floor resolve,
    //     and grab re-arm release boundaries (IDLE_OVERHEAD_FIX_PLAN.md Task 1 / Task 5.1).
    //     Unity 依存の Manager / Controller / JobManager / Plugin はオフライン対象外。
    //     ここでは SkirtGroupLogic の純 C# 分類と SkirtGrabMath の境界だけを直接検証する。
    // ---------------------------------------------------------------------------------------------

    private static void TestIdleOverhead()
    {
        TestIdleOverhead_NameClassification();
        TestIdleOverhead_PriorityAndCase();
        TestIdleOverhead_DynamicFloor();
        TestIdleOverhead_RearmBoundaries();
    }

    // (w)-1: ClassifyExternalColliderPartByName の全部位分類一致（null / 空 / 未知名含む）。
    private static void TestIdleOverhead_NameClassification()
    {
        string[] names =
        {
            "cf_j_root", "cm_j_root", "Floor",
            "forearm", "hand",
            "upperarm", "arm00", "arm01",
            "shoulder", "bust",
            "thigh", "leg", "knee", "calf",
            "siri", "hip", "butt",
            "waist", "berry", "spine", "dan", "pelvis"
        };

        BodyColliderPartMask[] expected =
        {
            BodyColliderPartMask.Floor, BodyColliderPartMask.Floor, BodyColliderPartMask.Floor,
            BodyColliderPartMask.ForearmL | BodyColliderPartMask.ForearmR,
            BodyColliderPartMask.HandL | BodyColliderPartMask.HandR,
            BodyColliderPartMask.UpperArmL | BodyColliderPartMask.UpperArmR,
            BodyColliderPartMask.UpperArmL | BodyColliderPartMask.UpperArmR,
            BodyColliderPartMask.UpperArmL | BodyColliderPartMask.UpperArmR,
            BodyColliderPartMask.ShoulderL | BodyColliderPartMask.ShoulderR,
            BodyColliderPartMask.BustL | BodyColliderPartMask.BustR,
            BodyColliderPartMask.ThighL | BodyColliderPartMask.ThighR,
            BodyColliderPartMask.ThighL | BodyColliderPartMask.ThighR,
            BodyColliderPartMask.ThighL | BodyColliderPartMask.ThighR,
            BodyColliderPartMask.ThighL | BodyColliderPartMask.ThighR,
            BodyColliderPartMask.ButtL | BodyColliderPartMask.ButtR,
            BodyColliderPartMask.ButtL | BodyColliderPartMask.ButtR,
            BodyColliderPartMask.ButtL | BodyColliderPartMask.ButtR,
            BodyColliderPartMask.Waist | BodyColliderPartMask.Pelvis | BodyColliderPartMask.UpperWaist,
            BodyColliderPartMask.Waist | BodyColliderPartMask.Pelvis | BodyColliderPartMask.UpperWaist,
            BodyColliderPartMask.Waist | BodyColliderPartMask.Pelvis | BodyColliderPartMask.UpperWaist,
            BodyColliderPartMask.Waist | BodyColliderPartMask.Pelvis | BodyColliderPartMask.UpperWaist,
            BodyColliderPartMask.Waist | BodyColliderPartMask.Pelvis | BodyColliderPartMask.UpperWaist
        };

        int bad = 0;
        string detail = string.Empty;
        for (int i = 0; i < names.Length; i++)
        {
            BodyColliderPartMask got = SkirtGroupLogic.ClassifyExternalColliderPartByName(names[i]);
            if (got != expected[i])
            {
                bad++;
                detail += "[" + names[i] + " want=" + expected[i] + " got=" + got + "] ";
            }
        }

        if (SkirtGroupLogic.ClassifyExternalColliderPartByName(null) != BodyColliderPartMask.None)
        {
            bad++;
            detail += "[null expected None] ";
        }
        if (SkirtGroupLogic.ClassifyExternalColliderPartByName("") != BodyColliderPartMask.None)
        {
            bad++;
            detail += "[empty expected None] ";
        }
        if (SkirtGroupLogic.ClassifyExternalColliderPartByName("cf_hit_head") != BodyColliderPartMask.None)
        {
            bad++;
            detail += "[cf_hit_head expected None] ";
        }

        Check("idle-classify-all-parts", bad == 0,
            bad == 0 ? names.Length + " keywords + null/empty/unknown all match" : "mismatches: " + detail);
    }

    // (w)-2: 大文字混在・優先順位・キーワード競合回帰。
    private static void TestIdleOverhead_PriorityAndCase()
    {
        bool upperRoot =
            SkirtGroupLogic.ClassifyExternalColliderPartByName("CF_J_ROOT") == BodyColliderPartMask.Floor;

        // "upperarm_forearm" は forearm 優先。Forearm は OuterPusherParts に属する。
        BodyColliderPartMask mixed =
            SkirtGroupLogic.ClassifyExternalColliderPartByName("upperarm_forearm");
        bool forearmPriority =
            mixed == (BodyColliderPartMask.ForearmL | BodyColliderPartMask.ForearmR) &&
            (mixed & BodyColliderPartMask.OuterPusherParts) != 0;

        // 実機 KKS コライダー名も ForearmL/R。
        BodyColliderPartMask kksForearm =
            SkirtGroupLogic.ClassifyExternalColliderPartByName("KKS_Colliders_cf_s_forearm02_L");
        bool kksForearmOk =
            kksForearm == (BodyColliderPartMask.ForearmL | BodyColliderPartMask.ForearmR) &&
            (kksForearm & BodyColliderPartMask.OuterPusherParts) != 0;

        // 広域 "arm" 一致は廃止済み。"cf_hit_arm_L" は None のまま。
        bool bareArmNone =
            SkirtGroupLogic.ClassifyExternalColliderPartByName("cf_hit_arm_L") == BodyColliderPartMask.None;

        // upperarm / arm00 / arm01 は UpperArmL/R であり、OuterPusherParts（Forearm/Hand のみ）ではない。
        BodyColliderPartMask upper = BodyColliderPartMask.UpperArmL | BodyColliderPartMask.UpperArmR;
        bool upperarmNotPusher =
            SkirtGroupLogic.ClassifyExternalColliderPartByName("upperarm") == upper &&
            SkirtGroupLogic.ClassifyExternalColliderPartByName("arm00") == upper &&
            SkirtGroupLogic.ClassifyExternalColliderPartByName("arm01") == upper &&
            (upper & BodyColliderPartMask.OuterPusherParts) == 0;

        Check("idle-priority-case-conflicts",
            upperRoot && forearmPriority && kksForearmOk && bareArmNone && upperarmNotPusher,
            "CF_J_ROOT=" + upperRoot +
            " forearmPriority=" + forearmPriority +
            " kksForearm=" + kksForearmOk +
            " cf_hit_arm_L=None=" + bareArmNone +
            " upperarmNotOuterPusher=" + upperarmNotPusher);
    }

    // (w)-3: 動的 Floor 判定（A1-2）。実行時半径の変化で Floor を動的に解決する。
    private static void TestIdleOverhead_DynamicFloor()
    {
        const float floorRadius = 50.0f;
        const float belowFloorRadius = 49.99f;

        BodyColliderPartMask thighName =
            SkirtGroupLogic.ClassifyExternalColliderPartByName("cf_hit_thigh01_L");
        bool thighNameOk = thighName == (BodyColliderPartMask.ThighL | BodyColliderPartMask.ThighR);

        // 大腿名でも半径 50.0 以上なら床球として解決。
        bool dynamicFloor =
            SkirtGroupLogic.ResolveExternalColliderPart(thighName, floorRadius) == BodyColliderPartMask.Floor;

        // 49.99 なら名前分類（ThighL/R）を維持。
        bool belowThresholdKeepsThigh =
            SkirtGroupLogic.ResolveExternalColliderPart(thighName, belowFloorRadius) == thighName;

        // 小半径でも Floor 名（cf_j_root 等）の名前マスクは Floor のまま維持される。
        bool smallRadiusFloorName =
            SkirtGroupLogic.ResolveExternalColliderPart(BodyColliderPartMask.Floor, 0.5f) == BodyColliderPartMask.Floor;

        Check("idle-dynamic-floor-resolve",
            thighNameOk && dynamicFloor && belowThresholdKeepsThigh && smallRadiusFloorName,
            "thighName=ThighL|R=" + thighNameOk +
            " r50->Floor=" + dynamicFloor +
            " r49.99 keeps Thigh=" + belowThresholdKeepsThigh +
            " floorName r0.5 stays Floor=" + smallRadiusFloorName);
    }

    // (w)-4: UpdateGrabRearmStatesOnly と同じ呼び出し規約（rearm 引数は true 固定）での解除境界。
    private static void TestIdleOverhead_RearmBoundaries()
    {
        const float eps = 0.001f;
        bool next;

        // enabled=false で解除。
        SkirtGrabMath.EvaluateGrabRearm(true, false, 1.0f, eps, out next);
        bool disableReleases = !next;

        // weight=0f で解除。
        SkirtGrabMath.EvaluateGrabRearm(true, true, 0.0f, eps, out next);
        bool zeroWeightReleases = !next;

        // weight=0.001f（イプシロン境界、weight <= eps）で解除。
        SkirtGrabMath.EvaluateGrabRearm(true, true, eps, eps, out next);
        bool epsilonBoundaryReleases = !next;

        // enabled=true && weight=1f なら rearm を維持。
        SkirtGrabMath.EvaluateGrabRearm(true, true, 1.0f, eps, out next);
        bool activeKeepsRearm = next;

        Check("idle-rearm-release-boundaries",
            disableReleases && zeroWeightReleases && epsilonBoundaryReleases && activeKeepsRearm,
            "enabled=false releases=" + disableReleases +
            " weight=0 releases=" + zeroWeightReleases +
            " weight=eps(0.001) releases=" + epsilonBoundaryReleases +
            " enabled+weight1 keeps rearm=" + activeKeepsRearm);
    }
}
