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
    /// <summary>半径内に入ったポイントを捕まえて引き寄せる、球状の Grabber コンポーネント。</summary>
    public class SPCRJointDynamicsPointGrabber : MonoBehaviour
    {
        [SerializeField, HideInInspector]
        private string uniqueGUIID;
        /// <summary>Grabber を識別する GUID 文字列。未設定の場合は取得時に生成する。</summary>
        public string UniqueGUIID
        {
            get
            {
                if (string.IsNullOrEmpty(uniqueGUIID))
                    GenerateNewID();
                return uniqueGUIID;
            }
        }

        [SerializeField]
        bool _IsEnabled = true;
        [SerializeField, Range(0.0f, 5.0f)]
        float _Radius = 0.05f;
        [SerializeField, Range(0.0f, 1.0f)]
        float _Force = 0.5f;

        /// <summary><c>Awake</c> で保持した自身の Transform。</summary>
        public Transform RefTransform { get; private set; }
        /// <summary>コンポーネントと Grabber 自体の両方が有効か。設定時は Grabber 側の有効フラグだけを変更する。</summary>
        public bool IsEnabled { get { return enabled && _IsEnabled; } set { _IsEnabled = value; } }
        /// <summary>スケールを掛ける前の半径。</summary>
        public float RadiusRaw { get => _Radius; set => _Radius = value; }
        /// <summary>ローカルスケールの絶対値の最大成分を掛けた半径。設定時はスケールを掛ける前の値として保存する。</summary>
        public float Radius
        {
            get
            {
                Vector3 s = transform.localScale;
                return _Radius *
                    Mathf.Max(Mathf.Abs(s.x), Mathf.Max(Mathf.Abs(s.y), Mathf.Abs(s.z)));
            }
            set { _Radius = value; }
        }
        /// <summary>捕まえたポイントを引き寄せる強さ（1 回の更新で目標位置へ近づける割合）。</summary>
        public float Force { get { return _Force; } set { _Force = value; } }

        void Awake()
        {
            RefTransform = transform;
        }

#if UNITY_EDITOR
        void OnDrawGizmos()
        {
            if (UnityEditor.Selection.Contains(gameObject))
                Gizmos.color = Color.green;
            else
                Gizmos.color = new Color(0.8f, 1, 0.8f);
            ResetTransform();
            Gizmos.DrawWireSphere(transform.position, Radius);
        }

        /// <summary>半径の計算が破綻しないよう、0 になったローカルスケール成分を 1 へ戻す。</summary>
        void ResetTransform()
        {
            if (transform.localScale.x == 0)
                transform.localScale = new Vector3(1, transform.localScale.y, transform.localScale.z);
            if (transform.localScale.y == 0)
                transform.localScale = new Vector3(transform.localScale.x, 1, transform.localScale.z);
            if (transform.localScale.z == 0)
                transform.localScale = new Vector3(transform.localScale.x, transform.localScale.y, 1);
        }
#endif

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
        public void SetUniqueId(string guiiid)
        {
            if (uniqueGUIID.Equals(guiiid) || System.String.IsNullOrEmpty(guiiid))
                return;
            uniqueGUIID = guiiid;
        }
    }
}
