using System;
using System.Collections.Generic;
using SPCR;
using SPCRSkirt.Collider;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
using SPCRSkirt.Deform;
using UnityEngine;

// Only what CharacterColliderPool, ColliderBridge and SkirtSurfaceDeformManager touch.

namespace UnityEngine
{
    public enum HideFlags { DontSave }

    public class Object
    {
        public static void DontDestroyOnLoad(Object o) { }
        public static void Destroy(Object o) { }
        public static void DestroyImmediate(Object o) { }
        // Cached: the periodic Studio scan result is Unity's allocation, not part of the measured product path.
        public static T[] FindObjectsOfType<T>() { return Array.Empty<T>(); }
    }

    public class GameObject : Object
    {
        public string name;
        public HideFlags hideFlags;
        public bool activeInHierarchy = true;
        public readonly Transform transform;

        public GameObject(string name = "offline_test")
        {
            this.name = name;
            transform = new Transform { gameObject = this };
        }

        public T AddComponent<T>() where T : new()
        {
            var component = new T();
            var behaviour = component as MonoBehaviour;
            if (behaviour != null) behaviour.gameObject = this;
            return component;
        }
    }

    public class MonoBehaviour : Object
    {
        public GameObject gameObject;
        public Transform transform { get { return gameObject.transform; } }
        public bool isActiveAndEnabled = true;
        public T GetComponentInParent<T>() where T : class { return null; }
    }

    public class SkinnedMeshRenderer : Object { }

    public partial class Transform
    {
        public GameObject gameObject;
        public Vector3 lossyScale { get { return Vector3.one; } }
        public void SetParent(Transform parent, bool worldPositionStays) { }
        public void SetPositionAndRotation(Vector3 p, Quaternion r) { position = p; rotation = r; }
        public Vector3 TransformPoint(Vector3 p) { return position + rotation * p; }
    }
}

namespace Studio
{
    public sealed class Studio
    {
        public static readonly Studio Instance = new Studio();
        public readonly Dictionary<int, object> dicObjectCtrl = new Dictionary<int, object>();
        public static bool IsInstance() { return false; }
    }
}

public class DynamicBoneCollider : MonoBehaviour
{
    public enum Direction { X, Y, Z }
    public enum Bound { Outside, Inside }
    public Vector3 m_Center;
    public float m_Radius, m_Height;
    public Direction m_Direction;
    public Bound m_Bound;
}

public sealed class ChaControl : MonoBehaviour
{
    public bool visibleAll = true;
    public ChaControl() { gameObject = new GameObject("chara"); }
}

namespace SPCR
{
    internal static class SPCRJointDynamicsJob
    {
        internal const int SelfLeftHand = 1;
        internal const int SelfRightHand = 2;
    }

    public partial class SPCRJointDynamicsCollider
    {
        public float _Radius, _RadiusTailScale, _Height, _Friction;
    }

    public partial class SPCRJointDynamicsController
    {
        public struct RuntimeParams
        {
            public float Radius, Height, Friction, TailScale;
            public bool Inverse, Enabled;
            public SPCRJointDynamicsCollider.ColliderForce Force;
            public int SelfHand;
        }

        public float CurrentCollisionScale = 1f;
        public int SettleGeneration;
        public int UpdateCalls;
        // Mirrors the diagnostics-only clock handle; OpenCalls proves the manager never asks for it while OFF.
        internal SkirtLayerClock LayerClock;
        internal int InitializationGeneration = 1;
        internal int OpenCalls;
        // The always-on clock the manager reads. Tests publish into it directly; the real controller is pinned by source contracts.
        internal SkirtRuntimeClockSample RuntimeClockSample;
        internal int JobInitializationGeneration { get { return InitializationGeneration; } }
        internal int FitInitGeneration, FitGeneration, FitSyncCalls, FitSyncs;

        internal void SyncPoseSnapFitGeneration(int initGeneration, int fitGeneration)
        {
            FitSyncCalls++;
            if (FitInitGeneration == initGeneration && FitGeneration == fitGeneration) return;
            FitInitGeneration = initGeneration;
            FitGeneration = fitGeneration;
            FitSyncs++;
        }

        internal SkirtLayerClock OpenLayerClock(int session)
        {
            OpenCalls++;
            if (LayerClock == null || LayerClock.Session != session) return null;
            LayerClock.BeginL2(InitializationGeneration, Time.frameCount);
            return LayerClock;
        }
        public readonly RuntimeParams[] Runtime = new RuntimeParams[SkirtGroupLogic.BodyPartCount];

        public void UpdateColliderRuntimeParams(
            int index, float radius, float height, float friction, bool inverse,
            SPCRJointDynamicsCollider.ColliderForce force, bool enabled, float tailScale, int selfHand)
        {
            UpdateCalls++;
            Runtime[index] = new RuntimeParams
            {
                Radius = radius, Height = height, Friction = friction, TailScale = tailScale,
                Inverse = inverse, Enabled = enabled, Force = force, SelfHand = selfHand
            };
        }
    }
}

namespace SPCRSkirt.Collider
{
    // Body fitting needs a real body mesh; the pool only consumes these specs and resolved geometry.
    public static class BodyMeshColliderFitter
    {
        public enum ColliderCategory { Thigh, Butt, Waist, Floor, Other }

        public sealed class FittedColliderSpec
        {
            public BodyColliderPartMask Part;
            public string Name;
            public Transform HostBone;
            public bool MonitorPoseSnap;
            public int Index;
            public float Radius;
        }

        internal static float FitScale = 1f;
        internal static Vector3 Pose;
        /// <summary>Entry index at which the next geometry pass throws (-1 = never).</summary>
        internal static int ThrowAtIndex = -1;
        internal static int GeometryCalls;

        public static ColliderCategory GetCategory(BodyColliderPartMask part) { return ColliderCategory.Other; }

        public static List<FittedColliderSpec> FitFromBodyMesh(ChaControl cha, SPCRSkirtConfig config, out string summary)
        {
            summary = "offline";
            var specs = new List<FittedColliderSpec>();
            var parts = SkirtGroupLogic.CreateOrderedParts();
            for (int i = 0; i < parts.Length; i++)
            {
                specs.Add(new FittedColliderSpec
                {
                    Part = parts[i], Name = parts[i].ToString(), HostBone = new GameObject().transform,
                    Index = i, Radius = (0.04f + i * 0.001f) * FitScale
                });
            }
            return specs;
        }

        public static void ComputeFittedGeometry(
            FittedColliderSpec spec, CharacterColliderConfig config, out Vector3 center, out Quaternion rotation,
            out float worldRadius, out float tailScale, out float worldHeight)
        {
            if (spec.Index == ThrowAtIndex) throw new InvalidOperationException("offline geometry failure");
            GeometryCalls++;
            center = Pose + new Vector3(spec.Index * 0.01f, 0f, 0f);
            rotation = Quaternion.AngleAxis(spec.Index * 7f, Vector3.right);
            worldRadius = spec.Radius;
            tailScale = 0.8f;
            worldHeight = 0.16f;
        }
    }
}

namespace SPCRSkirt.Core
{
    internal static class SkirtPipelineDiagnostics
    {
        internal static bool Enabled;
        internal static int Session;
        internal static bool SkipUnusedSurfaceBuild;
        internal static bool ShareSurfaceColliderCache;
    }

    public class SpcrSkirtCharaController
    {
        internal static readonly List<SpcrSkirtCharaController> AllControllers = new List<SpcrSkirtCharaController>();
        public ChaControl ChaControl = new ChaControl();
        public CharacterColliderPool ColliderPool = new CharacterColliderPool();
        public SPCRSkirtConfig Config = new SPCRSkirtConfig { EnableSurfaceDeform = true };
        public bool IsConfigEnabled = true;
        public readonly List<SkirtSpcrInstance> Instances = new List<SkirtSpcrInstance>();
        public int ActiveInstanceCount { get { return Instances.Count; } }
    }

    /// <summary>
    /// Mirrors SkirtSpcrInstance.SyncColliders around the real bridge (the product type needs the
    /// whole runtime). Everything below SyncEveryFrame is product code.
    /// </summary>
    public class SkirtSpcrInstance
    {
        public readonly ColliderBridge Bridge = new ColliderBridge();
        public readonly SPCRJointDynamicsController Controller = new SPCRJointDynamicsController();
        public BodyColliderPartMask Mask = BodyColliderPartMask.FullBodyPreset;
        public bool GroupL2 = true;
        public bool Outer = true;
        public SkirtMeshDeformer Deformer;
        public SkirtSurfaceDeformManager.Registration Registration;
        public int ResyncCalls;
        public SPCRSkirtConfig LastSyncedConfig;
        public bool ThrowOnResync;

        public void SyncColliders(SPCRSkirtConfig config) { SyncColliders(config, true); }

        internal void SyncColliders(SPCRSkirtConfig config, bool recordCharaTiming)
        {
            if (!recordCharaTiming)
            {
                ResyncCalls++;
                if (ThrowOnResync) throw new InvalidOperationException("injected resync failure");
            }
            LastSyncedConfig = config;
            int session;
            long start;
            bool record = SkirtLayer2Diagnostics.BeginCharaColliderSyncTiming(
                recordCharaTiming, SkirtPipelineDiagnostics.Enabled, SkirtPipelineDiagnostics.Session,
                out session, out start);
            var timing = default(Layer2ColliderSyncTiming);
            int operational = Deformer != null && Deformer.Operational ? 1 : 0;
            var decision = SkirtLayer2Diagnostics.ResolveOuterPusher(
                config.EnableSurfaceDeform, GroupL2, Outer, true, operational);
            Bridge.SyncEveryFrame(
                Controller, config, Mask, decision.EffectiveLayer2Enabled, decision.EffectiveUseHandArmOuterPusher,
                SkirtLayer2Diagnostics.HasSurfaceColliderConsumer(decision), ref timing);
            SkirtLayer2Diagnostics.EndCharaColliderSyncTiming(record, session, start, ref timing);
        }
    }
}

namespace SPCRSkirt
{
    internal static class SpcrSkirtPlugin
    {
        internal sealed class Logger { public void LogWarning(object o) { } }
        internal static Logger Log = null;
    }
}

namespace SPCRSkirt.Deform
{
    public class SkirtMeshDeformer
    {
        public enum DeformState { Rest, Active, Settled, Suspended }
        public readonly SkinnedMeshRenderer Renderer = new SkinnedMeshRenderer();
        public bool Operational = true;
        public bool IsValid = true;
        public DeformState State = DeformState.Rest;
        public int ActiveVertexCount;
        public int StepCalls;
        public SurfaceColliderInfo[] SteppedColliders;
        public int SteppedCount, SteppedOuterCount;
        internal SkirtLayerClock LayerClock;
        /// <summary>False mirrors StepCore returning before the effective dt is applied (hidden, no target).</summary>
        internal bool AppliesDt = true;
        internal bool ReceivedL1Time, ReceivedReset;
        internal float ReceivedSeconds, ReceivedDelta;

        public void SetRegistered(bool registered) { }
        public bool IsOperationalFor(bool effectiveL2) { return effectiveL2 && Operational; }
        public void SuspendAndReleaseClone(string reason) { }

        public void Step(
            SurfaceColliderInfo[] colliders, int count, int outerCount,
            SPCRSkirtConfig config, float deltaTime, bool forceReset, bool hasL1Time, float l1Seconds)
        {
            StepCalls++;
            ReceivedL1Time = hasL1Time;
            ReceivedSeconds = l1Seconds;
            ReceivedDelta = deltaTime;
            ReceivedReset = forceReset;
            SteppedColliders = colliders;
            SteppedCount = count;
            SteppedOuterCount = outerCount;
            if (SkirtLayer2Diagnostics.Recorder.Enabled && AppliesDt)
                LayerClock?.NoteL2(hasL1Time ? l1Seconds : SkirtSurfaceSolver.ResolveEffectiveDt(Time.captureFramerate, deltaTime));
        }
    }
}
