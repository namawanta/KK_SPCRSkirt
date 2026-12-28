using System;
using System.Collections.Generic;
using System.Linq;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
using UnityEngine;
using Cloth = SPCRSkirt.Core.SkirtClothPathLogic;
using Kind = SPCRSkirt.Core.SkirtClothHintKind;

internal static partial class Program
{
    private static void TestClothPathAf4()
    {
        _afChecks = 0;
        Af4.Freshness();
        Af4.Graph();
        Af4.Thresholds();
        Af4.Evaluation();
        Af4.CandidateOrder();
        Af4.PickFailures();
        Af4.DoubleSkirt();
        Af4.Partners();
        Af4.HeldHints();
        Af4.Invalidation();
        Af4.SourceContracts();
        Console.WriteLine("af4 checks=" + _afChecks);
        SpcrSkirtCharaController.AllControllers.Clear();
    }

    private static class Af4
    {
        private static void Af(string name, bool ok, string detail = "cloth length hint") => Program.Af(name, ok, detail);

        private static bool Near(float a, float b) => Math.Abs(a - b) < 1e-5f;

        // ---- Pure core -------------------------------------------------------------------------

        public static void Freshness()
        {
            var b = new SkirtRestBaseline();
            Af("af4-baseline-unknown-before-capture", b.CheckCaptured(false, 0, 1) == SkirtRestFreshness.Unknown);
            b.Begin(1);
            b.SetBone(0, 1, 1, 1, 0, 2, 0);
            Af("af4-baseline-unknown-until-complete", b.CheckCaptured(false, 5, 1) == SkirtRestFreshness.Unknown);
            b.Complete(5);
            Af("af4-baseline-fresh", b.CheckCaptured(false, 5, 1) == SkirtRestFreshness.Fresh && b.MatchesBone(0, 1, 1, 1, 0, 2, 0));
            Af("af4-baseline-pending-wins", b.CheckCaptured(true, 5, 1) == SkirtRestFreshness.Pending);
            Af("af4-baseline-other-generation-or-bones-unknown",
                b.CheckCaptured(false, 6, 1) == SkirtRestFreshness.Unknown && b.CheckCaptured(false, 5, 2) == SkirtRestFreshness.Unknown &&
                b.CheckCaptured(false, 5, 0) == SkirtRestFreshness.Unknown);
            Af("af4-baseline-scale-position-nan-mismatch",
                !b.MatchesBone(0, 1.01f, 1, 1, 0, 2, 0) && !b.MatchesBone(0, 1, 1, 1, 0, 2.01f, 0) &&
                !b.MatchesBone(0, float.NaN, 1, 1, 0, 2, 0) && b.MatchesBone(0, 1.000001f, 1, 1, 0, 2, 0));
        }

        /// <summary>Chain-major grid: point = chain * depth + d, d = 0 fixed. Horizontal edges start at d = 1 like the Controller.</summary>
        private static SkirtClothPathGraph Grid(int chains, int depth, bool loop, bool vertical = true, bool horizontal = true,
            float v = 0.1f, float h = 0.2f, float reach = 1f)
        {
            var g = new SkirtClothPathGraph();
            g.Reset(chains * depth);
            for (int c = 0; c < chains; c++)
            {
                g.SetFixed(c * depth);
                for (int d = 1; d < depth; d++)
                {
                    if (vertical) g.AddVertical(c * depth + d - 1, c * depth + d, v, reach);
                    if (horizontal && (loop || c + 1 < chains)) g.AddHorizontal(c * depth + d, (c + 1) % chains * depth + d, h, 0f, 0f);
                }
            }
            return g;
        }

        private static float Path(SkirtClothPathGraph g, int a, int b)
        {
            var d = new float[g.PointCount];
            g.ComputeDistances(a, d);
            return d[b];
        }

        private static float Root(SkirtClothPathGraph g, int point, out int root)
        {
            var d = new float[g.PointCount];
            var r = new int[g.PointCount];
            g.ComputeRootDistances(d, r);
            root = r[point];
            return d[point];
        }

        public static void Graph()
        {
            var loop = Grid(8, 4, true);
            var open = Grid(8, 4, false);
            Af("af4-loop-shortest-way-round", Near(Path(loop, 3, 7 * 4 + 3), 0.2f) && Near(Path(loop, 3, 4 * 4 + 3), 0.8f));
            Af("af4-open-has-no-wrap-edge", Near(Path(open, 3, 7 * 4 + 3), 1.4f));
            Af("af4-symmetric-and-zero", Near(Path(open, 7 * 4 + 1, 3), Path(open, 3, 7 * 4 + 1)) && Path(open, 5, 5) == 0f);
            Af("af4-vertical-scaled-by-reach", Near(Path(Grid(2, 4, false, reach: 1.3f), 1, 3), 0.26f) &&
                Near(Path(Grid(2, 4, false, reach: 1.3f), 3, 7), 0.2f));

            float own = Root(loop, 2 * 4 + 3, out int root);
            Af("af4-root-uses-own-chain", Near(own, 0.3f) && root == 2 * 4);
            var noVertical = Grid(4, 4, true, vertical: false);
            Af("af4-vertical-off", float.IsPositiveInfinity(Path(noVertical, 1, 3)) && Near(Path(noVertical, 3, 7), 0.2f) &&
                float.IsPositiveInfinity(Root(noVertical, 3, out root)) && root == -1);
            var noHorizontal = Grid(4, 4, true, horizontal: false);
            Af("af4-horizontal-off", float.IsPositiveInfinity(Path(noHorizontal, 3, 7)) && Near(Root(noHorizontal, 3, out _), 0.3f));

            // Root distance never borrows a horizontal shortcut: chain 1 is 1 m long, its neighbour only 0.1 m.
            var shortcut = new SkirtClothPathGraph();
            shortcut.Reset(4);
            shortcut.SetFixed(0);
            shortcut.SetFixed(2);
            shortcut.AddVertical(0, 1, 0.1f, 1f);
            shortcut.AddVertical(2, 3, 1f, 1f);
            shortcut.AddHorizontal(1, 3, 0.05f, 0f, 0f);
            Af("af4-root-vertical-edges-only", Near(Root(shortcut, 3, out root), 1f) && root == 2);

            // Uneven ends: the 2-point chain's tip (4) connects to the longer chain's d = 2 as the Controller builds it.
            var uneven = new SkirtClothPathGraph();
            uneven.Reset(5);
            uneven.SetFixed(0);
            uneven.SetFixed(3);
            uneven.AddVertical(0, 1, 0.1f, 1f);
            uneven.AddVertical(1, 2, 0.1f, 1f);
            uneven.AddVertical(3, 4, 0.1f, 1f);
            uneven.AddHorizontal(2, 4, 0.22f, 0.02f, 0.04f);
            Af("af4-uneven-end-and-mean-slack", Near(Path(uneven, 2, 4), 0.25f) && Near(Path(uneven, 1, 4), 0.35f));

            int edges = uneven.EdgeCount;
            uneven.AddVertical(0, 9, 0.1f, 1f);
            uneven.AddVertical(-1, 1, 0.1f, 1f);
            uneven.AddVertical(1, 1, 0.1f, 1f);
            uneven.AddVertical(0, 2, float.NaN, 1f);
            uneven.AddHorizontal(0, 2, float.PositiveInfinity, 0f, 0f);
            Af("af4-invalid-edges-ignored", uneven.EdgeCount == edges);

            // Against brute force on a graph with random weights.
            var random = new Random(4);
            const int n = 40;
            var g = new SkirtClothPathGraph();
            g.Reset(n);
            var all = new float[n, n];
            for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) all[i, j] = i == j ? 0f : float.PositiveInfinity;
            for (int e = 0; e < 90; e++)
            {
                int a = random.Next(n), b = random.Next(n);
                float w = (float)random.NextDouble();
                g.AddHorizontal(a, b, w, 0f, 0f);
                if (a != b && w < all[a, b]) all[a, b] = all[b, a] = w;
            }
            for (int k = 0; k < n; k++) for (int i = 0; i < n; i++) for (int j = 0; j < n; j++)
                all[i, j] = Math.Min(all[i, j], all[i, k] + all[k, j]);
            bool same = true;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    float p = Path(g, i, j);
                    same &= float.IsInfinity(all[i, j]) ? float.IsInfinity(p) : Math.Abs(p - all[i, j]) < 1e-4f;
                }
            Af("af4-dijkstra-matches-floyd-warshall", same);
        }

        public static void Thresholds()
        {
            Af("af4-slack-shared-rule", Cloth.ResolveHorizontalSlack(0.03f, 1f) == 0.03f && Cloth.ResolveHorizontalSlack(-1f, 1f) == 0f &&
                Cloth.ResolveHorizontalSlack(0.5f, 1f) == 0.20f && Near(Cloth.ResolveHorizontalSlack(float.NaN, 0.5f), 0.0075f) &&
                Near(Cloth.ResolveHorizontalSlack(float.PositiveInfinity, 1f), 0.015f));
            Af("af4-edge-effective", Cloth.IsStructuralEdgeEffective(true, 0.1f) && !Cloth.IsStructuralEdgeEffective(false, 1f) &&
                !Cloth.IsStructuralEdgeEffective(true, 0f) && !Cloth.IsStructuralEdgeEffective(true, float.NaN));
            Af("af4-five-mm-boundary", !Cloth.IsShortage(0f, 0.005f) && Cloth.IsShortage(0f, 0.00501f) &&
                !Cloth.IsShortage(0.25f, 0.2549f) && !Cloth.IsShortage(float.PositiveInfinity, 1f));
            Af("af4-centimeters", Near(Cloth.ToCentimeters(0.182f), 18.2f));
            Af("af4-pin-winner", Cloth.IsPinWinner(1f, 3, 0.5f, 0) && !Cloth.IsPinWinner(0.5f, 0, 1f, 3) &&
                Cloth.IsPinWinner(1f, 0, 1f, 1) && !Cloth.IsPinWinner(1f, 1, 1f, 0));
            Af("af4-chain-distance", Cloth.ChainDistance(7, 0, 8, true) == 1 && Cloth.ChainDistance(7, 0, 8, false) == 7);
        }

        private static SkirtClothInstance Instance(SkirtClothPathGraph g, float rootRequired = 0f)
            => new SkirtClothInstance { Graph = g, RootRequired = Enumerable.Repeat(rootRequired, g.PointCount).ToArray() };

        private static SkirtClothPartner Partner(int slot, float required, float weight, params int[] points)
            => new SkirtClothPartner { Slot = slot, RequiredDistance = required, Weight = weight, Points = points };

        private static SkirtClothHintResult Eval(SkirtClothInstance[] instances, SkirtClothPartner[] partners, params int[] points)
            => Cloth.Evaluate(1, 0.5f, points, instances, partners, 0, 0, 63, false, null);

        public static void Evaluation()
        {
            var g = Grid(8, 4, true);
            var one = new[] { Instance(g) };
            var none = Eval(one, new[] { Partner(0, 0.2f, 1f, 3) }, 7);
            Af("af4-enough-cloth-no-hint", none.Kind == Kind.None && none.PartnerSlot == -1 && none.CandidateChain == -1);

            var hit = Eval(one, new[] { Partner(0, 0.3f, 1f, 3) }, 7);
            Af("af4-partner-shortage", hit.Kind == Kind.PartnerShortage && hit.PartnerSlot == 0 && Near(hit.Available, 0.2f) &&
                Near(hit.Required, 0.3f) && Near(hit.Shortage, 0.1f));

            var worst = Eval(one, new[] { Partner(0, 0.3f, 1f, 3), Partner(2, 0.7f, 1f, 3 * 4 + 3), Partner(3, 0.25f, 1f, 3) }, 7);
            Af("af4-worst-partner", worst.Kind == Kind.PartnerShortage && worst.PartnerSlot == 2 && Near(worst.Shortage, 0.3f));

            var wide = Instance(Grid(8, 4, true, h: 0.5f));
            var narrow = Instance(g);
            Af("af4-worst-instance", Near(Eval(new[] { wide, narrow }, new[] { Partner(0, 0.6f, 1f, 3, 3) }, 7, 7).Shortage, 0.4f));
            Af("af4-skipped-instances", Eval(new[] { null, narrow }, new[] { Partner(0, 0.6f, 1f, -1, -1) }, -1, 7).Kind == Kind.None);

            var root = Eval(new[] { Instance(g, 0.5f) }, new[] { Partner(0, 0.3f, 1f, 3) }, 7);
            Af("af4-root-shortage-wins-when-larger", root.Kind == Kind.RootShortage && root.PartnerSlot == -1 && Near(root.Shortage, 0.2f));

            var off = new[] { Instance(Grid(8, 4, true, vertical: false, horizontal: false), 9f) };
            Af("af4-disconnected-is-not-shortage", Eval(off, new[] { Partner(0, 9f, 1f, 3) }, 7).Kind == Kind.None);

            // Same point beats any shortage, on either instance; the winner follows the Job's pin order.
            var clash = Eval(new[] { Instance(g, 5f), narrow }, new[] { Partner(0, 9f, 1f, 3, 3), Partner(3, 0f, 0.5f, 11, 7) }, 7, 7);
            Af("af4-same-point-first", clash.Kind == Kind.SamePointConflict && clash.PartnerSlot == 3 && clash.WinnerSlot == 1);
            Af("af4-same-point-heavier-wins", Eval(one, new[] { Partner(3, 0f, 0.6f, 7) }, 7).WinnerSlot == 3);
            Af("af4-same-point-lower-slot-wins", Eval(one, new[] { Partner(0, 0f, 0.5f, 7) }, 7).WinnerSlot == 0);
            Af("af4-same-point-strongest-partner",
                Eval(one, new[] { Partner(0, 0f, 0.6f, 7), Partner(2, 0f, 0.9f, 7) }, 7).PartnerSlot == 2);
        }

        /// <summary>One vertical edge per chain; listed chains are long enough, all others are too short.</summary>
        private static int Candidate(int current, int count, bool loop, params int[] longChains)
        {
            var g = new SkirtClothPathGraph();
            g.Reset(count * 2);
            for (int c = 0; c < count; c++)
            {
                g.SetFixed(c * 2);
                g.AddVertical(c * 2, c * 2 + 1, longChains.Contains(c) ? 1f : 0.1f, 1f);
            }
            return Cloth.Evaluate(1, 1f, new[] { current * 2 + 1 }, new[] { Instance(g, 0.5f) }, new SkirtClothPartner[0], current, count,
                63, loop, (chain, points) => { points[0] = chain * 2 + 1; return true; }).CandidateChain;
        }

        public static void CandidateOrder()
        {
            Af("af4-candidate-loop-wraps", Candidate(1, 8, true, 4, 7) == 7);
            Af("af4-candidate-open-uses-index", Candidate(1, 8, false, 4, 7) == 4);
            Af("af4-candidate-tie-lower-chain", Candidate(1, 8, true, 3, 7) == 3 && Candidate(3, 8, false, 5, 1) == 1);
            Af("af4-candidate-none", Candidate(1, 8, true) == -1);
            Af("af4-candidate-63-64", Candidate(60, 66, false, 63, 64) == 63 && Candidate(62, 66, false, 64) == -1);

            var g = Grid(8, 4, true);
            var two = new[] { Instance(g), Instance(g) };
            var partners = new[] { Partner(0, 0.3f, 1f, 3, 3), Partner(2, 0.2f, 1f, 4 * 4 + 3, 4 * 4 + 3) };
            SkirtClothHintResult Run(SkirtClothCandidateResolver map)
                => Cloth.Evaluate(1, 1f, new[] { 7, 7 }, two, partners, 1, 8, 63, true, map);
            SkirtClothCandidateResolver both = (chain, points) => { points[0] = points[1] = chain * 4 + 3; return true; };
            Af("af4-candidate-all-partners", Run(both).CandidateChain == 2);
            Af("af4-candidate-partly-unresolved-rejected",
                Run((chain, points) => { points[0] = chain * 4 + 3; if (chain != 2) points[1] = chain * 4 + 3; return true; }).CandidateChain == 3);
            Af("af4-candidate-fixed-point-rejected",
                Run((chain, points) => { points[0] = points[1] = chain * 4 + (chain == 2 ? 0 : 3); return true; }).CandidateChain == 3);
            Af("af4-candidate-resolver-failure", Run((chain, points) => false).CandidateChain == -1);

            // 3 mm apart: lengths alone would accept the shared point, so it has to be excluded before the length test.
            var close = Cloth.Evaluate(1, 1f, new[] { 3, 3 }, two, new[] { Partner(0, 0.003f, 1f, 3, 3) }, 0, 8, 63, true,
                (chain, points) => { points[0] = chain * 4 + 3; points[1] = chain == 1 || chain == 7 ? 3 : chain * 4 + 3; return true; });
            Af("af4-candidate-same-point-excluded-first", close.Kind == Kind.SamePointConflict && close.CandidateChain == 2);
            var unlinked = new[] { Instance(Grid(8, 4, true, vertical: false)) };
            Af("af4-candidate-unevaluable-rejected", Cloth.Evaluate(1, 1f, new[] { 7 }, unlinked, new[] { Partner(0, 0.3f, 1f, 3) }, 1, 8, 63,
                true, (chain, points) => { points[0] = chain * 4 + 3; return true; }).CandidateChain == -1);
        }

        // ---- Product controller partials -------------------------------------------------------

        private const int Depth = 4;

        /// <summary>Cylinder of vertical chains with 0.1 m segments; the last extra point is a side branch without a chain index.</summary>
        private static SkirtSpcrInstance AddSkirt(SpcrSkirtCharaController c, string key, int chains, float radius, string group = "skirt")
        {
            var inst = c.AddGrabInstance(key, chains);
            int index = c.Instances.Count - 1;
            inst.PhysicsGroupId = group;
            inst.IsGrabChainLoop = true;
            inst.Paths = new int[chains][];
            inst.Positions = new Vector3[chains * Depth + 1];
            inst.Fixed = new bool[chains * Depth + 1];
            var angles = new float[chains];
            for (int i = 0; i < chains; i++)
            {
                angles[i] = 2f * (float)Math.PI * i / chains;
                inst.Paths[i] = new int[Depth];
                inst.Fixed[i * Depth] = true;
                for (int d = 0; d < Depth; d++)
                {
                    inst.Paths[i][d] = i * Depth + d;
                    inst.Positions[i * Depth + d] = new Vector3(radius * (float)Math.Cos(angles[i]), -0.1f * d, radius * (float)Math.Sin(angles[i]));
                }
            }
            float chord = 2f * radius * (float)Math.Sin(Math.PI / chains);
            inst.FillEdges = (g, reach) =>
            {
                for (int i = 0; i < chains; i++)
                    for (int d = 1; d < Depth; d++)
                    {
                        g.AddVertical(i * Depth + d - 1, i * Depth + d, 0.1f, reach);
                        g.AddHorizontal(i * Depth + d, (i + 1) % chains * Depth + d, chord, 0f, 0f);
                    }
                g.AddVertical(1, chains * Depth, 0.1f, reach);
            };
            inst.CaptureRest();
            ref var view = ref c.View(index);
            view.PhysicsGroupId = group;
            view.Topology = SkirtChainTopology.Ring;
            view.InitialAnglesRad = angles;
            view.InitialAnglesValid = Enumerable.Repeat(true, chains).ToArray();
            return inst;
        }

        private static int Tip(int chain) => chain * Depth + Depth - 1;

        private static SpcrSkirtCharaController Create()
        {
            var c = new SpcrSkirtCharaController();
            c.Config.EnsureGrabSlotsNormalized();
            foreach (var slot in c.Config.GrabSlots) { slot.Enabled = false; slot.Weight = 1f; }
            c.Config.GrabSlots[0].Enabled = c.Config.GrabSlots[1].Enabled = true;
            c.HandTargets[0] = new Vector3(0.2f, -0.3f, 0f);
            c.HandTargets[1] = new Vector3(-0.07f, -0.2f, 0.1f);
            return c;
        }

        private static SkirtClothHintResult Hint(SpcrSkirtCharaController c, int slot)
        {
            c.TryGetGrabClothHint(slot, out var hint, out _);
            return hint;
        }

        public static void PickFailures()
        {
            Af("af4-classify", SkirtGrabMath.ClassifyPickedChain(true, 63, 65, true) == SkirtGrabPickFailure.None &&
                SkirtGrabMath.ClassifyPickedChain(true, 64, 65, true) == SkirtGrabPickFailure.ChainLimitExceeded &&
                SkirtGrabMath.ClassifyPickedChain(false, -1, 65, true) == SkirtGrabPickFailure.ChainUnmapped &&
                SkirtGrabMath.ClassifyPickedChain(false, -1, 65, false) == SkirtGrabPickFailure.InvalidPoint &&
                SkirtGrabMath.ClassifyPickedChain(true, 64, 65, false) == SkirtGrabPickFailure.InvalidPoint &&
                SkirtGrabMath.ClassifyPickedChain(true, 8, 8, true) == SkirtGrabPickFailure.InvalidPoint);

            var c = Create();
            var inst = AddSkirt(c, "outer", 8, 0.2f);
            var slot = c.Config.GrabSlots[1];
            c.PickWithHint(1, Tip(2));
            var anchors = slot.Anchors;
            foreach (var row in new[] { (8 * Depth, SkirtGrabPickFailure.ChainUnmapped), (4, SkirtGrabPickFailure.InvalidPoint),
                (999, SkirtGrabPickFailure.InvalidPoint) })
            {
                inst.Pinned = true;
                bool picked = c.PickWithHint(1, row.Item1);
                Af("af4-pick-failure-" + row.Item2 + "-" + row.Item1, !picked && c.PickFailure(1) == row.Item2 && !inst.Pinned &&
                    slot.ChainIndex == 2 && ReferenceEquals(slot.Anchors, anchors));
            }
            Af("af4-pick-success-clears-failure", c.PickWithHint(1, Tip(2)) && c.PickFailure(1) == SkirtGrabPickFailure.None);
            c.PickWithHint(1, 8 * Depth);
            Af("af4-chain-input-clears-failure", c.TryApplyGrabChainInput(1, 3, true, out _) && c.PickFailure(1) == SkirtGrabPickFailure.None);

            var wide = Create();
            var legacy = wide.AddGrabInstance("wide", 65);
            legacy.PickedChain = 64;
            Af("af4-pick-64-limit", !wide.CommitPick() && wide.PickFailure(0) == SkirtGrabPickFailure.ChainLimitExceeded);
            legacy.PickedChain = 63;
            Af("af4-pick-63-accepted", wide.CommitPick() && wide.PickFailure(0) == SkirtGrabPickFailure.None);
        }

        public static void DoubleSkirt()
        {
            float chord8 = 0.4f * (float)Math.Sin(Math.PI / 8);

            var single = Create();
            AddSkirt(single, "outer", 8, 0.2f);
            single.PickWithHint(0, Tip(0));
            single.PickWithHint(1, Tip(1));
            var outerOnly = Hint(single, 1);
            Af("af4-pick-hint-from-new-anchor", outerOnly.Kind == Kind.PartnerShortage && outerOnly.PartnerSlot == 0 &&
                Near(outerOnly.Available, chord8) && Near(outerOnly.Required, (float)Math.Sqrt(0.0929)) && outerOnly.CandidateChain == 2);

            // The inner 5-chain layer maps outer 2 onto inner 1, which is still too close: only outer 3 fits both layers.
            var c = Create();
            AddSkirt(c, "outer", 8, 0.2f);
            AddSkirt(c, "inner", 5, 0.18f);
            c.PickWithHint(0, Tip(0), Tip(0));
            c.PickWithHint(1, Tip(1), Tip(1));
            var both = Hint(c, 1);
            Af("af4-double-skirt-all-instances", both.Kind == Kind.PartnerShortage && Near(both.Available, chord8) && both.CandidateChain == 3);
            Af("af4-no-auto-clamp", c.Config.GrabSlots[1].ChainIndex == 1 && c.Config.GrabSlots[1].PickChainIndex == 1 &&
                c.Config.GrabSlots[0].ChainIndex == 0 && c.HandTargets[1].x == -0.07f && c.Config.GrabSlots[1].Weight == 1f);

            // Inner angles unknown: the mapping still returns true for the representative, but it must not count as a candidate.
            c.View(1).InitialAnglesValid = new bool[5];
            c.PickWithHint(1, Tip(1), Tip(1));
            Af("af4-double-skirt-partial-mapping-rejected", Hint(c, 1).Kind == Kind.PartnerShortage && Hint(c, 1).CandidateChain == -1);

            // A 3-chain inner layer collapses outer 1 and 7 onto the partner's inner chain 0.
            var clash = Create();
            AddSkirt(clash, "outer", 8, 0.2f);
            AddSkirt(clash, "inner", 3, 0.18f);
            clash.HandTargets[0] = new Vector3(0.05f, -0.1f, 0.05f);
            clash.HandTargets[1] = new Vector3(0.053f, -0.1f, 0.05f);
            clash.Config.GrabSlots[1].Weight = 0.5f;
            clash.PickWithHint(0, Tip(0), Tip(0));
            clash.PickWithHint(1, Tip(0), Tip(0));
            var same = Hint(clash, 1);
            Af("af4-double-skirt-same-point-candidate", same.Kind == Kind.SamePointConflict && same.PartnerSlot == 0 &&
                same.WinnerSlot == 0 && same.CandidateChain == 2);

            // Re-picking replaces the anchors before the evaluation, so the old point no longer counts.
            clash.PickWithHint(1, Tip(2), Tip(1));
            Af("af4-repick-uses-new-point", !clash.TryGetGrabClothHint(1, out _, out _));
        }

        /// <summary>Picks slot 1 next to a slot 0 that is prepared by the case, and returns the resulting hint.</summary>
        private static SkirtClothHintResult WithPartner(Action<SpcrSkirtCharaController> prepare, float ownWeight = 1f)
        {
            var c = Create();
            AddSkirt(c, "outer", 8, 0.2f);
            c.PickWithHint(0, Tip(0));
            c.Config.GrabSlots[1].Weight = ownWeight;
            prepare(c);
            c.PickWithHint(1, Tip(1));
            return Hint(c, 1);
        }

        public static void Partners()
        {
            Af("af4-partner-baseline", WithPartner(c => { }).Kind == Kind.PartnerShortage);
            Af("af4-partner-weight-epsilon", WithPartner(c => c.Config.GrabSlots[0].Weight = 0.001f).Kind == Kind.None &&
                WithPartner(c => c.Config.GrabSlots[0].Weight = 0.0011f).Kind == Kind.PartnerShortage);
            Af("af4-partner-disabled", WithPartner(c => c.Config.GrabSlots[0].Enabled = false).Kind == Kind.None);
            Af("af4-partner-rearm", WithPartner(c => c.SetRearm(0, true)).Kind == Kind.None);
            Af("af4-partner-needs-repick", WithPartner(c => c.SetNeedsRePick(0, true)).Kind == Kind.None);
            Af("af4-partner-pick-failed", WithPartner(c => c.PickWithHint(0, 8 * Depth)).Kind == Kind.None,
                "the stale manual chain of a failed slot is not a partner");
            Af("af4-own-slot-inactive", WithPartner(c => { }, 0.001f).Kind == Kind.None);

            Af("af4-partner-auto-locked", WithPartner(c => { c.Config.GrabSlots[0].ChainIndex = -1; c.SetAutoLock(0, true, Tip(0)); }).PartnerSlot == 0 &&
                WithPartner(c => { c.Config.GrabSlots[0].ChainIndex = -1; c.SetAutoLock(0, true, Tip(0)); }).Kind == Kind.PartnerShortage);
            Af("af4-partner-auto-unlocked", WithPartner(c => { c.Config.GrabSlots[0].ChainIndex = -1; c.SetAutoLock(0, false, Tip(0)); }).Kind == Kind.None);
            Af("af4-partner-auto-other-point", WithPartner(c => { c.Config.GrabSlots[0].ChainIndex = -1; c.SetAutoLock(0, true, Tip(3)); }).Kind == Kind.None);
            Af("af4-partner-edited-chain", WithPartner(c => c.Config.GrabSlots[0].ChainIndex = 1).Kind == Kind.SamePointConflict);

            // Offset (0, 0, 0.2) on a hand turned by 90 degrees moves the target along +x, towards the other hand.
            var turned = WithPartner(c =>
            {
                c.Config.GrabSlots[1].LocalOffset.Z = 0.2f;
                c.HandYaw[1] = 90f;
            });
            Af("af4-rotated-local-offset", turned.Kind == Kind.None);
            var unturned = WithPartner(c => c.Config.GrabSlots[1].LocalOffset.X = -0.02f);
            Af("af4-local-offset-in-required", Near(unturned.Required, (float)Math.Sqrt(0.29 * 0.29 + 0.02)));

            // The partner lives in another group: no shared instance, no constraint between the two hands.
            var apart = Create();
            AddSkirt(apart, "outer", 8, 0.2f);
            AddSkirt(apart, "other", 8, 0.2f, "other");
            apart.Config.GrabSlots[0].TargetGroupId = "other";
            apart.Config.GrabSlots[1].TargetGroupId = "skirt";
            apart.PickWithHint(0, Tip(0), Tip(0));
            apart.PickWithHint(1, Tip(1), Tip(1));
            Af("af4-partner-other-group", Hint(apart, 1).Kind == Kind.None);

            var far = Create();
            AddSkirt(far, "outer", 8, 0.2f);
            far.HandTargets[1] = new Vector3(-0.07f, -3f, 0.1f);
            far.PickWithHint(1, Tip(1));
            Af("af4-root-shortage-without-candidate", Hint(far, 1).Kind == Kind.RootShortage && Hint(far, 1).CandidateChain == -1);
        }

        public static void HeldHints()
        {
            var cases = new Dictionary<string, Action<SkirtSpcrInstance>>
            {
                ["pending"] = i => i.RefreshPending = true,
                ["parent-changed"] = i => i.WatchedBones[0][0] = 1.1f,
                ["body-changed-alone"] = i => i.WatchedBones[1][4] = 0.02f,
                ["unknown"] = i => i.CaptureRest(withBaseline: false)
            };
            foreach (var row in cases)
            {
                var c = Create();
                AddSkirt(c, "outer", 8, 0.2f);
                var inner = AddSkirt(c, "inner", 5, 0.18f);
                c.PickWithHint(0, Tip(0), Tip(0));
                row.Value(inner);
                bool picked = c.PickWithHint(1, Tip(1), Tip(1));
                bool held = picked && c.Config.GrabSlots[1].ChainIndex == 1 && !c.TryGetGrabClothHint(1, out _, out _);
                inner.CaptureRest();
                c.PickWithHint(1, Tip(1), Tip(1));
                Af("af4-hint-held-" + row.Key, held && c.TryGetGrabClothHint(1, out _, out _), "Pick is kept, only the hint waits for fresh lengths");
            }

            var fk = Create();
            AddSkirt(fk, "outer", 8, 0.2f);
            fk.PickWithHint(0, Tip(0));
            fk.IsStudioSkirtFkActive = true;
            Af("af4-hint-held-fk", fk.PickWithHint(1, Tip(1)) && !fk.TryGetGrabClothHint(1, out _, out _));
        }

        public static void Invalidation()
        {
            SpcrSkirtCharaController Hinted()
            {
                var c = Create();
                AddSkirt(c, "outer", 8, 0.2f);
                AddSkirt(c, "other", 8, 0.2f, "other");
                for (int s = 0; s < 4; s++)
                {
                    c.Config.GrabSlots[s].Enabled = true;
                    c.Config.GrabSlots[s].TargetGroupId = s < 2 ? "skirt" : "other";
                    c.HandTargets[s] = c.HandTargets[s & 1];
                }
                for (int s = 0; s < 4; s++) c.PickWithHint(s, Tip(s & 1), Tip(s & 1));
                return c;
            }
            bool Shown(SpcrSkirtCharaController c, int slot) => c.TryGetGrabClothHint(slot, out _, out _);

            var stable = Hinted();
            stable.TryGetGrabClothHint(1, out _, out int first);
            stable.TryGetGrabClothHint(1, out _, out int again);
            stable.TryGetGrabClothHint(3, out _, out int other);
            int builds = stable.Instances[0].GraphBuilds;
            for (int i = 0; i < 100; i++) stable.TryGetGrabClothHint(1, out _, out _);
            Af("af4-hint-cached-with-stable-serial", first != 0 && first == again && other != first && stable.Instances[0].GraphBuilds == builds);

            var edits = new Dictionary<string, Action<SkirtGrabSlotConfig>>
            {
                ["enabled"] = s => s.Enabled = false,
                ["weight"] = s => s.Weight = 0.9f,
                ["chain"] = s => s.ChainIndex = 5,
                ["depth"] = s => s.DepthRatio = 0.4f,
                ["offset"] = s => s.LocalOffset.Y = 0.01f,
                ["target-type"] = s => s.TargetType = SkirtGrabTargetType.StudioItem,
                ["target-group"] = s => s.TargetGroupId = "moved"
            };
            foreach (var edit in edits)
            {
                bool ok = true;
                for (int s = 0; s < 2; s++)
                {
                    var c = Hinted();
                    ok &= Shown(c, 1) && Shown(c, 3);
                    edit.Value(c.Config.GrabSlots[s]);
                    ok &= !Shown(c, 1) && Shown(c, 3);
                }
                Af("af4-expire-" + edit.Key, ok, "own and partner edits clear the group, the other group stays");
            }

            var repick = Hinted();
            repick.PickWithHint(0, Tip(4), Tip(4));
            Af("af4-expire-partner-repick", !Shown(repick, 1) && Shown(repick, 3));
            var failed = Hinted();
            failed.PickWithHint(0, 8 * Depth, 8 * Depth);
            Af("af4-expire-partner-pick-failed", !Shown(failed, 1) && Shown(failed, 3));

            var reach = Hinted();
            float old = reach.Config.GrabMaxReachScale;
            builds = reach.Instances[0].GraphBuilds;
            reach.Config.GrabMaxReachScale = 1.30f;
            bool cleared = !Shown(reach, 1) && !Shown(reach, 3);
            reach.Config.GrabMaxReachScale = old;
            Af("af4-expire-reach-scale-all-slots", cleared && !Shown(reach, 1) && !Shown(reach, 3) && reach.Instances[0].GraphBuilds == builds,
                "no recalculation before the next Pick");
            reach.PickWithHint(1, Tip(1), Tip(1));
            Af("af4-hint-returns-on-next-pick", Shown(reach, 1));

            var rest = Hinted();
            rest.Instances[0].CaptureRest();
            Af("af4-expire-rest-generation", !Shown(rest, 1) && !Shown(rest, 3));
            var ungrouped = Hinted();
            ungrouped.ResetGrabSlotLock(2);
            ungrouped.Config.GrabSlots[2].TargetGroupId = "";
            Af("af4-expire-unknown-group-clears-all", !Shown(ungrouped, 1) && !Shown(ungrouped, 3));
            var pasted = Hinted();
            pasted.InvalidatePendingLiveGrabForAllSlots();
            Af("af4-expire-paste", !Shown(pasted, 1) && !Shown(pasted, 3));
        }

        // ---- Source contracts for types that need the whole runtime ----------------------------

        public static void SourceContracts()
        {
            const string ctl = "SPCR/SPCRJointDynamicsController.cs", cc = "Core/SpcrSkirtCharaController.cs", inst = "Core/SkirtSpcrInstance.cs";
            string rest = Af6.Body(ctl, "void CaptureRest()");
            Af("af4-baseline-with-generation-source-contract", Af6.InOrder(rest, "SyncLengths(_ConstraintsStructuralVertical);",
                "++_restGeneration;", "CaptureRestBaseline();", "_pendingConstraintLengthRefresh = false;"));
            string build = Af6.Body(inst, "public bool Build(");
            Af("af4-baseline-bones-before-first-capture-source-contract", Af6.InOrder(build, "Controller._RootPointTbl = ",
                "AssignRestBaselineBones();", "Controller.UpdateJointConnection();", "Controller.ActivateRuntime("));
            string fresh = Af6.Body(ctl, "internal SkirtRestFreshness EvaluateRestFreshness()");
            Af("af4-freshness-direct-compare-source-contract", Af6.InOrder(fresh, "_restBaseline.CheckCaptured(_pendingConstraintLengthRefresh, _restGeneration, n)",
                "tr.localScale, p = tr.localPosition", "MatchesBone("));

            string fill = Af6.Body(ctl, "internal bool TryFillClothPathGraph(");
            string points = Af6.Body(ctl, "private SPCRJointDynamicsJob.Point[] BuildPointDataArray(");
            Af("af4-graph-edges-source-contract", Af6.InOrder(fill, "_IsComputeStructuralVertical, _VerticalStiffness", "in _ConstraintsStructuralVertical)",
                "edge._PointA._Index, edge._PointB._Index, edge._Length, maxReachScale", "_IsComputeStructuralHorizontal, _HorizontalTension",
                "in _ConstraintsStructuralHorizontal)", "edge._PointA._Index, edge._PointB._Index, edge._Length") &&
                !fill.Contains("_ConstraintsShear") && !fill.Contains("_ConstraintsBending"));
            Af("af4-slack-shared-source-contract", points.Contains("points[i].HorizontalSlack = EvaluateHorizontalSlack(rate);") &&
                points.Contains("var rate = GetDepthRate(src);") && Af6.Occurrences(fill, "EvaluateHorizontalSlack(GetDepthRate(") == 2);

            string pick = Af6.Body(cc, "public bool PickGrabSlot(int slotIndex)");
            Af("af4-pick-order-source-contract", Af6.InOrder(pick, "BeginGrabClothHintPick(slotIndex, slot);",
                "_lastPickFailure[slotIndex] = SkirtGrabPickFailure.None;", "TryGetOffsetGrabTarget(", "if (!TryCommitGrabPick(", "EvaluateGrabClothHint(slotIndex, slot, target);"));
            string update = Af6.Body(cc, "private void UpdateGrabTargets()");
            string resolve = Af6.Body(cc, "private bool TryResolveGrabSlot(");
            string offset = Af6.Body(cc, "private bool TryGetOffsetGrabTarget(");
            Af("af4-suppression-and-mapping-shared-source-contract",
                Af6.InOrder(update, "IsGrabSlotSuppressed(s, rearmSlot, out bool nextRearmRequired)", "if (suppress)", "ResetGrabSlotLock(s);",
                    "IsGrabSlotConfigured(rearmSlot)", "TryGetOffsetGrabTarget(s, rearmSlot,") &&
                !update.Contains("Cloth") && resolve.Contains("IsGrabRePickPending(slot, cfg.ChainIndex)") &&
                resolve.Contains("TryMapManualGrabChain(") && offset.Contains("basis.rotation * offset"));
            Af("af4-reset-locks-clears-hints-source-contract",
                Af6.Body(cc, "public void ResetGrabLocks()").Contains("ClearGrabClothHints();") &&
                Af6.Body(cc, "public void ReleaseAllSafe(").Contains("ResetGrabLocks();"));
            Af("af4-hint-not-in-late-update-source-contract", Af6.Body(cc, "internal void TickLateUpdate()").Contains("UpdateGrabTargets();") &&
                !Af6.Body(cc, "internal void TickLateUpdate()").Contains("Cloth"));

            string text = Af6.Body("UI/SpcrSkirtGui.GrabWindow.cs", "private string GetGrabClothHintText(");
            string status = Af6.Body("UI/SpcrSkirtGui.GrabWindow.cs", "private static string FormatGrabPickFailureStatus(");
            string banner = Af6.Body("UI/SpcrSkirtGui.GrabWindow.cs", "private static string FormatGrabPickFailureBanner(");
            Af("af4-hint-text-cached-source-contract", Af6.InOrder(text, "TryGetGrabClothHint(", "!= serial", "FormatGrabClothHint(hint)"));
            Af("af4-limit-text-only-for-64-source-contract",
                Af6.InOrder(status, "case SkirtGrabPickFailure.ChainUnmapped:", "status.grabPickUnmapped", "case SkirtGrabPickFailure.InvalidPoint:",
                    "status.grabPickInvalid", "case SkirtGrabPickFailure.ChainLimitExceeded:", "status.grabPickOutOfRange", "status.grabPickNone") &&
                Af6.InOrder(banner, "case SkirtGrabPickFailure.ChainUnmapped:", "grab.pickFailUnmapped",
                    "case SkirtGrabPickFailure.ChainLimitExceeded:", "grab.pickFailLimit", "grab.pickFailInvalid"));
        }
    }
}
