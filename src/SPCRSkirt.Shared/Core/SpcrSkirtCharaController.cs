using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using BepInEx;
using ExtensibleSaveFormat;
using SPCRSkirt.Collider;
using SPCRSkirt.Compat;
using SPCRSkirt.Config;
using SPCRSkirt.Deform;
using SPCRSkirt.Hooks;
using KKAPI;
using KKAPI.Chara;
using KKAPI.Maker;
using KKAPI.Studio;
using KKAPI.Utilities;
using SPCR;
using Studio;
using UnityEngine;

namespace SPCRSkirt.Core
{
    /// <summary>
    /// キャラ 1 人分のスカート物理を統括するコントローラー。
    /// スロットの検出、SPCR インスタンスの構築と解放、設定の ExtData への保存と読込、Studio FK 中の休止と復帰、Grab、Timeline 連携を管理する。
    /// </summary>
    public partial class SpcrSkirtCharaController : CharaCustomFunctionController
    {
        /// <summary>生存している全キャラのコントローラー。<c>Awake</c> で登録し、<c>OnDestroy</c> で外す。</summary>
        public static readonly List<SpcrSkirtCharaController> AllControllers = new List<SpcrSkirtCharaController>();
        /// <summary>衣装の世代。着替えをまたいだ古い変更の反映を防ぐために使う。</summary>
        internal readonly SkirtPersistenceGuard.Outfit Outfit = new SkirtPersistenceGuard.Outfit();

        private SPCRSkirtConfig _config = new SPCRSkirtConfig();

        /// <summary>このキャラの設定。取得時に未生成の設定や Grab スロットを補うため、null にはならない。</summary>
        public SPCRSkirtConfig Config
        {
            get
            {
                if (_config == null) _config = new SPCRSkirtConfig();
                if (_config.GrabSlots == null) _config.EnsureGrabSlotsNormalized();
                return _config;
            }
            private set
            {
                _config = value;
                if (_config != null) _config.EnsureGrabSlotsNormalized();
            }
        }

        /// <summary>設定で SPCR が有効か。設定の生成や正規化は行わない。</summary>
        internal bool IsConfigEnabled => _config != null && _config.Enabled;

        /// <summary>稼働中の SPCR インスタンス一覧。</summary>
        public IList<SkirtSpcrInstance> ActiveInstances => _instances;
        /// <summary>検出済みのスカートスロット一覧（UI 表示用）。</summary>
        public IList<SkirtSlotInfo> DetectedSkirtSlots => _detectedSkirtSlots;
        /// <summary>スロット一覧の再スキャンが必要か。</summary>
        public bool IsDetectedSlotsDirty => _slotRefreshState.SlotsDirty;
        /// <summary>Studio のスカート FK が有効か（最後に通知・照会された値）。</summary>
        public bool IsStudioSkirtFkActive { get; private set; }
        /// <summary>設定が変更済み、または保存データから読み込み済みか。真なら SPCR が無効でも設定を保存する。</summary>
        public bool HasModifiedData => _hasModifiedData;

        private readonly List<SkirtSpcrInstance> _instances = new List<SkirtSpcrInstance>();
        private readonly List<SkirtSlotInfo> _detectedSkirtSlots = new List<SkirtSlotInfo>();
        private readonly Dictionary<Transform, BoneLocalPose> _initialBonePoseCache = new Dictionary<Transform, BoneLocalPose>();
        private readonly SkirtSharedDbLeaseRegistry<DynamicBone> _dbLeaseRegistry =
            new SkirtSharedDbLeaseRegistry<DynamicBone>(
                db => db != null,
                db => db.enabled,
                (db, en) => db.enabled = en);
        private SkirtIncludeFlags _builtIncludeFlags = SkirtIncludeFlags.AllIncluded;
        private bool _hasBuiltIncludeFlags;
        private readonly List<Transform> _watchedSkirtParents = new List<Transform>();
        private Vector3[] _watchedSkirtParentScales = CompatArray<Vector3>.Empty;
        private Vector3[] _watchedSkirtParentLocalPos = CompatArray<Vector3>.Empty;
        private readonly List<Transform> _watchedBodyShapeBones = new List<Transform>();
        private Vector3[] _watchedBodyShapeScales = CompatArray<Vector3>.Empty;
        private Vector3[] _watchedBodyShapeLocalPos = CompatArray<Vector3>.Empty;
        private int _bodyShapeCheckCounter;

        /// <summary>体型変化の監視対象にする素体ボーン名。</summary>
        private static readonly HashSet<string> WatchedBodyShapeBoneNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "cf_s_thigh01_L", "cf_s_thigh01_R",
            "cf_s_thigh02_L", "cf_s_thigh02_R",
            "cf_s_thigh03_L", "cf_s_thigh03_R",
            "cf_s_leg01_L", "cf_s_leg01_R",
            "cf_s_leg02_L", "cf_s_leg02_R",
            "cf_s_siri_L", "cf_s_siri_R",
            "cf_s_waist02",
            "cf_s_forearm01_L", "cf_s_forearm01_R",
            "cf_s_forearm02_L", "cf_s_forearm02_R",
            "cf_s_hand_L", "cf_s_hand_R",
            // 上半身の体型変化監視（A5 反映・全身化）
            "cf_s_head", "cf_s_neck",
            "cf_s_spine02", "cf_s_spine03",
            "cf_s_bust00_L", "cf_s_bust00_R",
            "cf_s_bust01_L", "cf_s_bust01_R",
            "cf_s_arm01_L", "cf_s_arm01_R",
            "cf_s_arm02_L", "cf_s_arm02_R"
        };

        private bool _rebuildPending;
        private int _rebuildDelayFrames;
        private bool _rebuildDeferredUntilVisible;
        // P1-1/P1-2/P2-2: UI オンデマンド同期・Grab 素体解決・Studio FK の遅延状態を値型で一元管理する。
        private SpcrSlotRefreshState _slotRefreshState = SpcrSlotRefreshState.CreateInitial();
        private SkirtCharaFkLifecycleState _fkLifecycle;
        /// <summary>Studio FK の休止・保留状態と通知回数（診断用）。</summary>
        internal SkirtCharaFkLifecycleState FkLifecycleState => _fkLifecycle;
        private bool _hasModifiedData;
        private int _sceneConfigAppliedFrame = -100;
        private int _sceneConfigSettleFrames;

        private const int MaxGrabSlots = SPCRSkirtConfig.MaxGrabSlots;
        private const float GrabWeightEpsilon = 0.001f;
        private const int SceneRestoreSettleFrames = 30;
        private const float AccessoryReadyTimeout = 2.0f;
        private const int AccessoryRetryDelayFrames = 4;
        private bool _accessoryReadyWaitActive;
        private float _accessoryReadyWaitStart;
        private int _lastOutfitLogFrame = -1;
        private bool _lastOutfitLogSettling;
        private bool _lastOutfitLogSuppress;
        private readonly int[] _grabInstanceIndex = new int[MaxGrabSlots];
        private readonly int[] _grabPointIndex = new int[MaxGrabSlots];
        private readonly int[] _grabTargetIds = new int[MaxGrabSlots];
        private readonly bool[] _grabLocked = new bool[MaxGrabSlots];
        private readonly Vector3[] _grabTargets = new Vector3[MaxGrabSlots];
        private readonly bool[] _grabActive = new bool[MaxGrabSlots];
        private readonly bool[] _grabRearmRequired = new bool[MaxGrabSlots];

        /// <summary>
        /// 外部 Grab ターゲット（他キャラ手・Studio アイテム/FK）のランタイム解決キャッシュ。
        /// 毎フレーム LateUpdate で dicObjectCtrl 検索・GuideObjectManager.selectObject を呼ばないための値型固定長配列（E8 ゼロ GC）。
        /// </summary>
        private struct ExternalGrabSlotCache
        {
            /// <summary>解決時のターゲット種別。</summary>
            public SkirtGrabTargetType CachedType;
            /// <summary>解決時の対象オブジェクトの dicKey。</summary>
            public int CachedObjectKey;
            /// <summary>解決時の FK サブパス。</summary>
            public string CachedSubPath;
            /// <summary>解決時の対象グループ ID。</summary>
            public string CachedTargetGroupId;
            /// <summary>解決した Studio オブジェクト。</summary>
            public ObjectCtrlInfo CachedOci;
            /// <summary>解決した他キャラ。Studio アイテム/FK の場合は null。</summary>
            public ChaControl CachedOtherCha;
            /// <summary>解決時の他キャラの素体ルート。素体の差し替え検知に使う。</summary>
            public GameObject CachedBodyBoneRoot;
            /// <summary>他キャラの親指先のボーン。</summary>
            public Transform CachedThumb;
            /// <summary>他キャラの人差し指先のボーン。</summary>
            public Transform CachedIndex;
            /// <summary>他キャラの手の代表 Transform（手 → 人差し指 → 親指の優先順）、または Studio アイテム/FK の Transform。</summary>
            public Transform CachedHandOrItem;
            /// <summary>解決に失敗したとき、次の解決を許可するフレーム番号。</summary>
            public int NextRetryFrame;
            /// <summary>解決済みの Transform を保持しているか。</summary>
            public bool IsResolved;
        }

        private readonly ExternalGrabSlotCache[] _externalGrabCache = new ExternalGrabSlotCache[MaxGrabSlots];

        /// <summary>
        /// Auto 解決された対象グループ ID（ランタイム volatile・設定へ書き戻さない）。
        /// null または空文字は未解決。slot.TargetGroupId が非空のときはそちらを優先する。
        /// </summary>
        private readonly string[] _grabResolvedGroupId = new string[MaxGrabSlots];
        private readonly SkirtGrabUnresolvedReason[] _grabUnresolvedReasons = new SkirtGrabUnresolvedReason[MaxGrabSlots];
        private readonly bool[] _lastPickWasOutOfRange = new bool[MaxGrabSlots];
        private readonly bool[] _liveGrabNeedsPick = new bool[MaxGrabSlots];
        private SkirtGrabInstanceView[] _grabInstanceViewsScratch = new SkirtGrabInstanceView[8];
        private SkirtGrabAnchorView[] _grabAnchorViewsScratch = new SkirtGrabAnchorView[8];
        private int[] _grabResolvedChainsScratch = new int[8];
        private float[] _grabResolvedDepthsScratch = new float[8];
        private SkirtLiveGrabSlotSnapshot<Transform>[] _pendingLiveGrabSnapshots;
        private bool _suppressLiveGrabRemapOnNextRebuild;

        /// <summary>FK 解除由来の新規 Build か（待機中も保持し、Build 時に残時間を 0 へリセットする）。</summary>
        private bool _pendingFkResumeBuild;

        /// <summary>キャラ単位の共有コライダープール（最大 23 部位・固定インデックス順）。</summary>
        private CharacterColliderPool _colliderPool;

        /// <summary>共有コライダープール（診断描画・部位分類の参照用）。</summary>
        public CharacterColliderPool ColliderPool => _colliderPool;

        /// <summary>現在稼働中の SPCR インスタンス数（他キャラ共有プール供給判定用）。</summary>
        internal int ActiveInstanceCount => _instances.Count;

        /// <summary>
        /// Grab スロットが未解決の理由を返す。
        /// 記録済みの理由がなく非アクティブなら、手動チェーン番号を現在のインスタンスと照合して判定する（UI・診断表示用）。
        /// </summary>
        public SkirtGrabUnresolvedReason GetGrabSlotUnresolvedReason(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= MaxGrabSlots) return SkirtGrabUnresolvedReason.None;
            var cached = _grabUnresolvedReasons[slotIndex];
            if (cached != SkirtGrabUnresolvedReason.None || _grabActive[slotIndex])
                return cached;

            var slot = GetGrabSlot(slotIndex);
            if (slot == null || slot.ChainIndex == SkirtGrabMath.AutoChainIndex)
                return SkirtGrabUnresolvedReason.None;
            if (_liveGrabNeedsPick[slotIndex]) return SkirtGrabUnresolvedReason.MergedOrSplitRePickRequired;
            if (slot.ChainIndex < 0 || slot.ChainIndex > SkirtGrabMath.MaxManualChainIndex)
                return SkirtGrabUnresolvedReason.OutOfRangeChain;
            if (_instances.Count == 0)
                return SkirtGrabUnresolvedReason.None;

            SkirtSpcrInstance rep;
            SkirtGrabUnresolvedReason previewReason;
            if (!TrySelectSlotRepresentativeInstance(slotIndex, out rep, out previewReason))
                return previewReason;
            if (rep != null && (slot.ChainIndex >= rep.GrabChainCount || !rep.HasMovableGrabPointOnChain(slot.ChainIndex)))
                return SkirtGrabUnresolvedReason.OutOfRangeChain;
            return SkirtGrabUnresolvedReason.None;
        }

        /// <summary>直近の Pick が、保存可能な範囲外として拒否されたままか。</summary>
        public bool WasLastGrabPickOutOfRange(int slotIndex)
        {
            return slotIndex >= 0 && slotIndex < MaxGrabSlots && _lastPickWasOutOfRange[slotIndex];
        }

        /// <summary>
        /// Grab スロットにランタイムでバインドされているインスタンス数（UI 表示用・保存しない）。
        /// Auto 解決中で未バインドなら 0。
        /// </summary>
        public int GetBoundGrabInstanceCount(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= MaxGrabSlots) return 0;

            string groupId = GetResolvedGroupId(slotIndex, GetGrabSlot(slotIndex));
            if (string.IsNullOrEmpty(groupId)) return 0;

            int count = 0;
            for (int i = 0; i < _instances.Count; i++)
            {
                var inst = _instances[i];
                if (inst == null) continue;
                if (!string.Equals(inst.PhysicsGroupId, groupId, StringComparison.Ordinal)) continue;
                count++;
            }
            return count;
        }

        /// <summary>
        /// 指定スロットを含む稼働インスタンスの最大実測ビルド深度を返す（ゼロ GC）。
        /// SPCR OFF 等で稼働インスタンスが無い、またはビルド深度が 0 の場合は false / 0。
        /// </summary>
        public bool TryGetSlotBuiltMaxDepth(string slotKey, out int builtDepth)
        {
            builtDepth = 0;
            if (string.IsNullOrEmpty(slotKey)) return false;

            int max = 0;
            for (int i = 0; i < _instances.Count; i++)
            {
                var inst = _instances[i];
                if (inst == null) continue;
                if (!inst.ContainsSlotKey(slotKey)) continue;
                if (inst.MaxBuiltDepth > max) max = inst.MaxBuiltDepth;
            }

            if (max <= 0) return false;
            builtDepth = max;
            return true;
        }

        /// <summary>
        /// C2: Grab スロットの UI 表示用ランタイム情報（実チェーン数・ループ topology・掴み中の実チェーン番号）を
        /// 統一代表選択関数（<see cref="SkirtGrabMath.SelectRepresentativeInstance"/>）経由でゼロ GC 取得する。
        /// </summary>
        public bool TryGetGrabSlotChainUiInfo(int slotIndex, out int chainCount, out bool isLoop, out int activeChainIndex)
        {
            chainCount = 0;
            isLoop = false;
            activeChainIndex = -1;

            if (slotIndex < 0 || slotIndex >= MaxGrabSlots) return false;

            SkirtSpcrInstance representative;
            SkirtGrabUnresolvedReason reason;
            if (!TrySelectSlotRepresentativeInstance(slotIndex, out representative, out reason) || representative == null)
            {
                return false;
            }

            chainCount = representative.GrabChainCount;
            isLoop = representative.AutoIsLoop;
            if (_grabActive[slotIndex])
            {
                int repPt = representative.ResolveGrabPointIndexForSlot(slotIndex);
                if (repPt >= 0)
                {
                    representative.TryGetGrabChainAndDepthForPoint(repPt, out activeChainIndex, out _);
                }
            }

            return chainCount > 0;
        }

        /// <summary>
        /// 体型変化（ABMX 等）後の手動再フィット。Colliders タブの
        /// 「Refit Body &amp; Head Colliders」ボタンから呼ばれる。
        /// </summary>
        public void RefitBodyCollidersNow()
        {
            if (ChaControl == null) return;
            if (_colliderPool != null) _colliderPool.RefitInPlace(ChaControl, Config);
        }
        private bool _suppressGrabsOnNextRebuild;
        private Transform _grabLeftThumb;
        private Transform _grabLeftIndex;
        private Transform _grabLeftHand;
        private Transform _grabRightThumb;
        private Transform _grabRightIndex;
        private Transform _grabRightHand;
        // P1-1: 素体ボーンルート参照キャッシュ。objBodyBone 未生成・素体差し替えを O(1)・ゼロ GC で検知する。
        private GameObject _cachedGrabBodyBoneRoot;

        /// <summary>
        /// UI の手動操作による変更を保存し、稼働中の物理へ反映する。
        /// 実際の UI 操作だけがここを通り、自動処理や Timeline は下の public メソッドを使う。
        /// </summary>
        /// <param name="action">操作の種類。保護中データの上書きを許可するかの判定に使う。</param>
        /// <param name="deferPhysics">true なら保存だけを行い、物理への反映は呼び出し側に任せる。</param>
        internal void CommitManualEdit(ManualAction action = ManualAction.Edit, bool deferPhysics = false)
        {
            SaveManualEdit(action);
            if (!deferPhysics) ApplyParametersInPlace(false);
        }

        /// <summary>
        /// UI の手動操作で置き換えた設定を保存し、再構築する。
        /// XML インポート時は、旧構成の Grab 対応を引き継がない。
        /// </summary>
        /// <param name="config">適用する設定。複製して使う。</param>
        /// <param name="action">操作の種類。保護中データの上書きを許可するかの判定に使う。</param>
        /// <param name="rescanSlotsWhenDisabled">SPCR が無効のときもスロット一覧を再スキャンの対象にするか。false なら既存の一覧を維持し、インスタンスの解放だけを行う。</param>
        internal void RebuildManualEdit(SPCRSkirtConfig config, ManualAction action = ManualAction.Edit,
            bool rescanSlotsWhenDisabled = true)
        {
            if (config == null) return;
            if (action == ManualAction.ImportXml)
            {
                _pendingLiveGrabSnapshots = null;
                _suppressLiveGrabRemapOnNextRebuild = true;
                Array.Clear(_liveGrabNeedsPick, 0, MaxGrabSlots);
            }
            Config = config.Clone();
            SaveManualEdit(action);
            if (!Config.Enabled && !rescanSlotsWhenDisabled)
            {
                _pendingLiveGrabSnapshots = null;
                _suppressLiveGrabRemapOnNextRebuild = false;
                _fkLifecycle.OnImmediateRelease(invalidatePendingFullBuild: true);
                if (_instances.Count > 0) ReleaseAllSafe(true);
                return;
            }
            RebuildNow();
        }

        /// <summary>
        /// 手動操作による変更を、保護中データの上書き許可とともに衣装の ExtData へ保存する。
        /// Studio ではシーン側の保護データに、それ以外では衣装側の ExtData に許可を与える。
        /// </summary>
        private void SaveManualEdit(ManualAction action)
        {
            _sceneConfigSettleFrames = 0;
            _hasModifiedData = true;
            ClothesPersistence edit = null;
            if (StudioAPI.InsideStudio)
                SpcrSkirtSceneController.Authorize(this, action);
            else if (ChaControl != null)
                edit = new ClothesPersistence(ChaControl.nowCoordinate?.clothes, CurrentSlotClothes(),
                    Outfit.Generation, action, ExtendedDataId);
            SaveConfigToClothesExtData(null, edit);
        }

        /// <summary>シーンに保存されていた設定を適用して再構築する。復元直後の一定フレームは、着替えによる Grab の抑制を行わない。</summary>
        public void ApplySceneConfig(SPCRSkirtConfig sceneConfig)
        {
            if (sceneConfig == null) return;
            _sceneConfigAppliedFrame = Time.frameCount;
            _sceneConfigSettleFrames = SceneRestoreSettleFrames;
            _pendingLiveGrabSnapshots = null;
            _suppressLiveGrabRemapOnNextRebuild = true;
            Array.Clear(_liveGrabNeedsPick, 0, MaxGrabSlots);
            Config = sceneConfig.Clone();
            Array.Clear(_externalGrabCache, 0, MaxGrabSlots);
            ClearGrabRearmFlags();
            _hasModifiedData = true;
            SaveConfigToClothesExtData();
            SpcrSkirtPlugin.Log?.LogInfo($"[SceneApply] '{ChaControl?.name}' {GetGrabConfigSummary()}");
            RebuildNow();
        }

        /// <summary>設定を複製して適用し、再構築する。</summary>
        /// <param name="newConfig">適用する設定。</param>
        /// <param name="markDirty">変更済みとして衣装の ExtData へ保存するか。</param>
        /// <param name="rescanSlotsWhenDisabled">SPCR が無効のときもスロット一覧を再スキャンの対象にするか。false なら既存の一覧を維持し、インスタンスの解放だけを行う。</param>
        public void ApplyConfigAndRebuild(SPCRSkirtConfig newConfig, bool markDirty = true, bool rescanSlotsWhenDisabled = true)
        {
            if (newConfig == null) return;
            if (markDirty)
            {
                _sceneConfigSettleFrames = 0;
            }
            Config = newConfig.Clone();
            if (markDirty)
            {
                _hasModifiedData = true;
                SaveConfigToClothesExtData();
            }

            // §4.1 小粒改善: OFF キャラの SlotAssignments / MaxDepth 変更は BuildCatalog の結果を変えない。
            // この場合は RebuildNow()（OFF 経路の Clear + MarkSlotsDirty + 将来の再スキャン）を呼ばず、
            // 既存 _detectedSkirtSlots と SlotsDirty 状態をそのまま保持し、インスタンス解放のみ行う。
            if (!Config.Enabled && !rescanSlotsWhenDisabled)
            {
                _fkLifecycle.OnImmediateRelease(invalidatePendingFullBuild: true);
                if (_instances.Count > 0) ReleaseAllSafe(true);
                return;
            }

            RebuildNow();
        }

        /// <summary>
        /// 現在の設定を、可能な限り再構築せずに稼働中のインスタンスへ反映する。
        /// 無効なら全解放し、インスタンスがなければ再構築する。FK 中は反映を保留する。
        /// </summary>
        /// <param name="markDirty">変更済みとして衣装の ExtData へ保存するか。</param>
        public void ApplyParametersInPlace(bool markDirty = true)
        {
            if (markDirty)
            {
                _sceneConfigSettleFrames = 0;
                _hasModifiedData = true;
                SaveConfigToClothesExtData();
            }
            if (!IsConfigEnabled)
            {
                _rebuildDeferredUntilVisible = false;
                _fkLifecycle.OnImmediateRelease(invalidatePendingFullBuild: true);
                ReleaseAllSafe(true);
                return;
            }

            bool fkActive = EnsureStudioFkStateCurrent();
            bool cleanupChanged = false;
            for (int i = 0; i < _instances.Count; i++)
                cleanupChanged |= _instances[i].HasPendingWeightCleanupChange(Config);

            // R07 / FK2: FK 中は全デフォーマ破棄・Weight Cleanup 重み書換・構造変更（InitializeAll 姿勢書戻し）・
            // 新規 L2 非休止登録へ進まずキャラ側先頭で保留し、FK 解除時に単一経路で反映する。
            if (_fkLifecycle.TryDeferApplyInPlaceIfFkActive(fkActive, _instances.Count > 0, cleanupChanged))
            {
                return;
            }

            if (_instances.Count == 0)
            {
                RebuildNow();
                return;
            }

            if (cleanupChanged)
            {
                try
                {
                    for (int i = 0; i < _instances.Count; i++) _instances[i].DisposeDeformers();
                    ApplyAllWeightCleanup();
                    for (int priority = 3; priority >= 1; priority--)
                        for (int i = 0; i < _instances.Count; i++)
                        {
                            var inst = _instances[i];
                            if (inst.DeformerPriority != priority) continue;
                            inst.ApplyConfigInPlace(Config);
                            inst.ResetDeformerResiduals();
                            if (IsStudioSkirtFkActive) inst.SetPausedForFk(true);
                        }
                    for (int i = 0; i < _instances.Count; i++) _instances[i].SyncColliders(Config);
                    SkirtSurfaceDeformManager.SyncCharacterSupplier(this);
                }
                catch (Exception ex)
                {
                    SpcrSkirtPlugin.Log?.LogError("[WeightCleanup] Apply failed: " + ex);
                    ReleaseAllSafe(true);
                }
                return;
            }
            for (int priority = 3; priority >= 1; priority--)
            {
                for (int i = 0; i < _instances.Count; i++)
                {
                    if (_instances[i].DeformerPriority == priority)
                    {
                        _instances[i].ApplyConfigInPlace(Config);
                    }
                }
            }
            for (int i = 0; i < _instances.Count; i++)
            {
                _instances[i].SyncColliders(Config);
            }
            SkirtSurfaceDeformManager.SyncCharacterSupplier(this);
        }

        /// <summary>全インスタンスへ Weight Cleanup を適用する。強度 0 のインスタンスを先に処理し、残りを L2 の優先度順に処理する。</summary>
        private void ApplyAllWeightCleanup()
        {
            GameObject bodyBone = ChaControl != null ? ChaControl.objBodyBone : null;
            var allCharaSkirtBones = new HashSet<Transform>();
            for (int i = 0; i < _instances.Count; i++)
            {
                allCharaSkirtBones.UnionWith(_instances[i].MovableBones);
                allCharaSkirtBones.UnionWith(_instances[i].FixedRootBones);
            }
            for (int i = 0; i < _instances.Count; i++)
                if (_instances[i].GetWeightCleanupStrength(Config) <= 0f)
                    _instances[i].ApplyWeightCleanup(allCharaSkirtBones, bodyBone, 0f);
            for (int priority = 3; priority >= 1; priority--)
                for (int i = 0; i < _instances.Count; i++)
                {
                    var inst = _instances[i];
                    float strength = inst.GetWeightCleanupStrength(Config);
                    if (inst.DeformerPriority == priority && strength > 0f)
                        inst.ApplyWeightCleanup(allCharaSkirtBones, bodyBone, strength);
                }
        }

        /// <summary>
        /// 全インスタンスを安全な順序で解放し、Grab のロックとボーン監視も消去する。
        /// FK 中に DynamicBone を復元した場合は、今回復元した管理対象だけを再び停止する。
        /// </summary>
        /// <param name="restoreDynamicBones">停止していた DynamicBone を元の状態へ戻すか。</param>
        /// <param name="disposeColliderPool">共有コライダープールも破棄するか。</param>
        public void ReleaseAllSafe(bool restoreDynamicBones = false, bool disposeColliderPool = false)
        {
            _fkLifecycle.OnImmediateRelease(invalidatePendingFullBuild: false);

            // P1-01: FK 中の再停止は「今回実際に復元した管理対象 DB」だけに限定する。
            // 保護 DB・未所有 DB へは一切書き込まない（プラグインからの setter 呼出 0 回）。
            HashSet<DynamicBone> restoredManagedDbs = null;
            if (restoreDynamicBones && IsStudioSkirtFkActive && StudioAPI.InsideStudio)
            {
                restoredManagedDbs = new HashSet<DynamicBone>();
                for (int i = 0; i < _instances.Count; i++)
                {
                    _instances[i].CollectOwnedDynamicBones(restoredManagedDbs);
                }
            }

            // ライフタイム契約（B2 反映）:
            // 「全 SkirtSpcrInstance.Teardown() → CharacterColliderPool.Dispose()」の順を厳守する。
            // 逆順にするとインスタンスの Teardown が破棄済みプロキシを参照する。
            for (int i = 0; i < _instances.Count; i++) _instances[i].DisposeDeformers();
            for (int i = _instances.Count - 1; i >= 0; i--)
            {
                _instances[i].Teardown(restoreDynamicBones);
            }
            _instances.Clear();
            if (!restoreDynamicBones) _dbLeaseRegistry.ClearWithoutRestore();
            else if (restoredManagedDbs != null)
            {
                LifecycleHooks.ReapplyStudioSkirtDynamicDisableIfFkActive(ChaControl, restoredManagedDbs);
            }
            _hasBuiltIncludeFlags = false;
            ClearBoneWatchers();
            // P2-1: OFF トグル・衣装変更でインスタンスを全解放した直後の _grabActive / _grabLocked /
            // _grabResolvedGroupId 残留をクリアする。_grabRearmRequired は ResetGrabLocks() が触れないため
            // 再アーム ラッチは保持され、その後の UpdateGrabRearmStatesOnly() で解除条件だけが反映される。
            ResetGrabLocks();

            if (disposeColliderPool && _colliderPool != null)
            {
                _colliderPool.Dispose();
                _colliderPool = null;
            }
            SkirtSurfaceDeformManager.SyncCharacterSupplier(this);
        }

        /// <summary>
        /// 着替えやリロードの直前に、衣装の世代を進めて旧衣装のインスタンスと Grab 対応を破棄する。
        /// シーン復元直後を除き、使用中の Grab は再アームされるまで抑制する。
        /// </summary>
        /// <param name="restoreDynamicBones">停止していた DynamicBone を元の状態へ戻すか。</param>
        public void OnOutfitWillChange(bool restoreDynamicBones)
        {
            Outfit.Change();
            SkirtMeshCloneLease.PurgeRetiredClonesIfSafe("OnOutfitWillChange");
            _fkLifecycle.OnImmediateRelease(invalidatePendingFullBuild: true);
            _pendingLiveGrabSnapshots = null;
            Array.Clear(_liveGrabNeedsPick, 0, MaxGrabSlots);
            bool settling = IsSceneConfigSettling();
            if (!settling)
            {
                SuppressActiveGrabsUntilRearm();
                _suppressGrabsOnNextRebuild = true;
            }

            // 論点 1: SPCR OFF かつ Grab 未使用の大量モブでは文字列補間 GC と BepInEx ログ I/O を抑止する。
            // アクティブなキャラ（ON / インスタンス有り / Grab スロット設定有り）のみ、従来通りフレーム単位で重複抑制して出力する。
            bool hasGrabLogActivity = IsConfigEnabled || _instances.Count > 0 || HasAnyConfiguredGrabSlot();
            if (hasGrabLogActivity &&
                (_lastOutfitLogFrame != Time.frameCount ||
                _lastOutfitLogSettling != settling ||
                _lastOutfitLogSuppress != !settling))
            {
                _lastOutfitLogFrame = Time.frameCount;
                _lastOutfitLogSettling = settling;
                _lastOutfitLogSuppress = !settling;
                SpcrSkirtPlugin.Log?.LogInfo(
                    $"[Grab] Outfit change '{ChaControl?.name}' settling={settling}" +
                    $" settleFrames={_sceneConfigSettleFrames} sinceSceneFrame={Time.frameCount - _sceneConfigAppliedFrame} suppress={!settling}");
            }
            ReleaseAllSafe(restoreDynamicBones);
            _initialBonePoseCache.Clear();
        }

        /// <summary>
        /// Grab スロットの設定活動または実行時の active / rearm ラッチが 1 つでもあるかを、
        /// 遅延正規化を発火させない _config 直参照と固定長ループでゼロ GC 走査する（論点 1 / 実機レビュー テーマ A）。
        /// 既定ターゲット（Slot 0=SelfLeftHand / 1=SelfRightHand / 2,3=None）と明示 None 化は未設定扱いで、
        /// Weight == 0 でも Enabled なら活動扱いし Timeline 駆動中の診断ログも欠落させない。判定本体は SPCRSkirtConfig 側の純 C# ヘルパー。
        /// </summary>
        private bool HasAnyConfiguredGrabSlot()
        {
            return SPCRSkirtConfig.HasAnyGrabSlotActivity(
                _config != null ? _config.GrabSlots : null,
                _grabActive,
                _grabRearmRequired);
        }

        /// <summary>シーン設定の適用直後で、復元に伴う着替えが続いている期間か。</summary>
        private bool IsSceneConfigSettling()
        {
            return (Time.frameCount - _sceneConfigAppliedFrame) <= 4 || _sceneConfigSettleFrames > 0;
        }

        /// <summary>全 Grab スロットの設定を 1 行にまとめたログ用の文字列を返す。</summary>
        public string GetGrabConfigSummary()
        {
            Config.EnsureGrabSlotsNormalized();
            var slots = Config.GrabSlots;
            if (slots == null) return "Grab: <null>";

            var sb = new StringBuilder(128);
            sb.Append("Grab:");
            for (int i = 0; i < MaxGrabSlots; i++)
            {
                var slot = i < slots.Count ? slots[i] : null;
                if (slot == null) continue;
                sb.Append(" S").Append(i)
                  .Append(":en=").Append(slot.Enabled ? 1 : 0)
                  .Append(",w=").Append(slot.Weight.ToString("F2", CultureInfo.InvariantCulture))
                  .Append(",c=").Append(slot.ChainIndex)
                  .Append(",d=").Append(slot.DepthRatio.ToString("F2", CultureInfo.InvariantCulture))
                  .Append(",t=").Append(slot.TargetType);

                // Phase 2 診断拡張: 外部種別のみ dicKey、非空の FK サブパス／ターゲットグループを追記。
                if (SPCRSkirtConfig.IsExternalGrabTargetType(slot.TargetType))
                    sb.Append(",key=").Append(slot.TargetObjectKey);
                if (!string.IsNullOrEmpty(slot.TargetSubPath))
                    sb.Append(",sub=").Append(slot.TargetSubPath);
                if (!string.IsNullOrEmpty(slot.TargetGroupId))
                    sb.Append(",grp=").Append(slot.TargetGroupId);
            }
            return sb.ToString();
        }

        /// <summary>Grab スロットが再アーム待ちか。着替え後の Grab の暴発を防ぐため、一度無効または重み 0 にするまで適用を抑制する。</summary>
        public bool IsGrabRearmRequired(int slotIndex)
        {
            return slotIndex >= 0 && slotIndex < MaxGrabSlots && _grabRearmRequired[slotIndex];
        }

        /// <summary>全 Grab スロットの再アーム待ちと、次回再構築時の抑制予約を解除する。</summary>
        private void ClearGrabRearmFlags()
        {
            _suppressGrabsOnNextRebuild = false;
            for (int i = 0; i < MaxGrabSlots; i++)
            {
                _grabRearmRequired[i] = false;
            }
        }

        /// <summary>使用中または有効に設定された Grab スロットを再アーム待ちにし、ロックを解除する。</summary>
        private void SuppressActiveGrabsUntilRearm()
        {
            var slots = _config != null ? _config.GrabSlots : null;
            for (int i = 0; i < MaxGrabSlots; i++)
            {
                bool configured = false;
                if (slots != null && i < slots.Count && slots[i] != null)
                {
                    configured = slots[i].Enabled && slots[i].Weight > GrabWeightEpsilon;
                }

                if (!_grabActive[i] && !configured) continue;

                // E4: 衣装変化で抑制するスロットの解決グループ・全インスタンス Auto ロックも確実にクリア。
                // _grabRearmRequired は ResetGrabSlotLock が触れないため true を維持する。
                _grabRearmRequired[i] = true;
                ResetGrabSlotLock(i);
            }
        }

        /// <summary>スカートスロットを検出し直して一覧を更新する。SPCR が停止中の DynamicBone は、元から無効だったものと区別して扱う。</summary>
        public void RefreshDetectedSlots()
        {
            if (ChaControl == null)
            {
                _detectedSkirtSlots.Clear();
                _slotRefreshState.MarkSlotsDirty();
                return;
            }

            // SPCR 自身が停止中の DynamicBone を渡し、「元から無効」と誤判定されないようにする。
            HashSet<DynamicBone> managedDbs = null;
            if (_instances.Count > 0 || _dbLeaseRegistry.ActiveLeaseCount > 0)
            {
                managedDbs = new HashSet<DynamicBone>();
                _dbLeaseRegistry.CollectManaged(managedDbs);
                for (int i = 0; i < _instances.Count; i++)
                {
                    var inst = _instances[i];
                    if (inst != null) inst.CollectManagedDynamicBones(managedDbs);
                }
            }

            // L-1: 破損 MOD メッシュ等で BuildCatalog が例外を送出しても finally で SlotsDirty = false に落とし、
            // OnGUI の毎フレーム無限例外ストームを遮断する。成功時は ApplyDetectedCatalog が旧一覧を差し替える。
            try
            {
                var catalog = SkirtDetector.BuildCatalog(ChaControl, Config, managedDbs);
                ApplyDetectedCatalog(catalog);
            }
            finally
            {
                _slotRefreshState.MarkSlotsClean();
            }
        }

        /// <summary>検出結果をスロット一覧へ反映し、更新済みにする。</summary>
        private void ApplyDetectedCatalog(SkirtSlotCatalog catalog)
        {
            _detectedSkirtSlots.Clear();
            if (catalog != null) _detectedSkirtSlots.AddRange(catalog.GetAllSlots());
            _slotRefreshState.MarkSlotsClean();
        }

        /// <summary>キャラと体が表示中で、階層を走査できる状態か。</summary>
        private bool IsCharaHierarchyReadyForScan()
        {
            return ChaControl != null
                && ChaControl.visibleAll
                && ChaControl.gameObject.activeInHierarchy
                && (ChaControl.fileStatus == null || ChaControl.fileStatus.visibleBodyAlways);
        }

        /// <summary>必要なら Studio へスカート FK の状態を照会して同期し、現在の状態を返す。</summary>
        private bool EnsureStudioFkStateCurrent(bool forceQueryInStudio = false)
        {
            if (StudioAPI.InsideStudio && (forceQueryInStudio || _slotRefreshState.StudioFkDirty) && ChaControl != null)
            {
                IsStudioSkirtFkActive = LifecycleHooks.QueryStudioSkirtFkActive(ChaControl);
                _slotRefreshState.StudioFkDirty = false;
            }
            _fkLifecycle.SyncQueriedFkState(IsStudioSkirtFkActive);
            return IsStudioSkirtFkActive;
        }

        /// <summary>
        /// UI 開口中のオンデマンド同期（P1-1/P1-2/P2-2）。
        /// SpcrSkirtPipelineRunner.LateUpdate（Order 20000：TickAllLateUpdate 直後・DebugDrawer.OnRenderObject 前）と
        /// OnGUI の ResolveAndSyncTarget 補完から呼ばれる。OFF キャラの非表示中・デバウンス待機中は SlotsDirty を温存し、
        /// MoreAccessories 待機・スロットリング・タイムアウトを値型状態機械（SpcrSlotRefreshState）でゼロ GC 管理する。
        /// </summary>
        public void SyncUiOnDemandIfNeeded(bool allowSlotScan = true)
        {
            if (ChaControl == null) return;

            if (StudioAPI.InsideStudio && _slotRefreshState.StudioFkDirty)
            {
                IsStudioSkirtFkActive = LifecycleHooks.QueryStudioSkirtFkActive(ChaControl);
                _slotRefreshState.StudioFkDirty = false;
                _fkLifecycle.SyncQueriedFkState(IsStudioSkirtFkActive);
            }

            EnsureGrabBonesResolvedIfNeeded();

            // ON キャラの検出は RebuildNow が 1 パスで担う。ここは OFF キャラの UI 表示用遅延スキャンのみ。
            if (!allowSlotScan || IsConfigEnabled) return;

            bool isVisible = IsCharaHierarchyReadyForScan();

            if (!_slotRefreshState.ShouldCheckUiSlotRefresh(
                    IsConfigEnabled, true, isVisible, _rebuildPending, Time.frameCount))
            {
                return;
            }

            bool unready = HasUnreadyAccessorySlots();
            var decision = _slotRefreshState.EvaluateUiSlotRefresh(
                IsConfigEnabled,
                true,
                isVisible,
                _rebuildPending,
                unready,
                Time.frameCount,
                Time.realtimeSinceStartup,
                AccessoryReadyTimeout,
                AccessoryRetryDelayFrames);

            if (decision == UiSlotRefreshDecision.RefreshNow)
            {
                RefreshDetectedSlots();
            }
            else if (decision == UiSlotRefreshDecision.RefreshTimedOut)
            {
                // タイムアウト＆最小リトライ回数到達。警告は状態リセットと MarkSlotsClean により待機エピソードにつき 1 回だけ。
                SpcrSkirtPlugin.Log?.LogWarning(
                    $"[Detect] UI slot refresh: accessory wait timed out after {AccessoryReadyTimeout:F1}s on '{ChaControl?.name}'; scanning anyway.");
                RefreshDetectedSlots();
            }
        }

        /// <summary>
        /// 準備が完了していないアクセサリが残っているか。
        /// MoreAccessories はアクセサリを非同期に構築するため、使用中のスロットがまだ仮のオブジェクトなら true を返す。
        /// </summary>
        private bool HasUnreadyAccessorySlots()
        {
            if (!AccessoriesApi.MoreAccessoriesInstalled) return false;
            if (ChaControl == null || ChaControl.objAccessory == null) return false;
            var parts = ChaControl.nowCoordinate != null && ChaControl.nowCoordinate.accessory != null
                ? ChaControl.nowCoordinate.accessory.parts
                : null;
            if (parts == null) return false;

            int count = Mathf.Min(parts.Length, ChaControl.objAccessory.Length);
            for (int i = 0; i < count; i++)
            {
                if (parts[i] == null || parts[i].type == 120) continue;
                var go = ChaControl.objAccessory[i];
                if (go == null) return true;
                // MoreAccessories の仮オブジェクトは Transform が 4 個以下で、Renderer も DynamicBone もまだ持たない。
                // 単純な実アクセサリ（Transform 4 個の指輪や片眼鏡など）は Renderer を持つため、待機の対象にしない。
                if (go.GetComponentsInChildren<Transform>(true).Length <= 4 &&
                    go.GetComponentInChildren<Renderer>(true) == null &&
                    go.GetComponentInChildren<DynamicBone>(true) == null)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>指定フレーム数の経過後に再構築を予約する。予約済みの場合は、長い方の待ち時間を使う。</summary>
        /// <param name="delayFrames">再構築までの待ちフレーム数。</param>
        public void ScheduleRebuild(int delayFrames = 2)
        {
            _rebuildPending = true;
            if (delayFrames > _rebuildDelayFrames)
            {
                _rebuildDelayFrames = delayFrames;
            }
        }

        /// <summary>一覧へ登録し、L2 のコライダー供給者としての登録と、手ボーンの解決・Grab ロックの初期化を行う。</summary>
        protected override void Awake()
        {
            base.Awake();
            if (!AllControllers.Contains(this)) AllControllers.Add(this);
            SkirtSurfaceDeformManager.SyncCharacterSupplier(this);
            ResolveGrabBones();
            ResetGrabLocks();
        }

        /// <summary>
        /// 着替え抑制フラグが立っていた Rebuild の最後に、設定済み Grab スロットへ再アーム要求をラッチする。
        /// settling 中（シーン復元直後の連続着替え）は抑制扱いを維持するため何もしない。
        /// ON 通常経路と OFF 早期ショートサーキットの両方から同じ順序で呼ばれる（Grab 暴発防止の一元化）。
        /// </summary>
        private void ApplyOutfitGrabRearmIfNeeded(bool suppressGrabsOnRebuild)
        {
            if (!suppressGrabsOnRebuild || IsSceneConfigSettling()) return;

            var slots = _config != null ? _config.GrabSlots : null;
            for (int i = 0; i < MaxGrabSlots; i++)
            {
                if (slots == null || i >= slots.Count || slots[i] == null) continue;
                if (slots[i].Enabled && slots[i].Weight > GrabWeightEpsilon)
                {
                    _grabRearmRequired[i] = true;
                }
            }
        }

        /// <summary>再構築の例外処理（LOG1）へ、このコントローラーの操作を渡す値型アダプタ。</summary>
        private struct CharaRebuildErrorHost : ISkirtRebuildErrorHost
        {
            private readonly SpcrSkirtCharaController _owner;

            /// <summary>対象のコントローラーを指定して作成する。</summary>
            public CharaRebuildErrorHost(SpcrSkirtCharaController owner)
            {
                _owner = owner;
            }

            /// <summary>再構築の本体を実行する。</summary>
            public void RebuildNowCore()
            {
                _owner.RebuildNowCore();
            }

            /// <summary>エラーログを出力する。</summary>
            public void LogError(string message)
            {
                SpcrSkirtPlugin.Log?.LogError(message);
            }

            /// <summary>全インスタンスを安全に解放する。</summary>
            public void ReleaseAllSafe(bool restoreDynamicBones)
            {
                _owner.ReleaseAllSafe(restoreDynamicBones);
            }
        }

        /// <summary>直ちに再構築する。例外が発生した場合はログを出力し、全インスタンスを解放する。</summary>
        public void RebuildNow()
        {
            // LOG1: 失敗時は [Rebuild] Rebuild failed: を出力する（[WeightCleanup] Apply failed: とは区別する）。
            var host = new CharaRebuildErrorHost(this);
            SkirtFkLifecycleState.ExecuteRebuildWithCatch(ref host);
        }

        /// <summary>設定から Include（トップス・ボトムス・アクセサリ）の状態を取り出す。設定が null なら全て対象とみなす。</summary>
        private static SkirtIncludeFlags CaptureIncludeFlags(SPCRSkirtConfig cfg)
        {
            return cfg != null
                ? new SkirtIncludeFlags(cfg.IncludeTopClothes, cfg.IncludeBotClothes, cfg.IncludeAccessorySkirts)
                : SkirtIncludeFlags.AllIncluded;
        }

        /// <summary>
        /// B5: Include が除外方向へ変化した場合、MoreAccessories の最大 2 秒待機へ入る前に
        /// 該当実体および共有成分を安全解放し、再検出成功まで再利用させない。
        /// </summary>
        private void ReleaseExcludedInstancesBeforeAccessoryWait(SkirtIncludeFlags currentFlags)
        {
            if (!_hasBuiltIncludeFlags || _instances.Count == 0) return;
            if (!currentFlags.HasExclusionChangeFrom(_builtIncludeFlags)) return;

            bool releasedAny = false;
            var restoredManagedDbs = new HashSet<DynamicBone>();
            for (int i = _instances.Count - 1; i >= 0; i--)
            {
                var inst = _instances[i];
                if (inst == null) continue;
                if (!SkirtDetectionMergeLogic.ShouldReleaseInstanceOnIncludeExclusion(
                    _builtIncludeFlags,
                    currentFlags,
                    inst.IsStandardSkirt,
                    inst.SlotKey,
                    inst.SlotKeys))
                {
                    continue;
                }

                inst.CollectOwnedDynamicBones(restoredManagedDbs);
                inst.DisposeDeformers();
                inst.Teardown(restoreDynamicBones: true);
                _instances.RemoveAt(i);
                releasedAny = true;
            }

            if (!releasedAny) return;

            _fkLifecycle.OnImmediateRelease(invalidatePendingFullBuild: false);
            if (restoredManagedDbs.Count > 0 && IsStudioSkirtFkActive && StudioAPI.InsideStudio)
            {
                LifecycleHooks.ReapplyStudioSkirtDynamicDisableIfFkActive(ChaControl, restoredManagedDbs);
            }

            ResetGrabLocks();
            if (_instances.Count > 0) InitializeBoneWatchers();
            else ClearBoneWatchers();

            for (int i = _detectedSkirtSlots.Count - 1; i >= 0; i--)
            {
                var s = _detectedSkirtSlots[i];
                if (s == null || !SkirtDetectionMergeLogic.IsSlotActiveInUi(s.Owner, s.SlotKey, currentFlags, s.ExcludedByInclude))
                {
                    _detectedSkirtSlots.RemoveAt(i);
                }
            }
            _slotRefreshState.MarkSlotsDirty();
            _builtIncludeFlags = currentFlags;
            _hasBuiltIncludeFlags = _instances.Count > 0;
        }

        /// <summary>
        /// 再構築の本体。無効時は全解放して終え、非表示・FK 中・アクセサリの準備待ちの間は構築を保留する。
        /// 構築時は、検出 → インスタンスの Build → Grab の引き継ぎ → Weight Cleanup → L2 構築 → コライダー同期 → 初回 Settle の順に行う。
        /// </summary>
        private void RebuildNowCore()
        {
            // P2-2: デバウンス窓で残留した遅延フレーム値を次回 ScheduleRebuild に持ち越さないよう、対でリセットする。
            _rebuildPending = false;
            _rebuildDelayFrames = 0;

            // OFF / ChaControl 未生成の早期ショートサーキット（完全ゼロ GC）。
            // 旧来は HasUnreadyAccessorySlots()・RefreshDetectedSlots()・ResolveGrabBones()・Studio FK 全走査を
            // 通過した後に enabled チェックで return していたが、SPCR OFF のモブ・背景キャラでも着替え/アクセ切替の
            // たびにフルスキャンスパイクと GC が発生していた。OFF 経路では物理構築も BuildCatalog も行わず、状態だけ整えて即 return。
            if (!IsConfigEnabled || ChaControl == null)
            {
                _rebuildDeferredUntilVisible = false;
                _accessoryReadyWaitActive = false;
                _pendingLiveGrabSnapshots = null;
                _pendingFkResumeBuild = false;
                _suppressLiveGrabRemapOnNextRebuild = false;
                bool offOutfitRearm = _suppressGrabsOnNextRebuild;
                _suppressGrabsOnNextRebuild = false;

                _fkLifecycle.OnImmediateRelease(invalidatePendingFullBuild: true);
                ReleaseAllSafe(true);
                _detectedSkirtSlots.Clear();
                _slotRefreshState.MarkSlotsDirty();
                Array.Clear(_externalGrabCache, 0, MaxGrabSlots);
                ApplyOutfitGrabRearmIfNeeded(offOutfitRearm);
                return;
            }

            if (!IsCharaHierarchyReadyForScan())
            {
                _accessoryReadyWaitActive = false;
                _pendingFkResumeBuild = false;
                if (_pendingLiveGrabSnapshots == null && _instances.Count > 0 &&
                    !_suppressGrabsOnNextRebuild && !_suppressLiveGrabRemapOnNextRebuild)
                {
                    _pendingLiveGrabSnapshots = CaptureLiveGrabSnapshotsFromCurrentInstances();
                }
                bool deferredOutfitRearm = _suppressGrabsOnNextRebuild;
                _suppressGrabsOnNextRebuild = false;

                _fkLifecycle.OnImmediateRelease(invalidatePendingFullBuild: false);
                ReleaseAllSafe(true);
                _detectedSkirtSlots.Clear();
                _slotRefreshState.MarkSlotsDirty();
                Array.Clear(_externalGrabCache, 0, MaxGrabSlots);
                ApplyOutfitGrabRearmIfNeeded(deferredOutfitRearm);
                _rebuildDeferredUntilVisible = true;
                return;
            }

            _rebuildDeferredUntilVisible = false;

            // C3/R06: 生存中の再構築では B5 事前解放や ReleaseAllSafe の前に原根 Transform スナップショットを採取する。
            if (_pendingLiveGrabSnapshots == null && _instances.Count > 0 &&
                !_suppressGrabsOnNextRebuild && !_suppressLiveGrabRemapOnNextRebuild)
            {
                _pendingLiveGrabSnapshots = CaptureLiveGrabSnapshotsFromCurrentInstances();
            }

            // B5: Include の除外方向変化は、MoreAccessories の最大 2 秒リトライ待機や FK 保留より前に即座に安全解放する。
            var currentIncludeFlags = CaptureIncludeFlags(Config);
            ReleaseExcludedInstancesBeforeAccessoryWait(currentIncludeFlags);

            // R07 / FK2: FK 中は Detect の SMR 張替え・新規 Build（_pausedForFk=false 初期値での起動・Settle 姿勢書戻し）へは進まず、
            // FK 解除（true -> false）時の単一「新規 Build（1 回）」として保留する。
            if (_fkLifecycle.TryDeferFullBuildIfFkActive(EnsureStudioFkStateCurrent(forceQueryInStudio: true)))
            {
                _accessoryReadyWaitActive = false;
                return;
            }

            // MoreAccessories はアクセサリを非同期に構築するため、既存の実体を解放する前に最大 2 秒まで再試行する。
            if (HasUnreadyAccessorySlots())
            {
                if (!_accessoryReadyWaitActive)
                {
                    _accessoryReadyWaitActive = true;
                    _accessoryReadyWaitStart = Time.realtimeSinceStartup;
                }
                if (Time.realtimeSinceStartup - _accessoryReadyWaitStart < AccessoryReadyTimeout)
                {
                    _rebuildPending = true;
                    _rebuildDelayFrames = AccessoryRetryDelayFrames;
                    return;
                }
                SpcrSkirtPlugin.Log?.LogWarning(
                    $"[Detect] Accessory slots still not ready after {AccessoryReadyTimeout:F1}s on '{ChaControl?.name}'; rebuilding anyway.");
            }
            _accessoryReadyWaitActive = false;

            // 途中で return しても Grab の抑制要求を失わないよう、準備待ちの再試行を抜けてから読み取る。
            bool outfitRearm = _suppressGrabsOnNextRebuild;
            _suppressGrabsOnNextRebuild = false;
            bool suppressLiveRemap = _suppressLiveGrabRemapOnNextRebuild;
            _suppressLiveGrabRemapOnNextRebuild = false;
            var liveGrabSnapshots = (!outfitRearm && !suppressLiveRemap) ? _pendingLiveGrabSnapshots : null;
            _pendingLiveGrabSnapshots = null;

            ReleaseAllSafe(true);
            _fkLifecycle.ConsumePendingFullBuild();

            // P2-07: FK 解除由来の Build であることを Build へ渡し、AutoSettleOnInit に依存せず残時間を 0 にする。
            bool resetRestDeltaTimeOnBuild = _pendingFkResumeBuild;
            _pendingFkResumeBuild = false;

            // ON 経路: BuildCatalog はこの 1 回だけ。ApplyDetectedCatalog と Detect(..., catalog) で同じ catalog を共有し、
            // 従来の RefreshDetectedSlots() 内 BuildCatalog と Detect() 内 BuildCatalog の二重実行（2 回→1 回）を解消する。
            var catalog = SkirtDetector.BuildCatalog(ChaControl, Config, null);
            ApplyDetectedCatalog(catalog);

            ResolveGrabBones();
            ResetGrabLocks();
            Array.Clear(_externalGrabCache, 0, MaxGrabSlots);

            ApplyOutfitGrabRearmIfNeeded(outfitRearm);

            // P2-08: 腰基準探索は Detect より前に置く。Detect 返却後（複製済み）に例外すると
            // 未移管の複製と SMR 張替えが残るため、複製が存在しない区間で解決する。
            Transform sharedWaistBone = SkirtDetector.ResolveWaistRootBone(ChaControl);

            var groups = SkirtDetector.Detect(ChaControl, Config, catalog);
            if (groups.Count == 0)
            {
                InitializeBoneWatchers();
                return;
            }

            // R04: Detect → Build 移管中の途中例外で未移管の DetachedSlotHandle が残留しないよう try/finally で回収する。
            using (var transferScope = new SkirtHandleTransferScope<DetachedSlotHandle>())
            {
                for (int i = 0; i < groups.Count; i++)
                {
                    if (groups[i] != null && groups[i].DetachedHandle != null)
                    {
                        transferScope.Track(groups[i].DetachedHandle);
                    }
                }

                // キャラあたり 1 個の共有コライダープールを使用する。
                // 既に初期化済みならポーズ変更中のスロット切替でライブ姿勢再フィットして歪むのを防ぐため再利用する。
                // 初回生成直後（および再利用時）に必ず TickGeometry を 1 回実行し、
                // Build() -> SettlePhysics() -> RebuildDeformers() に未初期化 (0,0,0) コライダーが渡らないようにする。
                if (_colliderPool == null || !_colliderPool.IsInitialized)
                {
                    _colliderPool?.Dispose();
                    _colliderPool = new CharacterColliderPool();
                    _colliderPool.Initialize(ChaControl, Config);
                }
                _colliderPool.TickGeometry(ChaControl, Config);

                for (int i = 0; i < groups.Count; i++)
                {
                    var g = groups[i];
                    var inst = new SkirtSpcrInstance { OutfitGeneration = Outfit.Generation };
                    _instances.Add(inst);
                    if (g != null && g.DetachedHandle != null)
                    {
                        inst.AdoptDetachedHandle(g.DetachedHandle);
                        transferScope.MarkTransferred(g.DetachedHandle);
                    }
                    if (!inst.Build(ChaControl, g, Config, _colliderPool, _initialBonePoseCache, deferMeshLayer: true, dbLeaseRegistry: _dbLeaseRegistry, sharedWaistBone: sharedWaistBone, resetRestDeltaTime: resetRestDeltaTimeOnBuild, deferInitialSettle: true))
                    {
                        inst.Teardown(true);
                        _instances.Remove(inst);
                    }
                }
            }

            if (liveGrabSnapshots != null && _instances.Count > 0)
            {
                ApplyLiveGrabRemapAfterBuild(liveGrabSnapshots);
            }

            _builtIncludeFlags = currentIncludeFlags;
            _hasBuiltIncludeFlags = _instances.Count > 0;

            // 拡張が必要な作業配列は Build 側で確保し、初回の補間・LateUpdate に持ち越さない。
            int maxAnchors = _instances.Count;
            for (int s = 0; s < Config.GrabSlots.Count; s++)
                maxAnchors = Math.Max(maxAnchors, Config.GrabSlots[s]?.Anchors?.Count ?? 0);
            EnsureGrabScratchCapacity(_instances.Count, maxAnchors);

            ApplyAllWeightCleanup();
            for (int priority = 3; priority >= 1; priority--)
                for (int i = 0; i < _instances.Count; i++)
                    if (_instances[i].DeformerPriority == priority) _instances[i].RebuildDeformersCore();
            if (IsStudioSkirtFkActive)
                for (int i = 0; i < _instances.Count; i++) _instances[i].SetPausedForFk(true);

            // P1-9: 全優先度の L2 構築・予約確定後に最終コライダー同期を行い、
            // その後 FK 非稼働かつ実効 AutoSettleOnInit == true の成功実体のみ Initial Settle を各 1 回実行する。
            for (int i = 0; i < _instances.Count; i++)
            {
                _instances[i].SyncColliders(Config);
            }
            if (!IsStudioSkirtFkActive)
            {
                for (int i = 0; i < _instances.Count; i++)
                {
                    _instances[i].TryRunInitialSettle(false);
                }
            }

            SkirtSurfaceDeformManager.SyncCharacterSupplier(this);
            InitializeBoneWatchers();
        }

        /// <summary>FK 休止・復帰の状態機械（FK2/R07）へ、このコントローラーの操作を渡す値型アダプタ。</summary>
        private struct CharaFkHost : ISkirtCharaFkHost
        {
            private readonly SpcrSkirtCharaController _owner;

            /// <summary>対象のコントローラーを指定して作成する。</summary>
            public CharaFkHost(SpcrSkirtCharaController owner)
            {
                _owner = owner;
            }

            /// <summary>設定で SPCR が有効か。</summary>
            public bool IsConfigEnabled => _owner.IsConfigEnabled;
            /// <summary>キャラの階層を走査できる状態か。</summary>
            public bool IsCharaHierarchyReadyForScan => _owner.IsCharaHierarchyReadyForScan();
            /// <summary>再構築が表示時まで延期されているか。</summary>
            public bool IsRebuildDeferredUntilVisible => _owner._rebuildDeferredUntilVisible;
            /// <summary>現在のインスタンス数。</summary>
            public int InstanceCount => _owner._instances.Count;

            /// <summary>新規 Build がアクセサリの準備待ちで保留されているか。</summary>
            public bool IsFullBuildDeferredByAccessoryWait =>
                _owner._rebuildPending && _owner._accessoryReadyWaitActive;

            /// <summary>エラーログを出力する。</summary>
            public void LogError(string message)
            {
                SpcrSkirtPlugin.Log?.LogError(message);
            }

            /// <summary>FK 休止中のインスタンスが 1 つでもあるか。</summary>
            public bool HasAnyFkPausedInstance()
            {
                for (int i = 0; i < _owner._instances.Count; i++)
                {
                    var inst = _owner._instances[i];
                    if (inst != null && inst.IsPausedForFk) return true;
                }
                return false;
            }

            /// <summary>未適用の Weight Cleanup 変更を持つインスタンスが 1 つでもあるか。</summary>
            public bool HasAnyPendingWeightCleanup()
            {
                for (int i = 0; i < _owner._instances.Count; i++)
                {
                    var inst = _owner._instances[i];
                    if (inst != null && inst.HasPendingWeightCleanupChange(_owner.Config)) return true;
                }
                return false;
            }

            /// <summary>Grab のロックを解除し、全インスタンスの Grab スロットを消去する。</summary>
            public void ResetGrabLocksAndClearAllSlots()
            {
                _owner.ResetGrabLocks();
                for (int i = 0; i < _owner._instances.Count; i++)
                {
                    _owner._instances[i]?.ClearAllGrabSlots();
                }
            }

            /// <summary>全インスタンスを FK 休止へ移す。</summary>
            public void EnterFkPauseAllInstances()
            {
                for (int i = 0; i < _owner._instances.Count; i++)
                {
                    _owner._instances[i]?.EnterFkPause();
                }
            }

            /// <summary>全インスタンスの FK 休止状態を冪等に更新する。</summary>
            public void RefreshFkPauseIdempotent()
            {
                for (int i = 0; i < _owner._instances.Count; i++)
                {
                    _owner._instances[i]?.RefreshFkPauseIdempotent();
                }
            }

            /// <summary>全インスタンスが所有する DynamicBone を再停止する。</summary>
            public void ReapplyOwnedDynamicBonesDisableAll()
            {
                for (int i = 0; i < _owner._instances.Count; i++)
                {
                    _owner._instances[i]?.ReapplyOwnedDynamicBonesDisable();
                }
            }

            /// <summary>全インスタンスを解放し、再構築を表示時まで延期する。</summary>
            public void DeferResumeUntilVisible()
            {
                _owner.ReleaseAllSafe(true);
                _owner._rebuildDeferredUntilVisible = true;
            }

            /// <summary>FK 解除由来の新規 Build を 1 回要求する。</summary>
            public void ExecuteSingleFullBuild()
            {
                _owner._rebuildDeferredUntilVisible = false;
                // P2-07: FK 解除由来の Build フラグは待機中も保持し、Build 実行時に消費する。
                _owner._pendingFkResumeBuild = true;
                _owner.RebuildNow();
            }

            /// <summary>段階 1: 複製ボーンを再接続する。</summary>
            public void Step1ReconnectDetachedBones(int instanceIndex)
            {
                _owner._instances[instanceIndex]?.ReconnectDetachedBonesForFkResume();
            }

            /// <summary>段階 2: ジョブを初期化せずに設定を反映する。</summary>
            public void Step2ApplyConfigWithoutInit(int instanceIndex, bool forceRefreshConfig)
            {
                _owner._instances[instanceIndex]?.ApplyConfigWithoutInitBeforeFkResume(_owner.Config, forceRefreshConfig);
            }

            /// <summary>段階 3: 所有する DynamicBone を再停止する。</summary>
            public void Step3ReapplyOwnedDynamicBonesDisable(int instanceIndex)
            {
                _owner._instances[instanceIndex]?.ReapplyOwnedDynamicBonesDisable();
            }

            /// <summary>段階 4: Controller を起動する。成功時は true。</summary>
            public bool Step4TryActivateControllerOnce(int instanceIndex)
            {
                var inst = _owner._instances[instanceIndex];
                return inst != null && inst.TryActivateControllerForFkResume(_owner.Config);
            }

            /// <summary>FK 復帰後のインスタンスが正常に稼働しているか。</summary>
            public bool IsInstanceActiveAfterFkResume(int instanceIndex)
            {
                var inst = _owner._instances[instanceIndex];
                return inst != null
                    && !inst.IsPausedForFk
                    && inst.Controller != null
                    && inst.Controller.IsRuntimeActive
                    && inst.Controller.IsJobInitialized;
            }

            /// <summary>復帰に失敗したインスタンスを解放し、一覧から取り除く。</summary>
            public void RollbackFailedInstanceOnFkResume(int instanceIndex)
            {
                var inst = _owner._instances[instanceIndex];
                if (inst != null)
                {
                    inst.DisposeDeformers();
                    inst.Teardown(true);
                }
                _owner._instances.RemoveAt(instanceIndex);
            }

            /// <summary>復帰失敗後の再構築を 1 フレーム後に予約する。</summary>
            public void ScheduleFallbackRebuildAfterResumeFailure()
            {
                _owner.ResetGrabLocks();
                if (_owner._instances.Count > 0) _owner.InitializeBoneWatchers();
                else _owner.ClearBoneWatchers();
                _owner.ScheduleRebuild(1);
            }

            /// <summary>段階 5: 全 L2 変形を破棄し、キャラ全体の Weight Cleanup を優先度順に適用する。</summary>
            public void Step5ApplyCharacterWeightCleanupByPriority()
            {
                try
                {
                    for (int i = 0; i < _owner._instances.Count; i++)
                    {
                        _owner._instances[i]?.DisposeDeformers();
                    }
                    _owner.ApplyAllWeightCleanup();
                }
                catch (Exception ex)
                {
                    SpcrSkirtPlugin.Log?.LogError(SkirtFkLifecycleState.WeightCleanupApplyFailedLogPrefix + ex);
                    _owner.ReleaseAllSafe(true);
                }
            }

            /// <summary>段階 6: L2 を優先度順に再開または再構築し、コライダーを同期する。</summary>
            public void Step6ResumeOrRebuildLayer2ByPriority(bool forceRebuildDeformers)
            {
                for (int priority = 3; priority >= 1; priority--)
                {
                    for (int i = 0; i < _owner._instances.Count; i++)
                    {
                        var inst = _owner._instances[i];
                        if (inst != null && inst.DeformerPriority == priority)
                        {
                            inst.CompleteDeformersAfterFkResume(_owner.Config, forceRebuildDeformers);
                        }
                    }
                }
                for (int i = 0; i < _owner._instances.Count; i++)
                {
                    _owner._instances[i]?.SyncColliders(_owner.Config);
                }
                SkirtSurfaceDeformManager.SyncCharacterSupplier(_owner);
            }
        }

        /// <summary>Studio のスカート FK の切り替え通知を受け、全インスタンスを休止または復帰させる（FK1/FK2/R07）。</summary>
        public void OnStudioSkirtFkChanged(bool active)
        {
            IsStudioSkirtFkActive = active;
            // イベントが最新値を直接通知するため、オンデマンド同期側の再クエリは不要（P1-1/FK 初期状態）。
            _slotRefreshState.StudioFkDirty = false;

            var host = new CharaFkHost(this);
            SkirtFkLifecycleState.HandleStudioSkirtFkNotification(ref _fkLifecycle, ref host, active);
        }

        /// <summary>全インスタンスをワープさせ、L2 の変形残差を消去する。FK 中は何もしない。</summary>
        public void WarpAll()
        {
            if (EnsureStudioFkStateCurrent()) return;
            for (int i = 0; i < _instances.Count; i++)
            {
                _instances[i].Warp();
            }
        }

        /// <summary>全インスタンスを現在の姿勢で落ち着かせる（Settle）。FK 中は何もしない。</summary>
        public void SettleAll()
        {
            if (EnsureStudioFkStateCurrent()) return;
            for (int i = 0; i < _instances.Count; i++)
            {
                _instances[i].SettlePhysics(Config);
            }
        }

        /// <summary>全インスタンスの物理をリセットする。FK 中は何もしない。</summary>
        public void ResetAllPhysics()
        {
            if (EnsureStudioFkStateCurrent()) return;
            for (int i = 0; i < _instances.Count; i++)
            {
                _instances[i].ResetPhysics(Config);
            }
        }

        /// <summary>Grab スロット 0 が有効か。</summary>
        public bool Grab0Enabled
        {
            get { var slot = GetGrabSlot(0); return slot != null && slot.Enabled; }
            set { var slot = GetGrabSlot(0); if (slot == null || !GctValueGate.BoolChanged(slot.Enabled, value)) return; slot.Enabled = value; _hasModifiedData = true; }
        }

        /// <summary>Grab スロット 0 の強さ（0..1 に制限）。</summary>
        public float Grab0Weight
        {
            get { var slot = GetGrabSlot(0); return slot != null ? slot.Weight : 0f; }
            set
            {
                var slot = GetGrabSlot(0);
                if (slot == null) return;
                float clamped = Mathf.Clamp01(value);
                if (!GctValueGate.FloatChanged(slot.Weight, clamped)) return;
                slot.Weight = clamped;
                _hasModifiedData = true;
            }
        }

        /// <summary>Grab スロット 0 で掴む位置の深度比（0..1 に制限）。スロットがなければ 0.85 を返す。</summary>
        public float Grab0Depth
        {
            get { var slot = GetGrabSlot(0); return slot != null ? slot.DepthRatio : 0.85f; }
            set
            {
                var slot = GetGrabSlot(0);
                if (slot == null) return;
                float clamped = Mathf.Clamp(value, 0.00f, 1.00f);
                if (!GctValueGate.FloatChanged(slot.DepthRatio, clamped)) return;
                slot.DepthRatio = clamped;
                _hasModifiedData = true;
            }
        }

        /// <summary>Grab スロット 0 のターゲットからのオフセット（各軸 ±0.30 に制限）。</summary>
        public Vector3 Grab0Offset
        {
            get
            {
                var slot = GetGrabSlot(0);
                return slot != null && slot.LocalOffset != null ? slot.LocalOffset.ToVector3() : Vector3.zero;
            }
            set
            {
                var slot = GetGrabSlot(0);
                if (slot == null) return;
                var offset = slot.LocalOffset;
                if (offset == null)
                {
                    offset = new Vector3Dto(0f, 0f, 0f);
                    slot.LocalOffset = offset;
                }
                float x = Mathf.Clamp(value.x, -0.30f, 0.30f);
                float y = Mathf.Clamp(value.y, -0.30f, 0.30f);
                float z = Mathf.Clamp(value.z, -0.30f, 0.30f);
                if (!GctValueGate.VectorChanged(offset.X, offset.Y, offset.Z, x, y, z)) return;
                offset.X = x;
                offset.Y = y;
                offset.Z = z;
                _hasModifiedData = true;
            }
        }

        /// <summary>Grab スロット 1 が有効か。</summary>
        public bool Grab1Enabled
        {
            get { var slot = GetGrabSlot(1); return slot != null && slot.Enabled; }
            set { var slot = GetGrabSlot(1); if (slot == null || !GctValueGate.BoolChanged(slot.Enabled, value)) return; slot.Enabled = value; _hasModifiedData = true; }
        }

        /// <summary>Grab スロット 1 の強さ（0..1 に制限）。</summary>
        public float Grab1Weight
        {
            get { var slot = GetGrabSlot(1); return slot != null ? slot.Weight : 0f; }
            set
            {
                var slot = GetGrabSlot(1);
                if (slot == null) return;
                float clamped = Mathf.Clamp01(value);
                if (!GctValueGate.FloatChanged(slot.Weight, clamped)) return;
                slot.Weight = clamped;
                _hasModifiedData = true;
            }
        }

        /// <summary>Grab スロット 1 で掴む位置の深度比（0..1 に制限）。スロットがなければ 0.85 を返す。</summary>
        public float Grab1Depth
        {
            get { var slot = GetGrabSlot(1); return slot != null ? slot.DepthRatio : 0.85f; }
            set
            {
                var slot = GetGrabSlot(1);
                if (slot == null) return;
                float clamped = Mathf.Clamp(value, 0.00f, 1.00f);
                if (!GctValueGate.FloatChanged(slot.DepthRatio, clamped)) return;
                slot.DepthRatio = clamped;
                _hasModifiedData = true;
            }
        }

        /// <summary>Grab スロット 1 のターゲットからのオフセット（各軸 ±0.30 に制限）。</summary>
        public Vector3 Grab1Offset
        {
            get
            {
                var slot = GetGrabSlot(1);
                return slot != null && slot.LocalOffset != null ? slot.LocalOffset.ToVector3() : Vector3.zero;
            }
            set
            {
                var slot = GetGrabSlot(1);
                if (slot == null) return;
                var offset = slot.LocalOffset;
                if (offset == null)
                {
                    offset = new Vector3Dto(0f, 0f, 0f);
                    slot.LocalOffset = offset;
                }
                float x = Mathf.Clamp(value.x, -0.30f, 0.30f);
                float y = Mathf.Clamp(value.y, -0.30f, 0.30f);
                float z = Mathf.Clamp(value.z, -0.30f, 0.30f);
                if (!GctValueGate.VectorChanged(offset.X, offset.Y, offset.Z, x, y, z)) return;
                offset.X = x;
                offset.Y = y;
                offset.Z = z;
                _hasModifiedData = true;
            }
        }

        /// <summary>Grab スロット 2 が有効か。</summary>
        public bool Grab2Enabled
        {
            get { var slot = GetGrabSlot(2); return slot != null && slot.Enabled; }
            set { var slot = GetGrabSlot(2); if (slot == null || !GctValueGate.BoolChanged(slot.Enabled, value)) return; slot.Enabled = value; _hasModifiedData = true; }
        }

        /// <summary>Grab スロット 2 の強さ（0..1 に制限）。</summary>
        public float Grab2Weight
        {
            get { var slot = GetGrabSlot(2); return slot != null ? slot.Weight : 0f; }
            set
            {
                var slot = GetGrabSlot(2);
                if (slot == null) return;
                float clamped = Mathf.Clamp01(value);
                if (!GctValueGate.FloatChanged(slot.Weight, clamped)) return;
                slot.Weight = clamped;
                _hasModifiedData = true;
            }
        }

        /// <summary>Grab スロット 2 で掴む位置の深度比（0..1 に制限）。スロットがなければ 0.85 を返す。</summary>
        public float Grab2Depth
        {
            get { var slot = GetGrabSlot(2); return slot != null ? slot.DepthRatio : 0.85f; }
            set
            {
                var slot = GetGrabSlot(2);
                if (slot == null) return;
                float clamped = Mathf.Clamp(value, 0.00f, 1.00f);
                if (!GctValueGate.FloatChanged(slot.DepthRatio, clamped)) return;
                slot.DepthRatio = clamped;
                _hasModifiedData = true;
            }
        }

        /// <summary>Grab スロット 2 のターゲットからのオフセット（各軸 ±0.30 に制限）。</summary>
        public Vector3 Grab2Offset
        {
            get
            {
                var slot = GetGrabSlot(2);
                return slot != null && slot.LocalOffset != null ? slot.LocalOffset.ToVector3() : Vector3.zero;
            }
            set
            {
                var slot = GetGrabSlot(2);
                if (slot == null) return;
                var offset = slot.LocalOffset;
                if (offset == null)
                {
                    offset = new Vector3Dto(0f, 0f, 0f);
                    slot.LocalOffset = offset;
                }
                float x = Mathf.Clamp(value.x, -0.30f, 0.30f);
                float y = Mathf.Clamp(value.y, -0.30f, 0.30f);
                float z = Mathf.Clamp(value.z, -0.30f, 0.30f);
                if (!GctValueGate.VectorChanged(offset.X, offset.Y, offset.Z, x, y, z)) return;
                offset.X = x;
                offset.Y = y;
                offset.Z = z;
                _hasModifiedData = true;
            }
        }

        /// <summary>Grab スロット 3 が有効か。</summary>
        public bool Grab3Enabled
        {
            get { var slot = GetGrabSlot(3); return slot != null && slot.Enabled; }
            set { var slot = GetGrabSlot(3); if (slot == null || !GctValueGate.BoolChanged(slot.Enabled, value)) return; slot.Enabled = value; _hasModifiedData = true; }
        }

        /// <summary>Grab スロット 3 の強さ（0..1 に制限）。</summary>
        public float Grab3Weight
        {
            get { var slot = GetGrabSlot(3); return slot != null ? slot.Weight : 0f; }
            set
            {
                var slot = GetGrabSlot(3);
                if (slot == null) return;
                float clamped = Mathf.Clamp01(value);
                if (!GctValueGate.FloatChanged(slot.Weight, clamped)) return;
                slot.Weight = clamped;
                _hasModifiedData = true;
            }
        }

        /// <summary>Grab スロット 3 で掴む位置の深度比（0..1 に制限）。スロットがなければ 0.85 を返す。</summary>
        public float Grab3Depth
        {
            get { var slot = GetGrabSlot(3); return slot != null ? slot.DepthRatio : 0.85f; }
            set
            {
                var slot = GetGrabSlot(3);
                if (slot == null) return;
                float clamped = Mathf.Clamp(value, 0.00f, 1.00f);
                if (!GctValueGate.FloatChanged(slot.DepthRatio, clamped)) return;
                slot.DepthRatio = clamped;
                _hasModifiedData = true;
            }
        }

        /// <summary>Grab スロット 3 のターゲットからのオフセット（各軸 ±0.30 に制限）。</summary>
        public Vector3 Grab3Offset
        {
            get
            {
                var slot = GetGrabSlot(3);
                return slot != null && slot.LocalOffset != null ? slot.LocalOffset.ToVector3() : Vector3.zero;
            }
            set
            {
                var slot = GetGrabSlot(3);
                if (slot == null) return;
                var offset = slot.LocalOffset;
                if (offset == null)
                {
                    offset = new Vector3Dto(0f, 0f, 0f);
                    slot.LocalOffset = offset;
                }
                float x = Mathf.Clamp(value.x, -0.30f, 0.30f);
                float y = Mathf.Clamp(value.y, -0.30f, 0.30f);
                float z = Mathf.Clamp(value.z, -0.30f, 0.30f);
                if (!GctValueGate.VectorChanged(offset.X, offset.Y, offset.Z, x, y, z)) return;
                offset.X = x;
                offset.Y = y;
                offset.Z = z;
                _hasModifiedData = true;
            }
        }

        /// <summary>Timeline / GCT 用の風力。個別の物理設定を持つグループのインスタンスには反映しない。</summary>
        public Vector3 TimelineWindForce
        {
            get { var wind = Config.WindForce; return wind != null ? wind.ToVector3() : Vector3.zero; }
            set
            {
                var wind = Config.WindForce;
                if (wind == null)
                {
                    wind = new Vector3Dto(0f, 0f, 0f);
                    Config.WindForce = wind;
                }
                if (!GctValueGate.VectorChanged(wind.X, wind.Y, wind.Z, value.x, value.y, value.z)) return;
                wind.X = value.x;
                wind.Y = value.y;
                wind.Z = value.z;
                _hasModifiedData = true;
                for (int i = 0; i < _instances.Count; i++)
                {
                    if (_instances[i].UsesCustomSlotPhysics) continue;
                    _instances[i].SetRuntimeWind(value);
                }
            }
        }

        /// <summary>Timeline / GCT 用の重力。個別の物理設定を持つグループのインスタンスには反映しない。</summary>
        public Vector3 TimelineGravity
        {
            get { var gravity = Config.Gravity; return gravity != null ? gravity.ToVector3() : Vector3.zero; }
            set
            {
                var gravity = Config.Gravity;
                if (gravity == null)
                {
                    gravity = new Vector3Dto(0f, -9.8f, 0f);
                    Config.Gravity = gravity;
                }
                if (!GctValueGate.VectorChanged(gravity.X, gravity.Y, gravity.Z, value.x, value.y, value.z)) return;
                gravity.X = value.x;
                gravity.Y = value.y;
                gravity.Z = value.z;
                _hasModifiedData = true;
                for (int i = 0; i < _instances.Count; i++)
                {
                    if (_instances[i].UsesCustomSlotPhysics) continue;
                    _instances[i].SetRuntimeGravity(value);
                }
            }
        }

        /// <summary>Timeline / GCT 用のアニメーションへのブレンド率（0..1 に制限）。個別の物理設定を持つグループのインスタンスには反映しない。</summary>
        public float TimelineBlendRatio
        {
            get { return Config.BlendRatio; }
            set
            {
                float clamped = Mathf.Clamp01(value);
                if (!GctValueGate.FloatChanged(Config.BlendRatio, clamped)) return;
                Config.BlendRatio = clamped;
                _hasModifiedData = true;
                for (int i = 0; i < _instances.Count; i++)
                {
                    if (_instances[i].UsesCustomSlotPhysics) continue;
                    _instances[i].SetRuntimeBlendRatio(clamped);
                }
            }
        }

        /// <summary>Timeline / GCT 用の Surface Deform（L2）の有効状態。変更時は稼働中のインスタンスへ設定を反映し直す。</summary>
        public bool TimelineSurfaceDeformEnabled
        {
            get { return Config.EnableSurfaceDeform; }
            set
            {
                if (!GctValueGate.BoolChanged(Config.EnableSurfaceDeform, value)) return;
                Config.EnableSurfaceDeform = value;
                _hasModifiedData = true;
                if (Config.Enabled && _instances.Count > 0)
                {
                    if (SkirtPipelineDiagnostics.Enabled) SkirtPipelineDiagnostics.StartDeformSwitch();
                    ApplyParametersInPlace(false);
                    if (SkirtPipelineDiagnostics.Enabled) SkirtPipelineDiagnostics.EndDeformSwitch();
                }
            }
        }

        /// <summary>Timeline / GCT 用の Surface Deform の最大変位（0.005..0.08 に制限）。全インスタンスへ反映する。</summary>
        public float TimelineSurfaceDeformMaxOffset
        {
            get { return Config.SurfaceDeformMaxOffset; }
            set
            {
                float clamped = Mathf.Clamp(value, 0.005f, 0.08f);
                if (!GctValueGate.FloatChanged(Config.SurfaceDeformMaxOffset, clamped)) return;
                Config.SurfaceDeformMaxOffset = clamped;
                _hasModifiedData = true;
                for (int i = 0; i < _instances.Count; i++) _instances[i].SetSurfaceDeformMaxOffsetInPlace(clamped);
            }
        }

        /// <summary>Timeline / GCT 用の Surface Deform の余白（0..0.015 に制限）。全インスタンスへ反映する。</summary>
        public float TimelineSurfaceDeformMargin
        {
            get { return Config.SurfaceDeformMargin; }
            set
            {
                float clamped = Mathf.Clamp(value, 0f, 0.015f);
                if (!GctValueGate.FloatChanged(Config.SurfaceDeformMargin, clamped)) return;
                Config.SurfaceDeformMargin = clamped;
                _hasModifiedData = true;
                for (int i = 0; i < _instances.Count; i++) _instances[i].SetSurfaceDeformMarginInPlace(clamped);
            }
        }

        /// <summary>Timeline / GCT 用の横方向の伸び剛性（0..1 に制限）。非有限値は 0.65 とみなす。個別の物理設定を持つグループのインスタンスには反映しない。</summary>
        public float TimelineHorizontalTension
        {
            get { return Config.HorizontalTension; }
            set
            {
                value = float.IsNaN(value) || float.IsInfinity(value) ? 0.65f : Mathf.Clamp01(value);
                if (!GctValueGate.FloatChanged(Config.HorizontalTension, value)) return;
                Config.HorizontalTension = value;
                _hasModifiedData = true;
                for (int i = 0; i < _instances.Count; i++)
                {
                    if (_instances[i].UsesCustomSlotPhysics) continue;
                    _instances[i].SetHorizontalTensionInPlace(value);
                }
            }
        }

        /// <summary>Timeline / GCT 用の横方向の縮み剛性（0..1 に制限）。非有限値は 0.45 とみなす。個別の物理設定を持つグループのインスタンスには反映しない。</summary>
        public float TimelineHorizontalCompression
        {
            get { return Config.HorizontalCompression; }
            set
            {
                value = float.IsNaN(value) || float.IsInfinity(value) ? 0.45f : Mathf.Clamp01(value);
                if (!GctValueGate.FloatChanged(Config.HorizontalCompression, value)) return;
                Config.HorizontalCompression = value;
                _hasModifiedData = true;
                for (int i = 0; i < _instances.Count; i++)
                {
                    if (_instances[i].UsesCustomSlotPhysics) continue;
                    _instances[i].SetHorizontalCompressionInPlace(value);
                }
            }
        }

        /// <summary>Timeline / GCT 用の擬似波の振幅。個別の物理設定を持つグループのインスタンスには反映しない。</summary>
        public float TimelineFakeWavePower
        {
            get { return Config.FakeWavePower; }
            set
            {
                if (!GctValueGate.FloatChanged(Config.FakeWavePower, value)) return;
                Config.FakeWavePower = value;
                _hasModifiedData = true;
                for (int i = 0; i < _instances.Count; i++)
                {
                    if (_instances[i].UsesCustomSlotPhysics) continue;
                    _instances[i].SetFakeWavePowerInPlace(value);
                }
            }
        }

        /// <summary>Timeline / GCT 用の擬似波の速さ。個別の物理設定を持つグループのインスタンスには反映しない。</summary>
        public float TimelineFakeWaveSpeed
        {
            get { return Config.FakeWaveSpeed; }
            set
            {
                if (!GctValueGate.FloatChanged(Config.FakeWaveSpeed, value)) return;
                Config.FakeWaveSpeed = value;
                _hasModifiedData = true;
                for (int i = 0; i < _instances.Count; i++)
                {
                    if (_instances[i].UsesCustomSlotPhysics) continue;
                    _instances[i].SetFakeWaveSpeedInPlace(value);
                }
            }
        }

        /// <summary>グループ ID が null または空文字なら、既定グループ（"skirt"）の ID に置き換える。</summary>
        private void ResolveTimelineGroupId(ref string groupId)
        {
            if (string.IsNullOrEmpty(groupId)) groupId = PhysicsGroupIds.Default;
        }

        /// <summary>
        /// グループ指定の Timeline 実値を読み出す（F3 反映）。
        /// 該当グループの稼働インスタンスがあればランタイム実値を優先し、
        /// なければグループ設定 CustomPhysics → キャラ共通物理の順に参照する。
        /// </summary>
        public bool TryGetTimelineGroupFloat(string groupId, string paramId, out float value)
        {
            value = 0f;
            ResolveTimelineGroupId(ref groupId);

            for (int i = 0; i < _instances.Count; i++)
            {
                var inst = _instances[i];
                if (inst == null || !string.Equals(inst.PhysicsGroupId, groupId, StringComparison.Ordinal)) continue;
                if (!inst.TryGetRuntimeFloat(paramId, out value)) return false;
                return true;
            }

            var physics = Config.GetEditablePhysicsReadOnly(groupId);
            if (physics == null) return false;

            switch (paramId)
            {
            case "phys.blendRatio": value = physics.BlendRatio; return true;
            case "phys.horizontalTension": value = physics.HorizontalTension; return true;
            case "phys.horizontalCompression": value = physics.HorizontalCompression; return true;
            case "phys.fakeWavePower": value = physics.FakeWavePower; return true;
            case "phys.fakeWaveSpeed": value = physics.FakeWaveSpeed; return true;
            case "deform.maxOffset": value = physics.SurfaceDeformMaxOffset; return true;
            case "deform.margin": value = physics.SurfaceDeformMargin; return true;
            }
            return false;
        }

        /// <summary>
        /// グループ指定の Timeline ベクトル値（風力・重力）を読み出す。
        /// 参照順は <see cref="TryGetTimelineGroupFloat"/> と同じ。
        /// </summary>
        public bool TryGetTimelineGroupVector(string groupId, string paramId, out Vector3 value)
        {
            value = Vector3.zero;
            ResolveTimelineGroupId(ref groupId);

            for (int i = 0; i < _instances.Count; i++)
            {
                var inst = _instances[i];
                if (inst == null || !string.Equals(inst.PhysicsGroupId, groupId, StringComparison.Ordinal)) continue;
                if (!inst.TryGetRuntimeVector(paramId, out value)) return false;
                return true;
            }

            var physics = Config.GetEditablePhysicsReadOnly(groupId);
            if (physics == null) return false;

            switch (paramId)
            {
            case "phys.wind": value = physics.WindForce != null ? physics.WindForce.ToVector3() : Vector3.zero; return true;
            case "phys.gravity": value = physics.Gravity != null ? physics.Gravity.ToVector3() : Vector3.zero; return true;
            }
            return false;
        }

        /// <summary>
        /// Timeline 補間を「指定グループに属するインスタンス」へだけ反映する（ISSUE-004 / 6.3）。
        /// 遅延 CustomPhysics を生成せず、ランタイム値のみを更新する（F3 反映）。
        /// groupId が空文字のときは既定グループ（"skirt"）として扱う。
        /// </summary>
        public void ApplyTimelineGroupFloat(string groupId, string paramId, float value)
        {
            ResolveTimelineGroupId(ref groupId);
            for (int i = 0; i < _instances.Count; i++)
            {
                var inst = _instances[i];
                if (inst == null || !string.Equals(inst.PhysicsGroupId, groupId, StringComparison.Ordinal)) continue;

                switch (paramId)
                {
                case "phys.blendRatio":
                    inst.SetRuntimeBlendRatio(Mathf.Clamp01(value));
                    break;
                case "phys.horizontalTension":
                    inst.SetHorizontalTensionInPlace(value);
                    break;
                case "phys.horizontalCompression":
                    inst.SetHorizontalCompressionInPlace(value);
                    break;
                case "phys.fakeWavePower":
                    inst.SetFakeWavePowerInPlace(value);
                    break;
                case "phys.fakeWaveSpeed":
                    inst.SetFakeWaveSpeedInPlace(value);
                    break;
                case "deform.maxOffset":
                    inst.SetSurfaceDeformMaxOffsetInPlace(value);
                    break;
                case "deform.margin":
                    inst.SetSurfaceDeformMarginInPlace(value);
                    break;
                }
            }
        }

        /// <summary><see cref="ApplyTimelineGroupFloat"/> のベクトル版。風力・重力のランタイム値だけを更新する。</summary>
        public void ApplyTimelineGroupVector(string groupId, string paramId, Vector3 value)
        {
            ResolveTimelineGroupId(ref groupId);
            for (int i = 0; i < _instances.Count; i++)
            {
                var inst = _instances[i];
                if (inst == null || !string.Equals(inst.PhysicsGroupId, groupId, StringComparison.Ordinal)) continue;

                switch (paramId)
                {
                case "phys.wind":
                    inst.SetRuntimeWind(value);
                    break;
                case "phys.gravity":
                    inst.SetRuntimeGravity(value);
                    break;
                }
            }
        }

        /// <summary>
        /// 全 Grab スロット・全インスタンスのロックおよび第 2 層アンカーを一括クリアする（N9）。
        /// </summary>
        public void ResetGrabLocks()
        {
            for (int i = 0; i < MaxGrabSlots; i++)
            {
                _grabInstanceIndex[i] = -1;
                _grabPointIndex[i] = -1;
                _grabLocked[i] = false;
                _grabActive[i] = false;
                _grabResolvedGroupId[i] = null;
                _grabUnresolvedReasons[i] = SkirtGrabUnresolvedReason.None;
                _lastPickWasOutOfRange[i] = false;
            }

            for (int i = 0; i < _instances.Count; i++)
            {
                var inst = _instances[i];
                if (inst == null) continue;
                inst.ResetGrabLocks();
            }
        }

        /// <summary>Grab 解決用の作業配列を、指定したインスタンス数とアンカー数が入る大きさまで拡張する。</summary>
        private void EnsureGrabScratchCapacity(int n, int anchors)
        {
            if (_grabInstanceViewsScratch.Length < n)
            {
                int cap = Math.Max(n, _grabInstanceViewsScratch.Length * 2);
                _grabInstanceViewsScratch = new SkirtGrabInstanceView[cap];
                _grabResolvedChainsScratch = new int[cap];
                _grabResolvedDepthsScratch = new float[cap];
            }
            if (_grabAnchorViewsScratch.Length < anchors)
                _grabAnchorViewsScratch = new SkirtGrabAnchorView[Math.Max(anchors, _grabAnchorViewsScratch.Length * 2)];
        }

        /// <summary>全インスタンスの Grab 判定用情報を作業配列へ書き込む。</summary>
        /// <param name="computeNearest">Grab を許可したインスタンスで、目標に最も近いポイントも求めるか。</param>
        /// <param name="worldTarget">最近点の探索に使うワールド座標。</param>
        /// <returns>書き込んだ件数（インスタンス数）。</returns>
        private int PopulateGrabInstanceViewsScratch(bool computeNearest, Vector3 worldTarget)
        {
            int n = _instances.Count;
            EnsureGrabScratchCapacity(n, 0);
            for (int i = 0; i < n; i++)
            {
                var inst = _instances[i];
                if (inst == null)
                {
                    _grabInstanceViewsScratch[i] = default(SkirtGrabInstanceView);
                    _grabInstanceViewsScratch[i].NearestPointIndex = -1;
                    _grabInstanceViewsScratch[i].NearestDistanceSq = float.MaxValue;
                    continue;
                }

                var grp = Config.FindGroup(inst.PhysicsGroupId);
                bool allowGrab = grp != null && grp.AllowGrab;
                int nearestPt = -1;
                float nearestSq = float.MaxValue;
                if (computeNearest && allowGrab && inst.GrabChainCount > 0)
                {
                    nearestPt = inst.FindNearestGrabPointIndex(worldTarget, out nearestSq);
                }

                _grabInstanceViewsScratch[i] = new SkirtGrabInstanceView
                {
                    SlotKey = inst.SlotKey ?? string.Empty,
                    OriginSlotKey = inst.OriginSlotKey ?? string.Empty,
                    SlotKeys = inst.SlotKeys,
                    PhysicsGroupId = inst.PhysicsGroupId ?? string.Empty,
                    AllowGrab = allowGrab,
                    IsSharedBody = inst.Kind == SkirtSlotKind.SharedBodySkirt,
                    BuiltChainCount = inst.GrabChainCount,
                    Topology = inst.SkirtChainTopology,
                    InitialAnglesRad = inst.InitialChainAnglesRad,
                    InitialAnglesValid = inst.InitialChainAnglesValid,
                    NearestPointIndex = nearestPt,
                    NearestDistanceSq = nearestSq
                };
            }
            return n;
        }

        /// <summary>null を除いたアンカーを作業配列へ書き込み、その件数を返す。</summary>
        private int PopulateGrabAnchorViewsScratch(List<GrabInstanceAnchor> anchors)
        {
            if (anchors == null || anchors.Count == 0) return 0;
            int rawCount = anchors.Count;
            EnsureGrabScratchCapacity(0, rawCount);
            int valid = 0;
            for (int i = 0; i < rawCount; i++)
            {
                var a = anchors[i];
                if (a == null) continue;
                _grabAnchorViewsScratch[valid++] = new SkirtGrabAnchorView
                {
                    SlotKey = a.SlotKey ?? string.Empty,
                    ChainIndex = a.ChainIndex,
                    DepthRatio = a.DepthRatio
                };
            }
            return valid;
        }

        /// <summary>
        /// Grab スロットを代表するインスタンスを、設定を変更せずに選ぶ（UI 表示・入力検査・診断用）。
        /// </summary>
        /// <param name="slotIndex">Grab スロットの番号。</param>
        /// <param name="representative">選ばれたインスタンス。選べなければ null。</param>
        /// <param name="reason">選べなかった理由。</param>
        /// <param name="overrideChainIndex">設定値の代わりに使うチェーン番号。省略時は設定値を使う。</param>
        private bool TrySelectSlotRepresentativeInstance(
            int slotIndex,
            out SkirtSpcrInstance representative,
            out SkirtGrabUnresolvedReason reason,
            int overrideChainIndex = int.MinValue)
        {
            representative = null;
            reason = SkirtGrabUnresolvedReason.None;
            if (slotIndex < 0 || slotIndex >= MaxGrabSlots || _instances.Count == 0) return false;
            var slot = GetGrabSlot(slotIndex);
            if (slot == null) return false;

            int effectiveChain = overrideChainIndex != int.MinValue ? overrideChainIndex : slot.ChainIndex;
            if (effectiveChain >= 0 && _liveGrabNeedsPick[slotIndex])
            {
                reason = SkirtGrabUnresolvedReason.MergedOrSplitRePickRequired;
                return false;
            }
            Vector3 target = Vector3.zero;
            bool haveTarget = !_grabActive[slotIndex] && NeedsNearestGrab(slot, effectiveChain) &&
                TryGetOffsetGrabTarget(slotIndex, slot, out target);
            int instCount = PopulateGrabInstanceViewsScratch(haveTarget, target);
            int anchorCount = PopulateGrabAnchorViewsScratch(slot.Anchors);

            string targetGroupId = SkirtGrabMath.ResolveEffectiveTargetGroup(
                slot.TargetGroupId,
                _grabResolvedGroupId[slotIndex],
                effectiveChain,
                slot.PickChainIndex,
                slot.PickOriginSlotKey,
                _grabAnchorViewsScratch,
                anchorCount,
                _grabInstanceViewsScratch,
                instCount,
                allowNearestFallback: haveTarget,
                out _,
                out reason);

            if (string.IsNullOrEmpty(targetGroupId) || reason != SkirtGrabUnresolvedReason.None)
                return false;

            int lockedIdx = _grabActive[slotIndex] ? _grabInstanceIndex[slotIndex] : -1;
            int repIdx = SkirtGrabMath.SelectRepresentativeInstance(
                targetGroupId,
                effectiveChain,
                slot.PickChainIndex,
                slot.DepthRatio,
                slot.PickDepthRatio,
                slot.PickOriginSlotKey,
                _grabAnchorViewsScratch,
                anchorCount,
                _grabInstanceViewsScratch,
                instCount,
                lockedIdx,
                forUiPreview: true,
                out reason);

            if (repIdx < 0 || repIdx >= _instances.Count) return false;
            representative = _instances[repIdx];
            return representative != null;
        }

        /// <summary>
        /// Studio 側で外部ターゲット（他キャラ手・Studio アイテム/FK）が削除されたときに
        /// <see cref="SpcrSkirtSceneController"/> の OnObjectDeleted から呼ばれる（D4/E1）。
        /// Config 側の Key/SubPath は ClearExternalGrabTargetsByKey でクリア済み。
        /// ここでは当該スロットのランタイム ロック・解決グループ・全インスタンスの Auto ピンを即解除し、
        /// ワールド目標をゼロへ戻してから衣装 ExtData へ保存する。TargetType/Enabled/Weight 等は維持される。
        /// </summary>
        public void OnExternalGrabTargetDeleted(int slot)
        {
            if (slot < 0 || slot >= MaxGrabSlots) return;

            // 外部ターゲット解決キャッシュを即時破棄し、次回 UpdateGrabTargets で再解決させる（D4）。
            if (slot >= 0 && slot < _externalGrabCache.Length)
            {
                _externalGrabCache[slot] = default(ExternalGrabSlotCache);
            }
            ResetGrabSlotLock(slot);
            if (_grabTargets != null && slot < _grabTargets.Length) _grabTargets[slot] = Vector3.zero;

            _hasModifiedData = true;
            SaveConfigToClothesExtData();
        }

        /// <summary>
        /// ペースト／一括適用時に全 Grab スロットの外部ターゲット解決キャッシュ・ロック・解決グループを即時クリアする（E7）。
        /// Config の値は変更しない。署名変化検知でも次フレームに同様のクリアが走るが、ペースト直後の残留ロック／キャッシュを
        /// 確実に消すための明示 API。
        /// </summary>
        public void ResetAllGrabRuntimeCaches()
        {
            for (int i = 0; i < MaxGrabSlots; i++)
            {
                if (i < _externalGrabCache.Length)
                {
                    _externalGrabCache[i] = default(ExternalGrabSlotCache);
                }
                ResetGrabSlotLock(i);
            }
        }

        /// <summary>
        /// Grab ウィンドウのヘッダ [Pick] ボタン有効化用の軽量判定（Task 2.3）。
        /// OnGUI 表示中にのみ呼ばれ、E8 の selectObject / selectNode は使わない。
        /// 外部ターゲット未設定(-1)・Studio 外・未解決キャッシュ無しで Key も無い場合のみ false。
        /// Missing ID 等の厳密な解決可否は Pick 実行時の TryGetGrabTarget に委ね、OnGUI での dicObjectCtrl 全探索は避ける（Level 1 軌道修正）。
        /// </summary>
        public bool CanResolveGrabTargetPosition(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= MaxGrabSlots) return false;
            var slot = GetGrabSlot(slotIndex);
            if (slot == null) return false;

            var type = slot.TargetType;

            // None は掴む対象が無いため常に false（[Pick] ボタン無効）。
            if (type == SkirtGrabTargetType.None) return false;

            // 自キャラ左右手は、その手ボーンが解決済みかどうかで判定する。
            // P1-1: Awake()/LoadAsync 途中の早期評価では objBodyBone が null。Dirty または素体ルート差し替え時のみ遅延再解決する。
            if (type == SkirtGrabTargetType.SelfLeftHand)
            {
                EnsureGrabBonesResolvedIfNeeded();
                return (_grabLeftThumb != null && _grabLeftIndex != null) || _grabLeftHand != null;
            }
            if (type == SkirtGrabTargetType.SelfRightHand)
            {
                EnsureGrabBonesResolvedIfNeeded();
                return (_grabRightThumb != null && _grabRightIndex != null) || _grabRightHand != null;
            }

            // 外部 3 種（他キャラ手・Studio アイテム/FK）。Studio 外・Key 未設定は解決不能。
            if (!SPCRSkirtConfig.IsExternalGrabTargetType(type)) return false;
            if (!StudioAPI.InsideStudio || slot.TargetObjectKey < 0) return false;

            // 解決済みキャッシュが生存 Transform を保持していれば true。
            if (slotIndex < _externalGrabCache.Length)
            {
                var cached = _externalGrabCache[slotIndex];
                if (cached.IsResolved && cached.CachedHandOrItem != null) return true;
            }

            // 未キャッシュ: dicObjectCtrl へ Key が実在するか O(1) ContainsKey（ゼロ GC）で判定する。
            // 全探索や selectObject は使わない（OnGUI 毎フレームの GC 確保を避ける）。
            return Studio.Studio.IsInstance() &&
                   Studio.Studio.Instance.dicObjectCtrl != null &&
                   Studio.Studio.Instance.dicObjectCtrl.ContainsKey(slot.TargetObjectKey);
        }

        /// <summary>片手分の手・指ボーン。</summary>
        private struct HandBoneSet
        {
            /// <summary>親指先のボーン。</summary>
            public Transform ThumbTip;
            /// <summary>人差し指先のボーン。</summary>
            public Transform IndexTip;
            /// <summary>手のボーン。</summary>
            public Transform Hand;
        }

        /// <summary>
        /// 男女両対応（cf_j_* / cm_j_* / 簡易 a_n_hand_* リグ）の手・指ボーンを初回走査で解決する。
        /// 自キャラ <see cref="ResolveGrabBones"/> と外部他キャラ解決の両方で共用する（B.1 / G8）。
        /// バニラ KK/KKS 男性素体は cf_j_ 命名だが、Mod 移植リグ・簡易骨格の cm_j_ / a_n_ も拾う。
        /// cf_j_ を最優先し、無い役割のみ cm_j_ / a_n_ フォールバックで埋める。
        /// </summary>
        private static bool TryResolveCharacterHandBones(ChaControl cha, out HandBoneSet left, out HandBoneSet right)
        {
            left = default(HandBoneSet);
            right = default(HandBoneSet);
            if (cha == null || cha.objBodyBone == null) return false;

            // a_n_hand_* は簡易リグ用の最終フォールバック。走査順で cf/cm を上書きしないよう
            // 別変数で受け、全 Transform 走査後に Hand が未確定の場合のみ採用する
            // （cf_j_hand > cm_j_hand > a_n_hand の優先順を走査順非依存で確定する）。
            Transform aNLeftHand = null;
            Transform aNRightHand = null;

            var transforms = cha.objBodyBone.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < transforms.Length; i++)
            {
                var tr = transforms[i];
                if (tr == null) continue;
                switch (tr.name)
                {
                // 左: cf 最優先、cm は cf 未設定時のフォールバック。a_n は走査後にまとめて判定。
                case "cf_j_thumb03_L": left.ThumbTip = tr; break;
                case "cm_j_thumb03_L": if (left.ThumbTip == null) left.ThumbTip = tr; break;
                case "cf_j_index03_L": left.IndexTip = tr; break;
                case "cm_j_index03_L": if (left.IndexTip == null) left.IndexTip = tr; break;
                case "cf_j_hand_L": left.Hand = tr; break;
                case "cm_j_hand_L": if (left.Hand == null) left.Hand = tr; break;
                case "a_n_hand_L": aNLeftHand = tr; break;
                // 右
                case "cf_j_thumb03_R": right.ThumbTip = tr; break;
                case "cm_j_thumb03_R": if (right.ThumbTip == null) right.ThumbTip = tr; break;
                case "cf_j_index03_R": right.IndexTip = tr; break;
                case "cm_j_index03_R": if (right.IndexTip == null) right.IndexTip = tr; break;
                case "cf_j_hand_R": right.Hand = tr; break;
                case "cm_j_hand_R": if (right.Hand == null) right.Hand = tr; break;
                case "a_n_hand_R": aNRightHand = tr; break;
                }
            }

            if (left.Hand == null) left.Hand = aNLeftHand;
            if (right.Hand == null) right.Hand = aNRightHand;

            return left.Hand != null || right.Hand != null ||
                   left.ThumbTip != null || right.ThumbTip != null ||
                   left.IndexTip != null || right.IndexTip != null;
        }

        /// <summary>未解決、または素体が差し替えられた場合だけ、自キャラの手ボーンを解決し直す。</summary>
        private void EnsureGrabBonesResolvedIfNeeded()
        {
            if (ChaControl == null) return;
            if (_slotRefreshState.GrabBonesDirty || _cachedGrabBodyBoneRoot != ChaControl.objBodyBone)
            {
                ResolveGrabBones();
            }
        }

        /// <summary>自キャラの左右の手・指ボーンを解決して保持する。素体が未生成なら未解決のままにする。</summary>
        private void ResolveGrabBones()
        {
            _grabLeftThumb = null;
            _grabLeftIndex = null;
            _grabLeftHand = null;
            _grabRightThumb = null;
            _grabRightIndex = null;
            _grabRightHand = null;

            // P1-1: 素体ボーン未生成（Awake() / LoadAsync 途中）では誤確定せず、キャッシュ null / Dirty=true を維持する。
            if (ChaControl == null || ChaControl.objBodyBone == null)
            {
                _cachedGrabBodyBoneRoot = null;
                _slotRefreshState.GrabBonesDirty = true;
                return;
            }

            HandBoneSet left;
            HandBoneSet right;
            if (TryResolveCharacterHandBones(ChaControl, out left, out right))
            {
                _grabLeftThumb = left.ThumbTip;
                _grabLeftIndex = left.IndexTip;
                _grabLeftHand = left.Hand;
                _grabRightThumb = right.ThumbTip;
                _grabRightIndex = right.IndexTip;
                _grabRightHand = right.Hand;
            }

            // 素体ルートが生存していれば手ボーン走査は完了済み。TryResolve の成否によらず Dirty を落とし、
            // 以降は参照キャッシュ比較（O(1)・ゼロ GC）で素体差し替えを検知する（部分リロードで OnReload が非発火でも安全）。
            _cachedGrabBodyBoneRoot = ChaControl.objBodyBone;
            _slotRefreshState.GrabBonesDirty = false;
        }

        /// <summary>掴み位置と、その向きの基準を求める。親指と人差し指があれば両者の中点と人差し指、なければ手のボーンを使う。</summary>
        private static bool ComputeHandTarget(Transform thumb, Transform index, Transform hand, out Vector3 target, out Transform basis)
        {
            if (thumb != null && index != null)
            {
                target = (thumb.position + index.position) * 0.5f;
                basis = index;
                return true;
            }
            if (hand != null)
            {
                target = hand.position;
                basis = hand;
                return true;
            }
            target = Vector3.zero;
            basis = null;
            return false;
        }

        /// <summary>ターゲット種別に応じて、オフセットを加える前の掴み位置と向きの基準を求める。</summary>
        private bool TryGetGrabTarget(int slotIndex, SkirtGrabSlotConfig cfg, SkirtGrabTargetType targetType, out Vector3 target, out Transform basis)
        {
            target = Vector3.zero;
            basis = null;

            if (targetType == SkirtGrabTargetType.OtherCharaLeftHand ||
                targetType == SkirtGrabTargetType.OtherCharaRightHand ||
                targetType == SkirtGrabTargetType.StudioItem)
            {
                return TryResolveExternalGrabTarget(slotIndex, cfg, targetType, out target, out basis);
            }

            Transform thumb;
            Transform index;
            Transform hand;
            switch (targetType)
            {
            case SkirtGrabTargetType.SelfLeftHand:
                thumb = _grabLeftThumb;
                index = _grabLeftIndex;
                hand = _grabLeftHand;
                break;
            case SkirtGrabTargetType.SelfRightHand:
                thumb = _grabRightThumb;
                index = _grabRightIndex;
                hand = _grabRightHand;
                break;
            default:
                return false;
            }

            return ComputeHandTarget(thumb, index, hand, out target, out basis);
        }

        /// <summary>
        /// 他キャラ手・Studio アイテム/FK のランタイム解決（Studio 専用・LateUpdate/OnGUI 共通）。
        /// E8: 毎フレームの GuideObjectManager.Instance.selectObject / TreeNodeCtrl.selectNode は使わず、
        /// キャッシュヒット時は Transform 生存・表示のみ、新規解決は dicObjectCtrl と rootTransform.Find のみ。
        /// parentGuide 遡りによる FK SubPath 抽出は OnGUI の [Pick Object] 待機（Task 2.3）限定で、ここでは行わない。
        /// </summary>
        private bool TryResolveExternalGrabTarget(int slotIndex, SkirtGrabSlotConfig cfg, SkirtGrabTargetType targetType, out Vector3 target, out Transform basis)
        {
            target = Vector3.zero;
            basis = null;
            if (slotIndex < 0 || slotIndex >= MaxGrabSlots || cfg == null) return false;
            if (!StudioAPI.InsideStudio) return false;

            ref ExternalGrabSlotCache cache = ref _externalGrabCache[slotIndex];
            int frame = Time.frameCount;

            // 署名変化（種別・Key・SubPath・GroupId）でキャッシュ破棄＋当該スロットのロック解除。
            if (SkirtGrabMath.ExternalSignatureChanged(
                    (int)cache.CachedType, cache.CachedObjectKey, cache.CachedSubPath, cache.CachedTargetGroupId,
                    (int)targetType, cfg.TargetObjectKey, cfg.TargetSubPath, cfg.TargetGroupId))
            {
                cache = default(ExternalGrabSlotCache);
                ResetGrabSlotLock(slotIndex);

                // リセット直後に現在の署名を同期する。これが無いと、欠損 ID 等で解決が失敗して
                // NextRetryFrame が 30F 先へ設定されても、次フレームに「default 署名 vs 現在の cfg」が
                // 再び不一致と判定されて cache ごと NextRetryFrame が 0 へ戻り、30F スロットリングが
                // 毎フレーム無効化され ResetGrabSlotLock が連発される。同期後は失敗時のみリトライ待機へ入る。
                cache.CachedType = targetType;
                cache.CachedObjectKey = cfg.TargetObjectKey;
                cache.CachedSubPath = cfg.TargetSubPath ?? string.Empty;
                cache.CachedTargetGroupId = cfg.TargetGroupId ?? string.Empty;
            }

            // ---- キャッシュヒット: dicObjectCtrl 検索なし（ゼロ GC） ----
            if (cache.IsResolved)
            {
                if (targetType == SkirtGrabTargetType.StudioItem)
                {
                    // D2: アイテム/フォルダは目アイコン OFF でも activeInHierarchy が true のまま。Transform 生存のみで追従継続。
                    if (cache.CachedHandOrItem != null)
                    {
                        target = cache.CachedHandOrItem.position;
                        basis = cache.CachedHandOrItem;
                        return true;
                    }
                    cache.IsResolved = false;
                }
                else
                {
                    bool bodyAlive = cache.CachedOtherCha != null &&
                                    cache.CachedBodyBoneRoot == cache.CachedOtherCha.objBodyBone &&
                                    cache.CachedHandOrItem != null;
                    if (bodyAlive)
                    {
                        // D2: 他キャラは visibleAll と、ComputeHandTarget が実際に位置・basis を読む
                        // Transform の activeInHierarchy で生存判定する。thumb+index 両在時は中点・basis=index
                        // なので index を、それ以外はフォールバック代表（hand ?? index ?? thumb = CachedHandOrItem）
                        // の active を見る。非表示なら一時解放し、再表示で自動復帰する。
                        Transform hitVisibilityTr = (cache.CachedThumb != null && cache.CachedIndex != null)
                            ? cache.CachedIndex
                            : cache.CachedHandOrItem;
                        if (cache.CachedOtherCha.visibleAll && hitVisibilityTr.gameObject.activeInHierarchy)
                        {
                            return ComputeHandTarget(cache.CachedThumb, cache.CachedIndex, cache.CachedHandOrItem, out target, out basis);
                        }
                        return false;
                    }
                    cache.IsResolved = false; // 素体差替・Transform 喪失 → 再解決へ
                }
            }

            // ---- 新規/再解決: 30F スロットリングと Key ガード ----
            if (frame < cache.NextRetryFrame) return false;
            int key = cfg.TargetObjectKey;
            if (key < 0) return false;

            if (!Studio.Studio.IsInstance() ||
                !Studio.Studio.Instance.dicObjectCtrl.TryGetValue(key, out ObjectCtrlInfo oci) || oci == null)
            {
                cache.NextRetryFrame = frame + 30;
                return false;
            }

            string subPath = cfg.TargetSubPath ?? string.Empty;
            string groupId = cfg.TargetGroupId ?? string.Empty;

            if (targetType == SkirtGrabTargetType.StudioItem)
            {
                Transform root = null;
                if (oci is OCIItem ociItem && ociItem.objectItem != null) root = ociItem.objectItem.transform;
                else if (oci is OCIFolder ociFolder && ociFolder.objectItem != null) root = ociFolder.objectItem.transform;
                else if (oci.guideObject != null) root = oci.guideObject.transformTarget;

                if (root == null) { cache.NextRetryFrame = frame + 30; return false; } // OCIText 等 transform 無し

                Transform itemTr = root;
                if (subPath.Length > 0)
                {
                    // E10: FK パス解決失敗時はルートへフォールバックせず失敗扱い（原点への急ジャンプ防止）。
                    Transform found = root.Find(subPath);
                    if (found == null) { cache.NextRetryFrame = frame + 30; return false; }
                    itemTr = found;
                }

                cache.CachedType = targetType; cache.CachedObjectKey = key;
                cache.CachedSubPath = subPath; cache.CachedTargetGroupId = groupId;
                cache.CachedOci = oci; cache.CachedHandOrItem = itemTr;
                cache.CachedOtherCha = null; cache.CachedBodyBoneRoot = null;
                cache.CachedThumb = null; cache.CachedIndex = null;
                cache.IsResolved = true; cache.NextRetryFrame = 0;

                target = itemTr.position;
                basis = itemTr;
                return true;
            }

            // 他キャラ左右手
            if (!(oci is OCIChar otherOci) || otherOci.charInfo == null || otherOci.charInfo.objBodyBone == null)
            {
                cache.NextRetryFrame = frame + 30;
                return false;
            }
            // 自己参照遮断（E7）: 自分自身の手を外部経路で掴まない。
            if (otherOci.charInfo == this.ChaControl) return false;

            if (!TryResolveCharacterHandBones(otherOci.charInfo, out HandBoneSet hl, out HandBoneSet hr))
            {
                cache.NextRetryFrame = frame + 30;
                return false;
            }

            HandBoneSet set = targetType == SkirtGrabTargetType.OtherCharaLeftHand ? hl : hr;
            Transform thumb = set.ThumbTip;
            Transform index = set.IndexTip;
            Transform hand = set.Hand;
            // CachedHandOrItem には ComputeHandTarget の hand 引数へ渡す代表 Transform を格納する。
            // ComputeHandTarget は thumb+index 両在時のみ中点を使い、それ以外は hand へフォールバックする
            // ため優先順は hand ?? index ?? thumb とする。旧 index ?? hand ?? thumb では、thumb 欠落・
            // index/hand 在時に index が hand 引数として渡り、中点不能時の位置が hand でなく index になり、
            // キャッシュヒット時の ComputeHandTarget フォールバック優先順と食い違っていた。
            Transform rep = hand ?? index ?? thumb;
            if (rep == null) { cache.NextRetryFrame = frame + 30; return false; }

            // 表示判定は ComputeHandTarget が実際に位置・basis を読む Transform で行う。
            // thumb+index 両在時は basis=index なので index の active を、それ以外は代表 rep の active を見る。
            Transform visibilityTr = (thumb != null && index != null) ? index : rep;
            bool visible = otherOci.charInfo.visibleAll && visibilityTr.gameObject.activeInHierarchy;

            cache.CachedType = targetType; cache.CachedObjectKey = key;
            cache.CachedSubPath = subPath; cache.CachedTargetGroupId = groupId;
            cache.CachedOci = oci; cache.CachedOtherCha = otherOci.charInfo;
            cache.CachedBodyBoneRoot = otherOci.charInfo.objBodyBone;
            cache.CachedThumb = thumb; cache.CachedIndex = index; cache.CachedHandOrItem = rep;
            cache.IsResolved = true; cache.NextRetryFrame = 0;

            // D2: 非表示の間は掴み位置を返さず一時解放。キャッシュと Transform は保持され再表示で自動復帰。
            if (!visible) return false;

            return ComputeHandTarget(thumb, index, rep, out target, out basis);
        }

        /// <summary>全 Grab スロットの再アーム待ち・目標位置・対象ポイントを更新し、結果を各インスタンスへ適用する。</summary>
        private void UpdateGrabTargets()
        {
            var slots = Config.GrabSlots;
            for (int s = 0; s < MaxGrabSlots; s++)
            {
                var rearmSlot = slots != null && s < slots.Count ? slots[s] : null;

                bool nextRearmRequired;
                bool suppress = SkirtGrabMath.EvaluateGrabRearm(
                    _grabRearmRequired[s],
                    rearmSlot != null && rearmSlot.Enabled,
                    rearmSlot != null ? rearmSlot.Weight : 0f,
                    GrabWeightEpsilon,
                    out nextRearmRequired);
                _grabRearmRequired[s] = nextRearmRequired;

                if (suppress || _lastPickWasOutOfRange[s])
                {
                    ResetGrabSlotLock(s);
                    continue;
                }

                bool active = false;
                if (rearmSlot != null && rearmSlot.Enabled && rearmSlot.Weight > GrabWeightEpsilon)
                {
                    Vector3 target;
                    Transform basis;
                    if (TryGetGrabTarget(s, rearmSlot, rearmSlot.TargetType, out target, out basis))
                    {
                        var offsetDto = rearmSlot.LocalOffset;
                        if (offsetDto != null)
                        {
                            Vector3 offset = offsetDto.ToVector3();
                            if (basis != null) offset = basis.rotation * offset;
                            target += offset;
                        }

                        if (TryResolveGrabSlot(s, rearmSlot, target))
                        {
                            _grabTargets[s] = target;
                            _grabTargetIds[s] = basis != null ? basis.GetInstanceID() : rearmSlot.TargetObjectKey;
                            active = true;
                        }
                    }
                    else
                    {
                        _grabUnresolvedReasons[s] = SkirtGrabUnresolvedReason.None;
                    }
                }
                else
                {
                    _grabUnresolvedReasons[s] = SkirtGrabUnresolvedReason.None;
                }

                _grabActive[s] = active;
                if (!active)
                {
                    ResetGrabSlotLock(s);
                }
            }

            ApplyGrabSlots();
        }

        /// <summary>現在の目標位置に最も近いポイントを選び、Grab スロットの設定へ確定する。成功時は true。</summary>
        public bool PickGrabSlot(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= MaxGrabSlots) return false;
            _lastPickWasOutOfRange[slotIndex] = false;

            var slot = GetGrabSlot(slotIndex);
            if (slot == null) return false;

            if (!TryGetOffsetGrabTarget(slotIndex, slot, out Vector3 target)) return false;
            int instCount = PopulateGrabInstanceViewsScratch(computeNearest: true, target);
            return TryCommitGrabPick(slotIndex, slot, instCount);
        }

        /// <summary>ローカルオフセットを加えた掴み位置を求める。オフセットは向きの基準に合わせて回転させる。</summary>
        private bool TryGetOffsetGrabTarget(int slotIndex, SkirtGrabSlotConfig slot, out Vector3 target)
        {
            if (!TryGetGrabTarget(slotIndex, slot, slot.TargetType, out target, out Transform basis)) return false;
            if (slot.LocalOffset != null)
            {
                Vector3 offset = slot.LocalOffset.ToVector3();
                target += basis != null ? basis.rotation * offset : offset;
            }
            return true;
        }

        /// <summary>目標に最も近いポイントの探索が必要か。Auto の場合と、手動指定でも Pick の記録がない場合に true。</summary>
        private static bool NeedsNearestGrab(SkirtGrabSlotConfig slot, int chain)
        {
            return chain == SkirtGrabMath.AutoChainIndex ||
                (slot.PickChainIndex == SkirtGrabMath.UnsetPickChainIndex && string.IsNullOrEmpty(slot.PickOriginSlotKey) &&
                 (slot.Anchors == null || slot.Anchors.Count == 0));
        }

        /// <summary>
        /// インスタンスが Grab 対象か。
        /// <paramref name="targetGroupId"/> が非空ならそのグループに限る。
        /// </summary>
        private bool IsInstanceGrabAllowed(SkirtSpcrInstance inst, string targetGroupId)
        {
            if (inst == null) return false;
            var group = Config.FindGroup(inst.PhysicsGroupId);
            if (group == null || !group.AllowGrab) return false;
            if (!string.IsNullOrEmpty(targetGroupId) &&
                !string.Equals(group.GroupId, targetGroupId, StringComparison.Ordinal))
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// Grab スロットの対象グループと、各インスタンスで掴むポイントを決める。
        /// 手動指定ではチェーン番号と深度比から毎回求め、Auto では最初に選んだ最近点を有効な間は維持する。
        /// </summary>
        private bool TryResolveGrabSlot(int slot, SkirtGrabSlotConfig cfg, Vector3 target)
        {
            if (!SkirtGrabMath.IsAutoChainIndex(cfg.ChainIndex))
            {
                _grabLocked[slot] = false;

                if (!SkirtGrabMath.IsValidManualChainDomain(cfg.ChainIndex))
                {
                    _grabUnresolvedReasons[slot] = SkirtGrabUnresolvedReason.OutOfRangeChain;
                    return false;
                }

                if (_liveGrabNeedsPick[slot])
                {
                    _grabUnresolvedReasons[slot] = SkirtGrabUnresolvedReason.MergedOrSplitRePickRequired;
                    return false;
                }
                int activeInstance = _grabActive[slot] ? _grabInstanceIndex[slot] : -1;
                int instCount = PopulateGrabInstanceViewsScratch(activeInstance < 0 && NeedsNearestGrab(cfg, cfg.ChainIndex), target);
                int anchorCount = PopulateGrabAnchorViewsScratch(cfg.Anchors);

                string resolvedGroupId;
                bool shouldCacheGroup;
                int primaryInstance;
                SkirtGrabUnresolvedReason reason;
                bool resolved = SkirtGrabMath.TryResolveManualGrabSlot(
                    cfg.TargetGroupId,
                    _grabResolvedGroupId[slot],
                    cfg.ChainIndex,
                    cfg.PickChainIndex,
                    cfg.DepthRatio,
                    cfg.PickDepthRatio,
                    cfg.PickOriginSlotKey,
                    _grabAnchorViewsScratch,
                    anchorCount,
                    _grabInstanceViewsScratch,
                    instCount,
                    _grabResolvedChainsScratch,
                    _grabResolvedDepthsScratch,
                    out resolvedGroupId,
                    out shouldCacheGroup,
                    out primaryInstance,
                    out reason,
                    activeInstance);

                if (!resolved || primaryInstance < 0 || primaryInstance >= instCount)
                {
                    _grabUnresolvedReasons[slot] = reason != SkirtGrabUnresolvedReason.None
                        ? reason
                        : SkirtGrabUnresolvedReason.OutOfRangeChain;
                    return false;
                }

                if (shouldCacheGroup && string.IsNullOrEmpty(cfg.TargetGroupId) && !string.IsNullOrEmpty(resolvedGroupId))
                {
                    _grabResolvedGroupId[slot] = resolvedGroupId;
                }

                int primaryPoint = -1;
                int appliedCount = 0;
                for (int i = 0; i < instCount; i++)
                {
                    var inst = _instances[i];
                    if (inst == null) continue;
                    inst.ClearGrabMapping(slot);

                    int targetChain = _grabResolvedChainsScratch[i];
                    if (targetChain < 0 || !IsInstanceGrabAllowed(inst, resolvedGroupId)) continue;

                    int pointIndex = inst.ResolveGrabPointIndexForChain(targetChain, _grabResolvedDepthsScratch[i]);
                    if (!inst.IsValidGrabPoint(pointIndex)) continue;

                    inst.SetGrabAutoLock(slot, pointIndex);
                    appliedCount++;
                    if (i == primaryInstance)
                    {
                        primaryPoint = pointIndex;
                    }
                }

                if (appliedCount <= 0 || primaryPoint < 0)
                {
                    for (int i = 0; i < instCount; i++) _instances[i]?.ClearGrabMapping(slot);
                    _grabUnresolvedReasons[slot] = SkirtGrabUnresolvedReason.NoMovablePoint;
                    return false;
                }

                _grabInstanceIndex[slot] = primaryInstance;
                _grabPointIndex[slot] = primaryPoint;
                _grabUnresolvedReasons[slot] = reason;
                return true;
            }

            string currentAutoGroup = GetResolvedGroupId(slot, cfg);
            int lockedInstance = _grabInstanceIndex[slot];
            if (_grabLocked[slot] && lockedInstance >= 0 && lockedInstance < _instances.Count)
            {
                var locked = _instances[lockedInstance];
                if (locked != null &&
                    IsInstanceGrabAllowed(locked, currentAutoGroup) &&
                    locked.IsValidGrabPoint(_grabPointIndex[slot]))
                {
                    _grabUnresolvedReasons[slot] = SkirtGrabUnresolvedReason.None;
                    return true;
                }
            }

            _grabLocked[slot] = false;
            int autoInstCount = PopulateGrabInstanceViewsScratch(computeNearest: true, target);
            string autoGroupId = SkirtGrabMath.ResolveEffectiveTargetGroup(
                cfg.TargetGroupId, _grabResolvedGroupId[slot], cfg.ChainIndex, cfg.PickChainIndex,
                cfg.PickOriginSlotKey, null, 0, _grabInstanceViewsScratch, autoInstCount, true,
                out bool cacheGroup, out _);
            int bestInstance = SkirtGrabMath.SelectRepresentativeInstance(
                autoGroupId, cfg.ChainIndex, cfg.PickChainIndex, cfg.DepthRatio, cfg.PickDepthRatio,
                cfg.PickOriginSlotKey, null, 0, _grabInstanceViewsScratch, autoInstCount, -1, false, out _);
            if (bestInstance < 0)
            {
                _grabUnresolvedReasons[slot] = SkirtGrabUnresolvedReason.GroupDisallowedOrMissing;
                return false;
            }
            if (cacheGroup) _grabResolvedGroupId[slot] = autoGroupId;

            for (int i = 0; i < autoInstCount; i++)
            {
                var inst = _instances[i];
                if (inst == null) continue;
                inst.ClearGrabMapping(slot);
                if (!IsInstanceGrabAllowed(inst, autoGroupId)) continue;
                int pt = _grabInstanceViewsScratch[i].NearestPointIndex;
                if (pt >= 0) inst.SetGrabAutoLock(slot, pt);
            }

            _grabInstanceIndex[slot] = bestInstance;
            _grabPointIndex[slot] = _grabInstanceViewsScratch[bestInstance].NearestPointIndex;
            _grabLocked[slot] = true;
            _grabUnresolvedReasons[slot] = SkirtGrabUnresolvedReason.None;
            return true;
        }

        /// <summary>再構築の前後で Grab を対応付けるため、各インスタンスのスロットキーと元のチェーン根元を採取する。</summary>
        private List<SkirtLiveInstanceDescriptor<Transform>> BuildLiveInstanceDescriptors()
        {
            var list = new List<SkirtLiveInstanceDescriptor<Transform>>(_instances.Count);
            for (int i = 0; i < _instances.Count; i++)
            {
                var inst = _instances[i];
                if (inst == null) continue;
                var grp = Config.FindGroup(inst.PhysicsGroupId);
                list.Add(new SkirtLiveInstanceDescriptor<Transform>
                {
                    SlotKey = inst.SlotKey ?? string.Empty,
                    OriginSlotKey = inst.OriginSlotKey ?? string.Empty,
                    SlotKeys = inst.SlotKeys,
                    PhysicsGroupId = inst.PhysicsGroupId ?? string.Empty,
                    AllowGrab = grp != null && grp.AllowGrab,
                    IsSharedBody = inst.Kind == SkirtSlotKind.SharedBodySkirt,
                    OriginalChainRoots = inst.CaptureOriginalChainRoots()
                });
            }
            return list;
        }

        /// <summary>スロット設定を、再構築をまたぐ対応付けに使う状態へ複製する。</summary>
        private static SkirtLiveGrabSlotState ToLiveGrabSlotState(SkirtGrabSlotConfig slot)
        {
            var state = new SkirtLiveGrabSlotState
            {
                TargetGroupId = slot.TargetGroupId ?? string.Empty,
                ChainIndex = slot.ChainIndex,
                PickChainIndex = slot.PickChainIndex,
                PickOriginSlotKey = slot.PickOriginSlotKey ?? string.Empty,
                PickDepthRatio = slot.PickDepthRatio,
                DepthRatio = slot.DepthRatio
            };
            if (slot.Anchors != null)
            {
                for (int i = 0; i < slot.Anchors.Count; i++)
                {
                    var a = slot.Anchors[i];
                    if (a == null) continue;
                    state.Anchors.Add(new SkirtGrabAnchorView
                    {
                        SlotKey = a.SlotKey ?? string.Empty,
                        ChainIndex = a.ChainIndex,
                        DepthRatio = a.DepthRatio
                    });
                }
            }
            return state;
        }

        /// <summary>再構築前の各 Grab スロットについて、元のチェーンとの対応を採取する。有効なものがなければ null を返す。</summary>
        private SkirtLiveGrabSlotSnapshot<Transform>[] CaptureLiveGrabSnapshotsFromCurrentInstances()
        {
            if (_instances.Count == 0 || _config == null || _config.GrabSlots == null) return null;
            var descriptors = BuildLiveInstanceDescriptors();
            if (descriptors.Count == 0) return null;

            var snaps = new SkirtLiveGrabSlotSnapshot<Transform>[MaxGrabSlots];
            bool any = false;
            for (int s = 0; s < MaxGrabSlots && s < _config.GrabSlots.Count; s++)
            {
                var slot = _config.GrabSlots[s];
                if (slot == null || _liveGrabNeedsPick[s]) continue;
                var state = ToLiveGrabSlotState(slot);
                var snap = SkirtGrabMath.CaptureLiveGrabSlotSnapshot(state, descriptors,
                    _grabActive[s] ? _grabInstanceIndex[s] : -1);
                if (snap.HasValidSnapshot)
                {
                    snaps[s] = snap;
                    any = true;
                }
            }
            return any ? snaps : null;
        }

        /// <summary>
        /// 再構築前に採取した対応をもとに、Grab スロットのチェーン番号とアンカーを新しいインスタンスへ引き継ぐ。
        /// 対応を特定できないスロットは、再 Pick が必要な状態にする。
        /// </summary>
        private void ApplyLiveGrabRemapAfterBuild(SkirtLiveGrabSlotSnapshot<Transform>[] snapshots)
        {
            if (snapshots == null || _instances.Count == 0 || Config.GrabSlots == null) return;
            var newDescriptors = BuildLiveInstanceDescriptors();
            if (newDescriptors.Count == 0) return;

            for (int s = 0; s < MaxGrabSlots && s < snapshots.Length && s < Config.GrabSlots.Count; s++)
            {
                var snap = snapshots[s];
                var slot = Config.GrabSlots[s];
                if (snap == null || !snap.HasValidSnapshot || slot == null) continue;

                var state = ToLiveGrabSlotState(slot);
                if (SkirtGrabMath.IsLiveGrabSnapshotInputStale(state, snap))
                {
                    // P1-03 / P2-06: 貼付・リセット・鎖編集による入力の陳腐化。
                    // 原根同定の失敗ではないため再 Pick 固定せず、保留スナップショットを失効させて通常解決へ流す。
                    continue;
                }
                if (!SkirtGrabMath.RemapLiveGrabSlotAfterRebuild(state, snap, newDescriptors))
                {
                    _liveGrabNeedsPick[s] = true;
                    _grabUnresolvedReasons[s] = SkirtGrabUnresolvedReason.MergedOrSplitRePickRequired;
                    ResetGrabSlotLock(s);
                    continue;
                }

                slot.ChainIndex = state.ChainIndex;
                slot.PickChainIndex = state.PickChainIndex;
                slot.PickOriginSlotKey = state.PickOriginSlotKey;
                slot.Anchors = new List<GrabInstanceAnchor>(state.Anchors.Count);
                for (int i = 0; i < state.Anchors.Count; i++)
                {
                    var av = state.Anchors[i];
                    slot.Anchors.Add(new GrabInstanceAnchor
                    {
                        SlotKey = av.SlotKey,
                        ChainIndex = av.ChainIndex,
                        DepthRatio = av.DepthRatio
                    });
                }
            }
        }

        /// <summary>解決済みの Grab スロットを各インスタンスへ適用し、対象外のスロットは消去する。</summary>
        private void ApplyGrabSlots()
        {
            var slots = Config.GrabSlots;
            for (int i = 0; i < _instances.Count; i++)
            {
                var inst = _instances[i];
                if (inst == null) continue;
                inst.SetGrabGlobalTuning(Config.GrabMaxReachScale, Config.GrabSpreadHops);
                for (int s = 0; s < MaxGrabSlots; s++)
                {
                    var slot = slots != null && s < slots.Count ? slots[s] : null;
                    if (_grabActive[s] && slot != null && IsInstanceGrabAllowed(inst, GetResolvedGroupId(s, slot)))
                    {
                        int pointIndex = inst.ResolveGrabPointIndexForSlot(s);
                        if (!inst.IsValidGrabPoint(pointIndex))
                        {
                            inst.ClearGrabSlot(s);
                            continue;
                        }
                        int hand = slot.TargetType == SkirtGrabTargetType.SelfLeftHand ? SPCRJointDynamicsJob.SelfLeftHand
                            : slot.TargetType == SkirtGrabTargetType.SelfRightHand ? SPCRJointDynamicsJob.SelfRightHand : 0;
                        inst.SetGrabSlot(s, pointIndex, _grabTargets[s],
                            slot.Weight, slot.PinchSharpness, Config.GrabReleaseHardnessScale,
                            slot.ChainIndex >= 0, hand, _grabTargetIds[s]);
                    }
                    else
                    {
                        inst.ClearGrabSlot(s);
                    }
                }
            }
        }

        /// <summary>スロットの実効対象グループ ID（明示指定 &gt; ランタイム解決 &gt; null）。</summary>
        private string GetResolvedGroupId(int slotIndex, SkirtGrabSlotConfig slot)
        {
            if (slot != null && !string.IsNullOrEmpty(slot.TargetGroupId)) return slot.TargetGroupId;
            if (slotIndex >= 0 && slotIndex < MaxGrabSlots)
            {
                var resolved = _grabResolvedGroupId[slotIndex];
                if (!string.IsNullOrEmpty(resolved)) return resolved;
            }
            return null;
        }

        /// <summary>有効な全コントローラーの 1 フレーム分の更新を実行し、更新した件数を返す。</summary>
        internal static int TickAllLateUpdate()
        {
            int count = 0;
            for (int i = AllControllers.Count - 1; i >= 0; i--)
            {
                if (i >= AllControllers.Count) continue;
                var ctrl = AllControllers[i];
                if (ctrl == null || !ctrl.isActiveAndEnabled) continue;
                ctrl.TickLateUpdate();
                count++;
            }
            return count;
        }

        /// <summary>L1 物理の計算後に、解決済みの Grab 位置を全インスタンスの L2 変形へ渡す。</summary>
        internal static void SyncAllResolvedGrabs()
        {
            for (int i = AllControllers.Count - 1; i >= 0; --i)
            {
                var ctrl = AllControllers[i];
                if (ctrl == null || !ctrl.isActiveAndEnabled) continue;
                for (int j = 0; j < ctrl._instances.Count; ++j)
                    ctrl._instances[j]?.SyncResolvedGrabs();
            }
        }

        /// <summary>診断の記録中に、全インスタンスの L1 と L2 の経過時間をフレーム単位で突き合わせて確定する。</summary>
        /// <param name="session">フレーム開始時に控えたセッション番号。</param>
        /// <param name="frame">確定するフレーム番号。</param>
        /// <param name="warmingUp">L1 / L2 共通のウォームアップ中か。</param>
        internal static void CommitAllLayerClocks(int session, int frame, bool warmingUp)
        {
            for (int i = AllControllers.Count - 1; i >= 0; --i)
            {
                var ctrl = AllControllers[i];
                if (ctrl == null) continue;
                for (int j = 0; j < ctrl._instances.Count; ++j)
                {
                    var inst = ctrl._instances[j];
                    if (inst != null && inst.Controller != null)
                        inst.Controller.CommitLayerClock(session, frame, warmingUp);
                }
            }
        }

        /// <summary>1 フレーム分の更新。予約された再構築と表示時まで延期した再構築を処理した後、Grab・コライダーの更新、または停止中の再アーム解除を行う。</summary>
        internal void TickLateUpdate()
        {
            if (_rebuildPending)
            {
                if (_rebuildDelayFrames > 0)
                {
                    _rebuildDelayFrames--;
                }
                else
                {
                    RebuildNow();
                }
            }

            if (_rebuildDeferredUntilVisible)
            {
                if (!IsConfigEnabled)
                {
                    _rebuildDeferredUntilVisible = false;
                }
                else if (!_rebuildPending && IsCharaHierarchyReadyForScan())
                {
                    _rebuildDeferredUntilVisible = false;
                    // R07 / FK2: FK 中の再表示では Detect 張替え・新規 Build へ進まず FK 解除時の新規 Build 1 回へ保留する。
                    if (!_fkLifecycle.TryDeferFullBuildIfFkActive(EnsureStudioFkStateCurrent()))
                    {
                        RebuildNow();
                    }
                }
            }

            if (IsConfigEnabled && !IsStudioSkirtFkActive && _instances.Count > 0)
            {
                if (Config.AutoTrackParentBoneEdits)
                {
                    TrackParentBoneEdits();
                }

                UpdateGrabTargets();

                // プール側のジオメトリ計算とプロキシ Transform 更新はキャラあたり 1 回だけ行う。
                // 各インスタンスの SyncColliders はこの解決済み結果の配布のみを担う。
                if (_colliderPool != null)
                {
                    _colliderPool.TickGeometry(ChaControl, Config);
                }

                RetryPendingMeshReservationsIfSlotAvailable();

                for (int i = 0; i < _instances.Count; i++)
                {
                    _instances[i].SyncColliders(Config);
                }
            }
            else
            {
                // OFF / FK 一時停止 / インスタンス 0 件時はコライダー・親ボーン・外部ターゲット解決を止めつつ、
                // 衣装変更等でラッチされた _grabRearmRequired の解除操作（Weight=0 / Enabled=false）だけは反映する。
                UpdateGrabRearmStatesOnly();
            }

            if (_sceneConfigSettleFrames > 0)
            {
                _sceneConfigSettleFrames--;
            }
        }

        /// <summary>予約枠の不足で保留していたメッシュ複製を、空きができた時点で優先度順に再試行する。Weight Cleanup の保留があれば全インスタンスを作り直す。</summary>
        private void RetryPendingMeshReservationsIfSlotAvailable()
        {
            bool anyWeightRetry = false;
            bool anyMeshRetry = false;
            for (int i = 0; i < _instances.Count; i++)
            {
                var inst = _instances[i];
                if (inst == null) continue;
                anyWeightRetry |= inst.HasPendingWeightReservationRetry;
                anyMeshRetry |= inst.HasPendingMeshReservationRetry;
            }
            if ((!anyWeightRetry && !anyMeshRetry) || !SkirtMeshCloneLease.HasFreeSlot)
            {
                return;
            }

            if (anyWeightRetry)
            {
                for (int i = 0; i < _instances.Count; i++) _instances[i].DisposeDeformers();
                ApplyAllWeightCleanup();
                for (int priority = 3; priority >= 1; priority--)
                {
                    for (int i = 0; i < _instances.Count; i++)
                    {
                        if (_instances[i].DeformerPriority == priority)
                        {
                            _instances[i].RebuildDeformersCore();
                        }
                    }
                }
                return;
            }

            for (int priority = 3; priority >= 1; priority--)
            {
                for (int i = 0; i < _instances.Count; i++)
                {
                    var inst = _instances[i];
                    if (inst != null && inst.DeformerPriority == priority && inst.HasPendingMeshReservationRetry)
                    {
                        if (!SkirtMeshCloneLease.HasFreeSlot) return;
                        inst.RebuildDeformersCore();
                    }
                }
            }
        }

        /// <summary>
        /// OFF / FK 一時停止 / インスタンス 0 件時の軽量 Rearm 解除パス。
        /// 通常はラッチ済み <c>_grabRearmRequired</c> の bool[4] 読取りのみで、
        /// 解除条件（Enabled=false / Weight &lt;= eps）を満たしたスロットだけ EvaluateGrabRearm でクリアする。
        /// ロック解除は ReleaseAllSafe / FK 遷移の ResetGrabLocks が既に担うため、ここでは再アーム フラグのみ扱う。
        /// </summary>
        private void UpdateGrabRearmStatesOnly()
        {
            List<SkirtGrabSlotConfig> slots = null;
            bool slotsFetched = false;
            for (int s = 0; s < MaxGrabSlots; s++)
            {
                if (!_grabRearmRequired[s]) continue;

                if (!slotsFetched)
                {
                    slots = _config != null ? _config.GrabSlots : null;
                    slotsFetched = true;
                }

                var slot = (slots != null && s < slots.Count) ? slots[s] : null;
                if (slot == null)
                {
                    _grabRearmRequired[s] = false;
                    continue;
                }

                SkirtGrabMath.EvaluateGrabRearm(
                    true,
                    slot.Enabled,
                    slot.Weight,
                    GrabWeightEpsilon,
                    out _grabRearmRequired[s]);
            }
        }

        /// <summary>親ボーンと体型ボーンの監視を消去する。</summary>
        private void ClearBoneWatchers()
        {
            _watchedSkirtParents.Clear();
            _watchedSkirtParentScales = CompatArray<Vector3>.Empty;
            _watchedSkirtParentLocalPos = CompatArray<Vector3>.Empty;
            _watchedBodyShapeBones.Clear();
            _watchedBodyShapeScales = CompatArray<Vector3>.Empty;
            _watchedBodyShapeLocalPos = CompatArray<Vector3>.Empty;
            _bodyShapeCheckCounter = 0;
        }

        /// <summary>スカートの親ボーンと体型ボーンを監視対象にし、現在のスケールと位置を基準値として記録する。</summary>
        private void InitializeBoneWatchers()
        {
            ClearBoneWatchers();
            if (_instances.Count == 0 || ChaControl == null) return;

            var seenParents = new HashSet<Transform>();
            for (int i = 0; i < _instances.Count; i++)
            {
                _instances[i].CollectWatchedParentBones(_watchedSkirtParents, seenParents);
            }

            if (_watchedSkirtParents.Count > 0)
            {
                _watchedSkirtParentScales = new Vector3[_watchedSkirtParents.Count];
                _watchedSkirtParentLocalPos = new Vector3[_watchedSkirtParents.Count];
                for (int i = 0; i < _watchedSkirtParents.Count; i++)
                {
                    var tr = _watchedSkirtParents[i];
                    _watchedSkirtParentScales[i] = tr.localScale;
                    _watchedSkirtParentLocalPos[i] = tr.localPosition;
                }
            }

            if (ChaControl.objBodyBone != null)
            {
                var transforms = ChaControl.objBodyBone.GetComponentsInChildren<Transform>(true);
                for (int i = 0; i < transforms.Length; i++)
                {
                    var tr = transforms[i];
                    if (tr != null && WatchedBodyShapeBoneNames.Contains(tr.name))
                    {
                        _watchedBodyShapeBones.Add(tr);
                    }
                }
            }

            if (_watchedBodyShapeBones.Count > 0)
            {
                _watchedBodyShapeScales = new Vector3[_watchedBodyShapeBones.Count];
                _watchedBodyShapeLocalPos = new Vector3[_watchedBodyShapeBones.Count];
                for (int i = 0; i < _watchedBodyShapeBones.Count; i++)
                {
                    var tr = _watchedBodyShapeBones[i];
                    _watchedBodyShapeScales[i] = tr.localScale;
                    _watchedBodyShapeLocalPos[i] = tr.localPosition;
                }
            }
        }

        /// <summary>親ボーンの変化を毎フレーム検知して拘束長の更新を要求し、体型ボーンの変化を 8 フレームごとに検知してコライダーを再フィットする。</summary>
        private void TrackParentBoneEdits()
        {
            bool skirtParentsChanged = false;
            for (int i = 0; i < _watchedSkirtParents.Count; i++)
            {
                var tr = _watchedSkirtParents[i];
                if (tr == null) continue;
                Vector3 ls = tr.localScale;
                Vector3 lp = tr.localPosition;
                if ((ls - _watchedSkirtParentScales[i]).sqrMagnitude > 1e-10f ||
                    (lp - _watchedSkirtParentLocalPos[i]).sqrMagnitude > 1e-10f)
                {
                    _watchedSkirtParentScales[i] = ls;
                    _watchedSkirtParentLocalPos[i] = lp;
                    skirtParentsChanged = true;
                }
            }

            if (skirtParentsChanged)
            {
                for (int i = 0; i < _instances.Count; i++)
                {
                    _instances[i].RequestRefreshConstraintLengths();
                }
            }

            if (_watchedBodyShapeBones.Count > 0 && ((_bodyShapeCheckCounter++ & 7) == 0))
            {
                bool bodyShapeChanged = false;
                for (int i = 0; i < _watchedBodyShapeBones.Count; i++)
                {
                    var tr = _watchedBodyShapeBones[i];
                    if (tr == null) continue;
                    Vector3 ls = tr.localScale;
                    Vector3 lp = tr.localPosition;
                    if ((ls - _watchedBodyShapeScales[i]).sqrMagnitude > 1e-10f ||
                        (lp - _watchedBodyShapeLocalPos[i]).sqrMagnitude > 1e-10f)
                    {
                        _watchedBodyShapeScales[i] = ls;
                        _watchedBodyShapeLocalPos[i] = lp;
                        bodyShapeChanged = true;
                    }
                }

                if (bodyShapeChanged)
                {
                    // 共有プールの形状を再フィットする（インスタンスごとの再フィットは不要）。
                    if (_colliderPool != null) _colliderPool.RefitInPlace(ChaControl, Config);
                }
            }
        }

        /// <summary>このキャラの検出結果・物理・Grab・コライダー・L2 の状態をまとめ、ログと <c>SPCRSkirt/diagnostics.txt</c> へ出力する。</summary>
        public void DumpDiagnosticsToLog()
        {
            if (ChaControl == null) return;

            // P1-2: 非表示中は RefreshDetectedSlots が 0 件で確定ラッチしないよう SlotsDirty を温存する。
            // 表示可能（visibleAll / 体表示 / GameObject アクティブ）かつ dirty なら、ダンプ冒頭で 1 回だけ同期スキャンする。
            bool dirtyBefore = _slotRefreshState.SlotsDirty;
            bool readyForScan = IsCharaHierarchyReadyForScan();
            if (dirtyBefore && readyForScan)
            {
                RefreshDetectedSlots();
            }

            var sb = new StringBuilder();
            string charaName = ChaFileControl != null ? ChaFileControl.parameter.fullname : ChaControl.name;
            sb.AppendLine($"=== SPCRSkirt Diagnostics for [{charaName}] ===");

            bool visibleBody = ChaControl.fileStatus == null || ChaControl.fileStatus.visibleBodyAlways;
            sb.AppendLine(
                $"State: enabled={IsConfigEnabled} visibleAll={ChaControl.visibleAll} visibleBody={visibleBody}" +
                $" activeInHierarchy={ChaControl.gameObject.activeInHierarchy}" +
                $" slotsDirty={dirtyBefore}->{_slotRefreshState.SlotsDirty}" +
                $" rebuildPending={_rebuildPending}(delay={_rebuildDelayFrames})" +
                $" deferredUntilVisible={_rebuildDeferredUntilVisible} fkActive={IsStudioSkirtFkActive}" +
                $" fkNotif={_fkLifecycle.NotificationTrueCount}/{_fkLifecycle.NotificationFalseCount}" +
                $" fkSame={_fkLifecycle.SameValueTrueCount}/{_fkLifecycle.SameValueFalseCount}" +
                $" fkPending=B:{(_fkLifecycle.PendingFullBuild ? 1 : 0)}/I:{(_fkLifecycle.PendingInPlaceConfig ? 1 : 0)}/C:{(_fkLifecycle.PendingWeightCleanup ? 1 : 0)}" +
                $" fkResume=build:{_fkLifecycle.ResumeFullBuildCount}/reconn:{_fkLifecycle.ResumeReconnectCount}/fail:{_fkLifecycle.ResumeFailureFallbackBuildCount}");

            for (int slot = 0; slot <= 1; slot++)
            {
                var go = ChaControl.objClothes != null && ChaControl.objClothes.Length > slot ? ChaControl.objClothes[slot] : null;
                if (go != null)
                {
                    sb.AppendLine($"objClothes[{slot}]: {go.name} (active={go.activeInHierarchy})");
                }
                else
                {
                    sb.AppendLine($"objClothes[{slot}]: <null>");
                    continue;
                }

                var dbs = go.GetComponentsInChildren<DynamicBone>(true);
                sb.AppendLine($"  DynamicBones count: {dbs.Length}");
                foreach (var db in dbs)
                {
                    sb.AppendLine($"  - DB on '{db.gameObject.name}' enabled={db.enabled}, m_Root={(db.m_Root != null ? db.m_Root.name : "<null>")}, children={(db.m_Root != null ? db.m_Root.childCount : 0)}, excl={(db.m_Exclusions != null ? db.m_Exclusions.Count : 0)}, notRolls={(db.m_notRolls != null ? db.m_notRolls.Count : 0)}, colliders={(db.m_Colliders != null ? db.m_Colliders.Count : 0)}");
                }
            }

            var hairRoots = SkirtDetector.CollectHairTransforms(ChaControl);
            var allNonHairDbs = ChaControl.GetComponentsInChildren<DynamicBone>(true);
            sb.AppendLine($"All Non-Hair DynamicBones under ChaControl:");
            foreach (var db in allNonHairDbs)
            {
                if (db == null || SkirtDetector.IsUnderAnyRoot(db.transform, hairRoots)) continue;
                sb.AppendLine($"  - DB on '{db.gameObject.name}' enabled={db.enabled}, m_Root={(db.m_Root != null ? db.m_Root.name : "<null>")}, children={(db.m_Root != null ? db.m_Root.childCount : 0)}, excl={(db.m_Exclusions != null ? db.m_Exclusions.Count : 0)}, notRolls={(db.m_notRolls != null ? db.m_notRolls.Count : 0)}, colliders={(db.m_Colliders != null ? db.m_Colliders.Count : 0)}");
            }

            if (ChaControl.objBodyBone != null)
            {
                var cols = ChaControl.objBodyBone.GetComponentsInChildren<DynamicBoneCollider>(true);
                sb.AppendLine($"BodyBone DynamicBoneColliders count: {cols.Length}");
                foreach (var col in cols)
                {
                    ColliderBridge.ComputeExternalDynamicBoneColliderWorldGeometry(col, Config, out Vector3 c, out _, out float wr, out float wh);
                    var region = ColliderBridge.ClassifyPart(col);
                    sb.AppendLine($"  - '{col.gameObject.name}' [{region}] enabled={col.enabled} r={col.m_Radius:F4} h={col.m_Height:F4} dir={col.m_Direction} bound={col.m_Bound} center={col.m_Center} lossyScale={col.transform.lossyScale:F2} -> worldR={wr:F4} worldH={wh:F4}");
                }
            }

            var jm = SPCRJointDynamicsJobManager.Instance;
            sb.AppendLine($"JobManager: UpdateTicks={jm.UpdateTickCount} LateUpdateTicks={jm.LateUpdateTickCount} LastFrameMs={jm.LastFrameMs:F3} AvgFrameMs={jm.AvgFrameMs:F3} Push={jm.TotalPushCount} Pop={jm.TotalPopCount} DupPushIgnored={jm.DuplicatePushIgnoredCount} ForceMainThread={SPCRJointDynamicsJob.ForceMainThread}");
            SpcrSkirtPipelineRunner.AppendDiagnostics(sb, ChaControl);
            SkirtPipelineDiagnostics.Append(sb);

            Camera targetCam = SPCRSkirt.UI.DebugDrawer.ResolveTargetCamera();
            Camera mainCam = Camera.main;
            var allCams = Camera.allCameras;
            sb.AppendLine($"Cameras: total={allCams.Length} target={(targetCam != null ? targetCam.name : "<null>")} main={(mainCam != null ? mainCam.name : "<null>")}");
            for (int i = 0; i < allCams.Length; i++)
            {
                var cam = allCams[i];
                if (cam == null) continue;
                sb.AppendLine($"  - '{cam.name}' depth={cam.depth:F1} ortho={cam.orthographic} clear={cam.clearFlags} mask=0x{cam.cullingMask:X} targetTex={(cam.targetTexture != null ? cam.targetTexture.name : "null")} isTarget={cam == targetCam}");
            }

            sb.AppendLine($"Detected Skirt Slots: {_detectedSkirtSlots.Count}");
            foreach (var slot in _detectedSkirtSlots)
            {
                var groupId = Config.ResolveSlotGroupId(slot.SlotKey, slot.DefaultGroupId);
                var group = Config.FindGroup(groupId);
                string preset = group != null ? group.PresetName : string.Empty;
                sb.AppendLine($"  - [{slot.SlotKey}] '{slot.DisplayName}' kind={slot.Kind} group='{groupId}'" +
                              $" attach={slot.AttachRegion} topo={slot.Topology} chains={slot.ChainCount} reason={slot.DiagnosticReason}" +
                              $" preset='{preset}' renderers={slot.SkirtRenderers.Count} bones={slot.ReferencedSkirtBones.Count} weights=({slot.WeightProfileSummary})");
            }

            sb.AppendLine($"Active SPCR Instances: {_instances.Count}");
            foreach (var inst in _instances)
            {
                bool active = inst.Controller != null && inst.Controller.isActiveAndEnabled;
                bool jobInit = inst.Controller != null && inst.Controller.IsJobInitialized;
                string multiSlotKeys = string.Empty;
                if (inst.SlotKeys != null && inst.SlotKeys.Count > 1)
                {
                    multiSlotKeys = " slots=[" + string.Join(",", inst.SlotKeys.ToArray()) + "]";
                }
                sb.AppendLine($"  - Group='{inst.GroupId}' slot='{inst.SlotKey ?? "Shared"}'{multiSlotKeys} kind={inst.Kind} attach={inst.AttachRegion}" +
                              $" detachedBones={inst.HasDetachedBones} customPhys={inst.UsesCustomSlotPhysics} std={inst.IsStandardSkirt}" +
                              $" autoLoop={inst.AutoIsLoop} pts={inst.PointCount} trimmed={inst.TrimmedBoneCount} notRollsSkipped={inst.NotRollsSkippedCount} depths={inst.ChainDepthSummary} constraints={inst.ConstraintCount}" +
                              $" colliders={inst.ColliderCount} active={active} jobInit={jobInit}");
                var branches = inst.Branches;
                sb.AppendLine($"    Build: children(original/built)={branches.OriginalChildren}/{branches.BuiltChildren} branchingParents(original/built)={branches.OriginalBranches}/{branches.BuiltBranches}");
                if (!string.IsNullOrEmpty(inst.RadialSortSummary))
                {
                    sb.AppendLine($"    Chains: {inst.RadialSortSummary}");
                }
                if (inst.Controller != null)
                {
                    sb.AppendLine($"    Telemetry: {inst.Controller.GetJobDebugTelemetry()}");
                    var c = inst.Controller;
                    c.AppendTrace(sb);
                    var rl = c.RuntimeLifecycleState;
                    sb.AppendLine($"    RuntimeLifecycle: phase={rl.Phase} restDt={c.RestDeltaTime:F5} req={rl.ActivationRequestCount} initOk={rl.InitializeSuccessCount} initFail={rl.InitializeFailureCount} push={rl.PushCount} pop={rl.PopCount} reentryBlocked={rl.ReentryBlockedCount} restReset={rl.RestDeltaTimeResetCount} forceReinit={rl.ForceReinitCount}");
                    sb.AppendLine($"    XPBD HorizontalTension={c._HorizontalTension:F3} HorizontalCompression={c._HorizontalCompression:F3}" +
                        $" ShearStiffness={c._ShearStiffness:F3} VerticalStiffness={c._VerticalStiffness:F3}" +
                        $" BendingHorizontal={c._BendingHorizontal:F3} BendingVertical={c._BendingVertical:F3}" +
                        $" HorizontalSlack={c._HorizontalSlackCurve.Evaluate(0):F4}..{c._HorizontalSlackCurve.Evaluate(1):F4}");
                    sb.AppendLine($"    GrabChains={inst.GrabChainCount} validAngles={inst.HasValidInitialChainAngles} angleDepth={inst.InitialChainAngleDepth}");
                    sb.AppendLine($"    GrabMaxReachScale={c._GrabMaxReachScale:F3} GrabSpreadHops={c._GrabSpreadHops}" +
                        $" generation={c.GrabGeneration} pinResidual={c.GrabResidual:F5} limitResidual={c.MovableLimitResidual:F5}" +
                        $" contactResidual={c.ContactResidual:F5} verticalResidual={c.VerticalResidual:F5}");
                    sb.AppendLine(
                        $"    AngleDiag: hits={c.AngleHitCount} fallbacks={c.AngleFallbackCount}" +
                        $" maxBefore={c.MaxAngleBefore:F1}deg maxShift={c.MaxAngleShift * 1000f:F2}mm" +
                        $" maxSpeed={c.MaxReconstructedSpeed:F3}m/s" +
                        $" vRes[relax={c.VResAfterRelax * 1000f:F2} ring={c.VResAfterRing * 1000f:F2}" +
                        $" angle={c.VResAfterAngle * 1000f:F2} contact={c.VResAfterContact * 1000f:F2}]mm");
                    for (int slot = 0; slot < MaxGrabSlots; ++slot)
                        if (c.TryGetGrabPinDebugInfo(slot, out var raw, out var target, out bool valid, allowPreviousFrame: true) && valid)
                            sb.AppendLine($"    Grab[{slot}] clamp={(raw - target).magnitude:F5} raw={raw} resolved={target}");
                }
                inst.AppendColliderDiagnostics(sb, Config);
                inst.AppendWeightCleanupDiagnostics(sb);
                inst.AppendSurfaceDeformDiagnostics(sb);
            }

            sb.AppendLine("Grab Slots:");
            for (int i = 0; i < MaxGrabSlots; i++)
            {
                var slot = GetGrabSlot(i);
                if (slot == null) continue;

                SkirtSpcrInstance diagRep;
                SkirtGrabUnresolvedReason diagReason;
                TrySelectSlotRepresentativeInstance(i, out diagRep, out diagReason);
                var unresolved = GetGrabSlotUnresolvedReason(i);
                string repText = diagRep != null ? (diagRep.OriginSlotKey ?? diagRep.SlotKey ?? "<none>") : "<none>";

                sb.AppendLine(
                    $"  - Slot {i}: Enabled={slot.Enabled} Weight={slot.Weight:F3} Chain={slot.ChainIndex} PickChain={slot.PickChainIndex} Depth={slot.DepthRatio:F3}" +
                    $" PickOrigin='{slot.PickOriginSlotKey ?? ""}' Rep='{repText}' Unresolved={unresolved}" +
                    $" TargetGroup='{slot.TargetGroupId}' ResolvedGroup='{_grabResolvedGroupId[i] ?? ""}' Target={slot.TargetType} RearmRequired={_grabRearmRequired[i]}" +
                    $" Active={_grabActive[i]} Instance={_grabInstanceIndex[i]} Point={_grabPointIndex[i]}");

                // Phase 2 診断拡張: 外部参照キー/FK パス・ランタイム解決キャッシュ・ワールド目標・Anchors を追記する。
                string subPathText = string.IsNullOrEmpty(slot.TargetSubPath) ? "<empty>" : slot.TargetSubPath;

                string anchorsText;
                if (slot.Anchors == null || slot.Anchors.Count == 0)
                {
                    anchorsText = "0";
                }
                else
                {
                    var anchorBuilder = new StringBuilder();
                    anchorBuilder.Append('[');
                    for (int ai = 0; ai < slot.Anchors.Count; ai++)
                    {
                        var anchor = slot.Anchors[ai];
                        if (ai > 0) anchorBuilder.Append(';');
                        if (anchor == null)
                        {
                            anchorBuilder.Append("<null>");
                            continue;
                        }
                        anchorBuilder.Append('\'').Append(anchor.SlotKey ?? string.Empty).Append('\'')
                                     .Append("/ch").Append(anchor.ChainIndex)
                                     .Append("/d").Append(anchor.DepthRatio.ToString("F2", CultureInfo.InvariantCulture));
                    }
                    anchorBuilder.Append(']');
                    anchorsText = anchorBuilder.ToString();
                }

                bool cacheResolved = false;
                int cacheKey = -1;
                int nextRetryFrame = 0;
                string resolvedTarget = "<no-cache>";
                if (i < _externalGrabCache.Length)
                {
                    var ec = _externalGrabCache[i];
                    cacheResolved = ec.IsResolved;
                    cacheKey = ec.CachedObjectKey;
                    nextRetryFrame = ec.NextRetryFrame;
                    if (ec.IsResolved)
                    {
                        if (ec.CachedOtherCha != null)
                        {
                            string handOrItem = ec.CachedHandOrItem != null ? ec.CachedHandOrItem.name : "<null>";
                            resolvedTarget = $"Chara '{ec.CachedOtherCha.name}' hand='{handOrItem}'";
                        }
                        else if (ec.CachedHandOrItem != null)
                        {
                            resolvedTarget = $"Item/FK '{ec.CachedHandOrItem.name}'";
                        }
                        else
                        {
                            resolvedTarget = "<resolved but no live transform>";
                        }
                    }
                    else
                    {
                        resolvedTarget = $"<unresolved, nextRetryFrame={nextRetryFrame}>";
                    }
                }

                var worldPos = _grabTargets[i];
                sb.AppendLine(
                    $"      Key={slot.TargetObjectKey} SubPath='{subPathText}' CacheResolved={cacheResolved} (cacheKey={cacheKey})" +
                    $" ResolvedTarget={resolvedTarget} WorldPos=({worldPos.x:F3},{worldPos.y:F3},{worldPos.z:F3}) Anchors={anchorsText}");
            }

            string text = sb.ToString();
            SpcrSkirtPlugin.Log?.LogInfo(text);
            try
            {
                string diagDir = Path.Combine(Paths.ConfigPath, "SPCRSkirt");
                Directory.CreateDirectory(diagDir);
                File.AppendAllText(Path.Combine(diagDir, "diagnostics.txt"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}]\n{text}\n");
            }
            catch (Exception ex)
            {
                SpcrSkirtPlugin.Log?.LogWarning($"Failed to write diagnostics.txt: {ex.Message}");
            }
        }

        /// <summary>キャラのリロード時に旧状態とコライダープールを破棄し、必要なら衣装の ExtData から設定を読み直して再構築を予約する。</summary>
        protected override void OnReload(GameMode currentGameMode, bool maintainState)
        {
            OnOutfitWillChange(false);

            // P1-1: 完全リロードで素体ボーンが再生成され Studio FK 状態も変わり得る。参照キャッシュを捨て再解決を強制する。
            _cachedGrabBodyBoneRoot = null;
            _slotRefreshState.GrabBonesDirty = true;
            _slotRefreshState.StudioFkDirty = true;

            if (_colliderPool != null)
            {
                _colliderPool.Dispose();
                _colliderPool = null;
            }
            SkirtSurfaceDeformManager.SyncCharacterSupplier(this);
            if (SkirtPersistenceGuard.Outfit.ReloadDisplay(maintainState, IsSceneConfigSettling()))
            {
                LoadConfigFromClothesExtData();
            }
            ScheduleRebuild(2);
        }

        /// <summary>コーデの読込時に旧状態を破棄し、必要なら衣装の ExtData から設定を読み直して再構築を予約する。</summary>
        protected override void OnCoordinateBeingLoaded(ChaFileCoordinate coordinate, bool maintainState)
        {
            OnOutfitWillChange(false);
            if (SkirtPersistenceGuard.Outfit.ReloadDisplay(maintainState, IsSceneConfigSettling()))
            {
                LoadConfigFromClothesExtData();
            }
            ScheduleRebuild(2);
        }

        /// <summary>カードの保存前に、現在の設定を衣装の ExtData へ保存する。</summary>
        protected override void OnCardBeingSaved(GameMode currentGameMode)
        {
            SaveConfigToClothesExtData();
        }

        /// <summary>コーデの保存前に、現在の設定を保存対象のコーデの ExtData へ保存する。</summary>
        protected override void OnCoordinateBeingSaved(ChaFileCoordinate coordinate)
        {
            if (coordinate != null) SaveConfigToClothesExtData(coordinate);
        }

        /// <summary>一覧と L2 の供給者登録から外し、全インスタンスとコライダープールを破棄する。</summary>
        protected override void OnDestroy()
        {
            Outfit.Change();
            _fkLifecycle.OnImmediateRelease(invalidatePendingFullBuild: true);
            AllControllers.Remove(this);
            ReleaseAllSafe(false, disposeColliderPool: true);
            SkirtSurfaceDeformManager.UnregisterCharacterSupplier(this);
            SkirtMeshCloneLease.PurgeRetiredClonesIfSafe("OnDestroy");
            _initialBonePoseCache.Clear();
            _cachedGrabBodyBoneRoot = null;
            _pendingLiveGrabSnapshots = null;
            _suppressLiveGrabRemapOnNextRebuild = false;
            _rebuildDeferredUntilVisible = false;
            base.OnDestroy();
        }

        /// <summary>
        /// 衣装の ExtData から設定を読み込み、孤立した外部 Grab 参照を無効化する。
        /// 読み取れない場合は理由を警告して既定設定を使う。元の ExtData はここでは変更しない。
        /// </summary>
        private void LoadConfigFromClothesExtData()
        {
            if (ChaControl == null || ChaControl.nowCoordinate == null) return;

            try
            {
                var data = GetClothesExtData();
                if (data != null)
                {
                    if (data.data != null && data.data.TryGetValue(SkirtPersistenceGuard.ConfigKey, out var raw) &&
                        raw is string xml && SPCRSkirtConfig.TryParseXml(xml, out var loaded, out _, out _, out _))
                    {
                        loaded.SanitizeOrphanExternalGrabTargets();
                        Config = loaded;
                        _hasModifiedData = true;
                        return;
                    }
                    ReportSave("Load", SkirtPersistenceGuard.Inspect(data.data, out _));
                }
            }
            catch (Exception ex)
            {
                ReportSave("Load", ex.Message);
            }

            Config = new SPCRSkirtConfig();
            _hasModifiedData = false;
        }

        /// <summary>保存データ側で現在のコーデに対応する衣装を返す。なければ null。</summary>
        private ChaFileClothes CurrentSlotClothes()
        {
            if (ChaFileControl == null || ChaFileControl.status == null) return null;
            return SkirtPersistenceGuard.Slot(ChaFileControl.coordinate, ChaFileControl.status.coordinateType)?.clothes;
        }

        /// <summary>保存・読込で問題があった場合だけ警告を出力する。</summary>
        private static void ReportSave(string label, string problem)
        {
            if (problem != null)
                SpcrSkirtPlugin.Log?.LogWarning($"[SPCRSkirt {label}] {problem}");
        }

        /// <summary>
        /// 設定を衣装の ExtData へ保存する。変更がなく SPCR も無効なら書き込まない。
        /// 非対応・破損した既存データは、手動操作による有効な上書き許可がない限り維持する。
        /// </summary>
        /// <param name="targetCoord">保存先のコーデ。null なら現在の衣装と、保存データ側の現在のコーデの両方へ保存する。</param>
        /// <param name="edit">手動操作時に発行した上書き許可。不要なら null。</param>
        private void SaveConfigToClothesExtData(ChaFileCoordinate targetCoord = null, ClothesPersistence edit = null)
        {
            bool single = targetCoord != null;
            if (!single && (ChaControl == null || ChaControl.nowCoordinate == null)) return;
            var current = single ? targetCoord.clothes : ChaControl.nowCoordinate.clothes;
            var slot = single ? null : CurrentSlotClothes();
            ClothesPersistence.Save(current, slot, single, ExtendedDataId,
                _hasModifiedData || Config.Enabled ? Config.ToXml() : null,
                Outfit.Generation, edit, ReportSave);
        }
    }
}
