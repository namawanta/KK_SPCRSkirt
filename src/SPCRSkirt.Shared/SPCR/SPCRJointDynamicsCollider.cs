/*
 * MIT License
 *  Copyright (c) 2018 SPARKCREATIVE
 *  
 *  Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:
 *  The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.
 *  THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
 *
 *  @author Hiromoto Noriyuki <hiromoto.noriyuki@spark-creative.co.jp>
 *          Piyush Nitnaware <nitnaware.piyush@spark-creative.co.jp>
*/

using UnityEngine;

namespace SPCR
{
    /// <summary>
    /// SPCR 物理用の球／カプセルコライダー。<see cref="Height"/> が正ならカプセル、それ以外は球として扱う。
    /// カプセルはローカル Y 軸方向に伸び、-Y 側の端が基準半径、+Y 側の端が <see cref="RadiusTailScale"/> 倍の半径になる。
    /// </summary>
    public class SPCRJointDynamicsCollider : MonoBehaviour
    {
        /// <summary>面衝突でカプセルが面に深く食い込んだときの、押し出し方向の強制方法。</summary>
        public enum ColliderForce
        {
            /// <summary>方向を強制しない。</summary>
            Off,
            /// <summary>カプセル軸の -Y 方向へ押し出す。</summary>
            Push,
            /// <summary>カプセル軸の +Y 方向へ押し出す。</summary>
            Pull
        }

        [SerializeField, HideInInspector]
        private string uniqueGUIID;
        /// <summary>コライダーを識別する GUID 文字列。未設定の場合は取得時に生成する。</summary>
        public string UniqueGUIID
        {
            get
            {
                if (string.IsNullOrEmpty(uniqueGUIID))
                    GenerateNewID();
                return uniqueGUIID;
            }
        }

        /// <summary>スケールを掛ける前の半径。</summary>
        public float _Radius = 0.05f;
        /// <summary>スケールを掛ける前の半径（<see cref="_Radius"/> の読み書き用）。</summary>
        public float RadiusRaw { get => _Radius; set => _Radius = value; }
        /// <summary>ワールドスケール 3 成分の平均を掛けた半径。</summary>
        public float Radius
        {
            get
            {
                var scale = transform.lossyScale;
                return _Radius * ((scale.x + scale.y + scale.z) / 3.0f);
            }
        }

        /// <summary>カプセルの +Y 側の端の半径倍率（-Y 側に対する比）。</summary>
        public float _RadiusTailScale = 1.0f;
        /// <summary>+Y 側の端の半径倍率（<see cref="_RadiusTailScale"/> の読み書き用）。</summary>
        public float RadiusTailScaleRaw { get => _RadiusTailScale; set => _RadiusTailScale = value; }
        /// <summary>+Y 側の端の半径倍率。</summary>
        public float RadiusTailScale
        {
            get
            {
                return _RadiusTailScale;
            }
        }

        /// <summary>スケールを反映する前の、カプセルの軸の長さ。</summary>
        public float _Height = 0.0f;
        /// <summary>スケールを反映する前の軸の長さ（<see cref="_Height"/> の読み書き用）。</summary>
        public float HeightRaw { get => _Height; set => _Height = value; }
        /// <summary>軸の長さに、ローカル Y スケールの絶対値から 1 を引いた値を加えた長さ。</summary>
        public float Height
        {
            get
            {
                return _Height + (Mathf.Abs(transform.localScale.y) - 1);
            }
        }

        /// <summary>接触時の摩擦係数。</summary>
        public float _Friction = 0.5f;
        /// <summary>摩擦係数（<see cref="_Friction"/> の読み書き用）。</summary>
        public float FrictionRaw { get => _Friction; set => _Friction = value; }
        /// <summary>接触時の摩擦係数。</summary>
        public float Friction
        {
            get
            {
                return _Friction;
            }
        }

        /// <summary>内外を反転したコライダーか（ポイントを内側に閉じ込める）。</summary>
        public bool _IsInverseCollider = false;

        /// <summary>面衝突時の押し出し方向の強制方法。</summary>
        public ColliderForce _SurfaceColliderForce = ColliderForce.Off;

        /// <summary>姿勢の急変（スナップ）を監視する対象に含めるか。シリアライズしない。</summary>
        [System.NonSerialized]
        public bool _MonitorPoseSnap = true;

        /// <summary><c>Awake</c> で保持した自身の Transform。</summary>
        public Transform RefTransform { get; private set; }

        /// <summary>カプセルか（<see cref="Height"/> が正）。偽なら球。</summary>
        public bool IsCapsule { get { return Height > 0.0f; } }

#if UNITY_EDITOR
        /// <summary>エディタ上でコライダーを Gizmo 表示するか。</summary>
        public bool _ShowColiiderGizmo = true;
#endif

        void Awake()
        {
            RefTransform = transform;
        }

        /// <summary>コンポーネントのリセット時に、GUID が未設定なら生成する。</summary>
        public void Reset()
        {
            if (string.IsNullOrEmpty(uniqueGUIID))
                GenerateNewID();
        }

        void GenerateNewID()
        {
            uniqueGUIID = System.Guid.NewGuid().ToString();
        }

        /// <summary>GUID を差し替える。空文字列や現在と同じ値は無視する。</summary>
        public void SetUniqueID(string guiiId)
        {
            if (uniqueGUIID.Equals(guiiId) || System.String.IsNullOrEmpty(guiiId))
                return;
            uniqueGUIID = guiiId;
        }

#if UNITY_EDITOR
        /// <summary>所属する Controller の表示設定に従ってコライダーを描画し、カプセルなら押し出しの強制方向も矢印で示す。</summary>
        void OnDrawGizmos()
        {
            if (!_ShowColiiderGizmo)
                return;

            var bRegistered = false;
            var RequireDrawGizmo = false;
            foreach (var ctrl in GetComponentsInParent<SPCRJointDynamicsController>())
            {
                foreach (var col in ctrl._ColliderTbl)
                {
                    if (this == col)
                    {
                        bRegistered = true;
                        if (ctrl._IsDebugDraw_Collider)
                        {
                            RequireDrawGizmo = true;
                        }
                    }
                }
            }

            if (!RequireDrawGizmo && bRegistered)
                return;

            if (bRegistered)
                if (UnityEditor.Selection.Contains(gameObject))
                    Gizmos.color = Color.green;
                else
                    Gizmos.color = new Color(0.6f, 0.6f, 0.8f);
            else
                Gizmos.color = Color.gray;

            ResetTransform();

            if (UnityEditor.Selection.Contains(gameObject))
                Gizmos.color = Color.green;
            else
                Gizmos.color = Color.gray;

            DrawColliderGizmo(IsCapsule, Height, Radius, RadiusTailScale, transform.position, transform.rotation);

            if (IsCapsule)
            {
                if (UnityEditor.Selection.Contains(gameObject))
                    Gizmos.color = Color.blue;
                else
                    Gizmos.color = Color.gray;

                switch (_SurfaceColliderForce)
                {
                case ColliderForce.Off:
                    break;
                case ColliderForce.Push:
                    DrawArrow(transform.position + transform.up * Height * 0.5f, -transform.up, Height);
                    break;
                case ColliderForce.Pull:
                    DrawArrow(transform.position - transform.up * Height * 0.5f, transform.up, Height);
                    break;
                }
            }
        }

        /// <summary>0 になったローカルスケール成分を 1 へ戻す。</summary>
        void ResetTransform()
        {
            if (transform.localScale.x == 0)
                transform.localScale = new Vector3(1, transform.localScale.y, transform.localScale.z);
            if (transform.localScale.y == 0)
                transform.localScale = new Vector3(transform.localScale.x, 1, transform.localScale.z);
            if (transform.localScale.z == 0)
                transform.localScale = new Vector3(transform.localScale.x, transform.localScale.y, 1);
        }

        /// <summary>現在の Gizmo 行列の XZ 平面に円弧を描く。</summary>
        static void DrawWireArc(float radius, float angle)
        {
            Vector3 from = Vector3.forward * radius;
            var step = Mathf.RoundToInt(angle / 15.0f);
            for (int i = 0; i <= angle; i += step)
            {
                var rad = (float)i * Mathf.Deg2Rad;
                var to = new Vector3(radius * Mathf.Sin(rad), 0, radius * Mathf.Cos(rad));
                Gizmos.DrawLine(from, to);
                from = to;
            }
        }

        /// <summary>指定した方向と長さの矢印を描く。</summary>
        static void DrawArrow(Vector3 pos, Vector3 direction, float height)
        {
            Gizmos.DrawLine(pos, pos + direction * height);
            float arrowHeight = 0.15f;
            float coneAngle = 20.0f;

            Vector3 up = Quaternion.LookRotation(direction) * Quaternion.Euler(180 + coneAngle, 0, 0) * new Vector3(0, 0, 1);
            Vector3 down = Quaternion.LookRotation(direction) * Quaternion.Euler(180 - coneAngle, 0, 0) * new Vector3(0, 0, 1);
            Vector3 right = Quaternion.LookRotation(direction) * Quaternion.Euler(0, 180 + coneAngle, 0) * new Vector3(0, 0, 1);
            Vector3 left = Quaternion.LookRotation(direction) * Quaternion.Euler(0, 180 - coneAngle, 0) * new Vector3(0, 0, 1);

            Vector3 arrowPos = pos + direction * height;
            up = arrowPos + up * arrowHeight;
            down = arrowPos + down * arrowHeight;
            right = arrowPos + right * arrowHeight;
            left = arrowPos + left * arrowHeight;


            Gizmos.DrawLine(arrowPos, up);
            Gizmos.DrawLine(arrowPos, down);
            Gizmos.DrawLine(arrowPos, right);
            Gizmos.DrawLine(arrowPos, left);

            Gizmos.DrawLine(up, right);
            Gizmos.DrawLine(right, down);
            Gizmos.DrawLine(down, left);
            Gizmos.DrawLine(left, up);

            arrowPos = arrowPos - direction * (arrowHeight - 0.01f);
            Gizmos.DrawLine(arrowPos, up);
            Gizmos.DrawLine(arrowPos, down);
            Gizmos.DrawLine(arrowPos, right);
            Gizmos.DrawLine(arrowPos, left);
        }

        /// <summary>球またはカプセルのワイヤーフレームを Gizmo で描く。</summary>
        public static void DrawColliderGizmo(bool IsCapsule, float Height, float Radius, float RadiusTailScale, Vector3 Pos, Quaternion Rot)
        {
            if (IsCapsule)
            {
                var halfLength = Height / 2.0f;
                var up = Vector3.up * halfLength;
                var down = Vector3.down * halfLength;
                var right_head = Vector3.right * Radius;
                var right_tail = Vector3.right * Radius * RadiusTailScale;
                var forward_head = Vector3.forward * Radius;
                var forward_tail = Vector3.forward * Radius * RadiusTailScale;
                var top = Pos + Rot * up;
                var bottom = Pos + Rot * down;
                var mOld = Gizmos.matrix;

                Gizmos.matrix = Matrix4x4.TRS(Pos, Rot, Vector3.one);
                Gizmos.DrawLine(right_head - up, right_tail + up);
                Gizmos.DrawLine(-right_head - up, -right_tail + up);
                Gizmos.DrawLine(forward_head - up, forward_tail + up);
                Gizmos.DrawLine(-forward_head - up, -forward_tail + up);

                Gizmos.matrix = Matrix4x4.TRS(top, Rot, Vector3.one);
                DrawWireArc(Radius * RadiusTailScale, 360);
                Gizmos.matrix = Matrix4x4.TRS(bottom, Rot, Vector3.one);
                DrawWireArc(Radius, 360);

                Gizmos.matrix = Matrix4x4.TRS(top, Rot * Quaternion.AngleAxis(90, Vector3.forward), Vector3.one);
                DrawWireArc(Radius * RadiusTailScale, 180);
                Gizmos.matrix = Matrix4x4.TRS(top, Rot * Quaternion.AngleAxis(90, Vector3.up) * Quaternion.AngleAxis(90, Vector3.forward), Vector3.one);
                DrawWireArc(Radius * RadiusTailScale, 180);
                Gizmos.matrix = Matrix4x4.TRS(bottom, Rot * Quaternion.AngleAxis(90, Vector3.up) * Quaternion.AngleAxis(-90, Vector3.forward), Vector3.one);
                DrawWireArc(Radius, 180);
                Gizmos.matrix = Matrix4x4.TRS(bottom, Rot * Quaternion.AngleAxis(-90, Vector3.forward), Vector3.one);
                DrawWireArc(Radius, 180);

                Gizmos.matrix = mOld;
            }
            else
            {
                Gizmos.DrawWireSphere(Pos, Radius);
            }
        }
#endif//UNITY_EDITOR
    }
}
