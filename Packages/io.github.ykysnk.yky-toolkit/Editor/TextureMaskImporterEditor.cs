using System;
using System.IO;
using System.Linq;
using io.github.ykysnk.Localization.Editor;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Inspector UI for a <c>.ykymaskcontainer</c> asset. Four mask sources are packed into the R/G/B/A channels
    ///     of the generated <see cref="Texture2D" /> main object, with the same texture options as the layer
    ///     container. Edits are kept in a draft and only saved/reimported when Apply is pressed.
    /// </summary>
    [CustomEditor(typeof(TextureMaskImporter))]
    internal sealed class TextureMaskImporterEditor : TextureContainerImporterEditorBase
    {
        private static readonly string[] MaskFieldNames = { "rMask", "gMask", "bMask", "aMask" };
        private static readonly string[] InvertFieldNames = { "rInvert", "gInvert", "bInvert", "aInvert" };

        [SerializeField] private VisualTreeAsset? uxml;

        private TextureMaskData? _data;
        private readonly ObjectField?[] _maskFields = new ObjectField?[4];
        private readonly Toggle?[] _invertToggles = new Toggle?[4];

        protected override string ContainerPath => (target as TextureMaskImporter)?.assetPath ?? "";

        public override VisualElement CreateInspectorGUI()
        {
            var root = new VisualElement();
            if (uxml == null)
            {
                root.Add(new Label("TextureMaskInspector.uxml"));
                return root;
            }

            var tree = uxml.CloneTree();
            tree.style.flexGrow = 1;
            tree.UILocalize(false);
            YkyTheme.Apply(tree);
            root.Add(tree);

            for (var i = 0; i < 4; i++)
            {
                var index = i;
                var field = tree.Q<ObjectField>(MaskFieldNames[i]);
                var invert = tree.Q<Toggle>(InvertFieldNames[i]);
                _maskFields[i] = field;
                _invertToggles[i] = invert;
                if (field != null)
                {
                    field.objectType = typeof(Texture2D);
                    field.allowSceneObjects = false;
                    field.tooltip = "label.texture_mask.channel_tooltip".S();
                    field.RegisterValueChangedCallback(evt =>
                    {
                        var channel = ChannelAt(index);
                        if (channel == null) return;
                        var texture = evt.newValue as Texture2D;
                        if (IsContainerSource(texture))
                        {
                            SetStatus("label.texture_mask.error_container_source".S());
                            field.SetValueWithoutNotify(channel.ResolveTexture());
                            return;
                        }

                        channel.SetTexture(texture);
                        MarkDirty();
                    });
                }

                if (invert != null)
                {
                    invert.tooltip = "label.texture_mask.invert".S();
                    invert.RegisterValueChangedCallback(evt =>
                    {
                        var channel = ChannelAt(index);
                        if (channel == null) return;
                        channel.invert = evt.newValue;
                        MarkDirty();
                    });
                }
            }

            tree.Q<Button>("clearMasks").clicked += ClearMasks;
            InitializeSharedUI(root, tree);
            root.RegisterCallback<DragUpdatedEvent>(OnDragUpdated, TrickleDown.TrickleDown);
            root.RegisterCallback<DragPerformEvent>(OnDragPerform, TrickleDown.TrickleDown);

            LoadData();
            return root;
        }

        private TextureMaskChannel? ChannelAt(int index)
        {
            if (_data == null) return null;
            return index switch
            {
                0 => _data.r,
                1 => _data.g,
                2 => _data.b,
                3 => _data.a,
                _ => null
            };
        }

        private static bool IsContainerSource(Texture2D? texture) =>
            texture != null && (TextureContainerFile.IsContainer(texture) || TextureMaskFile.IsContainer(texture));

        private void OnDragUpdated(DragUpdatedEvent evt)
        {
            if (_data == null) return;
            if (!DragAndDrop.objectReferences.OfType<Texture2D>().Any(texture => !IsContainerSource(texture))) return;
            DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
            evt.StopPropagation();
        }

        private void OnDragPerform(DragPerformEvent evt)
        {
            if (_data == null) return;

            var textures = DragAndDrop.objectReferences.OfType<Texture2D>()
                .Where(texture => !IsContainerSource(texture)).ToArray();
            if (textures.Length == 0) return;
            DragAndDrop.AcceptDrag();

            var nextTexture = 0;
            for (var i = 0; i < 4 && nextTexture < textures.Length; i++)
            {
                var channel = ChannelAt(i);
                if (channel == null || channel.ResolveTexture() != null) continue;
                channel.SetTexture(textures[nextTexture++]);
            }

            if (nextTexture == 0) return;
            MarkDirty();
            RefreshChannels();
            evt.StopPropagation();
        }

        protected override void LoadData()
        {
            var path = ContainerPath;
            _data = string.IsNullOrEmpty(path) ? null : TextureMaskFile.Load(path);
            if (_data != null)
            {
                _data.r?.ResolveTexture();
                _data.g?.ResolveTexture();
                _data.b?.ResolveTexture();
                _data.a?.ResolveTexture();
            }

            RefreshChannels();
            BindOptions(_data?.options);
        }

        protected override void SaveData()
        {
            var path = CachedPath;
            if (_data == null || string.IsNullOrEmpty(path))
                throw new InvalidOperationException("The mask container is not loaded.");
            TextureMaskFile.Save(path, _data);
        }

        protected override byte[] BakePng()
        {
            if (_data == null) throw new InvalidOperationException("The mask container is not loaded.");
            return TextureContainerPngExporter.BakeTextureMaskPng(_data);
        }

        private void RefreshChannels()
        {
            if (_data == null) return;
            var channels = new[] { _data.r, _data.g, _data.b, _data.a };
            for (var i = 0; i < 4; i++)
            {
                _maskFields[i]?.SetValueWithoutNotify(channels[i]?.ResolveTexture());
                _invertToggles[i]?.SetValueWithoutNotify(channels[i]?.invert == true);
            }
        }

        private void ClearMasks()
        {
            if (_data == null) return;
            _data.r = new TextureMaskChannel();
            _data.g = new TextureMaskChannel();
            _data.b = new TextureMaskChannel();
            _data.a = new TextureMaskChannel();
            MarkDirty();
            RefreshChannels();
        }

        private static string GetCreateFolder()
        {
            var selectedPath = AssetDatabase.GetAssetPath(Selection.activeObject);
            if (!string.IsNullOrEmpty(selectedPath))
            {
                if (AssetDatabase.IsValidFolder(selectedPath)) return selectedPath;
                var directory = Path.GetDirectoryName(selectedPath)?.Replace('\\', '/') ?? "";
                if (directory.Length > 0 && AssetDatabase.IsValidFolder(directory)) return directory;
            }

            return "Assets";
        }

        [MenuItem("Assets/Create/YKYToolkit/Mask Texture Container", false, 0)]
        private static void CreateContainer()
        {
            var path = AssetDatabase.GenerateUniqueAssetPath(
                GetCreateFolder() + "/New Mask Texture Container" + TextureMaskFile.Extension);
            try
            {
                TextureMaskFile.Save(path, new TextureMaskData());
            }
            catch (Exception e)
            {
                Utils.LogError(nameof(TextureMaskImporterEditor),
                    $"Failed to create the mask container: {e.Message}\n{e.StackTrace}");
                return;
            }

            AssetDatabase.Refresh();
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (texture == null) return;
            Selection.activeObject = texture;
            EditorGUIUtility.PingObject(texture);
        }
    }
}
