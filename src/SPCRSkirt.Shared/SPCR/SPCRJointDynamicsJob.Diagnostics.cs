using System.Diagnostics;
using System.Text;
using SPCRSkirt.Core;
using SPCRSkirt.Deform;
using UnityEngine;
#if KKS
using Unity.Collections;
#else
using SPCR.KKCompat;
#endif

namespace SPCR
{
    /// <summary><see cref="SPCRJointDynamicsJob"/> の L1 診断（呼び出し履歴・Grab ピン誤差・伸び）を記録・出力する部分。</summary>
    public partial class SPCRJointDynamicsJob
    {
        // メインスレッド専用。スケジュールされる Job のコピーが受け取るのは、有効フラグと _owned のバッファだけ。
        private L1History _history;
        /// <summary>初期化世代。診断記録が現在の初期化に属するかの照合に使う。</summary>
        internal int InitializationGeneration => _generation;
        private L1Record _record;
        private int _generation;
        private bool _tracing;
        private long _settleStart;

        private static long Timestamp() => Stopwatch.GetTimestamp();

        /// <summary>1 回の呼び出しの記録を開始する。Settle の場合は所要時間の計測も始める。</summary>
        /// <param name="history">確定した記録の書き込み先。</param>
        /// <param name="call">呼び出しを識別するキー。</param>
        /// <param name="time">この呼び出しの時間情報。</param>
        internal void BeginTrace(L1History history, L1Key call, L1Time time)
        {
            _history = history;
            _record = new L1Record { Key = call, Time = time };
            _tracing = true;
            if (call.Kind == L1Kind.Settle) _settleStart = Timestamp();
        }

        /// <summary>Job に渡す診断バッファを初期化する。既存の待機が終わった後にだけ呼ぶこと。Settle では反復ループの外で 1 回だけ呼ぶ。</summary>
        private void PrepareTrace()
        {
            _owned.Execution[0] = new L1Execution { Key = _record.Key };
            for (int slot = 0; slot < MaxGrabPins; ++slot)
                _owned.TracePins[slot] = InputSample(_owned.GrabPins[slot]);
        }

        /// <summary>Grab ピンの入力値（ポイント番号・目標 ID・目標位置）だけを持つ診断サンプルを作る。</summary>
        private static L1Pin InputSample(GrabPinR pin)
        {
            var v = pin.TargetPosition;
            return new L1Pin { Point = pin.PointIndex, TargetId = pin.TargetId, Input = new Vec3f(v.x, v.y, v.z) };
        }

        /// <summary>
        /// ピン対象ボーンの実際の表示位置をサンプルへ加え、記録に設定する。
        /// 計算結果に誤差が残るピンには <c>BoneShift</c> の要因を付ける。
        /// </summary>
        private void ObserveBone(int slot, L1Pin sample)
        {
            if ((uint)sample.Point >= (uint)_PointTransforms.Length) return;
            var transform = _PointTransforms[sample.Point];
            if (transform == null) return;
            var v = transform.position;
            sample.Bone = new Vec3f(v.x, v.y, v.z);
            sample.Displayed = 1;
            if (sample.Resolved != 0 && sample.Error > 1e-6f) sample.Causes |= PinCause.BoneShift;
            _record.SetPin(slot, sample);
        }

        /// <summary>
        /// 計算を行わなかった呼び出し（早期終了・リセット待ち・リセット完了）を記録する。
        /// 以前に公開済みのピンであっても、ここでは NativeArray に触れない。
        /// </summary>
        internal void SkipTrace(GrabPinR[] inputs)
        {
            if (!_tracing) return;
            for (int slot = 0; slot < MaxGrabPins; ++slot)
                if (inputs[slot].Active != 0) ObserveBone(slot, InputSample(inputs[slot]));
            _record.NanResets = _nanResets.Total;
            _history.Commit(ref _record);
            _tracing = false;
        }

        /// <summary>Job の結果をボーンへ適用した後の値を集計し、記録を確定する。フレームや初期化世代が変わっていた場合は破棄する。</summary>
        private void CompleteTrace()
        {
            if (_record.Key.Kind == L1Kind.Settle) _record.SettleTicks = Timestamp() - _settleStart;
            if (_record.Key.Frame != Time.frameCount || _record.Key.Generation != _generation)
            {
                _history.Cancel();
                _tracing = false;
                return;
            }
            _record.Job = _owned.Execution[0];
            _record.Applications = 1;
            _record.NanResets = _nanResets.Observe(_owned.NanResetCounter[0]);
            for (int slot = 0; slot < MaxGrabPins; ++slot)
                if (_owned.GrabPins[slot].Active != 0) ObserveBone(slot, _owned.TracePins[slot]);
            _record.Bone = Measure(new Bones { Transforms = _PointTransforms }, _owned.PointsR, _owned.Work,
                _owned.Constraints, _owned.PointCount, _owned.ConstraintCount);
            _history.Commit(ref _record);
            _tracing = false;
        }

        /// <summary>バッファ破棄の前に NaN リセット回数を累計へ引き継ぎ、確定していない記録を破棄する。</summary>
        private void RetireTrace()
        {
            if (_owned.NanResetCounter.IsCreated)
                _nanResets.Retire(_owned.NanResetCounter[0]);
            if (_tracing) _history.Cancel();
            _tracing = false;
        }

        /// <summary>伸びの計測で、ポイントの位置の取得元を切り替えるためのインターフェイス。</summary>
        private interface IPositions { Vector3 At(int i); }

        /// <summary>ボーンの Transform から位置を取得する実装。Transform が無い場合は原点を返す。</summary>
        private struct Bones : IPositions
        {
            public Transform[] Transforms;
            public Vector3 At(int i) => Transforms[i] == null ? Vector3.zero : Transforms[i].position;
        }

        /// <summary>計算中のポイントバッファから位置を取得する実装。</summary>
        private struct Positions : IPositions
        {
            public NativeArray<PointRW> Points;
            public Vector3 At(int i) => Points[i].Position_Current;
        }

        /// <summary>
        /// 親子間の縦方向と <c>Structural_Horizontal</c> の横方向について、基準長に対する伸びを集計する。
        /// 縦方向は配分済みの伸び許容量、横方向は両端の <c>HorizontalSlack</c> の平均を許容量として渡す。
        /// </summary>
        /// <param name="positions">ポイントの位置の取得元。</param>
        /// <param name="points">ポイントの固定パラメータ。</param>
        /// <param name="work">縦方向の伸び許容量を持つ作業バッファ。</param>
        /// <param name="edges">拘束の配列。</param>
        /// <param name="count">ポイントの数。</param>
        /// <param name="edgeCount">拘束の数。</param>
        private static L1Stretch Measure<T>(T positions, NativeArray<PointR> points, NativeArray<PointWork> work,
            NativeArray<Constraint> edges, int count, int edgeCount) where T : struct, IPositions
        {
            var stretch = new L1Stretch();
            for (int i = 0; i < count; ++i)
            {
                var p = points[i];
                if (p.Weight <= 0 || p.Parent < 0) continue;
                stretch.AddVertical((positions.At(i) - positions.At(p.Parent)).magnitude,
                    p.ParentLength, work[i].Stretch.Allocation);
            }
            for (int i = 0; i < edgeCount; ++i)
            {
                var edge = edges[i];
                if (edge.Type != SPCRJointDynamicsController.ConstraintType.Structural_Horizontal) continue;
                int a = edge.IndexA, b = edge.IndexB;
                stretch.AddHorizontal((positions.At(a) - positions.At(b)).magnitude, edge.Length,
                    (points[a].HorizontalSlack + points[b].HorizontalSlack) * .5f);
            }
            return stretch;
        }

        /// <summary>シミュレーション Job のうち、診断値を記録する部分。</summary>
        partial struct JobExecuteSimulation
        {
            /// <summary>現時点の伸びを接触後または制限後の統計へ加える。接触後の場合は、各ピンの目標位置も接触後の値として記録する。</summary>
            /// <param name="contact">接触処理後なら true、制限処理後なら false。</param>
            private void TraceStretch(bool contact)
            {
                var value = Measure(new Positions { Points = PointsRW }, PointsR, Work, Constraints, PointCount, ConstraintCount);
                var execution = Execution[0];
                if (contact)
                {
                    execution.Contact.Merge(value);
                    for (int i = 0; i < MaxGrabPins; ++i)
                    {
                        var pin = TracePins[i];
                        pin.Resolved = 0;
                        pin.Contact = ToCore(Pins[i].Target);
                        TracePins[i] = pin;
                    }
                }
                else execution.Limit.Merge(value);
                Execution[0] = execution;
            }

            /// <summary>接触補正でピンの目標が動いたことを記録し、到達可能位置からの最大移動量を更新する。</summary>
            private void TraceContact(int slot, Vector3 target)
            {
                var pin = TracePins[slot];
                pin.Causes |= PinCause.Contact;
                pin.PeakContact = Mathf.Max(pin.PeakContact, (ToCore(target) - pin.Reach).Magnitude);
                TracePins[slot] = pin;
            }

            /// <summary>有効な各ピンの最終目標と、誤差の要因（非両立・部分的な重み・ブレンド・擬似波・特異スケール）を記録する。</summary>
            private void TraceResolved()
            {
                var execution = Execution[0];
                for (int i = 0; i < MaxGrabPins; ++i)
                {
                    var pin = Pins[i];
                    if (pin.Valid == 0) continue;
                    var sample = TracePins[i];
                    var point = PointsR[sample.Point];
                    PinCause cause = pin.Missed != 0 ? PinCause.Incompatible : PinCause.None;
                    if (pin.Weight < 1f) cause |= PinCause.Partial;
                    if (BlendRatio > 0 || point.ForceFadeRatio > 0) cause |= PinCause.Blend;
                    if (IsFakeWave && point.Child == -1) cause |= PinCause.Wave;
                    if (point.HasSingularParentScale != 0) cause |= PinCause.Singular;
                    sample.Solve(ToCore(pin.Raw), sample.Reach, sample.Contact, ToCore(pin.Target), cause);
                    TracePins[i] = sample;
                    ++execution.Resolutions;
                }
                Execution[0] = execution;
            }
        }

        /// <summary>L1 診断履歴の集計と、最後の呼び出しの詳細を <paramref name="sb"/> へ追記する。</summary>
        internal void AppendTrace(StringBuilder sb, L1History h)
        {
            if (h == null) return;
            var s = h.Summarize();
            double ms = 1000.0 / Stopwatch.Frequency;
            sb.AppendLine($"    L1 session={h.Session} calls={h.Count}/{L1History.Capacity} wraps={h.Wraps} overwritten={h.Overwritten} missing={h.Missing} rejected={h.Rejected} normal={s.Normal} settle={s.Settles} executions={s.Executions} applications={s.Applications} NaNResets(last/lifetime)={s.NanResets}/{_nanResets.Total}");
            sb.AppendLine($"      Settle subset executions={s.SettleExecutions} steps={s.SettleSteps} applications={s.SettleApplications} execute={s.SettleExecuteTicks * ms:F3}ms bone={s.SettleBoneTicks * ms:F3}ms");
            sb.AppendLine($"      totals(ms) execute={s.ExecuteTicks * ms:F3} peak={s.PeakTicks * ms:F3} wait={s.WaitTicks * ms:F3} bone={s.BoneTicks * ms:F3} settle(inclusive)={s.SettleTicks * ms:F3}");
            sb.AppendLine($"      reasons={s.Reasons} noIntegration={s.NoIntegration} early={s.Early} delay={s.Delay} paused={s.Paused} recording={s.Recording} seek={s.Seek} loss(s) input={s.InputLoss:F6} step={s.StepLoss:F6} modeSwitch={s.ModeSwitchLoss:F6} reset={s.ResetLoss:F6}");
            var settles = h.Settles;
            sb.AppendLine($"      settle reasons total={settles.Total} initial={settles.Initial} rootMove={settles.RootMove} rootRotation={settles.RootRotation} colliderRotation={settles.ColliderRotation} colliderMove={settles.ColliderMove} warp={settles.Warp} seek={settles.Seek} explicit={settles.Explicit} other={settles.Other} (session total) | after Timeline settle: postActionRecheck={settles.PostActionRechecks} duplicate={settles.Duplicates} (target duplicate 0)");
            var zero = h.ZeroIntegration;
            sb.AppendLine($"      zero integration paused={zero.PausedFrames} zeroStep={zero.ZeroStepFrames} other={zero.OtherFrames}");
            sb.AppendLine($"      ZeroStepWarpDropped(auto/manual) paused={zero.PausedWarpAuto}/{zero.PausedWarpManual} zeroStep={zero.ZeroStepWarpAuto}/{zero.ZeroStepWarpManual} other={zero.OtherWarpAuto}/{zero.OtherWarpManual} (target 0)");
            sb.AppendLine($"      WarpRigidFollowed paused={zero.PausedWarpFollowed} zeroStep={zero.ZeroStepWarpFollowed} other={zero.OtherWarpFollowed}");
            h.Clock.AppendSummary(sb);
            string gate = s.QualityEligible == 0 ? "UNVERIFIED" : s.QualityFailed == 0 ? "PASS" : "FAIL";
            sb.AppendLine($"      frames={s.Frames} no-integration hold samples={s.Held} rawMax={s.WorstHeld * 1000:F3}mm");
            sb.AppendLine($"      requested={s.Requested} integrated={s.Integrated}/{s.IntegratedSeconds:F6}s initial={s.Initial:F6}s exactCapture={s.ExactCapture} inputCaps={s.InputCaps} stepCaps={s.StepCaps} adaptiveSteps={s.AdaptiveSteps}");
            sb.AppendLine($"      peaks(m) interpolation={s.PeakInterpolation:F6} reach={s.PeakReach:F6} contact={s.PeakContact:F6} final={s.PeakFinal:F6}");
            sb.AppendLine($"      pins causes={s.Causes} resolutions={s.Resolutions} displayed={s.Displayed} rawMax={s.WorstDisplay * 1000:F3}mm holdMax={s.LongestHold:F6}s recoveries={s.Recoveries} recoveryRawMax={s.WorstRecovery * 1000:F3}mm");
            sb.AppendLine($"      final-solution difference valid={s.Valid} failed={s.Failed} worst={s.WorstError * 1000:F3}mm (separate from the 1mm quality gate)");
            sb.AppendLine($"      quality(1mm) gate={gate} eligible={s.QualityEligible} failed={s.QualityFailed} rawMax={s.WorstQualityRaw * 1000:F3}mm (eligible = non-contact, reachable, fully pinned, no blend/wave/singular/final shift)");
            sb.AppendLine($"      colliders active={s.ActiveColliders} broadphasePassed={s.BroadphasePassed} contacts point={s.PointContacts} edge={s.EdgeContacts} face={s.FaceContacts}");
            AppendStretch(sb, "contact", s.Contact);
            AppendStretch(sb, "limit", s.Limit);
            AppendStretch(sb, "bone", s.Bone);
            if (h.Count == 0) return;
            var r = h.At(h.Count - 1);
            var t = r.Time;
            sb.AppendLine($"      last frame={r.Key.Frame} instance={r.Key.Instance} generation={r.Key.Generation} seq={r.Key.Sequence} order={(SPCRJointDynamicsController.eExecutionOrder)r.Key.Order} kind={r.Key.Kind} reasons={t.Reasons} dt(s) input={t.Input:F7} scaled={t.Scaled:F7} accepted={t.Accepted:F7} initial={t.Initial:F7} rest={t.Before:F7}->{t.After:F7} requested={t.Requested} steps={r.Job.Steps} integrated={r.Job.Seconds:F7}");
            for (int slot = 0; slot < MaxGrabPins; ++slot)
            {
                var p = r.Pin(slot);
                if (p.Displayed == 0) continue;
                sb.AppendLine($"      pin[{slot}] valid={r.Valid(p)} causes={p.Causes} input={Format(p.Input)} bone={Format(p.Bone)} rawError={p.DisplayError:F6}");
                if (p.Resolved != 0)
                    sb.AppendLine($"        interpolated={Format(p.Interpolated)} reach={Format(p.Reach)} contact={Format(p.Contact)} final={Format(p.Final)} error={p.Error:F6} peaks(m)={p.PeakInterpolation:F6}/{p.PeakReach:F6}/{p.PeakContact:F6}/{p.PeakFinal:F6}");
            }
        }

        private static string Format(Vec3f v) => $"({v.X:F6},{v.Y:F6},{v.Z:F6})";

        /// <summary>1 段階分の伸び統計を 1 行で追記する。</summary>
        private static void AppendStretch(StringBuilder sb, string stage, L1Stretch value)
        {
            sb.AppendLine($"      stretch {stage} vertical={value.Vertical:F6}m horizontal={value.Ratio:F5}x slackExcess={value.Excess:F6}m zeroLength={value.ZeroLength}");
        }
    }
}
