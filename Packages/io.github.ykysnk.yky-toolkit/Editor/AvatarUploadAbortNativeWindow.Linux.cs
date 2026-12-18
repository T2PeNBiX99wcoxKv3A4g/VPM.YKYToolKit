#if UNITY_EDITOR_LINUX
using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     X11 always-on-top abort window for the Linux Editor. Like the Win32 implementation it runs a native window
    ///     and event pump on its own background thread, so Unity's main thread being blocked does not stop button clicks.
    /// </summary>
    internal static class AvatarUploadAbortNativeWindow
    {
        private const string LibX11 = "libX11.so.6";
        private const int WindowWidth = 460;
        private const int WindowHeight = 150;
        private const int ButtonHeight = 28;
        private const int Margin = 12;
        private const int Gap = 8;
        private const long ButtonPressMask = 1L << 2;
        private const long ExposureMask = 1L << 15;
        private const long StructureNotifyMask = 1L << 17;
        private const int EventTypeExpose = 12;
        private const int EventTypeButtonPress = 4;
        private const int EventTypeClientMessage = 33;
        private const int PropModeReplace = 0;
        private const int XaAtom = 4;

        private static readonly object Sync = new object();
        private static IntPtr _windowHandle;
        private static Thread? _thread;
        private static volatile bool _closeRequested;

        internal static bool IsSupported => true;

        private sealed class WindowOptions
        {
            public string title = string.Empty;
            public string abortAfterText = string.Empty;
            public string abortImmediateText = string.Empty;
            public string initialStatus = string.Empty;
            public int x = 100;
            public int y = 80;
            public int width = WindowWidth;
            public int height = WindowHeight;
        }

        private sealed class StartState
        {
            public readonly ManualResetEventSlim ready = new ManualResetEventSlim(false);
            public bool success;
        }

        [DllImport(LibX11)]
        private static extern IntPtr XOpenDisplay(IntPtr display);

        [DllImport(LibX11)]
        private static extern int XCloseDisplay(IntPtr display);

        [DllImport(LibX11)]
        private static extern int XDefaultScreen(IntPtr display);

        [DllImport(LibX11)]
        private static extern int XDisplayWidth(IntPtr display, int screen);

        [DllImport(LibX11)]
        private static extern int XDisplayHeight(IntPtr display, int screen);

        [DllImport(LibX11)]
        private static extern IntPtr XDefaultRootWindow(IntPtr display);

        [DllImport(LibX11)]
        private static extern UIntPtr XBlackPixel(IntPtr display, int screen);

        [DllImport(LibX11)]
        private static extern UIntPtr XWhitePixel(IntPtr display, int screen);

        [DllImport(LibX11)]
        private static extern IntPtr XCreateSimpleWindow(
            IntPtr display,
            IntPtr parent,
            int x,
            int y,
            uint width,
            uint height,
            uint borderWidth,
            UIntPtr border,
            UIntPtr background);

        [DllImport(LibX11)]
        private static extern int XSelectInput(IntPtr display, IntPtr window, IntPtr eventMask);

        [DllImport(LibX11, CharSet = CharSet.Ansi)]
        private static extern int XStoreName(IntPtr display, IntPtr window, [MarshalAs(UnmanagedType.LPStr)] string windowName);

        [DllImport(LibX11)]
        private static extern int XMapRaised(IntPtr display, IntPtr window);

        [DllImport(LibX11)]
        private static extern int XRaiseWindow(IntPtr display, IntPtr window);

        [DllImport(LibX11)]
        private static extern int XFlush(IntPtr display);

        [DllImport(LibX11)]
        private static extern int XPending(IntPtr display);

        [DllImport(LibX11)]
        private static extern int XNextEvent(IntPtr display, IntPtr eventReturn);

        [DllImport(LibX11)]
        private static extern IntPtr XCreateGC(IntPtr display, IntPtr drawable, IntPtr valueMask, IntPtr values);

        [DllImport(LibX11)]
        private static extern int XFreeGC(IntPtr display, IntPtr gc);

        [DllImport(LibX11)]
        private static extern int XSetForeground(IntPtr display, IntPtr gc, IntPtr pixel);

        [DllImport(LibX11)]
        private static extern int XSetFont(IntPtr display, IntPtr gc, IntPtr font);

        [DllImport(LibX11, CharSet = CharSet.Ansi)]
        private static extern IntPtr XLoadQueryFont(IntPtr display, [MarshalAs(UnmanagedType.LPStr)] string name);

        [DllImport(LibX11)]
        private static extern int XFreeFont(IntPtr display, IntPtr font);

        [DllImport(LibX11)]
        private static extern int XClearWindow(IntPtr display, IntPtr window);

        [DllImport(LibX11)]
        private static extern int XDrawRectangle(IntPtr display, IntPtr drawable, IntPtr gc, int x, int y, uint width, uint height);

        [DllImport(LibX11)]
        private static extern int XFillRectangle(IntPtr display, IntPtr drawable, IntPtr gc, int x, int y, uint width, uint height);

        [DllImport(LibX11, CharSet = CharSet.Ansi)]
        private static extern int XDrawString(
            IntPtr display,
            IntPtr drawable,
            IntPtr gc,
            int x,
            int y,
            [MarshalAs(UnmanagedType.LPStr)] string text,
            int length);

        [DllImport(LibX11, CharSet = CharSet.Ansi)]
        private static extern int XTextWidth(IntPtr font, [MarshalAs(UnmanagedType.LPStr)] string text, int count);

        [DllImport(LibX11, CharSet = CharSet.Ansi)]
        private static extern IntPtr XInternAtom(IntPtr display, [MarshalAs(UnmanagedType.LPStr)] string atomName, bool onlyIfExists);

        [DllImport(LibX11)]
        private static extern int XChangeProperty(
            IntPtr display,
            IntPtr window,
            IntPtr property,
            IntPtr type,
            int format,
            int mode,
            IntPtr data,
            int nelements);

        [DllImport(LibX11)]
        private static extern int XDestroyWindow(IntPtr display, IntPtr window);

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

            _closeRequested = false;
            var options = new WindowOptions
            {
                title = ToAsciiOrFallback(title, fallbackTitle),
                abortAfterText = ToAsciiOrFallback(abortAfterText, fallbackAbortAfterText),
                abortImmediateText = ToAsciiOrFallback(abortImmediateText, fallbackAbortImmediateText),
                initialStatus = ToAscii(initialStatus)
            };
            var startState = new StartState();
            var thread = new Thread(() => ThreadMain(options, startState))
            {
                IsBackground = true,
                Name = "YKY Avatar Upload Abort Window (X11)"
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
            _closeRequested = true;
            Thread? thread;
            lock (Sync)
            {
                thread = _thread;
            }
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
                }
            }
        }

        private static void ThreadMain(WindowOptions options, StartState startState)
        {
            IntPtr display = IntPtr.Zero;
            IntPtr window = IntPtr.Zero;
            IntPtr gc = IntPtr.Zero;
            IntPtr fontStruct = IntPtr.Zero;
            IntPtr eventBuffer = IntPtr.Zero;
            IntPtr atomDeleteWindow = IntPtr.Zero;
            try
            {
                display = XOpenDisplay(IntPtr.Zero);
                if (display == IntPtr.Zero)
                {
                    startState.ready.Set();
                    return;
                }

                var screen = XDefaultScreen(display);
                var root = XDefaultRootWindow(display);
                var black = XBlackPixel(display, screen);
                var white = XWhitePixel(display, screen);
                var width = options.width;
                var height = options.height;
                var displayWidth = XDisplayWidth(display, screen);
                var displayHeight = XDisplayHeight(display, screen);
                var x = displayWidth > width ? (displayWidth - width) / 2 : 20;
                var y = 80;

                window = XCreateSimpleWindow(
                    display, root, x, y, (uint)width, (uint)height, 1, black, white);
                if (window == IntPtr.Zero)
                {
                    startState.ready.Set();
                    return;
                }

                XStoreName(display, window, options.title);
                ConfigureWindowProperties(display, window, out atomDeleteWindow);
                var mask = ButtonPressMask | ExposureMask | StructureNotifyMask;
                XSelectInput(display, window, new IntPtr(mask));

                gc = XCreateGC(display, window, IntPtr.Zero, IntPtr.Zero);
                fontStruct = XLoadQueryFont(display, "fixed");
                if (fontStruct != IntPtr.Zero)
                {
                    var fontId = Marshal.ReadIntPtr(fontStruct, IntPtr.Size);
                    XSetFont(display, gc, fontId);
                }

                eventBuffer = Marshal.AllocHGlobal(192);
                lock (Sync)
                {
                    _windowHandle = window;
                }

                XMapRaised(display, window);
                XRaiseWindow(display, window);
                XFlush(display);
                startState.success = true;
                startState.ready.Set();

                var lastDrawnKey = string.Empty;
                var redraw = true;
                var userClosed = false;
                while (!_closeRequested && !userClosed)
                {
                    while (XPending(display) > 0)
                    {
                        XNextEvent(display, eventBuffer);
                        var type = Marshal.ReadInt32(eventBuffer, 0);
                        if (type == EventTypeButtonPress)
                        {
                            var mouseX = Marshal.ReadInt32(eventBuffer, 64);
                            var mouseY = Marshal.ReadInt32(eventBuffer, 68);
                            HandleClick(mouseX, mouseY, width, height);
                            redraw = true;
                        }
                        else if (type == EventTypeExpose)
                        {
                            redraw = true;
                        }
                        else if (type == EventTypeClientMessage)
                        {
                            var data0 = Marshal.ReadIntPtr(eventBuffer, 56);
                            if (data0 == atomDeleteWindow)
                            {
                                userClosed = true;
                                break;
                            }
                        }
                    }

                    if (userClosed || !AvatarBatchUploadService.IsUploading) break;

                    var status = GetStatusText();
                    var abortRequested = AvatarBatchUploadService.AbortRequested;
                    var immediateRequested = AvatarBatchUploadService.ImmediateAbortRequested;
                    var key = status + (abortRequested ? "1" : "0") + (immediateRequested ? "1" : "0");
                    if (redraw || !string.Equals(key, lastDrawnKey, StringComparison.Ordinal))
                    {
                        redraw = false;
                        lastDrawnKey = key;
                        DrawWindow(display, window, gc, fontStruct, black, white, width, height,
                            status, abortRequested, immediateRequested,
                            options.abortAfterText, options.abortImmediateText);
                        XFlush(display);
                    }

                    Thread.Sleep(50);
                }
            }
            catch (Exception)
            {
                try { startState.ready.Set(); }
                catch (Exception) { }
            }
            finally
            {
                try
                {
                    if (eventBuffer != IntPtr.Zero) Marshal.FreeHGlobal(eventBuffer);
                    if (fontStruct != IntPtr.Zero) XFreeFont(display, fontStruct);
                    if (gc != IntPtr.Zero) XFreeGC(display, gc);
                    if (window != IntPtr.Zero) XDestroyWindow(display, window);
                    if (display != IntPtr.Zero) XCloseDisplay(display);
                }
                catch (Exception) { }
                lock (Sync)
                {
                    _windowHandle = IntPtr.Zero;
                    if (_thread == Thread.CurrentThread) _thread = null;
                }
            }
        }

        private static void ConfigureWindowProperties(IntPtr display, IntPtr window, out IntPtr atomDeleteWindow)
        {
            var atomState = XInternAtom(display, "_NET_WM_STATE", false);
            var atomAbove = XInternAtom(display, "_NET_WM_STATE_ABOVE", false);
            if (atomState != IntPtr.Zero && atomAbove != IntPtr.Zero)
                SetAtomProperty(display, window, atomState, atomAbove);

            var atomType = XInternAtom(display, "_NET_WM_WINDOW_TYPE", false);
            var atomUtility = XInternAtom(display, "_NET_WM_WINDOW_TYPE_UTILITY", false);
            if (atomType != IntPtr.Zero && atomUtility != IntPtr.Zero)
                SetAtomProperty(display, window, atomType, atomUtility);

            atomDeleteWindow = XInternAtom(display, "WM_DELETE_WINDOW", false);
            var atomProtocols = XInternAtom(display, "WM_PROTOCOLS", false);
            if (atomProtocols != IntPtr.Zero && atomDeleteWindow != IntPtr.Zero)
                SetAtomProperty(display, window, atomProtocols, atomDeleteWindow);
        }

        private static void SetAtomProperty(IntPtr display, IntPtr window, IntPtr property, IntPtr atom)
        {
            var data = Marshal.AllocHGlobal(IntPtr.Size);
            try
            {
                Marshal.WriteIntPtr(data, atom);
                XChangeProperty(display, window, property, new IntPtr(XaAtom), 32, PropModeReplace, data, 1);
            }
            finally
            {
                Marshal.FreeHGlobal(data);
            }
        }

        private static void HandleClick(int x, int y, int width, int height)
        {
            if (!AvatarBatchUploadService.IsUploading) return;
            var contentWidth = Math.Max(40, width - Margin * 2);
            var buttonWidth = Math.Max(40, (contentWidth - Gap) / 2);
            var buttonY = Math.Max(30, height - Margin - ButtonHeight);
            if (y < buttonY || y >= buttonY + ButtonHeight) return;

            var leftX = Margin;
            var rightX = Margin + buttonWidth + Gap;
            if (x >= leftX && x < leftX + buttonWidth)
            {
                var abortRequested = AvatarBatchUploadService.AbortRequested;
                var immediateRequested = AvatarBatchUploadService.ImmediateAbortRequested;
                if (!abortRequested && !immediateRequested)
                    AvatarBatchUploadService.RequestAbortFromBackground(false);
            }
            else if (x >= rightX && x < rightX + buttonWidth)
            {
                if (!AvatarBatchUploadService.ImmediateAbortRequested)
                    AvatarBatchUploadService.RequestAbortFromBackground(true);
            }
        }

        private static void DrawWindow(
            IntPtr display,
            IntPtr window,
            IntPtr gc,
            IntPtr fontStruct,
            UIntPtr black,
            UIntPtr white,
            int width,
            int height,
            string status,
            bool abortRequested,
            bool immediateRequested,
            string abortAfterLabel,
            string abortImmediateLabel)
        {
            XClearWindow(display, window);
            XSetForeground(display, gc, ToNativePixel(black));

            var statusText = TruncateText(fontStruct, status, Math.Max(20, width - Margin * 2));
            XDrawString(display, window, gc, Margin, 26, statusText, statusText.Length);

            var contentWidth = Math.Max(40, width - Margin * 2);
            var buttonWidth = Math.Max(40, (contentWidth - Gap) / 2);
            var buttonY = Math.Max(30, height - Margin - ButtonHeight);
            var leftX = Margin;
            var rightX = Margin + buttonWidth + Gap;

            DrawButton(display, window, gc, fontStruct, leftX, buttonY, buttonWidth, ButtonHeight,
                abortAfterLabel, !abortRequested && !immediateRequested, black, white);
            DrawButton(display, window, gc, fontStruct, rightX, buttonY, buttonWidth, ButtonHeight,
                abortImmediateLabel, !immediateRequested, black, white);
        }

        private static void DrawButton(
            IntPtr display,
            IntPtr window,
            IntPtr gc,
            IntPtr fontStruct,
            int x,
            int y,
            int width,
            int height,
            string label,
            bool enabled,
            UIntPtr black,
            UIntPtr white)
        {
            XSetForeground(display, gc, ToNativePixel(white));
            XFillRectangle(display, window, gc, x + 1, y + 1, (uint)Math.Max(0, width - 2), (uint)Math.Max(0, height - 2));
            XSetForeground(display, gc, ToNativePixel(black));
            XDrawRectangle(display, window, gc, x, y, (uint)Math.Max(0, width - 1), (uint)Math.Max(0, height - 1));
            var text = TruncateText(fontStruct, enabled ? label : "(" + label + ")", Math.Max(10, width - 8));
            var textWidth = MeasureText(fontStruct, text);
            var textX = x + Math.Max(2, (width - textWidth) / 2);
            var textY = y + (height + 12) / 2;
            XDrawString(display, window, gc, textX, textY, text, text.Length);
        }

        private static int MeasureText(IntPtr fontStruct, string text)
        {
            if (fontStruct == IntPtr.Zero || string.IsNullOrEmpty(text)) return text.Length * 7;
            try { return XTextWidth(fontStruct, text, text.Length); }
            catch (Exception) { return text.Length * 7; }
        }

        private static string TruncateText(IntPtr fontStruct, string text, int maxWidth)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            if (MeasureText(fontStruct, text) <= maxWidth) return text;
            var length = text.Length;
            while (length > 1 && MeasureText(fontStruct, text.Substring(0, length)) > maxWidth - 8) length--;
            return text.Substring(0, length) + "...";
        }

        private static IntPtr ToNativePixel(UIntPtr pixel)
        {
            return new IntPtr(unchecked((long)pixel.ToUInt64()));
        }

        private static string GetStatusText()
        {
            var message = ToAscii(AvatarBatchUploadService.CurrentMessage ?? string.Empty);
            var avatar = ToAscii(AvatarBatchUploadService.CurrentAvatarName ?? string.Empty);
            return string.IsNullOrWhiteSpace(avatar) ? message : avatar + ": " + message;
        }

        private static string ToAsciiOrFallback(string text, string fallback)
        {
            if (string.IsNullOrEmpty(text)) return ToAscii(fallback);
            foreach (var character in text)
                if (character > 0x7F) return ToAscii(fallback);
            return text;
        }

        private static string ToAscii(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            var builder = new StringBuilder(text.Length);
            foreach (var character in text)
                builder.Append(character <= 0x7F && character >= 0x20 ? character : '?');
            return builder.ToString();
        }
    }
}
#endif
