using System;
using System.Runtime.InteropServices;
using System.Text;
using JetBrains.Annotations;

// ReSharper disable MemberHidesStaticFromOuterClass

namespace io.github.ykysnk.ykyToolkit.Editor.Discord
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    public struct LobbyTransaction
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct FFIMethods
        {
            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result SetTypeMethod(IntPtr methodsPtr, LobbyType type);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result SetOwnerMethod(IntPtr methodsPtr, long ownerId);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result SetCapacityMethod(IntPtr methodsPtr, uint capacity);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result SetMetadataMethod(IntPtr methodsPtr, [MarshalAs(UnmanagedType.LPStr)] string key,
                [MarshalAs(UnmanagedType.LPStr)] string value);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result DeleteMetadataMethod(IntPtr methodsPtr, [MarshalAs(UnmanagedType.LPStr)] string key);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result SetLockedMethod(IntPtr methodsPtr, bool locked);

            internal SetTypeMethod SetType;

            internal SetOwnerMethod SetOwner;

            internal SetCapacityMethod SetCapacity;

            internal SetMetadataMethod SetMetadata;

            internal DeleteMetadataMethod DeleteMetadata;

            internal SetLockedMethod SetLocked;
        }

        internal IntPtr MethodsPtr;

        internal Object MethodsStructure;

        private FFIMethods Methods
        {
            get
            {
                MethodsStructure ??= Marshal.PtrToStructure(MethodsPtr, typeof(FFIMethods));
                return (FFIMethods)MethodsStructure;
            }
        }

        public void SetType(LobbyType type)
        {
            if (MethodsPtr != IntPtr.Zero)
            {
                var res = Methods.SetType(MethodsPtr, type);
                if (res != Result.Ok)
                    throw new ResultException(res);
            }
        }

        public void SetOwner(long ownerId)
        {
            if (MethodsPtr != IntPtr.Zero)
            {
                var res = Methods.SetOwner(MethodsPtr, ownerId);
                if (res != Result.Ok)
                    throw new ResultException(res);
            }
        }

        public void SetCapacity(uint capacity)
        {
            if (MethodsPtr != IntPtr.Zero)
            {
                var res = Methods.SetCapacity(MethodsPtr, capacity);
                if (res != Result.Ok)
                    throw new ResultException(res);
            }
        }

        public void SetMetadata(string key, string value)
        {
            if (MethodsPtr != IntPtr.Zero)
            {
                var res = Methods.SetMetadata(MethodsPtr, key, value);
                if (res != Result.Ok)
                    throw new ResultException(res);
            }
        }

        public void DeleteMetadata(string key)
        {
            if (MethodsPtr != IntPtr.Zero)
            {
                var res = Methods.DeleteMetadata(MethodsPtr, key);
                if (res != Result.Ok)
                    throw new ResultException(res);
            }
        }

        public void SetLocked(bool locked)
        {
            if (MethodsPtr != IntPtr.Zero)
            {
                var res = Methods.SetLocked(MethodsPtr, locked);
                if (res != Result.Ok)
                    throw new ResultException(res);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    public struct LobbyMemberTransaction
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct FFIMethods
        {
            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result SetMetadataMethod(IntPtr methodsPtr, [MarshalAs(UnmanagedType.LPStr)] string key,
                [MarshalAs(UnmanagedType.LPStr)] string value);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result DeleteMetadataMethod(IntPtr methodsPtr, [MarshalAs(UnmanagedType.LPStr)] string key);

            internal SetMetadataMethod SetMetadata;

            internal DeleteMetadataMethod DeleteMetadata;
        }

        internal IntPtr MethodsPtr;

        internal Object MethodsStructure;

        private FFIMethods Methods
        {
            get
            {
                MethodsStructure ??= Marshal.PtrToStructure(MethodsPtr, typeof(FFIMethods));
                return (FFIMethods)MethodsStructure;
            }
        }

        public void SetMetadata(string key, string value)
        {
            if (MethodsPtr == IntPtr.Zero) return;
            var res = Methods.SetMetadata(MethodsPtr, key, value);
            if (res != Result.Ok)
                throw new ResultException(res);
        }

        public void DeleteMetadata(string key)
        {
            if (MethodsPtr != IntPtr.Zero)
            {
                var res = Methods.DeleteMetadata(MethodsPtr, key);
                if (res != Result.Ok)
                    throw new ResultException(res);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    public struct LobbySearchQuery
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct FFIMethods
        {
            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result FilterMethod(IntPtr methodsPtr, [MarshalAs(UnmanagedType.LPStr)] string key,
                LobbySearchComparison comparison, LobbySearchCast cast, [MarshalAs(UnmanagedType.LPStr)] string value);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result SortMethod(IntPtr methodsPtr, [MarshalAs(UnmanagedType.LPStr)] string key,
                LobbySearchCast cast, [MarshalAs(UnmanagedType.LPStr)] string value);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result LimitMethod(IntPtr methodsPtr, uint limit);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            internal delegate Result DistanceMethod(IntPtr methodsPtr, LobbySearchDistance distance);

            internal FilterMethod Filter;

            internal SortMethod Sort;

            internal LimitMethod Limit;

            internal DistanceMethod Distance;
        }

        internal IntPtr MethodsPtr;

        internal Object MethodsStructure;

        private FFIMethods Methods
        {
            get
            {
                MethodsStructure ??= Marshal.PtrToStructure(MethodsPtr, typeof(FFIMethods));
                return (FFIMethods)MethodsStructure;
            }
        }

        public void Filter(string key, LobbySearchComparison comparison, LobbySearchCast cast, string value)
        {
            if (MethodsPtr == IntPtr.Zero) return;
            var res = Methods.Filter(MethodsPtr, key, comparison, cast, value);
            if (res != Result.Ok)
                throw new ResultException(res);
        }

        public void Sort(string key, LobbySearchCast cast, string value)
        {
            if (MethodsPtr == IntPtr.Zero) return;
            var res = Methods.Sort(MethodsPtr, key, cast, value);
            if (res != Result.Ok)
                throw new ResultException(res);
        }

        public void Limit(uint limit)
        {
            if (MethodsPtr != IntPtr.Zero)
            {
                var res = Methods.Limit(MethodsPtr, limit);
                if (res != Result.Ok)
                    throw new ResultException(res);
            }
        }

        public void Distance(LobbySearchDistance distance)
        {
            if (MethodsPtr != IntPtr.Zero)
            {
                var res = Methods.Distance(MethodsPtr, distance);
                if (res != Result.Ok)
                    throw new ResultException(res);
            }
        }
    }

    public class ResultException : Exception
    {
        [PublicAPI] public readonly Result Result;

        public ResultException(Result result) : base(result.ToString())
        {
        }
    }
}
