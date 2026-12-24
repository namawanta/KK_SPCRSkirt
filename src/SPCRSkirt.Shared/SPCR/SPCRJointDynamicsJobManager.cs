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
    /// <summary>全 <see cref="SPCRJointDynamicsController"/> を実行順序ごとに登録し、フレーム内の各処理段階をまとめて駆動するシングルトン。</summary>
    [DisallowMultipleComponent]
    public class SPCRJointDynamicsJobManager : MonoBehaviour
    {
        /// <summary>実行順序（<see cref="SPCRJointDynamicsController.eExecutionOrder"/>）の種類数。</summary>
        public int _OrderStepCount = 0;
        /// <summary>実行順序ごとの Controller 登録リスト。</summary>
        public List<SPCRJointDynamicsController>[] _Controllers;

#if UNITY_EDITOR
        /// <summary>エディタの Play モード開始時に静的状態を初期化する。</summary>
        [UnityEditor.InitializeOnEnterPlayMode]
        static void OnInitializeOnEnterPlayMode()
        {
            _bDestroyed = false;
            _Instance = null;
        }
#endif//UNITY_EDITOR

        static bool _bDestroyed = false;
        static SPCRJointDynamicsJobManager _Instance;
        /// <summary>シングルトンを返す。無ければ非表示の GameObject を作って生成する。一度破棄された後は再生成せず null を返す。</summary>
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

        /// <summary>Controller を登録する。登録済みの場合は無視して回数だけを数える。</summary>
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

        /// <summary>Controller の登録を解除する。登録後に実行順序が変わっていても、全リストを探して取り除く。</summary>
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

        /// <summary>いずれかの実行順序のリストに登録済みかを、参照の一致で判定する。</summary>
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

        /// <summary>診断が有効で、かつ稼働中の Controller が 1 件以上あるか。</summary>
        internal static bool HasTraceWork => SkirtPipelineDiagnostics.Enabled && !_bDestroyed &&
            _Instance != null && _Instance.HasAnyActiveController();

        /// <summary>登録済みの全 Controller で診断記録を有効にする。</summary>
        internal static void EnableTraces()
        {
            if (_bDestroyed || _Instance == null || _Instance._Controllers == null) return;
            foreach (var list in _Instance._Controllers)
                for (int i = 0; i < list.Count; ++i)
                    if (list[i] != null) list[i].EnableTrace();
        }

        /// <summary>Update 段階の処理（ボーン姿勢の初期化とその完了待ち）を実行する。インスタンスの生成は行わない。</summary>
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

        /// <summary>LateUpdate 段階の処理を実行する。インスタンスの生成は行わず、稼働中の Controller が無ければ計測値を 0 に戻して終える。</summary>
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

        /// <summary>LateUpdate の Step1〜4 を順に実行する。</summary>
        internal void TickLateUpdate()
        {
            if (SkirtPipelineDiagnostics.Enabled) SkirtPipelineDiagnostics.Default.Start();
            Step1();
            Step2();
            Step3();
            Step4();
        }

        /// <summary>実行順序の種類数に合わせて登録リストを作成する。</summary>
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
        /// <summary>直近フレームの合計処理時間（ミリ秒）。</summary>
        public double LastFrameMs { get; private set; }
        /// <summary>処理時間の指数移動平均（ミリ秒、直近フレームの比率は 0.1）。</summary>
        public double AvgFrameMs { get; private set; }
        /// <summary>Update 段階の実行回数。</summary>
        public long UpdateTickCount { get; private set; }
        /// <summary>LateUpdate 段階の実行回数。</summary>
        public long LateUpdateTickCount { get; private set; }

        /// <summary>フレームの計測を開始し、全 Controller のボーン姿勢を初期化する。</summary>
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

        /// <summary>全 Controller について、ボーン姿勢初期化の完了を待つ。</summary>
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

        /// <summary><c>Default</c> 順の Controller で、現在のボーンの Transform を取得する。</summary>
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

        /// <summary><c>Default</c> 順の Controller でシミュレーションを開始する。</summary>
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

        /// <summary><c>Default</c> 順の Controller で、シミュレーション結果のボーンへの適用を開始する。</summary>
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

        /// <summary>
        /// <c>Default</c> 順の Controller の完了を待った後、<c>AfterDefault</c> 順の Controller を 1 件ずつ取得から適用完了まで実行する。
        /// 最後に処理時間の統計を更新する。
        /// </summary>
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

        /// <summary>登録中の Controller のポイント数の合計。</summary>
        public int _DynamicsBoneCount;
        /// <summary>登録中の Controller のコライダー数の合計。</summary>
        public int _DynamicsColliderCount;
        /// <summary>登録に成功した累計回数。</summary>
        public long TotalPushCount { get; private set; }
        /// <summary>登録解除に成功した累計回数。</summary>
        public long TotalPopCount { get; private set; }
        /// <summary>登録済みのため無視した登録要求の累計回数。</summary>
        public long DuplicatePushIgnoredCount { get; private set; }
    }
}
