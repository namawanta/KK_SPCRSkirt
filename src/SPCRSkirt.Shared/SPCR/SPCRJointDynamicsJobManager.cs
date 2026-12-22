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
using SPCRSkirt.Core;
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
            if (_bDestroyed || ctrl == null) return;

            var inst = Instance;
            if (inst == null || inst._Controllers == null) return;

            if (inst.ContainsRegisteredController(ctrl))
            {
                inst.DuplicatePushIgnoredCount++;
                return;
            }

            if (SkirtPipelineDiagnostics.Enabled) ctrl.EnableTrace();
            inst._Controllers[(int)ctrl.ExecutionOrder].Add(ctrl);
            inst.TotalPushCount++;

            inst._DynamicsBoneCount += ctrl.PointTbl != null ? ctrl.PointTbl.Length : 0;
            inst._DynamicsColliderCount += ctrl._ColliderTbl != null ? ctrl._ColliderTbl.Length : 0;
        }

        static public void Pop(SPCRJointDynamicsController ctrl)
        {
            if (_bDestroyed || _Instance == null || _Instance._Controllers == null || ctrl == null) return;

            bool removed = false;
            int preferredOrder = (int)ctrl.ExecutionOrder;
            if (preferredOrder >= 0 && preferredOrder < _Instance._Controllers.Length)
            {
                var preferredList = _Instance._Controllers[preferredOrder];
                if (preferredList != null && preferredList.Remove(ctrl))
                {
                    removed = true;
                }
            }

            if (!removed)
            {
                for (int i = 0; i < _Instance._Controllers.Length; ++i)
                {
                    if (i == preferredOrder) continue;
                    var list = _Instance._Controllers[i];
                    if (list != null && list.Remove(ctrl))
                    {
                        removed = true;
                        break;
                    }
                }
            }

            if (removed)
            {
                _Instance.TotalPopCount++;
                _Instance._DynamicsBoneCount -= ctrl.PointTbl != null ? ctrl.PointTbl.Length : 0;
                _Instance._DynamicsColliderCount -= ctrl._ColliderTbl != null ? ctrl._ColliderTbl.Length : 0;
            }
        }

        private bool ContainsRegisteredController(SPCRJointDynamicsController ctrl)
        {
            if (_Controllers == null || ctrl == null) return false;
            for (int i = 0; i < _OrderStepCount; ++i)
            {
                var list = _Controllers[i];
                if (list == null) continue;
                for (int j = 0; j < list.Count; ++j)
                {
                    if (ReferenceEquals(list[j], ctrl)) return true;
                }
            }
            return false;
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
            TotalPushCount = 0;
            TotalPopCount = 0;
            DuplicatePushIgnoredCount = 0;

            _Instance = null;
        }

        void Awake()
        {
            if (_Controllers == null)
            {
                Initialize();
            }
        }

        internal static bool HasTraceWork => SkirtPipelineDiagnostics.Enabled && !_bDestroyed &&
            _Instance != null && _Instance.HasAnyActiveController();

        internal static void EnableTraces()
        {
            if (_bDestroyed || _Instance == null || _Instance._Controllers == null) return;
            foreach (var list in _Instance._Controllers)
                for (int i = 0; i < list.Count; ++i)
                    if (list[i] != null) list[i].EnableTrace();
        }

        public static void RunEarlyUpdateIfAlive()
        {
            if (_bDestroyed || _Instance == null) return;
            if (!_Instance.HasAnyActiveController())
            {
                // アクティブな Controller が 0 件なら Update_Step1/2・Stopwatch・UpdateTickCount をスキップし、
                // 同一フレーム内で 0 -> 1 復帰しても計測スパイクが出ないよう累積だけは確実にリセットする。
                _Instance._frameTicksAcc = 0;
                return;
            }
            if (SkirtPipelineDiagnostics.Enabled) SkirtPipelineDiagnostics.Early.Start();
            _Instance.Update_Step1();
            _Instance.Update_Step2();
            if (SkirtPipelineDiagnostics.Enabled) SkirtPipelineDiagnostics.Early.End();
        }

        public static void TickLateUpdateIfAlive()
        {
            if (_bDestroyed || _Instance == null) return;
            if (!_Instance.HasAnyActiveController())
            {
                // Step1〜4・Stopwatch 6 回・JobHandle.ScheduleBatchedJobs・LateUpdateTickCount を完全スキップ。
                _Instance._frameTicksAcc = 0;
                _Instance.LastFrameMs = 0.0;
                _Instance.AvgFrameMs = 0.0;
                return;
            }
            _Instance.TickLateUpdate();
        }

        /// <summary>
        /// 有効かつ <c>isActiveAndEnabled</c> な Controller が 1 件でもあるかをゼロ GC で判定する。
        /// 登録 0 件・全 Controller が無効な場合の毎フレーム空回りを止めるためのガード（A3-1/A3-2）。
        /// </summary>
        private bool HasAnyActiveController()
        {
            if (_Controllers == null) return false;
            for (int i = 0; i < _OrderStepCount; ++i)
            {
                var list = _Controllers[i];
                if (list == null) continue;
                for (int j = list.Count - 1; j >= 0; --j)
                {
                    var ctrl = list[j];
                    if (ctrl != null && ctrl.isActiveAndEnabled) return true;
                }
            }
            return false;
        }

        internal void TickLateUpdate()
        {
            if (SkirtPipelineDiagnostics.Enabled) SkirtPipelineDiagnostics.Default.Start();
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
            if (SkirtPipelineDiagnostics.Enabled)
            {
                SkirtPipelineDiagnostics.Default.End();
                SkirtPipelineDiagnostics.AfterDefault.Start();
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
            if (SkirtPipelineDiagnostics.Enabled) SkirtPipelineDiagnostics.AfterDefault.End();
            _frameStopwatch.Stop();
            _frameTicksAcc += _frameStopwatch.ElapsedTicks;
            LateUpdateTickCount++;
            LastFrameMs = (_frameTicksAcc * 1000.0) / Stopwatch.Frequency;
            AvgFrameMs = AvgFrameMs <= 0.0 ? LastFrameMs : (AvgFrameMs * 0.9 + LastFrameMs * 0.1);
        }

        public int _DynamicsBoneCount;
        public int _DynamicsColliderCount;
        public long TotalPushCount { get; private set; }
        public long TotalPopCount { get; private set; }
        public long DuplicatePushIgnoredCount { get; private set; }
    }
}
