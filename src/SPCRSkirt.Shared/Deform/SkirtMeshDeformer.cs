using System;
using System.Collections.Generic;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
using UnityEngine;

namespace SPCRSkirt.Deform
{
    public class SkirtMeshDeformer : IDisposable
    {
        public enum DeformState
        {
            Rest,
            Active,
            Settled,
            Suspended,
            Invalid
        }

        public struct GrabDeformInput
        {
            public int AnchorGroup;
            public int Generation;
            public bool Valid;
            public Vector3 BonePosition;
            public Vector3 TargetPosition;
            public float Weight;
            public float PinchSharpness;
        }

        private struct Mat3x4
        {
            public float M00, M01, M02, M03;
            public float M10, M11, M12, M13;
            public float M20, M21, M22, M23;

            public Mat3x4(Matrix4x4 m)
            {
                M00 = m.m00; M01 = m.m01; M02 = m.m02; M03 = m.m03;
                M10 = m.m10; M11 = m.m11; M12 = m.m12; M13 = m.m13;
                M20 = m.m20; M21 = m.m21; M22 = m.m22; M23 = m.m23;
            }

            public Vector3 MultiplyPoint(Vector3 p)
            {
                return new Vector3(
                    M00 * p.x + M01 * p.y + M02 * p.z + M03,
                    M10 * p.x + M11 * p.y + M12 * p.z + M13,
                    M20 * p.x + M21 * p.y + M22 * p.z + M23);
            }

            public Vec3f AxisX { get { return new Vec3f(M00, M10, M20); } }
            public Vec3f AxisY { get { return new Vec3f(M01, M11, M21); } }
            public Vec3f AxisZ { get { return new Vec3f(M02, M12, M22); } }

            public float MaxColumnLength
            {
                get
                {
                    float lx = M00 * M00 + M10 * M10 + M20 * M20;
                    float ly = M01 * M01 + M11 * M11 + M21 * M21;
                    float lz = M02 * M02 + M12 * M12 + M22 * M22;
                    float m = lx > ly ? lx : ly;
                    if (lz > m) m = lz;
                    return (float)Math.Sqrt(m);
                }
            }

            public bool StrictEquals(Mat3x4 o)
            {
                return M00 == o.M00 && M01 == o.M01 && M02 == o.M02 && M03 == o.M03
                    && M10 == o.M10 && M11 == o.M11 && M12 == o.M12 && M13 == o.M13
                    && M20 == o.M20 && M21 == o.M21 && M22 == o.M22 && M23 == o.M23;
            }
        }

        private const float WeldPositionEpsilonSq = 1e-10f;
        private const float NormalWeldCosThreshold = 0.8660254f;
        private const float SoftMaskLow = 0.05f;
        private const float SoftMaskHigh = 0.35f;
        private const float ContactThresholdSq = 9e-8f;
        private const float SettleSkipThreshold = 5e-5f;
        private const float ResidualZeroEpsilonSq = 1e-20f;
        private const float NormalCrossEpsilonSq = 1e-24f;
        private const float PositionQuantum = 1e-5f;
        private const int SmoothRingCount = 2;
        private const int MaxGrabInputs = SPCRSkirtConfig.MaxGrabSlots;
        private const float GrabWeightEpsilon = 0.001f;

        private SkinnedMeshRenderer _smr;
        private ChaControl _chaControl;
        private Mesh _originalMesh;
        private Mesh _clone;
        private SkirtMeshCloneLease _lease;
        private Transform[] _bones;
        private Matrix4x4[] _bindposes;
        private int _boneCount;

        private Vector3[] _origVertices;
        private Vector3[] _origNormals;
        private Vector4[] _origTangents;
        private int[] _triangles;
        private int _triangleCount;
        private int _vertexCount;

        private float[] _softWeight;
        private int[] _groupOfVertex;
        private int[] _posRep;
        private int[] _posRowStart;
        private int[] _posRowIdx;
        private float[] _groupSoftWeight;
        private bool[] _isMovableGroup;
        private int _groupCount;

        private int[] _adjStart;
        private int[] _adj;
        private float[] _adjWeight;

        private int[] _normalWeldGroup;
        private int _normalGroupCount;
        private Vector3[] _normalBase;
        private int[] _normalRowStart;
        private int[] _normalRowIdx;
        private Vector3[] _weldBaseCross;
        private Vector3[] _weldWorkCross;
        private int[] _movedTris;
        private int _movedTriCount;
        private int[] _affectedNormalGroups;
        private int[] _baseCrossTris;
        private int _baseCrossTriCount;
        private Vector3[] _triBaseCross;
        private bool[] _normalGroupDirty;

        private int[] _groupBone;
        private int[] _groupBone0;
        private int[] _groupBone1;
        private int[] _groupBone2;
        private int[] _groupBone3;
        private float[] _groupWeight0;
        private float[] _groupWeight1;
        private float[] _groupWeight2;
        private float[] _groupWeight3;
        private bool[] _groupHasContact;
        private bool[] _smoothMark;
        private int[] _smoothList;
        private int _smoothCount;
        private int[] _clusterBone;
        private int[] _clusterOfGroup;
        private Vector3[] _clusterLocalCenter;
        private float[] _clusterLocalRadius;
        private int[] _clusterGroupStart;
        private int[] _clusterGroupIdx;
        private int _clusterCount;

        private int[] _usedBones;
        private Mat3x4[] _boneMatrices;

        private Vec3f[] _targetDelta;
        private Vec3f[] _decayedWorldDelta;
        private Vec3f[] _localDelta;
        private bool[] _groupUsedInverseFallback;
        private Vec3f[] _prevLocalDelta;
        private Vec3f[] _uploadedLocalDelta;
        private Vec3f[] _nativeWorld;
        private Vec3f[] _outNormal;
        private Vec3f[] _skinX;
        private Vec3f[] _skinY;
        private Vec3f[] _skinZ;
        private Vec3f[] _smoothScratch;
        private bool[] _groupActive;
        private bool[] _groupPrepared;
        private bool[] _groupGrabInfluence;
        private bool[] _isPinchAnchor;
        private readonly GrabDeformInput[] _grabInputs = new GrabDeformInput[MaxGrabInputs];
        private readonly int[] _grabAnchorGroup = new int[MaxGrabInputs];
        private readonly bool[] _grabAnchorLocked = new bool[MaxGrabInputs];
        private readonly Vec3f[] _grabAnchorPinchDelta = new Vec3f[MaxGrabInputs];
        private readonly bool[] _grabAnchorPinchActive = new bool[MaxGrabInputs];
        private int[] _boneAnchorGroup;
        private int _grabInputCount;
        private int[] _activeList;
        private int[] _finalList;
        private int _activeCount;
        private float _currentDecay;

        private Vector3[] _workVertices;
        private Vector3[] _workNormals;
        private Vector4[] _workTangents;

        private bool _hasBlendShapes;
        private int _blendShapeCount;
        private float[] _capturedBlendWeights;
        private float[] _blendFrameWeights;
        private Vec3f[] _blendOffset;
        private Vec3f[] _blendNormalOffset;
        private Vec3f[] _blendDeltaScratch;
        private Vec3f[] _blendNormalDeltaScratch;
        private Vector3[] _unityBlendDeltaVLow;
        private Vector3[] _unityBlendDeltaNLow;
        private Vector3[] _unityBlendDeltaVHigh;
        private Vector3[] _unityBlendDeltaNHigh;

        private SurfaceColliderInfo[] _frameColliders;
        private int _frameColliderCount;
        private int _frameOuterPusherCount;

        private Action<int, int> _projectRangeAction;
        private Action<int, int> _smoothComputeAction;
        private Action<int, int> _projectSmoothAction;
        private Action<int, int> _finalizeRangeAction;
        private int[] _candidateList;
        private int _candidateCount;
        private bool[] _candidateMark;
        private int[] _posDirtyPrev;
        private int[] _posDirtyCur;
        private int _posDirtyPrevCount;
        private int _posDirtyCurCount;
        private int[] _nrmDirtyPrev;
        private int[] _nrmDirtyCur;
        private int _nrmDirtyPrevCount;
        private int _nrmDirtyCurCount;
        private bool _tangentUploaded;
        private bool _forceUploadOnce;
        private int[] _pairOuter;
        private int[] _pairInner;
        private int _pairCount;
        private SPCRSkirtConfig _currentConfig;
        private float _currentSmoothStrength;

        private Bounds _originalLocalBounds;
        private Bounds _writtenLocalBounds;
        private bool _boundsOwned;
        private bool _boundsForeign;
        private bool _hasResidual;
        private bool _paused;
        private Vector3 _bodyCenter;

        public bool IsValid { get; private set; }
        public DeformState State { get; private set; }
        public int VertexCount { get { return _vertexCount; } }
        public int GroupCount { get { return _groupCount; } }
        public int ClusterCount { get { return _clusterCount; } }
        public int ActiveVertexCount { get; private set; }
        public SkinnedMeshRenderer Renderer { get { return _smr; } }
        public bool IsCloneActive { get { return _clone != null; } }
        public Mesh CloneMesh { get { return _clone; } }
        public bool HasResidual { get { return _hasResidual; } }
        public float MaxWorldOffsetMm { get; private set; }
        public int InverseFallbackCount { get; private set; }

        private void EnterRest()
        {
            State = DeformState.Rest;
            MaxWorldOffsetMm = 0f;
            InverseFallbackCount = 0;
        }

        public float MaxLocalOffsetMm
        {
            get
            {
                if (_localDelta == null) return 0f;
                float maxSq = 0f;
                for (int g = 0; g < _groupCount; g++)
                {
                    float sq = _localDelta[g].SqrMagnitude;
                    if (sq > maxSq) maxSq = sq;
                }
                return (float)Math.Sqrt(maxSq) * 1000f;
            }
        }

        public bool Initialize(SkinnedMeshRenderer smr, HashSet<Transform> drivenSkirtBones, ChaControl chaControl)
        {
            Dispose();

            if (smr == null)
                return Fail("SkinnedMeshRenderer is null.");
            _smr = smr;
            Mesh mesh = smr.sharedMesh;
            if (mesh == null)
                return Fail("sharedMesh is null.");
            if (!mesh.isReadable)
                return Fail("sharedMesh is not readable.");
            if (MeshNameConflicts(mesh))
                return Fail("sharedMesh is owned by an external deformer.");

            int vertexCount = mesh.vertexCount;
            if (vertexCount < 3 || vertexCount > 65535)
                return Fail("Unsupported vertex count: " + vertexCount);

            Transform[] bones = smr.bones;
            Matrix4x4[] bindposes = mesh.bindposes;
            if (bones == null || bones.Length == 0 || bindposes == null || bindposes.Length != bones.Length)
                return Fail("bones/bindposes mismatch.");

            Vector3[] vertices = mesh.vertices;
            Vector3[] normals = mesh.normals;
            BoneWeight[] boneWeights = mesh.boneWeights;
            int[] triangles = mesh.triangles;

            if (vertices == null || vertices.Length != vertexCount ||
                normals == null || normals.Length != vertexCount ||
                boneWeights == null || boneWeights.Length != vertexCount ||
                triangles == null || triangles.Length % 3 != 0)
            {
                return Fail("mesh attribute arrays are inconsistent.");
            }

            if (drivenSkirtBones == null || drivenSkirtBones.Count == 0)
                return Fail("drivenSkirtBones is empty.");

            for (int i = 0; i < vertexCount; i++)
            {
                if (!IsFinite(vertices[i]) || !IsFinite(normals[i]))
                    return Fail("non-finite vertex/normal detected.");
            }

            _smr = smr;
            _chaControl = chaControl;
            _originalMesh = mesh;
            _lease = SkirtMeshCloneLease.Find(smr);
            if (_lease != null) _lease.AddDeformerRef();
            _bones = bones;
            _bindposes = bindposes;
            _boneCount = bones.Length;
            _vertexCount = vertexCount;
            _triangles = triangles;
            _triangleCount = triangles.Length / 3;
            _origVertices = vertices;
            _origNormals = normals;
            _origTangents = mesh.tangents;
            if (_origTangents == null || _origTangents.Length != vertexCount)
                _origTangents = null;
            _blendShapeCount = mesh.blendShapeCount;
            _hasBlendShapes = _blendShapeCount > 0;
            _originalLocalBounds = smr.localBounds;
            _bodyCenter = chaControl != null ? chaControl.transform.position : Vector3.zero;

            bool[] drivenBone = new bool[_boneCount];
            bool anyDriven = false;
            for (int b = 0; b < _boneCount; b++)
            {
                if (bones[b] != null && drivenSkirtBones.Contains(bones[b]))
                {
                    drivenBone[b] = true;
                    anyDriven = true;
                }
            }
            if (!anyDriven)
                return Fail("no driven skirt bone matches smr.bones.");

            _softWeight = new float[vertexCount];
            bool anyMovable = false;
            for (int v = 0; v < vertexCount; v++)
            {
                BoneWeight bw = boneWeights[v];
                float skirtWeight = 0f;
                if (drivenBone[bw.boneIndex0]) skirtWeight += bw.weight0;
                if (drivenBone[bw.boneIndex1]) skirtWeight += bw.weight1;
                if (drivenBone[bw.boneIndex2]) skirtWeight += bw.weight2;
                if (drivenBone[bw.boneIndex3]) skirtWeight += bw.weight3;
                float soft = SmoothStep(SoftMaskLow, SoftMaskHigh, skirtWeight);
                _softWeight[v] = soft;
                if (soft > 0f) anyMovable = true;
            }
            if (!anyMovable)
                return Fail("no movable vertices (skirt weights are zero).");

            BuildPosWeld(vertices, triangles);
            if (_groupCount == 0)
                return Fail("position weld produced no groups.");

            _groupOfVertex = new int[vertexCount];
            for (int v = 0; v < vertexCount; v++) _groupOfVertex[v] = -1;
            for (int g = 0; g < _groupCount; g++)
            {
                for (int e = _posRowStart[g]; e < _posRowStart[g + 1]; e++)
                {
                    _groupOfVertex[_posRowIdx[e]] = g;
                }
            }

            var positionsV = new Vec3f[vertexCount];
            for (int i = 0; i < vertexCount; i++) positionsV[i] = ToVec(vertices[i]);
            SkirtSurfaceSolver.BuildCotangentAdjacency(
                positionsV, triangles, _groupOfVertex, _groupCount,
                out _adjStart, out _adj, out _adjWeight);

            BuildNormalWeld(vertices, normals, triangles);
            if (_hasBlendShapes) InitializeBlendShapes();
            BuildClusters(boneWeights);
            BuildUsedBones(boneWeights);
            BuildBoneAnchorGroups();

            _boneMatrices = new Mat3x4[_boneCount];
            for (int b = 0; b < _boneCount; b++)
            {
                _boneMatrices[b] = new Mat3x4(bones[b] != null ? bones[b].localToWorldMatrix * bindposes[b] : Matrix4x4.identity);
            }

            AllocateWorkArrays();
            BuildSurfacePairs();

            EnterRest();
            _hasResidual = false;
            _boundsOwned = false;
            _boundsForeign = false;
            _paused = false;
            IsValid = true;
            return true;
        }

        private void AllocateWorkArrays()
        {
            int g = _groupCount;
            int vc = _vertexCount;

            _targetDelta = new Vec3f[g];
            _decayedWorldDelta = new Vec3f[g];
            _localDelta = new Vec3f[g];
            _groupUsedInverseFallback = new bool[g];
            _prevLocalDelta = new Vec3f[g];
            _uploadedLocalDelta = new Vec3f[g];
            _nativeWorld = new Vec3f[g];
            _outNormal = new Vec3f[g];
            _skinX = new Vec3f[g];
            _skinY = new Vec3f[g];
            _skinZ = new Vec3f[g];
            _smoothScratch = new Vec3f[g];
            _groupActive = new bool[g];
            _groupPrepared = new bool[g];
            _activeList = new int[g];
            _finalList = new int[g];
            _candidateList = new int[g];
            _candidateMark = new bool[g];
            _posDirtyPrev = new int[vc];
            _posDirtyCur = new int[vc];
            _nrmDirtyPrev = new int[vc];
            _nrmDirtyCur = new int[vc];
            _groupHasContact = new bool[g];
            _groupGrabInfluence = new bool[g];
            _isPinchAnchor = new bool[g];
            _smoothMark = new bool[g];
            _smoothList = new int[g];
            _pairOuter = new int[g];
            _pairInner = new int[g];
            for (int i = 0; i < g; i++)
            {
                _pairOuter[i] = -1;
                _pairInner[i] = -1;
            }

            _projectRangeAction = ProjectRange;
            _smoothComputeAction = SmoothComputeRange;
            _projectSmoothAction = ProjectSmoothRange;
            _finalizeRangeAction = FinalizeRange;

            _workVertices = new Vector3[vc];
            _workNormals = new Vector3[vc];
            _workTangents = _origTangents != null ? new Vector4[vc] : null;
            Array.Copy(_origVertices, _workVertices, vc);
            Array.Copy(_origNormals, _workNormals, vc);
            if (_workTangents != null) Array.Copy(_origTangents, _workTangents, vc);

            _weldWorkCross = new Vector3[_normalGroupCount];
        }

        private void BuildPosWeld(Vector3[] vertices, int[] triangles)
        {
            int vertexCount = vertices.Length;
            bool[] target = new bool[vertexCount];

            for (int v = 0; v < vertexCount; v++)
            {
                if (_softWeight[v] > 0f) target[v] = true;
            }
            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                int i0 = triangles[t];
                int i1 = triangles[t + 1];
                int i2 = triangles[t + 2];
                if (_softWeight[i0] > 0f || _softWeight[i1] > 0f || _softWeight[i2] > 0f)
                {
                    target[i0] = true;
                    target[i1] = true;
                    target[i2] = true;
                }
            }

            var cells = new Dictionary<long, List<int>>();
            var members = new List<List<int>>();
            var repPositions = new List<Vector3>();

            for (int v = 0; v < vertexCount; v++)
            {
                if (!target[v]) continue;

                Vector3 p = vertices[v];
                int found = FindWeldGroup(cells, repPositions, p, WeldPositionEpsilonSq);
                if (found < 0)
                {
                    found = members.Count;
                    members.Add(new List<int>());
                    repPositions.Add(p);
                    AddCell(cells, p, found);
                }
                members[found].Add(v);
            }

            _groupCount = members.Count;
            _posRep = new int[_groupCount];
            _groupSoftWeight = new float[_groupCount];
            _isMovableGroup = new bool[_groupCount];
            _posRowStart = new int[_groupCount + 1];
            _posRowIdx = new int[CountMembers(members)];

            Vector3 bindCentroid = Vector3.zero;
            int bindCount = 0;
            for (int v = 0; v < vertexCount; v++)
            {
                if (!target[v]) continue;
                bindCentroid += vertices[v];
                bindCount++;
            }
            if (bindCount > 0) bindCentroid /= bindCount;

            for (int g = 0; g < _groupCount; g++)
            {
                var list = members[g];
                _posRowStart[g + 1] = _posRowStart[g] + list.Count;

                int rep = list[0];
                float bestOutward = Vector3.Dot(_origNormals[rep], vertices[rep] - bindCentroid);
                for (int i = 1; i < list.Count; i++)
                {
                    int v = list[i];
                    float score = Vector3.Dot(_origNormals[v], vertices[v] - bindCentroid);
                    if (score > bestOutward)
                    {
                        bestOutward = score;
                        rep = v;
                    }
                }
                _posRep[g] = rep;

                float soft = 0f;
                for (int i = 0; i < list.Count; i++)
                {
                    if (_softWeight[list[i]] > soft) soft = _softWeight[list[i]];
                }
                _groupSoftWeight[g] = soft;
                _isMovableGroup[g] = soft > 0f;
            }

            for (int g = 0; g < _groupCount; g++)
            {
                var list = members[g];
                int offset = _posRowStart[g];
                for (int i = 0; i < list.Count; i++)
                {
                    _posRowIdx[offset + i] = list[i];
                }
            }
        }

        private static int CountMembers(List<List<int>> members)
        {
            int n = 0;
            for (int i = 0; i < members.Count; i++) n += members[i].Count;
            return n;
        }

        private void BuildNormalWeld(Vector3[] vertices, Vector3[] normals, int[] triangles)
        {
            int vertexCount = vertices.Length;
            _normalWeldGroup = new int[vertexCount];

            var cells = new Dictionary<long, List<int>>();
            var groupNormals = new List<Vector3>();
            var repPositions = new List<Vector3>();

            for (int v = 0; v < vertexCount; v++)
            {
                Vector3 p = vertices[v];
                Vector3 n = normals[v];
                float len = n.magnitude;
                n = len > 1e-8f ? n / len : Vector3.up;

                int found = -1;
                int gx, gy, gz;
                Quantize(p, out gx, out gy, out gz);
                for (int dz = -1; dz <= 1 && found < 0; dz++)
                {
                    for (int dy = -1; dy <= 1 && found < 0; dy++)
                    {
                        for (int dx = -1; dx <= 1 && found < 0; dx++)
                        {
                            List<int> list;
                            if (!cells.TryGetValue(PackKey(gx + dx, gy + dy, gz + dz), out list)) continue;
                            for (int i = 0; i < list.Count; i++)
                            {
                                int gi = list[i];
                                if ((repPositions[gi] - p).sqrMagnitude >= WeldPositionEpsilonSq) continue;
                                if (Vector3.Dot(groupNormals[gi], n) < NormalWeldCosThreshold) continue;
                                found = gi;
                                break;
                            }
                        }
                    }
                }

                if (found < 0)
                {
                    found = groupNormals.Count;
                    groupNormals.Add(n);
                    repPositions.Add(p);
                    AddCell(cells, p, found);
                }
                else
                {
                    groupNormals[found] = (groupNormals[found] + n).normalized;
                }
                _normalWeldGroup[v] = found;
            }

            _normalGroupCount = groupNormals.Count;
            _normalBase = groupNormals.ToArray();
            _normalRowStart = new int[_normalGroupCount + 1];
            for (int v = 0; v < vertexCount; v++) _normalRowStart[_normalWeldGroup[v] + 1]++;
            for (int g = 0; g < _normalGroupCount; g++) _normalRowStart[g + 1] += _normalRowStart[g];
            _normalRowIdx = new int[vertexCount];
            var cursor = new int[_normalGroupCount];
            for (int v = 0; v < vertexCount; v++)
            {
                int g = _normalWeldGroup[v];
                _normalRowIdx[_normalRowStart[g] + cursor[g]++] = v;
            }

            _weldBaseCross = new Vector3[_normalGroupCount];
            _normalGroupDirty = new bool[_normalGroupCount];
            _movedTris = new int[_triangleCount];
            _movedTriCount = 0;
            for (int t = 0; t < _triangleCount; t++)
            {
                int i0 = triangles[t * 3];
                int i1 = triangles[t * 3 + 1];
                int i2 = triangles[t * 3 + 2];
                int g0 = _groupOfVertex[i0];
                int g1 = _groupOfVertex[i1];
                int g2 = _groupOfVertex[i2];
                bool movable = (g0 >= 0 && _isMovableGroup[g0]) ||
                               (g1 >= 0 && _isMovableGroup[g1]) ||
                               (g2 >= 0 && _isMovableGroup[g2]);
                if (!movable) continue;
                _movedTris[_movedTriCount++] = t;
            }

            var affected = new HashSet<int>();
            for (int m = 0; m < _movedTriCount; m++)
            {
                int t = _movedTris[m];
                affected.Add(_normalWeldGroup[triangles[t * 3]]);
                affected.Add(_normalWeldGroup[triangles[t * 3 + 1]]);
                affected.Add(_normalWeldGroup[triangles[t * 3 + 2]]);
            }
            _affectedNormalGroups = new int[affected.Count];
            affected.CopyTo(_affectedNormalGroups);

            var affectedFlag = new bool[_normalGroupCount];
            for (int i = 0; i < _affectedNormalGroups.Length; i++)
            {
                affectedFlag[_affectedNormalGroups[i]] = true;
            }

            _triBaseCross = new Vector3[_movedTriCount];
            for (int m = 0; m < _movedTriCount; m++)
            {
                int t = _movedTris[m];
                int i0 = triangles[t * 3];
                int i1 = triangles[t * 3 + 1];
                int i2 = triangles[t * 3 + 2];
                _triBaseCross[m] = Vector3.Cross(vertices[i1] - vertices[i0], vertices[i2] - vertices[i0]);
            }

            _baseCrossTris = new int[_triangleCount];
            _baseCrossTriCount = 0;
            for (int t = 0; t < _triangleCount; t++)
            {
                int i0 = triangles[t * 3];
                int i1 = triangles[t * 3 + 1];
                int i2 = triangles[t * 3 + 2];
                int ng0 = _normalWeldGroup[i0];
                int ng1 = _normalWeldGroup[i1];
                int ng2 = _normalWeldGroup[i2];
                if (!affectedFlag[ng0] && !affectedFlag[ng1] && !affectedFlag[ng2]) continue;

                _baseCrossTris[_baseCrossTriCount++] = t;
                Vector3 cross = Vector3.Cross(vertices[i1] - vertices[i0], vertices[i2] - vertices[i0]);
                _weldBaseCross[ng0] += cross;
                _weldBaseCross[ng1] += cross;
                _weldBaseCross[ng2] += cross;
            }
        }

        private void CaptureGroupWeights(int g, BoneWeight bw)
        {
            int b0 = bw.boneIndex0;
            int b1 = bw.boneIndex1;
            int b2 = bw.boneIndex2;
            int b3 = bw.boneIndex3;
            float w0 = bw.weight0;
            float w1 = bw.weight1;
            float w2 = bw.weight2;
            float w3 = bw.weight3;

            if (b0 < 0 || b0 >= _boneCount || !IsFiniteWeight(w0)) w0 = 0f;
            if (b1 < 0 || b1 >= _boneCount || !IsFiniteWeight(w1)) w1 = 0f;
            if (b2 < 0 || b2 >= _boneCount || !IsFiniteWeight(w2)) w2 = 0f;
            if (b3 < 0 || b3 >= _boneCount || !IsFiniteWeight(w3)) w3 = 0f;

            if (w0 < 0f) w0 = 0f;
            if (w1 < 0f) w1 = 0f;
            if (w2 < 0f) w2 = 0f;
            if (w3 < 0f) w3 = 0f;

            float sum = w0 + w1 + w2 + w3;
            if (sum <= 1e-6f)
            {
                _groupBone0[g] = _groupBone[g];
                _groupBone1[g] = 0;
                _groupBone2[g] = 0;
                _groupBone3[g] = 0;
                _groupWeight0[g] = 1f;
                _groupWeight1[g] = 0f;
                _groupWeight2[g] = 0f;
                _groupWeight3[g] = 0f;
                return;
            }

            float inverse = 1f / sum;
            _groupBone0[g] = b0;
            _groupBone1[g] = b1;
            _groupBone2[g] = b2;
            _groupBone3[g] = b3;
            _groupWeight0[g] = w0 * inverse;
            _groupWeight1[g] = w1 * inverse;
            _groupWeight2[g] = w2 * inverse;
            _groupWeight3[g] = w3 * inverse;
        }

        private static bool IsFiniteWeight(float w)
        {
            return !float.IsNaN(w) && !float.IsInfinity(w);
        }

        private void BuildClusters(BoneWeight[] boneWeights)
        {
            _groupBone = new int[_groupCount];
            _groupBone0 = new int[_groupCount];
            _groupBone1 = new int[_groupCount];
            _groupBone2 = new int[_groupCount];
            _groupBone3 = new int[_groupCount];
            _groupWeight0 = new float[_groupCount];
            _groupWeight1 = new float[_groupCount];
            _groupWeight2 = new float[_groupCount];
            _groupWeight3 = new float[_groupCount];
            for (int g = 0; g < _groupCount; g++)
            {
                BoneWeight bw = boneWeights[_posRep[g]];
                _groupBone[g] = DominantBone(bw, _boneCount);
                CaptureGroupWeights(g, bw);
            }

            _clusterBone = new int[0];
            var boneToCluster = new Dictionary<int, int>();
            var clusterBones = new List<int>();
            var clusterCounts = new List<int>();
            var clusterCenters = new List<Vector3>();

            for (int g = 0; g < _groupCount; g++)
            {
                if (!_isMovableGroup[g])
                {
                    continue;
                }

                int bone = _groupBone[g];
                int ci;
                if (!boneToCluster.TryGetValue(bone, out ci))
                {
                    ci = clusterBones.Count;
                    boneToCluster[bone] = ci;
                    clusterBones.Add(bone);
                    clusterCounts.Add(0);
                    clusterCenters.Add(Vector3.zero);
                }
                clusterCounts[ci]++;
                clusterCenters[ci] += BlendedVertex(_posRep[g]);
            }

            _clusterCount = clusterBones.Count;
            _clusterBone = new int[_clusterCount];
            for (int i = 0; i < _clusterCount; i++) _clusterBone[i] = clusterBones[i];
            _clusterLocalCenter = new Vector3[_clusterCount];
            _clusterLocalRadius = new float[_clusterCount];
            _clusterOfGroup = new int[_groupCount];
            for (int g = 0; g < _groupCount; g++) _clusterOfGroup[g] = -1;
            for (int c = 0; c < _clusterCount; c++)
            {
                _clusterLocalCenter[c] = clusterCounts[c] > 0 ? clusterCenters[c] / clusterCounts[c] : Vector3.zero;
            }

            for (int g = 0; g < _groupCount; g++)
            {
                int c = _clusterOfGroup[g];
                if (c < 0 && _isMovableGroup[g])
                {
                    for (int i = 0; i < _clusterCount; i++)
                    {
                        if (_clusterBone[i] == _groupBone[g])
                        {
                            c = i;
                            break;
                        }
                    }
                    _clusterOfGroup[g] = c;
                }
                if (c < 0) continue;
                float d = (BlendedVertex(_posRep[g]) - _clusterLocalCenter[c]).magnitude;
                if (d > _clusterLocalRadius[c]) _clusterLocalRadius[c] = d;
            }

            _clusterGroupStart = new int[_clusterCount + 1];
            for (int g = 0; g < _groupCount; g++)
            {
                int c = _clusterOfGroup[g];
                if (c >= 0) _clusterGroupStart[c + 1]++;
            }
            for (int c = 0; c < _clusterCount; c++) _clusterGroupStart[c + 1] += _clusterGroupStart[c];
            _clusterGroupIdx = new int[_clusterGroupStart[_clusterCount]];
            var cursor = new int[_clusterCount];
            for (int g = 0; g < _groupCount; g++)
            {
                int c = _clusterOfGroup[g];
                if (c >= 0) _clusterGroupIdx[_clusterGroupStart[c] + cursor[c]++] = g;
            }
        }

        private void BuildUsedBones(BoneWeight[] boneWeights)
        {
            bool[] used = new bool[_boneCount];
            for (int g = 0; g < _groupCount; g++)
            {
                if (!_isMovableGroup[g]) continue;
                for (int e = _posRowStart[g]; e < _posRowStart[g + 1]; e++)
                {
                    BoneWeight bw = boneWeights[_posRowIdx[e]];
                    if (bw.weight0 > 0f) used[bw.boneIndex0] = true;
                    if (bw.weight1 > 0f) used[bw.boneIndex1] = true;
                    if (bw.weight2 > 0f) used[bw.boneIndex2] = true;
                    if (bw.weight3 > 0f) used[bw.boneIndex3] = true;
                }
            }

            int n = 0;
            for (int b = 0; b < _boneCount; b++) if (used[b]) n++;
            _usedBones = new int[n];
            int k = 0;
            for (int b = 0; b < _boneCount; b++) if (used[b]) _usedBones[k++] = b;
        }

        private void InitializeBlendShapes()
        {
            int vc = _vertexCount;
            _capturedBlendWeights = new float[_blendShapeCount];
            int maxFrames = 1;
            for (int s = 0; s < _blendShapeCount; s++)
            {
                int fc = _originalMesh.GetBlendShapeFrameCount(s);
                if (fc > maxFrames) maxFrames = fc;
            }
            _blendFrameWeights = new float[maxFrames];
            _blendOffset = new Vec3f[vc];
            _blendNormalOffset = new Vec3f[vc];
            _blendDeltaScratch = new Vec3f[vc];
            _blendNormalDeltaScratch = new Vec3f[vc];
            _unityBlendDeltaVLow = new Vector3[vc];
            _unityBlendDeltaNLow = new Vector3[vc];
            _unityBlendDeltaVHigh = new Vector3[vc];
            _unityBlendDeltaNHigh = new Vector3[vc];
            UpdateBlendShapeOffsets(true);
        }

        private bool UpdateBlendShapeOffsets(bool force)
        {
            if (!_hasBlendShapes || _smr == null || _originalMesh == null) return false;

            bool changed = force;
            for (int s = 0; s < _blendShapeCount; s++)
            {
                float weight = _smr.GetBlendShapeWeight(s);
                if (Mathf.Abs(weight - _capturedBlendWeights[s]) > 1e-3f)
                {
                    changed = true;
                    break;
                }
            }
            if (!changed) return false;

            Array.Clear(_blendOffset, 0, _vertexCount);
            Array.Clear(_blendNormalOffset, 0, _vertexCount);

            for (int s = 0; s < _blendShapeCount; s++)
            {
                float weight = _smr.GetBlendShapeWeight(s);
                _capturedBlendWeights[s] = weight;
                if (Mathf.Abs(weight) <= 1e-4f) continue;

                int frameCount = _originalMesh.GetBlendShapeFrameCount(s);
                if (frameCount <= 0) continue;
                if (_blendFrameWeights.Length < frameCount)
                {
                    _blendFrameWeights = new float[frameCount];
                }
                for (int f = 0; f < frameCount; f++)
                {
                    _blendFrameWeights[f] = _originalMesh.GetBlendShapeFrameWeight(s, f);
                }

                int lower;
                int upper;
                float mix;
                if (!SkirtSurfaceSolver.ResolveBlendFrame(
                    _blendFrameWeights, frameCount, weight, out lower, out upper, out mix))
                {
                    continue;
                }

                bool hasLow = lower >= 0;
                bool hasHigh = upper >= 0;
                if (hasLow)
                {
                    _originalMesh.GetBlendShapeFrameVertices(
                        s, lower, _unityBlendDeltaVLow, _unityBlendDeltaNLow, null);
                }
                if (hasHigh)
                {
                    _originalMesh.GetBlendShapeFrameVertices(
                        s, upper, _unityBlendDeltaVHigh, _unityBlendDeltaNHigh, null);
                }

                for (int v = 0; v < _vertexCount; v++)
                {
                    Vector3 a = hasLow ? _unityBlendDeltaVLow[v] : Vector3.zero;
                    Vector3 b = hasHigh ? _unityBlendDeltaVHigh[v] : Vector3.zero;
                    Vector3 na = hasLow ? _unityBlendDeltaNLow[v] : Vector3.zero;
                    Vector3 nb = hasHigh ? _unityBlendDeltaNHigh[v] : Vector3.zero;
                    _blendDeltaScratch[v] = ToVec(a + (b - a) * mix);
                    _blendNormalDeltaScratch[v] = ToVec(na + (nb - na) * mix);
                }

                SkirtSurfaceSolver.AccumulateScaled(
                    _blendDeltaScratch, 1f, _blendOffset, _vertexCount);
                SkirtSurfaceSolver.AccumulateScaled(
                    _blendNormalDeltaScratch, 1f, _blendNormalOffset, _vertexCount);
            }

            RebuildBlendBaselines();
            return true;
        }

        private void RebuildBlendBaselines()
        {
            if (_weldBaseCross == null) return;

            Array.Clear(_weldBaseCross, 0, _normalGroupCount);
            for (int b = 0; b < _baseCrossTriCount; b++)
            {
                int t = _baseCrossTris[b];
                int i0 = _triangles[t * 3];
                int i1 = _triangles[t * 3 + 1];
                int i2 = _triangles[t * 3 + 2];

                Vector3 cross = Vector3.Cross(
                    BlendedVertex(i1) - BlendedVertex(i0),
                    BlendedVertex(i2) - BlendedVertex(i0));

                _weldBaseCross[_normalWeldGroup[i0]] += cross;
                _weldBaseCross[_normalWeldGroup[i1]] += cross;
                _weldBaseCross[_normalWeldGroup[i2]] += cross;
            }

            for (int m = 0; m < _movedTriCount; m++)
            {
                int t = _movedTris[m];
                int i0 = _triangles[t * 3];
                int i1 = _triangles[t * 3 + 1];
                int i2 = _triangles[t * 3 + 2];
                _triBaseCross[m] = Vector3.Cross(
                    BlendedVertex(i1) - BlendedVertex(i0),
                    BlendedVertex(i2) - BlendedVertex(i0));
            }
        }

        private Vector3 BlendedVertex(int v)
        {
            if (!_hasBlendShapes || _blendOffset == null) return _origVertices[v];
            return _origVertices[v] + ToVector(_blendOffset[v]);
        }

        private Vector3 BlendedNormal(int v)
        {
            if (!_hasBlendShapes || _blendNormalOffset == null) return _origNormals[v];
            return _origNormals[v] + ToVector(_blendNormalOffset[v]);
        }

        private Vector3 WorkCrossVertex(int v)
        {
            if (!_hasBlendShapes || _blendOffset == null) return _workVertices[v];
            return _workVertices[v] + ToVector(_blendOffset[v]);
        }

        public void SetGrabInput(int slot, int generation, bool valid, Transform bone, bool explicitChain,
            Vector3 resolvedTarget, float weight, float pinchSharpness)
        {
            if ((uint)slot >= MaxGrabInputs) return;
            var last = _grabInputs[slot];
            if (last.Valid && unchecked(generation - last.Generation) < 0) return;
            if (!valid || bone == null || float.IsNaN(weight) || float.IsInfinity(weight) ||
                !(weight > GrabWeightEpsilon) || float.IsNaN(pinchSharpness) || float.IsInfinity(pinchSharpness) ||
                !IsFinite(resolvedTarget))
            {
                ClearGrabInput(slot);
                return;
            }
            Vector3 bonePos = bone.position;
            if (!IsFinite(bonePos))
            {
                ClearGrabInput(slot);
                return;
            }

            int anchorGroup = explicitChain ? ResolveAnchorGroupForBone(bone) : -1;
            _grabInputs[slot] = new GrabDeformInput
            {
                Generation = generation, Valid = true, BonePosition = bonePos,
                AnchorGroup = anchorGroup, TargetPosition = resolvedTarget,
                Weight = Mathf.Clamp01(weight), PinchSharpness = Mathf.Clamp01(pinchSharpness)
            };
            if (slot >= _grabInputCount) _grabInputCount = slot + 1;
            if (anchorGroup >= 0)
            {
                _grabAnchorGroup[slot] = anchorGroup;
                _grabAnchorLocked[slot] = true;
            }
        }

        public void ClearGrabInput(int slot)
        {
            if ((uint)slot >= MaxGrabInputs) return;
            if (_grabInputs[slot].Valid) _forceUploadOnce = true;
            _grabInputs[slot] = default;
            _grabAnchorGroup[slot] = -1;
            _grabAnchorLocked[slot] = false;
            _grabAnchorPinchDelta[slot] = Vec3f.Zero;
            _grabAnchorPinchActive[slot] = false;
            while (_grabInputCount > 0 && !_grabInputs[_grabInputCount - 1].Valid) --_grabInputCount;
        }

        public void ClearGrabInputs()
        {
            for (int i = 0; i < MaxGrabInputs; ++i) ClearGrabInput(i);
        }

        public int ResolveAnchorGroupForBone(Transform bone)
        {
            if (!IsValid || bone == null || _bones == null || _boneAnchorGroup == null) return -1;

            for (int b = 0; b < _boneCount; b++)
            {
                if (ReferenceEquals(_bones[b], bone)) return _boneAnchorGroup[b];
            }
            return -1;
        }

        private void BuildBoneAnchorGroups()
        {
            _boneAnchorGroup = new int[_boneCount];
            for (int b = 0; b < _boneCount; b++)
            {
                _boneAnchorGroup[b] = -1;
            }

            for (int b = 0; b < _boneCount; b++)
            {
                if (_bones[b] == null) continue;
                if (Mathf.Abs(_bindposes[b].determinant) <= 1e-8f) continue;

                Vector3 boneBindPos = _bindposes[b].inverse.MultiplyPoint3x4(Vector3.zero);
                int best = -1;
                float bestWeight = 0f;
                float bestDistanceSq = float.MaxValue;

                for (int g = 0; g < _groupCount; g++)
                {
                    if (!_isMovableGroup[g]) continue;
                    float weight = GroupWeightForBone(g, b);
                    if (weight <= 0f) continue;

                    float distanceSq = (BlendedVertex(_posRep[g]) - boneBindPos).sqrMagnitude;
                    if (best < 0 || weight > bestWeight + 1e-6f ||
                        (Mathf.Abs(weight - bestWeight) <= 1e-6f && distanceSq < bestDistanceSq))
                    {
                        best = g;
                        bestWeight = weight;
                        bestDistanceSq = distanceSq;
                    }
                }

                if (best < 0)
                {
                    bestDistanceSq = float.MaxValue;
                    for (int g = 0; g < _groupCount; g++)
                    {
                        if (!_isMovableGroup[g]) continue;
                        float distanceSq = (BlendedVertex(_posRep[g]) - boneBindPos).sqrMagnitude;
                        if (distanceSq < bestDistanceSq)
                        {
                            bestDistanceSq = distanceSq;
                            best = g;
                        }
                    }
                }

                _boneAnchorGroup[b] = best;
            }
        }

        private float GroupWeightForBone(int g, int bone)
        {
            float weight = 0f;
            if (_groupBone0[g] == bone) weight += _groupWeight0[g];
            if (_groupBone1[g] == bone) weight += _groupWeight1[g];
            if (_groupBone2[g] == bone) weight += _groupWeight2[g];
            if (_groupBone3[g] == bone) weight += _groupWeight3[g];
            return weight;
        }

        public void Step(SurfaceColliderInfo[] colliders, int colliderCount, int outerPusherCount, SPCRSkirtConfig cfg, float dt, bool forceResetResidual)
        {
            if (!IsValid || _smr == null || cfg == null) return;

            if (forceResetResidual)
            {
                Array.Clear(_prevLocalDelta, 0, _groupCount);
                _hasResidual = false;
            }

            if (_paused) return;
            if (State == DeformState.Suspended) return;

            if (!_smr.enabled || !_smr.gameObject.activeInHierarchy)
                return;
            if (_chaControl != null && !_chaControl.visibleAll)
                return;

            if (_clone != null)
            {
                if (_smr.sharedMesh != _clone)
                {
                    SuspendAndReleaseClone();
                    return;
                }
            }
            else if (_smr.sharedMesh == null || MeshNameConflicts(_smr.sharedMesh))
            {
                State = DeformState.Suspended;
                IsValid = false;
                return;
            }

            if (_hasBlendShapes && UpdateBlendShapeOffsets(false))
            {
                _forceUploadOnce = true;
            }

            _bodyCenter = _chaControl != null
                ? _chaControl.transform.position
                : (_smr != null ? _smr.transform.position : _bodyCenter);

            UpdateBoneMatrices();
            SyncGrabAnchors();
            _frameColliders = colliders;
            _frameColliderCount = colliderCount;
            _frameOuterPusherCount = Mathf.Clamp(outerPusherCount, 0, colliderCount);

            int activeCount = CullGroups(colliders, colliderCount, cfg);
            _activeCount = activeCount;
            if (activeCount == 0 && !_hasResidual)
            {
                if (_clone != null && State != DeformState.Rest)
                {
                    UploadOriginalMesh();
                    RestoreBounds();
                }
                EnterRest();
                ActiveVertexCount = 0;
                return;
            }

            float effDt = SkirtSurfaceSolver.ResolveEffectiveDt(Time.captureFramerate, dt);

            PrepareActiveGroups(activeCount, effDt, cfg);
            SmoothAndMerge(cfg);
            FinalizeUpload(cfg);
        }

        private void UpdateBoneMatrices()
        {
            for (int i = 0; i < _usedBones.Length; i++)
            {
                int b = _usedBones[i];
                Transform tr = _bones[b];
                if (tr == null) continue;
                Matrix4x4 m = tr.localToWorldMatrix * _bindposes[b];
                var next = new Mat3x4(m);
                _boneMatrices[b] = next;
            }
        }

        private bool HasActiveGrabInput()
        {
            for (int i = 0; i < _grabInputCount; i++)
            {
                if (_grabInputs[i].Weight > GrabWeightEpsilon) return true;
            }
            return false;
        }

        private void SyncGrabAnchors()
        {
            for (int i = 0; i < _grabInputCount; i++)
            {
                var input = _grabInputs[i];
                if (input.Weight <= GrabWeightEpsilon)
                {
                    _grabAnchorGroup[i] = -1;
                    _grabAnchorLocked[i] = false;
                    continue;
                }

                if (input.AnchorGroup >= 0)
                {
                    if (input.AnchorGroup < _groupCount && _isMovableGroup[input.AnchorGroup])
                    {
                        _grabAnchorGroup[i] = input.AnchorGroup;
                        _grabAnchorLocked[i] = true;
                        continue;
                    }
                }

                if (_grabAnchorLocked[i] &&
                    _grabAnchorGroup[i] >= 0 && _grabAnchorGroup[i] < _groupCount &&
                    _isMovableGroup[_grabAnchorGroup[i]])
                {
                    continue;
                }

                _grabAnchorGroup[i] = FindNearestMovableGroup(input.TargetPosition);
                _grabAnchorLocked[i] = _grabAnchorGroup[i] >= 0;
            }
        }

        private int FindNearestMovableGroup(Vector3 target)
        {
            int best = -1;
            float bestSq = float.MaxValue;
            for (int g = 0; g < _groupCount; g++)
            {
                if (!_isMovableGroup[g]) continue;
                Mat3x4 m = GetGroupSkinMatrix(g);
                Vector3 p = m.MultiplyPoint(BlendedVertex(_posRep[g]));
                float sq = (p - target).sqrMagnitude;
                if (sq >= bestSq) continue;
                bestSq = sq;
                best = g;
            }
            return best;
        }

        private bool IsGrabExcluded(Vec3f pos, float radius)
        {
            if (radius <= 0f) return false;
            for (int i = 0; i < _grabInputCount; i++)
            {
                var input = _grabInputs[i];
                if (input.Weight <= GrabWeightEpsilon) continue;
                if (SkirtGrabMath.IsWithinRadius(
                    pos.X, pos.Y, pos.Z,
                    input.TargetPosition.x, input.TargetPosition.y, input.TargetPosition.z,
                    radius))
                {
                    return true;
                }
            }
            return false;
        }

        private void ApplyGrabPinch(SPCRSkirtConfig cfg)
        {
            float maxOffset = Mathf.Max(0f, cfg.GrabMaxVertexOffset);
            for (int s = 0; s < MaxGrabInputs; s++)
            {
                _grabAnchorPinchDelta[s] = Vec3f.Zero;
                _grabAnchorPinchActive[s] = false;
            }

            for (int i = 0; i < _grabInputCount; i++)
            {
                var input = _grabInputs[i];
                if (input.Weight <= GrabWeightEpsilon) continue;

                int g = _grabAnchorGroup[i];
                if (g < 0 || g >= _groupCount || !_isMovableGroup[g]) continue;

                // Multiple bones can map to one welded group. Choose once before adding any offset.
                bool winner = true;
                for (int j = 0; j < _grabInputCount; ++j)
                {
                    if (j == i || _grabAnchorGroup[j] != g || !_grabInputs[j].Valid) continue;
                    float other = _grabInputs[j].Weight;
                    if (other > input.Weight || (other == input.Weight && j < i)) { winner = false; break; }
                }
                if (!winner) continue;
                float scale = input.Weight * input.PinchSharpness;
                if (scale <= 1e-6f) continue;
                EnsurePrepared(g);
                // Keep only ordinary contact in the decay buffer. Pinch is regenerated from
                // the completed bone pose each frame and must disappear immediately on release.
                _isPinchAnchor[g] = true;
                if (_groupHasContact[g])
                {
                    var local = SkirtSurfaceSolver.InverseSkin(_skinX[g], _skinY[g], _skinZ[g], _targetDelta[g]);
                    if (SkirtSurfaceSolver.IsFinite(local)) _prevLocalDelta[g] = local;
                }
                Vec3f boneResidual = ToVec(input.TargetPosition - input.BonePosition);
                Vec3f skinOffset = _nativeWorld[g] - ToVec(input.BonePosition);
                Vec3f pinch = (boneResidual - skinOffset) * scale;
                ClampMagnitude(ref pinch, maxOffset);

                _grabAnchorPinchDelta[i] = pinch;
                _grabAnchorPinchActive[i] = true;

                _targetDelta[g] = _targetDelta[g] + pinch;
                ClampMagnitude(ref _targetDelta[g], maxOffset);
                _groupGrabInfluence[g] = true;
                if (_targetDelta[g].SqrMagnitude >= ContactThresholdSq)
                {
                    _groupHasContact[g] = true;
                }
            }
        }

        private void ReapplyGrabAnchors()
        {
            for (int i = 0; i < _grabInputCount; i++)
            {
                if (!_grabAnchorPinchActive[i]) continue;

                int g = _grabAnchorGroup[i];
                if (g < 0 || g >= _groupCount || !_isMovableGroup[g]) continue;

                _targetDelta[g] = _grabAnchorPinchDelta[i];
                _groupGrabInfluence[g] = true;
                if (_targetDelta[g].SqrMagnitude >= ContactThresholdSq)
                {
                    _groupHasContact[g] = true;
                }
            }
        }

        private int CullGroups(SurfaceColliderInfo[] colliders, int colliderCount, SPCRSkirtConfig cfg)
        {
            bool anyMarked = false;
            float radiusMargin = cfg.SurfaceDeformMargin + 0.02f;

            for (int c = 0; c < _clusterCount; c++)
            {
                Mat3x4 m = _boneMatrices[_clusterBone[c]];
                Vector3 worldCenter = m.MultiplyPoint(_clusterLocalCenter[c]);
                float worldRadius = _clusterLocalRadius[c] * m.MaxColumnLength + radiusMargin;

                bool hit = false;
                for (int k = 0; k < colliderCount; k++)
                {
                    SurfaceColliderInfo col = colliders[k];
                    if (SphereAabbOverlap(worldCenter, worldRadius, col.AabbMin, col.AabbMax))
                    {
                        hit = true;
                        break;
                    }
                }
                if (!hit) continue;

                for (int e = _clusterGroupStart[c]; e < _clusterGroupStart[c + 1]; e++)
                {
                    int g = _clusterGroupIdx[e];
                    if (!_isMovableGroup[g]) continue;
                    if (!anyMarked)
                    {
                        Array.Clear(_groupActive, 0, _groupCount);
                        anyMarked = true;
                    }
                    _groupActive[g] = true;
                }
            }

            for (int i = 0; i < _grabInputCount; i++)
            {
                if (_grabInputs[i].Weight <= GrabWeightEpsilon) continue;
                int g = _grabAnchorGroup[i];
                if (g >= 0 && g < _groupCount && _isMovableGroup[g])
                {
                    if (!anyMarked)
                    {
                        Array.Clear(_groupActive, 0, _groupCount);
                        anyMarked = true;
                    }
                    _groupActive[g] = true;
                }
            }

            // 接触・Grab 入力・前フレーム残留のすべてが無い Rest 待機時は、
            // Array.Clear と _groupCount 全体の走査をショートサーキットする（Backlog-3）。
            if (SkirtSurfaceSolver.ShouldShortCircuitGroupCull(anyMarked, _hasResidual))
            {
                return 0;
            }

            if (!anyMarked)
            {
                Array.Clear(_groupActive, 0, _groupCount);
            }

            int activeCount = 0;
            for (int g = 0; g < _groupCount; g++)
            {
                if (!_isMovableGroup[g]) continue;
                if (_groupActive[g] || _prevLocalDelta[g].SqrMagnitude > ResidualZeroEpsilonSq)
                {
                    _activeList[activeCount++] = g;
                }
            }
            return activeCount;
        }

        private void PrepareActiveGroups(int activeCount, float effDt, SPCRSkirtConfig cfg)
        {
            _currentDecay = Mathf.Exp(-cfg.SurfaceDeformReturnSpeed * effDt);
            _currentConfig = cfg;
            Array.Clear(_groupPrepared, 0, _groupCount);
            Array.Clear(_targetDelta, 0, _groupCount);
            Array.Clear(_localDelta, 0, _groupCount);
            Array.Clear(_groupHasContact, 0, _groupCount);
            Array.Clear(_groupGrabInfluence, 0, _groupCount);
            Array.Clear(_isPinchAnchor, 0, _groupCount);
            Array.Clear(_smoothMark, 0, _groupCount);
            _smoothCount = 0;

            for (int i = 0; i < activeCount; i++)
            {
                PrepareGroupSkin(_activeList[i]);
            }

            if (UseParallelWork(activeCount)) SkirtDeformParallel.RunRange(activeCount, _projectRangeAction);
            else ProjectRange(0, activeCount);

            ApplyGrabPinch(cfg);

            BuildSmoothList(activeCount);

            for (int i = 0; i < _smoothCount; i++)
            {
                EnsurePrepared(_smoothList[i]);
            }
        }

        private void BuildSmoothList(int activeCount)
        {
            int count = 0;
            for (int i = 0; i < activeCount; i++)
            {
                int g = _activeList[i];
                bool seed = _groupHasContact[g] ||
                            _decayedWorldDelta[g].SqrMagnitude > ResidualZeroEpsilonSq;
                if (!seed || _smoothMark[g]) continue;
                _smoothMark[g] = true;
                _smoothList[count++] = g;
            }

            int layerStart = 0;
            int layerEnd = count;
            for (int ring = 0; ring < SmoothRingCount; ring++)
            {
                int nextStart = count;
                for (int i = layerStart; i < layerEnd; i++)
                {
                    int g = _smoothList[i];
                    for (int e = _adjStart[g]; e < _adjStart[g + 1]; e++)
                    {
                        int h = _adj[e];
                        if (!_isMovableGroup[h] || _smoothMark[h]) continue;
                        _smoothMark[h] = true;
                        if (_groupGrabInfluence[g]) _groupGrabInfluence[h] = true;
                        _smoothList[count++] = h;
                    }
                }
                layerStart = layerEnd;
                layerEnd = count;
            }

            _smoothCount = count;
        }

        private void EnsurePrepared(int g)
        {
            if (!_groupPrepared[g]) PrepareGroupSkin(g);
        }

        private void PrepareGroupSkin(int g)
        {
            if (_groupPrepared[g]) return;
            _groupPrepared[g] = true;

            Mat3x4 m = GetGroupSkinMatrix(g);
            _skinX[g] = m.AxisX;
            _skinY[g] = m.AxisY;
            _skinZ[g] = m.AxisZ;

            Vector3 bindPos = BlendedVertex(_posRep[g]);
            Vector3 nativeWorld = m.MultiplyPoint(bindPos);
            _nativeWorld[g] = ToVec(nativeWorld);

            Vector3 n = BlendedNormal(_posRep[g]);
            Vec3f skinnedNormal = _skinX[g] * n.x + _skinY[g] * n.y + _skinZ[g] * n.z;
            float nLen = skinnedNormal.Magnitude;
            if (nLen > 1e-8f)
            {
                _outNormal[g] = skinnedNormal / nLen;
            }
            else
            {
                Vec3f r = ToVec(nativeWorld - _bodyCenter);
                float rLen = r.Magnitude;
                _outNormal[g] = rLen > 1e-8f ? r / rLen : new Vec3f(0f, 1f, 0f);
            }

            Vec3f prev = _prevLocalDelta[g] * _currentDecay;
            if (prev.SqrMagnitude < 1e-20f) prev = Vec3f.Zero;
            _prevLocalDelta[g] = prev;

            Vec3f world = _skinX[g] * prev.X + _skinY[g] * prev.Y + _skinZ[g] * prev.Z;
            if (world.SqrMagnitude < 1e-20f) world = Vec3f.Zero;
            _decayedWorldDelta[g] = world;
        }

        private Mat3x4 GetGroupSkinMatrix(int g)
        {
            float w0 = _groupWeight0[g];
            float w1 = _groupWeight1[g];
            float w2 = _groupWeight2[g];
            float w3 = _groupWeight3[g];

            if (w1 <= 0f && w2 <= 0f && w3 <= 0f)
            {
                return _boneMatrices[_groupBone0[g]];
            }

            Mat3x4 a = _boneMatrices[_groupBone0[g]];
            Mat3x4 b = _boneMatrices[_groupBone1[g]];
            Mat3x4 c = _boneMatrices[_groupBone2[g]];
            Mat3x4 d = _boneMatrices[_groupBone3[g]];

            Mat3x4 m;
            m.M00 = a.M00 * w0 + b.M00 * w1 + c.M00 * w2 + d.M00 * w3;
            m.M01 = a.M01 * w0 + b.M01 * w1 + c.M01 * w2 + d.M01 * w3;
            m.M02 = a.M02 * w0 + b.M02 * w1 + c.M02 * w2 + d.M02 * w3;
            m.M03 = a.M03 * w0 + b.M03 * w1 + c.M03 * w2 + d.M03 * w3;
            m.M10 = a.M10 * w0 + b.M10 * w1 + c.M10 * w2 + d.M10 * w3;
            m.M11 = a.M11 * w0 + b.M11 * w1 + c.M11 * w2 + d.M11 * w3;
            m.M12 = a.M12 * w0 + b.M12 * w1 + c.M12 * w2 + d.M12 * w3;
            m.M13 = a.M13 * w0 + b.M13 * w1 + c.M13 * w2 + d.M13 * w3;
            m.M20 = a.M20 * w0 + b.M20 * w1 + c.M20 * w2 + d.M20 * w3;
            m.M21 = a.M21 * w0 + b.M21 * w1 + c.M21 * w2 + d.M21 * w3;
            m.M22 = a.M22 * w0 + b.M22 * w1 + c.M22 * w2 + d.M22 * w3;
            m.M23 = a.M23 * w0 + b.M23 * w1 + c.M23 * w2 + d.M23 * w3;
            return m;
        }


        private void ProjectRange(int start, int end)
        {
            for (int i = start; i < end; i++)
            {
                int g = _activeList[i];
                if (_groupSoftWeight[g] <= 0f) continue;
                ApplyColliders(g, _currentConfig);
                if (_targetDelta[g].SqrMagnitude >= ContactThresholdSq)
                {
                    _groupHasContact[g] = true;
                }
            }
        }

        private void ProjectSmoothRange(int start, int end)
        {
            for (int i = start; i < end; i++)
            {
                int g = _smoothList[i];
                if (!_isMovableGroup[g]) continue;
                if (_targetDelta[g].SqrMagnitude <= ResidualZeroEpsilonSq) continue;
                ApplyColliders(g, _currentConfig);
            }
        }

        private static bool UseParallelWork(int count)
        {
            return SkirtDeformParallel.Enabled && count >= 1024 && SkirtDeformParallel.WorkerCount > 0;
        }

        private void ApplyColliders(int g, SPCRSkirtConfig cfg)
        {
            EnsurePrepared(g);
            float soft = _groupSoftWeight[g];
            float margin = cfg.SurfaceDeformMargin;
            float maxOffset = _groupGrabInfluence[g]
                ? Mathf.Max(cfg.SurfaceDeformMaxOffset, cfg.GrabMaxVertexOffset)
                : cfg.SurfaceDeformMaxOffset;
            Vec3f outward = _outNormal[g];
            Vec3f pos = _nativeWorld[g] + _targetDelta[g];
            bool skipOuterPushers = IsGrabExcluded(pos, cfg.GrabExcludePushRadius);

            for (int k = 0; k < _frameOuterPusherCount; k++)
            {
                if (skipOuterPushers) break;
                SurfaceColliderInfo col = _frameColliders[k];
                if (OutsideAabb(pos, col, margin)) continue;
                Vec3f push = SkirtSurfaceSolver.ComputeOneSidedPush(
                    pos, outward,
                    ToVec(col.Head), ToVec(col.Tail), col.RadiusHead, col.RadiusTail,
                    margin, soft, maxOffset);
                if (push.SqrMagnitude > 0f)
                {
                    _targetDelta[g] = _targetDelta[g] + push;
                    pos = pos + push;
                }
            }
            ClampMagnitude(ref _targetDelta[g], maxOffset * soft);
            pos = _nativeWorld[g] + _targetDelta[g];

            for (int k = _frameOuterPusherCount; k < _frameColliderCount; k++)
            {
                SurfaceColliderInfo col = _frameColliders[k];
                if (OutsideAabb(pos, col, margin)) continue;
                Vec3f push = SkirtSurfaceSolver.ComputeSurfacePush(
                    pos, ToVec(col.Head), ToVec(col.Tail), col.RadiusHead, col.RadiusTail,
                    margin, soft, maxOffset);
                if (push.SqrMagnitude > 0f)
                {
                    _targetDelta[g] = _targetDelta[g] + push;
                    pos = pos + push;
                }
            }
            ClampMagnitude(ref _targetDelta[g], maxOffset * soft);
        }

        private void SmoothAndMerge(SPCRSkirtConfig cfg)
        {
            int passes = Mathf.Clamp(cfg.SurfaceDeformSmoothPasses, 1, 6);
            float strength = Mathf.Clamp01(cfg.SurfaceDeformSmoothStrength);

            _currentConfig = cfg;
            _currentSmoothStrength = strength;
            bool parallel = UseParallelWork(_smoothCount);

            for (int pass = 0; pass < passes; pass++)
            {
                if (parallel) SkirtDeformParallel.RunRange(_smoothCount, _smoothComputeAction);
                else SmoothComputeRange(0, _smoothCount);
                SmoothWriteRange(0, _smoothCount);
                ReapplyGrabAnchors();

                if (parallel) SkirtDeformParallel.RunRange(_smoothCount, _projectSmoothAction);
                else ProjectSmoothRange(0, _smoothCount);
            }

            for (int i = 0; i < _smoothCount; i++)
            {
                int g = _smoothList[i];
                if (_groupHasContact[g]) continue;
                _targetDelta[g] = SkirtSurfaceSolver.ResolveUncontactedDelta(
                    _targetDelta[g], _decayedWorldDelta[g]);
            }

            for (int i = 0; i < _activeCount; i++)
            {
                int g = _activeList[i];
                if (_smoothMark[g]) continue;
                _targetDelta[g] = _decayedWorldDelta[g];
            }
        }

        private void SmoothComputeRange(int start, int end)
        {
            float s = _currentSmoothStrength;
            float keep = 1f - s;
            for (int i = start; i < end; i++)
            {
                int g = _smoothList[i];
                if (!_isMovableGroup[g]) continue;
                int adjStart = _adjStart[g];
                int adjEnd = _adjStart[g + 1];
                if (adjEnd <= adjStart)
                {
                    _smoothScratch[g] = _targetDelta[g];
                    continue;
                }

                Vec3f average = Vec3f.Zero;
                for (int e = adjStart; e < adjEnd; e++)
                {
                    average += _targetDelta[_adj[e]] * _adjWeight[e];
                }
                _smoothScratch[g] = _targetDelta[g] * keep + average * s;
            }
        }

        private void SmoothWriteRange(int start, int end)
        {
            for (int i = start; i < end; i++)
            {
                int g = _smoothList[i];
                _targetDelta[g] = _smoothScratch[g];
            }
        }

        private void FinalizeUpload(SPCRSkirtConfig cfg)
        {
            _currentConfig = cfg;
            float maxOffset = cfg.SurfaceDeformMaxOffset;
            _candidateCount = 0;
            Array.Clear(_candidateMark, 0, _groupCount);
            Array.Clear(_localDelta, 0, _groupCount);

            for (int g = 0; g < _groupCount; g++)
            {
                if (!_isMovableGroup[g]) continue;

                if (_targetDelta[g].SqrMagnitude <= ResidualZeroEpsilonSq)
                {
                    if (!_isPinchAnchor[g]) _prevLocalDelta[g] = Vec3f.Zero;
                    _localDelta[g] = Vec3f.Zero;
                    continue;
                }
                if (!_candidateMark[g])
                {
                    _candidateMark[g] = true;
                    _candidateList[_candidateCount++] = g;
                }
            }

            ApplyPairFollow();

            if (UseParallelWork(_candidateCount)) SkirtDeformParallel.RunRange(_candidateCount, _finalizeRangeAction);
            else FinalizeRange(0, _candidateCount);

            int finalCount = 0, fallbackCount = 0;
            float maxWorldSq = 0f;
            for (int i = 0; i < _candidateCount; i++)
            {
                int g = _candidateList[i];
                float worldSq = _targetDelta[g].SqrMagnitude;
                if (worldSq > maxWorldSq && !float.IsInfinity(worldSq)) maxWorldSq = worldSq;
                if (_groupUsedInverseFallback[g]) ++fallbackCount;
                if (_localDelta[g].SqrMagnitude > ResidualZeroEpsilonSq)
                {
                    _finalList[finalCount++] = g;
                }
            }

            _hasResidual = finalCount > 0;

            if (finalCount == 0)
            {
                ActiveVertexCount = 0;
                if (_clone != null)
                {
                    UploadOriginalMesh();
                    RestoreBounds();
                }
                Array.Clear(_uploadedLocalDelta, 0, _groupCount);
                EnterRest();
                return;
            }

            if (_workTangents != null && cfg.SurfaceDeformUpdateTangents != _tangentUploaded)
            {
                _forceUploadOnce = true;
            }

            if (_clone != null && SettleSkip())
            {
                State = DeformState.Settled;
                return;
            }

            if (_clone == null) EnsureClone();
            if (_clone == null) return;

            ExpandToVertices(finalCount);
            UpdateSparseNormals(finalCount, cfg);
            UploadWorkMesh(cfg);
            MaxWorldOffsetMm = (float)Math.Sqrt(maxWorldSq) * 1000f;
            InverseFallbackCount = fallbackCount;
            Array.Copy(_localDelta, _uploadedLocalDelta, _groupCount);
            UpdateBounds(HasActiveGrabInput() ? Mathf.Max(maxOffset, cfg.GrabMaxVertexOffset) : maxOffset);

            int activeVertices = 0;
            for (int i = 0; i < finalCount; i++)
            {
                int g = _finalList[i];
                activeVertices += _posRowStart[g + 1] - _posRowStart[g];
            }
            ActiveVertexCount = activeVertices;
            State = DeformState.Active;
        }

        private void BuildSurfacePairs()
        {
            _pairCount = 0;
            if (_groupCount < 2 || _pairOuter == null) return;

            var positions = new Vec3f[_groupCount];
            var normals = new Vec3f[_groupCount];
            Vec3f bindSum = Vec3f.Zero;
            int bindCount = 0;
            for (int g = 0; g < _groupCount; g++)
            {
                Vector3 p = BlendedVertex(_posRep[g]);
                positions[g] = ToVec(p);
                if (_isMovableGroup[g])
                {
                    bindSum = bindSum + positions[g];
                    bindCount++;
                }

                Vector3 n = BlendedNormal(_posRep[g]);
                float len = n.magnitude;
                normals[g] = len > 1e-8f ? ToVec(n / len) : Vec3f.Zero;
            }

            Vec3f insideReference = bindCount > 0 ? bindSum / bindCount : Vec3f.Zero;
            SkirtSurfaceSolver.BuildOppositeNormalPairs(
                positions,
                normals,
                _groupCount,
                _adjStart,
                _adj,
                insideReference,
                0.0001f,
                0.0025f,
                -0.95f,
                _isMovableGroup,
                _pairOuter,
                _pairInner,
                out _pairCount);

            if (_pairCount > 0)
            {
                SpcrSkirtPlugin.Log?.LogInfo(
                    $"[SurfaceDeform] Lining pairs: {_pairCount} group pairs within 0.1-2.5mm with opposite normals.");
            }
        }

        private void ApplyPairFollow()
        {
            if (_pairCount <= 0) return;

            for (int i = 0; i < _pairCount; i++)
            {
                int outer = _pairOuter[i];
                int inner = _pairInner[i];
                if (outer < 0 || inner < 0 || outer == inner) continue;
                if (!_isMovableGroup[outer] || !_isMovableGroup[inner]) continue;

                Vec3f worldDelta = _targetDelta[outer];
                if (worldDelta.SqrMagnitude <= ResidualZeroEpsilonSq) continue;

                EnsurePrepared(inner);
                Vec3f local = SkirtSurfaceSolver.InverseSkin(
                    _skinX[inner], _skinY[inner], _skinZ[inner], worldDelta);
                if (!SkirtSurfaceSolver.IsFinite(local)) continue;

                _targetDelta[inner] = worldDelta;
                _localDelta[inner] = local;
                if (_isPinchAnchor[outer]) _isPinchAnchor[inner] = true;
                if (!_isPinchAnchor[inner]) _prevLocalDelta[inner] = local;
                if (_groupGrabInfluence[outer]) _groupGrabInfluence[inner] = true;

                if (!_candidateMark[inner] && _candidateCount < _candidateList.Length)
                {
                    _candidateMark[inner] = true;
                    _candidateList[_candidateCount++] = inner;
                }
            }
        }

        private void FinalizeRange(int start, int end)
        {
            SPCRSkirtConfig cfg = _currentConfig;
            float maxOffset = cfg.SurfaceDeformMaxOffset;

            for (int i = start; i < end; i++)
            {
                int g = _candidateList[i];
                EnsurePrepared(g);

                float groupMaxOffset = _groupGrabInfluence[g]
                    ? Mathf.Max(maxOffset, cfg.GrabMaxVertexOffset)
                    : maxOffset;
                Vec3f target = _targetDelta[g];
                Vec3f pos = _nativeWorld[g] + target;
                bool corrected = false;
                for (int k = _frameOuterPusherCount; k < _frameColliderCount; k++)
                {
                    SurfaceColliderInfo col = _frameColliders[k];
                    if (OutsideAabb(pos, col, cfg.SurfaceDeformMargin)) continue;
                    Vec3f push = SkirtSurfaceSolver.ComputeSurfacePush(
                        pos, ToVec(col.Head), ToVec(col.Tail), col.RadiusHead, col.RadiusTail,
                        cfg.SurfaceDeformMargin, _groupSoftWeight[g], groupMaxOffset);
                    if (push.SqrMagnitude > 0f)
                    {
                        target = target + push;
                        pos = pos + push;
                        corrected = true;
                    }
                }
                if (corrected) ClampMagnitude(ref target, groupMaxOffset * _groupSoftWeight[g]);

                Vec3f local = SkirtSurfaceSolver.InverseSkin(_skinX[g], _skinY[g], _skinZ[g], target, out bool usedFallback);
                _groupUsedInverseFallback[g] = usedFallback;
                if (!SkirtSurfaceSolver.IsFinite(local)) local = Vec3f.Zero;

                _targetDelta[g] = target;
                _localDelta[g] = local;
                if (!_isPinchAnchor[g]) _prevLocalDelta[g] = local;
            }
        }

        private bool SettleSkip()
        {
            if (_forceUploadOnce)
            {
                _forceUploadOnce = false;
                return false;
            }

            return SkirtSurfaceSolver.ShouldSkipUpload(
                _localDelta, _uploadedLocalDelta, _groupCount, SettleSkipThreshold);
        }

        private void EnsureClone()
        {
            _clone = UnityEngine.Object.Instantiate(_originalMesh);
            _clone.name = _originalMesh.name + " [SPCRSurfaceDeform]";
            _clone.hideFlags = HideFlags.DontSave;
            _clone.MarkDynamic();
            _smr.sharedMesh = _clone;
            _boundsOwned = false;
            _boundsForeign = false;
        }

        private void ExpandToVertices(int finalCount)
        {
            for (int i = 0; i < _posDirtyPrevCount; i++)
            {
                int v = _posDirtyPrev[i];
                _workVertices[v] = _origVertices[v];
            }
            for (int i = 0; i < _nrmDirtyPrevCount; i++)
            {
                int v = _nrmDirtyPrev[i];
                _workNormals[v] = _origNormals[v];
                if (_workTangents != null) _workTangents[v] = _origTangents[v];
            }

            _posDirtyCurCount = 0;
            for (int i = 0; i < finalCount; i++)
            {
                int g = _finalList[i];
                Vector3 delta = ToVector(_localDelta[g]);
                if (delta.sqrMagnitude <= 0f) continue;
                for (int e = _posRowStart[g]; e < _posRowStart[g + 1]; e++)
                {
                    int v = _posRowIdx[e];
                    _workVertices[v] = _origVertices[v] + delta;
                    if (_posDirtyCurCount < _posDirtyCur.Length)
                    {
                        _posDirtyCur[_posDirtyCurCount++] = v;
                    }
                }
            }

            int[] swap = _posDirtyPrev;
            _posDirtyPrev = _posDirtyCur;
            _posDirtyCur = swap;
            int count = _posDirtyPrevCount;
            _posDirtyPrevCount = _posDirtyCurCount;
            _posDirtyCurCount = count;
        }

        private void UpdateSparseNormals(int finalCount, SPCRSkirtConfig cfg)
        {
            if (_normalGroupCount == 0) return;

            _nrmDirtyCurCount = 0;

            for (int a = 0; a < _affectedNormalGroups.Length; a++)
            {
                int ng = _affectedNormalGroups[a];
                _weldWorkCross[ng] = _weldBaseCross[ng];
                _normalGroupDirty[ng] = false;
            }

            for (int m = 0; m < _movedTriCount; m++)
            {
                int t = _movedTris[m];
                int i0 = _triangles[t * 3];
                int i1 = _triangles[t * 3 + 1];
                int i2 = _triangles[t * 3 + 2];

                if (!VertexMoved(i0) && !VertexMoved(i1) && !VertexMoved(i2)) continue;

                Vector3 cross = Vector3.Cross(
                    WorkCrossVertex(i1) - WorkCrossVertex(i0),
                    WorkCrossVertex(i2) - WorkCrossVertex(i0));
                Vector3 deltaCross = cross - _triBaseCross[m];

                int ng0 = _normalWeldGroup[i0];
                int ng1 = _normalWeldGroup[i1];
                int ng2 = _normalWeldGroup[i2];
                _weldWorkCross[ng0] += deltaCross;
                _weldWorkCross[ng1] += deltaCross;
                _weldWorkCross[ng2] += deltaCross;
                _normalGroupDirty[ng0] = true;
                _normalGroupDirty[ng1] = true;
                _normalGroupDirty[ng2] = true;
            }

            bool updateTangents = cfg.SurfaceDeformUpdateTangents && _workTangents != null;
            for (int a = 0; a < _affectedNormalGroups.Length; a++)
            {
                int ng = _affectedNormalGroups[a];
                if (!_normalGroupDirty[ng]) continue;

                Vector3 baseCross = _weldBaseCross[ng];
                Vector3 workCross = _weldWorkCross[ng];
                if (baseCross.sqrMagnitude <= NormalCrossEpsilonSq) continue;

                for (int e = _normalRowStart[ng]; e < _normalRowStart[ng + 1]; e++)
                {
                    int v = _normalRowIdx[e];
                    if (_nrmDirtyCurCount < _nrmDirtyCur.Length)
                    {
                        _nrmDirtyCur[_nrmDirtyCurCount++] = v;
                    }

                    Vec3f seed = ToVec(_origNormals[v]);
                    if (_hasBlendShapes && _blendNormalOffset != null)
                    {
                        seed = seed + _blendNormalOffset[v];
                    }

                    Vec3f desired = seed;
                    if (workCross.sqrMagnitude > NormalCrossEpsilonSq)
                    {
                        Vec3f rotated = SkirtSurfaceSolver.RotateFromTo(
                            seed, ToVec(baseCross), ToVec(workCross));
                        if (SkirtSurfaceSolver.IsFinite(rotated)) desired = rotated;
                    }

                    if (_hasBlendShapes && _blendNormalOffset != null)
                    {
                        desired = desired - _blendNormalOffset[v];
                    }

                    Vector3 nv = ToVector(desired);
                    if (nv.sqrMagnitude <= 0f) nv = _origNormals[v];
                    _workNormals[v] = nv;

                    if (updateTangents)
                    {
                        Vector4 ot = _origTangents[v];
                        Vec3f tangentOut;
                        float wOut;
                        SkirtSurfaceSolver.OrthonormalizeTangent(
                            ToVec(nv), new Vec3f(ot.x, ot.y, ot.z), ot.w, out tangentOut, out wOut);
                        _workTangents[v] = new Vector4(tangentOut.X, tangentOut.Y, tangentOut.Z, wOut);
                    }
                }
            }

            int[] swap = _nrmDirtyPrev;
            _nrmDirtyPrev = _nrmDirtyCur;
            _nrmDirtyCur = swap;
            int count = _nrmDirtyPrevCount;
            _nrmDirtyPrevCount = _nrmDirtyCurCount;
            _nrmDirtyCurCount = count;
        }

        private bool VertexMoved(int v)
        {
            int g = _groupOfVertex[v];
            return g >= 0 && _localDelta[g].SqrMagnitude > ResidualZeroEpsilonSq;
        }

        private void UploadWorkMesh(SPCRSkirtConfig cfg)
        {
            _forceUploadOnce = false;
#if KK
            _clone.vertices = _workVertices;
            _clone.normals = _workNormals;
#else
            _clone.SetVertices(_workVertices);
            _clone.SetNormals(_workNormals);
#endif

            if (_workTangents == null) return;
            if (cfg.SurfaceDeformUpdateTangents)
            {
#if KK
                _clone.tangents = _workTangents;
#else
                _clone.SetTangents(_workTangents);
#endif
                _tangentUploaded = true;
            }
            else if (_tangentUploaded)
            {
#if KK
                _clone.tangents = _workTangents;
#else
                _clone.SetTangents(_workTangents);
#endif
                _tangentUploaded = false;
            }
        }

        private void UploadOriginalMesh()
        {
            if (_clone == null) return;
#if KK
            _clone.vertices = _origVertices;
            _clone.normals = _origNormals;
            if (_origTangents != null) _clone.tangents = _origTangents;
#else
            _clone.SetVertices(_origVertices);
            _clone.SetNormals(_origNormals);
            if (_origTangents != null) _clone.SetTangents(_origTangents);
#endif
            _tangentUploaded = false;
            _forceUploadOnce = false;
        }

        private void UpdateBounds(float maxOffset)
        {
            if (_smr == null || _boundsForeign) return;

            if (_boundsOwned && !BoundsClose(_smr.localBounds, _writtenLocalBounds, 1e-5f))
            {
                _boundsForeign = true;
                _boundsOwned = false;
                return;
            }

            if (!_boundsOwned)
            {
                Bounds current = _smr.localBounds;
                if (!BoundsClose(current, _originalLocalBounds, 1e-5f))
                {
                    _boundsForeign = true;
                    return;
                }
                _boundsOwned = true;
            }

            Bounds expanded = _originalLocalBounds;
            expanded.Expand(maxOffset * 2f);
            _writtenLocalBounds = expanded;
            _smr.localBounds = expanded;
        }

        private void RestoreBounds()
        {
            if (_smr == null || !_boundsOwned || _boundsForeign) return;

            if (!BoundsClose(_smr.localBounds, _writtenLocalBounds, 1e-5f))
            {
                _boundsForeign = true;
                _boundsOwned = false;
                return;
            }

            _smr.localBounds = _originalLocalBounds;
            _boundsOwned = false;
        }

        public void ResyncBones()
        {
            if (!IsValid || _smr == null) return;

            Transform[] bones = _smr.bones;
            if (bones == null || bones.Length != _boneCount) return;
            _bones = bones;
            for (int i = 0; i < _usedBones.Length; i++)
            {
                int b = _usedBones[i];
                Transform tr = _bones[b];
                if (tr == null) continue;
                _boneMatrices[b] = new Mat3x4(tr.localToWorldMatrix * _bindposes[b]);
            }
        }

        public void SetPaused(bool paused)
        {
            if (!IsValid) return;

            if (paused)
            {
                if (!_paused)
                {
                    ClearGrabInputs();
                    UploadOriginalMesh();
                    RestoreOriginalMeshReference();
                    if (_prevLocalDelta != null) Array.Clear(_prevLocalDelta, 0, _groupCount);
                    if (_localDelta != null) Array.Clear(_localDelta, 0, _groupCount);
                    if (_targetDelta != null) Array.Clear(_targetDelta, 0, _groupCount);
                    if (_uploadedLocalDelta != null) Array.Clear(_uploadedLocalDelta, 0, _groupCount);
                    _hasResidual = false;
                    ActiveVertexCount = 0;
                    EnterRest();
                }
                _paused = true;
            }
            else
            {
                _paused = false;
                if (_clone != null && _smr != null && _smr.sharedMesh == _originalMesh)
                {
                    _smr.sharedMesh = _clone;
                }
            }
        }

        private void RestoreOriginalMeshReference()
        {
            if (_smr != null && _clone != null && _smr.sharedMesh == _clone)
            {
                _smr.sharedMesh = _originalMesh;
            }
            RestoreBounds();
        }

        public void MarkOwnershipLost()
        {
            if (!IsValid) return;

            SuspendAndReleaseClone();
            State = DeformState.Suspended;
        }

        public void SuspendAndReleaseClone()
        {
            ClearGrabInputs();
            RestoreOriginalMeshReference();

            if (_clone != null)
            {
                UnityEngine.Object.Destroy(_clone);
                _clone = null;
            }

            _hasResidual = false;
            ActiveVertexCount = 0;
            _forceUploadOnce = false;
            if (_prevLocalDelta != null) Array.Clear(_prevLocalDelta, 0, _prevLocalDelta.Length);
            if (_localDelta != null) Array.Clear(_localDelta, 0, _localDelta.Length);
            if (_uploadedLocalDelta != null) Array.Clear(_uploadedLocalDelta, 0, _uploadedLocalDelta.Length);
            MaxWorldOffsetMm = 0f;
            InverseFallbackCount = 0;
            State = DeformState.Suspended;
        }

        public void Dispose()
        {
            ClearGrabInputs();
            RestoreOriginalMeshReference();

            if (_clone != null)
            {
                UnityEngine.Object.Destroy(_clone);
                _clone = null;
            }

            if (_lease != null)
            {
                _lease.ReleaseDeformer();
                _lease = null;
            }

            _smr = null;
            _chaControl = null;
            _originalMesh = null;
            _bones = null;
            _bindposes = null;
            _origVertices = null;
            _origNormals = null;
            _origTangents = null;
            _triangles = null;
            _softWeight = null;
            _groupOfVertex = null;
            _posRep = null;
            _posRowStart = null;
            _posRowIdx = null;
            _groupSoftWeight = null;
            _isMovableGroup = null;
            _adjStart = null;
            _adj = null;
            _adjWeight = null;
            _normalWeldGroup = null;
            _normalBase = null;
            _normalRowStart = null;
            _normalRowIdx = null;
            _weldBaseCross = null;
            _weldWorkCross = null;
            _movedTris = null;
            _affectedNormalGroups = null;
            _baseCrossTris = null;
            _triBaseCross = null;
            _normalGroupDirty = null;
            _baseCrossTriCount = 0;
            _groupBone = null;
            _groupBone0 = null;
            _groupBone1 = null;
            _groupBone2 = null;
            _groupBone3 = null;
            _groupWeight0 = null;
            _groupWeight1 = null;
            _groupWeight2 = null;
            _groupWeight3 = null;
            _groupHasContact = null;
            _smoothMark = null;
            _smoothList = null;
            _smoothCount = 0;
            _clusterBone = null;
            _clusterOfGroup = null;
            _clusterLocalCenter = null;
            _clusterLocalRadius = null;
            _clusterGroupStart = null;
            _clusterGroupIdx = null;
            _usedBones = null;
            _boneMatrices = null;
            _targetDelta = null;
            _decayedWorldDelta = null;
            _localDelta = null;
            _groupUsedInverseFallback = null;
            MaxWorldOffsetMm = 0f;
            InverseFallbackCount = 0;
            _prevLocalDelta = null;
            _uploadedLocalDelta = null;
            _nativeWorld = null;
            _outNormal = null;
            _skinX = null;
            _skinY = null;
            _skinZ = null;
            _smoothScratch = null;
            _groupActive = null;
            _groupPrepared = null;
            _groupGrabInfluence = null;
            _isPinchAnchor = null;
            _boneAnchorGroup = null;
            _activeList = null;
            _finalList = null;
            _candidateList = null;
            _candidateMark = null;
            _posDirtyPrev = null;
            _posDirtyCur = null;
            _nrmDirtyPrev = null;
            _nrmDirtyCur = null;
            _posDirtyPrevCount = 0;
            _posDirtyCurCount = 0;
            _nrmDirtyPrevCount = 0;
            _nrmDirtyCurCount = 0;
            _tangentUploaded = false;
            _forceUploadOnce = false;
            _pairOuter = null;
            _pairInner = null;
            _pairCount = 0;
            _frameColliders = null;
            _frameColliderCount = 0;
            _activeCount = 0;
            _workVertices = null;
            _workNormals = null;
            _workTangents = null;
            _capturedBlendWeights = null;
            _blendFrameWeights = null;
            _blendOffset = null;
            _blendNormalOffset = null;
            _blendDeltaScratch = null;
            _blendNormalDeltaScratch = null;
            _unityBlendDeltaVLow = null;
            _unityBlendDeltaNLow = null;
            _unityBlendDeltaVHigh = null;
            _unityBlendDeltaNHigh = null;

            _vertexCount = 0;
            _triangleCount = 0;
            _groupCount = 0;
            _normalGroupCount = 0;
            _clusterCount = 0;
            _movedTriCount = 0;
            _hasResidual = false;
            _paused = false;
            _boundsOwned = false;
            _boundsForeign = false;
            ActiveVertexCount = 0;
            State = DeformState.Invalid;
            IsValid = false;
        }

        private bool Fail(string reason)
        {
            string smrName = _smr != null && _smr.gameObject != null ? _smr.gameObject.name : "?";
            int vertexCount = _smr != null && _smr.sharedMesh != null ? _smr.sharedMesh.vertexCount : 0;
            SpcrSkirtPlugin.Log?.LogWarning(
                $"[SurfaceDeform] Initialize skipped '{smrName}' verts={vertexCount}: {reason}");
            Dispose();
            State = DeformState.Invalid;
            return false;
        }

        public static bool MeshNameConflicts(Mesh mesh)
        {
            if (mesh == null) return false;
            if (SkirtSurfaceSolver.IsOwnPluginMeshName(mesh.name)) return false;
            return SkirtSurfaceSolver.IsExternalDeformerMeshName(mesh.name);
        }

        private static bool SphereAabbOverlap(Vector3 center, float radius, Vector3 min, Vector3 max)
        {
            return center.x + radius >= min.x && center.x - radius <= max.x &&
                   center.y + radius >= min.y && center.y - radius <= max.y &&
                   center.z + radius >= min.z && center.z - radius <= max.z;
        }

        private static bool OutsideAabb(Vec3f p, SurfaceColliderInfo col, float margin)
        {
            return p.X < col.AabbMin.x - margin || p.X > col.AabbMax.x + margin ||
                   p.Y < col.AabbMin.y - margin || p.Y > col.AabbMax.y + margin ||
                   p.Z < col.AabbMin.z - margin || p.Z > col.AabbMax.z + margin;
        }

        private static bool BoundsClose(Bounds a, Bounds b, float eps)
        {
            return (a.center - b.center).sqrMagnitude <= eps * eps &&
                   (a.size - b.size).sqrMagnitude <= eps * eps;
        }

        private static bool IsFinite(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsInfinity(v.x)
                && !float.IsNaN(v.y) && !float.IsInfinity(v.y)
                && !float.IsNaN(v.z) && !float.IsInfinity(v.z);
        }

        private static float SmoothStep(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        private static int DominantBone(BoneWeight bw, int boneCount)
        {
            int bone = bw.boneIndex0;
            float w = bw.weight0;
            if (bw.weight1 > w) { w = bw.weight1; bone = bw.boneIndex1; }
            if (bw.weight2 > w) { w = bw.weight2; bone = bw.boneIndex2; }
            if (bw.weight3 > w) { bone = bw.boneIndex3; }
            if (bone < 0 || bone >= boneCount) return 0;
            return bone;
        }

        private static int FindWeldGroup(
            Dictionary<long, List<int>> cells,
            List<Vector3> repPositions,
            Vector3 p,
            float epsilonSq)
        {
            int gx, gy, gz;
            Quantize(p, out gx, out gy, out gz);
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dy = -1; dy <= 1; dy++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        List<int> list;
                        if (!cells.TryGetValue(PackKey(gx + dx, gy + dy, gz + dz), out list)) continue;
                        for (int i = 0; i < list.Count; i++)
                        {
                            int gi = list[i];
                            if ((repPositions[gi] - p).sqrMagnitude < epsilonSq) return gi;
                        }
                    }
                }
            }
            return -1;
        }

        private static void AddCell(Dictionary<long, List<int>> cells, Vector3 p, int group)
        {
            int gx, gy, gz;
            Quantize(p, out gx, out gy, out gz);
            long key = PackKey(gx, gy, gz);
            List<int> list;
            if (!cells.TryGetValue(key, out list))
            {
                list = new List<int>();
                cells[key] = list;
            }
            list.Add(group);
        }

        private static void Quantize(Vector3 p, out int x, out int y, out int z)
        {
            x = Mathf.Clamp(Mathf.RoundToInt(p.x / PositionQuantum), -1048576, 1048575);
            y = Mathf.Clamp(Mathf.RoundToInt(p.y / PositionQuantum), -1048576, 1048575);
            z = Mathf.Clamp(Mathf.RoundToInt(p.z / PositionQuantum), -1048576, 1048575);
        }

        private static long PackKey(int x, int y, int z)
        {
            long ux = (long)(x + 1048576);
            long uy = (long)(y + 1048576);
            long uz = (long)(z + 1048576);
            return (ux << 42) | (uy << 21) | uz;
        }

        private static void ClampMagnitude(ref Vec3f v, float max)
        {
            if (max <= 0f)
            {
                v = Vec3f.Zero;
                return;
            }
            float sq = v.SqrMagnitude;
            if (sq > max * max)
            {
                v = v * (max / (float)Math.Sqrt(sq));
            }
        }

        private static Vec3f ToVec(Vector3 v)
        {
            return new Vec3f(v.x, v.y, v.z);
        }

        private static Vector3 ToVector(Vec3f v)
        {
            return new Vector3(v.X, v.Y, v.Z);
        }
    }
}
