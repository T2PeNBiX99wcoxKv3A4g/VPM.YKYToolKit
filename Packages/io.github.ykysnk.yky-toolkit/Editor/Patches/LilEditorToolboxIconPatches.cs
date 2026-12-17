#if YKYTOOLKIT_LILEDITORTOOLBOX
using System;
using System.Collections.Generic;
using io.github.ykysnk.utils.NonUdon;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor.Patches
{
    /// <summary>
    ///     Built-in VRChat component icons taken from the CC0 icons that lilEditorToolbox ships. The Harmony patch on
    ///     <see cref="AssetPreview.GetMiniThumbnail(UnityEngine.Object)" /> lives in <see cref="ComponentIconPatches" />
    ///     so user-configured replacements work even when this package is not installed.
    /// </summary>
    internal static class LilEditorToolboxIconPatches
    {
        private const string EnabledKey = "YKYToolkit/InspectorComponentIcons";
        private const string IconFolder = "Packages/jp.lilxyzw.editortoolbox/Editor/VRChat/Icons/";

        /// <summary>VRChat component types mapped to the icons lilEditorToolbox keeps for them.</summary>
        private static readonly Dictionary<string, string> Files = new()
        {
            {
                "VRC.SDKBase.VRC_AvatarDescriptor", "VRCAvatarDescriptor.png"
            },
            {
                "VRC.Dynamics.VRCConstraintBase", "VRCConstraint.png"
            },
            {
                "VRC.SDK3.Dynamics.Contact.Components.VRCContactReceiver", "VRCContactReceiver.png"
            },
            {
                "VRC.SDK3.Dynamics.Contact.Components.VRCContactSender", "VRCContactSender.png"
            },
            {
                "VRC.Dynamics.VRCPhysBoneBase", "VRCPhysBone.png"
            },
            {
                "VRC.Dynamics.VRCPhysBoneColliderBase", "VRCPhysBoneCollider.png"
            },
            {
                "VRC.Core.PipelineManager", "VRCPipelineManager.png"
            },
            {
                "VRC.SDKBase.VRCStation", "VRCStation.png"
            },
            {
                "VRC.SDK3.Avatars.Components.VRCHeadChop", "VRCHeadChop.png"
            },
            {
                "VRC.SDK3.Avatars.Components.VRCRaycast", "VRCRaycast.png"
            },
            {
                "VRC.SDK3.Avatars.Components.VRCSpatialAudioSource", "VRCSpatialAudioSource.png"
            }
        };

        private static readonly Dictionary<string, Texture2D> Cache = new();
        private static bool? _available;

        /// <summary>Whether the patch replaces the Inspector icons; defaults to on and is stored per user.</summary>
        internal static bool InspectorIconsEnabled
        {
            get => EditorPrefs.GetBool(EnabledKey, true);
            set
            {
                if (InspectorIconsEnabled == value) return;
                EditorPrefs.SetBool(EnabledKey, value);
                InternalEditorUtility.RepaintAllViews();
            }
        }

        internal static void ResetSettings() => InspectorIconsEnabled = true;

        /// <summary>
        ///     Finds the built-in icon for a runtime component type, checking the exact type first and then its base
        ///     types. The textures come from lilEditorToolbox, so the mapping stays off when that package is missing or
        ///     its editor types are renamed.
        /// </summary>
        internal static Texture2D? FindIcon(Type componentType)
        {
            if (!Available) return null;

            for (Type? type = componentType; type != null; type = type.BaseType)
            {
                if (!Files.TryGetValue(type.FullName ?? "", out var file)) continue;
                return Load(file);
            }

            return null;
        }

        private static bool Available =>
            _available ??= ReflectionUtils.FindType("jp.lilxyzw.editortoolbox.ComponentsDrawer") != null;

        private static Texture2D? Load(string file)
        {
            if (Cache.TryGetValue(file, out var cached) && cached) return cached;
            var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(IconFolder + file);
            if (icon) Cache[file] = icon;
            return icon;
        }
    }
}
#endif
