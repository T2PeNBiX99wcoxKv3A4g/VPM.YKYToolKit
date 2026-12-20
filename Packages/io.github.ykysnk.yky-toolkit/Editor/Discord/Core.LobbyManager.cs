using System;
using System.Runtime.InteropServices;
using System.Text;
using JetBrains.Annotations;

// ReSharper disable MemberHidesStaticFromOuterClass

namespace io.github.ykysnk.ykyToolkit.Editor.Discord
{
    public partial class LobbyManager
    {
        public delegate void ConnectLobbyHandler(Result result, ref Lobby lobby);

        public delegate void ConnectLobbyWithActivitySecretHandler(Result result, ref Lobby lobby);

        public delegate void ConnectVoiceHandler(Result result);

        public delegate void CreateLobbyHandler(Result result, ref Lobby lobby);

        public delegate void DeleteLobbyHandler(Result result);

        public delegate void DisconnectLobbyHandler(Result result);

        public delegate void DisconnectVoiceHandler(Result result);

        public delegate void LobbyDeleteHandler(long lobbyId, uint reason);

        public delegate void LobbyMessageHandler(long lobbyId, long userId, byte[] data);

        public delegate void LobbyUpdateHandler(long lobbyId);

        public delegate void MemberConnectHandler(long lobbyId, long userId);

        public delegate void MemberDisconnectHandler(long lobbyId, long userId);

        public delegate void MemberUpdateHandler(long lobbyId, long userId);

        public delegate void NetworkMessageHandler(long lobbyId, long userId, byte channelId, byte[] data);

        public delegate void SearchHandler(Result result);

        public delegate void SendLobbyMessageHandler(Result result);

        public delegate void SpeakingHandler(long lobbyId, long userId, bool speaking);

        public delegate void UpdateLobbyHandler(Result result);

        public delegate void UpdateMemberHandler(Result result);

        private readonly IntPtr _methodsPtr;

        private object? _methodsStructure;

        internal LobbyManager(IntPtr ptr, IntPtr eventsPtr, ref FFIEvents events)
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

        public event LobbyUpdateHandler? OnLobbyUpdate;

        public event LobbyDeleteHandler? OnLobbyDelete;

        public event MemberConnectHandler? OnMemberConnect;

        public event MemberUpdateHandler? OnMemberUpdate;

        public event MemberDisconnectHandler? OnMemberDisconnect;

        public event LobbyMessageHandler? OnLobbyMessage;

        public event SpeakingHandler? OnSpeaking;

        public event NetworkMessageHandler? OnNetworkMessage;

        private void InitEvents(IntPtr eventsPtr, ref FFIEvents events)
        {
            events.OnLobbyUpdate = OnLobbyUpdateImpl;
            events.OnLobbyDelete = OnLobbyDeleteImpl;
            events.OnMemberConnect = OnMemberConnectImpl;
            events.OnMemberUpdate = OnMemberUpdateImpl;
            events.OnMemberDisconnect = OnMemberDisconnectImpl;
            events.OnLobbyMessage = OnLobbyMessageImpl;
            events.OnSpeaking = OnSpeakingImpl;
            events.OnNetworkMessage = OnNetworkMessageImpl;
            Marshal.StructureToPtr(events, eventsPtr, false);
        }

        public LobbyTransaction GetLobbyCreateTransaction()
        {
            var ret = new LobbyTransaction();
            var res = Methods.GetLobbyCreateTransaction(_methodsPtr, ref ret.MethodsPtr);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret;
        }

        public LobbyTransaction GetLobbyUpdateTransaction(long lobbyId)
        {
            var ret = new LobbyTransaction();
            var res = Methods.GetLobbyUpdateTransaction(_methodsPtr, lobbyId, ref ret.MethodsPtr);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret;
        }

        public LobbyMemberTransaction GetMemberUpdateTransaction(long lobbyId, long userId)
        {
            var ret = new LobbyMemberTransaction();
            var res = Methods.GetMemberUpdateTransaction(_methodsPtr, lobbyId, userId, ref ret.MethodsPtr);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret;
        }

        [MonoPInvokeCallback]
        private static void CreateLobbyCallbackImpl(IntPtr ptr, Result result, ref Lobby lobby)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (CreateLobbyHandler)h.Target;
            h.Free();
            callback(result, ref lobby);
        }

        public void CreateLobby(LobbyTransaction transaction, CreateLobbyHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.CreateLobby(_methodsPtr, transaction.MethodsPtr, GCHandle.ToIntPtr(wrapped), CreateLobbyCallbackImpl);
            transaction.MethodsPtr = IntPtr.Zero;
        }

        [MonoPInvokeCallback]
        private static void UpdateLobbyCallbackImpl(IntPtr ptr, Result result)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (UpdateLobbyHandler)h.Target;
            h.Free();
            callback(result);
        }

        public void UpdateLobby(long lobbyId, LobbyTransaction transaction, UpdateLobbyHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.UpdateLobby(_methodsPtr, lobbyId, transaction.MethodsPtr, GCHandle.ToIntPtr(wrapped),
                UpdateLobbyCallbackImpl);
            transaction.MethodsPtr = IntPtr.Zero;
        }

        [MonoPInvokeCallback]
        private static void DeleteLobbyCallbackImpl(IntPtr ptr, Result result)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (DeleteLobbyHandler)h.Target;
            h.Free();
            callback(result);
        }

        public void DeleteLobby(long lobbyId, DeleteLobbyHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.DeleteLobby(_methodsPtr, lobbyId, GCHandle.ToIntPtr(wrapped), DeleteLobbyCallbackImpl);
        }

        [MonoPInvokeCallback]
        private static void ConnectLobbyCallbackImpl(IntPtr ptr, Result result, ref Lobby lobby)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (ConnectLobbyHandler)h.Target;
            h.Free();
            callback(result, ref lobby);
        }

        public void ConnectLobby(long lobbyId, string secret, ConnectLobbyHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.ConnectLobby(_methodsPtr, lobbyId, secret, GCHandle.ToIntPtr(wrapped), ConnectLobbyCallbackImpl);
        }

        [MonoPInvokeCallback]
        private static void ConnectLobbyWithActivitySecretCallbackImpl(IntPtr ptr, Result result, ref Lobby lobby)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (ConnectLobbyWithActivitySecretHandler)h.Target;
            h.Free();
            callback(result, ref lobby);
        }

        public void ConnectLobbyWithActivitySecret(string activitySecret, ConnectLobbyWithActivitySecretHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.ConnectLobbyWithActivitySecret(_methodsPtr, activitySecret, GCHandle.ToIntPtr(wrapped),
                ConnectLobbyWithActivitySecretCallbackImpl);
        }

        [MonoPInvokeCallback]
        private static void DisconnectLobbyCallbackImpl(IntPtr ptr, Result result)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (DisconnectLobbyHandler)h.Target;
            h.Free();
            callback(result);
        }

        public void DisconnectLobby(long lobbyId, DisconnectLobbyHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.DisconnectLobby(_methodsPtr, lobbyId, GCHandle.ToIntPtr(wrapped), DisconnectLobbyCallbackImpl);
        }

        public Lobby GetLobby(long lobbyId)
        {
            var ret = new Lobby();
            var res = Methods.GetLobby(_methodsPtr, lobbyId, ref ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret;
        }

        public string GetLobbyActivitySecret(long lobbyId)
        {
            var ret = new StringBuilder(128);
            var res = Methods.GetLobbyActivitySecret(_methodsPtr, lobbyId, ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret.ToString();
        }

        public string GetLobbyMetadataValue(long lobbyId, string key)
        {
            var ret = new StringBuilder(4096);
            var res = Methods.GetLobbyMetadataValue(_methodsPtr, lobbyId, key, ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret.ToString();
        }

        public string GetLobbyMetadataKey(long lobbyId, int index)
        {
            var ret = new StringBuilder(256);
            var res = Methods.GetLobbyMetadataKey(_methodsPtr, lobbyId, index, ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret.ToString();
        }

        public int LobbyMetadataCount(long lobbyId)
        {
            var ret = 0;
            var res = Methods.LobbyMetadataCount(_methodsPtr, lobbyId, ref ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret;
        }

        public int MemberCount(long lobbyId)
        {
            var ret = 0;
            var res = Methods.MemberCount(_methodsPtr, lobbyId, ref ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret;
        }

        public long GetMemberUserId(long lobbyId, int index)
        {
            var ret = 0L;
            var res = Methods.GetMemberUserId(_methodsPtr, lobbyId, index, ref ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret;
        }

        public User GetMemberUser(long lobbyId, long userId)
        {
            var ret = new User();
            var res = Methods.GetMemberUser(_methodsPtr, lobbyId, userId, ref ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret;
        }

        public string GetMemberMetadataValue(long lobbyId, long userId, string key)
        {
            var ret = new StringBuilder(4096);
            var res = Methods.GetMemberMetadataValue(_methodsPtr, lobbyId, userId, key, ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret.ToString();
        }

        public string GetMemberMetadataKey(long lobbyId, long userId, int index)
        {
            var ret = new StringBuilder(256);
            var res = Methods.GetMemberMetadataKey(_methodsPtr, lobbyId, userId, index, ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret.ToString();
        }

        public int MemberMetadataCount(long lobbyId, long userId)
        {
            var ret = 0;
            var res = Methods.MemberMetadataCount(_methodsPtr, lobbyId, userId, ref ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret;
        }

        [MonoPInvokeCallback]
        private static void UpdateMemberCallbackImpl(IntPtr ptr, Result result)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (UpdateMemberHandler)h.Target;
            h.Free();
            callback(result);
        }

        public void UpdateMember(long lobbyId, long userId, LobbyMemberTransaction transaction,
            UpdateMemberHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.UpdateMember(_methodsPtr, lobbyId, userId, transaction.MethodsPtr, GCHandle.ToIntPtr(wrapped),
                UpdateMemberCallbackImpl);
            transaction.MethodsPtr = IntPtr.Zero;
        }

        [MonoPInvokeCallback]
        private static void SendLobbyMessageCallbackImpl(IntPtr ptr, Result result)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (SendLobbyMessageHandler)h.Target;
            h.Free();
            callback(result);
        }

        public void SendLobbyMessage(long lobbyId, byte[] data, SendLobbyMessageHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.SendLobbyMessage(_methodsPtr, lobbyId, data, data.Length, GCHandle.ToIntPtr(wrapped),
                SendLobbyMessageCallbackImpl);
        }

        public LobbySearchQuery GetSearchQuery()
        {
            var ret = new LobbySearchQuery();
            var res = Methods.GetSearchQuery(_methodsPtr, ref ret.MethodsPtr);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret;
        }

        [MonoPInvokeCallback]
        private static void SearchCallbackImpl(IntPtr ptr, Result result)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (SearchHandler)h.Target;
            h.Free();
            callback(result);
        }

        public void Search(LobbySearchQuery query, SearchHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.Search(_methodsPtr, query.MethodsPtr, GCHandle.ToIntPtr(wrapped), SearchCallbackImpl);
            query.MethodsPtr = IntPtr.Zero;
        }

        public int LobbyCount()
        {
            var ret = 0;
            Methods.LobbyCount(_methodsPtr, ref ret);
            return ret;
        }

        public long GetLobbyId(int index)
        {
            var ret = 0L;
            var res = Methods.GetLobbyId(_methodsPtr, index, ref ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret;
        }

        [MonoPInvokeCallback]
        private static void ConnectVoiceCallbackImpl(IntPtr ptr, Result result)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (ConnectVoiceHandler)h.Target;
            h.Free();
            callback(result);
        }

        public void ConnectVoice(long lobbyId, ConnectVoiceHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.ConnectVoice(_methodsPtr, lobbyId, GCHandle.ToIntPtr(wrapped), ConnectVoiceCallbackImpl);
        }

        [MonoPInvokeCallback]
        private static void DisconnectVoiceCallbackImpl(IntPtr ptr, Result result)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (DisconnectVoiceHandler)h.Target;
            h.Free();
            callback(result);
        }

        public void DisconnectVoice(long lobbyId, DisconnectVoiceHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.DisconnectVoice(_methodsPtr, lobbyId, GCHandle.ToIntPtr(wrapped), DisconnectVoiceCallbackImpl);
        }

        public void ConnectNetwork(long lobbyId)
        {
            var res = Methods.ConnectNetwork(_methodsPtr, lobbyId);
            if (res != Result.Ok)
                throw new ResultException(res);
        }

        public void DisconnectNetwork(long lobbyId)
        {
            var res = Methods.DisconnectNetwork(_methodsPtr, lobbyId);
            if (res != Result.Ok)
                throw new ResultException(res);
        }

        public void FlushNetwork()
        {
            var res = Methods.FlushNetwork(_methodsPtr);
            if (res != Result.Ok)
                throw new ResultException(res);
        }

        public void OpenNetworkChannel(long lobbyId, byte channelId, bool reliable)
        {
            var res = Methods.OpenNetworkChannel(_methodsPtr, lobbyId, channelId, reliable);
            if (res != Result.Ok)
                throw new ResultException(res);
        }

        public void SendNetworkMessage(long lobbyId, long userId, byte channelId, byte[] data)
        {
            var res = Methods.SendNetworkMessage(_methodsPtr, lobbyId, userId, channelId, data, data.Length);
            if (res != Result.Ok)
                throw new ResultException(res);
        }

        [MonoPInvokeCallback]
        private static void OnLobbyUpdateImpl(IntPtr ptr, long lobbyId)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var d = (Discord)h.Target;
            d.LobbyManagerInstance?.OnLobbyUpdate?.Invoke(lobbyId);
        }

        [MonoPInvokeCallback]
        private static void OnLobbyDeleteImpl(IntPtr ptr, long lobbyId, uint reason)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var d = (Discord)h.Target;
            d.LobbyManagerInstance?.OnLobbyDelete?.Invoke(lobbyId, reason);
        }

        [MonoPInvokeCallback]
        private static void OnMemberConnectImpl(IntPtr ptr, long lobbyId, long userId)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var d = (Discord)h.Target;
            d.LobbyManagerInstance?.OnMemberConnect?.Invoke(lobbyId, userId);
        }

        [MonoPInvokeCallback]
        private static void OnMemberUpdateImpl(IntPtr ptr, long lobbyId, long userId)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var d = (Discord)h.Target;
            d.LobbyManagerInstance?.OnMemberUpdate?.Invoke(lobbyId, userId);
        }

        [MonoPInvokeCallback]
        private static void OnMemberDisconnectImpl(IntPtr ptr, long lobbyId, long userId)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var d = (Discord)h.Target;
            d.LobbyManagerInstance?.OnMemberDisconnect?.Invoke(lobbyId, userId);
        }

        [MonoPInvokeCallback]
        private static void OnLobbyMessageImpl(IntPtr ptr, long lobbyId, long userId, IntPtr dataPtr, int dataLen)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var d = (Discord)h.Target;
            if (d.LobbyManagerInstance?.OnLobbyMessage == null) return;
            var data = new byte[dataLen];
            Marshal.Copy(dataPtr, data, 0, dataLen);
            d.LobbyManagerInstance.OnLobbyMessage(lobbyId, userId, data);
        }

        [MonoPInvokeCallback]
        private static void OnSpeakingImpl(IntPtr ptr, long lobbyId, long userId, bool speaking)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var d = (Discord)h.Target;
            d.LobbyManagerInstance?.OnSpeaking?.Invoke(lobbyId, userId, speaking);
        }

        [MonoPInvokeCallback]
        private static void OnNetworkMessageImpl(IntPtr ptr, long lobbyId, long userId, byte channelId, IntPtr dataPtr,
            int dataLen)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var d = (Discord)h.Target;
            if (d.LobbyManagerInstance?.OnNetworkMessage == null) return;
            var data = new byte[dataLen];
            Marshal.Copy(dataPtr, data, 0, dataLen);
            d.LobbyManagerInstance.OnNetworkMessage.Invoke(lobbyId, userId, channelId, data);
        }
    }
}
