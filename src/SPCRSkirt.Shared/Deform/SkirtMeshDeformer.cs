using System;
using System.Collections.Generic;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace SPCRSkirt.Deform
{
    /// <summary>
    /// 1 つの SMR に対する第 2 層（L2）の表面変形。
    /// 同じ位置の頂点を溶接したグループ単位でコライダーから押し出し、平滑化・裏地の追従・再投影を経て、
    /// ローカル変位へ逆変換した結果を複製メッシュへ転送する。表示と所有権の状態は <see cref="SkirtDeformDisplayState"/> が管理する。
    /// </summary>
    public partial class SkirtMeshDeformer : IDisposable, ISkirtDeformDisplayHost, IClusterSource
    {
        /// <summary>デフォーマの状態。</summary>
        public enum DeformState
        {
            /// <summary>変形なし。元の形状を表示している。</summary>
            Rest,
            /// <summary>変形をアップロードして表示している。</summary>
            Active,
            /// <summary>変形が前回のアップロード内容からほぼ変わらず、転送を省略している。</summary>
            Settled,
            /// <summary>所有権の喪失などで公開を解放した状態。再初期化するまで復帰しない。</summary>
            Suspended,
            /// <summary>未初期化または破棄済み。</summary>
            Invalid
        }

        /// <summary>Grab スロット 1 つ分の変形入力。</summary>
        public struct GrabDeformInput
        {
            /// <summary>明示指定されたアンカーグループ番号。指定がなければ -1。</summary>
            public int AnchorGroup;
            /// <summary>入力の世代。古い入力による上書きを防ぐために使う。</summary>
            public int Generation;
            /// <summary>有効な入力か。</summary>
            public bool Valid;
            /// <summary>つかんでいるボーンのワールド座標。</summary>
            public Vector3 BonePosition;
            /// <summary>引き寄せ先のワールド座標。</summary>
            public Vector3 TargetPosition;
            /// <summary>Grab の強さ（0..1）。</summary>
            public float Weight;
            /// <summary>つまみの尖りの強さ（0..1）。</summary>
            public float PinchSharpness;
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
        private SkirtClusterBoundsLogic _clusterBounds;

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
        // L2 診断用の作業領域。計測中の Step 内でのみ有効（メインスレッド専用）。
        private bool _diagTiming;
        /// <summary>
        /// 所有する L1 Controller と経過時間を突き合わせる領域。診断が有効な間、マネージャが <see cref="Step"/> の直前に設定する。
        /// 診断が無効なら参照しない。
        /// </summary>
        internal SkirtLayerClock LayerClock;
        private long _diagCullTicks, _diagPrepareTicks, _diagSmoothTicks, _diagFinalizeTicks, _diagUploadTicks;
        private float _currentDecay;

        private Vector3[] _workVertices;
        private Vector3[] _workNormals;
        private Vector4[] _workTangents;

        private bool _hasBlendShapes;
        private int _blendShapeCount;
        private float[] _capturedBlendWeights;
        private float[][] _blendFrameWeights;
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
        private readonly SkirtDeformDisplayState _displayState = new SkirtDeformDisplayState();
        private int _pendingFinalCount;
        private float _pendingMaxWorldSq;
        private int _pendingFallbackCount;
        private float _pendingMaxOffset;
        private int[] _pairOuter;
        private int[] _pairInner;
        private int _pairCount;
        private SPCRSkirtConfig _currentConfig;
        private float _currentSmoothStrength;

        private Bounds _originalLocalBounds;
        private Bounds _writtenLocalBounds;
        private bool _boundsOwned;
        private bool _boundsForeign;
        private Vector3 _bodyCenter;
        private bool _hasCharacterOwner;
        private bool _isRegistered;
        private string _cachedSmrName = string.Empty;
        private string _suspendReason = string.Empty;

        /// <summary>初期化済みで、公開が有効か。</summary>
        public bool IsValid { get { return _displayState.IsValid; } }
        /// <summary>現在の状態。</summary>
        public DeformState State { get { return ToDeformState(_displayState.Phase); } }
        /// <summary>初期化時に記録した SMR の GameObject 名。</summary>
        public string CachedRendererName { get { return _cachedSmrName; } }
        /// <summary>休止した理由の識別文字列。休止していなければ空文字。</summary>
        public string SuspendReason { get { return _suspendReason; } }
        /// <summary>メッシュ公開の枠を確保した、有効なリースを保持しているか。</summary>
        public bool HasActiveReservation { get { return _lease != null && _lease.IsActive; } }
        /// <summary><see cref="SkirtSurfaceDeformManager"/> に登録中か。</summary>
        internal bool IsRegistered { get { return _isRegistered; } }
        /// <summary>マネージャへの登録状態を設定する。</summary>
        internal void SetRegistered(bool registered) { _isRegistered = registered; }
        /// <summary>L2 の設定が有効だと仮定した場合に、変形を実行できる状態か。</summary>
        public bool IsOperational { get { return IsOperationalFor(true); } }

        /// <summary>
        /// 変形を実行できる状態か。登録・リース・表示状態・SMR と所有キャラの表示・使用ボーンの生存をすべて確認する。
        /// 負荷の大きいボーンの走査は、ほかの条件を満たした場合だけ行う。
        /// </summary>
        /// <param name="effectiveLayer2Enabled">設定上、L2 が実効的に有効か。</param>
        public bool IsOperationalFor(bool effectiveLayer2Enabled)
        {
            if (!effectiveLayer2Enabled || !_isRegistered || !HasActiveReservation ||
                !_displayState.IsValid || _displayState.IsPaused ||
                _displayState.Phase == DeformDisplayPhase.Suspended ||
                _displayState.Phase == DeformDisplayPhase.Invalid)
            {
                return false;
            }
            if (_smr == null || !_smr.enabled || _smr.gameObject == null || !_smr.gameObject.activeInHierarchy)
            {
                return false;
            }
            if (!IsOwnerVisible())
            {
                return false;
            }
            return SkirtLayer2Diagnostics.IsDeformerOperational(
                true,
                true,
                true,
                true,
                false,
                _displayState.Phase,
                true,
                true,
                true,
                true,
                HasAllUsedBonesAlive());
        }

        /// <summary>頂点が参照する全ボーンが生存し、関連する配列の長さが一致しているか。</summary>
        public bool HasAllUsedBonesAlive()
        {
            var bones = _bones;
            var poses = _bindposes;
            var used = _usedBones;
            var matrices = _boneMatrices;
            if (bones == null || poses == null || used == null || matrices == null) return false;
            if (bones.Length != poses.Length || poses.Length != matrices.Length) return false;
            for (int i = 0; i < used.Length; i++)
            {
                int b = used[i];
                if ((uint)b >= (uint)bones.Length || bones[b] == null) return false;
            }
            return true;
        }

        /// <summary>変形を実行できない理由を診断用の文字列で返す。</summary>
        /// <param name="effectiveLayer2Enabled">設定上、L2 が実効的に有効か。</param>
        internal string DescribeNonOperationalReason(bool effectiveLayer2Enabled)
        {
            bool smrAlive = _smr != null;
            bool smrEnabled = smrAlive && _smr.enabled;
            bool smrActive = smrEnabled && _smr.gameObject != null && _smr.gameObject.activeInHierarchy;
            return SkirtLayer2Diagnostics.DescribeNonOperationalReason(
                effectiveLayer2Enabled,
                _isRegistered,
                HasActiveReservation,
                _displayState.IsValid,
                _displayState.IsPaused,
                _displayState.Phase,
                smrAlive,
                smrEnabled,
                smrActive,
                IsOwnerVisible(),
                HasAllUsedBonesAlive(),
                _suspendReason);
        }

        /// <summary>所有キャラが表示中か。所有キャラを持たない場合は true。</summary>
        private bool IsOwnerVisible()
        {
            return !_hasCharacterOwner || (_chaControl != null && _chaControl.visibleAll);
        }

        /// <summary>SMR が有効で、所有キャラも表示中か。</summary>
        private bool IsRendererAndOwnerVisible()
        {
            return _smr != null && _smr.enabled && _smr.gameObject != null &&
                _smr.gameObject.activeInHierarchy && IsOwnerVisible();
        }
        /// <summary>メッシュの頂点数。</summary>
        public int VertexCount { get { return _vertexCount; } }
        /// <summary>位置で溶接した頂点グループ数。</summary>
        public int GroupCount { get { return _groupCount; } }
        /// <summary>カリングに使うクラスタ数。</summary>
        public int ClusterCount { get { return _clusterBounds != null ? _clusterBounds.ClusterCount : 0; } }
        /// <summary>直近のアップロードで変形していた頂点数。</summary>
        public int ActiveVertexCount { get; private set; }
        /// <summary>対象の SMR。</summary>
        public SkinnedMeshRenderer Renderer { get { return _smr; } }
        /// <summary>変形用の複製メッシュを保持しているか。</summary>
        public bool IsCloneActive { get { return _clone != null; } }
        /// <summary>変形用の複製メッシュ。なければ null。</summary>
        public Mesh CloneMesh { get { return _clone; } }
        /// <summary>前回の確定時点で変形が残っているか。</summary>
        public bool HasResidual { get { return _displayState.HasResidual; } }
        /// <summary>一時停止中か。</summary>
        public bool IsPaused { get { return _displayState.IsPaused; } }
        /// <summary>複製メッシュに変形済みの内容が入っているか。</summary>
        public bool MeshHasNonZeroUpload { get { return _displayState.MeshHasNonZeroUpload; } }
        /// <summary>非表示中のリセット要求により、再表示時の表示復元を保留しているか。</summary>
        public bool PendingDisplayReset { get { return _displayState.PendingDisplayReset; } }
        /// <summary>作業配列に前回の変形が残り、次の展開時に元の値へ戻す必要があるか。</summary>
        public bool DirtyVertsPendingRestore { get { return _displayState.DirtyVertsPendingRestore; } }
        /// <summary>変形結果をアップロードした回数。</summary>
        public long WorkUploads { get { return _displayState.WorkUploads; } }
        /// <summary>元の形状を複製メッシュへ書き戻した回数。</summary>
        public long OriginalUploads { get { return _displayState.OriginalUploads; } }
        /// <summary>変化が小さくアップロードを省略した回数。</summary>
        public long SettleSkips { get { return _displayState.SettleSkips; } }
        /// <summary>変形のない状態が続き、表示の復元を省略した回数。</summary>
        public long RestSkips { get { return _displayState.RestSkips; } }
        /// <summary>直近のアップロードにおけるワールド変位の最大値（ミリメートル）。</summary>
        public float MaxWorldOffsetMm { get; private set; }
        /// <summary>直近のアップロードで、逆スキニングに正則化を使ったグループ数。</summary>
        public int InverseFallbackCount { get; private set; }

        /// <summary>内部の表示段階を、公開用の状態へ変換する。</summary>
        private static DeformState ToDeformState(DeformDisplayPhase phase)
        {
            switch (phase)
            {
                case DeformDisplayPhase.Rest: return DeformState.Rest;
                case DeformDisplayPhase.Active: return DeformState.Active;
                case DeformDisplayPhase.Settled: return DeformState.Settled;
                case DeformDisplayPhase.Suspended: return DeformState.Suspended;
                default: return DeformState.Invalid;
            }
        }

        /// <summary>現在のローカル変位の最大値（ミリメートル）。取得のたびに全グループを走査する。</summary>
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

        /// <summary>
        /// 検証済みのメッシュ情報から、溶接グループ・隣接関係・クラスタ・裏地ペアなどの変形用データを構築する。
        /// 以前の状態は先に破棄する。失敗した場合は警告をログに残し、未初期化の状態へ戻す。
        /// </summary>
        /// <param name="smr">対象の SMR。</param>
        /// <param name="snapshot">変形元メッシュの検証済みデータ。</param>
        /// <param name="drivenSkirtBones">物理で動くスカートのボーン。このウェイトを持つ頂点を変形の対象とする。</param>
        /// <param name="chaControl">所有キャラ。キャラに属さない場合は null。</param>
        /// <returns>変形できる状態になった場合は true。</returns>
        internal bool Initialize(SkinnedMeshRenderer smr, SkirtSmrSnapshot snapshot,
            HashSet<Transform> drivenSkirtBones, ChaControl chaControl)
        {
            Dispose();
            _smr = smr;
            _chaControl = chaControl;
            _hasCharacterOwner = !ReferenceEquals(chaControl, null) && chaControl != null;
            _cachedSmrName = smr != null && smr.gameObject != null ? smr.gameObject.name : "?";
            _suspendReason = string.Empty;
            var mesh = _originalMesh = snapshot.Mesh;
            var bones = snapshot.Bones;
            var bindposes = snapshot.Bindposes;
            var vertices = snapshot.Vertices;
            var normals = snapshot.Normals;
            var triangles = snapshot.Triangles;
            var boneWeights = snapshot.Weights;
            int vertexCount = vertices.Length;
            _bones = bones;
            _bindposes = bindposes;
            _boneCount = bones.Length;
            _vertexCount = vertexCount;
            _triangles = triangles;
            _triangleCount = triangles.Length / 3;
            _origVertices = vertices;
            _origNormals = normals;
            _origTangents = snapshot.Tangents;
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
            BuildUsedBones(snapshot.Used);
            BuildBoneAnchorGroups();

            _boneMatrices = new Mat3x4[_boneCount];
            if (!UpdateBoneMatrices()) return Fail("invalid initial bone matrix");

            AllocateWorkArrays();
            BuildSurfacePairs();

            _boundsOwned = false;
            _boundsForeign = false;
            MaxWorldOffsetMm = 0f;
            InverseFallbackCount = 0;
            ActiveVertexCount = 0;
            _displayState.InitializeReady();
            return true;
        }

        /// <summary>グループ単位と頂点単位の作業配列、および並列処理用のデリゲートを事前に確保する。</summary>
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

        /// <summary>
        /// 可動頂点と、それを含む三角形の頂点を対象に、同じ位置の頂点を 1 つのグループへ溶接する。
        /// 代表頂点には、法線が最も外側を向く頂点を選ぶ。可動の度合いはグループ内の最大値とする。
        /// </summary>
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

        /// <summary>全グループの所属頂点数の合計を返す。</summary>
        private static int CountMembers(List<List<int>> members)
        {
            int n = 0;
            for (int i = 0; i < members.Count; i++) n += members[i].Count;
            return n;
        }

        /// <summary>
        /// 同じ位置にあり、法線の角度差が 30 度以内の頂点を法線用グループへ溶接する。
        /// あわせて、変形の影響を受ける三角形と、法線更新の基準になる外積の合計を求める。
        /// </summary>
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

        /// <summary>グループの代表頂点のボーンウェイトを保存する。</summary>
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

            _groupBone0[g] = b0;
            _groupBone1[g] = b1;
            _groupBone2[g] = b2;
            _groupBone3[g] = b3;
            _groupWeight0[g] = w0;
            _groupWeight1[g] = w1;
            _groupWeight2[g] = w2;
            _groupWeight3[g] = w3;
        }

        /// <summary>代表頂点のボーンウェイトを保存し、カリング用のクラスタ境界を構築する。D3 で採用した、影響する全ボーンの境界箱を使う方式とする。</summary>
        private void BuildClusters(BoneWeight[] boneWeights)
        {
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
                CaptureGroupWeights(g, bw);
            }

            _clusterBounds = new SkirtClusterBoundsLogic(ClusterCullMode.AllInfluences, this, _isMovableGroup);
        }

        /// <summary>グループの正規化済みボーンウェイト。</summary>
        CleanupBoneWeight IClusterSource.Weights(int g)
        {
            return new CleanupBoneWeight {
                BoneIndex0 = _groupBone0[g], BoneIndex1 = _groupBone1[g],
                BoneIndex2 = _groupBone2[g], BoneIndex3 = _groupBone3[g],
                Weight0 = _groupWeight0[g], Weight1 = _groupWeight1[g],
                Weight2 = _groupWeight2[g], Weight3 = _groupWeight3[g] };
        }

        /// <summary>BlendShape 適用後、スキニング前のグループ代表点（メッシュローカル座標）。</summary>
        Vec3f IClusterSource.LocalPoint(int g)
        {
            return ToVec(BlendedVertex(_posRep[g]));
        }

        /// <summary>スキニング後のグループ代表点（ワールド座標）。</summary>
        Vec3f IClusterSource.MixedWorldPoint(int g)
        {
            // 位置だけを求める。ここでグループを準備すると、PrepareActiveGroups より前に残留変位が減衰してしまう。
            return ToVec(GetGroupSkinMatrix(g).MultiplyPoint(BlendedVertex(_posRep[g])));
        }

        /// <summary>ボーンのスキニング行列を、3 軸と平行移動の列ベクトルで返す。</summary>
        void IClusterSource.BoneAxes(int bone, out Vec3f x, out Vec3f y, out Vec3f z, out Vec3f t)
        {
            Mat3x4 m = _boneMatrices[bone];
            x = m.AxisX;
            y = m.AxisY;
            z = m.AxisZ;
            t = new Vec3f(m.M03, m.M13, m.M23);
        }

        /// <summary>指定したワールド座標の AABB が、このフレームのいずれかのコライダーの AABB と重なるか。</summary>
        bool IClusterSource.OverlapsCollider(Vec3f min, Vec3f max)
        {
            for (int i = 0; i < _frameColliderCount; i++)
            {
                SurfaceColliderInfo col = _frameColliders[i];
                if (max.X >= col.AabbMin.x && min.X <= col.AabbMax.x &&
                    max.Y >= col.AabbMin.y && min.Y <= col.AabbMax.y &&
                    max.Z >= col.AabbMin.z && min.Z <= col.AabbMax.z) return true;
            }
            return false;
        }

        /// <summary>頂点が参照するボーンの番号一覧を作る。</summary>
        private void BuildUsedBones(bool[] used)
        {
            int n = 0;
            for (int b = 0; b < _boneCount; b++) if (used[b]) n++;
            _usedBones = new int[n];
            int k = 0;
            for (int b = 0; b < _boneCount; b++) if (used[b]) _usedBones[k++] = b;
        }

        /// <summary>BlendShape の作業領域を確保し、現在の重みによる変位を求める。</summary>
        private void InitializeBlendShapes()
        {
            int vc = _vertexCount;
            _capturedBlendWeights = new float[_blendShapeCount];
            // フレームの重みは変形元メッシュに固有の値。Step 中に変わるのは、SMR 側の重みだけである。
            _blendFrameWeights = new float[_blendShapeCount][];
            for (int s = 0; s < _blendShapeCount; s++)
            {
                int fc = _originalMesh.GetBlendShapeFrameCount(s);
                var keys = _blendFrameWeights[s] = new float[fc];
                for (int f = 0; f < fc; f++) keys[f] = _originalMesh.GetBlendShapeFrameWeight(s, f);
            }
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

        /// <summary>
        /// BlendShape の重みが変わった場合に、頂点と法線の変位を計算し直す。
        /// 更新後は、クラスタ境界と法線の基準も再構築する。
        /// </summary>
        /// <param name="force">重みの変化にかかわらず計算し直すか。</param>
        /// <returns>計算し直した場合は true。</returns>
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

                float[] keys = _blendFrameWeights[s];
                int lower;
                int upper;
                float mix;
                if (!SkirtSurfaceSolver.ResolveBlendFrame(
                    keys, keys.Length, weight, out lower, out upper, out mix))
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

            _clusterBounds?.Refit(this);
            RebuildBlendBaselines();
            return true;
        }

        /// <summary>BlendShape 適用後の形状から、法線更新の基準になる外積を求め直す。</summary>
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

        /// <summary>BlendShape 適用後の頂点座標（表面変形は含まない）。</summary>
        private Vector3 BlendedVertex(int v)
        {
            if (!_hasBlendShapes || _blendOffset == null) return _origVertices[v];
            return _origVertices[v] + ToVector(_blendOffset[v]);
        }

        /// <summary>BlendShape 適用後の法線（表面変形は含まない）。正規化していない。</summary>
        private Vector3 BlendedNormal(int v)
        {
            if (!_hasBlendShapes || _blendNormalOffset == null) return _origNormals[v];
            return _origNormals[v] + ToVector(_blendNormalOffset[v]);
        }

        /// <summary>表面変形と BlendShape をどちらも適用した頂点座標。法線更新の外積計算に使う。</summary>
        private Vector3 WorkCrossVertex(int v)
        {
            if (!_hasBlendShapes || _blendOffset == null) return _workVertices[v];
            return _workVertices[v] + ToVector(_blendOffset[v]);
        }

        /// <summary>
        /// Grab スロットの入力を設定する。保持中の有効な入力より古い世代は無視し、
        /// 無効・有限値でない・強さが微小のいずれかに該当する入力はスロットを空にする。
        /// </summary>
        /// <param name="slot">Grab スロット番号。</param>
        /// <param name="generation">入力の世代。</param>
        /// <param name="valid">有効な入力か。</param>
        /// <param name="bone">つかんでいるボーン。</param>
        /// <param name="explicitChain">チェーンが明示指定されているか。true ならボーンに対応するグループをアンカーとし、対応がない場合や false の場合は引き寄せ先に最も近いグループを使う。</param>
        /// <param name="resolvedTarget">引き寄せ先のワールド座標。</param>
        /// <param name="weight">Grab の強さ。</param>
        /// <param name="pinchSharpness">つまみの尖りの強さ。</param>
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

        /// <summary>指定したスロットの入力とアンカーを空にする。</summary>
        public void ClearGrabInput(int slot)
        {
            if ((uint)slot >= MaxGrabInputs) return;
            if (_grabInputs[slot].Valid) _displayState.NoteGrabCleared();
            _grabInputs[slot] = default;
            _grabAnchorGroup[slot] = -1;
            _grabAnchorLocked[slot] = false;
            _grabAnchorPinchDelta[slot] = Vec3f.Zero;
            _grabAnchorPinchActive[slot] = false;
            while (_grabInputCount > 0 && !_grabInputs[_grabInputCount - 1].Valid) --_grabInputCount;
        }

        /// <summary>全スロットの入力とアンカーを空にする。</summary>
        public void ClearGrabInputs()
        {
            for (int i = 0; i < MaxGrabInputs; ++i) ClearGrabInput(i);
        }

        /// <summary>ボーンに対応するアンカーグループ番号を返す。対応がない場合や未初期化の場合は -1。</summary>
        public int ResolveAnchorGroupForBone(Transform bone)
        {
            if (!IsValid || bone == null || _bones == null || _boneAnchorGroup == null) return -1;

            for (int b = 0; b < _boneCount; b++)
            {
                if (ReferenceEquals(_bones[b], bone)) return _boneAnchorGroup[b];
            }
            return -1;
        }

        /// <summary>
        /// ボーンごとに、Grab のアンカーにする可動グループを決める。
        /// ウェイトが最大のグループを選び、同程度ならバインド位置に近い方を優先する。ウェイトを持つグループがなければ、最も近いグループを使う。
        /// </summary>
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

        /// <summary>グループが指定したボーンから受けるウェイトの合計を返す。</summary>
        private float GroupWeightForBone(int g, int bone)
        {
            float weight = 0f;
            if (_groupBone0[g] == bone) weight += _groupWeight0[g];
            if (_groupBone1[g] == bone) weight += _groupWeight1[g];
            if (_groupBone2[g] == bone) weight += _groupWeight2[g];
            if (_groupBone3[g] == bone) weight += _groupWeight3[g];
            return weight;
        }

        /// <summary>L1 と同期しない単独運用で、変形を 1 フレーム分進める。減衰時間は <paramref name="dt"/> と録画設定から求める。</summary>
        /// <param name="colliders">このフレームのコライダー。先頭に OuterPusher を並べる。</param>
        /// <param name="colliderCount">有効なコライダー数。</param>
        /// <param name="outerPusherCount">先頭に並ぶ OuterPusher の件数。</param>
        /// <param name="cfg">変形に使う設定。null なら何もしない。</param>
        /// <param name="dt">前フレームからの経過時間（秒）。</param>
        /// <param name="forceResetResidual">残留変形をリセットするか。非表示中の要求は、再表示時まで保留する。</param>
        public void Step(SurfaceColliderInfo[] colliders, int colliderCount, int outerPusherCount, SPCRSkirtConfig cfg, float dt, bool forceResetResidual)
        {
            Step(colliders, colliderCount, outerPusherCount, cfg, dt, forceResetResidual, false, 0f);
        }

        /// <summary>
        /// 変形を 1 フレーム分進める。診断が有効な場合は、処理段階ごとの時間も記録する。
        /// L1 と同期する場合、0 秒では残留変形の減衰だけが止まり、接触・Grab・平滑化・表示の更新は続く。
        /// </summary>
        /// <param name="colliders">このフレームのコライダー。先頭に OuterPusher を並べる。</param>
        /// <param name="colliderCount">有効なコライダー数。</param>
        /// <param name="outerPusherCount">先頭に並ぶ OuterPusher の件数。</param>
        /// <param name="cfg">変形に使う設定。null なら何もしない。</param>
        /// <param name="dt">前フレームからの経過時間（秒）。L1 と同期する場合は使わない。</param>
        /// <param name="forceResetResidual">残留変形をリセットするか。非表示中の要求は、再表示時まで保留する。</param>
        /// <param name="hasL1Time">L1 が進めた時間と同期するか。</param>
        /// <param name="l1Seconds">L1 が進めた有限・非負の時間（秒）。上下限を掛けず、そのまま減衰に使う。</param>
        public void Step(SurfaceColliderInfo[] colliders, int colliderCount, int outerPusherCount, SPCRSkirtConfig cfg, float dt,
            bool forceResetResidual, bool hasL1Time, float l1Seconds)
        {
            var diag = SkirtLayer2Diagnostics.Recorder;
            if (!diag.Enabled)
            {
                StepCore(colliders, colliderCount, outerPusherCount, cfg, dt, forceResetResidual, hasL1Time, l1Seconds);
                return;
            }

            // メインスレッド側の段階別時間だけを計測する。並列処理の区間は、完了待ちまで含めて測る。
            int session = diag.Session;
            _diagCullTicks = _diagPrepareTicks = _diagSmoothTicks = _diagFinalizeTicks = _diagUploadTicks = 0;
            _diagTiming = true;
            try
            {
                StepCore(colliders, colliderCount, outerPusherCount, cfg, dt, forceResetResidual, hasL1Time, l1Seconds);
            }
            finally
            {
                _diagTiming = false;
                diag.AddDeformerBreakdown(session, _diagCullTicks, _diagPrepareTicks, _diagSmoothTicks,
                    _diagFinalizeTicks, _diagUploadTicks);
            }
        }

        /// <summary>
        /// 1 フレーム分の変形処理の本体。所有権と表示の確認、BlendShape とボーン行列の更新、カリングを行い、
        /// 対象があれば投影・平滑化・確定へ進む。対象も残留変形もなければ、元の表示へ戻して終える。
        /// </summary>
        private void StepCore(SurfaceColliderInfo[] colliders, int colliderCount, int outerPusherCount, SPCRSkirtConfig cfg, float dt,
            bool forceResetResidual, bool hasL1Time, float l1Seconds)
        {
            if (cfg == null) return;

            bool visible = IsRendererAndOwnerVisible();
            // 定常状態ではメッシュの同一性だけを確認する。所有権の確認と非表示中のリセットは、表示判定で終了する前に行う。
            StepGateOutcome gate = _displayState.BeginStep(this, visible, forceResetResidual);
            if (gate != StepGateOutcome.Proceed && gate != StepGateOutcome.ProceedAfterPendingReset)
                return;

            bool resetJustRan = gate == StepGateOutcome.ProceedAfterPendingReset;

            if (_hasBlendShapes && UpdateBlendShapeOffsets(false))
            {
                _displayState.NoteBlendShapeChanged();
            }

            _bodyCenter = _chaControl != null
                ? _chaControl.transform.position
                : (_smr != null ? _smr.transform.position : _bodyCenter);

            if (!UpdateBoneMatrices())
            {
                SuspendAndReleaseClone(HasAllUsedBonesAlive() ? "non-finite-bone-matrix" : "missing-used-bone");
                return;
            }
            SyncGrabAnchors();
            _frameColliders = colliders;
            _frameColliderCount = colliderCount;
            _frameOuterPusherCount = Mathf.Clamp(outerPusherCount, 0, colliderCount);

            long mark = _diagTiming ? Stopwatch.GetTimestamp() : 0L;
            int activeCount = CullGroups(cfg);
            _activeCount = activeCount;
            if (_diagTiming)
            {
                _diagCullTicks = Stopwatch.GetTimestamp() - mark;
                SkirtLayer2Diagnostics.Recorder.Count(Layer2Counter.ActiveGroupsSum, activeCount);
                SkirtLayer2Diagnostics.Recorder.Count(Layer2Counter.CulledClustersSum, _clusterBounds.LastCulledClusterCount);
            }
            if (activeCount == 0 && !_displayState.HasResidual)
            {
                if (!resetJustRan)
                {
                    ResetDisplayToOriginalIfNeeded(true);
                }
                return;
            }

            float effDt = hasL1Time ? l1Seconds : SkirtSurfaceSolver.ResolveEffectiveDt(Time.captureFramerate, dt);

            if (!_diagTiming)
            {
                PrepareActiveGroups(activeCount, effDt, cfg);
                SmoothAndMerge(cfg);
                FinalizeUpload(cfg, !resetJustRan);
                return;
            }

            mark = Stopwatch.GetTimestamp();
            PrepareActiveGroups(activeCount, effDt, cfg);
            LayerClock?.NoteL2(effDt);
            long now = Stopwatch.GetTimestamp();
            _diagPrepareTicks = now - mark;
            mark = now;
            SmoothAndMerge(cfg);
            now = Stopwatch.GetTimestamp();
            _diagSmoothTicks = now - mark;
            mark = now;
            long uploadBefore = _diagUploadTicks;
            FinalizeUpload(cfg, !resetJustRan);
            // メッシュの転送時間は Upload だけに計上し、Finalize には重複して含めない。
            _diagFinalizeTicks = Stopwatch.GetTimestamp() - mark - (_diagUploadTicks - uploadBefore);
            SkirtLayer2Diagnostics.Recorder.Count(Layer2Counter.CandidateGroupsSum, _candidateCount);
        }

        /// <summary>使用ボーンのスキニング行列を更新する。ボーンの消失や有限値でない行列を検出した場合は false を返す。</summary>
        private bool UpdateBoneMatrices()
        {
            return Mat3x4.UpdateBoneMatrices(_bones, _bindposes, _usedBones, _boneMatrices);
        }

        /// <summary>有効な強さの Grab 入力があるか。</summary>
        private bool HasActiveGrabInput()
        {
            for (int i = 0; i < _grabInputCount; i++)
            {
                if (_grabInputs[i].Weight > GrabWeightEpsilon) return true;
            }
            return false;
        }

        /// <summary>
        /// 各 Grab 入力のアンカーグループを確定する。
        /// 明示指定を優先し、なければ固定済みのアンカーを維持する。どちらもなければ、引き寄せ先に最も近いグループを選んで固定する。
        /// </summary>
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

        /// <summary>現在の姿勢で、指定した点に最も近い可動グループを返す。なければ -1。</summary>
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

        /// <summary>指定した点が、いずれかの Grab の引き寄せ先から指定半径内にあるか。この範囲では OuterPusher の押し込みを無効にする。</summary>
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

        /// <summary>
        /// Grab のアンカーグループへ、引き寄せ先に向かう尖り（つまみ）の変位を加える。
        /// 引き寄せ量は、強さと尖りの設定を掛けて決め、設定上の最大変位で制限する。
        /// </summary>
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

                // 複数のボーンが同じ溶接グループに対応する場合がある。変位を加える前に、採用する入力を 1 つに絞る。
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
                // 減衰用の残留変位には、通常の接触による変位だけを残す。つまみの変位は、
                // 確定したボーン姿勢から毎フレーム作り直し、解除したら直ちに消えなければならない。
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

        /// <summary>平滑化で崩れたアンカーグループの変位を、つまみの変位へ戻す。</summary>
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

        /// <summary>
        /// コライダーに触れ得るグループ、Grab のアンカー、残留変位のあるグループを処理対象として一覧にする。
        /// </summary>
        /// <returns>処理対象のグループ数。</returns>
        private int CullGroups(SPCRSkirtConfig cfg)
        {
            bool anyMarked = _clusterBounds.MarkCandidates(this, _isMovableGroup, _groupActive,
                _frameColliderCount, cfg.SurfaceDeformMargin + 0.02f);

            for (int i = 0; i < _grabInputCount; i++)
            {
                if (_grabInputs[i].Weight <= GrabWeightEpsilon) continue;
                int g = _grabAnchorGroup[i];
                if (g >= 0 && g < _groupCount && _isMovableGroup[g])
                {
                    SkirtClusterBoundsLogic.Mark(_groupActive, g, ref anyMarked);
                }
            }

            // 接触・Grab 入力・前フレーム残留のすべてが無い Rest 待機時は、
            // Array.Clear と _groupCount 全体の走査をショートサーキットする（Backlog-3）。
            if (SkirtSurfaceSolver.ShouldShortCircuitGroupCull(anyMarked, _displayState.HasResidual))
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

        /// <summary>
        /// 処理対象のグループを初期化し、残留変位の減衰、コライダーからの押し出し、Grab のつまみを適用する。
        /// 最後に、平滑化の対象を決める。
        /// </summary>
        private void PrepareActiveGroups(int activeCount, float effDt, SPCRSkirtConfig cfg)
        {
            _currentDecay = SkirtSurfaceSolver.SanitizeDecay(Mathf.Exp(-cfg.SurfaceDeformReturnSpeed * effDt), effDt);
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

        /// <summary>接触または残留変位のあるグループと、そこから隣接 2 周分の可動グループを平滑化の対象にする。Grab の影響も隣へ広げる。</summary>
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

        /// <summary>グループの姿勢情報がこのフレームで未計算なら計算する。</summary>
        private void EnsurePrepared(int g)
        {
            if (!_groupPrepared[g]) PrepareGroupSkin(g);
        }

        /// <summary>グループのスキニング軸・ワールド座標・外向き法線を求め、残留変位を 1 フレーム分減衰させる。1 フレームに 1 回だけ実行する。</summary>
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

        /// <summary>グループのボーンウェイトで合成したスキニング行列を返す。</summary>
        private Mat3x4 GetGroupSkinMatrix(int g)
        {
            return Mat3x4.GetGroupSkinMatrix(_boneMatrices,
                _groupBone0[g], _groupBone1[g], _groupBone2[g], _groupBone3[g],
                _groupWeight0[g], _groupWeight1[g], _groupWeight2[g], _groupWeight3[g]);
        }


        /// <summary>最初の投影直後の接触状態を記録するフック。リンク元のオフラインテストが実装しない限り、呼び出しごとコンパイルから除かれる。</summary>
        partial void RecordInitialProjection(int g);

        /// <summary>処理対象グループの指定範囲をコライダーへ投影し、接触の有無を記録する（並列処理用）。</summary>
        private void ProjectRange(int start, int end)
        {
            for (int i = start; i < end; i++)
            {
                int g = _activeList[i];
                if (_groupSoftWeight[g] <= 0f) continue;
                ApplyColliders(g, _currentConfig);
                RecordInitialProjection(g);
                if (_targetDelta[g].SqrMagnitude >= ContactThresholdSq)
                {
                    _groupHasContact[g] = true;
                }
            }
        }

        /// <summary>平滑化対象の指定範囲を、平滑化後にコライダーへ再投影する（並列処理用）。</summary>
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

        /// <summary>並列処理を使うか。対象が 1024 件以上あり、ワーカーが利用できる場合に限る。</summary>
        private static bool UseParallelWork(int count)
        {
            return SkirtDeformParallel.Enabled && count >= 1024 && SkirtDeformParallel.WorkerCount > 0;
        }

        /// <summary>
        /// グループの変位に、OuterPusher による片面の押し込みと、通常のコライダーによる押し出しをこの順で加える。
        /// それぞれの適用後に最大変位で制限する。Grab の引き寄せ先に近い場合は、OuterPusher を適用しない。
        /// </summary>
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

        /// <summary>
        /// 変位の平滑化と再投影を設定回数だけ繰り返し、その後に減衰中の残留変位と統合する。
        /// 接触していないグループは平滑化後と減衰後の長い方を採用し、平滑化の対象外のグループは減衰後の変位を使う。
        /// </summary>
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

        /// <summary>隣接グループの変位を余接（cotangent）重みで平均し、平滑化後の値を作業配列へ書く（並列処理用）。</summary>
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

        /// <summary>平滑化後の値を変位へ書き戻す。</summary>
        private void SmoothWriteRange(int start, int end)
        {
            for (int i = start; i < end; i++)
            {
                int g = _smoothList[i];
                _targetDelta[g] = _smoothScratch[g];
            }
        }

        /// <summary>
        /// 変位が残るグループを集め、裏地の追従・最終再投影・ローカル変位への逆変換を行う。
        /// 最後に、元の表示への復元・転送の省略・アップロードのどれを行うかを状態機械に判定させる。
        /// </summary>
        /// <param name="cfg">変形に使う設定。</param>
        /// <param name="countRestSkipWhenAlreadyClean">すでに復元済みだった場合に、<see cref="RestSkips"/> へ計上するか。</param>
        private void FinalizeUpload(SPCRSkirtConfig cfg, bool countRestSkipWhenAlreadyClean)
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
                else
                {
                    _localDelta[g] = Vec3f.Zero;
                    _prevLocalDelta[g] = Vec3f.Zero;
                }
            }

            _pendingFinalCount = finalCount;
            _pendingMaxWorldSq = maxWorldSq;
            _pendingFallbackCount = fallbackCount;
            _pendingMaxOffset = HasActiveGrabInput() ? Mathf.Max(maxOffset, cfg.GrabMaxVertexOffset) : maxOffset;

            _displayState.EvaluateFinalize(
                this,
                finalCount,
                _workTangents != null,
                cfg.SurfaceDeformUpdateTangents,
                _localDelta,
                _uploadedLocalDelta,
                _groupCount,
                SettleSkipThreshold,
                countRestSkipWhenAlreadyClean);
        }

        /// <summary>距離 0.1～2.5 mm で法線がほぼ逆向きのグループを、表地と裏地のペアとして検出する。</summary>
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

        /// <summary>表地のワールド変位を、ペアの裏地側にも同じ値で適用し、裏地を最終処理の対象に加える。</summary>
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

        /// <summary>
        /// 指定範囲のグループを、通常のコライダーから最後にもう一度押し出し、ローカル変位へ逆変換する（並列処理用）。
        /// つまみのアンカーを除き、結果を次フレームの残留変位として保存する。
        /// </summary>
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

        /// <summary>リースが有効で、期待どおりのメッシュを表示しているか（毎フレーム用の軽量な確認）。</summary>
        private bool HasDisplayOwnership()
        {
            return _lease != null && _lease.MatchesDisplay();
        }

        /// <summary>必要な場合だけ、元の形状の表示へ戻す。</summary>
        /// <param name="countRestSkipWhenAlreadyClean">すでに復元済みだった場合に、<see cref="RestSkips"/> へ計上するか。</param>
        /// <returns>変形のない状態になった場合は true。</returns>
        private bool ResetDisplayToOriginalIfNeeded(bool countRestSkipWhenAlreadyClean)
        {
            return _displayState.ResetDisplayToOriginalIfNeeded(this, countRestSkipWhenAlreadyClean);
        }

        /// <summary>変形元メッシュを複製し、所有権を確認したうえで表示へ公開する。</summary>
        private bool EnsureClone()
        {
            if (_lease == null || !_lease.CheckOwnership()) return false;
            var clone = UnityEngine.Object.Instantiate(_originalMesh);
            try
            {
                clone.name = _originalMesh.name + " [SPCRSurfaceDeform]";
                clone.hideFlags = HideFlags.DontSave;
                clone.MarkDynamic();
            }
            catch
            {
                UnityEngine.Object.Destroy(clone);
                throw;
            }
            _clone = clone;
            if (!_lease.PublishDeformer(clone)) return false;
            RefreshBlendCache();
            _boundsOwned = false;
            _boundsForeign = false;
            return true;
        }

        /// <summary>前回変形した頂点・法線・接線を元の値へ戻してから、グループのローカル変位を所属頂点へ展開する。</summary>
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
            _displayState.NoteWorkArraysRestored();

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

        /// <summary>
        /// 動いた三角形の外積の差分だけを使い、影響を受ける頂点の法線を更新する。
        /// 元の法線を、変形前後の外積の向きの差だけ回転させる。BlendShape の法線変位は Unity 側で加算されるため、結果から差し引く。
        /// </summary>
        /// <param name="computeTangents">接線も更新後の法線に合わせて再計算するか。</param>
        private void UpdateSparseNormals(bool computeTangents)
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

            bool updateTangents = computeTangents && _workTangents != null;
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

        /// <summary>頂点の属するグループに、このフレームの変位があるか。</summary>
        private bool VertexMoved(int v)
        {
            int g = _groupOfVertex[v];
            return g >= 0 && _localDelta[g].SqrMagnitude > ResidualZeroEpsilonSq;
        }

        /// <summary>作業配列の頂点・法線・接線を複製メッシュへ転送する。KK は配列プロパティ、KKS は Set 系の API を使う。</summary>
        /// <param name="uploadTangents">接線も転送するか。</param>
        private bool UploadWorkMesh(bool uploadTangents)
        {
            if (_clone == null || !HasDisplayOwnership()) return false;
            long mark = _diagTiming ? Stopwatch.GetTimestamp() : 0L;
#if KK
            _clone.vertices = _workVertices;
            _clone.normals = _workNormals;
#else
            _clone.SetVertices(_workVertices);
            _clone.SetNormals(_workNormals);
#endif

            if (_workTangents != null && uploadTangents)
            {
#if KK
                _clone.tangents = _workTangents;
#else
                _clone.SetTangents(_workTangents);
#endif
            }
            if (_diagTiming) _diagUploadTicks += Stopwatch.GetTimestamp() - mark;
            return true;
        }

        /// <summary>元の頂点・法線・接線を複製メッシュへ書き戻す。KK は配列プロパティ、KKS は Set 系の API を使う。</summary>
        private bool UploadOriginalMesh()
        {
            if (_clone == null || !HasDisplayOwnership()) return false;
            long mark = _diagTiming ? Stopwatch.GetTimestamp() : 0L;
#if KK
            _clone.vertices = _origVertices;
            _clone.normals = _origNormals;
            if (_origTangents != null) _clone.tangents = _origTangents;
#else
            _clone.SetVertices(_origVertices);
            _clone.SetNormals(_origNormals);
            if (_origTangents != null) _clone.SetTangents(_origTangents);
#endif
            if (_diagTiming) _diagUploadTicks += Stopwatch.GetTimestamp() - mark;
            return true;
        }

        /// <summary>SMR のローカル Bounds を、最大変位の分だけ広げる。外部で変更されていた場合は、以後書き込まない。</summary>
        private void UpdateBounds(float maxOffset)
        {
            if (_smr == null) return;
            bool owned = HasDisplayOwnership();
            Bounds current = owned ? _smr.localBounds : default(Bounds);
            BoundsWriteDecision decision = SkirtDeformDisplayState.EvaluateBoundsUpdate(
                owned,
                _boundsOwned,
                _boundsForeign,
                owned && BoundsClose(current, _writtenLocalBounds, 1e-5f),
                owned && BoundsClose(current, _originalLocalBounds, 1e-5f));

            switch (decision)
            {
                case BoundsWriteDecision.DiscardOwnership:
                    _boundsOwned = false;
                    return;
                case BoundsWriteDecision.MarkForeign:
                    _boundsForeign = true;
                    _boundsOwned = false;
                    return;
                case BoundsWriteDecision.WriteExpanded:
                    _boundsOwned = true;
                    Bounds expanded = _originalLocalBounds;
                    expanded.Expand(maxOffset * 2f);
                    _writtenLocalBounds = expanded;
                    _smr.localBounds = expanded;
                    return;
            }
        }

        /// <summary>自分で広げたローカル Bounds を元へ戻す。外部で変更されていた場合は上書きしない。</summary>
        private void RestoreBounds()
        {
            if (_smr == null) return;
            bool owned = HasDisplayOwnership();
            BoundsWriteDecision decision = SkirtDeformDisplayState.EvaluateBoundsRestore(
                owned,
                _boundsOwned,
                _boundsForeign,
                owned && BoundsClose(_smr.localBounds, _writtenLocalBounds, 1e-5f));

            switch (decision)
            {
                case BoundsWriteDecision.DiscardOwnership:
                    _boundsOwned = false;
                    return;
                case BoundsWriteDecision.MarkForeign:
                    _boundsForeign = true;
                    _boundsOwned = false;
                    return;
                case BoundsWriteDecision.WriteOriginal:
                    _smr.localBounds = _originalLocalBounds;
                    _boundsOwned = false;
                    return;
            }
        }

        /// <summary>登録済みのリースを受け取り、現在の Bounds と BlendShape の状態を基準として取り込む。</summary>
        internal void Attach(SkirtMeshCloneLease lease)
        {
            _originalLocalBounds = _smr.localBounds;
            RefreshBlendCache();
            _lease = lease;
        }

        /// <summary>BlendShape の変位を計算し直し、変形を表示中なら次回のアップロードを強制する。</summary>
        private void RefreshBlendCache()
        {
            if (_hasBlendShapes && UpdateBlendShapeOffsets(true)) _displayState.NoteBlendShapeChanged();
        }

        /// <summary>SMR のボーン割り当てを読み直す。所有権の喪失やボーン構成の不一致を検出した場合は、休止して公開を解放する。</summary>
        public void ResyncBones()
        {
            if (!IsValid) return;
            if (_lease == null || !_lease.CheckOwnership()) { SuspendAndReleaseClone("resync-ownership-lost"); return; }
            var snapshot = SkirtSmrSnapshot.ReadLayer2(_smr, _lease.OriginalMesh, _originalMesh, out _);
            if (snapshot == null || snapshot.Bones.Length != _boneCount)
            {
                SuspendAndReleaseClone("resync-snapshot-mismatch");
                return;
            }
            _bones = snapshot.Bones;
            if (!UpdateBoneMatrices())
            {
                SuspendAndReleaseClone(HasAllUsedBonesAlive() ? "resync-non-finite-bone-matrix" : "resync-missing-used-bone");
            }
        }

        /// <summary>一時停止の状態を切り替える。一時停止中は元のメッシュを表示する。</summary>
        public void SetPaused(bool paused)
        {
            _displayState.SetPaused(this, paused);
        }

        /// <summary>SMR の表示を変形元のメッシュへ戻し、Bounds も復元する。</summary>
        private bool RestoreOriginalMeshReference()
        {
            if (_lease == null || !_lease.Swap(_originalMesh)) return false;
            RestoreBounds();
            RefreshBlendCache();
            return true;
        }

        /// <summary>
        /// 表示を変形元のメッシュへ戻し、リースと複製メッシュを手放す。
        /// 途中で例外が出た場合は、リースを退役させる。
        /// </summary>
        /// <returns>安全に復元できた場合、またはリースを保持していなかった場合は true。</returns>
        internal bool ReleasePublication()
        {
            var lease = _lease;
            var clone = _clone;
            if (lease == null)
            {
                _boundsOwned = false;
                _displayState.MarkPublicationReleased();
                return true;
            }
            bool restored = false;
            try
            {
                restored = RestoreOriginalMeshReference();
            }
            catch (Exception)
            {
                lease.Retire();
                return false;
            }
            finally
            {
                _lease = null;
                _clone = null;
                _boundsOwned = false;
                _displayState.MarkPublicationReleased();
                lease.ReleaseDeformer(clone);
            }
            return restored && !lease.Retired;
        }

        /// <summary>変形を休止し、公開を解放する。</summary>
        public void SuspendAndReleaseClone()
        {
            _displayState.MarkSuspended(this);
        }

        /// <summary>理由を記録したうえで変形を休止し、公開を解放する。</summary>
        /// <param name="reason">休止理由の識別文字列。空なら以前の理由を維持する。</param>
        internal void SuspendAndReleaseClone(string reason)
        {
            if (!string.IsNullOrEmpty(reason)) _suspendReason = reason;
            _displayState.MarkSuspended(this);
        }

        /// <summary>期待どおりのメッシュを表示しているか（毎フレーム用の軽量な確認）。</summary>
        bool ISkirtDeformDisplayHost.HasDisplayOwnership()
        {
            return HasDisplayOwnership();
        }

        /// <summary>複製メッシュの由来まで含めて所有権を厳密に確認する。確認できない場合は、リースが退役する。</summary>
        bool ISkirtDeformDisplayHost.VerifyOwnershipStrict()
        {
            return _lease != null && _lease.CheckOwnership();
        }

        /// <summary>Bounds を自分で書き換えた状態か。</summary>
        bool ISkirtDeformDisplayHost.HasOwnedBounds
        {
            get { return _boundsOwned; }
        }

        /// <summary>変形用の複製メッシュを作成し、表示へ公開する。</summary>
        bool ISkirtDeformDisplayHost.EnsureClonePublished()
        {
            return EnsureClone();
        }

        /// <summary>元の頂点・法線・接線を複製メッシュへ書き戻す。</summary>
        bool ISkirtDeformDisplayHost.UploadOriginalMesh()
        {
            return UploadOriginalMesh();
        }

        /// <summary>変位を作業配列へ展開し、法線と必要なら接線を更新して複製メッシュへ転送する。</summary>
        bool ISkirtDeformDisplayHost.PrepareAndUploadWork(bool computeTangents, bool uploadTangents)
        {
            if (!HasDisplayOwnership()) return false;
            ExpandToVertices(_pendingFinalCount);
            UpdateSparseNormals(computeTangents);
            return UploadWorkMesh(uploadTangents);
        }

        /// <summary>表示を変形元のメッシュへ切り替える。</summary>
        bool ISkirtDeformDisplayHost.SwapToOriginalMesh()
        {
            return RestoreOriginalMeshReference();
        }

        /// <summary>表示を複製メッシュへ切り替える。</summary>
        bool ISkirtDeformDisplayHost.SwapToCloneMesh()
        {
            if (_clone == null || _lease == null || !_lease.Swap(_clone)) return false;
            RefreshBlendCache();
            return true;
        }

        /// <summary>自分で書き換えた Bounds を元へ戻す。</summary>
        void ISkirtDeformDisplayHost.RestoreBoundsIfOwned()
        {
            RestoreBounds();
        }

        /// <summary>このフレームの最大変位に合わせて Bounds を広げる。</summary>
        void ISkirtDeformDisplayHost.UpdateBoundsIfOwned()
        {
            UpdateBounds(_pendingMaxOffset);
        }

        /// <summary>前フレームからの残留変位をクリアする。</summary>
        void ISkirtDeformDisplayHost.ClearResidualArray()
        {
            if (_prevLocalDelta != null) Array.Clear(_prevLocalDelta, 0, _groupCount);
        }

        /// <summary>残留・現在・アップロード済み・目標の変位をすべてクリアする。</summary>
        void ISkirtDeformDisplayHost.ClearAllDeltaArrays()
        {
            if (_prevLocalDelta != null) Array.Clear(_prevLocalDelta, 0, _groupCount);
            if (_localDelta != null) Array.Clear(_localDelta, 0, _groupCount);
            if (_uploadedLocalDelta != null) Array.Clear(_uploadedLocalDelta, 0, _groupCount);
            if (_targetDelta != null) Array.Clear(_targetDelta, 0, _groupCount);
        }

        /// <summary>全スロットの Grab 入力をクリアする。</summary>
        void ISkirtDeformDisplayHost.ClearGrabInputs()
        {
            ClearGrabInputs();
        }

        /// <summary>アップロードした変位を比較用に保存し、統計を更新する。</summary>
        void ISkirtDeformDisplayHost.CommitUploadedDeltasAndStats()
        {
            MaxWorldOffsetMm = (float)Math.Sqrt(_pendingMaxWorldSq) * 1000f;
            InverseFallbackCount = _pendingFallbackCount;
            Array.Copy(_localDelta, _uploadedLocalDelta, _groupCount);

            int activeVertices = 0;
            for (int i = 0; i < _pendingFinalCount; i++)
            {
                int g = _finalList[i];
                activeVertices += _posRowStart[g + 1] - _posRowStart[g];
            }
            ActiveVertexCount = activeVertices;
        }

        /// <summary>統計を変形なしの状態へ戻す。</summary>
        void ISkirtDeformDisplayHost.ResetStatsForRest()
        {
            MaxWorldOffsetMm = 0f;
            InverseFallbackCount = 0;
            ActiveVertexCount = 0;
        }

        /// <summary>休止時に公開を解放し、Grab 入力・変位・統計を初期化する。理由が未設定なら所有権の喪失とみなす。</summary>
        void ISkirtDeformDisplayHost.OnSuspendReleasePublication()
        {
            if (string.IsNullOrEmpty(_suspendReason)) _suspendReason = "ownership-lost";
            ClearGrabInputs();
            ReleasePublication();

            if (_prevLocalDelta != null) Array.Clear(_prevLocalDelta, 0, _prevLocalDelta.Length);
            if (_localDelta != null) Array.Clear(_localDelta, 0, _localDelta.Length);
            if (_uploadedLocalDelta != null) Array.Clear(_uploadedLocalDelta, 0, _uploadedLocalDelta.Length);
            if (_targetDelta != null) Array.Clear(_targetDelta, 0, _targetDelta.Length);
            _boundsOwned = false;
            MaxWorldOffsetMm = 0f;
            InverseFallbackCount = 0;
            ActiveVertexCount = 0;
        }

        /// <summary>公開を解放し、全データを破棄して未初期化の状態へ戻す。</summary>
        public void Dispose()
        {
            ClearGrabInputs();
            ReleasePublication();

            _isRegistered = false;
            _hasCharacterOwner = false;
            _suspendReason = string.Empty;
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
            _clusterBounds = null;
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
            _movedTriCount = 0;
            _boundsOwned = false;
            _boundsForeign = false;
            ActiveVertexCount = 0;
            _displayState.MarkDisposed();
        }

        /// <summary>初期化の失敗理由を警告ログに残し、途中までの状態を破棄して false を返す。</summary>
        private bool Fail(string reason)
        {
            string smrName = _smr != null && _smr.gameObject != null ? _smr.gameObject.name : "?";
            int vertexCount = _smr != null && _smr.sharedMesh != null ? _smr.sharedMesh.vertexCount : 0;
            SpcrSkirtPlugin.Log?.LogWarning(
                $"[SurfaceDeform] Initialize skipped '{smrName}' verts={vertexCount}: {reason}");
            Dispose();
            return false;
        }

        /// <summary>外部デフォーマが生成したメッシュか（名前で判定する）。</summary>
        public static bool MeshNameConflicts(Mesh mesh)
        {
            return mesh != null && SkirtSurfaceSolver.IsExternalDeformerMeshName(mesh.name);
        }

        /// <summary>点が、余白を加えたコライダーの AABB の外側にあるか。</summary>
        private static bool OutsideAabb(Vec3f p, SurfaceColliderInfo col, float margin)
        {
            return p.X < col.AabbMin.x - margin || p.X > col.AabbMax.x + margin ||
                   p.Y < col.AabbMin.y - margin || p.Y > col.AabbMax.y + margin ||
                   p.Z < col.AabbMin.z - margin || p.Z > col.AabbMax.z + margin;
        }

        /// <summary>2 つの Bounds の中心とサイズが、許容誤差内で一致するか。</summary>
        private static bool BoundsClose(Bounds a, Bounds b, float eps)
        {
            return (a.center - b.center).sqrMagnitude <= eps * eps &&
                   (a.size - b.size).sqrMagnitude <= eps * eps;
        }

        /// <summary>全成分が有限値か。</summary>
        private static bool IsFinite(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsInfinity(v.x)
                && !float.IsNaN(v.y) && !float.IsInfinity(v.y)
                && !float.IsNaN(v.z) && !float.IsInfinity(v.z);
        }

        /// <summary>2 つの境界値の間を、0 から 1 へ滑らかに補間する。</summary>
        private static float SmoothStep(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        /// <summary>同じ位置とみなせる既存の溶接グループを、隣接セルも含めて探す。なければ -1。</summary>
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

        /// <summary>溶接グループを、位置に対応する格子セルへ登録する。</summary>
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

        /// <summary>座標を格子番号へ量子化する。各軸は 21 ビットに収まる範囲へ制限する。</summary>
        private static void Quantize(Vector3 p, out int x, out int y, out int z)
        {
            x = Mathf.Clamp(Mathf.RoundToInt(p.x / PositionQuantum), -1048576, 1048575);
            y = Mathf.Clamp(Mathf.RoundToInt(p.y / PositionQuantum), -1048576, 1048575);
            z = Mathf.Clamp(Mathf.RoundToInt(p.z / PositionQuantum), -1048576, 1048575);
        }

        /// <summary>3 軸の格子番号を、各 21 ビットで 1 つのキーへまとめる。</summary>
        private static long PackKey(int x, int y, int z)
        {
            long ux = (long)(x + 1048576);
            long uy = (long)(y + 1048576);
            long uz = (long)(z + 1048576);
            return (ux << 42) | (uy << 21) | uz;
        }

        /// <summary>ベクトルの長さを上限以下に制限する。上限が 0 以下なら零ベクトルにする。</summary>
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
