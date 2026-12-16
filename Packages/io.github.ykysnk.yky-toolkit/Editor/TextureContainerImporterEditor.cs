using System;
using System.Collections.Generic;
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
        private Toggle? _sRGBColorToggle;
        private EnumField? _alphaSourceField;
        private Toggle? _alphaIsTransparencyToggle;
        private EnumField? _npotScaleField;
        private Toggle? _readableToggle;
        private Toggle? _mipmapsToggle;
        private DropdownField? _maxSizeField;
        private EnumField? _resizeAlgorithmField;
        private EnumField? _wrapModeField;
        private EnumField? _filterModeField;
        private SliderInt? _anisoLevelField;
        private EnumField? _compressionField;
        private EnumField? _compressionQualityField;
        private EnumField? _swizzleRField;
        private EnumField? _swizzleGField;
        private EnumField? _swizzleBField;
        private EnumField? _swizzleAField;
        private readonly List<int> _maxSizeValues = new(TextureContainerTextureFactory.MaxSizeOptions);
        private bool _dataDirty;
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
            _sRGBColorToggle = tree.Q<Toggle>("sRGBColor");
            _alphaSourceField = tree.Q<EnumField>("alphaSource");
            _alphaIsTransparencyToggle = tree.Q<Toggle>("alphaIsTransparency");
            _npotScaleField = tree.Q<EnumField>("npotScale");
            _readableToggle = tree.Q<Toggle>("readable");
            _mipmapsToggle = tree.Q<Toggle>("mipmaps");
            _maxSizeField = tree.Q<DropdownField>("maxSize");
            _resizeAlgorithmField = tree.Q<EnumField>("resizeAlgorithm");
            _wrapModeField = tree.Q<EnumField>("wrapMode");
            _filterModeField = tree.Q<EnumField>("filterMode");
            _anisoLevelField = tree.Q<SliderInt>("anisoLevel");
            _compressionField = tree.Q<EnumField>("compression");
            _compressionQualityField = tree.Q<EnumField>("compressionQuality");
            _swizzleRField = tree.Q<EnumField>("swizzleR");
            _swizzleGField = tree.Q<EnumField>("swizzleG");
            _swizzleBField = tree.Q<EnumField>("swizzleB");
            _swizzleAField = tree.Q<EnumField>("swizzleA");
            if (_maxSizeField != null)
                _maxSizeField.choices = _maxSizeValues.Select(MaxSizeLabel).ToList();

            _preview!.scaleMode = ScaleMode.ScaleToFit;
            _pingTexture!.clicked += PingTexture;

            ConfigureLayerList();

            _sRGBColorToggle!.RegisterValueChangedCallback(evt =>
            {
                if (_data == null) return;
                _data.sRGBColor = evt.newValue;
                CommitDiscrete();
            });
            _alphaSourceField!.RegisterValueChangedCallback(evt =>
            {
                if (_data == null || evt.newValue is not TextureContainerAlphaSource source) return;
                _data.alphaSource = source;
                _alphaIsTransparencyToggle?.SetEnabled(source != TextureContainerAlphaSource.None);
                CommitDiscrete();
            });
            _alphaIsTransparencyToggle!.RegisterValueChangedCallback(evt =>
            {
                if (_data == null) return;
                _data.alphaIsTransparency = evt.newValue;
                CommitDiscrete();
            });
            _npotScaleField!.RegisterValueChangedCallback(evt =>
            {
                if (_data == null || evt.newValue is not TextureContainerNpotScale scale) return;
                _data.npotScale = scale;
                CommitDiscrete();
            });
            _readableToggle!.RegisterValueChangedCallback(evt =>
            {
                if (_data == null) return;
                _data.readable = evt.newValue;
                CommitDiscrete();
            });
            _mipmapsToggle!.RegisterValueChangedCallback(evt =>
            {
                if (_data == null) return;
                _data.mipmaps = evt.newValue;
                CommitDiscrete();
            });
            var maxSizeField = _maxSizeField!;
            maxSizeField.RegisterValueChangedCallback(evt =>
            {
                if (_data == null) return;
                var index = maxSizeField.choices.IndexOf(evt.newValue);
                if (index < 0 || index >= _maxSizeValues.Count) return;
                _data.maxSize = _maxSizeValues[index];
                CommitDiscrete();
            });
            _resizeAlgorithmField!.RegisterValueChangedCallback(evt =>
            {
                if (_data == null || evt.newValue is not TextureContainerResizeAlgorithm algorithm) return;
                _data.resizeAlgorithm = algorithm;
                CommitDiscrete();
            });
            _wrapModeField!.RegisterValueChangedCallback(evt =>
            {
                if (_data == null || evt.newValue is not TextureWrapMode wrapMode) return;
                _data.wrapMode = wrapMode;
                CommitDiscrete();
            });
            _filterModeField!.RegisterValueChangedCallback(evt =>
            {
                if (_data == null || evt.newValue is not FilterMode filterMode) return;
                _data.filterMode = filterMode;
                CommitDiscrete();
            });
            _anisoLevelField!.RegisterValueChangedCallback(evt =>
            {
                if (_data == null) return;
                _data.anisoLevel = Mathf.Clamp(evt.newValue, 0, 16);
                MarkDataDirty();
            });
            BindCommitCallbacks(_anisoLevelField);
            _compressionField!.RegisterValueChangedCallback(evt =>
            {
                if (_data == null || evt.newValue is not TextureContainerCompression compression) return;
                _data.compression = compression;
                if (_compressionQualityField != null)
                    _compressionQualityField.SetEnabled(compression != TextureContainerCompression.None);
                CommitDiscrete();
            });
            _compressionQualityField!.RegisterValueChangedCallback(evt =>
            {
                if (_data == null || evt.newValue is not TextureCompressionQuality quality) return;
                _data.compressionQuality = quality;
                CommitDiscrete();
            });
            _swizzleRField!.RegisterValueChangedCallback(evt =>
            {
                if (_data == null || evt.newValue is not TextureContainerSwizzle swizzle) return;
                _data.swizzleR = swizzle;
                CommitDiscrete();
            });
            _swizzleGField!.RegisterValueChangedCallback(evt =>
            {
                if (_data == null || evt.newValue is not TextureContainerSwizzle swizzle) return;
                _data.swizzleG = swizzle;
                CommitDiscrete();
            });
            _swizzleBField!.RegisterValueChangedCallback(evt =>
            {
                if (_data == null || evt.newValue is not TextureContainerSwizzle swizzle) return;
                _data.swizzleB = swizzle;
                CommitDiscrete();
            });
            _swizzleAField!.RegisterValueChangedCallback(evt =>
            {
                if (_data == null || evt.newValue is not TextureContainerSwizzle swizzle) return;
                _data.swizzleA = swizzle;
                CommitDiscrete();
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

        private static string MaxSizeLabel(int value) => value.ToString();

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
                CommitDiscrete();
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
                CommitDiscrete();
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
                CommitDiscrete();
            });

            var tintField = row.Q<ColorField>("tint")!;
            tintField.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                var color = evt.newValue;
                layer.tint = new Color(color.r, color.g, color.b, color.a);
                MarkDataDirty();
                ScheduleApply(0.35);
            });
            BindCommitCallbacks(tintField);

            row.Q<Toggle>("useTextureAlpha")!.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.useTextureAlpha = evt.newValue;
                CommitDiscrete();
            });

            var opacitySlider = row.Q<Slider>("opacity")!;
            opacitySlider.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.opacity = Mathf.Clamp01(evt.newValue);
                MarkDataDirty();
            });
            BindCommitCallbacks(opacitySlider);

            row.Q<EnumField>("blendMode")!.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                if (evt.newValue is TextureContainerBlendMode mode) layer.blendMode = mode;
                CommitDiscrete();
            });

            var hueSlider = row.Q<Slider>("hue")!;
            hueSlider.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.hue = evt.newValue;
                MarkDataDirty();
            });
            BindCommitCallbacks(hueSlider);

            var saturationSlider = row.Q<Slider>("saturation")!;
            saturationSlider.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.saturation = evt.newValue;
                MarkDataDirty();
            });
            BindCommitCallbacks(saturationSlider);

            var valueSlider = row.Q<Slider>("value")!;
            valueSlider.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.value = evt.newValue;
                MarkDataDirty();
            });
            BindCommitCallbacks(valueSlider);

            var gammaSlider = row.Q<Slider>("gamma")!;
            gammaSlider.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.gamma = evt.newValue;
                MarkDataDirty();
            });
            BindCommitCallbacks(gammaSlider);

            return row;
        }

        private void BindCommitCallbacks(VisualElement element)
        {
            element.RegisterCallback<PointerUpEvent>(_ => CommitContinuous(), TrickleDown.TrickleDown);
            element.RegisterCallback<PointerCancelEvent>(_ => CommitContinuous(), TrickleDown.TrickleDown);
            element.RegisterCallback<KeyUpEvent>(_ => CommitContinuous(), TrickleDown.TrickleDown);
            element.RegisterCallback<FocusOutEvent>(_ => CommitContinuous(), TrickleDown.TrickleDown);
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
            CommitDiscrete();
        }

        private void AddEmptyLayer()
        {
            if (_data == null) return;
            _data.layers.Add(new TextureContainerLayer());
            // An empty layer does not affect the generated pixels, so update the JSON and the list without a reimport.
            MarkDataDirty();
            WriteJson();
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

            CommitDiscrete();
            RebuildLayerList();
        }

        private void ClearLayers()
        {
            if (_data == null || _data.layers.Count == 0) return;
            _data.layers.Clear();
            CommitDiscrete();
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

            CommitDiscrete();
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

            _sRGBColorToggle?.SetValueWithoutNotify(_data.sRGBColor);
            _alphaSourceField?.SetValueWithoutNotify(_data.alphaSource);
            _alphaIsTransparencyToggle?.SetValueWithoutNotify(_data.alphaIsTransparency);
            _alphaIsTransparencyToggle?.SetEnabled(_data.alphaSource != TextureContainerAlphaSource.None);
            _npotScaleField?.SetValueWithoutNotify(_data.npotScale);
            _readableToggle?.SetValueWithoutNotify(_data.readable);
            _mipmapsToggle?.SetValueWithoutNotify(_data.mipmaps);
            _maxSizeField?.SetValueWithoutNotify(MaxSizeLabel(_data.maxSize));
            _resizeAlgorithmField?.SetValueWithoutNotify(_data.resizeAlgorithm);
            _wrapModeField?.SetValueWithoutNotify(_data.wrapMode);
            _filterModeField?.SetValueWithoutNotify(_data.filterMode);
            _anisoLevelField?.SetValueWithoutNotify(Mathf.Clamp(_data.anisoLevel, 0, 16));
            _compressionField?.SetValueWithoutNotify(_data.compression);
            _compressionQualityField?.SetValueWithoutNotify(_data.compressionQuality);
            _compressionQualityField?.SetEnabled(_data.compression != TextureContainerCompression.None);
            _swizzleRField?.SetValueWithoutNotify(_data.swizzleR);
            _swizzleGField?.SetValueWithoutNotify(_data.swizzleG);
            _swizzleBField?.SetValueWithoutNotify(_data.swizzleB);
            _swizzleAField?.SetValueWithoutNotify(_data.swizzleA);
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

        private void MarkDataDirty() => _dataDirty = true;

        private void WriteJson()
        {
            var path = ContainerPath;
            if (_data == null || string.IsNullOrEmpty(path)) return;

            try
            {
                TextureContainerFile.Save(path, _data);
                _dataDirty = false;
            }
            catch (Exception e)
            {
                SetStatus("label.texture_container.error_save".S());
                Utils.LogError(nameof(TextureContainerImporterEditor),
                    $"Failed to save the texture container: {e.Message}\n{e.StackTrace}");
            }
        }

        private void CommitDiscrete()
        {
            MarkDataDirty();
            WriteJson();
            ScheduleApply(0.03);
        }

        private void CommitContinuous()
        {
            if (!_dataDirty) return;
            WriteJson();
            ScheduleApply(0.03);
        }

        private void ScheduleApply(double delay)
        {
            _applyAt = EditorApplication.timeSinceStartup + delay;
            if (_applyScheduled) return;
            _applyScheduled = true;
            EditorApplication.update += ApplyWhenDue;
        }

        private void ApplyWhenDue()
        {
            if (!_applyScheduled) return;
            if (EditorApplication.timeSinceStartup < _applyAt) return;
            _applyScheduled = false;
            EditorApplication.update -= ApplyWhenDue;
            ApplyNow();
        }

        private void ApplyNow()
        {
            var path = ContainerPath;
            if (_data == null || string.IsNullOrEmpty(path)) return;
            if (_dataDirty) WriteJson();
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            SetStatus("");
            UpdateTexturePanel();
        }

        public override void OnDisable()
        {
            base.OnDisable();
            var hadPending = _applyScheduled || _dataDirty;
            if (_applyScheduled)
            {
                _applyScheduled = false;
                EditorApplication.update -= ApplyWhenDue;
            }

            if (!hadPending) return;
            var path = ContainerPath;
            if (_data == null || string.IsNullOrEmpty(path)) return;

            try
            {
                TextureContainerFile.Save(path, _data);
                _dataDirty = false;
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
