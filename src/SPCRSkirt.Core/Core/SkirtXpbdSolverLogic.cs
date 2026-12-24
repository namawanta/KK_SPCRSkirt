using System;
using SPCRSkirt.Deform;

namespace SPCRSkirt.Core
{
    /// <summary>XPBD の計算処理。1 回の求解内では、すべての距離に同じ単位を使い、時間は秒で扱う。</summary>
    public static class SkirtXpbdSolverLogic
    {
        /// <summary>剛性 0.5 に対応するコンプライアンスの基準値。</summary>
        public const double ReferenceCompliance = 0.001;

        private static bool Finite(double x)
        {
            return !double.IsNaN(x) && !double.IsInfinity(x);
        }

        /// <summary>
        /// 接触の補正倍率を求める。各可動頂点は「可動重み w × 重心座標 b × 倍率」で動かす。
        /// 固定頂点の寄与を分母へ加え、根元付近の接触を柔らかくする。
        /// </summary>
        /// <param name="freeDenom">可動頂点による分母。</param>
        /// <param name="fixedDenom">固定頂点による分母。</param>
        /// <param name="maxFreeBary">各頂点の w × b の最大値。1 頂点の過大な移動を防ぐために使う。</param>
        /// <param name="residual">補正後に残るめり込み量。</param>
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

        /// <summary>距離拘束の後にも残っている、接触による外向きの移動だけを取り除く。</summary>
        public static Vec3f RemoveContactDisplacement(Vec3f dNet, Vec3f contact)
        {
            if (!Finite(dNet.X) || !Finite(dNet.Y) || !Finite(dNet.Z)) return Vec3f.Zero;
            float magnitude = contact.Magnitude;
            if (!Finite(magnitude) || magnitude <= 1e-6f) return dNet;
            Vec3f direction = contact / magnitude;
            float projection = Vec3f.Dot(dNet, direction);
            return projection > 0f ? dNet - direction * Math.Min(projection, magnitude) : dNet;
        }

        /// <summary>接触・角度制限・移動範囲制限による補正を、それぞれ独立に射影して取り除く。</summary>
        public static Vec3f RemoveConstraintDisplacements(Vec3f dNet, Vec3f contact, Vec3f angle, Vec3f limit)
        {
            Vec3f v = RemoveContactDisplacement(dNet, contact);
            v = RemoveContactDisplacement(v, angle);
            return RemoveContactDisplacement(v, limit);
        }

        /// <summary>
        /// 剛性（0..1）を XPBD のコンプライアンスへ変換する。
        /// 剛性 1 以上は 0（完全剛体）、0 以下または非有限値は無限大（拘束なし）になる。
        /// </summary>
        public static double StiffnessToCompliance(float stiffness)
        {
            if (!Finite(stiffness) || stiffness <= 0) return double.PositiveInfinity;
            if (stiffness >= 1) return 0;
            double ratio = (1.0 - stiffness) / stiffness;
            double alpha = ReferenceCompliance * ratio * ratio;
            return Finite(alpha) ? alpha : double.PositiveInfinity;
        }

        /// <summary>
        /// 距離拘束を 1 回解く。<paramref name="lambda"/> には対象の辺自身の値を渡し、サブステップごとに 1 回だけ 0 に戻す。
        /// 成功時は A -= factorA * n、B += factorB * n を適用する。
        /// 有効な辺接触は、この結果にかかわらず必ず実行する。辺が潰れて信頼できる法線がない場合に省くのは、距離拘束の求解だけである。
        /// </summary>
        /// <param name="lo">許容範囲の下限長。</param>
        /// <param name="hi">許容範囲の上限長。</param>
        /// <param name="isRangeExpanded">許容範囲に幅があるか。true なら下限側・上限側を個別に判定する。</param>
        /// <returns>補正を適用すべきなら true。false の場合、<paramref name="lambda"/> と補正量は 0 になる。</returns>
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
                // 有効になる側を選ぶ前に、この拘束自身による前回の補正を取り除く。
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

        /// <summary>
        /// 復元力の係数を 1 未満に飽和させて求める。
        /// <paramref name="hardness"/> には 0.01 を乗算済みの値を渡す。実行時の dt60 の上限処理は呼び出し側が行う。
        /// </summary>
        /// <param name="releaseScale">Grab の影響下で復元力に掛ける倍率。</param>
        /// <param name="grabInfluence">Grab の影響度。1 を超える場合は 1 として扱う。</param>
        /// <param name="dt60">60 fps の 1 フレームを 1 とする経過時間。</param>
        public static float ComputeSaturatedHardness(float hardness, float releaseScale, float grabInfluence, float dt60)
        {
            if (!Finite(hardness) || hardness <= 0 || !Finite(dt60) || dt60 <= 0 ||
                !Finite(releaseScale) || releaseScale < 0 || !Finite(grabInfluence) || grabInfluence < 0) return 0;
            double influence = Math.Min(1f, grabInfluence);
            double scale = (1 - influence) + releaseScale * influence;
            double k = hardness * scale * dt60 * dt60;
            // 1 未満で最大の float。商が 1 に丸められる場合でも、結果を 1 未満に保つ。
            return Math.Min(0.99999994f, (float)(k / (1 + k)));
        }

        private static float PinFactor(float weight, double exponent)
        {
            if (!Finite(weight) || weight <= 0 || !Finite(exponent) || exponent <= 0) return 0;
            if (weight >= 1) return 1;
            return (float)(1 - Math.Pow(1.0 - weight, exponent));
        }

        /// <summary>1/60 秒あたりの重みを、実際のサブステップ時間に応じた 1 回分のピン適用率へ変換する。</summary>
        public static float ComputePinStepFactor(float weight, float dt)
        {
            return PinFactor(weight, 60.0 * dt);
        }

        /// <summary>整定の全ステップを適用した合計が重みと一致する、1 ステップ分のピン適用率を求める。</summary>
        public static float ComputeSettlePinStepFactor(float weight, int steps)
        {
            return steps > 0 ? PinFactor(weight, 1.0 / steps) : 0;
        }

        /// <summary>許容伸び率を、要求値を下回らない範囲で毎秒 3.6 ずつ減らす。</summary>
        public static float DecayStretchExcess(float currentExcess, float requestedExcess, float dt)
        {
            float current = Finite(currentExcess) ? Math.Max(0, currentExcess) : 0;
            if (!Finite(dt) || dt <= 0 || !Finite(requestedExcess)) return current;
            return Math.Max(Math.Max(0, requestedExcess), current - 3.6f * dt);
        }

        /// <summary>縦辺ごとの伸び許容状態。次回の求解へ引き継ぐのは Excess・Request・Recovery だけ。</summary>
        public struct StretchState
        {
            /// <summary>
            /// 自然長に対する超過率。
            /// <c>Excess</c> = 前回の求解後に実測した伸び、<c>Request</c> = 前回必要とした伸び、<c>Recovery</c> = 解放途中として残っている許容伸び。
            /// </summary>
            public float Excess, Request, Recovery;
            /// <summary>今回の上限長（<c>Upper</c>）と、経路へ割り当てた長さ（<c>Allocation</c>）。</summary>
            public float Upper, Allocation;
            private float _ceiling;

            /// <summary>前回から許容を縮める途中であれば、段階的に減衰させた許容伸び率を返す。</summary>
            /// <param name="shortening">今回縮めた伸び率。</param>
            private float Allowed(float requested, float dt, out float shortening)
            {
                shortening = 0f;
                float previous = Math.Max(0f, Math.Max(Request, Recovery));
                if (!(previous > requested + 1e-5f)) return requested;

                // 解消できていない拘束誤差を、到達範囲の拡大や解放時の移動量の根拠にはしない。
                float current = Finite(Excess) ? Math.Min(previous, Math.Max(0f, Excess)) : 0f;
                if (current <= requested) return requested;
                float next = DecayStretchExcess(current, requested, dt);
                shortening = current - next;
                return next;
            }

            /// <summary>今回の上限長を準備する。ターゲットの両パスがこの上限を参照し、どちらも前回の許容分を消費しない。</summary>
            /// <param name="length">自然長。</param>
            /// <param name="budget">要求する最大の許容伸び率。</param>
            public void Prepare(float length, float budget, float dt)
            {
                _ceiling = Allowed(Finite(budget) ? Math.Max(0f, budget) : 0f, dt, out _);
                Upper = length * (1f + _ceiling);
                Allocation = length;
            }

            /// <summary>統合した経路割当を 1 回だけ確定し、許容範囲内で縮めた長さをメートル単位で返す。</summary>
            public float Recover(float length, float dt)
            {
                // 除算結果にも上限を適用する。(length * (1 + budget)) / length は切り上がる場合がある。
                float request = length > 1e-6f ? Math.Min(_ceiling, Math.Max(0f, Allocation / length - 1f)) : 0f;
                float next = Allowed(request, dt, out float shortening);
                Request = request;
                Recovery = next > request ? Math.Min(_ceiling, next) : 0f;
                Allocation = Math.Min(Upper, Math.Max(Allocation, length * (1f + Recovery)));
                return length * shortening;
            }

            /// <summary>自然長の変更をまたいで、以前許容されていた長さと比率を上限として状態を引き継ぐ。</summary>
            public void Rebase(float oldLength, float length, float distance)
            {
                float previous = Math.Max(Request, Recovery);
                this = default;
                if (!(oldLength > 1e-6f && length > 1e-6f && previous > 0f) || !Finite(distance)) return;
                Excess = Math.Max(0f, distance / length - 1f);
                Recovery = Math.Min(previous, Math.Max(0f, oldLength * (1f + previous) / length - 1f));
            }
        }

        /// <summary>縮めた分を自由側の端点へ適用し、その後でピンまたは経路シードへブレンドする際の移動量を求める。</summary>
        /// <param name="parentShift">親から引き継いだ移動量。</param>
        /// <param name="freeOffset">親から見た自由側端点の位置。</param>
        /// <param name="allocation">辺に割り当てた長さ。</param>
        /// <param name="shortening">今回縮めてよい長さ。</param>
        /// <param name="drive">ピンまたはシードの適用率。1 以上なら移動量は 0。</param>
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

        /// <summary>
        /// Grab による補正分を移動量から取り除く。
        /// 完全に配置された点には自由運動の履歴がない。部分補正では、緩和後にも残っている移動だけを取り除けるため、
        /// 静止した点に自由落下分の速度が蓄積しない。
        /// </summary>
        public static Vec3f RemoveGrabDisplacement(Vec3f displacement, Vec3f correction, float drive)
        {
            if (drive >= 1f) return Vec3f.Zero;
            return RemoveContactDisplacement(displacement, correction);
        }

        /// <summary>
        /// ピンまでの経路上に中間点を配置するための初期形状。
        /// 張り切った剛体経路の形状は一意に決まる。全中間点の横方向の勾配が 0 のとき、
        /// 折れ曲がりの初期形状を与えられるのは完全固定のピンだけである。
        /// </summary>
        public struct PathSeed
        {
            /// <summary>経路が張り切っていて直線になるか。</summary>
            public readonly bool Straight;
            /// <summary>中間点へ適用する割合。完全固定なら 1、直線の部分固定ならステップ適用率、それ以外は 0。</summary>
            public readonly float Drive;
            private readonly Vec3f _axis;

            /// <summary>経路の両端と割当長から、形状と適用率を決める。</summary>
            /// <param name="span">経路の始点から終点へのベクトル。</param>
            /// <param name="allocated">経路全体の割当長。</param>
            /// <param name="full">完全固定のピンか。</param>
            /// <param name="stepFactor">部分固定時の 1 ステップ分の適用率。</param>
            public PathSeed(Vec3f span, float allocated, bool full, float stepFactor)
            {
                float d = span.Magnitude;
                Straight = d >= allocated - 1e-6f;
                Drive = full ? 1f : Straight ? stepFactor : 0f;
                _axis = d > 1e-6f ? span / d : Vec3f.Zero;
            }

            /// <summary>始点からの位置が経路の軸上にあるか。</summary>
            public bool IsCollinear(Vec3f offset)
            {
                // 両端が一致する場合は、経路全体が 1 点に潰れているときだけ true になる。
                return (offset - _axis * Vec3f.Dot(offset, _axis)).SqrMagnitude < 1e-8f;
            }

            private static Vec3f Direction(Vec3f previous, Vec3f rest, Vec3f fallback)
            {
                if (previous.SqrMagnitude > 1e-12f) return previous / previous.Magnitude;
                if (rest.SqrMagnitude > 1e-12f) return rest / rest.Magnitude;
                return fallback.SqrMagnitude > 1e-12f ? fallback / fallback.Magnitude : new Vec3f(0, 1, 0);
            }

            /// <summary>
            /// 次の中間点へのオフセットを求める。
            /// 残り経路で終点に届く範囲を保ちながら、以前の向き、次に初期姿勢の向きを優先して曲げる方向を選ぶ。
            /// </summary>
            /// <param name="length">この辺の割当長。</param>
            /// <param name="delta">現在位置から終点へのベクトル。</param>
            /// <param name="previous">以前の辺ベクトル。</param>
            /// <param name="rest">初期姿勢の辺ベクトル。</param>
            /// <param name="remainingMin">残り経路の最短到達距離。</param>
            /// <param name="remainingMax">残り経路の最長到達距離。</param>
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

        /// <summary>ピンからアンカーまでの経路長を 1 回だけ累積する。default(ReachPath) から始める。</summary>
        public struct ReachPath
        {
            /// <summary>自然長の合計・上限長の合計・各辺の「自然長 + 上限長」の最大値。</summary>
            internal double Rest, Upper, MaxPair;

            /// <summary>辺を 1 本追加する。自然長が 0 以下または非有限の辺は無視する。</summary>
            public void AddEdge(float length, float upper)
            {
                if (!Finite(length) || length <= 0) return;
                double u = Finite(upper) ? Math.Max(upper, length) : length;
                Rest += length;
                Upper += u;
                MaxPair = Math.Max(MaxPair, length + u);
            }
        }

        /// <summary>
        /// 経路の到達可能範囲と伸びの配分。
        /// 同じ辺を対象とする 2 回目の走査で Allocate を使う。縦曲げ（BV）では、またいだ辺だけを合計する。
        /// </summary>
        public struct ReachInterval
        {
            /// <summary>最短到達距離・最長到達距離・その範囲へ収めた目標距離。</summary>
            public float Min, Max, Distance;
            /// <summary>自然長から上限長までの伸びを使う割合（0..1）。</summary>
            internal double Fraction;

            /// <summary>必要な伸びの割合に応じて、辺 1 本の割当長を返す。</summary>
            public float Allocate(float length, float upper)
            {
                if (!Finite(length) || length <= 0) return 0;
                return !Finite(upper) || upper <= length ? length : (float)(length + ((double)upper - length) * Fraction);
            }

            /// <summary>縦方向の割当長が伸びた比率に合わせて、曲げ拘束の弦長を補正する。</summary>
            public static float CorrectBending(float chord, float restPath, float allocatedPath)
            {
                if (!(restPath > 0) || !(allocatedPath > restPath)) return chord;
                float scaled = (float)((double)chord * allocatedPath / restPath);
                return Finite(scaled) ? scaled : chord;
            }
        }

        /// <summary>経路の到達可能範囲と伸びの配分を求める。部分固定のピンでは、補間済みの端点までの距離を渡す。</summary>
        /// <param name="rigid">辺を縮まないものとして最短到達距離を考慮するか。</param>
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

        /// <summary>
        /// 拘束の種別。
        /// <c>StructuralVertical</c> = 縦、<c>StructuralHorizontal</c> = 横、<c>Shear</c> = せん断、
        /// <c>BendingVertical</c> = 縦曲げ、<c>BendingHorizontal</c> = 横曲げ。
        /// </summary>
        public enum Kind { StructuralVertical, StructuralHorizontal, Shear, BendingVertical, BendingHorizontal }

        /// <summary>
        /// 拘束を求解対象へ含めるかを判定する。
        /// <paramref name="collide"/> には種別自身の衝突設定を渡す。横拘束以外では <paramref name="tension"/> を単一の剛性として使う。
        /// </summary>
        /// <param name="distance">距離拘束として解くか。</param>
        /// <param name="edgeCollision">辺の接触判定を行うか。</param>
        /// <returns>求解対象へ含めるなら true。有効な横拘束は、剛性が 0 でも含める。</returns>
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

        /// <summary>2 点を結ぶ無向辺。小さい番号を A、大きい番号を B に正規化する。</summary>
        public struct Edge
        {
            /// <summary>両端のポイント番号（A &lt;= B）。</summary>
            public readonly int A, B;

            /// <summary>端点の順序を正規化して生成する。</summary>
            public Edge(int a, int b)
            {
                A = Math.Min(a, b);
                B = Math.Max(a, b);
            }

            /// <summary>種別と両端が同じ重複辺か。</summary>
            public bool IsDuplicate(Kind kind, Edge other, Kind otherKind)
            {
                return kind == otherKind && A == other.A && B == other.B;
            }
        }

        /// <summary>
        /// 横方向の隣接関係を CSR 形式で構築し、有効な辺の数 E を返す。隣接要素は元の辺順を保つ。
        /// 範囲外・自己ループ・固定点を含む辺・重複辺は除外する。
        /// <paramref name="fixedPoints"/> は N 個、<paramref name="adjStart"/> は N+1 個、作業用の <paramref name="next"/> は edgeCount 個を用意する。
        /// 最初に <paramref name="adjIdx"/> へ null を渡して必要数を調べ、次に max(1, 2E) 個の配列を渡す。
        /// </summary>
        public static int BuildHorizontalCsr(int n, bool[] fixedPoints, Edge[] edges, int edgeCount,
            int[] next, int[] adjStart, int[] adjIdx)
        {
            // adjStart を、小さい方の端点をキーとするバケットの先頭として使う。-2 は除外した行を表す。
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

            // 各行の末尾から逆順に格納し、最後に開始位置を正しい場所へずらす。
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

        /// <summary>Grab 影響の伝播元となるピン。</summary>
        public struct Pin
        {
            /// <summary>ポイント番号（無効なら負値）と Grab スロット番号。</summary>
            public int Point, Slot;
            /// <summary>ピンの重みと、解放時の復元力倍率。</summary>
            public float Weight, ReleaseScale;
        }

        /// <summary>ポイントごとの Grab 影響状態。</summary>
        public struct GrabState
        {
            /// <summary>影響度・採用したピンの復元力倍率・ピン自身の重み・根までの経路上の最大ピン重み。</summary>
            public float Influence, ReleaseScale, PinWeight, ChainWeight;
            /// <summary>最も強く影響したピンのスロット番号（影響なしは -1）。</summary>
            public int Owner;
            // 以下はピンごとの作業値。複数のピン間で統合するのは、上の 5 フィールドだけ。
            /// <summary>伝播元からの横方向のホップ数（未到達は -1）。</summary>
            public int Distance;
            /// <summary>根方向へ伝える影響度と、末端方向へ伝える影響度。</summary>
            public float Up, Down;
        }

        /// <summary>
        /// Grab 影響の伝播に使うバッファへのアクセス。
        /// ジョブバッファを包む構造体で実装する（制約付き呼び出しによりボックス化を避ける）。
        /// ポイントは DFS 順で、親番号は子より小さく、固定根の親は負値とする。
        /// 状態とキューは N 個ずつ用意し、競合を勝ち抜いた有効なピンだけを渡す。
        /// </summary>
        public interface IGrabBuffers
        {
            /// <summary>親のポイント番号を返す（固定根は負値）。</summary>
            int Parent(int i);
            /// <summary>所属チェーンの根番号を返す。</summary>
            int RootId(int i);
            /// <summary>CSR 隣接リストの開始位置を返す。</summary>
            int Start(int i);
            /// <summary>CSR 隣接リストの指定位置にあるポイント番号を返す。</summary>
            int Neighbor(int j);
            /// <summary>指定スロットのピンを返す。</summary>
            Pin GetPin(int i);
            /// <summary>ポイントの Grab 影響状態。</summary>
            GrabState this[int i] { get; set; }
            /// <summary>探索キューの指定位置へポイント番号を書き込む。</summary>
            void Enqueue(int index, int point);
            /// <summary>探索キューの指定位置にあるポイント番号を返す。</summary>
            int Queued(int index);
        }

        /// <summary>
        /// 各ピンの影響を、CSR 隣接関係で横方向へ、親子関係で縦方向へ伝播する。
        /// 横方向は最大 3 ホップまで 0.65 / 0.30 / 0.12 に減衰し、根方向は減衰なし、末端方向は 1 段ごとに 0.65 倍になる。
        /// 各点には最も強い影響を採用し、同値なら復元力倍率、次にスロット番号の小さい方を選ぶ。
        /// </summary>
        /// <param name="rootCount">チェーン根の本数（ループ時の番号差の計算に使う）。</param>
        /// <param name="hops">横方向の最大ホップ数（上限 3）。</param>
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
                // 親番号が必ず減少するため、この走査も最大 N 回で終わる。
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

                // 末端方向への伝播は横方向のシードだけから始め、Up を兄弟へ流さない。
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
