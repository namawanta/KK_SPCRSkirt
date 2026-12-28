using System;
using System.Collections.Generic;
using SPCRSkirt.Core;
using SPCRSkirt.Deform;
using UnityEngine;

// Recording Unity boundary for the linked production Lease, Cleaner and snapshot reader.
namespace UnityEngine
{
    public class Object
    {
        public int DestroyCount;
        private string _name = "original";
        public int NameReads;
        public string name { get { NameReads++; return _name; } set { _name = value; } }
        public static Mesh Instantiate(Mesh mesh) { return mesh.Copy(); }
        public static void Destroy(Object obj) { obj.DestroyCount++; }
        private static int _nextInstanceId;
        private readonly int _instanceId = ++_nextInstanceId;
        public int GetInstanceID() { return _instanceId; }
        public static bool operator ==(Object a, Object b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (ReferenceEquals(a, null)) return b.DestroyCount > 0;
            if (ReferenceEquals(b, null)) return a.DestroyCount > 0;
            return false;
        }
        public static bool operator !=(Object a, Object b) { return !(a == b); }
        public override bool Equals(object other) { return ReferenceEquals(this, other); }
        public override int GetHashCode() { return base.GetHashCode(); }
    }

    public enum HideFlags { DontSave }
    public partial struct Vector3
    {
        public float x, y, z;
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
    }
    public class Transform : Object
    {
        public Vector3 position;
        public Matrix4x4 localToWorldMatrix = new Matrix4x4 { Value = 1 };
        public Transform parent;
    }
    public class GameObject : Object
    {
        public bool activeInHierarchy = true;
        public Transform transform = new Transform();
    }
    public struct BoneWeight
    {
        public int boneIndex0, boneIndex1, boneIndex2, boneIndex3;
        public float weight0, weight1, weight2, weight3;
    }
    public partial class Mesh : Object
    {
        public bool isReadable = true;
        public HideFlags hideFlags;
        public int vertexCount = 3;
        public Vector3[] vertices = new[] { new Vector3(), new Vector3 { x = 1 }, new Vector3 { y = 1 } };
        public Vector3[] normals = new Vector3[3];
        public Vector4[] tangents = new Vector4[0];
        public int[] triangles = { 0, 1, 2 };
        public Matrix4x4[] bindposes = { new Matrix4x4 { Value = 1 }, new Matrix4x4 { Value = 1 } };
        public int blendShapeCount = 2;
        public bool ThrowOnWrite;
        public int Reads;
        public BoneWeight[] Raw = new BoneWeight[3];
        public BoneWeight[] boneWeights
        {
            get { Reads++; return (BoneWeight[])Raw.Clone(); }
            set { if (ThrowOnWrite) throw new InvalidOperationException(); Raw = value; }
        }

        public Mesh()
        {
            for (int i = 0; i < 3; i++)
                Raw[i] = new BoneWeight { boneIndex0 = 1, weight0 = .6f, weight1 = .4f };
        }

        public Mesh Copy()
        {
            var result = (Mesh)MemberwiseClone();
            result.Raw = (BoneWeight[])Raw.Clone();
            result.vertices = (Vector3[])vertices.Clone();
            result.normals = (Vector3[])normals.Clone();
            result.tangents = (Vector4[])tangents.Clone();
            return result;
        }
    }
    public class SkinnedMeshRenderer : Object
    {
        public bool enabled = true;
        public Bounds localBounds;
        public Transform transform => gameObject.transform;
        public bool TraceWeights = true;
        private Mesh _mesh = new Mesh();
        public bool ThrowOnRead, ThrowOnRestore;
        public readonly List<string> Trace = new List<string>();
        public readonly GameObject gameObject = new GameObject();
        public float[] Values = { 4, 8 };
        public Transform[] Binding = { new Transform(), new Transform() };
        public Transform[] bones
        {
            get { if (ThrowOnRead) throw new InvalidOperationException(); return (Transform[])Binding.Clone(); }
        }
        public Mesh sharedMesh
        {
            get { return _mesh; }
            set { _mesh = value; Trace.Add("assign"); Values = new float[value.blendShapeCount]; }
        }
        public float GetBlendShapeWeight(int index) { if (TraceWeights) Trace.Add("get" + index); return Values[index]; }
        public void SetBlendShapeWeight(int index, float value)
        {
            if (TraceWeights) Trace.Add("set" + index);
            if (ThrowOnRestore) throw new InvalidOperationException();
            Values[index] = value;
        }
    }
}

internal static partial class Program
{
    private static int _aeChecks;
    private static void Ae(string test, bool passed)
    {
        _aeChecks++;
        Check(test, passed, "recorded production path");
    }

    private static void AeReplica(string test, bool passed)
    {
        _aeChecks++;
        Check(test, passed, "recording harness (shared core + real deformer)");
    }

    private static void TestTrack1b2bAe()
    {
        _aeChecks = 0;
        TestOwnershipAe1();
        Console.WriteLine("ae1 checks=" + _aeChecks);
        _aeChecks = 0;
        TestValidationAe2();
        Console.WriteLine("ae2 checks=" + _aeChecks);
        _aeChecks = 0;
        TestDisplayAndResetAe3();
        Console.WriteLine("ae3 checks=" + _aeChecks);
        _aeChecks = 0;
        TestClusterBoundsD3Ae4();
        Console.WriteLine("ae4 checks=" + _aeChecks);
        _aeChecks = 0;
        TestLayer2FallbackAndOtherCharaAe5Part1();
        TestLayer2DiagnosticsAe5Part2();
        TestLayer2SkipUnusedSurfaceBuildAe5Part3();
        TestLayer2SurfaceCacheAndFourConfigAe5Part4();
        Console.WriteLine("ae5 checks=" + _aeChecks);
    }

    private static SkirtMeshCloneLease AttachAe(SkinnedMeshRenderer smr, Mesh original, int generation = 1)
    {
        SkirtMeshCloneLease attached = null;
        if (!SkirtMeshCloneLease.TrySource(smr, generation, out var current, out _, out _)) return null;
        SkirtMeshCloneLease.TryRegister(smr, generation, original, current == null ? original : current.Source,
            null, l => attached = l, out _);
        return attached;
    }

    private static bool CleanAe(SkinnedMeshRenderer smr, SkirtMeshWeightCleaner cleaner, int generation = 1)
    {
        var body = new GameObject();
        smr.Binding[0].parent = body.transform;
        var movable = smr.Binding[1];
        return cleaner.Apply(smr, cleaner, "test", 1, new HashSet<Transform> { movable },
            new Dictionary<Transform, int> { { movable, 3 } }, null, body, 1f, generation, out _);
    }

    private static Mesh PublishAe(SkirtMeshCloneLease l)
    {
        var d = l.Source.Copy();
        d.name += " [SPCRSurfaceDeform]";
        if (!l.PublishDeformer(d)) throw new InvalidOperationException("D publish");
        return d;
    }

    private static bool SwapTraceAe(SkinnedMeshRenderer smr)
    {
        bool ok = string.Join(",", smr.Trace.ToArray()) == "get0,get1,assign,set0,set1" &&
            smr.Values[0] == 4 && smr.Values[1] == 8;
        smr.Trace.Clear();
        return ok;
    }

    private static void TestOwnershipAe1()
    {
        foreach (string tag in new[] { "", "[SPCRWeightClean]", "[SPCRSurfaceDeform]" })
            foreach (string external in new[] { "[sOfT body follow]", "[C2 EXTERNAL]" })
                Ae("ae1-external-" + tag + external,
                    SkirtMeshOwnershipLogic.ClassifyMeshName(tag + external) == MeshOrigin.ExternalDeformer);

        var smr = new SkinnedMeshRenderer();
        var o = smr.sharedMesh;
        o.name = "[SPCRWeightClean]";
        Ae("ae1-orphan-Wc", AttachAe(smr, o) == null);
        o.name = "[SPCRSurfaceDeform]";
        Ae("ae1-orphan-D", AttachAe(smr, o) == null);
        o.name = "untagged";
        var cleaner = new SkirtMeshWeightCleaner();
        Ae("ae1-apply-O-Wc", CleanAe(smr, cleaner) && SwapTraceAe(smr));
        var wc = smr.sharedMesh;
        var lease = AttachAe(smr, o);
        Ae("ae1-live-Wc", lease.OriginalMesh == o && lease.Source == wc);
        var d = PublishAe(lease);
        Ae("ae1-ensure-Wc-D", SwapTraceAe(smr));
        Ae("ae1-same-no-assignment", lease.Swap(d) && smr.Trace.Count == 0);
        Ae("ae1-FK-restore", lease.Swap(wc) && SwapTraceAe(smr));
        Ae("ae1-FK-resume", lease.Swap(d) && SwapTraceAe(smr));
        lease.ReleaseDeformer(d);
        Ae("ae1-D-normal-dispose", d.DestroyCount == 1 && SwapTraceAe(smr));
        cleaner.Dispose();
        Ae("ae1-restore-Wc-O", SwapTraceAe(smr) && wc.DestroyCount == 1 && smr.sharedMesh == o);

        lease = AttachAe(smr, o);
        d = o.Copy();
        d.name = "[SPCRSurfaceDeform]";
        d.blendShapeCount = 1;
        Ae("ae1-min-count", lease.PublishDeformer(d) && smr.Values.Length == 1 && smr.Values[0] == 4);
        smr.Trace.Clear();
        Ae("ae1-unrelated-no-transfer", !lease.Swap(new Mesh()) && smr.Trace.Count == 0);
        lease.ReleaseDeformer(d);
        UnityEngine.Object.Destroy(smr);
        SkirtMeshCloneLease.PurgeRetiredClonesIfSafe();

        smr = new SkinnedMeshRenderer();
        o = smr.sharedMesh;
        lease = AttachAe(smr, o);
        d = PublishAe(lease);
        d.name += "[soft BODY]";
        Ae("ae1-rename-steady", lease.MatchesDisplay());
        Ae("ae1-rename-classification", !lease.Swap(d) && lease.Retired);
        d.name = "untagged";
        lease.ReleaseDeformer(d);
        Ae("ae1-retired-tag-gone", AttachAe(smr, d, 2) == null && d.DestroyCount == 0);
        UnityEngine.Object.Destroy(smr);
        SkirtMeshCloneLease.PurgeRetiredClonesIfSafe();

        smr = new SkinnedMeshRenderer();
        o = smr.sharedMesh;
        lease = AttachAe(smr, o);
        d = PublishAe(lease);
        var x = smr.sharedMesh = new Mesh();
        // Dispose before any Step, followed by a change of clothes on the same renderer.
        lease.ReleaseDeformer(d);
        Ae("ae1-X-before-Step", lease.Retired && lease.External == x && lease.Generation == 1);
        Ae("ae1-X-cleaner", !CleanAe(smr, cleaner) && x.Reads == 0);
        Ae("ae1-X-rebuild", AttachAe(smr, x) == null && AttachAe(smr, x, 2) == null);
        smr.sharedMesh = new Mesh();
        Ae("ae1-unproven", AttachAe(smr, smr.sharedMesh, 2) == null);
        smr.sharedMesh = o;
        var next = AttachAe(smr, o, 2);
        Ae("ae1-O-new-series", next != null && next.Serial != lease.Serial);
        next.ReleaseDeformer(null);
        foreach (string trigger in new[] { "OnOutfitWillChange", "OnDestroy", "scene-clear" })
            SkirtMeshCloneLease.PurgeRetiredClonesIfSafe(trigger);
        Ae("ae1-live-renderer", d.DestroyCount == 0);
        UnityEngine.Object.Destroy(smr);
        SkirtMeshCloneLease.PurgeRetiredClonesIfSafe();
        SkirtMeshCloneLease.PurgeRetiredClonesIfSafe();
        Ae("ae1-D-only-purge-once", d.DestroyCount == 1);
        smr = new SkinnedMeshRenderer { sharedMesh = x };
        lease = AttachAe(smr, x);
        Ae("ae1-no-independent-baseline", lease != null);
        lease.ReleaseDeformer(null);

        var active = new List<SkirtMeshCloneLease>();
        for (int i = 0; i < 63; i++)
        {
            var item = new SkinnedMeshRenderer();
            active.Add(AttachAe(item, item.sharedMesh));
        }
        smr = new SkinnedMeshRenderer();
        o = smr.sharedMesh;
        Ae("ae1-slot64", CleanAe(smr, cleaner));
        wc = smr.sharedMesh;
        lease = AttachAe(smr, o);
        d = PublishAe(lease);
        x = smr.sharedMesh = new Mesh();
        Ae("ae1-63-Wc-D-X", !lease.MatchesDisplay() && !lease.CheckOwnership() && lease.Retired);
        lease.ReleaseDeformer(d);
        cleaner.Dispose();
        var waiting = new SkinnedMeshRenderer();
        Ae("ae1-full-D-only", SkirtMeshCloneLease.Acquire(waiting, 1, waiting.sharedMesh, out var reason) == null &&
            reason == "retired-queue-full" && waiting.Trace.Count == 0);
        smr.sharedMesh = wc;
        Ae("ae1-retired-Wc", AttachAe(smr, wc) == null);
        smr.sharedMesh = o;
        SkirtMeshCloneLease.PurgeRetiredClonesIfSafe("OnDestroy");
        Ae("ae1-resident-hold", d.DestroyCount == 0 && wc.DestroyCount == 0);
        UnityEngine.Object.Destroy(smr);
        SkirtMeshCloneLease.PurgeRetiredClonesIfSafe();
        SkirtMeshCloneLease.PurgeRetiredClonesIfSafe();
        Ae("ae1-resident-release", d.DestroyCount == 1 && wc.DestroyCount == 1);
        var retry = AttachAe(waiting, waiting.sharedMesh);
        Ae("ae1-retry", retry != null);
        retry.ReleaseDeformer(null);
        foreach (var item in active) item.ReleaseDeformer(null);

        // The same renderer can lose Wc while no L2 deformer or manager is running.
        smr = new SkinnedMeshRenderer();
        o = smr.sharedMesh;
        CleanAe(smr, cleaner);
        wc = smr.sharedMesh;
        x = smr.sharedMesh = new Mesh();
        cleaner.Dispose();
        Ae("ae1-cleaner-alone-stolen", wc.DestroyCount == 0 && !CleanAe(smr, cleaner, 2) && x.Reads == 0);
        UnityEngine.Object.Destroy(smr);
        SkirtMeshCloneLease.PurgeRetiredClonesIfSafe();
        Ae("ae1-cleaner-alone-purge", wc.DestroyCount == 1);

        smr = new SkinnedMeshRenderer();
        o = smr.sharedMesh;
        CleanAe(smr, cleaner);
        wc = smr.sharedMesh;
        wc.name += " [C2 External]";
        Ae("ae1-rename-Wc-reapply", !CleanAe(smr, cleaner) && smr.sharedMesh == wc && wc.DestroyCount == 0);
        UnityEngine.Object.Destroy(smr);
        SkirtMeshCloneLease.PurgeRetiredClonesIfSafe();

        smr = new SkinnedMeshRenderer();
        o = smr.sharedMesh;
        lease = AttachAe(smr, o);
        o.name += " [SOFT BODY]";
        int names = o.NameReads;
        bool matched = true;
        for (int i = 0; i < 100; i++) matched &= lease.MatchesDisplay();
        Ae("ae1-no-steady-name-reads", matched && names == o.NameReads);
        Ae("ae1-rename-O-register", !SkirtMeshCloneLease.TrySource(smr, 1, out _, out _, out _) && lease.Retired);
        lease.ReleaseDeformer(null);
        UnityEngine.Object.Destroy(smr);
        SkirtMeshCloneLease.PurgeRetiredClonesIfSafe();

        smr = new SkinnedMeshRenderer();
        o = smr.sharedMesh;
        CleanAe(smr, cleaner);
        wc = smr.sharedMesh;
        lease = AttachAe(smr, o);
        d = PublishAe(lease);
        SkirtMeshCloneLease transferred = null;
        bool success = SkirtMeshCloneLease.TryRegister(smr, 1, o, wc,
            () => { lease.ReleaseDeformer(d); return !lease.Retired; }, l => transferred = l, out _);
        Ae("ae1-transfer-existing-Wc", success && transferred == lease && lease.DeformerRefCount == 1 &&
            d.DestroyCount == 1 && smr.sharedMesh == wc && wc.DestroyCount == 0);
        cleaner.Dispose();
        Ae("ae1-last-dependency", wc.DestroyCount == 0 && lease.IsActive);
        transferred.ReleaseDeformer(null);
        Ae("ae1-last-dependency-released", wc.DestroyCount == 1 && !lease.IsActive);

        for (int phase = 0; phase < 3; phase++)
        {
            smr = new SkinnedMeshRenderer();
            o = smr.sharedMesh;
            lease = AttachAe(smr, o);
            d = PublishAe(lease);
            if (phase == 0) o.Raw[2].weight0 = float.NaN;
            smr.ThrowOnRestore = phase == 1;
            int released = 0, registered = 0;
            SkirtMeshCloneLease.TrySource(smr, 1, out var prior, out var original, out _);
            var candidate = SkirtSmrSnapshot.ReadLayer2(smr, original, prior.Source, out _);
            if (candidate != null)
            {
                try
                {
                    SkirtMeshCloneLease.TryRegister(smr, 1, original, candidate.Mesh,
                        () => { released++; prior.ReleaseDeformer(d); return !prior.Retired; },
                        l => { registered++; throw new InvalidOperationException(); }, out _);
                }
                catch (InvalidOperationException) { }
            }
            Ae("ae1-priority-phase-" + phase, phase == 0
                ? released == 0 && prior.IsActive && smr.sharedMesh == d
                : phase == 1 ? released == 1 && registered == 0 && prior.Retired && d.DestroyCount == 0
                : released == 1 && registered == 1 && !prior.IsActive && d.DestroyCount == 1 && smr.sharedMesh == o);
            if (phase == 0) lease.ReleaseDeformer(d);
            UnityEngine.Object.Destroy(smr);
            SkirtMeshCloneLease.PurgeRetiredClonesIfSafe();
        }
    }

    private static SkirtSmrSnapshot ReadAe(SkinnedMeshRenderer smr)
    {
        return SkirtSmrSnapshot.ReadLayer2(smr, smr.sharedMesh, smr.sharedMesh, out _);
    }

    private static void TestValidationAe2()
    {
        var smr = new SkinnedMeshRenderer();
        var mesh = smr.sharedMesh;
        var valid = mesh.Raw[2];
        foreach (var invalid in new[] { float.PositiveInfinity, float.NaN, float.NegativeInfinity, -.1f })
        {
            mesh.Raw[2].weight1 = invalid;
            Ae("ae2-late-weight-" + invalid, ReadAe(smr) == null);
        }
        mesh.Raw[2] = valid;
        mesh.Raw[2].boneIndex1 = 2;
        Ae("ae2-invalid-positive-index", ReadAe(smr) == null);
        mesh.Raw[2] = new BoneWeight { weight0 = 1e-6f };
        Ae("ae2-tiny", ReadAe(smr) == null);
        mesh.Raw[2] = new BoneWeight { weight0 = float.MaxValue, weight1 = float.MaxValue, boneIndex1 = 1 };
        var normalized = ReadAe(smr).Weights[2];
        Ae("ae2-double", normalized.weight0 == .5f && normalized.weight1 == .5f);

        smr.Binding[0].localToWorldMatrix.Value = float.PositiveInfinity;
        Ae("ae2-used-matrix", ReadAe(smr) == null);
        for (int i = 0; i < mesh.Raw.Length; i++)
            mesh.Raw[i] = new BoneWeight { boneIndex0 = -1, boneIndex1 = 99, boneIndex2 = 0, boneIndex3 = 1, weight3 = 3 };
        var snapshot = ReadAe(smr);
        var w = snapshot.Weights[0];
        Ae("ae2-zero-slot-canonical", w.boneIndex0 == 1 && w.boneIndex1 == 1 && w.boneIndex2 == 1 &&
            w.boneIndex3 == 1 && w.weight0 == 1 && w.weight1 == 0 && w.weight2 == 0 && w.weight3 == 0);
        var matrices = new Mat3x4[2];
        matrices[0].M00 = float.PositiveInfinity;
        int[] used = { 1 };
        bool updated = Mat3x4.UpdateBoneMatrices(snapshot.Bones, snapshot.Bindposes, used, matrices);
        // Deliberately use unused bone zero even though canonical snapshots already replace it.
        var skin = Mat3x4.GetGroupSkinMatrix(matrices, 1, 1, 0, 0, .25f, .75f, 0, 0);
        Ae("ae2-unused-infinite", updated && !snapshot.Used[0] && skin.M00 == 1);
        smr.Binding[1].localToWorldMatrix.Value = float.NaN;
        Ae("ae2-runtime-nonfinite", !Mat3x4.UpdateBoneMatrices(snapshot.Bones, snapshot.Bindposes, used, matrices));
        UnityEngine.Object.Destroy(smr.Binding[1]);
        Ae("ae2-runtime-null", !Mat3x4.UpdateBoneMatrices(snapshot.Bones, snapshot.Bindposes, used, matrices) &&
            ReadAe(smr) == null && !SkirtSmrSnapshot.TryReadDepth(smr, out _, out _));
        smr.Binding = new[] { new Transform() };
        Ae("ae2-resync-length", !Mat3x4.UpdateBoneMatrices(smr.bones, snapshot.Bindposes, used, matrices) &&
            ReadAe(smr) == null);
        smr = new SkinnedMeshRenderer();
        mesh = smr.sharedMesh;
        mesh.triangles = new[] { 0, 1, 2, 0, 1, 3 };
        Ae("ae2-last-triangle", ReadAe(smr) == null);
        mesh.triangles = new int[0];
        Ae("ae2-empty-triangles", ReadAe(smr) == null);
        mesh.triangles = new[] { 0, 1, 2 };
        mesh.normals[2].y = float.NaN;
        Ae("ae2-normals", ReadAe(smr) == null);
        mesh.normals[2].y = 0;
        mesh.vertices[0].x = float.PositiveInfinity;
        Ae("ae2-vertices", ReadAe(smr) == null);

        var good = new SkinnedMeshRenderer();
        var bad = new SkinnedMeshRenderer { Binding = good.Binding };
        var throws = new SkinnedMeshRenderer { ThrowOnRead = true };
        bad.sharedMesh.bindposes[0].Value = 100;
        bad.sharedMesh.bindposes[1].Value = float.NaN;
        bad.sharedMesh.Raw[2].weight0 = float.PositiveInfinity;
        var unreadable = new SkinnedMeshRenderer();
        unreadable.sharedMesh.isReadable = false;
        Ae("ae2-unreadable-alone", SkirtSmrSnapshot.TryReadDepth(unreadable, out var fallback, out var noWeights)
            && fallback.Length == 2 && noWeights == null && unreadable.sharedMesh.Reads == 0 && ReadAe(unreadable) == null);
        foreach (bool detached in new[] { false, true })
        foreach (bool reverse in new[] { false, true })
        {
            var poses = new Dictionary<Transform, Matrix4x4>();
            int readable = 0, bound = 0;
            var order = reverse ? new[] { throws, good, unreadable, bad } : new[] { throws, bad, unreadable, good };
            foreach (var item in order)
            {
                SkirtSmrSnapshot.CollectPose(item, poses);
                if (!SkirtSmrSnapshot.TryReadDepth(item, out var bones, out var weights)) continue;
                if (weights == null) bound += bones.Length;
                else readable++;
            }
            if (detached)
            {
                var previous = good.Binding;
                good.Binding = new[] { new Transform(), new Transform() };
                SkirtSmrSnapshot.CollectPose(good, poses);
                Ae("ae2-detached-" + reverse, poses[previous[0]].Value == 1 && poses[good.Binding[0]].Value == 1);
                good.Binding = previous;
            }
            Ae("ae2-depth-mixed-" + detached + reverse,
                readable == 1 && bound == 2 && poses[good.Binding[0]].Value == 1);
        }
        bad.sharedMesh.bindposes = new[] { new Matrix4x4 { Value = 3 } };
        var partial = new Dictionary<Transform, Matrix4x4>();
        SkirtSmrSnapshot.CollectPose(bad, partial);
        Ae("ae2-no-pose-prefix", partial.Count == 0);
        Ae("ae2-depth-Inf", !SkirtSmrSnapshot.TryReadDepth(bad, out _, out _));

        var cleaner = new SkirtMeshWeightCleaner();
        smr = new SkinnedMeshRenderer();
        mesh = smr.sharedMesh;
        mesh.Raw[2] = default(BoneWeight);
        Ae("ae2-cleanup-A-modified-B-original", !CleanAe(smr, cleaner) && cleaner.LastModifiedCount > 0 &&
            cleaner.LastSkippedReason == "zero-or-tiny-weight-sum" && smr.Trace.Count == 0);
        mesh.Raw[2] = valid;
        Ae("ae2-cleanup-retry", CleanAe(smr, cleaner));
        var wc = smr.sharedMesh;
        Ae("ae2-both-accepted", SkirtSmrSnapshot.ReadLayer2(smr, mesh, wc, out _) != null);
        wc.Raw[2].weight0 = -1;
        Ae("ae2-bad-Wc", SkirtSmrSnapshot.ReadLayer2(smr, mesh, wc, out _) == null);
        wc.Raw[2] = valid;
        mesh.Raw[2].boneIndex0 = 3;
        Ae("ae2-bad-O-hidden-by-Wc", SkirtSmrSnapshot.ReadLayer2(smr, mesh, wc, out _) == null);
        Ae("ae2-same-generation-recheck", !CleanAe(smr, cleaner) && smr.sharedMesh == mesh);
        mesh.Raw[2] = valid;
        Ae("ae2-cleanup-OFF", ReadAe(smr) != null);
        smr.Binding = new Transform[] { new Transform(), null };
        Ae("ae2-equal-length-rebind", ReadAe(smr) == null);

        var large = new SkinnedMeshRenderer();
        mesh = large.sharedMesh;
        mesh.vertexCount = 65536;
        mesh.vertices = new Vector3[mesh.vertexCount];
        mesh.normals = new Vector3[mesh.vertexCount];
        mesh.Raw = new BoneWeight[mesh.vertexCount];
        for (int v = 0; v < mesh.vertexCount; v++)
        {
            mesh.vertices[v].x = v * .001f;
            mesh.Raw[v] = valid;
        }
        Ae("ae2-L2-limit", ReadAe(large) == null && SkirtSmrSnapshot.TryReadDepth(large, out _, out _));
        Ae("ae2-cleanup-large", CleanAe(large, cleaner) && cleaner.L2Incompatible);
        cleaner.Dispose();

        // Failure injection at each Unity boundary. The final renderer must still publish and release.
        var failApply = new SkinnedMeshRenderer();
        failApply.sharedMesh.ThrowOnWrite = true;
        int errors = 0, applied = 0;
        foreach (var item in new[] { throws, failApply, good })
        {
            try { if (CleanAe(item, cleaner)) applied++; }
            catch (InvalidOperationException) { errors++; }
            finally { cleaner.Dispose(); }
        }
        Ae("ae2-isolate-read-apply", errors == 2 && applied == 1);
        var first = new SkinnedMeshRenderer();
        var second = new SkinnedMeshRenderer();
        var a = AttachAe(first, first.sharedMesh);
        var b = AttachAe(second, second.sharedMesh);
        var firstD = PublishAe(a);
        var secondD = PublishAe(b);
        first.ThrowOnRestore = true;
        foreach (var entry in new[] { a, b }) entry.ReleaseDeformer(entry.DeformClone);
        Ae("ae2-isolate-release", a.Retired && firstD.DestroyCount == 0 && secondD.DestroyCount == 1);
        UnityEngine.Object.Destroy(first);
        SkirtMeshCloneLease.PurgeRetiredClonesIfSafe();
        int registered = 0;
        first = new SkinnedMeshRenderer();
        foreach (var item in new[] { first, second })
        {
            try
            {
                var original = item.sharedMesh;
                SkirtMeshCloneLease.TryRegister(item, 1, original, original, null,
                    l => { if (item == first) throw new InvalidOperationException(); registered++; l.ReleaseDeformer(null); },
                    out _);
            }
            catch (InvalidOperationException) { }
        }
        var sb = new System.Text.StringBuilder();
        SkirtMeshCloneLease.AppendDiagnostics(sb);
        Ae("ae2-isolate-register-no-leak", registered == 1 && sb.ToString().Contains("slots=0/64"));
    }
}
