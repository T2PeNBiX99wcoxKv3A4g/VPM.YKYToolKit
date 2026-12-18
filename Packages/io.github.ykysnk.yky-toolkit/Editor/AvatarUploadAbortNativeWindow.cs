#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Win32 always-on-top abort window hosted on a background thread. Unity's main thread can be blocked inside
    ///     the native asset-bundle build, so a regular EditorWindow could neither repaint nor receive clicks then; this
    ///     window keeps working and only sets thread-safe abort flags on the upload service.
    /// </summary>
    internal static class AvatarUploadAbortNativeWindow
    {
#if UNITY_EDITOR_WIN
        private const uint WsExTopmost = 0x00000008;
        private const uint WsExToolWindow = 0x00000080;
        private const uint WsPopup = 0x80000000;
        private const uint WsCaption = 0x00C00000;
        private const uint WsSysMenu = 0x00080000;
        private const uint WsChild = 0x40000000;
        private const uint WsVisible = 0x10000000;
        private const uint WsTabStop = 0x00010000;
        private const uint BsPushButton = 0x00000000;
        private const uint SsLeft = 0x00000000;
        private const uint SsNoPrefix = 0x00000080;
        private const uint WmDestroy = 0x00000002;
        private const uint WmSize = 0x00000005;
        private const uint WmClose = 0x00000010;
        private const uint WmSetFont = 0x0030;
        private const uint WmCommand = 0x0111;
        private const uint WmTimer = 0x0113;
        private const int SwShowNoActivate = 4;
        private const uint SwpNoSize = 0x0001;
        private const uint SwpNoMove = 0x0002;
        private const uint SwpNoActivate = 0x0010;
        private const uint SwpShowWindow = 0x0040;
        private const uint TimerId = 1;
        private const int ButtonAbortAfterId = 1001;
        private const int ButtonAbortImmediateId = 1002;
        private const int DefaultGuiFont = 17;
        private const uint SpiGetWorkArea = 0x0030;

        private static readonly IntPtr HwndTopmost = new IntPtr(-1);
        private static readonly IntPtr IdcArrow = new IntPtr(32512);
        private static readonly object Sync = new object();
        private static readonly WndProcDelegate WndProcDelegateInstance = WndProc;
        private static IntPtr _windowHandle;
        private static IntPtr _statusLabel;
        private static IntPtr _abortAfterButton;
        private static IntPtr _abortImmediateButton;
        private static Thread? _thread;
        private static string _lastStatusText = string.Empty;

        internal static bool IsSupported => true;

        private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WndClassExW
        {
            public uint cbSize;
            public uint style;
            public IntPtr lpfnWndProc;
            public int cbClsExtra;
            public int cbWndExtra;
            public IntPtr hInstance;
            public IntPtr hIcon;
            public IntPtr hCursor;
            public IntPtr hbrBackground;
            [MarshalAs(UnmanagedType.LPWStr)] public string? lpszMenuName;
            [MarshalAs(UnmanagedType.LPWStr)] public string? lpszClassName;
            public IntPtr hIconSm;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Point
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Msg
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public Point pt;
        }

        private sealed class WindowOptions
        {
            public string title = string.Empty;
            public string abortAfterText = string.Empty;
            public string abortImmediateText = string.Empty;
            public string initialStatus = string.Empty;
            public int x;
            public int y;
            public int width;
            public int height;
        }

        private sealed class StartState
        {
            public readonly ManualResetEventSlim ready = new ManualResetEventSlim(false);
            public bool success;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern ushort RegisterClassExW(ref WndClassExW lpwcx);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool UnregisterClassW(string lpClassName, IntPtr hInstance);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowExW(
            uint dwExStyle,
            string lpClassName,
            string lpWindowName,
            uint dwStyle,
            int x,
            int y,
            int nWidth,
            int nHeight,
            IntPtr hWndParent,
            IntPtr hMenu,
            IntPtr hInstance,
            IntPtr lpParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandleW(string? lpModuleName);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadCursorW(IntPtr hInstance, IntPtr lpCursorName);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool SetWindowTextW(IntPtr hWnd, string lpString);

        [DllImport("user32.dll")]
        private static extern bool EnableWindow(IntPtr hWnd, bool bEnable);

        [DllImport("user32.dll")]
        private static extern bool MoveWindow(IntPtr hWnd, int x, int y, int nWidth, int nHeight, bool bRepaint);

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hWnd, out Rect lpRect);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out Rect lpRect);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool SystemParametersInfoW(uint uiAction, uint uiParam, out Rect pvParam, uint fWinIni);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        private static extern bool DestroyWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern UIntPtr SetTimer(IntPtr hWnd, UIntPtr nIdEvent, uint uElapse, IntPtr lpTimerFunc);

        [DllImport("user32.dll")]
        private static extern bool KillTimer(IntPtr hWnd, UIntPtr uIdEvent);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetMessageW(out Msg lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

        [DllImport("user32.dll")]
        private static extern bool TranslateMessage(ref Msg lpMsg);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr DispatchMessageW(ref Msg lpMsg);

        [DllImport("user32.dll")]
        private static extern void PostQuitMessage(int nExitCode);

        [DllImport("gdi32.dll")]
        private static extern IntPtr GetStockObject(int i);

        internal static bool TryStart(
            string title,
            string abortAfterText,
            string abortImmediateText,
            string initialStatus,
            string fallbackTitle,
            string fallbackAbortAfterText,
            string fallbackAbortImmediateText)
        {
            lock (Sync)
            {
                if (_thread != null && _thread.IsAlive) return true;
            }

            var foreground = GetForegroundWindow();
            var width = 460;
            var height = 150;
            var x = 200;
            var y = 150;
            Rect rect;
            if (foreground != IntPtr.Zero && GetWindowRect(foreground, out rect) &&
                rect.Right > rect.Left && rect.Bottom > rect.Top)
            {
                x = rect.Left + (rect.Right - rect.Left - width) / 2;
                y = rect.Top + 80;
            }
            else if (SystemParametersInfoW(SpiGetWorkArea, 0, out rect, 0))
            {
                x = rect.Left + ((rect.Right - rect.Left) - width) / 2;
                y = rect.Top + 80;
            }

            var options = new WindowOptions
            {
                title = title ?? string.Empty,
                abortAfterText = abortAfterText ?? string.Empty,
                abortImmediateText = abortImmediateText ?? string.Empty,
                initialStatus = initialStatus ?? string.Empty,
                x = x,
                y = y,
                width = width,
                height = height
            };
            var startState = new StartState();
            var thread = new Thread(() => ThreadMain(options, startState))
            {
                IsBackground = true,
                Name = "YKY Avatar Upload Abort Window"
            };
            lock (Sync)
            {
                _thread = thread;
            }
            thread.Start();
            startState.ready.Wait(3000);
            if (startState.success) return true;

            Close();
            return false;
        }

        internal static void Close()
        {
            IntPtr hwnd;
            Thread? thread;
            lock (Sync)
            {
                hwnd = _windowHandle;
                thread = _thread;
            }
            if (hwnd != IntPtr.Zero) PostMessageW(hwnd, WmClose, IntPtr.Zero, IntPtr.Zero);
            if (thread != null && thread.IsAlive && thread != Thread.CurrentThread)
            {
                try { thread.Join(800); }
                catch (Exception) { }
            }
            lock (Sync)
            {
                if (_thread == thread)
                {
                    _thread = null;
                    _windowHandle = IntPtr.Zero;
                    _statusLabel = IntPtr.Zero;
                    _abortAfterButton = IntPtr.Zero;
                    _abortImmediateButton = IntPtr.Zero;
                }
            }
        }

        private static void ThreadMain(WindowOptions options, StartState startState)
        {
            var hInstance = GetModuleHandleW(null);
            var className = "YKYToolkitAvatarUploadAbort_" + Guid.NewGuid().ToString("N");
            var wndClass = new WndClassExW
            {
                cbSize = (uint)Marshal.SizeOf(typeof(WndClassExW)),
                style = 0,
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(WndProcDelegateInstance),
                cbClsExtra = 0,
                cbWndExtra = 0,
                hInstance = hInstance,
                hIcon = IntPtr.Zero,
                hCursor = LoadCursorW(IntPtr.Zero, IdcArrow),
                hbrBackground = new IntPtr(6),
                lpszMenuName = null,
                lpszClassName = className,
                hIconSm = IntPtr.Zero
            };

            try
            {
                if (RegisterClassExW(ref wndClass) == 0)
                {
                    startState.ready.Set();
                    return;
                }

                var style = WsPopup | WsCaption | WsSysMenu;
                var hwnd = CreateWindowExW(
                    WsExTopmost | WsExToolWindow,
                    className,
                    options.title,
                    style,
                    options.x,
                    options.y,
                    options.width,
                    options.height,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    hInstance,
                    IntPtr.Zero);
                if (hwnd == IntPtr.Zero)
                {
                    startState.ready.Set();
                    return;
                }

                var label = CreateControl(hInstance, hwnd, "STATIC", options.initialStatus, 0,
                    WsChild | WsVisible | SsLeft | SsNoPrefix);
                var afterButton = CreateControl(hInstance, hwnd, "BUTTON", options.abortAfterText,
                    ButtonAbortAfterId, WsChild | WsVisible | WsTabStop | BsPushButton);
                var immediateButton = CreateControl(hInstance, hwnd, "BUTTON", options.abortImmediateText,
                    ButtonAbortImmediateId, WsChild | WsVisible | WsTabStop | BsPushButton);

                _lastStatusText = options.initialStatus ?? string.Empty;
                lock (Sync)
                {
                    _windowHandle = hwnd;
                    _statusLabel = label;
                    _abortAfterButton = afterButton;
                    _abortImmediateButton = immediateButton;
                }

                LayoutControls(hwnd, label, afterButton, immediateButton);
                UpdateControls(hwnd, label, afterButton, immediateButton);

                SetTimer(hwnd, new UIntPtr(TimerId), 100, IntPtr.Zero);
                ShowWindow(hwnd, SwShowNoActivate);
                SetWindowPos(hwnd, HwndTopmost, 0, 0, 0, 0,
                    SwpNoMove | SwpNoSize | SwpNoActivate | SwpShowWindow);

                startState.success = true;
                startState.ready.Set();

                Msg msg;
                while (GetMessageW(out msg, IntPtr.Zero, 0, 0))
                {
                    TranslateMessage(ref msg);
                    DispatchMessageW(ref msg);
                }
                KillTimer(hwnd, new UIntPtr(TimerId));
            }
            catch (Exception)
            {
                try { startState.ready.Set(); }
                catch (Exception) { }
            }
            finally
            {
                try { UnregisterClassW(className, hInstance); }
                catch (Exception) { }
                lock (Sync)
                {
                    _windowHandle = IntPtr.Zero;
                    _statusLabel = IntPtr.Zero;
                    _abortAfterButton = IntPtr.Zero;
                    _abortImmediateButton = IntPtr.Zero;
                }
            }
        }

        private static IntPtr CreateControl(
            IntPtr hInstance,
            IntPtr parent,
            string className,
            string text,
            int id,
            uint style)
        {
            var control = CreateWindowExW(
                0,
                className,
                text ?? string.Empty,
                style,
                0,
                0,
                10,
                10,
                parent,
                new IntPtr(id),
                hInstance,
                IntPtr.Zero);
            if (control != IntPtr.Zero)
                SendMessageW(control, WmSetFont, GetStockObject(DefaultGuiFont), new IntPtr(1));
            return control;
        }

        private static void LayoutControls(IntPtr hwnd, IntPtr label, IntPtr afterButton, IntPtr immediateButton)
        {
            Rect client;
            if (!GetClientRect(hwnd, out client)) return;
            var width = client.Right - client.Left;
            var height = client.Bottom - client.Top;
            const int margin = 12;
            const int gap = 8;
            var contentWidth = Math.Max(40, width - margin * 2);
            var buttonHeight = 28;
            var buttonY = Math.Max(30, height - margin - buttonHeight);
            var buttonWidth = Math.Max(40, (contentWidth - gap) / 2);
            if (label != IntPtr.Zero) MoveWindow(label, margin, 10, contentWidth, Math.Max(18, buttonY - 14), true);
            if (afterButton != IntPtr.Zero) MoveWindow(afterButton, margin, buttonY, buttonWidth, buttonHeight, true);
            if (immediateButton != IntPtr.Zero)
                MoveWindow(immediateButton, margin + buttonWidth + gap, buttonY, buttonWidth, buttonHeight, true);
        }

        private static void UpdateControls(IntPtr hwnd, IntPtr label, IntPtr afterButton, IntPtr immediateButton)
        {
            if (!AvatarBatchUploadService.IsUploading)
            {
                PostMessageW(hwnd, WmClose, IntPtr.Zero, IntPtr.Zero);
                return;
            }

            var abortRequested = AvatarBatchUploadService.AbortRequested;
            var immediateRequested = AvatarBatchUploadService.ImmediateAbortRequested;
            if (afterButton != IntPtr.Zero)
                EnableWindow(afterButton, !abortRequested && !immediateRequested);
            if (immediateButton != IntPtr.Zero)
                EnableWindow(immediateButton, !immediateRequested);

            if (label != IntPtr.Zero)
            {
                var message = AvatarBatchUploadService.CurrentMessage ?? string.Empty;
                var avatar = AvatarBatchUploadService.CurrentAvatarName ?? string.Empty;
                var text = string.IsNullOrWhiteSpace(avatar) ? message : avatar + ": " + message;
                if (!string.Equals(text, _lastStatusText, StringComparison.Ordinal))
                {
                    _lastStatusText = text;
                    SetWindowTextW(label, text);
                }
            }
        }

        private static IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (msg == WmCommand)
                {
                    var id = (int)(wParam.ToInt64() & 0xFFFFL);
                    if (id == ButtonAbortAfterId)
                    {
                        AvatarBatchUploadService.RequestAbortFromBackground(false);
                        UpdateControlsFromStatics();
                        return IntPtr.Zero;
                    }
                    if (id == ButtonAbortImmediateId)
                    {
                        AvatarBatchUploadService.RequestAbortFromBackground(true);
                        UpdateControlsFromStatics();
                        return IntPtr.Zero;
                    }
                }
                else if (msg == WmTimer)
                {
                    UpdateControlsFromStatics();
                    return IntPtr.Zero;
                }
                else if (msg == WmSize)
                {
                    IntPtr label, afterButton, immediateButton;
                    lock (Sync)
                    {
                        label = _statusLabel;
                        afterButton = _abortAfterButton;
                        immediateButton = _abortImmediateButton;
                    }
                    LayoutControls(hWnd, label, afterButton, immediateButton);
                    return IntPtr.Zero;
                }
                else if (msg == WmClose)
                {
                    DestroyWindow(hWnd);
                    return IntPtr.Zero;
                }
                else if (msg == WmDestroy)
                {
                    KillTimer(hWnd, new UIntPtr(TimerId));
                    PostQuitMessage(0);
                    return IntPtr.Zero;
                }
            }
            catch (Exception)
            {
                // Never let an exception escape the native window procedure.
            }
            return DefWindowProcW(hWnd, msg, wParam, lParam);
        }

        private static void UpdateControlsFromStatics()
        {
            IntPtr hwnd, label, afterButton, immediateButton;
            lock (Sync)
            {
                hwnd = _windowHandle;
                label = _statusLabel;
                afterButton = _abortAfterButton;
                immediateButton = _abortImmediateButton;
            }
            if (hwnd != IntPtr.Zero) UpdateControls(hwnd, label, afterButton, immediateButton);
        }
#elif !UNITY_EDITOR_LINUX && !UNITY_EDITOR_OSX
        internal static bool IsSupported => false;

        internal static bool TryStart(
            string title,
            string abortAfterText,
            string abortImmediateText,
            string initialStatus,
            string fallbackTitle,
            string fallbackAbortAfterText,
            string fallbackAbortImmediateText) => false;

        internal static void Close()
        {
        }
#endif
    }
}
#endif
