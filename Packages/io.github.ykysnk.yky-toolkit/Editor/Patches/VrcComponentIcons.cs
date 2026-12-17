using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor.Patches
{
    /// <summary>
    ///     Built-in VRChat component icons. The CC0 icon assets are provided by lilxyzw (lilEditorToolbox) and are bundled
    ///     in this package under <c>Editor/Icons/vrc-component-icons</c>, so the replacement works without lilEditorToolbox
    ///     installed. The Harmony patch itself lives in <see cref="ComponentIconPatches" />.
    /// </summary>
    internal static class VrcComponentIcons
    {
        private const string EnabledKey = "YKYToolkit/InspectorComponentIcons";
        private const string IconFolder = "Packages/io.github.ykysnk.yky-toolkit/Editor/Icons/vrc-component-icons/";
        private const string LilComponentIconManagerType = "jp.lilxyzw.editortoolbox.vrchat.ComponentIconManager";
        private const string LilComponentIconMethodName = "PrefixGetMiniThumbnail";
        private const string HarmonyId = "io.github.ykysnk.yky-toolkit.component-icons";

        /// <summary>VRChat component types mapped to the bundled CC0 icons.</summary>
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
        private static MethodInfo? _miniThumbnailTarget;
        private static MethodInfo? _lilPatchMethod;
        private static Harmony? _guardHarmony;
        private static bool _removedLilPatch;
        private static bool _guardScheduled;

        /// <summary>Whether the replacement is active; defaults to on and is stored per user.</summary>
        internal static bool InspectorIconsEnabled
        {
            get => EditorPrefs.GetBool(EnabledKey, true);
            set
            {
                if (InspectorIconsEnabled == value) return;
                EditorPrefs.SetBool(EnabledKey, value);
                ApplyLilEditorToolboxPatchGuard();
                InternalEditorUtility.RepaintAllViews();
            }
        }

        internal static void ResetSettings()
        {
            if (!InspectorIconsEnabled) InspectorIconsEnabled = true;
            else ApplyLilEditorToolboxPatchGuard();
        }

        /// <summary>Registers the Harmony instance used for restoring the lilEditorToolbox patch when toggled off.</summary>
        internal static void InitializePatchGuard(Harmony harmony)
        {
            _guardHarmony = harmony;
            _miniThumbnailTarget ??= FindMiniThumbnailTarget();
            ApplyLilEditorToolboxPatchGuard();

            // lilEditorToolbox applies its patch from its own InitializeOnLoadMethod. Run once more after the initial
            // load pass so whichever assembly initializes second still ends up with only one icon patch active.
            if (_guardScheduled) return;
            _guardScheduled = true;
            EditorApplication.delayCall += OnGuardDelayCall;
        }

        /// <summary>
        ///     Finds the bundled icon for a runtime component type, checking the exact type first and then its base types
        ///     so derived components inherit a mapping. Returns null when no mapping matches or its icon is missing.
        /// </summary>
        internal static Texture2D? FindIcon(Type componentType)
        {
            for (Type? type = componentType; type != null; type = type.BaseType)
            {
                if (!Files.TryGetValue(type.FullName ?? "", out var file)) continue;
                return Load(file);
            }

            return null;
        }

        private static void OnGuardDelayCall()
        {
            _guardScheduled = false;
            ApplyLilEditorToolboxPatchGuard();
        }

        /// <summary>
        ///     lilEditorToolbox patches the same <see cref="AssetPreview.GetMiniThumbnail(UnityEngine.Object)" /> method
        ///     and checks the call stack for every call. While this package replaces the VRChat icons, remove its patch;
        ///     restoring it when the option is turned off.
        /// </summary>
        private static void ApplyLilEditorToolboxPatchGuard()
        {
            try
            {
                var target = _miniThumbnailTarget ??= FindMiniThumbnailTarget();
                if (target == null) return;

                _lilPatchMethod ??= FindLilPatchMethod();
                if (_lilPatchMethod == null) return;

                var active = IsPatchActive(target, _lilPatchMethod);
                if (InspectorIconsEnabled)
                {
                    if (!active) return;
                    GetGuardHarmony().Unpatch(target, _lilPatchMethod);
                    _removedLilPatch = true;
                    InternalEditorUtility.RepaintAllViews();
                }
                else if (_removedLilPatch)
                {
                    if (!active)
                        GetGuardHarmony().Patch(target, postfix: new HarmonyMethod(_lilPatchMethod));
                    _removedLilPatch = false;
                    InternalEditorUtility.RepaintAllViews();
                }
            }
            catch (Exception e)
            {
                Utils.LogWarning(nameof(VrcComponentIcons),
                    $"Could not update the lilEditorToolbox component icon patch: {e.Message}");
            }
        }

        private static Harmony GetGuardHarmony() => _guardHarmony ??= new Harmony(HarmonyId);

        private static MethodInfo? FindMiniThumbnailTarget() =>
            typeof(AssetPreview).GetMethod(nameof(AssetPreview.GetMiniThumbnail),
                BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(UnityEngine.Object) }, null);

        private static MethodInfo? FindLilPatchMethod()
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    var type = assembly.GetType(LilComponentIconManagerType, false);
                    if (type == null) continue;
                    return type.GetMethod(LilComponentIconMethodName,
                        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                }
                catch (Exception)
                {
                    // Ignore assemblies that cannot be reflected over.
                }
            }

            return null;
        }

        private static bool IsPatchActive(MethodBase target, MethodInfo patchMethod)
        {
            var patches = Harmony.GetPatchInfo(target);
            if (patches == null) return false;

            foreach (var patch in patches.Postfixes)
                if (patch.PatchMethod == patchMethod)
                    return true;

            return false;
        }

        private static Texture2D? Load(string file)
        {
            if (Cache.TryGetValue(file, out var cached) && cached) return cached;
            var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(IconFolder + file);
            if (icon) Cache[file] = icon;
            return icon;
        }
    }
}
