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
using Xpbd = SPCRSkirt.Core.SkirtXpbdSolverLogic;
using Vec3f = SPCRSkirt.Deform.Vec3f;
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
    public partial class SPCRJointDynamicsJob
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
            public float FakeWavePower;
            public float FakeWaveFreq;
            public float ParentLength;
            public float HorizontalTension, HorizontalCompression, HorizontalSlack;
            public float ShearStiffness, BendingVertical, BendingHorizontal, VerticalStiffness;
            public float WindForceScale;
            public float PointRadius;
            public float LimitPower;
            public Vector3 Gravity;
            public float GravityScale;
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
            public float ParentLength;
            public float HorizontalTension, HorizontalCompression, HorizontalSlack;
            public float ShearStiffness, BendingVertical, BendingHorizontal, VerticalStiffness;
            public float WindForceScale;
            public float FakeWavePower;
            public float FakeWaveFreq;
            public float ForceFadeRatio;
            public float PointRadius;
            public float LimitPower;
            public Vector3 Gravity;
            public float GravityScale;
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
            public int SelfHand;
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
        public const int SelfLeftHand = 1, SelfRightHand = 2;

        public struct GrabPinR
        {
            public int Active;
            public int PointIndex;
            public Vector3 TargetPosition;
            public float Weight;
            public float ReleaseHardnessScale;
            public int SelfHand, TargetId;
        }

        public struct AngleLimitConfig
        {
            public float angleLimit;
            public bool limitFromRoot;
        }

        public sealed class ConstraintTable
        {
            public Constraint[] Edges;
            public int NonVerticalCount, RestGeneration;
            public Xpbd.Edge[] Horizontal;
            public int[] Roots;
            public bool Loop, ComputeHorizontal, Rigid;
        }

        struct PointWork
        {
            public Vector3 Start, Free, GrabCompensation, ContactCompensation, ReleaseShift;
            public Vector3 AngleCompensation, LimitCompensation;
            public Vector3 Normal0, Normal1;
            public float Normal0Mag, Normal1Mag;
            public Xpbd.StretchState Stretch;
            // The applied substep factor q, including intermediate path placements.
            public float Drive;
            public bool HasGrabCorrection => Drive > 0f || ReleaseShift.sqrMagnitude > 0f;
            public float RemainingMin, RemainingMax;
            public int Slot, Locked;
        }

        struct PinWork
        {
            public int Valid, Missed, Clamped, NormalCollider;
            public Vector3 Raw, Target, PreviousRaw, Normal;
            public int HasPrevious;
            public float Weight;
        }

        struct Residual
        {
            public float Limit, Pin, Contact, Vertical;
            public int AngleHitCount, AngleFallbackCount;
            public float MaxAngleBefore, MaxAngleShift;
            public float VResAfterRelax, VResAfterRing, VResAfterAngle, VResAfterContact;
            public float MaxReconstructedSpeed;
        }

        // Only this owner (or an uncommitted pending owner) may dispose the buffers.
        struct Owned
        {
            public NativeArray<PointR> PointsR;
            public NativeArray<PointRW> PointsRW;
            public NativeArray<Vector3> PointsP2T;
            public NativeArray<Vector3> MovableLimitTargets;
            public NativeArray<Constraint> Constraints;
            public NativeArray<int> SurfaceConstraints;
            public NativeArray<ColliderR> CollidersR;
            public NativeArray<ColliderRW> CollidersRW;
            public NativeArray<int> ActiveColliders;
            public NativeArray<Plane> FlatPlanes;
            public NativeArray<GrabberR> GrabbersR;
            public NativeArray<GrabberRW> GrabbersRW;
            public NativeArray<GrabPinR> GrabPins;
            public NativeArray<int> NanResetCounter;
            public NativeArray<L1Execution> Execution;
            public NativeArray<L1Pin> TracePins;
            public NativeArray<float> ConstraintLambdas;
            public NativeArray<int> HorizAdjStart;
            public NativeArray<int> HorizAdjIdx;
            public NativeArray<int> PointRootIds;
            public NativeArray<int> Queue;
            public NativeArray<Xpbd.GrabState> States;
            public NativeArray<PointWork> Work;
            public NativeArray<PinWork> Pins;
            public NativeArray<int> Order;
            public NativeArray<Residual> Residuals;
            public int PointCount, ConstraintCount, NonVerticalCount, AdjCount, RootCount;
            public int ColliderCount, SurfaceCount, PlaneCount, GrabberCount, RestGeneration;
            public bool Loop, ComputeHorizontal, Rigid;
        }

        Owned _owned;
        bool _retiring, _lastSimulationActive;
        float _reachScale = 1.05f;
        int _spreadHops = 2;
        int _publishedFrame = -1;
        int _pausedFrame = -1;
        public bool HasHeldGrab(int slot) => _bInitialized && (uint)slot < MaxGrabPins &&
            _pausedFrame == Time.frameCount && _published[slot].Valid != 0;
        readonly PinWork[] _published = new PinWork[MaxGrabPins];
        public int GrabGeneration { get; private set; }
        public float MovableLimitResidual { get; private set; }
        public float GrabResidual { get; private set; }
        public float ContactResidual { get; private set; }
        public float VerticalResidual { get; private set; }
        public int AngleHitCount { get; private set; }
        public int AngleFallbackCount { get; private set; }
        public float MaxAngleBefore { get; private set; }
        public float MaxAngleShift { get; private set; }
        public float VResAfterRelax { get; private set; }
        public float VResAfterRing { get; private set; }
        public float VResAfterAngle { get; private set; }
        public float VResAfterContact { get; private set; }
        public float MaxReconstructedSpeed { get; private set; }

        bool _bInitialized = false;
#if ENABLE_JOBSYSTEM
        JobHandle _hJob = default;
#endif//ENABLE_JOBSYSTEM
        Transform _RootBone;
        Quaternion _PreviousRootRotation;
        Vector3 _PreviousRootPosition;
        int _MaxPointDepth;
        Transform[] _PointTransforms;

        Transform[] _MovableLimitTargetTransforms;

        SPCRJointDynamicsCollider[] _RefColliders;
        Transform[] _CollidersTransforms;
        private byte[] _ColliderGroupEnabled = new byte[0];

        Transform[] _FlatPlanesTransform;
        SPCRJointDynamicsPointGrabber[] _RefGrabbers;
        AngleLimitConfig _AngleLockConfig;
        float _FakeWaveCounter;

        public static bool ForceMainThread = false;
        public static bool SkipRedundantInitialBroadphase = true;
        public static bool CompactActiveColliders = true;
        private float _lastStepTime;
        private int _lastSubSteps;
        private L1NanResets _nanResets;
        private bool _scheduled = false;
        private int _settleCount;
        private float _previousStepTime;
        private float _lastSettleTime = -10.0f;
        private System.Collections.Generic.List<RaisedCapsuleInfo> _settleRaisedCapsules = new System.Collections.Generic.List<RaisedCapsuleInfo>();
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
            if (_scheduled) return "Simulation pending";
            if (!_bInitialized || !_owned.PointsRW.IsCreated || _owned.PointCount == 0)
            {
                return "Not initialized";
            }

            int tipIdx = Mathf.Min(3, _owned.PointCount - 1);
            var rootRW = _owned.PointsRW[0];
            var tipRW = _owned.PointsRW[tipIdx];
            var tipR = (_owned.PointsR.IsCreated && tipIdx < _owned.PointCount) ? _owned.PointsR[tipIdx] : default(PointR);
            int cstCount = ConstraintCount;
            Vector3 rootLive = (_PointTransforms != null && _PointTransforms[0] != null) ? _PointTransforms[0].position : Vector3.zero;
            Vector3 tipLive = (_PointTransforms != null && _PointTransforms[tipIdx] != null) ? _PointTransforms[tipIdx].position : Vector3.zero;
            float deltaTip = (tipRW.Position_Current - tipRW.Position_CurrentTransform).magnitude;

            string rootBoneName = _RootBone != null ? _RootBone.name : "null";

            return string.Format(
                "StepTime={0:F4} Sub={1} NaNResets={2} Settles={11} | Root Rest={3:F3} Live={4:F3} | Tip[{5}] Rest={6:F3} Sim={7:F3} Applied={8:F3} Live={9:F3} |Sim-Rest|={10:F4} | G=({12:F1},{13:F1},{14:F1}) H={15:F4} Lim={16:F0} Cst={17} RootBone={18}",
                _lastStepTime, _lastSubSteps, _nanResets.Total,
                rootRW.Position_CurrentTransform, rootLive,
                tipIdx, tipRW.Position_CurrentTransform, tipRW.Position_Current, tipRW.Position_ToTransform, tipLive, deltaTip, _settleCount,
                tipR.Gravity.x, tipR.Gravity.y, tipR.Gravity.z, tipR.Hardness, _AngleLockConfig.angleLimit, cstCount, rootBoneName);
        }

        public bool DetectPoseSnap(Transform rootTransform, float maxRootDist, float maxRootAngleDeg, float maxColliderAngleDeg)
        {
            return DetectPoseSnap(rootTransform, maxRootDist, maxRootAngleDeg, maxColliderAngleDeg, out _);
        }

        internal bool DetectPoseSnap(Transform rootTransform, float maxRootDist, float maxRootAngleDeg,
            float maxColliderAngleDeg, out L1Reason reason)
        {
            reason = L1Reason.None;
            if (!_bInitialized || rootTransform == null) return false;
            if (Time.unscaledTime - _lastSettleTime < 0.35f)
            {
                reason = L1Reason.Cooldown;
                return false;
            }

            if (maxRootDist > 0.0f && (rootTransform.position - _PreviousRootPosition).sqrMagnitude > maxRootDist * maxRootDist)
            {
                reason = L1Reason.RootMove;
                return true;
            }

            if (maxRootAngleDeg > 0.0f && Quaternion.Angle(rootTransform.rotation, _PreviousRootRotation) > maxRootAngleDeg)
            {
                reason = L1Reason.RootRotation;
                return true;
            }

            if (maxColliderAngleDeg > 0.0f && _RefColliders != null && _owned.CollidersR.IsCreated && _owned.CollidersRW.IsCreated)
            {
                int len = Mathf.Min(_RefColliders.Length, ColliderCount);
                for (int i = 0; i < len; ++i)
                {
                    if (_owned.CollidersR[i].MonitorPoseSnap == 0 || _owned.CollidersR[i].Height <= EPSILON || _owned.CollidersRW[i].Enabled == 0) continue;
                    var refCol = _RefColliders[i];
                    if (refCol == null || !refCol.isActiveAndEnabled) continue;
                    Vector3 curAxis = refCol.transform.rotation * Vector3.up;
                    Vector3 prevAxis = _owned.CollidersRW[i].Direction_CurrentTransform * Vector3.up;
                    float axisAngle = Vector3.Angle(curAxis, prevAxis);
                    if (axisAngle > 90.0f) axisAngle = 180.0f - axisAngle;
                    if (axisAngle > maxColliderAngleDeg)
                    {
                        reason = L1Reason.ColliderRotation;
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
            float normalStepTime,
            bool enableSurfaceCollision,
            float collisionScale,
            int relaxation,
            float ringAntiTwist = 0.35f)
        {
            if (!_bInitialized || rootTransform == null || _owned.PointCount == 0) return;

            _settleCount++;
            _lastSettleTime = Time.unscaledTime;
            _previousStepTime = 0.0f;
            WaitJob();
            if (_tracing) PrepareTrace();
            _publishedFrame = -1;
            for (int i = 0; i < MaxGrabPins; ++i) _owned.Pins[i] = default;
            for (int i = 0; i < _owned.PointCount; ++i) _owned.Work[i] = default;

            // 1. Restore initial local transforms (except scale) so fixed roots and rest positions reflect current character pose
            if (_PointTransforms != null && _owned.PointsR.IsCreated)
            {
                for (int i = 0; i < _owned.PointCount; ++i)
                {
                    var t = _PointTransforms[i];
                    if (t == null) continue;
                    var ptR = _owned.PointsR[i];
                    t.localRotation = ptR.InitialLocalRotation;
                    t.localPosition = ptR.InitialLocalPosition;
                }
            }

            // 2. Capture current transform positions
            for (int i = 0; i < _owned.PointCount; ++i)
            {
                Vector3 pos = _PointTransforms[i] != null ? _PointTransforms[i].position : Vector3.zero;
                var ptRW = _owned.PointsRW[i];
                ptRW.Position_CurrentTransform = pos;
                ptRW.Position_PreviousTransform = pos;
                ptRW.Position_Current = pos;
                ptRW.Position_Previous = pos;
                ptRW.Friction = 0.0f;
                _owned.PointsRW[i] = ptRW;
            }

            // 3. Sync colliders, flat planes, and movable limit targets
            if (_RefColliders != null && _owned.CollidersR.IsCreated && _owned.CollidersRW.IsCreated)
            {
                int len = Mathf.Min(_RefColliders.Length, ColliderCount);
                for (int i = 0; i < len; ++i)
                {
                    var src = _RefColliders[i];
                    var dst = _owned.CollidersRW[i];
                    if (src != null)
                    {
                        var t = src.transform;
                        // グループ別の有効判定を優先する（共有コライダープool 対応）。
                        // UpdateColliderParams で一度も設定されていない場合は
                        // 従来どおりプロキシの活性で判定する。
                        bool groupEnabled = i < _ColliderGroupEnabled.Length
                            ? _ColliderGroupEnabled[i] != 0
                            : src.isActiveAndEnabled;
                        dst.Enabled = groupEnabled && src.isActiveAndEnabled ? 1 : 0;
                        dst.Position_CurrentTransform = dst.Position_PreviousTransform = t.position;
                        dst.Direction_CurrentTransform = dst.Direction_PreviousTransform = t.rotation;
                        dst.WorldToLocal = t.worldToLocalMatrix;
                        ComputeCapsule(
                            dst.Position_CurrentTransform,
                            dst.Direction_CurrentTransform,
                            _owned.CollidersR[i].Height,
                            out dst.Position_Current,
                            out dst.Direction_Current);
                    }
                    else
                    {
                        dst.Enabled = 0;
                    }
                    _owned.CollidersRW[i] = dst;
                }
            }

            for (int i = 0; i < _FlatPlanesTransform?.Length; ++i)
            {
                var flatPlane = _FlatPlanesTransform[i];
                if (flatPlane == null) continue;
                var plane = new Plane();
                plane.SetNormalAndPosition(flatPlane.up, flatPlane.position);
                _owned.FlatPlanes[i] = plane;
            }

            for (int i = 0; i < _MovableLimitTargetTransforms?.Length; ++i)
            {
                var limitTarget = _MovableLimitTargetTransforms[i];
                if (limitTarget == null) continue;
                _owned.MovableLimitTargets[i] = limitTarget.position;
            }

            // 4. Compute waist center & skirt up axis from fixed roots and first child segments
            Vector3 waistCenter = Vector3.zero;
            int fixedCount = 0;
            Vector3 restDownSum = Vector3.zero;
            for (int i = 0; i < _owned.PointCount; ++i)
            {
                if (_owned.PointsR[i].Weight <= EPSILON)
                {
                    waistCenter += _owned.PointsRW[i].Position_CurrentTransform;
                    fixedCount++;
                }
                else
                {
                    int parentIdx = _owned.PointsR[i].Parent;
                    if (parentIdx >= 0 && parentIdx < _owned.PointCount && _owned.PointsR[parentIdx].Weight <= EPSILON)
                    {
                        restDownSum += _owned.PointsRW[i].Position_CurrentTransform - _owned.PointsRW[parentIdx].Position_CurrentTransform;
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
            if (allowLift && !DisableUnbury && _owned.CollidersR.IsCreated && _owned.CollidersRW.IsCreated)
            {
                for (int i = 0; i < ColliderCount; ++i)
                {
                    if (_owned.CollidersRW[i].Enabled == 0 || _owned.CollidersR[i].MonitorPoseSnap == 0 || _owned.CollidersR[i].IsInverseCollider || _owned.CollidersR[i].Height <= EPSILON)
                        continue;

                    Vector3 capVec = _owned.CollidersRW[i].Direction_Current;
                    float capLen = capVec.magnitude;
                    if (capLen <= EPSILON) continue;
                    Vector3 capAxis = capVec / capLen;
                    if (Mathf.Abs(Vector3.Dot(capAxis, upAxis)) >= 0.75f)
                        continue;

                    Vector3 head = _owned.CollidersRW[i].Position_Current;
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
                        Radius = _owned.CollidersR[i].Radius,
                        TailScale = _owned.CollidersR[i].RadiusTailScale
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
                for (int i = 0; i < _owned.PointCount; ++i)
                {
                    _settleResolved[i] = _owned.PointsR[i].Weight <= EPSILON;
                }

                float extraLiftSin = Mathf.Sin(Mathf.Clamp(flareAngleDeg, 0.0f, 45.0f) * Mathf.Deg2Rad) * 0.25f;

                for (int pass = 0; pass < _owned.PointCount; ++pass)
                {
                    bool anyUpdated = false;
                    for (int i = 0; i < _owned.PointCount; ++i)
                    {
                        if (_settleResolved[i]) continue;
                        int p = _owned.PointsR[i].Parent;
                        if (p < 0 || p >= _owned.PointCount)
                        {
                            _settleResolved[i] = true;
                            continue;
                        }
                        if (!_settleResolved[p]) continue;

                        Vector3 parentPos = _owned.PointsRW[p].Position_Current;
                        Vector3 candidate = parentPos + (_owned.PointsRW[i].Position_CurrentTransform - _owned.PointsRW[p].Position_CurrentTransform);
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
                            float effR = rc.Radius * Mathf.Lerp(1.0f, rc.TailScale, t) + _owned.PointsR[i].PointRadius + 0.015f;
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
                            float segLen = Mathf.Max(_owned.PointsR[i].ParentLength, 0.01f);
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

                        var ptRW = _owned.PointsRW[i];
                        ptRW.Position_Current = candidate;
                        ptRW.Position_Previous = candidate;
                        ptRW.Friction = 0.0f;
                        _owned.PointsRW[i] = ptRW;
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
            float clampedColScale = Mathf.Clamp01(collisionScale);
            int settleRelax = Mathf.Max(3, relaxation);

            for (int s = 0; s < steps; ++s)
            {
                var job = new JobExecuteSimulation();
                BindSolverArrays(ref job);
                job.SettleSteps = steps;
                job.IsSettleMode = s + 1 < steps;
                job.AllowAngleLimitInSettle = (s >= steps / 2);
                job.SettleDamping = clampedDamping;
                job.StepTime = job.IsSettleMode ? settleStepTime : normalStepTime;
                job.PreviousStepTime = 0.0f;
                job.SubSteps = 1;
                job.RootPosition = rootTransform.position;
                job.PreviousRootPosition = rootTransform.position;
                job.RootSlideLimit = -1.0f;
                job.RootRotation = rootTransform.rotation;
                job.PreviousRootRotation = rootTransform.rotation;
                job.RootRotateLimit = -1.0f;
                job.CollisionScale = clampedColScale;
                job.EnableSurfaceCollision = enableSurfaceCollision;
                job.Relaxation = job.IsSettleMode ? settleRelax : Mathf.Max(1, relaxation);
                job.BlendRatio = 0.0f;
                job.IsFakeWave = false;
                job.FakeWaveSpeed = 0.0f;
                job.FakeWavePower = 0.0f;
                job.FakeWaveCounter = 0.0f;
                job.AngleLockConfig = _AngleLockConfig;
                job.MaxPointDepth = _MaxPointDepth;
                job.RingAntiTwist = ringAntiTwist;
                job.Execute();
            }

            // 7. Zero residual velocity and apply settled pose immediately to transforms
            for (int i = 0; i < _owned.PointCount; ++i)
            {
                var ptRW = _owned.PointsRW[i];
                if (!IsFinite(ptRW.Position_Current))
                {
                    ptRW.Position_Current = ptRW.Position_CurrentTransform;
                }
                ptRW.Position_Previous = ptRW.Position_Current;
                ptRW.Position_ToTransform = ptRW.Position_Current;
                ptRW.Friction = 0.0f;
                _owned.PointsRW[i] = ptRW;
                _owned.PointsP2T[i] = ptRW.Position_Current;
            }

            _PreviousRootPosition = rootTransform.position;
            _PreviousRootRotation = rootTransform.rotation;

            var applyJob = new JobApplySimlationResult();
            applyJob.PointsR = _owned.PointsR;
            applyJob.PointsRW = _owned.PointsRW;
            applyJob.PointsP2T = _owned.PointsP2T;
            applyJob.BlendRatio = 0.0f;
            long boneStart = _tracing ? Timestamp() : 0;
            JobSchedule(_PointTransforms, applyJob);
            if (_tracing) _record.BoneTicks = Timestamp() - boneStart;
            Publish();
            if (_tracing) CompleteTrace();
        }

        public bool IsInitialized => _bInitialized;
        public int ConstraintCount => _owned.ConstraintCount;
        public int PointCount => _owned.PointCount;
        public int ColliderCount => _owned.ColliderCount;

        public void UpdateColliderParams(int index, float radius, float height, float friction, bool isInverse, SPCRJointDynamicsCollider.ColliderForce forceType, bool enabled, float radiusTailScale = 1.0f, int selfHand = 0)
        {
            if (!_bInitialized || !_owned.CollidersR.IsCreated || !_owned.CollidersRW.IsCreated) return;
            if (index < 0 || index >= ColliderCount) return;
            WaitJob();
            var colR = _owned.CollidersR[index];
            colR.Radius = radius;
            colR.RadiusTailScale = radiusTailScale;
            colR.Height = height;
            colR.Friction = friction;
            colR.IsInverseCollider = isInverse;
            colR.ForceType = forceType;
            colR.SelfHand = selfHand;
            _owned.CollidersR[index] = colR;

            var colRW = _owned.CollidersRW[index];
            colRW.Enabled = enabled ? 1 : 0;
            _owned.CollidersRW[index] = colRW;
            _ColliderGroupEnabled[index] = enabled ? (byte)1 : (byte)0;
        }

        public void SetPointDynamicsRatio(int Index, float Ratio)
        {
            if (!_bInitialized) return;
            if (!_owned.PointsR.IsCreated) return;
            if ((uint)Index >= (uint)_owned.PointCount) return;
            WaitJob();
            var ptR = _owned.PointsR[Index];
            ptR.ForceFadeRatio = Ratio;
            _owned.PointsR[Index] = ptR;
        }

        public void SetGravityInPlace(Vector3 gravity)
        {
            if (!_bInitialized || !_owned.PointsR.IsCreated) return;
            WaitJob();

            for (int i = 0; i < _owned.PointCount; ++i)
            {
                var ptR = _owned.PointsR[i];
                ptR.Gravity = gravity * ptR.GravityScale;
                _owned.PointsR[i] = ptR;
            }
        }

        public void SetHorizontalTensionInPlace(float value)
        {
            if (!_bInitialized) return;
            WaitJob();
            value = float.IsNaN(value) || float.IsInfinity(value) ? 0.65f : Mathf.Clamp01(value);
            for (int i = 0; i < _owned.PointCount; ++i)
            {
                var point = _owned.PointsR[i];
                point.HorizontalTension = value;
                _owned.PointsR[i] = point;
            }
        }

        public void SetHorizontalCompressionInPlace(float value)
        {
            if (!_bInitialized) return;
            WaitJob();
            value = float.IsNaN(value) || float.IsInfinity(value) ? 0.45f : Mathf.Clamp01(value);
            for (int i = 0; i < _owned.PointCount; ++i)
            {
                var point = _owned.PointsR[i];
                point.HorizontalCompression = value;
                _owned.PointsR[i] = point;
            }
        }

        public void SetGrabGlobalTuning(float reachScale, int spreadHops)
        {
            _reachScale = float.IsNaN(reachScale) || float.IsInfinity(reachScale)
                ? 1.05f : Mathf.Clamp(reachScale, 1f, 1.3f);
            _spreadHops = Mathf.Clamp(spreadHops, 0, 3);
        }

        static bool SameTarget(GrabPinR a, GrabPinR b)
        {
            return a.Active != 0 && b.Active != 0 && a.PointIndex == b.PointIndex &&
                a.TargetId == b.TargetId && a.SelfHand == b.SelfHand;
        }

        public void InvalidatePin(int slot, GrabPinR old, GrabPinR next)
        {
            if (!_bInitialized || SameTarget(old, next) || (old.Active == 0 && next.Active == 0)) return;
            WaitJob();
            _owned.Pins[slot] = default;
            _published[slot] = default;
        }

        void Publish()
        {
            for (int i = 0; i < MaxGrabPins; ++i) _published[i] = _owned.Pins[i];
            PublishResiduals(_owned.Residuals[0]);
            ++GrabGeneration;
            _publishedFrame = Time.frameCount;
        }

        void PublishResiduals(Residual residual)
        {
            MovableLimitResidual = residual.Limit;
            GrabResidual = residual.Pin;
            ContactResidual = residual.Contact;
            VerticalResidual = residual.Vertical;
            AngleHitCount = residual.AngleHitCount;
            AngleFallbackCount = residual.AngleFallbackCount;
            MaxAngleBefore = residual.MaxAngleBefore;
            MaxAngleShift = residual.MaxAngleShift;
            VResAfterRelax = residual.VResAfterRelax;
            VResAfterRing = residual.VResAfterRing;
            VResAfterAngle = residual.VResAfterAngle;
            VResAfterContact = residual.VResAfterContact;
            MaxReconstructedSpeed = residual.MaxReconstructedSpeed;
        }

        public bool TryGetGrabPinDebugInfo(int slot, out Vector3 rawTarget, out Vector3 resolvedTarget,
            out bool valid, bool allowPreviousFrame = false)
        {
            valid = false;
            rawTarget = resolvedTarget = Vector3.zero;
            int frame = Time.frameCount;
            if (!_bInitialized || (uint)slot >= MaxGrabPins ||
                (_publishedFrame != frame && _pausedFrame != frame &&
                 !(allowPreviousFrame && _publishedFrame >= 0 && _publishedFrame == frame - 1))) return false;
            var result = _published[slot];
            valid = result.Valid != 0;
            rawTarget = result.Raw;
            resolvedTarget = result.Target;
            return true;
        }

        public void SetGrabPins(GrabPinR[] pins)
        {
            if (!_bInitialized || !_owned.GrabPins.IsCreated) return;
            WaitJob();

            int count = pins != null ? Mathf.Min(pins.Length, MaxGrabPins) : 0;
            for (int i = 0; i < count; ++i)
            {
                InvalidatePin(i, _owned.GrabPins[i], pins[i]);
                _owned.GrabPins[i] = pins[i];
            }
            for (int i = count; i < MaxGrabPins; ++i)
            {
                InvalidatePin(i, _owned.GrabPins[i], default);
                _owned.GrabPins[i] = default(GrabPinR);
            }
        }


        static NativeArray<T> Allocate<T>(int length) where T : struct
        {
            return new NativeArray<T>(Math.Max(1, length), Allocator.Persistent, NativeArrayOptions.ClearMemory);
        }

        static void DisposeOne<T>(ref NativeArray<T> array) where T : struct
        {
            if (array.IsCreated) array.Dispose();
            array = default;
        }

        static void DisposeOwned(ref Owned p)
        {
            DisposeOne(ref p.PointsR);
            DisposeOne(ref p.PointsRW);
            DisposeOne(ref p.PointsP2T);
            DisposeOne(ref p.MovableLimitTargets);
            DisposeOne(ref p.Constraints);
            DisposeOne(ref p.SurfaceConstraints);
            DisposeOne(ref p.CollidersR);
            DisposeOne(ref p.CollidersRW);
            DisposeOne(ref p.ActiveColliders);
            DisposeOne(ref p.FlatPlanes);
            DisposeOne(ref p.GrabbersR);
            DisposeOne(ref p.GrabbersRW);
            DisposeOne(ref p.GrabPins);
            DisposeOne(ref p.NanResetCounter);
            DisposeOne(ref p.Execution);
            DisposeOne(ref p.TracePins);
            DisposeOne(ref p.ConstraintLambdas);
            DisposeOne(ref p.HorizAdjStart);
            DisposeOne(ref p.HorizAdjIdx);
            DisposeOne(ref p.PointRootIds);
            DisposeOne(ref p.Queue);
            DisposeOne(ref p.States);
            DisposeOne(ref p.Work);
            DisposeOne(ref p.Pins);
            DisposeOne(ref p.Order);
            DisposeOne(ref p.Residuals);
            p = default;
        }

        static void AllocatePoints(ref Owned p, int n, int movable, int surfaces, int colliders, int planes, int grabbers)
        {
            p.PointCount = n;
            p.ColliderCount = colliders;
            p.PlaneCount = planes;
            p.GrabberCount = grabbers;
            p.SurfaceCount = surfaces;
            p.PointsR = Allocate<PointR>(n);
            p.PointsRW = Allocate<PointRW>(n);
            p.PointsP2T = Allocate<Vector3>(n);
            p.MovableLimitTargets = Allocate<Vector3>(movable);
            p.SurfaceConstraints = Allocate<int>(p.SurfaceCount);
            p.CollidersR = Allocate<ColliderR>(p.ColliderCount);
            p.CollidersRW = Allocate<ColliderRW>(p.ColliderCount);
            p.ActiveColliders = Allocate<int>(checked(2 * p.ColliderCount));
            p.FlatPlanes = Allocate<Plane>(p.PlaneCount);
            p.GrabbersR = Allocate<GrabberR>(p.GrabberCount);
            p.GrabbersRW = Allocate<GrabberRW>(p.GrabberCount);
            p.GrabPins = Allocate<GrabPinR>(MaxGrabPins);
            p.NanResetCounter = Allocate<int>(1);
            p.Execution = Allocate<L1Execution>(1);
            p.TracePins = Allocate<L1Pin>(MaxGrabPins);
            p.Queue = Allocate<int>(n);
            p.States = Allocate<Xpbd.GrabState>(n);
            p.Work = Allocate<PointWork>(n);
            p.Pins = Allocate<PinWork>(MaxGrabPins);
            p.Order = Allocate<int>(MaxGrabPins);
            p.Residuals = Allocate<Residual>(1);
        }

        struct TablePending
        {
            public NativeArray<Constraint> Constraints;
            public NativeArray<float> ConstraintLambdas;
            public NativeArray<int> HorizAdjStart;
            public NativeArray<int> HorizAdjIdx;
            public NativeArray<int> PointRootIds;
            public int ConstraintCount, NonVerticalCount, AdjCount, RootCount, RestGeneration;
            public bool Loop, ComputeHorizontal, Rigid;
        }

        static void DisposeTable(ref TablePending t)
        {
            DisposeOne(ref t.Constraints);
            DisposeOne(ref t.ConstraintLambdas);
            DisposeOne(ref t.HorizAdjStart);
            DisposeOne(ref t.HorizAdjIdx);
            DisposeOne(ref t.PointRootIds);
            t = default;
        }

        static void BuildTablePending(ref TablePending t, NativeArray<PointR> pointsR, NativeArray<int> surfaceConstraints,
            int n, int surfaceCount, ConstraintTable table)
        {
            t.RestGeneration = table.RestGeneration;
            t.NonVerticalCount = table.NonVerticalCount;
            t.ConstraintCount = table.Edges.Length;
            t.Rigid = table.Rigid;
            t.ComputeHorizontal = table.ComputeHorizontal;
            t.Loop = table.Loop;
            t.RootCount = table.Roots.Length;
            if ((uint)t.NonVerticalCount > (uint)t.ConstraintCount) throw new ArgumentException("Invalid block boundary");
            t.Constraints = Allocate<Constraint>(t.ConstraintCount);
            t.ConstraintLambdas = Allocate<float>(t.ConstraintCount);
            for (int i = 0; i < t.ConstraintCount; ++i)
            {
                var edge = table.Edges[i];
                if ((uint)edge.IndexA >= (uint)n || (uint)edge.IndexB >= (uint)n ||
                    edge.IndexA == edge.IndexB || !(edge.Length >= 0f) || float.IsInfinity(edge.Length) ||
                    (edge.Type == SPCRJointDynamicsController.ConstraintType.Structural_Vertical) != (i >= t.NonVerticalCount) ||
                    (i >= t.NonVerticalCount && pointsR[edge.IndexB].Parent != edge.IndexA))
                    throw new ArgumentException("Invalid constraint");
                t.Constraints[i] = edge;
                t.ConstraintLambdas[i] = 0f;
            }
            t.PointRootIds = Allocate<int>(n);
            var fixedPoints = new bool[n];
            for (int i = 0; i < n; ++i) t.PointRootIds[i] = -1;
            for (int i = 0; i < t.RootCount; ++i)
            {
                int root = table.Roots[i];
                if ((uint)root >= (uint)n || pointsR[root].Parent != -1 || t.PointRootIds[root] != -1)
                    throw new ArgumentException("Invalid root");
                t.PointRootIds[root] = i;
            }
            for (int i = 0; i < n; ++i)
            {
                var point = pointsR[i];
                if (point.Parent >= i || point.Parent < -1 || point.Child < -1 || point.Child >= n ||
                    !(point.ParentLength >= 0f) || float.IsInfinity(point.ParentLength))
                    throw new ArgumentException("Invalid parent-first point order");
                if (point.Parent >= 0) t.PointRootIds[i] = t.PointRootIds[point.Parent];
                if (t.PointRootIds[i] < 0) throw new ArgumentException("Missing root");
                fixedPoints[i] = point.Weight <= 0;
            }
            for (int i = 0; i < surfaceCount; ++i)
                if ((uint)surfaceConstraints[i] >= (uint)n) throw new ArgumentException("Invalid surface");
            var edges = table.Horizontal;
            var next = new int[edges.Length];
            var start = new int[checked(n + 1)];
            int e = Xpbd.BuildHorizontalCsr(n, fixedPoints, edges, edges.Length, next, start, null);
            t.AdjCount = checked(2 * e);
            var idx = new int[t.AdjCount];
            Xpbd.BuildHorizontalCsr(n, fixedPoints, edges, edges.Length, next, start, idx);
            t.HorizAdjStart = Allocate<int>(start.Length);
            t.HorizAdjIdx = Allocate<int>(t.AdjCount);
            for (int i = 0; i <= n; ++i) t.HorizAdjStart[i] = start[i];
            for (int i = 0; i < t.AdjCount; ++i) t.HorizAdjIdx[i] = idx[i];
        }

        static void BuildTable(ref Owned p, ConstraintTable table)
        {
            var t = new TablePending();
            try
            {
                BuildTablePending(ref t, p.PointsR, p.SurfaceConstraints, p.PointCount, p.SurfaceCount, table);
                p.Constraints = t.Constraints;
                p.ConstraintLambdas = t.ConstraintLambdas;
                p.HorizAdjStart = t.HorizAdjStart;
                p.HorizAdjIdx = t.HorizAdjIdx;
                p.PointRootIds = t.PointRootIds;
                p.ConstraintCount = t.ConstraintCount;
                p.NonVerticalCount = t.NonVerticalCount;
                p.AdjCount = t.AdjCount;
                p.RootCount = t.RootCount;
                p.RestGeneration = t.RestGeneration;
                p.Loop = t.Loop;
                p.ComputeHorizontal = t.ComputeHorizontal;
                p.Rigid = t.Rigid;
                t = default;
            }
            finally { DisposeTable(ref t); }
        }

        void SwapTable(ref TablePending pending)
        {
            var old = new TablePending
            {
                Constraints = _owned.Constraints,
                ConstraintLambdas = _owned.ConstraintLambdas,
                HorizAdjStart = _owned.HorizAdjStart,
                HorizAdjIdx = _owned.HorizAdjIdx,
                PointRootIds = _owned.PointRootIds
            };
            _owned.Constraints = pending.Constraints;
            _owned.ConstraintLambdas = pending.ConstraintLambdas;
            _owned.HorizAdjStart = pending.HorizAdjStart;
            _owned.HorizAdjIdx = pending.HorizAdjIdx;
            _owned.PointRootIds = pending.PointRootIds;
            _owned.ConstraintCount = pending.ConstraintCount;
            _owned.NonVerticalCount = pending.NonVerticalCount;
            _owned.AdjCount = pending.AdjCount;
            _owned.RootCount = pending.RootCount;
            _owned.RestGeneration = pending.RestGeneration;
            _owned.Loop = pending.Loop;
            _owned.ComputeHorizontal = pending.ComputeHorizontal;
            _owned.Rigid = pending.Rigid;
            pending = old;
            Array.Clear(_published, 0, MaxGrabPins);
            _publishedFrame = -1;
            PublishResiduals(default);
        }

        void SwapOwned(ref Owned pending)
        {
            RetireTrace();
            ++_generation;
            var old = _owned;
            _owned = pending;
            pending = old;
            Array.Clear(_published, 0, MaxGrabPins);
            _publishedFrame = -1;
            PublishResiduals(default);
        }

        static PointR Parameters(Point src, PointR ptR)
        {
            ptR.Parent = src.Parent;
            ptR.Child = src.Child;
            ptR.Depth = src.Depth;
            ptR.AppyInvertCollision = src.AppyInvertCollision;
            ptR.MovableLimitIndex = src.MovableLimitIndex;
            ptR.MovableLimitRadius = src.MovableLimitRadius;
            ptR.Weight = src.Weight;
            ptR.Mass = src.Mass;
            ptR.Resistance = src.Resistance;
            ptR.Hardness = src.Hardness;
            ptR.FrictionScale = src.FrictionScale;

            ptR.PointRadius = src.PointRadius;
            ptR.LimitPower = src.LimitPower;
            ptR.HasSingularParentScale = src.HasSingularParentScale;

            ptR.Gravity = src.Gravity;
            ptR.GravityScale = src.GravityScale;
            ptR.WindForceScale = src.WindForceScale;
            ptR.FakeWavePower = src.FakeWavePower;
            ptR.FakeWaveFreq = src.FakeWaveFreq;
            ptR.BoneAxis = src.BoneAxis;
            ptR.HorizontalTension = src.HorizontalTension;
            ptR.HorizontalCompression = src.HorizontalCompression;
            ptR.ShearStiffness = src.ShearStiffness;
            ptR.BendingVertical = src.BendingVertical;
            ptR.BendingHorizontal = src.BendingHorizontal;
            ptR.VerticalStiffness = src.VerticalStiffness;
            ptR.HorizontalSlack = src.HorizontalSlack;
            return ptR;
        }

        public bool Initialize(
            Transform RootBone,
            Point[] Points, Transform[] PointTransforms, Transform[] MovableLimitTargetTransforms,
            ConstraintTable Constraints,
            SPCRJointDynamicsCollider[] Colliders, SPCRJointDynamicsPointGrabber[] Grabbers,
            Transform[] FlatPlanes,
            SPCRJointDynamicsController.SPCRJointDynamicsSurfaceFace[] SurfaceConstraints,
            AngleLimitConfig AngleLockConfig)
        {
            WaitJob();
            if (_retiring || RootBone == null || Points.Length != PointTransforms.Length) return false;
            var pending = new Owned();
            try
            {
                var rotation = RootBone.rotation;
                var position = RootBone.position;
                int maxDepth = 0;
                var resolved = new bool[Points.Length];
                var raised = new System.Collections.Generic.List<RaisedCapsuleInfo>(Colliders.Length);
                var colliderTransforms = new Transform[Colliders.Length];
                var enabled = new byte[Colliders.Length];
                AllocatePoints(ref pending, Points.Length, MovableLimitTargetTransforms.Length,
                    checked(SurfaceConstraints.Length * 6), Colliders.Length, FlatPlanes.Length, Grabbers.Length);
                for (int i = 0; i < Points.Length; ++i)
                {
                    var src = Points[i];
                    var ptR = Parameters(src, default);
                    ptR.ParentLength = src.ParentLength;
                    maxDepth = Math.Max(maxDepth, src.Depth);
                    var ptRW = new PointRW();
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

                    pending.PointsR[i] = ptR;
                    pending.PointsRW[i] = ptRW;
                }
                {
                    int index = 0;
                    for (int i = 0; i < SurfaceConstraints.Length; ++i)
                    {
                        var Src = SurfaceConstraints[i];

                        pending.SurfaceConstraints[index++] = Src.PointA._Index;
                        pending.SurfaceConstraints[index++] = Src.PointB._Index;
                        pending.SurfaceConstraints[index++] = Src.PointC._Index;
                        pending.SurfaceConstraints[index++] = Src.PointC._Index;
                        pending.SurfaceConstraints[index++] = Src.PointD._Index;
                        pending.SurfaceConstraints[index++] = Src.PointA._Index;
                    }
                }
                BuildTable(ref pending, Constraints);
                {
                    for (int i = 0; i < Colliders.Length; ++i)
                    {
                        var src = Colliders[i];
                        if (src == null) return false;
                        colliderTransforms[i] = src.transform;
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
                        enabled[i] = src.isActiveAndEnabled ? (byte)1 : (byte)0;

                        colRW.Position_CurrentTransform = src.transform.position;
                        colRW.Position_PreviousTransform = src.transform.position;

                        colRW.Direction_CurrentTransform = src.transform.rotation;
                        colRW.Direction_PreviousTransform = src.transform.rotation;

                        ComputeCapsule(
                            colRW.Position_CurrentTransform, colRW.Direction_CurrentTransform, colR.Height,
                            out colRW.Position_Current, out colRW.Direction_Current);

                        colRW.LocalBounds = new Bounds();

                        pending.CollidersR[i] = colR;
                        pending.CollidersRW[i] = colRW;
                    }
                    for (int i = 0; i < Grabbers.Length; ++i)
                    {
                        var src = Grabbers[i];
                        if (src == null) return false;
                        var grabber = new GrabberR();

                        grabber.Radius = src.Radius;
                        grabber.Force = src.Force;

                        pending.GrabbersR[i] = grabber;
                    }
                }
                SwapOwned(ref pending);
                _RootBone = RootBone;
                _PreviousRootRotation = rotation;
                _PreviousRootPosition = position;
                _PointTransforms = PointTransforms;
                _MovableLimitTargetTransforms = MovableLimitTargetTransforms;
                _FlatPlanesTransform = FlatPlanes;
                _RefColliders = Colliders;
                _CollidersTransforms = colliderTransforms;
                _ColliderGroupEnabled = enabled;
                _RefGrabbers = Grabbers;
                _settleResolved = resolved;
                _settleRaisedCapsules = raised;
                _MaxPointDepth = maxDepth;
                _AngleLockConfig = AngleLockConfig;
                _previousStepTime = 0;
                _bInitialized = true;
                return true;
            }
            finally { DisposeOwned(ref pending); }
        }

        public void Uninitialize()
        {
            if (!_bInitialized && !_retiring) return;
            _retiring = true;
            _bInitialized = false;
            _publishedFrame = -1;
            WaitJob();
            RetireTrace();

            try
            {
                if (_owned.PointsRW.IsCreated && _owned.PointsR.IsCreated && _PointTransforms != null)
                {
                    int len = Mathf.Min(_owned.PointCount, _PointTransforms.Length);
                    for (int i = 0; i < len; ++i)
                    {
                        var t = _PointTransforms[i];
                        if (t != null)
                        {
                            t.localPosition = _owned.PointsR[i].InitialLocalPosition;
                            t.localRotation = _owned.PointsR[i].InitialLocalRotation;
                        }
                    }
                }
            }
            finally
            {
                DisposeOwned(ref _owned);
                _retiring = false;
                PublishResiduals(default);
            }
        }

        void WaitJob()
        {
#if ENABLE_JOBSYSTEM
            _hJob.Complete();
            _hJob = default;
            _scheduled = false;
#endif//ENABLE_JOBSYSTEM
        }

        public void Reset(ConstraintTable table, GrabPinR[] pins)
        {
            if (!_bInitialized) return;
            WaitJob();
            if (table.RestGeneration != _owned.RestGeneration) throw new ArgumentException("Stale rest generation");
            var pending = new TablePending();
            try
            {
                BuildTablePending(ref pending, _owned.PointsR, _owned.SurfaceConstraints,
                    _owned.PointCount, _owned.SurfaceCount, table);
                var rotation = _RootBone.rotation;
                var position = _RootBone.position;
                SwapTable(ref pending);

                for (int i = 0; i < MaxGrabPins; ++i)
                {
                    _owned.GrabPins[i] = pins[i];
                    _owned.Pins[i] = default;
                }
                for (int i = 0; i < _owned.PointCount; ++i)
                {
                    var pos = _PointTransforms[i].position;
                    _owned.PointsRW[i] = new PointRW
                    {
                        Position_Current = pos, Position_Previous = pos, Position_CurrentTransform = pos,
                        Position_PreviousTransform = pos, Position_ToTransform = pos, GrabberIndex = -1,
                        FakeWindDirection = Vector3.forward
                    };
                    _owned.PointsP2T[i] = pos;
                    _owned.Work[i] = default;
                }
                if (_RefColliders != null)
                {
                    int len = Mathf.Min(_RefColliders.Length, _owned.ColliderCount);
                    for (int i = 0; i < len; ++i)
                    {
                        var Src = _RefColliders[i];
                        if (Src == null) continue;
                        var SrcT = Src.transform;
                        if (SrcT == null) continue;

                        var Dst = _owned.CollidersRW[i];

                        Dst.Position_CurrentTransform = Dst.Position_PreviousTransform = SrcT.position;
                        Dst.Direction_CurrentTransform = Dst.Direction_PreviousTransform = SrcT.rotation;

                        ComputeCapsule(
                            Dst.Position_CurrentTransform,
                            Dst.Direction_CurrentTransform,
                            Src.HeightRaw > EPSILON ? Src.HeightRaw : 0.0f,
                            out Dst.Position_Current,
                            out Dst.Direction_Current);

                        _owned.CollidersRW[i] = Dst;
                    }
                }

                if (_MovableLimitTargetTransforms != null)
                {
                    int len = Mathf.Min(_MovableLimitTargetTransforms.Length, _owned.MovableLimitTargets.Length);
                    for (int i = 0; i < len; ++i)
                    {
                        var target = _MovableLimitTargetTransforms[i];
                        if (target == null) continue;
                        _owned.MovableLimitTargets[i] = target.position;
                    }
                }
                _previousStepTime = 0;
                _PreviousRootRotation = rotation;
                _PreviousRootPosition = position;
            }
            finally { DisposeTable(ref pending); }
        }

        public void UpdateRuntimeParameters(Point[] points, AngleLimitConfig angles, ConstraintTable table)
        {
            if (!_bInitialized) return;
            WaitJob();
            int n = _owned.PointCount;
            if (points == null || points.Length != n) throw new ArgumentException("Point count changed");
            if (table.RestGeneration != _owned.RestGeneration) throw new ArgumentException("Stale rest generation");
            for (int i = 0; i < n; ++i)
            {
                var current = _owned.PointsR[i];
                if (points[i].Parent != current.Parent || points[i].Child != current.Child ||
                    points[i].Depth != current.Depth || points[i].Weight != current.Weight)
                    throw new ArgumentException("Point topology changed. Reinitialize first.");
            }
            var pending = new TablePending();
            try
            {
                BuildTablePending(ref pending, _owned.PointsR, _owned.SurfaceConstraints,
                    n, _owned.SurfaceCount, table);
                SwapTable(ref pending);
                for (int i = 0; i < n; ++i)
                {
                    // ParentLength belongs to the captured rest generation.
                    _owned.PointsR[i] = Parameters(points[i], _owned.PointsR[i]);
                }
                _AngleLockConfig = angles;
            }
            finally { DisposeTable(ref pending); }
        }

        public void RefreshConstraintLengths(Vector3[] restPositions, float[] parentLengths, int restGeneration)
        {
            WaitJob();
            if (!_bInitialized || restPositions.Length != _owned.PointCount || parentLengths.Length != _owned.PointCount) return;
            if (unchecked(restGeneration - _owned.RestGeneration) <= 0) return;
            for (int i = 0; i < _owned.PointCount; ++i)
            {
                var pt = _owned.PointsR[i];
                // Same-target raw samples are world positions, independent of rest length.
                if (pt.ParentLength != parentLengths[i] && pt.Weight > 0f && pt.Parent >= 0)
                {
                    var w = _owned.Work[i];
                    float distance = (_owned.PointsRW[i].Position_Current - _owned.PointsRW[pt.Parent].Position_Current).magnitude;
                    w.Stretch.Rebase(pt.ParentLength, parentLengths[i], distance);
                    _owned.Work[i] = w;
                }
                pt.ParentLength = parentLengths[i];
                _owned.PointsR[i] = pt;
            }
            for (int i = 0; i < ConstraintCount; ++i)
            {
                var c = _owned.Constraints[i];
                c.Length = (restPositions[c.IndexA] - restPositions[c.IndexB]).magnitude;
                _owned.Constraints[i] = c;
            }
            _owned.RestGeneration = restGeneration;
            Array.Clear(_published, 0, MaxGrabPins);
            _publishedFrame = -1;
        }

        void BindSolverArrays(ref JobExecuteSimulation job)
        {
            job.PointsR = _owned.PointsR;
            job.PointsRW = _owned.PointsRW;
            job.PointsP2T = _owned.PointsP2T;
            job.MovableLimitTargets = _owned.MovableLimitTargets;
            job.Constraints = _owned.Constraints;
            job.SurfaceConstraints = _owned.SurfaceConstraints;
            job.CollidersR = _owned.CollidersR;
            job.CollidersRW = _owned.CollidersRW;
            job.ActiveColliders = _owned.ActiveColliders;
            job.FlatPlanes = _owned.FlatPlanes;
            job.GrabbersR = _owned.GrabbersR;
            job.GrabbersRW = _owned.GrabbersRW;
            job.GrabPins = _owned.GrabPins;
            job.NanResetCounter = _owned.NanResetCounter;
            job.Trace = _tracing;
            job.Execution = _owned.Execution;
            job.TracePins = _owned.TracePins;
            job.ConstraintLambdas = _owned.ConstraintLambdas;
            job.HorizAdjStart = _owned.HorizAdjStart;
            job.HorizAdjIdx = _owned.HorizAdjIdx;
            job.PointRootIds = _owned.PointRootIds;
            job.Queue = _owned.Queue;
            job.States = _owned.States;
            job.Work = _owned.Work;
            job.Pins = _owned.Pins;
            job.Order = _owned.Order;
            job.Residuals = _owned.Residuals;
            job.PointCount = _owned.PointCount;
            job.ConstraintCount = _owned.ConstraintCount;
            job.NonVerticalCount = _owned.NonVerticalCount;
            job.RootCount = _owned.RootCount;
            job.ColliderCount = _owned.ColliderCount;
            job.SurfaceCount = _owned.SurfaceCount;
            job.PlaneCount = _owned.PlaneCount;
            job.GrabberCount = _owned.GrabberCount;
            job.Loop = _owned.Loop;
            job.ComputeHorizontal = _owned.ComputeHorizontal;
            job.Rigid = _owned.Rigid;
            job.ReachScale = _reachScale;
            job.SpreadHops = _spreadHops;
            job.SkipInitialBroadphase = SkipRedundantInitialBroadphase;
            job.UseCompactColliders = CompactActiveColliders;
        }

        public void TransformInitialize()
        {
            if (!_bInitialized) return;
            WaitJob();

            if (_MovableLimitTargetTransforms.Length > 0)
            {
                var Job = new JobCaptureTransformPosition();
                Job.Positions = _owned.MovableLimitTargets;
                JobSchedule(_MovableLimitTargetTransforms, Job);
            }

            {
                var Job = new JobTransformInitialize();
                Job.PointsR = _owned.PointsR;
                JobSchedule(_PointTransforms, Job);
            }
        }

        public void WaitInitialize()
        {
            WaitJob();
        }

        public void PreSimulation()
        {
            if (!_bInitialized) return;
            WaitJob();

            {
                var Job = new JobCaptureCurrentPositionFromTransform();
                Job.PointsRW = _owned.PointsRW;
                JobSchedule(_PointTransforms, Job);
            }
        }

        public void Simulation(
            Transform RootTransform,
            float RootSlideLimit, float RootRotateLimit,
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
            if (!_bInitialized) return;
            _publishedFrame = -1;
            var IsPaused = StepTime <= 0.0f;
            _lastSimulationActive = !IsPaused;
            _pausedFrame = IsPaused ? Time.frameCount : -1;
            WaitJob();
            if (_tracing) PrepareTrace();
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
                _owned.FlatPlanes[i] = plane;
            }

            // Grabber
            {
                for (int i = 0; i < _RefGrabbers.Length; ++i)
                {
                    var grab = _owned.GrabbersRW[i];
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
                    _owned.GrabbersRW[i] = grab;
                }
            }

            // Collider
            {
                for (int i = 0; i < _RefColliders.Length; ++i)
                {
                    var coll = _owned.CollidersRW[i];
                    var colliderRef = _RefColliders[i];
                    // グループ別の有効判定を優先する（共有コライダープool 対応）。
                    // UpdateColliderParams で設定済みの値は共有プロキシの活性で
                    // 上書きしない。ただし「プロキシそのものが無効」の場合は 0 とする。
                    bool proxyActive = colliderRef != null && colliderRef.isActiveAndEnabled;
                    bool groupEnabled = i < _ColliderGroupEnabled.Length
                        ? _ColliderGroupEnabled[i] != 0
                        : proxyActive;
                    coll.Enabled = (groupEnabled && proxyActive) ? 1 : 0;
                    _owned.CollidersRW[i] = coll;
                }

                var Job = new JobUpdateColliderTransform();
                Job.CollidersR = _owned.CollidersR;
                Job.CollidersRW = _owned.CollidersRW;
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
                    BindSolverArrays(ref Job);
                    Job.CollisionScale = CollisionScale;
                    Job.WindForce = WindForce;
                    Job.EnableSurfaceCollision = EnableSurfaceCollision;
                    Job.Relaxation = Relaxation;
                    Job.BlendRatio = BlendRatio;
                    Job.IsFakeWave = IsFakeWave;
                    Job.FakeWaveSpeed = FakeWaveSpeed;
                    Job.FakeWavePower = FakeWavePower;
                    Job.FakeWaveCounter = _FakeWaveCounter;
                    Job.AngleLockConfig = _AngleLockConfig;
                    Job.MaxPointDepth = _MaxPointDepth;
                    Job.RingAntiTwist = RingAntiTwist;
                    Job.IsSettleMode = false;
                    Job.AllowAngleLimitInSettle = true;
                    Job.SettleDamping = 1.0f;
                    Job.PreviousStepTime = _previousStepTime;

#if ENABLE_JOBSYSTEM
                    if (ForceMainThread)
                    {
                        WaitJob();
                        JobSchedule(Job);
                    }
                    else
                    {
                        _hJob = Job.Schedule(_hJob);
                        _scheduled = true;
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
        partial struct JobExecuteSimulation
#if ENABLE_JOBSYSTEM
            : IJob, Job, Xpbd.IGrabBuffers
#else//ENABLE_JOBSYSTEM
            : Job, Xpbd.IGrabBuffers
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
            public NativeArray<int> ActiveColliders;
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
            [ReadOnly] public bool Trace;
            [ReadOnly] public bool SkipInitialBroadphase;
            [ReadOnly] public bool UseCompactColliders;
            public NativeArray<L1Execution> Execution;
            public NativeArray<L1Pin> TracePins;
            public NativeArray<int> NanResetCounter;
            public int PointCount, ConstraintCount, NonVerticalCount, RootCount;
            public int ColliderCount, SurfaceCount, PlaneCount, GrabberCount;
            public int SpreadHops, SettleSteps;
            public float ReachScale;
            public bool Loop, ComputeHorizontal, Rigid;
            public NativeArray<float> ConstraintLambdas;
            [ReadOnly] public NativeArray<int> HorizAdjStart, HorizAdjIdx, PointRootIds;
            public NativeArray<int> Queue, Order;
            public NativeArray<Xpbd.GrabState> States;
            public NativeArray<PointWork> Work;
            public NativeArray<PinWork> Pins;
            public NativeArray<Residual> Residuals;
            int _winnerCount;
            int _pointColliderCount;
            int _edgeSurfaceColliderCount;
            // P2-10: 診断時のみ集計する実行内カウンタ（Execution[0] へ 1 回だけ反映）。
            int _traceActiveColliders, _traceBroadphasePassed;
            int _tracePointContacts, _traceEdgeContacts, _traceFaceContacts;

            struct ColliderCompactAdapter : IColliderCompactSource
            {
                public NativeArray<ColliderR> CollidersR;
                public NativeArray<ColliderRW> CollidersRW;
                public NativeArray<int> ActiveColliders;
                public bool IsEnabled(int index) => CollidersRW[index].Enabled != 0;
                public bool IsSelfHand(int index) => CollidersR[index].SelfHand != 0;
                public bool IsInverse(int index) => CollidersR[index].IsInverseCollider;
                public void Write(int offset, int colliderIndex) => ActiveColliders[offset] = colliderIndex;
            }

            public int Parent(int i) => PointsR[i].Weight > 0 ? PointsR[i].Parent : -1;
            public int RootId(int i) => PointRootIds[i];
            public int Start(int i) => HorizAdjStart[i];
            public int Neighbor(int j) => HorizAdjIdx[j];
            public int Queued(int i) => Queue[i];
            public void Enqueue(int i, int point) => Queue[i] = point;
            public Xpbd.GrabState this[int i] { get => States[i]; set => States[i] = value; }
            public Xpbd.Pin GetPin(int i)
            {
                var pin = GrabPins[i];
                return new Xpbd.Pin
                {
                    Slot = i, Point = Pins[i].Valid != 0 ? pin.PointIndex : -1,
                    Weight = pin.Weight, ReleaseScale = pin.ReleaseHardnessScale
                };
            }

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
                long start = Trace ? Timestamp() : 0;
                float seconds = StepTime;
                _pointColliderCount = 0;
                _edgeSurfaceColliderCount = 0;
                if (Trace)
                {
                    _traceActiveColliders = 0;
                    _traceBroadphasePassed = 0;
                    _tracePointContacts = 0;
                    _traceEdgeContacts = 0;
                    _traceFaceContacts = 0;
                    for (int i = 0; i < ColliderCount; ++i)
                    {
                        if (CollidersRW[i].Enabled != 0) ++_traceActiveColliders;
                    }
                }
                if (IsPaused)
                {
                    SubSteps = 1;
                }
                else if (UseCompactColliders)
                {
                    var compactSource = new ColliderCompactAdapter
                    {
                        CollidersR = CollidersR,
                        CollidersRW = CollidersRW,
                        ActiveColliders = ActiveColliders
                    };
                    SkirtColliderCompactLogic.Compact(
                        ref compactSource, ColliderCount,
                        out _pointColliderCount, out _edgeSurfaceColliderCount);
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
                var dt60 = Mathf.Clamp(StepTime * 60.0f, 0.05f, 1.5f);
                var firstSubVelScale = (!IsSettleMode && PreviousStepTime > 1e-5f)
                    ? Mathf.Clamp(StepTime / PreviousStepTime, 0.25f, 2.0f)
                    : 1.0f;

                for (var iSubStep = 1; iSubStep <= SubSteps; iSubStep++)
                {
                    var StepDelta = (float)iSubStep / (float)SubSteps;
                    var StepTimeSqr = StepTime * StepTime;
                    var velScale = (iSubStep == 1) ? firstSubVelScale : 1.0f;
                    if (!IsPaused) PreparePins(StepDelta);
                    JobPointUpdatePass1(StepDelta, StepTimeSqr, dt60, velScale, RootSlideOffset, RootRotationOffset);
                    if (!IsPaused)
                    {
                        ResolvePins(false);
                        Vector3 min, max;
                        float radius;
                        if (SkipInitialBroadphase)
                        {
                            min = default(Vector3);
                            max = default(Vector3);
                            radius = ComputeMaxPointRadius();
                        }
                        else
                        {
                            ComputeSkirtBroadphaseBounds(out min, out max, out radius);
                        }
                        JobColliderUpdate(StepDelta, min, max, radius);
                        ResolvePins(true);
                        ApplyRecovery();
                        ComputeSkirtBroadphaseBounds(out min, out max, out radius);
                        RefreshBroadphase(min, max);
                        FakeWaveFreq += FakeWaveSpeed * StepTime;
                        for (int iRelax = Relaxation - 1; iRelax >= 0; --iRelax)
                        {
                            JobConstraintUpdate((iRelax & 1) != 0);
                            JobPointColliderUpdate(false);
                            RestoreFullPins();
                        }
                        bool lastSub = iSubStep == SubSteps;
                        if (lastSub)
                        {
                            var residual = Residuals[0];
                            residual.VResAfterRelax = ComputeMaxVerticalResidual();
                            residual.VResAfterRing = residual.VResAfterRelax;
                            Residuals[0] = residual;
                        }
                        if (RingAntiTwist > 0 && MaxPointDepth > 0)
                        {
                            float strength = IsSettleMode ? Mathf.Max(RingAntiTwist, 0.5f) : RingAntiTwist;
                            ApplyRingAntiTwist(StepDelta, 1f - Mathf.Pow(1f - Mathf.Clamp(strength, 0f, 0.99f), dt60));
                            if (lastSub)
                            {
                                var residual = Residuals[0];
                                residual.VResAfterRing = ComputeMaxVerticalResidual();
                                Residuals[0] = residual;
                            }
                        }
                        if ((!IsSettleMode || AllowAngleLimitInSettle) && AngleLockConfig.angleLimit >= 0) ApplyAngleLimit();
                        RestoreFullPins();
                        if (lastSub)
                        {
                            var residual = Residuals[0];
                            residual.VResAfterAngle = ComputeMaxVerticalResidual();
                            Residuals[0] = residual;
                        }
                        // Final contacts use individual AABBs, even outside the initial skirt bounds.
                        if (EnableSurfaceCollision) JobSurfaceCollision();
                        JobPointColliderUpdate(true);
                        if (Trace) TraceStretch(true);
                        if (lastSub)
                        {
                            var residual = Residuals[0];
                            residual.VResAfterContact = ComputeMaxVerticalResidual();
                            Residuals[0] = residual;
                        }
                        ApplyMovableLimitClamp();
                        if (Trace) TraceStretch(false);
                        ReconstructVelocity(lastSub);
                        if (Trace) TraceResolved();
                    }
                    JobPointUpdatePass2(StepDelta, FakeWaveFreq);
                }
                if (Trace)
                {
                    var execution = Execution[0];
                    execution.FinishIteration(Timestamp() - start, IsPaused ? 0 : SubSteps, seconds);
                    execution.ActiveColliders += _traceActiveColliders;
                    execution.BroadphasePassed += _traceBroadphasePassed;
                    execution.PointContacts += _tracePointContacts;
                    execution.EdgeContacts += _traceEdgeContacts;
                    execution.FaceContacts += _traceFaceContacts;
                    Execution[0] = execution;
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

            float ComputeMaxPointRadius()
            {
                float maxPointRadius = 0.0f;
                for (int i = 0; i < PointCount; ++i)
                {
                    maxPointRadius = Mathf.Max(maxPointRadius, PointsR[i].PointRadius);
                }
                return maxPointRadius;
            }

            void ComputeSkirtBroadphaseBounds(out Vector3 minB, out Vector3 maxB, out float maxPointRadius)
            {
                maxPointRadius = 0.0f;
                if (PointCount == 0)
                {
                    minB = Vector3.zero;
                    maxB = Vector3.zero;
                    return;
                }
                Vector3 p0 = PointsRW[0].Position_Current;
                minB = p0;
                maxB = p0;
                for (int i = 0; i < PointCount; ++i)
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

            void RefreshBroadphase(Vector3 min, Vector3 max)
            {
                for (int i = 0; i < ColliderCount; ++i)
                {
                    var c = CollidersRW[i];
                    c.ActiveBroadphase = c.Enabled != 0 && (CollidersR[i].IsInverseCollider ||
                        OverlapsAABB(min, max, c.WorldBoundsMin, c.WorldBoundsMax)) ? 1 : 0;
                    if (Trace && c.ActiveBroadphase != 0) ++_traceBroadphasePassed;
                    CollidersRW[i] = c;
                }
            }

            void ApplyRingAntiTwist(float StepDelta, float strength)
            {
                Vector3 waistCenter = Vector3.zero;
                int fixedCount = 0;
                Vector3 restDown = Vector3.zero;

                for (int i = 0; i < PointCount; ++i)
                {
                    var ptR = PointsR[i];
                    var ptRW = PointsRW[i];
                    Vector3 restPos = Vector3.Lerp(ptRW.Position_PreviousTransform, ptRW.Position_CurrentTransform, StepDelta);
                    if (ptR.Weight <= EPSILON)
                    {
                        waistCenter += restPos;
                        fixedCount++;
                    }
                    else if (ptR.Depth == 1 && ptR.Parent >= 0 && ptR.Parent < PointCount)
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

                    for (int i = 0; i < PointCount; ++i)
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
                        float wt = Mathf.Min(cm, 0.25f) * (1f - States[i].Influence);
                        cosSum += Vector3.Dot(rrN, rcN) * wt;
                        sinSum += Vector3.Dot(Vector3.Cross(rrN, rcN), axis) * wt;
                    }

                    if (cosSum * cosSum + sinSum * sinSum > 1e-8f)
                    {
                        float corrRad = -Mathf.Atan2(sinSum, cosSum) * clampedStrength;
                        if (Mathf.Abs(corrRad) > 1e-5f)
                        {
                            for (int i = 0; i < PointCount; ++i)
                            {
                                var ptR = PointsR[i];
                                if (ptR.Depth != d || ptR.Weight <= EPSILON)
                                    continue;

                                var ptRW = PointsRW[i];
                                float angle = corrRad * Mathf.Rad2Deg * (1f - States[i].Influence);
                                var rotCur = Quaternion.AngleAxis(angle, axis);
                                var rotPrev = Quaternion.AngleAxis(angle * 0.7f, axis);
                                var w = Work[i];
                                // Start is the pending Position_Previous for this substep.
                                // Rotate both histories here, then commit previous once in step 12.
                                Vector3 rotatedStart = waistCenter + rotPrev * (w.Start - waistCenter);
                                if (w.HasGrabCorrection)
                                {
                                    // Include the history rotation in the projected correction. A held
                                    // point that ends back at Start must not retain the 0.7 rotation.
                                    w.GrabCompensation = rotCur * w.GrabCompensation + (rotatedStart - w.Start);
                                }
                                else w.Start = rotatedStart;
                                w.ContactCompensation = rotCur * w.ContactCompensation;
                                w.Normal0 = rotCur * w.Normal0;
                                w.Normal1 = rotCur * w.Normal1;
                                Work[i] = w;
                                ptRW.Position_Current = waistCenter + rotCur * (ptRW.Position_Current - waistCenter);
                                PointsRW[i] = ptRW;
                            }
                        }
                    }
                }
            }

            bool Earlier(int a, int b)
            {
                var x = GrabPins[a];
                var y = GrabPins[b];
                int dx = PointsR[x.PointIndex].Depth, dy = PointsR[y.PointIndex].Depth;
                if (dx != dy) return dx < dy;
                return x.Weight != y.Weight ? x.Weight > y.Weight : a < b;
            }

            void PreparePins(float delta)
            {
                Residuals[0] = default;
                for (int i = 0; i < ConstraintCount; ++i) ConstraintLambdas[i] = 0;
                for (int i = 0; i < PointCount; ++i)
                {
                    Work[i] = new PointWork { Slot = -1, Stretch = Work[i].Stretch };
                }
                _winnerCount = 0;
                for (int s = 0; s < MaxGrabPins; ++s)
                {
                    var input = GrabPins[s];
                    int point = input.PointIndex;
                    if (input.Active == 0 || (uint)point >= (uint)PointCount || Parent(point) < 0 ||
                        !(input.Weight > 0 && input.Weight <= 1) || !IsFinite(input.TargetPosition) ||
                        !(input.ReleaseHardnessScale >= 0 && input.ReleaseHardnessScale <= 1))
                    {
                        Pins[s] = default;
                        continue;
                    }
                    var w = Work[point];
                    if (w.Slot >= 0)
                    {
                        if (!Earlier(s, w.Slot)) { Pins[s] = default; continue; }
                        Pins[w.Slot] = default;
                    }
                    w.Slot = s;
                    Work[point] = w;
                    var pin = Pins[s];
                    pin.Valid = 1;
                    pin.Missed = pin.Clamped = 0;
                    pin.Weight = input.Weight;
                    pin.Raw = pin.HasPrevious != 0 && SettleSteps == 0
                        ? Vector3.Lerp(pin.PreviousRaw, input.TargetPosition, delta) : input.TargetPosition;
                    Pins[s] = pin;
                }
                for (int s = 0; s < MaxGrabPins; ++s)
                {
                    if (Pins[s].Valid == 0) continue;
                    int j = _winnerCount++;
                    while (j > 0 && Earlier(s, Order[j - 1])) { Order[j] = Order[j - 1]; --j; }
                    Order[j] = s;
                }
                Xpbd.PropagateGrabInfluenceCsr(ref this, PointCount, RootCount, Loop,
                    ComputeHorizontal, SpreadHops, MaxGrabPins);
            }

            static Vector3 SafeUnit(Vector3 direction, Vector3 previous, Vector3 rest)
            {
                if (direction.sqrMagnitude > 1e-12f) return direction / direction.magnitude;
                if (previous.sqrMagnitude > 1e-12f) return previous / previous.magnitude;
                if (rest.sqrMagnitude > 1e-12f) return rest / rest.magnitude;
                return Vector3.up;
            }

            bool Compatible(int i, Vector3 target, int other)
            {
                if (RootId(i) != RootId(other)) return true;
                var path = new Xpbd.ReachPath();
                int a = i, b = other;
                while (a != b)
                {
                    if (a < 0 || b < 0) return true;
                    int child = a > b ? a : b;
                    var w = Work[child];
                    path.AddEdge(PointsR[child].ParentLength, w.Locked != 0 ? w.Stretch.Allocation : w.Stretch.Upper);
                    if (child == a) a = Parent(a);
                    else b = Parent(b);
                }
                float d = (target - PointsRW[other].Position_Current).magnitude;
                var interval = Xpbd.ComputeReachInterval(path, d, Rigid);
                return Mathf.Abs(d - interval.Distance) <= 1e-5f;
            }

            void ResolvePins(bool contacts)
            {
                // Pass 1 prepared a single upper bound per edge. Only the contact pass allocates
                // or locks paths, and any revised goal replaces the provisional blend from Free.
                for (int rank = 0; rank < _winnerCount; ++rank)
                {
                    int slot = Order[rank];
                    int i = GrabPins[slot].PointIndex;
                    var pin = Pins[slot];
                    var path = new Xpbd.ReachPath();
                    int root = i;
                    while (Parent(root) >= 0)
                    {
                        var w = Work[root];
                        path.AddEdge(PointsR[root].ParentLength, w.Locked != 0 ? w.Stretch.Allocation : w.Stretch.Upper);
                        root = Parent(root);
                        int prior = Work[root].Slot;
                        if (prior >= 0 && Pins[prior].Weight >= 1f) break;
                    }
                    Vector3 anchor = PointsRW[root].Position_Current;
                    Vector3 raw = pin.Raw - anchor;
                    var interval = Xpbd.ComputeReachInterval(path, raw.magnitude, Rigid);
                    var unit = SafeUnit(raw, Work[i].Start - Work[root].Start,
                        PointsRW[i].Position_CurrentTransform - PointsRW[root].Position_CurrentTransform);
                    Vector3 provisional = pin.Target;
                    float previousWeight = pin.Weight;
                    pin.Target = anchor + unit * interval.Distance;
                    if (Trace)
                    {
                        var sample = TracePins[slot];
                        if ((pin.Target - pin.Raw).sqrMagnitude > 1e-12f) sample.Causes |= PinCause.Reach;
                        sample.PeakReach = Mathf.Max(sample.PeakReach, (pin.Target - pin.Raw).magnitude);
                        sample.Reach = ToCore(pin.Target);
                        TracePins[slot] = sample;
                    }
                    if (contacts)
                    {
                        for (int c = 0; c < ColliderCount; ++c)
                        {
                            if (Excluded(i, c)) continue;
                            Vector3 previous = pin.NormalCollider == c + 1 ? pin.Normal : Vector3.zero;
                            if (!ProjectContact(i, c, ref pin.Target, previous, out Vector3 normal)) continue;
                            if (Trace) TraceContact(slot, pin.Target);
                            pin.Normal = normal;
                            pin.NormalCollider = c + 1;
                        }
                        // Body contact wins even if the reach interval is empty after projection.
                        float d = (pin.Target - anchor).magnitude;
                        if (d < interval.Min - 1e-5f || d > interval.Max + 1e-5f) pin.Missed = 1;
                        for (int j = 0; j < rank; ++j)
                        {
                            int prior = Order[j];
                            if (Pins[prior].Weight < 1f) continue;
                            int other = GrabPins[prior].PointIndex;
                            if (!Compatible(i, pin.Target, other) ||
                                ((raw.magnitude > interval.Max + 1e-5f || raw.magnitude < interval.Min - 1e-5f) &&
                                 !Compatible(i, pin.Raw, other)))
                                pin.Missed = 1;
                        }
                        if (pin.Missed != 0) pin.Weight = Mathf.Min(pin.Weight, 0.95f);
                        var state = States[i];
                        state.PinWeight = pin.Weight;
                        States[i] = state;
                        pin.Clamped = (pin.Target - pin.Raw).sqrMagnitude > 1e-12f ? 1 : 0;
                    }
                    var goal = PointsRW[i].Position_Current;
                    if (!contacts || pin.Weight != previousWeight || (pin.Target - provisional).sqrMagnitude > 0f)
                    {
                        var work = Work[i];
                        work.Drive = SettleSteps > 0 ? Xpbd.ComputeSettlePinStepFactor(pin.Weight, SettleSteps)
                            : Xpbd.ComputePinStepFactor(pin.Weight, StepTime);
                        goal = pin.Weight >= 1f ? pin.Target : Vector3.Lerp(work.Free, pin.Target, work.Drive);
                        Work[i] = work;
                        SetPosition(i, goal);
                    }
                    Pins[slot] = pin;
                    if (!contacts) continue;
                    AllocatePath(i, root, goal, path, pin.Weight >= 1f);
                }
            }

            void AllocatePath(int point, int root, Vector3 goal, Xpbd.ReachPath path, bool full)
            {
                Vector3 span = goal - PointsRW[root].Position_Current;
                var interval = Xpbd.ComputeReachInterval(path, span.magnitude, Rigid);
                int count = 0;
                float remaining = 0f, longest = 0f;
                bool seed = Rigid;
                for (int i = point; i != root; i = Parent(i))
                {
                    var w = Work[i];
                    if (w.Locked != 0) { root = i; break; }
                    float length = PointsR[i].ParentLength;
                    w.Stretch.Allocation = Mathf.Max(w.Stretch.Allocation, interval.Allocate(length, w.Stretch.Upper));
                    if (full) w.Locked = 1;
                    w.RemainingMin = Mathf.Max(0f, 2f * longest - remaining);
                    w.RemainingMax = remaining;
                    longest = Mathf.Max(longest, w.Stretch.Allocation);
                    remaining += w.Stretch.Allocation;
                    Queue[count++] = i;
                    if (i != point && (w.Slot >= 0 || (!full && w.Drive > 0f))) seed = false;
                    Work[i] = w;
                }
                if (!seed || count < 2) return;

                Vector3 cursor = PointsRW[root].Position_Current;
                var placement = new Xpbd.PathSeed(ToCore(goal - cursor), remaining, full, Work[point].Drive);
                if (placement.Drive <= 0f) return;
                if (!placement.Straight)
                {
                    for (int j = count - 1; j > 0; --j)
                        if (!placement.IsCollinear(ToCore(PointsRW[Queue[j]].Position_Current - cursor))) return;
                }
                // The endpoint was already blended in ResolvePins. Start every intermediate
                // from Free, even if a higher priority full path supersedes a partial seed.
                for (int j = count - 1; j > 0; --j)
                {
                    int i = Queue[j];
                    int parent = Parent(i);
                    var w = Work[i];
                    var offset = placement.Offset(w.Stretch.Allocation, ToCore(goal - cursor),
                        ToCore(w.Start - Work[parent].Start),
                        ToCore(PointsRW[i].Position_CurrentTransform - PointsRW[parent].Position_CurrentTransform),
                        w.RemainingMin, w.RemainingMax);
                    cursor += new Vector3(offset.X, offset.Y, offset.Z);
                    w.Drive = placement.Drive;
                    Work[i] = w;
                    SetPosition(i, full ? cursor : Vector3.Lerp(w.Free, cursor, w.Drive));
                }
            }

            static Vec3f ToCore(Vector3 v) => new Vec3f(v.x, v.y, v.z);

            void ApplyRecovery()
            {
                for (int i = 0; i < PointCount; ++i)
                {
                    int parent = Parent(i);
                    if (parent < 0) continue;
                    var w = Work[i];
                    float shortening = w.Stretch.Recover(PointsR[i].ParentLength, StepTime);
                    Vector3 inherited = Work[parent].ReleaseShift;
                    if (w.Drive < 1f && (shortening > 0f || inherited.sqrMagnitude > 0f))
                    {
                        // Lerp(free + shift, target, q) = goal + (1 - q) * shift.
                        var shift = Xpbd.ComputeReleaseShift(ToCore(inherited),
                            ToCore(w.Free - PointsRW[parent].Position_Current), w.Stretch.Allocation, shortening, w.Drive);
                        w.ReleaseShift = new Vector3(shift.X, shift.Y, shift.Z);
                        SetPosition(i, PointsRW[i].Position_Current + w.ReleaseShift);
                    }
                    // Measure the committed placement once, including any inherited release.
                    if (w.HasGrabCorrection)
                        w.GrabCompensation = PointsRW[i].Position_Current - w.Free;
                    Work[i] = w;
                }
            }

            void RestoreFullPins()
            {
                for (int j = 0; j < _winnerCount; ++j)
                {
                    int s = Order[j];
                    if (Pins[s].Weight >= 1f) SetPosition(GrabPins[s].PointIndex, Pins[s].Target);
                }
            }

            void SetPosition(int i, Vector3 position)
            {
                var point = PointsRW[i];
                point.Position_Current = position;
                PointsRW[i] = point;
            }

            void CompensateAngle(int i, Vector3 offset)
            {
                if (!IsFinite(offset)) return;
                var w = Work[i];
                w.AngleCompensation += offset;
                Work[i] = w;
            }

            void CompensateLimit(int i, Vector3 offset)
            {
                if (!IsFinite(offset)) return;
                var w = Work[i];
                w.LimitCompensation += offset;
                Work[i] = w;
            }

            void CompensateContact(int i, Vector3 offset, Vector3 normal)
            {
                float mag = offset.magnitude;
                if (!(mag > 0f) || float.IsInfinity(mag)) return;
                var w = Work[i];
                w.ContactCompensation += offset;
                if (!IsFinite(normal) || normal.sqrMagnitude == 0f) normal = offset / mag;

                // Keep the largest push and the largest distinct direction, even across relaxation passes.
                const float distinctDot = 0.7f;
                bool distinct = Vector3.Dot(normal, w.Normal0) < distinctDot;
                if (mag > w.Normal0Mag)
                {
                    if (distinct)
                    {
                        w.Normal1 = w.Normal0;
                        w.Normal1Mag = w.Normal0Mag;
                    }
                    else if (Vector3.Dot(normal, w.Normal1) >= distinctDot)
                    {
                        w.Normal1 = Vector3.zero;
                        w.Normal1Mag = 0f;
                    }
                    w.Normal0 = normal;
                    w.Normal0Mag = mag;
                }
                else if (distinct && mag > w.Normal1Mag)
                {
                    w.Normal1 = normal;
                    w.Normal1Mag = mag;
                }
                Work[i] = w;
            }

            float ComputeMaxVerticalResidual()
            {
                float maxRes = 0f;
                for (int i = 0; i < PointCount; ++i)
                {
                    int parent = Parent(i);
                    if (parent < 0) continue;
                    var p = PointsRW[i].Position_Current;
                    var pp = PointsRW[parent].Position_Current;
                    if (!IsFinite(p) || !IsFinite(pp)) continue;
                    float d = (p - pp).magnitude;
                    if (!float.IsNaN(d) && !float.IsInfinity(d))
                        maxRes = Mathf.Max(maxRes, d - Mathf.Max(PointsR[i].ParentLength, Work[i].Stretch.Allocation));
                }
                return maxRes;
            }

            void ReconstructVelocity(bool last)
            {
                var residual = Residuals[0];
                if (float.IsNaN(residual.Limit) || float.IsInfinity(residual.Limit)) residual.Limit = 0f;
                if (float.IsNaN(residual.Pin) || float.IsInfinity(residual.Pin)) residual.Pin = 0f;
                if (float.IsNaN(residual.Contact) || float.IsInfinity(residual.Contact)) residual.Contact = 0f;
                for (int i = 0; i < PointCount; ++i)
                {
                    int parent = Parent(i);
                    if (parent < 0) continue;
                    var point = PointsRW[i];
                    var w = Work[i];
                    float p = States[i].PinWeight;
                    if (!IsFinite(point.Position_Current))
                    {
                        point.Position_Current = IsFinite(point.Position_CurrentTransform) ? point.Position_CurrentTransform : Vector3.zero;
                        point.Position_Previous = point.Position_Current;
                        point.Friction = 0f;
                        PointsRW[i] = point;
                        w.Stretch = default;
                        Work[i] = w;
                        if (w.Slot >= 0)
                        {
                            Pins[w.Slot] = default;
                        }
                        continue;
                    }
                    Vec3f dNet = ToCore(point.Position_Current - w.Start);
                    if (w.HasGrabCorrection)
                        dNet = Xpbd.RemoveGrabDisplacement(dNet, ToCore(w.GrabCompensation), w.Drive);
                    Vec3f v = Xpbd.RemoveConstraintDisplacements(dNet, ToCore(w.ContactCompensation),
                        ToCore(w.AngleCompensation), ToCore(w.LimitCompensation));
                    Vector3 velocity = new Vector3(v.X, v.Y, v.Z);
                    if (p >= 1f) velocity = Vector3.zero;
                    else if (p > 0f) velocity *= Mathf.Pow(1f - 0.8f * p, StepTime * 60f);
                    for (int k = 0; k < 2; ++k)
                    {
                        if (w.Normal0Mag > 0f && IsFinite(w.Normal0))
                            velocity -= w.Normal0 * Mathf.Min(0f, Vector3.Dot(velocity, w.Normal0));
                        if (w.Normal1Mag > 0f && IsFinite(w.Normal1))
                            velocity -= w.Normal1 * Mathf.Min(0f, Vector3.Dot(velocity, w.Normal1));
                    }
                    float speed = velocity.magnitude / Mathf.Max(StepTime, 1e-5f);
                    if (!float.IsNaN(speed) && !float.IsInfinity(speed))
                        residual.MaxReconstructedSpeed = Mathf.Max(residual.MaxReconstructedSpeed, speed);
                    Vector3 prev = point.Position_Current - velocity;
                    point.Position_Previous = IsFinite(prev) ? prev : point.Position_Current;
                    if (float.IsNaN(point.Friction) || float.IsInfinity(point.Friction)) point.Friction = 0f;
                    PointsRW[i] = point;
                    float length = PointsR[i].ParentLength;
                    float d = (point.Position_Current - PointsRW[parent].Position_Current).magnitude;
                    bool finiteDistance = !float.IsNaN(d) && !float.IsInfinity(d);
                    if (finiteDistance)
                        residual.Vertical = Mathf.Max(residual.Vertical, d - Mathf.Max(length, w.Stretch.Allocation));
                    w.Stretch.Excess = length > 1e-6f && finiteDistance ? Mathf.Max(0f, d / length - 1f) : 0f;
                    Work[i] = w;
                    if (w.Slot < 0) continue;
                    var pin = Pins[w.Slot];
                    if (IsFinite(pin.Target))
                    {
                        float pinErr = (point.Position_Current - pin.Target).magnitude;
                        if (!float.IsNaN(pinErr) && !float.IsInfinity(pinErr))
                            residual.Pin = Mathf.Max(residual.Pin, pinErr);
                    }
                    if (p >= 1f)
                    {
                        pin.Target = point.Position_Current;
                        if (IsFinite(pin.Raw) && (pin.Raw - pin.Target).sqrMagnitude > 1e-12f) pin.Clamped = 1;
                    }
                    else if (!IsFinite(pin.Target))
                    {
                        pin.Target = point.Position_Current;
                        pin.Valid = 0;
                    }
                    if (last && IsFinite(GrabPins[w.Slot].TargetPosition))
                    {
                        pin.PreviousRaw = GrabPins[w.Slot].TargetPosition;
                        pin.HasPrevious = 1;
                    }
                    Pins[w.Slot] = pin;
                }
                Residuals[0] = residual;
            }

            void ApplyAngleLimit()
            {
                var residual = Residuals[0];
                for (int index = 0; index < PointCount; ++index)
                {
                    var ptR = PointsR[index];
                    if (Parent(index) < 0 || States[index].PinWeight >= 1f)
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

                    float grabInfluence = States[index].Influence;
                    float angleLimit = grabInfluence > 0.0f
                        ? Mathf.Lerp(AngleLockConfig.angleLimit, 175.0f, grabInfluence)
                        : AngleLockConfig.angleLimit;

                    float angle = Vector3.Angle(parentBoneDir, boneDir);
                    float remainingAngle = (angle - angleLimit) * Mathf.Clamp01(ptR.LimitPower);

                    if (remainingAngle > 0.0f)
                    {
                        ++residual.AngleHitCount;
                        residual.MaxAngleBefore = Mathf.Max(residual.MaxAngleBefore, angle);
                        Vector3 axis = Vector3.Cross(parentBoneDir, boneDir);
                        if (axis.sqrMagnitude <= 1e-8f)
                        {
                            ++residual.AngleFallbackCount;
                            axis = Vector3.Cross(parentBoneDir, Vector3.right);
                            if (axis.sqrMagnitude <= 1e-8f) axis = Vector3.Cross(parentBoneDir, Vector3.forward);
                        }
                        if (axis.sqrMagnitude > 1e-8f)
                        {
                            var before = ptRW.Position_Current;
                            ptRW.Position_Current = ptRWp.Position_Current + Quaternion.AngleAxis(-remainingAngle, axis) * boneDir;
                            Vector3 shift = ptRW.Position_Current - before;
                            CompensateAngle(index, shift);
                            float distance = shift.magnitude;
                            if (!float.IsNaN(distance) && !float.IsInfinity(distance))
                                residual.MaxAngleShift = Mathf.Max(residual.MaxAngleShift, distance);
                        }
                    }

                    PointsRW[index] = ptRW;
                }
                Residuals[0] = residual;
            }

            void JobColliderUpdate(float StepDelta, Vector3 skirtMin, Vector3 skirtMax, float maxPointRadius)
            {
                for (int index = 0; index < ColliderCount; ++index)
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
                    if (!SkipInitialBroadphase)
                    {
                        colRW.ActiveBroadphase = (colRW.Enabled != 0 && (colR.IsInverseCollider || OverlapsAABB(colRW.WorldBoundsMin, colRW.WorldBoundsMax, skirtMin, skirtMax))) ? 1 : 0;
                    }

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
                for (int index = 0; index < PointCount; ++index)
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
                        Vector3 previous = ApplySystemTransform(ptRW.Position_Previous, RootPosition, RootSlideOffset, RootRotationOffset);
                        ptRW.Position_Current = ApplySystemTransform(ptRW.Position_Current, RootPosition, RootSlideOffset, RootRotationOffset);

                        Vector3 Displacement = Vector3.zero;
                        if (!IsPaused)
                        {
                            var w = Work[index];
                            w.Start = ptRW.Position_Current;
                            Work[index] = w;
                            var MoveDir = (ptRW.Position_Current - previous) * velScale;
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

                            ptRW.Position_Current += Displacement;
                            ptRW.Friction = 0.0f;
                        }
                        else ptRW.Position_Previous = previous;

                        if (!IsPaused)
                        {
                            if (!IsSettleMode && ptR.Hardness > 0.0f)
                            {
                                var state = States[index];
                                float effHardness = Xpbd.ComputeSaturatedHardness(ptR.Hardness, state.ReleaseScale, state.Influence, dt60);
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
                                    for (int iGrabber = 0; iGrabber < GrabberCount; ++iGrabber)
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
                        }

                        for (int i = 0; i < PlaneCount; ++i)
                        {
                            var plane = FlatPlanes[i];
                            var Distance = plane.GetDistanceToPoint(ptRW.Position_Current);
                            if (Distance < 0.0f)
                            {
                                CompensateContact(index, -plane.normal * Distance, plane.normal);
                                ptRW.Position_Current -= plane.normal * Distance;
                                ptRW.Friction = 0.3f;
                            }
                        }
                    }
                    if (!IsPaused)
                    {
                        var work = Work[index];
                        if (ptR.Weight <= 0) work.Start = ptRW.Position_Current;
                        work.Free = ptRW.Position_Current;
                        work.Stretch.Prepare(ptR.ParentLength, (ReachScale - 1f) * States[index].ChainWeight, StepTime);
                        Work[index] = work;
                    }
                    PointsRW[index] = ptRW;
                }
            }

            bool Excluded(int point, int collider)
            {
                int slot = Work[point].Slot;
                return slot >= 0 && (GrabPins[slot].SelfHand & CollidersR[collider].SelfHand) != 0;
            }

            float ContactWeight(int point, int collider)
            {
                if (Excluded(point, collider)) return 0f;
                // Kinematic pins have zero distance mass, but still participate in body contact.
                return PointsR[point].Weight;
            }

            bool ProjectContact(int i, int c, ref Vector3 position, Vector3 previous, out Vector3 normal)
            {
                normal = Vector3.zero;
                var pose = CollidersRW[c];
                if (pose.Enabled == 0) return false;
                var col = CollidersR[c];
                var point = PointsR[i];
                if (col.IsInverseCollider)
                {
                    if (point.AppyInvertCollision == 0) return false;
                    var before = position;
                    bool hit = col.Height > EPSILON ? Collision.PushInFromCapsule(ref col, ref pose, ref position)
                        : Collision.PushInFromSphere(ref col, ref pose, ref position);
                    normal = (position - before).normalized;
                    return hit;
                }
                if (!PointInAABB(position, pose.WorldBoundsMin, pose.WorldBoundsMax)) return false;
                Vector3 axis = pose.Direction_Current;
                float t = axis.sqrMagnitude > 1e-12f
                    ? Mathf.Clamp01(Vector3.Dot(position - pose.Position_Current, axis) / axis.sqrMagnitude) : 0f;
                var center = pose.Position_Current + axis * t;
                float radius = pose.Radius * Mathf.Lerp(1f, col.RadiusTailScale, t) + point.PointRadius;
                var offset = position - center;
                if (offset.sqrMagnitude >= radius * radius || radius <= 0) return false;
                var rest = PointsRW[i].Position_CurrentTransform - center;
                if (offset.sqrMagnitude <= 1e-12f && axis.sqrMagnitude > 1e-12f)
                {
                    var n = axis.normalized;
                    previous -= n * Vector3.Dot(previous, n);
                    rest -= n * Vector3.Dot(rest, n);
                    if (rest.sqrMagnitude < 1e-12f)
                        rest = Vector3.Cross(n, Mathf.Abs(n.x) < .9f ? Vector3.right : Vector3.forward);
                }
                normal = SafeUnit(offset, previous, rest);
                position = center + normal * radius;
                return true;
            }

            float ContactScale(float penetration, float wa, float ba, float wb, float bb, float wc = 0f, float bc = 0f)
            {
                float freeDenom = wa * ba * ba + wb * bb * bb + wc * bc * bc;
                float fixedDenom = (1f - wa) * ba * ba + (1f - wb) * bb * bb + (1f - wc) * bc * bc;
                float maxFreeBary = Mathf.Max(wa * ba, Mathf.Max(wb * bb, wc * bc));
                float scale = Xpbd.ComputeContactScale(penetration, freeDenom, fixedDenom, maxFreeBary, out float remaining);
                if (remaining > 0f)
                {
                    var residual = Residuals[0];
                    residual.Contact = Mathf.Max(residual.Contact, remaining);
                    Residuals[0] = residual;
                }
                return scale;
            }

            void Push(int i, ref PointRW point, Vector3 dir, float amount)
            {
                if (!(amount > 0f) || float.IsInfinity(amount)) return;
                var before = point.Position_Current;
                point.Position_Current += dir * amount;
                CompensateContact(i, point.Position_Current - before, dir);
                if (States[i].PinWeight >= 1f)
                {
                    int slot = Work[i].Slot;
                    var pin = Pins[slot];
                    pin.Target = point.Position_Current;
                    if (Trace) TraceContact(slot, pin.Target);
                    pin.Clamped = 1;
                    Pins[slot] = pin;
                }
            }

            void JobSurfaceCollision()
            {
                if (UseCompactColliders)
                {
                    int surfEnd = ColliderCount + _edgeSurfaceColliderCount;
                    for (int index = 0; index < SurfaceCount; index += 6)
                    {
                        for (int k = ColliderCount; k < surfEnd; ++k)
                        {
                            int i = ActiveColliders[k];
                            var colR = CollidersR[i];
                            var colRW = CollidersRW[i];
                            ApplySurfaceCollider(index, i, ref colR, ref colRW);
                        }
                    }
                }
                else
                {
                    for (int index = 0; index < SurfaceCount; index += 6)
                    {
                        for (int i = 0; i < ColliderCount; i++)
                        {
                            var colR = CollidersR[i];
                            var colRW = CollidersRW[i];

                            if (colRW.Enabled == 0 || colR.IsInverseCollider)
                                continue;

                            ApplySurfaceCollider(index, i, ref colR, ref colRW);
                        }
                    }
                }
            }

            void ApplySurfaceCollider(int index, int i, ref ColliderR colR, ref ColliderRW colRW)
            {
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
                    if (Trace) ++_traceFaceContacts;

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
                    float wa = ContactWeight(indexA, i), wb = ContactWeight(indexB, i), wc = ContactWeight(indexC, i);
                    float scale = ContactScale(pen, wa, bary.x, wb, bary.y, wc, bary.z);
                    Push(indexA, ref RWPtA, dir, scale * wa * bary.x);
                    Push(indexB, ref RWPtB, dir, scale * wb * bary.y);
                    Push(indexC, ref RWPtC, dir, scale * wc * bary.z);
                    PointsRW[indexA] = RWPtA;
                    PointsRW[indexB] = RWPtB;
                    PointsRW[indexC] = RWPtC;
                }
            }

            void JobPointColliderUpdate(bool final)
            {
                for (int i = 0; i < PointCount; ++i)
                {
                    if (PointsR[i].Weight <= 0) continue;
                    var point = PointsRW[i];
                    if (UseCompactColliders)
                    {
                        for (int k = 0; k < _pointColliderCount; ++k)
                        {
                            int c = ActiveColliders[k];
                            if (Excluded(i, c) || (!final && CollidersRW[c].ActiveBroadphase == 0)) continue;
                            ApplyPointColliderContact(i, c, ref point);
                        }
                    }
                    else
                    {
                        // Test hands first, leaving the final projection to the body.
                        for (int pass = 0; pass < 2; ++pass)
                        for (int c = 0; c < ColliderCount; ++c)
                        {
                            if ((CollidersR[c].SelfHand == 0) != (pass == 1) || Excluded(i, c) ||
                                (!final && CollidersRW[c].ActiveBroadphase == 0)) continue;
                            ApplyPointColliderContact(i, c, ref point);
                        }
                    }
                    PointsRW[i] = point;
                }
            }

            void ApplyPointColliderContact(int i, int c, ref PointRW point)
            {
                var before = point.Position_Current;
                if (!ProjectContact(i, c, ref point.Position_Current, Work[i].Normal0, out Vector3 normal)) return;
                if (Trace) ++_tracePointContacts;
                CompensateContact(i, point.Position_Current - before, normal);
                if (States[i].PinWeight >= 1f)
                {
                    int slot = Work[i].Slot;
                    var pin = Pins[slot];
                    pin.Target = point.Position_Current;
                    if (Trace) TraceContact(slot, pin.Target);
                    pin.Clamped = 1;
                    pin.Normal = normal;
                    pin.NormalCollider = c + 1;
                    Pins[slot] = pin;
                }
                point.Friction = Mathf.Max(point.Friction, CollidersR[c].Friction * 0.25f);
            }


            void JobConstraintUpdate(bool reverseOrder)
            {
                for (int iter = 0; iter < ConstraintCount; ++iter)
                {
                    int index = reverseOrder && iter < NonVerticalCount ? NonVerticalCount - 1 - iter : iter;
                    var constraint = Constraints[index];

                    var ptRA = PointsR[constraint.IndexA];
                    var ptRB = PointsR[constraint.IndexB];

                    int a = constraint.IndexA, b = constraint.IndexB;
                    float wa = ptRA.Weight * (1f - States[a].PinWeight);
                    float wb = ptRB.Weight * (1f - States[b].PinWeight);
                    var RWptA = PointsRW[constraint.IndexA];
                    var RWptB = PointsRW[constraint.IndexB];

                    var Direction = RWptB.Position_Current - RWptA.Position_Current;

                    float Distance = Direction.magnitude;
                    float lo = constraint.Length, hi = lo;
                    float tension, compression;
                    switch (constraint.Type)
                    {
                        case SPCRJointDynamicsController.ConstraintType.Structural_Horizontal:
                            tension = ptRA.HorizontalTension;
                            compression = ptRA.HorizontalCompression;
                            hi += .5f * (ptRA.HorizontalSlack + ptRB.HorizontalSlack);
                            break;
                        case SPCRJointDynamicsController.ConstraintType.Structural_Vertical:
                            tension = compression = ptRA.VerticalStiffness;
                            hi = Mathf.Max(lo, Work[b].Stretch.Allocation);
                            break;
                        case SPCRJointDynamicsController.ConstraintType.Shear:
                            tension = compression = ptRA.ShearStiffness;
                            break;
                        case SPCRJointDynamicsController.ConstraintType.Bending_Vertical:
                            tension = compression = ptRA.BendingVertical;
                            int mid = ptRB.Parent;
                            if (mid >= 0 && PointsR[mid].Parent == a)
                                lo = hi = Xpbd.ReachInterval.CorrectBending(lo,
                                    PointsR[mid].ParentLength + ptRB.ParentLength,
                                    Work[mid].Stretch.Allocation + Work[b].Stretch.Allocation);
                            break;
                        default:
                            tension = compression = ptRA.BendingHorizontal;
                            break;
                    }

                    float lambda = ConstraintLambdas[index];
                    if (Xpbd.SolveDistanceConstraint(Distance, lo, hi, tension, compression, wa, wb,
                        StepTime, hi > lo, ref lambda, out float da, out float db))
                    {
                        var unit = Direction / Distance;
                        RWptA.Position_Current -= unit * da;
                        RWptB.Position_Current += unit * db;
                    }
                    // For coincident endpoints there is no reliable gradient. Keep testing contacts.
                    ConstraintLambdas[index] = lambda;
                    if (constraint.IsCollision != 0)
                    {
                        Vector3 segMin = Vector3.Min(RWptA.Position_Current, RWptB.Position_Current);
                        Vector3 segMax = Vector3.Max(RWptA.Position_Current, RWptB.Position_Current);

                        float edgeRadius = 0.5f * (ptRA.PointRadius + ptRB.PointRadius);
                        if (UseCompactColliders)
                        {
                            int edgeEnd = ColliderCount + _edgeSurfaceColliderCount;
                            for (int k = ColliderCount; k < edgeEnd; ++k)
                            {
                                int i = ActiveColliders[k];
                                var colRW = CollidersRW[i];
                                if (colRW.ActiveBroadphase == 0)
                                    continue;
                                if (!OverlapsAABB(segMin, segMax, colRW.WorldBoundsMin, colRW.WorldBoundsMax))
                                    continue;
                                var colR = CollidersR[i];
                                ApplyEdgeColliderContact(a, b, ref RWptA, ref RWptB, i, ref colR, ref colRW, edgeRadius);
                            }
                        }
                        else
                        {
                            for (int i = 0; i < ColliderCount; ++i)
                            {
                                var colRW = CollidersRW[i];
                                if (colRW.Enabled == 0 || colRW.ActiveBroadphase == 0)
                                    continue;
                                var colR = CollidersR[i];
                                if (colR.IsInverseCollider)
                                    continue;
                                if (!OverlapsAABB(segMin, segMax, colRW.WorldBoundsMin, colRW.WorldBoundsMax))
                                    continue;
                                ApplyEdgeColliderContact(a, b, ref RWptA, ref RWptB, i, ref colR, ref colRW, edgeRadius);
                            }
                        }
                    }

                    PointsRW[constraint.IndexA] = RWptA;
                    PointsRW[constraint.IndexB] = RWptB;
                }
            }

            void ApplyEdgeColliderContact(int a, int b, ref PointRW RWptA, ref PointRW RWptB, int i, ref ColliderR colR, ref ColliderRW colRW, float edgeRadius)
            {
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
                        if (Trace) ++_traceEdgeContacts;
                        float bA = 1.0f - segT;
                        float bB = segT;
                        float ma = ContactWeight(a, i), mb = ContactWeight(b, i);
                        float scale = ContactScale(pen, ma, bA, mb, bB);
                        Push(a, ref RWptA, pushDir, scale * ma * bA);
                        Push(b, ref RWptB, pushDir, scale * mb * bB);
                        float friction = colR.Friction * Mathf.Clamp01(Vector3.Dot(Vector3.up, pushDir));
                        if (ma > 0) RWptA.Friction = Mathf.Max(friction, RWptA.Friction);
                        if (mb > 0) RWptB.Friction = Mathf.Max(friction, RWptB.Friction);
                    }
                }
            }

            /// <summary>
            /// 最終拘束後、元アニメ姿勢 (Position_CurrentTransform) からの逸脱を
            /// MovableLimitRadius 以内に収める。ゼロ GO 方式のためターゲット Transform を参照しない。
            /// </summary>
            void ApplyMovableLimitClamp()
            {
                for (int index = 0; index < PointCount; ++index)
                {
                    var ptR = PointsR[index];
                    if (ptR.Weight <= 0 || ptR.MovableLimitRadius < 0f) continue;

                    var ptRW = PointsRW[index];
                    var Reference = ptRW.Position_CurrentTransform;
                    var Move = ptRW.Position_Current - Reference;
                    var MoveLength = Move.magnitude;
                    if (MoveLength > ptR.MovableLimitRadius)
                    {
                        var candidate = Reference + Move / MoveLength * ptR.MovableLimitRadius;
                        bool blocked = false;
                        for (int c = 0; c < ColliderCount; ++c)
                        {
                            if (Excluded(index, c)) continue;
                            if (!ProjectContact(index, c, ref candidate, Vector3.zero, out _)) continue;
                            blocked = true;
                            break;
                        }
                        if (blocked)
                        {
                            var residual = Residuals[0];
                            residual.Limit = Mathf.Max(residual.Limit, MoveLength - ptR.MovableLimitRadius);
                            Residuals[0] = residual;
                        }
                        else
                        {
                            CompensateLimit(index, candidate - ptRW.Position_Current);
                            SetPosition(index, candidate);
                        }
                    }
                }
            }

            void JobPointUpdatePass2(float StepDelta, float FakeWaveFreq)
            {
                for (int index = 0; index < PointCount; ++index)
                {
                    var ptR = PointsR[index];
                    var ptRW = PointsRW[index];
                    var CurrentTransformPosition = Vector3.Lerp(ptRW.Position_PreviousTransform, ptRW.Position_CurrentTransform, StepDelta);
                    if (!IsFinite(ptRW.Position_Current) || !IsFinite(ptRW.Position_Previous))
                    {
                        if (NanResetCounter.IsCreated) NanResetCounter[0] = NanResetCounter[0] + 1;
                        ptRW.Position_Current = CurrentTransformPosition;
                        ptRW.Position_Previous = CurrentTransformPosition;
                        ptRW.Friction = 0.0f;
                    }
                    else if (float.IsNaN(ptRW.Friction) || float.IsInfinity(ptRW.Friction))
                    {
                        ptRW.Friction = 0.0f;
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
            if (!_bInitialized) return;
            {
                var Job = new JobApplySimlationResult();
                Job.PointsR = _owned.PointsR;
                Job.PointsRW = _owned.PointsRW;
                Job.PointsP2T = _owned.PointsP2T;
                Job.BlendRatio = BlendRatio;
                long waitStart = _tracing ? Timestamp() : 0;
                WaitJob();
                long boneStart = _tracing ? Timestamp() : 0;
                JobSchedule(_PointTransforms, Job);
                if (_tracing)
                {
                    _record.WaitTicks = boneStart - waitStart;
                    _record.BoneTicks = Timestamp() - boneStart;
                }
                if (_lastSimulationActive) Publish();
                if (_tracing) CompleteTrace();
            }
        }

        public void WaitSimulation()
        {
            WaitJob();
            if (_owned.NanResetCounter.IsCreated)
            {
                _nanResets.Observe(_owned.NanResetCounter[0]);
            }
        }

        public void DrawGizmos_LateUpdatePoints()
        {
            if (_owned.PointsRW.IsCreated)
            {
                Gizmos.color = Color.cyan;
                for (int i = 0; i < _owned.PointCount; ++i)
                {
                    Gizmos.DrawSphere(_owned.PointsRW[i].Position_CurrentTransform, 0.005f);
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
                if (_owned.PointsRW.IsCreated)
                {
                    Gizmos.color = Color.blue;
                    for (int i = 0; i < _owned.PointCount; ++i)
                    {
                        Gizmos.DrawSphere(_owned.PointsRW[i].Position_Current, 0.005f);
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
            //if (_owned.Constraints == null) return;
            //if (_owned.PointsRW == null) return;

            //Gizmos.color = new Color(1.0f, 0.0f, 0.0f);

            //foreach (var constraint in _owned.Constraints)
            //{
            //    for (int i = 0; i < constraint.Length; ++i)
            //    {
            //        var A = _owned.PointsRW[constraint[i].IndexA];
            //        var B = _owned.PointsRW[constraint[i].IndexB];
            //        Gizmos.DrawLine(A.Position, B.Position);
            //    }
            //}
        }

        public void DrawGizmos_ColliderEx()
        {
            var BoundsColor = new Color(0.4f, 0.4f, 0.4f, 1.0f);
            for (int i = 0; i < ColliderCount; i++)
            {
                if (_owned.CollidersRW[i].Enabled == 0)
                    continue;

                Vector3 CurHead, CurTail, OldHead, OldTail;

                ComputeCapsule_Pos(
                    _owned.CollidersRW[i].Position_CurrentTransform,
                    _owned.CollidersRW[i].Direction_CurrentTransform,
                    _owned.CollidersR[i].Height,
                    out CurHead, out CurTail);
                ComputeCapsule_Pos(
                    _owned.CollidersRW[i].Position_PreviousTransform,
                    _owned.CollidersRW[i].Direction_PreviousTransform,
                    _owned.CollidersR[i].Height,
                    out OldHead, out OldTail);

                Gizmos.color = Color.black;
                Gizmos.DrawLine(CurHead, OldHead);
                Gizmos.DrawLine(CurTail, OldTail);

                Gizmos.color = Color.gray;
                Gizmos.DrawLine(OldHead, OldTail);

                var LocalToWorld = _owned.CollidersRW[i].WorldToLocal.inverse;
                var BoundsMin = _owned.CollidersRW[i].LocalBounds.min;
                var BoundsMax = _owned.CollidersRW[i].LocalBounds.max;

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
