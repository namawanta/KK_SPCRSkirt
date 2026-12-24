using System;
using System.Collections.Generic;
using SPCRSkirt.Collider;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
using KKAPI.Studio;
using SPCR;
using UnityEngine;

namespace SPCRSkirt.UI
{
    public class DebugDrawer : MonoBehaviour
    {
        private Material _lineMat;

        public SpcrSkirtCharaController TargetController { get; set; }
        public bool SelectedSlotOnly { get; set; }
        public string SelectedGroupId { get; set; }
        public string SelectedSlotKey { get; set; }
        public bool DrawSelectedSlotGizmo { get; set; }

        internal static Camera ResolveTargetCamera()
        {
            if (StudioAPI.InsideStudio && Studio.Studio.IsInstance())
            {
                var camCtrl = Studio.Studio.Instance.cameraCtrl;
                if (camCtrl != null)
                {
                    Camera studioMain = camCtrl.mainCmaera != null
                        ? camCtrl.mainCmaera
                        : camCtrl.GetComponent<Camera>();
                    if (studioMain != null && studioMain.isActiveAndEnabled)
                    {
                        return studioMain;
                    }
                }
            }

            Camera main = Camera.main;
            return (main != null && main.isActiveAndEnabled) ? main : null;
        }

        private void EnsureMaterial()
        {
            if (_lineMat != null) return;
            var shader = Shader.Find("Hidden/Internal-Colored");
            if (shader != null)
            {
                _lineMat = new Material(shader)
                {
                    hideFlags = HideFlags.HideAndDontSave
                };
                _lineMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                _lineMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                _lineMat.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
                _lineMat.SetInt("_ZWrite", 0);
                _lineMat.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
            }
        }

        private void OnRenderObject()
        {
            bool showDebugLines = SpcrSkirtPlugin.ShowDebugLines != null && SpcrSkirtPlugin.ShowDebugLines.Value;
            bool showGizmo = DrawSelectedSlotGizmo && !string.IsNullOrEmpty(SelectedSlotKey);
            if (!showDebugLines && !showGizmo) return;
            if (TargetController == null) return;

            bool drawPhysicsDebug = showDebugLines && TargetController.Config != null && TargetController.Config.Enabled;
            if (!drawPhysicsDebug && !showGizmo) return;

            Camera current = Camera.current;
            Camera target = ResolveTargetCamera();
            if (current == null || target == null || current != target) return;

            EnsureMaterial();
            if (_lineMat == null) return;

            if (!_lineMat.SetPass(0)) return;
            GL.PushMatrix();
            try
            {
                GL.MultMatrix(Matrix4x4.identity);
                GL.Begin(GL.LINES);
                try
                {
                    if (drawPhysicsDebug)
                    {
                        var instances = TargetController.ActiveInstances;
                        var disabledParts = TargetController.Config.Colliders != null
                            ? TargetController.Config.Colliders.DisabledParts
                            : BodyColliderPartMask.None;
                        bool drewColliders = false;
                        for (int i = 0; i < instances.Count; i++)
                        {
                            var inst = instances[i];
                            var ctrl = inst.Controller;
                            if (ctrl == null || !ctrl.enabled) continue;

                            bool drawThisConstraints;
                            if (!SelectedSlotOnly)
                            {
                                drawThisConstraints = true;
                            }
                            else if (!string.IsNullOrEmpty(SelectedGroupId))
                            {
                                drawThisConstraints = string.Equals(inst.PhysicsGroupId, SelectedGroupId, StringComparison.Ordinal);
                            }
                            else
                            {
                                drawThisConstraints = string.IsNullOrEmpty(SelectedSlotKey) || inst.ContainsSlotKey(SelectedSlotKey);
                            }

                            if (drawThisConstraints)
                            {
                                if (ctrl._IsComputeStructuralVertical)
                                {
                                    DrawConstraints(ctrl.ConstraintsStructuralVertical, new Color(1f, 0.25f, 0.25f, 0.9f));
                                }
                                if (ctrl._IsComputeStructuralHorizontal)
                                {
                                    DrawConstraints(ctrl.ConstraintsStructuralHorizontal, new Color(0.25f, 1f, 0.25f, 0.9f));
                                }
                                if (ctrl._IsComputeShear)
                                {
                                    DrawConstraints(ctrl.ConstraintsShear, new Color(0.3f, 0.6f, 1f, 0.6f));
                                }
                                if (!ctrl._IsPaused)
                                {
                                    for (int slot = 0; slot < SPCRSkirtConfig.MaxGrabSlots; slot++)
                                    {
                                        if (!ctrl.TryGetGrabPinDebugInfo(slot, out Vector3 raw, out Vector3 resolved, out bool valid) ||
                                            !valid || !((raw - resolved).sqrMagnitude > 0.000025f)) continue;

                                        const float crossRadius = 0.005f;
                                        GL.Color(new Color(1f, 0.5f, 0f, 1f));
                                        GL.Vertex(raw - Vector3.right * crossRadius); GL.Vertex(raw + Vector3.right * crossRadius);
                                        GL.Vertex(raw - Vector3.up * crossRadius); GL.Vertex(raw + Vector3.up * crossRadius);
                                        GL.Vertex(raw - Vector3.forward * crossRadius); GL.Vertex(raw + Vector3.forward * crossRadius);
                                        GL.Vertex(resolved); GL.Vertex(raw);
                                    }
                                }
                            }

                            if (!drewColliders && ctrl._ColliderTbl != null)
                            {
                                drewColliders = true;
                                float colScale = ctrl.CurrentCollisionScale;
                                var pool = TargetController.ColliderPool;
                                // Selected Slot Only 時は選択中グループ（SelectedGroupId 優先）の有効部位のみを描画する。
                                bool hasResolvedGroup = false;
                                BodyColliderPartMask selectedMask = SelectedSlotOnly
                                    ? ResolveSelectedGroupMask(instances, out hasResolvedGroup)
                                    : BodyColliderPartMask.None;
                                bool filterByMask = SelectedSlotOnly && hasResolvedGroup;
                                for (int c = 0; c < ctrl._ColliderTbl.Length; c++)
                                {
                                    var col = ctrl._ColliderTbl[c];
                                    if (col == null || !col.isActiveAndEnabled) continue;
                                    if (col._Radius > 20f) continue; // skip huge floor sphere
                                    // プールが保持する固定インデックス順の部位を権威として使う。
                                    BodyColliderPartMask part = pool != null && c < pool.EntryCount
                                        ? pool.Entries[c].Part
                                        : BodyColliderPartMask.None;
                                    if ((part & disabledParts) != 0) continue;
                                    if (filterByMask && (part & selectedMask) == 0) continue;
                                    DrawCollider(col, colScale, GetColliderWireColor(col, part));
                                }
                            }
                        }
                    }

                    if (showGizmo)
                    {
                        DrawSelectedSlotAxisGizmo();
                    }
                }
                finally
                {
                    GL.End();
                }
            }
            finally
            {
                GL.PopMatrix();
            }
        }

        private void DrawSelectedSlotAxisGizmo()
        {
            var slots = TargetController.DetectedSkirtSlots;
            if (slots == null || slots.Count == 0) return;

            SkirtSlotInfo slot = null;
            for (int i = 0; i < slots.Count; i++)
            {
                var candidate = slots[i];
                if (candidate != null && string.Equals(candidate.SlotKey, SelectedSlotKey, StringComparison.Ordinal))
                {
                    slot = candidate;
                    break;
                }
            }
            if (slot == null) return;

            if (!TryResolveSlotGizmoPose(slot, out Vector3 origin, out Quaternion rot)) return;

            const float axisLen = 0.06f;
            const float headLen = 0.014f;
            const float headHalfW = 0.0055f;
            const float markerR = 0.007f;

            Vector3 right = rot * Vector3.right;
            Vector3 up = rot * Vector3.up;
            Vector3 forward = rot * Vector3.forward;

            // Origin white diamond/octahedron marker
            GL.Color(Color.white);
            Vector3 px = origin + right * markerR;
            Vector3 nx = origin - right * markerR;
            Vector3 py = origin + up * markerR;
            Vector3 ny = origin - up * markerR;
            Vector3 pz = origin + forward * markerR;
            Vector3 nz = origin - forward * markerR;
            GL.Vertex(px); GL.Vertex(py);
            GL.Vertex(py); GL.Vertex(nx);
            GL.Vertex(nx); GL.Vertex(ny);
            GL.Vertex(ny); GL.Vertex(px);
            GL.Vertex(pz); GL.Vertex(py);
            GL.Vertex(py); GL.Vertex(nz);
            GL.Vertex(nz); GL.Vertex(ny);
            GL.Vertex(ny); GL.Vertex(pz);
            GL.Vertex(px); GL.Vertex(pz);
            GL.Vertex(pz); GL.Vertex(nx);
            GL.Vertex(nx); GL.Vertex(nz);
            GL.Vertex(nz); GL.Vertex(px);

            // X axis (Red)
            DrawGizmoAxis(origin, right, up, axisLen, headLen, headHalfW, new Color(1f, 0.2f, 0.2f, 1f));
            // Y axis (Green)
            DrawGizmoAxis(origin, up, right, axisLen, headLen, headHalfW, new Color(0.2f, 1f, 0.2f, 1f));
            // Z axis (Blue)
            DrawGizmoAxis(origin, forward, right, axisLen, headLen, headHalfW, new Color(0.3f, 0.6f, 1f, 1f));
        }

        private static bool TryResolveSlotGizmoPose(SkirtSlotInfo slot, out Vector3 origin, out Quaternion rot)
        {
            origin = Vector3.zero;
            rot = Quaternion.identity;

            // 1. Average position of valid ChainRoots (rotation from first valid ChainRoot or SlotRoot)
            var chainRoots = slot.ChainRoots;
            if (chainRoots != null && chainRoots.Count > 0)
            {
                Vector3 sum = Vector3.zero;
                int count = 0;
                Transform firstValid = null;
                for (int i = 0; i < chainRoots.Count; i++)
                {
                    var tr = chainRoots[i];
                    if (tr == null) continue;
                    sum += tr.position;
                    if (firstValid == null) firstValid = tr;
                    count++;
                }
                if (count > 0)
                {
                    origin = sum / count;
                    rot = firstValid != null
                        ? firstValid.rotation
                        : (slot.SlotRoot != null ? slot.SlotRoot.transform.rotation : Quaternion.identity);
                    return true;
                }
            }

            // 2. Fallback: average position of valid ReferencedSkirtBones (struct enumerator, zero GC)
            var refBones = slot.ReferencedSkirtBones;
            if (refBones != null && refBones.Count > 0)
            {
                Vector3 sum = Vector3.zero;
                int count = 0;
                Transform firstValid = null;
                foreach (var tr in refBones)
                {
                    if (tr == null) continue;
                    sum += tr.position;
                    if (firstValid == null) firstValid = tr;
                    count++;
                }
                if (count > 0)
                {
                    origin = sum / count;
                    rot = firstValid != null
                        ? firstValid.rotation
                        : (slot.SlotRoot != null ? slot.SlotRoot.transform.rotation : Quaternion.identity);
                    return true;
                }
            }

            // 3. Fallback: SlotRoot transform
            if (slot.SlotRoot != null)
            {
                var tr = slot.SlotRoot.transform;
                origin = tr.position;
                rot = tr.rotation;
                return true;
            }

            return false;
        }

        private static void DrawGizmoAxis(
            Vector3 origin,
            Vector3 dir,
            Vector3 side,
            float axisLen,
            float headLen,
            float headHalfW,
            Color color)
        {
            GL.Color(color);
            Vector3 tip = origin + dir * axisLen;
            Vector3 headBase = origin + dir * (axisLen - headLen);
            Vector3 wing = side * headHalfW;

            GL.Vertex(origin);
            GL.Vertex(tip);
            GL.Vertex(tip);
            GL.Vertex(headBase + wing);
            GL.Vertex(tip);
            GL.Vertex(headBase - wing);
        }

        /// <summary>
        /// 選択中グループ（<see cref="SelectedGroupId"/> 優先、空なら <see cref="SelectedSlotKey"/> へフォールバック）の
        /// ColliderMask を返す。対象グループが見つかった場合は <paramref name="hasResolvedGroup"/> が true になる
        /// （マスクが <see cref="BodyColliderPartMask.None"/> の場合もそのまま反映して非描画とする）。
        /// </summary>
        private BodyColliderPartMask ResolveSelectedGroupMask(IList<SkirtSpcrInstance> instances, out bool hasResolvedGroup)
        {
            hasResolvedGroup = false;
            if (TargetController == null) return BodyColliderPartMask.None;
            var config = TargetController.Config;
            if (config == null) return BodyColliderPartMask.None;

            if (!string.IsNullOrEmpty(SelectedGroupId))
            {
                var grp = config.FindGroup(SelectedGroupId);
                if (grp != null)
                {
                    hasResolvedGroup = true;
                    return grp.ColliderMask;
                }
            }

            if (instances == null) return BodyColliderPartMask.None;
            string selectedKey = SelectedSlotKey ?? string.Empty;
            for (int i = 0; i < instances.Count; i++)
            {
                var inst = instances[i];
                if (inst == null) continue;
                if (!string.IsNullOrEmpty(selectedKey) && !inst.ContainsSlotKey(selectedKey)) continue;
                var group = config.FindGroup(inst.PhysicsGroupId);
                if (group != null)
                {
                    hasResolvedGroup = true;
                    return group.ColliderMask;
                }
            }
            return BodyColliderPartMask.None;
        }

        /// <summary>
        /// 部位別ワイヤー色。共有プールでは <c>Entry.Part</c> が権威。
        /// 新部位（Head / Neck / Chest / Bust / Shoulder / UpperArm / Forearm / Hand）も色分けする。
        /// </summary>
        private static Color GetColliderWireColor(SPCRJointDynamicsCollider col, BodyColliderPartMask part)
        {
            BodyColliderPartMask mask = part != BodyColliderPartMask.None
                ? part
                : ColliderBridge.ClassifyPart(col.gameObject.name, col._Radius);

            return ColliderWireColors.GetPartColor(mask, col._IsInverseCollider);
        }

        private static void DrawConstraints(SPCRJointDynamicsController.SPCRJointDynamicsConstraint[] constraints, Color color)
        {
            if (constraints == null) return;
            GL.Color(color);
            for (int i = 0; i < constraints.Length; i++)
            {
                var c = constraints[i];
                if (c._PointA == null || c._PointB == null) continue;
                GL.Vertex(c._PointA.transform.position);
                GL.Vertex(c._PointB.transform.position);
            }
        }

        private static void DrawCollider(SPCRJointDynamicsCollider col, float collisionScale, Color color)
        {
            GL.Color(color);
            Vector3 pos = col.transform.position;
            Quaternion rot = col.transform.rotation;
            float rHead = col._Radius * collisionScale;
            float rTail = rHead * col._RadiusTailScale;
            float h = col._Height;

            if (h <= 0.001f)
            {
                DrawCircle(pos, rot, rHead, 12);
                DrawCircle(pos, rot * Quaternion.Euler(90f, 0f, 0f), rHead, 12);
                DrawCircle(pos, rot * Quaternion.Euler(0f, 0f, 90f), rHead, 12);
            }
            else
            {
                Vector3 halfUp = rot * (Vector3.up * (h * 0.5f));
                Vector3 bottom = pos - halfUp;
                Vector3 top = pos + halfUp;

                DrawCircle(bottom, rot, rHead, 12);
                DrawCircle(top, rot, rTail, 12);

                DrawHalfCircle(top, rot * Quaternion.Euler(0f, 0f, 90f), rTail, 8);
                DrawHalfCircle(top, rot * Quaternion.Euler(0f, 90f, 0f) * Quaternion.Euler(0f, 0f, 90f), rTail, 8);
                DrawHalfCircle(bottom, rot * Quaternion.Euler(0f, 0f, -90f), rHead, 8);
                DrawHalfCircle(bottom, rot * Quaternion.Euler(0f, 90f, 0f) * Quaternion.Euler(0f, 0f, -90f), rHead, 8);

                Vector3 rxH = rot * (Vector3.right * rHead);
                Vector3 rxT = rot * (Vector3.right * rTail);
                Vector3 rzH = rot * (Vector3.forward * rHead);
                Vector3 rzT = rot * (Vector3.forward * rTail);
                GL.Vertex(top + rxT); GL.Vertex(bottom + rxH);
                GL.Vertex(top - rxT); GL.Vertex(bottom - rxH);
                GL.Vertex(top + rzT); GL.Vertex(bottom + rzH);
                GL.Vertex(top - rzT); GL.Vertex(bottom - rzH);
            }
        }

        private static void DrawHalfCircle(Vector3 center, Quaternion rot, float radius, int segments)
        {
            float step = Mathf.PI / segments;
            Vector3 prev = center + rot * new Vector3(0f, 0f, radius);
            for (int i = 1; i <= segments; i++)
            {
                float a = step * i;
                Vector3 next = center + rot * new Vector3(Mathf.Sin(a) * radius, 0f, Mathf.Cos(a) * radius);
                GL.Vertex(prev);
                GL.Vertex(next);
                prev = next;
            }
        }

        private static void DrawCircle(Vector3 center, Quaternion rot, float radius, int segments)
        {
            float step = Mathf.PI * 2f / segments;
            Vector3 prev = center + rot * new Vector3(radius, 0f, 0f);
            for (int i = 1; i <= segments; i++)
            {
                float a = step * i;
                Vector3 next = center + rot * new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius);
                GL.Vertex(prev);
                GL.Vertex(next);
                prev = next;
            }
        }

        private void OnDestroy()
        {
            if (_lineMat != null)
            {
                Destroy(_lineMat);
                _lineMat = null;
            }
        }
    }
}
