extern alias JobOffline;

using System;
using SPCRSkirt.Core;

internal static partial class Program
{
    private static void TestColliderCompactAndRealJobAd6()
    {
        TestColliderCompactLogicPure();
        TestRealJobOfflineSuite();
    }

    private struct ArrayCompactSource : IColliderCompactSource
    {
        public bool[] Enabled;
        public bool[] SelfHand;
        public bool[] Inverse;
        public int[] Buffer;
        public int ReadCount;
        public int WriteCount;

        public bool IsEnabled(int index) { ReadCount++; return Enabled[index]; }
        public bool IsSelfHand(int index) { ReadCount++; return SelfHand[index]; }
        public bool IsInverse(int index) { ReadCount++; return Inverse[index]; }
        public void Write(int offset, int colliderIndex) { WriteCount++; Buffer[offset] = colliderIndex; }
    }

    private static void TestColliderCompactLogicPure()
    {
        // 1. Physical vs logical length contract
        bool lenOk = SkirtColliderCompactLogic.ComputeBufferLength(0) == 1
            && SkirtColliderCompactLogic.ComputeBufferLength(1) == 2
            && SkirtColliderCompactLogic.ComputeBufferLength(23) == 46;

        bool negThrew = false;
        try { SkirtColliderCompactLogic.ComputeBufferLength(-1); }
        catch (ArgumentOutOfRangeException) { negThrew = true; }

        bool ovfThrew = false;
        try { SkirtColliderCompactLogic.ComputeBufferLength(int.MaxValue); }
        catch (OverflowException) { ovfThrew = true; }

        // 2. Logical 0 colliders must never read or write dummy slot [0]
        var zeroSrc = new ArrayCompactSource
        {
            Enabled = new bool[0],
            SelfHand = new bool[0],
            Inverse = new bool[0],
            Buffer = new[] { -999 }
        };
        SkirtColliderCompactLogic.Compact(ref zeroSrc, 0, out int p0, out int e0);
        bool zeroOk = p0 == 0 && e0 == 0 && zeroSrc.ReadCount == 0 && zeroSrc.WriteCount == 0 && zeroSrc.Buffer[0] == -999;

        // 3. Hand-priority stable order for points (inverse kept), original order for edges/surfaces (inverse excluded)
        // Indices: 0(body), 1(LeftHand), 2(disabled RightHand), 3(inverse body), 4(RightHand), 5(disabled body), 6(inverse LeftHand)
        var mixSrc = new ArrayCompactSource
        {
            Enabled  = new[] { true,  true,  false, true,  true,  false, true  },
            SelfHand = new[] { false, true,  true,  false, true,  false, true  },
            Inverse  = new[] { false, false, false, true,  false, false, true  },
            Buffer   = new int[SkirtColliderCompactLogic.ComputeBufferLength(7)]
        };
        SkirtColliderCompactLogic.Compact(ref mixSrc, 7, out int pMix, out int eMix);
        // Expected point list [0..4]: [1, 4, 6, 0, 3] (SelfHand first in original order, then non-SelfHand, inverse kept, disabled skipped)
        bool ptOrderOk = pMix == 5
            && mixSrc.Buffer[0] == 1
            && mixSrc.Buffer[1] == 4
            && mixSrc.Buffer[2] == 6
            && mixSrc.Buffer[3] == 0
            && mixSrc.Buffer[4] == 3;
        // Expected edge/surface list [7..9]: [0, 1, 4] (enabled non-inverse in original ascending order)
        bool esOrderOk = eMix == 3
            && mixSrc.Buffer[7] == 0
            && mixSrc.Buffer[8] == 1
            && mixSrc.Buffer[9] == 4;

        Check("ad6-p2b-compact-pure-logic",
            lenOk && negThrew && ovfThrew && zeroOk && ptOrderOk && esOrderOk,
            $"len={lenOk} neg={negThrew} ovf={ovfThrew} zeroUntouched={zeroOk} ptOrder={ptOrderOk} esOrder={esOrderOk}");
    }

    private static bool TryRunNegativeProbeArg(string[] args)
    {
        if (args == null || args.Length == 0) return false;
        const string prefix = "--ad6-negative=";
        for (int i = 0; i < args.Length; ++i)
        {
            if (args[i] != null && args[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                string mode = args[i].Substring(prefix.Length);
                var result = JobOffline::SPCRSkirt.JobOfflineTests.JobOfflineVerification.RunNegativeExitCodeProbe(mode);
                Check(result.Name, result.Passed, result.Detail);
                Console.WriteLine(_failures == 0 ? "ALL TESTS PASS" : _failures + " TEST(S) FAILED");
                Environment.Exit(_failures == 0 ? 0 : 1);
                return true;
            }
        }
        return false;
    }

    private static void TestRealJobOfflineSuite()
    {
        var report = JobOffline::SPCRSkirt.JobOfflineTests.JobOfflineVerification.RunAll();

        bool expectedForceNet35 = false;
#if FORCE_NET35_SHIMS
        expectedForceNet35 = true;
#endif

        bool reportHeaderOk = report != null
            && report.DefinesValid
            && report.ForceNet35ShimsActive == expectedForceNet35
            && report.Checks != null
            && report.Checks.Length == 6;

        Check("ad6-r11-job-offline-assembly-contract",
            reportHeaderOk,
            report == null
                ? "report=null"
                : $"definesValid={report.DefinesValid} forceNet35={report.ForceNet35ShimsActive}/{expectedForceNet35} checks={report.Checks?.Length ?? 0}");

        if (report != null && report.Checks != null)
        {
            for (int i = 0; i < report.Checks.Length; ++i)
            {
                var c = report.Checks[i];
                Check(c.Name, c.Passed, c.Detail);
            }
        }
    }
}
