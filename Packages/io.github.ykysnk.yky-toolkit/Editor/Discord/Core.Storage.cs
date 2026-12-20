using System;
using System.Runtime.InteropServices;
using System.Text;
using JetBrains.Annotations;

// ReSharper disable MemberHidesStaticFromOuterClass

namespace io.github.ykysnk.ykyToolkit.Editor.Discord
{
    public partial class StorageManager
    {
        public delegate void ReadAsyncHandler(Result result, byte[] data);

        public delegate void ReadAsyncPartialHandler(Result result, byte[] data);

        public delegate void WriteAsyncHandler(Result result);

        private readonly IntPtr _methodsPtr;

        private object? _methodsStructure;

        internal StorageManager(IntPtr ptr, IntPtr eventsPtr, ref FFIEvents events)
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

        private void InitEvents(IntPtr eventsPtr, ref FFIEvents events)
        {
            Marshal.StructureToPtr(events, eventsPtr, false);
        }

        public uint Read(string name, byte[] data)
        {
            var ret = 0U;
            var res = Methods.Read(_methodsPtr, name, data, data.Length, ref ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret;
        }

        [MonoPInvokeCallback]
        private static void ReadAsyncCallbackImpl(IntPtr ptr, Result result, IntPtr dataPtr, int dataLen)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (ReadAsyncHandler)h.Target;
            h.Free();
            var data = new byte[dataLen];
            Marshal.Copy(dataPtr, data, 0, dataLen);
            callback(result, data);
        }

        public void ReadAsync(string name, ReadAsyncHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.ReadAsync(_methodsPtr, name, GCHandle.ToIntPtr(wrapped), ReadAsyncCallbackImpl);
        }

        [MonoPInvokeCallback]
        private static void ReadAsyncPartialCallbackImpl(IntPtr ptr, Result result, IntPtr dataPtr, int dataLen)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (ReadAsyncPartialHandler)h.Target;
            h.Free();
            var data = new byte[dataLen];
            Marshal.Copy(dataPtr, data, 0, dataLen);
            callback(result, data);
        }

        public void ReadAsyncPartial(string name, ulong offset, ulong length, ReadAsyncPartialHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.ReadAsyncPartial(_methodsPtr, name, offset, length, GCHandle.ToIntPtr(wrapped),
                ReadAsyncPartialCallbackImpl);
        }

        public void Write(string name, byte[] data)
        {
            var res = Methods.Write(_methodsPtr, name, data, data.Length);
            if (res != Result.Ok)
                throw new ResultException(res);
        }

        [MonoPInvokeCallback]
        private static void WriteAsyncCallbackImpl(IntPtr ptr, Result result)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (WriteAsyncHandler)h.Target;
            h.Free();
            callback(result);
        }

        public void WriteAsync(string name, byte[] data, WriteAsyncHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.WriteAsync(_methodsPtr, name, data, data.Length, GCHandle.ToIntPtr(wrapped), WriteAsyncCallbackImpl);
        }

        public void Delete(string name)
        {
            var res = Methods.Delete(_methodsPtr, name);
            if (res != Result.Ok)
                throw new ResultException(res);
        }

        public bool Exists(string name)
        {
            var ret = false;
            var res = Methods.Exists(_methodsPtr, name, ref ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret;
        }

        public int Count()
        {
            var ret = 0;
            Methods.Count(_methodsPtr, ref ret);
            return ret;
        }

        public FileStat Stat(string name)
        {
            var ret = new FileStat();
            var res = Methods.Stat(_methodsPtr, name, ref ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret;
        }

        public FileStat StatAt(int index)
        {
            var ret = new FileStat();
            var res = Methods.StatAt(_methodsPtr, index, ref ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret;
        }

        public string GetPath()
        {
            var ret = new StringBuilder(4096);
            var res = Methods.GetPath(_methodsPtr, ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret.ToString();
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct FFIEvents
        {
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct FFIMethods
        {
            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result ReadMethod(IntPtr methodsPtr, [MarshalAs(UnmanagedType.LPStr)] string name,
                byte[] data, int dataLen, ref uint read);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void ReadAsyncCallback(IntPtr ptr, Result result, IntPtr dataPtr, int dataLen);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void ReadAsyncMethod(IntPtr methodsPtr, [MarshalAs(UnmanagedType.LPStr)] string name,
                IntPtr callbackData, ReadAsyncCallback callback);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void ReadAsyncPartialCallback(IntPtr ptr, Result result, IntPtr dataPtr, int dataLen);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void ReadAsyncPartialMethod(IntPtr methodsPtr, [MarshalAs(UnmanagedType.LPStr)] string name,
                ulong offset, ulong length, IntPtr callbackData, ReadAsyncPartialCallback callback);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result WriteMethod(IntPtr methodsPtr, [MarshalAs(UnmanagedType.LPStr)] string name,
                byte[] data, int dataLen);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void WriteAsyncCallback(IntPtr ptr, Result result);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void WriteAsyncMethod(IntPtr methodsPtr, [MarshalAs(UnmanagedType.LPStr)] string name,
                byte[] data, int dataLen, IntPtr callbackData, WriteAsyncCallback callback);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result DeleteMethod(IntPtr methodsPtr, [MarshalAs(UnmanagedType.LPStr)] string name);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result ExistsMethod(IntPtr methodsPtr, [MarshalAs(UnmanagedType.LPStr)] string name,
                ref bool exists);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void CountMethod(IntPtr methodsPtr, ref int count);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result StatMethod(IntPtr methodsPtr, [MarshalAs(UnmanagedType.LPStr)] string name,
                ref FileStat stat);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result StatAtMethod(IntPtr methodsPtr, int index, ref FileStat stat);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result GetPathMethod(IntPtr methodsPtr, StringBuilder path);

            internal ReadMethod Read;

            internal ReadAsyncMethod ReadAsync;

            internal ReadAsyncPartialMethod ReadAsyncPartial;

            internal WriteMethod Write;

            internal WriteAsyncMethod WriteAsync;

            internal DeleteMethod Delete;

            internal ExistsMethod Exists;

            internal CountMethod Count;

            internal StatMethod Stat;

            internal StatAtMethod StatAt;

            internal GetPathMethod GetPath;
        }
    }

    public partial class StoreManager
    {
        public delegate void EntitlementCreateHandler(ref Entitlement entitlement);

        public delegate void EntitlementDeleteHandler(ref Entitlement entitlement);

        public delegate void FetchEntitlementsHandler(Result result);

        public delegate void FetchSkusHandler(Result result);

        public delegate void StartPurchaseHandler(Result result);

        private readonly IntPtr _methodsPtr;

        private object? _methodsStructure;

        internal StoreManager(IntPtr ptr, IntPtr eventsPtr, ref FFIEvents events)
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

        public event EntitlementCreateHandler? OnEntitlementCreate;

        public event EntitlementDeleteHandler? OnEntitlementDelete;

        private void InitEvents(IntPtr eventsPtr, ref FFIEvents events)
        {
            events.OnEntitlementCreate = OnEntitlementCreateImpl;
            events.OnEntitlementDelete = OnEntitlementDeleteImpl;
            Marshal.StructureToPtr(events, eventsPtr, false);
        }

        [MonoPInvokeCallback]
        private static void FetchSkusCallbackImpl(IntPtr ptr, Result result)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (FetchSkusHandler)h.Target;
            h.Free();
            callback(result);
        }

        public void FetchSkus(FetchSkusHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.FetchSkus(_methodsPtr, GCHandle.ToIntPtr(wrapped), FetchSkusCallbackImpl);
        }

        public int CountSkus()
        {
            var ret = 0;
            Methods.CountSkus(_methodsPtr, ref ret);
            return ret;
        }

        public Sku GetSku(long skuId)
        {
            var ret = new Sku();
            var res = Methods.GetSku(_methodsPtr, skuId, ref ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret;
        }

        public Sku GetSkuAt(int index)
        {
            var ret = new Sku();
            var res = Methods.GetSkuAt(_methodsPtr, index, ref ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret;
        }

        [MonoPInvokeCallback]
        private static void FetchEntitlementsCallbackImpl(IntPtr ptr, Result result)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (FetchEntitlementsHandler)h.Target;
            h.Free();
            callback(result);
        }

        public void FetchEntitlements(FetchEntitlementsHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.FetchEntitlements(_methodsPtr, GCHandle.ToIntPtr(wrapped), FetchEntitlementsCallbackImpl);
        }

        public int CountEntitlements()
        {
            var ret = 0;
            Methods.CountEntitlements(_methodsPtr, ref ret);
            return ret;
        }

        public Entitlement GetEntitlement(long entitlementId)
        {
            var ret = new Entitlement();
            var res = Methods.GetEntitlement(_methodsPtr, entitlementId, ref ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret;
        }

        public Entitlement GetEntitlementAt(int index)
        {
            var ret = new Entitlement();
            var res = Methods.GetEntitlementAt(_methodsPtr, index, ref ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret;
        }

        public bool HasSkuEntitlement(long skuId)
        {
            var ret = false;
            var res = Methods.HasSkuEntitlement(_methodsPtr, skuId, ref ret);
            if (res != Result.Ok)
                throw new ResultException(res);

            return ret;
        }

        [MonoPInvokeCallback]
        private static void StartPurchaseCallbackImpl(IntPtr ptr, Result result)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var callback = (StartPurchaseHandler)h.Target;
            h.Free();
            callback(result);
        }

        public void StartPurchase(long skuId, StartPurchaseHandler callback)
        {
            var wrapped = GCHandle.Alloc(callback);
            Methods.StartPurchase(_methodsPtr, skuId, GCHandle.ToIntPtr(wrapped), StartPurchaseCallbackImpl);
        }

        [MonoPInvokeCallback]
        private static void OnEntitlementCreateImpl(IntPtr ptr, ref Entitlement entitlement)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var d = (Discord)h.Target;
            d.StoreManagerInstance?.OnEntitlementCreate?.Invoke(ref entitlement);
        }

        [MonoPInvokeCallback]
        private static void OnEntitlementDeleteImpl(IntPtr ptr, ref Entitlement entitlement)
        {
            var h = GCHandle.FromIntPtr(ptr);
            var d = (Discord)h.Target;
            d.StoreManagerInstance?.OnEntitlementDelete?.Invoke(ref entitlement);
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct FFIEvents
        {
            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void EntitlementCreateHandler(IntPtr ptr, ref Entitlement entitlement);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void EntitlementDeleteHandler(IntPtr ptr, ref Entitlement entitlement);

            internal EntitlementCreateHandler OnEntitlementCreate;

            internal EntitlementDeleteHandler OnEntitlementDelete;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct FFIMethods
        {
            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void FetchSkusCallback(IntPtr ptr, Result result);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void FetchSkusMethod(IntPtr methodsPtr, IntPtr callbackData, FetchSkusCallback callback);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void CountSkusMethod(IntPtr methodsPtr, ref int count);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result GetSkuMethod(IntPtr methodsPtr, long skuId, ref Sku sku);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result GetSkuAtMethod(IntPtr methodsPtr, int index, ref Sku sku);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void FetchEntitlementsCallback(IntPtr ptr, Result result);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void FetchEntitlementsMethod(IntPtr methodsPtr, IntPtr callbackData,
                FetchEntitlementsCallback callback);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void CountEntitlementsMethod(IntPtr methodsPtr, ref int count);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result GetEntitlementMethod(IntPtr methodsPtr, long entitlementId,
                ref Entitlement entitlement);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result GetEntitlementAtMethod(IntPtr methodsPtr, int index, ref Entitlement entitlement);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result HasSkuEntitlementMethod(IntPtr methodsPtr, long skuId, ref bool hasEntitlement);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void StartPurchaseCallback(IntPtr ptr, Result result);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate void StartPurchaseMethod(IntPtr methodsPtr, long skuId, IntPtr callbackData,
                StartPurchaseCallback callback);

            internal FetchSkusMethod FetchSkus;

            internal CountSkusMethod CountSkus;

            internal GetSkuMethod GetSku;

            internal GetSkuAtMethod GetSkuAt;

            internal FetchEntitlementsMethod FetchEntitlements;

            internal CountEntitlementsMethod CountEntitlements;

            internal GetEntitlementMethod GetEntitlement;

            internal GetEntitlementAtMethod GetEntitlementAt;

            internal HasSkuEntitlementMethod HasSkuEntitlement;

            internal StartPurchaseMethod StartPurchase;
        }
    }
}
