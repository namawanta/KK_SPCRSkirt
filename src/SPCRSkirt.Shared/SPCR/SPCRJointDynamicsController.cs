/*
 * MIT License
 *  Copyright (c) 2018 SPARKCREATIVE
 *
 *  Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:
 *  The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.
 *  THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
 *
 *  @author Hiromoto Noriyuki <hiromoto.noriyuki@spark-creative.co.jp>
 *          Nakajima Satoru <nakajima.satoru@spark-creative.co.jp>
 *          Piyush Nitnaware <nitnaware.piyush@spark-creative.co.jp>
*/

using System;
using SPCRSkirt.Core;
using SPCRSkirt.Timeline;
using Xpbd = SPCRSkirt.Core.SkirtXpbdSolverLogic;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace SPCR
{
    /// <summary>
    /// 1 グループ分の SPCR 物理を統括するコンポーネント。
    /// ポイント・拘束・コライダーの構成と調整値を保持し、<see cref="SPCRJointDynamicsJob"/> の初期化・毎フレームの実行・Settle・Grab ピンを管理する。
    /// </summary>
    public class SPCRJointDynamicsController : MonoBehaviour
    {
        float _TimeScale = 1.0f;
        /// <summary>物理へ渡す経過時間の倍率。</summary>
        public float TimeScale { set { _TimeScale = value; } }

#if UNITY_EDITOR
        /// <summary>インスペクタの表示言語。</summary>
        public enum eInspectorLang
        {
            /// <summary>日本語で表示する。</summary>
            日本語,
            /// <summary>英語で表示する。</summary>
            English,
        }
        /// <summary>インスペクタの表示言語の設定。</summary>
        [HideInInspector]
        public eInspectorLang InspectorLang = eInspectorLang.日本語;
        /// <summary>インスペクタの基本設定を開いているか。</summary>
        public bool Opened_BaseSettings { get; set; }
        /// <summary>インスペクタの物理設定を開いているか。</summary>
        public bool Opened_PhysicsSettings { get; set; }
        /// <summary>インスペクタの拘束設定を開いているか。</summary>
        public bool Opened_ConstraintSettings { get; set; }
        /// <summary>インスペクタの角度制限設定を開いているか。</summary>
        public bool Opened_AngleLockSettings { get; set; }
        /// <summary>インスペクタのオプション設定を開いているか。</summary>
        public bool Opened_OptionSettings { get; set; }
        /// <summary>インスペクタの事前設定を開いているか。</summary>
        public bool Opened_PreSettings { get; set; }
#endif//UNITY_EDITOR

        /// <summary>距離拘束の種別。</summary>
        public enum ConstraintType
        {
            /// <summary>親子のポイントを結ぶ縦方向の構造拘束。</summary>
            Structural_Vertical,
            /// <summary>隣り合うチェーンの同じ段を結ぶ横方向の構造拘束。</summary>
            Structural_Horizontal,
            /// <summary>隣り合うチェーンの 1 段違いのポイントを対角に結ぶせん断拘束。</summary>
            Shear,
            /// <summary>同じチェーンで 1 つ飛ばしのポイントを結ぶ縦方向の曲げ拘束。</summary>
            Bending_Vertical,
            /// <summary>1 本飛ばしのチェーンの同じ段を結ぶ横方向の曲げ拘束。</summary>
            Bending_Horizontal,
        }

        /// <summary>2 つのポイントを結ぶ距離拘束の定義。</summary>
        [Serializable]
        public class SPCRJointDynamicsConstraint
        {
            /// <summary>拘束の種別。</summary>
            public ConstraintType _Type;
            /// <summary>一方の端のポイント。縦方向の構造拘束では親側。</summary>
            public SPCRJointDynamicsPoint _PointA;
            /// <summary>もう一方の端のポイント。縦方向の構造拘束では子側。</summary>
            public SPCRJointDynamicsPoint _PointB;
            /// <summary>拘束の基準長（ワールド空間）。</summary>
            public float _Length;

            /// <summary>種別と両端を指定して拘束を作り、現在の位置から基準長を求める。</summary>
            public SPCRJointDynamicsConstraint(ConstraintType Type, SPCRJointDynamicsPoint PointA, SPCRJointDynamicsPoint PointB)
            {
                _Type = Type;
                _PointA = PointA;
                _PointB = PointB;
                UpdateLength();
            }

            /// <summary>両端の現在のワールド位置から基準長を更新する。</summary>
            public void UpdateLength()
            {
                _Length = (_PointA.transform.position - _PointB.transform.position).magnitude;
            }
        }

        /// <summary>隣り合うチェーンの 4 ポイントで構成する、面衝突用の四角形。</summary>
        [Serializable]
        public class SPCRJointDynamicsSurfaceFace
        {
            /// <summary>四角形の頂点。A・B が上の段、C は B の子、D は A の子。</summary>
            public SPCRJointDynamicsPoint PointA, PointB, PointC, PointD;
        }

        /// <summary>Controller 間の実行順序。</summary>
        public enum eExecutionOrder
        {
            /// <summary>通常の順序。同じ順序の Controller をまとめて処理する。</summary>
            Default,
            /// <summary><c>Default</c> の完了後に、1 件ずつ順に処理する。</summary>
            AfterDefault,
        }

        /// <summary>Controller の表示名（ログ用）。</summary>
        public string Name;
        /// <summary>この Controller の実行順序。</summary>
        public eExecutionOrder ExecutionOrder = eExecutionOrder.Default;

        /// <summary>物理全体の基準となるルートの Transform。移動・回転の急変の判定にも使う。</summary>
        public Transform _RootTransform;
        /// <summary><see cref="SearchRootPoints"/> で、ルート直下の子から何段下のポイントをルートポイントにするか。</summary>
        public int _SearchPointDepth = 0;
        /// <summary>各チェーンのルートポイント。並び順がチェーン同士の隣接順になる。</summary>
        public SPCRJointDynamicsPoint[] _RootPointTbl = new SPCRJointDynamicsPoint[0];
        /// <summary>ポイントを上向きの側（Transform の up 方向）に留める平面の Transform。</summary>
        public Transform[] _PlaneLimitterTbl = new Transform[0];
        /// <summary>衝突対象のコライダー。</summary>
        public SPCRJointDynamicsCollider[] _ColliderTbl = new SPCRJointDynamicsCollider[0];
        /// <summary>ポイントを引き寄せる Grabber。</summary>
        public SPCRJointDynamicsPointGrabber[] _PointGrabberTbl = new SPCRJointDynamicsPointGrabber[0];

        /// <summary>1 サブステップあたりの拘束緩和の反復回数。</summary>
        public int _Relaxation = 1;
        /// <summary>安定化フレームレートの 1 フレームを分割するサブステップ数。</summary>
        public int _SubSteps = 1;

        /// <summary><see cref="ResetPhysics"/> の呼び出しを無視するか。</summary>
        public bool _IsCancelResetPhysics = false;

        /// <summary>面とコライダーの衝突を有効にするか。</summary>
        public bool _IsEnableSurfaceCollision = false;

        /// <summary>質量の倍率。横軸はルートからの深さ（0..1）で、以降の深さ別カーブも同じ。</summary>
        public AnimationCurve _MassScaleCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 1.0f), new Keyframe(1.0f, 1.0f) });
        /// <summary>重力の倍率カーブ。</summary>
        public AnimationCurve _GravityScaleCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 1.0f), new Keyframe(1.0f, 1.0f) });
        /// <summary>風力の倍率カーブ。評価値にはさらに深さの割合を掛ける。</summary>
        public AnimationCurve _WindForceScaleCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 1.0f), new Keyframe(1.0f, 1.0f) });
        /// <summary>空気抵抗のカーブ（百分率）。</summary>
        public AnimationCurve _ResistanceCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 1.0f), new Keyframe(1.0f, 5.0f) });
        /// <summary>元の姿勢へ戻す硬さのカーブ（百分率）。</summary>
        public AnimationCurve _HardnessCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 3.0f), new Keyframe(1.0f, 0.15f) });
        /// <summary>摩擦の倍率カーブ。</summary>
        public AnimationCurve _FrictionCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 0.7f), new Keyframe(1.0f, 0.7f) });

        /// <summary>横方向の構造拘束で許容する余長（メートル）のカーブ。評価値は 0..0.20 に制限する。</summary>
        public AnimationCurve _HorizontalSlackCurve = AnimationCurve.Linear(0f, 0f, 1f, 0.015f);

        /// <summary>コライダー半径の倍率を戻し始めるブレンド率。現在のブレンド率がこれ未満なら倍率を増やし、以上なら減らす。</summary>
        public float _CollisionReturn_Start = 0.5f;
        /// <summary>コライダー半径の倍率を変化させる速さ（毎秒）。</summary>
        public float _CollisionReturn_Speed = 0.5f;

        /// <summary>重力加速度。</summary>
        public Vector3 _Gravity = new Vector3(0.0f, -9.8f, 0.0f);
        /// <summary>風力。</summary>
        public Vector3 _WindForce = new Vector3(0.0f, 0.0f, 0.0f);

        /// <summary>風力の強さに応じてアニメーションへのブレンド率を変えるか。</summary>
        public bool _EnableWindForcePowerToAnimationBlendRatio = false;
        /// <summary>風力の強さからアニメーションへのブレンド率を求めるカーブ。</summary>
        public AnimationCurve _WindForcePowerToAnimationBlendRatioCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 0.0f), new Keyframe(1.0f, 0.0f) });

        /// <summary>ルートの移動に物理が追従できる上限（1 秒あたり）。超過分は布全体の平行移動として吸収する。負の値は制限なし。</summary>
        public float _RootSlideLimit = 5.0f;
        /// <summary>ルートの回転に物理が追従できる上限（度／秒）。超過分は布全体の回転として吸収する。負の値は制限なし。</summary>
        public float _RootRotateLimit = 540.0f;
        /// <summary>起動後に物理を開始するまでの待ち時間（秒）。</summary>
        public float _ResetDelaySeconds = 0.0f;

        /// <summary>横方向の構造拘束が伸びに抵抗する剛性（0..1）。</summary>
        public float _HorizontalTension = 0.65f;
        /// <summary>横方向の構造拘束が縮みに抵抗する剛性（0..1）。</summary>
        public float _HorizontalCompression = 0.45f;
        /// <summary>せん断拘束の剛性。</summary>
        public float _ShearStiffness = 0.30f;
        /// <summary>縦方向の曲げ拘束の剛性。</summary>
        public float _BendingVertical = 0.40f;
        /// <summary>横方向の曲げ拘束の剛性。</summary>
        public float _BendingHorizontal = 0.35f;
        /// <summary>縦方向の構造拘束の剛性。1 以上は伸縮しない剛体として扱う。</summary>
        public float _VerticalStiffness = 1f;
        /// <summary>Grab 時に許容する、縦方向の自然長に対する最大到達倍率。</summary>
        public float _GrabMaxReachScale = 1.05f;
        /// <summary>Grab の影響を横方向へ伝えるホップ数。</summary>
        public int _GrabSpreadHops = 2;

        /// <summary>縦方向の構造拘束の辺をコライダーと衝突させるか。</summary>
        public bool _IsCollideStructuralVertical = true;
        /// <summary>横方向の構造拘束の辺をコライダーと衝突させるか。</summary>
        public bool _IsCollideStructuralHorizontal = true;
        /// <summary>せん断拘束の辺をコライダーと衝突させるか。</summary>
        public bool _IsCollideShear = false;

        /// <summary>物理とアニメーションの間のフェード状態。</summary>
        public enum eFade
        {
            /// <summary>フェードしていない。</summary>
            None,
            /// <summary>アニメーションから物理へ移行中。</summary>
            In,
            /// <summary>物理からアニメーションへ移行中。</summary>
            Out,
        }
        eFade _eFade;
        float _FadeSec;
        float _FadeSecLength;
        float _FadeBlendRatio;
        float _CurrentBlendRatio;
        float _CollisionScale = 1.0f;

        /// <summary>アニメーションへのブレンド率。0 で物理のみ、1 でアニメーションのみ。</summary>
        public float _BlendRatio;

        [SerializeField]
        SPCRJointDynamicsPoint[] _PointTbl = new SPCRJointDynamicsPoint[0];
        /// <summary>物理の対象となる全ポイント。番号は各ポイントの <c>_Index</c> と一致する。</summary>
        public SPCRJointDynamicsPoint[] PointTbl { get => _PointTbl; set => _PointTbl = value; }
        [SerializeField]
        SPCRJointDynamicsConstraint[] _ConstraintsStructuralVertical = new SPCRJointDynamicsConstraint[0];
        /// <summary>縦方向の構造拘束。</summary>
        public SPCRJointDynamicsConstraint[] ConstraintsStructuralVertical { get => _ConstraintsStructuralVertical; set => _ConstraintsStructuralVertical = value; }
        [SerializeField]
        SPCRJointDynamicsConstraint[] _ConstraintsStructuralHorizontal = new SPCRJointDynamicsConstraint[0];
        /// <summary>横方向の構造拘束。</summary>
        public SPCRJointDynamicsConstraint[] ConstraintsStructuralHorizontal { get => _ConstraintsStructuralHorizontal; set => _ConstraintsStructuralHorizontal = value; }
        [SerializeField]
        SPCRJointDynamicsConstraint[] _ConstraintsShear = new SPCRJointDynamicsConstraint[0];
        /// <summary>せん断拘束。</summary>
        public SPCRJointDynamicsConstraint[] ConstraintsShear { get => _ConstraintsShear; set => _ConstraintsShear = value; }
        [SerializeField]
        SPCRJointDynamicsConstraint[] _ConstraintsBendingVertical = new SPCRJointDynamicsConstraint[0];
        /// <summary>縦方向の曲げ拘束。</summary>
        public SPCRJointDynamicsConstraint[] ConstraintsBendingVertical { get => _ConstraintsBendingVertical; set => _ConstraintsBendingVertical = value; }
        [SerializeField]
        SPCRJointDynamicsConstraint[] _ConstraintsBendingHorizontal = new SPCRJointDynamicsConstraint[0];
        /// <summary>横方向の曲げ拘束。</summary>
        public SPCRJointDynamicsConstraint[] ConstraintsBendingHorizontal { get => _ConstraintsBendingHorizontal; set => _ConstraintsBendingHorizontal = value; }

        [SerializeField]
        SPCRJointDynamicsSurfaceFace[] _surfaceFacePoints = new SPCRJointDynamicsSurfaceFace[0];
        /// <summary>面衝突に使う四角形。</summary>
        public SPCRJointDynamicsSurfaceFace[] SurfaceFacePoints { get => _surfaceFacePoints; set => _surfaceFacePoints = value; }

        /// <summary>最後と最初のチェーンをつなぎ、横方向を環状に扱うか。</summary>
        public bool _IsLoopRootPoints = false;

        /// <summary>m_notRolls 由来のポイント無しパススルーボーン（null 可）。子孫ポイントは直近の親ポイントへ再ペアレントされる。</summary>
        [System.NonSerialized]
        public HashSet<Transform> _PassThroughBones;

        /// <summary>true の場合 Settle の太もも持ち上げ（unbury）パスを無効化する（頭・上半身アタッチの MOD 用）。</summary>
        [System.NonSerialized]
        public bool _DisableSettleUnbury;
        /// <summary>縦方向の構造拘束を計算するか。</summary>
        public bool _IsComputeStructuralVertical = true;
        /// <summary>横方向の構造拘束を計算するか。</summary>
        public bool _IsComputeStructuralHorizontal = true;
        /// <summary>せん断拘束を計算するか。</summary>
        public bool _IsComputeShear = true;
        /// <summary>縦方向の曲げ拘束を計算するか。</summary>
        public bool _IsComputeBendingVertical = true;
        /// <summary>横方向の曲げ拘束を計算するか。</summary>
        public bool _IsComputeBendingHorizontal = true;
        /// <summary>腰まわりのねじれを段ごとに打ち消す強さ（RingAntiTwist）。環状のチェーンでだけ使う。</summary>
        public float _RingAntiTwist = 0.35f;

        /// <summary>ポイントを姿勢軸付きの大きな Gizmo で表示するか。</summary>
        public bool _IsDebugDrawPointGizmo = false;
        /// <summary>縦方向の構造拘束を Gizmo 表示するか。</summary>
        public bool _IsDebugDraw_StructuralVertical = false;
        /// <summary>横方向の構造拘束を Gizmo 表示するか。</summary>
        public bool _IsDebugDraw_StructuralHorizontal = false;
        /// <summary>せん断拘束を Gizmo 表示するか。</summary>
        public bool _IsDebugDraw_Shear = false;
        /// <summary>縦方向の曲げ拘束を Gizmo 表示するか。</summary>
        public bool _IsDebugDraw_BendingVertical = false;
        /// <summary>横方向の曲げ拘束を Gizmo 表示するか。</summary>
        public bool _IsDebugDraw_BendingHorizontal = false;
        /// <summary>面衝突の面を Gizmo 表示するか。</summary>
        public bool _IsDebugDraw_SurfaceFace = false;
        /// <summary>面の法線を Gizmo 表示する長さ。</summary>
        public float _Debug_SurfaceNormalLength = 0.1f;
        /// <summary>実行時のコライダー境界を Gizmo 表示するか。</summary>
        public bool _IsDebugDraw_RuntimeColliderBounds = false;
        /// <summary>コライダーを Gizmo 表示するか。</summary>
        public bool _IsDebugDraw_Collider = true;

        [SerializeField]
        SPCRJointDynamicsJob.ConstraintTable _ConstraintTable;
        int _restGeneration;

        [SerializeField]
        int _MaxPointDepth = 0;
        /// <summary>ポイントの最大の深さ（ルートは 0）。</summary>
        public int MaxPointDepth { get => _MaxPointDepth; set => _MaxPointDepth = value; }

        /// <summary>物理の進行を一時停止するか。停止中はフェード・リセット待ち・自動 Settle も進めず、残り時間とワープ要求を保持する。</summary>
        [SerializeField]
        public bool _IsPaused = false;

        /// <summary>固定サブステップの基準となるフレームレート。実行時は 15 以上に制限する。</summary>
        [SerializeField]
        public int _StabilizationFrameRate = 60;

        /// <summary>角度制限を使うか。</summary>
        public bool _UseLimitAngles = false;
        /// <summary>親子のボーンがなす角の上限（度）。負の値は制限なし。</summary>
        public int _LimitAngle = -1;
        /// <summary>角度制限の基準を、親ボーンの現在の向きではなく元のアニメーション姿勢の向きにするか。</summary>
        public bool _LimitFromRoot = false;
        /// <summary>角度制限の効き具合の深さ別カーブ（0..1）。</summary>
        public AnimationCurve _LimitPowerCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 1.0f), new Keyframe(1.0f, 1.0f) });

        /// <summary>末端のポイントに擬似的な波の揺れを加えるか。</summary>
        public bool _IsFakeWave = false;
        /// <summary>擬似波の速さに掛ける実行時の倍率。シリアライズしない。</summary>
        [NonSerialized]
        public float _FakeWaveSpeedScale = 1.0f;
        /// <summary>擬似波の振幅に掛ける実行時の倍率。シリアライズしない。</summary>
        [NonSerialized]
        public float _FakeWavePowerScale = 1.0f;

        /// <summary>擬似波の速さ。</summary>
        public float _FakeWaveSpeed = 10.0f;
        /// <summary>擬似波の振幅。</summary>
        public float _FakeWavePower = 0.05f;
        /// <summary>擬似波の振幅の深さ別カーブ。</summary>
        public AnimationCurve _FakeWavePowerCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 0.0f), new Keyframe(1.0f, 1.0f) });
        /// <summary>擬似波の位相のずれの深さ別カーブ。</summary>
        public AnimationCurve _FakeWaveFreqCurve = new AnimationCurve(new Keyframe[] { new Keyframe(0.0f, 0.0f), new Keyframe(1.0f, 2.0f) });

        float _RestDeltaTime;
        // このフレームで受理した時間。ExecuteSimulation が 1 回だけ消費する。
        private SkirtClockInput _clockInput;
        private SkirtRuntimeClockSample _runtimeClock;
        private SkirtResetCompletion _resetCompletion;
        private int _poseSnapInitGeneration, _poseSnapFitGeneration;
        private float _initialDelta;
        private L1Time _clock;
        private SkirtTimelineConsumer _timeline;
        private L1History _history;

        /// <summary>診断履歴の記録を有効にする。</summary>
        internal void EnableTrace()
        {
            SkirtPipelineDiagnostics.Capture.Attach(ref _history);
        }

        /// <summary>L1 診断の集計と Timeline 操作の消費状況を <paramref name="sb"/> へ追記する。</summary>
        internal void AppendTrace(System.Text.StringBuilder sb)
        {
            _Job.AppendTrace(sb, _history);
            if (_history == null) return;
            var ops = SpcrSkirtTimeline.OperationSnapshot;
            sb.AppendLine($"      Timeline operations scene={_timeline.SceneGeneration}/{ops.SceneGeneration} action={_timeline.LastConsumedActionSeq}/{ops.LatestActionSeq} stop={_timeline.LastConsumedStopSeq}/{ops.LatestStopSeq} (consumed/latest) latest={ops.LatestKind} {ops.StartTime:F3}->{ops.TargetTime:F3}s pendingStop={_timeline.HasPendingStop(ops)} scrub={_timeline.ScrubActive}");
        }

        /// <summary>
        /// 同じ Controller に属する L2 の時間を記録する領域を、現在のフレームと Job の初期化世代に合わせて返す。
        /// 指定したセッションの履歴がなければ null。診断が有効な間だけ呼ぶこと。
        /// </summary>
        internal SkirtLayerClock OpenLayerClock(int session)
        {
            if (_history == null || _history.Session != session) return null;
            _history.Clock.BeginL2(_Job.InitializationGeneration, Time.frameCount);
            return _history.Clock;
        }

        /// <summary>指定フレームの L1 と L2 の時間を突き合わせて確定する。診断が有効な間、L2 の処理が終わった後に呼ぶこと。</summary>
        /// <param name="session">確定するセッション番号。別セッションの履歴には影響しない。</param>
        /// <param name="frame">確定するフレーム番号。</param>
        /// <param name="warmingUp">L1 / L2 共通のウォームアップ中か。</param>
        internal void CommitLayerClock(int session, int frame, bool warmingUp)
        {
            _history?.Clock.Commit(session, frame, warmingUp);
        }

        /// <summary>診断が有効で Job が初期化済みの場合に、1 回の呼び出しの記録を開始する。</summary>
        private void BeginTrace(L1Kind kind)
        {
            if (_history == null || !_Job.IsInitialized) return;
            var call = _history.Begin(Time.frameCount, GetInstanceID(), _Job.InitializationGeneration,
                (int)ExecutionOrder, kind);
            _Job.BeginTrace(_history, call, _clock);
        }

        /// <summary>診断用の時間情報を初期化し、ワープ・一時停止・録画などの要因を記録する。</summary>
        private void StartClock()
        {
            _clock = new L1Time
            {
                Before = _RestDeltaTime, After = _RestDeltaTime, Initial = _initialDelta,
                Input = Time.deltaTime, Scaled = Time.deltaTime * _TimeScale
            };
            _initialDelta = 0;
            if (_warp.Pending) _clock.Reasons |= L1Reason.Warp;
            if (_IsPaused) _clock.Reasons |= L1Reason.Paused;
            if (_clock.Scaled <= 0) _clock.Reasons |= L1Reason.StoppedClock;
            if (Time.captureFramerate > 0)
            {
                _clock.Reasons |= L1Reason.Recording;
                if (_UseExactCaptureStep) _clock.Reasons |= L1Reason.ExactCapture;
            }
        }

        /// <summary>計算を省略した呼び出しを、その理由とともに記録する。</summary>
        private void RecordSkip(L1Reason reason)
        {
            _clock.Reasons |= reason;
            _clock.After = _RestDeltaTime;
            BeginTrace(L1Kind.Normal);
            _Job.SkipTrace(_grabPins);
        }

        /// <summary>このフレームの L1 の実行結果を、診断の有無に関係なく L2 へ公開する。</summary>
        private void PublishRuntimeClock(SkirtRuntimeClockKind kind, float seconds)
        {
            _runtimeClock.Publish(kind, Time.frameCount, _Job.InitializationGeneration, seconds);
        }

        /// <summary>同じフレームでリセットが完了済みのため、時間の加算・シミュレーション・ボーンへの反映を行わないか。</summary>
        private bool IsSuppressedByReset => _resetCompletion.Suppresses(Time.frameCount, _Job.InitializationGeneration);

        /// <summary>Job の初期化や解放に伴い、以前の状態に属する時計・リセット完了・ワープ要求を失効させる。</summary>
        private void InvalidateRuntimeClock()
        {
            _clockInput = default(SkirtClockInput);
            _runtimeClock.Invalidate();
            _resetCompletion.Clear();
            _warp.Clear();
        }

        /// <summary>L1 が直近に公開した時間。L2 はフレーム番号と世代を照合してから使うこと。</summary>
        internal SkirtRuntimeClockSample RuntimeClockSample => _runtimeClock;
        /// <summary>Job の現在の初期化世代。</summary>
        internal int JobInitializationGeneration => _Job.InitializationGeneration;
        float _DelayTime;
        SkirtWarpState _warp;
        SPCRJointDynamicsJob _Job = new SPCRJointDynamicsJob();
        private readonly SPCRJointDynamicsJob.GrabPinR[] _grabPins = new SPCRJointDynamicsJob.GrabPinR[SPCRJointDynamicsJob.MaxGrabPins];

        /// <summary>同時に使える Grab ピンのスロット数。</summary>
        public const int MaxGrabPins = SPCRJointDynamicsJob.MaxGrabPins;

        /// <summary>最初の <c>OnEnable</c> での自動起動を見送り、明示的な <see cref="ActivateRuntime()"/> を待つか。</summary>
        public bool _DeferAutoInitialize = true;
        /// <summary>固定フレームレート録画中に、1 フレームの時間を余らせず正確に進めるか。</summary>
        public bool _UseExactCaptureStep = true;
        /// <summary>1 フレームで処理するサブステップ数の上限倍率（<see cref="_SubSteps"/> に対する比）。超過分は、回数を増やさずサブステップ幅を広げて処理する。</summary>
        public int _MaxLoopCount = 2;
        /// <summary>1 フレームで受け付ける経過時間の上限（秒）。正確な録画ステップでは適用しない。</summary>
        public float _MaxDeltaTime = 0.05f;
        /// <summary>姿勢の急変やワープを検出したときに自動で Settle を行うか。</summary>
        public bool _AutoSettleOnPoseSnap = true;
        /// <summary>Settle の反復回数。</summary>
        public int _SettleSteps = 24;
        /// <summary>Settle の太もも持ち上げで、追加の持ち上げ量を決める角度（度）。</summary>
        public float _SettleFlareAngleDeg = 30.0f;
        /// <summary>Settle 中の移動量に掛ける減衰率。</summary>
        public float _SettleDamping = 0.82f;
        /// <summary>姿勢の急変とみなす、ルートまたは監視カプセルの中心の移動距離。0 以下は判定しない。</summary>
        public float _PoseSnapRootDistance = 0.25f;
        /// <summary>姿勢の急変とみなすルートの回転角（度）。0 以下は判定しない。</summary>
        public float _PoseSnapRootAngleDeg = 50.0f;
        /// <summary>姿勢の急変とみなすカプセル軸の回転角（度）。0 以下は判定しない。</summary>
        public float _PoseSnapColliderAngleDeg = 55.0f;
        private SkirtControllerRuntimeState _runtimeLifecycle;
        private bool _awaitingEarlyUpdate = false;
        private bool _settledThisFrame = false;

        /// <summary>現在のコライダー半径の倍率（0..1）。</summary>
        public float CurrentCollisionScale => _CollisionScale;
        /// <summary>Settle またはリセットを完了した回数を表す世代番号。変化を L2 が検出し、残留変形をリセットする。</summary>
        public int SettleGeneration { get; private set; }
        /// <summary>Job に登録されている拘束の数。</summary>
        public int ActiveConstraintCount => _Job.ConstraintCount;
        /// <summary>Job が初期化済みか。</summary>
        public bool IsJobInitialized => _Job.IsInitialized;
        /// <summary>ランタイムが稼働中か。</summary>
        public bool IsRuntimeActive => _runtimeLifecycle.IsActive;
        /// <summary>まだサブステップとして処理していない残り時間（秒）。</summary>
        public float RestDeltaTime => _RestDeltaTime;
        /// <summary>ランタイムのライフサイクル状態のコピー。</summary>
        public SkirtControllerRuntimeState RuntimeLifecycleState => _runtimeLifecycle;
        /// <summary>Job の状態を表すデバッグ用の文字列を返す。</summary>
        public string GetJobDebugTelemetry() => _Job.GetDebugTelemetry();

        /// <summary>ポイントが 1 件以上あり、すべて null でないか。</summary>
        public bool HasValidPoints()
        {
            if (_PointTbl == null || _PointTbl.Length == 0) return false;
            for (int i = 0; i < _PointTbl.Length; ++i)
            {
                if (_PointTbl[i] == null) return false;
            }
            return true;
        }

        /// <summary>指定番号のコライダーの寸法・摩擦・有効状態などを、再初期化せずに更新する。</summary>
        /// <param name="index">コライダー番号。</param>
        /// <param name="radius">-Y 側の端の半径。</param>
        /// <param name="height">カプセルの軸の長さ（球なら 0）。</param>
        /// <param name="friction">摩擦係数。</param>
        /// <param name="isInverse">内外を反転したコライダーか。</param>
        /// <param name="forceType">面衝突時の押し出し方向の強制方法。</param>
        /// <param name="enabled">このグループで有効にするか。</param>
        /// <param name="radiusTailScale">+Y 側の端の半径倍率。</param>
        /// <param name="selfHand">自キャラの手を表すビット。手以外は 0。</param>
        public void UpdateColliderRuntimeParams(int index, float radius, float height, float friction, bool isInverse, SPCRJointDynamicsCollider.ColliderForce forceType, bool enabled, float radiusTailScale = 1.0f, int selfHand = 0)
        {
            _Job.UpdateColliderParams(index, radius, height, friction, isInverse, forceType, enabled, radiusTailScale, selfHand);
        }

        /// <summary>
        /// 共有プールの再フィットで変わった形状が反映された後、姿勢急変の観測基準を 1 回だけ合わせ直す。
        /// 同じ世代の 2 回目以降の呼び出しは何もしない。
        /// </summary>
        /// <param name="initGeneration">プールの初期化世代。</param>
        /// <param name="fitGeneration">プールの形状フィット世代。</param>
        internal void SyncPoseSnapFitGeneration(int initGeneration, int fitGeneration)
        {
            if (_poseSnapInitGeneration == initGeneration && _poseSnapFitGeneration == fitGeneration) return;
            _poseSnapInitGeneration = initGeneration;
            _poseSnapFitGeneration = fitGeneration;
            _Job.RefreshPoseSnapColliderBaselines();
        }

        /// <summary>ライフサイクル状態機械（<see cref="SkirtControllerRuntimeState"/>）から Controller を操作するためのアダプタ。</summary>
        private struct ControllerRuntimeHost : ISkirtControllerRuntimeHost
        {
            private readonly SPCRJointDynamicsController _owner;

            /// <summary>操作対象の Controller を指定して生成する。</summary>
            public ControllerRuntimeHost(SPCRJointDynamicsController owner)
            {
                _owner = owner;
            }

            /// <summary>全ポイントとルートの Transform が有効か。</summary>
            public bool HasValidPointsAndRoot()
            {
                return _owner.HasValidPoints() && _owner._RootTransform != null;
            }

            /// <summary>未記録のポイントについて、現在のローカル姿勢を初期姿勢として記録する。</summary>
            public void CaptureInitialPointLocalsIfNeeded()
            {
                var pts = _owner._PointTbl;
                if (pts == null) return;
                for (int i = 0; i < pts.Length; ++i)
                {
                    var pt = pts[i];
                    if (pt != null && !pt._HasCapturedInitialLocal)
                    {
                        pt._LocalScale = pt.transform.localScale;
                        pt._LocalPosition = pt.transform.localPosition;
                        pt._LocalRotation = pt.transform.localRotation;
                        pt._HasCapturedInitialLocal = true;
                    }
                }
            }

            /// <summary>GameObject 自身が有効か。</summary>
            public bool IsGameObjectActiveSelf => _owner.gameObject.activeSelf;
            /// <summary>親階層を含めて GameObject が有効か。</summary>
            public bool IsActiveInHierarchy => _owner.gameObject.activeInHierarchy;
            /// <summary>コンポーネントが有効か。</summary>
            public bool IsComponentEnabled => _owner.enabled;

            /// <summary>GameObject の有効状態を設定する。</summary>
            public void SetGameObjectActive(bool active)
            {
                _owner.gameObject.SetActive(active);
            }

            /// <summary>コンポーネントの有効状態を設定する。</summary>
            public void SetComponentEnabled(bool enabled)
            {
                _owner.enabled = enabled;
            }

            /// <summary>Job を初期化する。成功時は true。</summary>
            public bool TryInitializeJobCore()
            {
                return _owner.TryInitializeJobCore();
            }

            /// <summary>Job を解放する。</summary>
            public void UninitializeJobCore()
            {
                _owner.UninitializeAll();
            }

            /// <summary>未処理の残り時間を 0 に戻す。</summary>
            public void ResetRestDeltaTimeToZero()
            {
                _owner._RestDeltaTime = 0.0f;
                _owner._initialDelta = 0;
            }

            /// <summary>起動フレームの経過時間を未処理の残り時間へ加える。</summary>
            public void AccumulateInitialRestDeltaTime()
            {
                float delta = Time.deltaTime * _owner._TimeScale;
                _owner._RestDeltaTime += delta;
                if (SkirtPipelineDiagnostics.Enabled) _owner._initialDelta = delta;
            }

            /// <summary>フェードや待ち時間など、起動時の時間状態を初期化する。</summary>
            public void ResetActivationTimingState()
            {
                _owner.ResetActivationTimingState();
            }

            /// <summary>Job マネージャーへ登録する。</summary>
            public void PushToJobManager()
            {
                SPCRJointDynamicsJobManager.Push(_owner);
            }

            /// <summary>Job マネージャーから登録を解除する。</summary>
            public void PopFromJobManager()
            {
                SPCRJointDynamicsJobManager.Pop(_owner);
            }
        }

        /// <summary>残り時間を戻さずにランタイムを起動する。</summary>
        public void ActivateRuntime()
        {
            ActivateRuntime(resetRestDeltaTime: false);
        }

        /// <summary>ランタイムを起動する。稼働中の場合は再初期化しない。</summary>
        /// <param name="resetRestDeltaTime">未処理の残り時間を 0 に戻すか。</param>
        /// <returns>呼び出し後に稼働中なら true。</returns>
        public bool ActivateRuntime(bool resetRestDeltaTime)
        {
            var host = new ControllerRuntimeHost(this);
            _runtimeLifecycle.TryStart(
                ref host,
                forceReinit: false,
                resetRestDeltaTime: resetRestDeltaTime,
                fromOnEnable: false,
                deferAutoInitialize: _DeferAutoInitialize);
            return _runtimeLifecycle.IsActive;
        }

        /// <summary>稼働中でも一度停止してから、ランタイムを再初期化する。起動に成功したら true。</summary>
        public bool ForceReinitializeRuntime()
        {
            var host = new ControllerRuntimeHost(this);
            return _runtimeLifecycle.TryStart(
                ref host,
                forceReinit: true,
                resetRestDeltaTime: false,
                fromOnEnable: false,
                deferAutoInitialize: _DeferAutoInitialize) == SkirtControllerStartResult.Activated;
        }

        /// <summary>Studio の FK が有効な間、ランタイムを停止して自動再開を防ぐ。</summary>
        public void PauseRuntimeForFk()
        {
            var host = new ControllerRuntimeHost(this);
            _runtimeLifecycle.PauseForFk(ref host);
            _awaitingEarlyUpdate = false;
            _settledThisFrame = false;
        }

        /// <summary>FK による一時停止から復帰する。呼び出し後に稼働中なら true。</summary>
        public bool ResumeRuntimeFromFk()
        {
            var host = new ControllerRuntimeHost(this);
            var res = _runtimeLifecycle.ResumeFromFk(ref host, _DeferAutoInitialize);
            return res == SkirtControllerStartResult.Activated || _runtimeLifecycle.IsActive;
        }

        /// <summary>ランタイムを停止して登録を解除する。</summary>
        public void DeactivateRuntime()
        {
            var host = new ControllerRuntimeHost(this);
            _runtimeLifecycle.Deactivate(ref host);
            _awaitingEarlyUpdate = false;
            _settledThisFrame = false;
        }

        /// <summary>
        /// 必須の参照が揃っているかを検査し、不備があればログへ出力して false を返す。
        /// 開発ビルドとエディタでは、欠落したコンポーネントや範囲外の拘束も検査する。
        /// </summary>
        public bool RunValidityChecks()
        {
            var HEAD = "SPCR_DATA_ERROR [[" + gameObject.name + "(" + Name + ") ]]: ";
            if (_RootTransform == null)
            {
                Debug.LogError(HEAD + "_RootTransform is Null!!!");
                return false;
            }
            for (int i = 0; i < _PointTbl.Length; ++i)
            {
                if (_PointTbl[i] == null)
                {
                    Debug.LogError(HEAD + "_PointTbl[" + i + "] is Null!!!");
                    return false;
                }
            }
            for (int i = 0; i < _ColliderTbl.Length; ++i)
            {
                if (_ColliderTbl[i] == null)
                {
                    Debug.LogError(HEAD + "_ColliderTbl[" + i + "] is null!!!");
                    return false;
                }
            }
#if DEVELOPMENT_BUILD || UNITY_EDITOR

            for (int i = 0; i < _RootPointTbl.Length; ++i)
            {
                if (_RootPointTbl[i] == null)
                {
                    Debug.LogError(HEAD + "_RootPointTbl[" + i + "] is Null!!!");
                    return false;
                }
                foreach (var c in _RootPointTbl[i].gameObject.GetComponents<Component>())
                {
                    if (c == null)
                    {
                        Debug.LogError(HEAD + "_RootPointTbl[" + i + "] is Missing!!!");
                        return false;
                    }
                }
            }
            for (int i = 0; i < _PointTbl.Length; ++i)
            {
                if (_PointTbl[i] == null)
                {
                    Debug.LogError(HEAD + "_PointTbl[" + i + "] is Null!!!");
                    return false;
                }
                foreach (var c in _PointTbl[i].gameObject.GetComponents<Component>())
                {
                    if (c == null)
                    {
                        Debug.LogError(HEAD + "_PointTbl[" + i + "] is Missing!!!");
                        return false;
                    }
                }
            }
            for (int i = 0; i < _ColliderTbl.Length; ++i)
            {
                if (_ColliderTbl[i] == null)
                {
                    Debug.LogError(HEAD + "_ColliderTbl[" + i + "] is null!!!");
                    return false;
                }
                foreach (var c in _ColliderTbl[i].gameObject.GetComponents<Component>())
                {
                    if (c == null)
                    {
                        Debug.LogError(HEAD + "_ColliderTbl[" + i + "] is Missing!!!");
                        return false;
                    }
                }
            }
            for (int i = 0; i < _PointGrabberTbl.Length; ++i)
            {
                if (_PointGrabberTbl[i] == null)
                {
                    Debug.LogError(HEAD + "_PointGrabberTbl[" + i + "] is null!!!");
                    return false;
                }
                foreach (var c in _PointGrabberTbl[i].gameObject.GetComponents<Component>())
                {
                    if (c == null)
                    {
                        Debug.LogError(HEAD + "_PointGrabberTbl[" + i + "] is Missing!!!");
                        return false;
                    }
                }
            }
            for (int i = 0; i < _PlaneLimitterTbl.Length; ++i)
            {
                if (_PlaneLimitterTbl[i] == null)
                {
                    Debug.LogError(HEAD + "_PlaneLimitterTbl[" + i + "] is null!!!");
                    return false;
                }
                foreach (var c in _PlaneLimitterTbl[i].gameObject.GetComponents<Component>())
                {
                    if (c == null)
                    {
                        Debug.LogError(HEAD + "_PlaneLimitterTbl[" + i + "] is Missing!!!");
                        return false;
                    }
                }
            }

            foreach (var c in _ConstraintsStructuralVertical)
            {
                if (!_PointTbl.Contains(c._PointA) || !_PointTbl.Contains(c._PointB))
                {
                    Debug.LogError(HEAD + "_ConstraintsStructuralVertical is Invalid!!!");
                    return false;
                }
            }
            foreach (var c in _ConstraintsStructuralHorizontal)
            {
                if (!_PointTbl.Contains(c._PointA) || !_PointTbl.Contains(c._PointB))
                {
                    Debug.LogError(HEAD + "_ConstraintsStructuralHorizontal is Invalid!!!");
                    return false;
                }
            }
            foreach (var c in _ConstraintsShear)
            {
                if (!_PointTbl.Contains(c._PointA) || !_PointTbl.Contains(c._PointB))
                {
                    Debug.LogError(HEAD + "_ConstraintsShear is Invalid!!!");
                    return false;
                }
            }
            foreach (var c in _ConstraintsBendingVertical)
            {
                if (!_PointTbl.Contains(c._PointA) || !_PointTbl.Contains(c._PointB))
                {
                    Debug.LogError(HEAD + "_ConstraintsBendingVertical is Invalid!!!");
                    return false;
                }
            }
            foreach (var c in _ConstraintsBendingHorizontal)
            {
                if (!_PointTbl.Contains(c._PointA) || !_PointTbl.Contains(c._PointB))
                {
                    Debug.LogError(HEAD + "_ConstraintsBendingHorizontal is Invalid!!!");
                    return false;
                }
            }

            foreach (var c in _surfaceFacePoints)
            {
                if (!_PointTbl.Contains(c.PointA) || !_PointTbl.Contains(c.PointB) || !_PointTbl.Contains(c.PointC) || !_PointTbl.Contains(c.PointD))
                {
                    Debug.LogError(HEAD + "_surfaceFacePoints is Invalid!!!");
                    return false;
                }
            }
#endif//DEVELOPMENT_BUILD || UNITY_EDITOR

            return true;
        }

        /// <summary>重力加速度を、再初期化せずに変更する。</summary>
        public void SetGravityInPlace(Vector3 gravity)
        {
            _Gravity = gravity;
            if (!_Job.IsInitialized) return;
            _Job.SetGravityInPlace(gravity);
        }

        /// <summary>横方向の伸び剛性を、再初期化せずに変更する。0..1 に制限し、非有限値は 0.65 とする。</summary>
        public void SetHorizontalTensionInPlace(float value)
        {
            _HorizontalTension = float.IsNaN(value) || float.IsInfinity(value) ? 0.65f : Mathf.Clamp01(value);
            _Job.SetHorizontalTensionInPlace(_HorizontalTension);
        }

        /// <summary>横方向の縮み剛性を、再初期化せずに変更する。0..1 に制限し、非有限値は 0.45 とする。</summary>
        public void SetHorizontalCompressionInPlace(float value)
        {
            _HorizontalCompression = float.IsNaN(value) || float.IsInfinity(value) ? 0.45f : Mathf.Clamp01(value);
            _Job.SetHorizontalCompressionInPlace(_HorizontalCompression);
        }

        /// <summary>Grab 全体の最大到達倍率（1..1.3）と横方向の伝播ホップ数（0..3）を設定する。</summary>
        public void SetGrabGlobalTuning(float maxReachScale, int spreadHops)
        {
            _GrabMaxReachScale = float.IsNaN(maxReachScale) || float.IsInfinity(maxReachScale)
                ? 1.05f : Mathf.Clamp(maxReachScale, 1f, 1.3f);
            _GrabSpreadHops = Mathf.Clamp(spreadHops, 0, 3);
            _Job.SetGrabGlobalTuning(_GrabMaxReachScale, _GrabSpreadHops);
        }

        /// <summary>公開済みの Grab ピンの入力目標と解決後の目標を取得する。</summary>
        /// <param name="slot">スロット番号。</param>
        /// <param name="rawTarget">補間後の入力目標位置。</param>
        /// <param name="resolvedTarget">到達範囲と接触を反映した目標位置。</param>
        /// <param name="valid">ピンが有効か。</param>
        /// <param name="allowPreviousFrame">前フレームに公開した結果も許可するか。</param>
        /// <returns>利用できる結果がある場合は true。</returns>
        public bool TryGetGrabPinDebugInfo(int slot, out Vector3 rawTarget, out Vector3 resolvedTarget,
            out bool valid, bool allowPreviousFrame = false)
        {
            return _Job.TryGetGrabPinDebugInfo(slot, out rawTarget, out resolvedTarget, out valid, allowPreviousFrame);
        }

        /// <summary>Grab の計算結果を公開するたびに進む世代番号。</summary>
        public int GrabGeneration => _Job.GrabGeneration;
        /// <summary>一時停止中のフレームで、指定スロットの Grab が保持されているか。</summary>
        public bool HasHeldGrab(int slot) => _Job.HasHeldGrab(slot);
        /// <summary>接触の補正で解消しきれなかった最大の食い込み量。</summary>
        public float ContactResidual => _Job.ContactResidual;
        /// <summary>縦方向の許容長を超えた最大の伸び量。</summary>
        public float VerticalResidual => _Job.VerticalResidual;
        /// <summary>角度制限が働いた回数。</summary>
        public int AngleHitCount => _Job.AngleHitCount;
        /// <summary>角度制限で回転軸が定まらず、代替軸を使った回数。</summary>
        public int AngleFallbackCount => _Job.AngleFallbackCount;
        /// <summary>角度制限の対象となったボーンの、補正前の最大角度（度）。</summary>
        public float MaxAngleBefore => _Job.MaxAngleBefore;
        /// <summary>角度制限によるポイントの最大移動量。</summary>
        public float MaxAngleShift => _Job.MaxAngleShift;
        /// <summary>拘束の緩和後の、縦方向の最大超過量。</summary>
        public float VResAfterRelax => _Job.VResAfterRelax;
        /// <summary>RingAntiTwist 適用後の、縦方向の最大超過量。</summary>
        public float VResAfterRing => _Job.VResAfterRing;
        /// <summary>角度制限後の、縦方向の最大超過量。</summary>
        public float VResAfterAngle => _Job.VResAfterAngle;
        /// <summary>最終接触後の、縦方向の最大超過量。</summary>
        public float VResAfterContact => _Job.VResAfterContact;
        /// <summary>速度の再構築で求めた最大の速さ。</summary>
        public float MaxReconstructedSpeed => _Job.MaxReconstructedSpeed;
        /// <summary>コライダーに阻まれて適用できなかった可動範囲制限の最大超過量。</summary>
        public float MovableLimitResidual => _Job.MovableLimitResidual;
        /// <summary>Grab ピンの目標と実際の位置の最大誤差。</summary>
        public float GrabResidual => _Job.GrabResidual;

        /// <summary>指定したポイントを元のアニメーション姿勢へ寄せる割合を設定する。1 で完全に元の姿勢になる。</summary>
        public void SetPointDynamicsRatio(int Index, float Ratio)
        {
            if (!isActiveAndEnabled) return;

            if ((Index < 0) || (Index >= _PointTbl.Length))
            {
#if DEVELOPMENT_BUILD || UNITY_EDITOR
                UnityEngine.Debug.Log("SetPointDynamicsRatio( " + Index + " ) <<< INVALID Index >>> " + gameObject.name + " [" + Name + "]");
#endif//DEVELOPMENT_BUILD || UNITY_EDITOR
                return;
            }

            _Job.SetPointDynamicsRatio(Index, Ratio);
        }

        /// <summary>
        /// ワープを要求する。自動 Settle が有効なら Settle を行い、無効ならルートの移動と回転を全体の移動として吸収する。
        /// 停止中の要求は 1 件にまとめて保持し、リセットや再初期化で失効させる。
        /// </summary>
        public void Warp()
        {
            _warp.Request();
        }

        /// <summary>Grab ピンを設定する。ポイントや重みが無効な場合は、そのスロットを解除する。</summary>
        /// <param name="slotIndex">スロット番号。</param>
        /// <param name="pointIndex">固定するポイントの番号。負値で解除。</param>
        /// <param name="targetPosition">目標のワールド位置。</param>
        /// <param name="weight">固定の強さ（0..1）。1 で完全固定。</param>
        /// <param name="releaseHardnessScale">Grab の影響範囲で、元の姿勢へ戻す硬さに掛ける倍率（0..1）。</param>
        /// <param name="selfHand">つかんでいる自キャラの手を表すビット。対応する手のコライダーとは衝突しない。</param>
        /// <param name="targetId">目標の識別番号。変わった場合は前回のピン状態を破棄する。</param>
        public void SetGrabPin(int slotIndex, int pointIndex, Vector3 targetPosition, float weight, float releaseHardnessScale, int selfHand = 0, int targetId = 0)
        {
            if (slotIndex < 0 || slotIndex >= _grabPins.Length) return;

            var pin = new SPCRJointDynamicsJob.GrabPinR();
            if (pointIndex >= 0 && _PointTbl != null && pointIndex < _PointTbl.Length &&
                _PointTbl[pointIndex] != null && !_PointTbl[pointIndex]._IsFixed && weight > 0 &&
                !float.IsInfinity(weight) && !float.IsNaN(releaseHardnessScale) && !float.IsInfinity(releaseHardnessScale))
            {
                pin.Active = 1;
                pin.SelfHand = selfHand;
                pin.TargetId = targetId;
                pin.PointIndex = pointIndex;
                pin.TargetPosition = targetPosition;
                pin.Weight = Mathf.Clamp01(weight);
                pin.ReleaseHardnessScale = Mathf.Clamp01(releaseHardnessScale);
            }
            _Job.InvalidatePin(slotIndex, _grabPins[slotIndex], pin);
            _grabPins[slotIndex] = pin;
        }

        /// <summary>全スロットの Grab ピンを解除する。</summary>
        public void ClearGrabPins()
        {
            for (int i = 0; i < _grabPins.Length; ++i)
            {
                SetGrabPin(i, -1, Vector3.zero, 0, 0);
            }
        }

        /// <summary>現在の姿勢に合わせて布を即座に落ち着かせる（Settle）。</summary>
        /// <param name="overrideSteps">反復回数。0 以下なら設定値を使う。</param>
        public void SettlePhysics(int overrideSteps = -1)
        {
            SettlePhysics(overrideSteps, L1Reason.Explicit);
        }

        /// <summary>Settle を実行し、診断へ理由を記録する。未処理の残り時間とワープ要求は消去する。</summary>
        internal void SettlePhysics(int overrideSteps, L1Reason reason)
        {
            if (!_Job.IsInitialized || _RootTransform == null) return;
            if (SkirtPipelineDiagnostics.Enabled)
            {
                if (reason == L1Reason.Initial || reason == L1Reason.Explicit) StartClock();
                L1SettleFollowUp followUp = _timeline.ClassifySettle(reason);
                _clock.Reasons |= reason;
                if (followUp == L1SettleFollowUp.PostActionRecheck) _clock.Reasons |= L1Reason.PostActionRecheck;
                _clock.After = _clock.Seconds = 0;
                _clock.Steps = 0;
                BeginTrace(L1Kind.Settle);
                _history?.CountSettle(reason, followUp);
            }
            if (_pendingConstraintLengthRefresh) RefreshConstraintLengthsInPlace();
            _Job.SetGrabPins(_grabPins);
            _Job.DisableUnbury = _DisableSettleUnbury;
            _Job.Settle(
                _RootTransform,
                overrideSteps > 0 ? overrideSteps : _SettleSteps,
                _SettleFlareAngleDeg,
                _SettleDamping,
                1f / (Mathf.Max(15, _StabilizationFrameRate) * Mathf.Max(1, _SubSteps)),
                _IsEnableSurfaceCollision,
                _CollisionScale,
                _Relaxation,
                _IsLoopRootPoints ? _RingAntiTwist : 0.0f);

            _RestDeltaTime = 0.0f;
            _warp.Clear();
            SettleGeneration++;
            PublishRuntimeClock(SkirtRuntimeClockKind.Settle, 0.0f);
        }

        void Awake()
        {
            for (int i = 0; i < _PointTbl.Length; ++i)
            {
                var pt = _PointTbl[i];
                if (pt != null && !pt._HasCapturedInitialLocal)
                {
                    pt._LocalScale = pt.transform.localScale;
                    pt._LocalPosition = pt.transform.localPosition;
                    pt._LocalRotation = pt.transform.localRotation;
                    pt._HasCapturedInitialLocal = true;
                }
            }

            RunValidityChecks();
        }

        void OnEnable()
        {
            var host = new ControllerRuntimeHost(this);
            _runtimeLifecycle.TryStart(
                ref host,
                forceReinit: false,
                resetRestDeltaTime: false,
                fromOnEnable: true,
                deferAutoInitialize: _DeferAutoInitialize);
        }

        void OnDisable()
        {
            DeactivateRuntime();
        }

        void OnDestroy()
        {
            DeactivateRuntime();
        }

        /// <summary>Update 段階で、ボーンを初期ローカル姿勢へ戻す。</summary>
        public void InitializeBonePose()
        {
            if (!isActiveAndEnabled) return;

            _awaitingEarlyUpdate = false;
            _Job.TransformInitialize();
        }

        /// <summary>ボーン姿勢の初期化の完了を待つ。</summary>
        public void WaitInitializeBoneJobs()
        {
            if (!isActiveAndEnabled) return;

            _Job.WaitInitialize();
        }

        /// <summary>
        /// 経過時間を受理してフェード・リセット待ちを更新した後、アニメーション適用後のボーン位置を取得する。
        /// 同じフレームでリセットが完了している場合は、時間を加算しない。
        /// </summary>
        public void GetCurrentBoneTransform()
        {
            if (!isActiveAndEnabled)
            {
                PublishRuntimeClock(SkirtRuntimeClockKind.Skipped, 0.0f);
                return;
            }
            if (SkirtPipelineDiagnostics.Enabled) StartClock();
            if (_awaitingEarlyUpdate)
            {
                PublishRuntimeClock(SkirtRuntimeClockKind.Skipped, 0.0f);
                if (SkirtPipelineDiagnostics.Enabled) RecordSkip(L1Reason.Early);
                return;
            }

            _clockInput = SkirtStepClock.Accept(Time.deltaTime, _TimeScale, _MaxDeltaTime,
                _IsPaused, _UseExactCaptureStep, Time.captureFramerate);
            if (SkirtPipelineDiagnostics.Enabled) _clock.Accept(_clockInput);
            if (IsSuppressedByReset)
            {
                DiscardInputForReset(_RestDeltaTime + _clockInput.Accepted);
                return;
            }
            // 停止中は受理時間が 0 になるため、フェードとリセット待ちも進まない。
            float DeltaTime = _clockInput.Accepted;

            switch (_eFade)
            {
            case eFade.In:
                _FadeBlendRatio = 1.0f - _FadeSec / _FadeSecLength;
                _FadeSec += DeltaTime;
                if (_FadeSec >= _FadeSecLength)
                {
                    _eFade = eFade.None;
                    _FadeBlendRatio = 0.0f;
                }
                break;
            case eFade.Out:
                _FadeBlendRatio = _FadeSec / _FadeSecLength;
                _FadeSec += DeltaTime;
                if (_FadeSec >= _FadeSecLength)
                {
                    _eFade = eFade.None;
                    _FadeBlendRatio = 1.0f;
                }
                break;
            }

            if (_DelayTime > 0.0f)
            {
                _DelayTime -= DeltaTime;
                if (_DelayTime > 0.0f)
                {
                    PublishRuntimeClock(SkirtRuntimeClockKind.Skipped, 0.0f);
                    if (SkirtPipelineDiagnostics.Enabled) RecordSkip(L1Reason.Delay);
                    return;
                }
                float discarded = _RestDeltaTime + DeltaTime;
                if (CompleteResetInPlace())
                {
                    DiscardInputForReset(discarded);
                    return;
                }
            }

            _Job.PreSimulation();
        }

        /// <summary>
        /// 物理の状態を現在の姿勢へリセットし、残り時間とワープ要求を失効させて L2 へ通知する。待ち時間の満了と即時リセットで共用する。
        /// 完了したフレームでは、以後の時間の加算・シミュレーション・ボーンへの反映を行わない。
        /// 確定済みの Timeline 操作も同じ姿勢として処理済みにし、未処理の Stop があれば強い再現も適用する。
        /// </summary>
        /// <returns>リセットした場合は true。Job が未初期化の場合は、何も変更せず false。</returns>
        private bool CompleteResetInPlace()
        {
            if (!_Job.IsInitialized || _RootTransform == null) return false;
            if (_timeline.ConsumeWithReset(SpcrSkirtTimeline.OperationSnapshot, _AutoSettleOnPoseSnap))
            {
                UpdateCurrentBlendRatio();
                ApplyStopBaseline();
            }
            CreationConstraintTable();
            _Job.Reset(_ConstraintTable, _grabPins);

            _DelayTime = 0.0f;
            _RestDeltaTime = 0.0f;
            _warp.Clear();
            _settledThisFrame = false;
            SettleGeneration++;
            _resetCompletion.Mark(Time.frameCount, _Job.InitializationGeneration);
            PublishRuntimeClock(SkirtRuntimeClockKind.Reset, 0.0f);
            if (SkirtPipelineDiagnostics.Enabled)
                _history?.Clock.NoteL1Reset(Time.frameCount, _Job.InitializationGeneration);
            return true;
        }

        /// <summary>リセットが完了したフレームの時間を、積分せずに破棄する。</summary>
        /// <param name="discarded">破棄する時間（秒）。</param>
        private void DiscardInputForReset(float discarded)
        {
            _clockInput = default(SkirtClockInput);
            _RestDeltaTime = 0.0f;
            if (!SkirtPipelineDiagnostics.Enabled) return;
            _clock.DiscardForReset(discarded);
            RecordSkip(L1Reason.ResetDiscard);
        }

        /// <summary>設定値・フェード・風の強さから、このフレームのアニメーションへのブレンド率を求める。</summary>
        private void UpdateCurrentBlendRatio()
        {
            _CurrentBlendRatio = (1.0f - _FadeBlendRatio) * (1.0f - _BlendRatio);
            if (_EnableWindForcePowerToAnimationBlendRatio)
            {
                _CurrentBlendRatio *= 1.0f - Mathf.Clamp01(_WindForcePowerToAnimationBlendRatioCurve.Evaluate(_WindForce.magnitude));
            }
            _CurrentBlendRatio = 1.0f - _CurrentBlendRatio;
        }

        /// <summary>
        /// Timeline の Stop を毎回同じ状態から始めるため、擬似波の位相とコライダー半径の倍率を基準値へ戻す。
        /// ブレンド率を求めた後、Settle またはリセットの前に呼ぶこと。通常の姿勢の急変では呼ばない。
        /// </summary>
        private void ApplyStopBaseline()
        {
            _Job.ResetFakeWaveCounter();
            _CollisionScale = SkirtTimelineArbitration.StopCollisionScale(_CurrentBlendRatio, _CollisionReturn_Start);
        }

        /// <summary>
        /// 経過時間をサブステップへ分割してシミュレーションを実行する。
        /// 姿勢の急変・ワープ・Timeline の操作があり、自動 Settle が有効な場合は、代わりに Settle を行う。積分 0 回のフレームでも判定する。
        /// Timeline の Stop だけは、時間倍率 0 で物理の時計が止まっていても処理する。
        /// </summary>
        public void ExecuteSimulation()
        {
            if (!isActiveAndEnabled || _awaitingEarlyUpdate) return;
            if (_DelayTime > 0.0f || IsSuppressedByReset) return;

            _settledThisFrame = false;

            _Job.SetGrabPins(_grabPins);

            UpdateCurrentBlendRatio();

            var timeline = new SkirtTimelineDecision();
            if (_Job.IsInitialized && _RootTransform != null)
                timeline = _timeline.Resolve(SpcrSkirtTimeline.OperationSnapshot, _clockInput.UserPaused, _clockInput.ClockStopped, _AutoSettleOnPoseSnap);
            if (timeline.Consumed && SkirtPipelineDiagnostics.Enabled) _clock.Reasons |= L1Reason.Seek;
            if (timeline.Action == SkirtTimelineAction.SettleStop)
            {
                _clockInput = default(SkirtClockInput);
                ApplyStopBaseline();
                SettlePhysics(-1, L1Reason.Seek);
                _settledThisFrame = true;
                return;
            }
            if (timeline.DropRest)
            {
                if (SkirtPipelineDiagnostics.Enabled) _clock.DiscardRest(_RestDeltaTime);
                _RestDeltaTime = 0.0f;
            }

            SkirtStepPlan plan = SkirtStepClock.Plan(_clockInput, _RestDeltaTime, _StabilizationFrameRate, _SubSteps, _MaxLoopCount);
            _clockInput = default(SkirtClockInput);
            _RestDeltaTime = plan.NextRest;

            if (plan.HasIntegration)
            {
                if (_CurrentBlendRatio < _CollisionReturn_Start)
                {
                    _CollisionScale += _CollisionReturn_Speed * plan.ProcTime;
                }
                else
                {
                    _CollisionScale -= _CollisionReturn_Speed * plan.ProcTime;
                }
                _CollisionScale = Mathf.Clamp01(_CollisionScale);
            }
            if (_pendingConstraintLengthRefresh) RefreshConstraintLengthsInPlace();

            SkirtStepAction action = SkirtTimelineArbitration.ResolveAction(plan, _warp, _AutoSettleOnPoseSnap, timeline);
            L1Reason snap = action == SkirtStepAction.SettleSeek ? L1Reason.Seek : L1Reason.Warp;
            if (action == SkirtStepAction.SettleWarp || action == SkirtStepAction.SettleSeek ||
                (action == SkirtStepAction.CheckPoseSnap && _Job.DetectPoseSnap(
                _RootTransform, _PoseSnapRootDistance, _PoseSnapRootAngleDeg, _PoseSnapColliderAngleDeg, timeline.BypassCooldown, out snap)))
            {
                SettlePhysics(-1, snap);
                _settledThisFrame = true;
                return;
            }

            if (SkirtPipelineDiagnostics.Enabled)
            {
                // Settle へ置き換わらないと確定してから、時間収支を記録する。
                _clock.Process(plan);
                if (snap == L1Reason.Cooldown) _clock.Reasons |= snap;
                BeginTrace(L1Kind.Normal);
            }
            _Job.Simulation(
                _RootTransform,
                _warp.AbsorbsRootMotion ? 0.0f : _RootSlideLimit * plan.ProcTime,
                _warp.AbsorbsRootMotion ? 0.0f : _RootRotateLimit * plan.ProcTime,
                plan.ProcTime,
                plan.ScheduledSteps,
                _WindForce,
                _IsEnableSurfaceCollision,
                _CurrentBlendRatio,
                _IsFakeWave,
                _FakeWaveSpeed * _FakeWaveSpeedScale,
                _FakeWavePower * _FakeWavePowerScale,
                _CollisionScale,
                _Relaxation,
                _IsLoopRootPoints ? _RingAntiTwist : 0.0f);

            if (!_Job.IsInitialized) return;
            PublishRuntimeClock(SkirtRuntimeClockKind.Normal, plan.ProcTime);
            SkirtWarpOutcome warp = _warp.CompleteSimulation(_AutoSettleOnPoseSnap, plan.HasIntegration);
            // 積分後の消費も通るため、ここでは仮記録に留める。積分 0 回と確定したときだけ数える。
            if (warp != SkirtWarpOutcome.None && SkirtPipelineDiagnostics.Enabled)
                _history?.NoteWarpConsumed(_AutoSettleOnPoseSnap, warp == SkirtWarpOutcome.RigidFollowed);
        }

        /// <summary>計算結果をボーンへ適用する。同じフレームで Settle またはリセットが済んでいる場合は適用を省略する。</summary>
        public void ApplySimulationToBoneTransform()
        {
            if (!isActiveAndEnabled || _awaitingEarlyUpdate) return;
            if (_DelayTime > 0.0f || IsSuppressedByReset) return;
            if (_settledThisFrame)
            {
                _settledThisFrame = false;
                return;
            }

            _Job.PostSimulation(_CurrentBlendRatio);
        }

        /// <summary>シミュレーションの完了を待つ。</summary>
        public void WaitBoneTransformJobs()
        {
            if (!isActiveAndEnabled) return;
            if (_DelayTime > 0.0f) return;

            _Job.WaitSimulation();
        }

        /// <summary>スケールのいずれかの成分がほぼ 0 か。</summary>
        private static bool HasNearZeroScale(Vector3 s)
        {
            return Mathf.Abs(s.x) < 1e-3f || Mathf.Abs(s.y) < 1e-3f || Mathf.Abs(s.z) < 1e-3f;
        }

        /// <summary>
        /// 各ポイントの設定と深さ別カーブを評価し、Job へ渡すポイントデータを作る。
        /// 基準位置と親までの長さは、直前に記録した Rest 姿勢の値を使う。
        /// </summary>
        /// <param name="pointTransforms">ポイントの Transform の書き込み先（null 可）。</param>
        /// <param name="movableLimitTargets">現在は使用しない。</param>
        /// <returns>ポイントデータ。null のポイントがあれば null。</returns>
        private SPCRJointDynamicsJob.Point[] BuildPointDataArray(Transform[] pointTransforms, List<Transform> movableLimitTargets)
        {
            var points = new SPCRJointDynamicsJob.Point[_PointTbl.Length];
            for (int i = 0; i < _PointTbl.Length; ++i)
            {
                var src = _PointTbl[i];
                if (src == null) return null;
                var rate = GetDepthRate(src);

                if (pointTransforms != null) pointTransforms[i] = src.transform;

                points[i].Parent = -1;
                points[i].Child = -1;
                points[i].Depth = Mathf.RoundToInt(src._Depth);
                points[i].AppyInvertCollision = src._ApplyInvertCollision ? 1 : 0;
                points[i].Weight = src._IsFixed ? 0.0f : 1.0f;
                points[i].Mass = Math.Max(0.01f, src._Mass * _MassScaleCurve.Evaluate(rate));
                points[i].Resistance = 1.0f - Mathf.Clamp01(_ResistanceCurve.Evaluate(rate) * 0.01f);
                points[i].Hardness = Mathf.Clamp01(_HardnessCurve.Evaluate(rate) * 0.01f);
                float gravityScale = _GravityScaleCurve.Evaluate(rate);
                points[i].Gravity = _Gravity * gravityScale;
                points[i].GravityScale = gravityScale;
                points[i].WindForceScale = _WindForceScaleCurve.Evaluate(rate) * rate;
                points[i].FrictionScale = _FrictionCurve.Evaluate(rate);
                points[i].FakeWavePower = _FakeWavePowerCurve.Evaluate(rate);
                points[i].FakeWaveFreq = _FakeWaveFreqCurve.Evaluate(rate);
                points[i].BoneAxis = src._BoneAxis;
                Transform parentTr = src._RefParentPoint != null ? src._RefParentPoint.transform : src.transform.parent;
                points[i].Position = _restPosScratch[i];
                points[i].Direction = src._RefParentPoint != null
                    ? SPCRJointDynamicsJob.ResolveInitialParentOffset(
                        _restPosScratch[i], _restPosScratch[src._RefParentPoint._Index])
                    : Vector3.down;
                points[i].ParentLength = _parentLenScratch[i];
                points[i].PointRadius = src._PointRadius;
                points[i].LimitPower = Mathf.Clamp01(_LimitPowerCurve.Evaluate(rate));
                bool singular = HasNearZeroScale(src.transform.lossyScale) ||
                                (src.transform.parent != null && HasNearZeroScale(src.transform.parent.lossyScale)) ||
                                (parentTr != null && parentTr != src.transform.parent && HasNearZeroScale(parentTr.lossyScale));
                points[i].HasSingularParentScale = singular ? 1 : 0;

                // ゼロ GameObject 方式: MovableLimitTarget の動的生成は行わない。
                // 移動制限の基準は元アニメ姿勢 (Position_CurrentTransform) とし、
                // 半径は UpdateRuntimeParameters() で実行時コピーされる。
                points[i].MovableLimitIndex = -1;
                points[i].MovableLimitRadius = src._MovableLimitRadius;

                points[i].HorizontalTension = _HorizontalTension;
                points[i].HorizontalCompression = _HorizontalCompression;
                points[i].ShearStiffness = _ShearStiffness;
                points[i].BendingVertical = _BendingVertical;
                points[i].BendingHorizontal = _BendingHorizontal;
                points[i].VerticalStiffness = _VerticalStiffness;
                points[i].HorizontalSlack = EvaluateHorizontalSlack(rate);
            }

            for (int i = 0; i < _PointTbl.Length; ++i)
            {
                if (_PointTbl[i]._RefChildPoint != null)
                {
                    int childIdx = _PointTbl[i]._RefChildPoint._Index;
                    if (childIdx >= 0 && childIdx < points.Length)
                    {
                        points[i].Child = childIdx;
                        points[childIdx].Parent = _PointTbl[i]._Index;
                    }
                }
            }
            for (int i = 0; i < _PointTbl.Length; ++i)
            {
                if (_PointTbl[i]._RefParentPoint != null)
                {
                    int parentIdx = _PointTbl[i]._RefParentPoint._Index;
                    if (parentIdx >= 0 && parentIdx < points.Length)
                    {
                        points[i].Parent = parentIdx;
                    }
                }
            }
            return points;
        }

        /// <summary>ポイントの深さを、最大の深さに対する割合（0..1）で返す。</summary>
        private float GetDepthRate(SPCRJointDynamicsPoint point)
        {
            return _MaxPointDepth > 0 ? point._Depth / _MaxPointDepth : 0f;
        }

        /// <summary>深さの割合に対する横方向の余裕（m）を返す。Job へ渡す値と布長の評価で共用する。</summary>
        private float EvaluateHorizontalSlack(float rate)
        {
            return SkirtClothPathLogic.ResolveHorizontalSlack(_HorizontalSlackCurve.Evaluate(rate), rate);
        }

        /// <summary>
        /// 計算が有効な縦・横の構造拘束と固定ポイントを、同期済みの基準長で布長グラフへ書き込む。
        /// せん断・曲げの拘束は含めない。
        /// </summary>
        /// <param name="graph">書き込み先。以前の内容は消去される。</param>
        /// <param name="maxReachScale">縦方向の最大到達倍率。</param>
        /// <returns>ポイントが構築済みで、書き込めた場合は true。</returns>
        internal bool TryFillClothPathGraph(SkirtClothPathGraph graph, float maxReachScale)
        {
            if (!HasValidPoints()) return false;
            graph.Reset(_PointTbl.Length);
            for (int i = 0; i < _PointTbl.Length; ++i)
            {
                if (_PointTbl[i]._IsFixed) graph.SetFixed(i);
            }
            if (SkirtClothPathLogic.IsStructuralEdgeEffective(_IsComputeStructuralVertical, _VerticalStiffness))
            {
                foreach (var edge in _ConstraintsStructuralVertical)
                    graph.AddVertical(edge._PointA._Index, edge._PointB._Index, edge._Length, maxReachScale);
            }
            if (SkirtClothPathLogic.IsStructuralEdgeEffective(_IsComputeStructuralHorizontal, _HorizontalTension))
            {
                foreach (var edge in _ConstraintsStructuralHorizontal)
                    graph.AddHorizontal(edge._PointA._Index, edge._PointB._Index, edge._Length,
                        EvaluateHorizontalSlack(GetDepthRate(edge._PointA)),
                        EvaluateHorizontalSlack(GetDepthRate(edge._PointB)));
            }
            return true;
        }

        private readonly SkirtRestBaseline _restBaseline = new SkirtRestBaseline();
        private Transform[] _restBaselineBones;

        /// <summary>拘束の基準長を採取した回数（Rest 世代）。</summary>
        internal int RestGeneration => _restGeneration;

        /// <summary>Rest 姿勢の採取時に基準値を保存する、親ボーンと体型ボーンを設定する。次の採取までは基準不明となる。</summary>
        /// <param name="bones">対象のボーン。基準を特定できない場合は null。</param>
        internal void SetRestBaselineBones(Transform[] bones)
        {
            _restBaselineBones = bones;
            _restBaseline.Begin(0);
        }

        /// <summary>親ボーンと体型ボーンの現在値を、Rest 世代と一緒に基準値として保存する。</summary>
        void CaptureRestBaseline()
        {
            int n = _restBaselineBones != null ? _restBaselineBones.Length : 0;
            _restBaseline.Begin(n);
            for (int i = 0; i < n; ++i)
            {
                var tr = _restBaselineBones[i];
                if (tr == null) return;
                Vector3 s = tr.localScale, p = tr.localPosition;
                _restBaseline.SetBone(i, s.x, s.y, s.z, p.x, p.y, p.z);
            }
            _restBaseline.Complete(_restGeneration);
        }

        /// <summary>
        /// 現在の拘束長が、採取時の親・体型のまま使えるかを、保存した基準値と現在値の直接比較で判定する。
        /// 周期更新の監視値には依存しない。
        /// </summary>
        internal SkirtRestFreshness EvaluateRestFreshness()
        {
            int n = _restBaselineBones != null ? _restBaselineBones.Length : 0;
            var freshness = _restBaseline.CheckCaptured(_pendingConstraintLengthRefresh, _restGeneration, n);
            if (freshness != SkirtRestFreshness.Fresh) return freshness;
            for (int i = 0; i < n; ++i)
            {
                var tr = _restBaselineBones[i];
                if (tr == null) return SkirtRestFreshness.Unknown;
                Vector3 s = tr.localScale, p = tr.localPosition;
                if (!_restBaseline.MatchesBone(i, s.x, s.y, s.z, p.x, p.y, p.z)) return SkirtRestFreshness.Mismatch;
            }
            return SkirtRestFreshness.Fresh;
        }

        private bool _pendingConstraintLengthRefresh;
        private Vector3[] _restPosScratch;
        private float[] _parentLenScratch;
        private Vector3[] _savedLocalPosScratch;
        private Quaternion[] _savedLocalRotScratch;
        private Transform[] _savedTransforms;

        /// <summary>次の計算の前に、拘束の基準長を更新するよう予約する。</summary>
        public void RequestRefreshConstraintLengths()
        {
            _pendingConstraintLengthRefresh = true;
        }

        /// <summary>Rest 姿勢の記録に使う作業配列を、ポイント数に合わせて確保する。</summary>
        void EnsureRestScratch(int n)
        {
            if (_restPosScratch == null || _restPosScratch.Length != n)
            {
                _restPosScratch = new Vector3[n];
                _parentLenScratch = new float[n];
                _savedLocalPosScratch = new Vector3[n];
                _savedLocalRotScratch = new Quaternion[n];
                _savedTransforms = new Transform[n];
            }
        }

        /// <summary>
        /// 可動ポイントを一時的に初期ローカル姿勢へ戻して Rest 姿勢を記録し、終了時に元の姿勢へ戻す。
        /// 例外が発生しても姿勢は必ず復元する。
        /// </summary>
        /// <param name="rebuild">記録の前に接続を再構築するか。</param>
        void WithRestPose(bool rebuild)
        {
            _Job.WaitInitialize();
            var original = _PointTbl;
            int n = original != null ? original.Length : 0;
            EnsureRestScratch(n);
            var positions = _savedLocalPosScratch;
            var rotations = _savedLocalRotScratch;
            var savedTransforms = _savedTransforms;
            int saved = 0;
            try
            {
                for (int i = 0; i < n; ++i)
                {
                    var pt = original[i];
                    if (pt == null || pt._IsFixed || !pt._HasCapturedInitialLocal) continue;
                    var tr = pt.transform;
                    positions[saved] = tr.localPosition;
                    rotations[saved] = tr.localRotation;
                    savedTransforms[saved++] = tr;
                    tr.localPosition = pt._LocalPosition;
                    tr.localRotation = pt._LocalRotation;
                }
                if (rebuild) BuildJointConnection();
                if (HasValidPoints()) CaptureRest();
            }
            finally
            {
                for (int i = 0; i < saved; ++i)
                {
                    var tr = savedTransforms[i];
                    savedTransforms[i] = null;
                    if (tr == null) continue;
                    tr.localPosition = positions[i];
                    tr.localRotation = rotations[i];
                }
            }
        }

        /// <summary>記録した Rest 位置から、拘束の基準長を更新する。</summary>
        void SyncLengths(SPCRJointDynamicsConstraint[] edges)
        {
            for (int i = 0; i < edges.Length; ++i)
            {
                var edge = edges[i];
                edge._Length = (_restPosScratch[edge._PointA._Index] - _restPosScratch[edge._PointB._Index]).magnitude;
            }
        }

        /// <summary>
        /// 現在の Transform から Rest 位置・親までの長さ・全拘束の基準長を記録し、Rest 世代を進める。
        /// 同じ世代の基準値として、親ボーンと体型ボーンの状態も保存する。
        /// Job が初期化済みでポイント数が一致すれば、Job 側の基準長も更新する。
        /// </summary>
        void CaptureRest()
        {
            int n = _PointTbl.Length;
            EnsureRestScratch(n);
            for (int i = 0; i < n; ++i)
            {
                var pt = _PointTbl[i];
                if (pt == null) continue;
                var tr = pt.transform;
                _restPosScratch[i] = tr.position;
            }
            for (int i = 0; i < n; ++i)
            {
                var parent = _PointTbl[i]._RefParentPoint;
                _parentLenScratch[i] = parent != null
                    ? (_restPosScratch[parent._Index] - _restPosScratch[i]).magnitude : 0f;
            }
            SyncLengths(_ConstraintsStructuralVertical);
            SyncLengths(_ConstraintsStructuralHorizontal);
            SyncLengths(_ConstraintsShear);
            SyncLengths(_ConstraintsBendingVertical);
            SyncLengths(_ConstraintsBendingHorizontal);
            ++_restGeneration;
            CaptureRestBaseline();
            if (_ConstraintTable != null)
            {
                var flat = _ConstraintTable.Edges;
                for (int i = 0; i < flat.Length; ++i)
                    flat[i].Length = (_restPosScratch[flat[i].IndexA] - _restPosScratch[flat[i].IndexB]).magnitude;
                _ConstraintTable.RestGeneration = _restGeneration;
            }
            if (_Job.IsInitialized && _Job.PointCount == n)
                _Job.RefreshConstraintLengths(_restPosScratch, _parentLenScratch, _restGeneration);
            _pendingConstraintLengthRefresh = false;
        }

        /// <summary>Rest 姿勢から拘束の基準長を測り直し、再初期化せずに Job へ反映する。</summary>
        public void RefreshConstraintLengthsInPlace()
        {
            if (HasValidPoints() && _Job.IsInitialized) WithRestPose(false);
        }

        /// <summary>ポイントの調整値・角度制限・拘束テーブルを、再初期化せずに Job へ反映する。</summary>
        public void RefreshRuntimeParametersInPlace()
        {
            if (!HasValidPoints() || !_Job.IsInitialized) return;
            var points = BuildPointDataArray(null, null);
            if (points == null) return;
            CreationConstraintTable();
            _Job.UpdateRuntimeParameters(points, GetAnglesConfig(), _ConstraintTable);
        }

        /// <summary>全ポイントを初期ローカル姿勢へ戻し、拘束テーブルと Rest 姿勢を作って Job を初期化する。</summary>
        /// <returns>初期化に成功した場合は true。</returns>
        bool TryInitializeJobCore()
        {
            InvalidateRuntimeClock();
            _timeline.Bind(SpcrSkirtTimeline.OperationSnapshot);
            if (!HasValidPoints() || _RootTransform == null) return false;

            for (int i = 0; i < _PointTbl.Length; ++i)
            {
                var pt = _PointTbl[i];
                if (pt == null) return false;
                pt.transform.localPosition = pt._LocalPosition;
                pt.transform.localRotation = pt._LocalRotation;
            }

            CreationConstraintTable();
            CaptureRest();
            var MovableLimitTargets = new List<Transform>(_PointTbl.Length);
            var PointTransforms = new Transform[_PointTbl.Length];
            var Points = BuildPointDataArray(PointTransforms, MovableLimitTargets);
            if (Points == null) return false;

            SetGrabGlobalTuning(_GrabMaxReachScale, _GrabSpreadHops);

            return _Job.Initialize(
                _RootTransform,
                Points,
                PointTransforms,
                MovableLimitTargets.ToArray(),
                _ConstraintTable,
                _ColliderTbl,
                _PointGrabberTbl,
                _PlaneLimitterTbl,
                SurfaceFacePoints,
                GetAnglesConfig()) && _Job.IsInitialized;
        }

        /// <summary>フェードを解除し、起動後の待ち時間を設定して、次の Update 段階まで計算を保留する。</summary>
        void ResetActivationTimingState()
        {
            _eFade = eFade.None;
            _FadeSec = 0.0f;
            _FadeSecLength = 0.0f;
            _FadeBlendRatio = 0.0f;

            _DelayTime = _ResetDelaySeconds;
            _awaitingEarlyUpdate = true;
            _settledThisFrame = false;
        }

        /// <summary>Job を解放する。</summary>
        void UninitializeAll()
        {
            InvalidateRuntimeClock();
            _Job.Uninitialize();
        }

        /// <summary>親子のポイントを結ぶ縦方向の構造拘束を、末端まで再帰的に作る。接続用の子とボーン軸も設定する。</summary>
        void CreateConstraintStructuralVertical(SPCRJointDynamicsPoint Point, ref List<SPCRJointDynamicsConstraint> ConstraintList)
        {
            Point._RefChildPoint = null;

            var children = new List<SPCRJointDynamicsPoint>(4);
            CollectChildPoints(Point.transform, children);
            for (int i = 0; i < children.Count; ++i)
            {
                var child_point = children[i];
                Point._RefChildPoint = Point._ForceChildPoint != null ? Point._ForceChildPoint : child_point;
                var LocalPosition = Point.transform.InverseTransformPoint(Point._RefChildPoint.transform.position);
                Point._BoneAxis = LocalPosition.normalized;

                ConstraintList.Add(new SPCRJointDynamicsConstraint(
                    ConstraintType.Structural_Vertical,
                    Point,
                    child_point));

                CreateConstraintStructuralVertical(child_point, ref ConstraintList);
            }
        }

        /// <summary>
        /// Transform 階層上の直下の子ポイントを収集する。_PassThroughBones（m_notRolls 由来）に含まれるポイント無しボーンは
        /// スキップして、その子孫のポイントを直近の親ポイントの子として扱う（vanilla DynamicBone 互換の再ペアレント）。
        /// </summary>
        void CollectChildPoints(Transform node, List<SPCRJointDynamicsPoint> output)
        {
            for (int i = 0; i < node.childCount; ++i)
            {
                var child = node.GetChild(i);
                var pt = GetSPCRJointDynamicsPoint(child);
                if (pt != null)
                {
                    output.Add(pt);
                }
                else if (_PassThroughBones != null && _PassThroughBones.Contains(child))
                {
                    CollectChildPoints(child, output);
                }
            }
        }

        /// <summary>深さを再帰的に設定し、最大の深さを更新する。深さ 0 のポイントは固定点とする。</summary>
        void ComputePointParameter(SPCRJointDynamicsPoint Point, int Depth)
        {
            _MaxPointDepth = Mathf.Max(_MaxPointDepth, Depth);

            Point._Depth = (float)Depth;
            Point._IsFixed = Point._Depth == 0;

            var children = new List<SPCRJointDynamicsPoint>(4);
            CollectChildPoints(Point.transform, children);
            for (int i = 0; i < children.Count; ++i)
            {
                ComputePointParameter(children[i], Depth + 1);
            }
        }

        /// <summary>対象以下のポイントを、親が先になる深さ優先の順で <paramref name="list"/> へ集める。</summary>
        void SearchPoints(ref List<SPCRJointDynamicsPoint> list, GameObject target)
        {
            var pt = GetSPCRJointDynamicsPoint(target);
            if (pt == null) return;

            list.Add(pt);

            var children = new List<SPCRJointDynamicsPoint>(4);
            CollectChildPoints(target.transform, children);
            for (int i = 0; i < children.Count; ++i)
            {
                SearchPoints(ref list, children[i].gameObject);
            }
        }

        /// <summary>親ポイントの参照と除外の目印を再帰的に設定する。別の Controller を持つポイント以下は除外する。</summary>
        void SetMarking(GameObject target, SPCRJointDynamicsPoint ParentPt, bool bRoot, bool bParentDisable)
        {
            var pt = target.GetComponent<SPCRJointDynamicsPoint>();
            if (pt == null) return;

            pt._RefParentPoint = ParentPt;

            if (bParentDisable)
            {
                pt.DisableMark = true;
            }
            else if (pt.transform.GetComponent<SPCRJointDynamicsController>() != null)
            {
                pt.DisableMark = true;
            }
            else
            {
                pt.DisableMark = false;
            }

            var children = new List<SPCRJointDynamicsPoint>(4);
            CollectChildPoints(target.transform, children);
            for (int i = 0; i < children.Count; ++i)
            {
                SetMarking(children[i].gameObject, pt, false, pt.DisableMark);
            }
        }

        /// <summary>初期ローカル姿勢を基準に、ポイント・拘束・面の接続を再構築する。</summary>
        public void UpdateJointConnection() => WithRestPose(true);

        /// <summary>ルートポイントから全ポイントを集め、5 種の拘束・衝突面・拘束テーブルを作り直す。ルートが無ければすべて空にする。</summary>
        void BuildJointConnection()
        {
            if (_RootPointTbl == null || _RootPointTbl.Length == 0)
            {
                _PointTbl = new SPCRJointDynamicsPoint[0];
                _ConstraintsStructuralVertical = new SPCRJointDynamicsConstraint[0];
                _ConstraintsStructuralHorizontal = new SPCRJointDynamicsConstraint[0];
                _ConstraintsShear = new SPCRJointDynamicsConstraint[0];
                _ConstraintsBendingVertical = new SPCRJointDynamicsConstraint[0];
                _ConstraintsBendingHorizontal = new SPCRJointDynamicsConstraint[0];
                _surfaceFacePoints = new SPCRJointDynamicsSurfaceFace[0];
                _ConstraintTable = null;
                return;
            }
            foreach (var root in _RootPointTbl)
            {
                SetMarking(root.gameObject, null, true, false);
            }

            var PointAll = new List<SPCRJointDynamicsPoint>();
            foreach (var root in _RootPointTbl)
            {
                SearchPoints(ref PointAll, root.gameObject);
            }
            _PointTbl = PointAll.ToArray();
            for (int i = 0; i < _PointTbl.Length; ++i)
            {
                _PointTbl[i]._Index = i;
            }

            // 横方向に並ぶルートポイントの数
            int HorizontalRootCount = _RootPointTbl.Length;

            // ポイントの深さと固定点を求める
            {
                _MaxPointDepth = 0;
                for (int i = 0; i < HorizontalRootCount; ++i)
                {
                    ComputePointParameter(_RootPointTbl[i], 0);
                }
            }

            // せん断拘束
            _ConstraintsShear = new SPCRJointDynamicsConstraint[0];
            {
                var ConstraintList = new List<SPCRJointDynamicsConstraint>();
                if (_IsLoopRootPoints)
                {
                    for (int i = 0; i < HorizontalRootCount; ++i)
                    {
                        CreationConstraintShear(
                            _RootPointTbl[(i + 0) % HorizontalRootCount],
                            _RootPointTbl[(i + 1) % HorizontalRootCount],
                            ref ConstraintList);
                    }
                }
                else
                {
                    for (int i = 0; i < HorizontalRootCount - 1; ++i)
                    {
                        CreationConstraintShear(
                            _RootPointTbl[i + 0],
                            _RootPointTbl[i + 1],
                            ref ConstraintList);
                    }
                }
                _ConstraintsShear = ConstraintList.ToArray();
            }

            // 横方向の曲げ拘束
            _ConstraintsBendingHorizontal = new SPCRJointDynamicsConstraint[0];
            {
                var ConstraintList = new List<SPCRJointDynamicsConstraint>();
                if (_IsLoopRootPoints)
                {
                    if (HorizontalRootCount >= 3)
                    {
                        for (int i = 0; i < HorizontalRootCount; ++i)
                        {
                            CreationConstraintBendingHorizontal(
                                _RootPointTbl[(i + 0) % HorizontalRootCount],
                                _RootPointTbl[(i + 2) % HorizontalRootCount],
                                ref ConstraintList);
                        }
                    }
                }
                else
                {
                    for (int i = 0; i < HorizontalRootCount - 2; ++i)
                    {
                        CreationConstraintBendingHorizontal(
                            _RootPointTbl[i + 0],
                            _RootPointTbl[i + 2],
                            ref ConstraintList);
                    }
                }
                _ConstraintsBendingHorizontal = ConstraintList.ToArray();
            }

            // 縦方向の曲げ拘束
            _ConstraintsBendingVertical = new SPCRJointDynamicsConstraint[0];
            {
                var ConstraintList = new List<SPCRJointDynamicsConstraint>();
                for (int i = 0; i < HorizontalRootCount; ++i)
                {
                    CreationConstraintBendingVertical(
                        _RootPointTbl[i],
                        ref ConstraintList);
                }
                _ConstraintsBendingVertical = ConstraintList.ToArray();
            }

            // 横方向の構造拘束
            _ConstraintsStructuralHorizontal = new SPCRJointDynamicsConstraint[0];
            {
                var ConstraintList = new List<SPCRJointDynamicsConstraint>();
                if (_IsLoopRootPoints)
                {
                    for (int i = 0; i < HorizontalRootCount; ++i)
                    {
                        CreationConstraintHorizontal(
                            _RootPointTbl[(i + 0) % HorizontalRootCount],
                            _RootPointTbl[(i + 1) % HorizontalRootCount],
                            ref ConstraintList);
                    }
                }
                else
                {
                    for (int i = 0; i < HorizontalRootCount - 1; ++i)
                    {
                        CreationConstraintHorizontal(
                            _RootPointTbl[i + 0],
                            _RootPointTbl[i + 1],
                            ref ConstraintList);
                    }
                }
                _ConstraintsStructuralHorizontal = ConstraintList.ToArray();
            }

            // 縦方向の構造拘束
            _ConstraintsStructuralVertical = new SPCRJointDynamicsConstraint[0];
            {
                var ConstraintList = new List<SPCRJointDynamicsConstraint>();
                for (int i = 0; i < HorizontalRootCount; ++i)
                {
                    CreateConstraintStructuralVertical(_RootPointTbl[i], ref ConstraintList);
                }
                _ConstraintsStructuralVertical = ConstraintList.ToArray();
            }

            _surfaceFacePoints = new SPCRJointDynamicsSurfaceFace[0];
            {
                var faceList = new List<SPCRJointDynamicsSurfaceFace>();
                for (int i = 0; i < HorizontalRootCount - 1; ++i)
                {
                    CreateSurfaceFace(_RootPointTbl[i], _RootPointTbl[i + 1], ref faceList);
                }
                if (_IsLoopRootPoints)
                {
                    CreateSurfaceFace(_RootPointTbl[HorizontalRootCount - 1], _RootPointTbl[0], ref faceList);
                }
                _surfaceFacePoints = faceList.ToArray();
            }

            CreationConstraintTable();
        }

        /// <summary>初期ローカル姿勢を基準に、拘束の基準長だけを測り直す。</summary>
        public void UpdateJointDistance() => WithRestPose(false);

        /// <summary>縦方向の構造拘束で結ばれたボーンの間隔を指定倍率で広げ、拘束の基準長を測り直す。</summary>
        public void StretchBoneLength(float BoneStretchScale)
        {
            for (int i = 0; i < _ConstraintsStructuralVertical.Length; ++i)
            {
                var constraint = _ConstraintsStructuralVertical[i];
                var direction = constraint._PointB.transform.position - constraint._PointA.transform.position;
                constraint._PointB.transform.position = constraint._PointA.transform.position + direction * BoneStretchScale;
            }
            UpdateJointDistance();
        }

        /// <summary>ポイントと拘束を空にする。エディタの非再生時だけ動作する。</summary>
        public void DeleteJointConnection()
        {
#if UNITY_EDITOR
            if (!UnityEditor.EditorApplication.isPlaying)
            {
                _PointTbl = new SPCRJointDynamicsPoint[0];
                _ConstraintsStructuralVertical = new SPCRJointDynamicsConstraint[0];
                _ConstraintsStructuralHorizontal = new SPCRJointDynamicsConstraint[0];
                _ConstraintsShear = new SPCRJointDynamicsConstraint[0];
                _ConstraintsBendingVertical = new SPCRJointDynamicsConstraint[0];
                _ConstraintsBendingHorizontal = new SPCRJointDynamicsConstraint[0];
                _ConstraintTable = null;
            }
#endif
        }

        /// <summary>ポイントを持つ子をたどり、<paramref name="depth"/> 段下で最初に見つかったポイントを返す。</summary>
        SPCRJointDynamicsPoint GetDynamicsPoint(Transform target, int depth)
        {
            var point = target.GetComponent<SPCRJointDynamicsPoint>();
            if (point != null)
            {
                if (depth == 0) return point;

                for (int i = 0; i < target.childCount; ++i)
                {
                    point = GetDynamicsPoint(target.GetChild(i), depth - 1);
                    if (point != null) return point;
                }
            }

            return null;
        }

        /// <summary>ルートの Transform の子からルートポイントを探して登録する。</summary>
        public void SearchRootPoints()
        {
            if (_RootTransform != null)
            {
                var PointList = new List<SPCRJointDynamicsPoint>();
                for (int i = 0; i < _RootTransform.transform.childCount; ++i)
                {
                    var child = _RootTransform.transform.GetChild(i);
                    var point = GetDynamicsPoint(child, _SearchPointDepth);
                    if (point != null)
                    {
                        PointList.Add(point);
                    }
                }
                _RootPointTbl = PointList.ToArray();
            }
        }

        /// <summary>基準位置に最も近いポイントを一覧から取り出す。</summary>
        /// <param name="Base">基準位置。</param>
        /// <param name="Source">候補の一覧。選んだポイントは取り除く。</param>
        /// <param name="IsIgnoreY">高さ（Y）の差を無視するか。</param>
        SPCRJointDynamicsPoint GetNearestPoint(Vector3 Base, ref List<SPCRJointDynamicsPoint> Source, bool IsIgnoreY)
        {
            float NearestDistance = float.MaxValue;
            int NearestIndex = -1;
            for (int i = 0; i < Source.Count; ++i)
            {
                var Direction = Source[i].transform.position - Base;
                if (IsIgnoreY) Direction.y = 0.0f;
                var Distance = Direction.sqrMagnitude;
                if (NearestDistance > Distance)
                {
                    NearestDistance = Distance;
                    NearestIndex = i;
                }
            }
            var Point = Source[NearestIndex];
            Source.RemoveAt(NearestIndex);
            return Point;
        }

        /// <summary>接続を更新するときの、ルートポイントの並べ替え方法。</summary>
        public enum UpdateJointConnectionType
        {
            /// <summary>並べ替えない。</summary>
            Default,
            /// <summary>先頭から順に、3 次元距離が最も近いポイントを並べる。</summary>
            SortNearPointXYZ,
            /// <summary>先頭から順に、水平距離が最も近いポイントを並べる。</summary>
            SortNearPointXZ,
            /// <summary>先頭と末尾を固定し、間を 3 次元距離の近い順に並べる。</summary>
            SortNearPointXYZ_FixedBeginEnd,
            /// <summary>先頭と末尾を固定し、間を水平距離の近い順に並べる。</summary>
            SortNearPointXZ_FixedBeginEnd,
        }

        /// <summary>ルートポイントを指定した方法で並べ替え、接続を再構築する。</summary>
        public void SortConstraintsHorizontalRoot(UpdateJointConnectionType Type)
        {
            if (_RootPointTbl == null || _RootPointTbl.Length < 2)
            {
                UpdateJointConnection();
                return;
            }
            switch (Type)
            {
            case UpdateJointConnectionType.Default:
                {
                }
                break;
            case UpdateJointConnectionType.SortNearPointXYZ:
                {
                    var SourcePoints = new List<SPCRJointDynamicsPoint>();
                    var EdgeA = _RootPointTbl[0];
                    for (int i = 1; i < _RootPointTbl.Length; ++i)
                    {
                        SourcePoints.Add(_RootPointTbl[i]);
                    }
                    var SortedPoints = new List<SPCRJointDynamicsPoint>();
                    SortedPoints.Add(EdgeA);
                    while (SourcePoints.Count > 0)
                    {
                        SortedPoints.Add(GetNearestPoint(
                            SortedPoints[SortedPoints.Count - 1].transform.position,
                            ref SourcePoints,
                            false));
                    }
                    _RootPointTbl = SortedPoints.ToArray();
                }
                break;
            case UpdateJointConnectionType.SortNearPointXZ:
                {
                    var SourcePoints = new List<SPCRJointDynamicsPoint>();
                    var EdgeA = _RootPointTbl[0];
                    for (int i = 1; i < _RootPointTbl.Length; ++i)
                    {
                        SourcePoints.Add(_RootPointTbl[i]);
                    }
                    var SortedPoints = new List<SPCRJointDynamicsPoint>();
                    SortedPoints.Add(EdgeA);
                    while (SourcePoints.Count > 0)
                    {
                        SortedPoints.Add(GetNearestPoint(
                            SortedPoints[SortedPoints.Count - 1].transform.position,
                            ref SourcePoints,
                            true));
                    }
                    _RootPointTbl = SortedPoints.ToArray();
                }
                break;
            case UpdateJointConnectionType.SortNearPointXYZ_FixedBeginEnd:
                {
                    var SourcePoints = new List<SPCRJointDynamicsPoint>();
                    var EdgeA = _RootPointTbl[0];
                    var EdgeB = _RootPointTbl[_RootPointTbl.Length - 1];
                    for (int i = 1; i < _RootPointTbl.Length - 1; ++i)
                    {
                        SourcePoints.Add(_RootPointTbl[i]);
                    }
                    var SortedPoints = new List<SPCRJointDynamicsPoint>();
                    SortedPoints.Add(EdgeA);
                    while (SourcePoints.Count > 0)
                    {
                        SortedPoints.Add(GetNearestPoint(
                            SortedPoints[SortedPoints.Count - 1].transform.position,
                            ref SourcePoints,
                            false));
                    }
                    SortedPoints.Add(EdgeB);
                    _RootPointTbl = SortedPoints.ToArray();
                }
                break;
            case UpdateJointConnectionType.SortNearPointXZ_FixedBeginEnd:
                {
                    var SourcePoints = new List<SPCRJointDynamicsPoint>();
                    var EdgeA = _RootPointTbl[0];
                    var EdgeB = _RootPointTbl[_RootPointTbl.Length - 1];
                    for (int i = 1; i < _RootPointTbl.Length - 1; ++i)
                    {
                        SourcePoints.Add(_RootPointTbl[i]);
                    }
                    var SortedPoints = new List<SPCRJointDynamicsPoint>();
                    SortedPoints.Add(EdgeA);
                    while (SourcePoints.Count > 0)
                    {
                        SortedPoints.Add(GetNearestPoint(
                            SortedPoints[SortedPoints.Count - 1].transform.position,
                            ref SourcePoints,
                            true));
                    }
                    SortedPoints.Add(EdgeB);
                    _RootPointTbl = SortedPoints.ToArray();
                }
                break;
            }

            UpdateJointConnection();
        }

        /// <summary>稼働中なら再初期化してパラメータを反映する。非稼働時は Job を解放するだけで起動しない。</summary>
        public void ImmediateParameterReflection()
        {
            var host = new ControllerRuntimeHost(this);
            _runtimeLifecycle.ReflectParametersImmediate(ref host, _DeferAutoInitialize);
        }

        /// <summary>物理の状態を現在の姿勢へリセットする。</summary>
        /// <param name="Delay">リセットまでの待ち時間（秒）。0 以下なら即座に行う。</param>
        /// <param name="RebuildParameter">リセットの前に再初期化してパラメータを反映するか。</param>
        public void ResetPhysics(float Delay, bool RebuildParameter = false)
        {
            if (!isActiveAndEnabled) return;
            if (_IsCancelResetPhysics) return;

            if (RebuildParameter)
            {
                ImmediateParameterReflection();
            }

            if (Delay <= 0.0f)
            {
                CompleteResetInPlace();
            }
            else
            {
                _DelayTime = Delay;
            }
        }

        /// <summary>アニメーションから物理へ、現在のフェード率を引き継いで移行する。</summary>
        /// <param name="fadeSec">フェード全体の秒数。0 以下なら即座に切り替える。</param>
        public void FadeIn(float fadeSec)
        {
            if (!isActiveAndEnabled) return;

            if (fadeSec <= 0.0f)
            {
                _eFade = eFade.None;
                _FadeSec = 0.0f;
                _FadeSecLength = 0.0f;
                _FadeBlendRatio = 0.0f;
            }
            else
            {
                _eFade = eFade.In;
                _FadeSec = fadeSec * (1.0f - _FadeBlendRatio);
                _FadeSecLength = fadeSec;
            }
        }

        /// <summary>物理からアニメーションへ、現在のフェード率を引き継いで移行する。</summary>
        /// <param name="fadeSec">フェード全体の秒数。0 以下なら即座に切り替える。</param>
        public void FadeOut(float fadeSec)
        {
            if (!isActiveAndEnabled) return;

            if (fadeSec <= 0.0f)
            {
                _eFade = eFade.None;
                _FadeSec = 0.0f;
                _FadeSecLength = 0.0f;
                _FadeBlendRatio = 1.0f;
            }
            else
            {
                _eFade = eFade.Out;
                _FadeSec = fadeSec * _FadeBlendRatio;
                _FadeSecLength = fadeSec;
            }
        }

        /// <summary>除外されていないポイントを返す。無ければ null。</summary>
        SPCRJointDynamicsPoint GetSPCRJointDynamicsPoint(GameObject o)
        {
            var Point = o.transform.GetComponent<SPCRJointDynamicsPoint>();
            if (Point == null) return null;
            if (Point.DisableMark) return null;

            return Point;
        }

        SPCRJointDynamicsPoint GetSPCRJointDynamicsPoint(Transform o)
        {
            return GetSPCRJointDynamicsPoint(o.gameObject);
        }

        /// <summary>子ポイントのうち先頭の 1 つを返す。パススルーボーンは飛ばし、無ければ null を返す。</summary>
        public SPCRJointDynamicsPoint GetChildJointDynamicsPoint(SPCRJointDynamicsPoint Parent)
        {
            if (Parent != null)
            {
                var children = new List<SPCRJointDynamicsPoint>(4);
                CollectChildPoints(Parent.transform, children);
                if (children.Count > 0) return children[0];
            }
            return null;
        }

        /// <summary>隣り合う 2 本のチェーンの同じ段を結ぶ横方向の構造拘束を作る。長さが異なる場合は、短い側の末端へ 1 本だけ結んで終える。</summary>
        void CreationConstraintHorizontal(
            SPCRJointDynamicsPoint PointA,
            SPCRJointDynamicsPoint PointB,
            ref List<SPCRJointDynamicsConstraint> ConstraintList)
        {
            if ((PointA == null) || (PointB == null)) return;
            if (PointA == PointB) return;

            var childPointA = GetChildJointDynamicsPoint(PointA);
            var childPointB = GetChildJointDynamicsPoint(PointB);

            if ((childPointA != null) && (childPointB != null))
            {
                ConstraintList.Add(new SPCRJointDynamicsConstraint(
                    ConstraintType.Structural_Horizontal,
                    childPointA,
                    childPointB));

                CreationConstraintHorizontal(childPointA, childPointB, ref ConstraintList);
            }
            else if ((childPointA != null) && (childPointB == null))
            {
                ConstraintList.Add(new SPCRJointDynamicsConstraint(
                    ConstraintType.Structural_Horizontal,
                    childPointA,
                    PointB));
            }
            else if ((childPointA == null) && (childPointB != null))
            {
                ConstraintList.Add(new SPCRJointDynamicsConstraint(
                    ConstraintType.Structural_Horizontal,
                    PointA,
                    childPointB));
            }
        }

        /// <summary>隣り合う 2 本のチェーンの間に、一方のポイントと他方の子を対角に結ぶせん断拘束を作る。</summary>
        void CreationConstraintShear(
            SPCRJointDynamicsPoint PointA,
            SPCRJointDynamicsPoint PointB,
            ref List<SPCRJointDynamicsConstraint> ConstraintList)
        {
            if ((PointA == null) || (PointB == null)) return;
            if (PointA == PointB) return;

            var childPointA = GetChildJointDynamicsPoint(PointA);
            var childPointB = GetChildJointDynamicsPoint(PointB);

            if (childPointA != null)
            {
                ConstraintList.Add(new SPCRJointDynamicsConstraint(
                    ConstraintType.Shear,
                    childPointA,
                    PointB));
            }

            if (childPointB != null)
            {
                ConstraintList.Add(new SPCRJointDynamicsConstraint(
                    ConstraintType.Shear,
                    PointA,
                    childPointB));
            }
            CreationConstraintShear(childPointA, childPointB, ref ConstraintList);
        }

        /// <summary>同じチェーンで 1 つ飛ばしのポイントを結ぶ縦方向の曲げ拘束を作る。枝分かれした箇所と末端では作らない。</summary>
        void CreationConstraintBendingVertical(
            SPCRJointDynamicsPoint Point,
            ref List<SPCRJointDynamicsConstraint> ConstraintList)
        {
            // m_notRolls 由来のパススルーボーンで縦方向の曲げの連鎖が途切れないよう、CollectChildPoints を通して子を求める。
            var childrenA = new List<SPCRJointDynamicsPoint>(4);
            CollectChildPoints(Point.transform, childrenA);
            if (childrenA.Count != 1) return;
            var childPointA = childrenA[0];

            var childrenB = new List<SPCRJointDynamicsPoint>(4);
            CollectChildPoints(childPointA.transform, childrenB);
            if (childrenB.Count != 1) return;
            var childPointB = childrenB[0];

            ConstraintList.Add(new SPCRJointDynamicsConstraint(
                ConstraintType.Bending_Vertical,
                Point,
                childPointB));

            CreationConstraintBendingVertical(childPointA, ref ConstraintList);
        }

        /// <summary>1 本飛ばしのチェーンの同じ段を結ぶ横方向の曲げ拘束を作る。長さが異なる場合は、短い側の末端へ 1 本だけ結んで終える。</summary>
        void CreationConstraintBendingHorizontal(
            SPCRJointDynamicsPoint PointA,
            SPCRJointDynamicsPoint PointB,
            ref List<SPCRJointDynamicsConstraint> ConstraintList)
        {
            if ((PointA == null) || (PointB == null)) return;
            if (PointA == PointB) return;

            var childPointA = GetChildJointDynamicsPoint(PointA);
            var childPointB = GetChildJointDynamicsPoint(PointB);

            if ((childPointA != null) && (childPointB != null))
            {
                ConstraintList.Add(new SPCRJointDynamicsConstraint(
                    ConstraintType.Bending_Horizontal,
                    childPointA,
                    childPointB));

                CreationConstraintBendingHorizontal(childPointA, childPointB, ref ConstraintList);
            }
            else if ((childPointA != null) && (childPointB == null))
            {
                ConstraintList.Add(new SPCRJointDynamicsConstraint(
                    ConstraintType.Bending_Horizontal,
                    childPointA,
                    PointB));
            }
            else if ((childPointA == null) && (childPointB != null))
            {
                ConstraintList.Add(new SPCRJointDynamicsConstraint(
                    ConstraintType.Bending_Horizontal,
                    PointA,
                    childPointB));
            }
        }

        /// <summary>求解対象になる拘束を <paramref name="flat"/> の末尾へ追加する。同じ種別の中で両端が重複する辺は除く。</summary>
        /// <param name="flat">追加先の拘束一覧。</param>
        /// <param name="source">追加元の拘束。</param>
        /// <param name="compute">この種別を計算するか。</param>
        /// <param name="stiffness">剛性。</param>
        /// <param name="collide">辺の衝突を有効にするか。</param>
        /// <param name="compression">縮み側の剛性。</param>
        static void AppendBlock(List<SPCRJointDynamicsJob.Constraint> flat,
            SPCRJointDynamicsConstraint[] source, bool compute, float stiffness, bool collide = false, float compression = 0f)
        {
            int start = flat.Count;
            for (int i = 0; i < source.Length; ++i)
            {
                var edge = source[i];
                int a = edge._PointA._Index, b = edge._PointB._Index;
                var kind = (Xpbd.Kind)edge._Type;
                if (a == b || !Xpbd.EvaluateConstraintInclusion(kind, compute,
                    edge._PointA._IsFixed && edge._PointB._IsFixed, stiffness, compression, collide,
                    out _, out bool collision)) continue;
                var pair = new Xpbd.Edge(a, b);
                int j = start;
                for (; j < flat.Count; ++j)
                    if (pair.IsDuplicate(kind, new Xpbd.Edge(flat[j].IndexA, flat[j].IndexB), kind)) break;
                if (j != flat.Count) continue;
                flat.Add(new SPCRJointDynamicsJob.Constraint
                {
                    Type = edge._Type, IndexA = a, IndexB = b, Length = edge._Length,
                    IsCollision = collision ? 1 : 0
                });
            }
        }

        /// <summary>
        /// 5 種の拘束を求解順（横曲げ・縦曲げ・せん断・横構造・縦構造）に並べ、Job へ渡す拘束テーブルを作る。
        /// 縦構造の拘束は末尾にまとめ、その開始位置を <c>NonVerticalCount</c> に記録する。
        /// </summary>
        void CreationConstraintTable()
        {
            var flat = new List<SPCRJointDynamicsJob.Constraint>();
            AppendBlock(flat, _ConstraintsBendingHorizontal, _IsComputeBendingHorizontal, _BendingHorizontal);
            AppendBlock(flat, _ConstraintsBendingVertical, _IsComputeBendingVertical, _BendingVertical);
            AppendBlock(flat, _ConstraintsShear, _IsComputeShear, _ShearStiffness, _IsCollideShear);
            AppendBlock(flat, _ConstraintsStructuralHorizontal, _IsComputeStructuralHorizontal,
                _HorizontalTension, _IsCollideStructuralHorizontal, _HorizontalCompression);
            int nonVerticalCount = flat.Count;
            // 縦方向の元データは、すでにルート順かつ親が先になる深さ優先順で並んでいる。
            AppendBlock(flat, _ConstraintsStructuralVertical, _IsComputeStructuralVertical,
                _VerticalStiffness, _IsCollideStructuralVertical);
            var roots = new int[_RootPointTbl.Length];
            for (int i = 0; i < roots.Length; ++i) roots[i] = _RootPointTbl[i]._Index;
            var horizontal = new Xpbd.Edge[_ConstraintsStructuralHorizontal.Length];
            for (int i = 0; i < horizontal.Length; ++i)
            {
                var h = _ConstraintsStructuralHorizontal[i];
                horizontal[i] = new Xpbd.Edge(h._PointA._Index, h._PointB._Index);
            }
            _ConstraintTable = new SPCRJointDynamicsJob.ConstraintTable
            {
                Edges = flat.ToArray(), NonVerticalCount = nonVerticalCount,
                Horizontal = horizontal, Roots = roots, Loop = _IsLoopRootPoints,
                ComputeHorizontal = _IsComputeStructuralHorizontal,
                Rigid = _IsComputeStructuralVertical && _VerticalStiffness >= 1f,
                RestGeneration = _restGeneration
            };
        }

        /// <summary>隣り合う 2 本のチェーンの間に、面衝突用の四角形を末端まで再帰的に作る。4 点とも面衝突が有効な場合だけ登録する。</summary>
        void CreateSurfaceFace(SPCRJointDynamicsPoint PointA, SPCRJointDynamicsPoint PointB, ref List<SPCRJointDynamicsSurfaceFace> faceList)
        {
            if (PointA == null || PointB == null) return;
            if (PointA == PointB) return;

            var childPointA = GetChildJointDynamicsPoint(PointA);
            var childPointB = GetChildJointDynamicsPoint(PointB);

            if (childPointA != null && childPointB != null)
            {
                if (PointA._UseForSurfaceCollision && PointB._UseForSurfaceCollision && childPointA._UseForSurfaceCollision && childPointB._UseForSurfaceCollision)
                {
                    faceList.Add(new SPCRJointDynamicsSurfaceFace { PointA = PointA, PointB = PointB, PointC = childPointB, PointD = childPointA });
                }
                CreateSurfaceFace(childPointA, childPointB, ref faceList);
            }
        }

        /// <summary>拘束の両端を結ぶ線を Gizmo で描く。</summary>
        void OnDrawGizms_Constraint(SPCRJointDynamicsConstraint[] constraints)
        {
            if (Application.isPlaying)
            {
                for (int i = 0; i < constraints.Length; i++)
                {
                    var constraint = constraints[i];
                    var pointA = constraint._PointA.transform.position;
                    var pointB = constraint._PointB.transform.position;
                    Gizmos.DrawLine(pointA, pointB);
                }
            }
            else
            {
                for (int i = 0; i < constraints.Length; i++)
                {
                    var constraint = constraints[i];
                    var pointA = constraint._PointA.transform.position;
                    var pointB = constraint._PointB.transform.position;
                    Gizmos.DrawLine(pointA, pointB);
                }
            }
        }

        /// <summary>面衝突用の四角形を、2 つの三角形として Gizmo で描く。</summary>
        void OnDrawGizmo_SurfaceFaces()
        {
            for (int i = 0; i < SurfaceFacePoints.Length; i++)
            {
                var clothPattern = SurfaceFacePoints[i];
                DebugDrawTriangle(clothPattern.PointA.transform.position, clothPattern.PointB.transform.position, clothPattern.PointC.transform.position);
                DebugDrawTriangle(clothPattern.PointC.transform.position, clothPattern.PointD.transform.position, clothPattern.PointA.transform.position);
            }
        }

        /// <summary>三角形の輪郭と、重心からの法線を Gizmo で描く。</summary>
        void DebugDrawTriangle(Vector3 v1, Vector3 v2, Vector3 v3)
        {
            Gizmos.DrawLine(v1, v2);
            Gizmos.DrawLine(v2, v3);
            Gizmos.DrawLine(v3, v1);
            Vector3 center = FindCenterOfTheTriangle(v1, v2, v3);
            Vector3 normal = Vector3.Cross(v2 - v1, v3 - v1).normalized;
            Gizmos.DrawLine(center, center + normal * _Debug_SurfaceNormalLength);
        }

        Vector3 FindCenterOfTheTriangle(Vector3 a, Vector3 b, Vector3 c)
        {
            return (a + b + c) * (1.0f / 3.0f);
        }

        /// <summary>角度制限の設定を Job 用に変換する。制限を使わない場合は上限を負値にする。</summary>
        SPCRJointDynamicsJob.AngleLimitConfig GetAnglesConfig()
        {
            if (!_UseLimitAngles)
                return new SPCRJointDynamicsJob.AngleLimitConfig { angleLimit = -1, limitFromRoot = _LimitFromRoot };
            return new SPCRJointDynamicsJob.AngleLimitConfig { angleLimit = _LimitAngle, limitFromRoot = _LimitFromRoot }; ;
        }

#if UNITY_EDITOR
        /// <summary>選択された種類の拘束・コライダー境界・衝突面などを Gizmo で描く。</summary>
        public void OnDrawGizmos()
        {
            if (!this.enabled)
            {
                return;
            }

            _Job.DrawGizmos_LateUpdatePoints();

            Gizmos.color = Color.magenta;
            _Job.DrawGizmos_Points(_IsDebugDrawPointGizmo);

            if (_IsDebugDraw_RuntimeColliderBounds && _ColliderTbl.Length > 0)
            {
                _Job.DrawGizmos_ColliderEx();
            }

            if (_IsDebugDraw_StructuralVertical)
            {
                Gizmos.color = new Color(0.8f, 0.4f, 0.4f);
                OnDrawGizms_Constraint(_ConstraintsStructuralVertical);
                _Job.DrawGizmos_Constraint(true, false, false, false, false);
            }
            if (_IsDebugDraw_StructuralHorizontal)
            {
                Gizmos.color = new Color(0.4f, 0.8f, 0.4f);
                OnDrawGizms_Constraint(_ConstraintsStructuralHorizontal);
                _Job.DrawGizmos_Constraint(false, true, false, false, false);
            }
            if (_IsDebugDraw_Shear)
            {
                Gizmos.color = new Color(0.4f, 0.4f, 0.8f);
                OnDrawGizms_Constraint(_ConstraintsShear);
                _Job.DrawGizmos_Constraint(false, false, true, false, false);
            }
            if (_IsDebugDraw_BendingVertical)
            {
                Gizmos.color = new Color(0.8f, 0.8f, 0.4f);
                OnDrawGizms_Constraint(_ConstraintsBendingVertical);
                _Job.DrawGizmos_Constraint(false, false, false, true, false);
            }
            if (_IsDebugDraw_BendingHorizontal)
            {
                Gizmos.color = new Color(0.4f, 0.8f, 0.8f);
                OnDrawGizms_Constraint(_ConstraintsBendingHorizontal);
                _Job.DrawGizmos_Constraint(false, false, false, false, true);
            }

            if (_IsDebugDraw_SurfaceFace && _IsEnableSurfaceCollision)
            {
                Gizmos.color = Color.red;
                OnDrawGizmo_SurfaceFaces();
                OnDrawGizms_Constraint(_ConstraintsStructuralVertical);
                OnDrawGizms_Constraint(_ConstraintsStructuralHorizontal);
                OnDrawGizms_Constraint(_ConstraintsShear);
            }
        }
#endif//UNITY_EDITOR
    }
}
