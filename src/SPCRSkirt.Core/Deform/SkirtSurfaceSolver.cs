using System;
using System.Collections.Generic;

namespace SPCRSkirt.Deform
{
    public struct Vec3f
    {
        public float X;
        public float Y;
        public float Z;

        public Vec3f(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static Vec3f Zero { get { return new Vec3f(0f, 0f, 0f); } }

        public float SqrMagnitude { get { return X * X + Y * Y + Z * Z; } }

        public float Magnitude { get { return (float)Math.Sqrt(SqrMagnitude); } }

        public static float Dot(Vec3f a, Vec3f b)
        {
            return a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        }

        public static Vec3f Cross(Vec3f a, Vec3f b)
        {
            return new Vec3f(
                a.Y * b.Z - a.Z * b.Y,
                a.Z * b.X - a.X * b.Z,
                a.X * b.Y - a.Y * b.X);
        }

        public static Vec3f operator +(Vec3f a, Vec3f b)
        {
            return new Vec3f(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        }

        public static Vec3f operator -(Vec3f a, Vec3f b)
        {
            return new Vec3f(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        }

        public static Vec3f operator -(Vec3f a)
        {
            return new Vec3f(-a.X, -a.Y, -a.Z);
        }

        public static Vec3f operator *(Vec3f a, float s)
        {
            return new Vec3f(a.X * s, a.Y * s, a.Z * s);
        }

        public static Vec3f operator *(float s, Vec3f a)
        {
            return new Vec3f(a.X * s, a.Y * s, a.Z * s);
        }

        public static Vec3f operator /(Vec3f a, float s)
        {
            return new Vec3f(a.X / s, a.Y / s, a.Z / s);
        }
    }

    public static class SkirtSurfaceSolver
    {
        public const float TikhonovLambda = 0.05f;

        private const float MinAxisNorm = 0.05f;
        private const float ConeEpsilon = 1e-8f;
        private const float AxisEpsilon = 1e-16f;
        private const float DegenerateEpsilon = 1e-12f;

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

        public static Vec3f Normalize(Vec3f v)
        {
            float len = v.Magnitude;
            if (len <= ConeEpsilon) return Vec3f.Zero;
            return v / len;
        }

        public static Vec3f OrthogonalUnit(Vec3f v)
        {
            Vec3f helper = Math.Abs(v.X) < 0.9f ? new Vec3f(1f, 0f, 0f) : new Vec3f(0f, 1f, 0f);
            Vec3f u = Cross(v, helper);
            return Normalize(u);
        }

        public static float SdRoundCone(Vec3f p, Vec3f a, Vec3f b, float r1, float r2)
        {
            float distance;
            Vec3f normal;
            Vec3f closest;
            SdRoundCone(p, a, b, r1, r2, out distance, out normal, out closest);
            return distance;
        }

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

        private static void OutwardFromPoint(Vec3f p, Vec3f center, float radius, out float distance, out Vec3f normal)
        {
            Vec3f d = p - center;
            float len = d.Magnitude;
            distance = len - radius;
            normal = len > ConeEpsilon ? d / len : new Vec3f(0f, 1f, 0f);
        }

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

            // Only dent from the outer side. When the hand/forearm has crossed the
            // cloth plane (normal points outward), do not drag the cloth around to
            // the far side: that inflates loose dresses when an arm rests inside.
            if (Dot(normal, outwardNormal) >= 0f) return Vec3f.Zero;

            float push = margin - distance;
            if (push > maxOffset) push = maxOffset;
            push *= softWeight;
            if (push <= 0f) return Vec3f.Zero;
            return -outwardNormal * push;
        }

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

        public static Vec3f ResolveUncontactedDelta(Vec3f smoothed, Vec3f decayed)
        {
            return decayed.SqrMagnitude > smoothed.SqrMagnitude ? decayed : smoothed;
        }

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

        private static float CotAngle(Vec3f a, Vec3f b, Vec3f apex)
        {
            Vec3f u = a - apex;
            Vec3f v = b - apex;
            float crossLen = Cross(u, v).Magnitude;
            if (crossLen <= DegenerateEpsilon) return 0f;
            float cot = Dot(u, v) / crossLen;
            return cot > 0f ? cot : 0f;
        }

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

        public static Vec3f InverseSkin(Vec3f axisX, Vec3f axisY, Vec3f axisZ, Vec3f worldDelta)
        {
            bool usedFallback;
            return InverseSkin(axisX, axisY, axisZ, worldDelta, out usedFallback);
        }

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

        private static Vec3f SolveCramer(Vec3f axisX, Vec3f axisY, Vec3f axisZ, Vec3f worldDelta, double det)
        {
            if (Math.Abs(det) < 1e-30) return Vec3f.Zero;

            double dx = Determinant(worldDelta, axisY, axisZ);
            double dy = Determinant(axisX, worldDelta, axisZ);
            double dz = Determinant(axisX, axisY, worldDelta);
            return new Vec3f((float)(dx / det), (float)(dy / det), (float)(dz / det));
        }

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

        public static bool IsOwnPluginMeshName(string meshName)
        {
            if (string.IsNullOrEmpty(meshName) || IsExternalDeformerMeshName(meshName)) return false;
            return meshName.IndexOf("[SPCRWeightClean]", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   meshName.IndexOf("[SPCRSurfaceDeform]", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool IsExternalDeformerMeshName(string meshName)
        {
            if (string.IsNullOrEmpty(meshName)) return false;
            return meshName.IndexOf("[soft body", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   meshName.IndexOf("[C2 external", StringComparison.OrdinalIgnoreCase) >= 0;
        }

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

        private static void QuantizeCell(Vec3f p, float cellSize, out int x, out int y, out int z)
        {
            float inv = 1f / cellSize;
            x = ClampCell((int)Math.Floor(p.X * inv));
            y = ClampCell((int)Math.Floor(p.Y * inv));
            z = ClampCell((int)Math.Floor(p.Z * inv));
        }

        private static int ClampCell(int v)
        {
            if (v < -1048576) return -1048576;
            if (v > 1048575) return 1048575;
            return v;
        }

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
