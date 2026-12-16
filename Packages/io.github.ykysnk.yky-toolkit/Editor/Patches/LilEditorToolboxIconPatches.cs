#if YKYTOOLKIT_LILEDITORTOOLBOX
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using io.github.ykysnk.utils.Editor.Patches;
using io.github.ykysnk.utils.NonUdon;
using JetBrains.Annotations;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using Object = UnityEngine.Object;

namespace io.github.ykysnk.ykyToolkit.Editor.Patches
{
    /// <summary>
    ///     Shows the VRChat component icons that lilEditorToolbox ships in the Inspector header. lilEditorToolbox only
    ///     replaces them inside its own Hierarchy component strip, so every other caller of
    ///     <see cref="AssetPreview.GetMiniThumbnail(Object)" /> still receives the generic script icon.
    /// </summary>
    internal sealed class LilEditorToolboxIconPatches : PatchLoader<LilEditorToolboxIconPatches>
    {
        private const string EnabledKey = "YKYToolkit/InspectorComponentIcons";

        public override string QualifiedName => "io.github.ykysnk.yky-toolkit.lil-editor-toolbox-icons";
        public override string DisplayName => "YKY Toolkit / lilEditorToolbox icons";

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

        public override void Load(Harmony harmony) => Run(ComponentIcons.Instance);

        /// <summary>
        ///     The textures come from lilEditorToolbox, so the group stays off when that package is missing or its
        ///     editor types are renamed.
        /// </summary>
        internal sealed class ComponentIcons : Patch<ComponentIcons>
        {
            private const string IconFolder = "Packages/jp.lilxyzw.editortoolbox/Editor/VRChat/Icons/";

            public override bool Enabled => ReflectionUtils.FindType("jp.lilxyzw.editortoolbox.ComponentsDrawer") != null;

            protected override void Execute(Harmony harmony)
            {
                // The group has nothing to apply by hand; the nested patch below does the work.
            }

            [UsedImplicitly]
            private sealed class MiniThumbnail : PatchMethod<MiniThumbnail>
            {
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

                public override MethodInfo? TargetMethod { get; } = typeof(AssetPreview).GetMethod(
                    nameof(AssetPreview.GetMiniThumbnail), BindingFlags.Public | BindingFlags.Static, null,
                    new[]
                    {
                        typeof(Object)
                    }, null);

                [UsedImplicitly]
                private static void Postfix(Object? obj, ref Texture2D __result)
                {
                    if (!InspectorIconsEnabled || obj == null) return;

                    // Components from the VRChat SDK derive from one of the mapped types, e.g. VRCPhysBone from
                    // VRCPhysBoneBase, so the whole base chain is checked.
                    for (var type = obj.GetType(); type != null; type = type.BaseType)
                    {
                        if (!Files.TryGetValue(type.FullName ?? "", out var file)) continue;
                        var icon = Load(file);
                        if (icon != null) __result = icon;
                        return;
                    }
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
    }
}
#endif