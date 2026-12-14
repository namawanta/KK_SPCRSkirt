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
    [DisallowMultipleComponent]
    public class SPCRJointDynamicsPoint : MonoBehaviour
    {
        [SerializeField, HideInInspector]
        private string uniqueGUIID;
        public string UniqueGUIID
        {
            get
            {
                if (string.IsNullOrEmpty(uniqueGUIID))
                    GenerateNewID();
                return uniqueGUIID;
            }
        }

        public bool EnableMovableLimit { get { return _MovableLimitRadius >= 0.0f; } }
        public bool DisableMark { get; set; }

        [Header("=== 物理設定項目 ===")]
        public bool _IsFixed = false;
        public float _Mass = 1.0f;
        public float _PointRadius = 0.0f;
        public float _MovableLimitRadius = -1.0f;
        public bool _UseForSurfaceCollision = true;
        public bool _ApplyInvertCollision = true;
        public SPCRJointDynamicsPoint _ForceChildPoint = null;

        [Header("=== 物理自動設定項目 ===")]
        [HideInInspector]
        public SPCRJointDynamicsPoint _RefChildPoint;
        [HideInInspector]
        public SPCRJointDynamicsPoint _RefParentPoint;
        [HideInInspector]
        public Vector3 _BoneAxis = new Vector3(-1.0f, 0.0f, 0.0f);
        [HideInInspector]
        public float _Depth;
        [HideInInspector]
        public int _Index;
        [HideInInspector]
        public Vector3 _LocalScale;
        [HideInInspector]
        public Vector3 _LocalPosition;
        [HideInInspector]
        public Quaternion _LocalRotation;
        [HideInInspector]
        public bool _HasCapturedInitialLocal = false;

#if UNITY_EDITOR
        public bool _DebugDrawPointRadius = true;
#endif

        public void Reset()
        {
            if (string.IsNullOrEmpty(UniqueGUIID))
                GenerateNewID();
        }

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
