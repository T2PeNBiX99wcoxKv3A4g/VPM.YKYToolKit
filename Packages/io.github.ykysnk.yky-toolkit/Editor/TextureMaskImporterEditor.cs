using System;
using System.IO;
using System.Linq;
using io.github.ykysnk.Localization.Editor;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Inspector UI for a <c>.ykymaskcontainer</c> asset. Four mask sources are packed into the R/G/B/A channels
    ///     of the generated <see cref="Texture2D" /> main object, with the same size and texture options as the
    ///     layer texture container.
    /// </summary>
    [CustomEditor(typeof(TextureMaskImporter))]
    internal sealed class TextureMaskImporterEditor : ScriptedImporterEditor
    {
        private const string UxmlPath = "Packages/io.github.ykysnk.yky-toolkit/Editor/TextureMaskInspector.uxml";
        private static readonly string[] MaskFieldNames = { "rMask", "gMask", "bMask", "aMask" };
        private static readonly string[] InvertFieldNames = { "rInvert", "gInvert", "bInvert", "aInvert" };

        private TextureMaskData? _data;
        private readonly ObjectField?[] _maskFields = new ObjectField?[4];
        private readonly Toggle?[] _invertToggles = new Toggle?[4];
        private Label? _status;
        private Label? _containerPathLabel;
        private Image? _preview;
        private Button? _pingTexture;
        private IntegerField? _widthField;
        private IntegerField? _heightField;
        private Toggle? _sRGBColorToggle;
        private Toggle? _alphaIsTransparencyToggle;
        private Toggle? _mipmapsToggle;
        private EnumField? _wrapModeField;
        private EnumField? _filterModeField;
        private SliderInt? _anisoLevelField;
        private EnumField? _compressionField;
        private EnumField? _compressionQualityField;
        private bool _applyScheduled;
        private double _applyAt;

        private string ContainerPath => (target as TextureMaskImporter)?.assetPath ?? "";
        public override bool showImportedObject => false;
        protected override bool needsApplyRevert => false;

        public override void OnInspectorGUI()
        {
            // The UI is built in CreateInspectorGUI; ScriptedImporterEditor still requires the revert/apply pass.
            ApplyRevertGUI();
        }

        public override VisualElement CreateInspectorGUI()
        {
            var root = new VisualElement();
            var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(UxmlPath);
            if (uxml == null)
            {
                root.Add(new Label(UxmlPath));
                return root;
            }

            var tree = uxml.CloneTree();
            tree.style.flexGrow = 1;
            tree.UILocalize(false);
            YkyTheme.Apply(tree);
            root.Add(tree);

            _status = tree.Q<Label>("status");
            _containerPathLabel = tree.Q<Label>("containerPath");
            _preview = tree.Q<Image>("preview");
            _pingTexture = tree.Q<Button>("pingTexture");
            _widthField = tree.Q<IntegerField>("width");
            _heightField = tree.Q<IntegerField>("height");
            _sRGBColorToggle = tree.Q<Toggle>("sRGBColor");
            _alphaIsTransparencyToggle = tree.Q<Toggle>("alphaIsTransparency");
            _mipmapsToggle = tree.Q<Toggle>("mipmaps");
            _wrapModeField = tree.Q<EnumField>("wrapMode");
            _filterModeField = tree.Q<EnumField>("filterMode");
            _anisoLevelField = tree.Q<SliderInt>("anisoLevel");
            _compressionField = tree.Q<EnumField>("compression");
            _compressionQualityField = tree.Q<EnumField>("compressionQuality");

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
                        SaveContainer();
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
                        SaveContainer();
                    });
                }
            }

            _preview!.scaleMode = ScaleMode.ScaleToFit;
            tree.Q<Button>("clearMasks").clicked += ClearMasks;
            _pingTexture!.clicked += PingTexture;

            _widthField!.RegisterValueChangedCallback(evt =>
            {
                if (_data == null) return;
                _data.width = Mathf.Max(0, evt.newValue);
                SaveContainer();
            });
            _heightField!.RegisterValueChangedCallback(evt =>
            {
                if (_data == null) return;
                _data.height = Mathf.Max(0, evt.newValue);
                SaveContainer();
            });
            _sRGBColorToggle!.RegisterValueChangedCallback(evt =>
            {
                if (_data == null) return;
                _data.sRGBColor = evt.newValue;
                SaveContainer();
            });
            _alphaIsTransparencyToggle!.RegisterValueChangedCallback(evt =>
            {
                if (_data == null) return;
                _data.alphaIsTransparency = evt.newValue;
                SaveContainer();
            });
            _mipmapsToggle!.RegisterValueChangedCallback(evt =>
            {
                if (_data == null) return;
                _data.mipmaps = evt.newValue;
                SaveContainer();
            });
            _wrapModeField!.RegisterValueChangedCallback(evt =>
            {
                if (_data == null || evt.newValue is not TextureWrapMode wrapMode) return;
                _data.wrapMode = wrapMode;
                SaveContainer();
            });
            _filterModeField!.RegisterValueChangedCallback(evt =>
            {
                if (_data == null || evt.newValue is not FilterMode filterMode) return;
                _data.filterMode = filterMode;
                SaveContainer();
            });
            _anisoLevelField!.RegisterValueChangedCallback(evt =>
            {
                if (_data == null) return;
                _data.anisoLevel = Mathf.Clamp(evt.newValue, 0, 16);
                ScheduleSave();
            });
            _compressionField!.RegisterValueChangedCallback(evt =>
            {
                if (_data == null || evt.newValue is not TextureContainerCompression compression) return;
                _data.compression = compression;
                if (_compressionQualityField != null)
                    _compressionQualityField.SetEnabled(compression != TextureContainerCompression.None);
                SaveContainer();
            });
            _compressionQualityField!.RegisterValueChangedCallback(evt =>
            {
                if (_data == null || evt.newValue is not TextureCompressionQuality quality) return;
                _data.compressionQuality = quality;
                SaveContainer();
            });

            root.RegisterCallback<DragUpdatedEvent>(OnDragUpdated);
            root.RegisterCallback<DragPerformEvent>(OnDragPerform);

            LoadContainer();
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
            SaveContainer();
            RefreshChannels();
            evt.StopPropagation();
        }

        private Texture2D? LoadMainTexture() => TextureMaskFile.LoadTexture(ContainerPath);

        private void LoadContainer()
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

            if (_status != null && _data != null) SetStatus("");
            RefreshChannels();
            RefreshOptions();
            UpdateTexturePanel();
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

        private void RefreshOptions()
        {
            if (_data == null) return;

            _widthField?.SetValueWithoutNotify(_data.width);
            _heightField?.SetValueWithoutNotify(_data.height);
            _sRGBColorToggle?.SetValueWithoutNotify(_data.sRGBColor);
            _alphaIsTransparencyToggle?.SetValueWithoutNotify(_data.alphaIsTransparency);
            _mipmapsToggle?.SetValueWithoutNotify(_data.mipmaps);
            _wrapModeField?.SetValueWithoutNotify(_data.wrapMode);
            _filterModeField?.SetValueWithoutNotify(_data.filterMode);
            _anisoLevelField?.SetValueWithoutNotify(Mathf.Clamp(_data.anisoLevel, 0, 16));
            _compressionField?.SetValueWithoutNotify(_data.compression);
            _compressionQualityField?.SetValueWithoutNotify(_data.compressionQuality);
            _compressionQualityField?.SetEnabled(_data.compression != TextureContainerCompression.None);
        }

        private void ClearMasks()
        {
            if (_data == null) return;
            _data.r = new TextureMaskChannel();
            _data.g = new TextureMaskChannel();
            _data.b = new TextureMaskChannel();
            _data.a = new TextureMaskChannel();
            SaveContainer();
            RefreshChannels();
        }

        private void UpdateTexturePanel()
        {
            var path = ContainerPath;
            var texture = LoadMainTexture();
            if (_preview != null) _preview.image = texture;

            if (_containerPathLabel != null)
            {
                if (texture != null)
                    _containerPathLabel.text = $"{path} ({texture.width} × {texture.height})";
                else
                    _containerPathLabel.text = path;
            }

            if (_pingTexture != null) _pingTexture.SetEnabled(texture != null);
        }

        private void PingTexture()
        {
            var texture = LoadMainTexture();
            if (texture != null) EditorGUIUtility.PingObject(texture);
        }

        private void ScheduleSave()
        {
            if (_applyScheduled) return;
            _applyScheduled = true;
            _applyAt = EditorApplication.timeSinceStartup + 0.12;
            EditorApplication.update += ApplyWhenDue;
        }

        private void ApplyWhenDue()
        {
            if (!_applyScheduled) return;
            if (EditorApplication.timeSinceStartup < _applyAt) return;
            _applyScheduled = false;
            EditorApplication.update -= ApplyWhenDue;
            SaveContainer();
        }

        private void SaveContainer()
        {
            if (_applyScheduled)
            {
                _applyScheduled = false;
                EditorApplication.update -= ApplyWhenDue;
            }

            var path = ContainerPath;
            if (_data == null || string.IsNullOrEmpty(path)) return;

            try
            {
                TextureMaskFile.Save(path, _data);
            }
            catch (Exception e)
            {
                SetStatus("label.texture_container.error_save".S());
                Utils.LogError(nameof(TextureMaskImporterEditor),
                    $"Failed to save the mask container: {e.Message}\n{e.StackTrace}");
                return;
            }

            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            SetStatus("");
            UpdateTexturePanel();
        }

        public override void OnDisable()
        {
            base.OnDisable();
            if (!_applyScheduled) return;
            _applyScheduled = false;
            EditorApplication.update -= ApplyWhenDue;
            var path = ContainerPath;
            if (_data == null || string.IsNullOrEmpty(path)) return;

            try
            {
                TextureMaskFile.Save(path, _data);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            }
            catch (Exception e)
            {
                Utils.LogError(nameof(TextureMaskImporterEditor),
                    $"Failed to save the mask container: {e.Message}\n{e.StackTrace}");
            }
        }

        private void SetStatus(string text)
        {
            if (_status != null) _status.text = text;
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
