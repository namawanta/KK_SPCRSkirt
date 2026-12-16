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

using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace SPCR
{
    public class SPCRJointDynamicsController : MonoBehaviour
    {
        float _TimeScale = 1.0f;
        public float TimeScale { set { _TimeScale = value; } }

#if UNITY_EDITOR
        public enum eInspectorLang
        {
            日本語,
            English,
        }
        [HideInInspector]
        public eInspectorLang InspectorLang = eInspectorLang.日本語;
        public bool Opened_BaseSettings { get; set; }
        public bool Opened_PhysicsSettings { get; set; }
        public bool Opened_ConstraintSettings { get; set; }
        public bool Opened_AngleLockSettings { get; set; }
        public bool Opened_OptionSettings { get; set; }
        public bool Opened_PreSettings { get; set; }
#endif//UNITY_EDITOR

        public enum ConstraintType
        {
            Structural_Vertical,
            Structural_Horizontal,
            Shear,
            Bending_Vertical,
            Bending_Horizontal,
        }

        [Serializable]
        public class SPCRJointDynamicsConstraint
        {
            public ConstraintType _Type;
            public SPCRJointDynamicsPoint _PointA;
            public SPCRJointDynamicsPoint _PointB;
            public float _Length;

            public SPCRJointDynamicsConstraint(ConstraintType Type, SPCRJointDynamicsPoint PointA, SPCRJointDynamicsPoint PointB)
            {
                _Type = Type;
                _PointA = PointA;
                _PointB = PointB;
                UpdateLength();
            }

            public void UpdateLength()
            {
                _Length = (_PointA.transform.position - _PointB.transform.position).magnitude;
            }
        }

        [Serializable]
        public class SPCRJointDynamicsSurfaceFace
        {
            public SPCRJointDynamicsPoint PointA, PointB, PointC, PointD;
        }

        public enum eExecutionOrder
        {
            Default,
            AfterDefault,
        }

        public string Name;
        public eExecutionOrder ExecutionOrder = eExecutionOrder.Default;

        public Transform _RootTransform;
        public int _SearchPointDepth = 0;
        public SPCRJointDynamicsPoint[] _RootPointTbl = new SPCRJointDynamicsPoint[0];
        public Transform[] _PlaneLimitterTbl = new Transform[0];
        public SPCRJointDynamicsCollider[] _ColliderTbl = new SPCRJointDynamicsCollider[0];
        public SPCRJointDynamicsPointGrabber[] _PointGrabberTbl = new SPCRJointDynamicsPointGrabber[0];

        public int _Relaxation = 1;
        public int _SubSteps = 1;

        public bool _IsCancelResetPhysics = false;

        public bool _IsEnableSurfaceCollision = false;

        public AnimationCurve _MassScaleCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 1.0f), new Keyframe(1.0f, 1.0f) });
        public AnimationCurve _GravityScaleCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 1.0f), new Keyframe(1.0f, 1.0f) });
        public AnimationCurve _WindForceScaleCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 1.0f), new Keyframe(1.0f, 1.0f) });
        public AnimationCurve _ResistanceCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 1.0f), new Keyframe(1.0f, 5.0f) });
        public AnimationCurve _HardnessCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 5.0f), new Keyframe(1.0f, 0.1f) });
        public AnimationCurve _FrictionCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 0.7f), new Keyframe(1.0f, 0.7f) });
        public AnimationCurve _SliderJointLengthCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 0.0f), new Keyframe(1.0f, 0.0f) });

        public AnimationCurve _AllShrinkScaleCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 0.8f), new Keyframe(1.0f, 0.7f) });
        public AnimationCurve _AllStretchScaleCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 0.8f), new Keyframe(1.0f, 0.7f) });
        public AnimationCurve _StructuralShrinkVerticalScaleCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 1.0f), new Keyframe(1.0f, 1.0f) });
        public AnimationCurve _StructuralStretchVerticalScaleCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 1.0f), new Keyframe(1.0f, 1.0f) });
        public AnimationCurve _StructuralShrinkHorizontalScaleCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 1.0f), new Keyframe(1.0f, 1.0f) });
        public AnimationCurve _StructuralStretchHorizontalScaleCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 1.0f), new Keyframe(1.0f, 1.0f) });
        public AnimationCurve _ShearShrinkScaleCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 1.0f), new Keyframe(1.0f, 1.0f) });
        public AnimationCurve _ShearStretchScaleCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 1.0f), new Keyframe(1.0f, 1.0f) });
        public AnimationCurve _BendingShrinkVerticalScaleCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 1.0f), new Keyframe(1.0f, 1.0f) });
        public AnimationCurve _BendingStretchVerticalScaleCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 1.0f), new Keyframe(1.0f, 1.0f) });
        public AnimationCurve _BendingShrinkHorizontalScaleCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 1.0f), new Keyframe(1.0f, 1.0f) });
        public AnimationCurve _BendingStretchHorizontalScaleCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 1.0f), new Keyframe(1.0f, 1.0f) });

        public AnimationCurve _CollisionAnimateRadius = new AnimationCurve(new Keyframe[] { new Keyframe(0.7f, 0.0f), new Keyframe(1.0f, 1.0f) });
        public float _CollisionReturn_Start = 0.5f;
        public float _CollisionReturn_Speed = 0.5f;

        public Vector3 _Gravity = new Vector3(0.0f, -9.8f, 0.0f);
        public Vector3 _WindForce = new Vector3(0.0f, 0.0f, 0.0f);

        public bool _EnableWindForcePowerToAnimationBlendRatio = false;
        public AnimationCurve _WindForcePowerToAnimationBlendRatioCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 0.0f), new Keyframe(1.0f, 0.0f) });

        public float _RootSlideLimit = 5.0f;        // Negative value is disable
        public float _RootRotateLimit = 540.0f;     // Negative value is disable
        public float _ConstraintShrinkLimit = -1.0f;// Negative value is disable
        public float _ResetDelaySeconds = 0.0f;

        public float _AllShrink = 1.0f;
        public float _AllStretch = 1.0f;
        public float _StructuralShrinkVertical = 1.0f;
        public float _StructuralStretchVertical = 1.0f;
        public float _StructuralShrinkHorizontal = 1.0f;
        public float _StructuralStretchHorizontal = 1.0f;
        public float _ShearShrink = 1.0f;
        public float _ShearStretch = 1.0f;
        public float _BendingShrinkVertical = 1.0f;
        public float _BendingStretchVertical = 1.0f;
        public float _BendingShrinkHorizontal = 1.0f;
        public float _BendingStretchHorizontal = 1.0f;

        public bool _IsAllStructuralShrinkVertical = false;
        public bool _IsAllStructuralStretchVertical = false;
        public bool _IsAllStructuralShrinkHorizontal = true;
        public bool _IsAllStructuralStretchHorizontal = true;
        public bool _IsAllShearShrink = true;
        public bool _IsAllShearStretch = true;
        public bool _IsAllBendingShrinkVertical = true;
        public bool _IsAllBendingStretchVertical = true;
        public bool _IsAllBendingShrinkHorizontal = true;
        public bool _IsAllBendingStretchHorizontal = true;

        public bool _IsCollideStructuralVertical = true;
        public bool _IsCollideStructuralHorizontal = true;
        public bool _IsCollideShear = true;

        public enum eFade
        {
            None,
            In,
            Out,
        }
        eFade _eFade;
        float _FadeSec;
        float _FadeSecLength;
        float _FadeBlendRatio;
        float _CurrentBlendRatio;
        float _CollisionScale = 1.0f;

        public float _BlendRatio;

        [SerializeField]
        SPCRJointDynamicsPoint[] _PointTbl = new SPCRJointDynamicsPoint[0];
        public SPCRJointDynamicsPoint[] PointTbl { get => _PointTbl; set => _PointTbl = value; }
        [SerializeField]
        SPCRJointDynamicsConstraint[] _ConstraintsStructuralVertical = new SPCRJointDynamicsConstraint[0];
        public SPCRJointDynamicsConstraint[] ConstraintsStructuralVertical { get => _ConstraintsStructuralVertical; set => _ConstraintsStructuralVertical = value; }
        [SerializeField]
        SPCRJointDynamicsConstraint[] _ConstraintsStructuralHorizontal = new SPCRJointDynamicsConstraint[0];
        public SPCRJointDynamicsConstraint[] ConstraintsStructuralHorizontal { get => _ConstraintsStructuralHorizontal; set => _ConstraintsStructuralHorizontal = value; }
        [SerializeField]
        SPCRJointDynamicsConstraint[] _ConstraintsShear = new SPCRJointDynamicsConstraint[0];
        public SPCRJointDynamicsConstraint[] ConstraintsShear { get => _ConstraintsShear; set => _ConstraintsShear = value; }
        [SerializeField]
        SPCRJointDynamicsConstraint[] _ConstraintsBendingVertical = new SPCRJointDynamicsConstraint[0];
        public SPCRJointDynamicsConstraint[] ConstraintsBendingVertical { get => _ConstraintsBendingVertical; set => _ConstraintsBendingVertical = value; }
        [SerializeField]
        SPCRJointDynamicsConstraint[] _ConstraintsBendingHorizontal = new SPCRJointDynamicsConstraint[0];
        public SPCRJointDynamicsConstraint[] ConstraintsBendingHorizontal { get => _ConstraintsBendingHorizontal; set => _ConstraintsBendingHorizontal = value; }

        [SerializeField]
        SPCRJointDynamicsSurfaceFace[] _surfaceFacePoints = new SPCRJointDynamicsSurfaceFace[0];
        public SPCRJointDynamicsSurfaceFace[] SurfaceFacePoints { get => _surfaceFacePoints; set => _surfaceFacePoints = value; }

        public bool _IsLoopRootPoints = false;

        /// <summary>m_notRolls 由来のポイント無しパススルーボーン（null 可）。子孫ポイントは直近の親ポイントへ再ペアレントされる。</summary>
        [System.NonSerialized]
        public HashSet<Transform> _PassThroughBones;

        /// <summary>true の場合 Settle の太もも持ち上げ（unbury）パスを無効化する（頭・上半身アタッチの MOD 用）。</summary>
        [System.NonSerialized]
        public bool _DisableSettleUnbury;
        public bool _IsComputeStructuralVertical = true;
        public bool _IsComputeStructuralHorizontal = true;
        public bool _IsComputeShear = false;
        public bool _IsComputeBendingVertical = true;
        public bool _IsComputeBendingHorizontal = true;
        public float _RingAntiTwist = 0.35f;

        public bool _IsDebugDrawPointGizmo = false;
        public bool _IsDebugDraw_StructuralVertical = false;
        public bool _IsDebugDraw_StructuralHorizontal = false;
        public bool _IsDebugDraw_Shear = false;
        public bool _IsDebugDraw_BendingVertical = false;
        public bool _IsDebugDraw_BendingHorizontal = false;
        public bool _IsDebugDraw_SurfaceFace = false;
        public float _Debug_SurfaceNormalLength = 0.1f;
        public bool _IsDebugDraw_RuntimeColliderBounds = false;
        public bool _IsDebugDraw_Collider = true;

        [SerializeField]
        SPCRJointDynamicsJob.Constraint[][] _ConstraintTable;
        public SPCRJointDynamicsJob.Constraint[][] ConstraintTable { get => _ConstraintTable; set => _ConstraintTable = value; }

        [SerializeField]
        int _MaxPointDepth = 0;
        public int MaxPointDepth { get => _MaxPointDepth; set => _MaxPointDepth = value; }

        [SerializeField]
        public bool _IsPaused = false;

        [SerializeField]
        public int _StabilizationFrameRate = 60;

        public bool _UseLimitAngles = false;
        public int _LimitAngle = -1;// Negative value is disable
        public bool _LimitFromRoot = false;
        public AnimationCurve _LimitPowerCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 1.0f), new Keyframe(1.0f, 1.0f) });

        public bool _IsFakeWave = false;
        [NonSerialized]
        public float _FakeWaveSpeedScale = 1.0f;
        [NonSerialized]
        public float _FakeWavePowerScale = 1.0f;

        public float _FakeWaveSpeed = 10.0f;
        public float _FakeWavePower = 0.05f;
        public AnimationCurve _FakeWavePowerCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 0.0f), new Keyframe(1.0f, 1.0f) });
        public AnimationCurve _FakeWaveFreqCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 0.0f), new Keyframe(1.0f, 2.0f) });

        float _RestDeltaTime;
        float _DelayTime;
        bool _RequireWarp = false;
        SPCRJointDynamicsJob _Job = new SPCRJointDynamicsJob();
        private readonly SPCRJointDynamicsJob.GrabPinR[] _grabPins = new SPCRJointDynamicsJob.GrabPinR[SPCRJointDynamicsJob.MaxGrabPins];

        public const int MaxGrabPins = SPCRJointDynamicsJob.MaxGrabPins;

        public bool _DeferAutoInitialize = true;
        public bool _UseExactCaptureStep = true;
        public int _MaxLoopCount = 2;
        public float _MaxDeltaTime = 0.05f;
        public bool _AutoSettleOnInit = true;
        public bool _AutoSettleOnPoseSnap = true;
        public int _SettleSteps = 24;
        public float _SettleFlareAngleDeg = 30.0f;
        public float _SettleDamping = 0.82f;
        public float _PoseSnapRootDistance = 0.25f;
        public float _PoseSnapRootAngleDeg = 50.0f;
        public float _PoseSnapColliderAngleDeg = 55.0f;
        private bool _RuntimeActive = false;
        private bool _hasActivatedOnce = false;
        private bool _awaitingEarlyUpdate = false;
        private bool _settledThisFrame = false;

        public float CurrentCollisionScale => _CollisionScale;
        public int SettleGeneration { get; private set; }
        public int ActiveConstraintCount => _Job.ConstraintCount;
        public bool IsJobInitialized => _Job.IsInitialized;
        public string GetJobDebugTelemetry() => _Job.GetDebugTelemetry();

        public bool HasValidPoints()
        {
            if (_PointTbl == null || _PointTbl.Length == 0) return false;
            for (int i = 0; i < _PointTbl.Length; ++i)
            {
                if (_PointTbl[i] == null) return false;
            }
            return true;
        }

        public void UpdateColliderRuntimeParams(int index, float radius, float height, float friction, bool isInverse, SPCRJointDynamicsCollider.ColliderForce forceType, bool enabled, float radiusTailScale = 1.0f)
        {
            _Job.UpdateColliderParams(index, radius, height, friction, isInverse, forceType, enabled, radiusTailScale);
        }

        public void ActivateRuntime()
        {
            DeactivateRuntime();
            if (!HasValidPoints() || _RootTransform == null) return;

            for (int i = 0; i < _PointTbl.Length; ++i)
            {
                var pt = _PointTbl[i];
                if (pt != null && !pt._HasCapturedInitialLocal)
                {
                    pt._LocalScale = pt.transform.localScale;
                    pt._LocalPosition = pt.transform.localPosition;
                    pt._LocalRotation = pt.transform.localRotation;
                    pt._HasCapturedInitialLocal = true;
                }
            }
            if (!gameObject.activeSelf) gameObject.SetActive(true);
            if (!enabled) enabled = true;

            _DelayTime = _ResetDelaySeconds;
            _awaitingEarlyUpdate = true;
            _settledThisFrame = false;
            InitializeAll();
            if (_Job.IsInitialized)
            {
                SPCRJointDynamicsJobManager.Push(this);
                _RuntimeActive = true;
                _hasActivatedOnce = true;
            }
        }

        public void DeactivateRuntime()
        {
            if (_RuntimeActive)
            {
                SPCRJointDynamicsJobManager.Pop(this);
                _RuntimeActive = false;
            }
            UninitializeAll();
        }

        public bool RunValidityChecks()
        {
            var HEAD = "SPCR_DATA_ERROR [[" + gameObject.name + "(" + Name + ") ]]: ";
            if (_RootTransform == null)
            {
                Debug.LogError(HEAD + "_RootTransform is Null!!!");
                return false;
            }
            for (int i = 0; i < _PointTbl.Length; ++i)
            {
                if (_PointTbl[i] == null)
                {
                    Debug.LogError(HEAD + "_PointTbl[" + i + "] is Null!!!");
                    return false;
                }
            }
            for (int i = 0; i < _ColliderTbl.Length; ++i)
            {
                if (_ColliderTbl[i] == null)
                {
                    Debug.LogError(HEAD + "_ColliderTbl[" + i + "] is null!!!");
                    return false;
                }
            }
#if DEVELOPMENT_BUILD || UNITY_EDITOR

            for (int i = 0; i < _RootPointTbl.Length; ++i)
            {
                if (_RootPointTbl[i] == null)
                {
                    Debug.LogError(HEAD + "_RootPointTbl[" + i + "] is Null!!!");
                    return false;
                }
                foreach (var c in _RootPointTbl[i].gameObject.GetComponents<Component>())
                {
                    if (c == null)
                    {
                        Debug.LogError(HEAD + "_RootPointTbl[" + i + "] is Missing!!!");
                        return false;
                    }
                }
            }
            for (int i = 0; i < _PointTbl.Length; ++i)
            {
                if (_PointTbl[i] == null)
                {
                    Debug.LogError(HEAD + "_PointTbl[" + i + "] is Null!!!");
                    return false;
                }
                foreach (var c in _PointTbl[i].gameObject.GetComponents<Component>())
                {
                    if (c == null)
                    {
                        Debug.LogError(HEAD + "_PointTbl[" + i + "] is Missing!!!");
                        return false;
                    }
                }
            }
            for (int i = 0; i < _ColliderTbl.Length; ++i)
            {
                if (_ColliderTbl[i] == null)
                {
                    Debug.LogError(HEAD + "_ColliderTbl[" + i + "] is null!!!");
                    return false;
                }
                foreach (var c in _ColliderTbl[i].gameObject.GetComponents<Component>())
                {
                    if (c == null)
                    {
                        Debug.LogError(HEAD + "_ColliderTbl[" + i + "] is Missing!!!");
                        return false;
                    }
                }
            }
            for (int i = 0; i < _PointGrabberTbl.Length; ++i)
            {
                if (_PointGrabberTbl[i] == null)
                {
                    Debug.LogError(HEAD + "_PointGrabberTbl[" + i + "] is null!!!");
                    return false;
                }
                foreach (var c in _PointGrabberTbl[i].gameObject.GetComponents<Component>())
                {
                    if (c == null)
                    {
                        Debug.LogError(HEAD + "_PointGrabberTbl[" + i + "] is Missing!!!");
                        return false;
                    }
                }
            }
            for (int i = 0; i < _PlaneLimitterTbl.Length; ++i)
            {
                if (_PlaneLimitterTbl[i] == null)
                {
                    Debug.LogError(HEAD + "_PlaneLimitterTbl[" + i + "] is null!!!");
                    return false;
                }
                foreach (var c in _PlaneLimitterTbl[i].gameObject.GetComponents<Component>())
                {
                    if (c == null)
                    {
                        Debug.LogError(HEAD + "_PlaneLimitterTbl[" + i + "] is Missing!!!");
                        return false;
                    }
                }
            }

            foreach (var c in _ConstraintsStructuralVertical)
            {
                if (!_PointTbl.Contains(c._PointA) || !_PointTbl.Contains(c._PointB))
                {
                    Debug.LogError(HEAD + "_ConstraintsStructuralVertical is Invalid!!!");
                    return false;
                }
            }
            foreach (var c in _ConstraintsStructuralHorizontal)
            {
                if (!_PointTbl.Contains(c._PointA) || !_PointTbl.Contains(c._PointB))
                {
                    Debug.LogError(HEAD + "_ConstraintsStructuralHorizontal is Invalid!!!");
                    return false;
                }
            }
            foreach (var c in _ConstraintsShear)
            {
                if (!_PointTbl.Contains(c._PointA) || !_PointTbl.Contains(c._PointB))
                {
                    Debug.LogError(HEAD + "_ConstraintsShear is Invalid!!!");
                    return false;
                }
            }
            foreach (var c in _ConstraintsBendingVertical)
            {
                if (!_PointTbl.Contains(c._PointA) || !_PointTbl.Contains(c._PointB))
                {
                    Debug.LogError(HEAD + "_ConstraintsBendingVertical is Invalid!!!");
                    return false;
                }
            }
            foreach (var c in _ConstraintsBendingHorizontal)
            {
                if (!_PointTbl.Contains(c._PointA) || !_PointTbl.Contains(c._PointB))
                {
                    Debug.LogError(HEAD + "_ConstraintsBendingHorizontal is Invalid!!!");
                    return false;
                }
            }

            foreach (var c in _surfaceFacePoints)
            {
                if (!_PointTbl.Contains(c.PointA) || !_PointTbl.Contains(c.PointB) || !_PointTbl.Contains(c.PointC) || !_PointTbl.Contains(c.PointD))
                {
                    Debug.LogError(HEAD + "_surfaceFacePoints is Invalid!!!");
                    return false;
                }
            }
#endif//DEVELOPMENT_BUILD || UNITY_EDITOR

            return true;
        }

        public void SetGravityInPlace(Vector3 gravity)
        {
            _Gravity = gravity;
            if (!_Job.IsInitialized) return;
            _Job.SetGravityInPlace(gravity);
        }

        public void SetAllShrinkInPlace(float allShrink)
        {
            _AllShrink = allShrink;
            if (!_Job.IsInitialized) return;
            _Job.SetAllShrinkInPlace(allShrink);
        }

        public void SetAllStretchInPlace(float allStretch)
        {
            _AllStretch = allStretch;
            if (!_Job.IsInitialized) return;
            _Job.SetAllStretchInPlace(allStretch);
        }

        public void SetPointDynamicsRatio(int Index, float Ratio)
        {
            if (!isActiveAndEnabled) return;

            if ((Index < 0) || (Index >= _PointTbl.Length))
            {
#if DEVELOPMENT_BUILD || UNITY_EDITOR
                UnityEngine.Debug.Log("SetPointDynamicsRatio( " + Index + " ) <<< INVALID Index >>> " + gameObject.name + " [" + Name + "]");
#endif//DEVELOPMENT_BUILD || UNITY_EDITOR
                return;
            }

            _Job.SetPointDynamicsRatio(Index, Ratio);
        }

        public void Warp()
        {
            _RequireWarp = true;
        }

        public void SetGrabPin(int slotIndex, int pointIndex, Vector3 targetPosition, float weight, float releaseHardnessScale)
        {
            if (slotIndex < 0 || slotIndex >= _grabPins.Length) return;

            var pin = new SPCRJointDynamicsJob.GrabPinR();
            if (pointIndex >= 0 && _PointTbl != null && pointIndex < _PointTbl.Length && _PointTbl[pointIndex] != null)
            {
                pin.Active = 1;
                pin.PointIndex = pointIndex;
                pin.TargetPosition = targetPosition;
                pin.Weight = Mathf.Clamp01(weight);
                pin.ReleaseHardnessScale = Mathf.Clamp01(releaseHardnessScale);
            }
            _grabPins[slotIndex] = pin;
        }

        public void ClearGrabPins()
        {
            for (int i = 0; i < _grabPins.Length; ++i)
            {
                _grabPins[i] = default(SPCRJointDynamicsJob.GrabPinR);
            }
        }

        public void SettlePhysics(int overrideSteps = -1)
        {
            if (!_Job.IsInitialized || _RootTransform == null) return;

            _Job.SetGrabPins(_grabPins);
            _Job.DisableUnbury = _DisableSettleUnbury;
            _Job.Settle(
                _RootTransform,
                overrideSteps > 0 ? overrideSteps : _SettleSteps,
                _SettleFlareAngleDeg,
                _SettleDamping,
                _ConstraintShrinkLimit < 0.0f ? 1000000.0f : _ConstraintShrinkLimit,
                _IsEnableSurfaceCollision,
                _CollisionScale,
                _Relaxation,
                _IsLoopRootPoints ? _RingAntiTwist : 0.0f);

            _RestDeltaTime = 0.0f;
            _RequireWarp = false;
            SettleGeneration++;
        }

        void Awake()
        {
            for (int i = 0; i < _PointTbl.Length; ++i)
            {
                var pt = _PointTbl[i];
                if (pt != null && !pt._HasCapturedInitialLocal)
                {
                    pt._LocalScale = pt.transform.localScale;
                    pt._LocalPosition = pt.transform.localPosition;
                    pt._LocalRotation = pt.transform.localRotation;
                    pt._HasCapturedInitialLocal = true;
                }
            }

            RunValidityChecks();
        }

        void OnEnable()
        {
            if (_DeferAutoInitialize && !_hasActivatedOnce) return;
            if (_RuntimeActive) return;

            if (_hasActivatedOnce)
            {
                ActivateRuntime();
                return;
            }

            _DelayTime = _ResetDelaySeconds;
            InitializeAll();

            SPCRJointDynamicsJobManager.Push(this);
            _RuntimeActive = true;
            _hasActivatedOnce = true;
        }

        void OnDisable()
        {
            DeactivateRuntime();
        }

        void OnDestroy()
        {
            DeactivateRuntime();
        }

        public void InitializeBonePose()
        {
            if (!isActiveAndEnabled) return;

            _awaitingEarlyUpdate = false;
            _Job.TransformInitialize();
        }

        public void WaitInitializeBoneJobs()
        {
            if (!isActiveAndEnabled) return;

            _Job.WaitInitialize();
        }

        public void GetCurrentBoneTransform()
        {
            if (!isActiveAndEnabled || _awaitingEarlyUpdate) return;

            float DeltaTime = Time.deltaTime * _TimeScale;
            if (!_UseExactCaptureStep || Time.captureFramerate <= 0)
            {
                DeltaTime = Mathf.Min(DeltaTime, Mathf.Max(0.01f, _MaxDeltaTime));
            }
            _RestDeltaTime += DeltaTime;

            switch (_eFade)
            {
            case eFade.In:
                _FadeBlendRatio = 1.0f - _FadeSec / _FadeSecLength;
                _FadeSec += DeltaTime;
                if (_FadeSec >= _FadeSecLength)
                {
                    _eFade = eFade.None;
                    _FadeBlendRatio = 0.0f;
                }
                break;
            case eFade.Out:
                _FadeBlendRatio = _FadeSec / _FadeSecLength;
                _FadeSec += DeltaTime;
                if (_FadeSec >= _FadeSecLength)
                {
                    _eFade = eFade.None;
                    _FadeBlendRatio = 1.0f;
                }
                break;
            }

            if (_DelayTime > 0.0f)
            {
                _DelayTime -= DeltaTime;
                if (_DelayTime <= 0.0f)
                {
                    CreationConstraintTable();
                    _Job.Reset(_ConstraintTable, _RootTransform.localToWorldMatrix);
                }
                else
                {
                    return;
                }
            }

            _Job.PreSimulation();
        }

        public void ExecuteSimulation()
        {
            if (!isActiveAndEnabled || _awaitingEarlyUpdate) return;
            if (_DelayTime > 0.0f) return;

            _settledThisFrame = false;

            _Job.SetGrabPins(_grabPins);

            _CurrentBlendRatio = (1.0f - _FadeBlendRatio) * (1.0f - _BlendRatio);
            if (_EnableWindForcePowerToAnimationBlendRatio)
            {
                _CurrentBlendRatio *= 1.0f - Mathf.Clamp01(_WindForcePowerToAnimationBlendRatioCurve.Evaluate(_WindForce.magnitude));
            }
            _CurrentBlendRatio = 1.0f - _CurrentBlendRatio;

            int stabFps = Mathf.Max(15, _StabilizationFrameRate);
            int baseSubSteps = Mathf.Max(1, _SubSteps);
            float fixedSubStep = 1.0f / (float)(stabFps * baseSubSteps);
            int maxSubSteps = Mathf.Max(baseSubSteps, baseSubSteps * Mathf.Max(1, _MaxLoopCount));

            int subStepCount;
            float procTime;
            if (_UseExactCaptureStep && Time.captureFramerate > 0)
            {
                float frameDt = Time.deltaTime * _TimeScale;
                _RestDeltaTime = 0.0f;
                if (frameDt <= 1e-6f)
                {
                    procTime = 0.0f;
                    subStepCount = 1;
                }
                else
                {
                    subStepCount = Mathf.Clamp(Mathf.RoundToInt(frameDt / fixedSubStep), 1, Mathf.Max(8, maxSubSteps));
                    procTime = frameDt;
                }
            }
            else
            {
                subStepCount = Mathf.FloorToInt(_RestDeltaTime / fixedSubStep);
                if (subStepCount > maxSubSteps)
                {
                    subStepCount = maxSubSteps;
                    procTime = subStepCount * fixedSubStep;
                    _RestDeltaTime = 0.0f;
                }
                else if (subStepCount > 0)
                {
                    procTime = subStepCount * fixedSubStep;
                    _RestDeltaTime -= procTime;
                }
                else
                {
                    procTime = 0.0f;
                    subStepCount = 1;
                }
            }

            bool isStepPaused = _IsPaused || procTime <= 0.0f;

            if (!isStepPaused)
            {
                if (_CurrentBlendRatio < _CollisionReturn_Start)
                {
                    _CollisionScale += _CollisionReturn_Speed * procTime;
                }
                else
                {
                    _CollisionScale -= _CollisionReturn_Speed * procTime;
                }
                _CollisionScale = Mathf.Clamp01(_CollisionScale);
            }

            if (!isStepPaused && _AutoSettleOnPoseSnap && (_RequireWarp || _Job.DetectPoseSnap(_RootTransform, _PoseSnapRootDistance, _PoseSnapRootAngleDeg, _PoseSnapColliderAngleDeg)))
            {
                SettlePhysics();
                _settledThisFrame = true;
                return;
            }

            if (_pendingConstraintLengthRefresh)
            {
                _pendingConstraintLengthRefresh = false;
                RefreshConstraintLengthsInPlace();
            }

            _Job.Simulation(
                _RootTransform,
                _RequireWarp ? 0.0f : _RootSlideLimit * procTime,
                _RequireWarp ? 0.0f : _RootRotateLimit * procTime,
                _ConstraintShrinkLimit < 0.0f ? 1000000.0f : _ConstraintShrinkLimit,
                isStepPaused ? 0.0f : procTime,
                subStepCount,
                _WindForce,
                _IsEnableSurfaceCollision,
                _CurrentBlendRatio,
                _IsFakeWave,
                _FakeWaveSpeed * _FakeWaveSpeedScale,
                _FakeWavePower * _FakeWavePowerScale,
                _CollisionScale,
                _Relaxation,
                _IsLoopRootPoints ? _RingAntiTwist : 0.0f);

            if (_RequireWarp)
            {
                _RequireWarp = false;
            }
        }

        public void ApplySimulationToBoneTransform()
        {
            if (!isActiveAndEnabled || _awaitingEarlyUpdate) return;
            if (_DelayTime > 0.0f) return;
            if (_settledThisFrame)
            {
                _settledThisFrame = false;
                return;
            }

            _Job.PostSimulation(_CurrentBlendRatio);
        }

        public void WaitBoneTransformJobs()
        {
            if (!isActiveAndEnabled) return;
            if (_DelayTime > 0.0f) return;

            _Job.WaitSimulation();
        }

        private static bool HasNearZeroScale(Vector3 s)
        {
            return Mathf.Abs(s.x) < 1e-3f || Mathf.Abs(s.y) < 1e-3f || Mathf.Abs(s.z) < 1e-3f;
        }

        private SPCRJointDynamicsJob.Point[] BuildPointDataArray(Transform[] pointTransforms, List<Transform> movableLimitTargets)
        {
            var points = new SPCRJointDynamicsJob.Point[_PointTbl.Length];
            for (int i = 0; i < _PointTbl.Length; ++i)
            {
                var src = _PointTbl[i];
                if (src == null) return null;
                var rate = _MaxPointDepth > 0 ? src._Depth / _MaxPointDepth : 0f;

                if (pointTransforms != null) pointTransforms[i] = src.transform;

                points[i].Parent = -1;
                points[i].Child = -1;
                points[i].Depth = Mathf.RoundToInt(src._Depth);
                points[i].AppyInvertCollision = src._ApplyInvertCollision ? 1 : 0;
                points[i].Weight = src._IsFixed ? 0.0f : 1.0f;
                points[i].Mass = Math.Max(0.01f, src._Mass * _MassScaleCurve.Evaluate(rate));
                points[i].Resistance = 1.0f - Mathf.Clamp01(_ResistanceCurve.Evaluate(rate) * 0.01f);
                points[i].Hardness = Mathf.Clamp01(_HardnessCurve.Evaluate(rate) * 0.01f);
                float gravityScale = _GravityScaleCurve.Evaluate(rate);
                points[i].Gravity = _Gravity * gravityScale;
                points[i].GravityScale = gravityScale;
                points[i].WindForceScale = _WindForceScaleCurve.Evaluate(rate) * rate;
                points[i].FrictionScale = _FrictionCurve.Evaluate(rate);
                points[i].SliderJointLength = _SliderJointLengthCurve.Evaluate(rate);
                points[i].FakeWavePower = _FakeWavePowerCurve.Evaluate(rate);
                points[i].FakeWaveFreq = _FakeWaveFreqCurve.Evaluate(rate);
                points[i].BoneAxis = src._BoneAxis;
                Transform parentTr = src._RefParentPoint != null ? src._RefParentPoint.transform : src.transform.parent;
                points[i].Position = src.transform.position;
                points[i].Direction = parentTr != null ? (parentTr.position - src.transform.position) : Vector3.down;
                points[i].ParentLength = points[i].Direction.magnitude;
                points[i].PointRadius = src._PointRadius;
                points[i].LimitPower = Mathf.Clamp01(_LimitPowerCurve.Evaluate(rate));
                bool singular = HasNearZeroScale(src.transform.lossyScale) ||
                                (src.transform.parent != null && HasNearZeroScale(src.transform.parent.lossyScale)) ||
                                (parentTr != null && parentTr != src.transform.parent && HasNearZeroScale(parentTr.lossyScale));
                points[i].HasSingularParentScale = singular ? 1 : 0;

                // Zero-GameObject方式: MovableLimitTarget の動的生成は行わない。
                // 移動制限の基準は元アニメ姿勢 (Position_CurrentTransform) とし、
                // 半径は UpdateRuntimeParameters() で実行時コピーされる。
                points[i].MovableLimitIndex = -1;
                points[i].MovableLimitRadius = src._MovableLimitRadius;

                float allShrinkCurve = _AllShrinkScaleCurve.Evaluate(rate);
                float allStretchCurve = _AllStretchScaleCurve.Evaluate(rate);
                var AllShrinkScale = _AllShrink * allShrinkCurve;
                var AllStretchScale = _AllStretch * allStretchCurve;

                points[i].AllShrinkScale = allShrinkCurve;
                points[i].AllStretchScale = allStretchCurve;
                points[i].AllShrinkMask =
                    (_IsAllStructuralShrinkVertical ? SPCRJointDynamicsJob.AllStructuralVertical : 0) |
                    (_IsAllStructuralShrinkHorizontal ? SPCRJointDynamicsJob.AllStructuralHorizontal : 0) |
                    (_IsAllShearShrink ? SPCRJointDynamicsJob.AllShear : 0) |
                    (_IsAllBendingShrinkVertical ? SPCRJointDynamicsJob.AllBendingVertical : 0) |
                    (_IsAllBendingShrinkHorizontal ? SPCRJointDynamicsJob.AllBendingHorizontal : 0);
                points[i].AllStretchMask =
                    (_IsAllStructuralStretchVertical ? SPCRJointDynamicsJob.AllStructuralVertical : 0) |
                    (_IsAllStructuralStretchHorizontal ? SPCRJointDynamicsJob.AllStructuralHorizontal : 0) |
                    (_IsAllShearStretch ? SPCRJointDynamicsJob.AllShear : 0) |
                    (_IsAllBendingStretchVertical ? SPCRJointDynamicsJob.AllBendingVertical : 0) |
                    (_IsAllBendingStretchHorizontal ? SPCRJointDynamicsJob.AllBendingHorizontal : 0);

                points[i].StructuralShrinkVertical = _IsAllStructuralShrinkVertical ? AllShrinkScale : _StructuralShrinkVertical * _StructuralShrinkVerticalScaleCurve.Evaluate(rate);
                points[i].StructuralStretchVertical = _IsAllStructuralStretchVertical ? AllStretchScale : _StructuralStretchVertical * _StructuralStretchVerticalScaleCurve.Evaluate(rate);
                points[i].StructuralShrinkHorizontal = _IsAllStructuralShrinkHorizontal ? AllShrinkScale : _StructuralShrinkHorizontal * _StructuralShrinkHorizontalScaleCurve.Evaluate(rate);
                points[i].StructuralStretchHorizontal = _IsAllStructuralStretchHorizontal ? AllStretchScale : _StructuralStretchHorizontal * _StructuralStretchHorizontalScaleCurve.Evaluate(rate);
                points[i].ShearShrink = _IsAllShearShrink ? AllShrinkScale : _ShearShrink * _ShearShrinkScaleCurve.Evaluate(rate);
                points[i].ShearStretch = _IsAllShearStretch ? AllStretchScale : _ShearStretch * _ShearStretchScaleCurve.Evaluate(rate);
                points[i].BendingShrinkVertical = _IsAllBendingShrinkVertical ? AllShrinkScale : _BendingShrinkVertical * _BendingShrinkVerticalScaleCurve.Evaluate(rate);
                points[i].BendingStretchVertical = _IsAllBendingStretchVertical ? AllStretchScale : _BendingStretchVertical * _BendingStretchVerticalScaleCurve.Evaluate(rate);
                points[i].BendingShrinkHorizontal = _IsAllBendingShrinkHorizontal ? AllShrinkScale : _BendingShrinkHorizontal * _BendingShrinkHorizontalScaleCurve.Evaluate(rate);
                points[i].BendingStretchHorizontal = _IsAllBendingStretchHorizontal ? AllStretchScale : _BendingStretchHorizontal * _BendingStretchHorizontalScaleCurve.Evaluate(rate);
            }

            for (int i = 0; i < _PointTbl.Length; ++i)
            {
                if (_PointTbl[i]._RefChildPoint != null)
                {
                    int childIdx = _PointTbl[i]._RefChildPoint._Index;
                    if (childIdx >= 0 && childIdx < points.Length)
                    {
                        points[i].Child = childIdx;
                        points[childIdx].Parent = _PointTbl[i]._Index;
                    }
                }
            }
            for (int i = 0; i < _PointTbl.Length; ++i)
            {
                if (_PointTbl[i]._RefParentPoint != null)
                {
                    int parentIdx = _PointTbl[i]._RefParentPoint._Index;
                    if (parentIdx >= 0 && parentIdx < points.Length)
                    {
                        points[i].Parent = parentIdx;
                    }
                }
            }
            return points;
        }

        private bool _pendingConstraintLengthRefresh;
        private Vector3[] _restPosScratch;
        private float[] _parentLenScratch;
        private Vector3[] _savedLocalPosScratch;
        private Quaternion[] _savedLocalRotScratch;

        public void RequestRefreshConstraintLengths()
        {
            _pendingConstraintLengthRefresh = true;
        }

        public void RefreshConstraintLengthsInPlace()
        {
            if (!HasValidPoints() || !_Job.IsInitialized) return;
            int n = _PointTbl.Length;
            if (_restPosScratch == null || _restPosScratch.Length != n)
            {
                _restPosScratch = new Vector3[n];
                _parentLenScratch = new float[n];
                _savedLocalPosScratch = new Vector3[n];
                _savedLocalRotScratch = new Quaternion[n];
            }

            for (int i = 0; i < n; ++i)
            {
                var pt = _PointTbl[i];
                if (pt == null || pt._IsFixed) continue;
                var tr = pt.transform;
                _savedLocalPosScratch[i] = tr.localPosition;
                _savedLocalRotScratch[i] = tr.localRotation;
                tr.localPosition = pt._LocalPosition;
                tr.localRotation = pt._LocalRotation;
            }

            for (int i = 0; i < n; ++i)
            {
                var pt = _PointTbl[i];
                if (pt == null) continue;
                var tr = pt.transform;
                Transform parentTr = pt._RefParentPoint != null ? pt._RefParentPoint.transform : tr.parent;
                Vector3 pos = tr.position;
                _restPosScratch[i] = pos;
                _parentLenScratch[i] = parentTr != null ? (parentTr.position - pos).magnitude : 1.0f;
            }

            for (int i = 0; i < n; ++i)
            {
                var pt = _PointTbl[i];
                if (pt == null || pt._IsFixed) continue;
                var tr = pt.transform;
                tr.localPosition = _savedLocalPosScratch[i];
                tr.localRotation = _savedLocalRotScratch[i];
            }

            _Job.RefreshConstraintLengths(_restPosScratch, _parentLenScratch);
        }

        public void RefreshRuntimeParametersInPlace()
        {
            if (!HasValidPoints() || !_Job.IsInitialized) return;
            var points = BuildPointDataArray(null, null);
            if (points == null) return;
            CreationConstraintTable();
            _Job.UpdateRuntimeParameters(points, GetAnglesConfig(), _ConstraintTable);
        }

        void InitializeAll()
        {
            if (!HasValidPoints() || _RootTransform == null) return;

            for (int i = 0; i < _PointTbl.Length; ++i)
            {
                var pt = _PointTbl[i];
                if (pt == null) return;
                pt.transform.localPosition = pt._LocalPosition;
                pt.transform.localRotation = pt._LocalRotation;
            }

            var MovableLimitTargets = new List<Transform>(_PointTbl.Length);
            var PointTransforms = new Transform[_PointTbl.Length];
            var Points = BuildPointDataArray(PointTransforms, MovableLimitTargets);
            if (Points == null) return;

            CreationConstraintTable();

            if (!_Job.Initialize(
                _RootTransform,
                Points,
                PointTransforms,
                MovableLimitTargets.ToArray(),
                _ConstraintTable,
                _ColliderTbl,
                _PointGrabberTbl,
                _PlaneLimitterTbl,
                SurfaceFacePoints,
                GetAnglesConfig()))
            {
                enabled = false;
            }

            _RestDeltaTime += Time.deltaTime * _TimeScale;

            _eFade = eFade.None;
            _FadeSec = 0.0f;
            _FadeSecLength = 0.0f;
            _FadeBlendRatio = 0.0f;

            _DelayTime = _ResetDelaySeconds;
        }

        void UninitializeAll()
        {
            _Job.Uninitialize();
        }

        void CreateConstraintStructuralVertical(SPCRJointDynamicsPoint Point, ref List<SPCRJointDynamicsConstraint> ConstraintList)
        {
            Point._RefChildPoint = null;

            var children = new List<SPCRJointDynamicsPoint>(4);
            CollectChildPoints(Point.transform, children);
            for (int i = 0; i < children.Count; ++i)
            {
                var child_point = children[i];
                Point._RefChildPoint = Point._ForceChildPoint != null ? Point._ForceChildPoint : child_point;
                var LocalPosition = Point.transform.InverseTransformPoint(Point._RefChildPoint.transform.position);
                Point._BoneAxis = LocalPosition.normalized;

                ConstraintList.Add(new SPCRJointDynamicsConstraint(
                    ConstraintType.Structural_Vertical,
                    Point,
                    child_point));

                CreateConstraintStructuralVertical(child_point, ref ConstraintList);
            }
        }

        /// <summary>
        /// Transform 階層上の直下の子ポイントを収集する。_PassThroughBones（m_notRolls 由来）に含まれるポイント無しボーンは
        /// スキップして、その子孫のポイントを直近の親ポイントの子として扱う（vanilla DynamicBone 互換の再ペアレント）。
        /// </summary>
        void CollectChildPoints(Transform node, List<SPCRJointDynamicsPoint> output)
        {
            for (int i = 0; i < node.childCount; ++i)
            {
                var child = node.GetChild(i);
                var pt = GetSPCRJointDynamicsPoint(child);
                if (pt != null)
                {
                    output.Add(pt);
                }
                else if (_PassThroughBones != null && _PassThroughBones.Contains(child))
                {
                    CollectChildPoints(child, output);
                }
            }
        }

        void ComputePointParameter(SPCRJointDynamicsPoint Point, int Depth)
        {
            _MaxPointDepth = Mathf.Max(_MaxPointDepth, Depth);

            Point._Depth = (float)Depth;
            Point._IsFixed = Point._Depth == 0;

            var children = new List<SPCRJointDynamicsPoint>(4);
            CollectChildPoints(Point.transform, children);
            for (int i = 0; i < children.Count; ++i)
            {
                ComputePointParameter(children[i], Depth + 1);
            }
        }

        void SearchPoints(ref List<SPCRJointDynamicsPoint> list, GameObject target)
        {
            var pt = GetSPCRJointDynamicsPoint(target);
            if (pt == null) return;

            list.Add(pt);

            var children = new List<SPCRJointDynamicsPoint>(4);
            CollectChildPoints(target.transform, children);
            for (int i = 0; i < children.Count; ++i)
            {
                SearchPoints(ref list, children[i].gameObject);
            }
        }

        void SetMarking(GameObject target, SPCRJointDynamicsPoint ParentPt, bool bRoot, bool bParentDisable)
        {
            var pt = target.GetComponent<SPCRJointDynamicsPoint>();
            if (pt == null) return;

            pt._RefParentPoint = ParentPt;

            if (bParentDisable)
            {
                pt.DisableMark = true;
            }
            else if (pt.transform.GetComponent<SPCRJointDynamicsController>() != null)
            {
                pt.DisableMark = true;
            }
            else
            {
                pt.DisableMark = false;
            }

            var children = new List<SPCRJointDynamicsPoint>(4);
            CollectChildPoints(target.transform, children);
            for (int i = 0; i < children.Count; ++i)
            {
                SetMarking(children[i].gameObject, pt, false, pt.DisableMark);
            }
        }

        public void UpdateJointConnection()
        {
            if (_RootPointTbl == null || _RootPointTbl.Length == 0)
            {
                _PointTbl = new SPCRJointDynamicsPoint[0];
                _ConstraintsStructuralVertical = new SPCRJointDynamicsConstraint[0];
                _ConstraintsStructuralHorizontal = new SPCRJointDynamicsConstraint[0];
                _ConstraintsShear = new SPCRJointDynamicsConstraint[0];
                _ConstraintsBendingVertical = new SPCRJointDynamicsConstraint[0];
                _ConstraintsBendingHorizontal = new SPCRJointDynamicsConstraint[0];
                _surfaceFacePoints = new SPCRJointDynamicsSurfaceFace[0];
                _ConstraintTable = new SPCRJointDynamicsJob.Constraint[0][];
                return;
            }
            foreach (var root in _RootPointTbl)
            {
                SetMarking(root.gameObject, null, true, false);
            }

            var PointAll = new List<SPCRJointDynamicsPoint>();
            foreach (var root in _RootPointTbl)
            {
                SearchPoints(ref PointAll, root.gameObject);
            }
            _PointTbl = PointAll.ToArray();
            for (int i = 0; i < _PointTbl.Length; ++i)
            {
                _PointTbl[i]._Index = i;
            }

            // All Points
            int HorizontalRootCount = _RootPointTbl.Length;

            // Compute PointParameter
            {
                _MaxPointDepth = 0;
                for (int i = 0; i < HorizontalRootCount; ++i)
                {
                    ComputePointParameter(_RootPointTbl[i], 0);
                }
            }

            // Shear
            _ConstraintsShear = new SPCRJointDynamicsConstraint[0];
            {
                var ConstraintList = new List<SPCRJointDynamicsConstraint>();
                if (_IsLoopRootPoints)
                {
                    for (int i = 0; i < HorizontalRootCount; ++i)
                    {
                        CreationConstraintShear(
                            _RootPointTbl[(i + 0) % HorizontalRootCount],
                            _RootPointTbl[(i + 1) % HorizontalRootCount],
                            ref ConstraintList);
                    }
                }
                else
                {
                    for (int i = 0; i < HorizontalRootCount - 1; ++i)
                    {
                        CreationConstraintShear(
                            _RootPointTbl[i + 0],
                            _RootPointTbl[i + 1],
                            ref ConstraintList);
                    }
                }
                _ConstraintsShear = ConstraintList.ToArray();
            }

            // Bending Horizontal
            _ConstraintsBendingHorizontal = new SPCRJointDynamicsConstraint[0];
            {
                var ConstraintList = new List<SPCRJointDynamicsConstraint>();
                if (_IsLoopRootPoints)
                {
                    if (HorizontalRootCount >= 3)
                    {
                        for (int i = 0; i < HorizontalRootCount; ++i)
                        {
                            CreationConstraintBendingHorizontal(
                                _RootPointTbl[(i + 0) % HorizontalRootCount],
                                _RootPointTbl[(i + 2) % HorizontalRootCount],
                                ref ConstraintList);
                        }
                    }
                }
                else
                {
                    for (int i = 0; i < HorizontalRootCount - 2; ++i)
                    {
                        CreationConstraintBendingHorizontal(
                            _RootPointTbl[i + 0],
                            _RootPointTbl[i + 2],
                            ref ConstraintList);
                    }
                }
                _ConstraintsBendingHorizontal = ConstraintList.ToArray();
            }

            // Bending Vertical
            _ConstraintsBendingVertical = new SPCRJointDynamicsConstraint[0];
            {
                var ConstraintList = new List<SPCRJointDynamicsConstraint>();
                for (int i = 0; i < HorizontalRootCount; ++i)
                {
                    CreationConstraintBendingVertical(
                        _RootPointTbl[i],
                        ref ConstraintList);
                }
                _ConstraintsBendingVertical = ConstraintList.ToArray();
            }

            // Stracturarl Horizontal
            _ConstraintsStructuralHorizontal = new SPCRJointDynamicsConstraint[0];
            {
                var ConstraintList = new List<SPCRJointDynamicsConstraint>();
                if (_IsLoopRootPoints)
                {
                    for (int i = 0; i < HorizontalRootCount; ++i)
                    {
                        CreationConstraintHorizontal(
                            _RootPointTbl[(i + 0) % HorizontalRootCount],
                            _RootPointTbl[(i + 1) % HorizontalRootCount],
                            ref ConstraintList);
                    }
                }
                else
                {
                    for (int i = 0; i < HorizontalRootCount - 1; ++i)
                    {
                        CreationConstraintHorizontal(
                            _RootPointTbl[i + 0],
                            _RootPointTbl[i + 1],
                            ref ConstraintList);
                    }
                }
                _ConstraintsStructuralHorizontal = ConstraintList.ToArray();
            }

            // Vertical Structural
            _ConstraintsStructuralVertical = new SPCRJointDynamicsConstraint[0];
            {
                var ConstraintList = new List<SPCRJointDynamicsConstraint>();
                for (int i = 0; i < HorizontalRootCount; ++i)
                {
                    CreateConstraintStructuralVertical(_RootPointTbl[i], ref ConstraintList);
                }
                _ConstraintsStructuralVertical = ConstraintList.ToArray();
            }

            _surfaceFacePoints = new SPCRJointDynamicsSurfaceFace[0];
            {
                var faceList = new List<SPCRJointDynamicsSurfaceFace>();
                for (int i = 0; i < HorizontalRootCount - 1; ++i)
                {
                    CreateSurfaceFace(_RootPointTbl[i], _RootPointTbl[i + 1], ref faceList);
                }
                if (_IsLoopRootPoints)
                {
                    CreateSurfaceFace(_RootPointTbl[HorizontalRootCount - 1], _RootPointTbl[0], ref faceList);
                }
                _surfaceFacePoints = faceList.ToArray();
            }

            CreationConstraintTable();
        }

        public void UpdateJointDistance()
        {
            for (int i = 0; i < _ConstraintsStructuralVertical.Length; ++i)
            {
                _ConstraintsStructuralVertical[i].UpdateLength();
            }
            for (int i = 0; i < _ConstraintsStructuralHorizontal.Length; ++i)
            {
                _ConstraintsStructuralHorizontal[i].UpdateLength();
            }
            for (int i = 0; i < _ConstraintsShear.Length; ++i)
            {
                _ConstraintsShear[i].UpdateLength();
            }
            for (int i = 0; i < _ConstraintsBendingVertical.Length; ++i)
            {
                _ConstraintsBendingVertical[i].UpdateLength();
            }
            for (int i = 0; i < _ConstraintsBendingHorizontal.Length; ++i)
            {
                _ConstraintsBendingHorizontal[i].UpdateLength();
            }
        }

        public void StretchBoneLength(float BoneStretchScale)
        {
            for (int i = 0; i < _ConstraintsStructuralVertical.Length; ++i)
            {
                var constraint = _ConstraintsStructuralVertical[i];
                var direction = constraint._PointB.transform.position - constraint._PointA.transform.position;
                constraint._PointB.transform.position = constraint._PointA.transform.position + direction * BoneStretchScale;
            }
            UpdateJointDistance();
        }

        public void DeleteJointConnection()
        {
#if UNITY_EDITOR
            if (!UnityEditor.EditorApplication.isPlaying)
            {
                _PointTbl = new SPCRJointDynamicsPoint[0];
                _ConstraintsStructuralVertical = new SPCRJointDynamicsConstraint[0];
                _ConstraintsStructuralHorizontal = new SPCRJointDynamicsConstraint[0];
                _ConstraintsShear = new SPCRJointDynamicsConstraint[0];
                _ConstraintsBendingVertical = new SPCRJointDynamicsConstraint[0];
                _ConstraintsBendingHorizontal = new SPCRJointDynamicsConstraint[0];
                _ConstraintTable = null;
            }
#endif
        }

        SPCRJointDynamicsPoint GetDynamicsPoint(Transform target, int depth)
        {
            var point = target.GetComponent<SPCRJointDynamicsPoint>();
            if (point != null)
            {
                if (depth == 0) return point;

                for (int i = 0; i < target.childCount; ++i)
                {
                    point = GetDynamicsPoint(target.GetChild(i), depth - 1);
                    if (point != null) return point;
                }
            }

            return null;
        }

        public void SearchRootPoints()
        {
            if (_RootTransform != null)
            {
                var PointList = new List<SPCRJointDynamicsPoint>();
                for (int i = 0; i < _RootTransform.transform.childCount; ++i)
                {
                    var child = _RootTransform.transform.GetChild(i);
                    var point = GetDynamicsPoint(child, _SearchPointDepth);
                    if (point != null)
                    {
                        PointList.Add(point);
                    }
                }
                _RootPointTbl = PointList.ToArray();
            }
        }

        SPCRJointDynamicsPoint GetNearestPoint(Vector3 Base, ref List<SPCRJointDynamicsPoint> Source, bool IsIgnoreY)
        {
            float NearestDistance = float.MaxValue;
            int NearestIndex = -1;
            for (int i = 0; i < Source.Count; ++i)
            {
                var Direction = Source[i].transform.position - Base;
                if (IsIgnoreY) Direction.y = 0.0f;
                var Distance = Direction.sqrMagnitude;
                if (NearestDistance > Distance)
                {
                    NearestDistance = Distance;
                    NearestIndex = i;
                }
            }
            var Point = Source[NearestIndex];
            Source.RemoveAt(NearestIndex);
            return Point;
        }

        public enum UpdateJointConnectionType
        {
            Default,
            SortNearPointXYZ,
            SortNearPointXZ,
            SortNearPointXYZ_FixedBeginEnd,
            SortNearPointXZ_FixedBeginEnd,
        }

        public void SortConstraintsHorizontalRoot(UpdateJointConnectionType Type)
        {
            if (_RootPointTbl == null || _RootPointTbl.Length < 2)
            {
                UpdateJointConnection();
                return;
            }
            switch (Type)
            {
            case UpdateJointConnectionType.Default:
                {
                }
                break;
            case UpdateJointConnectionType.SortNearPointXYZ:
                {
                    var SourcePoints = new List<SPCRJointDynamicsPoint>();
                    var EdgeA = _RootPointTbl[0];
                    for (int i = 1; i < _RootPointTbl.Length; ++i)
                    {
                        SourcePoints.Add(_RootPointTbl[i]);
                    }
                    var SortedPoints = new List<SPCRJointDynamicsPoint>();
                    SortedPoints.Add(EdgeA);
                    while (SourcePoints.Count > 0)
                    {
                        SortedPoints.Add(GetNearestPoint(
                            SortedPoints[SortedPoints.Count - 1].transform.position,
                            ref SourcePoints,
                            false));
                    }
                    _RootPointTbl = SortedPoints.ToArray();
                }
                break;
            case UpdateJointConnectionType.SortNearPointXZ:
                {
                    var SourcePoints = new List<SPCRJointDynamicsPoint>();
                    var EdgeA = _RootPointTbl[0];
                    for (int i = 1; i < _RootPointTbl.Length; ++i)
                    {
                        SourcePoints.Add(_RootPointTbl[i]);
                    }
                    var SortedPoints = new List<SPCRJointDynamicsPoint>();
                    SortedPoints.Add(EdgeA);
                    while (SourcePoints.Count > 0)
                    {
                        SortedPoints.Add(GetNearestPoint(
                            SortedPoints[SortedPoints.Count - 1].transform.position,
                            ref SourcePoints,
                            true));
                    }
                    _RootPointTbl = SortedPoints.ToArray();
                }
                break;
            case UpdateJointConnectionType.SortNearPointXYZ_FixedBeginEnd:
                {
                    var SourcePoints = new List<SPCRJointDynamicsPoint>();
                    var EdgeA = _RootPointTbl[0];
                    var EdgeB = _RootPointTbl[_RootPointTbl.Length - 1];
                    for (int i = 1; i < _RootPointTbl.Length - 1; ++i)
                    {
                        SourcePoints.Add(_RootPointTbl[i]);
                    }
                    var SortedPoints = new List<SPCRJointDynamicsPoint>();
                    SortedPoints.Add(EdgeA);
                    while (SourcePoints.Count > 0)
                    {
                        SortedPoints.Add(GetNearestPoint(
                            SortedPoints[SortedPoints.Count - 1].transform.position,
                            ref SourcePoints,
                            false));
                    }
                    SortedPoints.Add(EdgeB);
                    _RootPointTbl = SortedPoints.ToArray();
                }
                break;
            case UpdateJointConnectionType.SortNearPointXZ_FixedBeginEnd:
                {
                    var SourcePoints = new List<SPCRJointDynamicsPoint>();
                    var EdgeA = _RootPointTbl[0];
                    var EdgeB = _RootPointTbl[_RootPointTbl.Length - 1];
                    for (int i = 1; i < _RootPointTbl.Length - 1; ++i)
                    {
                        SourcePoints.Add(_RootPointTbl[i]);
                    }
                    var SortedPoints = new List<SPCRJointDynamicsPoint>();
                    SortedPoints.Add(EdgeA);
                    while (SourcePoints.Count > 0)
                    {
                        SortedPoints.Add(GetNearestPoint(
                            SortedPoints[SortedPoints.Count - 1].transform.position,
                            ref SourcePoints,
                            true));
                    }
                    SortedPoints.Add(EdgeB);
                    _RootPointTbl = SortedPoints.ToArray();
                }
                break;
            }

            UpdateJointConnection();
        }

        public void ImmediateParameterReflection()
        {
            if (!HasValidPoints()) return;
            if (_RuntimeActive)
            {
                ActivateRuntime();
            }
            else
            {
                UninitializeAll();
                InitializeAll();
            }
        }

        public void ResetPhysics(float Delay, bool RebuildParameter = false)
        {
            if (!isActiveAndEnabled) return;
            if (_IsCancelResetPhysics) return;

            if (RebuildParameter)
            {
                ImmediateParameterReflection();
            }

            if (Delay <= 0.0f)
            {
                _DelayTime = 0.0f;
                if (_Job.IsInitialized && _RootTransform != null)
                {
                    CreationConstraintTable();
                    _Job.Reset(_ConstraintTable, _RootTransform.localToWorldMatrix);
                }
            }
            else
            {
                _DelayTime = Delay;
            }
        }

        public void FadeIn(float fadeSec)
        {
            if (!isActiveAndEnabled) return;

            if (fadeSec <= 0.0f)
            {
                _eFade = eFade.None;
                _FadeSec = 0.0f;
                _FadeSecLength = 0.0f;
                _FadeBlendRatio = 0.0f;
            }
            else
            {
                _eFade = eFade.In;
                _FadeSec = fadeSec * (1.0f - _FadeBlendRatio);
                _FadeSecLength = fadeSec;
            }
        }

        public void FadeOut(float fadeSec)
        {
            if (!isActiveAndEnabled) return;

            if (fadeSec <= 0.0f)
            {
                _eFade = eFade.None;
                _FadeSec = 0.0f;
                _FadeSecLength = 0.0f;
                _FadeBlendRatio = 1.0f;
            }
            else
            {
                _eFade = eFade.Out;
                _FadeSec = fadeSec * _FadeBlendRatio;
                _FadeSecLength = fadeSec;
            }
        }

        SPCRJointDynamicsPoint GetSPCRJointDynamicsPoint(GameObject o)
        {
            var Point = o.transform.GetComponent<SPCRJointDynamicsPoint>();
            if (Point == null) return null;
            if (Point.DisableMark) return null;

            return Point;
        }

        SPCRJointDynamicsPoint GetSPCRJointDynamicsPoint(Transform o)
        {
            return GetSPCRJointDynamicsPoint(o.gameObject);
        }

        public SPCRJointDynamicsPoint GetChildJointDynamicsPoint(SPCRJointDynamicsPoint Parent)
        {
            if (Parent != null)
            {
                var children = new List<SPCRJointDynamicsPoint>(4);
                CollectChildPoints(Parent.transform, children);
                if (children.Count > 0) return children[0];
            }
            return null;
        }

        void CreationConstraintHorizontal(
            SPCRJointDynamicsPoint PointA,
            SPCRJointDynamicsPoint PointB,
            ref List<SPCRJointDynamicsConstraint> ConstraintList)
        {
            if ((PointA == null) || (PointB == null)) return;
            if (PointA == PointB) return;

            var childPointA = GetChildJointDynamicsPoint(PointA);
            var childPointB = GetChildJointDynamicsPoint(PointB);

            if ((childPointA != null) && (childPointB != null))
            {
                ConstraintList.Add(new SPCRJointDynamicsConstraint(
                    ConstraintType.Structural_Horizontal,
                    childPointA,
                    childPointB));

                CreationConstraintHorizontal(childPointA, childPointB, ref ConstraintList);
            }
            else if ((childPointA != null) && (childPointB == null))
            {
                ConstraintList.Add(new SPCRJointDynamicsConstraint(
                    ConstraintType.Structural_Horizontal,
                    childPointA,
                    PointB));
            }
            else if ((childPointA == null) && (childPointB != null))
            {
                ConstraintList.Add(new SPCRJointDynamicsConstraint(
                    ConstraintType.Structural_Horizontal,
                    PointA,
                    childPointB));
            }
        }

        void CreationConstraintShear(
            SPCRJointDynamicsPoint PointA,
            SPCRJointDynamicsPoint PointB,
            ref List<SPCRJointDynamicsConstraint> ConstraintList)
        {
            if ((PointA == null) || (PointB == null)) return;
            if (PointA == PointB) return;

            var childPointA = GetChildJointDynamicsPoint(PointA);
            var childPointB = GetChildJointDynamicsPoint(PointB);
            var childPointA2 = GetChildJointDynamicsPoint(childPointA);
            var childPointB2 = GetChildJointDynamicsPoint(childPointB);
            var childPointA3 = GetChildJointDynamicsPoint(childPointA2);
            var childPointB3 = GetChildJointDynamicsPoint(childPointB2);

            if (childPointA != null)
            {
                ConstraintList.Add(new SPCRJointDynamicsConstraint(
                    ConstraintType.Shear,
                    childPointA,
                    PointB));
            }
            else if (childPointA2 != null)
            {
                ConstraintList.Add(new SPCRJointDynamicsConstraint(
                    ConstraintType.Shear,
                    childPointA2,
                    PointB));
            }
            else if (childPointA3 != null)
            {
                ConstraintList.Add(new SPCRJointDynamicsConstraint(
                    ConstraintType.Shear,
                    childPointA3,
                    PointB));
            }

            if (childPointB != null)
            {
                ConstraintList.Add(new SPCRJointDynamicsConstraint(
                    ConstraintType.Shear,
                    PointA,
                    childPointB));
            }
            else if (childPointB2 != null)
            {
                ConstraintList.Add(new SPCRJointDynamicsConstraint(
                    ConstraintType.Shear,
                    PointA,
                    childPointB2));
            }
            else if (childPointB3 != null)
            {
                ConstraintList.Add(new SPCRJointDynamicsConstraint(
                    ConstraintType.Shear,
                    PointA,
                    childPointB3));
            }
            CreationConstraintShear(childPointA, childPointB, ref ConstraintList);
        }

        void CreationConstraintBendingVertical(
            SPCRJointDynamicsPoint Point,
            ref List<SPCRJointDynamicsConstraint> ConstraintList)
        {
            // Go through CollectChildPoints so m_notRolls pass-through bones do not break the vertical bending chain.
            var childrenA = new List<SPCRJointDynamicsPoint>(4);
            CollectChildPoints(Point.transform, childrenA);
            if (childrenA.Count != 1) return;
            var childPointA = childrenA[0];

            var childrenB = new List<SPCRJointDynamicsPoint>(4);
            CollectChildPoints(childPointA.transform, childrenB);
            if (childrenB.Count != 1) return;
            var childPointB = childrenB[0];

            ConstraintList.Add(new SPCRJointDynamicsConstraint(
                ConstraintType.Bending_Vertical,
                Point,
                childPointB));

            CreationConstraintBendingVertical(childPointA, ref ConstraintList);
        }

        void CreationConstraintBendingHorizontal(
            SPCRJointDynamicsPoint PointA,
            SPCRJointDynamicsPoint PointB,
            ref List<SPCRJointDynamicsConstraint> ConstraintList)
        {
            if ((PointA == null) || (PointB == null)) return;
            if (PointA == PointB) return;

            var childPointA = GetChildJointDynamicsPoint(PointA);
            var childPointB = GetChildJointDynamicsPoint(PointB);

            if ((childPointA != null) && (childPointB != null))
            {
                ConstraintList.Add(new SPCRJointDynamicsConstraint(
                    ConstraintType.Bending_Horizontal,
                    childPointA,
                    childPointB));

                CreationConstraintBendingHorizontal(childPointA, childPointB, ref ConstraintList);
            }
            else if ((childPointA != null) && (childPointB == null))
            {
                ConstraintList.Add(new SPCRJointDynamicsConstraint(
                    ConstraintType.Bending_Horizontal,
                    childPointA,
                    PointB));
            }
            else if ((childPointA == null) && (childPointB != null))
            {
                ConstraintList.Add(new SPCRJointDynamicsConstraint(
                    ConstraintType.Bending_Horizontal,
                    PointA,
                    childPointB));
            }
        }

        bool FindSameIndexInList(List<SPCRJointDynamicsJob.Constraint> list, SPCRJointDynamicsJob.Constraint constraint)
        {
            for (int i = 0; i < list.Count; ++i)
            {
                if (list[i].IndexA == constraint.IndexA) return true;
                if (list[i].IndexA == constraint.IndexB) return true;
                if (list[i].IndexB == constraint.IndexA) return true;
                if (list[i].IndexB == constraint.IndexB) return true;
            }
            return false;
        }

        void PushConstraintTable(List<List<SPCRJointDynamicsJob.Constraint>> ListTable, SPCRJointDynamicsJob.Constraint constraint)
        {
            for (int i = 0; i < ListTable.Count; ++i)
            {
                var table = ListTable[i];
                if (!FindSameIndexInList(table, constraint))
                {
                    table.Add(constraint);
                    return;
                }
            }

            {
                var list = new List<SPCRJointDynamicsJob.Constraint>();
                list.Add(constraint);
                ListTable.Add(list);
            }
        }

        void CreationConstraintTable()
        {
            var ConstraintTable = new List<List<SPCRJointDynamicsJob.Constraint>>();

            if (_IsComputeBendingHorizontal)
            {
                foreach (var src in _ConstraintsBendingHorizontal)
                {
                    PushConstraintTable(ConstraintTable, new SPCRJointDynamicsJob.Constraint()
                    {
                        Type = src._Type,
                        IndexA = src._PointA._Index,
                        IndexB = src._PointB._Index,
                        Length = src._Length,
                        IsCollision = 0,
                    });
                }
            }
            if (_IsComputeBendingVertical)
            {
                foreach (var src in _ConstraintsBendingVertical)
                {
                    PushConstraintTable(ConstraintTable, new SPCRJointDynamicsJob.Constraint()
                    {
                        Type = src._Type,
                        IndexA = src._PointA._Index,
                        IndexB = src._PointB._Index,
                        Length = src._Length,
                        IsCollision = 0,
                    });
                }
            }
            if (_IsComputeShear)
            {
                var IsCollide = _IsEnableSurfaceCollision || _IsCollideShear;
                foreach (var src in _ConstraintsShear)
                {
                    PushConstraintTable(ConstraintTable, new SPCRJointDynamicsJob.Constraint()
                    {
                        Type = src._Type,
                        IndexA = src._PointA._Index,
                        IndexB = src._PointB._Index,
                        Length = src._Length,
                        IsCollision = (!(src._PointA._IsFixed && src._PointB._IsFixed) && IsCollide) ? 1 : 0,
                    });
                }
            }
            if (_IsComputeStructuralHorizontal)
            {
                var IsCollide = _IsEnableSurfaceCollision || _IsCollideStructuralHorizontal;
                foreach (var src in _ConstraintsStructuralHorizontal)
                {
                    PushConstraintTable(ConstraintTable, new SPCRJointDynamicsJob.Constraint()
                    {
                        Type = src._Type,
                        IndexA = src._PointA._Index,
                        IndexB = src._PointB._Index,
                        Length = src._Length,
                        IsCollision = (!(src._PointA._IsFixed && src._PointB._IsFixed) && IsCollide) ? 1 : 0,
                    });
                }
            }
            if (_IsComputeStructuralVertical)
            {
                var IsCollide = _IsEnableSurfaceCollision || _IsCollideStructuralVertical;
                foreach (var src in _ConstraintsStructuralVertical)
                {
                    PushConstraintTable(ConstraintTable, new SPCRJointDynamicsJob.Constraint()
                    {
                        Type = src._Type,
                        IndexA = src._PointA._Index,
                        IndexB = src._PointB._Index,
                        Length = src._Length,
                        IsCollision = (!(src._PointA._IsFixed && src._PointB._IsFixed) && IsCollide) ? 1 : 0,
                    });
                }
            }

            _ConstraintTable = new SPCRJointDynamicsJob.Constraint[ConstraintTable.Count][];
            for (int i = 0; i < ConstraintTable.Count; ++i)
            {
                _ConstraintTable[i] = ConstraintTable[i].ToArray();
            }
        }

        void CreateSurfaceFace(SPCRJointDynamicsPoint PointA, SPCRJointDynamicsPoint PointB, ref List<SPCRJointDynamicsSurfaceFace> faceList)
        {
            if (PointA == null || PointB == null) return;
            if (PointA == PointB) return;

            var childPointA = GetChildJointDynamicsPoint(PointA);
            var childPointB = GetChildJointDynamicsPoint(PointB);

            if (childPointA != null && childPointB != null)
            {
                if (PointA._UseForSurfaceCollision && PointB._UseForSurfaceCollision && childPointA._UseForSurfaceCollision && childPointB._UseForSurfaceCollision)
                {
                    faceList.Add(new SPCRJointDynamicsSurfaceFace { PointA = PointA, PointB = PointB, PointC = childPointB, PointD = childPointA });
                }
                CreateSurfaceFace(childPointA, childPointB, ref faceList);
            }
        }

        void OnDrawGizms_Constraint(SPCRJointDynamicsConstraint[] constraints)
        {
            if (Application.isPlaying)
            {
                for (int i = 0; i < constraints.Length; i++)
                {
                    var constraint = constraints[i];
                    var pointA = constraint._PointA.transform.position;
                    var pointB = constraint._PointB.transform.position;
                    Gizmos.DrawLine(pointA, pointB);
                }
            }
            else
            {
                for (int i = 0; i < constraints.Length; i++)
                {
                    var constraint = constraints[i];
                    var pointA = constraint._PointA.transform.position;
                    var pointB = constraint._PointB.transform.position;
                    Gizmos.DrawLine(pointA, pointB);
                }
            }
        }

        void OnDrawGizmo_SurfaceFaces()
        {
            for (int i = 0; i < SurfaceFacePoints.Length; i++)
            {
                var clothPattern = SurfaceFacePoints[i];
                DebugDrawTriangle(clothPattern.PointA.transform.position, clothPattern.PointB.transform.position, clothPattern.PointC.transform.position);
                DebugDrawTriangle(clothPattern.PointC.transform.position, clothPattern.PointD.transform.position, clothPattern.PointA.transform.position);
            }
        }

        void DebugDrawTriangle(Vector3 v1, Vector3 v2, Vector3 v3)
        {
            Gizmos.DrawLine(v1, v2);
            Gizmos.DrawLine(v2, v3);
            Gizmos.DrawLine(v3, v1);
            Vector3 center = FindCenterOfTheTriangle(v1, v2, v3);
            Vector3 normal = Vector3.Cross(v2 - v1, v3 - v1).normalized;
            Gizmos.DrawLine(center, center + normal * _Debug_SurfaceNormalLength);
        }

        Vector3 FindCenterOfTheTriangle(Vector3 a, Vector3 b, Vector3 c)
        {
            return (a + b + c) * (1.0f / 3.0f);
        }

        SPCRJointDynamicsJob.AngleLimitConfig GetAnglesConfig()
        {
            if (!_UseLimitAngles)
                return new SPCRJointDynamicsJob.AngleLimitConfig { angleLimit = -1, limitFromRoot = _LimitFromRoot };
            return new SPCRJointDynamicsJob.AngleLimitConfig { angleLimit = _LimitAngle, limitFromRoot = _LimitFromRoot }; ;
        }

#if UNITY_EDITOR
        public void OnDrawGizmos()
        {
            if (!this.enabled)
            {
                return;
            }

            _Job.DrawGizmos_LateUpdatePoints();

            Gizmos.color = Color.magenta;
            _Job.DrawGizmos_Points(_IsDebugDrawPointGizmo);

            if (_IsDebugDraw_RuntimeColliderBounds && _ColliderTbl.Length > 0)
            {
                _Job.DrawGizmos_ColliderEx();
            }

            if (_IsDebugDraw_StructuralVertical)
            {
                Gizmos.color = new Color(0.8f, 0.4f, 0.4f);
                OnDrawGizms_Constraint(_ConstraintsStructuralVertical);
                _Job.DrawGizmos_Constraint(true, false, false, false, false);
            }
            if (_IsDebugDraw_StructuralHorizontal)
            {
                Gizmos.color = new Color(0.4f, 0.8f, 0.4f);
                OnDrawGizms_Constraint(_ConstraintsStructuralHorizontal);
                _Job.DrawGizmos_Constraint(false, true, false, false, false);
            }
            if (_IsDebugDraw_Shear)
            {
                Gizmos.color = new Color(0.4f, 0.4f, 0.8f);
                OnDrawGizms_Constraint(_ConstraintsShear);
                _Job.DrawGizmos_Constraint(false, false, true, false, false);
            }
            if (_IsDebugDraw_BendingVertical)
            {
                Gizmos.color = new Color(0.8f, 0.8f, 0.4f);
                OnDrawGizms_Constraint(_ConstraintsBendingVertical);
                _Job.DrawGizmos_Constraint(false, false, false, true, false);
            }
            if (_IsDebugDraw_BendingHorizontal)
            {
                Gizmos.color = new Color(0.4f, 0.8f, 0.8f);
                OnDrawGizms_Constraint(_ConstraintsBendingHorizontal);
                _Job.DrawGizmos_Constraint(false, false, false, false, true);
            }

            if (_IsDebugDraw_SurfaceFace && _IsEnableSurfaceCollision)
            {
                Gizmos.color = Color.red;
                OnDrawGizmo_SurfaceFaces();
                OnDrawGizms_Constraint(_ConstraintsStructuralVertical);
                OnDrawGizms_Constraint(_ConstraintsStructuralHorizontal);
                OnDrawGizms_Constraint(_ConstraintsShear);
            }
        }
#endif//UNITY_EDITOR
    }
}
