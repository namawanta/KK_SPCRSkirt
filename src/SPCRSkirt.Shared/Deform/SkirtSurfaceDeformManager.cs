using System.Collections.Generic;
using System.Diagnostics;
using SPCRSkirt.Collider;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
using SPCR;
using UnityEngine;

namespace SPCRSkirt.Deform
{
    public class SkirtSurfaceDeformManager : MonoBehaviour
    {
        public sealed class Registration
        {
            internal SkirtSpcrInstance Owner;
            public SkirtMeshDeformer Deformer;
            public ColliderBridge Bridge;
            public SPCRJointDynamicsController Controller;
            public SPCRSkirtConfig Config;
            public ChaControl Character;
            public bool ForceResetResidual;
            public int Priority;
            public int LastObservedSettleGeneration;
            public bool IsActiveRegistration;
            internal bool CachedOperationalForTick;
            public SurfaceColliderInfo[] SceneColliders = new SurfaceColliderInfo[0];
            public int SceneColliderCount;
            public int SceneOuterPusherCount;
        }

        /// <summary>
        /// L2 消費側の <see cref="Registration"/> と完全に分離された他キャラ四肢供給レジストリエントリ。
        /// キャラ生成・登録順を保持し、デフォーマ再登録時にも他キャラ列挙順を決定論的に固定する。
        /// </summary>
        internal sealed class CharacterSupplierRecord
        {
            public SpcrSkirtCharaController Controller;
            public ChaControl Character;
            public CharacterColliderPool Pool;
            public OtherCharacterSupplyMode LastSupplyMode;
            public OtherCharacterSupplyMode CurrentMode;
            public int LastPoolInitGeneration;
            public SurfaceColliderInfo[] SnapshotColliders;
            public int SnapshotOuterCount;
            public int SnapshotCount;
            public bool SnapshotActive;

            public void ClearSnapshot()
            {
                SnapshotColliders = null;
                SnapshotOuterCount = 0;
                SnapshotCount = 0;
                SnapshotActive = false;
            }
        }

        private const int StudioColliderScanInterval = 120;
        private static readonly SPCRSkirtConfig StudioColliderConfig = new SPCRSkirtConfig();
        private static readonly List<CharacterSupplierRecord> SupplierRegistry = new List<CharacterSupplierRecord>(8);

        private static SkirtSurfaceDeformManager _instance;
        private readonly List<Registration> _registrations = new List<Registration>();
        private readonly Stopwatch _frameWatch = new Stopwatch();
        private SurfaceColliderInfo[] _studioColliders = new SurfaceColliderInfo[0];
        private SurfaceColliderInfo[] _otherColliders = new SurfaceColliderInfo[0];
        private ChaControl[] _otherColliderOwners = new ChaControl[0];
        private DynamicBoneCollider[] _studioSources = new DynamicBoneCollider[0];
        private DynamicBoneCollider[] _otherCharSources = new DynamicBoneCollider[0];
        private ChaControl[] _otherCharOwners = new ChaControl[0];
        private BodyColliderPartMask[] _studioSourceParts = new BodyColliderPartMask[0];
        private BodyColliderPartMask[] _otherCharSourceParts = new BodyColliderPartMask[0];
        private int _sceneColliderCount;
        private int _sceneOuterPusherCount;
        private int _studioColliderCount;
        private int _studioSourceCount;
        private int _otherColliderCount;
        private int _otherCharSourceCount;
        private int _studioScanCountdown;
        private int _studioObjectCount = -1;

        private float _avgFrameMs;
        private bool _isIdle = true;

        public static SkirtSurfaceDeformManager Instance { get { return _instance; } }
        public static bool IsCreated { get { return _instance != null; } }

        public float LastFrameMs { get; private set; }
        public float AvgFrameMs { get { return _avgFrameMs; } }
        public int RegisteredCount { get { return _registrations.Count; } }
        public int SceneColliderCount { get { return _sceneColliderCount; } }
        public int SceneOuterPusherCount { get { return _sceneOuterPusherCount; } }
        public int StudioColliderCount { get { return _studioColliderCount; } }
        public int ActiveVertexCount { get; private set; }
        public int StateRestCount { get; private set; }
        public int StateActiveCount { get; private set; }
        public int StateSettledCount { get; private set; }
        public int StateSuspendedCount { get; private set; }

        public static void EnsureCreated()
        {
            if (_instance != null) return;

            var go = new GameObject("SPCR_SurfaceDeformManager");
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<SkirtSurfaceDeformManager>();
        }

        public static void DestroyInstance()
        {
            if (_instance == null) return;

            var go = _instance.gameObject;
            var list = _instance._registrations;
            for (int i = 0; i < list.Count; i++)
            {
                var reg = list[i];
                if (reg == null) continue;
                reg.IsActiveRegistration = false;
                if (reg.Deformer != null) reg.Deformer.SetRegistered(false);
            }
            list.Clear();
            ClearAllSupplierSnapshots(resetLastModes: true);
            _instance = null;
            if (go != null) Destroy(go);
        }

        private static void RequestImmediateStudioRescan()
        {
            if (_instance != null)
            {
                _instance._studioScanCountdown = 0;
            }
        }

        private static void ClearAllSupplierSnapshots(bool resetLastModes)
        {
            for (int i = 0; i < SupplierRegistry.Count; i++)
            {
                var rec = SupplierRegistry[i];
                if (rec == null) continue;
                rec.ClearSnapshot();
                rec.CurrentMode = OtherCharacterSupplyMode.None;
                if (resetLastModes)
                {
                    rec.LastSupplyMode = OtherCharacterSupplyMode.None;
                    rec.LastPoolInitGeneration = 0;
                }
            }
        }

        private static OtherCharacterSupplyMode EvaluateSingleSupplierMode(
            SpcrSkirtCharaController controller,
            out ChaControl character,
            out CharacterColliderPool pool,
            out int poolInitGen)
        {
            bool ctrlAlive = !ReferenceEquals(controller, null) && controller != null;
            character = ctrlAlive ? controller.ChaControl : null;
            bool charaAlive = IsCharacterAlive(character);
            bool charaVisible = charaAlive && IsCharacterVisible(character);
            pool = ctrlAlive ? controller.ColliderPool : null;
            bool poolAlive = pool != null && pool.IsInitialized && pool.EntryCount > 0;
            poolInitGen = poolAlive ? pool.InitGeneration : 0;
            bool spcrEnabled = ctrlAlive && controller.IsConfigEnabled;
            bool hasBuiltRuntime = ctrlAlive && controller.ActiveInstanceCount > 0;
            return SkirtLayer2Diagnostics.ResolveOtherCharacterSupplyMode(
                charaAlive,
                charaVisible,
                spcrEnabled,
                hasBuiltRuntime,
                poolAlive);
        }

        internal static void SyncCharacterSupplier(SpcrSkirtCharaController controller)
        {
            if (ReferenceEquals(controller, null) || controller == null) return;

            CharacterSupplierRecord record = null;
            for (int i = 0; i < SupplierRegistry.Count; i++)
            {
                var cur = SupplierRegistry[i];
                if (cur != null && ReferenceEquals(cur.Controller, controller))
                {
                    record = cur;
                    break;
                }
            }

            if (record == null)
            {
                record = new CharacterSupplierRecord
                {
                    Controller = controller,
                    Character = controller.ChaControl
                };
                SupplierRegistry.Add(record);
            }

            ChaControl cha;
            CharacterColliderPool pool;
            int initGen;
            OtherCharacterSupplyMode nextMode = EvaluateSingleSupplierMode(controller, out cha, out pool, out initGen);
            if (SkirtLayer2Diagnostics.RequiresDbRescanOnSupplyTransition(
                    record.LastSupplyMode,
                    nextMode,
                    record.LastPoolInitGeneration,
                    initGen))
            {
                RequestImmediateStudioRescan();
            }

            record.Character = cha;
            if (nextMode != OtherCharacterSupplyMode.SharedPool)
            {
                if (record.Pool != null) record.Pool.InvalidateSharedLimbSlice();
                if (pool != null) pool.InvalidateSharedLimbSlice();
                record.Pool = null;
                record.ClearSnapshot();
            }
            else
            {
                record.Pool = pool;
            }
        }

        internal static void UnregisterCharacterSupplier(SpcrSkirtCharaController controller)
        {
            if (ReferenceEquals(controller, null)) return;
            bool removed = false;
            for (int i = SupplierRegistry.Count - 1; i >= 0; i--)
            {
                var rec = SupplierRegistry[i];
                if (rec == null || ReferenceEquals(rec.Controller, controller))
                {
                    if (rec != null)
                    {
                        if (rec.Pool != null) rec.Pool.InvalidateSharedLimbSlice();
                        rec.ClearSnapshot();
                        rec.Pool = null;
                        rec.Character = null;
                        rec.Controller = null;
                    }
                    SupplierRegistry.RemoveAt(i);
                    removed = true;
                }
            }
            if (removed)
            {
                RequestImmediateStudioRescan();
            }
        }

        internal static void NotifyPoolInitialized(ChaControl chaControl, CharacterColliderPool pool)
        {
            if (pool == null) return;
            for (int i = 0; i < SupplierRegistry.Count; i++)
            {
                var rec = SupplierRegistry[i];
                if (rec == null) continue;
                if ((chaControl != null && rec.Character == chaControl) ||
                    (rec.Controller != null && ReferenceEquals(rec.Controller.ColliderPool, pool)))
                {
                    rec.ClearSnapshot();
                }
            }
            RequestImmediateStudioRescan();
        }

        internal static void NotifyPoolDisposed(CharacterColliderPool pool)
        {
            if (pool == null) return;
            bool affected = false;
            for (int i = 0; i < SupplierRegistry.Count; i++)
            {
                var rec = SupplierRegistry[i];
                if (rec == null) continue;
                if (ReferenceEquals(rec.Pool, pool))
                {
                    rec.Pool = null;
                    rec.LastPoolInitGeneration = 0;
                    rec.ClearSnapshot();
                    affected = true;
                }
            }
            if (affected)
            {
                RequestImmediateStudioRescan();
            }
        }

        internal static Registration FindOwner(SkinnedMeshRenderer renderer)
        {
            if (_instance == null || renderer == null) return null;
            var list = _instance._registrations;
            for (int i = 0; i < list.Count; i++)
                if (list[i].Deformer != null && list[i].Deformer.Renderer == renderer) return list[i];
            return null;
        }

        internal static Registration Register(
            SkirtSpcrInstance owner,
            SkirtMeshDeformer deformer,
            ColliderBridge bridge,
            SPCRJointDynamicsController controller,
            SPCRSkirtConfig config,
            ChaControl character,
            int priority)
        {
            EnsureCreated();
            if (FindOwner(deformer.Renderer) != null) throw new System.InvalidOperationException("SMR already registered");
            var list = _instance._registrations;
            var registration = new Registration
            {
                Owner = owner,
                Deformer = deformer,
                Bridge = bridge,
                Controller = controller,
                Config = config,
                Character = character,
                Priority = priority,
                LastObservedSettleGeneration = controller != null ? controller.SettleGeneration : 0,
                IsActiveRegistration = true
            };
            deformer.SetRegistered(true);
            list.Add(registration);
            // 新規追加・優先度上書き置換・衣装変更 Rebuild のいずれでも、次回 Tick で即スキャンさせる。
            _instance._studioScanCountdown = 0;
            return registration;
        }

        public static void Unregister(SkirtMeshDeformer deformer)
        {
            if (deformer == null) return;
            deformer.SetRegistered(false);
            if (_instance == null) return;

            var list = _instance._registrations;
            bool removed = false;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i].Deformer == deformer)
                {
                    list[i].IsActiveRegistration = false;
                    list.RemoveAt(i);
                    removed = true;
                }
            }

            // 1 件以上削除されたら即再スキャン。供給元と DB 再探索契機を更新する。
            if (removed)
            {
                _instance._studioScanCountdown = 0;
            }
        }

        public static void RequestForceResetResidual(SkirtMeshDeformer deformer)
        {
            if (_instance == null || deformer == null) return;

            var list = _instance._registrations;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Deformer == deformer)
                {
                    list[i].ForceResetResidual = true;
                    return;
                }
            }
        }

        public static void RequestForceResetResidualAll()
        {
            if (_instance == null) return;

            var list = _instance._registrations;
            for (int i = 0; i < list.Count; i++)
            {
                list[i].ForceResetResidual = true;
            }
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }
            _instance = this;
        }

        public static void TickLateUpdateIfAlive()
        {
            if (_instance == null) return;
            _instance.TickLateUpdate();
        }

        internal void TickLateUpdate()
        {
            // L2 diagnostics: one outer "Manager" interval plus non-overlapping children. Zero work when OFF.
            bool record = SkirtPipelineDiagnostics.Enabled;
            int l2Session = 0;
            long outerStart = 0, mark = 0;
            long scanTicks = 0, studioGeoTicks = 0, otherGeoTicks = 0, cacheTicks = 0, stepTicks = 0;
            if (record)
            {
                l2Session = SkirtPipelineDiagnostics.Session;
                outerStart = System.Diagnostics.Stopwatch.GetTimestamp();
            }

            // 登録 0 件（全キャラ OFF / Layer2 未使用）時は計測・スキャン・ジオメトリ構築を完全スキップする。
            // アイドル遷移 1 回だけ ResetIdleState で統計と参照をクリアし、以降の空フレームは即 return する。
            if (_registrations.Count == 0)
            {
                if (!_isIdle)
                {
                    ResetIdleState();
                }
                if (record)
                {
                    SkirtLayer2Diagnostics.Recorder.RecordManagerFrame(
                        l2Session, System.Diagnostics.Stopwatch.GetTimestamp() - outerStart, 0, 0, 0, 0, 0);
                }
                return;
            }
            _isIdle = false;

            _frameWatch.Reset();
            _frameWatch.Start();

            // N08 / P1-11: DB スキャンより前に全キャラの供給 3 分類（共有プール / 通常 DB / 供給なし）を確定し、
            // pool -> DB 切替時は _studioScanCountdown = 0 で即再探索、FK 供給者は必要時 1 回のみ姿勢更新する。
            if (record) mark = System.Diagnostics.Stopwatch.GetTimestamp();
            CacheRegistrationOperationalForTick();
            SyncAndEvaluateSuppliersForTick(Time.frameCount);
            if (record) otherGeoTicks += TakeInterval(ref mark);

            UpdateStudioScanTrigger();

            if (_studioScanCountdown <= 0)
            {
                _studioScanCountdown = StudioColliderScanInterval;
                ScanStudioColliderSources();
            }
            else
            {
                _studioScanCountdown--;
            }

            if (record) scanTicks = TakeInterval(ref mark);

            UpdateStudioColliderGeometry();
            if (record) studioGeoTicks = TakeInterval(ref mark);
            UpdateOtherCharacterGeometry();
            if (record) otherGeoTicks += TakeInterval(ref mark);
            BuildSceneColliderCache();
            if (record) cacheTicks = TakeInterval(ref mark);

            int activeVertices = 0;
            int rest = 0;
            int active = 0;
            int settled = 0;
            int suspended = 0;
            int maxSceneColliders = 0;
            int maxOuterPushers = 0;

            var list = _registrations;
            for (int i = 0; i < list.Count; i++)
            {
                Registration registration = list[i];
                SkirtMeshDeformer deformer = registration.Deformer;
                if (deformer == null) continue;

                if (deformer.IsValid && registration.Config != null)
                {
                    bool hasController = registration.Controller != null;
                    int currentGen = hasController ? registration.Controller.SettleGeneration : 0;
                    bool forceReset = SkirtLayer2Diagnostics.ConsumeSettleAndForceReset(
                        ref registration.ForceResetResidual,
                        ref registration.LastObservedSettleGeneration,
                        hasController,
                        currentGen);

                    try
                    {
                        deformer.Step(
                            registration.SceneColliders,
                            registration.SceneColliderCount,
                            registration.SceneOuterPusherCount,
                            registration.Config, Time.deltaTime, forceReset);
                    }
                    catch (System.Exception ex)
                    {
                        deformer.SuspendAndReleaseClone("step-exception");
                        SpcrSkirtPlugin.Log?.LogWarning("[SurfaceDeform] Step suspended: " + ex);
                    }
                }
                else if (!deformer.IsValid)
                {
                    registration.ForceResetResidual = false;
                }

                if (registration.SceneColliderCount > maxSceneColliders)
                {
                    maxSceneColliders = registration.SceneColliderCount;
                }
                if (registration.SceneOuterPusherCount > maxOuterPushers)
                {
                    maxOuterPushers = registration.SceneOuterPusherCount;
                }

                activeVertices += deformer.ActiveVertexCount;

                switch (deformer.State)
                {
                    case SkirtMeshDeformer.DeformState.Rest: rest++; break;
                    case SkirtMeshDeformer.DeformState.Active: active++; break;
                    case SkirtMeshDeformer.DeformState.Settled: settled++; break;
                    case SkirtMeshDeformer.DeformState.Suspended: suspended++; break;
                }
            }

            if (record) stepTicks = TakeInterval(ref mark);

            _frameWatch.Stop();
            LastFrameMs = (float)_frameWatch.Elapsed.TotalMilliseconds;
            if (_avgFrameMs <= 0f)
            {
                _avgFrameMs = LastFrameMs;
            }
            else
            {
                _avgFrameMs += (LastFrameMs - _avgFrameMs) * 0.1f;
            }

            ActiveVertexCount = activeVertices;
            StateRestCount = rest;
            StateActiveCount = active;
            StateSettledCount = settled;
            StateSuspendedCount = suspended;
            _sceneColliderCount = maxSceneColliders;
            _sceneOuterPusherCount = maxOuterPushers;

            if (record)
            {
                SkirtLayer2Diagnostics.Recorder.RecordManagerFrame(
                    l2Session, System.Diagnostics.Stopwatch.GetTimestamp() - outerStart,
                    scanTicks, studioGeoTicks, otherGeoTicks, cacheTicks, stepTicks);
            }
        }

        private static long TakeInterval(ref long mark)
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            long ticks = now - mark;
            mark = now;
            return ticks;
        }

        private void ResetIdleState()
        {
            LastFrameMs = 0f;
            _avgFrameMs = 0f;
            ActiveVertexCount = 0;
            StateRestCount = 0;
            StateActiveCount = 0;
            StateSettledCount = 0;
            StateSuspendedCount = 0;
            _sceneColliderCount = 0;
            _sceneOuterPusherCount = 0;
            _studioColliderCount = 0;
            if (_otherColliderCount > 0)
            {
                System.Array.Clear(_otherColliderOwners, 0, _otherColliderCount);
                _otherColliderCount = 0;
            }
            ClearAllSupplierSnapshots(resetLastModes: true);

            // 次回 0 -> 1 復帰フレームで即スキャンさせる。
            _studioScanCountdown = 0;
            _studioObjectCount = -1;

            // 破棄済み Unity オブジェクト参照を握り続けないよう、ソース配列の使用範囲だけクリアする。
            // 並列 BodyColliderPartMask[] は値型であり count 0 への無効化で十分なためクリア不要。
            if (_studioSourceCount > 0)
            {
                System.Array.Clear(_studioSources, 0, _studioSourceCount);
                _studioSourceCount = 0;
            }
            if (_otherCharSourceCount > 0)
            {
                System.Array.Clear(_otherCharSources, 0, _otherCharSourceCount);
                System.Array.Clear(_otherCharOwners, 0, _otherCharSourceCount);
                _otherCharSourceCount = 0;
            }

            _isIdle = true;
        }

        private void SyncAndEvaluateSuppliersForTick(int frameCount)
        {
            var controllers = SpcrSkirtCharaController.AllControllers;
            for (int i = 0; i < controllers.Count; i++)
            {
                var ctrl = controllers[i];
                if (ReferenceEquals(ctrl, null) || ctrl == null) continue;
                bool exists = false;
                for (int k = 0; k < SupplierRegistry.Count; k++)
                {
                    var existing = SupplierRegistry[k];
                    if (existing != null && ReferenceEquals(existing.Controller, ctrl))
                    {
                        exists = true;
                        break;
                    }
                }
                if (!exists)
                {
                    SupplierRegistry.Add(new CharacterSupplierRecord
                    {
                        Controller = ctrl,
                        Character = ctrl.ChaControl
                    });
                }
            }

            for (int i = 0; i < SupplierRegistry.Count; i++)
            {
                var rec = SupplierRegistry[i];
                bool ctrlAlive = rec != null && !ReferenceEquals(rec.Controller, null) && rec.Controller != null;
                if (!ctrlAlive)
                {
                    if (rec != null && rec.LastSupplyMode != OtherCharacterSupplyMode.None)
                    {
                        _studioScanCountdown = 0;
                    }
                    if (rec != null && rec.Pool != null)
                    {
                        rec.Pool.InvalidateSharedLimbSlice();
                    }
                    SupplierRegistry.RemoveAt(i);
                    i--;
                    continue;
                }

                ChaControl cha;
                CharacterColliderPool pool;
                int initGen;
                OtherCharacterSupplyMode mode = EvaluateSingleSupplierMode(
                    rec.Controller,
                    out cha,
                    out pool,
                    out initGen);

                if (SkirtLayer2Diagnostics.RequiresDbRescanOnSupplyTransition(
                        rec.LastSupplyMode,
                        mode,
                        rec.LastPoolInitGeneration,
                        initGen))
                {
                    _studioScanCountdown = 0;
                }

                rec.Character = cha;
                rec.CurrentMode = mode;
                rec.LastSupplyMode = mode;
                rec.LastPoolInitGeneration = initGen;
                rec.ClearSnapshot();

                if (mode != OtherCharacterSupplyMode.SharedPool)
                {
                    if (rec.Pool != null) rec.Pool.InvalidateSharedLimbSlice();
                    if (pool != null && !ReferenceEquals(pool, rec.Pool)) pool.InvalidateSharedLimbSlice();
                    rec.Pool = null;
                    continue;
                }

                rec.Pool = pool;
                bool hasExternalConsumer = HasOperationalExternalConsumerFor(cha);
                if (!hasExternalConsumer)
                {
                    continue;
                }

                bool tickOnDemand = SkirtLayer2Diagnostics.ShouldTickSupplierPoolOnDemand(
                    mode,
                    true,
                    pool.LastTickKey,
                    frameCount,
                    pool.InitGeneration,
                    pool.FitGeneration);

                int limbCount = 0;
                try
                {
                    limbCount = pool.EnsureSharedLimbCollidersForTick(
                        cha,
                        rec.Controller.Config,
                        tickOnDemand,
                        frameCount);
                }
                catch (System.Exception ex)
                {
                    pool.InvalidateSharedLimbSlice();
                    SpcrSkirtPlugin.Log?.LogWarning("[SurfaceDeform] Supplier tick failed: " + ex);
                    continue;
                }

                if (limbCount > 0)
                {
                    rec.SnapshotColliders = pool.SharedLimbColliders;
                    rec.SnapshotOuterCount = pool.SharedLimbOuterPusherCount;
                    rec.SnapshotCount = limbCount;
                    rec.SnapshotActive = rec.SnapshotColliders != null;
                }
            }
        }

        private void CacheRegistrationOperationalForTick()
        {
            var list = _registrations;
            for (int i = 0; i < list.Count; i++)
            {
                var reg = list[i];
                if (reg == null) continue;
                reg.CachedOperationalForTick =
                    reg.IsActiveRegistration &&
                    reg.Deformer != null &&
                    reg.Config != null &&
                    IsCharacterVisible(reg.Character) &&
                    reg.Deformer.IsOperationalFor(reg.Config.EnableSurfaceDeform);
            }
        }

        private bool HasOperationalExternalConsumerFor(ChaControl supplierCharacter)
        {
            if (!IsCharacterAlive(supplierCharacter)) return false;
            var list = _registrations;
            for (int i = 0; i < list.Count; i++)
            {
                var reg = list[i];
                if (reg == null || !reg.CachedOperationalForTick)
                    continue;
                if (!AreDistinctAliveCharacters(reg.Character, supplierCharacter))
                    continue;
                return true;
            }
            return false;
        }

        private void BuildSceneColliderCache()
        {
            var list = _registrations;
            for (int i = 0; i < list.Count; i++)
            {
                BuildRegistrationColliders(list[i]);
            }
        }

        private void BuildRegistrationColliders(Registration registration)
        {
            ColliderBridge own = registration.Bridge;
            ChaControl ownCharacter = registration.Character;
            // N09: 件数見積りと書込の双方に同じスナップショットを使い、失効した公開値は読まない。
            SurfaceColliderInfo[] ownArray = null;
            bool[] ownIsLimb;
            int ownCount = 0;
            if (own != null && IsCharacterVisible(ownCharacter) &&
                !own.TryGetPublishedSurfaceColliders(out ownArray, out ownIsLimb, out ownCount) &&
                TryResyncBeforeConsumption(registration))
            {
                own.TryGetPublishedSurfaceColliders(out ownArray, out ownIsLimb, out ownCount);
            }

            int needed = ownCount + _studioColliderCount;
            for (int i = 0; i < SupplierRegistry.Count; i++)
            {
                var supplier = SupplierRegistry[i];
                if (supplier == null || !supplier.SnapshotActive) continue;
                if (!AreDistinctAliveCharacters(ownCharacter, supplier.Character)) continue;
                needed += supplier.SnapshotCount;
            }
            for (int i = 0; i < _otherColliderCount; i++)
            {
                if (AreDistinctAliveCharacters(ownCharacter, _otherColliderOwners[i]))
                {
                    needed++;
                }
            }
            EnsureRegistrationCapacity(registration, needed);

            int count = 0;
            if (ownCount > 0)
            {
                for (int k = 0; k < ownCount; k++)
                {
                    if (ownArray[k].IsOuterPusher) registration.SceneColliders[count++] = ownArray[k];
                }
            }
            for (int i = 0; i < SupplierRegistry.Count; i++)
            {
                var supplier = SupplierRegistry[i];
                if (supplier == null || !supplier.SnapshotActive) continue;
                if (!AreDistinctAliveCharacters(ownCharacter, supplier.Character)) continue;
                var shared = supplier.SnapshotColliders;
                int outerN = supplier.SnapshotOuterCount;
                for (int k = 0; k < outerN; k++)
                {
                    registration.SceneColliders[count++] = shared[k];
                }
            }
            for (int i = 0; i < _studioColliderCount; i++)
            {
                if (_studioColliders[i].IsOuterPusher) registration.SceneColliders[count++] = _studioColliders[i];
            }
            for (int i = 0; i < _otherColliderCount; i++)
            {
                if (!AreDistinctAliveCharacters(ownCharacter, _otherColliderOwners[i])) continue;
                if (_otherColliders[i].IsOuterPusher) registration.SceneColliders[count++] = _otherColliders[i];
            }
            registration.SceneOuterPusherCount = count;

            if (ownCount > 0)
            {
                for (int k = 0; k < ownCount; k++)
                {
                    if (!ownArray[k].IsOuterPusher) registration.SceneColliders[count++] = ownArray[k];
                }
            }
            for (int i = 0; i < SupplierRegistry.Count; i++)
            {
                var supplier = SupplierRegistry[i];
                if (supplier == null || !supplier.SnapshotActive) continue;
                if (!AreDistinctAliveCharacters(ownCharacter, supplier.Character)) continue;
                var shared = supplier.SnapshotColliders;
                int start = supplier.SnapshotOuterCount;
                int total = supplier.SnapshotCount;
                for (int k = start; k < total; k++)
                {
                    registration.SceneColliders[count++] = shared[k];
                }
            }
            for (int i = 0; i < _studioColliderCount; i++)
            {
                if (!_studioColliders[i].IsOuterPusher) registration.SceneColliders[count++] = _studioColliders[i];
            }
            for (int i = 0; i < _otherColliderCount; i++)
            {
                if (!AreDistinctAliveCharacters(ownCharacter, _otherColliderOwners[i])) continue;
                if (!_otherColliders[i].IsOuterPusher) registration.SceneColliders[count++] = _otherColliders[i];
            }

            registration.SceneColliderCount = count;
        }

        /// <summary>
        /// N09: 稼働中の登録が失効した公開値のまま消費直前に達した場合だけ、姿勢を完走させて再同期する。
        /// 計測は Manager 区間に含まれるため CharaColliderSync へは加算しない（N11）。
        /// </summary>
        private static bool TryResyncBeforeConsumption(Registration registration)
        {
            SkirtSpcrInstance owner = registration.Owner;
            CharacterColliderPool pool = registration.Bridge.Pool;
            if (owner == null || pool == null || !pool.IsInitialized) return false;
            if (!registration.CachedOperationalForTick) return false;

            // 通常経路の TickGeometry / SyncColliders と同じくキャラ側の Config を使う。
            SPCRSkirtConfig config = registration.Config;
            for (int i = 0; i < SupplierRegistry.Count; i++)
            {
                var controller = SupplierRegistry[i] != null ? SupplierRegistry[i].Controller : null;
                if (ReferenceEquals(controller, null) || !ReferenceEquals(controller.ColliderPool, pool)) continue;
                if (controller.Config != null) config = controller.Config;
                break;
            }

            try
            {
                if (!pool.GeometryCompleted) pool.TickGeometry(registration.Character, config);
                owner.SyncColliders(config, false);
                return true;
            }
            catch (System.Exception ex)
            {
                SpcrSkirtPlugin.Log?.LogWarning("[SurfaceDeform] Pre-consumption resync failed: " + ex);
                return false;
            }
        }

        private static void EnsureRegistrationCapacity(Registration registration, int needed)
        {
            if (registration.SceneColliders.Length >= needed) return;
            int next = registration.SceneColliders.Length > 0 ? registration.SceneColliders.Length * 2 : 32;
            if (next < needed) next = needed;
            registration.SceneColliders = new SurfaceColliderInfo[next];
        }

        private static bool AreDistinctAliveCharacters(ChaControl a, ChaControl b)
        {
            return IsCharacterAlive(a) && IsCharacterAlive(b) && !ReferenceEquals(a, b) && a != b;
        }

        private void ScanStudioColliderSources()
        {
            var found = FindObjectsOfType<DynamicBoneCollider>();
            if (found == null) found = new DynamicBoneCollider[0];
            EnsureStudioSourceCapacity(found.Length);
            EnsureOtherSourceCapacity(found.Length);

            int studioCount = 0;
            int otherCount = 0;
            for (int i = 0; i < found.Length; i++)
            {
                var dbc = found[i];
                if (dbc == null || !dbc.isActiveAndEnabled) continue;

                // 名前取得・分類は 1 回だけ。半径による Floor 判定もここで一度だけ解決し、
                // IsFloorCollider / ContainsLimbName / TryBuild 側での再分類と二重 name 取得を廃止する。
                BodyColliderPartMask namePart = ColliderBridge.ClassifyPartByName(dbc.gameObject.name);
                BodyColliderPartMask resolved = SkirtGroupLogic.ResolveExternalColliderPart(namePart, dbc.m_Radius);
                if ((resolved & BodyColliderPartMask.Floor) != 0) continue;
                if (dbc.m_Bound == DynamicBoneCollider.Bound.Inside) continue;

                ChaControl owner = dbc.GetComponentInParent<ChaControl>();
                if (owner != null)
                {
                    if (IsSuppliedBySharedPool(owner)) continue;
                    if (!ContainsLimbPart(resolved)) continue;
                    _otherCharSources[otherCount] = dbc;
                    _otherCharOwners[otherCount] = owner;
                    _otherCharSourceParts[otherCount] = namePart;
                    otherCount++;
                    continue;
                }

                if (IsBridgedByAnyRegistration(dbc)) continue;
                _studioSources[studioCount] = dbc;
                _studioSourceParts[studioCount] = namePart;
                studioCount++;
            }
            _studioSourceCount = studioCount;
            _otherCharSourceCount = otherCount;
        }

        private void UpdateStudioScanTrigger()
        {
            if (!Studio.Studio.IsInstance()) return;

            var objects = Studio.Studio.Instance.dicObjectCtrl;
            if (objects == null) return;

            int count = objects.Count;
            if (count != _studioObjectCount)
            {
                _studioObjectCount = count;
                _studioScanCountdown = 0;
            }
        }

        private void UpdateStudioColliderGeometry()
        {
            EnsureStudioCapacity(_studioSourceCount);

            int count = 0;
            for (int i = 0; i < _studioSourceCount; i++)
            {
                var dbc = _studioSources[i];
                if (dbc == null || !dbc.isActiveAndEnabled) continue;
                if (!TryBuildStudioCollider(dbc, _studioSourceParts[i], out var info)) continue;
                _studioColliders[count++] = info;
            }
            _studioColliderCount = count;
        }

        private void UpdateOtherCharacterGeometry()
        {
            EnsureOtherColliderCapacity(_otherCharSourceCount);

            int count = 0;
            for (int i = 0; i < _otherCharSourceCount; i++)
            {
                var dbc = _otherCharSources[i];
                var owner = _otherCharOwners[i];
                if (dbc == null || !dbc.isActiveAndEnabled) continue;
                // 二重防御: 共有プール供給キャラ・非表示/破棄キャラ（null 含む）を毎フレーム遮断する。
                if (!IsCharacterVisible(owner) || IsSuppliedBySharedPool(owner)) continue;
                if (!TryBuildStudioCollider(dbc, _otherCharSourceParts[i], out var info)) continue;
                _otherColliders[count] = info;
                _otherColliderOwners[count] = owner;
                count++;
            }
            if (count < _otherColliderCount)
            {
                System.Array.Clear(_otherColliderOwners, count, _otherColliderCount - count);
            }
            _otherColliderCount = count;
        }

        private bool TryBuildStudioCollider(DynamicBoneCollider dbc, BodyColliderPartMask cachedNamePart, out SurfaceColliderInfo info)
        {
            info = default(SurfaceColliderInfo);

            Vector3 center;
            Quaternion rotation;
            float worldRadius;
            float worldHeight;
            BodyColliderPartMask resolvedPart;
            ColliderBridge.ComputeExternalDynamicBoneColliderWorldGeometry(
                dbc, StudioColliderConfig, cachedNamePart,
                out center, out rotation, out worldRadius, out worldHeight, out resolvedPart);
            // 実行時に m_Radius >= 50 へ変更された床球も確実に除外する（名前キャッシュではなく現行半径で再解決）。
            if ((resolvedPart & BodyColliderPartMask.Floor) != 0 || worldRadius >= 20f) return false;

            Vector3 up = rotation * Vector3.up;
            Vector3 halfAxis = up * (worldHeight * 0.5f);
            Vector3 head = center - halfAxis;
            Vector3 tail = center + halfAxis;
            float radius = Mathf.Max(0.0001f, worldRadius);

            Vector3 extent = new Vector3(radius, radius, radius);

            // R3 / B4 反映: OuterPusher 判定は名前文字列の再分類ではなく、
            // ジオメトリ計算で確定した resolvedPart の OuterPusherParts ビット（ForearmL/R・HandL/R のみ）で行う。
            bool isOuterPusher = (resolvedPart & BodyColliderPartMask.OuterPusherParts) != 0;

            info = new SurfaceColliderInfo
            {
                Head = head,
                Tail = tail,
                AxisDir = tail - head,
                LengthSq = (tail - head).sqrMagnitude,
                RadiusHead = radius,
                RadiusTail = radius,
                AabbMin = Vector3.Min(head - extent, tail - extent),
                AabbMax = Vector3.Max(head + extent, tail + extent),
                IsOuterPusher = isOuterPusher
            };
            return true;
        }

        private bool IsBridgedByAnyRegistration(DynamicBoneCollider dbc)
        {
            // キャラ本体向けのブリッジ経路は完全廃止されたため、
            // SPCR キャラ配下のコライダーは IsRegisteredCharacter 側で除外する。
            return false;
        }

        private static bool IsSuppliedBySharedPool(ChaControl character)
        {
            if (!IsCharacterAlive(character)) return false;
            for (int i = 0; i < SupplierRegistry.Count; i++)
            {
                var rec = SupplierRegistry[i];
                if (rec != null &&
                    rec.CurrentMode == OtherCharacterSupplyMode.SharedPool &&
                    rec.Character == character)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 他キャラの肢体コライダーか。スキャン時に確定した部位マスクに対してビット集合で判定し、
        /// 名前文字列の再分類（"arm" 広域一致を含む）は行わない（R3 / B4 反映・ゼロ GC）。
        /// </summary>
        private static bool ContainsLimbPart(BodyColliderPartMask part)
        {
            return (part & BodyColliderPartMask.LowerBodyPreset) != 0 ||
                   (part & BodyColliderPartMask.ArmsHandsPreset) != 0;
        }

        private static bool IsCharacterAlive(ChaControl character)
        {
            if (ReferenceEquals(character, null) || character == null) return false;
            var go = character.gameObject;
            return !ReferenceEquals(go, null) && go != null;
        }

        internal static bool IsCharacterVisible(ChaControl character)
        {
            if (!IsCharacterAlive(character)) return false;
            return character.visibleAll && character.gameObject.activeInHierarchy;
        }

        private void EnsureStudioCapacity(int needed)
        {
            if (_studioColliders.Length >= needed) return;
            int next = _studioColliders.Length > 0 ? _studioColliders.Length * 2 : 16;
            if (next < needed) next = needed;
            _studioColliders = new SurfaceColliderInfo[next];
        }

        private void EnsureStudioSourceCapacity(int needed)
        {
            if (_studioSources.Length >= needed) return;
            int next = _studioSources.Length > 0 ? _studioSources.Length * 2 : 16;
            if (next < needed) next = needed;
            _studioSources = new DynamicBoneCollider[next];
            _studioSourceParts = new BodyColliderPartMask[next];
        }

        private void EnsureOtherSourceCapacity(int needed)
        {
            if (_otherCharSources.Length >= needed) return;
            int next = _otherCharSources.Length > 0 ? _otherCharSources.Length * 2 : 16;
            if (next < needed) next = needed;
            _otherCharSources = new DynamicBoneCollider[next];
            _otherCharOwners = new ChaControl[next];
            _otherCharSourceParts = new BodyColliderPartMask[next];
        }

        private void EnsureOtherColliderCapacity(int needed)
        {
            if (_otherColliders.Length >= needed) return;
            int next = _otherColliders.Length > 0 ? _otherColliders.Length * 2 : 16;
            if (next < needed) next = needed;
            _otherColliders = new SurfaceColliderInfo[next];
            _otherColliderOwners = new ChaControl[next];
        }

        private void OnDestroy()
        {
            for (int i = 0; i < _registrations.Count; i++)
            {
                var reg = _registrations[i];
                if (reg == null) continue;
                reg.IsActiveRegistration = false;
                if (reg.Deformer != null) reg.Deformer.SetRegistered(false);
            }
            _registrations.Clear();
            ClearAllSupplierSnapshots(resetLastModes: true);
            if (_instance == this) _instance = null;
        }
    }
}
