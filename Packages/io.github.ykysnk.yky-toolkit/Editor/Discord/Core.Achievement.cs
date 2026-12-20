using System;
using System.Runtime.InteropServices;
using System.Text;
using JetBrains.Annotations;

// ReSharper disable MemberHidesStaticFromOuterClass

namespace io.github.ykysnk.ykyToolkit.Editor.Discord
{
    public class AchievementManager
    {
        public delegate void FetchUserAchievementsHandler(Result result);

        public delegate void SetUserAchievementHandler(Result result);

        public delegate void UserAchievementUpdateHandler(ref UserAchievement userAchievement);

        private readonly IntPtr _methodsPtr;

        private object? _methodsStructure;

        internal AchievementManager(IntPtr ptr, IntPtr eventsPtr, ref FFIEvents events)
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

        public event UserAchievementUpdateHandler? OnUserAchievementUpdate;

        private void InitEvents(IntPtr eventsPtr, ref FFIEvents events)
        {
            events.OnUserAchievementUpdate = OnUserAchievementUpdateImpl;
            Marshal.StructureToPtr(events, eventsPtr, false);
        }

        [MonoPInvokeCallback]
        private static void SetUserAchievementCallbackImpl(IntPtr ptr, Result result)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (SetUserAchievementHandler)h.Target;
            h.Free();
            callback(result);
        }

        public void SetUserAchievement(long achievementId, byte percentComplete, SetUserAchievementHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.SetUserAchievement(_methodsPtr, achievementId, percentComplete, GCHandle.ToIntPtr(wrapped),
                SetUserAchievementCallbackImpl);
        }

        [MonoPInvokeCallback]
        private static void FetchUserAchievementsCallbackImpl(IntPtr ptr, Result result)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (FetchUserAchievementsHandler)h.Target;
            h.Free();
            callback(result);
        }

        public void FetchUserAchievements(FetchUserAchievementsHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.FetchUserAchievements(_methodsPtr, GCHandle.ToIntPtr(wrapped), FetchUserAchievementsCallbackImpl);
        }

        public int CountUserAchievements()
        {
            var ret = 0;
            Methods.CountUserAchievements(_methodsPtr, ref ret);
            return ret;
        }

        public UserAchievement GetUserAchievement(long userAchievementId)
        {
            var ret = new UserAchievement();
            var res = Methods.GetUserAchievement(_methodsPtr, userAchievementId, ref ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret;
        }

        public UserAchievement GetUserAchievementAt(int index)
        {
            var ret = new UserAchievement();
            var res = Methods.GetUserAchievementAt(_methodsPtr, index, ref ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret;
        }

        [MonoPInvokeCallback]
        private static void OnUserAchievementUpdateImpl(IntPtr ptr, ref UserAchievement userAchievement)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var d = (Discord)h.Target;
            d.AchievementManagerInstance?.OnUserAchievementUpdate?.Invoke(ref userAchievement);
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct FFIEvents
        {
            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void UserAchievementUpdateHandler(IntPtr ptr, ref UserAchievement userAchievement);

            internal UserAchievementUpdateHandler OnUserAchievementUpdate;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct FFIMethods
        {
            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void SetUserAchievementCallback(IntPtr ptr, Result result);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void SetUserAchievementMethod(IntPtr methodsPtr, long achievementId, byte percentComplete,
                IntPtr callbackData, SetUserAchievementCallback callback);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void FetchUserAchievementsCallback(IntPtr ptr, Result result);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void FetchUserAchievementsMethod(IntPtr methodsPtr, IntPtr callbackData,
                FetchUserAchievementsCallback callback);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void CountUserAchievementsMethod(IntPtr methodsPtr, ref int count);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result GetUserAchievementMethod(IntPtr methodsPtr, long userAchievementId,
                ref UserAchievement userAchievement);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result GetUserAchievementAtMethod(IntPtr methodsPtr, int index,
                ref UserAchievement userAchievement);

            internal SetUserAchievementMethod SetUserAchievement;

            internal FetchUserAchievementsMethod FetchUserAchievements;

            internal CountUserAchievementsMethod CountUserAchievements;

            internal GetUserAchievementMethod GetUserAchievement;

            internal GetUserAchievementAtMethod GetUserAchievementAt;
        }
    }
}
