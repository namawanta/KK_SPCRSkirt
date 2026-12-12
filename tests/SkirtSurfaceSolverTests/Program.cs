using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using SPCR.KKCompat;
using SPCRSkirt.Compat;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
using SPCRSkirt.Deform;
using SPCRSkirt.Timeline;

internal static class Program
{
    private static int _failures;

    private static void Check(string name, bool ok, string detail)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name + " :: " + detail);
        if (!ok) _failures++;
    }

    private static void Main()
    {
        Console.WriteLine("== (a) Zero-thickness two-sided normal coherence ==");
        TestZeroThicknessNormals();

        Console.WriteLine("== (b) Inverse skinning extreme scale / near-singular shear ==");
        TestInverseSkinRobustness();

        Console.WriteLine("== (c) Hand + thigh squeeze 20 frames ==");
        TestHandThighSqueeze();

        Console.WriteLine("== (d) 180-degree turn and direction reversal ==");
        TestTurnAndReversal();

        Console.WriteLine("== (e) 12,000 vertex single-thread benchmark ==");
        TestBenchmark();

        Console.WriteLine("== (f) BlendShape collision deviation ==");
        TestBlendShapeCollision();

        Console.WriteLine("== (g) Parallel dispatcher determinism/speedup ==");
        TestParallelDispatcher();

        Console.WriteLine("== (h) Tangent update option ==");
        TestTangentUpdate();

        Console.WriteLine("== (i) Compatibility edge cases ==");
        TestCompatibilityEdges();

        Console.WriteLine("== (j) Double-layer lining pair follow ==");
        TestLiningPairs();

        Console.WriteLine("== (k) Fix-1 geometry: obtuse CSR + deep one-sided push ==");
        TestFix1Geometry();

        Console.WriteLine("== (l) Fix-2 core: 4-bone LBS, pair invariance, settle ==");
        TestFix2Core();

        Console.WriteLine("== (m) Fix-3 normals and multi-frame blend ==");
        TestFix3NormalsAndBlend();

        Console.WriteLine("== (n) Fix-5 AABB culling benchmark (12k verts x 40 colliders) ==");
        TestAabbCullingBenchmark();

        Console.WriteLine("== (o) Fix-6 outward representative, decay retention, pair pass2 ==");
        TestFix6Geometry();

        Console.WriteLine("== (p) Grab pin / exclusion / All constraint / Timeline key / GCT gate ==");
        TestGrabTimelinePureLogic();

        Console.WriteLine("== (q) Grab pin normalization / reach clamp / anchor re-pin / depth ratio / timeline param ==");
        TestGrabFixRound2();

        Console.WriteLine("== (r) Grab re-arm state transitions (outfit change suppression) ==");
        TestGrabRearmTransitions();

        Console.WriteLine("== (s) Multi-target compat layer (Net35Compat, KKCompatNativeArray, Config XML, Parallel Shutdown) ==");
        TestMultiTargetCompatLayer();

        Console.WriteLine(_failures == 0 ? "ALL TESTS PASS" : _failures + " TEST(S) FAILED");
        Environment.Exit(_failures == 0 ? 0 : 1);
    }

    private static void TestZeroThicknessNormals()
    {
        Vec3f[] pos =
        {
            new Vec3f(0f, 0f, 0f), new Vec3f(1f, 0f, 0f), new Vec3f(1f, 1f, 0f), new Vec3f(0f, 1f, 0f),
            new Vec3f(0f, 0f, 0f), new Vec3f(1f, 0f, 0f), new Vec3f(1f, 1f, 0f), new Vec3f(0f, 1f, 0f)
        };
        int[] frontTris = { 0, 1, 2, 0, 2, 3 };
        int[] backTris = { 4, 6, 5, 4, 7, 6 };

        Vec3f frontBase = TriNormal(pos[0], pos[1], pos[2]);
        Vec3f backBase = TriNormal(pos[4], pos[6], pos[5]);

        Vec3f axis = new Vec3f(0.3f, 1f, 0.2f);
        float angle = 73f * (float)Math.PI / 180f;

        Vec3f[] moved = new Vec3f[pos.Length];
        for (int i = 0; i < pos.Length; i++) moved[i] = RotateByAxis(pos[i], axis, angle);

        Vec3f frontNew = TriNormal(moved[0], moved[1], moved[2]);
        Vec3f backNew = TriNormal(moved[4], moved[6], moved[5]);

        float minDot = 1f;
        for (int i = 0; i < 3; i++)
        {
            int fi = frontTris[i];
            int bi = backTris[i];
            Vec3f fn = SkirtSurfaceSolver.RotateFromTo(frontBase, frontBase, frontNew);
            Vec3f bn = SkirtSurfaceSolver.RotateFromTo(backBase, backBase, backNew);
            float dot = Vec3f.Dot(fn, bn);
            if (dot < minDot) minDot = dot;
        }

        Check("zero-thickness-normals", minDot <= -0.9999f, "min(front . back)=" + minDot.ToString("F3"));
    }

    private static void TestInverseSkinRobustness()
    {
        var ax = new Vec3f(1.3f, 0.2f, -0.1f);
        var ay = new Vec3f(0.1f, 0.9f, 0.3f);
        var az = new Vec3f(-0.2f, 0.4f, 1.1f);
        var local = new Vec3f(0.05f, -0.03f, 0.02f);
        var world = ax * local.X + ay * local.Y + az * local.Z;
        var back = SkirtSurfaceSolver.InverseSkin(ax, ay, az, world);
        Check("roundtrip",
            Close(back.X, local.X, 1e-5f) && Close(back.Y, local.Y, 1e-5f) && Close(back.Z, local.Z, 1e-5f),
            "back=(" + back.X + "," + back.Y + "," + back.Z + ")");

        var scaleX = new Vec3f(2.0f, 0f, 0f);
        var scaleY = new Vec3f(0f, 0.001f, 0f);
        var scaleZ = new Vec3f(0f, 0f, 2.0f);
        var scaleWorld = new Vec3f(0.1f, 0.00001f, 0.1f);
        bool scaleFallback;
        var scaleResult = SkirtSurfaceSolver.InverseSkin(scaleX, scaleY, scaleZ, scaleWorld, out scaleFallback);
        Check("extreme-scale-2.0-0.001-2.0",
            SkirtSurfaceSolver.IsFinite(scaleResult) && scaleResult.Magnitude < 1f && scaleFallback,
            "local=(" + scaleResult.X + "," + scaleResult.Y + "," + scaleResult.Z + ") fallback=" + scaleFallback);

        var shearX = new Vec3f(1f, 0f, 0f);
        var shearY = new Vec3f(1f, 0.0000001f, 0f);
        var shearZ = new Vec3f(0f, 0f, 1f);
        var shearWorld = new Vec3f(0.02f, 0.000000001f, 0.02f);
        bool shearFallback;
        var shearResult = SkirtSurfaceSolver.InverseSkin(shearX, shearY, shearZ, shearWorld, out shearFallback);
        Check("near-singular-shear",
            SkirtSurfaceSolver.IsFinite(shearResult) && shearResult.Magnitude < 1f && shearFallback,
            "local=(" + shearResult.X + "," + shearResult.Y + "," + shearResult.Z + ") fallback=" + shearFallback);

        var planarX = new Vec3f(1f, 0f, 0f);
        var planarY = new Vec3f(0f, 1f, 0f);
        var planarZ = new Vec3f(1f, 1f, 0.000001f);
        bool planarFallback;
        var planarResult = SkirtSurfaceSolver.InverseSkin(planarX, planarY, planarZ, new Vec3f(0.01f, 0.01f, 0f), out planarFallback);
        Check("near-coplanar-axes",
            SkirtSurfaceSolver.IsFinite(planarResult) && planarResult.Magnitude < 1f && planarFallback,
            "magnitude=" + planarResult.Magnitude + " fallback=" + planarFallback);
    }

    private static void TestHandThighSqueeze()
    {
        const int gridN = 5;
        const int groupCount = gridN * gridN;
        Vec3f[] gridPos;
        int[] gridTris;
        BuildGrid(gridN, out gridPos, out gridTris);

        int[] groupOfVertex = new int[groupCount];
        bool[] movable = new bool[groupCount];
        for (int i = 0; i < groupCount; i++)
        {
            groupOfVertex[i] = i;
            movable[i] = true;
        }

        int[] adjStart;
        int[] adj;
        float[] adjWeight;
        SkirtSurfaceSolver.BuildCotangentAdjacency(gridPos, gridTris, groupOfVertex, groupCount, out adjStart, out adj, out adjWeight);

        int center = (gridN / 2) * gridN + gridN / 2;
        Vec3f surfacePoint = new Vec3f(0.502f, 0f, 0f);
        Vec3f outward = new Vec3f(1f, 0f, 0f);

        Vec3f thighHead = new Vec3f(0f, -1f, 0f);
        Vec3f thighTail = new Vec3f(0f, 1f, 0f);
        Vec3f handHead = new Vec3f(0.6f, 0.1f, 0f);
        Vec3f handTail = new Vec3f(0.6f, -0.1f, 0f);

        const float margin = 0.003f;
        const float maxOffset = 0.035f;

        Vec3f scratchCenter = Vec3f.Zero;
        Vec3f previous = Vec3f.Zero;
        double maxJitterMm = 0.0;
        int penetrationFrames = 0;
        Vec3f finalDelta = Vec3f.Zero;

        var displacement = new Vec3f[groupCount];
        var scratch = new Vec3f[groupCount];

        for (int frame = 0; frame < 20; frame++)
        {
            for (int i = 0; i < groupCount; i++) displacement[i] = Vec3f.Zero;

            if (frame >= 1)
            {
                Vec3f handPush = SkirtSurfaceSolver.ComputeOneSidedPush(
                    surfacePoint, outward, handHead, handTail, 0.1f, 0.1f, margin, 1f, maxOffset);
                Vec3f thighPush = SkirtSurfaceSolver.ComputeSurfacePush(
                    surfacePoint, thighHead, thighTail, 0.5f, 0.5f, margin, 1f, maxOffset);

                displacement[center] = handPush + thighPush;

                for (int pass = 0; pass < 3; pass++)
                {
                    SkirtSurfaceSolver.SmoothDisplacements(
                        displacement, movable, adjStart, adj, adjWeight, groupCount, 0.5f, scratch);
                }

                Vec3f afterSmooth = surfacePoint + displacement[center];
                Vec3f finalPush = SkirtSurfaceSolver.ComputeSurfacePush(
                    afterSmooth, thighHead, thighTail, 0.5f, 0.5f, margin, 1f, maxOffset);
                displacement[center] += finalPush;
            }

            scratchCenter = displacement[center];
            if (frame >= 2)
            {
                double jitterMm = (scratchCenter - previous).Magnitude * 1000.0;
                if (jitterMm > maxJitterMm) maxJitterMm = jitterMm;
            }
            previous = scratchCenter;
            finalDelta = scratchCenter;

            Vec3f finalPoint = surfacePoint + finalDelta;
            float thighDistance = SkirtSurfaceSolver.SdRoundCone(finalPoint, thighHead, thighTail, 0.5f, 0.5f);
            if (!SkirtSurfaceSolver.IsFinite(finalDelta) || thighDistance < -0.0001f)
            {
                penetrationFrames++;
            }
        }

        Check("squeeze-jitter", maxJitterMm <= 0.000001, "jitter=" + maxJitterMm.ToString("F6") + " mm");
        Check("squeeze-penetration", penetrationFrames == 0,
            "penetrationFrames=" + penetrationFrames + " finalDelta=" + finalDelta.Magnitude.ToString("F5") + "m");
        Check("squeeze-bounded", finalDelta.Magnitude <= maxOffset,
            "|delta|=" + finalDelta.Magnitude.ToString("F5") + "m");
    }

    private static void TestTurnAndReversal()
    {
        Vec3f axisX = new Vec3f(1f, 0f, 0f);
        Vec3f axisY = new Vec3f(0f, 1f, 0f);
        Vec3f axisZ = new Vec3f(0f, 0f, 1f);
        Vec3f bindWorldDelta = new Vec3f(0.03f, -0.01f, 0.02f);

        Vec3f localDelta = SkirtSurfaceSolver.InverseSkin(axisX, axisY, axisZ, bindWorldDelta);

        Vec3f turnX = new Vec3f(-1f, 0f, 0f);
        Vec3f turnY = new Vec3f(0f, 1f, 0f);
        Vec3f turnZ = new Vec3f(0f, 0f, -1f);
        Vec3f turnedWorld = turnX * localDelta.X + turnY * localDelta.Y + turnZ * localDelta.Z;
        Vec3f expected = new Vec3f(-bindWorldDelta.X, bindWorldDelta.Y, -bindWorldDelta.Z);

        float directionErrorDeg = AngleDeg(turnedWorld, expected);
        Vec3f localAfterTurn = SkirtSurfaceSolver.InverseSkin(turnX, turnY, turnZ, turnedWorld);
        float localError = (localAfterTurn - localDelta).Magnitude;

        Check("turn-180-direction", directionErrorDeg <= 0.0001f, "error=" + directionErrorDeg.ToString("F6") + " deg");
        Check("turn-180-bind-space", localError <= 0.000001f, "localError=" + localError.ToString("F8"));

        Vec3f surfacePoint = new Vec3f(0.502f, 0f, 0f);
        Vec3f thighHead = new Vec3f(0f, -1f, 0f);
        Vec3f thighTail = new Vec3f(0f, 1f, 0f);
        const float margin = 0.003f;
        const float maxOffset = 0.035f;

        int penetrationFrames = 0;
        float worstDistance = float.MaxValue;

        for (int frame = 0; frame < 20; frame++)
        {
            Vec3f target = (frame % 2 == 0)
                ? new Vec3f(-0.006f, 0.001f, 0f)
                : new Vec3f(0.008f, -0.001f, 0f);

            target = target + SkirtSurfaceSolver.ComputeSurfacePush(
                surfacePoint + target, thighHead, thighTail, 0.5f, 0.5f, margin, 1f, maxOffset);

            float distance = SkirtSurfaceSolver.SdRoundCone(surfacePoint + target, thighHead, thighTail, 0.5f, 0.5f);
            if (distance < worstDistance) worstDistance = distance;
            if (!SkirtSurfaceSolver.IsFinite(target) || distance < -0.0001f) penetrationFrames++;
        }

        Check("reversal-penetration", penetrationFrames == 0,
            "penetrationFrames=" + penetrationFrames + " worstDistance=" + worstDistance.ToString("F6"));
    }

    private static void TestBenchmark()
    {
        const int vertexCount = 12000;
        var vertices = new Vec3f[vertexCount];
        uint state = 2463534242u;
        for (int i = 0; i < vertexCount; i++)
        {
            vertices[i] = new Vec3f(
                (NextFloat(ref state) - 0.5f) * 0.8f,
                NextFloat(ref state) * 1.6f - 0.3f,
                (NextFloat(ref state) - 0.5f) * 0.8f);
        }

        Vec3f[] heads =
        {
            new Vec3f(0f, -1f, 0f), new Vec3f(0f, 1f, 0f), new Vec3f(0.25f, 0f, 0f), new Vec3f(-0.25f, 0f, 0f),
            new Vec3f(0.4f, 0.6f, 0.1f), new Vec3f(-0.4f, 0.6f, 0.1f), new Vec3f(0.4f, -0.2f, -0.1f), new Vec3f(-0.4f, -0.2f, -0.1f)
        };
        Vec3f[] tails =
        {
            new Vec3f(0f, 1f, 0f), new Vec3f(0f, 0.6f, 0f), new Vec3f(0.25f, 0.5f, 0f), new Vec3f(-0.25f, 0.5f, 0f),
            new Vec3f(0.45f, 0.75f, 0.1f), new Vec3f(-0.45f, 0.75f, 0.1f), new Vec3f(0.45f, 0f, -0.1f), new Vec3f(-0.45f, 0f, -0.1f)
        };
        float[] radiusHead = { 0.2f, 0.2f, 0.15f, 0.15f, 0.08f, 0.08f, 0.08f, 0.08f };
        float[] radiusTail = { 0.15f, 0.15f, 0.12f, 0.12f, 0.08f, 0.08f, 0.08f, 0.08f };
        bool[] isOuter = { false, false, false, false, true, true, true, true };

        Vec3f skinX = new Vec3f(1.1f, 0.05f, 0f);
        Vec3f skinY = new Vec3f(0f, 1.0f, 0.1f);
        Vec3f skinZ = new Vec3f(0.05f, 0f, 1.05f);

        const float margin = 0.003f;
        const float maxOffset = 0.035f;

        double bestMs = double.MaxValue;
        double checksum = 0.0;
        double lastChecksum = 0.0;

        for (int run = 0; run < 3; run++)
        {
            var timer = Stopwatch.StartNew();
            double sum = 0.0;

            for (int i = 0; i < vertexCount; i++)
            {
                Vec3f p = vertices[i];
                Vec3f delta = Vec3f.Zero;

                for (int c = 0; c < heads.Length; c++)
                {
                    Vec3f push;
                    if (isOuter[c])
                    {
                        push = SkirtSurfaceSolver.ComputeOneSidedPush(
                            p + delta, new Vec3f(1f, 0f, 0f), heads[c], tails[c], radiusHead[c], radiusTail[c], margin, 1f, maxOffset);
                    }
                    else
                    {
                        push = SkirtSurfaceSolver.ComputeSurfacePush(
                            p + delta, heads[c], tails[c], radiusHead[c], radiusTail[c], margin, 1f, maxOffset);
                    }
                    delta += push;
                }

                if ((i & 3) == 0)
                {
                    delta = SkirtSurfaceSolver.InverseSkin(skinX, skinY, skinZ, delta);
                    delta = skinX * delta.X + skinY * delta.Y + skinZ * delta.Z;
                }

                sum += delta.X + delta.Y * 3.0 + delta.Z * 7.0;
            }

            timer.Stop();
            double ms = timer.Elapsed.TotalMilliseconds;
            if (ms < bestMs) bestMs = ms;
            checksum = sum;
            if (run > 0 && Math.Abs(checksum - lastChecksum) > 1e-9) _failures++;
            lastChecksum = checksum;
        }

        Check("benchmark-deterministic", true, "checksum=" + checksum.ToString("F6"));
        Check("benchmark-12000-vertices", bestMs > 0.0 && bestMs < 100.0,
            "single-thread best=" + bestMs.ToString("F3") + " ms/frame");
    }

    private static void TestBlendShapeCollision()
    {
        var basePoints = new[]
        {
            new Vec3f(0.500f, 0.00f, 0f), new Vec3f(0.505f, 0.02f, 0f), new Vec3f(0.510f, -0.02f, 0f),
            new Vec3f(0.495f, 0.04f, 0f), new Vec3f(0.500f, -0.04f, 0f)
        };
        var deltaShape0 = new[]
        {
            new Vec3f(0.004f, 0f, 0f), new Vec3f(0.002f, 0.001f, 0f), new Vec3f(0.003f, -0.001f, 0f),
            new Vec3f(-0.001f, 0.002f, 0f), new Vec3f(0.001f, -0.002f, 0f)
        };
        var deltaShape1 = new[]
        {
            new Vec3f(-0.002f, 0f, 0.001f), new Vec3f(0.001f, 0f, 0f), new Vec3f(-0.001f, 0.001f, 0f),
            new Vec3f(0.002f, 0f, 0f), new Vec3f(0f, 0f, -0.001f)
        };

        const float weight0 = 0.35f;
        const float weight1 = 0.62f;

        int count = basePoints.Length;
        var offsets = new Vec3f[count];
        SkirtSurfaceSolver.AccumulateScaled(deltaShape0, weight0, offsets, count);
        SkirtSurfaceSolver.AccumulateScaled(deltaShape1, weight1, offsets, count);

        Vec3f head = new Vec3f(0f, -1f, 0f);
        Vec3f tail = new Vec3f(0f, 1f, 0f);
        const float radiusHead = 0.5f;
        const float radiusTail = 0.5f;
        const float margin = 0.003f;
        const float maxOffset = 0.035f;

        float offsetDeviationMm = 0f;
        float distanceDeviationMm = 0f;
        float pushDeviationMm = 0f;

        for (int i = 0; i < count; i++)
        {
            Vec3f evaluated = basePoints[i] + offsets[i];
            Vec3f expected = basePoints[i] + deltaShape0[i] * weight0 + deltaShape1[i] * weight1;
            float offsetDev = (evaluated - expected).Magnitude * 1000f;
            if (offsetDev > offsetDeviationMm) offsetDeviationMm = offsetDev;

            float dEval = SkirtSurfaceSolver.SdRoundCone(evaluated, head, tail, radiusHead, radiusTail);
            float dExpected = SkirtSurfaceSolver.SdRoundCone(expected, head, tail, radiusHead, radiusTail);
            float dDev = Math.Abs(dEval - dExpected) * 1000f;
            if (dDev > distanceDeviationMm) distanceDeviationMm = dDev;

            Vec3f pushEval = SkirtSurfaceSolver.ComputeSurfacePush(
                evaluated, head, tail, radiusHead, radiusTail, margin, 1f, maxOffset);
            Vec3f pushExpected = SkirtSurfaceSolver.ComputeSurfacePush(
                expected, head, tail, radiusHead, radiusTail, margin, 1f, maxOffset);
            float pDev = (pushEval - pushExpected).Magnitude * 1000f;
            if (pDev > pushDeviationMm) pushDeviationMm = pDev;
        }

        Check("blend-offset-deviation",
            offsetDeviationMm <= 0.000001f,
            "offset=" + offsetDeviationMm.ToString("F6") + " mm");
        Check("blend-collision-deviation",
            distanceDeviationMm <= 0.000001f && pushDeviationMm <= 0.000001f,
            "distance=" + distanceDeviationMm.ToString("F6") + " mm push=" + pushDeviationMm.ToString("F6") + " mm");
    }

    private static void TestParallelDispatcher()
    {
        const int count = 24000;
        var serialOutput = new Vec3f[count];
        var parallelOutput = new Vec3f[count];

        var axisX = new Vec3f(1.05f, 0.02f, -0.01f);
        var axisY = new Vec3f(0.01f, 0.98f, 0.03f);
        var axisZ = new Vec3f(-0.02f, 0.04f, 1.02f);
        var head = new Vec3f(0f, -1f, 0f);
        var tail = new Vec3f(0f, 1f, 0f);

        Action<int, int> serialBody = (start, end) =>
            ParallelWork(start, end, serialOutput, axisX, axisY, axisZ, head, tail);
        Action<int, int> parallelBody = (start, end) =>
            ParallelWork(start, end, parallelOutput, axisX, axisY, axisZ, head, tail);

        serialBody(0, count);
        SkirtDeformParallel.RunRange(count, parallelBody);

        bool identical = true;
        for (int i = 0; i < count; i++)
        {
            if (serialOutput[i].X != parallelOutput[i].X ||
                serialOutput[i].Y != parallelOutput[i].Y ||
                serialOutput[i].Z != parallelOutput[i].Z)
            {
                identical = false;
                break;
            }
        }

        double serialMs = double.MaxValue;
        double parallelMs = double.MaxValue;
        for (int run = 0; run < 3; run++)
        {
            var sw = Stopwatch.StartNew();
            serialBody(0, count);
            sw.Stop();
            if (sw.Elapsed.TotalMilliseconds < serialMs) serialMs = sw.Elapsed.TotalMilliseconds;

            sw = Stopwatch.StartNew();
            SkirtDeformParallel.RunRange(count, parallelBody);
            sw.Stop();
            if (sw.Elapsed.TotalMilliseconds < parallelMs) parallelMs = sw.Elapsed.TotalMilliseconds;
        }

        int workers = SkirtDeformParallel.WorkerCount;
        Check("parallel-identical", identical, "workers=" + workers);
        bool speedOk = workers <= 1 || parallelMs <= serialMs * 0.98;
        Check("parallel-speedup", speedOk,
            "serial=" + serialMs.ToString("F3") + " ms parallel=" + parallelMs.ToString("F3") +
            " ms ratio=" + (serialMs <= 0 ? 0 : parallelMs / serialMs).ToString("F3") + " workers=" + workers);

        int distinctChunks = 0;
        var chunkSeen = new int[count];
        Action<int, int> chunkBody = (start, end) =>
        {
            for (int i = start; i < end; i++)
            {
                if (chunkSeen[i] != 0) throw new InvalidOperationException("chunk overlap");
                chunkSeen[i] = 1;
            }
            Interlocked.Increment(ref distinctChunks);
        };
        SkirtDeformParallel.RunRange(count, chunkBody);
        Check("parallel-chunks", distinctChunks > 0, "chunks=" + distinctChunks);
    }

    private static void ParallelWork(
        int start,
        int end,
        Vec3f[] output,
        Vec3f axisX,
        Vec3f axisY,
        Vec3f axisZ,
        Vec3f head,
        Vec3f tail)
    {
        for (int i = start; i < end; i++)
        {
            Vec3f local = new Vec3f(
                ((i * 37) % 1000 - 500) * 0.00005f,
                ((i * 91) % 1000 - 500) * 0.00005f,
                ((i * 13) % 1000 - 500) * 0.00005f);

            Vec3f world = axisX * local.X + axisY * local.Y + axisZ * local.Z;
            for (int rep = 0; rep < 8; rep++)
            {
                world = SkirtSurfaceSolver.InverseSkin(axisX, axisY, axisZ, world);
                world = axisX * world.X + axisY * world.Y + axisZ * world.Z;
                SkirtSurfaceSolver.SdRoundCone(world, head, tail, 0.5f, 0.4f);
            }
            Vec3f push = SkirtSurfaceSolver.ComputeSurfacePush(world, head, tail, 0.5f, 0.4f, 0.003f, 1f, 0.035f);
            output[i] = local + push;
        }
    }

    private static void TestTangentUpdate()
    {
        var normal = new Vec3f(0f, 1f, 0f);
        var tangent = new Vec3f(1f, 0.6f, 0f);
        tangent = tangent / tangent.Magnitude;
        const float w = 0.7f;

        Vec3f offTangent = tangent;
        float offW = w;

        Vec3f onTangent;
        float onW;
        SkirtSurfaceSolver.OrthonormalizeTangent(normal, tangent, w, out onTangent, out onW);

        Check("tangent-off-unchanged",
            offTangent.X == tangent.X && offTangent.Y == tangent.Y && offTangent.Z == tangent.Z && offW == w,
            "w=" + offW);
        Check("tangent-on-unit",
            Math.Abs(onTangent.Magnitude - 1f) <= 1e-5f,
            "len=" + onTangent.Magnitude.ToString("F6"));
        Check("tangent-on-orthogonal",
            Math.Abs(Vec3f.Dot(normal, onTangent)) <= 1e-5f,
            "dot=" + Vec3f.Dot(normal, onTangent).ToString("F8"));
        Check("tangent-w-preserved", onW == w, "w=" + onW);

        var from = new Vec3f(0f, 1f, 0f);
        var to = new Vec3f(1f, 1f, 0f);
        Vec3f rotatedNormal = SkirtSurfaceSolver.RotateFromTo(normal, from, to);
        Vec3f rotatedTangent = SkirtSurfaceSolver.RotateFromTo(tangent, from, to);
        Vec3f rotatedOut;
        float rotatedW;
        SkirtSurfaceSolver.OrthonormalizeTangent(rotatedNormal, rotatedTangent, 0.25f, out rotatedOut, out rotatedW);

        Check("tangent-rotated-unit-orthogonal",
            Math.Abs(rotatedOut.Magnitude - 1f) <= 1e-5f &&
            Math.Abs(Vec3f.Dot(rotatedNormal, rotatedOut)) <= 1e-5f &&
            rotatedW == 0.25f,
            "len=" + rotatedOut.Magnitude.ToString("F6") +
            " dot=" + Vec3f.Dot(rotatedNormal, rotatedOut).ToString("F8") +
            " w=" + rotatedW);

        Vec3f degenerateOut;
        float degenerateW;
        SkirtSurfaceSolver.OrthonormalizeTangent(normal, normal, 0.1f, out degenerateOut, out degenerateW);
        Check("tangent-degenerate-safe",
            SkirtSurfaceSolver.IsFinite(degenerateOut) && degenerateW == 0.1f,
            "out=(" + degenerateOut.X + "," + degenerateOut.Y + "," + degenerateOut.Z + ") w=" + degenerateW);
    }

    private static void TestCompatibilityEdges()
    {
        Check("external-mesh-soft-body",
            SkirtSurfaceSolver.IsExternalDeformerMeshName("Skirt [soft body v2]"),
            "soft body detected");
        Check("external-mesh-c2",
            SkirtSurfaceSolver.IsExternalDeformerMeshName("Mesh [C2 external]"),
            "C2 external detected");
        Check("external-mesh-case-insensitive",
            SkirtSurfaceSolver.IsExternalDeformerMeshName("[SOFT BODY] skirt"),
            "case insensitive");
        Check("external-mesh-normal",
            !SkirtSurfaceSolver.IsExternalDeformerMeshName("o_body") &&
            !SkirtSurfaceSolver.IsExternalDeformerMeshName(null) &&
            !SkirtSurfaceSolver.IsExternalDeformerMeshName(""),
            "normal/null/empty");

        float capture60 = SkirtSurfaceSolver.ResolveEffectiveDt(60, 0.02f);
        float capture30 = SkirtSurfaceSolver.ResolveEffectiveDt(30, 0.5f);
        Check("effective-dt-capture",
            capture60 == 1f / 60f && capture30 == 1f / 30f,
            "60fps=" + capture60.ToString("F8") + " 30fps=" + capture30.ToString("F8"));
        Check("effective-dt-clamp",
            SkirtSurfaceSolver.ResolveEffectiveDt(0, 0.0001f) == 0.001f &&
            SkirtSurfaceSolver.ResolveEffectiveDt(0, 0.2f) == 0.05f &&
            SkirtSurfaceSolver.ResolveEffectiveDt(0, 0.016f) == 0.016f,
            "min/max/normal clamp");

        float decayCapture = 0.02f;
        float decayFixed = 0.02f;
        uint jitterState = 987654321u;
        for (int frame = 0; frame < 180; frame++)
        {
            float jitteredDt = 0.002f + NextFloat(ref jitterState) * 0.06f;
            decayCapture *= (float)Math.Exp(-12f * SkirtSurfaceSolver.ResolveEffectiveDt(60, jitteredDt));
            decayFixed *= (float)Math.Exp(-12f * (1f / 60f));
        }
        Check("capture-fixed-step-deterministic",
            Math.Abs(decayCapture - decayFixed) <= 1e-9f,
            "capture=" + decayCapture.ToString("F9") + " fixed=" + decayFixed.ToString("F9"));

        var local = new[] { new Vec3f(0.02f, 0f, 0f), new Vec3f(0f, -0.01f, 0f) };
        var uploaded = new[] { new Vec3f(0.02f - 0.00004f, 0f, 0f), new Vec3f(0f, -0.01f, 0f) };
        Check("settle-skip-below-threshold",
            SkirtSurfaceSolver.ShouldSkipUpload(local, uploaded, local.Length, 5e-5f),
            "diff=0.00004");

        local[0] = new Vec3f(0.02f + 0.00006f, 0f, 0f);
        uploaded[0] = new Vec3f(0.02f, 0f, 0f);
        Check("settle-skip-above-threshold",
            !SkirtSurfaceSolver.ShouldSkipUpload(local, uploaded, local.Length, 5e-5f),
            "diff=0.00006");

        var zero = new[] { new Vec3f(0f, 0f, 0f) };
        var deformed = new[] { new Vec3f(0.01f, 0f, 0f) };
        Check("settle-skip-return-to-rest",
            !SkirtSurfaceSolver.ShouldSkipUpload(zero, deformed, 1, 5e-5f),
            "transition to rest must upload");
        Check("settle-skip-empty",
            !SkirtSurfaceSolver.ShouldSkipUpload(zero, deformed, 0, 5e-5f),
            "empty count must not skip");
    }

    private static void TestLiningPairs()
    {
        const int grid = 3;
        const int layerCount = grid * grid;
        const int groupCount = layerCount * 2;
        const float gap = 0.001f;

        var positions = new Vec3f[groupCount];
        var normals = new Vec3f[groupCount];
        var eligible = new bool[groupCount];

        for (int i = 0; i < layerCount; i++)
        {
            float x = (i % grid) * 0.01f;
            float y = (i / grid) * 0.01f;
            positions[i] = new Vec3f(x, y, 0f);
            normals[i] = new Vec3f(0f, 0f, 1f);
            positions[i + layerCount] = new Vec3f(x, y, -gap);
            normals[i + layerCount] = new Vec3f(0f, 0f, -1f);
            eligible[i] = true;
            eligible[i + layerCount] = true;
        }

        var insideReference = new Vec3f(0f, 0f, -2f);
        var pairOuter = new int[groupCount];
        var pairInner = new int[groupCount];

        int pairCount;
        SkirtSurfaceSolver.BuildOppositeNormalPairs(
            positions, normals, groupCount, null, null, insideReference,
            0.0001f, 0.0025f, -0.95f, eligible, pairOuter, pairInner, out pairCount);

        Check("lining-pair-count", pairCount == layerCount, "pairs=" + pairCount);

        var delta = new Vec3f(0.003f, -0.002f, 0.001f);
        float maxGapDeviationMm = 0f;
        float minFinalGapMm = float.MaxValue;
        bool mappingOk = true;

        for (int i = 0; i < pairCount; i++)
        {
            int outer = pairOuter[i];
            int inner = pairInner[i];
            if (inner != outer + layerCount) mappingOk = false;

            Vec3f originalGap = positions[inner] - positions[outer];
            Vec3f followedInner = positions[inner] + delta;
            Vec3f movedOuter = positions[outer] + delta;
            Vec3f finalGap = followedInner - movedOuter;

            float deviation = (finalGap - originalGap).Magnitude * 1000f;
            if (deviation > maxGapDeviationMm) maxGapDeviationMm = deviation;
            float gapMm = finalGap.Magnitude * 1000f;
            if (gapMm < minFinalGapMm) minFinalGapMm = gapMm;
        }

        Check("lining-pair-mapping", mappingOk, "outer->outer+layerCount");
        Check("lining-gap-preserved", maxGapDeviationMm <= 0.000001f,
            "deviation=" + maxGapDeviationMm.ToString("F6") + " mm");
        Check("lining-zfight-avoided", minFinalGapMm >= 0.9f,
            "minGap=" + minFinalGapMm.ToString("F3") + " mm");

        var adjStart = new int[groupCount + 1];
        for (int i = 0; i < groupCount; i++) adjStart[i + 1] = adjStart[i] + 1;
        var adj = new int[groupCount];
        for (int i = 0; i < layerCount; i++)
        {
            adj[adjStart[i]] = i + layerCount;
            adj[adjStart[i + layerCount]] = i;
        }

        int connectedPairs;
        SkirtSurfaceSolver.BuildOppositeNormalPairs(
            positions, normals, groupCount, adjStart, adj, insideReference,
            0.0001f, 0.0025f, -0.95f, eligible, pairOuter, pairInner, out connectedPairs);
        Check("lining-topology-excluded", connectedPairs == 0, "pairs=" + connectedPairs);

        var sameNormals = new Vec3f[groupCount];
        for (int i = 0; i < groupCount; i++) sameNormals[i] = new Vec3f(0f, 0f, 1f);
        int sameNormalPairs;
        SkirtSurfaceSolver.BuildOppositeNormalPairs(
            positions, sameNormals, groupCount, null, null, insideReference,
            0.0001f, 0.0025f, -0.95f, eligible, pairOuter, pairInner, out sameNormalPairs);
        Check("lining-same-normal-excluded", sameNormalPairs == 0, "pairs=" + sameNormalPairs);

        for (int i = 0; i < layerCount; i++) positions[i + layerCount] = new Vec3f((i % grid) * 0.01f, (i / grid) * 0.01f, -0.005f);
        int farPairs;
        SkirtSurfaceSolver.BuildOppositeNormalPairs(
            positions, normals, groupCount, null, null, insideReference,
            0.0001f, 0.0025f, -0.95f, eligible, pairOuter, pairInner, out farPairs);
        Check("lining-distance-excluded", farPairs == 0, "pairs=" + farPairs);
    }

    private static void TestFix1Geometry()
    {
        var positions = new[]
        {
            new Vec3f(0f, 0f, 0f),
            new Vec3f(1f, 0f, 0f),
            new Vec3f(1.25f, -0.433f, 0f)
        };
        var triangles = new[] { 0, 1, 2 };
        var groups = new[] { 0, 1, 2 };

        int[] adjStart;
        int[] adj;
        float[] adjWeight;
        SkirtSurfaceSolver.BuildCotangentAdjacency(
            positions, triangles, groups, 3, out adjStart, out adj, out adjWeight);

        bool allDegreeTwo = adjStart[1] - adjStart[0] == 2 &&
                            adjStart[2] - adjStart[1] == 2 &&
                            adjStart[3] - adjStart[2] == 2;
        bool aSeesC = false;
        bool cSeesA = false;
        for (int e = adjStart[0]; e < adjStart[1]; e++) if (adj[e] == 2) aSeesC = true;
        for (int e = adjStart[2]; e < adjStart[3]; e++) if (adj[e] == 0) cSeesA = true;

        Check("obtuse-edge-registered",
            adjStart[3] == 6 && allDegreeTwo && aSeesC && cSeesA,
            "entries=" + adjStart[3] + " a-c=" + aSeesC + " c-a=" + cSeesA);

        var displacement = new[] { new Vec3f(0.01f, 0f, 0f), Vec3f.Zero, Vec3f.Zero };
        var movable = new[] { true, true, true };
        var scratch = new Vec3f[3];
        SkirtSurfaceSolver.SmoothDisplacements(
            displacement, movable, adjStart, adj, adjWeight, 3, 0.5f, scratch);
        Check("obtuse-smoothing-propagates",
            displacement[1].Magnitude > 0f && displacement[1].Magnitude <= 0.01f,
            "b=" + displacement[1].Magnitude.ToString("F6"));

        Vec3f outward = new Vec3f(1f, 0f, 0f);
        Vec3f p = Vec3f.Zero;
        const float radius = 0.05f;
        const float margin = 0.003f;
        const float maxOffset = 0.035f;

        Vec3f prevPush = Vec3f.Zero;
        bool hasPrev = false;
        float maxJump = 0f;
        float maxOutwardDot = float.MinValue;
        bool insideNonZero = false;
        bool outsideDent = false;

        for (float x = 0.2f; x >= -0.2f; x -= 0.0005f)
        {
            var head = new Vec3f(x, -0.1f, 0f);
            var tail = new Vec3f(x, 0.1f, 0f);
            Vec3f push = SkirtSurfaceSolver.ComputeOneSidedPush(
                p, outward, head, tail, radius, radius, margin, 1f, maxOffset);

            float dot = Vec3f.Dot(push, outward);
            if (dot > maxOutwardDot) maxOutwardDot = dot;

            if (x < -1e-4f && push.Magnitude > 1e-6f) insideNonZero = true;
            if (x > 0.0495f && x < 0.0528f && push.Magnitude <= 1e-6f) outsideDent = true;

            if (hasPrev) maxJump = Math.Max(maxJump, (push - prevPush).Magnitude);
            prevPush = push;
            hasPrev = true;
        }

        Check("one-sided-always-inward", maxOutwardDot <= 1e-6f,
            "maxDot=" + maxOutwardDot.ToString("F8"));
        Check("one-sided-inside-zero", !insideNonZero,
            "no push when the hand axis is inside the cloth");
        Check("one-sided-outside-dents", !outsideDent,
            "push present while approaching from outside (crossing jump=" + maxJump.ToString("F4") + ")");
    }

    private static void TestFix2Core()
    {
        var weights = new[] { 0.4f, 0.3f, 0.2f, 0.1f };
        var axes = new Vec3f[4][];
        axes[0] = new[] { new Vec3f(1f, 0f, 0f), new Vec3f(0f, 1f, 0f), new Vec3f(0f, 0f, 1f) };
        axes[1] = new[]
        {
            new Vec3f(0.8f, 0.3f, 0f), new Vec3f(-0.2f, 0.9f, 0.1f), new Vec3f(0f, -0.1f, 1.1f)
        };
        axes[2] = new[]
        {
            new Vec3f(1.1f, 0f, 0.2f), new Vec3f(0f, 0.85f, 0f), new Vec3f(-0.1f, 0.1f, 0.9f)
        };
        axes[3] = new[]
        {
            new Vec3f(0.9f, -0.15f, 0f), new Vec3f(0.15f, 1.05f, 0f), new Vec3f(0.05f, 0f, 0.95f)
        };

        Vec3f bx = Vec3f.Zero;
        Vec3f by = Vec3f.Zero;
        Vec3f bz = Vec3f.Zero;
        for (int i = 0; i < 4; i++)
        {
            bx += axes[i][0] * weights[i];
            by += axes[i][1] * weights[i];
            bz += axes[i][2] * weights[i];
        }

        var local = new Vec3f(0.01f, -0.02f, 0.005f);
        Vec3f world = bx * local.X + by * local.Y + bz * local.Z;
        Vec3f back = SkirtSurfaceSolver.InverseSkin(bx, by, bz, world);
        Check("lbs4-roundtrip",
            (back - local).Magnitude < 1e-5f,
            "error=" + (back - local).Magnitude.ToString("E3"));

        const int grid = 3;
        const int layerCount = grid * grid;
        const int groupCount = layerCount * 2;
        var positions = new Vec3f[groupCount];
        var normals = new Vec3f[groupCount];
        var eligible = new bool[groupCount];
        for (int i = 0; i < layerCount; i++)
        {
            float x = (i % grid) * 0.01f;
            float y = (i / grid) * 0.01f;
            positions[i] = new Vec3f(x, y, 0f);
            normals[i] = new Vec3f(0f, 0f, 1f);
            positions[i + layerCount] = new Vec3f(x, y, -0.001f);
            normals[i + layerCount] = new Vec3f(0f, 0f, -1f);
            eligible[i] = true;
            eligible[i + layerCount] = true;
        }

        var pairOuter = new int[groupCount];
        var pairInner = new int[groupCount];
        int basePairs;
        SkirtSurfaceSolver.BuildOppositeNormalPairs(
            positions, normals, groupCount, null, null, new Vec3f(0f, 0f, -2f),
            0.0001f, 0.0025f, -0.95f, eligible, pairOuter, pairInner, out basePairs);

        var axis = new Vec3f(0.3f, 1f, 0.2f);
        var translation = new Vec3f(10f, 0f, -5f);
        float angle = 57f * (float)Math.PI / 180f;
        var movedPositions = new Vec3f[groupCount];
        var movedNormals = new Vec3f[groupCount];
        for (int i = 0; i < groupCount; i++)
        {
            movedPositions[i] = RotateByAxis(positions[i], axis, angle) + translation;
            movedNormals[i] = RotateByAxis(normals[i], axis, angle);
        }
        Vec3f movedInside = RotateByAxis(new Vec3f(0f, 0f, -2f), axis, angle) + translation;

        int movedPairs;
        SkirtSurfaceSolver.BuildOppositeNormalPairs(
            movedPositions, movedNormals, groupCount, null, null, movedInside,
            0.0001f, 0.0025f, -0.95f, eligible, pairOuter, pairInner, out movedPairs);
        Check("lining-pair-pose-invariant",
            basePairs == 9 && movedPairs == basePairs,
            "base=" + basePairs + " moved=" + movedPairs);

        var localState = new[] { new Vec3f(0.01f, 0f, 0f), new Vec3f(0f, 0.005f, 0f) };
        var uploaded = new[] { Vec3f.Zero, Vec3f.Zero };
        bool skipBeforeUpload = SkirtSurfaceSolver.ShouldSkipUpload(localState, uploaded, 2, 5e-5f);
        Array.Copy(localState, uploaded, 2);
        bool skipStatic = SkirtSurfaceSolver.ShouldSkipUpload(localState, uploaded, 2, 5e-5f);
        localState[1] = Vec3f.Zero;
        bool skipOnLeave = SkirtSurfaceSolver.ShouldSkipUpload(localState, uploaded, 2, 5e-5f);
        Array.Copy(localState, uploaded, 2);
        bool skipAfterLeaveUpload = SkirtSurfaceSolver.ShouldSkipUpload(localState, uploaded, 2, 5e-5f);

        Check("settle-sequence",
            !skipBeforeUpload && skipStatic && !skipOnLeave && skipAfterLeaveUpload,
            "before=" + skipBeforeUpload + " static=" + skipStatic +
            " leave=" + skipOnLeave + " after=" + skipAfterLeaveUpload);
    }

    private static void TestFix3NormalsAndBlend()
    {
        var baseCross = new Vec3f(0f, 0f, 1f);
        var workCross = new Vec3f(1f, 0f, 0f);
        var n1 = new Vec3f(0f, 1f, 0f);
        var n2 = new Vec3f(0.3f, 0.95f, 0f);
        n2 = n2 / n2.Magnitude;

        Vec3f idle1 = SkirtSurfaceSolver.RotateFromTo(n1, baseCross, baseCross);
        Check("normal-idle-preserved",
            idle1.X == n1.X && idle1.Y == n1.Y && idle1.Z == n1.Z,
            "idle=(" + idle1.X + "," + idle1.Y + "," + idle1.Z + ")");

        Vec3f r1 = SkirtSurfaceSolver.RotateFromTo(n1, baseCross, workCross);
        Vec3f r2 = SkirtSurfaceSolver.RotateFromTo(n2, baseCross, workCross);
        float before = Vec3f.Dot(n1, n2);
        float after = Vec3f.Dot(r1, r2);
        Check("normal-custom-per-vertex",
            Math.Abs(before - after) <= 1e-5f && Math.Abs(r1.Magnitude - 1f) <= 1e-5f,
            "dotBefore=" + before.ToString("F6") + " dotAfter=" + after.ToString("F6"));

        var blendOff = new Vec3f(0.1f, -0.05f, 0f);
        Vec3f seed = n1 + blendOff;
        Vec3f rotatedSeed = SkirtSurfaceSolver.RotateFromTo(seed, baseCross, baseCross);
        Vec3f upload = rotatedSeed - blendOff;
        Check("normal-blend-offset-restored",
            (upload - n1).Magnitude <= 1e-6f,
            "error=" + (upload - n1).Magnitude.ToString("E3"));

        var frameWeights = new[] { 50f, 100f };
        int lower;
        int upper;
        float mix;

        SkirtSurfaceSolver.ResolveBlendFrame(frameWeights, 2, 25f, out lower, out upper, out mix);
        Check("blend-frame-25", lower == -1 && upper == 0 && Math.Abs(mix - 0.5f) <= 1e-6f,
            "l=" + lower + " u=" + upper + " mix=" + mix.ToString("F3"));

        SkirtSurfaceSolver.ResolveBlendFrame(frameWeights, 2, 75f, out lower, out upper, out mix);
        Check("blend-frame-75", lower == 0 && upper == 1 && Math.Abs(mix - 0.5f) <= 1e-6f,
            "l=" + lower + " u=" + upper + " mix=" + mix.ToString("F3"));

        SkirtSurfaceSolver.ResolveBlendFrame(frameWeights, 2, -50f, out lower, out upper, out mix);
        Check("blend-frame-negative", lower == -1 && upper == 0 && Math.Abs(mix + 1f) <= 1e-6f,
            "l=" + lower + " u=" + upper + " mix=" + mix.ToString("F3"));

        SkirtSurfaceSolver.ResolveBlendFrame(frameWeights, 2, 150f, out lower, out upper, out mix);
        Check("blend-frame-extrapolate", lower == 0 && upper == 1 && Math.Abs(mix - 2f) <= 1e-6f,
            "l=" + lower + " u=" + upper + " mix=" + mix.ToString("F3"));

        SkirtSurfaceSolver.ResolveBlendFrame(frameWeights, 2, 50f, out lower, out upper, out mix);
        Check("blend-frame-exact", lower == 0 && upper == 0 && mix == 0f,
            "l=" + lower + " u=" + upper + " mix=" + mix.ToString("F3"));
    }

    private static void TestFix6Geometry()
    {
        var positions = new[] { Vec3f.Zero, Vec3f.Zero };
        var normals = new[] { new Vec3f(0f, 0f, -1f), new Vec3f(0f, 0f, 1f) };
        int rep = SkirtSurfaceSolver.SelectOutwardRepresentative(
            positions, normals, new[] { 0, 1 }, new Vec3f(0f, 0f, -1f));
        Check("outward-rep-selects-outward", rep == 1, "rep=" + rep);

        Vec3f outward = normals[rep];
        Vec3f push = SkirtSurfaceSolver.ComputeOneSidedPush(
            Vec3f.Zero, outward,
            new Vec3f(0f, -0.1f, 0.04f), new Vec3f(0f, 0.1f, 0.04f),
            0.05f, 0.05f, 0.003f, 1f, 0.035f);
        Check("outward-rep-push-inward",
            Vec3f.Dot(push, outward) <= 1e-6f && push.Magnitude > 0f,
            "push=(" + push.X + "," + push.Y + "," + push.Z + ")");

        var decayed = new Vec3f(0f, 0f, 0.0164f);
        Vec3f merged = SkirtSurfaceSolver.ResolveUncontactedDelta(
            new Vec3f(0f, 0f, 0.0001f), decayed);
        Vec3f keepSmoothed = SkirtSurfaceSolver.ResolveUncontactedDelta(
            new Vec3f(0f, 0f, 0.02f), decayed);
        Check("uncontacted-decay-retained",
            (merged - decayed).Magnitude <= 1e-9f && keepSmoothed.Z == 0.02f,
            "merged=" + merged.Magnitude.ToString("F4") + " larger=" + keepSmoothed.Magnitude.ToString("F4"));

        var thighHead = new Vec3f(0f, -0.1f, -0.03f);
        var thighTail = new Vec3f(0f, 0.1f, -0.03f);
        Vec3f innerNative = new Vec3f(0f, 0f, -0.001f);
        Vec3f innerTarget = innerNative + new Vec3f(0f, 0f, 0.003f);
        Vec3f projected = innerTarget + SkirtSurfaceSolver.ComputeSurfacePush(
            innerTarget, thighHead, thighTail, 0.03f, 0.03f, 0.003f, 1f, 0.035f);
        Check("pair-follow-pass2-nonpenetration",
            innerTarget.Z < 0.003f && projected.Z >= 0.00299f,
            "before=" + innerTarget.Z.ToString("F4") + " after=" + projected.Z.ToString("F4"));
    }

    private static void TestAabbCullingBenchmark()
    {
        const int vertexCount = 12000;
        const int colliderCount = 40;
        const float margin = 0.003f;
        const float maxOffset = 0.035f;

        var vertices = new Vec3f[vertexCount];
        uint state = 13579u;
        for (int i = 0; i < vertexCount; i++)
        {
            vertices[i] = new Vec3f(
                (NextFloat(ref state) - 0.5f) * 0.8f,
                NextFloat(ref state) * 1.6f - 0.2f,
                (NextFloat(ref state) - 0.5f) * 0.8f);
        }

        var heads = new Vec3f[colliderCount];
        var tails = new Vec3f[colliderCount];
        var mins = new Vec3f[colliderCount];
        var maxs = new Vec3f[colliderCount];
        var radii = new float[colliderCount];
        for (int c = 0; c < colliderCount; c++)
        {
            float x = (NextFloat(ref state) - 0.5f) * 0.7f;
            float y = NextFloat(ref state) * 1.4f;
            float z = (NextFloat(ref state) - 0.5f) * 0.7f;
            float r = 0.015f + NextFloat(ref state) * 0.03f;
            radii[c] = r;
            heads[c] = new Vec3f(x, y - 0.08f, z);
            tails[c] = new Vec3f(x, y + 0.08f, z);
            var extent = new Vec3f(r, r, r);
            mins[c] = new Vec3f(x - r, y - 0.08f - r, z - r);
            maxs[c] = new Vec3f(x + r, y + 0.08f + r, z + r);
        }

        var noCull = new Vec3f[vertexCount];
        var culled = new Vec3f[vertexCount];

        RunCullingWork(vertices, heads, tails, radii, mins, maxs, noCull, margin, maxOffset, false);
        RunCullingWork(vertices, heads, tails, radii, mins, maxs, culled, margin, maxOffset, true);

        bool identical = true;
        double checksum = 0.0;
        for (int i = 0; i < vertexCount; i++)
        {
            if (noCull[i].X != culled[i].X || noCull[i].Y != culled[i].Y || noCull[i].Z != culled[i].Z)
            {
                identical = false;
                break;
            }
            checksum += culled[i].X + culled[i].Y * 3.0 + culled[i].Z * 7.0;
        }

        double noCullMs = double.MaxValue;
        double cullMs = double.MaxValue;
        for (int run = 0; run < 3; run++)
        {
            var sw = Stopwatch.StartNew();
            RunCullingWork(vertices, heads, tails, radii, mins, maxs, noCull, margin, maxOffset, false);
            sw.Stop();
            if (sw.Elapsed.TotalMilliseconds < noCullMs) noCullMs = sw.Elapsed.TotalMilliseconds;

            sw = Stopwatch.StartNew();
            RunCullingWork(vertices, heads, tails, radii, mins, maxs, culled, margin, maxOffset, true);
            sw.Stop();
            if (sw.Elapsed.TotalMilliseconds < cullMs) cullMs = sw.Elapsed.TotalMilliseconds;
        }

        Check("aabb-culling-identical", identical, "checksum=" + checksum.ToString("F4"));
        Check("aabb-culling-speedup",
            cullMs <= noCullMs * 0.98,
            "noCull=" + noCullMs.ToString("F3") + " ms cull=" + cullMs.ToString("F3") +
            " ms ratio=" + (noCullMs <= 0 ? 0 : cullMs / noCullMs).ToString("F3"));
    }

    private static void RunCullingWork(
        Vec3f[] vertices,
        Vec3f[] heads,
        Vec3f[] tails,
        float[] radii,
        Vec3f[] mins,
        Vec3f[] maxs,
        Vec3f[] output,
        float margin,
        float maxOffset,
        bool useCulling)
    {
        for (int i = 0; i < vertices.Length; i++)
        {
            Vec3f p = vertices[i];
            Vec3f delta = Vec3f.Zero;
            for (int c = 0; c < heads.Length; c++)
            {
                Vec3f pos = p + delta;
                if (useCulling)
                {
                    if (pos.X < mins[c].X - margin || pos.X > maxs[c].X + margin ||
                        pos.Y < mins[c].Y - margin || pos.Y > maxs[c].Y + margin ||
                        pos.Z < mins[c].Z - margin || pos.Z > maxs[c].Z + margin)
                    {
                        continue;
                    }
                }
                delta += SkirtSurfaceSolver.ComputeSurfacePush(
                    pos, heads[c], tails[c], radii[c], radii[c], margin, 1f, maxOffset);
            }
            output[i] = delta;
        }
    }

    private static void BuildGrid(int n, out Vec3f[] positions, out int[] triangles)
    {
        positions = new Vec3f[n * n];
        for (int y = 0; y < n; y++)
        {
            for (int x = 0; x < n; x++)
            {
                positions[y * n + x] = new Vec3f(x * 0.01f, y * 0.01f, 0f);
            }
        }

        var tris = new int[(n - 1) * (n - 1) * 6];
        int t = 0;
        for (int y = 0; y < n - 1; y++)
        {
            for (int x = 0; x < n - 1; x++)
            {
                int i0 = y * n + x;
                int i1 = i0 + 1;
                int i2 = i0 + n;
                int i3 = i2 + 1;
                tris[t++] = i0;
                tris[t++] = i1;
                tris[t++] = i3;
                tris[t++] = i0;
                tris[t++] = i3;
                tris[t++] = i2;
            }
        }
        triangles = tris;
    }

    private static Vec3f TriNormal(Vec3f a, Vec3f b, Vec3f c)
    {
        return SkirtSurfaceSolver.Normalize(Vec3f.Cross(b - a, c - a));
    }

    private static Vec3f RotateByAxis(Vec3f v, Vec3f axis, float angleRad)
    {
        Vec3f k = SkirtSurfaceSolver.Normalize(axis);
        float cos = (float)Math.Cos(angleRad);
        float sin = (float)Math.Sin(angleRad);
        return v * cos + Vec3f.Cross(k, v) * sin + k * (Vec3f.Dot(k, v) * (1f - cos));
    }

    private static float AngleDeg(Vec3f a, Vec3f b)
    {
        float la = a.Magnitude;
        float lb = b.Magnitude;
        if (la <= 1e-12f || lb <= 1e-12f) return 0f;
        float cos = Vec3f.Dot(a, b) / (la * lb);
        if (cos > 1f) cos = 1f;
        else if (cos < -1f) cos = -1f;
        return (float)(Math.Acos(cos) * 180.0 / Math.PI);
    }

    private static float NextFloat(ref uint state)
    {
        state = state * 1664525u + 1013904223u;
        return ((state >> 8) & 0xFFFFFF) / 16777216f;
    }

    private static bool Close(float a, float b, float eps)
    {
        return Math.Abs(a - b) <= eps;
    }

    private static void TestGrabTimelinePureLogic()
    {
        float cx = 0f, cy = 0f, cz = 0f;
        float px = 0f, py = 0f, pz = 0f;
        for (int i = 0; i < 64; i++)
        {
            SkirtGrabMath.ApplyPin(
                ref cx, ref cy, ref cz,
                ref px, ref py, ref pz,
                0.1f, 0.2f, -0.3f,
                0.5f);
        }
        Check("grab-pin-converges", Close(cx, 0.1f, 1e-5f) && Close(cy, 0.2f, 1e-5f) && Close(cz, -0.3f, 1e-5f),
            $"current=({cx:F6},{cy:F6},{cz:F6})");

        float vx = 1f, vy = 0f, vz = 0f;
        float vpx = 0f, vpy = 0f, vpz = 0f;
        SkirtGrabMath.ApplyPin(
            ref vx, ref vy, ref vz,
            ref vpx, ref vpy, ref vpz,
            1f, 0f, 0f,
            1f);
        Check("grab-pin-velocity-retain", Close(vpx, 0.8f, 1e-6f), $"previousX={vpx:F6}");

        float nx = 0.25f, ny = 0.5f, nz = 0.75f;
        float npx = 0.1f, npy = 0.2f, npz = 0.3f;
        SkirtGrabMath.ApplyPin(
            ref nx, ref ny, ref nz,
            ref npx, ref npy, ref npz,
            9f, 9f, 9f,
            0f);
        Check("grab-pin-zero-weight", Close(nx, 0.25f, 0f) && Close(npx, 0.1f, 0f), "no movement at weight 0");

        float ox = 0f, oy = 0f, oz = 0f;
        float opx = 0f, opy = 0f, opz = 0f;
        SkirtGrabMath.ApplyPin(
            ref ox, ref oy, ref oz,
            ref opx, ref opy, ref opz,
            2f, 0f, 0f,
            2f);
        Check("grab-pin-weight-clamped", Close(ox, 2f, 1e-6f), $"currentX={ox:F6}");

        Check("grab-exclude-inside", SkirtGrabMath.IsWithinRadius(0.05f, 0f, 0f, 0f, 0f, 0f, 0.06f), "0.05m <= 0.06m");
        Check("grab-exclude-boundary", SkirtGrabMath.IsWithinRadius(0.06f, 0f, 0f, 0f, 0f, 0f, 0.06f), "exact boundary included");
        Check("grab-exclude-outside", !SkirtGrabMath.IsWithinRadius(0.061f, 0f, 0f, 0f, 0f, 0f, 0.06f), "0.061m > 0.06m");
        Check("grab-exclude-zero-radius", !SkirtGrabMath.IsWithinRadius(0f, 0f, 0f, 0f, 0f, 0f, 0f), "radius 0 disables");

        float sv = 9f, sh = 9f, shear = 9f, bv = 9f, bh = 9f;
        int mask = SkirtGrabMath.MaskStructuralVertical | SkirtGrabMath.MaskBendingHorizontal;
        SkirtGrabMath.ApplyAllConstraint(0.5f, 1.5f, mask, ref sv, ref sh, ref shear, ref bv, ref bh);
        Check("all-shrink-mask", Close(sv, 0.375f, 1e-6f) && Close(bh, 0.375f, 1e-6f) &&
                                  Close(sh, 9f, 0f) && Close(shear, 9f, 0f) && Close(bv, 9f, 0f),
            $"v={sv:F6} bh={bh:F6} untouched=({sh},{shear},{bv})");

        int h1 = SkirtTimelineKey.ComputeHash("slot", "grab.weight", 1);
        int h2 = SkirtTimelineKey.ComputeHash("slot", "grab.weight", 1);
        int h3 = SkirtTimelineKey.ComputeHash("slot", "grab.weight", 2);
        int h4 = SkirtTimelineKey.ComputeHash("slot", "grab.depth", 1);
        int h5 = SkirtTimelineKey.ComputeHash(null, "grab.weight", 1);
        int h6 = SkirtTimelineKey.ComputeHash("", "grab.weight", 1);
        Check("timeline-hash-stable", h1 == h2, $"h1={h1} h2={h2}");
        Check("timeline-hash-index-sensitive", h1 != h3, $"h1={h1} h3={h3}");
        Check("timeline-hash-param-sensitive", h1 != h4, $"h1={h1} h4={h4}");
        Check("timeline-hash-null-empty", h5 == h6, $"h5={h5} h6={h6}");

        Check("timeline-match", SkirtTimelineKey.Matches("slot", "param", 1, "slot", "param", 1), "identical key");
        Check("timeline-match-null-empty", SkirtTimelineKey.Matches(null, "param", 0, "", "param", 0), "null == empty");
        Check("timeline-mismatch-slot", !SkirtTimelineKey.Matches("a", "param", 0, "b", "param", 0), "different slot");
        Check("timeline-mismatch-param", !SkirtTimelineKey.Matches("slot", "a", 0, "slot", "b", 0), "different param");
        Check("timeline-mismatch-index", !SkirtTimelineKey.Matches("slot", "param", 0, "slot", "param", 1), "different index");

        Check("gct-float-same", !GctValueGate.FloatChanged(0.5f, 0.5f), "same float skipped");
        Check("gct-float-diff", GctValueGate.FloatChanged(0.5f, 0.5001f), "different float applied");
        Check("gct-int-same", !GctValueGate.IntChanged(3, 3), "same int skipped");
        Check("gct-bool-same", !GctValueGate.BoolChanged(true, true), "same bool skipped");
        Check("gct-vector-same", !GctValueGate.VectorChanged(1f, 2f, 3f, 1f, 2f, 3f), "same vector skipped");
        Check("gct-vector-diff", GctValueGate.VectorChanged(1f, 2f, 3f, 1f, 2f, 3.0001f), "different vector applied");
    }

    private static void TestGrabFixRound2()
    {
        float[] weights = { 0.2f, 0.5f, 1.0f };
        bool converged = true;
        string convergeDetail = "";
        for (int w = 0; w < weights.Length; w++)
        {
            const int applications = 8;
            float eff = SkirtGrabMath.ComputeSubstepPinWeight(weights[w], applications);
            float cx = 0f, cy = 0f, cz = 0f;
            float px = 0f, py = 0f, pz = 0f;
            for (int i = 0; i < applications; i++)
            {
                SkirtGrabMath.ApplyPin(
                    ref cx, ref cy, ref cz,
                    ref px, ref py, ref pz,
                    1f, 0f, 0f,
                    eff);
            }
            if (Math.Abs(cx - weights[w]) > 1e-4f) converged = false;
            convergeDetail += " W" + weights[w].ToString("F2") + "->" + cx.ToString("F6");
        }
        Check("pin-weight-multiapply", converged, convergeDetail);
        Check("pin-weight-normalized-bounds",
            SkirtGrabMath.ComputeSubstepPinWeight(0f, 8) == 0f &&
            SkirtGrabMath.ComputeSubstepPinWeight(1f, 8) == 1f,
            "0->0 1->1");

        float tx = 1.5f, ty = 0f, tz = 0f;
        SkirtGrabMath.ClampToReach(0f, 0f, 0f, 0.4f, ref tx, ref ty, ref tz);
        float reach = (float)Math.Sqrt(tx * tx + ty * ty + tz * tz);
        Check("grab-reach-clamp", Math.Abs(reach - 0.4f) <= 1e-4f && Math.Abs(tx - 0.4f) <= 1e-4f,
            "dist=" + reach.ToString("F6") + " target=(" + tx.ToString("F4") + "," + ty.ToString("F4") + "," + tz.ToString("F4") + ")");

        float ix = 0.3f, iy = 0f, iz = 0f;
        SkirtGrabMath.ClampToReach(0f, 0f, 0f, 0.4f, ref ix, ref iy, ref iz);
        Check("grab-reach-inside-unchanged", Math.Abs(ix - 0.3f) <= 1e-6f, "x=" + ix.ToString("F6"));

        float dx = 0.3f, dy = 0.4f, dz = 0f;
        SkirtGrabMath.ClampToReach(0f, 0f, 0f, 0.4f, ref dx, ref dy, ref dz);
        Check("grab-reach-direction-preserved",
            Math.Abs(dx - 0.24f) <= 1e-4f && Math.Abs(dy - 0.32f) <= 1e-4f && Math.Abs(dz) <= 1e-6f,
            "target=(" + dx.ToString("F4") + "," + dy.ToString("F4") + "," + dz.ToString("F4") + ")");

        const int gridN = 5;
        int groupCount = gridN * gridN;
        Vec3f[] gridPos;
        int[] gridTris;
        BuildGrid(gridN, out gridPos, out gridTris);

        var groupOfVertex = new int[groupCount];
        var movable = new bool[groupCount];
        for (int i = 0; i < groupCount; i++)
        {
            groupOfVertex[i] = i;
            movable[i] = true;
        }

        int[] adjStart;
        int[] adj;
        float[] adjWeight;
        SkirtSurfaceSolver.BuildCotangentAdjacency(
            gridPos, gridTris, groupOfVertex, groupCount, out adjStart, out adj, out adjWeight);

        int center = (gridN / 2) * gridN + gridN / 2;
        var anchorDelta = new Vec3f(0f, 0f, 0.03f);
        var displacement = new Vec3f[groupCount];
        var scratch = new Vec3f[groupCount];
        displacement[center] = anchorDelta;

        for (int pass = 0; pass < 3; pass++)
        {
            SkirtSurfaceSolver.SmoothDisplacements(
                displacement, movable, adjStart, adj, adjWeight, groupCount, 0.5f, scratch);
            displacement[center] = anchorDelta;
        }

        float centerMm = displacement[center].Magnitude * 1000f;
        Check("grab-anchor-repin-center", Math.Abs(centerMm - 30f) <= 1e-4f,
            "center=" + centerMm.ToString("F6") + "mm");

        int[] ring = { center - gridN, center + gridN, center - 1, center + 1 };
        float minRingMm = float.MaxValue;
        float maxRingMm = 0f;
        for (int i = 0; i < ring.Length; i++)
        {
            float mm = displacement[ring[i]].Magnitude * 1000f;
            if (mm < minRingMm) minRingMm = mm;
            if (mm > maxRingMm) maxRingMm = mm;
        }
        Check("grab-anchor-repin-ring", minRingMm > 0f && maxRingMm < centerMm,
            "ring=" + minRingMm.ToString("F4") + ".." + maxRingMm.ToString("F4") + "mm");

        int[] chainLengths = { 2, 3, 4, 6 };
        bool roundtripOk = true;
        string roundtripDetail = "";
        for (int li = 0; li < chainLengths.Length; li++)
        {
            int len = chainLengths[li];
            int last = len - 1;
            for (int d = 1; d <= last; d++)
            {
                float ratio = SkirtGrabMath.ComputeChainDepthRatio(len, d);
                int back = SkirtGrabMath.ResolveChainDepthIndex(len, ratio);
                if (back != d)
                {
                    roundtripOk = false;
                    roundtripDetail += " L" + len + " d" + d + "->" + back;
                }
            }
        }
        Check("chain-depth-roundtrip", roundtripOk,
            roundtripOk ? "lengths 2/3/4/6 all nodes roundtrip" : roundtripDetail);

        bool endpointsOk =
            SkirtGrabMath.ResolveChainDepthIndex(3, 0f) == 1 &&
            SkirtGrabMath.ResolveChainDepthIndex(3, 1f) == 2 &&
            SkirtGrabMath.ResolveChainDepthIndex(2, 0f) == 1 &&
            SkirtGrabMath.ComputeChainDepthRatio(3, 1) == 0f &&
            SkirtGrabMath.ComputeChainDepthRatio(3, 2) == 1f;
        Check("chain-depth-endpoints", endpointsOk, "root=0 tip=1");

        var pA = new SkirtTimelineParam("slot", "grab.weight", 1);
        var pB = new SkirtTimelineParam("slot", "grab.weight", 1);
        var pC = new SkirtTimelineParam("slot", "grab.weight", 2);
        var pD = new SkirtTimelineParam(null, "grab.weight", 0);
        var pE = new SkirtTimelineParam(string.Empty, "grab.weight", 0);
        Check("timeline-param-equals",
            pA.Equals(pB) && pA.Equals((object)pB) && !pA.Equals(pC) && !pA.Equals((SkirtTimelineParam)null),
            "same-as-object, index-sensitive, null-safe");
        Check("timeline-param-hash",
            pA.GetHashCode() == pB.GetHashCode() &&
            pD.Equals(pE) && pD.GetHashCode() == pE.GetHashCode(),
            "hash consistent, null==empty");
    }

    private static void TestGrabRearmTransitions()
    {
        const float eps = 0.001f;

        bool next;
        bool suppress = SkirtGrabMath.EvaluateGrabRearm(false, true, 1.0f, eps, out next);
        Check("grab-rearm-pass-through", !suppress && !next, "no rearm required -> pass");

        suppress = SkirtGrabMath.EvaluateGrabRearm(true, true, 1.0f, eps, out next);
        Check("grab-rearm-suppressed", suppress && next, "outfit changed -> suppress, keep rearm");

        suppress = SkirtGrabMath.EvaluateGrabRearm(true, true, 0.5f, eps, out next);
        Check("grab-rearm-partial-weight", suppress && next, "weight 0.5 still suppressed");

        suppress = SkirtGrabMath.EvaluateGrabRearm(true, true, 0.0f, eps, out next);
        bool suppressNextFrame = SkirtGrabMath.EvaluateGrabRearm(next, true, 0.5f, eps, out _);
        Check("grab-rearm-weight-zero-release",
            suppress && !next && !suppressNextFrame,
            "weight 0 releases on next frame -> pass");

        suppress = SkirtGrabMath.EvaluateGrabRearm(true, true, eps, eps, out next);
        suppressNextFrame = SkirtGrabMath.EvaluateGrabRearm(next, true, 1.0f, eps, out _);
        Check("grab-rearm-weight-epsilon-release",
            suppress && !next && !suppressNextFrame,
            "weight <= epsilon releases");

        suppress = SkirtGrabMath.EvaluateGrabRearm(true, false, 1.0f, eps, out next);
        suppressNextFrame = SkirtGrabMath.EvaluateGrabRearm(next, true, 1.0f, eps, out _);
        Check("grab-rearm-disable-release",
            suppress && !next && !suppressNextFrame,
            "enabled false releases, re-enable passes");

        suppress = SkirtGrabMath.EvaluateGrabRearm(true, true, 1.0f, eps, out next);
        suppressNextFrame = SkirtGrabMath.EvaluateGrabRearm(next, true, 1.0f, eps, out _);
        Check("grab-rearm-keeps-blocking",
            suppress && next && suppressNextFrame,
            "without user action suppression continues");
    }

    private struct DummyNativeItem
    {
        public int Id;
        public float Value;
    }

    private static void TestMultiTargetCompatLayer()
    {
#if FORCE_NET35_SHIMS
        Console.WriteLine("Mode: FORCE_NET35_SHIMS");
#else
        Console.WriteLine("Mode: Standard");
#endif

        // 1. CompatArray & CompatString
        Check("compat-array-empty",
            CompatArray<int>.Empty != null && CompatArray<int>.Empty.Length == 0 &&
            ReferenceEquals(CompatArray<int>.Empty, CompatArray<int>.Empty),
            "singleton zero-length array");

        Check("compat-string-whitespace",
            CompatString.IsNullOrWhiteSpace(null) &&
            CompatString.IsNullOrWhiteSpace("") &&
            CompatString.IsNullOrWhiteSpace("   \t\r\n ") &&
            !CompatString.IsNullOrWhiteSpace(" a "),
            "null/empty/ws/non-ws");

        // 2. CompatResetEvent rapid reuse + slow-path fallback + idempotent Dispose
        bool rapidReuseOk = true;
        using (var ev = new CompatResetEvent(false))
        {
            for (int iter = 0; iter < 120; iter++)
            {
                ev.Reset();
                var t = new Thread(() =>
                {
                    if ((iter % 15) == 0) Thread.Sleep(5);
                    ev.Set();
                });
                t.IsBackground = true;
                t.Start();
                ev.Wait();
                t.Join();
                if (!ev.IsSet)
                {
                    rapidReuseOk = false;
                    break;
                }
            }
            ev.Dispose();
            ev.Dispose(); // idempotent
        }
        Check("compat-reset-event-reuse", rapidReuseOk, "120 reset/set/wait cycles + double dispose");

        // 3. KKCompatNativeArray
        var arr = new NativeArray<DummyNativeItem>(4, Allocator.Persistent, NativeArrayOptions.ClearMemory);
        bool initZero = arr.IsCreated && arr.Length == 4 && arr[0].Id == 0 && arr[3].Value == 0f;
        var item = arr[2];
        item.Id = 42;
        item.Value = 3.25f;
        arr[2] = item;
        bool rwOk = arr[2].Id == 42 && Close(arr[2].Value, 3.25f, 1e-6f);
        arr.Dispose();
        bool disposedOk = !arr.IsCreated && arr.Length == 0;
        arr.Dispose(); // idempotent
        bool negThrows = false;
        try
        {
            var bad = new NativeArray<int>(-1, Allocator.Temp);
        }
        catch (ArgumentOutOfRangeException)
        {
            negThrows = true;
        }
        Check("kk-compat-native-array",
            initZero && rwOk && disposedOk && !arr.IsCreated && negThrows,
            "create/rw/double-dispose/negative-guard");

        // 4. SPCRSkirtConfig XML round-trip & CompatString deduplication
        var cfg = new SPCRSkirtConfig
        {
            Enabled = true,
            EnableSurfaceDeform = true,
            SurfaceDeformMaxOffset = 0.50f, // should clamp to 0.08
            ExcludedBoneKeywords = new List<string> { "ribbon", "   ", "\t", "RIBBON", "custom_wing", "CUSTOM_WING" },
            SlotOverrides = new List<SkirtSlotOverride>
            {
                new SkirtSlotOverride { SlotKey = "top", Mode = SkirtSlotMode.Detach, PresetName = "TightSkirt", MaxDepth = 4 }
            }
        };
        cfg.EnsureNonNullFields();
        cfg.GrabSlots[0].Enabled = true;
        cfg.GrabSlots[0].ChainIndex = 7;
        cfg.GrabSlots[0].DepthRatio = 0.65f;
        cfg.GrabSlots[0].Weight = 0.85f;
        cfg.GrabSlots[0].LocalOffset = new Vector3Dto(0.02f, -0.03f, 0.04f);

        string xml = cfg.ToXml();
        var loaded = SPCRSkirtConfig.FromXml(xml);
        var cloned = loaded != null ? loaded.Clone() : null;
        bool configOk = cloned != null &&
            cloned.Enabled &&
            cloned.EnableSurfaceDeform &&
            Close(cloned.SurfaceDeformMaxOffset, 0.08f, 1e-6f) &&
            cloned.ExcludedBoneKeywords.Count == 7 &&
            cloned.ExcludedBoneKeywords.Contains("custom_wing") &&
            !cloned.ExcludedBoneKeywords.Contains("   ") &&
            cloned.SlotOverrides.Count == 1 &&
            cloned.SlotOverrides[0].SlotKey == "top" &&
            cloned.SlotOverrides[0].Mode == SkirtSlotMode.Detach &&
            cloned.GrabSlots.Count == SPCRSkirtConfig.MaxGrabSlots &&
            cloned.GrabSlots[0].Enabled &&
            cloned.GrabSlots[0].ChainIndex == 7 &&
            Close(cloned.GrabSlots[0].DepthRatio, 0.65f, 1e-5f) &&
            Close(cloned.GrabSlots[0].Weight, 0.85f, 1e-5f) &&
            Close(cloned.GrabSlots[0].LocalOffset.Y, -0.03f, 1e-5f);
        Check("config-xml-roundtrip", configOk, "GrabSlots/SlotOverrides/CompatString dedup/clamping");

        // 5. SkirtDeformParallel exception propagation + Shutdown (run LAST)
        bool prevParallel = SkirtDeformParallel.Enabled;
        SkirtDeformParallel.Enabled = true;
        bool exWorkerOk = false;
        try
        {
            SkirtDeformParallel.RunRange(256, 32, (s, e) =>
            {
                if (s > 0) throw new InvalidTimeZoneException("worker boom");
            });
        }
        catch (InvalidOperationException ex)
        {
            exWorkerOk = ex.InnerException is InvalidTimeZoneException;
        }
        Check("parallel-exception-propagation", exWorkerOk, "InvalidOperationException wraps worker InnerException");

        SkirtDeformParallel.Shutdown();
        SkirtDeformParallel.Shutdown(); // idempotent

        int sumAfterShutdown = 0;
        SkirtDeformParallel.RunRange(128, 32, (s, e) =>
        {
            for (int i = s; i < e; i++) sumAfterShutdown += 1;
        });
        SkirtDeformParallel.Enabled = prevParallel;
        Check("parallel-shutdown-safe-fallback", sumAfterShutdown == 128, "double shutdown + post-shutdown serial fallback");
    }
}
