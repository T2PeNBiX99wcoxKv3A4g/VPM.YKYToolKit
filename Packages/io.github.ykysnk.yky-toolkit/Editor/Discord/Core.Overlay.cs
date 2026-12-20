using System;
using System.Runtime.InteropServices;
using System.Text;
using JetBrains.Annotations;

// ReSharper disable MemberHidesStaticFromOuterClass

namespace io.github.ykysnk.ykyToolkit.Editor.Discord
{
    public class OverlayManager
    {
        public delegate void OpenActivityInviteHandler(Result result);

        public delegate void OpenGuildInviteHandler(Result result);

        public delegate void OpenVoiceSettingsHandler(Result result);

        public delegate void SetImeCompositionRangeCallbackHandler(int from, int to, ref Rect bounds);

        public delegate void SetImeSelectionBoundsCallbackHandler(Rect anchor, Rect focus, bool isAnchorFirst);

        public delegate void SetLockedHandler(Result result);

        public delegate void ToggleHandler(bool locked);

        private readonly IntPtr _methodsPtr;

        private object? _methodsStructure;

        internal OverlayManager(IntPtr ptr, IntPtr eventsPtr, ref FFIEvents events)
        {
            if (eventsPtr == IntPtr.Zero)
                throw new ResultException(Result.InternalError);

            InitEvents(eventsPtr, ref events);
            _methodsPtr = ptr;
            if (_methodsPtr == IntPtr.Zero)
                throw new ResultException(Result.InternalError);
        }

        private FFIMethods Methods
        {
            get
            {
                _methodsStructure ??= Marshal.PtrToStructure(_methodsPtr, typeof(FFIMethods));
                return (FFIMethods)_methodsStructure;
            }
        }

        public event ToggleHandler? OnToggle;

        private void InitEvents(IntPtr eventsPtr, ref FFIEvents events)
        {
            events.OnToggle = OnToggleImpl;
            Marshal.StructureToPtr(events, eventsPtr, false);
        }

        public bool IsEnabled()
        {
            var ret = false;
            Methods.IsEnabled(_methodsPtr, ref ret);
            return ret;
        }

        public bool IsLocked()
        {
            var ret = false;
            Methods.IsLocked(_methodsPtr, ref ret);
            return ret;
        }

        [MonoPInvokeCallback]
        private static void SetLockedCallbackImpl(IntPtr ptr, Result result)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (SetLockedHandler)h.Target;
            h.Free();
            callback(result);
        }

        public void SetLocked(bool locked, SetLockedHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.SetLocked(_methodsPtr, locked, GCHandle.ToIntPtr(wrapped), SetLockedCallbackImpl);
        }

        [MonoPInvokeCallback]
        private static void OpenActivityInviteCallbackImpl(IntPtr ptr, Result result)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (OpenActivityInviteHandler)h.Target;
            h.Free();
            callback(result);
        }

        public void OpenActivityInvite(ActivityActionType type, OpenActivityInviteHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.OpenActivityInvite(_methodsPtr, type, GCHandle.ToIntPtr(wrapped), OpenActivityInviteCallbackImpl);
        }

        [MonoPInvokeCallback]
        private static void OpenGuildInviteCallbackImpl(IntPtr ptr, Result result)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (OpenGuildInviteHandler)h.Target;
            h.Free();
            callback(result);
        }

        public void OpenGuildInvite(string code, OpenGuildInviteHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.OpenGuildInvite(_methodsPtr, code, GCHandle.ToIntPtr(wrapped), OpenGuildInviteCallbackImpl);
        }

        [MonoPInvokeCallback]
        private static void OpenVoiceSettingsCallbackImpl(IntPtr ptr, Result result)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (OpenVoiceSettingsHandler)h.Target;
            h.Free();
            callback(result);
        }

        public void OpenVoiceSettings(OpenVoiceSettingsHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.OpenVoiceSettings(_methodsPtr, GCHandle.ToIntPtr(wrapped), OpenVoiceSettingsCallbackImpl);
        }

        public void InitDrawingDxgi(IntPtr swapchain, bool useMessageForwarding)
        {
            var res = Methods.InitDrawingDxgi(_methodsPtr, swapchain, useMessageForwarding);
            if (res != Result.Ok)
                throw new ResultException(res);
        }

        public void OnPresent()
        {
            Methods.OnPresent(_methodsPtr);
        }

        public void ForwardMessage(IntPtr message)
        {
            Methods.ForwardMessage(_methodsPtr, message);
        }

        public void KeyEvent(bool down, string keyCode, KeyVariant variant)
        {
            Methods.KeyEvent(_methodsPtr, down, keyCode, variant);
        }

        public void CharEvent(string character)
        {
            Methods.CharEvent(_methodsPtr, character);
        }

        public void MouseButtonEvent(byte down, int clickCount, MouseButton which, int x, int y)
        {
            Methods.MouseButtonEvent(_methodsPtr, down, clickCount, which, x, y);
        }

        public void MouseMotionEvent(int x, int y)
        {
            Methods.MouseMotionEvent(_methodsPtr, x, y);
        }

        public void ImeCommitText(string text)
        {
            Methods.ImeCommitText(_methodsPtr, text);
        }

        public void ImeSetComposition(string text, ImeUnderline underlines, int from, int to)
        {
            Methods.ImeSetComposition(_methodsPtr, text, ref underlines, from, to);
        }

        public void ImeCancelComposition()
        {
            Methods.ImeCancelComposition(_methodsPtr);
        }

        [MonoPInvokeCallback]
        private static void SetImeCompositionRangeCallbackCallbackImpl(IntPtr ptr, int from, int to, ref Rect bounds)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (SetImeCompositionRangeCallbackHandler)h.Target;
            h.Free();
            callback(from, to, ref bounds);
        }

        public void SetImeCompositionRangeCallback(SetImeCompositionRangeCallbackHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.SetImeCompositionRangeCallback(_methodsPtr, GCHandle.ToIntPtr(wrapped),
                SetImeCompositionRangeCallbackCallbackImpl);
        }

        [MonoPInvokeCallback]
        private static void SetImeSelectionBoundsCallbackCallbackImpl(IntPtr ptr, Rect anchor, Rect focus,
            bool isAnchorFirst)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (SetImeSelectionBoundsCallbackHandler)h.Target;
            h.Free();
            callback(anchor, focus, isAnchorFirst);
        }

        public void SetImeSelectionBoundsCallback(SetImeSelectionBoundsCallbackHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.SetImeSelectionBoundsCallback(_methodsPtr, GCHandle.ToIntPtr(wrapped),
                SetImeSelectionBoundsCallbackCallbackImpl);
        }

        public bool IsPointInsideClickZone(int x, int y) => Methods.IsPointInsideClickZone(_methodsPtr, x, y);

        [MonoPInvokeCallback]
        private static void OnToggleImpl(IntPtr ptr, bool locked)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var d = (Discord)h.Target;
            d.OverlayManagerInstance?.OnToggle?.Invoke(locked);
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct FFIEvents
        {
            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void ToggleHandler(IntPtr ptr, bool locked);

            internal ToggleHandler OnToggle;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct FFIMethods
        {
            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void IsEnabledMethod(IntPtr methodsPtr, ref bool enabled);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void IsLockedMethod(IntPtr methodsPtr, ref bool locked);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void SetLockedCallback(IntPtr ptr, Result result);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void SetLockedMethod(IntPtr methodsPtr, bool locked, IntPtr callbackData,
                SetLockedCallback callback);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void OpenActivityInviteCallback(IntPtr ptr, Result result);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void OpenActivityInviteMethod(IntPtr methodsPtr, ActivityActionType type,
                IntPtr callbackData, OpenActivityInviteCallback callback);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void OpenGuildInviteCallback(IntPtr ptr, Result result);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void OpenGuildInviteMethod(IntPtr methodsPtr, [MarshalAs(UnmanagedType.LPStr)] string code,
                IntPtr callbackData, OpenGuildInviteCallback callback);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void OpenVoiceSettingsCallback(IntPtr ptr, Result result);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void OpenVoiceSettingsMethod(IntPtr methodsPtr, IntPtr callbackData,
                OpenVoiceSettingsCallback callback);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result
                InitDrawingDxgiMethod(IntPtr methodsPtr, IntPtr swapchain, bool useMessageForwarding);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void OnPresentMethod(IntPtr methodsPtr);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void ForwardMessageMethod(IntPtr methodsPtr, IntPtr message);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void KeyEventMethod(IntPtr methodsPtr, bool down,
                [MarshalAs(UnmanagedType.LPStr)] string keyCode, KeyVariant variant);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void CharEventMethod(IntPtr methodsPtr, [MarshalAs(UnmanagedType.LPStr)] string character);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void MouseButtonEventMethod(IntPtr methodsPtr, byte down, int clickCount, MouseButton which,
                int x, int y);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void MouseMotionEventMethod(IntPtr methodsPtr, int x, int y);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void ImeCommitTextMethod(IntPtr methodsPtr, [MarshalAs(UnmanagedType.LPStr)] string text);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void ImeSetCompositionMethod(IntPtr methodsPtr,
                [MarshalAs(UnmanagedType.LPStr)] string text, ref ImeUnderline underlines, int from, int to);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void ImeCancelCompositionMethod(IntPtr methodsPtr);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void SetImeCompositionRangeCallbackCallback(IntPtr ptr, int from, int to, ref Rect bounds);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void SetImeCompositionRangeCallbackMethod(IntPtr methodsPtr, IntPtr callbackData,
                SetImeCompositionRangeCallbackCallback callback);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void SetImeSelectionBoundsCallbackCallback(IntPtr ptr, Rect anchor, Rect focus,
                bool isAnchorFirst);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void SetImeSelectionBoundsCallbackMethod(IntPtr methodsPtr, IntPtr callbackData,
                SetImeSelectionBoundsCallbackCallback callback);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate bool IsPointInsideClickZoneMethod(IntPtr methodsPtr, int x, int y);

            internal IsEnabledMethod IsEnabled;

            internal IsLockedMethod IsLocked;

            internal SetLockedMethod SetLocked;

            internal OpenActivityInviteMethod OpenActivityInvite;

            internal OpenGuildInviteMethod OpenGuildInvite;

            internal OpenVoiceSettingsMethod OpenVoiceSettings;

            internal InitDrawingDxgiMethod InitDrawingDxgi;

            internal OnPresentMethod OnPresent;

            internal ForwardMessageMethod ForwardMessage;

            internal KeyEventMethod KeyEvent;

            internal CharEventMethod CharEvent;

            internal MouseButtonEventMethod MouseButtonEvent;

            internal MouseMotionEventMethod MouseMotionEvent;

            internal ImeCommitTextMethod ImeCommitText;

            internal ImeSetCompositionMethod ImeSetComposition;

            internal ImeCancelCompositionMethod ImeCancelComposition;

            internal SetImeCompositionRangeCallbackMethod SetImeCompositionRangeCallback;

            internal SetImeSelectionBoundsCallbackMethod SetImeSelectionBoundsCallback;

            internal IsPointInsideClickZoneMethod IsPointInsideClickZone;
        }
    }
}
