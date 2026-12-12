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

#if KKS
#define ENABLE_JOBSYSTEM
#endif

using UnityEngine;
using System.Collections.Generic;
using System.Diagnostics;
#if ENABLE_JOBSYSTEM
using Unity.Jobs;
#endif//ENABLE_JOBSYSTEM

namespace SPCR
{
    [DisallowMultipleComponent]
    public class SPCRJointDynamicsJobManager : MonoBehaviour
    {
        public int _OrderStepCount = 0;
        public List<SPCRJointDynamicsController>[] _Controllers;

#if UNITY_EDITOR
        [UnityEditor.InitializeOnEnterPlayMode]
        static void OnInitializeOnEnterPlayMode()
        {
            _bDestroyed = false;
            _Instance = null;
        }
#endif//UNITY_EDITOR

        static bool _bDestroyed = false;
        static SPCRJointDynamicsJobManager _Instance;
        static public SPCRJointDynamicsJobManager Instance
        {
            get
            {
                if (!_bDestroyed)
                {
                    if (_Instance == null)
                    {
                        _Instance = GameObject.FindObjectOfType<SPCRJointDynamicsJobManager>();
                        if (_Instance == null)
                        {
                            var obj = new GameObject("SPCRJointDynamicsJobManager");
                            GameObject.DontDestroyOnLoad(obj);
                            obj.hideFlags = HideFlags.HideAndDontSave;
                            _Instance = obj.AddComponent<SPCRJointDynamicsJobManager>();
                            _Instance.Initialize();
                        }
                    }
                }
                return _Instance;
            }
        }

        static public void Push(SPCRJointDynamicsController ctrl)
        {
            if (_bDestroyed) return;

            Instance._Controllers[(int)ctrl.ExecutionOrder].Add(ctrl);

            Instance._DynamicsBoneCount += ctrl.PointTbl.Length;
            Instance._DynamicsColliderCount += ctrl._ColliderTbl.Length;
        }

        static public void Pop(SPCRJointDynamicsController ctrl)
        {
            if (_bDestroyed || _Instance == null || _Instance._Controllers == null || ctrl == null) return;

            var list = _Instance._Controllers[(int)ctrl.ExecutionOrder];
            if (list != null && list.Remove(ctrl))
            {
                _Instance._DynamicsBoneCount -= ctrl.PointTbl != null ? ctrl.PointTbl.Length : 0;
                _Instance._DynamicsColliderCount -= ctrl._ColliderTbl != null ? ctrl._ColliderTbl.Length : 0;
            }
        }

        private void OnDestroy()
        {
            _bDestroyed = true;

            if (_Controllers != null)
            {
                for (int i = 0; i < _Controllers.Length; ++i)
                {
                    _Controllers[i]?.Clear();
                }
            }

            _DynamicsBoneCount = 0;
            _DynamicsColliderCount = 0;

            _Instance = null;
        }

        void Awake()
        {
            if (_Controllers == null)
            {
                Initialize();
            }
        }

        public static void RunEarlyUpdateIfAlive()
        {
            if (_bDestroyed || _Instance == null) return;
            _Instance.Update_Step1();
            _Instance.Update_Step2();
        }

        public static void TickLateUpdateIfAlive()
        {
            if (_bDestroyed || _Instance == null) return;
            _Instance.TickLateUpdate();
        }

        internal void TickLateUpdate()
        {
            Step1();
            Step2();
            Step3();
            Step4();
        }

        void Initialize()
        {
            _OrderStepCount = System.Enum.GetValues(typeof(SPCRJointDynamicsController.eExecutionOrder)).Length;
            _Controllers = new List<SPCRJointDynamicsController>[_OrderStepCount];
            for (int i = 0; i < _OrderStepCount; ++i)
            {
                _Controllers[i] = new List<SPCRJointDynamicsController>();
            }
        }

        private readonly Stopwatch _frameStopwatch = new Stopwatch();
        private long _frameTicksAcc = 0;
        public double LastFrameMs { get; private set; }
        public double AvgFrameMs { get; private set; }
        public long UpdateTickCount { get; private set; }
        public long LateUpdateTickCount { get; private set; }

        public void Update_Step1()
        {
            UpdateTickCount++;
            _frameTicksAcc = 0;
            _frameStopwatch.Reset();
            _frameStopwatch.Start();
            for (int i = 0; i < _OrderStepCount; ++i)
            {
                var list = _Controllers[i];
                for (int j = list.Count - 1; j >= 0; --j)
                {
                    var ctrl = list[j];
                    if (ctrl != null) ctrl.InitializeBonePose();
                }
            }
            _frameStopwatch.Stop();
            _frameTicksAcc += _frameStopwatch.ElapsedTicks;
        }

        public void Update_Step2()
        {
            _frameStopwatch.Reset();
            _frameStopwatch.Start();
            for (int i = 0; i < _OrderStepCount; ++i)
            {
                var list = _Controllers[i];
                for (int j = list.Count - 1; j >= 0; --j)
                {
                    var ctrl = list[j];
                    if (ctrl != null) ctrl.WaitInitializeBoneJobs();
                }
            }
            _frameStopwatch.Stop();
            _frameTicksAcc += _frameStopwatch.ElapsedTicks;
        }

        public void Step1()
        {
            _frameStopwatch.Reset();
            _frameStopwatch.Start();
            var list = _Controllers[(int)SPCRJointDynamicsController.eExecutionOrder.Default];
            for (int j = list.Count - 1; j >= 0; --j)
            {
                var ctrl = list[j];
                if (ctrl != null) ctrl.GetCurrentBoneTransform();
            }
            _frameStopwatch.Stop();
            _frameTicksAcc += _frameStopwatch.ElapsedTicks;
        }

        public void Step2()
        {
            _frameStopwatch.Reset();
            _frameStopwatch.Start();
            var list = _Controllers[(int)SPCRJointDynamicsController.eExecutionOrder.Default];
            for (int j = list.Count - 1; j >= 0; --j)
            {
                var ctrl = list[j];
                if (ctrl != null) ctrl.ExecuteSimulation();
            }
#if ENABLE_JOBSYSTEM
            JobHandle.ScheduleBatchedJobs();
#endif//ENABLE_JOBSYSTEM
            _frameStopwatch.Stop();
            _frameTicksAcc += _frameStopwatch.ElapsedTicks;
        }

        public void Step3()
        {
            _frameStopwatch.Reset();
            _frameStopwatch.Start();
            var list = _Controllers[(int)SPCRJointDynamicsController.eExecutionOrder.Default];
            for (int j = list.Count - 1; j >= 0; --j)
            {
                var ctrl = list[j];
                if (ctrl != null) ctrl.ApplySimulationToBoneTransform();
            }
            _frameStopwatch.Stop();
            _frameTicksAcc += _frameStopwatch.ElapsedTicks;
        }

        public void Step4()
        {
            _frameStopwatch.Reset();
            _frameStopwatch.Start();
            {
                var list = _Controllers[(int)SPCRJointDynamicsController.eExecutionOrder.Default];
                for (int j = list.Count - 1; j >= 0; --j)
                {
                    var ctrl = list[j];
                    if (ctrl != null) ctrl.WaitBoneTransformJobs();
                }
            }
            {
                var list = _Controllers[(int)SPCRJointDynamicsController.eExecutionOrder.AfterDefault];
                for (int j = list.Count - 1; j >= 0; --j)
                {
                    var ctrl = list[j];
                    if (ctrl == null) continue;
                    ctrl.GetCurrentBoneTransform();
                    ctrl.ExecuteSimulation();
                    ctrl.ApplySimulationToBoneTransform();
                    ctrl.WaitBoneTransformJobs();
                }
            }
            _frameStopwatch.Stop();
            _frameTicksAcc += _frameStopwatch.ElapsedTicks;
            LateUpdateTickCount++;
            LastFrameMs = (_frameTicksAcc * 1000.0) / Stopwatch.Frequency;
            AvgFrameMs = AvgFrameMs <= 0.0 ? LastFrameMs : (AvgFrameMs * 0.9 + LastFrameMs * 0.1);
        }

        public int _DynamicsBoneCount;
        public int _DynamicsColliderCount;
    }
}
