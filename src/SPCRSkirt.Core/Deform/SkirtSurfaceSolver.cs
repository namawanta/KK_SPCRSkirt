using System;
using System.Collections.Generic;

namespace SPCRSkirt.Deform
{
    /// <summary>Unity に依存しない 3 次元ベクトル（<c>float</c> 3 成分）。</summary>
    public struct Vec3f
    {
        /// <summary>X 成分。</summary>
        public float X;
        /// <summary>Y 成分。</summary>
        public float Y;
        /// <summary>Z 成分。</summary>
        public float Z;

        /// <summary>3 成分を指定して生成する。</summary>
        public Vec3f(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        /// <summary>零ベクトル。</summary>
        public static Vec3f Zero { get { return new Vec3f(0f, 0f, 0f); } }

        /// <summary>長さの 2 乗。</summary>
        public float SqrMagnitude { get { return X * X + Y * Y + Z * Z; } }

        /// <summary>長さ。</summary>
        public float Magnitude { get { return (float)Math.Sqrt(SqrMagnitude); } }

        /// <summary>内積。</summary>
        public static float Dot(Vec3f a, Vec3f b)
        {
            return a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        }

        /// <summary>外積 <c>a × b</c>。</summary>
        public static Vec3f Cross(Vec3f a, Vec3f b)
        {
            return new Vec3f(
                a.Y * b.Z - a.Z * b.Y,
                a.Z * b.X - a.X * b.Z,
                a.X * b.Y - a.Y * b.X);
        }

        /// <summary>成分ごとの和。</summary>
        public static Vec3f operator +(Vec3f a, Vec3f b)
        {
            return new Vec3f(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        }

        /// <summary>成分ごとの差。</summary>
        public static Vec3f operator -(Vec3f a, Vec3f b)
        {
            return new Vec3f(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        }

        /// <summary>符号を反転したベクトル。</summary>
        public static Vec3f operator -(Vec3f a)
        {
            return new Vec3f(-a.X, -a.Y, -a.Z);
        }

        /// <summary>スカラー倍。</summary>
        public static Vec3f operator *(Vec3f a, float s)
        {
            return new Vec3f(a.X * s, a.Y * s, a.Z * s);
        }

        /// <summary>スカラー倍（左から掛ける形）。</summary>
        public static Vec3f operator *(float s, Vec3f a)
        {
            return new Vec3f(a.X * s, a.Y * s, a.Z * s);
        }

        /// <summary>スカラー除算。0 除算の検査は行わない。</summary>
        public static Vec3f operator /(Vec3f a, float s)
        {
            return new Vec3f(a.X / s, a.Y / s, a.Z / s);
        }
    }

    /// <summary>
    /// 第 2 層（L2）メッシュ変形の純 C# 計算ロジック。
    /// sdRoundCone による押し出し、隣接グラフと平滑化、逆スキニング、法線・接線の補正、BlendShape フレームの補間、裏地ペアの検出などをまとめる。
    /// </summary>
    public static class SkirtSurfaceSolver
    {
        /// <summary>悪条件の逆スキニングで使う Tikhonov 正則化係数 λ。</summary>
        public const float TikhonovLambda = 0.05f;

        private const float MinAxisNorm = 0.05f;
        private const float ConeEpsilon = 1e-8f;
        private const float AxisEpsilon = 1e-16f;
        private const float DegenerateEpsilon = 1e-12f;

        /// <summary>全成分が有限値（NaN / Infinity でない）か。</summary>
        public static bool IsFinite(Vec3f v)
        {
            return !float.IsNaN(v.X) && !float.IsInfinity(v.X)
                && !float.IsNaN(v.Y) && !float.IsInfinity(v.Y)
                && !float.IsNaN(v.Z) && !float.IsInfinity(v.Z);
        }

        private static float Dot(Vec3f a, Vec3f b)
        {
            return Vec3f.Dot(a, b);
        }

        private static Vec3f Cross(Vec3f a, Vec3f b)
        {
            return Vec3f.Cross(a, b);
        }

        /// <summary>正規化する。長さがほぼ 0 の場合は零ベクトルを返す。</summary>
        public static Vec3f Normalize(Vec3f v)
        {
            float len = v.Magnitude;
            if (len <= ConeEpsilon) return Vec3f.Zero;
            return v / len;
        }

        /// <summary><paramref name="v"/> に直交する単位ベクトルを 1 つ返す。</summary>
        public static Vec3f OrthogonalUnit(Vec3f v)
        {
            Vec3f helper = Math.Abs(v.X) < 0.9f ? new Vec3f(1f, 0f, 0f) : new Vec3f(0f, 1f, 0f);
            Vec3f u = Cross(v, helper);
            return Normalize(u);
        }

        /// <summary>点 <paramref name="p"/> から丸み付き円錐（sdRoundCone）表面までの符号付き距離を返す。内側は負。</summary>
        public static float SdRoundCone(Vec3f p, Vec3f a, Vec3f b, float r1, float r2)
        {
            float distance;
            Vec3f normal;
            Vec3f closest;
            SdRoundCone(p, a, b, r1, r2, out distance, out normal, out closest);
            return distance;
        }

        /// <summary>
        /// 点 <paramref name="p"/> と丸み付き円錐（sdRoundCone）の符号付き距離・外向き法線・軸上の基準点を求める。
        /// 両端がほぼ一致する場合や、一方の球が他方を包含する場合は、単一の球として扱う。
        /// </summary>
        /// <param name="p">判定する点。</param>
        /// <param name="a">始点側の球の中心。</param>
        /// <param name="b">終点側の球の中心。</param>
        /// <param name="r1">始点側の半径。</param>
        /// <param name="r2">終点側の半径。</param>
        /// <param name="distance">符号付き距離（内側は負）。</param>
        /// <param name="normal">外向きの単位法線。</param>
        /// <param name="closest">軸上の基準点。端の球の領域では球の中心、側面の領域では軸への射影点となり、表面上の点ではない。</param>
        public static void SdRoundCone(
            Vec3f p,
            Vec3f a,
            Vec3f b,
            float r1,
            float r2,
            out float distance,
            out Vec3f normal,
            out Vec3f closest)
        {
            Vec3f ba = b - a;
            float l2 = ba.SqrMagnitude;

            if (l2 <= ConeEpsilon)
            {
                closest = a;
                OutwardFromPoint(p, a, Math.Max(r1, r2), out distance, out normal);
                return;
            }

            float rr = r1 - r2;
            float a2 = l2 - rr * rr;
            if (a2 <= ConeEpsilon)
            {
                if (r1 >= r2)
                {
                    closest = a;
                    OutwardFromPoint(p, a, r1, out distance, out normal);
                }
                else
                {
                    closest = b;
                    OutwardFromPoint(p, b, r2, out distance, out normal);
                }
                return;
            }

            float il2 = 1f / l2;
            Vec3f pa = p - a;
            float y = Dot(pa, ba);
            float z = y - l2;
            Vec3f xVec = pa * l2 - ba * y;
            float x2 = xVec.SqrMagnitude;
            float y2 = y * y * l2;
            float z2 = z * z * l2;

            float signRr = rr >= 0f ? 1f : -1f;
            float signZ = z >= 0f ? 1f : -1f;
            float signY = y >= 0f ? 1f : -1f;
            float k = signRr * rr * rr * x2;

            if (signZ * a2 * z2 > k)
            {
                distance = (float)Math.Sqrt(x2 + z2) * il2 - r2;
                closest = b;
                OutwardFromPoint(p, b, 0f, out _, out normal);
                return;
            }

            if (signY * a2 * y2 < k)
            {
                distance = (float)Math.Sqrt(x2 + y2) * il2 - r1;
                closest = a;
                OutwardFromPoint(p, a, 0f, out _, out normal);
                return;
            }

            float lLen = (float)Math.Sqrt(l2);
            float aLen = (float)Math.Sqrt(a2);
            distance = (float)Math.Sqrt(x2 * a2 * il2) * il2 + y * rr * il2 - r1;
            closest = a + ba * (y * il2);

            Vec3f vHat = ba / lLen;
            Vec3f uHat = x2 <= AxisEpsilon ? OrthogonalUnit(vHat) : xVec / (float)Math.Sqrt(x2);
            Vec3f n = uHat * (aLen / lLen) + vHat * (rr / lLen);
            float nLen = n.Magnitude;
            normal = nLen > DegenerateEpsilon ? n / nLen : vHat;
        }

        /// <summary>球の中心から外向きの法線と、球面までの符号付き距離を求める。点が中心とほぼ一致する場合の法線は +Y とする。</summary>
        private static void OutwardFromPoint(Vec3f p, Vec3f center, float radius, out float distance, out Vec3f normal)
        {
            Vec3f d = p - center;
            float len = d.Magnitude;
            distance = len - radius;
            normal = len > ConeEpsilon ? d / len : new Vec3f(0f, 1f, 0f);
        }

        /// <summary>
        /// コライダー表面から <paramref name="margin"/> だけ離れるように、コライダーの外向き法線方向へ押し出す変位を求める。
        /// 押し出し量は <paramref name="maxOffset"/> で制限した後に <paramref name="softWeight"/> を掛ける。接触していない場合は零ベクトル。
        /// </summary>
        public static Vec3f ComputeSurfacePush(
            Vec3f p,
            Vec3f head,
            Vec3f tail,
            float radiusHead,
            float radiusTail,
            float margin,
            float softWeight,
            float maxOffset)
        {
            if (softWeight <= 0f) return Vec3f.Zero;

            float distance;
            Vec3f normal;
            Vec3f closest;
            SdRoundCone(p, head, tail, radiusHead, radiusTail, out distance, out normal, out closest);

            if (distance >= margin) return Vec3f.Zero;

            float push = margin - distance;
            if (push > maxOffset) push = maxOffset;
            push *= softWeight;
            if (push <= 0f) return Vec3f.Zero;
            return normal * push;
        }

        /// <summary>
        /// 布の外側にあるコライダーだけを対象に、布の外向き法線と逆の方向（内側）へへこませる変位を求める。
        /// 押し出し量の制限と重みの扱いは <see cref="ComputeSurfacePush"/> と同じ。
        /// </summary>
        public static Vec3f ComputeOneSidedPush(
            Vec3f p,
            Vec3f outwardNormal,
            Vec3f head,
            Vec3f tail,
            float radiusHead,
            float radiusTail,
            float margin,
            float softWeight,
            float maxOffset)
        {
            if (softWeight <= 0f) return Vec3f.Zero;

            float distance;
            Vec3f normal;
            Vec3f closest;
            SdRoundCone(p, head, tail, radiusHead, radiusTail, out distance, out normal, out closest);

            if (distance >= margin) return Vec3f.Zero;

            // 外側からのへこみだけを許可する。手や前腕が布の面を通り抜けている場合
            // （法線が外を向く場合）は、布を反対側まで引きずらない。引きずると、
            // 腕が内側にあるときにゆったりしたドレスが膨らんでしまう。
            if (Dot(normal, outwardNormal) >= 0f) return Vec3f.Zero;

            float push = margin - distance;
            if (push > maxOffset) push = maxOffset;
            push *= softWeight;
            if (push <= 0f) return Vec3f.Zero;
            return -outwardNormal * push;
        }

        /// <summary>
        /// 同位置の頂点群から、法線が最も外を向く代表頂点を選ぶ。
        /// <paramref name="bindCentroid"/> から頂点へ向かうベクトルと法線の内積が最大の頂点を返す。入力が無効または空なら -1。
        /// </summary>
        public static int SelectOutwardRepresentative(
            Vec3f[] positions, Vec3f[] normals, int[] indices, Vec3f bindCentroid)
        {
            if (positions == null || normals == null || indices == null || indices.Length == 0)
                return -1;

            int best = indices[0];
            float bestScore = Dot(normals[best], positions[best] - bindCentroid);
            for (int i = 1; i < indices.Length; i++)
            {
                int v = indices[i];
                float score = Dot(normals[v], positions[v] - bindCentroid);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = v;
                }
            }
            return best;
        }

        /// <summary>非接触時の変位として、平滑化後の値と減衰後の値のうち長い方を返す。</summary>
        public static Vec3f ResolveUncontactedDelta(Vec3f smoothed, Vec3f decayed)
        {
            return decayed.SqrMagnitude > smoothed.SqrMagnitude ? decayed : smoothed;
        }

        /// <summary>
        /// 三角形メッシュから、頂点グループ間の隣接リストと余接（cotangent）重みを CSR 形式で構築する。
        /// 負の余接は 0 に切り上げ、重みはグループごとに合計 1 へ正規化する。合計がほぼ 0 の行は均等重みにする。
        /// </summary>
        /// <param name="positions">頂点位置。</param>
        /// <param name="triangles">三角形の頂点番号。</param>
        /// <param name="groupOfVertex">頂点番号からグループ番号への対応表。</param>
        /// <param name="groupCount">グループ数。</param>
        /// <param name="adjStart">各グループの隣接リスト開始位置（長さは <c>groupCount + 1</c>）。</param>
        /// <param name="adj">隣接グループ番号。</param>
        /// <param name="adjWeight">隣接ごとの正規化済み重み。</param>
        public static void BuildCotangentAdjacency(
            Vec3f[] positions,
            int[] triangles,
            int[] groupOfVertex,
            int groupCount,
            out int[] adjStart,
            out int[] adj,
            out float[] adjWeight)
        {
            if (positions == null || triangles == null || groupOfVertex == null || groupCount <= 0)
            {
                adjStart = new int[1];
                adj = new int[0];
                adjWeight = new float[0];
                return;
            }

            var accumulated = new Dictionary<long, float>();

            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                int i = triangles[t];
                int j = triangles[t + 1];
                int k = triangles[t + 2];
                if (!IsValidVertex(i, positions) || !IsValidVertex(j, positions) || !IsValidVertex(k, positions))
                    continue;

                AddEdge(accumulated, groupOfVertex, groupCount, i, j, 0.5f * CotAngle(positions[i], positions[j], positions[k]));
                AddEdge(accumulated, groupOfVertex, groupCount, j, k, 0.5f * CotAngle(positions[j], positions[k], positions[i]));
                AddEdge(accumulated, groupOfVertex, groupCount, k, i, 0.5f * CotAngle(positions[k], positions[i], positions[j]));
            }

            adjStart = new int[groupCount + 1];
            foreach (var pair in accumulated)
            {
                int gi = (int)(pair.Key / groupCount);
                int gj = (int)(pair.Key % groupCount);
                adjStart[gi + 1]++;
                adjStart[gj + 1]++;
            }

            for (int g = 0; g < groupCount; g++)
            {
                adjStart[g + 1] += adjStart[g];
            }

            adj = new int[adjStart[groupCount]];
            adjWeight = new float[adjStart[groupCount]];
            var cursor = new int[groupCount];
            for (int g = 0; g < groupCount; g++)
            {
                cursor[g] = adjStart[g];
            }

            foreach (var pair in accumulated)
            {
                int gi = (int)(pair.Key / groupCount);
                int gj = (int)(pair.Key % groupCount);
                float w = pair.Value;
                adj[cursor[gi]] = gj;
                adjWeight[cursor[gi]] = w;
                cursor[gi]++;
                adj[cursor[gj]] = gi;
                adjWeight[cursor[gj]] = w;
                cursor[gj]++;
            }

            for (int g = 0; g < groupCount; g++)
            {
                int start = adjStart[g];
                int end = adjStart[g + 1];
                int degree = end - start;
                if (degree <= 0) continue;

                float rowSum = 0f;
                for (int e = start; e < end; e++)
                {
                    rowSum += adjWeight[e];
                }

                if (rowSum <= DegenerateEpsilon)
                {
                    float uniform = 1f / degree;
                    for (int e = start; e < end; e++)
                    {
                        adjWeight[e] = uniform;
                    }
                }
                else
                {
                    float inverse = 1f / rowSum;
                    for (int e = start; e < end; e++)
                    {
                        adjWeight[e] *= inverse;
                    }
                }
            }
        }

        /// <summary>2 頂点が属するグループ間の辺へ重みを加算する。同一グループや範囲外のグループは無視する。</summary>
        private static void AddEdge(
            Dictionary<long, float> accumulated,
            int[] groupOfVertex,
            int groupCount,
            int vertexA,
            int vertexB,
            float weight)
        {
            if (weight < 0f) weight = 0f;

            int ga = groupOfVertex[vertexA];
            int gb = groupOfVertex[vertexB];
            if (ga == gb) return;
            if (ga < 0 || gb < 0 || ga >= groupCount || gb >= groupCount) return;

            int lo = ga < gb ? ga : gb;
            int hi = ga < gb ? gb : ga;
            long key = (long)lo * groupCount + hi;

            float existing;
            if (accumulated.TryGetValue(key, out existing))
            {
                accumulated[key] = existing + weight;
            }
            else
            {
                accumulated[key] = weight;
            }
        }

        private static bool IsValidVertex(int index, Vec3f[] positions)
        {
            return index >= 0 && index < positions.Length;
        }

        /// <summary>頂点 <paramref name="apex"/> の角の余接を求める。負値と縮退三角形は 0 とする。</summary>
        private static float CotAngle(Vec3f a, Vec3f b, Vec3f apex)
        {
            Vec3f u = a - apex;
            Vec3f v = b - apex;
            float crossLen = Cross(u, v).Magnitude;
            if (crossLen <= DegenerateEpsilon) return 0f;
            float cot = Dot(u, v) / crossLen;
            return cot > 0f ? cot : 0f;
        }

        /// <summary>
        /// 隣接グループの加重平均で変位を 1 回平滑化する（Jacobi 方式）。
        /// 可動グループだけを更新し、固定グループの変位は平均の入力としてのみ使う。<paramref name="strength"/> は 0..1 に制限する。
        /// </summary>
        public static void SmoothDisplacements(
            Vec3f[] displacement,
            bool[] isMovableGroup,
            int[] adjStart,
            int[] adj,
            float[] adjWeight,
            int groupCount,
            float strength,
            Vec3f[] scratch)
        {
            if (displacement == null || isMovableGroup == null || adjStart == null || adj == null || adjWeight == null || scratch == null)
                return;
            if (groupCount <= 0) return;

            float s = strength;
            if (s < 0f) s = 0f;
            else if (s > 1f) s = 1f;

            for (int g = 0; g < groupCount; g++)
            {
                scratch[g] = displacement[g];
            }

            for (int g = 0; g < groupCount; g++)
            {
                if (!isMovableGroup[g]) continue;

                int start = adjStart[g];
                int end = adjStart[g + 1];
                if (end <= start) continue;

                Vec3f average = Vec3f.Zero;
                for (int e = start; e < end; e++)
                {
                    average += displacement[adj[e]] * adjWeight[e];
                }

                scratch[g] = displacement[g] * (1f - s) + average * s;
            }

            for (int g = 0; g < groupCount; g++)
            {
                if (isMovableGroup[g])
                {
                    displacement[g] = scratch[g];
                }
            }
        }

        /// <summary>ワールド変位を、スキニング行列の 3 軸で表したローカル変位へ逆変換する。</summary>
        public static Vec3f InverseSkin(Vec3f axisX, Vec3f axisY, Vec3f axisZ, Vec3f worldDelta)
        {
            bool usedFallback;
            return InverseSkin(axisX, axisY, axisZ, worldDelta, out usedFallback);
        }

        /// <summary>
        /// ワールド変位を、スキニング行列の 3 軸で表したローカル変位へ逆変換する。
        /// 通常は Cramer の公式で解き、軸が極端に短い・ほぼ縮退している・結果が過大または非有限の場合は Tikhonov 正則化へ切り替える。
        /// </summary>
        /// <param name="usedFallback">Tikhonov 正則化を使用した場合は true。</param>
        public static Vec3f InverseSkin(
            Vec3f axisX,
            Vec3f axisY,
            Vec3f axisZ,
            Vec3f worldDelta,
            out bool usedFallback)
        {
            double det = Determinant(axisX, axisY, axisZ);
            double nx = axisX.Magnitude;
            double ny = axisY.Magnitude;
            double nz = axisZ.Magnitude;
            double normProduct = nx * nx * ny * ny * nz * nz;

            Vec3f local = SolveCramer(axisX, axisY, axisZ, worldDelta, det);

            bool illConditioned =
                nx < MinAxisNorm || ny < MinAxisNorm || nz < MinAxisNorm ||
                det * det < (double)DegenerateEpsilon * normProduct ||
                !IsFinite(local) ||
                local.Magnitude > 5f * worldDelta.Magnitude;

            if (illConditioned)
            {
                local = SolveTikhonov(axisX, axisY, axisZ, worldDelta, TikhonovLambda);
                usedFallback = true;
            }
            else
            {
                usedFallback = false;
            }

            return IsFinite(local) ? local : Vec3f.Zero;
        }

        /// <summary>Cramer の公式で 3 元連立方程式を解く。行列式がほぼ 0 の場合は零ベクトルを返す。</summary>
        private static Vec3f SolveCramer(Vec3f axisX, Vec3f axisY, Vec3f axisZ, Vec3f worldDelta, double det)
        {
            if (Math.Abs(det) < 1e-30) return Vec3f.Zero;

            double dx = Determinant(worldDelta, axisY, axisZ);
            double dy = Determinant(axisX, worldDelta, axisZ);
            double dz = Determinant(axisX, axisY, worldDelta);
            return new Vec3f((float)(dx / det), (float)(dy / det), (float)(dz / det));
        }

        /// <summary>正規方程式 <c>(AᵀA + λ²I)x = Aᵀb</c> を解き、縮退した軸でも発散しない近似解を求める。</summary>
        private static Vec3f SolveTikhonov(Vec3f axisX, Vec3f axisY, Vec3f axisZ, Vec3f worldDelta, float lambda)
        {
            double l2 = (double)lambda * lambda;
            double a00 = Dot(axisX, axisX) + l2;
            double a01 = Dot(axisX, axisY);
            double a02 = Dot(axisX, axisZ);
            double a11 = Dot(axisY, axisY) + l2;
            double a12 = Dot(axisY, axisZ);
            double a22 = Dot(axisZ, axisZ) + l2;

            double b0 = Dot(axisX, worldDelta);
            double b1 = Dot(axisY, worldDelta);
            double b2 = Dot(axisZ, worldDelta);

            double det = Determinant3x3(a00, a01, a02, a01, a11, a12, a02, a12, a22);
            if (Math.Abs(det) < 1e-30) return Vec3f.Zero;

            double dx = Determinant3x3(b0, a01, a02, b1, a11, a12, b2, a12, a22);
            double dy = Determinant3x3(a00, b0, a02, a01, b1, a12, a02, b2, a22);
            double dz = Determinant3x3(a00, a01, b0, a01, a11, b1, a02, a12, b2);
            return new Vec3f((float)(dx / det), (float)(dy / det), (float)(dz / det));
        }

        private static double Determinant3x3(
            double a00, double a01, double a02,
            double a10, double a11, double a12,
            double a20, double a21, double a22)
        {
            return a00 * (a11 * a22 - a12 * a21)
                 - a01 * (a10 * a22 - a12 * a20)
                 + a02 * (a10 * a21 - a11 * a20);
        }

        private static double Determinant(Vec3f a, Vec3f b, Vec3f c)
        {
            return (double)a.X * ((double)b.Y * c.Z - (double)b.Z * c.Y)
                 - (double)a.Y * ((double)b.X * c.Z - (double)b.Z * c.X)
                 + (double)a.Z * ((double)b.X * c.Y - (double)b.Y * c.X);
        }

        /// <summary>
        /// <paramref name="from"/> を <paramref name="to"/> へ向ける最小回転を <paramref name="v"/> に適用する（Rodrigues の回転公式）。
        /// ほぼ同方向の場合や、どちらかの長さがほぼ 0 の場合はそのまま返す。ほぼ逆方向の場合は直交軸まわりに 180 度回転する。
        /// </summary>
        public static Vec3f RotateFromTo(Vec3f v, Vec3f from, Vec3f to)
        {
            float fromLen = from.Magnitude;
            float toLen = to.Magnitude;
            if (fromLen <= ConeEpsilon || toLen <= ConeEpsilon) return v;

            Vec3f f = from / fromLen;
            Vec3f t = to / toLen;
            float cosTheta = Dot(f, t);
            Vec3f axis = Cross(f, t);
            float sin2 = axis.SqrMagnitude;

            if (sin2 <= DegenerateEpsilon)
            {
                if (cosTheta > 0f) return v;

                Vec3f perpendicular = OrthogonalUnit(f);
                return perpendicular * (2f * Dot(perpendicular, v)) - v;
            }

            float sinTheta = (float)Math.Sqrt(sin2);
            Vec3f k = axis / sinTheta;
            return v * cosTheta
                 + Cross(k, v) * sinTheta
                 + k * (Dot(k, v) * (1f - cosTheta));
        }

        /// <summary>接線を法線に直交させて正規化する。法線または射影後の接線の長さがほぼ 0 の場合は、元の接線を返す。</summary>
        public static Vec3f OrthonormalizeTangent(Vec3f normal, Vec3f tangent)
        {
            float normalLen = normal.Magnitude;
            if (normalLen <= ConeEpsilon) return tangent;

            Vec3f n = normal / normalLen;
            Vec3f projected = tangent - n * Dot(n, tangent);
            float projectedLen = projected.Magnitude;
            if (projectedLen <= ConeEpsilon) return tangent;
            return projected / projectedLen;
        }

        /// <summary>接線を法線に直交させて正規化し、従法線の向きを表す <paramref name="w"/> はそのまま引き継ぐ。</summary>
        public static void OrthonormalizeTangent(
            Vec3f normal,
            Vec3f tangent,
            float w,
            out Vec3f tangentOut,
            out float wOut)
        {
            tangentOut = OrthonormalizeTangent(normal, tangent);
            wOut = w;
        }

        /// <summary><paramref name="source"/> を <paramref name="scale"/> 倍して <paramref name="accumulator"/> へ加算する。要素数は両配列の長さに制限する。</summary>
        public static void AccumulateScaled(Vec3f[] source, float scale, Vec3f[] accumulator, int count)
        {
            if (source == null || accumulator == null || scale == 0f) return;
            if (count > source.Length) count = source.Length;
            if (count > accumulator.Length) count = accumulator.Length;

            for (int i = 0; i < count; i++)
            {
                accumulator[i] = accumulator[i] + source[i] * scale;
            }
        }

        /// <summary>本プラグインが生成した Weight Cleanup または表面変形の複製メッシュ名か。外部デフォーマの目印を含む名前は除く。</summary>
        public static bool IsOwnPluginMeshName(string meshName)
        {
            if (string.IsNullOrEmpty(meshName) || IsExternalDeformerMeshName(meshName)) return false;
            return meshName.IndexOf("[SPCRWeightClean]", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   meshName.IndexOf("[SPCRSurfaceDeform]", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>外部デフォーマが生成したメッシュ名か（既知の目印文字列を含むかで判定する）。</summary>
        public static bool IsExternalDeformerMeshName(string meshName)
        {
            if (string.IsNullOrEmpty(meshName)) return false;
            return meshName.IndexOf("[soft body", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   meshName.IndexOf("[C2 external", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// 変形処理で使う経過時間（秒）を求める。
        /// 固定フレームレート録画中（<paramref name="captureFramerate"/> が正）はその逆数、それ以外は 0.001..0.05 秒に制限した <paramref name="dt"/> を返す。
        /// </summary>
        public static float ResolveEffectiveDt(int captureFramerate, float dt)
        {
            if (captureFramerate > 0)
            {
                int rate = captureFramerate < 1 ? 1 : captureFramerate;
                return 1f / rate;
            }

            if (dt < 0.001f) return 0.001f;
            if (dt > 0.05f) return 0.05f;
            return dt;
        }

        /// <summary>
        /// 残留変位の減衰率を 0..1 に収める。経過時間が 0 以下なら減衰させず、
        /// 速さや時間が非有限で率を求められない場合は、残留変位を残さないよう 0 とする。
        /// </summary>
        /// <param name="decay">指数減衰の計算結果。</param>
        /// <param name="seconds">減衰に使った経過時間（秒）。</param>
        public static float SanitizeDecay(float decay, float seconds)
        {
            if (seconds <= 0f) return 1f;
            if (float.IsNaN(decay)) return 0f;
            return decay > 1f ? 1f : decay;
        }

        /// <summary>
        /// BlendShape の重みを挟む 2 フレームと補間率を求める。
        /// 重み 0 の無変形状態を仮想フレーム（番号 -1）として扱い、範囲外の重みは端の 2 フレームから外挿する。
        /// </summary>
        /// <param name="frameWeights">各フレームの重み。</param>
        /// <param name="frameCount">有効なフレーム数。</param>
        /// <param name="weight">評価する重み。</param>
        /// <param name="lower">重みが小さい側のフレーム番号（-1 は無変形状態）。</param>
        /// <param name="upper">重みが大きい側のフレーム番号（-1 は無変形状態）。</param>
        /// <param name="mix"><paramref name="lower"/> から <paramref name="upper"/> への補間率。外挿時は 0..1 の範囲外になる。</param>
        /// <returns>適用すべき変形がある場合は true。無変形状態と一致する場合や、入力が無効な場合は false。</returns>
        public static bool ResolveBlendFrame(
            float[] frameWeights,
            int frameCount,
            float weight,
            out int lower,
            out int upper,
            out float mix)
        {
            lower = -1;
            upper = -1;
            mix = 0f;
            if (frameWeights == null || frameCount <= 0) return false;
            if (frameWeights.Length < frameCount) return false;
            if (float.IsNaN(weight) || float.IsInfinity(weight)) return false;

            bool hasLow = false;
            bool hasHigh = false;
            float lowWeight = 0f;
            float highWeight = 0f;

            for (int f = -1; f < frameCount; f++)
            {
                float frameWeight = f < 0 ? 0f : frameWeights[f];
                if (float.IsNaN(frameWeight) || float.IsInfinity(frameWeight)) continue;
                if (frameWeight <= weight && (!hasLow || frameWeight > lowWeight))
                {
                    lower = f;
                    lowWeight = frameWeight;
                    hasLow = true;
                }
                if (frameWeight >= weight && (!hasHigh || frameWeight < highWeight))
                {
                    upper = f;
                    highWeight = frameWeight;
                    hasHigh = true;
                }
            }

            if (hasLow && hasHigh && lowWeight == highWeight)
            {
                upper = lower;
                return lower >= 0;
            }

            if (!hasLow || !hasHigh)
            {
                float endWeight = hasLow ? lowWeight : highWeight;
                int endpoint = hasLow ? lower : upper;
                bool second = false;
                float adjacent = hasLow ? float.NegativeInfinity : float.PositiveInfinity;
                int adjacentIndex = -1;

                for (int f = -1; f < frameCount; f++)
                {
                    float frameWeight = f < 0 ? 0f : frameWeights[f];
                    if (float.IsNaN(frameWeight) || float.IsInfinity(frameWeight)) continue;
                    if (hasLow ? (frameWeight < endWeight && frameWeight > adjacent)
                               : (frameWeight > endWeight && frameWeight < adjacent))
                    {
                        adjacent = frameWeight;
                        adjacentIndex = f;
                        second = true;
                    }
                }
                if (!second) return false;

                if (hasLow)
                {
                    upper = endpoint;
                    highWeight = endWeight;
                    lower = adjacentIndex;
                    lowWeight = adjacent;
                }
                else
                {
                    lower = endpoint;
                    lowWeight = endWeight;
                    upper = adjacentIndex;
                    highWeight = adjacent;
                }
            }

            float range = highWeight - lowWeight;
            if (Math.Abs(range) <= 1e-6f) return false;
            mix = (weight - lowWeight) / range;
            return true;
        }

        /// <summary>
        /// 前回アップロードした変位との差が全グループ・全成分で <paramref name="threshold"/> 未満なら true（アップロードを省略できる）。
        /// 比較対象がない場合は false。
        /// </summary>
        public static bool ShouldSkipUpload(Vec3f[] localDelta, Vec3f[] uploadedDelta, int count, float threshold)
        {
            if (localDelta == null || uploadedDelta == null || count <= 0) return false;

            int n = count;
            if (n > localDelta.Length) n = localDelta.Length;
            if (n > uploadedDelta.Length) n = uploadedDelta.Length;
            if (n <= 0) return false;

            for (int i = 0; i < n; i++)
            {
                Vec3f diff = localDelta[i] - uploadedDelta[i];
                float axisDiff = Math.Abs(diff.X);
                float yDiff = Math.Abs(diff.Y);
                float zDiff = Math.Abs(diff.Z);
                if (yDiff > axisDiff) axisDiff = yDiff;
                if (zDiff > axisDiff) axisDiff = zDiff;
                if (axisDiff >= threshold) return false;
            }
            return true;
        }

        /// <summary>
        /// 向かい合う法線を持つ近接グループの組（表地と裏地）を検出する。
        /// 外向きのグループごとに、距離・法線の向き・内向きの条件を満たし、隣接辺で直接つながっていない最も近いグループを 1 つ選ぶ。各グループは 1 組にだけ属する。
        /// </summary>
        /// <param name="insideReference">内側と外側を判定する基準点。</param>
        /// <param name="normalDotThreshold">法線同士の内積の上限。これを超える組は対象外とする。</param>
        /// <param name="groupEligible">対象とするグループ。null なら全グループを対象とする。</param>
        /// <param name="pairOuter">検出した組の外側グループ番号（出力）。</param>
        /// <param name="pairInner">検出した組の内側グループ番号（出力）。</param>
        /// <param name="pairCount">検出した組の数。</param>
        public static void BuildOppositeNormalPairs(
            Vec3f[] positions,
            Vec3f[] normals,
            int groupCount,
            int[] adjStart,
            int[] adj,
            Vec3f insideReference,
            float minDistance,
            float maxDistance,
            float normalDotThreshold,
            bool[] groupEligible,
            int[] pairOuter,
            int[] pairInner,
            out int pairCount)
        {
            pairCount = 0;
            if (positions == null || normals == null || pairOuter == null || pairInner == null) return;
            if (groupCount <= 0 || maxDistance <= minDistance) return;
            if (positions.Length < groupCount || normals.Length < groupCount) return;
            if (pairOuter.Length < groupCount || pairInner.Length < groupCount) return;

            float minDistSq = minDistance * minDistance;
            float maxDistSq = maxDistance * maxDistance;
            float cellSize = maxDistance > 0f ? maxDistance : 0.0025f;

            var cells = new Dictionary<long, List<int>>();
            for (int g = 0; g < groupCount; g++)
            {
                if (groupEligible != null && !groupEligible[g]) continue;
                AddPairCell(cells, positions[g], cellSize, g);
            }

            var used = new bool[groupCount];
            for (int v = 0; v < groupCount; v++)
            {
                if (used[v]) continue;
                if (groupEligible != null && !groupEligible[v]) continue;

                Vec3f pv = positions[v];
                Vec3f nv = normals[v];
                if (nv.SqrMagnitude <= ConeEpsilon) continue;
                Vec3f outwardV = pv - insideReference;
                if (Dot(nv, outwardV) <= 0f) continue;

                int cellX, cellY, cellZ;
                QuantizeCell(pv, cellSize, out cellX, out cellY, out cellZ);

                int best = -1;
                float bestDistSq = float.MaxValue;

                for (int dz = -1; dz <= 1; dz++)
                {
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            List<int> list;
                            if (!cells.TryGetValue(PackCell(cellX + dx, cellY + dy, cellZ + dz), out list)) continue;

                            for (int i = 0; i < list.Count; i++)
                            {
                                int j = list[i];
                                if (j == v || used[j]) continue;
                                if (groupEligible != null && !groupEligible[j]) continue;

                                Vec3f pj = positions[j];
                                float distSq = (pj - pv).SqrMagnitude;
                                if (distSq < minDistSq || distSq > maxDistSq) continue;
                                if (distSq >= bestDistSq) continue;

                                Vec3f nj = normals[j];
                                if (nj.SqrMagnitude <= ConeEpsilon) continue;
                                if (Dot(nv, nj) > normalDotThreshold) continue;

                                Vec3f outwardJ = pj - insideReference;
                                if (Dot(nj, outwardJ) >= 0f) continue;

                                if (AreTopologicallyConnected(adjStart, adj, v, j)) continue;

                                best = j;
                                bestDistSq = distSq;
                            }
                        }
                    }
                }

                if (best < 0) continue;

                pairOuter[pairCount] = v;
                pairInner[pairCount] = best;
                pairCount++;
                used[v] = true;
                used[best] = true;
            }
        }

        /// <summary>2 つのグループが隣接リスト上で直接つながっているか。</summary>
        private static bool AreTopologicallyConnected(int[] adjStart, int[] adj, int a, int b)
        {
            if (adjStart == null || adj == null) return false;
            if (a < 0 || a >= adjStart.Length - 1) return false;

            int start = adjStart[a];
            int end = adjStart[a + 1];
            if (end > adj.Length) end = adj.Length;
            for (int e = start; e < end; e++)
            {
                if (adj[e] == b) return true;
            }
            return false;
        }

        /// <summary>空間ハッシュの該当セルへグループ番号を追加する。</summary>
        private static void AddPairCell(Dictionary<long, List<int>> cells, Vec3f p, float cellSize, int index)
        {
            int x, y, z;
            QuantizeCell(p, cellSize, out x, out y, out z);
            long key = PackCell(x, y, z);
            List<int> list;
            if (!cells.TryGetValue(key, out list))
            {
                list = new List<int>();
                cells[key] = list;
            }
            list.Add(index);
        }

        /// <summary>位置を格子セルの整数座標へ変換する。</summary>
        private static void QuantizeCell(Vec3f p, float cellSize, out int x, out int y, out int z)
        {
            float inv = 1f / cellSize;
            x = ClampCell((int)Math.Floor(p.X * inv));
            y = ClampCell((int)Math.Floor(p.Y * inv));
            z = ClampCell((int)Math.Floor(p.Z * inv));
        }

        /// <summary>セル座標を 21 ビットで表せる範囲へ制限する。</summary>
        private static int ClampCell(int v)
        {
            if (v < -1048576) return -1048576;
            if (v > 1048575) return 1048575;
            return v;
        }

        /// <summary>3 軸のセル座標を各 21 ビットで 1 つの <c>long</c> キーへまとめる。</summary>
        private static long PackCell(int x, int y, int z)
        {
            long ux = (long)(x + 1048576);
            long uy = (long)(y + 1048576);
            long uz = (long)(z + 1048576);
            return (ux << 42) | (uy << 21) | uz;
        }

        /// <summary>
        /// 第 2 層グループカリングの全グループ走査を省略できるか。
        /// クラスタ接触・有効 Grab 入力のいずれも無く（anyMarked == false）、かつ
        /// 前フレーム残留変位も無い（hasResidual == false）場合のみ true を返す（Backlog-3）。
        /// </summary>
        public static bool ShouldShortCircuitGroupCull(bool anyMarked, bool hasResidual)
        {
            return !anyMarked && !hasResidual;
        }
    }
}
