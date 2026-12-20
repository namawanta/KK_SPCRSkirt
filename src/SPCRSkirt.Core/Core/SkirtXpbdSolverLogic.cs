using System;
using SPCRSkirt.Deform;

namespace SPCRSkirt.Core
{
    /// <summary>XPBD operations. All distances in a solve use the same unit, times in seconds.</summary>
    public static class SkirtXpbdSolverLogic
    {
        public const double ReferenceCompliance = 0.001;

        private static bool Finite(double x)
        {
            return !double.IsNaN(x) && !double.IsInfinity(x);
        }

        /// <summary>Scale each free vertex by w*b. Fixed support softens contact near the root.</summary>
        public static float ComputeContactScale(float penetration, float freeDenom, float fixedDenom,
            float maxFreeBary, out float residual)
        {
            const float FixedRegularization = 0.20f;
            const float MaxVertexGain = 2.0f;
            if (!Finite(penetration) || penetration <= 0f || !Finite(freeDenom) || freeDenom <= 1e-12f ||
                !Finite(fixedDenom) || !Finite(maxFreeBary))
            {
                residual = penetration > 0f && Finite(penetration) ? penetration : 0f;
                return 0f;
            }

            float denom = freeDenom + FixedRegularization * Math.Max(0f, fixedDenom);
            if (maxFreeBary > 0f) denom = Math.Max(denom, maxFreeBary / MaxVertexGain);
            residual = penetration * Math.Max(0f, 1f - freeDenom / denom);
            return penetration / denom;
        }

        /// <summary>Only remove outward motion that survived the distance constraints.</summary>
        public static Vec3f RemoveContactDisplacement(Vec3f dNet, Vec3f contact)
        {
            if (!Finite(dNet.X) || !Finite(dNet.Y) || !Finite(dNet.Z)) return Vec3f.Zero;
            float magnitude = contact.Magnitude;
            if (!Finite(magnitude) || magnitude <= 1e-6f) return dNet;
            Vec3f direction = contact / magnitude;
            float projection = Vec3f.Dot(dNet, direction);
            return projection > 0f ? dNet - direction * Math.Min(projection, magnitude) : dNet;
        }

        /// <summary>Independently project out contact, angle-limit, and movable-limit compensations.</summary>
        public static Vec3f RemoveConstraintDisplacements(Vec3f dNet, Vec3f contact, Vec3f angle, Vec3f limit)
        {
            Vec3f v = RemoveContactDisplacement(dNet, contact);
            v = RemoveContactDisplacement(v, angle);
            return RemoveContactDisplacement(v, limit);
        }

        public static double StiffnessToCompliance(float stiffness)
        {
            if (!Finite(stiffness) || stiffness <= 0) return double.PositiveInfinity;
            if (stiffness >= 1) return 0;
            double ratio = (1.0 - stiffness) / stiffness;
            double alpha = ReferenceCompliance * ratio * ratio;
            return Finite(alpha) ? alpha : double.PositiveInfinity;
        }

        /// <summary>
        /// Use the actual edge's lambda, reset once per substep. On success apply
        /// A -= factorA * n, B += factorB * n. Always run enabled edge contacts.
        /// Without a reliable normal (collapsed edge), skip only the distance solve.
        /// </summary>
        public static bool SolveDistanceConstraint(float distance, float lo, float hi,
            float tension, float compression, float wa, float wb, float dt, bool isRangeExpanded,
            ref float lambda, out float factorA, out float factorB)
        {
            double w = (double)wa + wb;
            double old = lambda;
            lambda = factorA = factorB = 0;
            if (!Finite(w) || wa < 0 || wb < 0 || w <= 1e-12 ||
                !Finite(distance) || distance <= 1e-6f || !Finite(old) ||
                !Finite(dt) || dt <= 0 || !Finite(lo) || !Finite(hi) || lo < 0 || hi < lo ||
                !Finite(tension) || !Finite(compression)) return false;

            double h = Math.Max((double)dt, 1e-4);
            double invH2 = 1 / (h * h);
            double next = 0;
            if (!isRangeExpanded && lo == hi && tension == compression && tension > 0)
            {
                double a = StiffnessToCompliance(tension) * invH2;
                if (!Finite(a)) return false;
                next = old + ((double)lo - distance - a * old) / (w + a);
            }
            else
            {
                // Remove our own previous correction before selecting the active side.
                double q = distance - w * old;
                if (q > hi && tension > 0)
                    next = (hi - q) / (w + StiffnessToCompliance(tension) * invH2);
                else if (q < lo && compression > 0)
                    next = (lo - q) / (w + StiffnessToCompliance(compression) * invH2);
                else if (old == 0) return false;
            }

            double delta = next - old;
            float aStep = (float)(wa * delta), bStep = (float)(wb * delta);
            if (!Finite((float)next) || !Finite(aStep) || !Finite(bStep)) return false;
            lambda = (float)next;
            factorA = aStep;
            factorB = bStep;
            return true;
        }

        /// <summary>Hardness is already multiplied by .01. The caller applies the runtime dt60 clamp.</summary>
        public static float ComputeSaturatedHardness(float hardness, float releaseScale, float grabInfluence, float dt60)
        {
            if (!Finite(hardness) || hardness <= 0 || !Finite(dt60) || dt60 <= 0 ||
                !Finite(releaseScale) || releaseScale < 0 || !Finite(grabInfluence) || grabInfluence < 0) return 0;
            double influence = Math.Min(1f, grabInfluence);
            double scale = (1 - influence) + releaseScale * influence;
            double k = hardness * scale * dt60 * dt60;
            // Largest float below one, even when the quotient rounds to one.
            return Math.Min(0.99999994f, (float)(k / (1 + k)));
        }

        private static float PinFactor(float weight, double exponent)
        {
            if (!Finite(weight) || weight <= 0 || !Finite(exponent) || exponent <= 0) return 0;
            if (weight >= 1) return 1;
            return (float)(1 - Math.Pow(1.0 - weight, exponent));
        }

        public static float ComputePinStepFactor(float weight, float dt)
        {
            return PinFactor(weight, 60.0 * dt);
        }

        public static float ComputeSettlePinStepFactor(float weight, int steps)
        {
            return steps > 0 ? PinFactor(weight, 1.0 / steps) : 0;
        }

        public static float DecayStretchExcess(float currentExcess, float requestedExcess, float dt)
        {
            float current = Finite(currentExcess) ? Math.Max(0, currentExcess) : 0;
            if (!Finite(dt) || dt <= 0 || !Finite(requestedExcess)) return current;
            return Math.Max(Math.Max(0, requestedExcess), current - 3.6f * dt);
        }

        /// <summary>Per vertical edge. Only Excess, Request and Recovery survive into the next solve.</summary>
        public struct StretchState
        {
            public float Excess, Request, Recovery;
            public float Upper, Allocation;
            private float _ceiling;

            private float Allowed(float requested, float dt, out float shortening)
            {
                shortening = 0f;
                float previous = Math.Max(0f, Math.Max(Request, Recovery));
                if (!(previous > requested + 1e-5f)) return requested;

                // Unsolved constraint error cannot grant reach or pay for a release translation.
                float current = Finite(Excess) ? Math.Min(previous, Math.Max(0f, Excess)) : 0f;
                if (current <= requested) return requested;
                float next = DecayStretchExcess(current, requested, dt);
                shortening = current - next;
                return next;
            }

            /// <summary>Both target passes read this bound. Neither consumes the previous allowance.</summary>
            public void Prepare(float length, float budget, float dt)
            {
                _ceiling = Allowed(Finite(budget) ? Math.Max(0f, budget) : 0f, dt, out _);
                Upper = length * (1f + _ceiling);
                Allocation = length;
            }

            /// <summary>Commit the combined path allocation once. Return the legal shortening in metres.</summary>
            public float Recover(float length, float dt)
            {
                // Bound the division too: (length * (1 + budget)) / length can round up.
                float request = length > 1e-6f ? Math.Min(_ceiling, Math.Max(0f, Allocation / length - 1f)) : 0f;
                float next = Allowed(request, dt, out float shortening);
                Request = request;
                Recovery = next > request ? Math.Min(_ceiling, next) : 0f;
                Allocation = Math.Min(Upper, Math.Max(Allocation, length * (1f + Recovery)));
                return length * shortening;
            }

            /// <summary>Preserve at most the previous legal length and ratio across a rest edit.</summary>
            public void Rebase(float oldLength, float length, float distance)
            {
                float previous = Math.Max(Request, Recovery);
                this = default;
                if (!(oldLength > 1e-6f && length > 1e-6f && previous > 0f) || !Finite(distance)) return;
                Excess = Math.Max(0f, distance / length - 1f);
                Recovery = Math.Min(previous, Math.Max(0f, oldLength * (1f + previous) / length - 1f));
            }
        }

        /// <summary>Apply shortening to the free endpoint before blending it toward a pin or path seed.</summary>
        public static Vec3f ComputeReleaseShift(Vec3f parentShift, Vec3f freeOffset, float allocation,
            float shortening, float drive)
        {
            if (drive >= 1f) return Vec3f.Zero;
            if (shortening > 0f)
            {
                Vec3f offset = freeOffset + parentShift;
                float distance = offset.Magnitude;
                if (distance > allocation && Finite(distance))
                    parentShift -= offset * (Math.Min(distance - allocation, shortening) / distance);
            }
            return parentShift * (1f - drive);
        }

        /// <summary>A fully placed point has no free history. A partial correction can remove only
        /// motion still present after relaxation, so a stationary point never stores the free fall.</summary>
        public static Vec3f RemoveGrabDisplacement(Vec3f displacement, Vec3f correction, float drive)
        {
            if (drive >= 1f) return Vec3f.Zero;
            return RemoveContactDisplacement(displacement, correction);
        }

        /// <summary>A taut rigid path has a unique shape. Only a full pin may also
        /// seed a fold when every intermediate point has zero transverse gradient.</summary>
        public struct PathSeed
        {
            public readonly bool Straight;
            public readonly float Drive;
            private readonly Vec3f _axis;

            public PathSeed(Vec3f span, float allocated, bool full, float stepFactor)
            {
                float d = span.Magnitude;
                Straight = d >= allocated - 1e-6f;
                Drive = full ? 1f : Straight ? stepFactor : 0f;
                _axis = d > 1e-6f ? span / d : Vec3f.Zero;
            }

            public bool IsCollinear(Vec3f offset)
            {
                // With coincident endpoints the entire path must have collapsed.
                return (offset - _axis * Vec3f.Dot(offset, _axis)).SqrMagnitude < 1e-8f;
            }

            private static Vec3f Direction(Vec3f previous, Vec3f rest, Vec3f fallback)
            {
                if (previous.SqrMagnitude > 1e-12f) return previous / previous.Magnitude;
                if (rest.SqrMagnitude > 1e-12f) return rest / rest.Magnitude;
                return fallback.SqrMagnitude > 1e-12f ? fallback / fallback.Magnitude : new Vec3f(0, 1, 0);
            }

            public Vec3f Offset(float length, Vec3f delta, Vec3f previous, Vec3f rest,
                float remainingMin, float remainingMax)
            {
                if (Straight) return _axis.SqrMagnitude > 0f ? _axis * length : new Vec3f(0, length, 0);
                float d = delta.Magnitude;
                if (d < 1e-6f) return Direction(previous, rest, Vec3f.Zero) * length;
                Vec3f axis = delta / d;
                float min = Math.Max(remainingMin, Math.Abs(d - length));
                float max = Math.Min(remainingMax, d + length);
                float r = Math.Max(min, Math.Min(max, (previous - delta).Magnitude));
                float x = Math.Max(-length, Math.Min(length, (d * d + length * length - r * r) / (2f * d)));
                float y = (float)Math.Sqrt(Math.Max(0f, length * length - x * x));
                previous -= axis * Vec3f.Dot(previous, axis);
                rest -= axis * Vec3f.Dot(rest, axis);
                Vec3f fallback = Vec3f.Cross(axis, Math.Abs(axis.X) < .9f ? new Vec3f(1, 0, 0) : new Vec3f(0, 0, 1));
                return axis * x + Direction(previous, rest, fallback) * y;
            }
        }

        /// <summary>Accumulate once along the pin-to-anchor path, starting with default(ReachPath).</summary>
        public struct ReachPath
        {
            internal double Rest, Upper, MaxPair;

            public void AddEdge(float length, float upper)
            {
                if (!Finite(length) || length <= 0) return;
                double u = Finite(upper) ? Math.Max(upper, length) : length;
                Rest += length;
                Upper += u;
                MaxPair = Math.Max(MaxPair, length + u);
            }
        }

        /// <summary>Second pass over the same edges uses Allocate. Sum only the spanned edges for BV.</summary>
        public struct ReachInterval
        {
            public float Min, Max, Distance;
            internal double Fraction;

            public float Allocate(float length, float upper)
            {
                if (!Finite(length) || length <= 0) return 0;
                return !Finite(upper) || upper <= length ? length : (float)(length + ((double)upper - length) * Fraction);
            }

            public static float CorrectBending(float chord, float restPath, float allocatedPath)
            {
                if (!(restPath > 0) || !(allocatedPath > restPath)) return chord;
                float scaled = (float)((double)chord * allocatedPath / restPath);
                return Finite(scaled) ? scaled : chord;
            }
        }

        /// <summary>Use the interpolated endpoint distance for partial-pin allocation.</summary>
        public static ReachInterval ComputeReachInterval(ReachPath path, float distance, bool rigid)
        {
            double min = rigid ? Math.Max(0, path.MaxPair - path.Upper) : 0;
            double max = Math.Min(float.MaxValue, path.Upper);
            double target = Math.Min(max, Math.Max(min, Finite(distance) ? distance : 0));
            return new ReachInterval
            {
                Min = (float)Math.Min(float.MaxValue, min), Max = (float)max, Distance = (float)target,
                Fraction = target > path.Rest && path.Upper > path.Rest
                    ? (target - path.Rest) / (path.Upper - path.Rest) : 0
            };
        }

        public enum Kind { StructuralVertical, StructuralHorizontal, Shear, BendingVertical, BendingHorizontal }

        /// <summary>Pass the kind's own collision flag. For non-H use tension as the single stiffness.</summary>
        public static bool EvaluateConstraintInclusion(Kind kind, bool compute, bool bothFixed,
            float tension, float compression, bool collide, out bool distance, out bool edgeCollision)
        {
            bool active = compute && !bothFixed;
            bool horizontal = kind == Kind.StructuralHorizontal;
            edgeCollision = active && collide && (horizontal || kind == Kind.StructuralVertical || kind == Kind.Shear);
            distance = active && ((Finite(tension) && tension > 0) ||
                                  (horizontal && Finite(compression) && compression > 0));
            return (active && horizontal) || distance || edgeCollision;
        }

        public struct Edge
        {
            public readonly int A, B;

            public Edge(int a, int b)
            {
                A = Math.Min(a, b);
                B = Math.Max(a, b);
            }

            public bool IsDuplicate(Kind kind, Edge other, Kind otherKind)
            {
                return kind == otherKind && A == other.A && B == other.B;
            }
        }

        /// <summary>
        /// Return E in original edge order. Supply N fixed flags, N+1 starts, edgeCount scratch ints.
        /// Pass null for adjIdx to measure first, then supply max(1, 2E) entries.
        /// </summary>
        public static int BuildHorizontalCsr(int n, bool[] fixedPoints, Edge[] edges, int edgeCount,
            int[] next, int[] adjStart, int[] adjIdx)
        {
            // Use start as bucket heads keyed by the smaller endpoint. -2 marks excluded rows.
            for (int i = 0; i <= n; i++) adjStart[i] = -1;
            int count = 0;
            for (int i = 0; i < edgeCount; i++)
            {
                Edge e = edges[i];
                next[i] = -2;
                if (e.A < 0 || e.B >= n || e.A == e.B || fixedPoints[e.A] || fixedPoints[e.B]) continue;
                int j = adjStart[e.A];
                while (j >= 0 && !e.IsDuplicate(Kind.StructuralHorizontal, edges[j], Kind.StructuralHorizontal))
                    j = next[j];
                if (j >= 0) continue;
                next[i] = adjStart[e.A];
                adjStart[e.A] = i;
                count++;
            }

            Array.Clear(adjStart, 0, n + 1);
            for (int i = 0; i < edgeCount; i++)
            {
                if (next[i] == -2) continue;
                adjStart[edges[i].A + 1]++;
                adjStart[edges[i].B + 1]++;
            }
            for (int i = 1; i <= n; i++) adjStart[i] += adjStart[i - 1];
            if (adjIdx == null) return count;

            // Fill backwards from row ends, then shift the resulting starts into place.
            for (int i = edgeCount - 1; i >= 0; i--)
            {
                if (next[i] == -2) continue;
                Edge e = edges[i];
                adjIdx[--adjStart[e.A + 1]] = e.B;
                adjIdx[--adjStart[e.B + 1]] = e.A;
            }
            for (int i = 0; i < n; i++) adjStart[i] = adjStart[i + 1];
            adjStart[n] = 2 * count;
            return count;
        }

        public struct Pin
        {
            public int Point, Slot;
            public float Weight, ReleaseScale;
        }

        public struct GrabState
        {
            public float Influence, ReleaseScale, PinWeight, ChainWeight;
            public int Owner;
            // Per-pin scratch. Only the five fields above are merged across pins.
            public int Distance;
            public float Up, Down;
        }

        /// <summary>
        /// Implement on a struct over job buffers (constrained calls avoid boxing).
        /// DFS order, parent less than child, negative parent for fixed roots.
        /// Provide N states and N queue entries, and only valid winning pins.
        /// </summary>
        public interface IGrabBuffers
        {
            int Parent(int i);
            int RootId(int i);
            int Start(int i);
            int Neighbor(int j);
            Pin GetPin(int i);
            GrabState this[int i] { get; set; }
            void Enqueue(int index, int point);
            int Queued(int index);
        }

        public static void PropagateGrabInfluenceCsr<T>(ref T buffers, int n, int rootCount,
            bool loop, bool computeHorizontal, int hops, int pinCount) where T : struct, IGrabBuffers
        {
            int limit = computeHorizontal ? Math.Min(3, hops) : 0;
            for (int i = 0; i < n; i++)
                buffers[i] = new GrabState { Owner = -1, ReleaseScale = 1, Distance = -1 };

            for (int p = 0; p < pinCount; p++)
            {
                Pin pin = buffers.GetPin(p);
                int source = pin.Point;
                if (source < 0 || source >= n || buffers.Parent(source) < 0 || pin.Slot < 0 ||
                    !Finite(pin.Weight) || pin.Weight <= 0 || !Finite(pin.ReleaseScale) || pin.ReleaseScale < 0)
                    continue;

                float weight = Math.Min(1f, pin.Weight);
                for (int i = 0; i < n; i++)
                {
                    GrabState s = buffers[i];
                    s.Distance = i == source ? 0 : -1;
                    s.Up = s.Down = 0;
                    if (i == source) s.PinWeight = weight;
                    buffers[i] = s;
                }
                // Strictly decreasing parent indices also bound this walk by N.
                for (int i = source; i >= 0; )
                {
                    int parent = buffers.Parent(i);
                    if (parent < 0 || parent >= i) break;
                    GrabState s = buffers[i];
                    s.ChainWeight = Math.Max(s.ChainWeight, weight);
                    buffers[i] = s;
                    i = parent;
                }

                int root = buffers.RootId(source);
                buffers.Enqueue(0, source);
                int tail = 1;
                for (int head = 0; head < tail; head++)
                {
                    int u = buffers.Queued(head);
                    int h = buffers[u].Distance;
                    if (h >= limit) continue;
                    int end = buffers.Start(u + 1);
                    for (int j = buffers.Start(u); j < end; j++)
                    {
                        int v = buffers.Neighbor(j);
                        GrabState s = buffers[v];
                        if (s.Distance >= 0) continue;
                        int diff = Math.Abs(root - buffers.RootId(v));
                        if ((loop ? Math.Min(diff, rootCount - diff) : diff) != h + 1) continue;
                        s.Distance = h + 1;
                        buffers[v] = s;
                        buffers.Enqueue(tail++, v);
                    }
                }

                // Down starts with the horizontal seed only. Never feed Up into a sibling.
                for (int i = n - 1; i >= 0; i--)
                {
                    int parent = buffers.Parent(i);
                    if (parent < 0 || parent >= i) continue;
                    GrabState s = buffers[i];
                    int h = s.Distance;
                    s.Down = weight * (h == 0 ? 1f : h == 1 ? .65f : h == 2 ? .30f : h == 3 ? .12f : 0f);
                    s.Up = Math.Max(s.Up, s.Down);
                    buffers[i] = s;
                    GrabState a = buffers[parent];
                    a.Up = Math.Max(a.Up, s.Up);
                    buffers[parent] = a;
                }
                for (int i = 0; i < n; i++)
                {
                    int parent = buffers.Parent(i);
                    if (parent < 0 || parent >= i) continue;
                    GrabState s = buffers[i];
                    s.Down = Math.Max(s.Down, .65f * buffers[parent].Down);
                    float candidate = Math.Max(s.Up, s.Down);
                    if (candidate > s.Influence || (candidate > 0 && candidate == s.Influence &&
                        (pin.ReleaseScale < s.ReleaseScale || (pin.ReleaseScale == s.ReleaseScale && pin.Slot < s.Owner))))
                    {
                        s.Influence = candidate;
                        s.ReleaseScale = pin.ReleaseScale;
                        s.Owner = pin.Slot;
                    }
                    buffers[i] = s;
                }
            }
        }
    }
}
