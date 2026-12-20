using System;
using System.Runtime.InteropServices;
using System.Text;
using JetBrains.Annotations;

// ReSharper disable MemberHidesStaticFromOuterClass

namespace io.github.ykysnk.ykyToolkit.Editor.Discord
{
    public class VoiceManager
    {
        public delegate void SetInputModeHandler(Result result);

        public delegate void SettingsUpdateHandler();

        private readonly IntPtr _methodsPtr;

        private object? _methodsStructure;

        internal VoiceManager(IntPtr ptr, IntPtr eventsPtr, ref FFIEvents events)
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

        public event SettingsUpdateHandler? OnSettingsUpdate;

        private void InitEvents(IntPtr eventsPtr, ref FFIEvents events)
        {
            events.OnSettingsUpdate = OnSettingsUpdateImpl;
            Marshal.StructureToPtr(events, eventsPtr, false);
        }

        public InputMode GetInputMode()
        {
            var ret = new InputMode();
            var res = Methods.GetInputMode(_methodsPtr, ref ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret;
        }

        [MonoPInvokeCallback]
        private static void SetInputModeCallbackImpl(IntPtr ptr, Result result)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (SetInputModeHandler)h.Target;
            h.Free();
            callback(result);
        }

        public void SetInputMode(InputMode inputMode, SetInputModeHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.SetInputMode(_methodsPtr, inputMode, GCHandle.ToIntPtr(wrapped), SetInputModeCallbackImpl);
        }

        public bool IsSelfMute()
        {
            var ret = false;
            var res = Methods.IsSelfMute(_methodsPtr, ref ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret;
        }

        public void SetSelfMute(bool mute)
        {
            var res = Methods.SetSelfMute(_methodsPtr, mute);
            if (res != Result.Ok)
                throw new ResultException(res);
        }

        public bool IsSelfDeaf()
        {
            var ret = false;
            var res = Methods.IsSelfDeaf(_methodsPtr, ref ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret;
        }

        public void SetSelfDeaf(bool deaf)
        {
            var res = Methods.SetSelfDeaf(_methodsPtr, deaf);
            if (res != Result.Ok)
                throw new ResultException(res);
        }

        public bool IsLocalMute(long userId)
        {
            var ret = false;
            var res = Methods.IsLocalMute(_methodsPtr, userId, ref ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret;
        }

        public void SetLocalMute(long userId, bool mute)
        {
            var res = Methods.SetLocalMute(_methodsPtr, userId, mute);
            if (res != Result.Ok)
                throw new ResultException(res);
        }

        public byte GetLocalVolume(long userId)
        {
            var ret = new byte();
            var res = Methods.GetLocalVolume(_methodsPtr, userId, ref ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret;
        }

        public void SetLocalVolume(long userId, byte volume)
        {
            var res = Methods.SetLocalVolume(_methodsPtr, userId, volume);
            if (res != Result.Ok)
                throw new ResultException(res);
        }

        [MonoPInvokeCallback]
        private static void OnSettingsUpdateImpl(IntPtr ptr)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var d = (Discord)h.Target;
            d.VoiceManagerInstance?.OnSettingsUpdate?.Invoke();
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct FFIEvents
        {
            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void SettingsUpdateHandler(IntPtr ptr);

            internal SettingsUpdateHandler OnSettingsUpdate;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct FFIMethods
        {
            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result GetInputModeMethod(IntPtr methodsPtr, ref InputMode inputMode);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void SetInputModeCallback(IntPtr ptr, Result result);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void SetInputModeMethod(IntPtr methodsPtr, InputMode inputMode, IntPtr callbackData,
                SetInputModeCallback callback);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result IsSelfMuteMethod(IntPtr methodsPtr, ref bool mute);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result SetSelfMuteMethod(IntPtr methodsPtr, bool mute);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result IsSelfDeafMethod(IntPtr methodsPtr, ref bool deaf);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result SetSelfDeafMethod(IntPtr methodsPtr, bool deaf);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result IsLocalMuteMethod(IntPtr methodsPtr, long userId, ref bool mute);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result SetLocalMuteMethod(IntPtr methodsPtr, long userId, bool mute);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result GetLocalVolumeMethod(IntPtr methodsPtr, long userId, ref byte volume);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result SetLocalVolumeMethod(IntPtr methodsPtr, long userId, byte volume);

            internal GetInputModeMethod GetInputMode;

            internal SetInputModeMethod SetInputMode;

            internal IsSelfMuteMethod IsSelfMute;

            internal SetSelfMuteMethod SetSelfMute;

            internal IsSelfDeafMethod IsSelfDeaf;

            internal SetSelfDeafMethod SetSelfDeaf;

            internal IsLocalMuteMethod IsLocalMute;

            internal SetLocalMuteMethod SetLocalMute;

            internal GetLocalVolumeMethod GetLocalVolume;

            internal SetLocalVolumeMethod SetLocalVolume;
        }
    }
}
