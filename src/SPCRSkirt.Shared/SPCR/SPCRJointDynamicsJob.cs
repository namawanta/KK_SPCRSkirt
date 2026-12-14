/*
 * MIT License
 *  Copyright (c) 2018 SPARKCREATIVE
 *
 *  Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:
 *  The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.
 *  THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
 *
 *  @author Hiromoto Noriyuki <hiromoto.noriyuki@spark-creative.co.jp>
 *          Nakajima Satoru <nakajima.satoru@spark-creative.co.jp>
 *          Piyush Nitnaware <nitnaware.piyush@spark-creative.co.jp>
*/

// #define ENABLE_BURST
#if KKS
#define ENABLE_JOBSYSTEM
#endif

using System;
using SPCRSkirt.Core;
using UnityEngine;
#if ENABLE_JOBSYSTEM
using UnityEngine.Jobs;
using Unity.Collections;
using Unity.Jobs;
#else
using SPCR.KKCompat;
#endif//ENABLE_JOBSYSTEM

namespace SPCR
{
    public class SPCRJointDynamicsJob
    {
        const float EPSILON = 0.001f;
        const float SQR_EPSILON = 1e-6f;

        public struct Point
        {
            public int Parent;
            public int Child;
            public int Depth;
            public int MovableLimitIndex;
            public int AppyInvertCollision;
            public int HasSingularParentScale;
            public float MovableLimitRadius;
            public float Weight;
            public float Mass;
            public float Resistance;
            public float Hardness;
            public float FrictionScale;
            public float SliderJointLength;
            public float FakeWavePower;
            public float FakeWaveFreq;
            public float ParentLength;
            public float StructuralShrinkVertical;
            public float StructuralStretchVertical;
            public float StructuralShrinkHorizontal;
            public float StructuralStretchHorizontal;
            public float ShearShrink;
            public float ShearStretch;
            public float BendingShrinkVertical;
            public float BendingStretchVertical;
            public float BendingShrinkHorizontal;
            public float BendingStretchHorizontal;
            public float WindForceScale;
            public float PointRadius;
            public float LimitPower;
            public Vector3 Gravity;
            public float GravityScale;
            public float AllShrinkScale;
            public float AllStretchScale;
            public int AllShrinkMask;
            public int AllStretchMask;
            public Vector3 BoneAxis;
            public Vector3 Position;
            public Vector3 Direction;
        }

        struct PointR
        {
            public int Parent;
            public int Child;
            public int Depth;
            public int AppyInvertCollision;
            public int HasSingularParentScale;
            public int MovableLimitIndex;
            public float MovableLimitRadius;
            public float Weight;
            public float Mass;
            public float Resistance;
            public float Hardness;
            public float FrictionScale;
            public float SliderJointLength;
            public float ParentLength;
            public float StructuralShrinkVertical;
            public float StructuralStretchVertical;
            public float StructuralShrinkHorizontal;
            public float StructuralStretchHorizontal;
            public float ShearShrink;
            public float ShearStretch;
            public float BendingShrinkVertical;
            public float BendingStretchVertical;
            public float BendingShrinkHorizontal;
            public float BendingStretchHorizontal;
            public float WindForceScale;
            public float FakeWavePower;
            public float FakeWaveFreq;
            public float ForceFadeRatio;
            public float PointRadius;
            public float LimitPower;
            public Vector3 Gravity;
            public float GravityScale;
            public float AllShrinkScale;
            public float AllStretchScale;
            public int AllShrinkMask;
            public int AllStretchMask;
            public Vector3 BoneAxis;
            public Vector3 InitialLocalScale;
            public Quaternion InitialLocalRotation;
            public Vector3 InitialLocalPosition;
        }

        struct PointRW
        {
            public Vector3 Position_ToTransform;
            public Vector3 Position_CurrentTransform;
            public Vector3 Position_PreviousTransform;
            public Vector3 Position_Current;
            public Vector3 Position_Previous;
            public Vector3 Direction_Previous;
            public Vector3 FakeWindDirection;
            public int GrabberIndex;
            public float GrabberDistance;
            public float Friction;
        }

        public struct Constraint
        {
            public int IsCollision;
            public SPCRJointDynamicsController.ConstraintType Type;
            public int IndexA;
            public int IndexB;
            public float Length;
        }

        struct ColliderR
        {
            public float Radius;
            public float RadiusTailScale;
            public float Height;
            public float Friction;
            public bool IsInverseCollider;
            public int MonitorPoseSnap;
            public SPCRJointDynamicsCollider.ColliderForce ForceType;
        }

        struct ColliderRW
        {
            public Vector3 Position_Current;
            public Vector3 Direction_Current;
            public Vector3 Position_CurrentTransform;
            public Vector3 Position_PreviousTransform;
            public Quaternion Direction_CurrentTransform;
            public Quaternion Direction_PreviousTransform;
            public Matrix4x4 WorldToLocal;
            public Bounds LocalBounds;
            public Vector3 WorldBoundsMin;
            public Vector3 WorldBoundsMax;
            public int ActiveBroadphase;
            public float Radius;
            public int Enabled;
        }

        void ComputeCapsule(Vector3 SrcPos, Quaternion SrcRot, float SrcHeight, out Vector3 Head, out Vector3 Direction)
        {
            var dir = SrcRot * (Vector3.up * SrcHeight);
            var head = SrcPos - (dir * 0.5f);

            Head = head;
            Direction = dir;
        }

        void ComputeCapsule_Pos(Vector3 SrcPos, Quaternion SrcRot, float SrcHeight, out Vector3 Head, out Vector3 Tail)
        {
            var dir = SrcRot * (Vector3.up * SrcHeight);
            var head = SrcPos - (dir * 0.5f);

            Head = head;
            Tail = head + dir;
        }

        struct GrabberR
        {
            public float Radius;
            public float Force;
        }

        struct GrabberRW
        {
            public int Enabled;
            public Vector3 Position;
        }

        public const int MaxGrabPins = 4;
        public const int AllStructuralVertical = SkirtGrabMath.MaskStructuralVertical;
        public const int AllStructuralHorizontal = SkirtGrabMath.MaskStructuralHorizontal;
        public const int AllShear = SkirtGrabMath.MaskShear;
        public const int AllBendingVertical = SkirtGrabMath.MaskBendingVertical;
        public const int AllBendingHorizontal = SkirtGrabMath.MaskBendingHorizontal;

        public struct GrabPinR
        {
            public int Active;
            public int PointIndex;
            public Vector3 TargetPosition;
            public float Weight;
            public float ReleaseHardnessScale;
        }

        public struct AngleLimitConfig
        {
            public float angleLimit;
            public bool limitFromRoot;
        }

        bool _bInitialized = false;
#if ENABLE_JOBSYSTEM
        JobHandle _hJob = default;
#endif//ENABLE_JOBSYSTEM
        Transform _RootBone;
        Quaternion _PreviousRootRotation;
        Vector3 _PreviousRootPosition;
        int _PointCount;
        int _MaxPointDepth;
        NativeArray<PointR> _PointsR;
        NativeArray<PointRW> _PointsRW;
        NativeArray<Vector3> _PointsP2T;
        NativeArray<Vector3> _MovableLimitTargets;
        NativeArray<Constraint> _Constraints;
        NativeArray<int> _SurfaceConstraints;

        Transform[] _PointTransforms;

        Transform[] _MovableLimitTargetTransforms;

        SPCRJointDynamicsCollider[] _RefColliders;
        Transform[] _CollidersTransforms;
        NativeArray<ColliderR> _CollidersR;
        NativeArray<ColliderRW> _CollidersRW;

        /// <summary>
        /// グループ別のコライダー有効判定フラグ（0/1）。
        /// 共有コライダープool（R2/R3）のため、<c>_RefColliders</c> の <c>isActiveAndEnabled</c>
        /// だけではグループごとの有効・無効を表現できない。
        /// <see cref="UpdateColliderParams"/> で設定した値を保持し、
        /// 同期処理（<c>Initialize</c> / <c>Simulation</c>）では上書きしない。
        /// </summary>
        private byte[] _ColliderGroupEnabled = new byte[0];

        Transform[] _FlatPlanesTransform;
        NativeArray<Plane> _FlatPlanes;

        SPCRJointDynamicsPointGrabber[] _RefGrabbers;
        NativeArray<GrabberR> _GrabbersR;
        NativeArray<GrabberRW> _GrabbersRW;
        NativeArray<GrabPinR> _GrabPins;
        AngleLimitConfig _AngleLockConfig;
        float _FakeWaveCounter;

        public static bool ForceMainThread = false;
        private float _lastStepTime;
        private int _lastSubSteps;
        private int _nanResetCount;
        private int _settleCount;
        private float _previousStepTime;
        private float _lastSettleTime = -10.0f;
        private NativeArray<int> _NanResetCounter;
        private readonly System.Collections.Generic.List<RaisedCapsuleInfo> _settleRaisedCapsules = new System.Collections.Generic.List<RaisedCapsuleInfo>();
        private bool[] _settleResolved;

        private struct RaisedCapsuleInfo
        {
            public Vector3 HipEnd;
            public Vector3 KneeEnd;
            public Vector3 ThighHorizDir;
            public float Radius;
            public float TailScale;
        }

        static bool IsFinite(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z)
                && !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);
        }

        public string GetDebugTelemetry()
        {
            if (!_bInitialized || !_PointsRW.IsCreated || _PointCount == 0)
            {
                return "Not initialized";
            }

            int tipIdx = Mathf.Min(3, _PointCount - 1);
            var rootRW = _PointsRW[0];
            var tipRW = _PointsRW[tipIdx];
            var tipR = (_PointsR.IsCreated && tipIdx < _PointsR.Length) ? _PointsR[tipIdx] : default(PointR);
            int cstCount = _Constraints.IsCreated ? _Constraints.Length : 0;
            Vector3 rootLive = (_PointTransforms != null && _PointTransforms[0] != null) ? _PointTransforms[0].position : Vector3.zero;
            Vector3 tipLive = (_PointTransforms != null && _PointTransforms[tipIdx] != null) ? _PointTransforms[tipIdx].position : Vector3.zero;
            float deltaTip = (tipRW.Position_Current - tipRW.Position_CurrentTransform).magnitude;

            string rootBoneName = _RootBone != null ? _RootBone.name : "null";

            return string.Format(
                "StepTime={0:F4} Sub={1} NaNResets={2} Settles={11} | Root Rest={3:F3} Live={4:F3} | Tip[{5}] Rest={6:F3} Sim={7:F3} Applied={8:F3} Live={9:F3} |Sim-Rest|={10:F4} | G=({12:F1},{13:F1},{14:F1}) H={15:F4} Lim={16:F0} Cst={17} RootBone={18}",
                _lastStepTime, _lastSubSteps, _nanResetCount,
                rootRW.Position_CurrentTransform, rootLive,
                tipIdx, tipRW.Position_CurrentTransform, tipRW.Position_Current, tipRW.Position_ToTransform, tipLive, deltaTip, _settleCount,
                tipR.Gravity.x, tipR.Gravity.y, tipR.Gravity.z, tipR.Hardness, _AngleLockConfig.angleLimit, cstCount, rootBoneName);
        }

        public bool DetectPoseSnap(Transform rootTransform, float maxRootDist, float maxRootAngleDeg, float maxColliderAngleDeg)
        {
            if (!_bInitialized || rootTransform == null) return false;
            if (Time.unscaledTime - _lastSettleTime < 0.35f) return false;

            if (maxRootDist > 0.0f && (rootTransform.position - _PreviousRootPosition).sqrMagnitude > maxRootDist * maxRootDist)
            {
                return true;
            }

            if (maxRootAngleDeg > 0.0f && Quaternion.Angle(rootTransform.rotation, _PreviousRootRotation) > maxRootAngleDeg)
            {
                return true;
            }

            if (maxColliderAngleDeg > 0.0f && _RefColliders != null && _CollidersR.IsCreated && _CollidersRW.IsCreated)
            {
                int len = Mathf.Min(_RefColliders.Length, _CollidersRW.Length);
                for (int i = 0; i < len; ++i)
                {
                    if (_CollidersR[i].MonitorPoseSnap == 0 || _CollidersR[i].Height <= EPSILON || _CollidersRW[i].Enabled == 0) continue;
                    var refCol = _RefColliders[i];
                    if (refCol == null || !refCol.isActiveAndEnabled) continue;
                    Vector3 curAxis = refCol.transform.rotation * Vector3.up;
                    Vector3 prevAxis = _CollidersRW[i].Direction_CurrentTransform * Vector3.up;
                    float axisAngle = Vector3.Angle(curAxis, prevAxis);
                    if (axisAngle > 90.0f) axisAngle = 180.0f - axisAngle;
                    if (axisAngle > maxColliderAngleDeg)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>true の場合 Settle の太もも持ち上げ（unbury）パスを抑止する。</summary>
        public bool DisableUnbury;

        public void Settle(
            Transform rootTransform,
            int settleSteps,
            float flareAngleDeg,
            float settleDamping,
            float constraintShrinkLimit,
            bool enableSurfaceCollision,
            float collisionScale,
            int relaxation,
            float ringAntiTwist = 0.35f)
        {
            if (!_bInitialized || rootTransform == null || _PointCount == 0) return;

            _settleCount++;
            _lastSettleTime = Time.unscaledTime;
            _previousStepTime = 0.0f;
            WaitJob();

            // 1. Restore initial local transforms (except scale) so fixed roots and rest positions reflect current character pose
            if (_PointTransforms != null && _PointsR.IsCreated)
            {
                for (int i = 0; i < _PointCount; ++i)
                {
                    var t = _PointTransforms[i];
                    if (t == null) continue;
                    var ptR = _PointsR[i];
                    t.localRotation = ptR.InitialLocalRotation;
                    t.localPosition = ptR.InitialLocalPosition;
                }
            }

            // 2. Capture current transform positions
            for (int i = 0; i < _PointCount; ++i)
            {
                Vector3 pos = _PointTransforms[i] != null ? _PointTransforms[i].position : Vector3.zero;
                var ptRW = _PointsRW[i];
                ptRW.Position_CurrentTransform = pos;
                ptRW.Position_PreviousTransform = pos;
                ptRW.Position_Current = pos;
                ptRW.Position_Previous = pos;
                ptRW.Friction = 0.0f;
                _PointsRW[i] = ptRW;
            }

            // 3. Sync colliders, flat planes, and movable limit targets
            if (_RefColliders != null && _CollidersR.IsCreated && _CollidersRW.IsCreated)
            {
                int len = Mathf.Min(_RefColliders.Length, _CollidersRW.Length);
                for (int i = 0; i < len; ++i)
                {
                    var src = _RefColliders[i];
                    var dst = _CollidersRW[i];
                    if (src != null)
                    {
                        var t = src.transform;
                        // グループ別の有効判定を優先する（共有コライダープool 対応）。
                        // UpdateColliderParams で一度も設定されていない場合は
                        // 従来どおりプロキシの活性で判定する。
                        bool groupEnabled = i < _ColliderGroupEnabled.Length
                            ? _ColliderGroupEnabled[i] != 0
                            : src.isActiveAndEnabled;
                        dst.Enabled = groupEnabled ? 1 : 0;
                        dst.Position_CurrentTransform = dst.Position_PreviousTransform = t.position;
                        dst.Direction_CurrentTransform = dst.Direction_PreviousTransform = t.rotation;
                        dst.WorldToLocal = t.worldToLocalMatrix;
                        ComputeCapsule(
                            dst.Position_CurrentTransform,
                            dst.Direction_CurrentTransform,
                            _CollidersR[i].Height,
                            out dst.Position_Current,
                            out dst.Direction_Current);
                    }
                    else
                    {
                        dst.Enabled = 0;
                    }
                    _CollidersRW[i] = dst;
                }
            }

            for (int i = 0; i < _FlatPlanesTransform?.Length; ++i)
            {
                var flatPlane = _FlatPlanesTransform[i];
                if (flatPlane == null) continue;
                var plane = new Plane();
                plane.SetNormalAndPosition(flatPlane.up, flatPlane.position);
                _FlatPlanes[i] = plane;
            }

            for (int i = 0; i < _MovableLimitTargetTransforms?.Length; ++i)
            {
                var limitTarget = _MovableLimitTargetTransforms[i];
                if (limitTarget == null) continue;
                _MovableLimitTargets[i] = limitTarget.position;
            }

            // 4. Compute waist center & skirt up axis from fixed roots and first child segments
            Vector3 waistCenter = Vector3.zero;
            int fixedCount = 0;
            Vector3 restDownSum = Vector3.zero;
            for (int i = 0; i < _PointCount; ++i)
            {
                if (_PointsR[i].Weight <= EPSILON)
                {
                    waistCenter += _PointsRW[i].Position_CurrentTransform;
                    fixedCount++;
                }
                else
                {
                    int parentIdx = _PointsR[i].Parent;
                    if (parentIdx >= 0 && parentIdx < _PointCount && _PointsR[parentIdx].Weight <= EPSILON)
                    {
                        restDownSum += _PointsRW[i].Position_CurrentTransform - _PointsRW[parentIdx].Position_CurrentTransform;
                    }
                }
            }
            if (fixedCount > 0)
            {
                waistCenter /= fixedCount;
            }
            else
            {
                waistCenter = rootTransform.position;
            }

            Vector3 skirtUp = restDownSum.sqrMagnitude > 1e-6f ? (-restDownSum.normalized) : Vector3.up;
            bool allowLift = Vector3.Dot(skirtUp, Vector3.up) > 0.25f;
            Vector3 upAxis = allowLift ? Vector3.up : skirtUp;

            // 5. Collect raised/horizontal thigh-like capsules (tilted > ~41 deg from vertical)
            _settleRaisedCapsules.Clear();
            if (allowLift && !DisableUnbury && _CollidersR.IsCreated && _CollidersRW.IsCreated)
            {
                for (int i = 0; i < _CollidersR.Length; ++i)
                {
                    if (_CollidersRW[i].Enabled == 0 || _CollidersR[i].MonitorPoseSnap == 0 || _CollidersR[i].IsInverseCollider || _CollidersR[i].Height <= EPSILON)
                        continue;

                    Vector3 capVec = _CollidersRW[i].Direction_Current;
                    float capLen = capVec.magnitude;
                    if (capLen <= EPSILON) continue;
                    Vector3 capAxis = capVec / capLen;
                    if (Mathf.Abs(Vector3.Dot(capAxis, upAxis)) >= 0.75f)
                        continue;

                    Vector3 head = _CollidersRW[i].Position_Current;
                    Vector3 tail = head + capVec;
                    bool headCloser = (head - waistCenter).sqrMagnitude <= (tail - waistCenter).sqrMagnitude;
                    Vector3 hipEnd = headCloser ? head : tail;
                    Vector3 kneeEnd = headCloser ? tail : head;

                    Vector3 horiz = kneeEnd - hipEnd;
                    horiz -= upAxis * Vector3.Dot(horiz, upAxis);
                    if (horiz.sqrMagnitude <= 1e-6f) horiz = rootTransform.forward;
                    horiz.Normalize();

                    _settleRaisedCapsules.Add(new RaisedCapsuleInfo
                    {
                        HipEnd = hipEnd,
                        KneeEnd = kneeEnd,
                        ThighHorizDir = horiz,
                        Radius = _CollidersR[i].Radius,
                        TailScale = _CollidersR[i].RadiusTailScale
                    });
                }
            }

            // 6. Rest-preserving directional unbury (no distortion when standing in T-pose)
            int steps;
            float settleStepTime;
            if (_settleRaisedCapsules.Count == 0)
            {
                steps = Mathf.Min(Mathf.Clamp(settleSteps, 1, 60), 8);
                settleStepTime = 0.016f;
            }
            else
            {
                if (_settleResolved == null || _settleResolved.Length < _PointCount)
                {
                    _settleResolved = new bool[_PointCount];
                }
                for (int i = 0; i < _PointCount; ++i)
                {
                    _settleResolved[i] = _PointsR[i].Weight <= EPSILON;
                }

                float extraLiftSin = Mathf.Sin(Mathf.Clamp(flareAngleDeg, 0.0f, 45.0f) * Mathf.Deg2Rad) * 0.25f;

                for (int pass = 0; pass < _PointCount; ++pass)
                {
                    bool anyUpdated = false;
                    for (int i = 0; i < _PointCount; ++i)
                    {
                        if (_settleResolved[i]) continue;
                        int p = _PointsR[i].Parent;
                        if (p < 0 || p >= _PointCount)
                        {
                            _settleResolved[i] = true;
                            continue;
                        }
                        if (!_settleResolved[p]) continue;

                        Vector3 parentPos = _PointsRW[p].Position_Current;
                        Vector3 candidate = parentPos + (_PointsRW[i].Position_CurrentTransform - _PointsRW[p].Position_CurrentTransform);
                        float candY = Vector3.Dot(candidate, upAxis);

                        bool overlapped = false;
                        float bestTopY = candY;
                        Vector3 bestThighHorizDir = Vector3.forward;

                        for (int c = 0; c < _settleRaisedCapsules.Count; ++c)
                        {
                            var rc = _settleRaisedCapsules[c];
                            if (Vector3.Dot(candidate - waistCenter, rc.ThighHorizDir) <= -0.02f)
                                continue;

                            Vector3 seg = rc.KneeEnd - rc.HipEnd;
                            Vector3 segH = seg - upAxis * Vector3.Dot(seg, upAxis);
                            float segHSqr = segH.sqrMagnitude;
                            Vector3 toCand = candidate - rc.HipEnd;
                            Vector3 toCandH = toCand - upAxis * Vector3.Dot(toCand, upAxis);
                            float t = segHSqr > 1e-6f ? Mathf.Clamp01(Vector3.Dot(toCandH, segH) / segHSqr) : 0.0f;

                            Vector3 q = Vector3.Lerp(rc.HipEnd, rc.KneeEnd, t);
                            Vector3 diff = candidate - q;
                            Vector3 diffH = diff - upAxis * Vector3.Dot(diff, upAxis);
                            float horizDist = diffH.magnitude;
                            float effR = rc.Radius * Mathf.Lerp(1.0f, rc.TailScale, t) + _PointsR[i].PointRadius + 0.015f;
                            float capTopY = Vector3.Dot(q, upAxis) + effR;

                            if (horizDist < effR + 0.04f && candY < capTopY)
                            {
                                if (!overlapped || capTopY > bestTopY)
                                {
                                    overlapped = true;
                                    bestTopY = capTopY;
                                    bestThighHorizDir = rc.ThighHorizDir;
                                }
                            }
                        }

                        if (overlapped)
                        {
                            float parentY = Vector3.Dot(parentPos, upAxis);
                            float segLen = Mathf.Max(_PointsR[i].ParentLength, 0.01f);
                            float dy = Mathf.Clamp(bestTopY - parentY, -segLen * 0.5f, segLen * 0.92f);
                            dy = Mathf.Max(dy, segLen * extraLiftSin);
                            dy = Mathf.Clamp(dy, -segLen * 0.5f, segLen * 0.92f);
                            float dh = Mathf.Sqrt(Mathf.Max(0.0f, segLen * segLen - dy * dy));
                            Vector3 horizDir = bestThighHorizDir;
                            Vector3 radial = parentPos - waistCenter;
                            radial -= upAxis * Vector3.Dot(radial, upAxis);
                            if (radial.sqrMagnitude > 1e-6f)
                            {
                                Vector3 blended = radial.normalized * 0.45f + bestThighHorizDir * 0.55f;
                                if (blended.sqrMagnitude > 1e-6f) horizDir = blended.normalized;
                            }
                            candidate = parentPos + upAxis * dy + horizDir * dh;
                        }

                        var ptRW = _PointsRW[i];
                        ptRW.Position_Current = candidate;
                        ptRW.Position_Previous = candidate;
                        ptRW.Friction = 0.0f;
                        _PointsRW[i] = ptRW;
                        _settleResolved[i] = true;
                        anyUpdated = true;
                    }
                    if (!anyUpdated) break;
                }

                steps = Mathf.Clamp(settleSteps, 1, 60);
                settleStepTime = 0.020f;
            }

            // 7. Synchronously settle cloth onto colliders with gravity + damped Verlet
            float clampedDamping = Mathf.Clamp(settleDamping, 0.3f, 0.98f);
            float clampedColScale = Mathf.Clamp01(collisionScale <= 0.0f ? 1.0f : collisionScale);
            int settleRelax = Mathf.Max(3, relaxation);

            for (int s = 0; s < steps; ++s)
            {
                var job = new JobExecuteSimulation();
                job.IsPaused = false;
                job.IsSettleMode = true;
                job.AllowAngleLimitInSettle = (s >= steps / 2);
                job.SettleDamping = clampedDamping;
                job.StepTime = settleStepTime;
                job.PreviousStepTime = 0.0f;
                job.SubSteps = 1;
                job.RootPosition = rootTransform.position;
                job.PreviousRootPosition = rootTransform.position;
                job.RootSlideLimit = -1.0f;
                job.RootRotation = rootTransform.rotation;
                job.PreviousRootRotation = rootTransform.rotation;
                job.RootRotateLimit = -1.0f;
                job.CollidersRW = _CollidersRW;
                job.CollidersR = _CollidersR;
                job.CollisionScale = clampedColScale;
                job.PointsP2T = _PointsP2T;
                job.PointsRW = _PointsRW;
                job.PointsR = _PointsR;
                job.GrabbersR = _GrabbersR;
                job.GrabbersRW = _GrabbersRW;
                job.GrabPins = _GrabPins;
                job.MovableLimitTargets = _MovableLimitTargets;
                job.WindForce = Vector3.zero;
                job.FlatPlanes = _FlatPlanes;
                job.EnableSurfaceCollision = enableSurfaceCollision;
                job.SurfaceConstraints = _SurfaceConstraints;
                job.Relaxation = settleRelax;
                job.ConstraintShrinkLimit = constraintShrinkLimit;
                job.Constraints = _Constraints;
                job.BlendRatio = 0.0f;
                job.IsFakeWave = false;
                job.FakeWaveSpeed = 0.0f;
                job.FakeWavePower = 0.0f;
                job.FakeWaveCounter = 0.0f;
                job.AngleLockConfig = _AngleLockConfig;
                job.MaxPointDepth = _MaxPointDepth;
                job.RingAntiTwist = ringAntiTwist;
                job.NanResetCounter = _NanResetCounter;
                job.Execute();
            }

            // 7. Zero residual velocity and apply settled pose immediately to transforms
            for (int i = 0; i < _PointCount; ++i)
            {
                var ptRW = _PointsRW[i];
                if (!IsFinite(ptRW.Position_Current))
                {
                    ptRW.Position_Current = ptRW.Position_CurrentTransform;
                }
                ptRW.Position_Previous = ptRW.Position_Current;
                ptRW.Position_ToTransform = ptRW.Position_Current;
                ptRW.Friction = 0.0f;
                _PointsRW[i] = ptRW;
                _PointsP2T[i] = ptRW.Position_Current;
            }

            _PreviousRootPosition = rootTransform.position;
            _PreviousRootRotation = rootTransform.rotation;

            var applyJob = new JobApplySimlationResult();
            applyJob.PointsR = _PointsR;
            applyJob.PointsRW = _PointsRW;
            applyJob.PointsP2T = _PointsP2T;
            applyJob.BlendRatio = 0.0f;
            JobSchedule(_PointTransforms, applyJob);
        }

        public bool IsInitialized => _bInitialized;
        public int ConstraintCount => _Constraints.IsCreated ? _Constraints.Length : 0;
        public int PointCount => _PointCount;
        public int ColliderCount => _CollidersR.IsCreated ? _CollidersR.Length : 0;

        public void UpdateColliderParams(int index, float radius, float height, float friction, bool isInverse, SPCRJointDynamicsCollider.ColliderForce forceType, bool enabled, float radiusTailScale = 1.0f)
        {
            if (!_bInitialized || !_CollidersR.IsCreated || !_CollidersRW.IsCreated) return;
            if (index < 0 || index >= _CollidersR.Length) return;

            var colR = _CollidersR[index];
            colR.Radius = radius;
            colR.RadiusTailScale = radiusTailScale;
            colR.Height = height;
            colR.Friction = friction;
            colR.IsInverseCollider = isInverse;
            colR.ForceType = forceType;
            _CollidersR[index] = colR;

            var colRW = _CollidersRW[index];
            colRW.Enabled = enabled ? 1 : 0;
            _CollidersRW[index] = colRW;

            // グループ別の有効判定を保持する（共有コライダープool 対応）。
            // 同期処理ではこの値が上書きされない。
            if (_ColliderGroupEnabled.Length != _CollidersR.Length)
            {
                var resized = new byte[_CollidersR.Length];
                Array.Copy(_ColliderGroupEnabled, resized, Math.Min(_ColliderGroupEnabled.Length, resized.Length));
                _ColliderGroupEnabled = resized;
            }
            _ColliderGroupEnabled[index] = enabled ? (byte)1 : (byte)0;
        }

        public void SetPointDynamicsRatio(int Index, float Ratio)
        {
            if (!_bInitialized) return;
            if (!_PointsR.IsCreated) return;

            var ptR = _PointsR[Index];
            ptR.ForceFadeRatio = Ratio;
            _PointsR[Index] = ptR;
        }

        public void SetGravityInPlace(Vector3 gravity)
        {
            if (!_bInitialized || !_PointsR.IsCreated) return;
            WaitJob();

            for (int i = 0; i < _PointCount; ++i)
            {
                var ptR = _PointsR[i];
                ptR.Gravity = gravity * ptR.GravityScale;
                _PointsR[i] = ptR;
            }
        }

        public void SetAllShrinkInPlace(float allShrink)
        {
            if (!_bInitialized || !_PointsR.IsCreated) return;
            WaitJob();

            for (int i = 0; i < _PointCount; ++i)
            {
                var ptR = _PointsR[i];
                SkirtGrabMath.ApplyAllConstraint(
                    allShrink, ptR.AllShrinkScale, ptR.AllShrinkMask,
                    ref ptR.StructuralShrinkVertical, ref ptR.StructuralShrinkHorizontal, ref ptR.ShearShrink,
                    ref ptR.BendingShrinkVertical, ref ptR.BendingShrinkHorizontal);
                _PointsR[i] = ptR;
            }
        }

        public void SetAllStretchInPlace(float allStretch)
        {
            if (!_bInitialized || !_PointsR.IsCreated) return;
            WaitJob();

            for (int i = 0; i < _PointCount; ++i)
            {
                var ptR = _PointsR[i];
                SkirtGrabMath.ApplyAllConstraint(
                    allStretch, ptR.AllStretchScale, ptR.AllStretchMask,
                    ref ptR.StructuralStretchVertical, ref ptR.StructuralStretchHorizontal, ref ptR.ShearStretch,
                    ref ptR.BendingStretchVertical, ref ptR.BendingStretchHorizontal);
                _PointsR[i] = ptR;
            }
        }

        public void SetGrabPins(GrabPinR[] pins)
        {
            if (!_bInitialized || !_GrabPins.IsCreated) return;
            WaitJob();

            int count = pins != null ? Mathf.Min(pins.Length, _GrabPins.Length) : 0;
            for (int i = 0; i < count; ++i)
            {
                _GrabPins[i] = pins[i];
            }
            for (int i = count; i < _GrabPins.Length; ++i)
            {
                _GrabPins[i] = default(GrabPinR);
            }
        }

        public bool Initialize(
            Transform RootBone,
            Point[] Points, Transform[] PointTransforms, Transform[] MovableLimitTargetTransforms,
            Constraint[][] Constraints,
            SPCRJointDynamicsCollider[] Colliders, SPCRJointDynamicsPointGrabber[] Grabbers,
            Transform[] FlatPlanes,
            SPCRJointDynamicsController.SPCRJointDynamicsSurfaceFace[] SurfaceConstraints,
            AngleLimitConfig AngleLockConfig)
        {
            Uninitialize();

            if (RootBone == null)
            {
                Debug.LogError("SPCRJointDynamics: RootBone is null!!!");
                return false;
            }

            _RootBone = RootBone;
            _PreviousRootRotation = _RootBone.rotation;
            _PreviousRootPosition = _RootBone.position;
            _PointCount = Points.Length;
            _PointTransforms = PointTransforms;
            _FlatPlanesTransform = FlatPlanes;
            _MovableLimitTargetTransforms = MovableLimitTargetTransforms;
            _AngleLockConfig = AngleLockConfig;
            _previousStepTime = 0.0f;

            try
            {
                _NanResetCounter = new NativeArray<int>(1, Allocator.Persistent, NativeArrayOptions.ClearMemory);
                _PointsR = new NativeArray<PointR>(_PointCount, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                _PointsRW = new NativeArray<PointRW>(_PointCount, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                _PointsP2T = new NativeArray<Vector3>(_PointCount, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);

                _MaxPointDepth = 0;
                for (int i = 0; i < Points.Length; ++i)
                {
                    var src = Points[i];

                    var ptR = new PointR();
                    var ptRW = new PointRW();

                    ptR.Parent = src.Parent;
                    ptR.Child = src.Child;
                    ptR.Depth = src.Depth;
                    if (src.Depth > _MaxPointDepth) _MaxPointDepth = src.Depth;

                    ptR.AppyInvertCollision = src.AppyInvertCollision;
                    ptR.MovableLimitIndex = src.MovableLimitIndex;
                    ptR.MovableLimitRadius = src.MovableLimitRadius;
                    ptR.Weight = src.Weight;
                    ptR.Mass = src.Mass;
                    ptR.Resistance = src.Resistance;
                    ptR.Hardness = src.Hardness;
                    ptR.FrictionScale = src.FrictionScale;

                    ptR.SliderJointLength = src.SliderJointLength * 0.5f;
                    ptR.ParentLength = src.ParentLength;

                    ptR.StructuralShrinkHorizontal = src.StructuralShrinkHorizontal * 0.5f;
                    ptR.StructuralStretchHorizontal = src.StructuralStretchHorizontal * 0.5f;
                    ptR.StructuralShrinkVertical = src.StructuralShrinkVertical * 0.5f;
                    ptR.StructuralStretchVertical = src.StructuralStretchVertical * 0.5f;
                    ptR.ShearShrink = src.ShearShrink * 0.5f;
                    ptR.ShearStretch = src.ShearStretch * 0.5f;
                    ptR.BendingShrinkHorizontal = src.BendingShrinkHorizontal * 0.5f;
                    ptR.BendingStretchHorizontal = src.BendingStretchHorizontal * 0.5f;
                    ptR.BendingShrinkVertical = src.BendingShrinkVertical * 0.5f;
                    ptR.BendingStretchVertical = src.BendingStretchVertical * 0.5f;
                    ptR.ForceFadeRatio = 0.0f;
                    ptR.PointRadius = src.PointRadius;
                    ptR.LimitPower = src.LimitPower;
                    ptR.HasSingularParentScale = src.HasSingularParentScale;

                    ptR.Gravity = src.Gravity;
                    ptR.GravityScale = src.GravityScale;
                    ptR.AllShrinkScale = src.AllShrinkScale;
                    ptR.AllStretchScale = src.AllStretchScale;
                    ptR.AllShrinkMask = src.AllShrinkMask;
                    ptR.AllStretchMask = src.AllStretchMask;
                    ptR.WindForceScale = src.WindForceScale;
                    ptR.FakeWavePower = src.FakeWavePower;
                    ptR.FakeWaveFreq = src.FakeWaveFreq;
                    ptR.BoneAxis = src.BoneAxis;

                    ptR.InitialLocalScale = PointTransforms[i].localScale;
                    ptR.InitialLocalRotation = PointTransforms[i].localRotation;
                    ptR.InitialLocalPosition = PointTransforms[i].localPosition;

                    ptRW.Position_CurrentTransform = src.Position;
                    ptRW.Position_PreviousTransform = src.Position;
                    ptRW.Position_Current = src.Position;
                    ptRW.Position_Previous = src.Position;
                    ptRW.Direction_Previous = src.Direction;

                    ptRW.Friction = 0.5f;

                    ptRW.GrabberIndex = -1;
                    ptRW.GrabberDistance = 0.0f;

                    _PointsR[i] = ptR;
                    _PointsRW[i] = ptRW;
                }

                {
                    _MovableLimitTargets = new NativeArray<Vector3>(MovableLimitTargetTransforms.Length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                }

                {
                    int TotalCount = 0;
                    for (int i = 0; i < Constraints.Length; ++i)
                    {
                        TotalCount += Constraints[i].Length;
                    }
                    int index = 0;
                    _Constraints = new NativeArray<Constraint>(TotalCount, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                    for (int i = 0; i < Constraints.Length; ++i)
                    {
                        var constraint = Constraints[i];
                        for (int j = 0; j < constraint.Length; ++j)
                        {
                            _Constraints[index++] = constraint[j];
                        }
                    }
                }

                {
                    int index = 0;
                    _SurfaceConstraints = new NativeArray<int>(SurfaceConstraints.Length * 6, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                    for (int i = 0; i < SurfaceConstraints.Length; ++i)
                    {
                        var Src = SurfaceConstraints[i];

                        _SurfaceConstraints[index++] = Src.PointA._Index;
                        _SurfaceConstraints[index++] = Src.PointB._Index;
                        _SurfaceConstraints[index++] = Src.PointC._Index;
                        _SurfaceConstraints[index++] = Src.PointC._Index;
                        _SurfaceConstraints[index++] = Src.PointD._Index;
                        _SurfaceConstraints[index++] = Src.PointA._Index;
                    }
                }

                {
                    _RefColliders = Colliders;
                    _CollidersTransforms = new Transform[_RefColliders.Length];
                    for (int i = 0; i < _RefColliders.Length; ++i)
                    {
                        if (_RefColliders[i] == null)
                        {
                            Debug.LogError("SPCRJointDynamics: ColliderR [" + i + "] is null!!!");
                            DisposeNativeArrays();
                            return false;
                        }
                        _CollidersTransforms[i] = _RefColliders[i].transform;
                    }

                    _CollidersR = new NativeArray<ColliderR>(Colliders.Length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                    _CollidersRW = new NativeArray<ColliderRW>(Colliders.Length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                    // グループ別有効判定の初期値はプロキシ活性（従来挙動）に合わせる。
                    // 以降は UpdateColliderParams がグループ別の値を設定する。
                    _ColliderGroupEnabled = new byte[Colliders.Length];
                    for (int i = 0; i < Colliders.Length; ++i)
                    {
                        var src = Colliders[i];
                        var colR = new ColliderR();
                        var colRW = new ColliderRW();

                        colR.Radius = src.RadiusRaw;
                        colR.RadiusTailScale = src.RadiusTailScaleRaw;
                        colR.Height = src.HeightRaw > EPSILON ? src.HeightRaw : 0.0f;
                        colR.Friction = src.FrictionRaw;
                        colR.IsInverseCollider = src._IsInverseCollider;
                        colR.MonitorPoseSnap = src._MonitorPoseSnap ? 1 : 0;
                        colR.ForceType = src._SurfaceColliderForce;

                        colRW.Enabled = src.isActiveAndEnabled ? 1 : 0;
                        _ColliderGroupEnabled[i] = src.isActiveAndEnabled ? (byte)1 : (byte)0;

                        colRW.Position_CurrentTransform = src.transform.position;
                        colRW.Position_PreviousTransform = src.transform.position;

                        colRW.Direction_CurrentTransform = src.transform.rotation;
                        colRW.Direction_PreviousTransform = src.transform.rotation;

                        ComputeCapsule(
                            colRW.Position_CurrentTransform, colRW.Direction_CurrentTransform, colR.Height,
                            out colRW.Position_Current, out colRW.Direction_Current);

                        colRW.LocalBounds = new Bounds();

                        _CollidersR[i] = colR;
                        _CollidersRW[i] = colRW;
                    }
                }

                {
                    _RefGrabbers = Grabbers;

                    _GrabbersR = new NativeArray<GrabberR>(Grabbers.Length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                    _GrabbersRW = new NativeArray<GrabberRW>(Grabbers.Length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                    for (int i = 0; i < Grabbers.Length; ++i)
                    {
                        var src = _RefGrabbers[i];
                        if (src == null)
                        {
                            Debug.LogError("SPCRJointDynamics: GrabberR [" + i + "] is null!!!");
                            DisposeNativeArrays();
                            return false;
                        }

                        var grabber = new GrabberR();

                        grabber.Radius = src.Radius;
                        grabber.Force = src.Force;

                        _GrabbersR[i] = grabber;
                    }
                }

                {
                    _FlatPlanes = new NativeArray<Plane>(_FlatPlanesTransform.Length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                }

                {
                    _GrabPins = new NativeArray<GrabPinR>(MaxGrabPins, Allocator.Persistent, NativeArrayOptions.ClearMemory);
                }
            }
            catch
            {
                DisposeNativeArrays();
                throw;
            }

            _bInitialized = true;

            return true;
        }

        public void Uninitialize()
        {
            if (!_bInitialized) return;
            _bInitialized = false;

            WaitJob();

            try
            {
                if (_PointsRW.IsCreated && _PointsR.IsCreated && _PointTransforms != null)
                {
                    int len = Mathf.Min(_PointsRW.Length, _PointTransforms.Length);
                    for (int i = 0; i < len; ++i)
                    {
                        var t = _PointTransforms[i];
                        if (t != null)
                        {
                            t.localPosition = _PointsR[i].InitialLocalPosition;
                            t.localRotation = _PointsR[i].InitialLocalRotation;
                        }
                    }
                }
            }
            finally
            {
                DisposeNativeArrays();
            }
        }

        void DisposeNativeArrays()
        {
            if (_NanResetCounter.IsCreated) _NanResetCounter.Dispose();
            if (_Constraints.IsCreated) _Constraints.Dispose();
            if (_SurfaceConstraints.IsCreated) _SurfaceConstraints.Dispose();
            if (_GrabbersR.IsCreated) _GrabbersR.Dispose();
            if (_GrabbersRW.IsCreated) _GrabbersRW.Dispose();
            if (_GrabPins.IsCreated) _GrabPins.Dispose();
            if (_CollidersR.IsCreated) _CollidersR.Dispose();
            if (_CollidersRW.IsCreated) _CollidersRW.Dispose();
            if (_MovableLimitTargets.IsCreated) _MovableLimitTargets.Dispose();
            if (_PointsR.IsCreated) _PointsR.Dispose();
            if (_PointsRW.IsCreated) _PointsRW.Dispose();
            if (_PointsP2T.IsCreated) _PointsP2T.Dispose();
            if (_FlatPlanes.IsCreated) _FlatPlanes.Dispose();
        }

        void WaitJob()
        {
#if ENABLE_JOBSYSTEM
            _hJob.Complete();
            _hJob = default;
#endif//ENABLE_JOBSYSTEM
        }

        public void Reset(Constraint[][] Constraints, Matrix4x4 LocalToWorldMatrix)
        {
            if (!_bInitialized) return;
            WaitJob();

            _previousStepTime = 0.0f;

            int totalCount = 0;
            for (int i = 0; i < Constraints.Length; ++i)
            {
                totalCount += Constraints[i].Length;
            }
            if (!_Constraints.IsCreated || _Constraints.Length != totalCount)
            {
                if (_Constraints.IsCreated) _Constraints.Dispose();
                _Constraints = new NativeArray<Constraint>(totalCount, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            }

            int index = 0;
            for (int i = 0; i < Constraints.Length; ++i)
            {
                var constraint = Constraints[i];
                for (int j = 0; j < constraint.Length; ++j)
                {
                    _Constraints[index++] = constraint[j];
                }
            }

            for (int i = 0; i < _PointsRW.Length; ++i)
            {
                var SrcT = _PointTransforms[i];
                var Dst = _PointsRW[i];
                Dst.Position_Current = SrcT.position;
                Dst.Position_Previous = SrcT.position;
                Dst.Position_CurrentTransform = SrcT.position;
                Dst.Position_PreviousTransform = SrcT.position;
                Dst.FakeWindDirection = Vector3.forward;
                _PointsRW[i] = Dst;
            }

            if (_RefColliders != null)
            {
                for (int i = 0; i < _RefColliders.Length; ++i)
                {
                    var Src = _RefColliders[i];
                    if (Src == null) continue;
                    var SrcT = Src.transform;
                    if (SrcT == null) continue;

                    var Dst = _CollidersRW[i];

                    Dst.Position_CurrentTransform = Dst.Position_PreviousTransform = SrcT.position;
                    Dst.Direction_CurrentTransform = Dst.Direction_PreviousTransform = SrcT.rotation;

                    ComputeCapsule(
                        Dst.Position_CurrentTransform,
                        Dst.Direction_CurrentTransform,
                        Src.HeightRaw > EPSILON ? Src.HeightRaw : 0.0f,
                        out Dst.Position_Current,
                        out Dst.Direction_Current);

                    _CollidersRW[i] = Dst;
                }
            }

            if (_MovableLimitTargetTransforms != null)
            {
                for (int i = 0; i < _MovableLimitTargetTransforms.Length; ++i)
                {
                    var target = _MovableLimitTargetTransforms[i];
                    if (target == null) continue;
                    _MovableLimitTargets[i] = target.position;
                }
            }

            _PreviousRootRotation = _RootBone.rotation;
            _PreviousRootPosition = _RootBone.position;
        }

        public void UpdateRuntimeParameters(Point[] Points, AngleLimitConfig AngleLockConfig, Constraint[][] Constraints)
        {
            if (!_bInitialized || !_PointsR.IsCreated || Points == null || Points.Length != _PointCount) return;

            WaitJob();

            _AngleLockConfig = AngleLockConfig;
            _MaxPointDepth = 0;

            for (int i = 0; i < _PointCount; ++i)
            {
                var src = Points[i];
                var ptR = _PointsR[i];
                ptR.Depth = src.Depth;
                if (src.Depth > _MaxPointDepth) _MaxPointDepth = src.Depth;
                ptR.Mass = src.Mass;
                ptR.Resistance = src.Resistance;
                ptR.Hardness = src.Hardness;
                ptR.FrictionScale = src.FrictionScale;
                ptR.SliderJointLength = src.SliderJointLength * 0.5f;
                ptR.StructuralShrinkHorizontal = src.StructuralShrinkHorizontal * 0.5f;
                ptR.StructuralStretchHorizontal = src.StructuralStretchHorizontal * 0.5f;
                ptR.StructuralShrinkVertical = src.StructuralShrinkVertical * 0.5f;
                ptR.StructuralStretchVertical = src.StructuralStretchVertical * 0.5f;
                ptR.ShearShrink = src.ShearShrink * 0.5f;
                ptR.ShearStretch = src.ShearStretch * 0.5f;
                ptR.BendingShrinkHorizontal = src.BendingShrinkHorizontal * 0.5f;
                ptR.BendingStretchHorizontal = src.BendingStretchHorizontal * 0.5f;
                ptR.BendingShrinkVertical = src.BendingShrinkVertical * 0.5f;
                ptR.BendingStretchVertical = src.BendingStretchVertical * 0.5f;
                ptR.PointRadius = src.PointRadius;
                ptR.LimitPower = src.LimitPower;
                ptR.MovableLimitRadius = src.MovableLimitRadius;
                ptR.HasSingularParentScale = src.HasSingularParentScale;
                ptR.Gravity = src.Gravity;
                ptR.GravityScale = src.GravityScale;
                ptR.AllShrinkScale = src.AllShrinkScale;
                ptR.AllStretchScale = src.AllStretchScale;
                ptR.AllShrinkMask = src.AllShrinkMask;
                ptR.AllStretchMask = src.AllStretchMask;
                ptR.WindForceScale = src.WindForceScale;
                ptR.FakeWavePower = src.FakeWavePower;
                ptR.FakeWaveFreq = src.FakeWaveFreq;
                _PointsR[i] = ptR;
            }

            if (Constraints != null)
            {
                int totalCount = 0;
                for (int i = 0; i < Constraints.Length; ++i)
                {
                    totalCount += Constraints[i].Length;
                }
                if (!_Constraints.IsCreated || _Constraints.Length != totalCount)
                {
                    if (_Constraints.IsCreated) _Constraints.Dispose();
                    _Constraints = new NativeArray<Constraint>(totalCount, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                }
                int index = 0;
                for (int i = 0; i < Constraints.Length; ++i)
                {
                    var constraint = Constraints[i];
                    for (int j = 0; j < constraint.Length; ++j)
                    {
                        _Constraints[index++] = constraint[j];
                    }
                }
            }
        }

        public void RefreshConstraintLengths(Vector3[] restPositions, float[] parentLengths)
        {
            if (!_bInitialized || restPositions == null || parentLengths == null) return;
            if (_PointsR.IsCreated)
            {
                int pCount = Mathf.Min(_PointsR.Length, parentLengths.Length);
                for (int i = 0; i < pCount; ++i)
                {
                    var ptR = _PointsR[i];
                    ptR.ParentLength = parentLengths[i];
                    _PointsR[i] = ptR;
                }
            }
            if (_Constraints.IsCreated)
            {
                int cCount = _Constraints.Length;
                int pLen = restPositions.Length;
                for (int i = 0; i < cCount; ++i)
                {
                    var c = _Constraints[i];
                    if ((uint)c.IndexA < (uint)pLen && (uint)c.IndexB < (uint)pLen)
                    {
                        c.Length = (restPositions[c.IndexA] - restPositions[c.IndexB]).magnitude;
                        _Constraints[i] = c;
                    }
                }
            }
        }

        public void TransformInitialize()
        {
            WaitJob();

            if (_MovableLimitTargetTransforms.Length > 0)
            {
                var Job = new JobCaptureTransformPosition();
                Job.Positions = _MovableLimitTargets;
                JobSchedule(_MovableLimitTargetTransforms, Job);
            }

            {
                var Job = new JobTransformInitialize();
                Job.PointsR = _PointsR;
                JobSchedule(_PointTransforms, Job);
            }
        }

        public void WaitInitialize()
        {
            WaitJob();
        }

        public void PreSimulation()
        {
            WaitJob();

            {
                var Job = new JobCaptureCurrentPositionFromTransform();
                Job.PointsRW = _PointsRW;
                JobSchedule(_PointTransforms, Job);
            }
        }

        public void Simulation(
            Transform RootTransform,
            float RootSlideLimit, float RootRotateLimit,
            float ConstraintShrinkLimit,
            float StepTime,
            int SubSteps,
            Vector3 WindForce,
            bool EnableSurfaceCollision,
            float BlendRatio,
            bool IsFakeWave,
            float FakeWaveSpeed,
            float FakeWavePower,
            float CollisionScale,
            int Relaxation,
            float RingAntiTwist = 0.35f)
        {
            var IsPaused = StepTime <= 0.0f;
            WaitJob();
            if (!IsPaused)
            {
                _lastStepTime = StepTime;
                _lastSubSteps = SubSteps;
                _FakeWaveCounter += FakeWaveSpeed * StepTime;
            }

            // Plane
            for (int i = 0; i < _FlatPlanesTransform?.Length; ++i)
            {
                var flatPlane = _FlatPlanesTransform[i];
                if (flatPlane == null) continue;
                var plane = new Plane();
                plane.SetNormalAndPosition(flatPlane.up, flatPlane.position);
                _FlatPlanes[i] = plane;
            }

            // Grabber
            {
                for (int i = 0; i < _RefGrabbers.Length; ++i)
                {
                    var grab = _GrabbersRW[i];
                    var grabberRef = _RefGrabbers[i];
                    if (grabberRef == null)
                    {
                        grab.Enabled = 0;
                    }
                    else
                    {
                        grab.Enabled = grabberRef.isActiveAndEnabled && grabberRef.IsEnabled ? 1 : 0;
                        grab.Position = grabberRef.RefTransform.position;
                    }
                    _GrabbersRW[i] = grab;
                }
            }

            // Collider
            {
                for (int i = 0; i < _RefColliders.Length; ++i)
                {
                    var coll = _CollidersRW[i];
                    var colliderRef = _RefColliders[i];
                    // グループ別の有効判定を優先する（共有コライダープool 対応）。
                    // UpdateColliderParams で設定済みの値は共有プロキシの活性で
                    // 上書きしない。ただし「プロキシそのものが無効」の場合は 0 とする。
                    bool proxyActive = colliderRef != null && colliderRef.isActiveAndEnabled;
                    bool groupEnabled = i < _ColliderGroupEnabled.Length
                        ? _ColliderGroupEnabled[i] != 0
                        : proxyActive;
                    coll.Enabled = (groupEnabled && proxyActive) ? 1 : 0;
                    _CollidersRW[i] = coll;
                }

                var Job = new JobUpdateColliderTransform();
                Job.CollidersR = _CollidersR;
                Job.CollidersRW = _CollidersRW;
                WaitJob();
                JobSchedule(_CollidersTransforms, Job);
            }

            // Simulation
            {
                var RootPosition = RootTransform.position;
                var RootRotation = RootTransform.rotation;

                {
                    var Job = new JobExecuteSimulation();
                    Job.IsPaused = IsPaused;
                    Job.StepTime = StepTime;
                    Job.SubSteps = SubSteps;
                    Job.RootPosition = RootPosition;
                    Job.PreviousRootPosition = _PreviousRootPosition;
                    Job.RootSlideLimit = RootSlideLimit;
                    Job.RootRotation = RootRotation;
                    Job.PreviousRootRotation = _PreviousRootRotation;
                    Job.RootRotateLimit = RootRotateLimit;
                    Job.CollidersRW = _CollidersRW;
                    Job.CollidersR = _CollidersR;
                    Job.CollisionScale = CollisionScale;
                    Job.PointsP2T = _PointsP2T;
                    Job.PointsRW = _PointsRW;
                    Job.PointsR = _PointsR;
                    Job.GrabbersR = _GrabbersR;
                    Job.GrabbersRW = _GrabbersRW;
                    Job.GrabPins = _GrabPins;
                    Job.MovableLimitTargets = _MovableLimitTargets;
                    Job.WindForce = WindForce;
                    Job.FlatPlanes = _FlatPlanes;
                    Job.EnableSurfaceCollision = EnableSurfaceCollision;
                    Job.SurfaceConstraints = _SurfaceConstraints;
                    Job.Relaxation = Relaxation;
                    Job.ConstraintShrinkLimit = ConstraintShrinkLimit;
                    Job.Constraints = _Constraints;
                    Job.BlendRatio = BlendRatio;
                    Job.IsFakeWave = IsFakeWave;
                    Job.FakeWaveSpeed = FakeWaveSpeed;
                    Job.FakeWavePower = FakeWavePower;
                    Job.FakeWaveCounter = _FakeWaveCounter;
                    Job.AngleLockConfig = _AngleLockConfig;
                    Job.MaxPointDepth = _MaxPointDepth;
                    Job.RingAntiTwist = RingAntiTwist;
                    Job.IsSettleMode = false;
                    Job.SettleDamping = 1.0f;
                    Job.PreviousStepTime = _previousStepTime;
                    Job.NanResetCounter = _NanResetCounter;

#if ENABLE_JOBSYSTEM
                    if (ForceMainThread)
                    {
                        WaitJob();
                        JobSchedule(Job);
                    }
                    else
                    {
                        _hJob = Job.Schedule(_hJob);
                    }
#else//ENABLE_JOBSYSTEM
                    JobSchedule(Job);
#endif//ENABLE_JOBSYSTEM
                }

                if (!IsPaused && StepTime > 0.0f && SubSteps > 0)
                {
                    _previousStepTime = StepTime / (float)SubSteps;
                }
                _PreviousRootPosition = RootPosition;
                _PreviousRootRotation = RootRotation;
            }
        }

#if ENABLE_BURST
        [Unity.Burst.BurstCompile]
#endif//ENABLE_BURST
        struct JobExecuteSimulation
#if ENABLE_JOBSYSTEM
            : IJob, Job
#else//ENABLE_JOBSYSTEM
            : Job
#endif//ENABLE_JOBSYSTEM
        {
            [ReadOnly] public bool IsPaused;
            [ReadOnly] public float StepTime;
            [ReadOnly] public int SubSteps;
            [ReadOnly] public Vector3 RootPosition;
            [ReadOnly] public Vector3 PreviousRootPosition;
            [ReadOnly] public float RootSlideLimit;
            [ReadOnly] public Quaternion RootRotation;
            [ReadOnly] public Quaternion PreviousRootRotation;
            [ReadOnly] public float RootRotateLimit;

            public NativeArray<ColliderRW> CollidersRW;
            [ReadOnly] public NativeArray<ColliderR> CollidersR;
            [ReadOnly] public float CollisionScale;

            public NativeArray<Vector3> PointsP2T;
            public NativeArray<PointRW> PointsRW;
            [ReadOnly] public NativeArray<PointR> PointsR;
            [ReadOnly] public NativeArray<GrabberR> GrabbersR;
            [ReadOnly] public NativeArray<GrabberRW> GrabbersRW;
            [ReadOnly] public NativeArray<GrabPinR> GrabPins;
            [ReadOnly] public NativeArray<Vector3> MovableLimitTargets;
            [ReadOnly] public Vector3 WindForce;
            [ReadOnly] public NativeArray<Plane> FlatPlanes;

            [ReadOnly] public bool EnableSurfaceCollision;
            [ReadOnly] public NativeArray<int> SurfaceConstraints;

            [ReadOnly] public int Relaxation;
            [ReadOnly] public float ConstraintShrinkLimit;
            [ReadOnly] public NativeArray<Constraint> Constraints;

            [ReadOnly] public float BlendRatio;
            [ReadOnly] public bool IsFakeWave;
            [ReadOnly] public float FakeWaveSpeed;
            [ReadOnly] public float FakeWavePower;
            [ReadOnly] public float FakeWaveCounter;
            [ReadOnly] public AngleLimitConfig AngleLockConfig;
            [ReadOnly] public int MaxPointDepth;
            [ReadOnly] public float RingAntiTwist;
            [ReadOnly] public bool IsSettleMode;
            [ReadOnly] public bool AllowAngleLimitInSettle;
            [ReadOnly] public float SettleDamping;
            [ReadOnly] public float PreviousStepTime;
            public NativeArray<int> NanResetCounter;

#if ENABLE_JOBSYSTEM
            void IJob.Execute()
            {
                Execute();
            }
            public void Execute()
#else//ENABLE_JOBSYSTEM
            public void Execute()
#endif//ENABLE_JOBSYSTEM
            {
                if (IsPaused)
                {
                    SubSteps = 1;
                }

                var FakeWaveFreq = FakeWaveCounter;

                // 移動オフセット
                var RootSlideOffset = Vector3.zero;
                var RootDeltaSlide = RootPosition - PreviousRootPosition;
                var RootDeltaSlideLength = RootDeltaSlide.magnitude;
                if ((RootSlideLimit >= 0.0f) && (RootDeltaSlideLength > RootSlideLimit))
                {
                    RootSlideOffset = RootDeltaSlide * (1.0f - RootSlideLimit / RootDeltaSlideLength);
                    RootSlideOffset /= SubSteps;
                }

                // 回転オフセット
                var RootRotationOffset = Quaternion.identity;
                var RootDeltaRotation = RootRotation * Quaternion.Inverse(PreviousRootRotation);
                var RotateAngle = Mathf.Acos(Mathf.Clamp(RootDeltaRotation.w, -1.0f, 1.0f)) * 2.0f * Mathf.Rad2Deg;
                if(RotateAngle > 180.0f)
                {
                    RotateAngle = RotateAngle - 360.0f;
                }
                if ((RootRotateLimit >= 0.0f) && (Mathf.Abs(RotateAngle) > RootRotateLimit))
                {
                    float TempAngle;
                    Vector3 RotateAxis;
                    RootDeltaRotation.ToAngleAxis(out TempAngle, out RotateAxis);

                    /*
                     * Fixed in 2022.1.X
                     * QUATERNION TOANGLEAXIS DOES NOT DEAL WITH SINGULARITY AT (0, 0, 0, -1)
                    */
                    if (float.IsNaN(RotateAxis.x) || float.IsNaN(RotateAxis.y) || float.IsNaN(RotateAxis.z) ||
                        float.IsInfinity(RotateAxis.x) || float.IsInfinity(RotateAxis.y) || float.IsInfinity(RotateAxis.z))
                    {
                        RotateAxis = Vector3.up;
                    }

                    var Angle = (RotateAngle > 0.0f) ? (RotateAngle - RootRotateLimit) : (RotateAngle + RootRotateLimit);
                    Angle /= SubSteps;
                    RootRotationOffset = Quaternion.AngleAxis(Angle, RotateAxis);
                }

                if (IsPaused)
                {
                    RootSlideOffset = RootDeltaSlide;
                    RootRotationOffset = RootDeltaRotation;
                }

                StepTime /= (float)SubSteps;
                int totalPinApplies = Mathf.Max(1, SubSteps * (1 + Relaxation));
                var dt60 = Mathf.Clamp(StepTime * 60.0f, 0.05f, 1.5f);
                var firstSubVelScale = (!IsSettleMode && PreviousStepTime > 1e-5f)
                    ? Mathf.Clamp(StepTime / PreviousStepTime, 0.25f, 2.0f)
                    : 1.0f;

                for (var iSubStep = 1; iSubStep <= SubSteps; iSubStep++)
                {
                    var StepDelta = (float)iSubStep / (float)SubSteps;
                    var StepTimeSqr = StepTime * StepTime;
                    var velScale = (iSubStep == 1) ? firstSubVelScale : 1.0f;

                    JobPointUpdatePass1(StepDelta, StepTimeSqr, dt60, velScale, RootSlideOffset, RootRotationOffset);
                    if (!IsPaused)
                    {
                        ApplyGrabPins(totalPinApplies);
                    }
                    ComputeSkirtBroadphaseBounds(out Vector3 skirtMin, out Vector3 skirtMax, out float maxPointRadius);
                    JobColliderUpdate(StepDelta, skirtMin, skirtMax, maxPointRadius);

                    if (!IsPaused)
                    {
                        FakeWaveFreq += FakeWaveSpeed * StepTime;
                        float softConstraintScale = Mathf.Min(1.0f, (dt60 * dt60 * 0.25f) / Mathf.Max(1, Relaxation));

                        for (int iRelax = Relaxation - 1; iRelax >= 0; --iRelax)
                        {
                            bool reverseOrder = (iRelax & 1) == 1;
                            JobConstraintUpdate(softConstraintScale, reverseOrder);
                            JobPointColliderUpdate();
                            ApplyGrabPins(totalPinApplies);
                        }

                        if (RingAntiTwist > 0.0f && MaxPointDepth > 0)
                        {
                            float baseTwist = IsSettleMode ? Mathf.Max(RingAntiTwist, 0.5f) : RingAntiTwist;
                            float effTwist = 1.0f - Mathf.Pow(1.0f - Mathf.Clamp(baseTwist, 0.0f, 0.99f), dt60);
                            ApplyRingAntiTwist(StepDelta, effTwist);
                        }

                        if ((!IsSettleMode || AllowAngleLimitInSettle) && AngleLockConfig.angleLimit >= 0)
                        {
                            ApplyAngleLimit();
                        }

                        if (EnableSurfaceCollision)
                        {
                            JobSurfaceCollision();
                        }

                        JobPointColliderUpdate();
                    }

                    ApplyMovableLimitClamp();

                    JobPointUpdatePass2(StepDelta, FakeWaveFreq);
                }
            }

            static bool OverlapsAABB(Vector3 minA, Vector3 maxA, Vector3 minB, Vector3 maxB)
            {
                return minA.x <= maxB.x && maxA.x >= minB.x
                    && minA.y <= maxB.y && maxA.y >= minB.y
                    && minA.z <= maxB.z && maxA.z >= minB.z;
            }

            static bool PointInAABB(Vector3 p, Vector3 minB, Vector3 maxB)
            {
                return p.x >= minB.x && p.x <= maxB.x
                    && p.y >= minB.y && p.y <= maxB.y
                    && p.z >= minB.z && p.z <= maxB.z;
            }

            void ComputeSkirtBroadphaseBounds(out Vector3 minB, out Vector3 maxB, out float maxPointRadius)
            {
                maxPointRadius = 0.0f;
                if (PointsRW.Length == 0)
                {
                    minB = Vector3.zero;
                    maxB = Vector3.zero;
                    return;
                }
                Vector3 p0 = PointsRW[0].Position_Current;
                minB = p0;
                maxB = p0;
                for (int i = 0; i < PointsRW.Length; ++i)
                {
                    maxPointRadius = Mathf.Max(maxPointRadius, PointsR[i].PointRadius);
                    Vector3 p = PointsRW[i].Position_Current;
                    minB = Vector3.Min(minB, p);
                    maxB = Vector3.Max(maxB, p);
                    Vector3 pt = PointsRW[i].Position_CurrentTransform;
                    minB = Vector3.Min(minB, pt);
                    maxB = Vector3.Max(maxB, pt);
                }
                float pad = Mathf.Max(0.08f, maxPointRadius + 0.05f);
                Vector3 margin = new Vector3(pad, pad, pad);
                minB -= margin;
                maxB += margin;
            }

            void ApplyRingAntiTwist(float StepDelta, float strength)
            {
                Vector3 waistCenter = Vector3.zero;
                int fixedCount = 0;
                Vector3 restDown = Vector3.zero;

                for (int i = 0; i < PointsR.Length; ++i)
                {
                    var ptR = PointsR[i];
                    var ptRW = PointsRW[i];
                    Vector3 restPos = Vector3.Lerp(ptRW.Position_PreviousTransform, ptRW.Position_CurrentTransform, StepDelta);
                    if (ptR.Weight <= EPSILON)
                    {
                        waistCenter += restPos;
                        fixedCount++;
                    }
                    else if (ptR.Depth == 1 && ptR.Parent >= 0 && ptR.Parent < PointsRW.Length)
                    {
                        var pRW = PointsRW[ptR.Parent];
                        Vector3 pRest = Vector3.Lerp(pRW.Position_PreviousTransform, pRW.Position_CurrentTransform, StepDelta);
                        restDown += restPos - pRest;
                    }
                }

                if (fixedCount < 4 || restDown.sqrMagnitude <= 1e-6f)
                    return;

                waistCenter /= fixedCount;
                Vector3 axis = restDown.normalized;
                float clampedStrength = Mathf.Clamp01(strength);

                for (int d = 1; d <= MaxPointDepth; ++d)
                {
                    float cosSum = 0.0f;
                    float sinSum = 0.0f;

                    for (int i = 0; i < PointsR.Length; ++i)
                    {
                        var ptR = PointsR[i];
                        if (ptR.Depth != d || ptR.Weight <= EPSILON)
                            continue;

                        var ptRW = PointsRW[i];
                        Vector3 restPos = Vector3.Lerp(ptRW.Position_PreviousTransform, ptRW.Position_CurrentTransform, StepDelta);
                        Vector3 rr = restPos - waistCenter;
                        rr -= axis * Vector3.Dot(rr, axis);
                        Vector3 rc = ptRW.Position_Current - waistCenter;
                        rc -= axis * Vector3.Dot(rc, axis);

                        float rm = rr.magnitude;
                        float cm = rc.magnitude;
                        if (rm < 0.005f || cm < 0.015f)
                            continue;

                        Vector3 rrN = rr / rm;
                        Vector3 rcN = rc / cm;
                        float wt = Mathf.Min(cm, 0.25f);
                        cosSum += Vector3.Dot(rrN, rcN) * wt;
                        sinSum += Vector3.Dot(Vector3.Cross(rrN, rcN), axis) * wt;
                    }

                    if (cosSum * cosSum + sinSum * sinSum > 1e-8f)
                    {
                        float corrRad = -Mathf.Atan2(sinSum, cosSum) * clampedStrength;
                        if (Mathf.Abs(corrRad) > 1e-5f)
                        {
                            Quaternion rotCur = Quaternion.AngleAxis(corrRad * Mathf.Rad2Deg, axis);
                            Quaternion rotPrev = Quaternion.AngleAxis(corrRad * 0.7f * Mathf.Rad2Deg, axis);

                            for (int i = 0; i < PointsR.Length; ++i)
                            {
                                var ptR = PointsR[i];
                                if (ptR.Depth != d || ptR.Weight <= EPSILON)
                                    continue;

                                var ptRW = PointsRW[i];
                                ptRW.Position_Current = waistCenter + rotCur * (ptRW.Position_Current - waistCenter);
                                ptRW.Position_Previous = waistCenter + rotPrev * (ptRW.Position_Previous - waistCenter);
                                PointsRW[i] = ptRW;
                            }
                        }
                    }
                }
            }

            float GetGrabChainInfluence(int index, out float releaseHardnessScale)
            {
                float influence = 0.0f;
                releaseHardnessScale = 1.0f;

                for (int p = 0; p < GrabPins.Length; ++p)
                {
                    var pin = GrabPins[p];
                    if (pin.Active == 0 || pin.Weight <= 0.0f)
                        continue;

                    int cur = pin.PointIndex;
                    int guard = 0;
                    while (cur >= 0 && cur < PointsR.Length && guard++ < 64)
                    {
                        if (cur == index)
                        {
                            if (pin.Weight > influence)
                            {
                                influence = pin.Weight;
                                releaseHardnessScale = Mathf.Clamp01(pin.ReleaseHardnessScale);
                            }
                            break;
                        }

                        int parent = PointsR[cur].Parent;
                        if (parent < 0 || parent >= PointsR.Length)
                            break;
                        cur = parent;
                    }
                }

                return Mathf.Clamp01(influence);
            }

            void ApplyGrabPins(int totalApplications)
            {
                for (int p = 0; p < GrabPins.Length; ++p)
                {
                    var pin = GrabPins[p];
                    if (pin.Active == 0 || pin.Weight <= 0.0f)
                        continue;

                    int index = pin.PointIndex;
                    if ((uint)index >= (uint)PointsRW.Length)
                        continue;
                    if (PointsR[index].Weight <= EPSILON)
                        continue;

                    float effWeight = SkirtGrabMath.ComputeSubstepPinWeight(pin.Weight, totalApplications);
                    if (effWeight <= 0.0f)
                        continue;

                    Vector3 target = pin.TargetPosition;
                    ClampPinTargetToReach(index, ref target);

                    var ptRW = PointsRW[index];
                    Vector3 current = ptRW.Position_Current;
                    Vector3 previous = ptRW.Position_Previous;
                    SkirtGrabMath.ApplyPin(
                        ref current.x, ref current.y, ref current.z,
                        ref previous.x, ref previous.y, ref previous.z,
                        target.x, target.y, target.z,
                        effWeight);
                    ptRW.Position_Current = current;
                    ptRW.Position_Previous = previous;
                    PointsRW[index] = ptRW;
                }
            }

            void ClampPinTargetToReach(int index, ref Vector3 target)
            {
                int cur = index;
                int root = -1;
                float reach = 0.0f;
                int guard = 0;
                while (cur >= 0 && cur < PointsR.Length && guard++ < 64)
                {
                    var ptR = PointsR[cur];
                    if (ptR.Weight <= EPSILON)
                    {
                        root = cur;
                        break;
                    }
                    reach += ptR.ParentLength;
                    int parent = ptR.Parent;
                    if (parent < 0 || parent >= PointsR.Length)
                        break;
                    cur = parent;
                }
                if (root < 0 || reach <= EPSILON)
                    return;

                float maxReach = reach * 1.02f;
                Vector3 rootPos = PointsRW[root].Position_Current;
                SkirtGrabMath.ClampToReach(
                    rootPos.x, rootPos.y, rootPos.z,
                    maxReach,
                    ref target.x, ref target.y, ref target.z);
            }

            void ApplyAngleLimit()
            {
                for (int index = 0; index < PointsR.Length; ++index)
                {
                    var ptR = PointsR[index];
                    if (ptR.Parent == -1)
                        continue;
                    var ptRW = PointsRW[index];

                    var ptRp = PointsR[ptR.Parent];
                    var ptRWp = PointsRW[ptR.Parent];

                    Vector3 superParentpos = (ptRp.Parent != -1) ? PointsRW[ptRp.Parent].Position_Current : ptRWp.Position_Current;

                    Vector3 boneDir = ptRW.Position_Current - ptRWp.Position_Current;
                    Vector3 parentBoneDir = ptRWp.Position_Current - superParentpos;

                    if ((parentBoneDir.magnitude == 0) || AngleLockConfig.limitFromRoot)
                    {
                        parentBoneDir = ptRW.Position_CurrentTransform - ptRWp.Position_CurrentTransform;
                    }

                    float grabReleaseScale;
                    float grabInfluence = GetGrabChainInfluence(index, out grabReleaseScale);
                    float angleLimit = grabInfluence > 0.0f
                        ? Mathf.Lerp(AngleLockConfig.angleLimit, 175.0f, grabInfluence)
                        : AngleLockConfig.angleLimit;

                    float angle = Vector3.Angle(parentBoneDir, boneDir);
                    float remainingAngle = (angle - angleLimit) * Mathf.Clamp01(ptR.LimitPower);

                    if (remainingAngle > 0.0f)
                    {
                        Vector3 axis = Vector3.Cross(parentBoneDir, boneDir);
                        if (axis.sqrMagnitude <= 1e-8f)
                        {
                            axis = Vector3.Cross(parentBoneDir, Vector3.right);
                            if (axis.sqrMagnitude <= 1e-8f) axis = Vector3.Cross(parentBoneDir, Vector3.forward);
                        }
                        if (axis.sqrMagnitude > 1e-8f)
                        {
                            ptRW.Position_Current = ptRWp.Position_Current + Quaternion.AngleAxis(-remainingAngle, axis) * boneDir;
                        }
                    }

                    PointsRW[index] = ptRW;
                }
            }

            void JobColliderUpdate(float StepDelta, Vector3 skirtMin, Vector3 skirtMax, float maxPointRadius)
            {
                for (int index = 0; index < CollidersR.Length; ++index)
                {
                    var colR = CollidersR[index];
                    var colRW = CollidersRW[index];

                    colRW.Radius = colR.Radius * CollisionScale;

                    var CurPosition = Vector3.Lerp(colRW.Position_PreviousTransform, colRW.Position_CurrentTransform, StepDelta);
                    var CurDirection = Quaternion.Slerp(colRW.Direction_PreviousTransform, colRW.Direction_CurrentTransform, StepDelta);

                    ComputeCapsule(
                        CurPosition, CurDirection, colR.Height,
                        out colRW.Position_Current, out colRW.Direction_Current);

                    float maxR = colRW.Radius * Mathf.Max(1.0f, colR.RadiusTailScale) + Mathf.Max(0.03f, maxPointRadius + 0.01f);
                    Vector3 head = colRW.Position_Current;
                    Vector3 tail = colR.Height > EPSILON ? (head + colRW.Direction_Current) : head;
                    colRW.WorldBoundsMin = Vector3.Min(head, tail) - new Vector3(maxR, maxR, maxR);
                    colRW.WorldBoundsMax = Vector3.Max(head, tail) + new Vector3(maxR, maxR, maxR);
                    colRW.ActiveBroadphase = (colRW.Enabled != 0 && (colR.IsInverseCollider || OverlapsAABB(colRW.WorldBoundsMin, colRW.WorldBoundsMax, skirtMin, skirtMax))) ? 1 : 0;

#if UNITY_EDITOR
                    Vector3 Corner, Center;

                    // Head
                    Corner = Vector3.one * colR.Radius;

                    // Current
                    Center = colRW.WorldToLocal.MultiplyPoint(colRW.Position_Current);
                    colRW.LocalBounds.SetMinMax(Center - Corner, Center + Corner);

                    // Tail
                    if (colR.Height > EPSILON)
                    {
                        Corner = Vector3.one * colR.Radius * colR.RadiusTailScale;
                        // Current
                        Center = colRW.WorldToLocal.MultiplyPoint(colRW.Position_Current + colRW.Direction_Current);
                        var bounds = new Bounds();
                        bounds.SetMinMax(Center - Corner, Center + Corner);
                        colRW.LocalBounds.Encapsulate(bounds);
                    }
#endif

                    CollidersRW[index] = colRW;
                }
            }

            void JobPointUpdatePass1(float StepDelta, float StepTimeSqr, float dt60, float velScale, Vector3 RootSlideOffset, Quaternion RootRotationOffset)
            {
                for (int index = 0; index < PointsR.Length; ++index)
                {
                    var ptR = PointsR[index];
                    var ptRW = PointsRW[index];

                    var CurrentTransformPosition = Vector3.Lerp(
                        ptRW.Position_PreviousTransform,
                        ptRW.Position_CurrentTransform,
                        StepDelta);

                    if (ptR.Weight <= EPSILON)
                    {
                        ptRW.Position_Previous = ptRW.Position_Current;
                        ptRW.Position_Current = CurrentTransformPosition;
                    }
                    else
                    {
                        ptRW.Position_Previous = ApplySystemTransform(ptRW.Position_Previous, RootPosition, RootSlideOffset, RootRotationOffset);
                        ptRW.Position_Current = ApplySystemTransform(ptRW.Position_Current, RootPosition, RootSlideOffset, RootRotationOffset);

                        Vector3 Displacement = Vector3.zero;
                        if (!IsPaused)
                        {
                            var MoveDir = (ptRW.Position_Current - ptRW.Position_Previous) * velScale;
                            if (IsSettleMode)
                            {
                                float moveMag = MoveDir.magnitude;
                                if (moveMag > 0.025f)
                                {
                                    MoveDir *= 0.025f / moveMag;
                                }
                            }

                            Vector3 ExternalForce = Vector3.zero;
                            ExternalForce += ptR.Gravity;
                            ExternalForce += WindForce * ptR.WindForceScale / ptR.Mass;
                            ExternalForce *= StepTimeSqr;

                            float effResistance = Mathf.Pow(Mathf.Clamp(ptR.Resistance, 0.01f, 1.0f), dt60);
                            float rawFriction = Mathf.Clamp01(ptRW.Friction * ptR.FrictionScale);
                            float effFriction = 1.0f - Mathf.Pow(1.0f - rawFriction, dt60);

                            Displacement = MoveDir;
                            Displacement += ExternalForce;
                            Displacement *= effResistance;
                            Displacement *= (1.0f - effFriction);
                            if (IsSettleMode)
                            {
                                Displacement *= SettleDamping;
                            }

                            ptRW.Position_Previous = ptRW.Position_Current;
                            ptRW.Position_Current += Displacement;
                            ptRW.Friction = 0.0f;
                        }

                        if (!IsPaused)
                        {
                            if (!IsSettleMode && ptR.Hardness > 0.0f)
                            {
                                float grabReleaseScale;
                                float grabInfluence = GetGrabChainInfluence(index, out grabReleaseScale);
                                float hardnessScale = grabInfluence > 0.0f ? Mathf.Lerp(1.0f, grabReleaseScale, grabInfluence) : 1.0f;
                                float effHardness = Mathf.Min(ptR.Hardness * hardnessScale * dt60 * dt60, 0.5f);
                                var Restore = (CurrentTransformPosition - ptRW.Position_Current) * effHardness;
                                ptRW.Position_Current += Restore;
                            }

                            if (ptR.ForceFadeRatio > 0.0f)
                            {
                                ptRW.Position_Current = Vector3.Lerp(ptRW.Position_Current, CurrentTransformPosition, ptR.ForceFadeRatio);
                            }

                            if (!IsSettleMode)
                            {
                            if (ptRW.GrabberIndex != -1)
                            {
                                var grR = GrabbersR[ptRW.GrabberIndex];
                                var grRW = GrabbersRW[ptRW.GrabberIndex];
                                if (grRW.Enabled == 0)
                                {
                                    ptRW.GrabberIndex = -1;
                                }
                                else
                                {
                                    var Vec = ptRW.Position_Current - grRW.Position;
                                    var Pos = grRW.Position + Vec.normalized * ptRW.GrabberDistance;
                                    ptRW.Position_Current += (Pos - ptRW.Position_Current) * grR.Force;
                                }
                            }
                            else
                            {
                                int NearIndex = -1;
                                float sqrNearRange = 1000.0f * 1000.0f;
                                for (int iGrabber = 0; iGrabber < GrabbersR.Length; ++iGrabber)
                                {
                                    var grR = GrabbersR[iGrabber];
                                    var grRW = GrabbersRW[iGrabber];

                                    if (grRW.Enabled != 0)
                                    {
                                        var Vec = grRW.Position - ptRW.Position_Current;
                                        var sqrVecLength = Vec.sqrMagnitude;
                                        if (sqrVecLength < grR.Radius * grR.Radius)
                                        {
                                            if (sqrVecLength < sqrNearRange)
                                            {
                                                sqrNearRange = sqrVecLength;
                                                NearIndex = iGrabber;
                                            }
                                        }
                                    }
                                }
                                if (NearIndex != -1)
                                {
                                    ptRW.GrabberIndex = NearIndex;
                                    ptRW.GrabberDistance = Mathf.Sqrt(sqrNearRange) / 2.0f;
                                }
                            }
                            }

                            // 移動制限: 元アニメ姿勢 (Position_CurrentTransform) からの逸脱量を
                            // MovableLimitRadius 以内に直接クランプする（ゼロ GO 方式）。
                            if (ptR.MovableLimitRadius >= 0f)
                            {
                                var Reference = ptRW.Position_CurrentTransform;
                                var Move = ptRW.Position_Current - Reference;
                                var MoveLength = Move.magnitude;
                                if (MoveLength > ptR.MovableLimitRadius)
                                {
                                    ptRW.Position_Current = Reference + Move / MoveLength * ptR.MovableLimitRadius;
                                }
                            }
                        }

                        for (int i = 0; i < FlatPlanes.Length; ++i)
                        {
                            var plane = FlatPlanes[i];
                            var Distance = plane.GetDistanceToPoint(ptRW.Position_Current);
                            if (Distance < 0.0f)
                            {
                                ptRW.Position_Current -= plane.normal * Distance;
                                ptRW.Friction = 0.3f;
                            }
                        }
                    }

                    PointsRW[index] = ptRW;
                }
            }

            void JobSurfaceCollision()
            {
                for (int index = 0; index < SurfaceConstraints.Length; index += 6)
                {
                    for (int i = 0; i < CollidersR.Length; i++)
                    {
                        var colR = CollidersR[i];
                        var colRW = CollidersRW[i];

                        if (colRW.Enabled == 0 || colRW.ActiveBroadphase == 0 || colR.IsInverseCollider)
                            continue;

                        bool isCapsule = colR.Height > EPSILON;
                        Vector3 capHead = colRW.Position_Current;
                        Vector3 capDir = colRW.Direction_Current;
                        float capLenSqr = capDir.sqrMagnitude;

                        for (int j = 0; j < 6; j += 3)
                        {
                            var indexA = SurfaceConstraints[index + j + 0];
                            var indexB = SurfaceConstraints[index + j + 1];
                            var indexC = SurfaceConstraints[index + j + 2];

                            var RWPtA = PointsRW[indexA];
                            var RWPtB = PointsRW[indexB];
                            var RWPtC = PointsRW[indexC];

                            Vector3 triMin = Vector3.Min(RWPtA.Position_Current, Vector3.Min(RWPtB.Position_Current, RWPtC.Position_Current));
                            Vector3 triMax = Vector3.Max(RWPtA.Position_Current, Vector3.Max(RWPtB.Position_Current, RWPtC.Position_Current));
                            if (!OverlapsAABB(triMin, triMax, colRW.WorldBoundsMin, colRW.WorldBoundsMax))
                                continue;

                            Vector3 a = RWPtA.Position_Current;
                            Vector3 b = RWPtB.Position_Current;
                            Vector3 c = RWPtC.Position_Current;
                            float triRadius = (PointsR[indexA].PointRadius + PointsR[indexB].PointRadius + PointsR[indexC].PointRadius) / 3.0f;

                            Vector3 pointOnCollider = capHead;
                            Vector3 pointOnTri;
                            Vector3 bary;
                            float effRadius = colRW.Radius + triRadius;

                            if (isCapsule && capLenSqr > 1e-8f)
                            {
                                Vector3 triCenter = CenterOfTheTriangle(a, b, c);
                                float capT = Mathf.Clamp01(Vector3.Dot(triCenter - capHead, capDir) / capLenSqr);
                                pointOnCollider = capHead + capDir * capT;
                                pointOnTri = ClosestPointOnTriangle(pointOnCollider, a, b, c, out bary);
                                capT = Mathf.Clamp01(Vector3.Dot(pointOnTri - capHead, capDir) / capLenSqr);
                                pointOnCollider = capHead + capDir * capT;
                                pointOnTri = ClosestPointOnTriangle(pointOnCollider, a, b, c, out bary);
                                effRadius = colRW.Radius * Mathf.Lerp(1.0f, colR.RadiusTailScale, capT) + triRadius;
                            }
                            else
                            {
                                pointOnTri = ClosestPointOnTriangle(pointOnCollider, a, b, c, out bary);
                            }

                            Vector3 push = pointOnTri - pointOnCollider;
                            float dist = push.magnitude;
                            if (dist >= effRadius) continue;

                            Vector3 dir;
                            if (dist > 1e-6f)
                            {
                                dir = push / dist;
                            }
                            else
                            {
                                dir = Vector3.Cross(b - a, c - a);
                                float nMag = dir.magnitude;
                                dir = nMag > 1e-6f ? (dir / nMag) : Vector3.up;
                            }

                            if (isCapsule && colR.ForceType != SPCRJointDynamicsCollider.ColliderForce.Off && capLenSqr > 1e-8f && dist < effRadius * 0.35f)
                            {
                                Vector3 axisDir = capDir / Mathf.Sqrt(capLenSqr);
                                dir = (colR.ForceType == SPCRJointDynamicsCollider.ColliderForce.Push) ? -axisDir : axisDir;
                            }

                            float pen = effRadius - dist;
                            float fullDenom = bary.x * bary.x + bary.y * bary.y + bary.z * bary.z;
                            if (fullDenom <= 1e-6f) continue;

                            float scale = pen / fullDenom;
                            if (PointsR[indexA].Weight > EPSILON && bary.x > 0.0f) { RWPtA.Position_Current += dir * (scale * bary.x); PointsRW[indexA] = RWPtA; }
                            if (PointsR[indexB].Weight > EPSILON && bary.y > 0.0f) { RWPtB.Position_Current += dir * (scale * bary.y); PointsRW[indexB] = RWPtB; }
                            if (PointsR[indexC].Weight > EPSILON && bary.z > 0.0f) { RWPtC.Position_Current += dir * (scale * bary.z); PointsRW[indexC] = RWPtC; }
                        }
                    }
                }
            }

            void JobPointColliderUpdate()
            {
                for (int index = 0; index < PointsR.Length; ++index)
                {
                    var ptR = PointsR[index];
                    if (ptR.Weight <= EPSILON) continue;

                    var ptRW = PointsRW[index];
                    float friction = ptRW.Friction;
                    float pr = ptR.PointRadius;

                    for (int i = 0; i < CollidersR.Length; ++i)
                    {
                        var colRW = CollidersRW[i];
                        if (colRW.Enabled == 0 || colRW.ActiveBroadphase == 0)
                            continue;

                        var colR = CollidersR[i];
                        if (!colR.IsInverseCollider)
                        {
                            Vector3 p = ptRW.Position_Current;
                            if (p.x + pr < colRW.WorldBoundsMin.x || p.x - pr > colRW.WorldBoundsMax.x ||
                                p.y + pr < colRW.WorldBoundsMin.y || p.y - pr > colRW.WorldBoundsMax.y ||
                                p.z + pr < colRW.WorldBoundsMin.z || p.z - pr > colRW.WorldBoundsMax.z)
                            {
                                continue;
                            }
                        }

                        if (colR.Height > EPSILON)
                        {
                            if (colR.IsInverseCollider)
                            {
                                if (ptR.AppyInvertCollision == 1 && Collision.PushInFromCapsule(ref colR, ref colRW, ref ptRW.Position_Current))
                                {
                                    friction = Mathf.Max(friction, colR.Friction * 0.25f);
                                }
                            }
                            else
                            {
                                if (Collision.PushoutFromCapsule(ref colR, ref colRW, ref ptRW.Position_Current, ref ptR))
                                {
                                    friction = Mathf.Max(friction, colR.Friction * 0.25f);
                                }
                            }
                        }
                        else
                        {
                            if (colR.IsInverseCollider)
                            {
                                if (ptR.AppyInvertCollision == 1 && Collision.PushInFromSphere(ref colR, ref colRW, ref ptRW.Position_Current))
                                {
                                    friction = Mathf.Max(friction, colR.Friction * 0.25f);
                                }
                            }
                            else
                            {
                                if (Collision.PushoutFromSphere(ref colR, ref colRW, ref ptRW.Position_Current, ref ptR))
                                {
                                    friction = Mathf.Max(friction, colR.Friction * 0.25f);
                                }
                            }
                        }
                    }

                    ptRW.Friction = friction;
                    PointsRW[index] = ptRW;
                }
            }

            void JobConstraintUpdate(float softConstraintScale, bool reverseOrder)
            {
                for (int iter = 0; iter < Constraints.Length; ++iter)
                {
                    int index = reverseOrder ? (Constraints.Length - 1 - iter) : iter;
                    var constraint = Constraints[index];

                    var ptRA = PointsR[constraint.IndexA];
                    var ptRB = PointsR[constraint.IndexB];

                    float WeightA = ptRA.Weight;
                    float WeightB = ptRB.Weight;

                    if ((WeightA <= EPSILON) && (WeightB <= EPSILON))
                        continue;

                    var RWptA = PointsRW[constraint.IndexA];
                    var RWptB = PointsRW[constraint.IndexB];

                    var Direction = RWptB.Position_Current - RWptA.Position_Current;

                    float Distance = Direction.magnitude;

                    float ShrinkLength = constraint.Length;
                    float StretchLength = ShrinkLength;
                    switch (constraint.Type)
                    {
                    case SPCRJointDynamicsController.ConstraintType.Structural_Horizontal:
                    case SPCRJointDynamicsController.ConstraintType.Bending_Horizontal:
                    case SPCRJointDynamicsController.ConstraintType.Shear:
                        StretchLength += ptRA.SliderJointLength + ptRB.SliderJointLength;
                        break;
                    }

                    float Force = 0.0f;
                    if (Distance <= ShrinkLength)
                    {
                        Force = Distance - ShrinkLength;
                    }
                    else if (Distance >= StretchLength)
                    {
                        Force = Distance - StretchLength;
                    }

                    bool IsShrink = Force >= 0.0f;
                    float ConstraintPower;
                    switch (constraint.Type)
                    {
                    case SPCRJointDynamicsController.ConstraintType.Structural_Vertical:
                        ConstraintPower = IsShrink
                            ? (ptRA.StructuralShrinkVertical + ptRB.StructuralShrinkVertical)
                            : (ptRA.StructuralStretchVertical + ptRB.StructuralStretchVertical);
                        break;
                    case SPCRJointDynamicsController.ConstraintType.Structural_Horizontal:
                        ConstraintPower = IsShrink
                            ? Mathf.Min(ConstraintShrinkLimit, ptRA.StructuralShrinkHorizontal + ptRB.StructuralShrinkHorizontal)
                            : (ptRA.StructuralStretchHorizontal + ptRB.StructuralStretchHorizontal);
                        break;
                    case SPCRJointDynamicsController.ConstraintType.Shear:
                        ConstraintPower = IsShrink
                            ? Mathf.Min(ConstraintShrinkLimit, ptRA.ShearShrink + ptRB.ShearShrink)
                            : (ptRA.ShearStretch + ptRB.ShearStretch);
                        break;
                    case SPCRJointDynamicsController.ConstraintType.Bending_Vertical:
                        ConstraintPower = IsShrink
                            ? (ptRA.BendingShrinkVertical + ptRB.BendingShrinkVertical)
                            : (ptRA.BendingStretchVertical + ptRB.BendingStretchVertical);
                        break;
                    case SPCRJointDynamicsController.ConstraintType.Bending_Horizontal:
                        ConstraintPower = IsShrink
                            ? Mathf.Min(ConstraintShrinkLimit, ptRA.BendingShrinkHorizontal + ptRB.BendingShrinkHorizontal)
                            : (ptRA.BendingStretchHorizontal + ptRB.BendingStretchHorizontal);
                        break;
                    default:
                        ConstraintPower = 0.0f;
                        break;
                    }

                    if (constraint.Type != SPCRJointDynamicsController.ConstraintType.Structural_Vertical)
                    {
                        ConstraintPower = Mathf.Min(ConstraintPower * softConstraintScale, 0.95f);
                    }

                    if (ConstraintPower > 0.0f)
                    {
                        var Displacement = Direction.normalized * (Force * ConstraintPower);

                        float WightAB = WeightA + WeightB;
                        RWptA.Position_Current += Displacement * WeightA / WightAB;
                        RWptB.Position_Current -= Displacement * WeightB / WightAB;
                    }

                    if (constraint.IsCollision != 0)
                    {
                        float Friction = 0.0f;
                        Vector3 segMin = Vector3.Min(RWptA.Position_Current, RWptB.Position_Current);
                        Vector3 segMax = Vector3.Max(RWptA.Position_Current, RWptB.Position_Current);

                        float edgeRadius = 0.5f * (ptRA.PointRadius + ptRB.PointRadius);
                        for (int i = 0; i < CollidersR.Length; ++i)
                        {
                            var colRW = CollidersRW[i];
                            if (colRW.Enabled == 0 || colRW.ActiveBroadphase == 0)
                                continue;
                            var colR = CollidersR[i];
                            if (colR.IsInverseCollider)
                                continue;
                            if (!OverlapsAABB(segMin, segMax, colRW.WorldBoundsMin, colRW.WorldBoundsMax))
                                continue;

                            float Radius;
                            Vector3 pointOnLine, pointOnCollider;
                            float segT;
                            if (Collision.CollisionDetection(ref colR, ref colRW, RWptA.Position_Current, RWptB.Position_Current, out pointOnLine, out pointOnCollider, out Radius, out segT, edgeRadius))
                            {
                                var Pushout = pointOnLine - pointOnCollider;
                                var PushoutDistance = Pushout.magnitude;
                                Vector3 pushDir;
                                if (PushoutDistance > 1e-6f)
                                {
                                    pushDir = Pushout / PushoutDistance;
                                }
                                else
                                {
                                    Vector3 prevMid = (RWptA.Position_Previous + RWptB.Position_Previous) * 0.5f - pointOnCollider;
                                    float prevMag = prevMid.magnitude;
                                    pushDir = prevMag > 1e-6f ? (prevMid / prevMag) : Vector3.up;
                                    PushoutDistance = 0.0f;
                                }

                                float pen = Mathf.Max(Radius - PushoutDistance, 0.0f);
                                if (pen > 0.0f)
                                {
                                    float bA = 1.0f - segT;
                                    float bB = segT;
                                    float fullDenom = bA * bA + bB * bB;
                                    if (fullDenom > 1e-6f)
                                    {
                                        float scale = pen / fullDenom;
                                        if (WeightA > EPSILON && bA > 0.0f) RWptA.Position_Current += pushDir * (scale * bA);
                                        if (WeightB > EPSILON && bB > 0.0f) RWptB.Position_Current += pushDir * (scale * bB);
                                    }

                                    var Dot = Vector3.Dot(Vector3.up, pushDir);
                                    Friction = Mathf.Max(Friction, colR.Friction * Mathf.Clamp01(Dot));
                                }
                            }
                        }

                        RWptA.Friction = Mathf.Max(Friction, RWptA.Friction);
                        RWptB.Friction = Mathf.Max(Friction, RWptB.Friction);
                    }

                    PointsRW[constraint.IndexA] = RWptA;
                    PointsRW[constraint.IndexB] = RWptB;
                }
            }

            /// <summary>
            /// 最終拘束後、元アニメ姿勢 (Position_CurrentTransform) からの逸脱を
            /// MovableLimitRadius 以内に収める。ゼロ GO 方式のためターゲット Transform を参照しない。
            /// </summary>
            void ApplyMovableLimitClamp()
            {
                for (int index = 0; index < PointsR.Length; ++index)
                {
                    var ptR = PointsR[index];
                    if (ptR.MovableLimitRadius < 0f) continue;

                    var ptRW = PointsRW[index];
                    var Reference = ptRW.Position_CurrentTransform;
                    var Move = ptRW.Position_Current - Reference;
                    var MoveLength = Move.magnitude;
                    if (MoveLength > ptR.MovableLimitRadius)
                    {
                        ptRW.Position_Current = Reference + Move / MoveLength * ptR.MovableLimitRadius;
                        PointsRW[index] = ptRW;
                    }
                }
            }

            void JobPointUpdatePass2(float StepDelta, float FakeWaveFreq)
            {
                for (int index = 0; index < PointsR.Length; ++index)
                {
                    var ptR = PointsR[index];
                    var ptRW = PointsRW[index];

                    //if (EnablePointRayCollision)
                    //{
                    //    if ((ptRW.Position_Current - ptRW.Position_Previous).sqrMagnitude > 0.01f * 0.01f)
                    //    {
                    //        for (int i = 0; i < ColliderCount; ++i)
                    //        {
                    //            var colR = CollidersR[i];
                    //            var colRW = CollidersRW[i];
                    //            if (colRW.Enabled == 0)
                    //                continue;
                    //
                    //            float Radius;
                    //            Vector3 pointOnLine, pointOnCollider;
                    //            if (Collision.CollisionDetection(ref colR, ref colRW, ptRW.Position_Current, ptRW.Position_Previous, out pointOnLine, out pointOnCollider, out Radius))
                    //            {
                    //                //var Dot = Vector3.Dot(Vector3.up, (pointOnLine - pointOnCollider).normalized);
                    //                //ptRW.Friction = Mathf.Max(ptRW.Friction, colR.Friction * Mathf.Clamp01(Dot));
                    //                ptRW.Position_Current = pointOnLine;
                    //            }
                    //        }
                    //    }
                    //}

                    var CurrentTransformPosition = Vector3.Lerp(ptRW.Position_PreviousTransform, ptRW.Position_CurrentTransform, StepDelta);
                    if (!IsFinite(ptRW.Position_Current))
                    {
                        if (NanResetCounter.IsCreated) NanResetCounter[0] = NanResetCounter[0] + 1;
                        ptRW.Position_Current = CurrentTransformPosition;
                        ptRW.Position_Previous = CurrentTransformPosition;
                    }
                    ptRW.Position_ToTransform = Vector3.Lerp(
                        ptRW.Position_Current, CurrentTransformPosition,
                        Mathf.SmoothStep(0.0f, 1.0f, Mathf.Max(ptR.ForceFadeRatio, BlendRatio)));

                    if (IsFakeWave)
                    {
                        if (ptR.Child == -1)
                        {
                            var A = PointsRW[ptR.Parent].Position_ToTransform;
                            var B = ptRW.Position_ToTransform;
                            Matrix4x4 mAxis = Matrix4x4.LookAt(A, B, Vector3.up);
                            ptRW.FakeWindDirection = Vector3.Lerp(
                                ptRW.FakeWindDirection,
                                new Vector3(mAxis.m01, mAxis.m11, mAxis.m21), 0.5f);

                            FakeWaveFreq += ptR.FakeWaveFreq;
                            var Power = Mathf.Sin(FakeWaveFreq) * FakeWavePower * ptR.FakeWavePower;
                            ptRW.Position_ToTransform += ptRW.FakeWindDirection * Power;
                        }
                    }

                    PointsRW[index] = ptRW;
                    PointsP2T[index] = ptRW.Position_ToTransform;
                }
            }

            void ComputeCapsule(Vector3 SrcPos, Quaternion SrcRot, float SrcHeight, out Vector3 Head, out Vector3 Direction)
            {
                var dir = SrcRot * (Vector3.up * SrcHeight);
                var head = SrcPos - (dir * 0.5f);

                Head = head;
                Direction = dir;
            }

            private Vector3 ApplySystemTransform(Vector3 Point, Vector3 Pivot, Vector3 RootSlideOffset, Quaternion RootRotationOffset)
            {
                return RootRotationOffset * (Point - Pivot) + Pivot + RootSlideOffset;
            }

            bool CheckCollision(ref PointRW RWPtA, ref PointRW RWPtB, ref PointRW RWPtC, Vector3 colliderPosition, ref ColliderR ColR, ref ColliderRW ColRW, out Vector3 intersectionPoint, out Vector3 pointOnCollider, out float radius, out Vector3 pushOut, float extraRadius = 0.0f)
            {
                Ray ray;
                float enter;

                pointOnCollider = colliderPosition;
                radius = ColRW.Radius + extraRadius;

                bool isCapsuleCollider = ColR.Height > EPSILON;

                Vector3 triangleCenter = CenterOfTheTriangle(RWPtA.Position_Current, RWPtB.Position_Current, RWPtC.Position_Current);
                Vector3 colliderDirection = (colliderPosition - triangleCenter).normalized;

                Vector3 planeNormal = Vector3.Cross(RWPtB.Position_Current - RWPtA.Position_Current, RWPtC.Position_Current - RWPtA.Position_Current).normalized;
                float planeDistanceFromOrigin = -Vector3.Dot(planeNormal, RWPtA.Position_Current);
                planeNormal *= -1;

                float dot = Vector3.Dot(colliderDirection, planeNormal);

                if (isCapsuleCollider)
                {
                    Vector3 capDir = ColRW.Direction_Current;
                    float capLenSqr = capDir.sqrMagnitude;
                    float capT = capLenSqr > 1e-8f ? Mathf.Clamp01(Vector3.Dot(triangleCenter - colliderPosition, capDir) / capLenSqr) : 0.0f;
                    pointOnCollider = colliderPosition + capDir * capT;
                    radius = ColRW.Radius * Mathf.Lerp(1.0f, ColR.RadiusTailScale, capT) + extraRadius;

                    colliderDirection = (pointOnCollider - triangleCenter).normalized;
                    dot = Vector3.Dot(colliderDirection, planeNormal);
                    colliderDirection = planeNormal * dot * -1.0f;
                    Vector3 tempPointOnCollider = colliderPosition;

                    ray = new Ray(pointOnCollider, colliderDirection.normalized);
                    if (Raycast(planeNormal * -1, planeDistanceFromOrigin, ray, out enter))
                    {
                        intersectionPoint = ray.GetPoint(enter);
                        if (TriangleContainsPoint(RWPtA.Position_Current, RWPtB.Position_Current, RWPtC.Position_Current, intersectionPoint))
                        {
                            pushOut = intersectionPoint - pointOnCollider;
                            Vector3 towardsCollider = pointOnCollider - intersectionPoint;
                            return towardsCollider.sqrMagnitude <= radius * radius;
                        }
                    }
                    else
                    {
                        if (ColR.ForceType != SPCRJointDynamicsCollider.ColliderForce.Off)
                        {
                            //Forcefully extrude the surface out of the collider
                            pointOnCollider = tempPointOnCollider;
                            Vector3 endVec = colliderPosition + ((ColRW.Direction_Current * 0.5f) * 2.0f);
                            Vector3 colDirVec = ColRW.Direction_Current;

                            if (ColR.ForceType == SPCRJointDynamicsCollider.ColliderForce.Pull)
                            {
                                Vector3 temp = pointOnCollider;
                                pointOnCollider = endVec;
                                endVec = temp;
                                colDirVec *= -1;
                            }

                            ray = new Ray(pointOnCollider, colDirVec);
                            if (Raycast(planeNormal * -1, planeDistanceFromOrigin, ray, out enter))
                            {
                                intersectionPoint = ray.GetPoint(enter);
                                if (TriangleContainsPoint(RWPtA.Position_Current, RWPtB.Position_Current, RWPtC.Position_Current, intersectionPoint))
                                {
                                    Vector3 intersecToEnd = endVec - intersectionPoint;
                                    Vector3 colliderToEndVec = endVec - pointOnCollider;
                                    Vector3 colldierToIntersectVec = intersectionPoint - pointOnCollider;

                                    float pointDot = Vector3.Dot(intersecToEnd, colldierToIntersectVec);
                                    float lineDot = Vector3.Dot(colliderToEndVec, colliderToEndVec);

                                    if (!(pointDot >= 0 && pointDot <= lineDot))
                                    {
                                        pushOut = Vector3.zero;
                                        return false;
                                    }

                                    float dotvalue = Vector3.Dot(colliderToEndVec, colldierToIntersectVec);
                                    float startToEndMag = Vector3.Dot(colliderToEndVec, colliderToEndVec);

                                    endVec = (pointOnCollider + colliderToEndVec.normalized * -radius);
                                    pushOut = intersectionPoint - endVec;

                                    pointOnCollider += colliderToEndVec * (dotvalue / startToEndMag);
                                    Vector3 towardsCollider = pointOnCollider - intersectionPoint;
                                    return towardsCollider.sqrMagnitude <= radius * radius;
                                }
                            }
                        }
                    }
                }
                else
                {
                    //This is for Sphere collider
                    colliderDirection = planeNormal * dot * -1;
                    ray = new Ray(pointOnCollider, colliderDirection.normalized);

                    if (Raycast(planeNormal * -1, planeDistanceFromOrigin, ray, out enter))
                    {
                        intersectionPoint = ray.GetPoint(enter);
                        if (TriangleContainsPoint(RWPtA.Position_Current, RWPtB.Position_Current, RWPtC.Position_Current, intersectionPoint))
                        {
                            pushOut = intersectionPoint - pointOnCollider;
                            Vector3 towardsCollider = pointOnCollider - intersectionPoint;
                            return towardsCollider.sqrMagnitude <= radius * radius;
                        }
                    }
                }
                intersectionPoint = Vector3.zero;
                pushOut = Vector3.zero;
                return false;
            }

            bool Raycast(Vector3 normal, float planeDistance, Ray ray, out float enter)
            {
                float vdot = Vector3.Dot(ray.direction, normal);
                float ndot = -Vector3.Dot(ray.origin, normal) - planeDistance;

                if (Mathf.Abs(vdot) <= EPSILON)
                {
                    enter = 0.0f;
                    return false;
                }

                enter = ndot / vdot;
                return enter > 0.0f;
            }

            Vector3 CenterOfTheTriangle(Vector3 v1, Vector3 v2, Vector3 v3)
            {
                return (v1 + v2 + v3) * (1.0f / 3.0f);
            }

            Vector3 ClosestPointOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c, out Vector3 bary)
            {
                Vector3 ab = b - a;
                Vector3 ac = c - a;
                Vector3 ap = p - a;

                float d1 = Vector3.Dot(ab, ap);
                float d2 = Vector3.Dot(ac, ap);
                if (d1 <= 0.0f && d2 <= 0.0f) { bary = new Vector3(1f, 0f, 0f); return a; }

                Vector3 bp = p - b;
                float d3 = Vector3.Dot(ab, bp);
                float d4 = Vector3.Dot(ac, bp);
                if (d3 >= 0.0f && d4 <= d3) { bary = new Vector3(0f, 1f, 0f); return b; }

                float vc = d1 * d4 - d3 * d2;
                if (vc <= 0.0f && d1 >= 0.0f && d3 <= 0.0f)
                {
                    float v = d1 / (d1 - d3);
                    bary = new Vector3(1f - v, v, 0f);
                    return a + v * ab;
                }

                Vector3 cp = p - c;
                float d5 = Vector3.Dot(ab, cp);
                float d6 = Vector3.Dot(ac, cp);
                if (d6 >= 0.0f && d5 <= d6) { bary = new Vector3(0f, 0f, 1f); return c; }

                float vb = d5 * d2 - d1 * d6;
                if (vb <= 0.0f && d2 >= 0.0f && d6 <= 0.0f)
                {
                    float w = d2 / (d2 - d6);
                    bary = new Vector3(1f - w, 0f, w);
                    return a + w * ac;
                }

                float va = d3 * d6 - d5 * d4;
                if (va <= 0.0f && (d4 - d3) >= 0.0f && (d5 - d6) >= 0.0f)
                {
                    float w = (d4 - d3) / ((d4 - d3) + (d5 - d6));
                    bary = new Vector3(0f, 1f - w, w);
                    return b + w * (c - b);
                }

                float denom = 1.0f / (va + vb + vc);
                float v2 = vb * denom;
                float w2 = vc * denom;
                bary = new Vector3(1.0f - v2 - w2, v2, w2);
                return a + ab * v2 + ac * w2;
            }

            bool TriangleContainsPoint(Vector3 a, Vector3 b, Vector3 c, Vector3 p)
            {
                a -= p;
                b -= p;
                c -= p;

                Vector3 u = Vector3.Cross(a, b);
                Vector3 v = Vector3.Cross(b, c);
                Vector3 w = Vector3.Cross(c, a);

                if (Vector3.Dot(u, v) < 0)
                    return false;
                if (Vector3.Dot(v, w) < 0)
                    return false;
                return true;
            }
        }

        public void PostSimulation(float BlendRatio)
        {
            {
                var Job = new JobApplySimlationResult();
                Job.PointsR = _PointsR;
                Job.PointsRW = _PointsRW;
                Job.PointsP2T = _PointsP2T;
                Job.BlendRatio = BlendRatio;
                WaitJob();
                JobSchedule(_PointTransforms, Job);
            }
        }

        public void WaitSimulation()
        {
            WaitJob();
            if (_NanResetCounter.IsCreated)
            {
                _nanResetCount = _NanResetCounter[0];
            }
        }

        public void DrawGizmos_LateUpdatePoints()
        {
            if (_PointsRW.IsCreated)
            {
                Gizmos.color = Color.cyan;
                for (int i = 0; i < _PointCount; ++i)
                {
                    Gizmos.DrawSphere(_PointsRW[i].Position_CurrentTransform, 0.005f);
                }
            }
        }

        public void DrawGizmos_Points(bool Draw3DGizmo)
        {
            if (Draw3DGizmo)
            {
                if (_PointTransforms != null)
                {
                    for (int i = 0; i < _PointTransforms.Length; ++i)
                    {
                        Gizmos.color = Color.white;
                        Gizmos.DrawSphere(_PointTransforms[i].position, 0.05f);
                        Gizmos.color = Color.blue;
                        DrawArrow(_PointTransforms[i].position, _PointTransforms[i].forward * 0.4f);
                        Gizmos.color = Color.green;
                        DrawArrow(_PointTransforms[i].position, _PointTransforms[i].up * 0.4f);
                        Gizmos.color = Color.red;
                        DrawArrow(_PointTransforms[i].position, _PointTransforms[i].right * 0.4f);
                    }
                }
            }
            else
            {
                if (_PointsRW.IsCreated)
                {
                    Gizmos.color = Color.blue;
                    for (int i = 0; i < _PointCount; ++i)
                    {
                        Gizmos.DrawSphere(_PointsRW[i].Position_Current, 0.005f);
                    }
                }
            }

            Gizmos.matrix = Matrix4x4.identity;
        }

        void DrawArrow(Vector3 pos, Vector3 direction)
        {
            if (direction == Vector3.zero) return;
            Gizmos.DrawLine(pos, pos + direction);
            float arrowHeight = 0.15f;
            float coneAngle = 20.0f;

            Vector3 up = Quaternion.LookRotation(direction) * Quaternion.Euler(180 + coneAngle, 0, 0) * new Vector3(0, 0, 1);
            Vector3 down = Quaternion.LookRotation(direction) * Quaternion.Euler(180 - coneAngle, 0, 0) * new Vector3(0, 0, 1);
            Vector3 right = Quaternion.LookRotation(direction) * Quaternion.Euler(0, 180 + coneAngle, 0) * new Vector3(0, 0, 1);
            Vector3 left = Quaternion.LookRotation(direction) * Quaternion.Euler(0, 180 - coneAngle, 0) * new Vector3(0, 0, 1);

            Vector3 arrowPos = pos + direction;
            up = arrowPos + up * arrowHeight;
            down = arrowPos + down * arrowHeight;
            right = arrowPos + right * arrowHeight;
            left = arrowPos + left * arrowHeight;

            Gizmos.DrawLine(arrowPos, up);
            Gizmos.DrawLine(arrowPos, down);
            Gizmos.DrawLine(arrowPos, right);
            Gizmos.DrawLine(arrowPos, left);

            Gizmos.DrawLine(up, right);
            Gizmos.DrawLine(right, down);
            Gizmos.DrawLine(down, left);
            Gizmos.DrawLine(left, up);

            arrowPos = arrowPos - direction * (arrowHeight - 0.01f);
            Gizmos.DrawLine(arrowPos, up);
            Gizmos.DrawLine(arrowPos, down);
            Gizmos.DrawLine(arrowPos, right);
            Gizmos.DrawLine(arrowPos, left);
        }

        public void DrawGizmos_Constraints(int A, int B)
        {
            Gizmos.DrawLine(_PointTransforms[A].position, _PointTransforms[B].position);
        }

        public void DrawGizmos_Constraint(bool StructuralVertical, bool StructuralHorizontal, bool Shear, bool BendingVertical, bool BendingHorizontal)
        {
            //if (!Application.isPlaying) return;
            //if (_Constraints == null) return;
            //if (_PointsRW == null) return;

            //Gizmos.color = new Color(1.0f, 0.0f, 0.0f);

            //foreach (var constraint in _Constraints)
            //{
            //    for (int i = 0; i < constraint.Length; ++i)
            //    {
            //        var A = _PointsRW[constraint[i].IndexA];
            //        var B = _PointsRW[constraint[i].IndexB];
            //        Gizmos.DrawLine(A.Position, B.Position);
            //    }
            //}
        }

        public void DrawGizmos_ColliderEx()
        {
            var BoundsColor = new Color(0.4f, 0.4f, 0.4f, 1.0f);
            for (int i = 0; i < _CollidersRW.Length; i++)
            {
                if (_CollidersRW[i].Enabled == 0)
                    continue;

                Vector3 CurHead, CurTail, OldHead, OldTail;

                ComputeCapsule_Pos(
                    _CollidersRW[i].Position_CurrentTransform,
                    _CollidersRW[i].Direction_CurrentTransform,
                    _CollidersR[i].Height,
                    out CurHead, out CurTail);
                ComputeCapsule_Pos(
                    _CollidersRW[i].Position_PreviousTransform,
                    _CollidersRW[i].Direction_PreviousTransform,
                    _CollidersR[i].Height,
                    out OldHead, out OldTail);

                Gizmos.color = Color.black;
                Gizmos.DrawLine(CurHead, OldHead);
                Gizmos.DrawLine(CurTail, OldTail);

                Gizmos.color = Color.gray;
                Gizmos.DrawLine(OldHead, OldTail);

                var LocalToWorld = _CollidersRW[i].WorldToLocal.inverse;
                var BoundsMin = _CollidersRW[i].LocalBounds.min;
                var BoundsMax = _CollidersRW[i].LocalBounds.max;

                var BV000 = LocalToWorld.MultiplyPoint(new Vector3(BoundsMin.x, BoundsMin.y, BoundsMin.z));
                var BV100 = LocalToWorld.MultiplyPoint(new Vector3(BoundsMax.x, BoundsMin.y, BoundsMin.z));
                var BV010 = LocalToWorld.MultiplyPoint(new Vector3(BoundsMin.x, BoundsMax.y, BoundsMin.z));
                var BV110 = LocalToWorld.MultiplyPoint(new Vector3(BoundsMax.x, BoundsMax.y, BoundsMin.z));
                var BV001 = LocalToWorld.MultiplyPoint(new Vector3(BoundsMin.x, BoundsMin.y, BoundsMax.z));
                var BV101 = LocalToWorld.MultiplyPoint(new Vector3(BoundsMax.x, BoundsMin.y, BoundsMax.z));
                var BV011 = LocalToWorld.MultiplyPoint(new Vector3(BoundsMin.x, BoundsMax.y, BoundsMax.z));
                var BV111 = LocalToWorld.MultiplyPoint(new Vector3(BoundsMax.x, BoundsMax.y, BoundsMax.z));

                Gizmos.color = BoundsColor;
                // X
                Gizmos.DrawLine(BV000, BV100);
                Gizmos.DrawLine(BV010, BV110);
                Gizmos.DrawLine(BV001, BV101);
                Gizmos.DrawLine(BV011, BV111);
                // Y
                Gizmos.DrawLine(BV000, BV010);
                Gizmos.DrawLine(BV100, BV110);
                Gizmos.DrawLine(BV001, BV011);
                Gizmos.DrawLine(BV101, BV111);
                // Z
                Gizmos.DrawLine(BV000, BV001);
                Gizmos.DrawLine(BV100, BV101);
                Gizmos.DrawLine(BV010, BV011);
                Gizmos.DrawLine(BV110, BV111);
            }
        }

        class Collision
        {
            public static bool PushoutFromSphere(Vector3 Center, float Radius, float pointRadius, ref Vector3 point)
            {
                var direction = point - Center;
                var sqrDirectionLength = direction.sqrMagnitude;
                float minDist = Radius + pointRadius;
                if (sqrDirectionLength > SQR_EPSILON)
                {
                    float dist = Mathf.Sqrt(sqrDirectionLength);
                    if (dist < minDist)
                    {
                        point = Center + direction * (minDist / dist);
                        return true;
                    }
                }
                else if (minDist > 0.0f)
                {
                    point = Center + Vector3.up * minDist;
                    return true;
                }
                return false;
            }

            public static bool PushoutFromSphere(ref ColliderR colR, ref ColliderRW colRW, ref Vector3 point, ref PointR pointR)
            {
                return PushoutFromSphere(colRW.Position_Current, colRW.Radius, pointR.PointRadius, ref point);
            }

            public static bool PushoutFromCapsule(ref ColliderR colR, ref ColliderRW colRW, ref Vector3 point, ref PointR pointR)
            {
                var capsuleVec = colRW.Direction_Current;
                var capsuleVecNormal = capsuleVec.normalized;
                var capsulePos = colRW.Position_Current;
                var targetVec = point - capsulePos;
                var distanceOnVec = Vector3.Dot(capsuleVecNormal, targetVec);
                if (distanceOnVec <= 0.0f)
                {
                    return PushoutFromSphere(capsulePos, colRW.Radius, pointR.PointRadius, ref point);
                }
                else if (distanceOnVec >= colR.Height)
                {
                    return PushoutFromSphere(capsulePos + capsuleVec, colRW.Radius * colR.RadiusTailScale, pointR.PointRadius, ref point);
                }
                else
                {
                    var positionOnVec = capsulePos + (capsuleVecNormal * distanceOnVec);
                    var pushoutVec = point - positionOnVec;
                    var sqrPushoutDistance = pushoutVec.sqrMagnitude;
                    var Radius = colRW.Radius * Mathf.Lerp(1.0f, colR.RadiusTailScale, distanceOnVec / colR.Height);
                    float minDist = Radius + pointR.PointRadius;
                    if (sqrPushoutDistance > SQR_EPSILON)
                    {
                        float dist = Mathf.Sqrt(sqrPushoutDistance);
                        if (dist < minDist)
                        {
                            point = positionOnVec + pushoutVec * (minDist / dist);
                            return true;
                        }
                    }
                    else if (minDist > 0.0f)
                    {
                        Vector3 fallback = Vector3.Cross(capsuleVecNormal, Vector3.right);
                        if (fallback.sqrMagnitude <= SQR_EPSILON) fallback = Vector3.Cross(capsuleVecNormal, Vector3.forward);
                        point = positionOnVec + fallback.normalized * minDist;
                        return true;
                    }
                    return false;
                }
            }

            public static bool PushInFromSphere(ref ColliderR colR, ref ColliderRW colRW, ref Vector3 point)
            {
                return PushInFromSphere(colRW.Position_Current, colRW.Radius, ref point);
            }

            public static bool PushInFromSphere(Vector3 Center, float Radius, ref Vector3 point)
            {
                var direction = Center - point;
                var sqrDirectionLength = direction.sqrMagnitude;
                var radius = Radius;

                if (sqrDirectionLength > SQR_EPSILON)
                {
                    if (sqrDirectionLength > radius * radius)
                    {
                        var directionLength = Mathf.Sqrt(sqrDirectionLength);
                        point = point + direction.normalized * (directionLength - radius);
                        return true;
                    }
                }
                return false;
            }

            public static bool PushInFromCapsule(ref ColliderR colR, ref ColliderRW colRW, ref Vector3 point)
            {
                var capsuleVec = colRW.Direction_Current;
                var capsuleVecNormal = capsuleVec.normalized;
                var capsulePos = colRW.Position_Current;
                var targetVec = point - capsulePos;
                var distanceOnVec = Vector3.Dot(capsuleVecNormal, targetVec);
                if (distanceOnVec <= EPSILON)
                {
                    return PushInFromSphere(capsulePos, colRW.Radius, ref point);
                }
                else if (distanceOnVec >= colR.Height)
                {
                    return PushInFromSphere(capsulePos + capsuleVec, colRW.Radius * colR.RadiusTailScale, ref point);
                }
                else
                {
                    var positionOnVec = (capsulePos + (capsuleVecNormal * distanceOnVec));

                    var pullInVec = positionOnVec - point;
                    var sqrPullInDistance = pullInVec.sqrMagnitude;
                    if (sqrPullInDistance > SQR_EPSILON)
                    {
                        var Radius = colRW.Radius * Mathf.Lerp(1.0f, colR.RadiusTailScale, distanceOnVec / colR.Height);
                        if (sqrPullInDistance > Radius * Radius)
                        {
                            var pullInDistance = Mathf.Sqrt(sqrPullInDistance);
                            point = point + pullInVec.normalized * (pullInDistance - Radius);
                            return true;
                        }
                    }
                    return false;
                }
            }

            public static bool CollisionDetection_Sphere(Vector3 center, float radius, Vector3 point1, Vector3 point2, out Vector3 pointOnLine, out Vector3 pointOnCollider, out float Radius, out float segT, float extraRadius = 0.0f)
            {
                var direction = point2 - point1;
                var directionLength = direction.magnitude;
                Radius = radius + extraRadius;
                pointOnCollider = center;

                if (directionLength <= 1e-6f)
                {
                    segT = 0.0f;
                    pointOnLine = point1;
                    return (pointOnCollider - pointOnLine).sqrMagnitude <= Radius * Radius;
                }

                direction /= directionLength;

                var toCenter = center - point1;
                var dot = Vector3.Dot(direction, toCenter);
                segT = Mathf.Clamp01(dot / directionLength);
                var pointOnDirection = direction * (segT * directionLength);

                pointOnLine = pointOnDirection + point1;

                if ((pointOnCollider - pointOnLine).sqrMagnitude > Radius * Radius)
                {
                    return false;
                }

                return true;
            }

            public static bool CollisionDetection_Capsule(ref ColliderR colR, ref ColliderRW colRW, Vector3 point1, Vector3 point2, out Vector3 pointOnLine, out Vector3 pointOnCollider, out float Radius, out float segT, float extraRadius = 0.0f)
            {
                var capsuleDir = colRW.Direction_Current;
                var capsulePos = colRW.Position_Current;
                var pointDir = point2 - point1;

                float t1;
                var sqrDistance = ComputeNearestPoints(capsulePos, capsuleDir, point1, pointDir, out t1, out segT, out pointOnCollider, out pointOnLine);
                Radius = colRW.Radius * Mathf.Lerp(1.0f, colR.RadiusTailScale, t1) + extraRadius;

                return sqrDistance <= Radius * Radius;
            }

            public static bool CollisionDetection(ref ColliderR colR, ref ColliderRW colRW, Vector3 point1, Vector3 point2, out Vector3 pointOnLine, out Vector3 pointOnCollider, out float Radius, out float segT, float extraRadius = 0.0f)
            {
                if (colR.Height <= EPSILON)
                {
                    return CollisionDetection_Sphere(colRW.Position_Current, colRW.Radius, point1, point2, out pointOnLine, out pointOnCollider, out Radius, out segT, extraRadius);
                }
                else
                {
                    return CollisionDetection_Capsule(ref colR, ref colRW, point1, point2, out pointOnLine, out pointOnCollider, out Radius, out segT, extraRadius);
                }
            }

            public static float ComputeNearestPoints(Vector3 posP, Vector3 dirP, Vector3 posQ, Vector3 dirQ, out float tP, out float tQ, out Vector3 pointOnP, out Vector3 pointOnQ)
            {
                Vector3 r = posP - posQ;
                float a = Vector3.Dot(dirP, dirP);
                float e = Vector3.Dot(dirQ, dirQ);
                float f = Vector3.Dot(dirQ, r);

                if (a <= 1e-8f && e <= 1e-8f)
                {
                    tP = 0.0f;
                    tQ = 0.0f;
                    pointOnP = posP;
                    pointOnQ = posQ;
                    return (pointOnP - pointOnQ).sqrMagnitude;
                }

                if (a <= 1e-8f)
                {
                    tP = 0.0f;
                    tQ = Mathf.Clamp01(f / e);
                }
                else
                {
                    float c = Vector3.Dot(dirP, r);
                    if (e <= 1e-8f)
                    {
                        tQ = 0.0f;
                        tP = Mathf.Clamp01(-c / a);
                    }
                    else
                    {
                        float b = Vector3.Dot(dirP, dirQ);
                        float denom = a * e - b * b;
                        if (denom > 1e-8f)
                        {
                            tP = Mathf.Clamp01((b * f - c * e) / denom);
                        }
                        else
                        {
                            tP = 0.0f;
                        }

                        tQ = (b * tP + f) / e;
                        if (tQ < 0.0f)
                        {
                            tQ = 0.0f;
                            tP = Mathf.Clamp01(-c / a);
                        }
                        else if (tQ > 1.0f)
                        {
                            tQ = 1.0f;
                            tP = Mathf.Clamp01((b - c) / a);
                        }
                    }
                }

                pointOnP = posP + dirP * tP;
                pointOnQ = posQ + dirQ * tQ;
                return (pointOnQ - pointOnP).sqrMagnitude;
            }

            public static bool PushInCollisionDetection(ref ColliderR colR, ref ColliderRW colRW, Vector3 point1, Vector3 point2, out Vector3 pointOnLine, out Vector3 pointOnCollider, out float Radius)
            {
                if (colR.Height <= EPSILON)
                {
                    return PushInCollisionDetection_Sphere(colRW.Position_Current, colRW.Radius, point1, point2, out pointOnLine, out pointOnCollider, out Radius);
                }
                else
                {
                    CollisionDetection_Capsule(ref colR, ref colRW, point1, point2, out pointOnLine, out pointOnCollider, out Radius, out _);
                    return false;
                }
            }

            public static bool PushInCollisionDetection_Sphere(Vector3 center, float radius, Vector3 point1, Vector3 point2, out Vector3 pointOnLine, out Vector3 pointOnCollider, out float Radius)
            {
                var direction = point2 - point1;
                var directionLength = direction.magnitude;
                if (directionLength <= 1e-6f)
                {
                    pointOnLine = point1;
                    pointOnCollider = center;
                    Radius = radius;
                    return false;
                }
                direction /= directionLength;

                var toCenter = center - point1;
                var dot = Vector3.Dot(direction, toCenter);
                var pointOnDirection = direction * Mathf.Clamp(dot, 0.0f, directionLength);

                pointOnCollider = center;
                pointOnLine = pointOnDirection + point1;
                Radius = radius;

                if ((pointOnCollider - pointOnLine).sqrMagnitude > radius * radius)
                {
                    return false;
                }

                return true;
            }
        }

        interface Job
        {
            void Execute();
        }

        void JobSchedule<T>(T job)
             where T : Job
        {
            job.Execute();
        }

        interface JobParallelFor
        {
            void Execute(int index);
        }

        void JobSchedule<T>(int Count, T job)
             where T : JobParallelFor
        {
            for (int index = 0; index < Count; ++index)
            {
                job.Execute(index);
            }
        }

        interface JobParallelForTransform
        {
            void Execute(int index, Transform t);
        }

        void JobSchedule<T>(Transform[] t, T job)
             where T : JobParallelForTransform
        {
            if (t == null) return;
            for (int index = 0; index < t.Length; ++index)
            {
                var tr = t[index];
                if (tr == null) continue;
                job.Execute(index, tr);
            }
        }

#if ENABLE_BURST
        [Unity.Burst.BurstCompile]
#endif//ENABLE_BURST
        struct JobTransformInitialize
#if ENABLE_JOBSYSTEM
            : IJobParallelForTransform, JobParallelForTransform
#else//ENABLE_JOBSYSTEM
            : JobParallelForTransform
#endif//ENABLE_JOBSYSTEM
        {
            public NativeArray<PointR> PointsR;

#if ENABLE_JOBSYSTEM
            void IJobParallelForTransform.Execute(int index, TransformAccess transform)
            {
                var ptR = PointsR[index];

                transform.localRotation = ptR.InitialLocalRotation;
                transform.localPosition = ptR.InitialLocalPosition;
            }
#endif//ENABLE_JOBSYSTEM
            public void Execute(int index, Transform transform)
            {
                var ptR = PointsR[index];

                transform.localRotation = ptR.InitialLocalRotation;
                transform.localPosition = ptR.InitialLocalPosition;
            }
        }

#if ENABLE_BURST
        [Unity.Burst.BurstCompile]
#endif//ENABLE_BURST
        struct JobCaptureCurrentPositionFromTransform
#if ENABLE_JOBSYSTEM
            : IJobParallelForTransform, JobParallelForTransform
#else//ENABLE_JOBSYSTEM
            : JobParallelForTransform
#endif//ENABLE_JOBSYSTEM
        {
            public NativeArray<PointRW> PointsRW;

#if ENABLE_JOBSYSTEM
            void IJobParallelForTransform.Execute(int index, TransformAccess transform)
            {
                var ptRW = PointsRW[index];
                ptRW.Position_PreviousTransform = PointsRW[index].Position_CurrentTransform;
                ptRW.Position_CurrentTransform = transform.position;
                PointsRW[index] = ptRW;
            }
#endif//ENABLE_JOBSYSTEM
            public void Execute(int index, Transform transform)
            {
                var ptRW = PointsRW[index];
                ptRW.Position_PreviousTransform = PointsRW[index].Position_CurrentTransform;
                ptRW.Position_CurrentTransform = transform.position;
                PointsRW[index] = ptRW;
            }
        }

#if ENABLE_BURST
        [Unity.Burst.BurstCompile]
#endif//ENABLE_BURST
        struct JobUpdateColliderTransform
#if ENABLE_JOBSYSTEM
            : IJobParallelForTransform, JobParallelForTransform
#else//ENABLE_JOBSYSTEM
            : JobParallelForTransform
#endif//ENABLE_JOBSYSTEM
        {
            public NativeArray<ColliderRW> CollidersRW;
            [ReadOnly] public NativeArray<ColliderR> CollidersR;

#if ENABLE_JOBSYSTEM
            void IJobParallelForTransform.Execute(int index, TransformAccess transform)
            {
                var Src = CollidersR[index];
                var Dst = CollidersRW[index];

                Dst.Position_PreviousTransform = Dst.Position_CurrentTransform;
                Dst.Position_CurrentTransform = transform.position;

                if (Src.Height > EPSILON)
                {
                    Dst.Direction_PreviousTransform = Dst.Direction_CurrentTransform;
                    Dst.Direction_CurrentTransform = transform.rotation;
                }

#if UNITY_EDITOR
                Dst.WorldToLocal = transform.worldToLocalMatrix;
#endif

                CollidersRW[index] = Dst;
            }
#endif//ENABLE_JOBSYSTEM
            public void Execute(int index, Transform transform)
            {
                var Src = CollidersR[index];
                var Dst = CollidersRW[index];

                Dst.Position_PreviousTransform = Dst.Position_CurrentTransform;
                Dst.Position_CurrentTransform = transform.position;

                if (Src.Height > EPSILON)
                {
                    Dst.Direction_PreviousTransform = Dst.Direction_CurrentTransform;
                    Dst.Direction_CurrentTransform = transform.rotation;
                }

#if UNITY_EDITOR
                Dst.WorldToLocal = transform.worldToLocalMatrix;
#endif

                CollidersRW[index] = Dst;
            }
        }

#if ENABLE_BURST
        [Unity.Burst.BurstCompile]
#endif//ENABLE_BURST
        struct JobCaptureTransformPosition
#if ENABLE_JOBSYSTEM
            : IJobParallelForTransform, JobParallelForTransform
#else//ENABLE_JOBSYSTEM
            : JobParallelForTransform
#endif//ENABLE_JOBSYSTEM
        {
            public NativeArray<Vector3> Positions;

#if ENABLE_JOBSYSTEM
            void IJobParallelForTransform.Execute(int index, TransformAccess transform)
            {
                Positions[index] = transform.position;
            }
#endif//ENABLE_JOBSYSTEM
            public void Execute(int index, Transform transform)
            {
                Positions[index] = transform.position;
            }
        }

#if ENABLE_BURST
        [Unity.Burst.BurstCompile]
#endif//ENABLE_BURST
        struct JobApplySimlationResult
#if ENABLE_JOBSYSTEM
            : IJobParallelForTransform, JobParallelForTransform
#else//ENABLE_JOBSYSTEM
            : JobParallelForTransform
#endif//ENABLE_JOBSYSTEM
        {
            public NativeArray<PointRW> PointsRW;
            [ReadOnly] public NativeArray<PointR> PointsR;
            [ReadOnly] public NativeArray<Vector3> PointsP2T;
            [ReadOnly] public float BlendRatio;

#if ENABLE_JOBSYSTEM
            void IJobParallelForTransform.Execute(int index, TransformAccess transform)
            {
                var ptR = PointsR[index];
                var ptRW = PointsRW[index];

                if (ptR.Weight >= EPSILON)
                {
                    var Direction = ptRW.Position_ToTransform - PointsP2T[ptR.Parent];
                    var RealLength = Direction.magnitude;
                    if (RealLength > EPSILON)
                    {
                        ptRW.Direction_Previous = Direction;
                        if (ptR.HasSingularParentScale == 0)
                        {
                            transform.position = ptRW.Position_ToTransform;
                        }
                        SetRotation(ref ptR, ref ptRW, transform, 0.0f);
                    }
                    else
                    {
                        ptRW.Position_ToTransform = PointsP2T[ptR.Parent] + ptRW.Direction_Previous;
                    }
                }
                else
                {
                    ptRW.Position_ToTransform = transform.position;
                    if (ptR.Child != -1)
                    {
                        SetRotation(ref ptR, ref ptRW, transform, Mathf.Max(PointsR[ptR.Child].ForceFadeRatio, BlendRatio));
                    }
                    else
                    {
                        SetRotation(ref ptR, ref ptRW, transform, BlendRatio);
                    }
                }

                PointsRW[index] = ptRW;
            }

            void SetRotation(ref PointR ptR, ref PointRW ptRW, TransformAccess transform, float blendRatio)
            {
                transform.localRotation = Quaternion.Slerp(ptR.InitialLocalRotation, transform.localRotation, blendRatio);
                if (ptR.Child != -1)
                {
                    var Direction = PointsP2T[ptR.Child] - ptRW.Position_ToTransform;
                    if (Direction.sqrMagnitude > SQR_EPSILON)
                    {
                        Vector3 AimVector = transform.rotation * ptR.BoneAxis;
                        float aimSqr = AimVector.sqrMagnitude;
                        if (aimSqr > SQR_EPSILON)
                        {
                            Vector3 aimNorm = AimVector / Mathf.Sqrt(aimSqr);
                            Vector3 dirNorm = Direction.normalized;
                            Quaternion AimRotation;
                            if (Vector3.Dot(aimNorm, dirNorm) < -0.999f)
                            {
                                Vector3 flipAxis = Vector3.Cross(aimNorm, transform.rotation * Vector3.right);
                                if (flipAxis.sqrMagnitude <= SQR_EPSILON)
                                    flipAxis = Vector3.Cross(aimNorm, transform.rotation * Vector3.forward);
                                if (flipAxis.sqrMagnitude <= SQR_EPSILON)
                                    flipAxis = Vector3.Cross(aimNorm, Vector3.forward);
                                AimRotation = Quaternion.AngleAxis(180.0f, flipAxis.normalized);
                            }
                            else
                            {
                                AimRotation = Quaternion.FromToRotation(aimNorm, dirNorm);
                            }
                            transform.rotation = Quaternion.Slerp(AimRotation * transform.rotation, transform.rotation, blendRatio);
                        }
                    }
                }
            }
#endif//ENABLE_JOBSYSTEM

            public void Execute(int index, Transform transform)
            {
                var ptR = PointsR[index];
                var ptRW = PointsRW[index];

                if (ptR.Weight >= EPSILON)
                {
                    var Direction = ptRW.Position_ToTransform - PointsP2T[ptR.Parent];
                    var RealLength = Direction.magnitude;
                    if (RealLength > EPSILON)
                    {
                        ptRW.Direction_Previous = Direction;
                        if (ptR.HasSingularParentScale == 0)
                        {
                            transform.position = ptRW.Position_ToTransform;
                        }
                        SetRotation(ref ptR, ref ptRW, transform, 0.0f);
                    }
                    else
                    {
                        ptRW.Position_ToTransform = PointsP2T[ptR.Parent] + ptRW.Direction_Previous;
                    }
                }
                else
                {
                    ptRW.Position_ToTransform = transform.position;
                    if (ptR.Child != -1)
                    {
                        SetRotation(ref ptR, ref ptRW, transform, Mathf.Max(PointsR[ptR.Child].ForceFadeRatio, BlendRatio));
                    }
                    else
                    {
                        SetRotation(ref ptR, ref ptRW, transform, BlendRatio);
                    }
                }

                PointsRW[index] = ptRW;
            }

            void SetRotation(ref PointR ptR, ref PointRW ptRW, Transform transform, float blendRatio)
            {
                transform.localRotation = Quaternion.Slerp(ptR.InitialLocalRotation, transform.localRotation, blendRatio);
                if (ptR.Child != -1)
                {
                    var Direction = PointsP2T[ptR.Child] - ptRW.Position_ToTransform;
                    if (Direction.sqrMagnitude > SQR_EPSILON)
                    {
                        Vector3 AimVector = transform.rotation * ptR.BoneAxis;
                        float aimSqr = AimVector.sqrMagnitude;
                        if (aimSqr > SQR_EPSILON)
                        {
                            Vector3 aimNorm = AimVector / Mathf.Sqrt(aimSqr);
                            Vector3 dirNorm = Direction.normalized;
                            Quaternion AimRotation;
                            if (Vector3.Dot(aimNorm, dirNorm) < -0.999f)
                            {
                                Vector3 flipAxis = Vector3.Cross(aimNorm, transform.rotation * Vector3.right);
                                if (flipAxis.sqrMagnitude <= SQR_EPSILON)
                                    flipAxis = Vector3.Cross(aimNorm, transform.rotation * Vector3.forward);
                                if (flipAxis.sqrMagnitude <= SQR_EPSILON)
                                    flipAxis = Vector3.Cross(aimNorm, Vector3.forward);
                                AimRotation = Quaternion.AngleAxis(180.0f, flipAxis.normalized);
                            }
                            else
                            {
                                AimRotation = Quaternion.FromToRotation(aimNorm, dirNorm);
                            }
                            transform.rotation = Quaternion.Slerp(AimRotation * transform.rotation, transform.rotation, blendRatio);
                        }
                    }
                }
            }
        }

    }
}
