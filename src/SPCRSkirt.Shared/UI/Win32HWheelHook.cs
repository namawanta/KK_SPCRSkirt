using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace SPCRSkirt.UI
{
    /// <summary>
    /// Captures Win32 WM_MOUSEHWHEEL (0x020E) directly from the Unity window procedure because
    /// Unity 2019.4 Windows Standalone does not forward mouse tilt-wheel horizontal deltas to IMGUI Event.delta.x.
    /// </summary>
    internal static class Win32HWheelHook
    {
        private const int GWLP_WNDPROC = -4;
        private const uint WM_MOUSEHWHEEL = 0x020E;
        private const int WheelDeltaUnit = 120;

        private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
        private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
        private static extern IntPtr SetWindowLong32(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll", EntryPoint = "CallWindowProcW")]
        private static extern IntPtr CallWindowProc(IntPtr lpPrevWndFunc, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern IntPtr GetActiveWindow();

        private static readonly WndProcDelegate HookCallback = CustomWndProc;
        private static IntPtr _hookedHwnd = IntPtr.Zero;
        private static IntPtr _origWndProc = IntPtr.Zero;
        private static IntPtr _hookProcPtr = IntPtr.Zero;
        private static int _accumulatedDelta;
        private static bool _installed;

        public static bool IsInstalled => _installed;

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
                // Ignore teardown errors when the window is already destroyed.
            }
            finally
            {
                _installed = false;
                _hookedHwnd = IntPtr.Zero;
                _origWndProc = IntPtr.Zero;
                Interlocked.Exchange(ref _accumulatedDelta, 0);
            }
        }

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

        public static void ClearPending()
        {
            Interlocked.Exchange(ref _accumulatedDelta, 0);
        }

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
