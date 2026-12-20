#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Maintains the project-wide <see cref="AvatarUploadRegistry" /> asset and keeps each component's cached entry in
    ///     sync with the avatar root's <see cref="AvatarUploadSettings" /> values.
    /// </summary>
    [InitializeOnLoad]
    internal static partial class AvatarUploadRegistryStore
    {
        private static AvatarUploadRegistry? _cachedRegistry;
        private static AvatarUploadRegistry? _fallbackRegistry;
        private static bool _fallbackLogged;
        private static int _suppressDepth;
        private static bool _inRegistration;
        private static bool _changeNotificationScheduled;

        /// <summary>Raised on the editor tick after registry tags or cached entry data change.</summary>
        internal static event Action? Changed;

        static AvatarUploadRegistryStore()
        {
            EditorSceneManager.sceneSaved += OnSceneSaved;
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorApplication.delayCall += SyncLoadedScenesAfterLoad;
        }

    }
}
#endif
