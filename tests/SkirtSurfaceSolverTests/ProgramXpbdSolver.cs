using System;
using System.Collections.Generic;
using System.Xml;
using SPCRSkirt.Config;
using SPCR.KKCompat;
using SPCRSkirt.Core;
using SPCRSkirt.Deform;
using X = SPCRSkirt.Core.SkirtXpbdSolverLogic;

internal static partial class Program
{
    private static void TestXpbdSolver()
    {
        Xpbd.Scalar();
        Xpbd.History();
        Xpbd.Guards();
        Xpbd.Loads();
        Xpbd.Cloth();
        Xpbd.Pins();
        Xpbd.Graphs();
        Xpbd.Reach();
        Xpbd.Tables();
        Xpbd.Transients();
        Xpbd.ContactJitter();
        Xpbd.AngleLimitJitter();
        Xpbd.Schema();
        Xpbd.ConfigCopies();
    }

    private static class Xpbd
    {
        private const float H = 1f / 120;

        private static bool Near(double x, double expected, double tolerance = 1e-5)
        {
            return Math.Abs(x - expected) <= tolerance;
        }

        // Fixed left endpoint, return signed correction on the right.
        private static float Step(float d, float rest, float stiffness, ref float lambda, float dt = H)
        {
            X.SolveDistanceConstraint(d, rest, rest, stiffness, stiffness, 0, 1, dt, false,
                ref lambda, out _, out float b);
            return b;
        }

        public static void Scalar()
        {
            bool ok = true;
            foreach (float s in new[] { 0f, -1, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
                ok &= double.IsPositiveInfinity(X.StiffnessToCompliance(s));
            double prev = double.PositiveInfinity;
            foreach (float s in new[] { float.Epsilon, .2f, .5f, .65f, .75f, .9f, 1 })
            {
                double alpha = X.StiffnessToCompliance(s);
                double expected = .001 * Math.Pow(1.0 / s - 1, 2);
                ok &= alpha < prev && (s == 1 ? alpha == 0 : Near(alpha / expected, 1));
                prev = alpha;
            }
            Check("ac1", ok && X.StiffnessToCompliance(2) == 0 &&
                Near(X.StiffnessToCompliance(.65f) / .0002899408, 1), "double compliance incl. subnormal stiffness");

            ok = true;
            foreach (float d in new[] { .08f, .10f, .11f, .12f, .14f })
            foreach (float wa in new[] { 0f, .25f, 1f })
            {
                float l = 0;
                X.SolveDistanceConstraint(d, .1f, .12f, 1, 1, wa, 1, H, false, ref l, out float a, out float b);
                ok &= Near(d + a + b, Math.Min(.12, Math.Max(.10, d))) && Near(a, wa * b) &&
                    (d < .1f ? l > 0 : d > .12f ? l < 0 : l == 0 && a == 0 && b == 0);
            }
            Check("ac2", ok, "slack boundaries and inverse masses");

            float old = -.01f;
            X.SolveDistanceConstraint(.10f, .1f, .12f, 1, 1, 0, 1, H, false, ref old, out _, out float delta);
            ok = old == 0 && Near(delta, .01);
            foreach (int side in new[] { -1, 1 })
            {
                old = 0;
                X.SolveDistanceConstraint(.1f + side * .02f, .1f, .1f, side < 0 ? 1 : 0, side < 0 ? 0 : 1,
                    0, 1, H, false, ref old, out _, out delta);
                ok &= old == 0 && delta == 0;
                float symmetric = Step(.1f + side * .02f, .1f, .65f, ref old);
                old = 0;
                X.SolveDistanceConstraint(.1f + side * .02f, .1f, .1f, .65f, .65f, 0, 1, H, true,
                    ref old, out _, out delta);
                ok &= Near(delta, symmetric, 1e-8);
            }
            old = -10;
            X.SolveDistanceConstraint(101, 100, 100, .85f, .6f, 0, 1, H, false, ref old, out _, out delta);
            Check("ac2-b", ok && Near(delta, 2.406, .001), "rollback, disabled side, bilateral and excess tension");
        }

        // Astra §2.1 in mm. Right edge has the opposite normal. The legacy control
        // drops history on a sign switch without undoing the applied displacement.
        private static double Sweep(int edges, int rounds, bool symmetric, bool legacy, out double residual)
        {
            float t = symmetric ? .65f : .85f, c = symmetric ? .65f : .6f;
            double target = symmetric ? 4.22223007 : 4.03200692;
            double initial = edges == 2 ? 10 : 1, x = initial;
            float[] l = new float[edges];
            residual = 0;
            for (int r = rounds - 1; r >= 0; r--)
            {
                for (int j = 0; j < edges; j++)
                {
                    int i = r % 2 == 0 ? j : edges - 1 - j;
                    float d = (float)(i == 0 ? x + 100 : i == 1 ? 72 - x : x - target + 100);
                    if (legacy && (d - 100) * l[i] > 0) l[i] = 0;
                    X.SolveDistanceConstraint(d, 100, 100, i == 2 ? .85f : t, i == 2 ? .85f : c,
                        0, 1, H, false, ref l[i], out _, out float b);
                    x += i == 1 ? -b : b;
                    double balance = x - initial - l[0] + l[1] - (edges == 3 ? l[2] : 0);
                    residual = Math.Max(residual, Math.Abs(balance));
                }
            }
            return x;
        }

        public static void History()
        {
            bool ok = true;
            foreach (int edges in new[] { 2, 3 })
            foreach (int rounds in new[] { 3, 4, 100 })
            foreach (bool symmetric in new[] { false, true })
            {
                double x = Sweep(edges, rounds, symmetric, false, out double residual);
                ok &= residual < .0001 && Math.Abs(x) < 100;
                if (edges == 3 && rounds == 100) ok &= Near(x, 1, .001);
                if (edges == 2 && rounds == 3 && !symmetric) ok &= Near(x, 1.40298, .001);
            }
            Check("ac3", ok, "2/3 edges, R=3/4/100, signed displacement balance");
            double legacy = Sweep(3, 100, false, true, out double loss);
            double symmetricOld = Sweep(3, 100, true, true, out double symLoss);
            double two = Sweep(2, 3, false, true, out double twoLoss);
            Check("ac3-b", Near(two, -.97685, .001) && Near(twoLoss, 6.90397, .001) &&
                Near(loss, .149798, .001) && Near(legacy, 1.026673, .001) &&
                Near(symLoss, .542777, .001) && Near(symmetricOld, 1.146342, .001),
                $"reset control x={legacy:F6}/{symmetricOld:F6}");
        }

        private static bool Skipped(float d, float w, float s, float dt, float old = 1)
        {
            bool solved = X.SolveDistanceConstraint(d, 1, 1, s, s, 0, w, dt, false, ref old, out float a, out float b);
            return !solved && old == 0 && a == 0 && b == 0;
        }

        public static void Guards()
        {
            bool ok = Skipped(2, 0, 1, H) && Skipped(2, 0, .65f, H) && Skipped(2, 0, .5f, H) &&
                Skipped(2, 1e-12f, 1, H) && Skipped(0, 1, 1, H) && Skipped(1e-6f, 1, 1, H) &&
                Skipped(2, 1, 1, 0) && Skipped(2, 1, 1, -1);
            foreach (float x in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
                ok &= Skipped(x, 1, 1, H) && Skipped(2, x, 1, H) && Skipped(2, 1, x, H) &&
                    Skipped(2, 1, 1, x) && Skipped(2, 1, 1, H, x);
            float l = 0;
            ok &= X.SolveDistanceConstraint(2, 1, 1, 1, 1, 0, 1 - .9995f, H, false, ref l, out _, out float b);
            Check("ac4", ok && Near(b, -1), "W before compliance, near-full pin, invalid and collapsed edges");

            float[] lambdas = { 3, 4 };
            float[] corrections = new float[2];
            int contacts = 0;
            for (int j = 0; j < 2; j++)
            {
                int i = 1 - j;
                if (!X.EvaluateConstraintInclusion(X.Kind.Shear, true, false, 1, 0, true, out bool solve, out bool collide))
                    continue;
                if (solve) corrections[i] = Step(i * 2, 1, 1, ref lambdas[i]);
                if (collide) contacts++;
            }
            Check("ac4-b", contacts == 2 && lambdas[0] == 0 && lambdas[1] == 3 &&
                corrections[0] == 0 && corrections[1] == -1, "reverse storage, contact after skip");
        }

        // 600 frames, measure the last 60 frame ends in mm.
        private static double Load(int n, int steps, int rounds, bool alternate, out double ripple,
            float tension = .65f, float compression = .65f, float slack = 0f)
        {
            double[] x = { 0, .1, .2 }, prev = (double[])x.Clone();
            float[] l = new float[3];
            float dt = 1f / (60 * steps);
            double rho = Math.Pow(.9, 1.0 / steps);
            double total = 0, min = double.MaxValue, max = double.MinValue;
            for (int frame = 0; frame < 600; frame++)
            {
                for (int sub = 0; sub < steps; sub++)
                {
                    for (int i = 1; i <= n; i++)
                    {
                        double start = x[i];
                        x[i] += rho * (start - prev[i] + 9.8 * dt * dt);
                        prev[i] = start;
                        l[i] = 0;
                    }
                    for (int r = rounds - 1; r >= 0; r--)
                    for (int j = 1; j <= n; j++)
                    {
                        int i = alternate && r % 2 == 1 ? n + 1 - j : j;
                        X.SolveDistanceConstraint((float)(x[i] - x[i - 1]), .1f, .1f + slack, tension, compression,
                            i == 1 ? 0 : 1, 1, dt, false, ref l[i], out float a, out float b);
                        x[i - 1] -= a;
                        x[i] += b;
                    }
                }
                if (frame < 540) continue;
                double error = (x[n] - (.1 + slack) * n) * 1000;
                min = Math.Min(min, error);
                max = Math.Max(max, error);
                total += error;
            }
            ripple = max - min;
            return total / 60;
        }

        private static float LastEdge(int rounds, bool verticalLast, out int order)
        {
            float x = 100, v = 0, h = 0;
            order = 0;
            for (int r = rounds - 1; r >= 0; r--)
            {
                bool hFirst = verticalLast || r % 2 == 1;
                order = (order << 1) | (hFirst ? 1 : 0);
                if (hFirst) x += Step(x, 80, .85f, ref h);
                x += Step(x, 100, 1, ref v);
                if (!hFirst) x += Step(x, 80, .85f, ref h);
            }
            return x;
        }

        public static void Loads()
        {
            bool single = true, coupled = true;
            double lo = 100, hi = 0, lo2 = 100, hi2 = 0;
            foreach (int s in new[] { 1, 2, 4 })
            {
                double minR = double.MaxValue, maxR = double.MinValue;
                foreach (int r in new[] { 1, 3, 6 })
                {
                    double mean = Load(1, s, r, false, out double ripple);
                    minR = Math.Min(minR, mean);
                    maxR = Math.Max(maxR, mean);
                    single &= Near(mean, .0002899408 * 9800 * Math.Pow(.9, 1.0 / s), .05) &&
                        maxR - minR <= .01 && ripple < .05;
                    lo = Math.Min(lo, mean);
                    hi = Math.Max(hi, mean);
                    double forward = Load(2, s, r, false, out _), alt = Load(2, s, r, true, out _);
                    if (r == 1) coupled &= forward >= 8.2 && forward <= 10.4 && Near(alt, forward);
                    else
                    {
                        coupled &= Near(forward, alt, .35);
                        lo2 = Math.Min(lo2, Math.Min(forward, alt));
                        hi2 = Math.Max(hi2, Math.Max(forward, alt));
                    }
                }
            }
            Check("ac5a", single && hi - lo <= .30, $"9 cases {lo:F4}..{hi:F4} mm");
            Check("ac5b", coupled && lo2 >= 7.5 && hi2 <= 8.5 && hi2 - lo2 <= 1, $"coupled R>=3 {lo2:F4}..{hi2:F4} mm");

            bool ok = true;
            foreach (int r in new[] { 2, 3, 6 })
            {
                float blocked = LastEdge(r, true, out int vOrder);
                float colored = LastEdge(r, false, out int oldOrder);
                ok &= Near(blocked, 100) && vOrder == (1 << r) - 1 &&
                    oldOrder == (r == 6 ? 0b101010 : 0b10) &&
                    (r == 6 ? colored < 100 : Near(colored, 90.46705, .001));
            }
            double x = 100, prev = x, power = 0;
            for (int i = 0; i < 1200; i++)
            {
                double free = 2 * x - prev;
                prev = x;
                float lambda = 0;
                x = free + Step((float)free, (float)(100 + 5 * Math.Sin(i * Math.PI / 12)), .5f, ref lambda);
                if (i >= 960) power += (x - 100) * (x - 100);
            }
            double gain = Math.Sqrt(power / 120) / 5;
            Check("ac5-b", ok && Near(gain, 3.857, .002), $"V last vs colored, undamped 5 Hz gain={gain:F4}");
        }

        private struct Graph : X.IGrabBuffers
        {
            public int[] Parents, Roots, Starts, Adj, Queue;
            public X.GrabState[] States;
            public X.Pin[] Pins;
            public int RootCount;
            public bool Loop;
            public int Parent(int i) { return Parents[i]; }
            public int RootId(int i) { return Roots[i]; }
            public int Start(int i) { return Starts[i]; }
            public int Neighbor(int j) { return Adj[j]; }
            public X.Pin GetPin(int i) { return Pins[i]; }
            public X.GrabState this[int i] { get { return States[i]; } set { States[i] = value; } }
            public void Enqueue(int index, int point) { Queue[index] = point; }
            public int Queued(int index) { return Queue[index]; }

            public void Solve(int hops, bool horizontal, params X.Pin[] pins)
            {
                Pins = pins;
                X.PropagateGrabInfluenceCsr(ref this, Parents.Length, RootCount, Loop, horizontal, hops, pins.Length);
            }

            public void Build(X.Edge[] edges)
            {
                int n = Parents.Length;
                Queue = new int[n];
                States = new X.GrabState[n];
                Starts = new int[n + 1];
                bool[] fixedPoints = new bool[n];
                for (int i = 0; i < n; i++) fixedPoints[i] = Parents[i] < 0;
                int[] scratch = new int[edges.Length];
                int e = X.BuildHorizontalCsr(n, fixedPoints, edges, edges.Length, scratch, Starts, null);
                Adj = new int[Math.Max(1, 2 * e)];
                Adj[0] = -1;
                X.BuildHorizontalCsr(n, fixedPoints, edges, edges.Length, scratch, Starts, Adj);
            }
        }

        // Open and ring H candidates: one extra edge at unequal chain ends.
        private static Graph Sheet(bool loop, params int[] depths)
        {
            int n = 0;
            int[] first = new int[depths.Length];
            for (int c = 0; c < depths.Length; c++)
            {
                first[c] = n;
                n += depths[c] + 1;
            }
            Graph g = new Graph { Parents = new int[n], Roots = new int[n], Loop = loop, RootCount = depths.Length };
            var edges = new List<X.Edge>();
            for (int c = 0; c < depths.Length; c++)
            {
                for (int d = 0; d <= depths[c]; d++)
                {
                    int i = first[c] + d;
                    g.Parents[i] = d == 0 ? -1 : i - 1;
                    g.Roots[i] = c;
                }
                int next = (c + 1) % depths.Length;
                if (next == 0 && !loop) continue;
                int a = depths[c], b = depths[next];
                for (int d = 1; d <= Math.Min(a, b) + (a == b ? 0 : 1); d++)
                    edges.Add(new X.Edge(first[c] + Math.Min(a, d), first[next] + Math.Min(b, d)));
            }
            g.Build(edges.ToArray());
            return g;
        }

        private static X.Pin Pin(int point, float weight = 1, int slot = 0, float release = .15f)
        {
            return new X.Pin { Point = point, Weight = weight, Slot = slot, ReleaseScale = release };
        }

        // Astra §1.2. The actual built-in presets supply the cloth model parameters.
        private sealed class Material
        {
            public float T, C, Shear, BV, BH, Slack, HardRoot, HardHem, RRoot, RHem;
            public int R;
            public Material(float t, float c, float shear, float bv, float bh, float slack,
                float h0, float h1, float r0, float r1, int rounds)
            {
                T = t; C = c; Shear = shear; BV = bv; BH = bh; Slack = slack;
                HardRoot = h0; HardHem = h1; RRoot = r0; RHem = r1; R = rounds;
            }
        }

        private sealed class Link
        {
            public int A, B;
            public float Rest, Slack, T, C, Lambda;
        }

        private struct Lift
        {
            public double Sag, Initial, B, C, VerticalError;
        }

        private enum Model { Xpbd, OldPbd, Draft }

        private static float Slack(float hem, int a, int b)
        {
            return .5f * (hem * (a % 4) / 3 + hem * (b % 4) / 3);
        }

        private static Lift Simulate(Material m, int length, Model model)
        {
            // Four columns, fixed roots, units mm, no contacts or angle limit.
            var graph = Sheet(false, 3, 3, 3, 3);
            var links = new List<Link>();
            double[] x = new double[16], y = new double[16];
            for (int i = 0; i < 16; i++)
            {
                x[i] = 80 * (i / 4);
                y[i] = length * (i % 4);
            }
            double[] px = (double[])x.Clone(), py = (double[])y.Clone();
            bool draft = model == Model.Draft, pbd = model == Model.OldPbd;
            void Add(int a, int b, float s, bool horizontal = false)
            {
                double dx = x[b] - x[a], dy = y[b] - y[a];
                float hem = draft && m.Slack == .035f ? .020f : m.Slack;
                links.Add(new Link { A = a, B = b, T = s, C = horizontal ? m.C : s,
                    Rest = (float)Math.Sqrt(dx * dx + dy * dy),
                    Slack = horizontal || (draft && a / 4 != b / 4) ? Slack(hem * 1000, a, b) : 0 });
            }
            for (int c = 0; c < 8; c += 4)
                for (int d = 1; d <= 3; d++) Add(c + d, c + d + 8, m.BH);
            for (int c = 0; c < 16; c += 4)
                for (int d = 0; d < 2; d++) Add(c + d, c + d + 2, m.BV);
            for (int c = 0; c < 12; c += 4)
                for (int d = 0; d < 3; d++)
                {
                    Add(c + d + 1, c + d + 4, m.Shear);
                    Add(c + d, c + d + 5, m.Shear);
                }
            for (int c = 0; c < 12; c += 4)
                for (int d = 1; d <= 3; d++) Add(c + d, c + d + 4, m.T, true);
            int nonVertical = links.Count;
            for (int c = 0; c < 16; c += 4)
                for (int d = 0; d < 3; d++) Add(c + d, c + d + 1, 1);
            if (draft)
            {
                var colors = new List<List<Link>>();
                var used = new List<int>();
                foreach (Link e in links)
                {
                    int mask = (1 << e.A) | (1 << e.B), k = 0;
                    while (k < used.Count && (used[k] & mask) != 0) k++;
                    if (k == used.Count) { used.Add(0); colors.Add(new List<Link>()); }
                    used[k] |= mask;
                    colors[k].Add(e);
                }
                links.Clear();
                foreach (var color in colors) links.AddRange(color);
                nonVertical = links.Count;
            }

            Lift lift = default;
            double b0 = 0, c0 = 0;
            for (int step = 0; step < 6000; step++)
            {
                bool grab = step >= 3000;
                if (step == 3000)
                {
                    b0 = y[7]; c0 = y[11];
                    lift.Sag = b0 - 3 * length;
                    graph.Solve(pbd ? 0 : 2, true, Pin(3));
                }
                for (int i = 1; i < 16; i++)
                {
                    if (i % 4 == 0) continue;
                    float rate = (i % 4) / 3f;
                    double rho = Math.Sqrt(1 - (m.RRoot + (m.RHem - m.RRoot) * rate) * .01);
                    float hard = (m.HardRoot + (m.HardHem - m.HardRoot) * rate) * .01f;
                    float f = X.ComputeSaturatedHardness(hard, .15f, graph[i].Influence, .5f);
                    double xx = x[i] + rho * (x[i] - px[i]);
                    double yy = y[i] + rho * (y[i] - py[i] + 9800.0 / 14400);
                    px[i] = x[i]; py[i] = y[i];
                    x[i] = xx + f * (80 * (i / 4) - xx);
                    y[i] = yy + f * (length * (i % 4) - yy);
                }
                if (grab) { x[3] = -1.5 * length; y[3] = 2 * length; }
                foreach (Link e in links) e.Lambda = 0;
                for (int r = m.R - 1; r >= 0; r--)
                {
                    for (int j = 0; j < links.Count; j++)
                    {
                        Link e = links[r % 2 == 1 && j < nonVertical ? nonVertical - j - 1 : j];
                        int a = e.A, b = e.B;
                        float wa = a % 4 == 0 || (grab && a == 3 && !pbd) ? 0 : 1;
                        float wb = b % 4 == 0 || (grab && b == 3 && !pbd) ? 0 : 1;
                        if (wa + wb == 0) continue;
                        double dx = x[b] - x[a], dy = y[b] - y[a];
                        float d = (float)Math.Sqrt(dx * dx + dy * dy);
                        bool expanded = grab && e.T == 1 && b <= 3;
                        float upper = expanded ? 1.05f * length : e.Rest + e.Slack;
                        float fa, fb;
                        if (pbd)
                        {
                            float scale = e.T == 1 ? 1 : .25f * .25f / m.R;
                            float correction = (d > upper ? (upper - d) * e.T : Math.Max(0, e.Rest - d) * e.C)
                                * scale / (wa + wb);
                            fa = wa * correction; fb = wb * correction;
                        }
                        else
                        {
                            if (draft && ((d >= e.Rest && d <= upper) || (d > upper && e.Lambda > 0) ||
                                (d < e.Rest && e.Lambda < 0))) e.Lambda = 0;
                            if (!X.SolveDistanceConstraint(d, e.Rest, upper, e.T, e.C, wa, wb, H, expanded,
                                ref e.Lambda, out fa, out fb)) continue;
                        }
                        x[a] -= fa * dx / d; y[a] -= fa * dy / d;
                        x[b] += fb * dx / d; y[b] += fb * dy / d;
                    }
                    if (grab) { x[3] = -1.5 * length; y[3] = 2 * length; }
                }
                if (step == 3001) lift.Initial = (b0 - y[7]) / length;
            }
            lift.B = (b0 - y[7]) / length;
            lift.C = (c0 - y[11]) / length;
            for (int i = 5; i < 16; i++)
            {
                if (i % 4 == 0) continue;
                double dx = x[i] - x[i - 1], dy = y[i] - y[i - 1];
                lift.VerticalError = Math.Max(lift.VerticalError, Math.Abs(Math.Sqrt(dx * dx + dy * dy) - length));
            }
            return lift;
        }

        public static void Cloth()
        {
            bool ok = true;
            float last = -1;
            foreach (float hardness in new[] { 0f, .001f, .03f, .3f, float.MaxValue })
            {
                float prev = 0;
                foreach (float dt in new[] { 0f, .25f, 1, 2 })
                {
                    float f = X.ComputeSaturatedHardness(hardness, 1, 0, dt);
                    ok &= f >= prev && f < 1;
                    prev = f;
                }
                ok &= prev >= last;
                last = prev;
            }
            foreach (float bad in new[] { -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
                ok &= X.ComputeSaturatedHardness(bad, 1, 0, 1) == 0 && X.ComputeSaturatedHardness(1, bad, 0, 1) == 0 &&
                    X.ComputeSaturatedHardness(1, 1, bad, 1) == 0 && X.ComputeSaturatedHardness(1, 1, 0, bad) == 0;
            double reduced = .03 * (1 - .85 * .274625);
            Check("ac6", ok && Near(X.ComputeSaturatedHardness(.03f, .15f, .274625f, 1), reduced / (1 + reduced)) &&
                Near(X.ComputeSaturatedHardness(.03f, 1, 0, 1), .0291262) &&
                Near(X.ComputeSaturatedHardness(.3f, 1, 0, Math.Min(1.5f, 60 * .25f / 8)), .402985) &&
                Near(X.ComputeSaturatedHardness(.03f, 1, 0, 60 * (1f / 30) / 4), .007444),
                "saturation, 15 fps and capture clock");

            Material[] expected = {
                new Material(.85f,.6f,.5f,.5f,.55f,.005f,5,.3f,3,6,3),
                new Material(.65f,.45f,.3f,.4f,.35f,.015f,3,.15f,1.5f,4.5f,3),
                new Material(.55f,.35f,.25f,.25f,.25f,.030f,2,.10f,.8f,2.5f,3),
                new Material(.45f,.20f,.15f,.15f,.15f,.035f,1.5f,.10f,1,3,2)
            };
            string[] names = { "TightSkirt", "MMDD_PleatedSkirt", "MMDD_FlareSkirt", "SoftCloth" };
            float[] twists = { .45f, .35f, .35f, .35f };
            int[] angles = { 95, 115, 120, 115 };
            float[] friction = { .12f, .12f, .10f, .10f };
            Material[] presets = new Material[names.Length];
            double previousNoSlack = -1, previousWithSlack = -1;
            for (int i = 0; i < names.Length; i++)
            {
                SPCRSkirtConfig cfg = BuiltInSkirtPresets.Create(names[i]);
                Material e = expected[i];
                var m = new Material(cfg.HorizontalTension, cfg.HorizontalCompression, cfg.ShearStiffness,
                    cfg.BendingVertical, cfg.BendingHorizontal, cfg.HorizontalSlackCurve.Keys[1].Value,
                    cfg.HardnessCurve.Keys[0].Value, cfg.HardnessCurve.Keys[1].Value,
                    cfg.ResistanceCurve.Keys[0].Value, cfg.ResistanceCurve.Keys[1].Value, cfg.Relaxation);
                presets[i] = m;
                bool values = cfg.SchemaVersion == 14 && cfg.PresetName == names[i] && cfg.Enabled &&
                    cfg.SubSteps == 2 && m.R == e.R && cfg.VerticalStiffness == 1f &&
                    cfg.IsComputeStructuralVertical && cfg.IsComputeStructuralHorizontal && cfg.IsComputeShear &&
                    cfg.IsComputeBendingVertical && cfg.IsComputeBendingHorizontal && cfg.IsEnableSurfaceCollision &&
                    cfg.IsCollideStructuralVertical && cfg.IsCollideStructuralHorizontal && !cfg.IsCollideShear &&
                    cfg.PointRadius == .008f && cfg.UseLimitAngles && cfg.LimitFromRoot &&
                    cfg.AutoSettleOnInit && cfg.AutoSettleOnPoseSnap && cfg.RingAntiTwist == twists[i] &&
                    cfg.LimitAngle == angles[i] && cfg.Colliders.ColliderFriction == friction[i] &&
                    m.T == e.T && m.C == e.C && m.Shear == e.Shear && m.BV == e.BV && m.BH == e.BH &&
                    CurveMatches(cfg.HorizontalSlackCurve, 0f, e.Slack) &&
                    CurveMatches(cfg.HardnessCurve, e.HardRoot, e.HardHem) &&
                    CurveMatches(cfg.ResistanceCurve, e.RRoot, e.RHem);
                Check("ac6b-preset-values", values, names[i] + " matches the complete v2 preset table");

                // H edge along gravity, zero hardness and common damping; compare excess above the upper bound.
                double noSlack = Load(1, cfg.SubSteps, cfg.Relaxation, false, out _, m.T, m.C);
                double withSlack = Load(1, cfg.SubSteps, cfg.Relaxation, false, out _, m.T, m.C, m.Slack);
                double theoretical = X.StiffnessToCompliance(m.T) * 9800 * Math.Pow(.9, 1.0 / cfg.SubSteps);
                Check("ac6b-horizontal-order", noSlack > previousNoSlack && withSlack > previousWithSlack &&
                    Near(noSlack, theoretical, .05) && Near(withSlack, theoretical, .05),
                    $"{names[i]} excess: zero slack={noSlack:F4} mm, preset slack={withSlack:F4} mm");
                previousNoSlack = noSlack;
                previousWithSlack = withSlack;
            }
            foreach (int length in new[] { 50, 80, 120 })
            {
                double sag = -1, b = 10, c = 10;
                foreach (Material m in presets)
                {
                    Lift lift = Simulate(m, length, Model.Xpbd);
                    float lambda = 0;
                    bool rigid = Near(length + 1 + Step(length + 1, length, 1, ref lambda), length);
                    Check("ac6b-cloth-order", rigid && lift.Sag > sag && lift.B < b && lift.C < c &&
                        lift.Initial > 0 && lift.VerticalError < 3,
                        $"L={length} T={m.T} sag={lift.Sag:F3} initial={lift.Initial:F4} B/C={lift.B:F4}/{lift.C:F4} V={lift.VerticalError:F3}");
                    sag = lift.Sag; b = lift.B; c = lift.C;
                }
            }
            Lift modern = Simulate(presets[1], 80, Model.Xpbd), old = Simulate(presets[1], 80, Model.OldPbd);
            Check("ac7", modern.B > old.B * 1.5 && modern.C > old.C * 1.5,
                $"B/C XPBD {modern.B:F4}/{modern.C:F4} vs PBD {old.B:F4}/{old.C:F4}");
            Lift flare = Simulate(presets[2], 50, Model.Draft), soft = Simulate(presets[3], 50, Model.Draft);
            Check("ac7-b", soft.B > flare.B && Slack(0, 3, 7) == 0 && Near(Slack(.015f, 3, 7), .015),
                $"draft reversal {flare.B:F4} < {soft.B:F4}, H slack per edge");
        }

        private static X.ReachInterval One(float length, float scale, float weight, float distance, bool rigid = true)
        {
            X.ReachPath path = default;
            path.AddEdge(length, length * (1 + (scale - 1) * weight));
            return X.ComputeReachInterval(path, distance, rigid);
        }

        public static void Pins()
        {
            bool ok = X.ComputePinStepFactor(0, H) == 0 && X.ComputePinStepFactor(2, H) == 1 &&
                X.ComputePinStepFactor(-1, H) == 0 && X.ComputePinStepFactor(.5f, 0) == 0;
            foreach (int steps in new[] { 1, 2, 4 })
            foreach (int rounds in new[] { 2, 3 })
            foreach (float p in new[] { .5f, 1f })
            {
                float x = 0, prev = 0;
                for (int s = 0; s < steps; s++)
                {
                    float start = x, free = x + (x - prev);
                    float drive = X.ComputePinStepFactor(p, 1f / (60 * steps));
                    float direct = (100 - free) * drive;
                    x = free + direct;
                    for (int r = 0; r < rounds; r++) if (p == 1) x = 100;
                    float v = X.RemoveGrabDisplacement((x - start) * Right, direct * Right, drive).X;
                    prev = x - v * (float)Math.Pow(1 - .8 * p, 1.0 / steps);
                }
                ok &= Near(x, 100 * p, .001) && Near(x - prev, 0);
            }
            float root = 40 * .5f;
            Check("ac7-c", ok && Near(root + One(100, 1.05f, 1, 160 - root).Distance, 125),
                "partial vs full, compensated history, moving root");
        }

        private static bool Equal(int[] actual, params int[] expected)
        {
            if (actual.Length != expected.Length) return false;
            for (int i = 0; i < actual.Length; i++) if (actual[i] != expected[i]) return false;
            return true;
        }

        private static double Twist(Graph g, int depth, bool previous)
        {
            double sum = 0, sin = 0, cos = 0;
            for (int c = 0; c < 4; c++)
            {
                double w = .1 * (1 - g[c * 3 + depth].Influence);
                sum += w;
                sin += w * Math.Sin(Math.PI / 6);
                cos += w * Math.Cos(Math.PI / 6);
            }
            if (sum == 0) return 0;
            double angle = Math.Atan2(sin, cos) * 180 / Math.PI;
            return -angle * (1 - Math.Sqrt(.01)) * (1 - g[depth].Influence) * (previous ? .7 : 1);
        }

        public static void Graphs()
        {
            Graph ring = Sheet(true, 1,1,1,1,1,1,1,1);
            float[] rate = { 1, .65f, .3f, .12f };
            bool ok = true;
            for (int h = 0; h <= 3; h++)
            {
                ring.Solve(h, true, Pin(1));
                for (int c = 0; c < 8; c++)
                {
                    int d = Math.Min(c, 8 - c);
                    ok &= Near(ring[2 * c + 1].Influence, d <= h ? rate[d] : 0);
                }
            }
            Graph open = Sheet(false, 1,1,1,1,1,1,1,1);
            open.Solve(3, true, Pin(1));
            Check("ac8", ok && open[15].Influence == 0 && ring[15].Influence == .65f, "resolved open/loop, hops 0..3");
            Graph two = Sheet(true, 1,1);
            ok = two.Adj.Length == 2;
            two.Build(new[] { new X.Edge(1,3), new X.Edge(3,1), new X.Edge(1,1), new X.Edge(0,1),
                new X.Edge(1,4), new X.Edge(-1,2) });
            X.Edge pair = new X.Edge(0,2), reverse = new X.Edge(2,0);
            Graph deep = Sheet(false, 90);
            deep.Solve(3, true, Pin(90));
            Check("ac8-b", ok && Equal(two.Adj, 3,1) && pair.IsDuplicate(X.Kind.BendingHorizontal, reverse, X.Kind.BendingHorizontal) &&
                pair.IsDuplicate(X.Kind.Shear, reverse, X.Kind.Shear) &&
                !pair.IsDuplicate(X.Kind.Shear, reverse, X.Kind.StructuralHorizontal) &&
                deep[1].ChainWeight == 1 && deep[1].Influence == 1 && deep[0].Influence == 0 && deep[0].Up == 1,
                "2/4 column reverse duplicates, invalid edges, 90 levels");

            Graph mod = Sheet(false, 6,3,6);
            mod.Solve(3, true, Pin(4));
            Check("ac9", Equal(mod.Starts, 0,0,1,2,3,4,4,4,4,6,8,12,12,13,14,15,16,16,16) &&
                Equal(mod.Adj, 8,9,10,10,1,12,2,13,3,4,14,15,8,9,10,10) &&
                mod[3].Distance == -1 && mod[10].Distance == 1 && mod[14].Distance == 2 && mod[15].Distance == 2,
                "6/3/6 full CSR, no A4-B3-A3 backflow");
            Graph shortLong = Sheet(false, 3,6);
            shortLong.Solve(3, true, Pin(10));
            mod.Solve(3, false, Pin(4));
            Check("ac9-b", shortLong.Starts[10] == shortLong.Starts[11] && shortLong[3].Influence == 0 &&
                deep.Adj.Length == 1 && deep.Adj[0] == -1 && deep.Starts[91] == 0 &&
                mod[10].Influence == 0 && mod[4].Influence == 1, "isolated B6, E=0, H off");

            Graph multi = Sheet(false, 1,1,1);
            X.Pin[] pins = { Pin(1, 1, 3, .1f), Pin(3, .5f, 1), Pin(5, 1, 0, .2f) };
            ok = true;
            foreach (float release in new[] { .2f, .1f })
            {
                pins[2].ReleaseScale = release;
                for (int order = 0; order < 2; order++)
                {
                    multi.Solve(2, true, pins);
                    ok &= multi[3].PinWeight == .5f && multi[3].ChainWeight == .5f &&
                        multi[3].Influence == .65f && multi[3].ReleaseScale == .1f &&
                        multi[3].Owner == (release == .2f ? 3 : 0);
                    Array.Reverse(pins);
                }
            }
            Check("ac10", ok, "max vs direct, release then slot independent of traversal order");

            Graph branch = Sheet(false, 3,2);
            branch.Parents[3] = 1;
            branch.Build(new[] { new X.Edge(1,5), new X.Edge(2,6) });
            branch.Solve(2, true, Pin(3));
            ok = branch[1].Influence == 1 && branch[2].Influence == 0 && branch[6].Influence == 0;
            branch.Solve(2, true, Pin(2));
            Check("ac10-b", ok && branch[3].Influence == 0 && branch[6].Influence == .65f, "X2/Y2 siblings");

            Graph chain = Sheet(false, 6,6);
            int mid = SkirtGrabMath.ResolveChainDepthIndex(7, .4f);
            chain.Solve(1, true, Pin(mid));
            Check("ac11", mid == 3 && chain[1].Influence == 1 && chain[2].Influence == 1 &&
                Near(chain[4].Influence, .65) && Near(chain[5].Influence, .4225) && Near(chain[6].Influence, .274625) &&
                Near(chain[11].Influence, .4225) && chain[11].ChainWeight == 0, "independent up and down");
            chain.Solve(1, true, Pin(mid, .4f));
            ok = Near(chain[4].Influence, .26);
            chain.Solve(1, true);
            foreach (X.GrabState s in chain.States)
                ok &= s.Owner == -1 && s.Influence == 0 && s.ReleaseScale == 1 && s.PinWeight == 0 && s.ChainWeight == 0;
            Check("ac11-b", ok, "partial seed and clear on release");

            Graph four = Sheet(true, 2,2,2,2);
            four.Solve(0, true, Pin(1));
            Check("ac12", Near(Twist(four, 1, false), 0) && Near(Twist(four, 1, true), 0), "both histories masked");
            four.Solve(0, true, Pin(1), Pin(4,1,1), Pin(7,1,2), Pin(10,1,3));
            Check("ac12-b", Twist(four, 1, false) == 0 && Twist(four, 1, true) == 0 &&
                Near(Twist(four, 2, false), -9.45) && Near(Twist(four, 2, true), -6.615), "all pinned and child rotation");

            X.Pin[] sample = { Pin(1), Pin(4,.5f,1) };
            four.Solve(2, true, sample);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++) four.Solve(2, true, sample);
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Check("ac12 GC", bytes == 0, $"100 propagation passes allocated {bytes} bytes");
        }

        // Reduced 1D contracts for Wave 2 consumers. Positive is the rest direction.
        private static float Target(float anchor, float raw, float weight = 1)
        {
            float offset = raw - anchor;
            float d = One(100, 1.15f, weight, Math.Abs(offset)).Distance;
            return anchor + (offset < 0 ? -d : d);
        }

        private static X.Pin Winner(X.Pin a, X.Pin b)
        {
            return b.Weight > a.Weight || (b.Weight == a.Weight && b.Slot < a.Slot) ? b : a;
        }

        private static float HandContactWeight(int point, X.Pin winner, int selfHandBit, int pinHandBit)
        {
            return point == winner.Point && selfHandBit != 0 && selfHandBit == pinHandBit ? 0 : 1;
        }

        private static bool Settle(float dt, int steps)
        {
            float x = 0, factor = X.ComputeSettlePinStepFactor(.5f, steps);
            for (int s = 0; s < steps; s++)
            {
                x += (100 - x) * factor;
                float lambda = 0;
                float projection = Step(101, 100, .65f, ref lambda, dt);
                if (!Near(projection, -1 / (1 + .0002899408 / (dt * dt)))) return false;
                if (s + 1 == steps / 2 && !Near(x, 29.28932, .001)) return false;
            }
            float previous = x;
            float normal = 0;
            return Near(x, 50, .001) && Near(x + (x - previous), 50, .001) &&
                Near(Step(101, 100, .65f, ref normal), -.19324, .001);
        }

        public static void Reach()
        {
            X.ReachPath path = default;
            for (int i = 0; i < 3; i++) path.AddEdge(.1f, .115f);
            X.ReachInterval range = X.ComputeReachInterval(path, .336f, true);
            float edge = range.Allocate(.1f, .115f);
            bool ok = Near(range.Min, 0) && Near(range.Max, .345) && Near(edge, .112) &&
                Near(X.ReachInterval.CorrectBending(.2f, .2f, edge * 2), .224);
            path = default;
            path.AddEdge(100,115); path.AddEdge(100,115);
            range = X.ComputeReachInterval(path, 224, true);
            ok &= Near(range.Allocate(100,115), 112);
            path = default;
            path.AddEdge(100,110); path.AddEdge(30,35);
            range = X.ComputeReachInterval(path, 139, true);
            Check("ac13", ok && Near(range.Min, 65) && Near(range.Max, 145) &&
                Near(range.Allocate(100,110), 106) && Near(range.Allocate(30,35), 33) &&
                One(100, 1, 1, 0, false).Min == 0, "triangle bounds, unequal budgets and BV path ratio");

            float ancestor = Target(0, 100), child = Target(ancestor, -100);
            X.Pin winner = Winner(Pin(1, .5f, 0), Winner(Pin(1, 1, 3), Pin(1, 1, 2)));
            Graph graph = Sheet(false, 2);
            graph.Solve(0, true, winner);
            float[] raw = { 20, 30, 250, -250 };
            float resolved = Target(0, raw[graph[1].Owner]);
            float native = 115;
            float pinch = Math.Min(60, resolved - native);
            Check("ac13-b", Near(child, -15) && child != -100 && Near(Target(0, 115, .5f), 107.5) &&
                winner.Slot == 2 && graph[1].Owner == winner.Slot && Near(pinch, 0) &&
                Math.Min(60, raw[winner.Slot] - native) == 60, "ancestor conflict and L1/L2 winner");

            ok = HandContactWeight(1, winner, 1, 1) == 0 && HandContactWeight(1, winner, 2, 1) == 1 &&
                HandContactWeight(1, winner, 0, 1) == 1 && HandContactWeight(2, winner, 1, 1) == 1;
            float[] bary = { .5f, .25f, .25f };
            float scale = X.ComputeContactScale(12f, bary[1] * bary[1] + bary[2] * bary[2],
                bary[0] * bary[0], Math.Max(bary[1], bary[2]), out float residual);
            for (int i = 1; i < 3; i++) ok &= Near(scale * bary[i], 12 * .25 / .175);
            ok &= Near(residual, 12 * (1 - .125 / .175));
            float free = .34f * .34f + 2 * .33f * .33f;
            ok &= X.ComputeContactScale(12, free, 0, .34f, out residual) == 12 / free && residual == 0;
            float bodyRadius = 50, desired = 10, limit = 30;
            float safe = Math.Max(desired, bodyRadius);
            float candidate = Math.Min(safe, limit);
            float final = candidate < bodyRadius ? safe : candidate;
            Check("ac13-d", ok && final == 50 && final - limit == 20 && .5f * (desired + final) == 30 &&
                Near((safe - desired) / H * .001, 4.8), "self hand, weighted face, body priority, display blend");

            // Refresh all originals before rebuilding the flat table on a parameter change.
            float[] originals = new float[5], flat = new float[5];
            int generation = 0;
            float parent = 0;
            foreach (float rest in new[] { 100f, 120f })
            {
                parent = rest;
                for (int i = 0; i < originals.Length; i++) originals[i] = rest;
                generation++;
                Array.Copy(originals, flat, flat.Length);
            }
            float displayed = 138;
            Array.Clear(flat, 0, flat.Length);
            Array.Copy(originals, flat, flat.Length);
            float lambda = 0;
            float reset = displayed + Step(displayed, flat[0], 1, ref lambda);
            Check("ac13-e", generation == 2 && parent == 120 && flat[0] == parent && reset == parent &&
                Near(One(parent, 1.05f, 1, displayed).Max, 126) && Settle(.016f, 8) && Settle(.020f, 24),
                "rest snapshot, settle clock and return to normal");
        }

        // KK value copies borrow storage. Only the pending/active owner disposes it.
        private struct TablesOwner
        {
            public NativeArray<int> Edges, Starts, Adj;
            public NativeArray<float> Lambdas;
            public int Count, Allocations;
            private static int live;

            private NativeArray<T> Allocate<T>(int size, int fail) where T : struct
            {
                if (Allocations++ == fail) throw new InvalidOperationException("injected");
                var a = new NativeArray<T>(Math.Max(1, size), Allocator.Persistent);
                live++;
                return a;
            }

            private static void Release<T>(ref NativeArray<T> array) where T : struct
            {
                if (array.IsCreated) { array.Dispose(); live--; }
                array = default;
            }

            public void Dispose()
            {
                Release(ref Edges);
                Release(ref Lambdas);
                Release(ref Starts);
                Release(ref Adj);
                Count = 0;
            }

            public bool Replace(int[] edges, int fail = -1)
            {
                TablesOwner pending = default;
                try
                {
                    pending.Count = edges.Length;
                    pending.Edges = pending.Allocate<int>(edges.Length, fail);
                    pending.Lambdas = pending.Allocate<float>(edges.Length, fail);
                    pending.Starts = pending.Allocate<int>(4, fail);
                    pending.Adj = pending.Allocate<int>(0, fail);
                    for (int i = 0; i < pending.Count; i++) pending.Edges[i] = edges[i];
                    TablesOwner old = this;
                    this = pending;
                    pending = old;
                    return true;
                }
                catch (InvalidOperationException) { return false; }
                finally { pending.Dispose(); }
            }

            private int Visits()
            {
                int visits = 0;
                for (int iter = 0; iter < Count; iter++)
                    if (Edges[Count - 1 - iter] >= 0) visits++;
                for (int i = 0; i < Starts.Length - 1; i++)
                    for (int j = Starts[i]; j < Starts[i + 1]; j++)
                        if (Adj[j] >= 0) visits++;
                return visits;
            }

            public static bool Test()
            {
                TablesOwner owner = default;
                bool ok = true;
                int[] empty = new int[0], first = { 1, 2 }, second = { 3, 4 };
                for (int i = 0; i < 4; i++) ok &= !owner.Replace(first, i) && live == 0 && !owner.Edges.IsCreated;
                ok &= owner.Replace(empty) && owner.Visits() == 0 && owner.Edges.Length == 1 &&
                    owner.Lambdas.Length == 1 && owner.Adj.Length == 1 && owner.Starts[3] == 0;
                ok &= owner.Replace(first) && owner.Visits() == 2;
                owner.Lambdas[1] = 9;
                NativeArray<int> borrowed = owner.Edges;
                for (int i = 0; i < 4; i++)
                    ok &= !owner.Replace(second, i) && live == 4 && owner.Edges[0] == 1 && owner.Lambdas[1] == 9;
                ok &= owner.Replace(second) && owner.Count == 2 && owner.Edges[0] == 3 && owner.Lambdas[1] == 0;
                ok &= borrowed.IsCreated && borrowed[0] == 1;
                ok &= owner.Replace(empty) && owner.Count == 0;
                owner.Dispose();
                owner.Dispose();
                ok &= live == 0 && owner.Replace(first);
                owner.Dispose();
                return ok && live == 0;
            }
        }

        public static void Tables()
        {
            bool ok = true;
            int cases = 0;
            foreach (X.Kind kind in Enum.GetValues(typeof(X.Kind)))
            for (int flags = 0; flags < 64; flags++)
            {
                bool compute = (flags & 1) != 0, fixedEnds = (flags & 2) != 0, collide = (flags & 4) != 0;
                bool t = (flags & 8) != 0, c = (flags & 16) != 0;
                // Bit 5 toggles surface collision, deliberately absent from the edge API.
                bool keep = X.EvaluateConstraintInclusion(kind, compute, fixedEnds, t ? 1 : 0, c ? 1 : 0,
                    collide, out bool distance, out bool edge);
                bool active = compute && !fixedEnds;
                bool h = kind == X.Kind.StructuralHorizontal;
                bool bend = kind == X.Kind.BendingHorizontal || kind == X.Kind.BendingVertical;
                ok &= keep == (active && (h || t || (!bend && collide))) &&
                    distance == (active && (t || (h && c))) && edge == (active && !bend && collide);
                cases++;
            }
            Check("ac16", ok, $"{cases} combinations, surface independent");
            Check("ac16-b", TablesOwner.Test(), "KK pending failure at every allocation, replace, dispose twice, re-init");
        }

        private static bool LegacyRelease(int rounds)
        {
            double x = 130, y = 260, px = x, py = y;
            double[] expected = rounds == 2 ? new[] { 222.5, 200, 188.75, 188.75, 194.375 }
                : rounds == 3 ? new[] { 215.0, 192.5, 192.5, 198.125, 200.9375 }
                : new[] { 205.625, 195.78125, 198.2421875, 200.087890625, 200.24169921875 };
            for (int step = 0; step < expected.Length; step++)
            {
                double a = 2 * x - px, b = 2 * y - py;
                px = x; py = y;
                x = a; y = b;
                for (int r = rounds - 1; r >= 0; r--)
                {
                    if (r % 2 == 0) x = 100;
                    double t = (y - x - 100) / 2;
                    x += t; y -= t;
                    if (r % 2 != 0) x = 100;
                }
                if (!Near(y, expected[step])) return false;
                if (rounds == 3 && step == 0 && !Near((y - py) * .12, -5.4)) return false;
                if (rounds == 3 && step == 3 && !Near((y - py) * .12, .675)) return false;
            }
            return true;
        }

        private enum Release { Off, Empty, Hidden, Resume }

        private static bool Released(Release mode)
        {
            float[] x = { 0, 130, 260 }, previous = (float[])x.Clone();
            var edges = new X.StretchState[3];
            for (int i = 1; i <= 2; ++i)
                edges[i] = new X.StretchState { Request = .3f, Excess = .3f };
            Graph g = Sheet(false, 2);
            g.Solve(0, true, Pin(2));
            if (mode == Release.Resume)
            {
                edges[1].Prepare(100, 0, 0);
                if (edges[1].Upper != 130 || edges[1].Request != .3f) return false;
            }
            bool active = mode != Release.Off && mode != Release.Resume;
            bool visible = mode != Release.Hidden;
            int count = mode == Release.Empty ? 0 : 1;
            g.Solve(0, true, active && visible && count > 0 ? new[] { Pin(2) } : new X.Pin[0]);
            if (g[2].PinWeight != 0 || g[2].Owner != -1) return false;

            for (int s = 0; s < 240; s++)
            {
                Vec3f shift = Vec3f.Zero;
                for (int i = 1; i <= 2; i++)
                {
                    edges[i].Prepare(100, .3f * g[i].ChainWeight, H);
                    float shortening = edges[i].Recover(100, H);
                    if (shortening > 3.0001f || shortening < 0) return false;
                    float start = x[i];
                    float free = start + (start - previous[i]);
                    shift = X.ComputeReleaseShift(shift, (free - x[i - 1]) * Up, edges[i].Allocation, shortening, 0);
                    x[i] = free + shift.Y;
                    previous[i] = x[i] - X.RemoveGrabDisplacement((x[i] - start) * Up, (x[i] - free) * Up, 0).Y;
                    if (!Near((x[i] - previous[i]) * .12, 0)) return false;
                    float d = x[i] - x[i - 1];
                    edges[i].Excess = Math.Max(0, d / 100 - 1);
                    if (s == 0 && !Near(x[i], 127 * i, .001)) return false;
                    if (s >= 9 && Math.Abs(d - 100) * .001 > 1e-4) return false;
                }
            }
            return true;
        }

        public static void Transients()
        {
            bool ok = true;
            foreach (float raw in new[] { 20f, 0, 112, 200 })
            {
                float target = Target(0, raw);
                ok &= Near(target, Math.Max(100, Math.Min(115, raw)), .001);
                float l = 1;
                ok &= !X.SolveDistanceConstraint(target, 100, 115, 1, 1, 0, 0, H, true,
                    ref l, out _, out _) && l == 0;
                float parent = target;
                for (int depth = 2; depth <= 3; depth++)
                {
                    float child = depth * 100;
                    l = 0;
                    child += Step(child - parent, 100, 1, ref l);
                    ok &= Near(child, target + (depth - 1) * 100, .001);
                    parent = child;
                }
            }
            Check("ac17", ok, "depth 1 inner/outer clamp, fixed pair and natural child lengths");
            Graph shared = Sheet(false, 2);
            shared.Solve(0, true, Pin(1,.5f), Pin(2,1,1));
            ok = shared[1].ChainWeight == 1;
            shared.Solve(0, true, Pin(1,.5f));
            ok &= Near(X.DecayStretchExcess(.16f, .3f * shared[1].ChainWeight, H), .15);
            shared = Sheet(false, 2);
            Check("ac13-c", ok && shared[1].ChainWeight == 0 && LegacyRelease(2) && LegacyRelease(3) && LegacyRelease(6),
                "shared edge floor, new generation, control -5.4 to +0.675 m/s");
            foreach (Release mode in Enum.GetValues(typeof(Release)))
                Check("ac18", Released(mode), $"{mode}: 127/254, zero artificial velocity and final 60 frames");
        }

        private static bool SweepContact(bool twoRoots, out float peak)
        {
            peak = 0;
            float previous = 0;
            for (int i = 1; i <= 100; ++i)
            {
                float t = i * .005f;
                float free = t * t;
                // Edge, or a face with the remaining barycentric weight split between two roots.
                float support = (1 - t) * (1 - t) * (twoRoots ? .5f : 1f);
                float scale = X.ComputeContactScale(12, free, support, t, out float residual);
                float gain = t * scale / 12;
                double denom = Math.Max(free + .20 * support, t / 2.0);
                // The two-root face reaches the gain ceiling before t=.25.
                if (!Near(gain, t / denom) || gain > 2.000001f || !Near(residual, 12 * (1 - free / denom)) ||
                    Math.Abs(gain - previous) > .08f || (t <= .25f && gain < previous - 1e-6f)) return false;
                previous = gain;
                peak = Math.Max(peak, gain);
            }
            return true;
        }

        private static bool NoPush(float pen, float free, float support, float bary, float remaining)
        {
            return X.ComputeContactScale(pen, free, support, bary, out float residual) == 0 && residual == remaining;
        }

        private struct JitterStats
        {
            public float Reverse, FrameDelta, Vertical, TailDelta, TailSpeed;
            public int AngleHits;
        }

        // Two orthogonal local contact planes in mm. The Y plane acts on points, the X plane
        // on the face sample nearest the waist. No pins, twist or active angle limit.
        private static void ProjectPoints(Vec3f[] pos, Vec3f[] contact, int[] lastAxis)
        {
            for (int i = 1; i <= 2; ++i)
            {
                if (pos[i].Y >= 90) continue;
                contact[i].Y += 90 - pos[i].Y;
                pos[i].Y = 90;
                lastAxis[i] = 2;
            }
        }

        private static JitterStats SimulateContacts(bool regularize, bool project, bool withAngle = false)
        {
            const int sub = 4, relaxation = 3;
            const float length = 100, t = .10f;
            Vec3f[] pos = { Vec3f.Zero, new Vec3f(60, 80, 0), new Vec3f(120, 160, 0) };
            var velocity = new Vec3f[3];
            var start = new Vec3f[3];
            var contact = new Vec3f[3];
            var lastAxis = new int[3];
            var lambda = new float[3];
            var gravity = new Vec3f(0, 9810 * H * H, 0);
            var stats = new JitterStats();
            for (int frame = 0; frame < 600; ++frame)
            {
                Vec3f before = pos[1], tip = pos[2];
                for (int s = 0; s < sub; ++s)
                {
                    for (int i = 1; i <= 2; ++i)
                    {
                        start[i] = pos[i];
                        contact[i] = Vec3f.Zero;
                        lastAxis[i] = 0;
                        lambda[i] = 0;
                        pos[i] += (velocity[i] + gravity) * .996f;
                    }
                    for (int r = 0; r < relaxation; ++r)
                    {
                        for (int i = 1; i <= 2; ++i)
                        {
                            Vec3f edge = pos[i] - pos[i - 1];
                            float d = edge.Magnitude;
                            if (!X.SolveDistanceConstraint(d, length, length, 1, 1, i == 1 ? 0 : 1, 1,
                                H, false, ref lambda[i], out float a, out float b)) continue;
                            pos[i - 1] -= edge / d * a;
                            pos[i] += edge / d * b;
                        }
                        ProjectPoints(pos, contact, lastAxis);
                    }

                    Vec3f angle = Vec3f.Zero;
                    if (withAngle)
                    {
                        // Force the waist segment toward the Y plane's free side before final face contact.
                        Vec3f beforeLimit = pos[1];
                        Vec3f rest = -.1f * Right;
                        pos[1] = 1000 * LimitBone(rest, .001f * beforeLimit, 115, out _);
                        angle = pos[1] - beforeLimit;
                        if (angle.Magnitude > .001f) ++stats.AngleHits;
                    }

                    // After relaxation, interpolate a +/-0.25 mm perturbation for 50 frames, then hold.
                    float wall = 12;
                    if (frame >= 100 && frame < 150)
                        wall += (frame % 2 == 0 ? 1 : -1) * (.5f * (s + 1) / sub - .25f);
                    float pen = wall - t * pos[1].X;
                    if (pen > 0)
                    {
                        float scale = regularize
                            ? X.ComputeContactScale(pen, t * t, (1 - t) * (1 - t), t, out _)
                            : pen / Math.Max(.01f, t * t);
                        contact[1].X += t * scale;
                        pos[1].X += t * scale;
                        lastAxis[1] = 1;
                    }
                    ProjectPoints(pos, contact, lastAxis);
                    for (int i = 1; i <= 2; ++i)
                    {
                        Vec3f net = pos[i] - start[i], c = contact[i];
                        Vec3f shift = i == 1 ? angle : Vec3f.Zero;
                        Vec3f v = !project ? net - c - shift : withAngle
                            ? X.RemoveConstraintDisplacements(net, c, shift, Vec3f.Zero)
                            : X.RemoveContactDisplacement(net, c);
                        // For orthogonal normals the two projections commute and are idempotent.
                        if (project ? c.X > 0 : lastAxis[i] == 1) v.X = Math.Max(0, v.X);
                        if (project ? c.Y > 0 : lastAxis[i] == 2) v.Y = Math.Max(0, v.Y);
                        velocity[i] = v;
                        float reverse = Math.Max(c.X > 0 ? -v.X : 0, c.Y > 0 ? -v.Y : 0);
                        stats.Reverse = Math.Max(stats.Reverse, reverse * .001f / H);
                        stats.Vertical = Math.Max(stats.Vertical, (pos[i] - pos[i - 1]).Magnitude - length);
                        if (frame >= 540) stats.TailSpeed = Math.Max(stats.TailSpeed, v.Magnitude * .001f / H);
                    }
                }
                float delta = (pos[1] - before).Magnitude;
                if (frame > 100 && frame < 150) stats.FrameDelta = Math.Max(stats.FrameDelta, delta);
                if (frame >= 540) stats.TailDelta = Math.Max(stats.TailDelta, Math.Max(delta, (pos[2] - tip).Magnitude));
            }
            return stats;
        }

        public static void ContactJitter()
        {
            bool ok = SweepContact(false, out float edge) & SweepContact(true, out float face);
            ok &= Near(edge, 1.7247, .0001) && Near(face, 2) &&
                NoPush(-1, 1, 0, 1, 0) && NoPush(0, 1, 0, 1, 0) && NoPush(12, -1, 0, 1, 12) &&
                NoPush(12, 1e-12f, 1, 0, 12) && X.ComputeContactScale(12, 1, -1, -1, out _) == 12;
            foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
                ok &= NoPush(bad, 1, 0, 1, 0) && NoPush(12, bad, 0, 1, 12) &&
                    NoPush(12, 1, bad, 1, 12) && NoPush(12, 1, 0, bad, 12);
            Check("ac19-contact-jitter", ok, $"peak gain edge={edge:F5} face={face:F5}, fade, residual and guards");

            Vec3f x = new Vec3f(1, 0, 0), y = new Vec3f(0, 1, 0);
            // (7,1) has outward component (4,4) along the contact, leaving (3,-3).
            Vec3f tangent = X.RemoveContactDisplacement(7 * x + y, 20 * (x + y));
            Check("ac19-contact-jitter", X.RemoveContactDisplacement(Vec3f.Zero, 60 * x).Magnitude == 0 &&
                X.RemoveContactDisplacement(20 * x, 20 * x).Magnitude == 0 &&
                (X.RemoveContactDisplacement(30 * x, 20 * x) - 10 * x).Magnitude == 0 &&
                (X.RemoveContactDisplacement(15 * y, 20 * x) - 15 * y).Magnitude == 0 &&
                (tangent - 3 * (x - y)).Magnitude < 1e-5f &&
                (X.RemoveContactDisplacement(-10 * x, 20 * x) + 10 * x).Magnitude == 0,
                "B3 cancellation, final push, outward motion, tangent and constraint reversal");

            long before = GC.GetAllocatedBytesForCurrentThread();
            float sum = 0;
            for (int i = 1; i <= 1000; ++i)
            {
                float scale = X.ComputeContactScale(i, .125f, .25f, .25f, out float remaining);
                sum += X.RemoveContactDisplacement(i * x, .25f * scale * x).X + remaining;
            }
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Check("ac19-contact-jitter", bytes == 0 && sum > 0, $"1000 Core contact passes allocated {bytes} bytes");

            var old = SimulateContacts(false, false);
            var aOnly = SimulateContacts(true, false);
            var bOnly = SimulateContacts(false, true);
            var current = SimulateContacts(true, true);
            Check("ac19-contact-jitter", old.Reverse > 1 && old.FrameDelta > 4 && aOnly.Reverse > 1 &&
                bOnly.Reverse == 0 && bOnly.FrameDelta > 4 && current.Reverse == 0 &&
                current.FrameDelta > 0 && current.FrameDelta < 1 && current.Vertical < old.Vertical / 4 &&
                current.TailDelta < .01f && current.TailSpeed < .001f,
                $"old/A/B/A+B reverse m/s={old.Reverse:F3}/{aOnly.Reverse:F3}/{bOnly.Reverse:F3}/{current.Reverse:F3}, " +
                $"old/new frame mm={old.FrameDelta:F4}/{current.FrameDelta:F4}, vertical mm={old.Vertical:F3}/{current.Vertical:F3}, " +
                $"last 60 frames max delta={current.TailDelta:F6} mm speed={current.TailSpeed:F6} m/s");
        }

        // ac20 uses metres and per-substep displacements. The offline assembly has no Unity Job.
        private static readonly Vec3f Right = new Vec3f(1, 0, 0);
        private static readonly Vec3f Up = new Vec3f(0, 1, 0);
        private static readonly Vec3f Forward = new Vec3f(0, 0, 1);
        private const double Rad = Math.PI / 180;

        private static Vec3f Rotate(Vec3f v, Vec3f unit, double radians)
        {
            float cos = (float)Math.Cos(radians);
            return cos * v + (float)Math.Sin(radians) * Vec3f.Cross(unit, v)
                + (1 - cos) * Vec3f.Dot(unit, v) * unit;
        }

        private static Vec3f LimitBone(Vec3f rest, Vec3f bone, float degrees, out int fallback)
        {
            fallback = 0;
            float denom = rest.Magnitude * bone.Magnitude;
            if (denom == 0) return bone;
            double angle = Math.Acos(Math.Max(-1, Math.Min(1, Vec3f.Dot(rest, bone) / denom)));
            if (angle <= degrees * Rad) return bone;
            Vec3f axis = Vec3f.Cross(rest, bone);
            if (axis.SqrMagnitude <= 1e-8f)
            {
                fallback = 1;
                axis = Vec3f.Cross(rest, Right);
                if (axis.SqrMagnitude <= 1e-8f)
                {
                    fallback = 2;
                    axis = Vec3f.Cross(rest, Forward);
                }
            }
            return axis.SqrMagnitude > 1e-8f ? Rotate(bone, axis / axis.Magnitude, degrees * Rad - angle) : bone;
        }

        // Stationary waist at the origin. Rotate gravity into the skirt frame so the twist axis is +Y.
        private static void Untwist(Vec3f[] rest, Vec3f[] pos, Vec3f[] start, float strength)
        {
            for (int d = 1; d <= 3; ++d)
            {
                float sin = 0, cos = 0;
                for (int i = d; i < pos.Length; i += 4)
                {
                    Vec3f r = rest[i] - Up * rest[i].Y, p = pos[i] - Up * pos[i].Y;
                    if (r.Magnitude < .005f || p.Magnitude < .015f) continue;
                    float weight = Math.Min(.25f, p.Magnitude) / (r.Magnitude * p.Magnitude);
                    sin += Vec3f.Cross(r, p).Y * weight;
                    cos += Vec3f.Dot(r, p) * weight;
                }
                if (sin * sin + cos * cos <= 1e-8f) continue;
                double angle = -Math.Atan2(sin, cos) * strength;
                if (Math.Abs(angle) <= 1e-5) continue;
                for (int i = d; i < pos.Length; i += 4)
                {
                    pos[i] = Rotate(pos[i], Up, angle);
                    start[i] = Rotate(start[i], Up, .7 * angle);
                }
            }
        }

        private struct HandstandStats
        {
            public float First, Vertical, Delta, Speed;
            public int Hits, NonFinite;
            public bool Stable => NonFinite == 0 && Hits > 0 && Vertical < 1 && Delta < .5f && Speed < .1f;
            public override string ToString() =>
                $"vRes={Vertical:F4}mm delta={Delta:F5}mm/step speed={Speed:F6}m/s hits={Hits} nonFinite={NonFinite}";
        }

        private static List<Link> HandstandLinks(Vec3f[] rest, SPCRSkirtConfig cfg, out int nonVertical)
        {
            var links = new List<Link>();
            int n = rest.Length;
            void Add(int a, int b, float stiffness, bool horizontal = false)
            {
                b %= n;
                links.Add(new Link { A = a, B = b, Rest = (rest[b] - rest[a]).Magnitude,
                    T = stiffness, C = horizontal ? cfg.HorizontalCompression : stiffness,
                    Slack = horizontal ? Slack(cfg.HorizontalSlackCurve.Keys[1].Value, a, b) : 0 });
            }
            // Match the controller's block order. Only non-vertical blocks reverse on odd passes.
            if (n > 4)
                for (int i = 0; i < n; i += 4)
                    for (int d = 1; d <= 3; ++d) Add(i + d, i + d + 8, cfg.BendingHorizontal);
            for (int i = 0; i < n; i += 4)
                for (int d = 0; d < 2; ++d) Add(i + d, i + d + 2, cfg.BendingVertical);
            if (n > 4)
            {
                for (int i = 0; i < n; i += 4)
                    for (int d = 0; d < 3; ++d)
                    {
                        Add(i + d + 1, i + d + 4, cfg.ShearStiffness);
                        Add(i + d, i + d + 5, cfg.ShearStiffness);
                    }
                for (int i = 0; i < n; i += 4)
                    for (int d = 1; d <= 3; ++d) Add(i + d, i + d + 4, cfg.HorizontalTension, true);
            }
            nonVertical = links.Count;
            for (int i = 0; i < n; i += 4)
                for (int d = 0; d < 3; ++d) Add(i + d, i + d + 1, cfg.VerticalStiffness);
            if (n == 32 && links.Count != 136) throw new InvalidOperationException("Unexpected handstand topology");
            return links;
        }

        private static void RelaxHandstand(Vec3f[] pos, List<Link> links, int nonVertical, int rounds, float dt)
        {
            foreach (var e in links) e.Lambda = 0;
            for (int r = rounds - 1; r >= 0; --r)
                for (int k = 0; k < links.Count; ++k)
                {
                    Link e = links[(r & 1) != 0 && k < nonVertical ? nonVertical - 1 - k : k];
                    Vec3f edge = pos[e.B] - pos[e.A];
                    float distance = edge.Magnitude;
                    if (!X.SolveDistanceConstraint(distance, e.Rest, e.Rest + e.Slack, e.T, e.C,
                        e.A % 4 == 0 ? 0 : 1, e.B % 4 == 0 ? 0 : 1, dt, e.Slack > 0,
                        ref e.Lambda, out float da, out float db)) continue;
                    Vec3f unit = edge / distance;
                    pos[e.A] -= unit * da;
                    pos[e.B] += unit * db;
                }
        }

        private static HandstandStats Handstand(bool project, bool ring, bool single = false,
            int sub = 2, int rounds = 3, bool settle = false)
        {
            var cfg = BuiltInSkirtPresets.Create("MMDD_PleatedSkirt");
            int n = single ? 4 : 32;
            var pos = new Vec3f[n];
            var rest = new Vec3f[n];
            var start = new Vec3f[n];
            var previous = new Vec3f[n];
            var velocity = new Vec3f[n];
            const float length = .07f;
            for (int i = 0; i < n; ++i)
            {
                Vec3f radial = Rotate(Right, Up, (i / 4) * 45 * Rad);
                Vec3f bone = single ? Up : Rotate(Up, Vec3f.Cross(Up, radial), 5 * Rad);
                rest[i] = .1f * radial + (i % 4) * length * bone;
                pos[i] = single ? rest[0] + i * length * Rotate(Up, Forward, -165 * Rad) : rest[i];
            }
            var links = HandstandLinks(rest, cfg, out int nonVertical);
            Vec3f gravity = Rotate(cfg.Gravity.Y * Up, Forward, 5 * Rad);
            var stats = new HandstandStats();
            int warmup = settle ? cfg.SettleSteps : 0;
            for (int step = -warmup; step < 1200; ++step)
            {
                bool settling = step < -1;
                float dt = settling ? .020f : 1f / (60 * sub);
                float dt60 = dt * 60;
                Array.Copy(pos, start, n);
                Array.Copy(pos, previous, n); // Start rotates with the ring. Measure actual position change separately.
                for (int i = 0; i < n; ++i)
                {
                    if (i % 4 == 0) continue;
                    float t = (i % 4) / 3f;
                    float resistance = 1 - .01f * ((1 - t) * cfg.ResistanceCurve.Keys[0].Value + t * cfg.ResistanceCurve.Keys[1].Value);
                    float hardness = .01f * ((1 - t) * cfg.HardnessCurve.Keys[0].Value + t * cfg.HardnessCurve.Keys[1].Value);
                    Vec3f move = velocity[i];
                    if (settling && move.Magnitude > .025f) move *= .025f / move.Magnitude;
                    pos[i] += (move + gravity * (dt * dt)) * (float)Math.Pow(resistance, dt60) * (settling ? cfg.SettleDamping : 1);
                    if (!settling) pos[i] += (rest[i] - pos[i]) * X.ComputeSaturatedHardness(hardness, 1, 0, dt60);
                }
                RelaxHandstand(pos, links, nonVertical, rounds, dt);
                if (ring)
                    Untwist(rest, pos, start, 1 - (float)Math.Pow(1 - (settling ? .5f : cfg.RingAntiTwist), dt60));
                for (int i = 0; i < n; ++i)
                {
                    if (i % 4 == 0) continue;
                    // Parent-first, without moving descendants when the parent hits its limit.
                    Vec3f before = pos[i], parent = pos[i - 1];
                    if (step >= -warmup / 2)
                        pos[i] = parent + LimitBone(rest[i] - rest[i - 1], before - parent, cfg.LimitAngle, out _);
                    Vec3f angle = pos[i] - before, net = pos[i] - start[i];
                    if (angle.SqrMagnitude > 1e-12f) ++stats.Hits;
                    velocity[i] = project ? X.RemoveConstraintDisplacements(net, Vec3f.Zero, angle, Vec3f.Zero) : net - angle;
                    if (!SkirtSurfaceSolver.IsFinite(pos[i]) || !SkirtSurfaceSolver.IsFinite(velocity[i])) ++stats.NonFinite;
                    float residual = ((pos[i] - parent).Magnitude - length) * 1000;
                    if (step == 0) stats.First = Math.Max(stats.First, residual);
                    if (step == -1) velocity[i] = Vec3f.Zero; // Settle commits previous = current.
                    if (step < 1080) continue;
                    stats.Vertical = Math.Max(stats.Vertical, residual);
                    stats.Delta = Math.Max(stats.Delta, (pos[i] - previous[i]).Magnitude * 1000);
                    stats.Speed = Math.Max(stats.Speed, velocity[i].Magnitude / dt);
                }
            }
            return stats;
        }

        private static void CheckAngleProjection()
        {
            Vec3f zero = Vec3f.Zero;
            float peak = 0, oldPeak = 0;
            for (int mm = 10; mm <= 60; mm += 10)
            {
                Vec3f shift = (mm * .001f) * Right;
                oldPeak = Math.Max(oldPeak, (zero - shift).Magnitude / H);
                peak = Math.Max(peak, X.RemoveConstraintDisplacements(zero, zero, shift, zero).Magnitude / H);
            }
            Check("ac20-a", Near(oldPeak, 7.2) && peak == 0,
                $"10..60mm static wall peak reverse={oldPeak:F2}->{peak:F2}m/s");

            Vec3f angle = 20 * Right;
            Vec3f bounce = X.RemoveConstraintDisplacements(angle, zero, angle, zero);
            Vec3f tangent = X.RemoveConstraintDisplacements(angle + 7 * Up, zero, angle, zero);
            Vec3f depart = X.RemoveConstraintDisplacements(29 * Right, zero, angle, zero);
            bool guards = true;
            foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                var invalid = new Vec3f(bad, 0, 0);
                guards &= X.RemoveConstraintDisplacements(invalid, angle, angle, angle).Magnitude == 0 &&
                    (X.RemoveConstraintDisplacements(Up, invalid, invalid, invalid) - Up).Magnitude == 0;
            }
            Check("ac20-b", guards && bounce.Magnitude == 0 && (tangent - 7 * Up).Magnitude == 0 &&
                (depart - 9 * Right).Magnitude == 0,
                $"bounce={bounce.Magnitude} tangent={tangent.Y} departure={depart.X}mm guards={guards}");
        }

        private static void CheckAngleFallback()
        {
            int cases = 0, right = 0, forward = 0, regular = 0;
            float peak = 0;
            bool ok = true;
            foreach (float length in new[] { .005f, .07f, .35f })
                foreach (int rotation in new[] { 0, 37, 90, 165 })
                    foreach (double offset in new[] { -.1, -.001, 0, .001, .1 })
                    {
                        Vec3f rest = Rotate(length * Up, Forward, rotation * Rad);
                        Vec3f bone = Rotate(rest, Forward, (180 + offset) * Rad);
                        Vec3f limited = LimitBone(rest, bone, 115, out int axis);
                        if (axis == 1) ++right;
                        else if (axis == 2) ++forward;
                        else ++regular;
                        ++cases;
                        Vec3f shift = limited - bone;
                        Vec3f v = X.RemoveConstraintDisplacements(shift, Vec3f.Zero, shift, Vec3f.Zero);
                        peak = Math.Max(peak, v.Magnitude / H);
                        ok &= SkirtSurfaceSolver.IsFinite(limited) && SkirtSurfaceSolver.IsFinite(v) &&
                            Near(limited.Magnitude, length) && shift.Magnitude > length && shift.Magnitude < 1.1f * length;
                    }
            Check("ac20-e", ok && right > 0 && forward > 0 && regular > 0 && peak < .0001f,
                $"180deg cases={cases} axes right/forward/cross={right}/{forward}/{regular} peak={peak:F8}m/s");
        }

        // Reduced B3 model for distinct, orthogonal contact directions (largest two pushes).
        private struct ContactHistory
        {
            public Vec3f Normal0, Normal1, Contact, Angle, Limit;
            private float _first, _second;

            public void Push(Vec3f offset)
            {
                Contact += offset;
                float mag = offset.Magnitude;
                if (mag > _first)
                {
                    _second = _first;
                    Normal1 = Normal0;
                    _first = mag;
                    Normal0 = offset / mag;
                }
                else if (mag > _second)
                {
                    _second = mag;
                    Normal1 = offset / mag;
                }
            }

            public Vec3f Reconstruct(Vec3f net, float pin = 0)
            {
                Vec3f v = X.RemoveConstraintDisplacements(net, Contact, Angle, Limit);
                if (pin >= 1) return Vec3f.Zero;
                if (pin > 0) v *= (float)Math.Pow(1 - .8f * pin, 60 * H);
                for (int k = 0; k < 2; ++k)
                {
                    v -= Normal0 * Math.Min(0, Vec3f.Dot(v, Normal0));
                    v -= Normal1 * Math.Min(0, Vec3f.Dot(v, Normal1));
                }
                return v;
            }
        }

        private static void CheckCombinedContacts()
        {
            var history = new ContactHistory();
            history.Push(8 * Right);
            history.Push(6 * Forward);
            var shared = history;
            shared.Push(40 * Up); // Option 1 evicts the second body contact.
            history.Angle = 40 * Up;
            Vec3f inward = -Right - Forward;
            Vec3f lost = shared.Reconstruct(inward), kept = history.Reconstruct(inward);
            Check("ac20-f", shared.Normal0.Y == 1 && shared.Normal1.X == 1 && lost.Z == -1 &&
                history.Normal0.X == 1 && history.Normal1.Z == 1 && kept.Magnitude == 0,
                $"8/6mm contacts + 40mm angle, inward Z={lost.Z}->{kept.Z}mm/step");

            Vec3f c = 10 * Right;
            Vec3f merged = X.RemoveContactDisplacement(c, c + 10 * Up);
            Vec3f opposite = X.RemoveContactDisplacement(c, c - c);
            Vec3f oblique = X.RemoveContactDisplacement(c, c + 6 * Up - 8 * Right);
            float error = 0;
            // The acute angle also detects swapping the projection order.
            foreach (Vec3f a in new[] { 10 * Up, -c, 6 * Up - 8 * Right, 6 * Up + 8 * Right })
                error = Math.Max(error, X.RemoveConstraintDisplacements(c, c, a, Vec3f.Zero).Magnitude);
            Check("ac20-g", Near(merged.X, 5) && Near(merged.Y, -5) && opposite.X == 10 &&
                oblique.Magnitude > 9 && error == 0,
                $"merged orthogonal=({merged.X:F1},{merged.Y:F1}) opposite={opposite.Magnitude:F1} oblique={oblique.Magnitude:F3}mm independent max={error}mm");
        }

        private static void CheckAngleRelease()
        {
            // A 10mm pin target is projected to the body at 50mm. Missing the reach interval downgrades it.
            const float target = .01f, body = .05f;
            var interval = One(target, 1.15f, 1, target);
            float downgraded = body > interval.Max ? .95f : 1;
            float peak = 0;
            foreach (float weight in new[] { 1, downgraded, .5f })
            {
                Vec3f start = target * Right;
                Vec3f free = start + .002f * Up;
                float drive = X.ComputePinStepFactor(weight, H);
                Vec3f goal = free + (body * Right - free) * drive;
                Vec3f direct = goal - free;
                var history = new ContactHistory();
                Vec3f final = goal;
                if (goal.X < body)
                {
                    Vec3f push = (body - goal.X) * Right;
                    history.Push(push);
                    final += push;
                }
                Vec3f v = history.Reconstruct(X.RemoveGrabDisplacement(final - start, direct, drive), weight);
                peak = Math.Max(peak, Math.Abs(v.X) / H);
                Check("ac20-i", downgraded == .95f && peak < .00001f &&
                    (weight == 1 ? v.Magnitude == 0 : Near(v.Y / H, .24 * Math.Sqrt(1 - .8 * weight))),
                    $"pin={weight:F2} body={(body - target) / H:F1}->{v.X / H:F6}m/s tangent={v.Y / H:F6}m/s");
            }

            Vec3f held = LimitBone(.1f * Up, Rotate(.13f * Up, Forward, 178 * Rad), 175, out _);
            float excess = .3f;
            float releasePeak = 0, anglePeak = 0;
            for (int i = 0; i < 12; ++i)
            {
                float next = X.DecayStretchExcess(excess, 0, H);
                Vec3f shortening = held / held.Magnitude * (.1f * (next - excess));
                Vec3f shortened = held + shortening;
                Vec3f final = LimitBone(.1f * Up, shortened, 115, out _);
                var history = new ContactHistory { Angle = final - shortened };
                anglePeak = Math.Max(anglePeak, history.Angle.Magnitude);
                Vec3f net = X.RemoveGrabDisplacement(final - held, shortening, 0);
                releasePeak = Math.Max(releasePeak, history.Reconstruct(net).Magnitude / H);
                held = final;
                excess = next;
            }
            Check("ac20-i", Near(held.Magnitude, .1) && Near(anglePeak, .127, .0001) &&
                releasePeak < .0001f, $"175->115deg release length={held.Magnitude * 1000:F1}mm " +
                $"peak angle shift={anglePeak * 1000:F2}mm speed={releasePeak:F8}m/s");
        }

        private static Vec3f ClampSphere(Vec3f point, Vec3f center, float radius, float bodyRadius, ref ContactHistory history)
        {
            Vec3f delta = point - center;
            if (delta.Magnitude <= radius) return point;
            Vec3f candidate = center + delta / delta.Magnitude * radius;
            if (candidate.Magnitude < bodyRadius) return point;
            history.Limit = candidate - point;
            return candidate;
        }

        private static void CheckMovableLimit()
        {
            var blocked = new ContactHistory();
            Vec3f outside = ClampSphere(.05f * Right, Vec3f.Zero, .03f, .05f, ref blocked);
            var wall = new ContactHistory();
            Vec3f start = .03f * Right;
            Vec3f clamped = ClampSphere(.05f * Right, Vec3f.Zero, .03f, 0, ref wall);
            float speed = wall.Reconstruct(clamped - start).Magnitude / H;
            var moving = new ContactHistory { Angle = .01f * Up };
            moving.Push(.008f * Forward);
            Vec3f center = -.005f * Right;
            Vec3f final = ClampSphere(.04f * Right, center, .03f, 0, ref moving);
            Vec3f v = moving.Reconstruct(final - start + moving.Contact + moving.Angle);
            Vec3f depart = moving.Reconstruct(1.5f * moving.Limit + moving.Contact + moving.Angle);
            // An oblique limit applied too early would remove part of the contact or angle correction.
            Vec3f both = moving.Contact + moving.Angle;
            Vec3f ordered = X.RemoveConstraintDisplacements(both, moving.Contact, moving.Angle, both + .01f * Right);
            Check("ac20-j", ordered.Magnitude < 1e-7 && outside.X == .05f && blocked.Limit.Magnitude == 0 && Near(wall.Limit.X, -.02) &&
                speed == 0 && Near(final.X, .025) && Near(moving.Limit.X, -.015) && v.Magnitude < 1e-7 &&
                (depart - .5f * moving.Limit).Magnitude < 1e-7 && moving.Normal0.Z == 1,
                $"body={outside.X * 1000:F1}mm wall={speed:F6}m/s moving center={v.Magnitude / H:F6}m/s departure={depart.X * 1000:F2}mm");
        }

        private static void CheckProjectionAllocation()
        {
            Vec3f sum = Vec3f.Zero;
            for (int i = 0; i < 100; ++i)
                sum += X.RemoveConstraintDisplacements(i * Right, Up, Right, Forward);
            float warmup = sum.X;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 1; i <= 1000; ++i)
                sum += X.RemoveConstraintDisplacements(i * Right + Up + Forward, Up, Right, Forward);
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Check("ac20-l", bytes == 0 && sum.X - warmup == 999 * 1000 / 2 && sum.Y == 0 && sum.Z == 0,
                $"1000 projections allocated {bytes} bytes");
        }

        public static void AngleLimitJitter()
        {
            CheckAngleProjection();
            var old = Handstand(false, false, true);
            var current = Handstand(true, false, true);
            Check("ac20-c", old.NonFinite == 0 && current.First > 10 && Near(old.First, current.First) &&
                old.Vertical > 1 && old.Speed > .1f && current.Stable,
                $"single 165->115 first={current.First:F3}mm old {old} projected {current}");
            foreach (bool ring in new[] { false, true })
            {
                old = Handstand(false, ring);
                current = Handstand(true, ring);
                Check("ac20-d", old.NonFinite == 0 && old.Vertical > 20 && old.Delta > 20 && current.Stable,
                    $"8ch/32pt/136 links ring={ring} old {old} projected {current}");
            }

            CheckAngleFallback();
            CheckCombinedContacts();
            var seatedOld = SimulateContacts(false, false, true);
            var seated = SimulateContacts(true, true, true);
            Check("ac20-h", seated.AngleHits == 2400 && seated.Reverse == 0 && seated.Vertical < seatedOld.Vertical / 4 &&
                seated.TailDelta < .01f && seated.TailSpeed < .001f,
                $"seated hits={seated.AngleHits} reverse={seated.Reverse:F4}m/s vertical={seatedOld.Vertical:F3}->{seated.Vertical:F3}mm " +
                $"tail={seated.TailDelta:F6}mm/frame speed={seated.TailSpeed:F6}m/s");

            CheckAngleRelease();
            CheckMovableLimit();
            foreach (int sub in new[] { 1, 2, 4 })
                foreach (int rounds in new[] { 3, 4, 8 })
                {
                    var result = Handstand(true, true, false, sub, rounds, true);
                    Check("ac20-k", result.Stable, $"Settle + sub={sub} relaxation={rounds} {result}");
                }
            CheckProjectionAllocation();
        }

        // ac21: four 50 mm vertical edges under gravity. Each horizontal edge pulls
        // toward a fixed neighbour hanging below the waist. All coordinates are in metres.
        private const float PinDt = 1f / 240, Bone = .05f, PinScale = 1.05f;
        private sealed class PinChain
        {
            private const int Tip = 4;
            private readonly Vec3f[] x = new Vec3f[Tip + 1], start = new Vec3f[Tip + 1],
                free = new Vec3f[Tip + 1], velocity = new Vec3f[Tip + 1], correction = new Vec3f[Tip + 1];
            private readonly X.StretchState[] edges = new X.StretchState[Tip + 1];
            private readonly float[] horizontal = new float[Tip + 1], vertical = new float[Tip + 1],
                drive = new float[Tip + 1];
            private readonly bool legacy;
            public float MaxUpper, MinClamp = float.MaxValue, Speed, Vertical, Motion;
            public int Seeds;
            public Vec3f End => x[Tip];

            public PinChain(bool legacy = false, float initialResidual = 0)
            {
                this.legacy = legacy;
                for (int i = 1; i <= Tip; ++i)
                {
                    x[i] = i * (Bone * PinScale) * Up;
                    edges[i].Excess = edges[i].Request = PinScale - 1;
                }
                if (initialResidual > 0)
                {
                    x[Tip - 1] -= initialResidual * Up;
                    edges[Tip - 1].Excess = Math.Max(0, edges[Tip - 1].Excess - initialResidual / Bone);
                    edges[Tip].Excess += initialResidual / Bone;
                }
            }

            // 7e0f478 control: both passes promote the measured error, even for a one-ULP drop.
            public static void OldPrepare(ref X.StretchState edge, float budget)
            {
                if (edge.Request > budget || edge.Recovery > budget)
                    budget = X.DecayStretchExcess(edge.Excess, budget, PinDt);
                edge.Upper = Bone * (1 + budget);
                edge.Allocation = Bone;
            }

            public static float OldRecover(ref X.StretchState edge)
            {
                float request = Math.Max(0, edge.Allocation / Bone - 1);
                bool release = edge.Request > request || edge.Recovery > request;
                edge.Request = request;
                edge.Recovery = release && edge.Excess > request
                    ? X.DecayStretchExcess(edge.Excess, request, PinDt) : 0;
                edge.Allocation = Math.Max(edge.Allocation, Bone * (1 + edge.Recovery));
                return release && edge.Excess > request ? Bone * (edge.Excess - edge.Recovery) : 0;
            }

            public void Step(float weight, float pull = .45f, float anchorX = 0, float handX = 0)
            {
                x[0] = anchorX * Right;
                X.ReachPath path = default;
                float budget = (PinScale - 1) * weight;
                for (int i = 1; i <= Tip; ++i)
                {
                    horizontal[i] = vertical[i] = drive[i] = 0;
                    start[i] = x[i];
                    free[i] = x[i] + (float)Math.Pow(.975, .25) * (velocity[i] - 9.8f * PinDt * PinDt * Up);
                    x[i] = free[i];
                    if (legacy) OldPrepare(ref edges[i], budget);
                    else edges[i].Prepare(Bone, budget, PinDt);
                    path.AddEdge(Bone, edges[i].Upper);
                    MaxUpper = Math.Max(MaxUpper, edges[i].Upper);
                }

                if (weight > 0)
                {
                    Vec3f raw = .63f * Up + handX * Right - x[0];
                    var reach = X.ComputeReachInterval(path, raw.Magnitude, true);
                    MinClamp = Math.Min(MinClamp, raw.Magnitude - reach.Distance);
                    Vec3f target = x[0] + raw / raw.Magnitude * reach.Distance;
                    float q = drive[Tip] = X.ComputePinStepFactor(weight, PinDt);
                    x[Tip] = weight == 1 ? target : free[Tip] + q * (target - free[Tip]);
                    Vec3f span = x[Tip] - x[0];
                    var interval = X.ComputeReachInterval(path, span.Magnitude, true);
                    float total = 0;
                    for (int i = 1; i <= Tip; ++i)
                    {
                        edges[i].Allocation = interval.Allocate(Bone, edges[i].Upper);
                        total += edges[i].Allocation;
                    }
                    var seed = new X.PathSeed(span, total, weight == 1, q);
                    if ((!legacy || weight == 1) && seed.Straight && seed.Drive > 0)
                    {
                        Seeds++;
                        Vec3f cursor = x[0];
                        for (int i = 1; i < Tip; ++i)
                        {
                            cursor += seed.Offset(edges[i].Allocation, x[Tip] - cursor, start[i] - start[i - 1],
                                -Bone * Up, 0, 0);
                            drive[i] = seed.Drive;
                            x[i] = weight == 1 ? cursor : free[i] + seed.Drive * (cursor - free[i]);
                        }
                    }
                }

                Vec3f shift = Vec3f.Zero;
                for (int i = 1; i <= Tip; ++i)
                {
                    float shortening = legacy ? OldRecover(ref edges[i]) : edges[i].Recover(Bone, PinDt);
                    if (legacy)
                    {
                        Vec3f offset = x[i] + shift - x[i - 1];
                        float d = offset.Magnitude;
                        if (i == Tip && weight == 1) shift = Vec3f.Zero;
                        else if (d > edges[i].Allocation)
                            shift -= offset * (Math.Min(d - edges[i].Allocation, shortening) / d);
                    }
                    else shift = X.ComputeReleaseShift(shift, free[i] - x[i - 1], edges[i].Allocation, shortening, drive[i]);
                    x[i] += shift;
                    correction[i] = x[i] - free[i];
                }

                for (int round = 0; round < 3; ++round)
                {
                    for (int i = 1; i <= Tip; ++i)
                    {
                        Vec3f dir = x[i] - (.08f * Right - i * Bone * Up);
                        float mass = i == Tip ? 1 - weight : 1;
                        if (X.SolveDistanceConstraint(dir.Magnitude, .08f, .08f + .015f * i / Tip, pull, pull,
                            0, mass, PinDt, true, ref horizontal[i], out _, out float b))
                            x[i] += dir / dir.Magnitude * b;
                    }
                    for (int i = 1; i <= Tip; ++i)
                    {
                        Vec3f dir = x[i] - x[i - 1];
                        if (X.SolveDistanceConstraint(dir.Magnitude, Bone, edges[i].Allocation, 1, 1,
                            i == 1 ? 0 : 1, i == Tip ? 1 - weight : 1, PinDt, edges[i].Allocation > Bone,
                            ref vertical[i], out float a, out float b))
                        {
                            x[i - 1] -= dir / dir.Magnitude * a;
                            x[i] += dir / dir.Magnitude * b;
                        }
                    }
                }
                Speed = Vertical = Motion = 0;
                for (int i = 1; i <= Tip; ++i)
                {
                    Vec3f delta = x[i] - start[i];
                    Vec3f v = legacy ? delta - correction[i] : X.RemoveGrabDisplacement(delta, correction[i], drive[i]);
                    if (i == Tip && weight > 0)
                        v = weight == 1 ? Vec3f.Zero : v * (float)Math.Pow(1 - .8f * weight, 60 * PinDt);
                    velocity[i] = v;
                    Speed = Math.Max(Speed, v.Magnitude / PinDt);
                    Motion = Math.Max(Motion, delta.Magnitude);
                    float d = (x[i] - x[i - 1]).Magnitude;
                    edges[i].Excess = Math.Max(0, d / Bone - 1);
                    Vertical = Math.Max(Vertical, d - edges[i].Allocation);
                }
            }
        }

        private static void CheckReachDecay(float from, float to, string transition)
        {
            var edge = new X.StretchState { Request = from, Excess = .74f };
            var old = edge;
            if (to > 0) PinChain.OldPrepare(ref old, to);
            old.Allocation = Bone * (1 + to);
            PinChain.OldRecover(ref old);

            float last = Bone * (1 + from), maxDrop = 0;
            bool ok = (to == 0 || old.Upper > last) && old.Allocation > last;
            for (int step = 0; step < 40; ++step)
            {
                // Persist a 37 mm error even through the final step of recovery.
                edge.Prepare(Bone, to, PinDt);
                if (to > 0) edge.Allocation = edge.Upper;
                float shortening = edge.Recover(Bone, PinDt);
                float drop = last - edge.Upper;
                ok &= drop >= 0 && drop <= Bone * 3.6f * PinDt + 1e-7f &&
                    Near(shortening, drop, 1e-7) && edge.Allocation <= edge.Upper &&
                    Near(edge.Allocation, edge.Upper, 1e-7) && edge.Upper >= Bone * (1 + to);
                maxDrop = Math.Max(maxDrop, drop);
                last = edge.Upper;
            }
            Check("ac21-b", ok && last == Bone * (1 + to), $"{transition} old={old.Allocation * 1000:F3}mm " +
                $"final={last * 1000:F5}mm max drop={maxDrop * 1000:F5}mm/step");
        }

        private static void CheckPinChains()
        {
            float nearResidual = 0, nearSpeed = 0, nearRelease = 0;
            foreach (float weight in new[] { .50f, .95f, .999f, 1f })
            {
                // At .5 the old solver needs a pre-existing error to ratchet on the weight drop.
                float initialResidual = weight == .5f ? .003f : 0f;
                var old = new PinChain(true, initialResidual);
                var chain = new PinChain(false, initialResidual);
                float peak = 0, oldPeak = 0, held = 0, residual = 0;
                for (int s = 0; s < 120 * 4; ++s)
                {
                    old.Step(weight);
                    chain.Step(weight);
                    peak = Math.Max(peak, chain.Speed);
                    oldPeak = Math.Max(oldPeak, old.Speed);
                    if (s >= 100 * 4)
                    {
                        held = Math.Max(held, chain.Speed);
                        residual = Math.Max(residual, chain.Vertical);
                    }
                }
                if (weight < 1)
                {
                    Check("ac21-a", chain.MaxUpper <= Bone * PinScale && chain.MinClamp >= .42f - 1e-6f &&
                        held < .05f && old.MaxUpper > Bone * PinScale && (weight == .5f || old.MinClamp < .001f),
                        $"p={weight:F3} 120F max upper={old.MaxUpper * 1000:F4}->{chain.MaxUpper * 1000:F4}mm " +
                        $"min clamp={old.MinClamp:F5}->{chain.MinClamp:F5}m residual={residual * 1000:F4}mm held={held:F6}m/s");
                }
                if (weight == .999f)
                {
                    nearResidual = residual;
                    nearSpeed = held;
                    chain.Step(0);
                    nearRelease = chain.Speed;
                }
                if (weight == 1)
                {
                    old.Step(0);
                    chain.Step(0);
                    Check("ac21-c", chain.Seeds == 480 && oldPeak > 20 && peak < .5f && old.Speed > 10 &&
                        chain.Speed < 1.5f && chain.Motion < .008f && Math.Abs(nearResidual - residual) < .0001f &&
                        Math.Abs(nearSpeed - held) < .05f && Math.Abs(nearRelease - chain.Speed) < .05f,
                        $"straight 120F peak={oldPeak:F3}->{peak:F6}m/s residual={residual * 1000:F4}mm " +
                        $"release={old.Speed:F3}->{chain.Speed:F4}m/s (p=.999 {nearRelease:F4}) delta={chain.Motion * 1000:F4}mm");
                }
            }
        }

        private static void CheckGrabEdges()
        {
            var edge = new X.StretchState { Request = .0500001f, Excess = .74f };
            edge.Prepare(Bone, .05f, PinDt);
            edge.Allocation = edge.Upper;
            bool ok = edge.Recover(Bone, PinDt) == 0 && edge.Request <= .05f && edge.Recovery == 0;
            // A live budget can stay high while a closer target requests no stretch.
            edge.Prepare(Bone, .30f, PinDt);
            ok &= Near(edge.Recover(Bone, PinDt), .00075f) && Near(edge.Allocation, .05175f);
            edge.Rebase(Bone, .06f, .087f);
            edge.Prepare(.06f, 0, PinDt);
            ok &= edge.Upper == .06f && edge.Recover(.06f, PinDt) == 0;

            Graph g = Sheet(false, 3);
            g.Solve(0, true, Pin(1, .5f), Pin(3, 1, 1));
            edge = default;
            edge.Prepare(Bone, .30f * g[1].ChainWeight, PinDt);
            edge.Allocation = edge.Upper;
            edge.Recover(Bone, PinDt);
            edge.Excess = .74f;
            g.Solve(0, true, Pin(1, .5f));
            edge.Prepare(Bone, .30f * g[1].ChainWeight, PinDt);
            ok &= Near(edge.Upper, .06425) && g[1].PinWeight == .5f && g[3].PinWeight == 0;

            // An incompatible child pin is downgraded after the provisional full placement.
            var interval = One(Bone, PinScale, 1, .20f);
            float p = .20f > interval.Max ? .95f : 1;
            float q = X.ComputePinStepFactor(p, PinDt);
            Vec3f free = Bone * Up, target = interval.Max * Up;
            Vec3f goal = free + q * (target - free);
            Vec3f inherited = -.00075f * Up;
            Vec3f shift = X.ComputeReleaseShift(inherited, free, Bone, .00075f, q);
            Vec3f expected = free + inherited + q * (target - (free + inherited));
            ok &= p == .95f && (goal + shift - expected).Magnitude < 1e-7f &&
                (goal + inherited - expected).Magnitude > .0003f &&
                X.RemoveGrabDisplacement(Vec3f.Zero, goal + shift - free, q).Magnitude == 0;
            Check("ac21-d", ok, $"ULP, rest edit, shared edge={edge.Upper * 1000:F3}mm, missed p={p} " +
                $"release shift={shift.Y * 1000:F5}mm");

            // A series of impossible child targets while the ancestor stays pinned.
            // Only the effective pin is softened. The path still uses the winning input weights.
            var child = new X.StretchState();
            X.Pin[] pair = { Pin(1), Pin(2, .5f, 1) };
            ok = true;
            for (int s = 0; s < 480; ++s)
            {
                float weight = s < 120 ? .5f : s < 240 ? .999f : 1;
                pair[1].Weight = weight;
                g.Solve(0, true, pair);
                float budget = (PinScale - 1) * g[2].ChainWeight;
                child.Prepare(Bone, budget, PinDt);
                X.ReachPath path = default;
                path.AddEdge(Bone, child.Upper);
                var provisional = X.ComputeReachInterval(path, .2f, true);
                float effective = .2f > provisional.Max + 1e-5f ? Math.Min(weight, .95f) : weight;
                float blended = Bone + X.ComputePinStepFactor(effective, PinDt) * (provisional.Distance - Bone);
                child.Allocation = X.ComputeReachInterval(path, blended, true).Allocate(Bone, child.Upper);
                child.Recover(Bone, PinDt);
                ok &= g[1].PinWeight == 1 && effective <= .95f && child.Upper == Bone * (1 + budget) &&
                    child.Allocation <= child.Upper && child.Request <= budget && child.Recovery <= budget;
                child.Excess = .74f;
            }
            Check("ac21-d", ok, "full parent, unreachable child .5 -> .999 -> 1, 480 steps, 37 mm excess");

            // Two 50 mm edges, 60 mm endpoint distance, all free points on the axis.
            // A 40 mm transverse seed breaks the degeneracy for the next substep.
            var fold = new X.PathSeed(.06f * Up, 2 * Bone, true, 1);
            Vec3f seed = fold.Offset(Bone, .06f * Up, free, free, Bone, Bone);
            Vec3f drift = .01f * Up;
            Vec3f folded = X.RemoveGrabDisplacement(seed - free, seed - (free + drift), fold.Drive);
            Vec3f twist = Rotate(free, Forward, .7 * Rad) - free;
            Vec3f rotated = Rotate(goal - free, Forward, Rad) + twist;
            Vec3f stopped = X.RemoveGrabDisplacement(Vec3f.Zero, rotated, q);
            Vec3f tangent = X.RemoveGrabDisplacement(.001f * Right + .0001f * Up, .001f * Up, 0);
            Check("ac21-d", !fold.Straight && fold.IsCollinear(free + drift) && !fold.IsCollinear(seed) &&
                new X.PathSeed(.06f * Up, 2 * Bone, false, q).Drive == 0 &&
                Near(seed.Magnitude, Bone) && Near((seed - .06f * Up).Magnitude, Bone) &&
                folded.Magnitude == 0 && stopped.Magnitude == 0 && Near(tangent.X, .001) && tangent.Y == 0,
                $"collinear speed={drift.Magnitude / PinDt:F2}->{folded.Magnitude / PinDt:F6}m/s, twist, release tangent");
        }

        private static void CheckMovingGrab()
        {
            foreach (float p in new[] { .2f, .5f, .95f, .999f, 1f })
            {
                var chain = new PinChain();
                var old = new PinChain(true);
                for (int s = 0; s < 480; ++s)
                {
                    chain.Step(p, .35f);
                    old.Step(p, .35f);
                }
                float held = chain.Speed;
                float before = chain.End.X, peak = 0;
                for (int s = 1; s <= 120; ++s)
                {
                    chain.Step(p, .35f, .08f * s / 120, .20f * s / 120);
                    peak = Math.Max(peak, chain.Speed);
                }
                float travel = chain.End.X - before;
                for (int s = 0; s < 480; ++s) chain.Step(p, .35f, .08f, .20f);
                float after = chain.Speed;
                chain.Step(p == 1 ? .999f : 0, .35f, .08f, .20f);
                Check("ac21-d", old.Speed > held && held < .1f && travel > .05f && travel < .15f && peak < 2 &&
                    after < .1f && chain.Speed < 1 && chain.Motion < .008f,
                    $"p={p:F3} rest={old.Speed:F4}->{held:F5}m/s after={after:F5}m/s travel={travel * 1000:F2}mm " +
                    $"moving peak={peak:F4}m/s drop={chain.Speed:F4}m/s");
            }
        }

        private static float RunGrabHelpers(int count)
        {
            float sum = 0;
            for (int i = 0; i < count; ++i)
            {
                var edge = new X.StretchState { Request = .30f, Excess = .74f };
                edge.Rebase(.049f, Bone, .08f);
                edge.Prepare(Bone, .05f, PinDt);
                float shortening = edge.Recover(Bone, PinDt);
                Vec3f shift = X.ComputeReleaseShift(Vec3f.Zero, .08f * Up, edge.Allocation, shortening, .5f);
                var fold = new X.PathSeed(.06f * Up, 2 * Bone, true, 1);
                if (fold.IsCollinear(Bone * Up))
                    sum += fold.Offset(Bone, .06f * Up, Bone * Up, Bone * Up, Bone, Bone).Y;
                sum += X.RemoveGrabDisplacement(shift + i * Right, shift, .5f).X + edge.Upper;
            }
            return sum;
        }

        public static void GrabPinHistory()
        {
            CheckPinChains();
            CheckReachDecay(PinScale - 1, (PinScale - 1) * .999f, "1->.999");
            CheckReachDecay(1.30f - 1, PinScale - 1, "1.30->1.05");
            CheckReachDecay(1.30f - 1, 0, "ON->OFF");
            CheckGrabEdges();
            CheckMovingGrab();
            RunGrabHelpers(1000);
            long before = GC.GetAllocatedBytesForCurrentThread();
            float sum = RunGrabHelpers(1000);
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Check("ac21-e", bytes == 0 && sum > 499500, $"1000 Core grab passes allocated {bytes} bytes");
        }

        private static bool CurveMatches(CurveDto curve, float root, float hem)
        {
            if (curve == null || curve.Keys == null || curve.Keys.Count != 2) return false;
            var a = curve.Keys[0];
            var b = curve.Keys[1];
            float slope = hem - root;
            return a != null && b != null && a.Time == 0f && b.Time == 1f &&
                a.Value == root && b.Value == hem &&
                a.InTangent == slope && a.OutTangent == slope &&
                b.InTangent == slope && b.OutTangent == slope;
        }

        private static SPCRSkirtConfig CustomXpbdConfig()
        {
            return new SPCRSkirtConfig
            {
                HorizontalTension = .81f,
                HorizontalCompression = .62f,
                ShearStiffness = .49f,
                BendingVertical = .57f,
                BendingHorizontal = .73f,
                VerticalStiffness = .91f,
                HorizontalSlackCurve = CurveDto.Linear(.01f, .09f),
                GrabMaxReachScale = 1.22f,
                GrabSpreadHops = 3
            };
        }

        private static readonly string[] XpbdFields =
        {
            nameof(SPCRSkirtConfig.HorizontalTension), nameof(SPCRSkirtConfig.HorizontalCompression),
            nameof(SPCRSkirtConfig.ShearStiffness), nameof(SPCRSkirtConfig.BendingVertical),
            nameof(SPCRSkirtConfig.BendingHorizontal), nameof(SPCRSkirtConfig.VerticalStiffness),
            nameof(SPCRSkirtConfig.HorizontalSlackCurve), nameof(SPCRSkirtConfig.GrabMaxReachScale),
            nameof(SPCRSkirtConfig.GrabSpreadHops)
        };

        private static bool SameField(string field, SPCRSkirtConfig actual, SPCRSkirtConfig expected)
        {
            if (actual == null) return false;
            if (field == nameof(SPCRSkirtConfig.HorizontalSlackCurve))
                return CurveMatches(actual.HorizontalSlackCurve, expected.HorizontalSlackCurve.Keys[0].Value,
                    expected.HorizontalSlackCurve.Keys[1].Value);
            var info = typeof(SPCRSkirtConfig).GetField(field);
            return Equals(info.GetValue(actual), info.GetValue(expected));
        }

        private static bool SamePhysics(SPCRSkirtConfig actual, SPCRSkirtConfig expected)
        {
            for (int i = 0; i < 7; i++)
                if (!SameField(XpbdFields[i], actual, expected)) return false;
            return true;
        }

        private static bool SameGrabTuning(SPCRSkirtConfig actual, SPCRSkirtConfig expected)
        {
            return actual != null && actual.GrabMaxReachScale == expected.GrabMaxReachScale &&
                actual.GrabSpreadHops == expected.GrabSpreadHops;
        }

        public static void Schema()
        {
            var source = CustomXpbdConfig();
            source.EnsureNonNullFields();
            source.Groups[0].CustomPhysics = source.ClonePhysicsSnapshot();
            string xml = source.ToXml();
            var loaded = SPCRSkirtConfig.FromXml(xml);
            Check("ac14-roundtrip", SPCRSkirtConfig.CurrentSchemaVersion == 14 &&
                xml.Contains("<SchemaVersion>14</SchemaVersion>") &&
                loaded != null && loaded.SchemaVersion == 14 && SamePhysics(loaded, source) &&
                SameGrabTuning(loaded, source) && SamePhysics(loaded.Groups[0].CustomPhysics, source) &&
                loaded.Groups[0].CustomPhysics.SchemaVersion == 14, "Explicit v14 root and group round-trip");

            foreach (int version in new[] { 13, 12, 0, -1 })
            {
                string legacy = xml.Replace("<SchemaVersion>14</SchemaVersion>", $"<SchemaVersion>{version}</SchemaVersion>");
                Check("ac14-reject-version", legacy != xml && SPCRSkirtConfig.FromXml(legacy) == null,
                    $"Reject explicit schema {version}");
            }

            var document = new XmlDocument();
            document.LoadXml(xml);
            XmlNode rootVersion = document.DocumentElement.SelectSingleNode("SchemaVersion");
            document.DocumentElement.RemoveChild(rootVersion);
            Check("ac14-missing-root-version", document.OuterXml != xml &&
                SPCRSkirtConfig.FromXml(document.OuterXml) == null, "Reject missing root schema even with v14 group schema");

            document.LoadXml(xml);
            XmlNode nestedVersion = document.DocumentElement.SelectSingleNode("Groups/Group/CustomPhysics/SchemaVersion");
            Check("ac14-nested-version-present", nestedVersion != null && nestedVersion.InnerText == "14",
                "Fixture has explicit nested v14");
            if (nestedVersion != null)
            {
                nestedVersion.InnerText = "13";
                Check("ac14-reject-nested-v13", document.DocumentElement.SelectSingleNode("SchemaVersion").InnerText == "14" &&
                    nestedVersion.InnerText == "13" && SPCRSkirtConfig.FromXml(document.OuterXml) == null, "Reject v14 root containing explicit v13 CustomPhysics");
                nestedVersion.ParentNode.RemoveChild(nestedVersion);
                var restored = SPCRSkirtConfig.FromXml(document.OuterXml);
                Check("ac14-missing-nested-version", restored != null &&
                    restored.Groups[0].CustomPhysics.SchemaVersion == 14, "Omitted nested schema uses the current version");
            }

            var defaults = new SPCRSkirtConfig();
            foreach (string field in XpbdFields)
            {
                document.LoadXml(xml);
                XmlNode node = document.DocumentElement.SelectSingleNode(field);
                bool removed = node != null && !SameField(field, source, defaults);
                if (removed) document.DocumentElement.RemoveChild(node);
                var restored = SPCRSkirtConfig.FromXml(document.OuterXml);
                bool ok = removed && restored != null && restored.SchemaVersion == 14;
                foreach (string other in XpbdFields)
                    ok &= SameField(other, restored, other == field ? defaults : source);
                Check("ac14-missing-field", ok, field + " restores only its v14 default");
            }

            source.SchemaVersion = 13;
            source.Groups[0].CustomPhysics.SchemaVersion = 12;
            var promoted = source.Clone();
            Check("ac14-clone-promotes-memory", promoted.SchemaVersion == 14 &&
                promoted.Groups[0].CustomPhysics.SchemaVersion == 14 &&
                SamePhysics(promoted, source) && SameGrabTuning(promoted, source) &&
                SamePhysics(promoted.Groups[0].CustomPhysics, source.Groups[0].CustomPhysics) &&
                source.SchemaVersion == 13 && source.Groups[0].CustomPhysics.SchemaVersion == 12,
                "In-memory clone promotes root and nested snapshots while preserving source versions");
        }

        public static void ConfigCopies()
        {
            var source = CustomXpbdConfig();
            var defaults = new SPCRSkirtConfig();
            var dest = new SPCRSkirtConfig();
            dest.CopyPhysicsFrom(source);
            Check("ac15-physics-copy", SamePhysics(dest, source) && SameGrabTuning(dest, defaults) &&
                !ReferenceEquals(dest.HorizontalSlackCurve, source.HorizontalSlackCurve) &&
                !ReferenceEquals(dest.HorizontalSlackCurve.Keys[1], source.HorizontalSlackCurve.Keys[1]),
                "Seven physics fields copied deeply, character tuning preserved");

            dest = new SPCRSkirtConfig();
            dest.CopyCharacterGlobalFrom(source);
            Check("ac15-global-copy", SamePhysics(dest, defaults) && SameGrabTuning(dest, source),
                "Two character-wide fields copied, physics preserved");
            dest.CopyPhysicsFrom(defaults);
            Check("ac15-effective-copy", SameGrabTuning(dest, source) && SamePhysics(dest, defaults),
                "Preset physics copy does not overwrite character tuning");

            var clone = source.Clone();
            var snap = source.ClonePhysicsSnapshot();
            Check("ac15-clone-snapshot", SamePhysics(clone, source) && SameGrabTuning(clone, source) &&
                SamePhysics(snap, source) && SameGrabTuning(snap, source) &&
                snap.SchemaVersion == 14 && snap.Groups == null && snap.SlotAssignments == null &&
                !ReferenceEquals(clone.HorizontalSlackCurve.Keys[0], source.HorizontalSlackCurve.Keys[0]) &&
                !ReferenceEquals(snap.HorizontalSlackCurve.Keys[0], source.HorizontalSlackCurve.Keys[0]),
                "Clone and physics snapshot copy all nine fields with independent curve keys");

            string validXml = CustomXpbdConfig().ToXml();
            foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                var document = new XmlDocument();
                document.LoadXml(validXml);
                foreach (string field in XpbdFields)
                {
                    XmlNode node = document.DocumentElement.SelectSingleNode(field);
                    if (field == nameof(SPCRSkirtConfig.HorizontalSlackCurve))
                        node.RemoveAll();
                    else if (field != nameof(SPCRSkirtConfig.GrabSpreadHops))
                        node.InnerText = XmlConvert.ToString(invalid);
                }
                var normalizedXml = SPCRSkirtConfig.FromXml(document.OuterXml);
                var expected = new SPCRSkirtConfig { GrabSpreadHops = 3 };
                Check("ac15-xml-normalization", normalizedXml != null && SamePhysics(normalizedXml, expected) &&
                    SameGrabTuning(normalizedXml, expected), $"{invalid}: v14 incoming XML defaults invalid scalar and empty curve values");
            }

            foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -2f, 2f })
            {
                source = CustomXpbdConfig();
                source.HorizontalTension = source.HorizontalCompression = source.ShearStiffness =
                    source.BendingVertical = source.BendingHorizontal = source.VerticalStiffness = invalid;
                source.GrabMaxReachScale = invalid;
                source.GrabSpreadHops = invalid < 0f ? -4 : 6;
                source.HorizontalSlackCurve = new CurveDto();
                source.HardnessCurve = null;
                var expected = new SPCRSkirtConfig { GrabSpreadHops = invalid < 0f ? 0 : 3 };
                if (!float.IsNaN(invalid) && !float.IsInfinity(invalid))
                {
                    expected.HorizontalTension = expected.HorizontalCompression = expected.ShearStiffness =
                        expected.BendingVertical = expected.BendingHorizontal = expected.VerticalStiffness = invalid < 0f ? 0f : 1f;
                    expected.GrabMaxReachScale = invalid < 0f ? 1f : 1.30f;
                }

                dest = CustomXpbdConfig();
                dest.CopyPhysicsFrom(source);
                dest.CopyCharacterGlobalFrom(source);
                bool copied = SamePhysics(dest, expected) && SameGrabTuning(dest, expected) &&
                    CurveMatches(dest.HardnessCurve, 3f, .15f);
                clone = source.Clone();
                snap = source.ClonePhysicsSnapshot();
                source.EnsureNonNullFields();
                string normalized = source.ToXml();
                source.EnsureNonNullFields();
                Check("ac15-normalization", copied && SamePhysics(clone, expected) && SameGrabTuning(clone, expected) &&
                    SamePhysics(snap, expected) && SameGrabTuning(snap, expected) &&
                    SamePhysics(source, expected) && SameGrabTuning(source, expected) &&
                    CurveMatches(source.HardnessCurve, 3f, .15f) && normalized == source.ToXml(),
                    $"{invalid}: all float fields, hops, empty slack, hardness fallback and idempotence");
            }

            foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                for (int component = 0; component < 4; component++)
                {
                    source = CustomXpbdConfig();
                    var key = source.HorizontalSlackCurve.Keys[1];
                    switch (component)
                    {
                        case 0: key.Time = invalid; break;
                        case 1: key.Value = invalid; break;
                        case 2: key.InTangent = invalid; break;
                        case 3: key.OutTangent = invalid; break;
                    }
                    dest.CopyPhysicsFrom(source);
                    source.EnsureNonNullFields();
                    Check("ac15-nonfinite-slack", CurveMatches(dest.HorizontalSlackCurve, 0f, .015f) &&
                        CurveMatches(source.HorizontalSlackCurve, 0f, .015f), $"{invalid}, key component {component}");
                }
            }

            foreach (CurveDto invalidCurve in new[] { null, new CurveDto { Keys = null }, new CurveDto(),
                new CurveDto { Keys = new List<CurveKeyDto> { null } } })
            {
                source = CustomXpbdConfig();
                source.HorizontalSlackCurve = invalidCurve;
                dest.CopyPhysicsFrom(source);
                clone = source.Clone();
                Check("ac15-invalid-slack", CurveMatches(dest.HorizontalSlackCurve, 0f, .015f) &&
                    CurveMatches(clone.HorizontalSlackCurve, 0f, .015f), "Null/empty curve or null key restores default");
            }
            source.HorizontalSlackCurve = CurveDto.Linear(-.1f, .4f);
            source.EnsureNonNullFields();
            float first = source.HorizontalSlackCurve.Keys[0].Value, last = source.HorizontalSlackCurve.Keys[1].Value;
            string clamped = source.ToXml();
            source.EnsureNonNullFields();
            Check("ac15-slack-clamp", first == 0f && last == .20f && clamped == source.ToXml(),
                "Finite slack keys clamp to [0,.20] and normalization is idempotent");
        }
    }
}
