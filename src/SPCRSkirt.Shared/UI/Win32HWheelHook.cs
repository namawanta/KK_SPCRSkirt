using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace SPCRSkirt.UI
{
    /// <summary>
    /// Win32 の <c>WM_MOUSEHWHEEL</c>（0x020E）を Unity のウィンドウプロシージャから直接受け取る。
    /// Unity 2019.4 の Windows Standalone は、チルトホイールの横方向の移動量を
    /// IMGUI の <c>Event.delta.x</c> へ渡さないため、この方法で補う。
    /// </summary>
    internal static class Win32HWheelHook
    {
        // SetWindowLongPtr でウィンドウプロシージャを差し替えるためのインデックス
        private const int GWLP_WNDPROC = -4;
        private const uint WM_MOUSEHWHEEL = 0x020E;
        // ホイール 1 段分の移動量（Win32 の WHEEL_DELTA）
        private const int WheelDeltaUnit = 120;

        /// <summary>Win32 のウィンドウプロシージャと同じシグネチャのデリゲート。</summary>
        private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        /// <summary>ウィンドウ属性を差し替える Win32 API（64 ビットプロセス用）。</summary>
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
        private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        /// <summary>ウィンドウ属性を差し替える Win32 API（32 ビットプロセス用）。</summary>
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
        private static extern IntPtr SetWindowLong32(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        /// <summary>差し替え前のウィンドウプロシージャへメッセージを渡す Win32 API。</summary>
        [DllImport("user32.dll", EntryPoint = "CallWindowProcW")]
        private static extern IntPtr CallWindowProc(IntPtr lpPrevWndFunc, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        /// <summary>呼び出し元スレッドのアクティブウィンドウを取得する Win32 API。</summary>
        [DllImport("user32.dll")]
        private static extern IntPtr GetActiveWindow();

        // ネイティブ側から呼ばれるデリゲートが GC で回収されないよう、静的フィールドで参照を保持する
        private static readonly WndProcDelegate HookCallback = CustomWndProc;
        private static IntPtr _hookedHwnd = IntPtr.Zero;
        private static IntPtr _origWndProc = IntPtr.Zero;
        private static IntPtr _hookProcPtr = IntPtr.Zero;
        private static int _accumulatedDelta;
        private static bool _installed;

        /// <summary>フックを設置済みか。</summary>
        public static bool IsInstalled => _installed;

        /// <summary>
        /// アクティブウィンドウ（取得できなければプロセスのメインウィンドウ）へフックを設置する。
        /// 設置済みの場合やウィンドウが見つからない場合は何もせず、例外は警告ログに残す。
        /// </summary>
        public static void Install()
        {
            if (_installed) return;

            try
            {
                IntPtr hwnd = GetActiveWindow();
                if (hwnd == IntPtr.Zero)
                {
                    hwnd = Process.GetCurrentProcess().MainWindowHandle;
                }
                if (hwnd == IntPtr.Zero) return;

                _hookProcPtr = Marshal.GetFunctionPointerForDelegate(HookCallback);
                IntPtr prev = SetWindowLongPtrCompat(hwnd, GWLP_WNDPROC, _hookProcPtr);
                if (prev == IntPtr.Zero || prev == _hookProcPtr) return;

                _hookedHwnd = hwnd;
                _origWndProc = prev;
                _installed = true;
                Interlocked.Exchange(ref _accumulatedDelta, 0);
            }
            catch (Exception ex)
            {
                SpcrSkirtPlugin.Log?.LogWarning($"[UI] Failed to install WM_MOUSEHWHEEL hook: {ex.Message}");
            }
        }

        /// <summary>元のウィンドウプロシージャへ戻し、溜まっている移動量を破棄する。未設置なら何もしない。</summary>
        public static void Uninstall()
        {
            if (!_installed) return;

            try
            {
                if (_hookedHwnd != IntPtr.Zero && _origWndProc != IntPtr.Zero)
                {
                    SetWindowLongPtrCompat(_hookedHwnd, GWLP_WNDPROC, _origWndProc);
                }
            }
            catch
            {
                // ウィンドウが破棄済みの場合に起きる、後片付け中のエラーは無視する
            }
            finally
            {
                _installed = false;
                _hookedHwnd = IntPtr.Zero;
                _origWndProc = IntPtr.Zero;
                Interlocked.Exchange(ref _accumulatedDelta, 0);
            }
        }

        /// <summary>溜まった横ホイールの移動量を段数に換算して取り出す。1 段に満たない端数は次回へ持ち越す。</summary>
        /// <returns>符号付きの段数。1 段分に届いていなければ 0。</returns>
        public static int ConsumeSteps()
        {
            int raw = Interlocked.Exchange(ref _accumulatedDelta, 0);
            if (raw == 0) return 0;

            int steps = raw / WheelDeltaUnit;
            int remainder = raw - steps * WheelDeltaUnit;
            if (remainder != 0)
            {
                Interlocked.Add(ref _accumulatedDelta, remainder);
            }
            return steps;
        }

        /// <summary>溜まっている横ホイールの移動量を破棄する。</summary>
        public static void ClearPending()
        {
            Interlocked.Exchange(ref _accumulatedDelta, 0);
        }

        /// <summary><c>WM_MOUSEHWHEEL</c> の移動量だけを加算し、すべてのメッセージを元のウィンドウプロシージャへ渡す。</summary>
        private static IntPtr CustomWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            if (msg == WM_MOUSEHWHEEL)
            {
                short delta = unchecked((short)((wParam.ToInt64() >> 16) & 0xFFFF));
                if (delta != 0)
                {
                    Interlocked.Add(ref _accumulatedDelta, delta);
                }
            }

            return CallWindowProc(_origWndProc, hWnd, msg, wParam, lParam);
        }

        /// <summary>プロセスのポインターサイズに合う <c>SetWindowLong</c> 系 API を呼び分ける。</summary>
        private static IntPtr SetWindowLongPtrCompat(IntPtr hWnd, int nIndex, IntPtr dwNewLong)
        {
            if (IntPtr.Size == 8)
            {
                return SetWindowLongPtr64(hWnd, nIndex, dwNewLong);
            }
            return SetWindowLong32(hWnd, nIndex, dwNewLong);
        }
    }
}
