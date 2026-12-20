using System;
using System.Runtime.InteropServices;
using System.Text;
using JetBrains.Annotations;

// ReSharper disable MemberHidesStaticFromOuterClass

namespace io.github.ykysnk.ykyToolkit.Editor.Discord
{
    [PublicAPI]
    public class Discord : IDisposable
    {
        public delegate void SetLogHookHandler(LogLevel level, string message);

        private readonly IntPtr _achievementEventsPtr;

        private readonly IntPtr _activityEventsPtr;

        private readonly IntPtr _applicationEventsPtr;

        private readonly IntPtr _eventsPtr;

        private readonly IntPtr _imageEventsPtr;

        private readonly IntPtr _lobbyEventsPtr;

        private readonly IntPtr _methodsPtr;

        private readonly IntPtr _networkEventsPtr;

        private readonly IntPtr _overlayEventsPtr;

        private readonly IntPtr _relationshipEventsPtr;

        private readonly IntPtr _storageEventsPtr;

        private readonly IntPtr _storeEventsPtr;

        private readonly IntPtr _userEventsPtr;

        private readonly IntPtr _voiceEventsPtr;

        internal AchievementManager? AchievementManagerInstance;

        internal ActivityManager? ActivityManagerInstance;

        internal ApplicationManager? ApplicationManagerInstance;

        internal ImageManager? ImageManagerInstance;

        internal LobbyManager? LobbyManagerInstance;

        internal NetworkManager? NetworkManagerInstance;

        internal OverlayManager? OverlayManagerInstance;

        internal RelationshipManager? RelationshipManagerInstance;

        internal StorageManager? StorageManagerInstance;

        internal StoreManager? StoreManagerInstance;

        internal UserManager? UserManagerInstance;

        internal VoiceManager? VoiceManagerInstance;

        private AchievementManager.FFIEvents _achievementEvents;

        private ActivityManager.FFIEvents _activityEvents;

        private ApplicationManager.FFIEvents _applicationEvents;

        private ImageManager.FFIEvents _imageEvents;

        private LobbyManager.FFIEvents _lobbyEvents;

        private object? _methodsStructure;

        private NetworkManager.FFIEvents _networkEvents;

        private OverlayManager.FFIEvents _overlayEvents;

        private RelationshipManager.FFIEvents _relationshipEvents;

        private GCHandle _selfHandle;

        private GCHandle? _setLogHook;

        private StorageManager.FFIEvents _storageEvents;

        private StoreManager.FFIEvents _storeEvents;

        private UserManager.FFIEvents _userEvents;

        private VoiceManager.FFIEvents _voiceEvents;

        public Discord(long clientId, ulong flags)
        {
            FFICreateParams createParams;
            createParams.ClientId = clientId;
            createParams.Flags = flags;
            FFIEvents events = new();
            _eventsPtr = Marshal.AllocHGlobal(Marshal.SizeOf(events));
            createParams.Events = _eventsPtr;
            _selfHandle = GCHandle.Alloc(this);
            createParams.EventData = GCHandle.ToIntPtr(_selfHandle);
            _applicationEvents = new();
            _applicationEventsPtr = Marshal.AllocHGlobal(Marshal.SizeOf(_applicationEvents));
            createParams.ApplicationEvents = _applicationEventsPtr;
            createParams.ApplicationVersion = 1;
            _userEvents = new();
            _userEventsPtr = Marshal.AllocHGlobal(Marshal.SizeOf(_userEvents));
            createParams.UserEvents = _userEventsPtr;
            createParams.UserVersion = 1;
            _imageEvents = new();
            _imageEventsPtr = Marshal.AllocHGlobal(Marshal.SizeOf(_imageEvents));
            createParams.ImageEvents = _imageEventsPtr;
            createParams.ImageVersion = 1;
            _activityEvents = new();
            _activityEventsPtr = Marshal.AllocHGlobal(Marshal.SizeOf(_activityEvents));
            createParams.ActivityEvents = _activityEventsPtr;
            createParams.ActivityVersion = 1;
            _relationshipEvents = new();
            _relationshipEventsPtr = Marshal.AllocHGlobal(Marshal.SizeOf(_relationshipEvents));
            createParams.RelationshipEvents = _relationshipEventsPtr;
            createParams.RelationshipVersion = 1;
            _lobbyEvents = new();
            _lobbyEventsPtr = Marshal.AllocHGlobal(Marshal.SizeOf(_lobbyEvents));
            createParams.LobbyEvents = _lobbyEventsPtr;
            createParams.LobbyVersion = 1;
            _networkEvents = new();
            _networkEventsPtr = Marshal.AllocHGlobal(Marshal.SizeOf(_networkEvents));
            createParams.NetworkEvents = _networkEventsPtr;
            createParams.NetworkVersion = 1;
            _overlayEvents = new();
            _overlayEventsPtr = Marshal.AllocHGlobal(Marshal.SizeOf(_overlayEvents));
            createParams.OverlayEvents = _overlayEventsPtr;
            createParams.OverlayVersion = 2;
            _storageEvents = new();
            _storageEventsPtr = Marshal.AllocHGlobal(Marshal.SizeOf(_storageEvents));
            createParams.StorageEvents = _storageEventsPtr;
            createParams.StorageVersion = 1;
            _storeEvents = new();
            _storeEventsPtr = Marshal.AllocHGlobal(Marshal.SizeOf(_storeEvents));
            createParams.StoreEvents = _storeEventsPtr;
            createParams.StoreVersion = 1;
            _voiceEvents = new();
            _voiceEventsPtr = Marshal.AllocHGlobal(Marshal.SizeOf(_voiceEvents));
            createParams.VoiceEvents = _voiceEventsPtr;
            createParams.VoiceVersion = 1;
            _achievementEvents = new();
            _achievementEventsPtr = Marshal.AllocHGlobal(Marshal.SizeOf(_achievementEvents));
            createParams.AchievementEvents = _achievementEventsPtr;
            createParams.AchievementVersion = 1;
            InitEvents(_eventsPtr, ref events);
            var result = DiscordCreate(3, ref createParams, out _methodsPtr);
            if (result == Result.Ok) return;
            Dispose();
            throw new ResultException(result);
        }

        private FFIMethods Methods
        {
            get
            {
                _methodsStructure ??= Marshal.PtrToStructure(_methodsPtr, typeof(FFIMethods));
                return (FFIMethods)_methodsStructure;
            }
        }

        public void Dispose()
        {
            if (_methodsPtr != IntPtr.Zero)
                Methods.Destroy(_methodsPtr);

            _selfHandle.Free();
            Marshal.FreeHGlobal(_eventsPtr);
            Marshal.FreeHGlobal(_applicationEventsPtr);
            Marshal.FreeHGlobal(_userEventsPtr);
            Marshal.FreeHGlobal(_imageEventsPtr);
            Marshal.FreeHGlobal(_activityEventsPtr);
            Marshal.FreeHGlobal(_relationshipEventsPtr);
            Marshal.FreeHGlobal(_lobbyEventsPtr);
            Marshal.FreeHGlobal(_networkEventsPtr);
            Marshal.FreeHGlobal(_overlayEventsPtr);
            Marshal.FreeHGlobal(_storageEventsPtr);
            Marshal.FreeHGlobal(_storeEventsPtr);
            Marshal.FreeHGlobal(_voiceEventsPtr);
            Marshal.FreeHGlobal(_achievementEventsPtr);
            _setLogHook?.Free();
        }

        [DllImport(Constants.DllName, ExactSpelling = true, CallingConvention = CallingConvention.Winapi)]
        private static extern Result DiscordCreate(uint version, ref FFICreateParams createParams, out IntPtr manager);

        private void InitEvents(IntPtr eventsPtr, ref FFIEvents events)
        {
            Marshal.StructureToPtr(events, eventsPtr, false);
        }

        public void RunCallbacks()
        {
            var res = Methods.RunCallbacks(_methodsPtr);
            if (res != Result.Ok)
                throw new ResultException(res);
        }

        [MonoPInvokeCallback]
        private static void SetLogHookCallbackImpl(IntPtr ptr, LogLevel level, string message)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (SetLogHookHandler)h.Target;
            callback(level, message);
        }

        public void SetLogHook(LogLevel minLevel, SetLogHookHandler callback)
        {
            _setLogHook?.Free();
            _setLogHook = GCHandle.Alloc(callback);
            Methods.SetLogHook(_methodsPtr, minLevel, GCHandle.ToIntPtr(_setLogHook.Value), SetLogHookCallbackImpl);
        }

        public ApplicationManager GetApplicationManager()
        {
            ApplicationManagerInstance ??= new(
                Methods.GetApplicationManager(_methodsPtr),
                _applicationEventsPtr,
                ref _applicationEvents
            );
            return ApplicationManagerInstance;
        }

        public UserManager GetUserManager()
        {
            UserManagerInstance ??= new(
                Methods.GetUserManager(_methodsPtr),
                _userEventsPtr,
                ref _userEvents
            );
            return UserManagerInstance;
        }

        public ImageManager GetImageManager()
        {
            ImageManagerInstance ??= new(
                Methods.GetImageManager(_methodsPtr),
                _imageEventsPtr,
                ref _imageEvents
            );
            return ImageManagerInstance;
        }

        public ActivityManager GetActivityManager()
        {
            ActivityManagerInstance ??= new(
                Methods.GetActivityManager(_methodsPtr),
                _activityEventsPtr,
                ref _activityEvents
            );
            return ActivityManagerInstance;
        }

        public RelationshipManager GetRelationshipManager()
        {
            RelationshipManagerInstance ??= new(
                Methods.GetRelationshipManager(_methodsPtr),
                _relationshipEventsPtr,
                ref _relationshipEvents
            );
            return RelationshipManagerInstance;
        }

        public LobbyManager GetLobbyManager()
        {
            LobbyManagerInstance ??= new(
                Methods.GetLobbyManager(_methodsPtr),
                _lobbyEventsPtr,
                ref _lobbyEvents
            );
            return LobbyManagerInstance;
        }

        public NetworkManager GetNetworkManager()
        {
            NetworkManagerInstance ??= new(
                Methods.GetNetworkManager(_methodsPtr),
                _networkEventsPtr,
                ref _networkEvents
            );
            return NetworkManagerInstance;
        }

        public OverlayManager GetOverlayManager()
        {
            OverlayManagerInstance ??= new(
                Methods.GetOverlayManager(_methodsPtr),
                _overlayEventsPtr,
                ref _overlayEvents
            );
            return OverlayManagerInstance;
        }

        public StorageManager GetStorageManager()
        {
            StorageManagerInstance ??= new(
                Methods.GetStorageManager(_methodsPtr),
                _storageEventsPtr,
                ref _storageEvents
            );
            return StorageManagerInstance;
        }

        public StoreManager GetStoreManager()
        {
            StoreManagerInstance ??= new(
                Methods.GetStoreManager(_methodsPtr),
                _storeEventsPtr,
                ref _storeEvents
            );
            return StoreManagerInstance;
        }

        public VoiceManager GetVoiceManager()
        {
            VoiceManagerInstance ??= new(
                Methods.GetVoiceManager(_methodsPtr),
                _voiceEventsPtr,
                ref _voiceEvents
            );
            return VoiceManagerInstance;
        }

        public AchievementManager GetAchievementManager()
        {
            AchievementManagerInstance ??= new(
                Methods.GetAchievementManager(_methodsPtr),
                _achievementEventsPtr,
                ref _achievementEvents
            );
            return AchievementManagerInstance;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct FFIEvents
        {
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct FFIMethods
        {
            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void DestroyHandler(IntPtr methodsPtr);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result RunCallbacksMethod(IntPtr methodsPtr);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void SetLogHookCallback(IntPtr ptr, LogLevel level,
                [MarshalAs(UnmanagedType.LPStr)] string message);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void SetLogHookMethod(IntPtr methodsPtr, LogLevel minLevel, IntPtr callbackData,
                SetLogHookCallback callback);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate IntPtr GetApplicationManagerMethod(IntPtr discordPtr);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate IntPtr GetUserManagerMethod(IntPtr discordPtr);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate IntPtr GetImageManagerMethod(IntPtr discordPtr);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate IntPtr GetActivityManagerMethod(IntPtr discordPtr);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate IntPtr GetRelationshipManagerMethod(IntPtr discordPtr);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate IntPtr GetLobbyManagerMethod(IntPtr discordPtr);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate IntPtr GetNetworkManagerMethod(IntPtr discordPtr);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate IntPtr GetOverlayManagerMethod(IntPtr discordPtr);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate IntPtr GetStorageManagerMethod(IntPtr discordPtr);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate IntPtr GetStoreManagerMethod(IntPtr discordPtr);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate IntPtr GetVoiceManagerMethod(IntPtr discordPtr);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate IntPtr GetAchievementManagerMethod(IntPtr discordPtr);

            internal DestroyHandler Destroy;

            internal RunCallbacksMethod RunCallbacks;

            internal SetLogHookMethod SetLogHook;

            internal GetApplicationManagerMethod GetApplicationManager;

            internal GetUserManagerMethod GetUserManager;

            internal GetImageManagerMethod GetImageManager;

            internal GetActivityManagerMethod GetActivityManager;

            internal GetRelationshipManagerMethod GetRelationshipManager;

            internal GetLobbyManagerMethod GetLobbyManager;

            internal GetNetworkManagerMethod GetNetworkManager;

            internal GetOverlayManagerMethod GetOverlayManager;

            internal GetStorageManagerMethod GetStorageManager;

            internal GetStoreManagerMethod GetStoreManager;

            internal GetVoiceManagerMethod GetVoiceManager;

            internal GetAchievementManagerMethod GetAchievementManager;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct FFICreateParams
        {
            internal Int64 ClientId;

            internal UInt64 Flags;

            internal IntPtr Events;

            internal IntPtr EventData;

            internal IntPtr ApplicationEvents;

            internal UInt32 ApplicationVersion;

            internal IntPtr UserEvents;

            internal UInt32 UserVersion;

            internal IntPtr ImageEvents;

            internal UInt32 ImageVersion;

            internal IntPtr ActivityEvents;

            internal UInt32 ActivityVersion;

            internal IntPtr RelationshipEvents;

            internal UInt32 RelationshipVersion;

            internal IntPtr LobbyEvents;

            internal UInt32 LobbyVersion;

            internal IntPtr NetworkEvents;

            internal UInt32 NetworkVersion;

            internal IntPtr OverlayEvents;

            internal UInt32 OverlayVersion;

            internal IntPtr StorageEvents;

            internal UInt32 StorageVersion;

            internal IntPtr StoreEvents;

            internal UInt32 StoreVersion;

            internal IntPtr VoiceEvents;

            internal UInt32 VoiceVersion;

            internal IntPtr AchievementEvents;

            internal UInt32 AchievementVersion;
        }
    }

    internal class MonoPInvokeCallbackAttribute : Attribute
    {
    }
}
