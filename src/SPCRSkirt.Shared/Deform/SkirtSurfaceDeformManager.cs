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
            public SurfaceColliderInfo[] SceneColliders = new SurfaceColliderInfo[0];
            public int SceneColliderCount;
            public int SceneOuterPusherCount;
        }

        private const int StudioColliderScanInterval = 120;
        private static readonly SPCRSkirtConfig StudioColliderConfig = new SPCRSkirtConfig();

        private static SkirtSurfaceDeformManager _instance;
        private readonly List<Registration> _registrations = new List<Registration>();
        private readonly List<ColliderBridge> _uniqueBridges = new List<ColliderBridge>(8);
        private readonly List<ChaControl> _uniqueCharacters = new List<ChaControl>(8);
        private readonly List<ChaControl> _uniqueBridgeCharacters = new List<ChaControl>(8);
        private readonly Stopwatch _frameWatch = new Stopwatch();
        private SurfaceColliderInfo[] _studioColliders = new SurfaceColliderInfo[0];
        private SurfaceColliderInfo[] _otherColliders = new SurfaceColliderInfo[0];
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
            _instance._registrations.Clear();
            _instance = null;
            if (go != null) Destroy(go);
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
                LastObservedSettleGeneration = controller != null ? controller.SettleGeneration : 0
            };
            list.Add(registration);
            // 新規追加・優先度上書き置換・衣装変更 Rebuild のいずれでも、次回 Tick で即スキャンさせる。
            _instance._studioScanCountdown = 0;
            return registration;
        }

        public static void Unregister(SkirtMeshDeformer deformer)
        {
            if (_instance == null || deformer == null) return;

            var list = _instance._registrations;
            bool removed = false;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i].Deformer == deformer)
                {
                    list.RemoveAt(i);
                    removed = true;
                }
            }

            // 1 件以上削除されたら即再スキャン。OFF キャラを他キャラ肢体ソースへ即復帰させ、
            // 対象不在時の無駄な再スキャンを防ぐ（1 <-> 2 遷移時の二重／自己衝突防止 A1-1）。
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
            // 登録 0 件（全キャラ OFF / Layer2 未使用）時は計測・スキャン・ジオメトリ構築を完全スキップする。
            // アイドル遷移 1 回だけ ResetIdleState で統計と参照をクリアし、以降の空フレームは即 return する。
            if (_registrations.Count == 0)
            {
                if (!_isIdle)
                {
                    ResetIdleState();
                }
                return;
            }
            _isIdle = false;

            _frameWatch.Reset();
            _frameWatch.Start();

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

            UpdateStudioColliderGeometry();
            UpdateOtherCharacterGeometry();
            BuildSceneColliderCache();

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
                    bool forceReset = registration.ForceResetResidual;
                    registration.ForceResetResidual = false;

                    if (registration.Controller != null)
                    {
                        int generation = registration.Controller.SettleGeneration;
                        if (generation != registration.LastObservedSettleGeneration)
                        {
                            registration.LastObservedSettleGeneration = generation;
                            forceReset = true;
                        }
                    }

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
                        deformer.SuspendAndReleaseClone();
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
            _otherColliderCount = 0;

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

        private void BuildSceneColliderCache()
        {
            BuildUniqueBridges();

            var list = _registrations;
            for (int i = 0; i < list.Count; i++)
            {
                BuildRegistrationColliders(list[i]);
            }
        }

        private void BuildUniqueBridges()
        {
            _uniqueBridges.Clear();
            _uniqueCharacters.Clear();
            _uniqueBridgeCharacters.Clear();
            var list = _registrations;
            for (int i = 0; i < list.Count; i++)
            {
                ColliderBridge bridge = list[i].Bridge;
                if (bridge == null) continue;
                ChaControl character = list[i].Character;
                if (!IsCharacterVisible(character)) continue;

                if (character != null)
                {
                    if (_uniqueCharacters.Contains(character)) continue;
                    _uniqueCharacters.Add(character);
                }
                else if (_uniqueBridges.Contains(bridge))
                {
                    continue;
                }
                _uniqueBridges.Add(bridge);
                _uniqueBridgeCharacters.Add(character);
            }
        }

        private void BuildRegistrationColliders(Registration registration)
        {
            ColliderBridge own = registration.Bridge;
            int ownCount = 0;
            var ownArray = own != null ? own.SurfaceColliders : null;
            if (ownArray != null && IsCharacterVisible(registration.Character))
            {
                ownCount = own.SurfaceColliderCount;
                if (ownCount > ownArray.Length) ownCount = ownArray.Length;
            }

            int needed = ownCount + _studioColliderCount + _otherColliderCount;
            for (int i = 0; i < _uniqueBridges.Count; i++)
            {
                var bridge = _uniqueBridges[i];
                if (bridge == own || IsSameCharacterBridge(registration, i) || bridge.SurfaceColliders == null) continue;
                int n = bridge.SurfaceColliderCount;
                if (n > bridge.SurfaceColliders.Length) n = bridge.SurfaceColliders.Length;
                for (int k = 0; k < n; k++)
                {
                    if (IsLimbCollider(bridge, k)) needed++;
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
            for (int i = 0; i < _uniqueBridges.Count; i++)
            {
                var bridge = _uniqueBridges[i];
                if (bridge == own || IsSameCharacterBridge(registration, i) || bridge.SurfaceColliders == null) continue;
                int n = bridge.SurfaceColliderCount;
                if (n > bridge.SurfaceColliders.Length) n = bridge.SurfaceColliders.Length;
                for (int k = 0; k < n; k++)
                {
                    if (!IsLimbCollider(bridge, k)) continue;
                    if (bridge.SurfaceColliders[k].IsOuterPusher)
                    {
                        registration.SceneColliders[count++] = bridge.SurfaceColliders[k];
                    }
                }
            }
            for (int i = 0; i < _studioColliderCount; i++)
            {
                if (_studioColliders[i].IsOuterPusher) registration.SceneColliders[count++] = _studioColliders[i];
            }
            for (int i = 0; i < _otherColliderCount; i++)
            {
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
            for (int i = 0; i < _uniqueBridges.Count; i++)
            {
                var bridge = _uniqueBridges[i];
                if (bridge == own || IsSameCharacterBridge(registration, i) || bridge.SurfaceColliders == null) continue;
                int n = bridge.SurfaceColliderCount;
                if (n > bridge.SurfaceColliders.Length) n = bridge.SurfaceColliders.Length;
                for (int k = 0; k < n; k++)
                {
                    if (!IsLimbCollider(bridge, k)) continue;
                    if (!bridge.SurfaceColliders[k].IsOuterPusher)
                    {
                        registration.SceneColliders[count++] = bridge.SurfaceColliders[k];
                    }
                }
            }
            for (int i = 0; i < _studioColliderCount; i++)
            {
                if (!_studioColliders[i].IsOuterPusher) registration.SceneColliders[count++] = _studioColliders[i];
            }
            for (int i = 0; i < _otherColliderCount; i++)
            {
                if (!_otherColliders[i].IsOuterPusher) registration.SceneColliders[count++] = _otherColliders[i];
            }

            registration.SceneColliderCount = count;
        }

        private static bool IsLimbCollider(ColliderBridge bridge, int index)
        {
            var flags = bridge.SurfaceColliderIsLimb;
            return flags != null && index < flags.Length && flags[index];
        }

        private static void EnsureRegistrationCapacity(Registration registration, int needed)
        {
            if (registration.SceneColliders.Length >= needed) return;
            int next = registration.SceneColliders.Length > 0 ? registration.SceneColliders.Length * 2 : 32;
            if (next < needed) next = needed;
            registration.SceneColliders = new SurfaceColliderInfo[next];
        }

        private bool IsSameCharacterBridge(Registration registration, int uniqueBridgeIndex)
        {
            if (registration.Character == null) return false;
            return uniqueBridgeIndex < _uniqueBridgeCharacters.Count &&
                   _uniqueBridgeCharacters[uniqueBridgeIndex] == registration.Character;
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
                    if (IsRegisteredCharacter(owner)) continue;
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
                // 二重防御: スキャン後・1 <-> 2 遷移の瞬間に自キャラが登録済みになっても、
                // そのキャラ自身のバニラ DBC との自己衝突・二重押し出しを構造的に遮断する（A1-1）。
                if (owner == null || IsRegisteredCharacter(owner) || !IsCharacterVisible(owner)) continue;
                if (!TryBuildStudioCollider(dbc, _otherCharSourceParts[i], out var info)) continue;
                _otherColliders[count++] = info;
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

        private bool IsRegisteredCharacter(ChaControl character)
        {
            if (character == null) return false;
            var list = _registrations;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Character == character) return true;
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

        private static bool IsCharacterVisible(ChaControl character)
        {
            if (character == null || character.gameObject == null) return true;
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
        }

        private void OnDestroy()
        {
            _registrations.Clear();
            if (_instance == this) _instance = null;
        }
    }
}
