#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using io.github.ykysnk.utils;
using UnityEditor;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Multi-file picker for opening several .unitypackage files as tabs in the toolkit import window. Each selected
    ///     file goes through AssetDatabase.ImportPackage(..., interactive: true), which the import wizard patches turn
    ///     into one tab per package.
    /// </summary>
    internal static class PackageImportMultiPicker
    {
        private const int OFN_HIDEREADONLY = 0x00000004;
        private const int OFN_NOCHANGEDIR = 0x00000008;
        private const int OFN_PATHMUSTEXIST = 0x00000800;
        private const int OFN_FILEMUSTEXIST = 0x00001000;
        private const int OFN_ALLOWMULTISELECT = 0x00000200;
        private const int OFN_EXPLORER = 0x00080000;
        private const int FileBufferChars = 65536;

        [StructLayout(LayoutKind.Sequential)]
        private struct OpenFileName
        {
            public int lStructSize;
            public IntPtr hwndOwner;
            public IntPtr hInstance;
            public IntPtr lpstrFilter;
            public IntPtr lpstrCustomFilter;
            public int nMaxCustFilter;
            public int nFilterIndex;
            public IntPtr lpstrFile;
            public int nMaxFile;
            public IntPtr lpstrFileTitle;
            public int nMaxFileTitle;
            public IntPtr lpstrInitialDir;
            public IntPtr lpstrTitle;
            public int Flags;
            public short nFileOffset;
            public short nFileExtension;
            public IntPtr lpstrDefExt;
            public IntPtr lCustData;
            public IntPtr lpfnHook;
            public IntPtr lpTemplateName;
            public IntPtr pvReserved;
            public int dwReserved;
            public int FlagsEx;
        }

        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        private static extern bool GetOpenFileNameW(ref OpenFileName openFileName);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [MenuItem("Tools/YKYToolkit/Import Multiple Packages...", false, Util.Three)]
        internal static void ImportMultiplePackages()
        {
            var paths = PickPackageFiles();
            if (paths.Count == 0) return;
            ImportPackages(paths);
        }

        internal static List<string> PickPackageFiles()
        {
            var result = new List<string>();
            var filterPtr = IntPtr.Zero;
            var titlePtr = IntPtr.Zero;
            var defExtPtr = IntPtr.Zero;
            var filePtr = IntPtr.Zero;
            try
            {
                filterPtr = AllocUtf16("Unity Package (*.unitypackage)\0*.unitypackage\0All Files (*.*)\0*.*\0\0",
                    true);
                titlePtr = AllocUtf16("Import Multiple Unity Packages", false);
                defExtPtr = AllocUtf16("unitypackage", false);
                filePtr = Marshal.AllocHGlobal(FileBufferChars * 2);
                Marshal.WriteInt16(filePtr, 0, 0);
                for (var i = 2; i < 64; i += 2) Marshal.WriteInt16(filePtr, i, 0);

                var dialog = new OpenFileName
                {
                    lStructSize = Marshal.SizeOf(typeof(OpenFileName)),
                    hwndOwner = GetForegroundWindow(),
                    lpstrFilter = filterPtr,
                    nFilterIndex = 1,
                    lpstrFile = filePtr,
                    nMaxFile = FileBufferChars,
                    lpstrTitle = titlePtr,
                    lpstrDefExt = defExtPtr,
                    Flags = OFN_ALLOWMULTISELECT | OFN_EXPLORER | OFN_FILEMUSTEXIST | OFN_PATHMUSTEXIST |
                            OFN_HIDEREADONLY | OFN_NOCHANGEDIR
                };

                if (!GetOpenFileNameW(ref dialog)) return result;

                var parts = new List<string>();
                var charOffset = 0;
                while (charOffset < FileBufferChars)
                {
                    var text = Marshal.PtrToStringUni(IntPtr.Add(filePtr, charOffset * 2));
                    if (string.IsNullOrEmpty(text)) break;
                    parts.Add(text);
                    charOffset += text.Length + 1;
                }

                if (parts.Count == 0) return result;
                if (parts.Count == 1)
                {
                    result.Add(parts[0]);
                    return result;
                }

                var directory = parts[0];
                for (var i = 1; i < parts.Count; i++)
                {
                    var file = parts[i];
                    if (string.IsNullOrEmpty(file)) continue;
                    result.Add(Path.IsPathRooted(file) ? file : Path.Combine(directory, file));
                }

                return result;
            }
            finally
            {
                if (filterPtr != IntPtr.Zero) Marshal.FreeHGlobal(filterPtr);
                if (titlePtr != IntPtr.Zero) Marshal.FreeHGlobal(titlePtr);
                if (defExtPtr != IntPtr.Zero) Marshal.FreeHGlobal(defExtPtr);
                if (filePtr != IntPtr.Zero) Marshal.FreeHGlobal(filePtr);
            }
        }

        private static IntPtr AllocUtf16(string text, bool doubleNullTerminate)
        {
            var chars = text.Length + (doubleNullTerminate ? 2 : 1);
            var ptr = Marshal.AllocHGlobal(chars * 2);
            for (var i = 0; i < text.Length; i++)
                Marshal.WriteInt16(ptr, i * 2, unchecked((short)text[i]));
            var terminator = text.Length;
            Marshal.WriteInt16(ptr, terminator * 2, 0);
            if (doubleNullTerminate) Marshal.WriteInt16(ptr, (terminator + 1) * 2, 0);
            return ptr;
        }

        internal static void ImportPackages(IEnumerable<string> paths)
        {
            foreach (var path in paths)
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) continue;
                try
                {
                    AssetDatabase.ImportPackage(path, true);
                }
                catch (Exception exception)
                {
                    Utils.LogWarning(nameof(PackageImportMultiPicker),
                        $"Could not open package '{path}': {exception.Message}");
                }
            }
        }
    }
}
#endif
