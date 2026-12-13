using System;
using System.Collections.Generic;
using System.Text;
using SPCRSkirt.Config;
using SPCRSkirt.Deform;
using SPCR;
using UnityEngine;

namespace SPCRSkirt.Collider
{
    public enum ColliderRegion
    {
        Floor,
        Thigh,
        Butt,
        Waist,
        Other
    }

    public class ColliderBridge
    {
        private class BridgedEntry
        {
            public DynamicBoneCollider Source;
            public BodyMeshColliderFitter.FittedColliderSpec FittedSpec;
            public SPCRJointDynamicsCollider Proxy;
            public bool IsOuterPusher;
            public ColliderRegion Region;
        }

        private GameObject _containerGo;
        private readonly List<BridgedEntry> _entries = new List<BridgedEntry>();

        private SurfaceColliderInfo[] _surfaceColliders = new SurfaceColliderInfo[0];
        private bool[] _surfaceColliderIsLimb = new bool[0];

        public int BridgedCount => _entries.Count;
        public string LastFitSummary { get; private set; } = string.Empty;
        public bool UsingBodyMeshMode { get; private set; }

        public SurfaceColliderInfo[] SurfaceColliders => _surfaceColliders;
        public bool[] SurfaceColliderIsLimb => _surfaceColliderIsLimb;
        public int SurfaceColliderCount { get; private set; }

        public SPCRJointDynamicsCollider[] Initialize(ChaControl chaControl, List<DynamicBoneCollider> sourceColliders, SPCRSkirtConfig config, bool forceOriginalColliders = false)
        {
            Dispose();

            _containerGo = new GameObject("SPCR_ColliderProxies");
            _containerGo.hideFlags = HideFlags.DontSave;
            _containerGo.transform.position = Vector3.zero;
            _containerGo.transform.rotation = Quaternion.identity;
            _containerGo.transform.localScale = Vector3.one;

            var proxies = new List<SPCRJointDynamicsCollider>();
            UsingBodyMeshMode = false;
            LastFitSummary = string.Empty;

            if (forceOriginalColliders)
            {
                LastFitSummary = "Original DynamicBoneColliders (upper-body/head attached group)";
            }
            else if (config != null && config.ColliderSource == ColliderSourceMode.BodyMesh && chaControl != null)
            {
                var specs = BodyMeshColliderFitter.FitFromBodyMesh(chaControl, config, out string summary);
                LastFitSummary = summary;
                if (specs != null && specs.Count > 0)
                {
                    UsingBodyMeshMode = true;
                    for (int i = 0; i < specs.Count; i++)
                    {
                        var spec = specs[i];
                        if (spec == null || spec.HostBone == null) continue;

                        var proxyGo = new GameObject(spec.Name);
                        proxyGo.transform.SetParent(_containerGo.transform, false);
                        proxyGo.transform.localScale = Vector3.one;

                        var spcrCol = proxyGo.AddComponent<SPCRJointDynamicsCollider>();
                        ComputeFittedGeometry(spec, config, out Vector3 center, out Quaternion rot, out float worldRadius, out float tailScale, out float worldHeight);
                        proxyGo.transform.SetPositionAndRotation(center, rot);
                        spcrCol._Radius = worldRadius;
                        spcrCol._RadiusTailScale = tailScale;
                        spcrCol._Height = worldHeight;
                        spcrCol._Friction = config.ColliderFriction;
                        spcrCol._IsInverseCollider = false;
                        spcrCol._SurfaceColliderForce = config.SurfaceColliderForce;
                        spcrCol._MonitorPoseSnap = spec.MonitorPoseSnap;

                        _entries.Add(new BridgedEntry
                        {
                            FittedSpec = spec,
                            Proxy = spcrCol,
                            IsOuterPusher = ContainsAny(spec.Name, "hand", "forearm", "arm"),
                            Region = spec.Region
                        });
                        proxies.Add(spcrCol);
                    }
                    EnsureSurfaceCapacity();
                    return proxies.ToArray();
                }

                SpcrSkirtPlugin.Log?.LogWarning($"{summary} Falling back to OriginalColliders.");
            }
            else
            {
                LastFitSummary = "Original DynamicBoneColliders";
            }

            if (sourceColliders == null)
            {
                EnsureSurfaceCapacity();
                return proxies.ToArray();
            }

            for (int i = 0; i < sourceColliders.Count; i++)
            {
                var dbc = sourceColliders[i];
                if (dbc == null) continue;
                if (ShouldExclude(dbc, config)) continue;

                var proxyGo = new GameObject("Proxy_" + dbc.gameObject.name);
                proxyGo.transform.SetParent(_containerGo.transform, false);
                proxyGo.transform.localScale = Vector3.one;

                var spcrCol = proxyGo.AddComponent<SPCRJointDynamicsCollider>();
                ComputeWorldGeometry(dbc, config, out Vector3 center, out Quaternion rot, out float worldRadius, out float worldHeight);
                proxyGo.transform.SetPositionAndRotation(center, rot);
                spcrCol._Radius = worldRadius;
                spcrCol._RadiusTailScale = 1.0f;
                spcrCol._Height = worldHeight;
                spcrCol._Friction = config.ColliderFriction;
                spcrCol._IsInverseCollider = dbc.m_Bound == DynamicBoneCollider.Bound.Inside;
                spcrCol._SurfaceColliderForce = config.SurfaceColliderForce;
                spcrCol._MonitorPoseSnap = IsThighOrHipCollider(dbc);

                _entries.Add(new BridgedEntry
                {
                    Source = dbc,
                    Proxy = spcrCol,
                    IsOuterPusher = ContainsAny(dbc.gameObject.name, "hand", "forearm", "arm"),
                    Region = ClassifyRegion(dbc)
                });
                proxies.Add(spcrCol);
            }

            EnsureSurfaceCapacity();
            return proxies.ToArray();
        }

        public bool IsBridgedSource(DynamicBoneCollider dbc)
        {
            if (dbc == null) return false;
            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].Source == dbc) return true;
            }
            return false;
        }

        public void SyncEveryFrame(SPCRJointDynamicsController ctrl, SPCRSkirtConfig config)
        {
            if (ctrl == null || config == null) return;

            EnsureSurfaceCapacity();
            float collisionScale = ctrl.CurrentCollisionScale;
            int surfaceCount = 0;

            for (int i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                var proxy = entry.Proxy;
                if (proxy == null) continue;

                Vector3 center;
                Quaternion rot;
                float worldRadius;
                float tailScale;
                float worldHeight;
                bool isInverse = false;
                bool isFloor;
                bool colliderEnabled;
                bool layer1Enabled;

                if (entry.FittedSpec != null)
                {
                    var spec = entry.FittedSpec;
                    if (spec.HostBone == null)
                    {
                        proxy.enabled = false;
                        ctrl.UpdateColliderRuntimeParams(i, 0.001f, 0f, config.ColliderFriction, false, config.SurfaceColliderForce, false, 1.0f);
                        continue;
                    }

                    ComputeFittedGeometry(spec, config, out center, out rot, out worldRadius, out tailScale, out worldHeight);
                    proxy.transform.SetPositionAndRotation(center, rot);
                    proxy._Radius = worldRadius;
                    proxy._RadiusTailScale = tailScale;
                    proxy._Height = worldHeight;
                    proxy._Friction = config.ColliderFriction;
                    proxy._IsInverseCollider = false;
                    proxy._SurfaceColliderForce = config.SurfaceColliderForce;
                    colliderEnabled = spec.HostBone.gameObject.activeInHierarchy;
                    layer1Enabled = colliderEnabled && !(config.EnableSurfaceDeform && entry.IsOuterPusher);
                    proxy.enabled = layer1Enabled;

                    ctrl.UpdateColliderRuntimeParams(
                        i,
                        worldRadius,
                        worldHeight,
                        config.ColliderFriction,
                        false,
                        config.SurfaceColliderForce,
                        layer1Enabled,
                        tailScale);

                    isFloor = spec.Region == ColliderRegion.Floor || worldRadius >= 20f;
                }
                else
                {
                    var dbc = entry.Source;
                    if (dbc == null)
                    {
                        proxy.enabled = false;
                        ctrl.UpdateColliderRuntimeParams(i, 0.001f, 0f, config.ColliderFriction, false, config.SurfaceColliderForce, false, 1.0f);
                        continue;
                    }

                    ComputeWorldGeometry(dbc, config, out center, out rot, out worldRadius, out worldHeight);
                    tailScale = 1.0f;
                    proxy.transform.SetPositionAndRotation(center, rot);
                    proxy._Radius = worldRadius;
                    proxy._RadiusTailScale = 1.0f;
                    proxy._Height = worldHeight;
                    proxy._Friction = config.ColliderFriction;
                    isInverse = dbc.m_Bound == DynamicBoneCollider.Bound.Inside;
                    proxy._IsInverseCollider = isInverse;
                    proxy._SurfaceColliderForce = config.SurfaceColliderForce;
                    colliderEnabled = dbc.isActiveAndEnabled;
                    layer1Enabled = colliderEnabled && !(config.EnableSurfaceDeform && entry.IsOuterPusher);
                    proxy.enabled = layer1Enabled;

                    ctrl.UpdateColliderRuntimeParams(
                        i,
                        worldRadius,
                        worldHeight,
                        config.ColliderFriction,
                        isInverse,
                        config.SurfaceColliderForce,
                        layer1Enabled,
                        1.0f);

                    isFloor = IsFloorCollider(dbc) || worldRadius >= 20f;
                }

                if (!colliderEnabled || isInverse || isFloor) continue;

                WriteSurfaceCollider(entry, center, rot, worldRadius, tailScale, worldHeight, collisionScale, ref surfaceCount);
            }

            SurfaceColliderCount = surfaceCount;
        }

        private void EnsureSurfaceCapacity()
        {
            if (_surfaceColliders.Length != _entries.Count)
            {
                _surfaceColliders = new SurfaceColliderInfo[_entries.Count];
                _surfaceColliderIsLimb = new bool[_entries.Count];
            }
        }

        private void WriteSurfaceCollider(
            BridgedEntry entry,
            Vector3 center,
            Quaternion rotation,
            float worldRadius,
            float tailScale,
            float worldHeight,
            float collisionScale,
            ref int writeIndex)
        {
            if (writeIndex >= _surfaceColliders.Length) return;

            Vector3 up = rotation * Vector3.up;
            Vector3 halfAxis = up * (worldHeight * 0.5f);
            Vector3 head = center - halfAxis;
            Vector3 tail = center + halfAxis;

            float effHead = Mathf.Max(0.0001f, worldRadius * collisionScale);
            float effTail = Mathf.Max(0.0001f, effHead * tailScale);

            Vector3 headExtent = new Vector3(effHead, effHead, effHead);
            Vector3 tailExtent = new Vector3(effTail, effTail, effTail);

            var info = new SurfaceColliderInfo
            {
                Head = head,
                Tail = tail,
                AxisDir = tail - head,
                RadiusHead = effHead,
                RadiusTail = effTail,
                AabbMin = Vector3.Min(head - headExtent, tail - tailExtent),
                AabbMax = Vector3.Max(head + headExtent, tail + tailExtent),
                IsOuterPusher = entry.IsOuterPusher
            };
            info.LengthSq = info.AxisDir.sqrMagnitude;

            _surfaceColliders[writeIndex] = info;
            _surfaceColliderIsLimb[writeIndex] =
                entry.IsOuterPusher || entry.Region == ColliderRegion.Thigh;
            writeIndex++;
        }

        public bool RefitBodyMeshInPlace(ChaControl chaControl, SPCRSkirtConfig config)
        {
            if (!UsingBodyMeshMode || chaControl == null || config == null || _entries.Count == 0)
                return false;

            var specs = BodyMeshColliderFitter.FitFromBodyMesh(chaControl, config, out string summary);
            if (specs == null || specs.Count == 0) return false;

            LastFitSummary = summary;
            int updated = 0;
            for (int i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                if (entry.FittedSpec == null) continue;
                for (int s = 0; s < specs.Count; s++)
                {
                    var spec = specs[s];
                    if (spec != null && string.Equals(spec.Name, entry.FittedSpec.Name, StringComparison.Ordinal))
                    {
                        entry.FittedSpec = spec;
                        updated++;
                        break;
                    }
                }
            }

            return updated > 0;
        }

        public static void ComputeFittedGeometry(
            BodyMeshColliderFitter.FittedColliderSpec spec,
            SPCRSkirtConfig config,
            out Vector3 center,
            out Quaternion rotation,
            out float worldRadius,
            out float tailScale,
            out float worldHeight)
        {
            Transform host = spec.HostBone;
            if (spec.Region == ColliderRegion.Floor)
            {
                center = host.position + host.rotation * spec.LocalCenter;
                rotation = host.rotation * spec.LocalRotation;
                worldRadius = 100f;
                tailScale = 1f;
                worldHeight = 0f;
                return;
            }

            float scaleRatio = BodyMeshColliderFitter.MeanAbsScale(host.lossyScale) / Mathf.Max(0.001f, spec.FitHostScale);
            center = host.position + host.rotation * (spec.LocalCenter * scaleRatio);
            rotation = host.rotation * spec.LocalRotation;
            float globalLenScale = config != null ? config.ColliderLengthScale : 1f;
            float regLenScale = GetRegionLengthScale(spec.Region, config);
            worldHeight = spec.BaseHeight * scaleRatio * Mathf.Max(0f, globalLenScale * regLenScale);

            GetRegionScaleOffset(spec.Region, config, out float regScale, out float regOffset);
            float globalScale = config != null ? config.ColliderRadiusScale : 1f;
            float globalOffset = config != null ? config.ColliderRadiusOffset : 0f;

            float effHeadR = Mathf.Max(0.0001f, spec.BaseRadius * scaleRatio * globalScale * regScale + globalOffset + regOffset);
            float effTailR = Mathf.Max(0.0001f, spec.BaseTailRadius * scaleRatio * globalScale * regScale + globalOffset + regOffset);

            worldRadius = effHeadR;
            tailScale = (worldHeight > 1e-5f) ? Mathf.Clamp(effTailR / effHeadR, 0.2f, 3.0f) : 1.0f;
        }

        private static void GetRegionScaleOffset(ColliderRegion region, SPCRSkirtConfig config, out float regScale, out float regOffset)
        {
            regScale = 1.0f;
            regOffset = 0.0f;
            if (config == null) return;

            switch (region)
            {
                case ColliderRegion.Thigh:
                    regScale = config.ThighColliderRadiusScale;
                    regOffset = config.ThighColliderRadiusOffset;
                    break;
                case ColliderRegion.Butt:
                    regScale = config.ButtColliderRadiusScale;
                    regOffset = config.ButtColliderRadiusOffset;
                    break;
                case ColliderRegion.Waist:
                    regScale = config.WaistColliderRadiusScale;
                    regOffset = config.WaistColliderRadiusOffset;
                    break;
            }
        }

        public void AppendDiagnostics(StringBuilder sb, SPCRSkirtConfig config)
        {
            if (sb == null) return;
            sb.AppendLine($"    ColliderBridge: Mode={(UsingBodyMeshMode ? "BodyMesh" : "OriginalColliders")} Count={_entries.Count} Summary=\"{LastFitSummary}\"");
            for (int i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                if (entry.FittedSpec != null)
                {
                    var spec = entry.FittedSpec;
                    if (spec.HostBone == null) continue;
                    ComputeFittedGeometry(spec, config, out _, out _, out float wr, out float ts, out float wh);
                    sb.AppendLine($"      * '{spec.Name}' [{spec.Region}] host={spec.HostBone.name} verts={spec.SampledVertexCount} baseR={spec.BaseRadius:F4} baseTailR={spec.BaseTailRadius:F4} -> worldR={wr:F4} tailScale={ts:F3} worldH={wh:F4}");
                }
                else if (entry.Source != null)
                {
                    var dbc = entry.Source;
                    ComputeWorldGeometry(dbc, config, out _, out _, out float wr, out float wh);
                    sb.AppendLine($"      * '{dbc.gameObject.name}' [{ClassifyRegion(dbc)}] enabled={dbc.isActiveAndEnabled} -> worldR={wr:F4} worldH={wh:F4}");
                }
            }
        }

        private static float GetRegionLengthScale(ColliderRegion region, SPCRSkirtConfig config)
        {
            if (config == null) return 1.0f;
            switch (region)
            {
                case ColliderRegion.Thigh: return config.ThighColliderLengthScale;
                case ColliderRegion.Waist: return config.WaistColliderLengthScale;
                default: return 1.0f;
            }
        }

        public static void ComputeWorldGeometry(
            DynamicBoneCollider dbc,
            SPCRSkirtConfig config,
            out Vector3 center,
            out Quaternion rotation,
            out float worldRadius,
            out float worldHeight)
        {
            Transform tr = dbc.transform;
            float scaleZ = Mathf.Abs(tr.lossyScale.z);
            ColliderRegion region = ClassifyRegion(dbc);
            if (region == ColliderRegion.Floor)
            {
                worldRadius = Mathf.Max(0.0001f, dbc.m_Radius * scaleZ);
            }
            else
            {
                float regScale = 1.0f;
                float regOffset = 0.0f;
                switch (region)
                {
                    case ColliderRegion.Thigh:
                        regScale = config.ThighColliderRadiusScale;
                        regOffset = config.ThighColliderRadiusOffset;
                        break;
                    case ColliderRegion.Butt:
                        regScale = config.ButtColliderRadiusScale;
                        regOffset = config.ButtColliderRadiusOffset;
                        break;
                    case ColliderRegion.Waist:
                        regScale = config.WaistColliderRadiusScale;
                        regOffset = config.WaistColliderRadiusOffset;
                        break;
                }
                worldRadius = Mathf.Max(0.0001f, dbc.m_Radius * scaleZ * config.ColliderRadiusScale * regScale + config.ColliderRadiusOffset + regOffset);
            }

            // Exact KKS DynamicBoneCollider.Collide formula: half-length = (m_Height - m_Radius) * 0.5f
            float halfLocal = (dbc.m_Height - dbc.m_Radius) * 0.5f;
            if (halfLocal <= 0f)
            {
                center = tr.TransformPoint(dbc.m_Center);
                rotation = tr.rotation;
                worldHeight = 0f;
                return;
            }

            Vector3 axis;
            Quaternion baseRot;
            switch (dbc.m_Direction)
            {
                case DynamicBoneCollider.Direction.X:
                    axis = Vector3.right;
                    baseRot = tr.rotation * Quaternion.Euler(0f, 0f, -90f);
                    break;
                case DynamicBoneCollider.Direction.Y:
                    axis = Vector3.up;
                    baseRot = tr.rotation;
                    break;
                default:
                    axis = Vector3.forward;
                    baseRot = tr.rotation * Quaternion.Euler(90f, 0f, 0f);
                    break;
            }

            Vector3 p0 = tr.TransformPoint(dbc.m_Center - axis * halfLocal);
            Vector3 p1 = tr.TransformPoint(dbc.m_Center + axis * halfLocal);
            Vector3 dir = p1 - p0;
            worldHeight = dir.magnitude;
            if (region != ColliderRegion.Floor && worldHeight > 0f && config != null)
            {
                worldHeight *= Mathf.Max(0f, config.ColliderLengthScale * GetRegionLengthScale(region, config));
            }
            center = (p0 + p1) * 0.5f;
            if (worldHeight > 1e-5f)
            {
                Vector3 baseUp = baseRot * Vector3.up;
                Vector3 alignedDir = (Vector3.Dot(baseUp, dir) < 0f ? -dir : dir) / worldHeight;
                rotation = Quaternion.FromToRotation(baseUp, alignedDir) * baseRot;
            }
            else
            {
                rotation = baseRot;
            }
        }

        public static ColliderRegion ClassifyRegion(DynamicBoneCollider dbc)
        {
            if (dbc == null) return ColliderRegion.Other;
            return ClassifyRegion(dbc.gameObject.name, dbc.m_Radius);
        }

        public static ColliderRegion ClassifyRegion(string goName, float rawRadius)
        {
            if (rawRadius >= 50f) return ColliderRegion.Floor;
            if (string.IsNullOrEmpty(goName)) return ColliderRegion.Other;
            if (goName.IndexOf("cf_j_root", StringComparison.OrdinalIgnoreCase) >= 0 ||
                goName.IndexOf("Floor", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return ColliderRegion.Floor;
            }
            if (ContainsAny(goName, "thigh", "leg", "knee", "calf")) return ColliderRegion.Thigh;
            if (ContainsAny(goName, "siri", "hip", "butt")) return ColliderRegion.Butt;
            if (ContainsAny(goName, "waist", "berry", "spine", "dan", "pelvis")) return ColliderRegion.Waist;
            return ColliderRegion.Other;
        }

        public static bool IsFloorCollider(DynamicBoneCollider dbc)
        {
            if (dbc == null) return false;
            string goName = dbc.gameObject.name;
            return dbc.m_Radius >= 50f ||
                   goName.IndexOf("cf_j_root", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   goName.IndexOf("Floor", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool IsThighOrHipCollider(DynamicBoneCollider dbc)
        {
            if (dbc == null || IsFloorCollider(dbc)) return false;
            return ContainsAny(dbc.gameObject.name, "thigh", "hip", "leg", "knee", "calf");
        }

        private static bool ShouldExclude(DynamicBoneCollider dbc, SPCRSkirtConfig config)
        {
            string goName = dbc.gameObject.name;
            bool isFloor = IsFloorCollider(dbc);
            if (!config.IncludeFloorCollider && isFloor)
            {
                return true;
            }

            if (config.ExcludedColliderNames != null)
            {
                for (int i = 0; i < config.ExcludedColliderNames.Count; i++)
                {
                    string ex = config.ExcludedColliderNames[i];
                    if (!string.IsNullOrEmpty(ex) && goName.IndexOf(ex, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return true;
                    }
                }
            }

            if (config.LowerBodyCollidersOnly)
            {
                if (isFloor) return false;

                if (ContainsAny(goName, "thigh", "siri", "hip", "waist01", "leg", "calf", "knee", "dan"))
                {
                    return false;
                }
                if (config.IncludeWaistUpperColliders && ContainsAny(goName, "berry", "waist02", "waist_l", "waist_r"))
                {
                    return false;
                }
                if (config.IncludeHandArmColliders && ContainsAny(goName, "hand", "forearm", "arm"))
                {
                    return false;
                }
                return true;
            }

            return false;
        }

        private static bool ContainsAny(string text, params string[] keywords)
        {
            for (int i = 0; i < keywords.Length; i++)
            {
                if (text.IndexOf(keywords[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        public void Dispose()
        {
            _entries.Clear();
            SurfaceColliderCount = 0;
            _surfaceColliders = new SurfaceColliderInfo[0];
            _surfaceColliderIsLimb = new bool[0];
            if (_containerGo != null)
            {
                UnityEngine.Object.DestroyImmediate(_containerGo);
                _containerGo = null;
            }
        }
    }
}
