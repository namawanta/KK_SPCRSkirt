/*
 * MIT License
 *  Copyright (c) 2018 SPARKCREATIVE
 *
 *  Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:
 *  The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.
 *  THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
 *
 *  @author Hiromoto Noriyuki <hiromoto.noriyuki@spark-creative.co.jp>
*/

using UnityEngine;

namespace SPCR
{
    /// <summary>SPCR 物理のポイントとなるボーンに付けるコンポーネント。ポイントごとの設定と、自動計算された階層情報・初期ローカル姿勢を保持する。</summary>
    [DisallowMultipleComponent]
    public class SPCRJointDynamicsPoint : MonoBehaviour
    {
        [SerializeField, HideInInspector]
        private string uniqueGUIID;
        /// <summary>ポイントを識別する GUID 文字列。未設定の場合は取得時に生成する。</summary>
        public string UniqueGUIID
        {
            get
            {
                if (string.IsNullOrEmpty(uniqueGUIID))
                    GenerateNewID();
                return uniqueGUIID;
            }
        }

        /// <summary>可動範囲の制限が有効か（<see cref="_MovableLimitRadius"/> が 0 以上）。</summary>
        public bool EnableMovableLimit { get { return _MovableLimitRadius >= 0.0f; } }
        /// <summary>接続の構築と子のポイントの探索から除外する目印。</summary>
        public bool DisableMark { get; set; }

        /// <summary>物理で動かさない固定点か。</summary>
        [Header("=== 物理設定項目 ===")]
        public bool _IsFixed = false;
        /// <summary>ポイントの質量。</summary>
        public float _Mass = 1.0f;
        /// <summary>衝突判定に使うポイントの半径。</summary>
        public float _PointRadius = 0.0f;
        /// <summary>基準位置から動ける範囲の半径。負の値は制限なし。</summary>
        public float _MovableLimitRadius = -1.0f;
        /// <summary>面衝突の面を構成する点として使うか。面の 4 点すべてで有効な場合だけ面が作られる。</summary>
        public bool _UseForSurfaceCollision = true;
        /// <summary>内外を反転したコライダー（<see cref="SPCRJointDynamicsCollider._IsInverseCollider"/>）との衝突を適用するか。</summary>
        public bool _ApplyInvertCollision = true;
        /// <summary>子のポイントを明示的に指定する。null の場合は階層から求めた子を使う。</summary>
        public SPCRJointDynamicsPoint _ForceChildPoint = null;

        /// <summary>接続に使う子のポイント。</summary>
        [Header("=== 物理自動設定項目 ===")]
        [HideInInspector]
        public SPCRJointDynamicsPoint _RefChildPoint;
        /// <summary>接続に使う親のポイント。</summary>
        [HideInInspector]
        public SPCRJointDynamicsPoint _RefParentPoint;
        /// <summary>子のポイントへ向かうローカル空間のボーン軸。</summary>
        [HideInInspector]
        public Vector3 _BoneAxis = new Vector3(-1.0f, 0.0f, 0.0f);
        /// <summary>ルートのポイントからの深さ（ルートは 0）。</summary>
        [HideInInspector]
        public float _Depth;
        /// <summary>ポイント配列内の番号。</summary>
        [HideInInspector]
        public int _Index;
        /// <summary>初期姿勢として記録したローカルスケール。</summary>
        [HideInInspector]
        public Vector3 _LocalScale;
        /// <summary>初期姿勢として記録したローカル位置。</summary>
        [HideInInspector]
        public Vector3 _LocalPosition;
        /// <summary>初期姿勢として記録したローカル回転。</summary>
        [HideInInspector]
        public Quaternion _LocalRotation;
        /// <summary>初期ローカル姿勢を記録済みか。</summary>
        [HideInInspector]
        public bool _HasCapturedInitialLocal = false;

#if UNITY_EDITOR
        /// <summary>エディタ上でポイントの半径を Gizmo 表示するか。</summary>
        public bool _DebugDrawPointRadius = true;
#endif

        /// <summary>コンポーネントのリセット時に、GUID が未設定なら生成する。</summary>
        public void Reset()
        {
            if (string.IsNullOrEmpty(UniqueGUIID))
                GenerateNewID();
        }

        /// <summary>GUID を差し替える。空文字列や現在と同じ値は無視する。</summary>
        public void SetUniqueID(string newID)
        {
            if (uniqueGUIID.Equals(newID) || System.String.IsNullOrEmpty(newID))
                return;
            uniqueGUIID = newID;
        }

        void GenerateNewID()
        {
            uniqueGUIID = System.Guid.NewGuid().ToString();
        }

#if UNITY_EDITOR
        void OnDrawGizmos()
        {
            Color defColor = Gizmos.color;
            if (EnableMovableLimit)
            {
                if (UnityEditor.Selection.Contains(gameObject))
                    Gizmos.color = Color.green;
                else
                    Gizmos.color = Color.gray;

                Gizmos.DrawWireSphere(transform.position, _MovableLimitRadius);
            }

            if (_DebugDrawPointRadius)
            {
                Gizmos.color = Color.blue;
                Gizmos.DrawWireSphere(transform.position, _PointRadius);
            }

            Gizmos.color = defColor;
        }
#endif//UNITY_EDITOR
    }
}
