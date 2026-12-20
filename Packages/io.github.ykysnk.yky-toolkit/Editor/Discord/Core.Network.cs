using System;
using System.Runtime.InteropServices;
using System.Text;
using JetBrains.Annotations;

// ReSharper disable MemberHidesStaticFromOuterClass

namespace io.github.ykysnk.ykyToolkit.Editor.Discord
{
    public class NetworkManager
    {
        public delegate void MessageHandler(ulong peerId, byte channelId, byte[] data);

        public delegate void RouteUpdateHandler(string routeData);

        private readonly IntPtr _methodsPtr;

        private object? _methodsStructure;

        internal NetworkManager(IntPtr ptr, IntPtr eventsPtr, ref FFIEvents events)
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

        public event MessageHandler? OnMessage;

        public event RouteUpdateHandler? OnRouteUpdate;

        private void InitEvents(IntPtr eventsPtr, ref FFIEvents events)
        {
            events.OnMessage = OnMessageImpl;
            events.OnRouteUpdate = OnRouteUpdateImpl;
            Marshal.StructureToPtr(events, eventsPtr, false);
        }

        /// <summary>
        ///     Get the local peer ID for this process.
        /// </summary>
        public ulong GetPeerId()
        {
            var ret = 0UL;
            Methods.GetPeerId(_methodsPtr, ref ret);
            return ret;
        }

        /// <summary>
        ///     Send pending network messages.
        /// </summary>
        public void Flush()
        {
            var res = Methods.Flush(_methodsPtr);
            if (res != Result.Ok)
                throw new ResultException(res);
        }

        /// <summary>
        ///     Open a connection to a remote peer.
        /// </summary>
        public void OpenPeer(ulong peerId, string routeData)
        {
            var res = Methods.OpenPeer(_methodsPtr, peerId, routeData);
            if (res != Result.Ok)
                throw new ResultException(res);
        }

        /// <summary>
        ///     Update the route data for a connected peer.
        /// </summary>
        public void UpdatePeer(ulong peerId, string routeData)
        {
            var res = Methods.UpdatePeer(_methodsPtr, peerId, routeData);
            if (res != Result.Ok)
                throw new ResultException(res);
        }

        /// <summary>
        ///     Close the connection to a remote peer.
        /// </summary>
        public void ClosePeer(ulong peerId)
        {
            var res = Methods.ClosePeer(_methodsPtr, peerId);
            if (res != Result.Ok)
                throw new ResultException(res);
        }

        /// <summary>
        ///     Open a message channel to a connected peer.
        /// </summary>
        public void OpenChannel(ulong peerId, byte channelId, bool reliable)
        {
            var res = Methods.OpenChannel(_methodsPtr, peerId, channelId, reliable);
            if (res != Result.Ok)
                throw new ResultException(res);
        }

        /// <summary>
        ///     Close a message channel to a connected peer.
        /// </summary>
        public void CloseChannel(ulong peerId, byte channelId)
        {
            var res = Methods.CloseChannel(_methodsPtr, peerId, channelId);
            if (res != Result.Ok)
                throw new ResultException(res);
        }

        /// <summary>
        ///     Send a message to a connected peer over an opened message channel.
        /// </summary>
        public void SendMessage(ulong peerId, byte channelId, byte[] data)
        {
            var res = Methods.SendMessage(_methodsPtr, peerId, channelId, data, data.Length);
            if (res != Result.Ok)
                throw new ResultException(res);
        }

        [MonoPInvokeCallback]
        private static void OnMessageImpl(IntPtr ptr, ulong peerId, byte channelId, IntPtr dataPtr, int dataLen)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var d = (Discord)h.Target;
            if (d.NetworkManagerInstance?.OnMessage == null) return;
            var data = new byte[dataLen];
            Marshal.Copy(dataPtr, data, 0, dataLen);
            d.NetworkManagerInstance.OnMessage.Invoke(peerId, channelId, data);
        }

        [MonoPInvokeCallback]
        private static void OnRouteUpdateImpl(IntPtr ptr, string routeData)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var d = (Discord)h.Target;
            d.NetworkManagerInstance?.OnRouteUpdate?.Invoke(routeData);
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct FFIEvents
        {
            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void MessageHandler(IntPtr ptr, ulong peerId, byte channelId, IntPtr dataPtr, int dataLen);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void RouteUpdateHandler(IntPtr ptr, [MarshalAs(UnmanagedType.LPStr)] string routeData);

            internal MessageHandler OnMessage;

            internal RouteUpdateHandler OnRouteUpdate;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct FFIMethods
        {
            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void GetPeerIdMethod(IntPtr methodsPtr, ref ulong peerId);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result FlushMethod(IntPtr methodsPtr);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result OpenPeerMethod(IntPtr methodsPtr, ulong peerId,
                [MarshalAs(UnmanagedType.LPStr)] string routeData);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result UpdatePeerMethod(IntPtr methodsPtr, ulong peerId,
                [MarshalAs(UnmanagedType.LPStr)] string routeData);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result ClosePeerMethod(IntPtr methodsPtr, ulong peerId);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result OpenChannelMethod(IntPtr methodsPtr, ulong peerId, byte channelId, bool reliable);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result CloseChannelMethod(IntPtr methodsPtr, ulong peerId, byte channelId);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result SendMessageMethod(IntPtr methodsPtr, ulong peerId, byte channelId, byte[] data,
                int dataLen);

            internal GetPeerIdMethod GetPeerId;

            internal FlushMethod Flush;

            internal OpenPeerMethod OpenPeer;

            internal UpdatePeerMethod UpdatePeer;

            internal ClosePeerMethod ClosePeer;

            internal OpenChannelMethod OpenChannel;

            internal CloseChannelMethod CloseChannel;

            internal SendMessageMethod SendMessage;
        }
    }
}
