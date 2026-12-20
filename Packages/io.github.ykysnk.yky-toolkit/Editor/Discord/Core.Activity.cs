using System;
using System.Runtime.InteropServices;
using System.Text;
using JetBrains.Annotations;

// ReSharper disable MemberHidesStaticFromOuterClass

namespace io.github.ykysnk.ykyToolkit.Editor.Discord
{
    public partial class ActivityManager
    {
        public delegate void AcceptInviteHandler(Result result);

        public delegate void ActivityInviteHandler(ActivityActionType type, ref User user, ref Activity activity);

        public delegate void ActivityJoinHandler(string secret);

        public delegate void ActivityJoinRequestHandler(ref User user);

        public delegate void ActivitySpectateHandler(string secret);

        public delegate void ClearActivityHandler(Result result);

        public delegate void SendInviteHandler(Result result);

        public delegate void SendRequestReplyHandler(Result result);

        public delegate void UpdateActivityHandler(Result result);

        private IntPtr _methodsPtr;

        private object? _methodsStructure;

        internal ActivityManager(IntPtr ptr, IntPtr eventsPtr, ref FFIEvents events)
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

        public event ActivityJoinHandler? OnActivityJoin;

        public event ActivitySpectateHandler? OnActivitySpectate;

        public event ActivityJoinRequestHandler? OnActivityJoinRequest;

        public event ActivityInviteHandler? OnActivityInvite;

        private void InitEvents(IntPtr eventsPtr, ref FFIEvents events)
        {
            events.OnActivityJoin = OnActivityJoinImpl;
            events.OnActivitySpectate = OnActivitySpectateImpl;
            events.OnActivityJoinRequest = OnActivityJoinRequestImpl;
            events.OnActivityInvite = OnActivityInviteImpl;
            Marshal.StructureToPtr(events, eventsPtr, false);
        }

        public void RegisterCommand(string? command)
        {
            var res = Methods.RegisterCommand(_methodsPtr, command);
            if (res != Result.Ok)
                throw new ResultException(res);
        }

        public void RegisterSteam(uint steamId)
        {
            var res = Methods.RegisterSteam(_methodsPtr, steamId);
            if (res != Result.Ok)
                throw new ResultException(res);
        }

        [MonoPInvokeCallback]
        private static void UpdateActivityCallbackImpl(IntPtr ptr, Result result)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (UpdateActivityHandler)h.Target;
            h.Free();
            callback(result);
        }

        public void UpdateActivity(Activity activity, UpdateActivityHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.UpdateActivity(_methodsPtr, ref activity, GCHandle.ToIntPtr(wrapped), UpdateActivityCallbackImpl);
        }

        [MonoPInvokeCallback]
        private static void ClearActivityCallbackImpl(IntPtr ptr, Result result)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (ClearActivityHandler)h.Target;
            h.Free();
            callback(result);
        }

        public void ClearActivity(ClearActivityHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.ClearActivity(_methodsPtr, GCHandle.ToIntPtr(wrapped), ClearActivityCallbackImpl);
        }

        [MonoPInvokeCallback]
        private static void SendRequestReplyCallbackImpl(IntPtr ptr, Result result)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (SendRequestReplyHandler)h.Target;
            h.Free();
            callback(result);
        }

        public void SendRequestReply(long userId, ActivityJoinRequestReply reply, SendRequestReplyHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.SendRequestReply(_methodsPtr, userId, reply, GCHandle.ToIntPtr(wrapped),
                SendRequestReplyCallbackImpl);
        }

        [MonoPInvokeCallback]
        private static void SendInviteCallbackImpl(IntPtr ptr, Result result)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (SendInviteHandler)h.Target;
            h.Free();
            callback(result);
        }

        public void SendInvite(long userId, ActivityActionType type, string content, SendInviteHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.SendInvite(_methodsPtr, userId, type, content, GCHandle.ToIntPtr(wrapped), SendInviteCallbackImpl);
        }

        [MonoPInvokeCallback]
        private static void AcceptInviteCallbackImpl(IntPtr ptr, Result result)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (AcceptInviteHandler)h.Target;
            h.Free();
            callback(result);
        }

        public void AcceptInvite(long userId, AcceptInviteHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.AcceptInvite(_methodsPtr, userId, GCHandle.ToIntPtr(wrapped), AcceptInviteCallbackImpl);
        }

        [MonoPInvokeCallback]
        private static void OnActivityJoinImpl(IntPtr ptr, string secret)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var d = (Discord)h.Target;
            d.ActivityManagerInstance?.OnActivityJoin?.Invoke(secret);
        }

        [MonoPInvokeCallback]
        private static void OnActivitySpectateImpl(IntPtr ptr, string secret)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var d = (Discord)h.Target;
            d.ActivityManagerInstance?.OnActivitySpectate?.Invoke(secret);
        }

        [MonoPInvokeCallback]
        private static void OnActivityJoinRequestImpl(IntPtr ptr, ref User user)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var d = (Discord)h.Target;
            d.ActivityManagerInstance?.OnActivityJoinRequest?.Invoke(ref user);
        }

        [MonoPInvokeCallback]
        private static void OnActivityInviteImpl(IntPtr ptr, ActivityActionType type, ref User user,
            ref Activity activity)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var d = (Discord)h.Target;
            d.ActivityManagerInstance?.OnActivityInvite?.Invoke(type, ref user, ref activity);
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct FFIEvents
        {
            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void ActivityJoinHandler(IntPtr ptr, [MarshalAs(UnmanagedType.LPStr)] string secret);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void ActivitySpectateHandler(IntPtr ptr, [MarshalAs(UnmanagedType.LPStr)] string secret);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void ActivityJoinRequestHandler(IntPtr ptr, ref User user);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void ActivityInviteHandler(IntPtr ptr, ActivityActionType type, ref User user,
                ref Activity activity);

            internal ActivityJoinHandler OnActivityJoin;

            internal ActivitySpectateHandler OnActivitySpectate;

            internal ActivityJoinRequestHandler OnActivityJoinRequest;

            internal ActivityInviteHandler OnActivityInvite;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct FFIMethods
        {
            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result RegisterCommandMethod(IntPtr methodsPtr,
                [MarshalAs(UnmanagedType.LPStr)] string? command);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result RegisterSteamMethod(IntPtr methodsPtr, uint steamId);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void UpdateActivityCallback(IntPtr ptr, Result result);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void UpdateActivityMethod(IntPtr methodsPtr, ref Activity activity, IntPtr callbackData,
                UpdateActivityCallback callback);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void ClearActivityCallback(IntPtr ptr, Result result);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void ClearActivityMethod(IntPtr methodsPtr, IntPtr callbackData,
                ClearActivityCallback callback);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void SendRequestReplyCallback(IntPtr ptr, Result result);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void SendRequestReplyMethod(IntPtr methodsPtr, long userId, ActivityJoinRequestReply reply,
                IntPtr callbackData, SendRequestReplyCallback callback);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void SendInviteCallback(IntPtr ptr, Result result);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void SendInviteMethod(IntPtr methodsPtr, long userId, ActivityActionType type,
                [MarshalAs(UnmanagedType.LPStr)] string content, IntPtr callbackData, SendInviteCallback callback);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void AcceptInviteCallback(IntPtr ptr, Result result);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void AcceptInviteMethod(IntPtr methodsPtr, long userId, IntPtr callbackData,
                AcceptInviteCallback callback);

            internal RegisterCommandMethod RegisterCommand;

            internal RegisterSteamMethod RegisterSteam;

            internal UpdateActivityMethod UpdateActivity;

            internal ClearActivityMethod ClearActivity;

            internal SendRequestReplyMethod SendRequestReply;

            internal SendInviteMethod SendInvite;

            internal AcceptInviteMethod AcceptInvite;
        }
    }

    public class RelationshipManager
    {
        public delegate bool FilterHandler(ref Relationship relationship);

        public delegate void RefreshHandler();

        public delegate void RelationshipUpdateHandler(ref Relationship relationship);

        private readonly IntPtr _methodsPtr;

        private object? _methodsStructure;

        internal RelationshipManager(IntPtr ptr, IntPtr eventsPtr, ref FFIEvents events)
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

        public event RefreshHandler? OnRefresh;

        public event RelationshipUpdateHandler? OnRelationshipUpdate;

        private void InitEvents(IntPtr eventsPtr, ref FFIEvents events)
        {
            events.OnRefresh = OnRefreshImpl;
            events.OnRelationshipUpdate = OnRelationshipUpdateImpl;
            Marshal.StructureToPtr(events, eventsPtr, false);
        }

        [MonoPInvokeCallback]
        private static bool FilterCallbackImpl(IntPtr ptr, ref Relationship relationship)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (FilterHandler)h.Target;
            return callback(ref relationship);
        }

        public void Filter(FilterHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.Filter(_methodsPtr, GCHandle.ToIntPtr(wrapped), FilterCallbackImpl);
            wrapped.Free();
        }

        public int Count()
        {
            var ret = 0;
            var res = Methods.Count(_methodsPtr, ref ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret;
        }

        public Relationship Get(long userId)
        {
            var ret = new Relationship();
            var res = Methods.Get(_methodsPtr, userId, ref ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret;
        }

        public Relationship GetAt(uint index)
        {
            var ret = new Relationship();
            var res = Methods.GetAt(_methodsPtr, index, ref ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret;
        }

        [MonoPInvokeCallback]
        private static void OnRefreshImpl(IntPtr ptr)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var d = (Discord)h.Target;
            d.RelationshipManagerInstance?.OnRefresh?.Invoke();
        }

        [MonoPInvokeCallback]
        private static void OnRelationshipUpdateImpl(IntPtr ptr, ref Relationship relationship)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var d = (Discord)h.Target;
            d.RelationshipManagerInstance?.OnRelationshipUpdate?.Invoke(ref relationship);
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct FFIEvents
        {
            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void RefreshHandler(IntPtr ptr);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void RelationshipUpdateHandler(IntPtr ptr, ref Relationship relationship);

            internal RefreshHandler OnRefresh;

            internal RelationshipUpdateHandler OnRelationshipUpdate;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct FFIMethods
        {
            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate bool FilterCallback(IntPtr ptr, ref Relationship relationship);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void FilterMethod(IntPtr methodsPtr, IntPtr callbackData, FilterCallback callback);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result CountMethod(IntPtr methodsPtr, ref int count);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result GetMethod(IntPtr methodsPtr, long userId, ref Relationship relationship);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result GetAtMethod(IntPtr methodsPtr, uint index, ref Relationship relationship);

            internal FilterMethod Filter;

            internal CountMethod Count;

            internal GetMethod Get;

            internal GetAtMethod GetAt;
        }
    }
}
