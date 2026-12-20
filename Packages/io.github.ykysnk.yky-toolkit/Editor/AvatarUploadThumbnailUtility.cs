#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Imports, captures, clears and prepares the avatar thumbnail stored by <see cref="AvatarUploadSettings" />.
    ///     Imported and captured images are saved as real PNG assets inside the project's thumbnails folder.
    /// </summary>
    internal static partial class AvatarUploadThumbnailUtility
    {
        private const int CaptureWidth = 1200;
        private const int CaptureHeight = 900;
        private const string PostProcessLayerTypeName = "UnityEngine.Rendering.PostProcessing.PostProcessLayer";

        private static bool _warnedMissingPostProcessing;

    }
}
#endif
