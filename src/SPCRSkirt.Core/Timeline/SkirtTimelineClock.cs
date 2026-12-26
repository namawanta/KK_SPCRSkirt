using System;
using System.Reflection;

namespace SPCRSkirt.Timeline
{
    /// <summary>
    /// Timeline の再生状態。
    /// <c>Unknown</c> = Timeline 未導入、または時計を取得できず判定不能。停止中とは区別して扱うこと。
    /// <c>Stopped</c> = 停止中または一時停止中、<c>Playing</c> = 再生中。
    /// </summary>
    internal enum TimelinePlaybackState { Unknown, Stopped, Playing }

    /// <summary>
    /// Timeline の再生時刻と再生状態を読み取る、型付きデリゲートの保持役。
    /// 準備は一度だけ試み、失敗しても例外を外へ出さない。以後は再試行せず <see cref="TimelinePlaybackState.Unknown"/> を返す。
    /// 読み取りは boxing もメモリ確保も行わない。
    /// </summary>
    internal sealed class SkirtTimelineClock
    {
        private Func<float> _playbackTime;
        private Func<bool> _isPlaying;
        private bool _attempted;

        /// <summary>再生時刻と再生状態の両方を読み取れるか。</summary>
        public bool IsReady => _playbackTime != null && _isPlaying != null;

        /// <summary>準備または読み取りに失敗した理由。失敗していなければ null。</summary>
        public string Error { get; private set; }

        /// <summary>
        /// Timeline の型から <c>get_playbackTime</c> と <c>get_isPlaying</c>（どちらも public static）のデリゲートを作成する。
        /// 2 回目以降の呼び出しでは何もせず、最初の結果を返す。
        /// </summary>
        /// <param name="resolveType">Timeline 本体の型を返す処理。例外や null は準備の失敗として扱う。</param>
        /// <returns>読み取れる状態になった場合は true。</returns>
        public bool Prepare(Func<Type> resolveType)
        {
            if (_attempted) return IsReady;
            _attempted = true;
            try
            {
                Type type = resolveType();
                if (type == null) throw new TypeLoadException("Timeline type not found");
                var playbackTime = (Func<float>)Bind(typeof(Func<float>), type, "get_playbackTime");
                var isPlaying = (Func<bool>)Bind(typeof(Func<bool>), type, "get_isPlaying");
                _playbackTime = playbackTime;
                _isPlaying = isPlaying;
            }
            catch (Exception ex)
            {
                Fail(ex);
            }
            return IsReady;
        }

        /// <summary>現在の再生状態を返す。読み取れない場合は <see cref="TimelinePlaybackState.Unknown"/>。</summary>
        public TimelinePlaybackState ReadState()
        {
            if (!IsReady) return TimelinePlaybackState.Unknown;
            try
            {
                return _isPlaying() ? TimelinePlaybackState.Playing : TimelinePlaybackState.Stopped;
            }
            catch (Exception ex)
            {
                Fail(ex);
                return TimelinePlaybackState.Unknown;
            }
        }

        /// <summary>現在の再生状態と再生時刻（秒）を返す。読み取れない場合は <see cref="TimelinePlaybackState.Unknown"/> と 0。</summary>
        public TimelinePlaybackState Read(out float playbackTime)
        {
            playbackTime = 0f;
            TimelinePlaybackState state = ReadState();
            if (state == TimelinePlaybackState.Unknown) return state;
            try
            {
                playbackTime = _playbackTime();
                return state;
            }
            catch (Exception ex)
            {
                Fail(ex);
                return TimelinePlaybackState.Unknown;
            }
        }

        /// <summary>public static の getter を、指定した型のデリゲートへ変換する。署名が一致しなければ例外を投げる。</summary>
        private static Delegate Bind(Type delegateType, Type owner, string name)
        {
            MethodInfo method = owner.GetMethod(name, BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            if (method == null) throw new MissingMethodException(owner.FullName, name);
            return Delegate.CreateDelegate(delegateType, method);
        }

        /// <summary>失敗の理由を控えてデリゲートを破棄し、以後の読み取りで例外を繰り返さないようにする。</summary>
        private void Fail(Exception ex)
        {
            Error = ex.GetType().Name + ": " + ex.Message;
            _playbackTime = null;
            _isPlaying = null;
        }
    }
}
