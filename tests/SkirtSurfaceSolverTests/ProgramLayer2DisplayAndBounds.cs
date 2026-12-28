using System;
using System.Collections.Generic;
using SPCRSkirt.Core;
using SPCRSkirt.Deform;
using UnityEngine;
using SPCRSkirt.Config;
using Matrix = System.Numerics.Matrix4x4;

// Only the Unity boundary is simulated. The deformer, solver, clone lease and display state are linked.
namespace UnityEngine
{
    public partial struct Vector3
    {
        public static Vector3 zero => default;
        public static Vector3 up => new Vector3(0, 1, 0);
        public Vector3 normalized => magnitude > 1e-5f ? this / magnitude : zero;
        public float sqrMagnitude => Dot(this, this);
        public float magnitude => (float)Math.Sqrt(sqrMagnitude);
        public static float Dot(Vector3 a, Vector3 b) => a.x*b.x + a.y*b.y + a.z*b.z;
        public static Vector3 Cross(Vector3 a, Vector3 b) =>
            new Vector3(a.y*b.z - a.z*b.y, a.z*b.x - a.x*b.z, a.x*b.y - a.y*b.x);
        public static Vector3 operator +(Vector3 a, Vector3 b) => new Vector3(a.x+b.x, a.y+b.y, a.z+b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new Vector3(a.x-b.x, a.y-b.y, a.z-b.z);
        public static Vector3 operator *(Vector3 a, float s) => new Vector3(a.x*s, a.y*s, a.z*s);
        public static Vector3 operator /(Vector3 a, float s) => new Vector3(a.x/s, a.y/s, a.z/s);
    }

    public struct Vector4
    {
        public float x, y, z, w;
        public Vector4(float x, float y, float z, float w)
        { this.x = x; this.y = y; this.z = z; this.w = w; }
    }

    public struct Bounds
    {
        public Vector3 center, size;
        public void Expand(float d) { size += new Vector3(d, d, d); }
    }

    public struct Matrix4x4
    {
        // System.Numerics uses row vectors. Transpose on access and reverse composition order.
        public Matrix Rows;
        public float Value { get => Rows.M11; set => Rows = Matrix.CreateScale(value); }
        public float m00 => Rows.M11; public float m01 => Rows.M21; public float m02 => Rows.M31; public float m03 => Rows.M41;
        public float m10 => Rows.M12; public float m11 => Rows.M22; public float m12 => Rows.M32; public float m13 => Rows.M42;
        public float m20 => Rows.M13; public float m21 => Rows.M23; public float m22 => Rows.M33; public float m23 => Rows.M43;
        public float this[int i] => Rows[i / 4, i % 4];
        public float determinant => Rows.GetDeterminant();
        public Matrix4x4 inverse
        {
            get { Matrix.Invert(Rows, out Matrix m); return new Matrix4x4 { Rows = m }; }
        }
        public static Matrix4x4 operator *(Matrix4x4 a, Matrix4x4 b) => new Matrix4x4 { Rows = b.Rows * a.Rows };
        public Vector3 MultiplyPoint3x4(Vector3 p) => new Mat3x4(this).MultiplyPoint(p);
    }

    public partial class Mesh
    {
        public Vector3[] BlendDeltas;
        public void MarkDynamic() { }
        public int GetBlendShapeFrameCount(int shape) => 1;
        public float GetBlendShapeFrameWeight(int shape, int frame) => 100f;
        public void GetBlendShapeFrameVertices(int shape, int frame, Vector3[] v, Vector3[] n, Vector3[] t)
        {
            Array.Copy(BlendDeltas, v, v.Length);
            Array.Clear(n, 0, n.Length);
        }
        public void SetVertices(Vector3[] v) { Array.Copy(v, vertices, v.Length); }
        public void SetNormals(Vector3[] n) { Array.Copy(n, normals, n.Length); }
        public void SetTangents(Vector4[] t) { Array.Copy(t, tangents, t.Length); }
    }
}

namespace SPCRSkirt.Deform
{
    internal sealed partial class SkirtClusterBoundsLogic
    {
        internal ClusterCullMode Mode => _mode;

        // Measured retained payload. Exclude object headers and transient initialization lists.
        private static int Payload<T>(T[] array) where T : struct =>
            System.Runtime.InteropServices.MemoryMarshal.AsBytes(array.AsSpan()).Length;

        internal int BufferBytes => Payload(_clusters) + Payload(_boxes) + Payload(_groups) +
            Payload(_mixedGroups) + (_contributors == _groups ? 0 : Payload(_contributors));
    }

    internal static class DeformLogExtensions
    {
        internal static void LogInfo(this SpcrSkirtPlugin.TestLog log, string message) { }
    }

    public partial class SkirtMeshDeformer
    {
        // These members exist only in the linked test class. Keep the five-method config stub unchanged.
        internal sealed class ChaControl
        {
            public bool visibleAll => true;
            public readonly Transform transform = new Transform();
        }

        private static class Time { public const int captureFramerate = 0; }

        internal Vec3f[] FinalLocal => _localDelta;
        internal Vec3f[] FinalWorld => _targetDelta;
        internal Vec3f[] Residual => _prevLocalDelta;
        internal int BoundsBytes => _clusterBounds.BufferBytes;
        internal int InitialCount => _activeCount;
        internal bool[] Contacts;

        internal void SelectMode(ClusterCullMode mode)
        {
            if (_clusterBounds.Mode != ClusterCullMode.AllInfluences)
                throw new InvalidOperationException("ae4 unexpectedly changed production default");
            if (mode != _clusterBounds.Mode)
                _clusterBounds = new SkirtClusterBoundsLogic(mode, this, _isMovableGroup);
        }

        partial void RecordInitialProjection(int g)
        {
            if (Contacts != null) Contacts[g] = _targetDelta[g].SqrMagnitude > 0;
        }

        internal void ReadInitialSet(bool[] active)
        {
            Array.Clear(active, 0, active.Length);
            for (int i = 0; i < _activeCount; i++) active[_activeList[i]] = true;
        }

        internal void AddRequired(bool[] required)
        {
            for (int g = 0; g < _groupCount; g++) required[g] |= Contacts[g];
            for (int i = 0; i < _grabInputCount; i++)
                if (_grabInputs[i].Weight > GrabWeightEpsilon && _grabAnchorGroup[i] >= 0)
                    required[_grabAnchorGroup[i]] = true;
        }

        internal bool FollowedLining(int outer, int inner)
        {
            return _pairCount == 1 && _pairOuter[0] == outer && _pairInner[0] == inner &&
                _groupBone0[outer] != _groupBone0[inner] && !_smoothMark[inner] &&
                _groupPrepared[inner] && _candidateMark[inner] && _skinX[inner].X == 2f;
        }

        internal long MeasureCullAllocations()
        {
            // Reuse a contact frame after the oracle comparison. No preparation or residual decay.
            int expected = CullGroups(_currentConfig);
            if (expected <= 0) throw new InvalidOperationException("ae4 cull probe has no candidates");
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 256; i++)
                if (CullGroups(_currentConfig) != expected) throw new InvalidOperationException("ae4 unstable cull");
            return GC.GetAllocatedBytesForCurrentThread() - start;
        }

        private static class Mathf
        {
            public static float Abs(float v) => Math.Abs(v);
            public static float Exp(float v) => (float)Math.Exp(v);
            public static int RoundToInt(float v) => (int)Math.Round(v);
            public static int Clamp(int n, int lo, int hi) => UnityEngine.Mathf.Clamp(n, lo, hi);
            public static float Clamp01(float v) => UnityEngine.Mathf.Clamp01(v);
            public static float Max(float a, float b) => Math.Max(a, b);
        }
    }
}

internal static partial class Program
{
    private const int D3Frames = 48;
    private const int D3Grid = 10, D3Columns = 32, D3Rows = 24, D3Bones = 15;

    // Ten isolated probes followed by a triangulated patch with 48 cells and 75% mixed groups.
    private sealed class D3Run : IDisposable
    {
        public readonly SkirtMeshDeformer Solver = new SkirtMeshDeformer();
        public readonly SkinnedMeshRenderer Smr = new SkinnedMeshRenderer { TraceWeights = false };
        public readonly bool[] Active, Required;
        /// <summary>L1 seconds handed to the synchronized Step path; null keeps the standalone path.</summary>
        public float? L1Seconds;
        public SPCRSkirtConfig Config => _cfg;
        private readonly SurfaceColliderInfo[] _cols = new SurfaceColliderInfo[4];
        private readonly SPCRSkirtConfig _cfg = new SPCRSkirtConfig {
            SurfaceDeformMargin = .003f, SurfaceDeformMaxOffset = .08f, SurfaceDeformReturnSpeed = 9f,
            SurfaceDeformSmoothPasses = 2, SurfaceDeformSmoothStrength = .45f,
            SurfaceDeformUpdateTangents = true, GrabMaxVertexOffset = .08f };

        private static BoneWeight Single(int b) => new BoneWeight { boneIndex0 = b, weight0 = 1 };
        private static BoneWeight Mixed(int a, int b) => new BoneWeight {
            boneIndex0 = a, boneIndex1 = b, weight0 = .6f, weight1 = .4f };
        private static BoneWeight Four(int a, int b, int c, int d) => new BoneWeight {
            boneIndex0 = a, boneIndex1 = b, boneIndex2 = c, boneIndex3 = d,
            weight0 = .4f, weight1 = .3f, weight2 = .2f, weight3 = .1f };

        private void Pose(int b, Matrix rows) { Smr.Binding[b].localToWorldMatrix.Rows = rows; }

        public D3Run(ClusterCullMode mode)
        {
            int count = D3Grid + D3Columns * D3Rows;
            int bones = D3Bones + 9 * 7;
            var mesh = new Mesh {
                vertexCount = count, vertices = new Vector3[count], normals = new Vector3[count], tangents = new Vector4[count],
                triangles = new int[6 * (D3Rows - 1) * (D3Columns - 1)], Raw = new BoneWeight[count],
                blendShapeCount = 1, BlendDeltas = new Vector3[count], bindposes = new Matrix4x4[bones] };
            Smr.Binding = new Transform[bones];
            for (int i = 0; i < bones; ++i)
            {
                Smr.Binding[i] = new Transform();
                mesh.bindposes[i].Rows = Matrix.Identity;
            }
            for (int g = 0; g < count; g++)
            {
                mesh.normals[g] = new Vector3(0, 0, 1);
                mesh.tangents[g] = new Vector4(1, 0, 0, 1);
            }
            mesh.Raw[0] = Mixed(0, 1);
            mesh.Raw[1] = new BoneWeight { boneIndex0 = 3, boneIndex1 = 2, weight0 = .4f, weight1 = .6f };
            mesh.vertices[1].x = .5f;
            mesh.vertices[2].x = 1;
            mesh.Raw[2] = Four(4, 5, 6, 7);
            Pose(5, Matrix.CreateTranslation(.2f, 0, 0));
            Pose(6, Matrix.CreateTranslation(.3f, 0, 0));
            Pose(7, Matrix.CreateScale(2, 1, 1) * Matrix.CreateTranslation(-.8f, 0, 0));
            mesh.bindposes[7].Rows = Matrix.CreateTranslation(.1f, 0, 0);

            float q = .1f / (float)Math.Sqrt(2);
            mesh.vertices[3] = new Vector3(q, -q, 0);
            mesh.vertices[4] = new Vector3(-q, q, 0);
            mesh.Raw[3] = mesh.Raw[4] = Single(8);
            Pose(8, Matrix.CreateRotationZ((float)Math.PI / 4) * Matrix.CreateScale(3, 1, 1) *
                    Matrix.CreateTranslation(2, 0, 0));
            mesh.vertices[5].x = 3;
            mesh.vertices[6].x = 3.5f;
            mesh.Raw[5] = Single(9);
            mesh.Raw[6] = Mixed(10, 11);
            mesh.BlendDeltas[5].x = mesh.BlendDeltas[6].x = .05f;
            mesh.vertices[7].x = 4;
            mesh.Raw[7] = Single(12);
            mesh.vertices[8] = new Vector3(5, 0, 1);
            mesh.vertices[9] = new Vector3(5, 0, .999f);
            mesh.normals[9].z = -1;
            mesh.Raw[8] = Single(13);
            mesh.Raw[9] = Single(14);
            Pose(14, Matrix.CreateScale(2, 1, 1) * Matrix.CreateTranslation(-4.6f, 0, 0));
            BuildPatch(mesh);
            Smr.sharedMesh = mesh;

            var snapshot = ReadAe(Smr);
            if (snapshot == null || !Solver.Initialize(Smr, snapshot, new HashSet<Transform>(Smr.Binding), null)
                || Solver.GroupCount != count) throw new InvalidOperationException("ae4 fixture rejected");
            Solver.Attach(AttachAe(Smr, mesh));
            Solver.SelectMode(mode);
            Active = new bool[count];
            Required = new bool[count];
            Solver.Contacts = new bool[count];
        }

        private static void BuildPatch(Mesh mesh)
        {
            int t = 0;
            for (int y = 0; y < D3Rows; y++)
            for (int x = 0; x < D3Columns; x++)
            {
                int g = D3Grid + y * D3Columns + x;
                mesh.vertices[g] = new Vector3(x * .018f, y * .018f, -1);
                mesh.BlendDeltas[g].z = .006f * (y % 4);
                int b = D3Bones + 9 * (y / 4) + x / 4;
                mesh.Raw[g] = x % 4 < 2 && y % 4 < 2 ? Single(b) : Four(b, b+1, b+9, b+10);
                if (x == 0 || y == 0) continue;
                mesh.triangles[t++] = g - D3Columns - 1;
                mesh.triangles[t++] = g - D3Columns;
                mesh.triangles[t++] = g;
                mesh.triangles[t++] = g - D3Columns - 1;
                mesh.triangles[t++] = g;
                mesh.triangles[t++] = g - 1;
            }
        }

        private void Sphere(int i, float x, float y = 0, float z = 0, float radius = .011f)
        {
            var p = new Vector3(x, y, z);
            var r = new Vector3(radius, radius, radius);
            _cols[i] = new SurfaceColliderInfo { Head = p, Tail = p, RadiusHead = radius,
                RadiusTail = radius, AabbMin = p - r, AabbMax = p + r };
        }

        public long Frame(int f, bool oracle = false)
        {
            // Isolate the reverse motion and BlendShape return from the previous hit's residual.
            bool reset = f == 0 || f == 4 || f == 8 || f == 9 || f == 11 || f == 14 || f == 46;
            int count = 1;
            Sphere(0, 20);
            float move = f == 4 ? -.25f : .25f;
            Pose(1, Matrix.CreateTranslation(move, 0, 0));
            Pose(3, Matrix.CreateTranslation(move, 0, 0));
            Smr.Values[0] = f == 7 || (f >= 14 && f < 46 && f % 8 < 4) ? 100 : 0;
            if (f == 2 || f == 4)
            {
                float x = move * .4f - .00496f;
                Sphere(0, x);
                Sphere(1, .5f + x);
                count = 2;
            }
            else if (f == 3) count = 0;
            else if (f == 5) Sphere(0, 1.16f - .00496f);
            else if (f == 6) Sphere(0, 2.3f - .00496f);
            else if (f == 7 || f == 8)
            {
                float x = f == 7 ? 3.05f : 3;
                Sphere(0, x - .00496f);
                Sphere(1, x + .5f - .00496f);
                count = 2;
            }
            else if (f == 9)
            {
                Solver.SetGrabInput(0, 1, true, Smr.Binding[12], true, new Vector3(4.02f, 0, 0), 1, 1);
                count = 0;
            }
            else if (f == 10) Solver.ClearGrabInput(0);
            else if (f == 11 || f == 12)
            {
                // The inner point starts 29 mm outside sphere 1's contact surface, beyond the 20 mm pad.
                // Following +40 mm takes it inside, so final reprojection must reduce it to +29 mm.
                Sphere(0, 4.995f, 0, 1, .042f);
                Sphere(1, 5.45f, 0, .999f, .018f);
                count = 2;
            }
            else if (f >= 14 && f < 46)
            {
                for (int b = D3Bones; b < Smr.Binding.Length; b++)
                    Pose(b, Matrix.CreateTranslation(.004f * ((b + f) % 7), 0, .008f * ((b + f) % 5)));
                for (int k = 0; k < _cols.Length; k++)
                    Sphere(k, .045f + .014f * ((f + k * 7) % 32), .065f + .09f * k, -1.01f, .048f);
                count = _cols.Length;
            }

            if (oracle)
            {
                Array.Clear(Solver.Contacts, 0, Solver.GroupCount);
                for (int g = 0; g < Required.Length; g++)
                    Required[g] = !reset && Solver.Residual[g].SqrMagnitude > 1e-20f;
            }
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            if (L1Seconds.HasValue) Solver.Step(_cols, count, 0, _cfg, 1f / 60f, reset, true, L1Seconds.Value);
            else Solver.Step(_cols, count, 0, _cfg, 1f / 60f, reset);
            long ticks = System.Diagnostics.Stopwatch.GetTimestamp() - start;
            if (oracle) Solver.AddRequired(Required);
            return ticks;
        }

        public void Dispose() { Solver.Dispose(); }
    }

    private sealed class D3Stats
    {
        public int Missing, Extra, Candidates, Needed, DisplayDifferences, ResidualDifferences;
        public float MaxLocal, MaxWorld;
        public long Allocated, CullAllocated;
        public readonly double[] Samples = new double[9];
        public bool Pass => Missing == 0 && MaxLocal == 0 && MaxWorld == 0 &&
            DisplayDifferences == 0 && ResidualDifferences == 0 && Allocated == 0 && CullAllocated == 0;

        private static float Difference(Vec3f a, Vec3f b)
        {
            Vec3f d = a - b;
            return Math.Max(Math.Abs(d.X), Math.Max(Math.Abs(d.Y), Math.Abs(d.Z)));
        }

        private static bool Same(Vector3 a, Vector3 b) => a.x == b.x && a.y == b.y && a.z == b.z;
        private static bool Same(Vector4 a, Vector4 b) => a.x == b.x && a.y == b.y && a.z == b.z && a.w == b.w;

        public void Compare(D3Run full, D3Run run)
        {
            var expected = full.Solver;
            var actual = run.Solver;
            actual.ReadInitialSet(run.Active);
            Mesh reference = full.Smr.sharedMesh, displayed = run.Smr.sharedMesh;
            if (!actual.IsValid || actual.State != expected.State || actual.WorkUploads != expected.WorkUploads ||
                actual.OriginalUploads != expected.OriginalUploads || actual.MeshHasNonZeroUpload != expected.MeshHasNonZeroUpload)
                DisplayDifferences++;
            for (int g = 0; g < expected.GroupCount; g++)
            {
                if (full.Required[g]) Needed++;
                if (run.Active[g]) Candidates++;
                if (full.Required[g] && !run.Active[g]) Missing++;
                if (!full.Required[g] && run.Active[g]) Extra++;
                MaxLocal = Math.Max(MaxLocal, Difference(expected.FinalLocal[g], actual.FinalLocal[g]));
                MaxWorld = Math.Max(MaxWorld, Difference(expected.FinalWorld[g], actual.FinalWorld[g]));
                if (Difference(expected.Residual[g], actual.Residual[g]) != 0) ResidualDifferences++;
                if (!Same(reference.vertices[g], displayed.vertices[g]) || !Same(reference.normals[g], displayed.normals[g]) ||
                    !Same(reference.tangents[g], displayed.tangents[g]))
                    DisplayDifferences++;
            }
        }

        public void Measure(D3Run run, int sample)
        {
            const int repeats = 8;
            long before = GC.GetAllocatedBytesForCurrentThread();
            long ticks = 0;
            for (int n = 0; n < repeats; n++)
                for (int f = 0; f < D3Frames; f++) ticks += run.Frame(f);
            if (sample < 0) return;
            Allocated += GC.GetAllocatedBytesForCurrentThread() - before;
            Samples[sample] = ticks * 1e6 / System.Diagnostics.Stopwatch.Frequency / (repeats * D3Frames);
        }

        public double Report(string name, D3Run run)
        {
            Array.Sort(Samples);
            double median = Samples[Samples.Length / 2];
            Console.WriteLine("D3 {0} missing={1}/{2} localMax={3:R}m worldMax={4:R}m displayDiff={5} residualDiff={6} " +
                "us/F={7:F3} extra={8}/{9} ({10:F2}%) buffers={11}B StepGC={12}B CullGC={13}B gate={14}",
                name, Missing, Needed, MaxLocal, MaxWorld, DisplayDifferences, ResidualDifferences, median,
                Extra, Candidates, 100.0 * Extra / Candidates, run.Solver.BoundsBytes, Allocated, CullAllocated, Pass);
            return median;
        }
    }

    private static bool D3Near(float value, float expected) => Math.Abs(value - expected) < .000002f;

    private static void D3Probe(int f, D3Run full, D3Run a, D3Run b)
    {
        var s = full.Solver;
        var world = s.FinalWorld;
        var hit = s.Contacts;
        if (f == 1 || f == 47)
            Ae("ae4-far-rest-" + f, a.Solver.InitialCount == 0 && b.Solver.InitialCount == 0 &&
                !a.Solver.HasResidual && !b.Solver.HasResidual && a.Solver.RestSkips > 0 && b.Solver.RestSkips > 0);
        if (f == 2 || f == 4)
        {
            Ae("ae4-secondary-60-40-both-orders-" + f, hit[0] && hit[1] &&
                D3Near(world[0].X, .00904f) && D3Near(world[1].X, .00904f));
            if (f == 2)
            {
                Ae("ae4-mixed-only", b.Solver.InitialCount == 2 && b.Active[0] && b.Active[1]);
                Ae("ae4-displayed-9.04mm", D3Near(a.Smr.sharedMesh.vertices[0].x, .00904f) &&
                    D3Near(b.Smr.sharedMesh.vertices[0].x, .00904f));
            }
        }
        if (f == 3) Ae("ae4-residual-only-once", !hit[0] && full.Required[0] && a.Active[0] && b.Active[0] &&
            D3Near(world[0].X, .00904f * (float)Math.Exp(-9f/60f)));
        if (f == 5) Ae("ae4-four-bones-bindpose", hit[2] && D3Near(world[2].X, .00904f) &&
            D3Near(s.FinalLocal[2].X, .00904f / 1.1f));
        if (f == 6)
        {
            Mat3x4 m = new Mat3x4(full.Smr.Binding[8].localToWorldMatrix);
            float oldRadius = .1f * m.MaxColumnLength + .023f;
            Vec3f p = ((IClusterSource)s).LocalPoint(3);
            float x = m.MultiplyPoint(new Vector3(p.X, p.Y, p.Z)).x - 2;
            Ae("ae4-nonuniform-rotation-legacy-rejected", D3Near(x, .3f) && Math.Abs(oldRadius - .24661f) < .00001f &&
                oldRadius < x - .00496f - .011f && hit[3] && D3Near(world[3].X, .00904f));
        }
        if (f == 7 || f == 8) Ae("ae4-blend-50mm-single-mixed-" + f, hit[5] && hit[6] &&
            D3Near(world[5].X, .00904f) && D3Near(world[6].X, .00904f));
        if (f == 9) Ae("ae4-grab-only", !hit[7] && full.Required[7] && a.Solver.InitialCount == 1 &&
            b.Solver.InitialCount == 1 && a.Active[7] && b.Active[7] && D3Near(world[7].X, .02f));
        if (f == 11 || f == 12)
        {
            Ae("ae4-lining-follow-reproject-" + f, hit[8] && !hit[9] &&
                (f == 11 ? !a.Active[9] && !b.Active[9] && a.Solver.FollowedLining(8, 9) && b.Solver.FollowedLining(8, 9)
                         : a.Active[9] && b.Active[9] && full.Required[9]) &&
                D3Near(world[8].X, .04f) && D3Near(world[9].X, .029f) && D3Near(s.FinalLocal[9].X, .0145f));
        }
        if (f == 14)
        {
            bool propagated = false;
            for (int g = D3Grid; g < s.GroupCount; g++)
                if (!hit[g] && world[g].SqrMagnitude > 0) propagated = true;
            Ae("ae4-smoothing-propagated", propagated && s.ActiveVertexCount > 0);
        }
    }

    private static void TestClusterBoundsD3Ae4()
    {
        using (var full = new D3Run(ClusterCullMode.Exhaustive))
        using (var a = new D3Run(ClusterCullMode.AllInfluences))
        using (var b = new D3Run(ClusterCullMode.DirectMixed))
        {
            var sa = new D3Stats();
            var sb = new D3Stats();
            for (int f = 0; f < D3Frames; f++)
            {
                full.Frame(f, true);
                a.Frame(f);
                b.Frame(f);
                sa.Compare(full, a);
                sb.Compare(full, b);
                D3Probe(f, full, a, b);
            }
            a.Solver.Contacts = b.Solver.Contacts = null;
            a.Frame(14);
            b.Frame(14);
            sa.CullAllocated = a.Solver.MeasureCullAllocations();
            sb.CullAllocated = b.Solver.MeasureCullAllocations();
            Ae("ae4-cull-256x-GC", sa.CullAllocated == 0 && sb.CullAllocated == 0);
            // Alternate order. All three solvers ran the identical continuous sequence above.
            for (int i = -3; i < sa.Samples.Length; i++)
            {
                if ((i & 1) == 0) { sa.Measure(a, i); sb.Measure(b, i); }
                else { sb.Measure(b, i); sa.Measure(a, i); }
            }
            Console.WriteLine("D3 oracle frames={0} groups={1} timing=Step median(9 x 384F) extra=unneeded/candidates buffers=array payload",
                D3Frames, full.Solver.GroupCount);
            double ta = sa.Report("A", a);
            double tb = sb.Report("B", b);
            Console.WriteLine("D3 fastest passing=" + (sa.Pass && (!sb.Pass || ta < tb) ? "A" : sb.Pass ? "B" : "none"));
            Ae("ae4-A-oracle-and-steady-GC", sa.Pass && sa.Needed > 0);
            Ae("ae4-B-oracle-and-steady-GC", sb.Pass && sb.Needed > 0);
        }
    }
}

internal static partial class Program
{
    private const float Ae3SettleSkipThreshold = 5e-5f;
    private const float Ae3ResidualZeroEpsilonSq = 1e-20f;

    /// <summary>
    /// Recording host adapter that drives the production <see cref="SkirtDeformDisplayState"/>
    /// and production <see cref="SkirtMeshCloneLease"/> with the same transition sequence as
    /// <c>SkirtMeshDeformer</c> (bounds ownership, dirty-vertex work array restore, tangent upload,
    /// BlendShape preservation, and stats).
    /// </summary>
    private sealed class RecordingDeformDisplayHarness : ISkirtDeformDisplayHost
    {
        public readonly SkinnedMeshRenderer Smr;
        public readonly Mesh OriginalMesh;
        public SkirtMeshCloneLease Lease;
        public Mesh Clone;
        public readonly SkirtDeformDisplayState State = new SkirtDeformDisplayState();

        public readonly int GroupCount;
        public readonly bool HasTangents;
        public readonly Vec3f[] LocalDelta;
        public readonly Vec3f[] PrevLocalDelta;
        public readonly Vec3f[] UploadedLocalDelta;

        public readonly Vec3f[] OrigVertices;
        public readonly Vec3f[] WorkVertices;
        public readonly Vec3f[] DisplayedVertices;
        public readonly float[] OrigTangents;
        public readonly float[] WorkTangents;
        public readonly float[] DisplayedTangents;

        private readonly List<int> _dirtyPrev = new List<int>();
        private readonly List<int> _dirtyCur = new List<int>();

        public float OriginalBounds = 1.0f;
        public float WrittenBounds;
        public float SmrLocalBounds = 1.0f;
        public bool BoundsOwned;
        public bool BoundsForeign;

        public float MaxWorldOffsetMm;
        public int InverseFallbackCount;
        public int ActiveVertexCount;

        private int _pendingFinalCount;
        private float _pendingMaxWorldMm;
        private int _pendingFallbackCount;
        private float _pendingMaxOffset;

        public bool FailOwnershipBeforeWorkUpload;
        public bool ObservedTangentUploadedBeforeFailedUpload;

        public int OriginalUploadCalls;
        public int WorkUploadCalls;
        public int TangentUploadCalls;
        public int ClearResidualCalls;
        public int ClearAllDeltaCalls;
        public int SwapToOriginalCalls;
        public int SwapToCloneCalls;
        public int BoundsWriteCalls;
        public int ExternalMeshWriteCalls;
        public int ExternalBoundsWriteCalls;
        public int GrabClearCalls;

        public float MaxLocalOffsetMm
        {
            get
            {
                float maxSq = 0f;
                for (int g = 0; g < GroupCount; g++)
                {
                    float sq = LocalDelta[g].SqrMagnitude;
                    if (sq > maxSq) maxSq = sq;
                }
                return (float)Math.Sqrt(maxSq) * 1000f;
            }
        }

        public RecordingDeformDisplayHarness(int groupCount, bool hasTangents, bool withWeightClone = false)
        {
            GroupCount = groupCount;
            HasTangents = hasTangents;
            Smr = new SkinnedMeshRenderer();
            if (withWeightClone)
            {
                var cleaner = new SkirtMeshWeightCleaner();
                if (!CleanAe(Smr, cleaner, 1))
                    throw new InvalidOperationException("Failed to create WeightClone for ae3");
            }

            Lease = AttachAe(Smr, withWeightClone ? FindOriginal(Smr) : Smr.sharedMesh, 1);
            if (Lease == null)
                throw new InvalidOperationException("Failed to attach lease for ae3");
            OriginalMesh = Lease.Source;

            LocalDelta = new Vec3f[groupCount];
            PrevLocalDelta = new Vec3f[groupCount];
            UploadedLocalDelta = new Vec3f[groupCount];

            OrigVertices = new Vec3f[groupCount];
            WorkVertices = new Vec3f[groupCount];
            DisplayedVertices = new Vec3f[groupCount];
            for (int g = 0; g < groupCount; g++)
            {
                OrigVertices[g] = new Vec3f(g, 0f, 0f);
                WorkVertices[g] = OrigVertices[g];
                DisplayedVertices[g] = OrigVertices[g];
            }

            if (hasTangents)
            {
                OrigTangents = new float[groupCount];
                WorkTangents = new float[groupCount];
                DisplayedTangents = new float[groupCount];
                for (int g = 0; g < groupCount; g++)
                {
                    OrigTangents[g] = 1f;
                    WorkTangents[g] = 1f;
                    DisplayedTangents[g] = 1f;
                }
            }

            State.InitializeReady();
        }

        private static Mesh FindOriginal(SkinnedMeshRenderer smr)
        {
            SkirtMeshCloneLease.TrySource(smr, 1, out _, out var orig, out _);
            return orig;
        }

        public void SimulateExternalTakeover(string extName = "skirt [soft body garment follow]", bool matchWrittenBounds = false)
        {
            var ext = new Mesh { name = extName };
            Smr.sharedMesh = ext;
            if (matchWrittenBounds)
            {
                SmrLocalBounds = WrittenBounds;
            }
        }

        public StepGateOutcome StepFrame(
            bool visible,
            bool forceResetResidual,
            bool hasCandidate,
            Vec3f[] frameLocalDeltas,
            float worldScale = 1f,
            bool wantTangents = false,
            bool blendShapeChanged = false,
            int fallbackCount = 0,
            float maxOffset = 0.05f)
        {
            StepGateOutcome gate = State.BeginStep(this, visible, forceResetResidual);
            if (gate != StepGateOutcome.Proceed && gate != StepGateOutcome.ProceedAfterPendingReset)
                return gate;

            bool resetJustRan = gate == StepGateOutcome.ProceedAfterPendingReset;

            if (blendShapeChanged)
            {
                State.NoteBlendShapeChanged();
            }

            if (!hasCandidate && !State.HasResidual)
            {
                if (!resetJustRan)
                {
                    State.ResetDisplayToOriginalIfNeeded(this, true);
                }
                return gate;
            }

            int finalCount = 0;
            float maxLocalSq = 0f;
            for (int g = 0; g < GroupCount; g++)
            {
                Vec3f d = frameLocalDeltas != null && g < frameLocalDeltas.Length
                    ? frameLocalDeltas[g]
                    : Vec3f.Zero;
                if (d.SqrMagnitude > Ae3ResidualZeroEpsilonSq)
                {
                    LocalDelta[g] = d;
                    PrevLocalDelta[g] = d;
                    finalCount++;
                    if (d.SqrMagnitude > maxLocalSq) maxLocalSq = d.SqrMagnitude;
                }
                else
                {
                    LocalDelta[g] = Vec3f.Zero;
                    PrevLocalDelta[g] = Vec3f.Zero;
                }
            }

            _pendingFinalCount = finalCount;
            _pendingMaxWorldMm = (float)Math.Sqrt(maxLocalSq) * worldScale * 1000f;
            _pendingFallbackCount = fallbackCount;
            _pendingMaxOffset = maxOffset;

            State.EvaluateFinalize(
                this,
                finalCount,
                HasTangents,
                wantTangents,
                LocalDelta,
                UploadedLocalDelta,
                GroupCount,
                Ae3SettleSkipThreshold,
                !resetJustRan);

            return gate;
        }

        public void SetPaused(bool paused)
        {
            State.SetPaused(this, paused);
        }

        public bool ReleasePublication()
        {
            var lease = Lease;
            var clone = Clone;
            if (lease == null)
            {
                BoundsOwned = false;
                State.MarkPublicationReleased();
                return true;
            }
            bool restored = false;
            try
            {
                restored = SwapToOriginalMesh();
            }
            catch (Exception)
            {
                lease.Retire();
                return false;
            }
            finally
            {
                Lease = null;
                Clone = null;
                BoundsOwned = false;
                State.MarkPublicationReleased();
                lease.ReleaseDeformer(clone);
            }
            return restored && !lease.Retired;
        }

        private bool IsExternalDisplayed()
        {
            return Lease == null || !Lease.MatchesDisplay();
        }

        public bool HasDisplayOwnership()
        {
            return Lease != null && Lease.MatchesDisplay();
        }

        public bool VerifyOwnershipStrict()
        {
            return Lease != null && Lease.CheckOwnership();
        }

        public bool HasOwnedBounds
        {
            get { return BoundsOwned; }
        }

        public bool EnsureClonePublished()
        {
            if (Lease == null || !Lease.CheckOwnership()) return false;
            var d = OriginalMesh.Copy();
            d.name = OriginalMesh.name + " [SPCRSurfaceDeform]";
            Clone = d;
            if (!Lease.PublishDeformer(d)) return false;
            BoundsOwned = false;
            BoundsForeign = false;
            return true;
        }

        public bool UploadOriginalMesh()
        {
            if (Clone == null || !HasDisplayOwnership())
                return false;
            if (IsExternalDisplayed()) ExternalMeshWriteCalls++;
            for (int g = 0; g < GroupCount; g++)
            {
                DisplayedVertices[g] = OrigVertices[g];
                if (HasTangents) DisplayedTangents[g] = OrigTangents[g];
            }
            OriginalUploadCalls++;
            return true;
        }

        public bool PrepareAndUploadWork(bool computeTangents, bool uploadTangents)
        {
            if (!HasDisplayOwnership()) return false;

            // Restore previously dirty entries in work arrays (just like SkirtMeshDeformer.ExpandToVertices)
            for (int i = 0; i < _dirtyPrev.Count; i++)
            {
                int g = _dirtyPrev[i];
                WorkVertices[g] = OrigVertices[g];
                if (HasTangents) WorkTangents[g] = OrigTangents[g];
            }
            _dirtyCur.Clear();

            for (int g = 0; g < GroupCount; g++)
            {
                if (LocalDelta[g].SqrMagnitude <= Ae3ResidualZeroEpsilonSq) continue;
                WorkVertices[g] = OrigVertices[g] + LocalDelta[g];
                if (HasTangents && computeTangents)
                {
                    WorkTangents[g] = 2.5f; // rotated tangent sentinel
                }
                _dirtyCur.Add(g);
            }

            _dirtyPrev.Clear();
            for (int i = 0; i < _dirtyCur.Count; i++) _dirtyPrev.Add(_dirtyCur[i]);

            if (FailOwnershipBeforeWorkUpload)
            {
                ObservedTangentUploadedBeforeFailedUpload = State.TangentUploaded;
                SimulateExternalTakeover();
            }

            if (Clone == null || !HasDisplayOwnership())
                return false;
            if (IsExternalDisplayed()) ExternalMeshWriteCalls++;

            for (int g = 0; g < GroupCount; g++)
            {
                DisplayedVertices[g] = WorkVertices[g];
            }
            if (HasTangents && uploadTangents)
            {
                for (int g = 0; g < GroupCount; g++)
                {
                    DisplayedTangents[g] = WorkTangents[g];
                }
                TangentUploadCalls++;
            }
            WorkUploadCalls++;
            return true;
        }

        public bool SwapToOriginalMesh()
        {
            if (Lease == null || !Lease.Swap(OriginalMesh)) return false;
            SwapToOriginalCalls++;
            RestoreBoundsIfOwned();
            return true;
        }

        public bool SwapToCloneMesh()
        {
            if (Clone == null || Lease == null || !Lease.Swap(Clone)) return false;
            SwapToCloneCalls++;
            return true;
        }

        public void RestoreBoundsIfOwned()
        {
            bool owned = HasDisplayOwnership();
            BoundsWriteDecision decision = SkirtDeformDisplayState.EvaluateBoundsRestore(
                owned,
                BoundsOwned,
                BoundsForeign,
                owned && Math.Abs(SmrLocalBounds - WrittenBounds) <= 1e-5f);

            switch (decision)
            {
                case BoundsWriteDecision.DiscardOwnership:
                    BoundsOwned = false;
                    return;
                case BoundsWriteDecision.MarkForeign:
                    BoundsForeign = true;
                    BoundsOwned = false;
                    return;
                case BoundsWriteDecision.WriteOriginal:
                    if (!owned) ExternalBoundsWriteCalls++;
                    SmrLocalBounds = OriginalBounds;
                    BoundsWriteCalls++;
                    BoundsOwned = false;
                    return;
            }
        }

        public void UpdateBoundsIfOwned()
        {
            bool owned = HasDisplayOwnership();
            BoundsWriteDecision decision = SkirtDeformDisplayState.EvaluateBoundsUpdate(
                owned,
                BoundsOwned,
                BoundsForeign,
                owned && Math.Abs(SmrLocalBounds - WrittenBounds) <= 1e-5f,
                owned && Math.Abs(SmrLocalBounds - OriginalBounds) <= 1e-5f);

            switch (decision)
            {
                case BoundsWriteDecision.DiscardOwnership:
                    BoundsOwned = false;
                    return;
                case BoundsWriteDecision.MarkForeign:
                    BoundsForeign = true;
                    BoundsOwned = false;
                    return;
                case BoundsWriteDecision.WriteExpanded:
                    if (!owned) ExternalBoundsWriteCalls++;
                    BoundsOwned = true;
                    WrittenBounds = OriginalBounds + _pendingMaxOffset * 2f;
                    SmrLocalBounds = WrittenBounds;
                    BoundsWriteCalls++;
                    return;
            }
        }

        public void ClearResidualArray()
        {
            Array.Clear(PrevLocalDelta, 0, GroupCount);
            ClearResidualCalls++;
        }

        public void ClearAllDeltaArrays()
        {
            Array.Clear(LocalDelta, 0, GroupCount);
            Array.Clear(PrevLocalDelta, 0, GroupCount);
            Array.Clear(UploadedLocalDelta, 0, GroupCount);
            ClearAllDeltaCalls++;
        }

        public void ClearGrabInputs()
        {
            GrabClearCalls++;
        }

        public void CommitUploadedDeltasAndStats()
        {
            MaxWorldOffsetMm = _pendingMaxWorldMm;
            InverseFallbackCount = _pendingFallbackCount;
            Array.Copy(LocalDelta, UploadedLocalDelta, GroupCount);
            ActiveVertexCount = _pendingFinalCount;
        }

        public void ResetStatsForRest()
        {
            MaxWorldOffsetMm = 0f;
            InverseFallbackCount = 0;
            ActiveVertexCount = 0;
        }

        public void OnSuspendReleasePublication()
        {
            ClearGrabInputs();
            ReleasePublication();
            ClearAllDeltaArrays();
            ResetStatsForRest();
            BoundsOwned = false;
        }
    }

    private static void TestDisplayAndResetAe3()
    {
        // 1) L2-1: 11 mm contact -> far forceResetResidual -> re-contact 11 mm (frame 1 & 60F) + steady zero name reads
        {
            var h = new RecordingDeformDisplayHarness(2, hasTangents: false);
            var delta11 = new[] { new Vec3f(0.011f, 0f, 0f), Vec3f.Zero };

            h.StepFrame(visible: true, forceResetResidual: false, hasCandidate: true, frameLocalDeltas: delta11, fallbackCount: 1);
            bool frame1Ok =
                h.State.WorkUploads == 1 && h.WorkUploadCalls == 1 &&
                h.State.OriginalUploads == 0 &&
                h.State.Phase == DeformDisplayPhase.Active &&
                Math.Abs((h.DisplayedVertices[0].X - h.OrigVertices[0].X) - 0.011f) <= 1e-6f &&
                Math.Abs(h.MaxLocalOffsetMm - 11f) <= 1e-3f &&
                Math.Abs(h.MaxWorldOffsetMm - 11f) <= 1e-3f &&
                h.InverseFallbackCount == 1 && h.ActiveVertexCount == 1;

            // Far away + forceResetResidual -> restores display & clears stats including MaxLocalOffsetMm
            h.StepFrame(visible: true, forceResetResidual: true, hasCandidate: false, frameLocalDeltas: null);
            bool resetOk =
                h.State.OriginalUploads == 1 && h.OriginalUploadCalls == 1 &&
                h.State.Phase == DeformDisplayPhase.Rest &&
                !h.State.MeshHasNonZeroUpload &&
                Math.Abs(h.DisplayedVertices[0].X - h.OrigVertices[0].X) <= 1e-6f &&
                h.MaxLocalOffsetMm == 0f && h.MaxWorldOffsetMm == 0f &&
                h.InverseFallbackCount == 0 && h.ActiveVertexCount == 0 &&
                Math.Abs(h.SmrLocalBounds - h.OriginalBounds) <= 1e-6f;

            // Re-contact at exact same 11 mm -> must display 11 mm on frame 1 (NOT stuck at 0 mm)
            h.StepFrame(visible: true, forceResetResidual: false, hasCandidate: true, frameLocalDeltas: delta11);
            bool recontactFirstOk =
                h.State.WorkUploads == 2 && h.WorkUploadCalls == 2 &&
                h.State.Phase == DeformDisplayPhase.Active &&
                Math.Abs((h.DisplayedVertices[0].X - h.OrigVertices[0].X) - 0.011f) <= 1e-6f;

            // Hold 60 frames: 0 additional uploads, 60 settle skips, 0 steady-state sharedMesh.name reads
            int nameReadsBefore = h.Clone.NameReads + h.OriginalMesh.NameReads;
            for (int f = 0; f < 60; f++)
            {
                h.StepFrame(visible: true, forceResetResidual: false, hasCandidate: true, frameLocalDeltas: delta11);
            }
            int nameReadsAfter = h.Clone.NameReads + h.OriginalMesh.NameReads;
            bool hold60Ok =
                h.State.WorkUploads == 2 && h.State.SettleSkips == 60 &&
                h.State.Phase == DeformDisplayPhase.Settled &&
                Math.Abs((h.DisplayedVertices[0].X - h.OrigVertices[0].X) - 0.011f) <= 1e-6f &&
                nameReadsAfter == nameReadsBefore;

            Ae("ae3-l2-1-recontact-11mm-first-and-60f", frame1Ok && resetOk && recontactFirstOk && hold60Ok);
            h.ReleasePublication();
        }

        // 2) P1-6: Initial tiny deformation local 4e-5 (world 0.4 mm with 10x skin matrix) after Rest with existing clone
        {
            var h = new RecordingDeformDisplayHarness(2, hasTangents: false);
            var initial = new[] { new Vec3f(0.01f, 0f, 0f), Vec3f.Zero };
            h.StepFrame(true, false, true, initial);
            h.StepFrame(true, true, false, null); // back to Rest with clone retained

            long uploadsBefore = h.State.WorkUploads;
            long skipsBefore = h.State.SettleSkips;
            var tiny = new[] { new Vec3f(4e-5f, 0f, 0f), Vec3f.Zero };

            // Frame 1: must NOT SettleSkip despite 4e-5 < 5e-5!
            h.StepFrame(true, false, true, tiny, worldScale: 10f);
            bool tinyFirstOk =
                h.State.HasClone &&
                h.State.MeshHasNonZeroUpload &&
                h.State.WorkUploads == uploadsBefore + 1 &&
                h.State.SettleSkips == skipsBefore &&
                h.State.Phase == DeformDisplayPhase.Active &&
                Math.Abs((h.DisplayedVertices[0].X - h.OrigVertices[0].X) - 4e-5f) <= 1e-7f &&
                Math.Abs(h.MaxWorldOffsetMm - 0.4f) <= 1e-3f;

            // Frames 2..61: settles cleanly for 60 frames with 0 additional uploads, display stays 0.4 mm
            for (int f = 0; f < 60; f++)
            {
                h.StepFrame(true, false, true, tiny, worldScale: 10f);
            }
            bool tiny60Ok =
                h.State.WorkUploads == uploadsBefore + 1 &&
                h.State.SettleSkips == skipsBefore + 60 &&
                h.State.Phase == DeformDisplayPhase.Settled &&
                Math.Abs((h.DisplayedVertices[0].X - h.OrigVertices[0].X) - 4e-5f) <= 1e-7f;

            Ae("ae3-p1-6-tiny-4e-5-no-permanent-settle-skip", tinyFirstOk && tiny60Ok);
            h.ReleasePublication();
        }

        // 3) L2-2: Clone exists + candidate exists + final deformation 0 -> 1 OriginalUpload, then 60F 0 uploads / 0 clears
        {
            var h = new RecordingDeformDisplayHarness(2, hasTangents: false);
            var delta = new[] { new Vec3f(0.01f, 0f, 0f), Vec3f.Zero };
            h.StepFrame(true, false, true, delta);

            // Transition into Rest via finalCount == 0 (candidate present, zero deformation)
            h.StepFrame(true, false, hasCandidate: true, frameLocalDeltas: null);
            int clearsAfterEnter = h.ClearAllDeltaCalls;
            int boundsAfterEnter = h.BoundsWriteCalls;
            bool enterOk =
                h.State.Phase == DeformDisplayPhase.Rest &&
                h.State.OriginalUploads == 1 && h.OriginalUploadCalls == 1 &&
                h.State.WorkUploads == 1 &&
                !h.State.MeshHasNonZeroUpload &&
                h.MaxLocalOffsetMm == 0f && h.MaxWorldOffsetMm == 0f;

            for (int f = 0; f < 60; f++)
            {
                h.StepFrame(true, false, hasCandidate: true, frameLocalDeltas: null);
            }
            bool quiet60Ok =
                h.State.WorkUploads == 1 && h.WorkUploadCalls == 1 &&
                h.State.OriginalUploads == 1 && h.OriginalUploadCalls == 1 &&
                h.State.RestSkips == 60 &&
                h.ClearAllDeltaCalls == clearsAfterEnter &&
                h.BoundsWriteCalls == boundsAfterEnter &&
                h.State.Phase == DeformDisplayPhase.Rest;

            Ae("ae3-l2-2-zero-final-single-original-then-60f-zero-upload", enterOk && quiet60Ok);
            h.ReleasePublication();
        }

        // 4) Natural residual decay -> single OriginalUpload on reaching 0 -> 60F Rest 0 uploads / 0 clears
        {
            var h = new RecordingDeformDisplayHarness(2, hasTangents: false);
            float mag = 0.01f;
            h.StepFrame(true, false, true, new[] { new Vec3f(mag, 0f, 0f), Vec3f.Zero });
            int decaySteps = 0;
            while (mag > 1e-10f)
            {
                mag *= 0.25f;
                var d = mag > 1e-10f ? new[] { new Vec3f(mag, 0f, 0f), Vec3f.Zero } : null;
                h.StepFrame(true, false, hasCandidate: false, frameLocalDeltas: d);
                decaySteps++;
            }
            int clearsAtRest = h.ClearAllDeltaCalls;
            long worksAtRest = h.State.WorkUploads;
            bool decayedToRest =
                decaySteps > 1 &&
                h.State.Phase == DeformDisplayPhase.Rest &&
                !h.State.HasResidual &&
                h.State.OriginalUploads == 1 &&
                h.MaxLocalOffsetMm == 0f && h.MaxWorldOffsetMm == 0f && h.ActiveVertexCount == 0;

            for (int f = 0; f < 60; f++)
            {
                h.StepFrame(true, false, hasCandidate: false, frameLocalDeltas: null);
            }
            bool afterDecayQuiet =
                h.State.WorkUploads == worksAtRest &&
                h.State.OriginalUploads == 1 &&
                h.State.RestSkips == 60 &&
                h.ClearAllDeltaCalls == clearsAtRest;

            Ae("ae3-natural-residual-decay", decayedToRest && afterDecayQuiet);
            h.ReleasePublication();
        }

        // 5a) Hidden forceResetResidual -> external takeover X while pending -> 0 external mesh/bounds writes
        {
            var h = new RecordingDeformDisplayHarness(2, hasTangents: false);
            h.StepFrame(true, false, true, new[] { new Vec3f(0.01f, 0f, 0f), Vec3f.Zero });
            int origBefore = h.OriginalUploadCalls;
            int boundsBefore = h.BoundsWriteCalls;

            // Hidden reset: clears internal residual, sets PendingDisplayReset, 0 uploads while hidden
            StepGateOutcome hiddenGate = h.StepFrame(visible: false, forceResetResidual: true, hasCandidate: false, frameLocalDeltas: null);
            bool hiddenPendingOk =
                hiddenGate == StepGateOutcome.ReturnHidden &&
                !h.State.HasResidual &&
                h.State.PendingDisplayReset &&
                h.OriginalUploadCalls == origBefore &&
                h.BoundsWriteCalls == boundsBefore;

            // External X takes over while pending, with localBounds equal to our WrittenBounds!
            h.SimulateExternalTakeover("skirt [soft body garment follow]", matchWrittenBounds: true);
            StepGateOutcome takeoverGate = h.StepFrame(visible: false, forceResetResidual: false, hasCandidate: false, frameLocalDeltas: null);
            // Re-show and FK notifications after takeover must NOT write or return to Rest
            h.StepFrame(visible: true, forceResetResidual: false, hasCandidate: false, frameLocalDeltas: null);
            h.SetPaused(true);
            h.SetPaused(false);

            bool revokedCleanly =
                takeoverGate == StepGateOutcome.ReturnInvalidOrSuspended &&
                !h.State.IsValid &&
                h.State.Phase == DeformDisplayPhase.Suspended &&
                !h.State.PendingDisplayReset &&
                h.OriginalUploadCalls == origBefore &&
                h.BoundsWriteCalls == boundsBefore &&
                h.ExternalMeshWriteCalls == 0 &&
                h.ExternalBoundsWriteCalls == 0 &&
                h.SwapToOriginalCalls == 0 &&
                h.SwapToCloneCalls == 0;

            Ae("ae3-hidden-reset-then-external-x-zero-writes", hiddenPendingOk && revokedCleanly);
            SkirtMeshCloneLease.PurgeRetiredClonesIfSafe("ae3");
        }

        // 5b) Hidden forceResetResidual -> self-owned FK pause (<=1 restore, clears pending, detaches D) -> resume (0 double-restore) -> re-show
        {
            var h = new RecordingDeformDisplayHarness(2, hasTangents: false);
            h.StepFrame(true, false, true, new[] { new Vec3f(0.01f, 0f, 0f), Vec3f.Zero });

            h.StepFrame(visible: false, forceResetResidual: true, hasCandidate: false, frameLocalDeltas: null);
            bool pendingSet = h.State.PendingDisplayReset && h.State.OriginalUploads == 0;

            h.SetPaused(true);
            bool pausedRestoredOnce =
                h.State.IsPaused &&
                !h.State.PendingDisplayReset &&
                !h.State.MeshHasNonZeroUpload &&
                !h.State.DisplayingClone &&
                h.State.OriginalUploads == 1 && h.OriginalUploadCalls == 1 &&
                h.SwapToOriginalCalls == 1 &&
                ReferenceEquals(h.Smr.sharedMesh, h.OriginalMesh) &&
                Math.Abs(h.SmrLocalBounds - h.OriginalBounds) <= 1e-6f;

            h.SetPaused(false);
            bool resumedNoDoubleRestore =
                !h.State.IsPaused &&
                h.State.DisplayingClone &&
                h.State.OriginalUploads == 1 && h.OriginalUploadCalls == 1 &&
                h.SwapToCloneCalls == 1 &&
                ReferenceEquals(h.Smr.sharedMesh, h.Clone);

            h.StepFrame(visible: true, forceResetResidual: false, hasCandidate: false, frameLocalDeltas: null);
            bool reshowNoDoubleRestore =
                h.State.Phase == DeformDisplayPhase.Rest &&
                h.State.OriginalUploads == 1 && h.OriginalUploadCalls == 1 &&
                h.MaxLocalOffsetMm == 0f;

            Ae("ae3-hidden-reset-self-owned-fk-pause-no-double-restore",
                pendingSet && pausedRestoredOnce && resumedNoDoubleRestore && reshowNoDoubleRestore);
            h.ReleasePublication();
        }

        // 5c) Hidden forceResetResidual -> normal re-show restores once after ownership verification
        {
            var h = new RecordingDeformDisplayHarness(2, hasTangents: false);
            h.StepFrame(true, false, true, new[] { new Vec3f(0.01f, 0f, 0f), Vec3f.Zero });

            h.StepFrame(visible: false, forceResetResidual: true, hasCandidate: false, frameLocalDeltas: null);
            h.StepFrame(visible: false, forceResetResidual: false, hasCandidate: false, frameLocalDeltas: null);
            bool stillPending = h.State.PendingDisplayReset && h.State.OriginalUploads == 0;

            StepGateOutcome reshowGate = h.StepFrame(visible: true, forceResetResidual: false, hasCandidate: false, frameLocalDeltas: null);
            bool reshowRestored =
                reshowGate == StepGateOutcome.ProceedAfterPendingReset &&
                !h.State.PendingDisplayReset &&
                h.State.Phase == DeformDisplayPhase.Rest &&
                h.State.OriginalUploads == 1 && h.OriginalUploadCalls == 1 &&
                h.State.RestSkips == 0 &&
                Math.Abs(h.SmrLocalBounds - h.OriginalBounds) <= 1e-6f &&
                h.MaxLocalOffsetMm == 0f;

            h.StepFrame(visible: true, forceResetResidual: false, hasCandidate: false, frameLocalDeltas: null);
            bool nextFrameRestSkip = h.State.OriginalUploads == 1 && h.State.RestSkips == 1;

            Ae("ae3-hidden-reset-normal-reshow", stillPending && reshowRestored && nextFrameRestSkip);
            h.ReleasePublication();
        }

        // 6) FK double-notify, resume distinctions (no-D / Wc / already resumed / X during pause), post-loss FK, external matching Bounds
        {
            // 6a: Double pause & double resume with D created
            var h = new RecordingDeformDisplayHarness(2, hasTangents: false);
            h.StepFrame(true, false, true, new[] { new Vec3f(0.01f, 0f, 0f), Vec3f.Zero });
            h.SetPaused(false); // resume when not paused -> no-op
            bool noOpResumeBeforePause = !h.State.IsPaused && h.SwapToCloneCalls == 0 && h.OriginalUploadCalls == 0;
            h.SetPaused(true);
            h.SetPaused(true); // double pause -> single restore, single swap
            int boundsAfterPause = h.BoundsWriteCalls;
            bool doublePauseOk = h.State.IsPaused && h.OriginalUploadCalls == 1 && h.SwapToOriginalCalls == 1;
            h.SetPaused(false);
            h.SetPaused(false); // double resume -> single swap
            bool doubleResumeOk = !h.State.IsPaused && h.SwapToCloneCalls == 1 && h.OriginalUploadCalls == 1 && h.BoundsWriteCalls == boundsAfterPause;
            h.ReleasePublication();

            // 6b: No-D with Wc displayed -> pause & resume keep Wc with 0 swaps & 0 uploads
            var hw = new RecordingDeformDisplayHarness(2, hasTangents: false, withWeightClone: true);
            Mesh wc = hw.OriginalMesh;
            hw.SetPaused(true);
            hw.SetPaused(false);
            bool wcNoCloneOk =
                !hw.State.HasClone && !hw.State.IsPaused && hw.State.IsValid &&
                hw.SwapToOriginalCalls == 0 && hw.SwapToCloneCalls == 0 &&
                hw.OriginalUploadCalls == 0 && ReferenceEquals(hw.Smr.sharedMesh, wc);
            hw.ReleasePublication();

            // 6c: External X arrives during FK pause with matching WrittenBounds -> resume suspends with 0 external writes
            var hx = new RecordingDeformDisplayHarness(2, hasTangents: false);
            hx.StepFrame(true, false, true, new[] { new Vec3f(0.01f, 0f, 0f), Vec3f.Zero });
            hx.SetPaused(true);
            int boundsBeforeX = hx.BoundsWriteCalls;
            hx.SimulateExternalTakeover("skirt [C2 external]", matchWrittenBounds: true);
            hx.SetPaused(false);
            hx.SetPaused(true);
            bool xDuringPauseOk =
                !hx.State.IsValid && hx.State.Phase == DeformDisplayPhase.Suspended &&
                hx.SwapToCloneCalls == 0 && hx.BoundsWriteCalls == boundsBeforeX &&
                hx.ExternalBoundsWriteCalls == 0 && hx.ExternalMeshWriteCalls == 0;

            // 6d: External X before ReleasePublication with matching WrittenBounds -> 0 bounds writes, stays Suspended
            var hb = new RecordingDeformDisplayHarness(2, hasTangents: false);
            hb.StepFrame(true, false, true, new[] { new Vec3f(0.01f, 0f, 0f), Vec3f.Zero });
            int hbBoundsBefore = hb.BoundsWriteCalls;
            hb.SimulateExternalTakeover("skirt [soft body]", matchWrittenBounds: true);
            bool releasedClean = hb.ReleasePublication();
            hb.SetPaused(true);
            hb.SetPaused(false);
            hb.StepFrame(true, false, false, null);
            bool externalMatchingBoundsProtected =
                !releasedClean &&
                !hb.State.IsValid && hb.State.Phase == DeformDisplayPhase.Suspended &&
                hb.BoundsWriteCalls == hbBoundsBefore && hb.ExternalBoundsWriteCalls == 0;

            Ae("ae3-fk-double-notify-wc-no-d-and-bounds-protection",
                noOpResumeBeforePause && doublePauseOk && doubleResumeOk && wcNoCloneOk &&
                xDuringPauseOk && externalMatchingBoundsProtected);
            SkirtMeshCloneLease.PurgeRetiredClonesIfSafe("ae3");
        }

        // 7) BlendShape change during Rest: no contact => no clone & 0 uploads; contact => creates clone & uploads
        {
            var h = new RecordingDeformDisplayHarness(2, hasTangents: false);
            // Rest + BlendShape change, no contact
            h.StepFrame(true, false, hasCandidate: false, frameLocalDeltas: null, blendShapeChanged: true);
            bool restBlendNoContact =
                !h.State.HasClone && h.Clone == null &&
                h.State.WorkUploads == 0 && h.State.OriginalUploads == 0 &&
                !h.State.ForceUploadOnce && h.State.Phase == DeformDisplayPhase.Rest;

            // Rest + BlendShape change, candidate exists but final deformation == 0
            h.StepFrame(true, false, hasCandidate: true, frameLocalDeltas: null, blendShapeChanged: true);
            bool restBlendZeroFinal =
                !h.State.HasClone && h.Clone == null &&
                h.State.WorkUploads == 0 && h.State.OriginalUploads == 0 &&
                h.State.Phase == DeformDisplayPhase.Rest;

            // Rest + BlendShape shifts vertex into contact -> creates clone and uploads once
            var delta = new[] { new Vec3f(0.005f, 0f, 0f), Vec3f.Zero };
            h.StepFrame(true, false, hasCandidate: true, frameLocalDeltas: delta, blendShapeChanged: true);
            bool restBlendWithContact =
                h.State.HasClone && h.Clone != null &&
                h.State.WorkUploads == 1 && h.State.Phase == DeformDisplayPhase.Active &&
                Math.Abs((h.DisplayedVertices[0].X - h.OrigVertices[0].X) - 0.005f) <= 1e-6f;

            Ae("ae3-rest-blendshape-no-contact-vs-contact", restBlendNoContact && restBlendZeroFinal && restBlendWithContact);
            h.ReleasePublication();
        }

        // 8) Settled BlendShape change, Tangent ON->OFF (prev dirty 1 restore then settle)->ON, failed upload keeps TangentUploaded, dirty retention across Rest, no-tangent mesh
        {
            // 8a: Settled BlendShape change uploads once then settles
            var h = new RecordingDeformDisplayHarness(2, hasTangents: true);
            var delta0 = new[] { new Vec3f(0.008f, 0f, 0f), Vec3f.Zero };
            h.StepFrame(true, false, true, delta0, wantTangents: true);
            h.StepFrame(true, false, true, delta0, wantTangents: true); // Settled
            bool settledStart = h.State.Phase == DeformDisplayPhase.Settled && h.State.WorkUploads == 1 && h.State.TangentUploaded;

            h.StepFrame(true, false, true, delta0, wantTangents: true, blendShapeChanged: true);
            bool blendForcedOnce = h.State.WorkUploads == 2 && h.State.Phase == DeformDisplayPhase.Active && !h.State.ForceUploadOnce;
            h.StepFrame(true, false, true, delta0, wantTangents: true, blendShapeChanged: false);
            bool blendResettled = h.State.WorkUploads == 2 && h.State.Phase == DeformDisplayPhase.Settled;

            // 8b: Settled Tangent ON -> OFF restores previous dirty tangent to original & uploads once, then settles
            int tanBeforeOff = h.TangentUploadCalls;
            h.StepFrame(true, false, true, delta0, wantTangents: false);
            bool tangentOffOnce =
                h.State.WorkUploads == 3 &&
                h.TangentUploadCalls == tanBeforeOff + 1 &&
                !h.State.TangentUploaded &&
                Math.Abs(h.DisplayedTangents[0] - h.OrigTangents[0]) <= 1e-6f &&
                Math.Abs(h.DisplayedTangents[1] - h.OrigTangents[1]) <= 1e-6f;

            h.StepFrame(true, false, true, delta0, wantTangents: false);
            bool tangentOffSettled =
                h.State.WorkUploads == 3 &&
                h.TangentUploadCalls == tanBeforeOff + 1 &&
                h.State.Phase == DeformDisplayPhase.Settled;

            // 8c: Tangent OFF -> ON uploads rotated tangents once, then settles
            h.StepFrame(true, false, true, delta0, wantTangents: true);
            bool tangentOnOnce =
                h.State.WorkUploads == 4 &&
                h.TangentUploadCalls == tanBeforeOff + 2 &&
                h.State.TangentUploaded &&
                Math.Abs(h.DisplayedTangents[0] - 2.5f) <= 1e-6f;
            h.StepFrame(true, false, true, delta0, wantTangents: true);
            bool tangentOnSettled = h.State.WorkUploads == 4 && h.State.Phase == DeformDisplayPhase.Settled;

            // 8d: Dirty vertex list retained across Rest -> next deformation on vertex 1 clears stale vertex 0
            h.StepFrame(true, true, false, null, wantTangents: true); // Rest via UploadOriginalMesh
            bool dirtyRetainedAcrossRest = h.State.DirtyVertsPendingRestore && h.State.Phase == DeformDisplayPhase.Rest;
            var delta1 = new[] { Vec3f.Zero, new Vec3f(0.006f, 0f, 0f) };
            h.StepFrame(true, false, true, delta1, wantTangents: false);
            bool vertex0RestoredCleanly =
                Math.Abs(h.DisplayedVertices[0].X - h.OrigVertices[0].X) <= 1e-6f &&
                Math.Abs(h.DisplayedTangents[0] - h.OrigTangents[0]) <= 1e-6f &&
                Math.Abs((h.DisplayedVertices[1].X - h.OrigVertices[1].X) - 0.006f) <= 1e-6f;
            h.ReleasePublication();

            // 8e: Failed upload during ON->OFF keeps old TangentUploaded until upload succeeds
            var hf = new RecordingDeformDisplayHarness(2, hasTangents: true);
            hf.StepFrame(true, false, true, delta0, wantTangents: true);
            hf.StepFrame(true, false, true, delta0, wantTangents: true);
            hf.FailOwnershipBeforeWorkUpload = true;
            hf.StepFrame(true, false, true, delta0, wantTangents: false);
            bool failedUploadKeptOldTangent =
                hf.ObservedTangentUploadedBeforeFailedUpload &&
                hf.State.Phase == DeformDisplayPhase.Suspended &&
                hf.ExternalMeshWriteCalls == 0;

            // 8f: Mesh WITHOUT tangents -> toggling wantTangents ON/OFF never forces uploads
            var hnt = new RecordingDeformDisplayHarness(2, hasTangents: false);
            hnt.StepFrame(true, false, true, delta0, wantTangents: false);
            hnt.StepFrame(true, false, true, delta0, wantTangents: false); // Settled
            long worksBeforeToggle = hnt.State.WorkUploads;
            hnt.StepFrame(true, false, true, delta0, wantTangents: true);
            hnt.StepFrame(true, false, true, delta0, wantTangents: false);
            hnt.StepFrame(true, false, true, delta0, wantTangents: true);
            bool noTangentMeshZeroToggleUploads =
                hnt.State.WorkUploads == worksBeforeToggle &&
                hnt.TangentUploadCalls == 0 &&
                hnt.State.Phase == DeformDisplayPhase.Settled &&
                !hnt.State.TangentUploaded;
            hnt.ReleasePublication();

            Ae("ae3-settled-blendshape-tangent-on-off-on-dirty-and-no-tangent",
                settledStart && blendForcedOnce && blendResettled &&
                tangentOffOnce && tangentOffSettled && tangentOnOnce && tangentOnSettled &&
                dirtyRetainedAcrossRest && vertex0RestoredCleanly &&
                failedUploadKeptOldTangent && noTangentMeshZeroToggleUploads);
            SkirtMeshCloneLease.PurgeRetiredClonesIfSafe("ae3");
        }

        // 9) Grab release, 60F static post-upload 0 extra uploads, stats consistency, and section (i) non-regression
        {
            var h = new RecordingDeformDisplayHarness(2, hasTangents: false);
            var grabDelta = new[] { new Vec3f(0.008f, 0f, 0f), Vec3f.Zero };
            h.StepFrame(true, false, true, grabDelta, fallbackCount: 2);
            h.StepFrame(true, false, true, grabDelta, fallbackCount: 2); // Settled

            // Grab cleared with slight sub-threshold shift -> ForceUploadOnce ensures 1 refresh
            h.State.NoteGrabCleared();
            var postGrabDelta = new[] { new Vec3f(0.00802f, 0f, 0f), Vec3f.Zero };
            h.StepFrame(true, false, true, postGrabDelta, fallbackCount: 0);
            bool grabReleaseRefreshed =
                h.State.WorkUploads == 2 &&
                !h.State.ForceUploadOnce &&
                h.State.Phase == DeformDisplayPhase.Active &&
                h.InverseFallbackCount == 0 &&
                Math.Abs((h.DisplayedVertices[0].X - h.OrigVertices[0].X) - 0.00802f) <= 1e-6f;

            // 60F static hold after initial/grab upload -> 0 extra uploads
            for (int f = 0; f < 60; f++)
            {
                h.StepFrame(true, false, true, postGrabDelta);
            }
            bool static60ZeroExtra =
                h.State.WorkUploads == 2 &&
                h.State.Phase == DeformDisplayPhase.Settled;

            // Grab release to 0 -> 1 OriginalUpload, all stats zeroed
            h.State.NoteGrabCleared();
            h.StepFrame(true, false, hasCandidate: true, frameLocalDeltas: null);
            bool grabToRestOk =
                h.State.OriginalUploads == 1 &&
                h.State.Phase == DeformDisplayPhase.Rest &&
                h.MaxLocalOffsetMm == 0f && h.MaxWorldOffsetMm == 0f &&
                h.InverseFallbackCount == 0 && h.ActiveVertexCount == 0;

            // Section (i) ShouldSkipUpload compatibility non-regression
            var local = new[] { new Vec3f(0.02f, 0f, 0f), new Vec3f(0f, -0.01f, 0f) };
            var uploaded = new[] { new Vec3f(0.02f - 4e-5f, 0f, 0f), new Vec3f(0f, -0.01f, 0f) };
            bool compatSkipBelow = SkirtSurfaceSolver.ShouldSkipUpload(local, uploaded, 2, Ae3SettleSkipThreshold);
            local[0] = new Vec3f(0.02f + 6e-5f, 0f, 0f);
            uploaded[0] = new Vec3f(0.02f, 0f, 0f);
            bool compatNoSkipAbove = !SkirtSurfaceSolver.ShouldSkipUpload(local, uploaded, 2, Ae3SettleSkipThreshold);

            Ae("ae3-grab-release-60f-static-stats-and-compat-i",
                grabReleaseRefreshed && static60ZeroExtra && grabToRestOk &&
                compatSkipBelow && compatNoSkipAbove);
            h.ReleasePublication();
        }
    }
}
