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
    ///     Inspector UI for a <c>.ykytexcontainer</c> asset. The importer produces the merged <see cref="Texture2D" />
    ///     main object; the layer list and texture options edit the JSON source and reimport it in place.
    /// </summary>
    [CustomEditor(typeof(TextureContainerImporter))]
    internal sealed class TextureContainerImporterEditor : ScriptedImporterEditor
    {
        private const string UxmlPath = "Packages/io.github.ykysnk.yky-toolkit/Editor/TextureContainerInspector.uxml";
        private const string LayerRowUxmlPath =
            "Packages/io.github.ykysnk.yky-toolkit/Editor/TextureContainerLayerRow.uxml";

        private TextureContainerData? _data;
        private VisualTreeAsset? _layerRowTemplate;
        private ListView? _layerList;
        private Label? _layerCount;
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

        private string ContainerPath => (target as TextureContainerImporter)?.assetPath ?? "";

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

            _layerRowTemplate = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(LayerRowUxmlPath);

            var tree = uxml.CloneTree();
            tree.style.flexGrow = 1;
            tree.UILocalize(false);
            YkyTheme.Apply(tree);
            root.Add(tree);

            _layerList = tree.Q<ListView>("layerList");
            _layerCount = tree.Q<Label>("layerCount");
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

            _preview!.scaleMode = ScaleMode.ScaleToFit;
            _pingTexture!.clicked += PingTexture;

            ConfigureLayerList();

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

            root.RegisterCallback<DragUpdatedEvent>(OnDragUpdated, TrickleDown.TrickleDown);
            root.RegisterCallback<DragPerformEvent>(OnDragPerform, TrickleDown.TrickleDown);

            LoadContainer();
            return root;
        }

        private void ConfigureLayerList()
        {
            if (_layerList == null) return;
            _layerList.makeItem = CreateLayerRow;
            _layerList.bindItem = BindLayerRow;
            _layerList.LocalizeEmptyLabel();
            _layerList.itemIndexChanged += OnLayerIndexChanged;
            _layerList.AddFooterButtons(AddEmptyLayer, RemoveSelectedLayers, ClearLayers,
                "label.texture_container.clear_all".S());
        }

        private VisualElement CreateLayerRow()
        {
            if (_layerRowTemplate == null) return new Label(LayerRowUxmlPath);

            var row = _layerRowTemplate.CloneTree();
            row.style.flexGrow = 1;
            row.UILocalize(false);

            row.Q<Toggle>("enabled")!.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.enabled = evt.newValue;
                SaveContainer();
            });

            row.Q<Button>("reset")!.clicked += () =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.tint = Color.white;
                layer.useTextureAlpha = true;
                layer.opacity = 1f;
                layer.hue = 0f;
                layer.saturation = 1f;
                layer.value = 1f;
                layer.gamma = 1f;
                row.Q<ColorField>("tint")!.SetValueWithoutNotify(layer.tint);
                row.Q<Toggle>("useTextureAlpha")!.SetValueWithoutNotify(layer.useTextureAlpha);
                row.Q<Slider>("opacity")!.SetValueWithoutNotify(layer.opacity);
                row.Q<Slider>("hue")!.SetValueWithoutNotify(layer.hue);
                row.Q<Slider>("saturation")!.SetValueWithoutNotify(layer.saturation);
                row.Q<Slider>("value")!.SetValueWithoutNotify(layer.value);
                row.Q<Slider>("gamma")!.SetValueWithoutNotify(layer.gamma);
                SaveContainer();
            };

            var textureField = row.Q<ObjectField>("texture")!;
            textureField.objectType = typeof(Texture2D);
            textureField.allowSceneObjects = false;
            textureField.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                var texture = evt.newValue as Texture2D;
                if (texture != null && IsContainerSource(texture))
                {
                    SetStatus("label.texture_container.error_container_layer".S());
                    textureField.SetValueWithoutNotify(layer.ResolveTexture());
                    return;
                }

                layer.SetTexture(texture);
                SaveContainer();
            });

            row.Q<ColorField>("tint")!.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                var color = evt.newValue;
                layer.tint = new Color(color.r, color.g, color.b, color.a);
                ScheduleSave();
            });

            row.Q<Toggle>("useTextureAlpha")!.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.useTextureAlpha = evt.newValue;
                SaveContainer();
            });

            row.Q<Slider>("opacity")!.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.opacity = Mathf.Clamp01(evt.newValue);
                ScheduleSave();
            });

            row.Q<EnumField>("blendMode")!.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                if (evt.newValue is TextureContainerBlendMode mode) layer.blendMode = mode;
                SaveContainer();
            });

            row.Q<Slider>("hue")!.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.hue = evt.newValue;
                ScheduleSave();
            });

            row.Q<Slider>("saturation")!.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.saturation = evt.newValue;
                ScheduleSave();
            });

            row.Q<Slider>("value")!.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.value = evt.newValue;
                ScheduleSave();
            });

            row.Q<Slider>("gamma")!.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.gamma = evt.newValue;
                ScheduleSave();
            });

            return row;
        }

        private static TextureContainerLayer? RowLayer(VisualElement row) => row.userData as TextureContainerLayer;

        private void BindLayerRow(VisualElement element, int index)
        {
            if (_data == null || index < 0 || index >= _data.layers.Count) return;
            var layer = _data.layers[index];
            element.userData = layer;

            element.Q<Label>("title")!.text = "label.texture_container.layer_title".Sf(index + 1);
            element.Q<Toggle>("enabled")!.SetValueWithoutNotify(layer.enabled);
            element.Q<ObjectField>("texture")!.SetValueWithoutNotify(layer.ResolveTexture());
            element.Q<ColorField>("tint")!.SetValueWithoutNotify(layer.tint);
            element.Q<Toggle>("useTextureAlpha")!.SetValueWithoutNotify(layer.useTextureAlpha);
            element.Q<Slider>("opacity")!.SetValueWithoutNotify(layer.opacity);
            element.Q<EnumField>("blendMode")!.SetValueWithoutNotify(layer.blendMode);
            element.Q<Slider>("hue")!.SetValueWithoutNotify(layer.hue);
            element.Q<Slider>("saturation")!.SetValueWithoutNotify(layer.saturation);
            element.Q<Slider>("value")!.SetValueWithoutNotify(layer.value);
            element.Q<Slider>("gamma")!.SetValueWithoutNotify(layer.gamma);
        }

        private void OnLayerIndexChanged(int from, int to)
        {
            if (_data == null || from == to) return;
            if (from < 0 || to < 0 || from >= _data.layers.Count || to >= _data.layers.Count) return;

            var layer = _data.layers[from];
            _data.layers.RemoveAt(from);
            _data.layers.Insert(to, layer);
            SaveContainer();
        }

        private void AddEmptyLayer()
        {
            if (_data == null) return;
            _data.layers.Add(new TextureContainerLayer());
            SaveContainer();
            RebuildLayerList();
        }

        private void RemoveSelectedLayers()
        {
            if (_data == null || _layerList == null) return;
            var selected = _layerList.selectedIndices.OrderByDescending(index => index).ToList();
            if (selected.Count == 0) return;

            foreach (var index in selected)
                if (index >= 0 && index < _data.layers.Count)
                    _data.layers.RemoveAt(index);

            SaveContainer();
            RebuildLayerList();
        }

        private void ClearLayers()
        {
            if (_data == null || _data.layers.Count == 0) return;
            _data.layers.Clear();
            SaveContainer();
            RebuildLayerList();
        }

        private void RebuildLayerList()
        {
            _layerList?.Rebuild();
            UpdateLayerCount();
        }

        private void UpdateLayerCount()
        {
            if (_layerCount != null) _layerCount.text = (_data?.layers.Count ?? 0).ToString();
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
            foreach (var texture in textures)
            {
                var layer = new TextureContainerLayer();
                layer.SetTexture(texture);
                _data.layers.Add(layer);
            }

            SaveContainer();
            RebuildLayerList();
            evt.StopPropagation();
        }

        private Texture2D? LoadMainTexture() => TextureContainerFile.LoadTexture(ContainerPath);

        private void LoadContainer()
        {
            var path = ContainerPath;
            _data = string.IsNullOrEmpty(path) ? null : TextureContainerFile.Load(path);
            if (_data != null)
            {
                foreach (var layer in _data.layers)
                    layer?.ResolveTexture();
            }

            if (_layerList != null)
            {
                _layerList.itemsSource = _data?.layers;
                _layerList.Rebuild();
            }

            UpdateLayerCount();
            if (_status != null && _data != null) SetStatus("");
            RefreshOptions();
            UpdateTexturePanel();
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
                TextureContainerFile.Save(path, _data);
            }
            catch (Exception e)
            {
                SetStatus("label.texture_container.error_save".S());
                Utils.LogError(nameof(TextureContainerImporterEditor),
                    $"Failed to save the texture container: {e.Message}\n{e.StackTrace}");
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
                TextureContainerFile.Save(path, _data);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            }
            catch (Exception e)
            {
                Utils.LogError(nameof(TextureContainerImporterEditor),
                    $"Failed to save the texture container: {e.Message}\n{e.StackTrace}");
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

        [MenuItem("Assets/Create/YKYToolkit/Texture Container", false, 0)]
        private static void CreateContainer()
        {
            var path = AssetDatabase.GenerateUniqueAssetPath(
                GetCreateFolder() + "/New Texture Container" + TextureContainerFile.Extension);
            try
            {
                TextureContainerFile.Save(path, new TextureContainerData());
            }
            catch (Exception e)
            {
                Utils.LogError(nameof(TextureContainerImporterEditor),
                    $"Failed to create the texture container: {e.Message}\n{e.StackTrace}");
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
