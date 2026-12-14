using System.Collections.Generic;
using SPCRSkirt.Collider;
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
        public string SelectedSlotKey { get; set; }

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
            if (SpcrSkirtPlugin.ShowDebugLines == null || !SpcrSkirtPlugin.ShowDebugLines.Value) return;
            if (TargetController == null || !TargetController.Config.Enabled) return;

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
                    var instances = TargetController.ActiveInstances;
                    bool drewColliders = false;
                    for (int i = 0; i < instances.Count; i++)
                    {
                        var inst = instances[i];
                        var ctrl = inst.Controller;
                        if (ctrl == null || !ctrl.enabled) continue;

                        bool drawThisConstraints = !SelectedSlotOnly
                            || string.IsNullOrEmpty(SelectedSlotKey)
                            || inst.ContainsSlotKey(SelectedSlotKey);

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
                        }

                        if (!drewColliders && ctrl._ColliderTbl != null)
                        {
                            drewColliders = true;
                            float colScale = ctrl.CurrentCollisionScale;
                            var pool = TargetController.ColliderPool;
                            // Selected Slot Only 時は選択中グループの有効部位のみを描画する。
                            BodyColliderPartMask selectedMask = SelectedSlotOnly
                                ? ResolveSelectedGroupMask(instances)
                                : BodyColliderPartMask.None;
                            bool filterByMask = SelectedSlotOnly && selectedMask != BodyColliderPartMask.None;
                            for (int c = 0; c < ctrl._ColliderTbl.Length; c++)
                            {
                                var col = ctrl._ColliderTbl[c];
                                if (col == null || !col.isActiveAndEnabled) continue;
                                if (col._Radius > 20f) continue; // skip huge floor sphere
                                // プールが保持する固定インデックス順の部位を権威として使う。
                                BodyColliderPartMask part = pool != null && c < pool.EntryCount
                                    ? pool.Entries[c].Part
                                    : BodyColliderPartMask.None;
                                if (filterByMask && (part & selectedMask) == 0) continue;
                                DrawCollider(col, colScale, GetColliderWireColor(col, part));
                            }
                        }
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

        /// <summary>
        /// 選択中スロットが属するグループの ColliderMask を返す。
        /// 該当インスタンスが無い、またはグループ未設定なら <see cref="BodyColliderPartMask.None"/>。
        /// </summary>
        private BodyColliderPartMask ResolveSelectedGroupMask(IList<SkirtSpcrInstance> instances)
        {
            if (instances == null || TargetController == null) return BodyColliderPartMask.None;
            var config = TargetController.Config;
            if (config == null) return BodyColliderPartMask.None;

            string selectedKey = SelectedSlotKey ?? string.Empty;
            for (int i = 0; i < instances.Count; i++)
            {
                var inst = instances[i];
                if (inst == null) continue;
                if (!string.IsNullOrEmpty(selectedKey) && !inst.ContainsSlotKey(selectedKey)) continue;
                var group = config.FindGroup(inst.PhysicsGroupId);
                if (group != null) return group.ColliderMask;
            }
            return BodyColliderPartMask.None;
        }

        /// <summary>
        /// 部位別ワイヤー色。共有プールでは <c>Entry.Part</c> が権威。
        /// 新部位（Head / Neck / Chest / Bust / Shoulder / UpperArm / Forearm / Hand）も色分けする。
        /// </summary>
        private static Color GetColliderWireColor(SPCRJointDynamicsCollider col, BodyColliderPartMask part)
        {
            if (col._IsInverseCollider) return Color.magenta;

            BodyColliderPartMask mask = part != BodyColliderPartMask.None
                ? part
                : ColliderBridge.ClassifyPart(col.gameObject.name, col._Radius);

            if ((mask & BodyColliderPartMask.Head) != 0) return new Color(1f, 1f, 1f, 0.9f);
            if ((mask & BodyColliderPartMask.Neck) != 0) return new Color(1f, 0.55f, 0.75f, 0.9f);
            if ((mask & BodyColliderPartMask.Chest) != 0) return new Color(0.75f, 0.35f, 0.95f, 0.9f);
            if ((mask & (BodyColliderPartMask.BustL | BodyColliderPartMask.BustR)) != 0) return new Color(1f, 0.35f, 0.65f, 0.9f);
            if ((mask & (BodyColliderPartMask.ShoulderL | BodyColliderPartMask.ShoulderR)) != 0) return new Color(0.45f, 1f, 0.55f, 0.9f);
            if ((mask & (BodyColliderPartMask.UpperArmL | BodyColliderPartMask.UpperArmR)) != 0) return new Color(0.25f, 0.9f, 0.45f, 0.9f);
            if ((mask & (BodyColliderPartMask.ForearmL | BodyColliderPartMask.ForearmR)) != 0) return new Color(0.1f, 0.8f, 0.75f, 0.9f);
            if ((mask & (BodyColliderPartMask.HandL | BodyColliderPartMask.HandR)) != 0) return new Color(0.2f, 1f, 0.85f, 0.9f);

            switch (BodyMeshColliderFitter.GetCategory(mask))
            {
                case BodyMeshColliderFitter.ColliderCategory.Thigh: return Color.yellow;
                case BodyMeshColliderFitter.ColliderCategory.Butt: return new Color(1.0f, 0.45f, 0.1f, 0.95f);
                case BodyMeshColliderFitter.ColliderCategory.Waist: return Color.cyan;
                default: return new Color(0.8f, 0.8f, 0.8f, 0.8f);
            }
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
