using System;
using SPCRSkirt.Config;
using SPCRSkirt.Core;

internal static partial class Program
{
    // ---------------------------------------------------------------------------------------------
    // (aa) UI stepper pure logic: MaxDepth / ChainIndex transitions + OuterPush inactive reason.
    // ---------------------------------------------------------------------------------------------

    private static void TestUiSteppers()
    {
        TestMaxDepthNormalizeAndStepper();
        TestChainIndexStepper();
        TestOuterPushInactiveReason();
    }

    private static void TestMaxDepthNormalizeAndStepper()
    {
        // --- SlotGroupAssignment.Normalize() boundaries ---
        var neg = new SlotGroupAssignment { MaxDepth = -5 };
        neg.Normalize();
        Check("aa-depth-normalize-neg", neg.MaxDepth == 0, "-5 -> 0");

        var zero = new SlotGroupAssignment { MaxDepth = 0 };
        zero.Normalize();
        Check("aa-depth-normalize-auto", zero.MaxDepth == 0, "0 -> 0 (Auto)");

        bool maintained = true;
        string maintainedDetail = string.Empty;
        int[] validManual = { 2, 3, 6, 15, 16 };
        for (int i = 0; i < validManual.Length; i++)
        {
            var a = new SlotGroupAssignment { MaxDepth = validManual[i] };
            a.Normalize();
            if (a.MaxDepth != validManual[i])
            {
                maintained = false;
                maintainedDetail += validManual[i] + "->" + a.MaxDepth + " ";
            }
        }
        Check("aa-depth-normalize-manual-range", maintained, maintained ? "2..16 maintained" : maintainedDetail);

        var high17 = new SlotGroupAssignment { MaxDepth = 17 };
        high17.Normalize();
        var high100 = new SlotGroupAssignment { MaxDepth = 100 };
        high100.Normalize();
        Check("aa-depth-normalize-high-clamp", high17.MaxDepth == 16 && high100.MaxDepth == 16, "17/100 -> 16");

        var abnormal1 = new SlotGroupAssignment { MaxDepth = 1 };
        abnormal1.Normalize();
        Check("aa-depth-normalize-abnormal-1", abnormal1.MaxDepth == 2, "1 -> 2 (abnormal low unified to min manual)");

        Check("aa-depth-constants",
            SlotGroupAssignment.AutoDepth == 0 &&
            SlotGroupAssignment.MinManualDepth == 2 &&
            SlotGroupAssignment.MaxExplicitDepth == 16,
            "constants Auto=0 Min=2 Max=16");

        // --- MaxDepth stepper transitions ---
        // Auto + measured 6: < -> 5, > -> 7
        Check("aa-depth-step-auto6-dec",
            SkirtUiStepperLogic.StepMaxDepth(0, 6, SkirtUiStepperLogic.StepperStep.Decrement) == 5,
            "auto built6 < ->5");
        Check("aa-depth-step-auto6-inc",
            SkirtUiStepperLogic.StepMaxDepth(0, 6, SkirtUiStepperLogic.StepperStep.Increment) == 7,
            "auto built6 > ->7");

        // Auto + measured 2: < clamps to 2
        Check("aa-depth-step-auto2-dec",
            SkirtUiStepperLogic.StepMaxDepth(0, 2, SkirtUiStepperLogic.StepperStep.Decrement) == 2,
            "auto built2 < ->2 (clamp)");

        // Auto + measured 16: > clamps to 16
        Check("aa-depth-step-auto16-inc",
            SkirtUiStepperLogic.StepMaxDepth(0, 16, SkirtUiStepperLogic.StepperStep.Increment) == 16,
            "auto built16 > ->16 (clamp)");

        // Auto + no measured (0): < and > both go to 2
        Check("aa-depth-step-auto-nobuilt-dec",
            SkirtUiStepperLogic.StepMaxDepth(0, 0, SkirtUiStepperLogic.StepperStep.Decrement) == 2,
            "auto no-built < ->2");
        Check("aa-depth-step-auto-nobuilt-inc",
            SkirtUiStepperLogic.StepMaxDepth(0, 0, SkirtUiStepperLogic.StepperStep.Increment) == 2,
            "auto no-built > ->2");

        // Manual clamp 2..16
        Check("aa-depth-step-manual2-dec",
            SkirtUiStepperLogic.StepMaxDepth(2, 0, SkirtUiStepperLogic.StepperStep.Decrement) == 2,
            "manual 2 < stays 2");
        Check("aa-depth-step-manual16-inc",
            SkirtUiStepperLogic.StepMaxDepth(16, 0, SkirtUiStepperLogic.StepperStep.Increment) == 16,
            "manual 16 > stays 16");
        Check("aa-depth-step-manual6-dec",
            SkirtUiStepperLogic.StepMaxDepth(6, 0, SkirtUiStepperLogic.StepperStep.Decrement) == 5,
            "manual 6 < ->5");
        Check("aa-depth-step-manual6-inc",
            SkirtUiStepperLogic.StepMaxDepth(6, 0, SkirtUiStepperLogic.StepperStep.Increment) == 7,
            "manual 6 > ->7");
        Check("aa-depth-step-manual2-inc",
            SkirtUiStepperLogic.StepMaxDepth(2, 0, SkirtUiStepperLogic.StepperStep.Increment) == 3,
            "manual 2 > ->3");
        Check("aa-depth-step-manual16-dec",
            SkirtUiStepperLogic.StepMaxDepth(16, 0, SkirtUiStepperLogic.StepperStep.Decrement) == 15,
            "manual 16 < ->15");

        // Auto action returns to 0 from manual; already auto stays 0
        Check("aa-depth-step-auto-action",
            SkirtUiStepperLogic.StepMaxDepth(7, 6, SkirtUiStepperLogic.StepperStep.Auto) == 0,
            "manual [Auto] ->0");
        Check("aa-depth-step-auto-action-already",
            SkirtUiStepperLogic.StepMaxDepth(0, 6, SkirtUiStepperLogic.StepperStep.Auto) == 0,
            "auto [Auto] stays 0");

        // In manual mode builtDepth is ignored (current value is the base)
        Check("aa-depth-step-manual-ignores-built",
            SkirtUiStepperLogic.StepMaxDepth(6, 99, SkirtUiStepperLogic.StepperStep.Increment) == 7,
            "manual uses current not built");
    }

    private static void TestChainIndexStepper()
    {
        // Ring wrap: chainCount=12, isLoop=true, maxIdx=11
        Check("aa-chain-ring-dec-wrap",
            SkirtUiStepperLogic.StepChainIndex(0, -1, 12, true, SkirtUiStepperLogic.StepperStep.Decrement) == 11,
            "ring 0 < wraps to 11");
        Check("aa-chain-ring-inc-wrap",
            SkirtUiStepperLogic.StepChainIndex(11, -1, 12, true, SkirtUiStepperLogic.StepperStep.Increment) == 0,
            "ring 11 > wraps to 0");
        Check("aa-chain-ring-mid-dec",
            SkirtUiStepperLogic.StepChainIndex(5, -1, 12, true, SkirtUiStepperLogic.StepperStep.Decrement) == 4,
            "ring 5 < ->4");
        Check("aa-chain-ring-mid-inc",
            SkirtUiStepperLogic.StepChainIndex(5, -1, 12, true, SkirtUiStepperLogic.StepperStep.Increment) == 6,
            "ring 5 > ->6");

        // Non-loop clamp: isLoop=false, chainCount=12
        Check("aa-chain-nonloop-dec-clamp",
            SkirtUiStepperLogic.StepChainIndex(0, -1, 12, false, SkirtUiStepperLogic.StepperStep.Decrement) == 0,
            "open 0 < clamps 0");
        Check("aa-chain-nonloop-inc-clamp",
            SkirtUiStepperLogic.StepChainIndex(11, -1, 12, false, SkirtUiStepperLogic.StepperStep.Increment) == 11,
            "open 11 > clamps 11");
        Check("aa-chain-nonloop-mid",
            SkirtUiStepperLogic.StepChainIndex(5, -1, 12, false, SkirtUiStepperLogic.StepperStep.Increment) == 6,
            "open 5 > ->6");

        // Auto + activeChainIndex=3 -> ±1 (manual transition)
        Check("aa-chain-auto-active3-dec",
            SkirtUiStepperLogic.StepChainIndex(-1, 3, 12, true, SkirtUiStepperLogic.StepperStep.Decrement) == 2,
            "auto active3 < ->2");
        Check("aa-chain-auto-active3-inc",
            SkirtUiStepperLogic.StepChainIndex(-1, 3, 12, true, SkirtUiStepperLogic.StepperStep.Increment) == 4,
            "auto active3 > ->4");
        // Auto + active at ring boundary wraps
        Check("aa-chain-auto-active0-dec-wrap",
            SkirtUiStepperLogic.StepChainIndex(-1, 0, 12, true, SkirtUiStepperLogic.StepperStep.Decrement) == 11,
            "auto active0 < wraps 11");
        Check("aa-chain-auto-active11-inc-wrap",
            SkirtUiStepperLogic.StepChainIndex(-1, 11, 12, true, SkirtUiStepperLogic.StepperStep.Increment) == 0,
            "auto active11 > wraps 0");
        // Auto + active non-loop clamp
        Check("aa-chain-auto-active0-dec-clamp",
            SkirtUiStepperLogic.StepChainIndex(-1, 0, 12, false, SkirtUiStepperLogic.StepperStep.Decrement) == 0,
            "auto open active0 < clamps 0");

        // Auto + not grabbed (active=-1), running ring instance
        Check("aa-chain-auto-nograbbed-ring-inc",
            SkirtUiStepperLogic.StepChainIndex(-1, -1, 12, true, SkirtUiStepperLogic.StepperStep.Increment) == 0,
            "auto no-grab ring > ->0");
        Check("aa-chain-auto-nograbbed-ring-dec",
            SkirtUiStepperLogic.StepChainIndex(-1, -1, 12, true, SkirtUiStepperLogic.StepperStep.Decrement) == 11,
            "auto no-grab ring < ->11 (last)");
        // Auto + not grabbed, non-loop
        Check("aa-chain-auto-nograbbed-open-dec",
            SkirtUiStepperLogic.StepChainIndex(-1, -1, 12, false, SkirtUiStepperLogic.StepperStep.Decrement) == 0,
            "auto no-grab open < ->0");
        Check("aa-chain-auto-nograbbed-open-inc",
            SkirtUiStepperLogic.StepChainIndex(-1, -1, 12, false, SkirtUiStepperLogic.StepperStep.Increment) == 0,
            "auto no-grab open > ->0");

        // No running instance: chainCount=0, isLoop=false -> 0..63 fallback
        Check("aa-chain-noinstance-auto-inc",
            SkirtUiStepperLogic.StepChainIndex(-1, -1, 0, false, SkirtUiStepperLogic.StepperStep.Increment) == 0,
            "no-inst auto > ->0");
        Check("aa-chain-noinstance-auto-dec",
            SkirtUiStepperLogic.StepChainIndex(-1, -1, 0, false, SkirtUiStepperLogic.StepperStep.Decrement) == 0,
            "no-inst auto < ->0 (not loop)");
        Check("aa-chain-noinstance-manual-inc",
            SkirtUiStepperLogic.StepChainIndex(0, -1, 0, false, SkirtUiStepperLogic.StepperStep.Increment) == 1,
            "no-inst manual 0 > ->1");
        Check("aa-chain-noinstance-manual10-inc",
            SkirtUiStepperLogic.StepChainIndex(10, -1, 0, false, SkirtUiStepperLogic.StepperStep.Increment) == 11,
            "no-inst manual 10 > ->11");
        Check("aa-chain-noinstance-manual63-inc-clamp",
            SkirtUiStepperLogic.StepChainIndex(63, -1, 0, false, SkirtUiStepperLogic.StepperStep.Increment) == 63,
            "no-inst 63 > clamps 63");
        Check("aa-chain-noinstance-manual0-dec-clamp",
            SkirtUiStepperLogic.StepChainIndex(0, -1, 0, false, SkirtUiStepperLogic.StepperStep.Decrement) == 0,
            "no-inst 0 < clamps 0");
        Check("aa-chain-maxidx-fallback",
            SkirtUiStepperLogic.ResolveChainMaxIndex(0) == 63 &&
            SkirtUiStepperLogic.ResolveChainMaxIndex(12) == 11 &&
            SkirtUiStepperLogic.ResolveChainMaxIndex(100) == 63,
            "maxIdx 0->63, 12->11, 100->63");

        // Auto action -> -1
        Check("aa-chain-auto-action",
            SkirtUiStepperLogic.StepChainIndex(5, -1, 12, true, SkirtUiStepperLogic.StepperStep.Auto) == -1,
            "[Auto] -> -1");
        Check("aa-chain-auto-action-already",
            SkirtUiStepperLogic.StepChainIndex(-1, 3, 12, true, SkirtUiStepperLogic.StepperStep.Auto) == -1,
            "already auto stays -1");
    }

    private static void TestOuterPushInactiveReason()
    {
        BodyColliderPartMask armsHands =
            BodyColliderPartMask.ForearmL | BodyColliderPartMask.ForearmR |
            BodyColliderPartMask.HandL | BodyColliderPartMask.HandR;
        BodyColliderPartMask lowerBody =
            BodyColliderPartMask.Waist | BodyColliderPartMask.Pelvis |
            BodyColliderPartMask.ThighL | BodyColliderPartMask.ThighR;

        // 1. Toggle OFF (all off): no warning even if L2 off / no colliders.
        var rOff = SkirtUiStepperLogic.EvaluateOuterPushInactiveReason(
            false, false, false, BodyColliderPartMask.None, BodyColliderPartMask.None);
        Check("aa-outerpush-toggle-off-no-hint",
            rOff == SkirtUiStepperLogic.OuterPushInactiveReason.None,
            "button OFF -> no hint");

        // 2. Global L2 OFF (button ON, global disabled).
        var rGlobalL2 = SkirtUiStepperLogic.EvaluateOuterPushInactiveReason(
            true, false, true, armsHands, BodyColliderPartMask.None);
        Check("aa-outerpush-global-l2-off",
            rGlobalL2 == SkirtUiStepperLogic.OuterPushInactiveReason.SurfaceDeformOff,
            "global L2 off -> SurfaceDeformOff");

        // 3. Group L2 OFF.
        var rGroupL2 = SkirtUiStepperLogic.EvaluateOuterPushInactiveReason(
            true, true, false, armsHands, BodyColliderPartMask.None);
        Check("aa-outerpush-group-l2-off",
            rGroupL2 == SkirtUiStepperLogic.OuterPushInactiveReason.SurfaceDeformOff,
            "group L2 off -> SurfaceDeformOff");

        // 4. Forearm/Hand all OFF in group mask (L2 on, no mute).
        var rPartsOff = SkirtUiStepperLogic.EvaluateOuterPushInactiveReason(
            true, true, true, lowerBody, BodyColliderPartMask.None);
        Check("aa-outerpush-parts-all-off",
            rPartsOff == SkirtUiStepperLogic.OuterPushInactiveReason.OuterPusherCollidersOff,
            "forearm/hand absent from mask -> OuterPusherCollidersOff");

        // 5. Forearm/Hand all Muted (in mask but all present in disabledParts).
        var rPartsMute = SkirtUiStepperLogic.EvaluateOuterPushInactiveReason(
            true, true, true, armsHands, BodyColliderPartMask.OuterPusherParts);
        Check("aa-outerpush-parts-all-muted",
            rPartsMute == SkirtUiStepperLogic.OuterPushInactiveReason.OuterPusherCollidersOff,
            "forearm/hand all muted -> OuterPusherCollidersOff");

        // 6a. Some active: full arms/hands mask, no mute -> None.
        var rActive = SkirtUiStepperLogic.EvaluateOuterPushInactiveReason(
            true, true, true, armsHands, BodyColliderPartMask.None);
        Check("aa-outerpush-active",
            rActive == SkirtUiStepperLogic.OuterPushInactiveReason.None,
            "arms/hands active -> None");

        // 6b. Partial mute: only ForearmL muted, others remain -> still active -> None.
        var rPartialMute = SkirtUiStepperLogic.EvaluateOuterPushInactiveReason(
            true, true, true, armsHands, BodyColliderPartMask.ForearmL);
        Check("aa-outerpush-partial-mute-active",
            rPartialMute == SkirtUiStepperLogic.OuterPushInactiveReason.None,
            "one forearm muted, others active -> None");

        // 6c. Toggle ON, L2 on, but mask completely empty -> parts off reason.
        var rEmptyMask = SkirtUiStepperLogic.EvaluateOuterPushInactiveReason(
            true, true, true, BodyColliderPartMask.None, BodyColliderPartMask.None);
        Check("aa-outerpush-empty-mask",
            rEmptyMask == SkirtUiStepperLogic.OuterPushInactiveReason.OuterPusherCollidersOff,
            "empty mask -> OuterPusherCollidersOff");
    }
}
