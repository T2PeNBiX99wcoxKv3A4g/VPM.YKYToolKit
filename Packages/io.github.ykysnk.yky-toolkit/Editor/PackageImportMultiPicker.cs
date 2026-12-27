#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Multi-file picker for opening several .unitypackage files as tabs in the toolkit import window. Each selected
    ///     file goes through AssetDatabase.ImportPackage(..., interactive: true), which the import wizard patches turn
    ///     into one tab per package.
    /// </summary>
    internal static class PackageImportMultiPicker
    {
        private const int OFN_READONLY = 0x00000001;
        private const int OFN_HIDEREADONLY = 0x00000004;
        private const int OFN_NOCHANGEDIR = 0x00000008;
        private const int OFN_PATHMUSTEXIST = 0x00000800;
        private const int OFN_FILEMUSTEXIST = 0x00001000;
        private const int OFN_ALLOWMULTISELECT = 0x00000200;
        private const int OFN_EXPLORER = 0x00080000;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct OpenFileName
        {
            public int lStructSize;
            public IntPtr hwndOwner;
            public IntPtr hInstance;
            public string lpstrFilter;
            public string lpstrCustomFilter;
            public int nMaxCustFilter;
            public int nFilterIndex;
            public StringBuilder lpstrFile;
            public int nMaxFile;
            public IntPtr lpstrFileTitle;
            public int nMaxFileTitle;
            public string lpstrInitialDir;
            public string lpstrTitle;
            public int Flags;
            public short nFileOffset;
            public short nFileExtension;
            public string lpstrDefExt;
            public IntPtr lCustData;
            public IntPtr lpfnHook;
            public string lpTemplateName;
            public IntPtr pvReserved;
            public int dwReserved;
            public int FlagsEx;
        }

        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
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
            var buffer = new StringBuilder(65536);
            var dialog = new OpenFileName
            {
                lStructSize = Marshal.SizeOf(typeof(OpenFileName)),
                hwndOwner = GetForegroundWindow(),
                lpstrFilter = "Unity Package (*.unitypackage)\0*.unitypackage\0All Files (*.*)\0*.*\0\0",
                nFilterIndex = 1,
                lpstrFile = buffer,
                nMaxFile = buffer.Capacity,
                lpstrTitle = "Import Multiple Unity Packages",
                lpstrDefExt = "unitypackage",
                Flags = OFN_ALLOWMULTISELECT | OFN_EXPLORER | OFN_FILEMUSTEXIST | OFN_PATHMUSTEXIST |
                        OFN_HIDEREADONLY | OFN_NOCHANGEDIR
            };

            if (!GetOpenFileNameW(ref dialog)) return result;
            var parts = buffer.ToString().Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 1)
            {
                result.Add(parts[0]);
                return result;
            }

            var directory = parts[0];
            for (var i = 1; i < parts.Length; i++)
            {
                var file = parts[i];
                if (string.IsNullOrEmpty(file)) continue;
                result.Add(Path.IsPathRooted(file) ? file : Path.Combine(directory, file));
            }

            return result;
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
