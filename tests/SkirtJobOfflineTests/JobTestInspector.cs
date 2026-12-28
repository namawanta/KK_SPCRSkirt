using System;
using UnityEngine;

namespace SPCR
{
    public partial class SPCRJointDynamicsJob
    {
        internal struct PointSnapshot
        {
            public Vector3 Current;
            public Vector3 Previous;
            public Vector3 Output;
            public Vector3 TransformPos;
            public float Friction;
        }

        internal struct ColliderSnapshot
        {
            public Vector3 WorldBoundsMin;
            public Vector3 WorldBoundsMax;
            public int ActiveBroadphase;
            public int Enabled;
            public Vector3 PositionCurrent;
            public Vector3 DirectionCurrent;
        }

        internal struct PinSnapshot
        {
            public int Valid;
            public int Missed;
            public int Clamped;
            public int NormalCollider;
            public Vector3 Raw;
            public Vector3 Target;
            public Vector3 Normal;
            public float Weight;
        }

        internal struct ResidualSnapshot
        {
            public float Limit, Pin, Contact, Vertical;
            public int AngleHitCount, AngleFallbackCount;
            public float MaxAngleBefore, MaxAngleShift;
            public float VResAfterRelax, VResAfterRing, VResAfterAngle, VResAfterContact;
            public float MaxReconstructedSpeed;
        }

        internal struct FrameSnapshot
        {
            public PointSnapshot[] Points;
            public ColliderSnapshot[] Colliders;
            public PinSnapshot[] Pins;
            public ResidualSnapshot Residual;
            public int NanResetCount;
        }

        internal bool HasActiveCollidersCreated => _owned.ActiveColliders.IsCreated;
        internal int ActiveCollidersPhysicalLength => _owned.ActiveColliders.Length;
        internal int OwnedColliderCount => _owned.ColliderCount;
        internal float LastSettleTime => _lastSettleTime;
        internal int SettleCount => _settleCount;
        internal float FakeWaveCounter => _FakeWaveCounter;
        internal int PoseSnapBaselineCount => _snapBaseColliders.Length;
        internal bool HasPointsCreated => _owned.PointsRW.IsCreated;
        internal Vector3 PointGravity(int index) => _owned.PointsR[index].Gravity;
        internal float PointTension(int index) => _owned.PointsR[index].HorizontalTension;
        internal float PointCompression(int index) => _owned.PointsR[index].HorizontalCompression;

        internal void ResetOutputsToRest(Vector3[] rest)
        {
            for (int i = 0; i < _owned.PointCount; ++i)
            {
                var rw = _owned.PointsRW[i];
                rw.Position_ToTransform = rest[i];
                _owned.PointsRW[i] = rw;
                _owned.PointsP2T[i] = rest[i];
            }
        }

        // Forces the simulated output of a point onto its parent so the next apply pass takes the degenerate branch.
        internal void CollapseOutputOntoParent(int index)
        {
            var parentPos = _owned.PointsP2T[_owned.PointsR[index].Parent];
            var rw = _owned.PointsRW[index];
            rw.Position_ToTransform = parentPos;
            _owned.PointsRW[index] = rw;
            _owned.PointsP2T[index] = parentPos;
        }

        internal void CaptureSnapshot(ref FrameSnapshot snap)
        {
            int pc = _owned.PointCount;
            if (snap.Points == null || snap.Points.Length != pc) snap.Points = new PointSnapshot[pc];
            for (int i = 0; i < pc; ++i)
            {
                var p = _owned.PointsRW[i];
                snap.Points[i] = new PointSnapshot
                {
                    Current = p.Position_Current,
                    Previous = p.Position_Previous,
                    Output = p.Position_ToTransform,
                    TransformPos = (_PointTransforms != null && i < _PointTransforms.Length && _PointTransforms[i] != null)
                        ? _PointTransforms[i].position
                        : Vector3.zero,
                    Friction = p.Friction
                };
            }

            int cc = _owned.ColliderCount;
            if (snap.Colliders == null || snap.Colliders.Length != cc) snap.Colliders = new ColliderSnapshot[cc];
            for (int i = 0; i < cc; ++i)
            {
                var c = _owned.CollidersRW[i];
                snap.Colliders[i] = new ColliderSnapshot
                {
                    WorldBoundsMin = c.WorldBoundsMin,
                    WorldBoundsMax = c.WorldBoundsMax,
                    ActiveBroadphase = c.ActiveBroadphase,
                    Enabled = c.Enabled,
                    PositionCurrent = c.Position_Current,
                    DirectionCurrent = c.Direction_Current
                };
            }

            if (snap.Pins == null || snap.Pins.Length != MaxGrabPins) snap.Pins = new PinSnapshot[MaxGrabPins];
            for (int s = 0; s < MaxGrabPins; ++s)
            {
                var pin = _owned.Pins[s];
                snap.Pins[s] = new PinSnapshot
                {
                    Valid = pin.Valid,
                    Missed = pin.Missed,
                    Clamped = pin.Clamped,
                    NormalCollider = pin.NormalCollider,
                    Raw = pin.Raw,
                    Target = pin.Target,
                    Normal = pin.Normal,
                    Weight = pin.Weight
                };
            }

            var r = _owned.Residuals.IsCreated ? _owned.Residuals[0] : default(Residual);
            snap.Residual = new ResidualSnapshot
            {
                Limit = r.Limit,
                Pin = r.Pin,
                Contact = r.Contact,
                Vertical = r.Vertical,
                AngleHitCount = r.AngleHitCount,
                AngleFallbackCount = r.AngleFallbackCount,
                MaxAngleBefore = r.MaxAngleBefore,
                MaxAngleShift = r.MaxAngleShift,
                VResAfterRelax = r.VResAfterRelax,
                VResAfterRing = r.VResAfterRing,
                VResAfterAngle = r.VResAfterAngle,
                VResAfterContact = r.VResAfterContact,
                MaxReconstructedSpeed = r.MaxReconstructedSpeed
            };
            snap.NanResetCount = _owned.NanResetCounter.IsCreated ? _owned.NanResetCounter[0] : 0;
        }
    }
}
