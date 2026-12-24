using System;
using V = System.Numerics.Vector3;
using Q = System.Numerics.Quaternion;

namespace UnityEngine
{
    public partial class Transform
    {
        public string name = "offline_test";
        public Vector3 position, localPosition, localScale = Vector3.one;
        public Quaternion rotation = Quaternion.identity, localRotation = Quaternion.identity;
        public Vector3 up => rotation * Vector3.up;
        public Vector3 forward => rotation * Vector3.forward;
        public Vector3 right => rotation * Vector3.right;
        public Matrix4x4 worldToLocalMatrix => Matrix4x4.Translation(-position);
        public Matrix4x4 localToWorldMatrix => Matrix4x4.Translation(position);
    }

    public static class Time
    {
        public static int frameCount = 1;
        public static int captureFramerate;
        public static float deltaTime = 1f / 60f;
        public static float unscaledTime => frameCount / 60f;
    }

    public static class Mathf
    {
        public const float Rad2Deg = 180f / MathF.PI;
        public const float Deg2Rad = MathF.PI / 180f;
        public static float Clamp(float x, float l, float h) => x < l ? l : x > h ? h : x;
        public static int Clamp(int x, int l, int h) => x < l ? l : x > h ? h : x;
        public static float Clamp01(float x) => Clamp(x, 0f, 1f);
        public static float Min(float a, float b) => MathF.Min(a, b);
        public static float Max(float a, float b) => MathF.Max(a, b);
        public static int Min(int a, int b) => Math.Min(a, b);
        public static int Max(int a, int b) => Math.Max(a, b);
        public static float Acos(float x) => MathF.Acos(x);
        public static float Abs(float x) => MathF.Abs(x);
        public static float Atan2(float y, float x) => MathF.Atan2(y, x);
        public static float Sin(float x) => MathF.Sin(x);
        public static float Cos(float x) => MathF.Cos(x);
        public static float Sqrt(float x) => MathF.Sqrt(x);
        public static float Exp(float x) => MathF.Exp(x);
        public static int RoundToInt(float x) => (int)MathF.Round(x);
        public static float Pow(float x, float y) => MathF.Pow(x, y);
        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
        public static float SmoothStep(float a, float b, float t)
        {
            t = Clamp01(t);
            return Lerp(a, b, t * t * (3f - 2f * t));
        }
    }

    public struct Vector3
    {
        public float x, y, z;
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public V Vec => new V(x, y, z);
        public static Vector3 Of(V v) => new Vector3(v.X, v.Y, v.Z);
        public static Vector3 zero => default(Vector3);
        public static bool operator ==(Vector3 a, Vector3 b) => (a - b).sqrMagnitude < 1e-10f;
        public static bool operator !=(Vector3 a, Vector3 b) => !(a == b);
        public override int GetHashCode() => Vec.GetHashCode();
        public override bool Equals(object o) => o is Vector3 v && Vec.Equals(v.Vec);
        public static Vector3 one => new Vector3(1f, 1f, 1f);
        public static Vector3 up => new Vector3(0f, 1f, 0f);
        public static Vector3 down => new Vector3(0f, -1f, 0f);
        public static Vector3 right => new Vector3(1f, 0f, 0f);
        public static Vector3 forward => new Vector3(0f, 0f, 1f);
        public float sqrMagnitude => x * x + y * y + z * z;
        public float magnitude => MathF.Sqrt(sqrMagnitude);
        public Vector3 normalized => magnitude > 1e-5f ? this / magnitude : zero;
        public void Normalize() { this = normalized; }
        public static Vector3 operator +(Vector3 a, Vector3 b) => new Vector3(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new Vector3(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vector3 operator -(Vector3 a) => new Vector3(-a.x, -a.y, -a.z);
        public static Vector3 operator *(Vector3 a, float b) => new Vector3(a.x * b, a.y * b, a.z * b);
        public static Vector3 operator *(float b, Vector3 a) => a * b;
        public static Vector3 operator /(Vector3 a, float b) => new Vector3(a.x / b, a.y / b, a.z / b);
        public static float Dot(Vector3 a, Vector3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
        public static Vector3 Cross(Vector3 a, Vector3 b) => Of(V.Cross(a.Vec, b.Vec));
        public static Vector3 Max(Vector3 a, Vector3 b) => Of(V.Max(a.Vec, b.Vec));
        public static Vector3 Min(Vector3 a, Vector3 b) => Of(V.Min(a.Vec, b.Vec));
        public static Vector3 Lerp(Vector3 a, Vector3 b, float t) => a + (b - a) * Mathf.Clamp01(t);
        public static float Angle(Vector3 a, Vector3 b)
        {
            float d = MathF.Sqrt(a.sqrMagnitude * b.sqrMagnitude);
            return d < 1e-15f ? 0f : MathF.Acos(Mathf.Clamp(Dot(a, b) / d, -1f, 1f)) * Mathf.Rad2Deg;
        }
        public override string ToString() => $"({x:F6},{y:F6},{z:F6})";
    }

    public struct Quaternion
    {
        Q _v;
        public float w => _v.W;
        Quaternion(Q value) { _v = value; }
        public static Quaternion identity => new Quaternion(Q.Identity);
        public static Quaternion Inverse(Quaternion q) => new Quaternion(Q.Inverse(q._v));
        public static Quaternion operator *(Quaternion a, Quaternion b) => new Quaternion(a._v * b._v);
        public static Vector3 operator *(Quaternion q, Vector3 b) => Vector3.Of(V.Transform(b.Vec, q._v));
        public static Quaternion AngleAxis(float angle, Vector3 axis)
        {
            var n = axis.normalized;
            if (n.sqrMagnitude < 1e-10f) return identity;
            return new Quaternion(Q.CreateFromAxisAngle(n.Vec, angle * Mathf.Deg2Rad));
        }
        public static Quaternion Slerp(Quaternion a, Quaternion b, float t) => new Quaternion(Q.Slerp(a._v, b._v, Mathf.Clamp01(t)));
        public static float Angle(Quaternion a, Quaternion b) => 2f * MathF.Acos(MathF.Min(1f, MathF.Abs(Q.Dot(a._v, b._v)))) * Mathf.Rad2Deg;
        public static Quaternion FromToRotation(Vector3 a, Vector3 b) => AngleAxis(Vector3.Angle(a, b), Vector3.Cross(a, b));
        public void ToAngleAxis(out float angle, out Vector3 axis)
        {
            angle = 2f * MathF.Acos(Mathf.Clamp(w, -1f, 1f)) * Mathf.Rad2Deg;
            axis = new Vector3(_v.X, _v.Y, _v.Z).normalized;
        }
        public static Quaternion LookRotation(Vector3 d) => throw new NotSupportedException();
        public static Quaternion Euler(float x, float y, float z) =>
            AngleAxis(y, Vector3.up) * AngleAxis(x, Vector3.right) * AngleAxis(z, Vector3.forward);
    }

    public struct Plane
    {
        public Vector3 normal;
        float _distance;
        public void SetNormalAndPosition(Vector3 n, Vector3 p) { normal = n.normalized; _distance = -Vector3.Dot(normal, p); }
        public float GetDistanceToPoint(Vector3 p) => Vector3.Dot(normal, p) + _distance;
    }

    public struct Ray
    {
        public Vector3 origin, direction;
        public Ray(Vector3 o, Vector3 d) { origin = o; direction = d.normalized; }
        public Vector3 GetPoint(float t) => origin + direction * t;
    }

    public struct Matrix4x4
    {
        public float m00, m01, m02, m03, m10, m11, m12, m13, m20, m21, m22, m23;
        public static Matrix4x4 identity => new Matrix4x4 { m00 = 1f, m11 = 1f, m22 = 1f };
        public static Matrix4x4 Translation(Vector3 p) => new Matrix4x4 { m00 = 1f, m11 = 1f, m22 = 1f, m03 = p.x, m13 = p.y, m23 = p.z };
        Vector3 Offset => new Vector3(m03, m13, m23);
        public static Matrix4x4 operator *(Matrix4x4 a, Matrix4x4 b) => Translation(a.Offset + b.Offset);
        public float determinant => 1f;
        public Vector3 MultiplyPoint3x4(Vector3 p) => p + Offset;
        public static Matrix4x4 LookAt(Vector3 from, Vector3 to, Vector3 up)
        {
            var z = (to - from).normalized;
            if (z.sqrMagnitude < 1e-10f) z = Vector3.forward;
            var x = Vector3.Cross(up, z).normalized;
            if (x.sqrMagnitude < 1e-10f) x = Vector3.right;
            var y = Vector3.Cross(z, x);
            return new Matrix4x4
            {
                m00 = x.x, m01 = y.x, m02 = z.x, m03 = from.x,
                m10 = x.y, m11 = y.y, m12 = z.y, m13 = from.y,
                m20 = x.z, m21 = y.z, m22 = z.z, m23 = from.z
            };
        }
        public Matrix4x4 inverse => Translation(-Offset);
        public Vector3 MultiplyPoint(Vector3 p) => throw new NotSupportedException();
    }

    public struct Bounds
    {
        public Vector3 min, max, center, size;
        public void Expand(float amount) { size += Vector3.one * amount; }
    }

    public struct Color
    {
        public static Color cyan, black, white, red, blue, gray, green;
        public Color(float r, float g, float b, float a) { }
    }

    public static class Gizmos
    {
        public static Color color;
        public static Matrix4x4 matrix;
        public static void DrawSphere(Vector3 a, float b) => throw new NotSupportedException();
        public static void DrawLine(Vector3 a, Vector3 b) => throw new NotSupportedException();
    }
}

namespace SPCR
{
    using UnityEngine;

    public partial class SPCRJointDynamicsCollider
    {
        public enum ColliderForce { Off, Push, Pull }
        public bool isActiveAndEnabled = true;
        public bool _IsInverseCollider;
        public bool _MonitorPoseSnap;
        public Transform transform = new Transform();
        public float RadiusRaw;
        public float RadiusTailScaleRaw = 1f;
        public float HeightRaw;
        public float FrictionRaw;
        public ColliderForce _SurfaceColliderForce;
    }

    public class SPCRJointDynamicsPointGrabber
    {
        public bool isActiveAndEnabled;
        public bool IsEnabled;
        public float Radius;
        public float Force;
        public Transform RefTransform;
    }

    public class SPCRJointDynamicsPoint
    {
        public int _Index;
    }

    public partial class SPCRJointDynamicsController
    {
        public enum ConstraintType
        {
            Structural_Vertical,
            Structural_Horizontal,
            Shear,
            Bending_Vertical,
            Bending_Horizontal
        }

        public enum eExecutionOrder
        {
            Default,
            AfterDefault
        }

        public class SPCRJointDynamicsSurfaceFace
        {
            public SPCRJointDynamicsPoint PointA, PointB, PointC, PointD;
        }
    }
}
