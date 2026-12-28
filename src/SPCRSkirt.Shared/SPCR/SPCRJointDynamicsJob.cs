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

// #define ENABLE_BURST
#if KKS
#define ENABLE_JOBSYSTEM
#endif

using System;
using SPCRSkirt.Core;
using Xpbd = SPCRSkirt.Core.SkirtXpbdSolverLogic;
using Vec3f = SPCRSkirt.Deform.Vec3f;
using UnityEngine;
#if ENABLE_JOBSYSTEM
using UnityEngine.Jobs;
using Unity.Collections;
using Unity.Jobs;
#else
using SPCR.KKCompat;
#endif//ENABLE_JOBSYSTEM

namespace SPCR
{
    /// <summary>
    /// SPCR 物理の計算本体（L1）。Job 用バッファを所有し、XPBD 拘束・接触・Grab ピン・角度制限・Settle を実行して、結果をボーンへ適用する。
    /// JobSystem が使える環境（KKS）ではシミュレーションを Job として実行し、それ以外（KK）ではメインスレッドで実行する。
    /// </summary>
    public partial class SPCRJointDynamicsJob
    {
        const float EPSILON = 0.001f;
        const float SQR_EPSILON = 1e-6f;

        /// <summary>初期化とパラメータ更新で Controller から渡す、1 ポイント分の入力データ。</summary>
        public struct Point
        {
            /// <summary>親ポイントの番号（無ければ -1）。</summary>
            public int Parent;
            /// <summary>接続先の子ポイントの番号（無ければ -1）。</summary>
            public int Child;
            /// <summary>ルートからの深さ（ルートは 0）。</summary>
            public int Depth;
            /// <summary>可動範囲の基準 Transform の番号（使わない場合は -1）。</summary>
            public int MovableLimitIndex;
            /// <summary>内外を反転したコライダーとの衝突を適用するか（0 / 1）。</summary>
            public int AppyInvertCollision;
            /// <summary>自身または親のスケールにほぼ 0 の成分があるか（0 / 1）。1 の場合はボーンの位置を書き換えない。</summary>
            public int HasSingularParentScale;
            /// <summary>元のアニメーション位置から動ける半径。負の値は制限なし。</summary>
            public float MovableLimitRadius;
            /// <summary>可動重み。0 は固定点、1 は可動点。</summary>
            public float Weight;
            /// <summary>質量。</summary>
            public float Mass;
            /// <summary>1/60 秒あたりの速度の残存率（抵抗を差し引いた値）。</summary>
            public float Resistance;
            /// <summary>元の姿勢へ戻す硬さ（0..1）。</summary>
            public float Hardness;
            /// <summary>摩擦の倍率。</summary>
            public float FrictionScale;
            /// <summary>擬似波の振幅の倍率。</summary>
            public float FakeWavePower;
            /// <summary>擬似波の位相のずれ。</summary>
            public float FakeWaveFreq;
            /// <summary>Rest 姿勢での親までの長さ。</summary>
            public float ParentLength;
            /// <summary>横方向の構造拘束の、伸び剛性・縮み剛性・許容する余長。</summary>
            public float HorizontalTension, HorizontalCompression, HorizontalSlack;
            /// <summary>せん断・縦曲げ・横曲げ・縦構造の各拘束の剛性。</summary>
            public float ShearStiffness, BendingVertical, BendingHorizontal, VerticalStiffness;
            /// <summary>風力の倍率。</summary>
            public float WindForceScale;
            /// <summary>衝突判定に使う半径。</summary>
            public float PointRadius;
            /// <summary>角度制限の効き具合（0..1）。</summary>
            public float LimitPower;
            /// <summary>倍率を適用済みの重力加速度。</summary>
            public Vector3 Gravity;
            /// <summary>重力の倍率。</summary>
            public float GravityScale;
            /// <summary>子へ向かうローカル空間のボーン軸。</summary>
            public Vector3 BoneAxis;
            /// <summary>Rest 姿勢でのワールド位置。</summary>
            public Vector3 Position;
            /// <summary>Rest 姿勢で親から自分へ向かうベクトル（親が無ければ下向き）。</summary>
            public Vector3 Direction;
        }

        /// <summary>シミュレーション中は変更しないポイントのパラメータ。各値の意味は <see cref="Point"/> と同じ。</summary>
        struct PointR
        {
            public int Parent;
            public int Child;
            public int Depth;
            public int AppyInvertCollision;
            public int HasSingularParentScale;
            public int MovableLimitIndex;
            public float MovableLimitRadius;
            public float Weight;
            public float Mass;
            public float Resistance;
            public float Hardness;
            public float FrictionScale;
            public float ParentLength;
            public float HorizontalTension, HorizontalCompression, HorizontalSlack;
            public float ShearStiffness, BendingVertical, BendingHorizontal, VerticalStiffness;
            public float WindForceScale;
            public float FakeWavePower;
            public float FakeWaveFreq;
            /// <summary>元のアニメーション位置へ寄せる割合（0..1）。</summary>
            public float ForceFadeRatio;
            public float PointRadius;
            public float LimitPower;
            public Vector3 Gravity;
            public float GravityScale;
            public Vector3 BoneAxis;
            /// <summary>初期化時のローカルスケール。</summary>
            public Vector3 InitialLocalScale;
            /// <summary>初期化時のローカル回転。ボーン姿勢の復元に使う。</summary>
            public Quaternion InitialLocalRotation;
            /// <summary>初期化時のローカル位置。ボーン姿勢の復元に使う。</summary>
            public Vector3 InitialLocalPosition;
        }

        /// <summary>シミュレーションで更新するポイントの状態。</summary>
        struct PointRW
        {
            /// <summary>ボーンへ適用する位置。</summary>
            public Vector3 Position_ToTransform;
            /// <summary>今回のフレームの、元のアニメーション位置。</summary>
            public Vector3 Position_CurrentTransform;
            /// <summary>前回のフレームの、元のアニメーション位置。</summary>
            public Vector3 Position_PreviousTransform;
            /// <summary>物理計算上の現在位置。</summary>
            public Vector3 Position_Current;
            /// <summary>物理計算上の直前の位置。現在位置との差が速度を表す。</summary>
            public Vector3 Position_Previous;
            /// <summary>最後に有効だった、親からのベクトル。親と重なったときの代替に使う。</summary>
            public Vector3 Direction_Previous;
            /// <summary>擬似波で揺らす方向。</summary>
            public Vector3 FakeWindDirection;
            /// <summary>捕まえている Grabber の番号（無ければ -1）。</summary>
            public int GrabberIndex;
            /// <summary>Grabber の中心から保つ距離。</summary>
            public float GrabberDistance;
            /// <summary>直近の接触で受けた摩擦。次のサブステップの減衰に使う。</summary>
            public float Friction;
        }

        /// <summary>Job へ渡す距離拘束 1 本分のデータ。</summary>
        public struct Constraint
        {
            /// <summary>辺とコライダーの衝突を判定するか（0 / 1）。</summary>
            public int IsCollision;
            /// <summary>拘束の種別。</summary>
            public SPCRJointDynamicsController.ConstraintType Type;
            /// <summary>一方の端のポイント番号。縦方向の構造拘束では親側。</summary>
            public int IndexA;
            /// <summary>もう一方の端のポイント番号。縦方向の構造拘束では子側。</summary>
            public int IndexB;
            /// <summary>拘束の基準長。</summary>
            public float Length;
        }

        /// <summary>シミュレーション中は変更しないコライダーのパラメータ。</summary>
        struct ColliderR
        {
            /// <summary>自キャラの手を表すビット。手以外は 0。</summary>
            public int SelfHand;
            public float Radius;
            public float RadiusTailScale;
            public float Height;
            public float Friction;
            public bool IsInverseCollider;
            /// <summary>姿勢の急変の監視対象か（0 / 1）。Settle の太もも持ち上げの対象判定にも使う。</summary>
            public int MonitorPoseSnap;
            public SPCRJointDynamicsCollider.ColliderForce ForceType;
        }

        /// <summary>毎フレーム更新するコライダーの姿勢と、衝突の大まかな判定（ブロードフェーズ）の結果。</summary>
        struct ColliderRW
        {
            /// <summary>サブステップ時点の位置。球では中心、カプセルでは始点側の端。</summary>
            public Vector3 Position_Current;
            /// <summary>サブステップ時点の、カプセルの始点から終点へのベクトル。</summary>
            public Vector3 Direction_Current;
            /// <summary>今回のフレームの Transform の位置。サブステップでは前回の値との間を補間する。</summary>
            public Vector3 Position_CurrentTransform;
            /// <summary>前回のフレームの Transform の位置。</summary>
            public Vector3 Position_PreviousTransform;
            /// <summary>今回のフレームの Transform の回転。</summary>
            public Quaternion Direction_CurrentTransform;
            /// <summary>前回のフレームの Transform の回転。</summary>
            public Quaternion Direction_PreviousTransform;
            /// <summary>Gizmo 表示用のワールド→ローカル変換行列。</summary>
            public Matrix4x4 WorldToLocal;
            /// <summary>Gizmo 表示用のローカル境界。</summary>
            public Bounds LocalBounds;
            /// <summary>余白を含むワールド境界（AABB）の最小値。</summary>
            public Vector3 WorldBoundsMin;
            /// <summary>余白を含むワールド境界（AABB）の最大値。</summary>
            public Vector3 WorldBoundsMax;
            /// <summary>スカート全体の境界と重なり、詳細判定の対象になるか（0 / 1）。</summary>
            public int ActiveBroadphase;
            /// <summary>衝突倍率を適用した半径。</summary>
            public float Radius;
            /// <summary>このフレームで有効か（0 / 1）。</summary>
            public int Enabled;
        }

        /// <summary>中心・回転・長さから、カプセルの始点と、始点から終点へのベクトルを求める。</summary>
        void ComputeCapsule(Vector3 SrcPos, Quaternion SrcRot, float SrcHeight, out Vector3 Head, out Vector3 Direction)
        {
            var dir = SrcRot * (Vector3.up * SrcHeight);
            var head = SrcPos - (dir * 0.5f);

            Head = head;
            Direction = dir;
        }

        /// <summary>中心・回転・長さから、カプセルの始点と終点を求める。</summary>
        void ComputeCapsule_Pos(Vector3 SrcPos, Quaternion SrcRot, float SrcHeight, out Vector3 Head, out Vector3 Tail)
        {
            var dir = SrcRot * (Vector3.up * SrcHeight);
            var head = SrcPos - (dir * 0.5f);

            Head = head;
            Tail = head + dir;
        }

        /// <summary>シミュレーション中は変更しない Grabber のパラメータ。</summary>
        struct GrabberR
        {
            public float Radius;
            public float Force;
        }

        /// <summary>毎フレーム更新する Grabber の状態。</summary>
        struct GrabberRW
        {
            public int Enabled;
            public Vector3 Position;
        }

        /// <summary>同時に使える Grab ピンのスロット数。</summary>
        public const int MaxGrabPins = 4;
        /// <summary>自キャラの左手・右手を表すビット。</summary>
        public const int SelfLeftHand = 1, SelfRightHand = 2;

        /// <summary>Grab ピン 1 スロット分の入力。</summary>
        public struct GrabPinR
        {
            /// <summary>スロットが有効か（0 / 1）。</summary>
            public int Active;
            /// <summary>固定するポイントの番号。</summary>
            public int PointIndex;
            /// <summary>目標のワールド位置。</summary>
            public Vector3 TargetPosition;
            /// <summary>固定の強さ（0..1）。1 で完全固定。</summary>
            public float Weight;
            /// <summary>影響範囲で、元の姿勢へ戻す硬さに掛ける倍率（0..1）。</summary>
            public float ReleaseHardnessScale;
            /// <summary>つかんでいる自キャラの手のビットと、目標の識別番号。</summary>
            public int SelfHand, TargetId;
        }

        /// <summary>角度制限の設定。</summary>
        public struct AngleLimitConfig
        {
            /// <summary>親子のボーンがなす角の上限（度）。負の値は制限なし。</summary>
            public float angleLimit;
            /// <summary>親ボーンの現在の向きではなく、元のアニメーション姿勢の向きを基準にするか。</summary>
            public bool limitFromRoot;
        }

        /// <summary>Controller が作成して Job へ渡す拘束テーブル。</summary>
        public sealed class ConstraintTable
        {
            /// <summary>求解順に並んだ拘束。縦方向の構造拘束は末尾にまとめる。</summary>
            public Constraint[] Edges;
            /// <summary>縦方向以外の拘束の数（縦方向の開始位置）と、基準長を記録した Rest 世代。</summary>
            public int NonVerticalCount, RestGeneration;
            /// <summary>Grab の影響を横方向へ伝えるための隣接辺。</summary>
            public Xpbd.Edge[] Horizontal;
            /// <summary>各チェーンのルートポイントの番号。</summary>
            public int[] Roots;
            /// <summary>横方向が環状か、横方向の構造拘束を計算するか、縦方向を伸縮しない剛体とみなすか。</summary>
            public bool Loop, ComputeHorizontal, Rigid;
        }

        /// <summary>サブステップ内でポイントごとに使う作業データ。サブステップをまたいで保持するのは <c>Stretch</c> だけ。</summary>
        struct PointWork
        {
            /// <summary>
            /// 開始位置・拘束を適用する前の予測位置・Grab による補正・接触による補正・解放に伴う移動。
            /// 補正量は速度の再構築で取り除く。
            /// </summary>
            public Vector3 Start, Free, GrabCompensation, ContactCompensation, ReleaseShift;
            /// <summary>角度制限と可動範囲制限による補正の累積。</summary>
            public Vector3 AngleCompensation, LimitCompensation;
            /// <summary>押し出し量が最大の接触法線と、それとは向きが異なる中で最大の接触法線。</summary>
            public Vector3 Normal0, Normal1;
            /// <summary>各接触法線に対応する押し出し量。</summary>
            public float Normal0Mag, Normal1Mag;
            /// <summary>縦方向の辺の伸び許容状態。</summary>
            public Xpbd.StretchState Stretch;
            /// <summary>適用済みのサブステップ係数 q。経路の中間点への配置も含む。</summary>
            public float Drive;
            /// <summary>Grab または解放による位置補正を受けたか。</summary>
            public bool HasGrabCorrection => Drive > 0f || ReleaseShift.sqrMagnitude > 0f;
            /// <summary>このポイントからピンまでの残り経路で到達できる距離の下限と上限。</summary>
            public float RemainingMin, RemainingMax;
            /// <summary>担当する Grab スロット（無ければ -1）と、割当長が完全固定ピンで確定済みか（0 / 1）。</summary>
            public int Slot, Locked;
        }

        /// <summary>Grab ピンの解決状態。</summary>
        struct PinWork
        {
            /// <summary>有効か・目標どおりに固定できないか・目標が補正されたか・直近に接触したコライダー番号 + 1（無ければ 0）。</summary>
            public int Valid, Missed, Clamped, NormalCollider;
            /// <summary>補間後の入力目標・解決後の目標・前回の入力目標・直近の接触法線。</summary>
            public Vector3 Raw, Target, PreviousRaw, Normal;
            /// <summary>前回の入力目標があるか（0 / 1）。</summary>
            public int HasPrevious;
            /// <summary>実際に適用する固定の強さ。</summary>
            public float Weight;
        }

        /// <summary>サブステップの求解後に残った誤差と診断値。サブステップごとに初期化する。</summary>
        struct Residual
        {
            /// <summary>可動範囲・Grab ピン・接触・縦方向の最大残差。</summary>
            public float Limit, Pin, Contact, Vertical;
            /// <summary>角度制限が働いた回数と、代替の回転軸を使った回数。</summary>
            public int AngleHitCount, AngleFallbackCount;
            /// <summary>角度制限の補正前の最大角度（度）と、補正による最大移動量。</summary>
            public float MaxAngleBefore, MaxAngleShift;
            /// <summary>緩和・RingAntiTwist・角度制限・接触の各段階の後の、縦方向の最大超過量。</summary>
            public float VResAfterRelax, VResAfterRing, VResAfterAngle, VResAfterContact;
            /// <summary>再構築した速度の最大値。</summary>
            public float MaxReconstructedSpeed;
        }

        /// <summary>
        /// Job が使う全バッファと要素数の所有者。
        /// バッファを破棄してよいのは、この所有者（または確定前の pending 側の所有者）だけ。
        /// </summary>
        struct Owned
        {
            public NativeArray<PointR> PointsR;
            public NativeArray<PointRW> PointsRW;
            /// <summary>ボーンへ適用する位置の一覧。親子の位置を参照するために使う。</summary>
            public NativeArray<Vector3> PointsP2T;
            public NativeArray<Vector3> MovableLimitTargets;
            public NativeArray<Constraint> Constraints;
            /// <summary>面衝突用の三角形のポイント番号。1 つの四角形につき 6 要素（三角形 2 つ）。</summary>
            public NativeArray<int> SurfaceConstraints;
            public NativeArray<ColliderR> CollidersR;
            public NativeArray<ColliderRW> CollidersRW;
            /// <summary>P-2b の有効コライダー番号。前半は点用、後半は辺・面用。</summary>
            public NativeArray<int> ActiveColliders;
            public NativeArray<Plane> FlatPlanes;
            public NativeArray<GrabberR> GrabbersR;
            public NativeArray<GrabberRW> GrabbersRW;
            public NativeArray<GrabPinR> GrabPins;
            /// <summary>非有限値から復帰した回数。</summary>
            public NativeArray<int> NanResetCounter;
            public NativeArray<L1Execution> Execution;
            public NativeArray<L1Pin> TracePins;
            /// <summary>拘束ごとの XPBD の λ。サブステップごとに 0 へ戻す。</summary>
            public NativeArray<float> ConstraintLambdas;
            /// <summary>横方向の隣接関係（CSR 形式）の、ポイントごとの開始位置。</summary>
            public NativeArray<int> HorizAdjStart;
            /// <summary>横方向の隣接関係（CSR 形式）の、隣接ポイント番号。</summary>
            public NativeArray<int> HorizAdjIdx;
            /// <summary>ポイントが属するチェーンの番号。</summary>
            public NativeArray<int> PointRootIds;
            /// <summary>影響の伝播と経路の割り当てで使う作業用のポイント番号列。</summary>
            public NativeArray<int> Queue;
            /// <summary>ポイントごとの Grab の影響状態。</summary>
            public NativeArray<Xpbd.GrabState> States;
            public NativeArray<PointWork> Work;
            public NativeArray<PinWork> Pins;
            /// <summary>有効な Grab スロットを処理順に並べたもの。</summary>
            public NativeArray<int> Order;
            public NativeArray<Residual> Residuals;
            /// <summary>ポイント・全拘束・縦方向以外の拘束・横方向の隣接要素・チェーンの数。</summary>
            public int PointCount, ConstraintCount, NonVerticalCount, AdjCount, RootCount;
            /// <summary>コライダー・面衝突用の番号・平面・Grabber の要素数と、基準長の Rest 世代。</summary>
            public int ColliderCount, SurfaceCount, PlaneCount, GrabberCount, RestGeneration;
            /// <summary>横方向が環状か、横方向の構造拘束を計算するか、縦方向を伸縮しない剛体とみなすか。</summary>
            public bool Loop, ComputeHorizontal, Rigid;
        }

        Owned _owned;
        bool _retiring, _lastSimulationActive;
        float _reachScale = 1.05f;
        int _spreadHops = 2;
        int _publishedFrame = -1;
        int _pausedFrame = -1;
        /// <summary>一時停止中のフレームで、指定スロットの Grab が保持されているか。</summary>
        public bool HasHeldGrab(int slot) => _bInitialized && (uint)slot < MaxGrabPins &&
            _pausedFrame == Time.frameCount && _published[slot].Valid != 0;
        readonly PinWork[] _published = new PinWork[MaxGrabPins];
        /// <summary>計算結果を公開するたびに進む世代番号。</summary>
        public int GrabGeneration { get; private set; }
        /// <summary>コライダーに阻まれて適用できなかった可動範囲制限の最大超過量。</summary>
        public float MovableLimitResidual { get; private set; }
        /// <summary>Grab ピンの目標と実際の位置の最大誤差。</summary>
        public float GrabResidual { get; private set; }
        /// <summary>接触の補正で解消しきれなかった最大の食い込み量。</summary>
        public float ContactResidual { get; private set; }
        /// <summary>縦方向の許容長を超えた最大の伸び量。</summary>
        public float VerticalResidual { get; private set; }
        /// <summary>角度制限が働いた回数。</summary>
        public int AngleHitCount { get; private set; }
        /// <summary>角度制限で代替の回転軸を使った回数。</summary>
        public int AngleFallbackCount { get; private set; }
        /// <summary>角度制限の対象となったボーンの、補正前の最大角度（度）。</summary>
        public float MaxAngleBefore { get; private set; }
        /// <summary>角度制限によるポイントの最大移動量。</summary>
        public float MaxAngleShift { get; private set; }
        /// <summary>拘束の緩和後の、縦方向の最大超過量。</summary>
        public float VResAfterRelax { get; private set; }
        /// <summary>RingAntiTwist 適用後の、縦方向の最大超過量。</summary>
        public float VResAfterRing { get; private set; }
        /// <summary>角度制限後の、縦方向の最大超過量。</summary>
        public float VResAfterAngle { get; private set; }
        /// <summary>最終接触後の、縦方向の最大超過量。</summary>
        public float VResAfterContact { get; private set; }
        /// <summary>速度の再構築で求めた最大の速さ。</summary>
        public float MaxReconstructedSpeed { get; private set; }

        bool _bInitialized = false;
#if ENABLE_JOBSYSTEM
        JobHandle _hJob = default;
#endif//ENABLE_JOBSYSTEM
        Transform _RootBone;
        Quaternion _PreviousRootRotation;
        Vector3 _PreviousRootPosition;
        int _MaxPointDepth;
        Transform[] _PointTransforms;

        Transform[] _MovableLimitTargetTransforms;

        SPCRJointDynamicsCollider[] _RefColliders;
        Transform[] _CollidersTransforms;
        private byte[] _ColliderGroupEnabled = new byte[0];

        Transform[] _FlatPlanesTransform;
        SPCRJointDynamicsPointGrabber[] _RefGrabbers;
        AngleLimitConfig _AngleLockConfig;
        float _FakeWaveCounter;

        /// <summary>JobSystem が使える環境でも、シミュレーションをメインスレッドで実行するか。</summary>
        public static bool ForceMainThread = false;
        /// <summary>P-2a: サブステップ冒頭の重複するブロードフェーズを省略するか。</summary>
        public static bool SkipRedundantInitialBroadphase = true;
        /// <summary>P-2b: 有効なコライダーだけを事前に列挙して走査するか。</summary>
        public static bool CompactActiveColliders = true;
        private float _lastStepTime;
        private int _lastSubSteps;
        private L1NanResets _nanResets;
        private bool _scheduled = false;
        private int _settleCount;
        private float _previousStepTime;
        private float _lastSettleTime = -10.0f;
        // 接触計算用の履歴は一時停止中も進むため、姿勢急変の判定には、積分・Settle・リセットでだけ進む別の基準を使う。
        private Vector3 _snapBaseRootPosition;
        private Quaternion _snapBaseRootRotation;
        private SnapColliderBaseline[] _snapBaseColliders = new SnapColliderBaseline[0];

        /// <summary>姿勢急変の判定で比較する、監視対象コライダー 1 つ分の基準姿勢。</summary>
        private struct SnapColliderBaseline
        {
            /// <summary>中心のワールド位置。</summary>
            public Vector3 Position;
            /// <summary>カプセル軸のワールド方向。</summary>
            public Vector3 Axis;
            /// <summary>基準が記録済みか。無効なコライダーや監視対象外では false。</summary>
            public bool Valid;
        }
        private System.Collections.Generic.List<RaisedCapsuleInfo> _settleRaisedCapsules = new System.Collections.Generic.List<RaisedCapsuleInfo>();
        private bool[] _settleResolved;

        /// <summary>Settle で持ち上げ対象とする、水平に近い太もものカプセルの情報。</summary>
        private struct RaisedCapsuleInfo
        {
            /// <summary>腰の中心に近い側の端。</summary>
            public Vector3 HipEnd;
            /// <summary>腰の中心から遠い側の端。</summary>
            public Vector3 KneeEnd;
            /// <summary>腰側の端から膝側の端へ向かう水平方向の単位ベクトル。</summary>
            public Vector3 ThighHorizDir;
            public float Radius;
            public float TailScale;
        }

        /// <summary>全成分が有限値か。</summary>
        static bool IsFinite(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z)
                && !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);
        }

        /// <summary>ルートと先頭付近のポイントの状態をまとめた、デバッグ用の文字列を返す。計算中は待たずにその旨を返す。</summary>
        public string GetDebugTelemetry()
        {
            if (_scheduled) return "Simulation pending";
            if (!_bInitialized || !_owned.PointsRW.IsCreated || _owned.PointCount == 0)
            {
                return "Not initialized";
            }

            int tipIdx = Mathf.Min(3, _owned.PointCount - 1);
            var rootRW = _owned.PointsRW[0];
            var tipRW = _owned.PointsRW[tipIdx];
            var tipR = (_owned.PointsR.IsCreated && tipIdx < _owned.PointCount) ? _owned.PointsR[tipIdx] : default(PointR);
            int cstCount = ConstraintCount;
            Vector3 rootLive = (_PointTransforms != null && _PointTransforms[0] != null) ? _PointTransforms[0].position : Vector3.zero;
            Vector3 tipLive = (_PointTransforms != null && _PointTransforms[tipIdx] != null) ? _PointTransforms[tipIdx].position : Vector3.zero;
            float deltaTip = (tipRW.Position_Current - tipRW.Position_CurrentTransform).magnitude;

            string rootBoneName = _RootBone != null ? _RootBone.name : "null";

            return string.Format(
                "StepTime={0:F4} Sub={1} NaNResets={2} Settles={11} | Root Rest={3:F3} Live={4:F3} | Tip[{5}] Rest={6:F3} Sim={7:F3} Applied={8:F3} Live={9:F3} |Sim-Rest|={10:F4} | G=({12:F1},{13:F1},{14:F1}) H={15:F4} Lim={16:F0} Cst={17} RootBone={18}",
                _lastStepTime, _lastSubSteps, _nanResets.Total,
                rootRW.Position_CurrentTransform, rootLive,
                tipIdx, tipRW.Position_CurrentTransform, tipRW.Position_Current, tipRW.Position_ToTransform, tipLive, deltaTip, _settleCount,
                tipR.Gravity.x, tipR.Gravity.y, tipR.Gravity.z, tipR.Hardness, _AngleLockConfig.angleLimit, cstCount, rootBoneName);
        }

        /// <summary>姿勢の急変を検出したか（理由は返さない）。</summary>
        public bool DetectPoseSnap(Transform rootTransform, float maxRootDist, float maxRootAngleDeg, float maxColliderAngleDeg)
        {
            return DetectPoseSnap(rootTransform, maxRootDist, maxRootAngleDeg, maxColliderAngleDeg, out _);
        }

        /// <summary>
        /// 姿勢の急変を検出したかを、理由とともに返す。直前の Settle から 0.35 秒以内は検出しない。
        /// </summary>
        internal bool DetectPoseSnap(Transform rootTransform, float maxRootDist, float maxRootAngleDeg,
            float maxColliderAngleDeg, out L1Reason reason)
        {
            return DetectPoseSnap(rootTransform, maxRootDist, maxRootAngleDeg, maxColliderAngleDeg, false, out reason);
        }

        /// <summary>
        /// ルートの移動・回転、または監視対象カプセルの軸の回転・中心の移動が、観測基準からしきい値を超えたかを判定する。
        /// 基準は積分・Settle・リセットでだけ進むため、積分しないフレームが続く間の変化も累積して検出する。
        /// </summary>
        /// <param name="rootTransform">ルートの Transform。</param>
        /// <param name="maxRootDist">ルートとカプセル中心の移動距離のしきい値。0 以下は判定しない。</param>
        /// <param name="maxRootAngleDeg">ルートの回転角のしきい値（度）。0 以下は判定しない。</param>
        /// <param name="maxColliderAngleDeg">カプセル軸の回転角のしきい値（度）。0 以下は判定しない。</param>
        /// <param name="bypassCooldown">この判定に限り、直前の Settle から 0.35 秒間の抑止を適用しないか。</param>
        /// <param name="reason">検出または抑止の理由。</param>
        internal bool DetectPoseSnap(Transform rootTransform, float maxRootDist, float maxRootAngleDeg,
            float maxColliderAngleDeg, bool bypassCooldown, out L1Reason reason)
        {
            reason = L1Reason.None;
            if (!_bInitialized || rootTransform == null) return false;
            TrackPoseSnapColliderActivation();
            if (!bypassCooldown && Time.unscaledTime - _lastSettleTime < 0.35f)
            {
                reason = L1Reason.Cooldown;
                return false;
            }

            if (maxRootDist > 0.0f && (rootTransform.position - _snapBaseRootPosition).sqrMagnitude > maxRootDist * maxRootDist)
            {
                reason = L1Reason.RootMove;
                return true;
            }

            if (maxRootAngleDeg > 0.0f && Quaternion.Angle(rootTransform.rotation, _snapBaseRootRotation) > maxRootAngleDeg)
            {
                reason = L1Reason.RootRotation;
                return true;
            }

            if (maxColliderAngleDeg <= 0.0f && maxRootDist <= 0.0f) return false;
            for (int i = 0; i < _snapBaseColliders.Length; ++i)
            {
                var baseline = _snapBaseColliders[i];
                if (!baseline.Valid) continue;
                var t = _RefColliders[i].transform;
                if (maxColliderAngleDeg > 0.0f)
                {
                    float axisAngle = Vector3.Angle(t.rotation * Vector3.up, baseline.Axis);
                    // 両端の半径が等しければ、180 度反転しても同じ形なので軸の向きを区別しない。
                    bool tapered = Mathf.Abs(_owned.CollidersR[i].RadiusTailScale - 1.0f) > 1e-4f;
                    if (!tapered && axisAngle > 90.0f) axisAngle = 180.0f - axisAngle;
                    if (axisAngle > maxColliderAngleDeg)
                    {
                        reason = L1Reason.ColliderRotation;
                        return true;
                    }
                }
                if (maxRootDist > 0.0f && (t.position - baseline.Position).sqrMagnitude > maxRootDist * maxRootDist)
                {
                    reason = L1Reason.ColliderMove;
                    return true;
                }
            }

            return false;
        }

        /// <summary>姿勢急変の監視対象として、現在比較できるコライダーか。</summary>
        private bool IsPoseSnapColliderActive(int index)
        {
            var colR = _owned.CollidersR[index];
            if (colR.MonitorPoseSnap == 0 || colR.Height <= EPSILON) return false;
            if (index < _ColliderGroupEnabled.Length && _ColliderGroupEnabled[index] == 0) return false;
            var refCol = _RefColliders[index];
            return refCol != null && refCol.isActiveAndEnabled;
        }

        /// <summary>指定したコライダーの観測基準を、現在の姿勢へ合わせる。比較できない場合は基準を無効にする。</summary>
        private void CapturePoseSnapCollider(int index)
        {
            var baseline = new SnapColliderBaseline();
            if (IsPoseSnapColliderActive(index))
            {
                var t = _RefColliders[index].transform;
                baseline.Position = t.position;
                baseline.Axis = t.rotation * Vector3.up;
                baseline.Valid = true;
            }
            _snapBaseColliders[index] = baseline;
        }

        /// <summary>有効状態の変化だけを観測基準へ反映する。新しく有効になったコライダーは、急変とみなさず現在の姿勢を基準にする。</summary>
        private void TrackPoseSnapColliderActivation()
        {
            for (int i = 0; i < _snapBaseColliders.Length; ++i)
                if (_snapBaseColliders[i].Valid != IsPoseSnapColliderActive(i)) CapturePoseSnapCollider(i);
        }

        /// <summary>ルートと全コライダーの観測基準を、現在の姿勢へ合わせる。初期化・リセット・Settle・積分の完了時に呼ぶ。</summary>
        private void SyncPoseSnapBaseline(Vector3 rootPosition, Quaternion rootRotation)
        {
            _snapBaseRootPosition = rootPosition;
            _snapBaseRootRotation = rootRotation;
            RefreshPoseSnapColliderBaselines();
        }

        /// <summary>コライダーの観測基準だけを現在の姿勢へ合わせる。体型の再フィットを、姿勢の急変と誤認しないために使う。</summary>
        internal void RefreshPoseSnapColliderBaselines()
        {
            if (!_bInitialized) return;
            for (int i = 0; i < _snapBaseColliders.Length; ++i) CapturePoseSnapCollider(i);
        }

        /// <summary>擬似波の位相を初期値へ戻す。通常の Settle とリセットでは位相を維持するため、必要な場合だけ呼ぶ。</summary>
        internal void ResetFakeWaveCounter()
        {
            _FakeWaveCounter = 0.0f;
        }

        /// <summary>true の場合 Settle の太もも持ち上げ（unbury）パスを抑止する。</summary>
        public bool DisableUnbury;

        /// <summary>
        /// 現在の姿勢に合わせて布を落ち着かせ、結果を即座にボーンへ適用する。
        /// 初期姿勢への復元、コライダーの同期、太ももに埋まったポイントの持ち上げ、減衰付きの反復計算を、すべてメインスレッドで行う。
        /// </summary>
        /// <param name="rootTransform">ルートの Transform。</param>
        /// <param name="settleSteps">反復回数（1..60 に制限）。持ち上げ対象が無い場合は最大 8 回。</param>
        /// <param name="flareAngleDeg">追加の持ち上げ量を決める角度（度）。</param>
        /// <param name="settleDamping">反復中の移動量に掛ける減衰率（0.3..0.98 に制限）。</param>
        /// <param name="normalStepTime">最後の 1 回で使う、通常時のサブステップ時間（秒）。</param>
        /// <param name="enableSurfaceCollision">面衝突を行うか。</param>
        /// <param name="collisionScale">コライダー半径の倍率。</param>
        /// <param name="relaxation">拘束緩和の反復回数。最後の 1 回以外は 3 以上にする。</param>
        /// <param name="ringAntiTwist">腰まわりのねじれを打ち消す強さ。</param>
        public void Settle(
            Transform rootTransform,
            int settleSteps,
            float flareAngleDeg,
            float settleDamping,
            float normalStepTime,
            bool enableSurfaceCollision,
            float collisionScale,
            int relaxation,
            float ringAntiTwist = 0.35f)
        {
            if (!_bInitialized || rootTransform == null || _owned.PointCount == 0) return;

            _settleCount++;
            _lastSettleTime = Time.unscaledTime;
            _previousStepTime = 0.0f;
            WaitJob();
            if (_tracing) PrepareTrace();
            _publishedFrame = -1;
            for (int i = 0; i < MaxGrabPins; ++i) _owned.Pins[i] = default;
            for (int i = 0; i < _owned.PointCount; ++i) _owned.Work[i] = default;

            // 1. 初期ローカル姿勢（スケールを除く）へ戻し、固定ルートと Rest 位置へ現在のキャラ姿勢を反映する
            if (_PointTransforms != null && _owned.PointsR.IsCreated)
            {
                for (int i = 0; i < _owned.PointCount; ++i)
                {
                    var t = _PointTransforms[i];
                    if (t == null) continue;
                    var ptR = _owned.PointsR[i];
                    t.localRotation = ptR.InitialLocalRotation;
                    t.localPosition = ptR.InitialLocalPosition;
                }
            }

            // 2. 現在の Transform の位置を取得する
            for (int i = 0; i < _owned.PointCount; ++i)
            {
                Vector3 pos = _PointTransforms[i] != null ? _PointTransforms[i].position : Vector3.zero;
                var ptRW = _owned.PointsRW[i];
                ptRW.Position_CurrentTransform = pos;
                ptRW.Position_PreviousTransform = pos;
                ptRW.Position_Current = pos;
                ptRW.Position_Previous = pos;
                ptRW.Friction = 0.0f;
                _owned.PointsRW[i] = ptRW;
            }

            // 3. コライダー・平面・可動範囲の基準位置を同期する
            if (_RefColliders != null && _owned.CollidersR.IsCreated && _owned.CollidersRW.IsCreated)
            {
                int len = Mathf.Min(_RefColliders.Length, ColliderCount);
                for (int i = 0; i < len; ++i)
                {
                    var src = _RefColliders[i];
                    var dst = _owned.CollidersRW[i];
                    if (src != null)
                    {
                        var t = src.transform;
                        // グループ別の有効判定を優先する（共有コライダープool 対応）。
                        // UpdateColliderParams で一度も設定されていない場合は
                        // 従来どおりプロキシの活性で判定する。
                        bool groupEnabled = i < _ColliderGroupEnabled.Length
                            ? _ColliderGroupEnabled[i] != 0
                            : src.isActiveAndEnabled;
                        dst.Enabled = groupEnabled && src.isActiveAndEnabled ? 1 : 0;
                        dst.Position_CurrentTransform = dst.Position_PreviousTransform = t.position;
                        dst.Direction_CurrentTransform = dst.Direction_PreviousTransform = t.rotation;
                        dst.WorldToLocal = t.worldToLocalMatrix;
                        ComputeCapsule(
                            dst.Position_CurrentTransform,
                            dst.Direction_CurrentTransform,
                            _owned.CollidersR[i].Height,
                            out dst.Position_Current,
                            out dst.Direction_Current);
                    }
                    else
                    {
                        dst.Enabled = 0;
                    }
                    _owned.CollidersRW[i] = dst;
                }
            }

            for (int i = 0; i < _FlatPlanesTransform?.Length; ++i)
            {
                var flatPlane = _FlatPlanesTransform[i];
                if (flatPlane == null) continue;
                var plane = new Plane();
                plane.SetNormalAndPosition(flatPlane.up, flatPlane.position);
                _owned.FlatPlanes[i] = plane;
            }

            for (int i = 0; i < _MovableLimitTargetTransforms?.Length; ++i)
            {
                var limitTarget = _MovableLimitTargetTransforms[i];
                if (limitTarget == null) continue;
                _owned.MovableLimitTargets[i] = limitTarget.position;
            }

            // 4. 固定ルートと最初の子までの区間から、腰の中心とスカートの上方向を求める
            Vector3 waistCenter = Vector3.zero;
            int fixedCount = 0;
            Vector3 restDownSum = Vector3.zero;
            for (int i = 0; i < _owned.PointCount; ++i)
            {
                if (_owned.PointsR[i].Weight <= EPSILON)
                {
                    waistCenter += _owned.PointsRW[i].Position_CurrentTransform;
                    fixedCount++;
                }
                else
                {
                    int parentIdx = _owned.PointsR[i].Parent;
                    if (parentIdx >= 0 && parentIdx < _owned.PointCount && _owned.PointsR[parentIdx].Weight <= EPSILON)
                    {
                        restDownSum += _owned.PointsRW[i].Position_CurrentTransform - _owned.PointsRW[parentIdx].Position_CurrentTransform;
                    }
                }
            }
            if (fixedCount > 0)
            {
                waistCenter /= fixedCount;
            }
            else
            {
                waistCenter = rootTransform.position;
            }

            Vector3 skirtUp = restDownSum.sqrMagnitude > 1e-6f ? (-restDownSum.normalized) : Vector3.up;
            bool allowLift = Vector3.Dot(skirtUp, Vector3.up) > 0.25f;
            Vector3 upAxis = allowLift ? Vector3.up : skirtUp;

            // 5. 持ち上がった（鉛直から約 41 度を超えて傾いた）太もも状のカプセルを集める
            _settleRaisedCapsules.Clear();
            if (allowLift && !DisableUnbury && _owned.CollidersR.IsCreated && _owned.CollidersRW.IsCreated)
            {
                for (int i = 0; i < ColliderCount; ++i)
                {
                    if (_owned.CollidersRW[i].Enabled == 0 || _owned.CollidersR[i].MonitorPoseSnap == 0 || _owned.CollidersR[i].IsInverseCollider || _owned.CollidersR[i].Height <= EPSILON)
                        continue;

                    Vector3 capVec = _owned.CollidersRW[i].Direction_Current;
                    float capLen = capVec.magnitude;
                    if (capLen <= EPSILON) continue;
                    Vector3 capAxis = capVec / capLen;
                    if (Mathf.Abs(Vector3.Dot(capAxis, upAxis)) >= 0.75f)
                        continue;

                    Vector3 head = _owned.CollidersRW[i].Position_Current;
                    Vector3 tail = head + capVec;
                    bool headCloser = (head - waistCenter).sqrMagnitude <= (tail - waistCenter).sqrMagnitude;
                    Vector3 hipEnd = headCloser ? head : tail;
                    Vector3 kneeEnd = headCloser ? tail : head;

                    Vector3 horiz = kneeEnd - hipEnd;
                    horiz -= upAxis * Vector3.Dot(horiz, upAxis);
                    if (horiz.sqrMagnitude <= 1e-6f) horiz = rootTransform.forward;
                    horiz.Normalize();

                    _settleRaisedCapsules.Add(new RaisedCapsuleInfo
                    {
                        HipEnd = hipEnd,
                        KneeEnd = kneeEnd,
                        ThighHorizDir = horiz,
                        Radius = _owned.CollidersR[i].Radius,
                        TailScale = _owned.CollidersR[i].RadiusTailScale
                    });
                }
            }

            // 6. Rest 形状を保ったまま、方向を考慮して埋まりを解消する（T ポーズで立っているときは変形させない）
            int steps;
            float settleStepTime;
            if (_settleRaisedCapsules.Count == 0)
            {
                steps = Mathf.Min(Mathf.Clamp(settleSteps, 1, 60), 8);
                settleStepTime = 0.016f;
            }
            else
            {
                for (int i = 0; i < _owned.PointCount; ++i)
                {
                    _settleResolved[i] = _owned.PointsR[i].Weight <= EPSILON;
                }

                float extraLiftSin = Mathf.Sin(Mathf.Clamp(flareAngleDeg, 0.0f, 45.0f) * Mathf.Deg2Rad) * 0.25f;

                for (int pass = 0; pass < _owned.PointCount; ++pass)
                {
                    bool anyUpdated = false;
                    for (int i = 0; i < _owned.PointCount; ++i)
                    {
                        if (_settleResolved[i]) continue;
                        int p = _owned.PointsR[i].Parent;
                        if (p < 0 || p >= _owned.PointCount)
                        {
                            _settleResolved[i] = true;
                            continue;
                        }
                        if (!_settleResolved[p]) continue;

                        Vector3 parentPos = _owned.PointsRW[p].Position_Current;
                        Vector3 candidate = parentPos + (_owned.PointsRW[i].Position_CurrentTransform - _owned.PointsRW[p].Position_CurrentTransform);
                        float candY = Vector3.Dot(candidate, upAxis);

                        bool overlapped = false;
                        float bestTopY = candY;
                        Vector3 bestThighHorizDir = Vector3.forward;

                        for (int c = 0; c < _settleRaisedCapsules.Count; ++c)
                        {
                            var rc = _settleRaisedCapsules[c];
                            if (Vector3.Dot(candidate - waistCenter, rc.ThighHorizDir) <= -0.02f)
                                continue;

                            Vector3 seg = rc.KneeEnd - rc.HipEnd;
                            Vector3 segH = seg - upAxis * Vector3.Dot(seg, upAxis);
                            float segHSqr = segH.sqrMagnitude;
                            Vector3 toCand = candidate - rc.HipEnd;
                            Vector3 toCandH = toCand - upAxis * Vector3.Dot(toCand, upAxis);
                            float t = segHSqr > 1e-6f ? Mathf.Clamp01(Vector3.Dot(toCandH, segH) / segHSqr) : 0.0f;

                            Vector3 q = Vector3.Lerp(rc.HipEnd, rc.KneeEnd, t);
                            Vector3 diff = candidate - q;
                            Vector3 diffH = diff - upAxis * Vector3.Dot(diff, upAxis);
                            float horizDist = diffH.magnitude;
                            float effR = rc.Radius * Mathf.Lerp(1.0f, rc.TailScale, t) + _owned.PointsR[i].PointRadius + 0.015f;
                            float capTopY = Vector3.Dot(q, upAxis) + effR;

                            if (horizDist < effR + 0.04f && candY < capTopY)
                            {
                                if (!overlapped || capTopY > bestTopY)
                                {
                                    overlapped = true;
                                    bestTopY = capTopY;
                                    bestThighHorizDir = rc.ThighHorizDir;
                                }
                            }
                        }

                        if (overlapped)
                        {
                            float parentY = Vector3.Dot(parentPos, upAxis);
                            float segLen = Mathf.Max(_owned.PointsR[i].ParentLength, 0.01f);
                            float dy = Mathf.Clamp(bestTopY - parentY, -segLen * 0.5f, segLen * 0.92f);
                            dy = Mathf.Max(dy, segLen * extraLiftSin);
                            dy = Mathf.Clamp(dy, -segLen * 0.5f, segLen * 0.92f);
                            float dh = Mathf.Sqrt(Mathf.Max(0.0f, segLen * segLen - dy * dy));
                            Vector3 horizDir = bestThighHorizDir;
                            Vector3 radial = parentPos - waistCenter;
                            radial -= upAxis * Vector3.Dot(radial, upAxis);
                            if (radial.sqrMagnitude > 1e-6f)
                            {
                                Vector3 blended = radial.normalized * 0.45f + bestThighHorizDir * 0.55f;
                                if (blended.sqrMagnitude > 1e-6f) horizDir = blended.normalized;
                            }
                            candidate = parentPos + upAxis * dy + horizDir * dh;
                        }

                        var ptRW = _owned.PointsRW[i];
                        ptRW.Position_Current = candidate;
                        ptRW.Position_Previous = candidate;
                        ptRW.Friction = 0.0f;
                        _owned.PointsRW[i] = ptRW;
                        _settleResolved[i] = true;
                        anyUpdated = true;
                    }
                    if (!anyUpdated) break;
                }

                steps = Mathf.Clamp(settleSteps, 1, 60);
                settleStepTime = 0.020f;
            }

            // 7. 重力と減衰付き Verlet 積分で、布をコライダーの上へ同期的に落ち着かせる
            float clampedDamping = Mathf.Clamp(settleDamping, 0.3f, 0.98f);
            float clampedColScale = Mathf.Clamp01(collisionScale);
            int settleRelax = Mathf.Max(3, relaxation);

            for (int s = 0; s < steps; ++s)
            {
                var job = new JobExecuteSimulation();
                BindSolverArrays(ref job);
                job.SettleSteps = steps;
                job.IsSettleMode = s + 1 < steps;
                job.AllowAngleLimitInSettle = (s >= steps / 2);
                job.SettleDamping = clampedDamping;
                job.StepTime = job.IsSettleMode ? settleStepTime : normalStepTime;
                job.PreviousStepTime = 0.0f;
                job.SubSteps = 1;
                job.RootPosition = rootTransform.position;
                job.PreviousRootPosition = rootTransform.position;
                job.RootSlideLimit = -1.0f;
                job.RootRotation = rootTransform.rotation;
                job.PreviousRootRotation = rootTransform.rotation;
                job.RootRotateLimit = -1.0f;
                job.CollisionScale = clampedColScale;
                job.EnableSurfaceCollision = enableSurfaceCollision;
                job.Relaxation = job.IsSettleMode ? settleRelax : Mathf.Max(1, relaxation);
                job.BlendRatio = 0.0f;
                job.IsFakeWave = false;
                job.FakeWaveSpeed = 0.0f;
                job.FakeWavePower = 0.0f;
                job.FakeWaveCounter = 0.0f;
                job.AngleLockConfig = _AngleLockConfig;
                job.MaxPointDepth = _MaxPointDepth;
                job.RingAntiTwist = ringAntiTwist;
                job.Execute();
            }

            // 8. 残った速度を 0 にし、落ち着いた姿勢を即座に Transform へ適用する
            for (int i = 0; i < _owned.PointCount; ++i)
            {
                var ptRW = _owned.PointsRW[i];
                if (!IsFinite(ptRW.Position_Current))
                {
                    ptRW.Position_Current = ptRW.Position_CurrentTransform;
                }
                ptRW.Position_Previous = ptRW.Position_Current;
                ptRW.Position_ToTransform = ptRW.Position_Current;
                ptRW.Friction = 0.0f;
                _owned.PointsRW[i] = ptRW;
                _owned.PointsP2T[i] = ptRW.Position_Current;
            }

            _PreviousRootPosition = rootTransform.position;
            _PreviousRootRotation = rootTransform.rotation;
            SyncPoseSnapBaseline(_PreviousRootPosition, _PreviousRootRotation);

            var applyJob = new JobApplySimlationResult();
            applyJob.PointsR = _owned.PointsR;
            applyJob.PointsRW = _owned.PointsRW;
            applyJob.PointsP2T = _owned.PointsP2T;
            applyJob.BlendRatio = 0.0f;
            long boneStart = _tracing ? Timestamp() : 0;
            JobSchedule(_PointTransforms, applyJob);
            if (_tracing) _record.BoneTicks = Timestamp() - boneStart;
            Publish();
            if (_tracing) CompleteTrace();
        }

        /// <summary>初期化済みか。</summary>
        public bool IsInitialized => _bInitialized;
        /// <summary>拘束の数。</summary>
        public int ConstraintCount => _owned.ConstraintCount;
        /// <summary>ポイントの数。</summary>
        public int PointCount => _owned.PointCount;
        /// <summary>コライダーの数。</summary>
        public int ColliderCount => _owned.ColliderCount;

        /// <summary>指定番号のコライダーの寸法・摩擦・有効状態などを更新する。実行中の Job があれば完了を待つ。</summary>
        /// <param name="index">コライダー番号。</param>
        /// <param name="radius">始点側の端の半径。</param>
        /// <param name="height">カプセルの軸の長さ（球なら 0）。</param>
        /// <param name="friction">摩擦係数。</param>
        /// <param name="isInverse">内外を反転したコライダーか。</param>
        /// <param name="forceType">面衝突時の押し出し方向の強制方法。</param>
        /// <param name="enabled">このグループで有効にするか。</param>
        /// <param name="radiusTailScale">終点側の端の半径倍率。</param>
        /// <param name="selfHand">自キャラの手を表すビット。手以外は 0。</param>
        public void UpdateColliderParams(int index, float radius, float height, float friction, bool isInverse, SPCRJointDynamicsCollider.ColliderForce forceType, bool enabled, float radiusTailScale = 1.0f, int selfHand = 0)
        {
            if (!_bInitialized || !_owned.CollidersR.IsCreated || !_owned.CollidersRW.IsCreated) return;
            if (index < 0 || index >= ColliderCount) return;
            WaitJob();
            var colR = _owned.CollidersR[index];
            colR.Radius = radius;
            colR.RadiusTailScale = radiusTailScale;
            colR.Height = height;
            colR.Friction = friction;
            colR.IsInverseCollider = isInverse;
            colR.ForceType = forceType;
            colR.SelfHand = selfHand;
            _owned.CollidersR[index] = colR;

            var colRW = _owned.CollidersRW[index];
            colRW.Enabled = enabled ? 1 : 0;
            _owned.CollidersRW[index] = colRW;
            _ColliderGroupEnabled[index] = enabled ? (byte)1 : (byte)0;
        }

        /// <summary>指定したポイントを元のアニメーション位置へ寄せる割合を設定する。</summary>
        public void SetPointDynamicsRatio(int Index, float Ratio)
        {
            if (!_bInitialized) return;
            if (!_owned.PointsR.IsCreated) return;
            if ((uint)Index >= (uint)_owned.PointCount) return;
            WaitJob();
            var ptR = _owned.PointsR[Index];
            ptR.ForceFadeRatio = Ratio;
            _owned.PointsR[Index] = ptR;
        }

        /// <summary>全ポイントの重力を、深さ別の倍率を保って更新する。</summary>
        public void SetGravityInPlace(Vector3 gravity)
        {
            if (!_bInitialized || !_owned.PointsR.IsCreated) return;
            WaitJob();

            for (int i = 0; i < _owned.PointCount; ++i)
            {
                var ptR = _owned.PointsR[i];
                ptR.Gravity = gravity * ptR.GravityScale;
                _owned.PointsR[i] = ptR;
            }
        }

        /// <summary>全ポイントの横方向の伸び剛性を更新する。0..1 に制限し、非有限値は 0.65 とする。</summary>
        public void SetHorizontalTensionInPlace(float value)
        {
            if (!_bInitialized) return;
            WaitJob();
            value = float.IsNaN(value) || float.IsInfinity(value) ? 0.65f : Mathf.Clamp01(value);
            for (int i = 0; i < _owned.PointCount; ++i)
            {
                var point = _owned.PointsR[i];
                point.HorizontalTension = value;
                _owned.PointsR[i] = point;
            }
        }

        /// <summary>全ポイントの横方向の縮み剛性を更新する。0..1 に制限し、非有限値は 0.45 とする。</summary>
        public void SetHorizontalCompressionInPlace(float value)
        {
            if (!_bInitialized) return;
            WaitJob();
            value = float.IsNaN(value) || float.IsInfinity(value) ? 0.45f : Mathf.Clamp01(value);
            for (int i = 0; i < _owned.PointCount; ++i)
            {
                var point = _owned.PointsR[i];
                point.HorizontalCompression = value;
                _owned.PointsR[i] = point;
            }
        }

        /// <summary>Grab の最大到達倍率（1..1.3）と横方向の伝播ホップ数（0..3）を設定する。</summary>
        public void SetGrabGlobalTuning(float reachScale, int spreadHops)
        {
            _reachScale = float.IsNaN(reachScale) || float.IsInfinity(reachScale)
                ? 1.05f : Mathf.Clamp(reachScale, 1f, 1.3f);
            _spreadHops = Mathf.Clamp(spreadHops, 0, 3);
        }

        /// <summary>両方の入力が有効で、同じポイント・目標・手を指しているか。</summary>
        static bool SameTarget(GrabPinR a, GrabPinR b)
        {
            return a.Active != 0 && b.Active != 0 && a.PointIndex == b.PointIndex &&
                a.TargetId == b.TargetId && a.SelfHand == b.SelfHand;
        }

        /// <summary>ピンの対象が変わった場合に、前回の解決状態と公開済みの結果を破棄する。目標位置だけの変更では破棄しない。</summary>
        public void InvalidatePin(int slot, GrabPinR old, GrabPinR next)
        {
            if (!_bInitialized || SameTarget(old, next) || (old.Active == 0 && next.Active == 0)) return;
            WaitJob();
            _owned.Pins[slot] = default;
            _published[slot] = default;
        }

        /// <summary>Job の計算結果（ピンと残差）を外部から読める値へ公開し、世代番号を進める。</summary>
        void Publish()
        {
            for (int i = 0; i < MaxGrabPins; ++i) _published[i] = _owned.Pins[i];
            PublishResiduals(_owned.Residuals[0]);
            ++GrabGeneration;
            _publishedFrame = Time.frameCount;
        }

        /// <summary>残差と診断値を公開プロパティへ反映する。</summary>
        void PublishResiduals(Residual residual)
        {
            MovableLimitResidual = residual.Limit;
            GrabResidual = residual.Pin;
            ContactResidual = residual.Contact;
            VerticalResidual = residual.Vertical;
            AngleHitCount = residual.AngleHitCount;
            AngleFallbackCount = residual.AngleFallbackCount;
            MaxAngleBefore = residual.MaxAngleBefore;
            MaxAngleShift = residual.MaxAngleShift;
            VResAfterRelax = residual.VResAfterRelax;
            VResAfterRing = residual.VResAfterRing;
            VResAfterAngle = residual.VResAfterAngle;
            VResAfterContact = residual.VResAfterContact;
            MaxReconstructedSpeed = residual.MaxReconstructedSpeed;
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
            valid = false;
            rawTarget = resolvedTarget = Vector3.zero;
            int frame = Time.frameCount;
            if (!_bInitialized || (uint)slot >= MaxGrabPins ||
                (_publishedFrame != frame && _pausedFrame != frame &&
                 !(allowPreviousFrame && _publishedFrame >= 0 && _publishedFrame == frame - 1))) return false;
            var result = _published[slot];
            valid = result.Valid != 0;
            rawTarget = result.Raw;
            resolvedTarget = result.Target;
            return true;
        }

        /// <summary>全スロットの Grab ピン入力を更新する。不足するスロットは解除する。</summary>
        public void SetGrabPins(GrabPinR[] pins)
        {
            if (!_bInitialized || !_owned.GrabPins.IsCreated) return;
            WaitJob();

            int count = pins != null ? Mathf.Min(pins.Length, MaxGrabPins) : 0;
            for (int i = 0; i < count; ++i)
            {
                InvalidatePin(i, _owned.GrabPins[i], pins[i]);
                _owned.GrabPins[i] = pins[i];
            }
            for (int i = count; i < MaxGrabPins; ++i)
            {
                InvalidatePin(i, _owned.GrabPins[i], default);
                _owned.GrabPins[i] = default(GrabPinR);
            }
        }


        /// <summary>0 で初期化した永続バッファを確保する。長さ 0 でも 1 要素を確保する。</summary>
        static NativeArray<T> Allocate<T>(int length) where T : struct
        {
            return new NativeArray<T>(Math.Max(1, length), Allocator.Persistent, NativeArrayOptions.ClearMemory);
        }

        /// <summary>確保済みのバッファを破棄し、変数を既定値へ戻す。</summary>
        static void DisposeOne<T>(ref NativeArray<T> array) where T : struct
        {
            if (array.IsCreated) array.Dispose();
            array = default;
        }

        /// <summary>所有する全バッファを破棄し、要素数も含めて既定値へ戻す。</summary>
        static void DisposeOwned(ref Owned p)
        {
            DisposeOne(ref p.PointsR);
            DisposeOne(ref p.PointsRW);
            DisposeOne(ref p.PointsP2T);
            DisposeOne(ref p.MovableLimitTargets);
            DisposeOne(ref p.Constraints);
            DisposeOne(ref p.SurfaceConstraints);
            DisposeOne(ref p.CollidersR);
            DisposeOne(ref p.CollidersRW);
            DisposeOne(ref p.ActiveColliders);
            DisposeOne(ref p.FlatPlanes);
            DisposeOne(ref p.GrabbersR);
            DisposeOne(ref p.GrabbersRW);
            DisposeOne(ref p.GrabPins);
            DisposeOne(ref p.NanResetCounter);
            DisposeOne(ref p.Execution);
            DisposeOne(ref p.TracePins);
            DisposeOne(ref p.ConstraintLambdas);
            DisposeOne(ref p.HorizAdjStart);
            DisposeOne(ref p.HorizAdjIdx);
            DisposeOne(ref p.PointRootIds);
            DisposeOne(ref p.Queue);
            DisposeOne(ref p.States);
            DisposeOne(ref p.Work);
            DisposeOne(ref p.Pins);
            DisposeOne(ref p.Order);
            DisposeOne(ref p.Residuals);
            p = default;
        }

        /// <summary>拘束テーブル以外のバッファを、指定した要素数で確保する。</summary>
        /// <param name="p">確保先。</param>
        /// <param name="n">ポイント数。</param>
        /// <param name="movable">可動範囲の基準 Transform の数。</param>
        /// <param name="surfaces">面衝突用の番号の要素数。</param>
        /// <param name="colliders">コライダー数。</param>
        /// <param name="planes">平面の数。</param>
        /// <param name="grabbers">Grabber の数。</param>
        static void AllocatePoints(ref Owned p, int n, int movable, int surfaces, int colliders, int planes, int grabbers)
        {
            p.PointCount = n;
            p.ColliderCount = colliders;
            p.PlaneCount = planes;
            p.GrabberCount = grabbers;
            p.SurfaceCount = surfaces;
            p.PointsR = Allocate<PointR>(n);
            p.PointsRW = Allocate<PointRW>(n);
            p.PointsP2T = Allocate<Vector3>(n);
            p.MovableLimitTargets = Allocate<Vector3>(movable);
            p.SurfaceConstraints = Allocate<int>(p.SurfaceCount);
            p.CollidersR = Allocate<ColliderR>(p.ColliderCount);
            p.CollidersRW = Allocate<ColliderRW>(p.ColliderCount);
            p.ActiveColliders = Allocate<int>(checked(2 * p.ColliderCount));
            p.FlatPlanes = Allocate<Plane>(p.PlaneCount);
            p.GrabbersR = Allocate<GrabberR>(p.GrabberCount);
            p.GrabbersRW = Allocate<GrabberRW>(p.GrabberCount);
            p.GrabPins = Allocate<GrabPinR>(MaxGrabPins);
            p.NanResetCounter = Allocate<int>(1);
            p.Execution = Allocate<L1Execution>(1);
            p.TracePins = Allocate<L1Pin>(MaxGrabPins);
            p.Queue = Allocate<int>(n);
            p.States = Allocate<Xpbd.GrabState>(n);
            p.Work = Allocate<PointWork>(n);
            p.Pins = Allocate<PinWork>(MaxGrabPins);
            p.Order = Allocate<int>(MaxGrabPins);
            p.Residuals = Allocate<Residual>(1);
        }

        /// <summary>確定前の拘束テーブル。構築に成功した後で <see cref="Owned"/> 側と入れ替える。</summary>
        struct TablePending
        {
            public NativeArray<Constraint> Constraints;
            public NativeArray<float> ConstraintLambdas;
            public NativeArray<int> HorizAdjStart;
            public NativeArray<int> HorizAdjIdx;
            public NativeArray<int> PointRootIds;
            public int ConstraintCount, NonVerticalCount, AdjCount, RootCount, RestGeneration;
            public bool Loop, ComputeHorizontal, Rigid;
        }

        /// <summary>確定前または入れ替え後の拘束テーブルを破棄する。</summary>
        static void DisposeTable(ref TablePending t)
        {
            DisposeOne(ref t.Constraints);
            DisposeOne(ref t.ConstraintLambdas);
            DisposeOne(ref t.HorizAdjStart);
            DisposeOne(ref t.HorizAdjIdx);
            DisposeOne(ref t.PointRootIds);
            t = default;
        }

        /// <summary>
        /// 拘束・λ・チェーン番号・横方向の隣接関係（CSR）を検証しながら構築する。
        /// 番号の範囲、縦方向の並び順、親が先になる順序などが不正な場合は <see cref="ArgumentException"/> を投げる。
        /// </summary>
        static void BuildTablePending(ref TablePending t, NativeArray<PointR> pointsR, NativeArray<int> surfaceConstraints,
            int n, int surfaceCount, ConstraintTable table)
        {
            t.RestGeneration = table.RestGeneration;
            t.NonVerticalCount = table.NonVerticalCount;
            t.ConstraintCount = table.Edges.Length;
            t.Rigid = table.Rigid;
            t.ComputeHorizontal = table.ComputeHorizontal;
            t.Loop = table.Loop;
            t.RootCount = table.Roots.Length;
            if ((uint)t.NonVerticalCount > (uint)t.ConstraintCount) throw new ArgumentException("Invalid block boundary");
            t.Constraints = Allocate<Constraint>(t.ConstraintCount);
            t.ConstraintLambdas = Allocate<float>(t.ConstraintCount);
            for (int i = 0; i < t.ConstraintCount; ++i)
            {
                var edge = table.Edges[i];
                if ((uint)edge.IndexA >= (uint)n || (uint)edge.IndexB >= (uint)n ||
                    edge.IndexA == edge.IndexB || !(edge.Length >= 0f) || float.IsInfinity(edge.Length) ||
                    (edge.Type == SPCRJointDynamicsController.ConstraintType.Structural_Vertical) != (i >= t.NonVerticalCount) ||
                    (i >= t.NonVerticalCount && pointsR[edge.IndexB].Parent != edge.IndexA))
                    throw new ArgumentException("Invalid constraint");
                t.Constraints[i] = edge;
                t.ConstraintLambdas[i] = 0f;
            }
            t.PointRootIds = Allocate<int>(n);
            var fixedPoints = new bool[n];
            for (int i = 0; i < n; ++i) t.PointRootIds[i] = -1;
            for (int i = 0; i < t.RootCount; ++i)
            {
                int root = table.Roots[i];
                if ((uint)root >= (uint)n || pointsR[root].Parent != -1 || t.PointRootIds[root] != -1)
                    throw new ArgumentException("Invalid root");
                t.PointRootIds[root] = i;
            }
            for (int i = 0; i < n; ++i)
            {
                var point = pointsR[i];
                if (point.Parent >= i || point.Parent < -1 || point.Child < -1 || point.Child >= n ||
                    !(point.ParentLength >= 0f) || float.IsInfinity(point.ParentLength))
                    throw new ArgumentException("Invalid parent-first point order");
                if (point.Parent >= 0) t.PointRootIds[i] = t.PointRootIds[point.Parent];
                if (t.PointRootIds[i] < 0) throw new ArgumentException("Missing root");
                fixedPoints[i] = point.Weight <= 0;
            }
            for (int i = 0; i < surfaceCount; ++i)
                if ((uint)surfaceConstraints[i] >= (uint)n) throw new ArgumentException("Invalid surface");
            var edges = table.Horizontal;
            var next = new int[edges.Length];
            var start = new int[checked(n + 1)];
            int e = Xpbd.BuildHorizontalCsr(n, fixedPoints, edges, edges.Length, next, start, null);
            t.AdjCount = checked(2 * e);
            var idx = new int[t.AdjCount];
            Xpbd.BuildHorizontalCsr(n, fixedPoints, edges, edges.Length, next, start, idx);
            t.HorizAdjStart = Allocate<int>(start.Length);
            t.HorizAdjIdx = Allocate<int>(t.AdjCount);
            for (int i = 0; i <= n; ++i) t.HorizAdjStart[i] = start[i];
            for (int i = 0; i < t.AdjCount; ++i) t.HorizAdjIdx[i] = idx[i];
        }

        /// <summary>新規の <see cref="Owned"/> へ拘束テーブルを構築する。途中で失敗した場合は、確保したバッファを破棄する。</summary>
        static void BuildTable(ref Owned p, ConstraintTable table)
        {
            var t = new TablePending();
            try
            {
                BuildTablePending(ref t, p.PointsR, p.SurfaceConstraints, p.PointCount, p.SurfaceCount, table);
                p.Constraints = t.Constraints;
                p.ConstraintLambdas = t.ConstraintLambdas;
                p.HorizAdjStart = t.HorizAdjStart;
                p.HorizAdjIdx = t.HorizAdjIdx;
                p.PointRootIds = t.PointRootIds;
                p.ConstraintCount = t.ConstraintCount;
                p.NonVerticalCount = t.NonVerticalCount;
                p.AdjCount = t.AdjCount;
                p.RootCount = t.RootCount;
                p.RestGeneration = t.RestGeneration;
                p.Loop = t.Loop;
                p.ComputeHorizontal = t.ComputeHorizontal;
                p.Rigid = t.Rigid;
                t = default;
            }
            finally { DisposeTable(ref t); }
        }

        /// <summary>構築済みの拘束テーブルを現在のテーブルと入れ替え、公開済みの結果を消去する。古いテーブルは <paramref name="pending"/> へ移る。</summary>
        void SwapTable(ref TablePending pending)
        {
            var old = new TablePending
            {
                Constraints = _owned.Constraints,
                ConstraintLambdas = _owned.ConstraintLambdas,
                HorizAdjStart = _owned.HorizAdjStart,
                HorizAdjIdx = _owned.HorizAdjIdx,
                PointRootIds = _owned.PointRootIds
            };
            _owned.Constraints = pending.Constraints;
            _owned.ConstraintLambdas = pending.ConstraintLambdas;
            _owned.HorizAdjStart = pending.HorizAdjStart;
            _owned.HorizAdjIdx = pending.HorizAdjIdx;
            _owned.PointRootIds = pending.PointRootIds;
            _owned.ConstraintCount = pending.ConstraintCount;
            _owned.NonVerticalCount = pending.NonVerticalCount;
            _owned.AdjCount = pending.AdjCount;
            _owned.RootCount = pending.RootCount;
            _owned.RestGeneration = pending.RestGeneration;
            _owned.Loop = pending.Loop;
            _owned.ComputeHorizontal = pending.ComputeHorizontal;
            _owned.Rigid = pending.Rigid;
            pending = old;
            Array.Clear(_published, 0, MaxGrabPins);
            _publishedFrame = -1;
            PublishResiduals(default);
        }

        /// <summary>構築済みの全バッファを現在のものと入れ替え、初期化世代を進める。古いバッファは <paramref name="pending"/> へ移る。</summary>
        void SwapOwned(ref Owned pending)
        {
            RetireTrace();
            ++_generation;
            var old = _owned;
            _owned = pending;
            pending = old;
            Array.Clear(_published, 0, MaxGrabPins);
            _publishedFrame = -1;
            PublishResiduals(default);
        }

        /// <summary>
        /// Rest 姿勢での親から自分へ向かうベクトルを求める。
        /// 実行中に保存する <see cref="PointRW.Direction_Previous"/> と同じ向きで、親と重なったときの位置の補完に使う。
        /// </summary>
        /// <param name="selfPos">自分のワールド位置。</param>
        /// <param name="parentPos">親ポイントのワールド位置。</param>
        internal static Vector3 ResolveInitialParentOffset(Vector3 selfPos, Vector3 parentPos)
        {
            return selfPos - parentPos;
        }

        /// <summary>入力データの調整値を <see cref="PointR"/> へ写す。初期姿勢・親までの長さ・ForceFadeRatio は変更しない。</summary>
        static PointR Parameters(Point src, PointR ptR)
        {
            ptR.Parent = src.Parent;
            ptR.Child = src.Child;
            ptR.Depth = src.Depth;
            ptR.AppyInvertCollision = src.AppyInvertCollision;
            ptR.MovableLimitIndex = src.MovableLimitIndex;
            ptR.MovableLimitRadius = src.MovableLimitRadius;
            ptR.Weight = src.Weight;
            ptR.Mass = src.Mass;
            ptR.Resistance = src.Resistance;
            ptR.Hardness = src.Hardness;
            ptR.FrictionScale = src.FrictionScale;

            ptR.PointRadius = src.PointRadius;
            ptR.LimitPower = src.LimitPower;
            ptR.HasSingularParentScale = src.HasSingularParentScale;

            ptR.Gravity = src.Gravity;
            ptR.GravityScale = src.GravityScale;
            ptR.WindForceScale = src.WindForceScale;
            ptR.FakeWavePower = src.FakeWavePower;
            ptR.FakeWaveFreq = src.FakeWaveFreq;
            ptR.BoneAxis = src.BoneAxis;
            ptR.HorizontalTension = src.HorizontalTension;
            ptR.HorizontalCompression = src.HorizontalCompression;
            ptR.ShearStiffness = src.ShearStiffness;
            ptR.BendingVertical = src.BendingVertical;
            ptR.BendingHorizontal = src.BendingHorizontal;
            ptR.VerticalStiffness = src.VerticalStiffness;
            ptR.HorizontalSlack = src.HorizontalSlack;
            return ptR;
        }

        /// <summary>
        /// 全バッファを新しく構築して初期化する。構築に成功した時点で一括して入れ替えるため、途中で失敗しても現在の状態は変わらない。
        /// </summary>
        /// <param name="RootBone">ルートの Transform。</param>
        /// <param name="Points">ポイントの入力データ。</param>
        /// <param name="PointTransforms">各ポイントの Transform。</param>
        /// <param name="MovableLimitTargetTransforms">可動範囲の基準 Transform。</param>
        /// <param name="Constraints">拘束テーブル。</param>
        /// <param name="Colliders">衝突対象のコライダー。</param>
        /// <param name="Grabbers">ポイントを引き寄せる Grabber。</param>
        /// <param name="FlatPlanes">ポイントを留める平面の Transform。</param>
        /// <param name="SurfaceConstraints">面衝突用の四角形。</param>
        /// <param name="AngleLockConfig">角度制限の設定。</param>
        /// <returns>初期化に成功した場合は true。</returns>
        public bool Initialize(
            Transform RootBone,
            Point[] Points, Transform[] PointTransforms, Transform[] MovableLimitTargetTransforms,
            ConstraintTable Constraints,
            SPCRJointDynamicsCollider[] Colliders, SPCRJointDynamicsPointGrabber[] Grabbers,
            Transform[] FlatPlanes,
            SPCRJointDynamicsController.SPCRJointDynamicsSurfaceFace[] SurfaceConstraints,
            AngleLimitConfig AngleLockConfig)
        {
            WaitJob();
            if (_retiring || RootBone == null || Points.Length != PointTransforms.Length) return false;
            var pending = new Owned();
            try
            {
                var rotation = RootBone.rotation;
                var position = RootBone.position;
                int maxDepth = 0;
                var resolved = new bool[Points.Length];
                var raised = new System.Collections.Generic.List<RaisedCapsuleInfo>(Colliders.Length);
                var colliderTransforms = new Transform[Colliders.Length];
                var enabled = new byte[Colliders.Length];
                var snapBaselines = new SnapColliderBaseline[Colliders.Length];
                AllocatePoints(ref pending, Points.Length, MovableLimitTargetTransforms.Length,
                    checked(SurfaceConstraints.Length * 6), Colliders.Length, FlatPlanes.Length, Grabbers.Length);
                for (int i = 0; i < Points.Length; ++i)
                {
                    var src = Points[i];
                    var ptR = Parameters(src, default);
                    ptR.ParentLength = src.ParentLength;
                    maxDepth = Math.Max(maxDepth, src.Depth);
                    var ptRW = new PointRW();
                    ptR.InitialLocalScale = PointTransforms[i].localScale;
                    ptR.InitialLocalRotation = PointTransforms[i].localRotation;
                    ptR.InitialLocalPosition = PointTransforms[i].localPosition;

                    ptRW.Position_CurrentTransform = src.Position;
                    ptRW.Position_PreviousTransform = src.Position;
                    ptRW.Position_Current = src.Position;
                    ptRW.Position_Previous = src.Position;
                    ptRW.Direction_Previous = src.Direction;

                    ptRW.Friction = 0.5f;

                    ptRW.GrabberIndex = -1;
                    ptRW.GrabberDistance = 0.0f;

                    pending.PointsR[i] = ptR;
                    pending.PointsRW[i] = ptRW;
                }
                {
                    int index = 0;
                    for (int i = 0; i < SurfaceConstraints.Length; ++i)
                    {
                        var Src = SurfaceConstraints[i];

                        pending.SurfaceConstraints[index++] = Src.PointA._Index;
                        pending.SurfaceConstraints[index++] = Src.PointB._Index;
                        pending.SurfaceConstraints[index++] = Src.PointC._Index;
                        pending.SurfaceConstraints[index++] = Src.PointC._Index;
                        pending.SurfaceConstraints[index++] = Src.PointD._Index;
                        pending.SurfaceConstraints[index++] = Src.PointA._Index;
                    }
                }
                BuildTable(ref pending, Constraints);
                {
                    for (int i = 0; i < Colliders.Length; ++i)
                    {
                        var src = Colliders[i];
                        if (src == null) return false;
                        colliderTransforms[i] = src.transform;
                        var colR = new ColliderR();
                        var colRW = new ColliderRW();

                        colR.Radius = src.RadiusRaw;
                        colR.RadiusTailScale = src.RadiusTailScaleRaw;
                        colR.Height = src.HeightRaw > EPSILON ? src.HeightRaw : 0.0f;
                        colR.Friction = src.FrictionRaw;
                        colR.IsInverseCollider = src._IsInverseCollider;
                        colR.MonitorPoseSnap = src._MonitorPoseSnap ? 1 : 0;
                        colR.ForceType = src._SurfaceColliderForce;

                        colRW.Enabled = src.isActiveAndEnabled ? 1 : 0;
                        enabled[i] = src.isActiveAndEnabled ? (byte)1 : (byte)0;

                        colRW.Position_CurrentTransform = src.transform.position;
                        colRW.Position_PreviousTransform = src.transform.position;

                        colRW.Direction_CurrentTransform = src.transform.rotation;
                        colRW.Direction_PreviousTransform = src.transform.rotation;

                        ComputeCapsule(
                            colRW.Position_CurrentTransform, colRW.Direction_CurrentTransform, colR.Height,
                            out colRW.Position_Current, out colRW.Direction_Current);

                        colRW.LocalBounds = new Bounds();

                        pending.CollidersR[i] = colR;
                        pending.CollidersRW[i] = colRW;
                    }
                    for (int i = 0; i < Grabbers.Length; ++i)
                    {
                        var src = Grabbers[i];
                        if (src == null) return false;
                        var grabber = new GrabberR();

                        grabber.Radius = src.Radius;
                        grabber.Force = src.Force;

                        pending.GrabbersR[i] = grabber;
                    }
                }
                SwapOwned(ref pending);
                _RootBone = RootBone;
                _PreviousRootRotation = rotation;
                _PreviousRootPosition = position;
                _PointTransforms = PointTransforms;
                _MovableLimitTargetTransforms = MovableLimitTargetTransforms;
                _FlatPlanesTransform = FlatPlanes;
                _RefColliders = Colliders;
                _CollidersTransforms = colliderTransforms;
                _ColliderGroupEnabled = enabled;
                _RefGrabbers = Grabbers;
                _settleResolved = resolved;
                _settleRaisedCapsules = raised;
                _MaxPointDepth = maxDepth;
                _AngleLockConfig = AngleLockConfig;
                _previousStepTime = 0;
                _snapBaseColliders = snapBaselines;
                _bInitialized = true;
                SyncPoseSnapBaseline(position, rotation);
                return true;
            }
            finally { DisposeOwned(ref pending); }
        }

        /// <summary>実行中の Job を待ってからボーンを初期ローカル姿勢へ戻し、全バッファを破棄する。</summary>
        public void Uninitialize()
        {
            if (!_bInitialized && !_retiring) return;
            _retiring = true;
            _bInitialized = false;
            _publishedFrame = -1;
            _snapBaseColliders = new SnapColliderBaseline[0];
            WaitJob();
            RetireTrace();

            try
            {
                if (_owned.PointsRW.IsCreated && _owned.PointsR.IsCreated && _PointTransforms != null)
                {
                    int len = Mathf.Min(_owned.PointCount, _PointTransforms.Length);
                    for (int i = 0; i < len; ++i)
                    {
                        var t = _PointTransforms[i];
                        if (t != null)
                        {
                            t.localPosition = _owned.PointsR[i].InitialLocalPosition;
                            t.localRotation = _owned.PointsR[i].InitialLocalRotation;
                        }
                    }
                }
            }
            finally
            {
                DisposeOwned(ref _owned);
                _retiring = false;
                PublishResiduals(default);
            }
        }

        /// <summary>実行中の Job の完了を待つ。JobSystem を使わない環境では何もしない。</summary>
        void WaitJob()
        {
#if ENABLE_JOBSYSTEM
            _hJob.Complete();
            _hJob = default;
            _scheduled = false;
#endif//ENABLE_JOBSYSTEM
        }

        /// <summary>拘束テーブルを差し替え、ポイントとコライダーの状態を現在の Transform へリセットする。速度・Grab の解決状態・伸び許容は消去する。</summary>
        /// <param name="table">現在の Rest 世代と一致する拘束テーブル。</param>
        /// <param name="pins">設定し直す Grab ピンの入力。</param>
        public void Reset(ConstraintTable table, GrabPinR[] pins)
        {
            if (!_bInitialized) return;
            WaitJob();
            if (table.RestGeneration != _owned.RestGeneration) throw new ArgumentException("Stale rest generation");
            var pending = new TablePending();
            try
            {
                BuildTablePending(ref pending, _owned.PointsR, _owned.SurfaceConstraints,
                    _owned.PointCount, _owned.SurfaceCount, table);
                var rotation = _RootBone.rotation;
                var position = _RootBone.position;
                SwapTable(ref pending);

                for (int i = 0; i < MaxGrabPins; ++i)
                {
                    _owned.GrabPins[i] = pins[i];
                    _owned.Pins[i] = default;
                }
                for (int i = 0; i < _owned.PointCount; ++i)
                {
                    var pos = _PointTransforms[i].position;
                    _owned.PointsRW[i] = new PointRW
                    {
                        Position_Current = pos, Position_Previous = pos, Position_CurrentTransform = pos,
                        Position_PreviousTransform = pos, Position_ToTransform = pos, GrabberIndex = -1,
                        FakeWindDirection = Vector3.forward
                    };
                    _owned.PointsP2T[i] = pos;
                    _owned.Work[i] = default;
                }
                if (_RefColliders != null)
                {
                    int len = Mathf.Min(_RefColliders.Length, _owned.ColliderCount);
                    for (int i = 0; i < len; ++i)
                    {
                        var Src = _RefColliders[i];
                        if (Src == null) continue;
                        var SrcT = Src.transform;
                        if (SrcT == null) continue;

                        var Dst = _owned.CollidersRW[i];

                        Dst.Position_CurrentTransform = Dst.Position_PreviousTransform = SrcT.position;
                        Dst.Direction_CurrentTransform = Dst.Direction_PreviousTransform = SrcT.rotation;

                        ComputeCapsule(
                            Dst.Position_CurrentTransform,
                            Dst.Direction_CurrentTransform,
                            Src.HeightRaw > EPSILON ? Src.HeightRaw : 0.0f,
                            out Dst.Position_Current,
                            out Dst.Direction_Current);

                        _owned.CollidersRW[i] = Dst;
                    }
                }

                if (_MovableLimitTargetTransforms != null)
                {
                    int len = Mathf.Min(_MovableLimitTargetTransforms.Length, _owned.MovableLimitTargets.Length);
                    for (int i = 0; i < len; ++i)
                    {
                        var target = _MovableLimitTargetTransforms[i];
                        if (target == null) continue;
                        _owned.MovableLimitTargets[i] = target.position;
                    }
                }
                _previousStepTime = 0;
                _PreviousRootRotation = rotation;
                _PreviousRootPosition = position;
                SyncPoseSnapBaseline(position, rotation);
            }
            finally { DisposeTable(ref pending); }
        }

        /// <summary>
        /// 接続関係を変えずに、ポイントの調整値・角度制限・拘束テーブルを更新する。
        /// ポイント数・親子関係・深さ・可動重み・Rest 世代のいずれかが変わっている場合は <see cref="ArgumentException"/> を投げる。
        /// </summary>
        public void UpdateRuntimeParameters(Point[] points, AngleLimitConfig angles, ConstraintTable table)
        {
            if (!_bInitialized) return;
            WaitJob();
            int n = _owned.PointCount;
            if (points == null || points.Length != n) throw new ArgumentException("Point count changed");
            if (table.RestGeneration != _owned.RestGeneration) throw new ArgumentException("Stale rest generation");
            for (int i = 0; i < n; ++i)
            {
                var current = _owned.PointsR[i];
                if (points[i].Parent != current.Parent || points[i].Child != current.Child ||
                    points[i].Depth != current.Depth || points[i].Weight != current.Weight)
                    throw new ArgumentException("Point topology changed. Reinitialize first.");
            }
            var pending = new TablePending();
            try
            {
                BuildTablePending(ref pending, _owned.PointsR, _owned.SurfaceConstraints,
                    n, _owned.SurfaceCount, table);
                SwapTable(ref pending);
                for (int i = 0; i < n; ++i)
                {
                    // ParentLength は、記録済みの Rest 世代に属する値なので変更しない。
                    _owned.PointsR[i] = Parameters(points[i], _owned.PointsR[i]);
                }
                _AngleLockConfig = angles;
            }
            finally { DisposeTable(ref pending); }
        }

        /// <summary>新しい Rest 世代の基準長へ更新する。伸び許容状態は、以前の長さを引き継ぐように換算する。古い世代の要求は無視する。</summary>
        /// <param name="restPositions">Rest 姿勢でのポイント位置。</param>
        /// <param name="parentLengths">Rest 姿勢での親までの長さ。</param>
        /// <param name="restGeneration">Rest 世代番号。</param>
        public void RefreshConstraintLengths(Vector3[] restPositions, float[] parentLengths, int restGeneration)
        {
            WaitJob();
            if (!_bInitialized || restPositions.Length != _owned.PointCount || parentLengths.Length != _owned.PointCount) return;
            if (unchecked(restGeneration - _owned.RestGeneration) <= 0) return;
            for (int i = 0; i < _owned.PointCount; ++i)
            {
                var pt = _owned.PointsR[i];
                // 同じ対象の入力目標はワールド位置なので、Rest 長の変更には影響されない。
                if (pt.ParentLength != parentLengths[i] && pt.Weight > 0f && pt.Parent >= 0)
                {
                    var w = _owned.Work[i];
                    float distance = (_owned.PointsRW[i].Position_Current - _owned.PointsRW[pt.Parent].Position_Current).magnitude;
                    w.Stretch.Rebase(pt.ParentLength, parentLengths[i], distance);
                    _owned.Work[i] = w;
                }
                pt.ParentLength = parentLengths[i];
                _owned.PointsR[i] = pt;
            }
            for (int i = 0; i < ConstraintCount; ++i)
            {
                var c = _owned.Constraints[i];
                c.Length = (restPositions[c.IndexA] - restPositions[c.IndexB]).magnitude;
                _owned.Constraints[i] = c;
            }
            _owned.RestGeneration = restGeneration;
            Array.Clear(_published, 0, MaxGrabPins);
            _publishedFrame = -1;
        }

        /// <summary>所有するバッファ・要素数・共通設定をシミュレーション Job へ割り当てる。</summary>
        void BindSolverArrays(ref JobExecuteSimulation job)
        {
            job.PointsR = _owned.PointsR;
            job.PointsRW = _owned.PointsRW;
            job.PointsP2T = _owned.PointsP2T;
            job.MovableLimitTargets = _owned.MovableLimitTargets;
            job.Constraints = _owned.Constraints;
            job.SurfaceConstraints = _owned.SurfaceConstraints;
            job.CollidersR = _owned.CollidersR;
            job.CollidersRW = _owned.CollidersRW;
            job.ActiveColliders = _owned.ActiveColliders;
            job.FlatPlanes = _owned.FlatPlanes;
            job.GrabbersR = _owned.GrabbersR;
            job.GrabbersRW = _owned.GrabbersRW;
            job.GrabPins = _owned.GrabPins;
            job.NanResetCounter = _owned.NanResetCounter;
            job.Trace = _tracing;
            job.Execution = _owned.Execution;
            job.TracePins = _owned.TracePins;
            job.ConstraintLambdas = _owned.ConstraintLambdas;
            job.HorizAdjStart = _owned.HorizAdjStart;
            job.HorizAdjIdx = _owned.HorizAdjIdx;
            job.PointRootIds = _owned.PointRootIds;
            job.Queue = _owned.Queue;
            job.States = _owned.States;
            job.Work = _owned.Work;
            job.Pins = _owned.Pins;
            job.Order = _owned.Order;
            job.Residuals = _owned.Residuals;
            job.PointCount = _owned.PointCount;
            job.ConstraintCount = _owned.ConstraintCount;
            job.NonVerticalCount = _owned.NonVerticalCount;
            job.RootCount = _owned.RootCount;
            job.ColliderCount = _owned.ColliderCount;
            job.SurfaceCount = _owned.SurfaceCount;
            job.PlaneCount = _owned.PlaneCount;
            job.GrabberCount = _owned.GrabberCount;
            job.Loop = _owned.Loop;
            job.ComputeHorizontal = _owned.ComputeHorizontal;
            job.Rigid = _owned.Rigid;
            job.ReachScale = _reachScale;
            job.SpreadHops = _spreadHops;
            job.SkipInitialBroadphase = SkipRedundantInitialBroadphase;
            job.UseCompactColliders = CompactActiveColliders;
        }

        /// <summary>可動範囲の基準位置を取得し、全ボーンを初期ローカル姿勢へ戻す。</summary>
        public void TransformInitialize()
        {
            if (!_bInitialized) return;
            WaitJob();

            if (_MovableLimitTargetTransforms.Length > 0)
            {
                var Job = new JobCaptureTransformPosition();
                Job.Positions = _owned.MovableLimitTargets;
                JobSchedule(_MovableLimitTargetTransforms, Job);
            }

            {
                var Job = new JobTransformInitialize();
                Job.PointsR = _owned.PointsR;
                JobSchedule(_PointTransforms, Job);
            }
        }

        /// <summary>初期化処理の完了を待つ。</summary>
        public void WaitInitialize()
        {
            WaitJob();
        }

        /// <summary>アニメーション適用後のボーン位置を取得し、前回の位置を履歴へ移す。</summary>
        public void PreSimulation()
        {
            if (!_bInitialized) return;
            WaitJob();

            {
                var Job = new JobCaptureCurrentPositionFromTransform();
                Job.PointsRW = _owned.PointsRW;
                JobSchedule(_PointTransforms, Job);
            }
        }

        /// <summary>
        /// 平面・Grabber・コライダーの状態を同期し、1 フレーム分のシミュレーションを開始する。
        /// JobSystem が有効ならスケジュールだけを行い、無効またはメインスレッド指定時はその場で実行する。
        /// </summary>
        /// <param name="RootTransform">ルートの Transform。</param>
        /// <param name="RootSlideLimit">今回許容するルートの移動量。負の値は制限なし。</param>
        /// <param name="RootRotateLimit">今回許容するルートの回転角（度）。負の値は制限なし。</param>
        /// <param name="StepTime">進める時間（秒）。0 以下は一時停止として扱う。</param>
        /// <param name="SubSteps">サブステップ数。</param>
        /// <param name="WindForce">風力。</param>
        /// <param name="EnableSurfaceCollision">面衝突を行うか。</param>
        /// <param name="BlendRatio">アニメーションへのブレンド率。</param>
        /// <param name="IsFakeWave">擬似波を加えるか。</param>
        /// <param name="FakeWaveSpeed">擬似波の速さ。</param>
        /// <param name="FakeWavePower">擬似波の振幅。</param>
        /// <param name="CollisionScale">コライダー半径の倍率。</param>
        /// <param name="Relaxation">拘束緩和の反復回数。</param>
        /// <param name="RingAntiTwist">腰まわりのねじれを打ち消す強さ。0 なら行わない。</param>
        public void Simulation(
            Transform RootTransform,
            float RootSlideLimit, float RootRotateLimit,
            float StepTime,
            int SubSteps,
            Vector3 WindForce,
            bool EnableSurfaceCollision,
            float BlendRatio,
            bool IsFakeWave,
            float FakeWaveSpeed,
            float FakeWavePower,
            float CollisionScale,
            int Relaxation,
            float RingAntiTwist = 0.35f)
        {
            if (!_bInitialized) return;
            _publishedFrame = -1;
            var IsPaused = StepTime <= 0.0f;
            _lastSimulationActive = !IsPaused;
            _pausedFrame = IsPaused ? Time.frameCount : -1;
            WaitJob();
            if (_tracing) PrepareTrace();
            if (!IsPaused)
            {
                _lastStepTime = StepTime;
                _lastSubSteps = SubSteps;
                _FakeWaveCounter += FakeWaveSpeed * StepTime;
            }

            // 平面
            for (int i = 0; i < _FlatPlanesTransform?.Length; ++i)
            {
                var flatPlane = _FlatPlanesTransform[i];
                if (flatPlane == null) continue;
                var plane = new Plane();
                plane.SetNormalAndPosition(flatPlane.up, flatPlane.position);
                _owned.FlatPlanes[i] = plane;
            }

            // Grabber（ポイントを引き寄せる球）
            {
                for (int i = 0; i < _RefGrabbers.Length; ++i)
                {
                    var grab = _owned.GrabbersRW[i];
                    var grabberRef = _RefGrabbers[i];
                    if (grabberRef == null)
                    {
                        grab.Enabled = 0;
                    }
                    else
                    {
                        grab.Enabled = grabberRef.isActiveAndEnabled && grabberRef.IsEnabled ? 1 : 0;
                        grab.Position = grabberRef.RefTransform.position;
                    }
                    _owned.GrabbersRW[i] = grab;
                }
            }

            // コライダー
            {
                for (int i = 0; i < _RefColliders.Length; ++i)
                {
                    var coll = _owned.CollidersRW[i];
                    var colliderRef = _RefColliders[i];
                    // グループ別の有効判定を優先する（共有コライダープool 対応）。
                    // UpdateColliderParams で設定済みの値は共有プロキシの活性で
                    // 上書きしない。ただし「プロキシそのものが無効」の場合は 0 とする。
                    bool proxyActive = colliderRef != null && colliderRef.isActiveAndEnabled;
                    bool groupEnabled = i < _ColliderGroupEnabled.Length
                        ? _ColliderGroupEnabled[i] != 0
                        : proxyActive;
                    coll.Enabled = (groupEnabled && proxyActive) ? 1 : 0;
                    _owned.CollidersRW[i] = coll;
                }

                var Job = new JobUpdateColliderTransform();
                Job.CollidersR = _owned.CollidersR;
                Job.CollidersRW = _owned.CollidersRW;
                WaitJob();
                JobSchedule(_CollidersTransforms, Job);
            }

            // シミュレーション
            {
                var RootPosition = RootTransform.position;
                var RootRotation = RootTransform.rotation;
                // 積分しないフレームでは基準を進めず、急変を累積して観測する。
                if (IsPaused) TrackPoseSnapColliderActivation();
                else SyncPoseSnapBaseline(RootPosition, RootRotation);

                {
                    var Job = new JobExecuteSimulation();
                    Job.IsPaused = IsPaused;
                    Job.StepTime = StepTime;
                    Job.SubSteps = SubSteps;
                    Job.RootPosition = RootPosition;
                    Job.PreviousRootPosition = _PreviousRootPosition;
                    Job.RootSlideLimit = RootSlideLimit;
                    Job.RootRotation = RootRotation;
                    Job.PreviousRootRotation = _PreviousRootRotation;
                    Job.RootRotateLimit = RootRotateLimit;
                    BindSolverArrays(ref Job);
                    Job.CollisionScale = CollisionScale;
                    Job.WindForce = WindForce;
                    Job.EnableSurfaceCollision = EnableSurfaceCollision;
                    Job.Relaxation = Relaxation;
                    Job.BlendRatio = BlendRatio;
                    Job.IsFakeWave = IsFakeWave;
                    Job.FakeWaveSpeed = FakeWaveSpeed;
                    Job.FakeWavePower = FakeWavePower;
                    Job.FakeWaveCounter = _FakeWaveCounter;
                    Job.AngleLockConfig = _AngleLockConfig;
                    Job.MaxPointDepth = _MaxPointDepth;
                    Job.RingAntiTwist = RingAntiTwist;
                    Job.IsSettleMode = false;
                    Job.AllowAngleLimitInSettle = true;
                    Job.SettleDamping = 1.0f;
                    Job.PreviousStepTime = _previousStepTime;

#if ENABLE_JOBSYSTEM
                    if (ForceMainThread)
                    {
                        WaitJob();
                        JobSchedule(Job);
                    }
                    else
                    {
                        _hJob = Job.Schedule(_hJob);
                        _scheduled = true;
                    }
#else//ENABLE_JOBSYSTEM
                    JobSchedule(Job);
#endif//ENABLE_JOBSYSTEM
                }

                if (!IsPaused && StepTime > 0.0f && SubSteps > 0)
                {
                    _previousStepTime = StepTime / (float)SubSteps;
                }
                _PreviousRootPosition = RootPosition;
                _PreviousRootRotation = RootRotation;
            }
        }

        /// <summary>
        /// 1 フレーム分の全サブステップを実行するシミュレーション Job。
        /// 各サブステップで、予測位置の計算、Grab ピンの解決、XPBD 拘束と接触の緩和、RingAntiTwist、角度制限、最終接触、可動範囲制限、速度の再構築を順に行う。
        /// </summary>
#if ENABLE_BURST
        [Unity.Burst.BurstCompile]
#endif//ENABLE_BURST
        partial struct JobExecuteSimulation
#if ENABLE_JOBSYSTEM
            : IJob, Job, Xpbd.IGrabBuffers
#else//ENABLE_JOBSYSTEM
            : Job, Xpbd.IGrabBuffers
#endif//ENABLE_JOBSYSTEM
        {
            /// <summary>一時停止中か。物理計算を行わず、ルートの移動と回転だけを全体へ反映する。</summary>
            [ReadOnly] public bool IsPaused;
            /// <summary>進める時間（秒）。実行中にサブステップ 1 回分の時間へ書き換える。</summary>
            [ReadOnly] public float StepTime;
            [ReadOnly] public int SubSteps;
            [ReadOnly] public Vector3 RootPosition;
            [ReadOnly] public Vector3 PreviousRootPosition;
            [ReadOnly] public float RootSlideLimit;
            [ReadOnly] public Quaternion RootRotation;
            [ReadOnly] public Quaternion PreviousRootRotation;
            [ReadOnly] public float RootRotateLimit;

            public NativeArray<ColliderRW> CollidersRW;
            [ReadOnly] public NativeArray<ColliderR> CollidersR;
            public NativeArray<int> ActiveColliders;
            /// <summary>コライダー半径の倍率。</summary>
            [ReadOnly] public float CollisionScale;

            public NativeArray<Vector3> PointsP2T;
            public NativeArray<PointRW> PointsRW;
            [ReadOnly] public NativeArray<PointR> PointsR;
            [ReadOnly] public NativeArray<GrabberR> GrabbersR;
            [ReadOnly] public NativeArray<GrabberRW> GrabbersRW;
            [ReadOnly] public NativeArray<GrabPinR> GrabPins;
            [ReadOnly] public NativeArray<Vector3> MovableLimitTargets;
            [ReadOnly] public Vector3 WindForce;
            [ReadOnly] public NativeArray<Plane> FlatPlanes;

            [ReadOnly] public bool EnableSurfaceCollision;
            [ReadOnly] public NativeArray<int> SurfaceConstraints;

            [ReadOnly] public int Relaxation;
            [ReadOnly] public NativeArray<Constraint> Constraints;

            /// <summary>アニメーションへのブレンド率。</summary>
            [ReadOnly] public float BlendRatio;
            [ReadOnly] public bool IsFakeWave;
            [ReadOnly] public float FakeWaveSpeed;
            [ReadOnly] public float FakeWavePower;
            [ReadOnly] public float FakeWaveCounter;
            [ReadOnly] public AngleLimitConfig AngleLockConfig;
            [ReadOnly] public int MaxPointDepth;
            [ReadOnly] public float RingAntiTwist;
            /// <summary>Settle の途中の反復か。元の姿勢への復元と Grabber を止め、移動量を減衰させる。</summary>
            [ReadOnly] public bool IsSettleMode;
            /// <summary>Settle の途中でも角度制限を適用するか。</summary>
            [ReadOnly] public bool AllowAngleLimitInSettle;
            [ReadOnly] public float SettleDamping;
            /// <summary>前回のサブステップ時間（秒）。最初のサブステップで速度を換算するために使う。</summary>
            [ReadOnly] public float PreviousStepTime;
            /// <summary>診断値を記録するか。</summary>
            [ReadOnly] public bool Trace;
            /// <summary>P-2a: サブステップ冒頭の重複するブロードフェーズを省略するか。</summary>
            [ReadOnly] public bool SkipInitialBroadphase;
            /// <summary>P-2b: 有効なコライダーだけを事前に列挙して走査するか。</summary>
            [ReadOnly] public bool UseCompactColliders;
            public NativeArray<L1Execution> Execution;
            public NativeArray<L1Pin> TracePins;
            public NativeArray<int> NanResetCounter;
            public int PointCount, ConstraintCount, NonVerticalCount, RootCount;
            public int ColliderCount, SurfaceCount, PlaneCount, GrabberCount;
            /// <summary>Grab の影響を伝える横方向のホップ数と、Settle の総反復回数（通常時は 0）。</summary>
            public int SpreadHops, SettleSteps;
            /// <summary>Grab 時に許容する、自然長に対する最大到達倍率。</summary>
            public float ReachScale;
            public bool Loop, ComputeHorizontal, Rigid;
            public NativeArray<float> ConstraintLambdas;
            [ReadOnly] public NativeArray<int> HorizAdjStart, HorizAdjIdx, PointRootIds;
            /// <summary>作業用のポイント番号列と、有効な Grab スロットの処理順。</summary>
            public NativeArray<int> Queue, Order;
            public NativeArray<Xpbd.GrabState> States;
            public NativeArray<PointWork> Work;
            public NativeArray<PinWork> Pins;
            public NativeArray<Residual> Residuals;
            int _winnerCount;
            int _pointColliderCount;
            int _edgeSurfaceColliderCount;
            // P2-10: 診断時のみ集計する実行内カウンタ（Execution[0] へ 1 回だけ反映）。
            int _traceActiveColliders, _traceBroadphasePassed;
            int _tracePointContacts, _traceEdgeContacts, _traceFaceContacts;

            /// <summary>P-2b の列挙処理へ Job のバッファを渡すアダプタ。</summary>
            struct ColliderCompactAdapter : IColliderCompactSource
            {
                public NativeArray<ColliderR> CollidersR;
                public NativeArray<ColliderRW> CollidersRW;
                public NativeArray<int> ActiveColliders;
                /// <summary>コライダーが有効か。</summary>
                public bool IsEnabled(int index) => CollidersRW[index].Enabled != 0;
                /// <summary>自キャラの手のコライダーか。</summary>
                public bool IsSelfHand(int index) => CollidersR[index].SelfHand != 0;
                /// <summary>内外を反転したコライダーか。</summary>
                public bool IsInverse(int index) => CollidersR[index].IsInverseCollider;
                /// <summary>バッファの指定位置へコライダー番号を書き込む。</summary>
                public void Write(int offset, int colliderIndex) => ActiveColliders[offset] = colliderIndex;
            }

            /// <summary>親のポイント番号を返す。固定点は -1 とする。</summary>
            public int Parent(int i) => PointsR[i].Weight > 0 ? PointsR[i].Parent : -1;
            /// <summary>所属するチェーンの番号を返す。</summary>
            public int RootId(int i) => PointRootIds[i];
            /// <summary>横方向の CSR 隣接リストの開始位置を返す。</summary>
            public int Start(int i) => HorizAdjStart[i];
            /// <summary>横方向の CSR 隣接リストの指定位置にあるポイント番号を返す。</summary>
            public int Neighbor(int j) => HorizAdjIdx[j];
            /// <summary>探索キューの指定位置にあるポイント番号を返す。</summary>
            public int Queued(int i) => Queue[i];
            /// <summary>探索キューの指定位置へポイント番号を書き込む。</summary>
            public void Enqueue(int i, int point) => Queue[i] = point;
            /// <summary>ポイントの Grab の影響状態。</summary>
            public Xpbd.GrabState this[int i] { get => States[i]; set => States[i] = value; }
            /// <summary>影響の伝播に使うピンを返す。無効なスロットのポイント番号は -1 とする。</summary>
            public Xpbd.Pin GetPin(int i)
            {
                var pin = GrabPins[i];
                return new Xpbd.Pin
                {
                    Slot = i, Point = Pins[i].Valid != 0 ? pin.PointIndex : -1,
                    Weight = pin.Weight, ReleaseScale = pin.ReleaseHardnessScale
                };
            }

#if ENABLE_JOBSYSTEM
            void IJob.Execute()
            {
                Execute();
            }
            /// <summary>ルートの急な移動と回転の吸収量を求めた後、全サブステップを順に計算する。</summary>
            public void Execute()
#else//ENABLE_JOBSYSTEM
            /// <summary>ルートの急な移動と回転の吸収量を求めた後、全サブステップを順に計算する。</summary>
            public void Execute()
#endif//ENABLE_JOBSYSTEM
            {
                long start = Trace ? Timestamp() : 0;
                float seconds = StepTime;
                _pointColliderCount = 0;
                _edgeSurfaceColliderCount = 0;
                if (Trace)
                {
                    _traceActiveColliders = 0;
                    _traceBroadphasePassed = 0;
                    _tracePointContacts = 0;
                    _traceEdgeContacts = 0;
                    _traceFaceContacts = 0;
                    for (int i = 0; i < ColliderCount; ++i)
                    {
                        if (CollidersRW[i].Enabled != 0) ++_traceActiveColliders;
                    }
                }
                if (IsPaused)
                {
                    SubSteps = 1;
                }
                else if (UseCompactColliders)
                {
                    var compactSource = new ColliderCompactAdapter
                    {
                        CollidersR = CollidersR,
                        CollidersRW = CollidersRW,
                        ActiveColliders = ActiveColliders
                    };
                    SkirtColliderCompactLogic.Compact(
                        ref compactSource, ColliderCount,
                        out _pointColliderCount, out _edgeSurfaceColliderCount);
                }

                var FakeWaveFreq = FakeWaveCounter;

                // 移動オフセット
                var RootSlideOffset = Vector3.zero;
                var RootDeltaSlide = RootPosition - PreviousRootPosition;
                var RootDeltaSlideLength = RootDeltaSlide.magnitude;
                if ((RootSlideLimit >= 0.0f) && (RootDeltaSlideLength > RootSlideLimit))
                {
                    RootSlideOffset = RootDeltaSlide * (1.0f - RootSlideLimit / RootDeltaSlideLength);
                    RootSlideOffset /= SubSteps;
                }

                // 回転オフセット
                var RootRotationOffset = Quaternion.identity;
                var RootDeltaRotation = RootRotation * Quaternion.Inverse(PreviousRootRotation);
                var RotateAngle = Mathf.Acos(Mathf.Clamp(RootDeltaRotation.w, -1.0f, 1.0f)) * 2.0f * Mathf.Rad2Deg;
                if(RotateAngle > 180.0f)
                {
                    RotateAngle = RotateAngle - 360.0f;
                }
                if ((RootRotateLimit >= 0.0f) && (Mathf.Abs(RotateAngle) > RootRotateLimit))
                {
                    float TempAngle;
                    Vector3 RotateAxis;
                    RootDeltaRotation.ToAngleAxis(out TempAngle, out RotateAxis);

                    // Unity 2022.1.X で修正済みの問題への対処。
                    // Quaternion.ToAngleAxis は (0, 0, 0, -1) の特異点を扱えない。
                    if (float.IsNaN(RotateAxis.x) || float.IsNaN(RotateAxis.y) || float.IsNaN(RotateAxis.z) ||
                        float.IsInfinity(RotateAxis.x) || float.IsInfinity(RotateAxis.y) || float.IsInfinity(RotateAxis.z))
                    {
                        RotateAxis = Vector3.up;
                    }

                    var Angle = (RotateAngle > 0.0f) ? (RotateAngle - RootRotateLimit) : (RotateAngle + RootRotateLimit);
                    Angle /= SubSteps;
                    RootRotationOffset = Quaternion.AngleAxis(Angle, RotateAxis);
                }

                if (IsPaused)
                {
                    RootSlideOffset = RootDeltaSlide;
                    RootRotationOffset = RootDeltaRotation;
                }

                StepTime /= (float)SubSteps;
                var dt60 = Mathf.Clamp(StepTime * 60.0f, 0.05f, 1.5f);
                var firstSubVelScale = (!IsSettleMode && PreviousStepTime > 1e-5f)
                    ? Mathf.Clamp(StepTime / PreviousStepTime, 0.25f, 2.0f)
                    : 1.0f;

                for (var iSubStep = 1; iSubStep <= SubSteps; iSubStep++)
                {
                    var StepDelta = (float)iSubStep / (float)SubSteps;
                    var StepTimeSqr = StepTime * StepTime;
                    var velScale = (iSubStep == 1) ? firstSubVelScale : 1.0f;
                    if (!IsPaused) PreparePins(StepDelta);
                    JobPointUpdatePass1(StepDelta, StepTimeSqr, dt60, velScale, RootSlideOffset, RootRotationOffset);
                    if (!IsPaused)
                    {
                        ResolvePins(false);
                        Vector3 min, max;
                        float radius;
                        if (SkipInitialBroadphase)
                        {
                            min = default(Vector3);
                            max = default(Vector3);
                            radius = ComputeMaxPointRadius();
                        }
                        else
                        {
                            ComputeSkirtBroadphaseBounds(out min, out max, out radius);
                        }
                        JobColliderUpdate(StepDelta, min, max, radius);
                        ResolvePins(true);
                        ApplyRecovery();
                        ComputeSkirtBroadphaseBounds(out min, out max, out radius);
                        RefreshBroadphase(min, max);
                        FakeWaveFreq += FakeWaveSpeed * StepTime;
                        for (int iRelax = Relaxation - 1; iRelax >= 0; --iRelax)
                        {
                            JobConstraintUpdate((iRelax & 1) != 0);
                            JobPointColliderUpdate(false);
                            RestoreFullPins();
                        }
                        bool lastSub = iSubStep == SubSteps;
                        if (lastSub)
                        {
                            var residual = Residuals[0];
                            residual.VResAfterRelax = ComputeMaxVerticalResidual();
                            residual.VResAfterRing = residual.VResAfterRelax;
                            Residuals[0] = residual;
                        }
                        if (RingAntiTwist > 0 && MaxPointDepth > 0)
                        {
                            float strength = IsSettleMode ? Mathf.Max(RingAntiTwist, 0.5f) : RingAntiTwist;
                            ApplyRingAntiTwist(StepDelta, 1f - Mathf.Pow(1f - Mathf.Clamp(strength, 0f, 0.99f), dt60));
                            if (lastSub)
                            {
                                var residual = Residuals[0];
                                residual.VResAfterRing = ComputeMaxVerticalResidual();
                                Residuals[0] = residual;
                            }
                        }
                        if ((!IsSettleMode || AllowAngleLimitInSettle) && AngleLockConfig.angleLimit >= 0) ApplyAngleLimit();
                        RestoreFullPins();
                        if (lastSub)
                        {
                            var residual = Residuals[0];
                            residual.VResAfterAngle = ComputeMaxVerticalResidual();
                            Residuals[0] = residual;
                        }
                        // 最終接触では、最初に求めたスカート全体の境界の外にあっても、個別の AABB で判定する。
                        if (EnableSurfaceCollision) JobSurfaceCollision();
                        JobPointColliderUpdate(true);
                        if (Trace) TraceStretch(true);
                        if (lastSub)
                        {
                            var residual = Residuals[0];
                            residual.VResAfterContact = ComputeMaxVerticalResidual();
                            Residuals[0] = residual;
                        }
                        ApplyMovableLimitClamp();
                        if (Trace) TraceStretch(false);
                        ReconstructVelocity(lastSub);
                        if (Trace) TraceResolved();
                    }
                    JobPointUpdatePass2(StepDelta, FakeWaveFreq);
                }
                if (Trace)
                {
                    var execution = Execution[0];
                    execution.FinishIteration(Timestamp() - start, IsPaused ? 0 : SubSteps, seconds);
                    execution.AddColliderStats(
                        _traceActiveColliders,
                        _traceBroadphasePassed,
                        _tracePointContacts,
                        _traceEdgeContacts,
                        _traceFaceContacts);
                    Execution[0] = execution;
                }
            }

            /// <summary>2 つの AABB が重なるか（接する場合を含む）。</summary>
            static bool OverlapsAABB(Vector3 minA, Vector3 maxA, Vector3 minB, Vector3 maxB)
            {
                return minA.x <= maxB.x && maxA.x >= minB.x
                    && minA.y <= maxB.y && maxA.y >= minB.y
                    && minA.z <= maxB.z && maxA.z >= minB.z;
            }

            /// <summary>点が AABB の内側または境界上にあるか。</summary>
            static bool PointInAABB(Vector3 p, Vector3 minB, Vector3 maxB)
            {
                return p.x >= minB.x && p.x <= maxB.x
                    && p.y >= minB.y && p.y <= maxB.y
                    && p.z >= minB.z && p.z <= maxB.z;
            }

            /// <summary>全ポイントの衝突半径の最大値を返す。</summary>
            float ComputeMaxPointRadius()
            {
                float maxPointRadius = 0.0f;
                for (int i = 0; i < PointCount; ++i)
                {
                    maxPointRadius = Mathf.Max(maxPointRadius, PointsR[i].PointRadius);
                }
                return maxPointRadius;
            }

            /// <summary>全ポイントの現在位置と元のアニメーション位置を囲み、余白を加えた境界を求める。</summary>
            void ComputeSkirtBroadphaseBounds(out Vector3 minB, out Vector3 maxB, out float maxPointRadius)
            {
                maxPointRadius = 0.0f;
                if (PointCount == 0)
                {
                    minB = Vector3.zero;
                    maxB = Vector3.zero;
                    return;
                }
                Vector3 p0 = PointsRW[0].Position_Current;
                minB = p0;
                maxB = p0;
                for (int i = 0; i < PointCount; ++i)
                {
                    maxPointRadius = Mathf.Max(maxPointRadius, PointsR[i].PointRadius);
                    Vector3 p = PointsRW[i].Position_Current;
                    minB = Vector3.Min(minB, p);
                    maxB = Vector3.Max(maxB, p);
                    Vector3 pt = PointsRW[i].Position_CurrentTransform;
                    minB = Vector3.Min(minB, pt);
                    maxB = Vector3.Max(maxB, pt);
                }
                float pad = Mathf.Max(0.08f, maxPointRadius + 0.05f);
                Vector3 margin = new Vector3(pad, pad, pad);
                minB -= margin;
                maxB += margin;
            }

            /// <summary>スカート全体の境界と重なるコライダーを、詳細判定の対象として記録する。反転コライダーは、有効なら常に対象とする。</summary>
            void RefreshBroadphase(Vector3 min, Vector3 max)
            {
                for (int i = 0; i < ColliderCount; ++i)
                {
                    var c = CollidersRW[i];
                    c.ActiveBroadphase = c.Enabled != 0 && (CollidersR[i].IsInverseCollider ||
                        OverlapsAABB(min, max, c.WorldBoundsMin, c.WorldBoundsMax)) ? 1 : 0;
                    if (Trace && c.ActiveBroadphase != 0) ++_traceBroadphasePassed;
                    CollidersRW[i] = c;
                }
            }

            /// <summary>
            /// 段ごとに Rest 姿勢からの平均的なねじれ角を求め、スカートの下方向の軸まわりに打ち消す。
            /// Grab の影響が強いポイントほど補正を弱める。固定点が 4 未満の場合は行わない。
            /// </summary>
            /// <param name="StepDelta">フレーム内の補間位置（0..1）。</param>
            /// <param name="strength">打ち消す割合（0..1）。</param>
            void ApplyRingAntiTwist(float StepDelta, float strength)
            {
                Vector3 waistCenter = Vector3.zero;
                int fixedCount = 0;
                Vector3 restDown = Vector3.zero;

                for (int i = 0; i < PointCount; ++i)
                {
                    var ptR = PointsR[i];
                    var ptRW = PointsRW[i];
                    Vector3 restPos = Vector3.Lerp(ptRW.Position_PreviousTransform, ptRW.Position_CurrentTransform, StepDelta);
                    if (ptR.Weight <= EPSILON)
                    {
                        waistCenter += restPos;
                        fixedCount++;
                    }
                    else if (ptR.Depth == 1 && ptR.Parent >= 0 && ptR.Parent < PointCount)
                    {
                        var pRW = PointsRW[ptR.Parent];
                        Vector3 pRest = Vector3.Lerp(pRW.Position_PreviousTransform, pRW.Position_CurrentTransform, StepDelta);
                        restDown += restPos - pRest;
                    }
                }

                if (fixedCount < 4 || restDown.sqrMagnitude <= 1e-6f)
                    return;

                waistCenter /= fixedCount;
                Vector3 axis = restDown.normalized;
                float clampedStrength = Mathf.Clamp01(strength);

                for (int d = 1; d <= MaxPointDepth; ++d)
                {
                    float cosSum = 0.0f;
                    float sinSum = 0.0f;

                    for (int i = 0; i < PointCount; ++i)
                    {
                        var ptR = PointsR[i];
                        if (ptR.Depth != d || ptR.Weight <= EPSILON)
                            continue;

                        var ptRW = PointsRW[i];
                        Vector3 restPos = Vector3.Lerp(ptRW.Position_PreviousTransform, ptRW.Position_CurrentTransform, StepDelta);
                        Vector3 rr = restPos - waistCenter;
                        rr -= axis * Vector3.Dot(rr, axis);
                        Vector3 rc = ptRW.Position_Current - waistCenter;
                        rc -= axis * Vector3.Dot(rc, axis);

                        float rm = rr.magnitude;
                        float cm = rc.magnitude;
                        if (rm < 0.005f || cm < 0.015f)
                            continue;

                        Vector3 rrN = rr / rm;
                        Vector3 rcN = rc / cm;
                        float wt = Mathf.Min(cm, 0.25f) * (1f - States[i].Influence);
                        cosSum += Vector3.Dot(rrN, rcN) * wt;
                        sinSum += Vector3.Dot(Vector3.Cross(rrN, rcN), axis) * wt;
                    }

                    if (cosSum * cosSum + sinSum * sinSum > 1e-8f)
                    {
                        float corrRad = -Mathf.Atan2(sinSum, cosSum) * clampedStrength;
                        if (Mathf.Abs(corrRad) > 1e-5f)
                        {
                            for (int i = 0; i < PointCount; ++i)
                            {
                                var ptR = PointsR[i];
                                if (ptR.Depth != d || ptR.Weight <= EPSILON)
                                    continue;

                                var ptRW = PointsRW[i];
                                float angle = corrRad * Mathf.Rad2Deg * (1f - States[i].Influence);
                                var rotCur = Quaternion.AngleAxis(angle, axis);
                                var rotPrev = Quaternion.AngleAxis(angle * 0.7f, axis);
                                var w = Work[i];
                                // Start は、このサブステップで確定する前の Position_Previous にあたる。
                                // 両方の履歴をここで回転させ、手順 12 で直前の位置を 1 回だけ確定する。
                                Vector3 rotatedStart = waistCenter + rotPrev * (w.Start - waistCenter);
                                if (w.HasGrabCorrection)
                                {
                                    // 履歴の回転も、射影する補正量に含める。保持されたポイントが
                                    // 最終的に Start へ戻った場合に、0.7 倍の回転を残さないようにする。
                                    w.GrabCompensation = rotCur * w.GrabCompensation + (rotatedStart - w.Start);
                                }
                                else w.Start = rotatedStart;
                                w.ContactCompensation = rotCur * w.ContactCompensation;
                                w.Normal0 = rotCur * w.Normal0;
                                w.Normal1 = rotCur * w.Normal1;
                                Work[i] = w;
                                ptRW.Position_Current = waistCenter + rotCur * (ptRW.Position_Current - waistCenter);
                                PointsRW[i] = ptRW;
                            }
                        }
                    }
                }
            }

            /// <summary>スロット a を b より先に処理するか。浅いポイント、重みの大きいピン、番号の小さいスロットの順に優先する。</summary>
            bool Earlier(int a, int b)
            {
                var x = GrabPins[a];
                var y = GrabPins[b];
                int dx = PointsR[x.PointIndex].Depth, dy = PointsR[y.PointIndex].Depth;
                if (dx != dy) return dx < dy;
                return x.Weight != y.Weight ? x.Weight > y.Weight : a < b;
            }

            /// <summary>
            /// サブステップの作業データを初期化し、有効な Grab ピンを選んで処理順に並べ、影響を周囲へ伝播する。
            /// 同じポイントを指すピンが複数ある場合は、優先度が最も高い 1 つだけを残す。
            /// </summary>
            /// <param name="delta">フレーム内の補間位置（0..1）。前回から今回の入力目標へ補間する。</param>
            void PreparePins(float delta)
            {
                Residuals[0] = default;
                for (int i = 0; i < ConstraintCount; ++i) ConstraintLambdas[i] = 0;
                for (int i = 0; i < PointCount; ++i)
                {
                    Work[i] = new PointWork { Slot = -1, Stretch = Work[i].Stretch };
                }
                _winnerCount = 0;
                for (int s = 0; s < MaxGrabPins; ++s)
                {
                    var input = GrabPins[s];
                    int point = input.PointIndex;
                    if (input.Active == 0 || (uint)point >= (uint)PointCount || Parent(point) < 0 ||
                        !(input.Weight > 0 && input.Weight <= 1) || !IsFinite(input.TargetPosition) ||
                        !(input.ReleaseHardnessScale >= 0 && input.ReleaseHardnessScale <= 1))
                    {
                        Pins[s] = default;
                        continue;
                    }
                    var w = Work[point];
                    if (w.Slot >= 0)
                    {
                        if (!Earlier(s, w.Slot)) { Pins[s] = default; continue; }
                        Pins[w.Slot] = default;
                    }
                    w.Slot = s;
                    Work[point] = w;
                    var pin = Pins[s];
                    pin.Valid = 1;
                    pin.Missed = pin.Clamped = 0;
                    pin.Weight = input.Weight;
                    pin.Raw = pin.HasPrevious != 0 && SettleSteps == 0
                        ? Vector3.Lerp(pin.PreviousRaw, input.TargetPosition, delta) : input.TargetPosition;
                    Pins[s] = pin;
                }
                for (int s = 0; s < MaxGrabPins; ++s)
                {
                    if (Pins[s].Valid == 0) continue;
                    int j = _winnerCount++;
                    while (j > 0 && Earlier(s, Order[j - 1])) { Order[j] = Order[j - 1]; --j; }
                    Order[j] = s;
                }
                Xpbd.PropagateGrabInfluenceCsr(ref this, PointCount, RootCount, Loop,
                    ComputeHorizontal, SpreadHops, MaxGrabPins);
            }

            /// <summary>指定方向の単位ベクトルを返す。長さがほぼ 0 の場合は、直前の方向、Rest の方向、上方向の順に代替する。</summary>
            static Vector3 SafeUnit(Vector3 direction, Vector3 previous, Vector3 rest)
            {
                if (direction.sqrMagnitude > 1e-12f) return direction / direction.magnitude;
                if (previous.sqrMagnitude > 1e-12f) return previous / previous.magnitude;
                if (rest.sqrMagnitude > 1e-12f) return rest / rest.magnitude;
                return Vector3.up;
            }

            /// <summary>ポイント <paramref name="i"/> を目標へ置いたとき、同じチェーンの別のピンとの距離が到達可能範囲に収まるか。</summary>
            bool Compatible(int i, Vector3 target, int other)
            {
                if (RootId(i) != RootId(other)) return true;
                var path = new Xpbd.ReachPath();
                int a = i, b = other;
                while (a != b)
                {
                    if (a < 0 || b < 0) return true;
                    int child = a > b ? a : b;
                    var w = Work[child];
                    path.AddEdge(PointsR[child].ParentLength, w.Locked != 0 ? w.Stretch.Allocation : w.Stretch.Upper);
                    if (child == a) a = Parent(a);
                    else b = Parent(b);
                }
                float d = (target - PointsRW[other].Position_Current).magnitude;
                var interval = Xpbd.ComputeReachInterval(path, d, Rigid);
                return Mathf.Abs(d - interval.Distance) <= 1e-5f;
            }

            /// <summary>
            /// 各ピンの目標を、アンカーから到達できる範囲へ収めてポイントへ適用する。
            /// アンカーは、固定ルートまたは途中にある完全固定ピンとする。
            /// </summary>
            /// <param name="contacts">
            /// false なら仮の目標を適用するだけ。true なら目標をコライダーの外へ射影し、他のピンとの両立を確認して経路の長さを割り当てる。
            /// </param>
            void ResolvePins(bool contacts)
            {
                // パス 1 では、辺ごとに 1 つの上限長だけを用意する。経路の割り当てと確定は接触パスだけで行い、
                // 目標が変わった場合は、Free からブレンドし直して仮の配置を置き換える。
                for (int rank = 0; rank < _winnerCount; ++rank)
                {
                    int slot = Order[rank];
                    int i = GrabPins[slot].PointIndex;
                    var pin = Pins[slot];
                    var path = new Xpbd.ReachPath();
                    int root = i;
                    while (Parent(root) >= 0)
                    {
                        var w = Work[root];
                        path.AddEdge(PointsR[root].ParentLength, w.Locked != 0 ? w.Stretch.Allocation : w.Stretch.Upper);
                        root = Parent(root);
                        int prior = Work[root].Slot;
                        if (prior >= 0 && Pins[prior].Weight >= 1f) break;
                    }
                    Vector3 anchor = PointsRW[root].Position_Current;
                    Vector3 raw = pin.Raw - anchor;
                    var interval = Xpbd.ComputeReachInterval(path, raw.magnitude, Rigid);
                    var unit = SafeUnit(raw, Work[i].Start - Work[root].Start,
                        PointsRW[i].Position_CurrentTransform - PointsRW[root].Position_CurrentTransform);
                    Vector3 provisional = pin.Target;
                    float previousWeight = pin.Weight;
                    pin.Target = anchor + unit * interval.Distance;
                    if (Trace)
                    {
                        var sample = TracePins[slot];
                        if ((pin.Target - pin.Raw).sqrMagnitude > 1e-12f) sample.Causes |= PinCause.Reach;
                        sample.PeakReach = Mathf.Max(sample.PeakReach, (pin.Target - pin.Raw).magnitude);
                        sample.Reach = ToCore(pin.Target);
                        TracePins[slot] = sample;
                    }
                    if (contacts)
                    {
                        for (int c = 0; c < ColliderCount; ++c)
                        {
                            if (Excluded(i, c)) continue;
                            Vector3 previous = pin.NormalCollider == c + 1 ? pin.Normal : Vector3.zero;
                            if (!ProjectContact(i, c, ref pin.Target, previous, out Vector3 normal)) continue;
                            if (Trace) TraceContact(slot, pin.Target);
                            pin.Normal = normal;
                            pin.NormalCollider = c + 1;
                        }
                        // 射影後に到達範囲から外れる場合でも、体との接触を優先する。
                        float d = (pin.Target - anchor).magnitude;
                        if (d < interval.Min - 1e-5f || d > interval.Max + 1e-5f) pin.Missed = 1;
                        for (int j = 0; j < rank; ++j)
                        {
                            int prior = Order[j];
                            if (Pins[prior].Weight < 1f) continue;
                            int other = GrabPins[prior].PointIndex;
                            if (!Compatible(i, pin.Target, other) ||
                                ((raw.magnitude > interval.Max + 1e-5f || raw.magnitude < interval.Min - 1e-5f) &&
                                 !Compatible(i, pin.Raw, other)))
                                pin.Missed = 1;
                        }
                        if (pin.Missed != 0) pin.Weight = Mathf.Min(pin.Weight, 0.95f);
                        var state = States[i];
                        state.PinWeight = pin.Weight;
                        States[i] = state;
                        pin.Clamped = (pin.Target - pin.Raw).sqrMagnitude > 1e-12f ? 1 : 0;
                    }
                    var goal = PointsRW[i].Position_Current;
                    if (!contacts || pin.Weight != previousWeight || (pin.Target - provisional).sqrMagnitude > 0f)
                    {
                        var work = Work[i];
                        work.Drive = SettleSteps > 0 ? Xpbd.ComputeSettlePinStepFactor(pin.Weight, SettleSteps)
                            : Xpbd.ComputePinStepFactor(pin.Weight, StepTime);
                        goal = pin.Weight >= 1f ? pin.Target : Vector3.Lerp(work.Free, pin.Target, work.Drive);
                        Work[i] = work;
                        SetPosition(i, goal);
                    }
                    Pins[slot] = pin;
                    if (!contacts) continue;
                    AllocatePath(i, root, goal, path, pin.Weight >= 1f);
                }
            }

            /// <summary>
            /// ピンからアンカーまでの各辺へ伸びを割り当て、必要なら途中のポイントを経路に沿って配置する。
            /// 確定済みの辺に達したら、そこで割り当てを止める。
            /// </summary>
            /// <param name="point">ピンのポイント番号。</param>
            /// <param name="root">アンカーのポイント番号。</param>
            /// <param name="goal">ピンの適用後の位置。</param>
            /// <param name="path">経路長の累積。</param>
            /// <param name="full">完全固定のピンか。true なら割当長を確定する。</param>
            void AllocatePath(int point, int root, Vector3 goal, Xpbd.ReachPath path, bool full)
            {
                Vector3 span = goal - PointsRW[root].Position_Current;
                var interval = Xpbd.ComputeReachInterval(path, span.magnitude, Rigid);
                int count = 0;
                float remaining = 0f, longest = 0f;
                bool seed = Rigid;
                for (int i = point; i != root; i = Parent(i))
                {
                    var w = Work[i];
                    if (w.Locked != 0) { root = i; break; }
                    float length = PointsR[i].ParentLength;
                    w.Stretch.Allocation = Mathf.Max(w.Stretch.Allocation, interval.Allocate(length, w.Stretch.Upper));
                    if (full) w.Locked = 1;
                    w.RemainingMin = Mathf.Max(0f, 2f * longest - remaining);
                    w.RemainingMax = remaining;
                    longest = Mathf.Max(longest, w.Stretch.Allocation);
                    remaining += w.Stretch.Allocation;
                    Queue[count++] = i;
                    if (i != point && (w.Slot >= 0 || (!full && w.Drive > 0f))) seed = false;
                    Work[i] = w;
                }
                if (!seed || count < 2) return;

                Vector3 cursor = PointsRW[root].Position_Current;
                var placement = new Xpbd.PathSeed(ToCore(goal - cursor), remaining, full, Work[point].Drive);
                if (placement.Drive <= 0f) return;
                if (!placement.Straight)
                {
                    for (int j = count - 1; j > 0; --j)
                        if (!placement.IsCollinear(ToCore(PointsRW[Queue[j]].Position_Current - cursor))) return;
                }
                // 終点は ResolvePins でブレンド済み。優先度の高い完全固定の経路が部分固定の配置を
                // 置き換える場合も、途中のポイントは必ず Free から始める。
                for (int j = count - 1; j > 0; --j)
                {
                    int i = Queue[j];
                    int parent = Parent(i);
                    var w = Work[i];
                    var offset = placement.Offset(w.Stretch.Allocation, ToCore(goal - cursor),
                        ToCore(w.Start - Work[parent].Start),
                        ToCore(PointsRW[i].Position_CurrentTransform - PointsRW[parent].Position_CurrentTransform),
                        w.RemainingMin, w.RemainingMax);
                    cursor += new Vector3(offset.X, offset.Y, offset.Z);
                    w.Drive = placement.Drive;
                    Work[i] = w;
                    SetPosition(i, full ? cursor : Vector3.Lerp(w.Free, cursor, w.Drive));
                }
            }

            /// <summary>Unity のベクトルを純 C# ロジック用のベクトルへ変換する。</summary>
            static Vec3f ToCore(Vector3 v) => new Vec3f(v.x, v.y, v.z);

            /// <summary>Grab の解放後に許容伸びを段階的に縮め、縮めた分の移動を親から子へ伝える。速度から除く Grab 補正量もここで確定する。</summary>
            void ApplyRecovery()
            {
                for (int i = 0; i < PointCount; ++i)
                {
                    int parent = Parent(i);
                    if (parent < 0) continue;
                    var w = Work[i];
                    float shortening = w.Stretch.Recover(PointsR[i].ParentLength, StepTime);
                    Vector3 inherited = Work[parent].ReleaseShift;
                    if (w.Drive < 1f && (shortening > 0f || inherited.sqrMagnitude > 0f))
                    {
                        // Lerp(free + shift, target, q) = goal + (1 - q) * shift
                        var shift = Xpbd.ComputeReleaseShift(ToCore(inherited),
                            ToCore(w.Free - PointsRW[parent].Position_Current), w.Stretch.Allocation, shortening, w.Drive);
                        w.ReleaseShift = new Vector3(shift.X, shift.Y, shift.Z);
                        SetPosition(i, PointsRW[i].Position_Current + w.ReleaseShift);
                    }
                    // 引き継いだ解放移動も含めて、確定した配置を 1 回だけ計測する。
                    if (w.HasGrabCorrection)
                        w.GrabCompensation = PointsRW[i].Position_Current - w.Free;
                    Work[i] = w;
                }
            }

            /// <summary>完全固定のピンを、解決済みの目標位置へ戻す。</summary>
            void RestoreFullPins()
            {
                for (int j = 0; j < _winnerCount; ++j)
                {
                    int s = Order[j];
                    if (Pins[s].Weight >= 1f) SetPosition(GrabPins[s].PointIndex, Pins[s].Target);
                }
            }

            /// <summary>ポイントの現在位置だけを書き換える。</summary>
            void SetPosition(int i, Vector3 position)
            {
                var point = PointsRW[i];
                point.Position_Current = position;
                PointsRW[i] = point;
            }

            /// <summary>角度制限による補正を累積する。非有限値は無視する。</summary>
            void CompensateAngle(int i, Vector3 offset)
            {
                if (!IsFinite(offset)) return;
                var w = Work[i];
                w.AngleCompensation += offset;
                Work[i] = w;
            }

            /// <summary>可動範囲制限による補正を累積する。非有限値は無視する。</summary>
            void CompensateLimit(int i, Vector3 offset)
            {
                if (!IsFinite(offset)) return;
                var w = Work[i];
                w.LimitCompensation += offset;
                Work[i] = w;
            }

            /// <summary>接触による補正を累積し、速度の補正に使う代表的な接触法線を最大 2 つ更新する。</summary>
            void CompensateContact(int i, Vector3 offset, Vector3 normal)
            {
                float mag = offset.magnitude;
                if (!(mag > 0f) || float.IsInfinity(mag)) return;
                var w = Work[i];
                w.ContactCompensation += offset;
                if (!IsFinite(normal) || normal.sqrMagnitude == 0f) normal = offset / mag;

                // 緩和の反復をまたいで、最大の押し出しと、それとは向きが異なる中で最大の押し出しを保持する。
                const float distinctDot = 0.7f;
                bool distinct = Vector3.Dot(normal, w.Normal0) < distinctDot;
                if (mag > w.Normal0Mag)
                {
                    if (distinct)
                    {
                        w.Normal1 = w.Normal0;
                        w.Normal1Mag = w.Normal0Mag;
                    }
                    else if (Vector3.Dot(normal, w.Normal1) >= distinctDot)
                    {
                        w.Normal1 = Vector3.zero;
                        w.Normal1Mag = 0f;
                    }
                    w.Normal0 = normal;
                    w.Normal0Mag = mag;
                }
                else if (distinct && mag > w.Normal1Mag)
                {
                    w.Normal1 = normal;
                    w.Normal1Mag = mag;
                }
                Work[i] = w;
            }

            /// <summary>親までの距離が、自然長と割当長の大きい方を超えた量の最大値を返す。非有限の位置は除く。</summary>
            float ComputeMaxVerticalResidual()
            {
                float maxRes = 0f;
                for (int i = 0; i < PointCount; ++i)
                {
                    int parent = Parent(i);
                    if (parent < 0) continue;
                    var p = PointsRW[i].Position_Current;
                    var pp = PointsRW[parent].Position_Current;
                    if (!IsFinite(p) || !IsFinite(pp)) continue;
                    float d = (p - pp).magnitude;
                    if (!float.IsNaN(d) && !float.IsInfinity(d))
                        maxRes = Mathf.Max(maxRes, d - Mathf.Max(PointsR[i].ParentLength, Work[i].Stretch.Allocation));
                }
                return maxRes;
            }

            /// <summary>
            /// サブステップの移動量から Grab・接触・角度・可動範囲の各補正を取り除き、速度を表す直前の位置を再構築する。
            /// 接触面へ向かう速度は消し、非有限の位置は元のアニメーション位置へ戻す。残差の集計と、次回へ引き継ぐ伸びの更新も行う。
            /// </summary>
            /// <param name="last">フレーム内の最後のサブステップか。true なら今回の入力目標を、次回の補間の始点として保存する。</param>
            void ReconstructVelocity(bool last)
            {
                var residual = Residuals[0];
                if (float.IsNaN(residual.Limit) || float.IsInfinity(residual.Limit)) residual.Limit = 0f;
                if (float.IsNaN(residual.Pin) || float.IsInfinity(residual.Pin)) residual.Pin = 0f;
                if (float.IsNaN(residual.Contact) || float.IsInfinity(residual.Contact)) residual.Contact = 0f;
                for (int i = 0; i < PointCount; ++i)
                {
                    int parent = Parent(i);
                    if (parent < 0) continue;
                    var point = PointsRW[i];
                    var w = Work[i];
                    float p = States[i].PinWeight;
                    if (!IsFinite(point.Position_Current))
                    {
                        point.Position_Current = IsFinite(point.Position_CurrentTransform) ? point.Position_CurrentTransform : Vector3.zero;
                        point.Position_Previous = point.Position_Current;
                        point.Friction = 0f;
                        PointsRW[i] = point;
                        w.Stretch = default;
                        Work[i] = w;
                        if (w.Slot >= 0)
                        {
                            Pins[w.Slot] = default;
                        }
                        continue;
                    }
                    Vec3f dNet = ToCore(point.Position_Current - w.Start);
                    if (w.HasGrabCorrection)
                        dNet = Xpbd.RemoveGrabDisplacement(dNet, ToCore(w.GrabCompensation), w.Drive);
                    Vec3f v = Xpbd.RemoveConstraintDisplacements(dNet, ToCore(w.ContactCompensation),
                        ToCore(w.AngleCompensation), ToCore(w.LimitCompensation));
                    Vector3 velocity = new Vector3(v.X, v.Y, v.Z);
                    if (p >= 1f) velocity = Vector3.zero;
                    else if (p > 0f) velocity *= Mathf.Pow(1f - 0.8f * p, StepTime * 60f);
                    for (int k = 0; k < 2; ++k)
                    {
                        if (w.Normal0Mag > 0f && IsFinite(w.Normal0))
                            velocity -= w.Normal0 * Mathf.Min(0f, Vector3.Dot(velocity, w.Normal0));
                        if (w.Normal1Mag > 0f && IsFinite(w.Normal1))
                            velocity -= w.Normal1 * Mathf.Min(0f, Vector3.Dot(velocity, w.Normal1));
                    }
                    float speed = velocity.magnitude / Mathf.Max(StepTime, 1e-5f);
                    if (!float.IsNaN(speed) && !float.IsInfinity(speed))
                        residual.MaxReconstructedSpeed = Mathf.Max(residual.MaxReconstructedSpeed, speed);
                    Vector3 prev = point.Position_Current - velocity;
                    point.Position_Previous = IsFinite(prev) ? prev : point.Position_Current;
                    if (float.IsNaN(point.Friction) || float.IsInfinity(point.Friction)) point.Friction = 0f;
                    PointsRW[i] = point;
                    float length = PointsR[i].ParentLength;
                    float d = (point.Position_Current - PointsRW[parent].Position_Current).magnitude;
                    bool finiteDistance = !float.IsNaN(d) && !float.IsInfinity(d);
                    if (finiteDistance)
                        residual.Vertical = Mathf.Max(residual.Vertical, d - Mathf.Max(length, w.Stretch.Allocation));
                    w.Stretch.Excess = length > 1e-6f && finiteDistance ? Mathf.Max(0f, d / length - 1f) : 0f;
                    Work[i] = w;
                    if (w.Slot < 0) continue;
                    var pin = Pins[w.Slot];
                    if (IsFinite(pin.Target))
                    {
                        float pinErr = (point.Position_Current - pin.Target).magnitude;
                        if (!float.IsNaN(pinErr) && !float.IsInfinity(pinErr))
                            residual.Pin = Mathf.Max(residual.Pin, pinErr);
                    }
                    if (p >= 1f)
                    {
                        pin.Target = point.Position_Current;
                        if (IsFinite(pin.Raw) && (pin.Raw - pin.Target).sqrMagnitude > 1e-12f) pin.Clamped = 1;
                    }
                    else if (!IsFinite(pin.Target))
                    {
                        pin.Target = point.Position_Current;
                        pin.Valid = 0;
                    }
                    if (last && IsFinite(GrabPins[w.Slot].TargetPosition))
                    {
                        pin.PreviousRaw = GrabPins[w.Slot].TargetPosition;
                        pin.HasPrevious = 1;
                    }
                    Pins[w.Slot] = pin;
                }
                Residuals[0] = residual;
            }

            /// <summary>
            /// 親のボーンとなす角が上限を超えたポイントを、親を中心に回転させて戻す。
            /// 完全固定のピンは対象外とし、Grab の影響を受けるポイントは上限を最大 175 度まで緩める。
            /// </summary>
            void ApplyAngleLimit()
            {
                var residual = Residuals[0];
                for (int index = 0; index < PointCount; ++index)
                {
                    var ptR = PointsR[index];
                    if (Parent(index) < 0 || States[index].PinWeight >= 1f)
                        continue;
                    var ptRW = PointsRW[index];

                    var ptRp = PointsR[ptR.Parent];
                    var ptRWp = PointsRW[ptR.Parent];

                    Vector3 superParentpos = (ptRp.Parent != -1) ? PointsRW[ptRp.Parent].Position_Current : ptRWp.Position_Current;

                    Vector3 boneDir = ptRW.Position_Current - ptRWp.Position_Current;
                    Vector3 parentBoneDir = ptRWp.Position_Current - superParentpos;

                    if ((parentBoneDir.magnitude == 0) || AngleLockConfig.limitFromRoot)
                    {
                        parentBoneDir = ptRW.Position_CurrentTransform - ptRWp.Position_CurrentTransform;
                    }

                    float grabInfluence = States[index].Influence;
                    float angleLimit = grabInfluence > 0.0f
                        ? Mathf.Lerp(AngleLockConfig.angleLimit, 175.0f, grabInfluence)
                        : AngleLockConfig.angleLimit;

                    float angle = Vector3.Angle(parentBoneDir, boneDir);
                    float remainingAngle = (angle - angleLimit) * Mathf.Clamp01(ptR.LimitPower);

                    if (remainingAngle > 0.0f)
                    {
                        ++residual.AngleHitCount;
                        residual.MaxAngleBefore = Mathf.Max(residual.MaxAngleBefore, angle);
                        Vector3 axis = Vector3.Cross(parentBoneDir, boneDir);
                        if (axis.sqrMagnitude <= 1e-8f)
                        {
                            ++residual.AngleFallbackCount;
                            axis = Vector3.Cross(parentBoneDir, Vector3.right);
                            if (axis.sqrMagnitude <= 1e-8f) axis = Vector3.Cross(parentBoneDir, Vector3.forward);
                        }
                        if (axis.sqrMagnitude > 1e-8f)
                        {
                            var before = ptRW.Position_Current;
                            ptRW.Position_Current = ptRWp.Position_Current + Quaternion.AngleAxis(-remainingAngle, axis) * boneDir;
                            Vector3 shift = ptRW.Position_Current - before;
                            CompensateAngle(index, shift);
                            float distance = shift.magnitude;
                            if (!float.IsNaN(distance) && !float.IsInfinity(distance))
                                residual.MaxAngleShift = Mathf.Max(residual.MaxAngleShift, distance);
                        }
                    }

                    PointsRW[index] = ptRW;
                }
                Residuals[0] = residual;
            }

            /// <summary>コライダーの姿勢をサブステップ時点へ補間し、半径とワールド境界を更新する。P-2a が無効なら、大まかな重なり判定も行う。</summary>
            void JobColliderUpdate(float StepDelta, Vector3 skirtMin, Vector3 skirtMax, float maxPointRadius)
            {
                for (int index = 0; index < ColliderCount; ++index)
                {
                    var colR = CollidersR[index];
                    var colRW = CollidersRW[index];

                    colRW.Radius = colR.Radius * CollisionScale;

                    var CurPosition = Vector3.Lerp(colRW.Position_PreviousTransform, colRW.Position_CurrentTransform, StepDelta);
                    var CurDirection = Quaternion.Slerp(colRW.Direction_PreviousTransform, colRW.Direction_CurrentTransform, StepDelta);

                    ComputeCapsule(
                        CurPosition, CurDirection, colR.Height,
                        out colRW.Position_Current, out colRW.Direction_Current);

                    float maxR = colRW.Radius * Mathf.Max(1.0f, colR.RadiusTailScale) + Mathf.Max(0.03f, maxPointRadius + 0.01f);
                    Vector3 head = colRW.Position_Current;
                    Vector3 tail = colR.Height > EPSILON ? (head + colRW.Direction_Current) : head;
                    colRW.WorldBoundsMin = Vector3.Min(head, tail) - new Vector3(maxR, maxR, maxR);
                    colRW.WorldBoundsMax = Vector3.Max(head, tail) + new Vector3(maxR, maxR, maxR);
                    if (!SkipInitialBroadphase)
                    {
                        colRW.ActiveBroadphase = (colRW.Enabled != 0 && (colR.IsInverseCollider || OverlapsAABB(colRW.WorldBoundsMin, colRW.WorldBoundsMax, skirtMin, skirtMax))) ? 1 : 0;
                    }

#if UNITY_EDITOR
                    Vector3 Corner, Center;

                    // 始点側
                    Corner = Vector3.one * colR.Radius;

                    // 現在の姿勢
                    Center = colRW.WorldToLocal.MultiplyPoint(colRW.Position_Current);
                    colRW.LocalBounds.SetMinMax(Center - Corner, Center + Corner);

                    // 終点側
                    if (colR.Height > EPSILON)
                    {
                        Corner = Vector3.one * colR.Radius * colR.RadiusTailScale;
                        // 現在の姿勢
                        Center = colRW.WorldToLocal.MultiplyPoint(colRW.Position_Current + colRW.Direction_Current);
                        var bounds = new Bounds();
                        bounds.SetMinMax(Center - Corner, Center + Corner);
                        colRW.LocalBounds.Encapsulate(bounds);
                    }
#endif

                    CollidersRW[index] = colRW;
                }
            }

            /// <summary>
            /// 拘束を適用する前の予測位置を求める。
            /// 固定点は元のアニメーション位置へ合わせ、可動点にはルート移動の吸収、慣性、外力、抵抗、摩擦、元の姿勢への復元、Grabber、平面を順に適用する。
            /// </summary>
            /// <param name="StepDelta">フレーム内の補間位置（0..1）。</param>
            /// <param name="StepTimeSqr">サブステップ時間の 2 乗。</param>
            /// <param name="dt60">1/60 秒を 1 とするサブステップ時間。</param>
            /// <param name="velScale">前回とのサブステップ時間の違いを補正する速度倍率。</param>
            /// <param name="RootSlideOffset">サブステップごとに吸収するルートの移動量。</param>
            /// <param name="RootRotationOffset">サブステップごとに吸収するルートの回転。</param>
            void JobPointUpdatePass1(float StepDelta, float StepTimeSqr, float dt60, float velScale, Vector3 RootSlideOffset, Quaternion RootRotationOffset)
            {
                for (int index = 0; index < PointCount; ++index)
                {
                    var ptR = PointsR[index];
                    var ptRW = PointsRW[index];

                    var CurrentTransformPosition = Vector3.Lerp(
                        ptRW.Position_PreviousTransform,
                        ptRW.Position_CurrentTransform,
                        StepDelta);

                    if (ptR.Weight <= EPSILON)
                    {
                        ptRW.Position_Previous = ptRW.Position_Current;
                        ptRW.Position_Current = CurrentTransformPosition;
                    }
                    else
                    {
                        Vector3 previous = ApplySystemTransform(ptRW.Position_Previous, RootPosition, RootSlideOffset, RootRotationOffset);
                        ptRW.Position_Current = ApplySystemTransform(ptRW.Position_Current, RootPosition, RootSlideOffset, RootRotationOffset);

                        Vector3 Displacement = Vector3.zero;
                        if (!IsPaused)
                        {
                            var w = Work[index];
                            w.Start = ptRW.Position_Current;
                            Work[index] = w;
                            var MoveDir = (ptRW.Position_Current - previous) * velScale;
                            if (IsSettleMode)
                            {
                                float moveMag = MoveDir.magnitude;
                                if (moveMag > 0.025f)
                                {
                                    MoveDir *= 0.025f / moveMag;
                                }
                            }

                            Vector3 ExternalForce = Vector3.zero;
                            ExternalForce += ptR.Gravity;
                            ExternalForce += WindForce * ptR.WindForceScale / ptR.Mass;
                            ExternalForce *= StepTimeSqr;

                            float effResistance = Mathf.Pow(Mathf.Clamp(ptR.Resistance, 0.01f, 1.0f), dt60);
                            float rawFriction = Mathf.Clamp01(ptRW.Friction * ptR.FrictionScale);
                            float effFriction = 1.0f - Mathf.Pow(1.0f - rawFriction, dt60);

                            Displacement = MoveDir;
                            Displacement += ExternalForce;
                            Displacement *= effResistance;
                            Displacement *= (1.0f - effFriction);
                            if (IsSettleMode)
                            {
                                Displacement *= SettleDamping;
                            }

                            ptRW.Position_Current += Displacement;
                            ptRW.Friction = 0.0f;
                        }
                        else ptRW.Position_Previous = previous;

                        if (!IsPaused)
                        {
                            if (!IsSettleMode && ptR.Hardness > 0.0f)
                            {
                                var state = States[index];
                                float effHardness = Xpbd.ComputeSaturatedHardness(ptR.Hardness, state.ReleaseScale, state.Influence, dt60);
                                var Restore = (CurrentTransformPosition - ptRW.Position_Current) * effHardness;
                                ptRW.Position_Current += Restore;
                            }

                            if (ptR.ForceFadeRatio > 0.0f)
                            {
                                ptRW.Position_Current = Vector3.Lerp(ptRW.Position_Current, CurrentTransformPosition, ptR.ForceFadeRatio);
                            }

                            if (!IsSettleMode)
                            {
                                if (ptRW.GrabberIndex != -1)
                                {
                                    var grR = GrabbersR[ptRW.GrabberIndex];
                                    var grRW = GrabbersRW[ptRW.GrabberIndex];
                                    if (grRW.Enabled == 0)
                                    {
                                        ptRW.GrabberIndex = -1;
                                    }
                                    else
                                    {
                                        var Vec = ptRW.Position_Current - grRW.Position;
                                        var Pos = grRW.Position + Vec.normalized * ptRW.GrabberDistance;
                                        ptRW.Position_Current += (Pos - ptRW.Position_Current) * grR.Force;
                                    }
                                }
                                else
                                {
                                    int NearIndex = -1;
                                    float sqrNearRange = 1000.0f * 1000.0f;
                                    for (int iGrabber = 0; iGrabber < GrabberCount; ++iGrabber)
                                    {
                                        var grR = GrabbersR[iGrabber];
                                        var grRW = GrabbersRW[iGrabber];

                                        if (grRW.Enabled != 0)
                                        {
                                            var Vec = grRW.Position - ptRW.Position_Current;
                                            var sqrVecLength = Vec.sqrMagnitude;
                                            if (sqrVecLength < grR.Radius * grR.Radius)
                                            {
                                                if (sqrVecLength < sqrNearRange)
                                                {
                                                    sqrNearRange = sqrVecLength;
                                                    NearIndex = iGrabber;
                                                }
                                            }
                                        }
                                    }
                                    if (NearIndex != -1)
                                    {
                                        ptRW.GrabberIndex = NearIndex;
                                        ptRW.GrabberDistance = Mathf.Sqrt(sqrNearRange) / 2.0f;
                                    }
                                }
                            }
                        }

                        for (int i = 0; i < PlaneCount; ++i)
                        {
                            var plane = FlatPlanes[i];
                            var Distance = plane.GetDistanceToPoint(ptRW.Position_Current);
                            if (Distance < 0.0f)
                            {
                                CompensateContact(index, -plane.normal * Distance, plane.normal);
                                ptRW.Position_Current -= plane.normal * Distance;
                                ptRW.Friction = 0.3f;
                            }
                        }
                    }
                    if (!IsPaused)
                    {
                        var work = Work[index];
                        if (ptR.Weight <= 0) work.Start = ptRW.Position_Current;
                        work.Free = ptRW.Position_Current;
                        work.Stretch.Prepare(ptR.ParentLength, (ReachScale - 1f) * States[index].ChainWeight, StepTime);
                        Work[index] = work;
                    }
                    PointsRW[index] = ptRW;
                }
            }

            /// <summary>ポイントをつかんでいる自キャラの手と同じ手のコライダーか。該当する組み合わせは衝突させない。</summary>
            bool Excluded(int point, int collider)
            {
                int slot = Work[point].Slot;
                return slot >= 0 && (GrabPins[slot].SelfHand & CollidersR[collider].SelfHand) != 0;
            }

            /// <summary>接触で動かす重みを返す。衝突させない組み合わせは 0 とする。</summary>
            float ContactWeight(int point, int collider)
            {
                if (Excluded(point, collider)) return 0f;
                // 完全固定のピンは、距離拘束では動かない（重み 0）が、体との接触では動かす。
                return PointsR[point].Weight;
            }

            /// <summary>位置がコライダーに食い込んでいれば表面へ射影する。反転コライダーでは内側へ戻す。</summary>
            /// <param name="i">ポイント番号。</param>
            /// <param name="c">コライダー番号。</param>
            /// <param name="position">射影する位置。</param>
            /// <param name="previous">中心軸上にあって方向が定まらない場合に使う、直前の法線。</param>
            /// <param name="normal">接触法線。</param>
            /// <returns>位置を補正した場合は true。</returns>
            bool ProjectContact(int i, int c, ref Vector3 position, Vector3 previous, out Vector3 normal)
            {
                normal = Vector3.zero;
                var pose = CollidersRW[c];
                if (pose.Enabled == 0) return false;
                var col = CollidersR[c];
                var point = PointsR[i];
                if (col.IsInverseCollider)
                {
                    if (point.AppyInvertCollision == 0) return false;
                    var before = position;
                    bool hit = col.Height > EPSILON ? Collision.PushInFromCapsule(ref col, ref pose, ref position)
                        : Collision.PushInFromSphere(ref col, ref pose, ref position);
                    normal = (position - before).normalized;
                    return hit;
                }
                if (!PointInAABB(position, pose.WorldBoundsMin, pose.WorldBoundsMax)) return false;
                Vector3 axis = pose.Direction_Current;
                float t = axis.sqrMagnitude > 1e-12f
                    ? Mathf.Clamp01(Vector3.Dot(position - pose.Position_Current, axis) / axis.sqrMagnitude) : 0f;
                var center = pose.Position_Current + axis * t;
                float radius = pose.Radius * Mathf.Lerp(1f, col.RadiusTailScale, t) + point.PointRadius;
                var offset = position - center;
                if (offset.sqrMagnitude >= radius * radius || radius <= 0) return false;
                var rest = PointsRW[i].Position_CurrentTransform - center;
                if (offset.sqrMagnitude <= 1e-12f && axis.sqrMagnitude > 1e-12f)
                {
                    var n = axis.normalized;
                    previous -= n * Vector3.Dot(previous, n);
                    rest -= n * Vector3.Dot(rest, n);
                    if (rest.sqrMagnitude < 1e-12f)
                        rest = Vector3.Cross(n, Mathf.Abs(n.x) < .9f ? Vector3.right : Vector3.forward);
                }
                normal = SafeUnit(offset, previous, rest);
                position = center + normal * radius;
                return true;
            }

            /// <summary>最大 3 頂点へ分配する接触補正の倍率を求める。解消しきれない食い込みは残差へ記録する。</summary>
            /// <param name="penetration">食い込み量。</param>
            /// <param name="wa">頂点 A の可動重み。</param>
            /// <param name="ba">頂点 A の重心座標。</param>
            /// <param name="wb">頂点 B の可動重み。</param>
            /// <param name="bb">頂点 B の重心座標。</param>
            /// <param name="wc">頂点 C の可動重み。</param>
            /// <param name="bc">頂点 C の重心座標。</param>
            float ContactScale(float penetration, float wa, float ba, float wb, float bb, float wc = 0f, float bc = 0f)
            {
                float freeDenom = wa * ba * ba + wb * bb * bb + wc * bc * bc;
                float fixedDenom = (1f - wa) * ba * ba + (1f - wb) * bb * bb + (1f - wc) * bc * bc;
                float maxFreeBary = Mathf.Max(wa * ba, Mathf.Max(wb * bb, wc * bc));
                float scale = Xpbd.ComputeContactScale(penetration, freeDenom, fixedDenom, maxFreeBary, out float remaining);
                if (remaining > 0f)
                {
                    var residual = Residuals[0];
                    residual.Contact = Mathf.Max(residual.Contact, remaining);
                    Residuals[0] = residual;
                }
                return scale;
            }

            /// <summary>ポイントを接触方向へ押し出し、補正量を記録する。完全固定のピンでは、目標も押し出し後の位置へ更新する。</summary>
            void Push(int i, ref PointRW point, Vector3 dir, float amount)
            {
                if (!(amount > 0f) || float.IsInfinity(amount)) return;
                var before = point.Position_Current;
                point.Position_Current += dir * amount;
                CompensateContact(i, point.Position_Current - before, dir);
                if (States[i].PinWeight >= 1f)
                {
                    int slot = Work[i].Slot;
                    var pin = Pins[slot];
                    pin.Target = point.Position_Current;
                    if (Trace) TraceContact(slot, pin.Target);
                    pin.Clamped = 1;
                    Pins[slot] = pin;
                }
            }

            /// <summary>面衝突用の全三角形と、反転コライダーを除く有効なコライダーとの接触を解く。</summary>
            void JobSurfaceCollision()
            {
                if (UseCompactColliders)
                {
                    int surfEnd = ColliderCount + _edgeSurfaceColliderCount;
                    for (int index = 0; index < SurfaceCount; index += 6)
                    {
                        for (int k = ColliderCount; k < surfEnd; ++k)
                        {
                            int i = ActiveColliders[k];
                            var colR = CollidersR[i];
                            var colRW = CollidersRW[i];
                            ApplySurfaceCollider(index, i, ref colR, ref colRW);
                        }
                    }
                }
                else
                {
                    for (int index = 0; index < SurfaceCount; index += 6)
                    {
                        for (int i = 0; i < ColliderCount; i++)
                        {
                            var colR = CollidersR[i];
                            var colRW = CollidersRW[i];

                            if (colRW.Enabled == 0 || colR.IsInverseCollider)
                                continue;

                            ApplySurfaceCollider(index, i, ref colR, ref colRW);
                        }
                    }
                }
            }

            /// <summary>1 つの四角形（三角形 2 つ）とコライダー 1 つの接触を解き、押し出し量を重心座標に応じて 3 頂点へ分配する。</summary>
            /// <param name="index">四角形の先頭の要素番号。</param>
            /// <param name="i">コライダー番号。</param>
            /// <param name="colR">コライダーのパラメータ。</param>
            /// <param name="colRW">コライダーの姿勢。</param>
            void ApplySurfaceCollider(int index, int i, ref ColliderR colR, ref ColliderRW colRW)
            {
                bool isCapsule = colR.Height > EPSILON;
                Vector3 capHead = colRW.Position_Current;
                Vector3 capDir = colRW.Direction_Current;
                float capLenSqr = capDir.sqrMagnitude;

                for (int j = 0; j < 6; j += 3)
                {
                    var indexA = SurfaceConstraints[index + j + 0];
                    var indexB = SurfaceConstraints[index + j + 1];
                    var indexC = SurfaceConstraints[index + j + 2];

                    var RWPtA = PointsRW[indexA];
                    var RWPtB = PointsRW[indexB];
                    var RWPtC = PointsRW[indexC];

                    Vector3 triMin = Vector3.Min(RWPtA.Position_Current, Vector3.Min(RWPtB.Position_Current, RWPtC.Position_Current));
                    Vector3 triMax = Vector3.Max(RWPtA.Position_Current, Vector3.Max(RWPtB.Position_Current, RWPtC.Position_Current));
                    if (!OverlapsAABB(triMin, triMax, colRW.WorldBoundsMin, colRW.WorldBoundsMax))
                        continue;

                    Vector3 a = RWPtA.Position_Current;
                    Vector3 b = RWPtB.Position_Current;
                    Vector3 c = RWPtC.Position_Current;
                    float triRadius = (PointsR[indexA].PointRadius + PointsR[indexB].PointRadius + PointsR[indexC].PointRadius) / 3.0f;

                    Vector3 pointOnCollider = capHead;
                    Vector3 pointOnTri;
                    Vector3 bary;
                    float effRadius = colRW.Radius + triRadius;

                    if (isCapsule && capLenSqr > 1e-8f)
                    {
                        Vector3 triCenter = CenterOfTheTriangle(a, b, c);
                        float capT = Mathf.Clamp01(Vector3.Dot(triCenter - capHead, capDir) / capLenSqr);
                        pointOnCollider = capHead + capDir * capT;
                        pointOnTri = ClosestPointOnTriangle(pointOnCollider, a, b, c, out bary);
                        capT = Mathf.Clamp01(Vector3.Dot(pointOnTri - capHead, capDir) / capLenSqr);
                        pointOnCollider = capHead + capDir * capT;
                        pointOnTri = ClosestPointOnTriangle(pointOnCollider, a, b, c, out bary);
                        effRadius = colRW.Radius * Mathf.Lerp(1.0f, colR.RadiusTailScale, capT) + triRadius;
                    }
                    else
                    {
                        pointOnTri = ClosestPointOnTriangle(pointOnCollider, a, b, c, out bary);
                    }

                    Vector3 push = pointOnTri - pointOnCollider;
                    float dist = push.magnitude;
                    if (dist >= effRadius) continue;
                    if (Trace) ++_traceFaceContacts;

                    Vector3 dir;
                    if (dist > 1e-6f)
                    {
                        dir = push / dist;
                    }
                    else
                    {
                        dir = Vector3.Cross(b - a, c - a);
                        float nMag = dir.magnitude;
                        dir = nMag > 1e-6f ? (dir / nMag) : Vector3.up;
                    }

                    if (isCapsule && colR.ForceType != SPCRJointDynamicsCollider.ColliderForce.Off && capLenSqr > 1e-8f && dist < effRadius * 0.35f)
                    {
                        Vector3 axisDir = capDir / Mathf.Sqrt(capLenSqr);
                        dir = (colR.ForceType == SPCRJointDynamicsCollider.ColliderForce.Push) ? -axisDir : axisDir;
                    }

                    float pen = effRadius - dist;
                    float wa = ContactWeight(indexA, i), wb = ContactWeight(indexB, i), wc = ContactWeight(indexC, i);
                    float scale = ContactScale(pen, wa, bary.x, wb, bary.y, wc, bary.z);
                    Push(indexA, ref RWPtA, dir, scale * wa * bary.x);
                    Push(indexB, ref RWPtB, dir, scale * wb * bary.y);
                    Push(indexC, ref RWPtC, dir, scale * wc * bary.z);
                    PointsRW[indexA] = RWPtA;
                    PointsRW[indexB] = RWPtB;
                    PointsRW[indexC] = RWPtC;
                }
            }

            /// <summary>全可動ポイントとコライダーの接触を解く。自キャラの手を先に処理し、体への射影を最後に行う。</summary>
            /// <param name="final">最終接触か。true なら、スカート全体の境界による絞り込みを行わない。</param>
            void JobPointColliderUpdate(bool final)
            {
                for (int i = 0; i < PointCount; ++i)
                {
                    if (PointsR[i].Weight <= 0) continue;
                    var point = PointsRW[i];
                    if (UseCompactColliders)
                    {
                        for (int k = 0; k < _pointColliderCount; ++k)
                        {
                            int c = ActiveColliders[k];
                            if (Excluded(i, c) || (!final && CollidersRW[c].ActiveBroadphase == 0)) continue;
                            ApplyPointColliderContact(i, c, ref point);
                        }
                    }
                    else
                    {
                        // 手を先に判定し、最後の射影を体に対して行う。
                        for (int pass = 0; pass < 2; ++pass)
                        for (int c = 0; c < ColliderCount; ++c)
                        {
                            if ((CollidersR[c].SelfHand == 0) != (pass == 1) || Excluded(i, c) ||
                                (!final && CollidersRW[c].ActiveBroadphase == 0)) continue;
                            ApplyPointColliderContact(i, c, ref point);
                        }
                    }
                    PointsRW[i] = point;
                }
            }

            /// <summary>ポイント 1 つとコライダー 1 つの接触を適用し、摩擦を更新する。完全固定のピンでは、目標と接触法線も更新する。</summary>
            void ApplyPointColliderContact(int i, int c, ref PointRW point)
            {
                var before = point.Position_Current;
                if (!ProjectContact(i, c, ref point.Position_Current, Work[i].Normal0, out Vector3 normal)) return;
                if (Trace) ++_tracePointContacts;
                CompensateContact(i, point.Position_Current - before, normal);
                if (States[i].PinWeight >= 1f)
                {
                    int slot = Work[i].Slot;
                    var pin = Pins[slot];
                    pin.Target = point.Position_Current;
                    if (Trace) TraceContact(slot, pin.Target);
                    pin.Clamped = 1;
                    pin.Normal = normal;
                    pin.NormalCollider = c + 1;
                    Pins[slot] = pin;
                }
                point.Friction = Mathf.Max(point.Friction, CollidersR[c].Friction * 0.25f);
            }


            /// <summary>
            /// 全距離拘束を XPBD で 1 回ずつ解き、衝突が有効な辺ではコライダーとの接触も解く。
            /// 横方向の余長と縦方向の割当長は、伸びてもよい範囲として扱う。
            /// </summary>
            /// <param name="reverseOrder">縦方向以外の拘束を逆順に解くか。縦方向の拘束は常に親側から解く。</param>
            void JobConstraintUpdate(bool reverseOrder)
            {
                for (int iter = 0; iter < ConstraintCount; ++iter)
                {
                    int index = reverseOrder && iter < NonVerticalCount ? NonVerticalCount - 1 - iter : iter;
                    var constraint = Constraints[index];

                    var ptRA = PointsR[constraint.IndexA];
                    var ptRB = PointsR[constraint.IndexB];

                    int a = constraint.IndexA, b = constraint.IndexB;
                    float wa = ptRA.Weight * (1f - States[a].PinWeight);
                    float wb = ptRB.Weight * (1f - States[b].PinWeight);
                    var RWptA = PointsRW[constraint.IndexA];
                    var RWptB = PointsRW[constraint.IndexB];

                    var Direction = RWptB.Position_Current - RWptA.Position_Current;

                    float Distance = Direction.magnitude;
                    float lo = constraint.Length, hi = lo;
                    float tension, compression;
                    switch (constraint.Type)
                    {
                        case SPCRJointDynamicsController.ConstraintType.Structural_Horizontal:
                            tension = ptRA.HorizontalTension;
                            compression = ptRA.HorizontalCompression;
                            hi += .5f * (ptRA.HorizontalSlack + ptRB.HorizontalSlack);
                            break;
                        case SPCRJointDynamicsController.ConstraintType.Structural_Vertical:
                            tension = compression = ptRA.VerticalStiffness;
                            hi = Mathf.Max(lo, Work[b].Stretch.Allocation);
                            break;
                        case SPCRJointDynamicsController.ConstraintType.Shear:
                            tension = compression = ptRA.ShearStiffness;
                            break;
                        case SPCRJointDynamicsController.ConstraintType.Bending_Vertical:
                            tension = compression = ptRA.BendingVertical;
                            int mid = ptRB.Parent;
                            if (mid >= 0 && PointsR[mid].Parent == a)
                                lo = hi = Xpbd.ReachInterval.CorrectBending(lo,
                                    PointsR[mid].ParentLength + ptRB.ParentLength,
                                    Work[mid].Stretch.Allocation + Work[b].Stretch.Allocation);
                            break;
                        default:
                            tension = compression = ptRA.BendingHorizontal;
                            break;
                    }

                    float lambda = ConstraintLambdas[index];
                    if (Xpbd.SolveDistanceConstraint(Distance, lo, hi, tension, compression, wa, wb,
                        StepTime, hi > lo, ref lambda, out float da, out float db))
                    {
                        var unit = Direction / Distance;
                        RWptA.Position_Current -= unit * da;
                        RWptB.Position_Current += unit * db;
                    }
                    // 両端が重なっている場合は信頼できる勾配が無いため距離補正を行わないが、接触判定は続ける。
                    ConstraintLambdas[index] = lambda;
                    if (constraint.IsCollision != 0)
                    {
                        Vector3 segMin = Vector3.Min(RWptA.Position_Current, RWptB.Position_Current);
                        Vector3 segMax = Vector3.Max(RWptA.Position_Current, RWptB.Position_Current);

                        float edgeRadius = 0.5f * (ptRA.PointRadius + ptRB.PointRadius);
                        if (UseCompactColliders)
                        {
                            int edgeEnd = ColliderCount + _edgeSurfaceColliderCount;
                            for (int k = ColliderCount; k < edgeEnd; ++k)
                            {
                                int i = ActiveColliders[k];
                                var colRW = CollidersRW[i];
                                if (colRW.ActiveBroadphase == 0)
                                    continue;
                                if (!OverlapsAABB(segMin, segMax, colRW.WorldBoundsMin, colRW.WorldBoundsMax))
                                    continue;
                                var colR = CollidersR[i];
                                ApplyEdgeColliderContact(a, b, ref RWptA, ref RWptB, i, ref colR, ref colRW, edgeRadius);
                            }
                        }
                        else
                        {
                            for (int i = 0; i < ColliderCount; ++i)
                            {
                                var colRW = CollidersRW[i];
                                if (colRW.Enabled == 0 || colRW.ActiveBroadphase == 0)
                                    continue;
                                var colR = CollidersR[i];
                                if (colR.IsInverseCollider)
                                    continue;
                                if (!OverlapsAABB(segMin, segMax, colRW.WorldBoundsMin, colRW.WorldBoundsMax))
                                    continue;
                                ApplyEdgeColliderContact(a, b, ref RWptA, ref RWptB, i, ref colR, ref colRW, edgeRadius);
                            }
                        }
                    }

                    PointsRW[constraint.IndexA] = RWptA;
                    PointsRW[constraint.IndexB] = RWptB;
                }
            }

            /// <summary>辺とコライダー 1 つの接触を解き、押し出し量を最近接点の位置に応じて両端へ分配する。</summary>
            void ApplyEdgeColliderContact(int a, int b, ref PointRW RWptA, ref PointRW RWptB, int i, ref ColliderR colR, ref ColliderRW colRW, float edgeRadius)
            {
                float Radius;
                Vector3 pointOnLine, pointOnCollider;
                float segT;
                if (Collision.CollisionDetection(ref colR, ref colRW, RWptA.Position_Current, RWptB.Position_Current, out pointOnLine, out pointOnCollider, out Radius, out segT, edgeRadius))
                {
                    var Pushout = pointOnLine - pointOnCollider;
                    var PushoutDistance = Pushout.magnitude;
                    Vector3 pushDir;
                    if (PushoutDistance > 1e-6f)
                    {
                        pushDir = Pushout / PushoutDistance;
                    }
                    else
                    {
                        Vector3 prevMid = (RWptA.Position_Previous + RWptB.Position_Previous) * 0.5f - pointOnCollider;
                        float prevMag = prevMid.magnitude;
                        pushDir = prevMag > 1e-6f ? (prevMid / prevMag) : Vector3.up;
                        PushoutDistance = 0.0f;
                    }

                    float pen = Mathf.Max(Radius - PushoutDistance, 0.0f);
                    if (pen > 0.0f)
                    {
                        if (Trace) ++_traceEdgeContacts;
                        float bA = 1.0f - segT;
                        float bB = segT;
                        float ma = ContactWeight(a, i), mb = ContactWeight(b, i);
                        float scale = ContactScale(pen, ma, bA, mb, bB);
                        Push(a, ref RWptA, pushDir, scale * ma * bA);
                        Push(b, ref RWptB, pushDir, scale * mb * bB);
                        float friction = colR.Friction * Mathf.Clamp01(Vector3.Dot(Vector3.up, pushDir));
                        if (ma > 0) RWptA.Friction = Mathf.Max(friction, RWptA.Friction);
                        if (mb > 0) RWptB.Friction = Mathf.Max(friction, RWptB.Friction);
                    }
                }
            }

            /// <summary>
            /// 最終拘束後、元アニメ姿勢 (Position_CurrentTransform) からの逸脱を
            /// MovableLimitRadius 以内に収める。ゼロ GO 方式のためターゲット Transform を参照しない。
            /// </summary>
            void ApplyMovableLimitClamp()
            {
                for (int index = 0; index < PointCount; ++index)
                {
                    var ptR = PointsR[index];
                    if (ptR.Weight <= 0 || ptR.MovableLimitRadius < 0f) continue;

                    var ptRW = PointsRW[index];
                    var Reference = ptRW.Position_CurrentTransform;
                    var Move = ptRW.Position_Current - Reference;
                    var MoveLength = Move.magnitude;
                    if (MoveLength > ptR.MovableLimitRadius)
                    {
                        var candidate = Reference + Move / MoveLength * ptR.MovableLimitRadius;
                        bool blocked = false;
                        for (int c = 0; c < ColliderCount; ++c)
                        {
                            if (Excluded(index, c)) continue;
                            if (!ProjectContact(index, c, ref candidate, Vector3.zero, out _)) continue;
                            blocked = true;
                            break;
                        }
                        if (blocked)
                        {
                            var residual = Residuals[0];
                            residual.Limit = Mathf.Max(residual.Limit, MoveLength - ptR.MovableLimitRadius);
                            Residuals[0] = residual;
                        }
                        else
                        {
                            CompensateLimit(index, candidate - ptRW.Position_Current);
                            SetPosition(index, candidate);
                        }
                    }
                }
            }

            /// <summary>
            /// 非有限の位置を元のアニメーション位置へ戻し、ブレンド率を反映したボーンへの適用位置を求める。
            /// 擬似波が有効なら、末端のポイントに揺れを加える。
            /// </summary>
            void JobPointUpdatePass2(float StepDelta, float FakeWaveFreq)
            {
                for (int index = 0; index < PointCount; ++index)
                {
                    var ptR = PointsR[index];
                    var ptRW = PointsRW[index];
                    var CurrentTransformPosition = Vector3.Lerp(ptRW.Position_PreviousTransform, ptRW.Position_CurrentTransform, StepDelta);
                    if (!IsFinite(ptRW.Position_Current) || !IsFinite(ptRW.Position_Previous))
                    {
                        if (NanResetCounter.IsCreated) NanResetCounter[0] = NanResetCounter[0] + 1;
                        ptRW.Position_Current = CurrentTransformPosition;
                        ptRW.Position_Previous = CurrentTransformPosition;
                        ptRW.Friction = 0.0f;
                    }
                    else if (float.IsNaN(ptRW.Friction) || float.IsInfinity(ptRW.Friction))
                    {
                        ptRW.Friction = 0.0f;
                    }
                    ptRW.Position_ToTransform = Vector3.Lerp(
                        ptRW.Position_Current, CurrentTransformPosition,
                        Mathf.SmoothStep(0.0f, 1.0f, Mathf.Max(ptR.ForceFadeRatio, BlendRatio)));

                    if (IsFakeWave)
                    {
                        if (ptR.Child == -1)
                        {
                            var A = PointsRW[ptR.Parent].Position_ToTransform;
                            var B = ptRW.Position_ToTransform;
                            Matrix4x4 mAxis = Matrix4x4.LookAt(A, B, Vector3.up);
                            ptRW.FakeWindDirection = Vector3.Lerp(
                                ptRW.FakeWindDirection,
                                new Vector3(mAxis.m01, mAxis.m11, mAxis.m21), 0.5f);

                            FakeWaveFreq += ptR.FakeWaveFreq;
                            var Power = Mathf.Sin(FakeWaveFreq) * FakeWavePower * ptR.FakeWavePower;
                            ptRW.Position_ToTransform += ptRW.FakeWindDirection * Power;
                        }
                    }

                    PointsRW[index] = ptRW;
                    PointsP2T[index] = ptRW.Position_ToTransform;
                }
            }

            /// <summary>中心・回転・長さから、カプセルの始点と、始点から終点へのベクトルを求める。</summary>
            void ComputeCapsule(Vector3 SrcPos, Quaternion SrcRot, float SrcHeight, out Vector3 Head, out Vector3 Direction)
            {
                var dir = SrcRot * (Vector3.up * SrcHeight);
                var head = SrcPos - (dir * 0.5f);

                Head = head;
                Direction = dir;
            }

            /// <summary>ルートを中心とする回転と平行移動を位置へ適用する。</summary>
            private Vector3 ApplySystemTransform(Vector3 Point, Vector3 Pivot, Vector3 RootSlideOffset, Quaternion RootRotationOffset)
            {
                return RootRotationOffset * (Point - Pivot) + Pivot + RootSlideOffset;
            }

            /// <summary>
            /// 三角形とコライダーの交差を、三角形の面へのレイキャストで判定する。
            /// 押し出し方向の強制が有効なカプセルでは、軸方向のレイでも判定する。
            /// </summary>
            /// <param name="RWPtA">三角形の頂点 A。</param>
            /// <param name="RWPtB">三角形の頂点 B。</param>
            /// <param name="RWPtC">三角形の頂点 C。</param>
            /// <param name="colliderPosition">コライダーの基準位置。カプセルでは始点。</param>
            /// <param name="ColR">コライダーのパラメータ。</param>
            /// <param name="ColRW">コライダーの姿勢。</param>
            /// <param name="intersectionPoint">三角形上の交点。</param>
            /// <param name="pointOnCollider">コライダーの軸上の点。</param>
            /// <param name="radius">その点での半径。</param>
            /// <param name="pushOut">押し出しベクトル。</param>
            /// <param name="extraRadius">半径へ加える余白。</param>
            /// <returns>交点が半径内にある場合は true。</returns>
            bool CheckCollision(ref PointRW RWPtA, ref PointRW RWPtB, ref PointRW RWPtC, Vector3 colliderPosition, ref ColliderR ColR, ref ColliderRW ColRW, out Vector3 intersectionPoint, out Vector3 pointOnCollider, out float radius, out Vector3 pushOut, float extraRadius = 0.0f)
            {
                Ray ray;
                float enter;

                pointOnCollider = colliderPosition;
                radius = ColRW.Radius + extraRadius;

                bool isCapsuleCollider = ColR.Height > EPSILON;

                Vector3 triangleCenter = CenterOfTheTriangle(RWPtA.Position_Current, RWPtB.Position_Current, RWPtC.Position_Current);
                Vector3 colliderDirection = (colliderPosition - triangleCenter).normalized;

                Vector3 planeNormal = Vector3.Cross(RWPtB.Position_Current - RWPtA.Position_Current, RWPtC.Position_Current - RWPtA.Position_Current).normalized;
                float planeDistanceFromOrigin = -Vector3.Dot(planeNormal, RWPtA.Position_Current);
                planeNormal *= -1;

                float dot = Vector3.Dot(colliderDirection, planeNormal);

                if (isCapsuleCollider)
                {
                    Vector3 capDir = ColRW.Direction_Current;
                    float capLenSqr = capDir.sqrMagnitude;
                    float capT = capLenSqr > 1e-8f ? Mathf.Clamp01(Vector3.Dot(triangleCenter - colliderPosition, capDir) / capLenSqr) : 0.0f;
                    pointOnCollider = colliderPosition + capDir * capT;
                    radius = ColRW.Radius * Mathf.Lerp(1.0f, ColR.RadiusTailScale, capT) + extraRadius;

                    colliderDirection = (pointOnCollider - triangleCenter).normalized;
                    dot = Vector3.Dot(colliderDirection, planeNormal);
                    colliderDirection = planeNormal * dot * -1.0f;
                    Vector3 tempPointOnCollider = colliderPosition;

                    ray = new Ray(pointOnCollider, colliderDirection.normalized);
                    if (Raycast(planeNormal * -1, planeDistanceFromOrigin, ray, out enter))
                    {
                        intersectionPoint = ray.GetPoint(enter);
                        if (TriangleContainsPoint(RWPtA.Position_Current, RWPtB.Position_Current, RWPtC.Position_Current, intersectionPoint))
                        {
                            pushOut = intersectionPoint - pointOnCollider;
                            Vector3 towardsCollider = pointOnCollider - intersectionPoint;
                            return towardsCollider.sqrMagnitude <= radius * radius;
                        }
                    }
                    else
                    {
                        if (ColR.ForceType != SPCRJointDynamicsCollider.ColliderForce.Off)
                        {
                            // 面をコライダーの外へ強制的に押し出す
                            pointOnCollider = tempPointOnCollider;
                            Vector3 endVec = colliderPosition + ((ColRW.Direction_Current * 0.5f) * 2.0f);
                            Vector3 colDirVec = ColRW.Direction_Current;

                            if (ColR.ForceType == SPCRJointDynamicsCollider.ColliderForce.Pull)
                            {
                                Vector3 temp = pointOnCollider;
                                pointOnCollider = endVec;
                                endVec = temp;
                                colDirVec *= -1;
                            }

                            ray = new Ray(pointOnCollider, colDirVec);
                            if (Raycast(planeNormal * -1, planeDistanceFromOrigin, ray, out enter))
                            {
                                intersectionPoint = ray.GetPoint(enter);
                                if (TriangleContainsPoint(RWPtA.Position_Current, RWPtB.Position_Current, RWPtC.Position_Current, intersectionPoint))
                                {
                                    Vector3 intersecToEnd = endVec - intersectionPoint;
                                    Vector3 colliderToEndVec = endVec - pointOnCollider;
                                    Vector3 colldierToIntersectVec = intersectionPoint - pointOnCollider;

                                    float pointDot = Vector3.Dot(intersecToEnd, colldierToIntersectVec);
                                    float lineDot = Vector3.Dot(colliderToEndVec, colliderToEndVec);

                                    if (!(pointDot >= 0 && pointDot <= lineDot))
                                    {
                                        pushOut = Vector3.zero;
                                        return false;
                                    }

                                    float dotvalue = Vector3.Dot(colliderToEndVec, colldierToIntersectVec);
                                    float startToEndMag = Vector3.Dot(colliderToEndVec, colliderToEndVec);

                                    endVec = (pointOnCollider + colliderToEndVec.normalized * -radius);
                                    pushOut = intersectionPoint - endVec;

                                    pointOnCollider += colliderToEndVec * (dotvalue / startToEndMag);
                                    Vector3 towardsCollider = pointOnCollider - intersectionPoint;
                                    return towardsCollider.sqrMagnitude <= radius * radius;
                                }
                            }
                        }
                    }
                }
                else
                {
                    // 球コライダーの場合
                    colliderDirection = planeNormal * dot * -1;
                    ray = new Ray(pointOnCollider, colliderDirection.normalized);

                    if (Raycast(planeNormal * -1, planeDistanceFromOrigin, ray, out enter))
                    {
                        intersectionPoint = ray.GetPoint(enter);
                        if (TriangleContainsPoint(RWPtA.Position_Current, RWPtB.Position_Current, RWPtC.Position_Current, intersectionPoint))
                        {
                            pushOut = intersectionPoint - pointOnCollider;
                            Vector3 towardsCollider = pointOnCollider - intersectionPoint;
                            return towardsCollider.sqrMagnitude <= radius * radius;
                        }
                    }
                }
                intersectionPoint = Vector3.zero;
                pushOut = Vector3.zero;
                return false;
            }

            /// <summary>レイと平面の交差を判定する。ほぼ平行な場合と、交点が始点以前にある場合は false を返す。</summary>
            bool Raycast(Vector3 normal, float planeDistance, Ray ray, out float enter)
            {
                float vdot = Vector3.Dot(ray.direction, normal);
                float ndot = -Vector3.Dot(ray.origin, normal) - planeDistance;

                if (Mathf.Abs(vdot) <= EPSILON)
                {
                    enter = 0.0f;
                    return false;
                }

                enter = ndot / vdot;
                return enter > 0.0f;
            }

            /// <summary>三角形の重心を返す。</summary>
            Vector3 CenterOfTheTriangle(Vector3 v1, Vector3 v2, Vector3 v3)
            {
                return (v1 + v2 + v3) * (1.0f / 3.0f);
            }

            /// <summary>三角形上で点に最も近い位置と、その重心座標を求める。</summary>
            Vector3 ClosestPointOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c, out Vector3 bary)
            {
                Vector3 ab = b - a;
                Vector3 ac = c - a;
                Vector3 ap = p - a;

                float d1 = Vector3.Dot(ab, ap);
                float d2 = Vector3.Dot(ac, ap);
                if (d1 <= 0.0f && d2 <= 0.0f) { bary = new Vector3(1f, 0f, 0f); return a; }

                Vector3 bp = p - b;
                float d3 = Vector3.Dot(ab, bp);
                float d4 = Vector3.Dot(ac, bp);
                if (d3 >= 0.0f && d4 <= d3) { bary = new Vector3(0f, 1f, 0f); return b; }

                float vc = d1 * d4 - d3 * d2;
                if (vc <= 0.0f && d1 >= 0.0f && d3 <= 0.0f)
                {
                    float v = d1 / (d1 - d3);
                    bary = new Vector3(1f - v, v, 0f);
                    return a + v * ab;
                }

                Vector3 cp = p - c;
                float d5 = Vector3.Dot(ab, cp);
                float d6 = Vector3.Dot(ac, cp);
                if (d6 >= 0.0f && d5 <= d6) { bary = new Vector3(0f, 0f, 1f); return c; }

                float vb = d5 * d2 - d1 * d6;
                if (vb <= 0.0f && d2 >= 0.0f && d6 <= 0.0f)
                {
                    float w = d2 / (d2 - d6);
                    bary = new Vector3(1f - w, 0f, w);
                    return a + w * ac;
                }

                float va = d3 * d6 - d5 * d4;
                if (va <= 0.0f && (d4 - d3) >= 0.0f && (d5 - d6) >= 0.0f)
                {
                    float w = (d4 - d3) / ((d4 - d3) + (d5 - d6));
                    bary = new Vector3(0f, 1f - w, w);
                    return b + w * (c - b);
                }

                float denom = 1.0f / (va + vb + vc);
                float v2 = vb * denom;
                float w2 = vc * denom;
                bary = new Vector3(1.0f - v2 - w2, v2, w2);
                return a + ab * v2 + ac * w2;
            }

            /// <summary>三角形と同じ平面上の点が、三角形の内側にあるか。</summary>
            bool TriangleContainsPoint(Vector3 a, Vector3 b, Vector3 c, Vector3 p)
            {
                a -= p;
                b -= p;
                c -= p;

                Vector3 u = Vector3.Cross(a, b);
                Vector3 v = Vector3.Cross(b, c);
                Vector3 w = Vector3.Cross(c, a);

                if (Vector3.Dot(u, v) < 0)
                    return false;
                if (Vector3.Dot(v, w) < 0)
                    return false;
                return true;
            }
        }

        /// <summary>シミュレーションの完了を待って結果をボーンへ適用し、一時停止中でなければ Grab の結果を公開する。</summary>
        /// <param name="BlendRatio">アニメーションへのブレンド率。</param>
        public void PostSimulation(float BlendRatio)
        {
            if (!_bInitialized) return;
            {
                var Job = new JobApplySimlationResult();
                Job.PointsR = _owned.PointsR;
                Job.PointsRW = _owned.PointsRW;
                Job.PointsP2T = _owned.PointsP2T;
                Job.BlendRatio = BlendRatio;
                long waitStart = _tracing ? Timestamp() : 0;
                WaitJob();
                long boneStart = _tracing ? Timestamp() : 0;
                JobSchedule(_PointTransforms, Job);
                if (_tracing)
                {
                    _record.WaitTicks = boneStart - waitStart;
                    _record.BoneTicks = Timestamp() - boneStart;
                }
                if (_lastSimulationActive) Publish();
                if (_tracing) CompleteTrace();
            }
        }

        /// <summary>シミュレーションの完了を待ち、非有限値からの復帰回数を集計する。</summary>
        public void WaitSimulation()
        {
            WaitJob();
            if (_owned.NanResetCounter.IsCreated)
            {
                _nanResets.Observe(_owned.NanResetCounter[0]);
            }
        }

        /// <summary>元のアニメーション位置を Gizmo で描く。</summary>
        public void DrawGizmos_LateUpdatePoints()
        {
            if (_owned.PointsRW.IsCreated)
            {
                Gizmos.color = Color.cyan;
                for (int i = 0; i < _owned.PointCount; ++i)
                {
                    Gizmos.DrawSphere(_owned.PointsRW[i].Position_CurrentTransform, 0.005f);
                }
            }
        }

        /// <summary>ポイントを Gizmo で描く。</summary>
        /// <param name="Draw3DGizmo">true ならボーンの位置と姿勢軸、false なら物理計算上の位置を描く。</param>
        public void DrawGizmos_Points(bool Draw3DGizmo)
        {
            if (Draw3DGizmo)
            {
                if (_PointTransforms != null)
                {
                    for (int i = 0; i < _PointTransforms.Length; ++i)
                    {
                        Gizmos.color = Color.white;
                        Gizmos.DrawSphere(_PointTransforms[i].position, 0.05f);
                        Gizmos.color = Color.blue;
                        DrawArrow(_PointTransforms[i].position, _PointTransforms[i].forward * 0.4f);
                        Gizmos.color = Color.green;
                        DrawArrow(_PointTransforms[i].position, _PointTransforms[i].up * 0.4f);
                        Gizmos.color = Color.red;
                        DrawArrow(_PointTransforms[i].position, _PointTransforms[i].right * 0.4f);
                    }
                }
            }
            else
            {
                if (_owned.PointsRW.IsCreated)
                {
                    Gizmos.color = Color.blue;
                    for (int i = 0; i < _owned.PointCount; ++i)
                    {
                        Gizmos.DrawSphere(_owned.PointsRW[i].Position_Current, 0.005f);
                    }
                }
            }

            Gizmos.matrix = Matrix4x4.identity;
        }

        /// <summary>矢印を Gizmo で描く。</summary>
        void DrawArrow(Vector3 pos, Vector3 direction)
        {
            if (direction == Vector3.zero) return;
            Gizmos.DrawLine(pos, pos + direction);
            float arrowHeight = 0.15f;
            float coneAngle = 20.0f;

            Vector3 up = Quaternion.LookRotation(direction) * Quaternion.Euler(180 + coneAngle, 0, 0) * new Vector3(0, 0, 1);
            Vector3 down = Quaternion.LookRotation(direction) * Quaternion.Euler(180 - coneAngle, 0, 0) * new Vector3(0, 0, 1);
            Vector3 right = Quaternion.LookRotation(direction) * Quaternion.Euler(0, 180 + coneAngle, 0) * new Vector3(0, 0, 1);
            Vector3 left = Quaternion.LookRotation(direction) * Quaternion.Euler(0, 180 - coneAngle, 0) * new Vector3(0, 0, 1);

            Vector3 arrowPos = pos + direction;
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

        /// <summary>2 つのポイントを結ぶ線を Gizmo で描く。</summary>
        public void DrawGizmos_Constraints(int A, int B)
        {
            Gizmos.DrawLine(_PointTransforms[A].position, _PointTransforms[B].position);
        }

        /// <summary>種別を指定して拘束を Gizmo で描く。現在は処理を無効化しており、何も描かない。</summary>
        public void DrawGizmos_Constraint(bool StructuralVertical, bool StructuralHorizontal, bool Shear, bool BendingVertical, bool BendingHorizontal)
        {
            //if (!Application.isPlaying) return;
            //if (_owned.Constraints == null) return;
            //if (_owned.PointsRW == null) return;

            //Gizmos.color = new Color(1.0f, 0.0f, 0.0f);

            //foreach (var constraint in _owned.Constraints)
            //{
            //    for (int i = 0; i < constraint.Length; ++i)
            //    {
            //        var A = _owned.PointsRW[constraint[i].IndexA];
            //        var B = _owned.PointsRW[constraint[i].IndexB];
            //        Gizmos.DrawLine(A.Position, B.Position);
            //    }
            //}
        }

        /// <summary>有効なコライダーの前回から今回への動きと、ローカル境界を Gizmo で描く。</summary>
        public void DrawGizmos_ColliderEx()
        {
            var BoundsColor = new Color(0.4f, 0.4f, 0.4f, 1.0f);
            for (int i = 0; i < ColliderCount; i++)
            {
                if (_owned.CollidersRW[i].Enabled == 0)
                    continue;

                Vector3 CurHead, CurTail, OldHead, OldTail;

                ComputeCapsule_Pos(
                    _owned.CollidersRW[i].Position_CurrentTransform,
                    _owned.CollidersRW[i].Direction_CurrentTransform,
                    _owned.CollidersR[i].Height,
                    out CurHead, out CurTail);
                ComputeCapsule_Pos(
                    _owned.CollidersRW[i].Position_PreviousTransform,
                    _owned.CollidersRW[i].Direction_PreviousTransform,
                    _owned.CollidersR[i].Height,
                    out OldHead, out OldTail);

                Gizmos.color = Color.black;
                Gizmos.DrawLine(CurHead, OldHead);
                Gizmos.DrawLine(CurTail, OldTail);

                Gizmos.color = Color.gray;
                Gizmos.DrawLine(OldHead, OldTail);

                var LocalToWorld = _owned.CollidersRW[i].WorldToLocal.inverse;
                var BoundsMin = _owned.CollidersRW[i].LocalBounds.min;
                var BoundsMax = _owned.CollidersRW[i].LocalBounds.max;

                var BV000 = LocalToWorld.MultiplyPoint(new Vector3(BoundsMin.x, BoundsMin.y, BoundsMin.z));
                var BV100 = LocalToWorld.MultiplyPoint(new Vector3(BoundsMax.x, BoundsMin.y, BoundsMin.z));
                var BV010 = LocalToWorld.MultiplyPoint(new Vector3(BoundsMin.x, BoundsMax.y, BoundsMin.z));
                var BV110 = LocalToWorld.MultiplyPoint(new Vector3(BoundsMax.x, BoundsMax.y, BoundsMin.z));
                var BV001 = LocalToWorld.MultiplyPoint(new Vector3(BoundsMin.x, BoundsMin.y, BoundsMax.z));
                var BV101 = LocalToWorld.MultiplyPoint(new Vector3(BoundsMax.x, BoundsMin.y, BoundsMax.z));
                var BV011 = LocalToWorld.MultiplyPoint(new Vector3(BoundsMin.x, BoundsMax.y, BoundsMax.z));
                var BV111 = LocalToWorld.MultiplyPoint(new Vector3(BoundsMax.x, BoundsMax.y, BoundsMax.z));

                Gizmos.color = BoundsColor;
                // X 方向の辺
                Gizmos.DrawLine(BV000, BV100);
                Gizmos.DrawLine(BV010, BV110);
                Gizmos.DrawLine(BV001, BV101);
                Gizmos.DrawLine(BV011, BV111);
                // Y 方向の辺
                Gizmos.DrawLine(BV000, BV010);
                Gizmos.DrawLine(BV100, BV110);
                Gizmos.DrawLine(BV001, BV011);
                Gizmos.DrawLine(BV101, BV111);
                // Z 方向の辺
                Gizmos.DrawLine(BV000, BV001);
                Gizmos.DrawLine(BV100, BV101);
                Gizmos.DrawLine(BV010, BV011);
                Gizmos.DrawLine(BV110, BV111);
            }
        }

        /// <summary>球・カプセルと、点・線分との衝突計算。</summary>
        class Collision
        {
            /// <summary>球に食い込んだ点を表面の外へ押し出す。中心とほぼ一致する場合は上方向へ押し出す。</summary>
            public static bool PushoutFromSphere(Vector3 Center, float Radius, float pointRadius, ref Vector3 point)
            {
                var direction = point - Center;
                var sqrDirectionLength = direction.sqrMagnitude;
                float minDist = Radius + pointRadius;
                if (sqrDirectionLength > SQR_EPSILON)
                {
                    float dist = Mathf.Sqrt(sqrDirectionLength);
                    if (dist < minDist)
                    {
                        point = Center + direction * (minDist / dist);
                        return true;
                    }
                }
                else if (minDist > 0.0f)
                {
                    point = Center + Vector3.up * minDist;
                    return true;
                }
                return false;
            }

            /// <summary>球コライダーに食い込んだ点を表面の外へ押し出す。</summary>
            public static bool PushoutFromSphere(ref ColliderR colR, ref ColliderRW colRW, ref Vector3 point, ref PointR pointR)
            {
                return PushoutFromSphere(colRW.Position_Current, colRW.Radius, pointR.PointRadius, ref point);
            }

            /// <summary>カプセルに食い込んだ点を表面の外へ押し出す。軸とほぼ一致する場合は、軸に直交する方向へ押し出す。</summary>
            public static bool PushoutFromCapsule(ref ColliderR colR, ref ColliderRW colRW, ref Vector3 point, ref PointR pointR)
            {
                var capsuleVec = colRW.Direction_Current;
                var capsuleVecNormal = capsuleVec.normalized;
                var capsulePos = colRW.Position_Current;
                var targetVec = point - capsulePos;
                var distanceOnVec = Vector3.Dot(capsuleVecNormal, targetVec);
                if (distanceOnVec <= 0.0f)
                {
                    return PushoutFromSphere(capsulePos, colRW.Radius, pointR.PointRadius, ref point);
                }
                else if (distanceOnVec >= colR.Height)
                {
                    return PushoutFromSphere(capsulePos + capsuleVec, colRW.Radius * colR.RadiusTailScale, pointR.PointRadius, ref point);
                }
                else
                {
                    var positionOnVec = capsulePos + (capsuleVecNormal * distanceOnVec);
                    var pushoutVec = point - positionOnVec;
                    var sqrPushoutDistance = pushoutVec.sqrMagnitude;
                    var Radius = colRW.Radius * Mathf.Lerp(1.0f, colR.RadiusTailScale, distanceOnVec / colR.Height);
                    float minDist = Radius + pointR.PointRadius;
                    if (sqrPushoutDistance > SQR_EPSILON)
                    {
                        float dist = Mathf.Sqrt(sqrPushoutDistance);
                        if (dist < minDist)
                        {
                            point = positionOnVec + pushoutVec * (minDist / dist);
                            return true;
                        }
                    }
                    else if (minDist > 0.0f)
                    {
                        Vector3 fallback = Vector3.Cross(capsuleVecNormal, Vector3.right);
                        if (fallback.sqrMagnitude <= SQR_EPSILON) fallback = Vector3.Cross(capsuleVecNormal, Vector3.forward);
                        point = positionOnVec + fallback.normalized * minDist;
                        return true;
                    }
                    return false;
                }
            }

            /// <summary>球コライダーの外に出た点を表面まで引き戻す。</summary>
            public static bool PushInFromSphere(ref ColliderR colR, ref ColliderRW colRW, ref Vector3 point)
            {
                return PushInFromSphere(colRW.Position_Current, colRW.Radius, ref point);
            }

            /// <summary>球の外に出た点を表面まで引き戻す。</summary>
            public static bool PushInFromSphere(Vector3 Center, float Radius, ref Vector3 point)
            {
                var direction = Center - point;
                var sqrDirectionLength = direction.sqrMagnitude;
                var radius = Radius;

                if (sqrDirectionLength > SQR_EPSILON)
                {
                    if (sqrDirectionLength > radius * radius)
                    {
                        var directionLength = Mathf.Sqrt(sqrDirectionLength);
                        point = point + direction.normalized * (directionLength - radius);
                        return true;
                    }
                }
                return false;
            }

            /// <summary>カプセルの外に出た点を表面まで引き戻す。</summary>
            public static bool PushInFromCapsule(ref ColliderR colR, ref ColliderRW colRW, ref Vector3 point)
            {
                var capsuleVec = colRW.Direction_Current;
                var capsuleVecNormal = capsuleVec.normalized;
                var capsulePos = colRW.Position_Current;
                var targetVec = point - capsulePos;
                var distanceOnVec = Vector3.Dot(capsuleVecNormal, targetVec);
                if (distanceOnVec <= EPSILON)
                {
                    return PushInFromSphere(capsulePos, colRW.Radius, ref point);
                }
                else if (distanceOnVec >= colR.Height)
                {
                    return PushInFromSphere(capsulePos + capsuleVec, colRW.Radius * colR.RadiusTailScale, ref point);
                }
                else
                {
                    var positionOnVec = (capsulePos + (capsuleVecNormal * distanceOnVec));

                    var pullInVec = positionOnVec - point;
                    var sqrPullInDistance = pullInVec.sqrMagnitude;
                    if (sqrPullInDistance > SQR_EPSILON)
                    {
                        var Radius = colRW.Radius * Mathf.Lerp(1.0f, colR.RadiusTailScale, distanceOnVec / colR.Height);
                        if (sqrPullInDistance > Radius * Radius)
                        {
                            var pullInDistance = Mathf.Sqrt(sqrPullInDistance);
                            point = point + pullInVec.normalized * (pullInDistance - Radius);
                            return true;
                        }
                    }
                    return false;
                }
            }

            /// <summary>線分と球の衝突を判定する。</summary>
            /// <param name="center">球の中心。</param>
            /// <param name="radius">球の半径。</param>
            /// <param name="point1">線分の始点。</param>
            /// <param name="point2">線分の終点。</param>
            /// <param name="pointOnLine">線分上の最近接点。</param>
            /// <param name="pointOnCollider">球の中心。</param>
            /// <param name="Radius">余白を加えた判定半径。</param>
            /// <param name="segT">線分上の最近接点の位置（0..1）。</param>
            /// <param name="extraRadius">半径へ加える余白。</param>
            public static bool CollisionDetection_Sphere(Vector3 center, float radius, Vector3 point1, Vector3 point2, out Vector3 pointOnLine, out Vector3 pointOnCollider, out float Radius, out float segT, float extraRadius = 0.0f)
            {
                var direction = point2 - point1;
                var directionLength = direction.magnitude;
                Radius = radius + extraRadius;
                pointOnCollider = center;

                if (directionLength <= 1e-6f)
                {
                    segT = 0.0f;
                    pointOnLine = point1;
                    return (pointOnCollider - pointOnLine).sqrMagnitude <= Radius * Radius;
                }

                direction /= directionLength;

                var toCenter = center - point1;
                var dot = Vector3.Dot(direction, toCenter);
                segT = Mathf.Clamp01(dot / directionLength);
                var pointOnDirection = direction * (segT * directionLength);

                pointOnLine = pointOnDirection + point1;

                if ((pointOnCollider - pointOnLine).sqrMagnitude > Radius * Radius)
                {
                    return false;
                }

                return true;
            }

            /// <summary>線分とカプセルの衝突を判定する。<c>pointOnCollider</c> にはカプセルの軸上の最近接点を返す。</summary>
            public static bool CollisionDetection_Capsule(ref ColliderR colR, ref ColliderRW colRW, Vector3 point1, Vector3 point2, out Vector3 pointOnLine, out Vector3 pointOnCollider, out float Radius, out float segT, float extraRadius = 0.0f)
            {
                var capsuleDir = colRW.Direction_Current;
                var capsulePos = colRW.Position_Current;
                var pointDir = point2 - point1;

                float t1;
                var sqrDistance = ComputeNearestPoints(capsulePos, capsuleDir, point1, pointDir, out t1, out segT, out pointOnCollider, out pointOnLine);
                Radius = colRW.Radius * Mathf.Lerp(1.0f, colR.RadiusTailScale, t1) + extraRadius;

                return sqrDistance <= Radius * Radius;
            }

            /// <summary>コライダーの形状に応じて、線分との衝突を判定する。</summary>
            public static bool CollisionDetection(ref ColliderR colR, ref ColliderRW colRW, Vector3 point1, Vector3 point2, out Vector3 pointOnLine, out Vector3 pointOnCollider, out float Radius, out float segT, float extraRadius = 0.0f)
            {
                if (colR.Height <= EPSILON)
                {
                    return CollisionDetection_Sphere(colRW.Position_Current, colRW.Radius, point1, point2, out pointOnLine, out pointOnCollider, out Radius, out segT, extraRadius);
                }
                else
                {
                    return CollisionDetection_Capsule(ref colR, ref colRW, point1, point2, out pointOnLine, out pointOnCollider, out Radius, out segT, extraRadius);
                }
            }

            /// <summary>2 つの線分の最近接点を求め、距離の 2 乗を返す。長さがほぼ 0 の線分は点として扱う。</summary>
            /// <param name="posP">線分 P の始点。</param>
            /// <param name="dirP">線分 P の始点から終点へのベクトル。</param>
            /// <param name="posQ">線分 Q の始点。</param>
            /// <param name="dirQ">線分 Q の始点から終点へのベクトル。</param>
            /// <param name="tP">線分 P 上の最近接点の位置（0..1）。</param>
            /// <param name="tQ">線分 Q 上の最近接点の位置（0..1）。</param>
            /// <param name="pointOnP">線分 P 上の最近接点。</param>
            /// <param name="pointOnQ">線分 Q 上の最近接点。</param>
            public static float ComputeNearestPoints(Vector3 posP, Vector3 dirP, Vector3 posQ, Vector3 dirQ, out float tP, out float tQ, out Vector3 pointOnP, out Vector3 pointOnQ)
            {
                Vector3 r = posP - posQ;
                float a = Vector3.Dot(dirP, dirP);
                float e = Vector3.Dot(dirQ, dirQ);
                float f = Vector3.Dot(dirQ, r);

                if (a <= 1e-8f && e <= 1e-8f)
                {
                    tP = 0.0f;
                    tQ = 0.0f;
                    pointOnP = posP;
                    pointOnQ = posQ;
                    return (pointOnP - pointOnQ).sqrMagnitude;
                }

                if (a <= 1e-8f)
                {
                    tP = 0.0f;
                    tQ = Mathf.Clamp01(f / e);
                }
                else
                {
                    float c = Vector3.Dot(dirP, r);
                    if (e <= 1e-8f)
                    {
                        tQ = 0.0f;
                        tP = Mathf.Clamp01(-c / a);
                    }
                    else
                    {
                        float b = Vector3.Dot(dirP, dirQ);
                        float denom = a * e - b * b;
                        if (denom > 1e-8f)
                        {
                            tP = Mathf.Clamp01((b * f - c * e) / denom);
                        }
                        else
                        {
                            tP = 0.0f;
                        }

                        tQ = (b * tP + f) / e;
                        if (tQ < 0.0f)
                        {
                            tQ = 0.0f;
                            tP = Mathf.Clamp01(-c / a);
                        }
                        else if (tQ > 1.0f)
                        {
                            tQ = 1.0f;
                            tP = Mathf.Clamp01((b - c) / a);
                        }
                    }
                }

                pointOnP = posP + dirP * tP;
                pointOnQ = posQ + dirQ * tQ;
                return (pointOnQ - pointOnP).sqrMagnitude;
            }

            /// <summary>反転コライダー用に、線分との最近接点と半径を求める。球では範囲内かどうかを返し、カプセルでは常に false を返す。</summary>
            public static bool PushInCollisionDetection(ref ColliderR colR, ref ColliderRW colRW, Vector3 point1, Vector3 point2, out Vector3 pointOnLine, out Vector3 pointOnCollider, out float Radius)
            {
                if (colR.Height <= EPSILON)
                {
                    return PushInCollisionDetection_Sphere(colRW.Position_Current, colRW.Radius, point1, point2, out pointOnLine, out pointOnCollider, out Radius);
                }
                else
                {
                    CollisionDetection_Capsule(ref colR, ref colRW, point1, point2, out pointOnLine, out pointOnCollider, out Radius, out _);
                    return false;
                }
            }

            /// <summary>線分上で球の中心に最も近い点を求め、その点が球の内側にあるかを返す。長さがほぼ 0 の線分では false を返す。</summary>
            public static bool PushInCollisionDetection_Sphere(Vector3 center, float radius, Vector3 point1, Vector3 point2, out Vector3 pointOnLine, out Vector3 pointOnCollider, out float Radius)
            {
                var direction = point2 - point1;
                var directionLength = direction.magnitude;
                if (directionLength <= 1e-6f)
                {
                    pointOnLine = point1;
                    pointOnCollider = center;
                    Radius = radius;
                    return false;
                }
                direction /= directionLength;

                var toCenter = center - point1;
                var dot = Vector3.Dot(direction, toCenter);
                var pointOnDirection = direction * Mathf.Clamp(dot, 0.0f, directionLength);

                pointOnCollider = center;
                pointOnLine = pointOnDirection + point1;
                Radius = radius;

                if ((pointOnCollider - pointOnLine).sqrMagnitude > radius * radius)
                {
                    return false;
                }

                return true;
            }
        }

        /// <summary>その場で実行する単発処理の共通インターフェイス。</summary>
        interface Job
        {
            /// <summary>処理を実行する。</summary>
            void Execute();
        }

        /// <summary>単発処理を呼び出し元のスレッドで即座に実行する。</summary>
        void JobSchedule<T>(T job)
             where T : Job
        {
            job.Execute();
        }

        /// <summary>番号ごとに実行する処理の共通インターフェイス。</summary>
        interface JobParallelFor
        {
            /// <summary>指定番号の処理を実行する。</summary>
            void Execute(int index);
        }

        /// <summary>番号ごとの処理を、呼び出し元のスレッドで順に実行する。</summary>
        void JobSchedule<T>(int Count, T job)
             where T : JobParallelFor
        {
            for (int index = 0; index < Count; ++index)
            {
                job.Execute(index);
            }
        }

        /// <summary>Transform ごとに実行する処理の共通インターフェイス。</summary>
        interface JobParallelForTransform
        {
            /// <summary>指定番号の Transform に対する処理を実行する。</summary>
            void Execute(int index, Transform t);
        }

        /// <summary>Transform ごとの処理を、呼び出し元のスレッドで順に実行する。null の Transform は飛ばす。</summary>
        void JobSchedule<T>(Transform[] t, T job)
             where T : JobParallelForTransform
        {
            if (t == null) return;
            for (int index = 0; index < t.Length; ++index)
            {
                var tr = t[index];
                if (tr == null) continue;
                job.Execute(index, tr);
            }
        }

        /// <summary>ボーンの位置と回転を初期ローカル姿勢へ戻す処理。</summary>
#if ENABLE_BURST
        [Unity.Burst.BurstCompile]
#endif//ENABLE_BURST
        struct JobTransformInitialize
#if ENABLE_JOBSYSTEM
            : IJobParallelForTransform, JobParallelForTransform
#else//ENABLE_JOBSYSTEM
            : JobParallelForTransform
#endif//ENABLE_JOBSYSTEM
        {
            public NativeArray<PointR> PointsR;

#if ENABLE_JOBSYSTEM
            void IJobParallelForTransform.Execute(int index, TransformAccess transform)
            {
                var ptR = PointsR[index];

                transform.localRotation = ptR.InitialLocalRotation;
                transform.localPosition = ptR.InitialLocalPosition;
            }
#endif//ENABLE_JOBSYSTEM
            /// <summary>指定番号のボーンを初期ローカル姿勢へ戻す。</summary>
            public void Execute(int index, Transform transform)
            {
                var ptR = PointsR[index];

                transform.localRotation = ptR.InitialLocalRotation;
                transform.localPosition = ptR.InitialLocalPosition;
            }
        }

        /// <summary>元のアニメーション位置を取得し、前回の値を履歴へ移す処理。</summary>
#if ENABLE_BURST
        [Unity.Burst.BurstCompile]
#endif//ENABLE_BURST
        struct JobCaptureCurrentPositionFromTransform
#if ENABLE_JOBSYSTEM
            : IJobParallelForTransform, JobParallelForTransform
#else//ENABLE_JOBSYSTEM
            : JobParallelForTransform
#endif//ENABLE_JOBSYSTEM
        {
            public NativeArray<PointRW> PointsRW;

#if ENABLE_JOBSYSTEM
            void IJobParallelForTransform.Execute(int index, TransformAccess transform)
            {
                var ptRW = PointsRW[index];
                ptRW.Position_PreviousTransform = PointsRW[index].Position_CurrentTransform;
                ptRW.Position_CurrentTransform = transform.position;
                PointsRW[index] = ptRW;
            }
#endif//ENABLE_JOBSYSTEM
            /// <summary>指定番号のポイントについて、アニメーション位置の履歴を更新する。</summary>
            public void Execute(int index, Transform transform)
            {
                var ptRW = PointsRW[index];
                ptRW.Position_PreviousTransform = PointsRW[index].Position_CurrentTransform;
                ptRW.Position_CurrentTransform = transform.position;
                PointsRW[index] = ptRW;
            }
        }

        /// <summary>コライダーの現在の姿勢を取得し、前回の値を履歴へ移す処理。球では回転を更新しない。</summary>
#if ENABLE_BURST
        [Unity.Burst.BurstCompile]
#endif//ENABLE_BURST
        struct JobUpdateColliderTransform
#if ENABLE_JOBSYSTEM
            : IJobParallelForTransform, JobParallelForTransform
#else//ENABLE_JOBSYSTEM
            : JobParallelForTransform
#endif//ENABLE_JOBSYSTEM
        {
            public NativeArray<ColliderRW> CollidersRW;
            [ReadOnly] public NativeArray<ColliderR> CollidersR;

#if ENABLE_JOBSYSTEM
            void IJobParallelForTransform.Execute(int index, TransformAccess transform)
            {
                var Src = CollidersR[index];
                var Dst = CollidersRW[index];

                Dst.Position_PreviousTransform = Dst.Position_CurrentTransform;
                Dst.Position_CurrentTransform = transform.position;

                if (Src.Height > EPSILON)
                {
                    Dst.Direction_PreviousTransform = Dst.Direction_CurrentTransform;
                    Dst.Direction_CurrentTransform = transform.rotation;
                }

#if UNITY_EDITOR
                Dst.WorldToLocal = transform.worldToLocalMatrix;
#endif

                CollidersRW[index] = Dst;
            }
#endif//ENABLE_JOBSYSTEM
            /// <summary>指定番号のコライダーについて、姿勢の履歴を更新する。</summary>
            public void Execute(int index, Transform transform)
            {
                var Src = CollidersR[index];
                var Dst = CollidersRW[index];

                Dst.Position_PreviousTransform = Dst.Position_CurrentTransform;
                Dst.Position_CurrentTransform = transform.position;

                if (Src.Height > EPSILON)
                {
                    Dst.Direction_PreviousTransform = Dst.Direction_CurrentTransform;
                    Dst.Direction_CurrentTransform = transform.rotation;
                }

#if UNITY_EDITOR
                Dst.WorldToLocal = transform.worldToLocalMatrix;
#endif

                CollidersRW[index] = Dst;
            }
        }

        /// <summary>Transform のワールド位置を取得する処理。</summary>
#if ENABLE_BURST
        [Unity.Burst.BurstCompile]
#endif//ENABLE_BURST
        struct JobCaptureTransformPosition
#if ENABLE_JOBSYSTEM
            : IJobParallelForTransform, JobParallelForTransform
#else//ENABLE_JOBSYSTEM
            : JobParallelForTransform
#endif//ENABLE_JOBSYSTEM
        {
            public NativeArray<Vector3> Positions;

#if ENABLE_JOBSYSTEM
            void IJobParallelForTransform.Execute(int index, TransformAccess transform)
            {
                Positions[index] = transform.position;
            }
#endif//ENABLE_JOBSYSTEM
            /// <summary>指定番号の Transform のワールド位置を保存する。</summary>
            public void Execute(int index, Transform transform)
            {
                Positions[index] = transform.position;
            }
        }

        /// <summary>
        /// 計算結果をボーンの位置と回転へ適用する処理。
        /// 可動点は計算位置へ動かし、ボーン軸を子の方向へ向ける。固定点は位置を保ち、回転だけを適用する。
        /// </summary>
#if ENABLE_BURST
        [Unity.Burst.BurstCompile]
#endif//ENABLE_BURST
        struct JobApplySimlationResult
#if ENABLE_JOBSYSTEM
            : IJobParallelForTransform, JobParallelForTransform
#else//ENABLE_JOBSYSTEM
            : JobParallelForTransform
#endif//ENABLE_JOBSYSTEM
        {
            public NativeArray<PointRW> PointsRW;
            [ReadOnly] public NativeArray<PointR> PointsR;
            [ReadOnly] public NativeArray<Vector3> PointsP2T;
            [ReadOnly] public float BlendRatio;

#if ENABLE_JOBSYSTEM
            void IJobParallelForTransform.Execute(int index, TransformAccess transform)
            {
                var ptR = PointsR[index];
                var ptRW = PointsRW[index];

                if (ptR.Weight >= EPSILON)
                {
                    var Direction = ptRW.Position_ToTransform - PointsP2T[ptR.Parent];
                    var RealLength = Direction.magnitude;
                    if (RealLength > EPSILON)
                    {
                        ptRW.Direction_Previous = Direction;
                        if (ptR.HasSingularParentScale == 0)
                        {
                            transform.position = ptRW.Position_ToTransform;
                        }
                        SetRotation(ref ptR, ref ptRW, transform, 0.0f);
                    }
                    else
                    {
                        ptRW.Position_ToTransform = PointsP2T[ptR.Parent] + ptRW.Direction_Previous;
                    }
                }
                else
                {
                    ptRW.Position_ToTransform = transform.position;
                    if (ptR.Child != -1)
                    {
                        SetRotation(ref ptR, ref ptRW, transform, Mathf.Max(PointsR[ptR.Child].ForceFadeRatio, BlendRatio));
                    }
                    else
                    {
                        SetRotation(ref ptR, ref ptRW, transform, BlendRatio);
                    }
                }

                PointsRW[index] = ptRW;
            }

            /// <summary>
            /// ボーン軸が子ポイントを向くように回転させる。
            /// 初期回転とアニメーション後の回転を <paramref name="blendRatio"/> で混ぜて基準とし、向きがほぼ反対の場合は 180 度回転で処理する。
            /// </summary>
            void SetRotation(ref PointR ptR, ref PointRW ptRW, TransformAccess transform, float blendRatio)
            {
                transform.localRotation = Quaternion.Slerp(ptR.InitialLocalRotation, transform.localRotation, blendRatio);
                if (ptR.Child != -1)
                {
                    var Direction = PointsP2T[ptR.Child] - ptRW.Position_ToTransform;
                    if (Direction.sqrMagnitude > SQR_EPSILON)
                    {
                        Vector3 AimVector = transform.rotation * ptR.BoneAxis;
                        float aimSqr = AimVector.sqrMagnitude;
                        if (aimSqr > SQR_EPSILON)
                        {
                            Vector3 aimNorm = AimVector / Mathf.Sqrt(aimSqr);
                            Vector3 dirNorm = Direction.normalized;
                            Quaternion AimRotation;
                            if (Vector3.Dot(aimNorm, dirNorm) < -0.999f)
                            {
                                Vector3 flipAxis = Vector3.Cross(aimNorm, transform.rotation * Vector3.right);
                                if (flipAxis.sqrMagnitude <= SQR_EPSILON)
                                    flipAxis = Vector3.Cross(aimNorm, transform.rotation * Vector3.forward);
                                if (flipAxis.sqrMagnitude <= SQR_EPSILON)
                                    flipAxis = Vector3.Cross(aimNorm, Vector3.forward);
                                AimRotation = Quaternion.AngleAxis(180.0f, flipAxis.normalized);
                            }
                            else
                            {
                                AimRotation = Quaternion.FromToRotation(aimNorm, dirNorm);
                            }
                            transform.rotation = Quaternion.Slerp(AimRotation * transform.rotation, transform.rotation, blendRatio);
                        }
                    }
                }
            }
#endif//ENABLE_JOBSYSTEM

            /// <summary>指定番号のボーンへ計算結果を適用する。親と重なった場合は、直前の有効な方向から位置を補う。</summary>
            public void Execute(int index, Transform transform)
            {
                var ptR = PointsR[index];
                var ptRW = PointsRW[index];

                if (ptR.Weight >= EPSILON)
                {
                    var Direction = ptRW.Position_ToTransform - PointsP2T[ptR.Parent];
                    var RealLength = Direction.magnitude;
                    if (RealLength > EPSILON)
                    {
                        ptRW.Direction_Previous = Direction;
                        if (ptR.HasSingularParentScale == 0)
                        {
                            transform.position = ptRW.Position_ToTransform;
                        }
                        SetRotation(ref ptR, ref ptRW, transform, 0.0f);
                    }
                    else
                    {
                        ptRW.Position_ToTransform = PointsP2T[ptR.Parent] + ptRW.Direction_Previous;
                    }
                }
                else
                {
                    ptRW.Position_ToTransform = transform.position;
                    if (ptR.Child != -1)
                    {
                        SetRotation(ref ptR, ref ptRW, transform, Mathf.Max(PointsR[ptR.Child].ForceFadeRatio, BlendRatio));
                    }
                    else
                    {
                        SetRotation(ref ptR, ref ptRW, transform, BlendRatio);
                    }
                }

                PointsRW[index] = ptRW;
            }

            /// <summary>
            /// ボーン軸が子ポイントを向くように回転させる。
            /// 初期回転とアニメーション後の回転を <paramref name="blendRatio"/> で混ぜて基準とし、向きがほぼ反対の場合は 180 度回転で処理する。
            /// </summary>
            void SetRotation(ref PointR ptR, ref PointRW ptRW, Transform transform, float blendRatio)
            {
                transform.localRotation = Quaternion.Slerp(ptR.InitialLocalRotation, transform.localRotation, blendRatio);
                if (ptR.Child != -1)
                {
                    var Direction = PointsP2T[ptR.Child] - ptRW.Position_ToTransform;
                    if (Direction.sqrMagnitude > SQR_EPSILON)
                    {
                        Vector3 AimVector = transform.rotation * ptR.BoneAxis;
                        float aimSqr = AimVector.sqrMagnitude;
                        if (aimSqr > SQR_EPSILON)
                        {
                            Vector3 aimNorm = AimVector / Mathf.Sqrt(aimSqr);
                            Vector3 dirNorm = Direction.normalized;
                            Quaternion AimRotation;
                            if (Vector3.Dot(aimNorm, dirNorm) < -0.999f)
                            {
                                Vector3 flipAxis = Vector3.Cross(aimNorm, transform.rotation * Vector3.right);
                                if (flipAxis.sqrMagnitude <= SQR_EPSILON)
                                    flipAxis = Vector3.Cross(aimNorm, transform.rotation * Vector3.forward);
                                if (flipAxis.sqrMagnitude <= SQR_EPSILON)
                                    flipAxis = Vector3.Cross(aimNorm, Vector3.forward);
                                AimRotation = Quaternion.AngleAxis(180.0f, flipAxis.normalized);
                            }
                            else
                            {
                                AimRotation = Quaternion.FromToRotation(aimNorm, dirNorm);
                            }
                            transform.rotation = Quaternion.Slerp(AimRotation * transform.rotation, transform.rotation, blendRatio);
                        }
                    }
                }
            }
        }

    }
}
