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
    ///     main object, and editing a layer or texture option writes the JSON source and reimports it in place.
    /// </summary>
    [CustomEditor(typeof(TextureContainerImporter))]
    internal sealed class TextureContainerImporterEditor : ScriptedImporterEditor
    {
        private const string UxmlPath = "Packages/io.github.ykysnk.yky-toolkit/Editor/TextureContainerInspector.uxml";

        private TextureContainerData? _data;
        private ObjectField? _layerPicker;
        private VisualElement? _layerList;
        private Label? _emptyLayers;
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

            _layerPicker = tree.Q<ObjectField>("layerPicker");
            _layerList = tree.Q<VisualElement>("layerList");
            _emptyLayers = tree.Q<Label>("emptyLayers");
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

            _layerPicker!.objectType = typeof(Texture2D);
            _layerPicker.allowSceneObjects = false;
            _preview!.scaleMode = ScaleMode.ScaleToFit;

            tree.Q<Button>("addLayer").clicked += AddPickedLayer;
            tree.Q<Button>("clearLayers").clicked += ClearLayers;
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

        private void OnDragUpdated(DragUpdatedEvent evt)
        {
            if (_data == null) return;
            if (!DragAndDrop.objectReferences.OfType<Texture2D>()
                    .Any(texture => !TextureContainerFile.IsContainer(texture))) return;
            DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
            evt.StopPropagation();
        }

        private void OnDragPerform(DragPerformEvent evt)
        {
            if (_data == null) return;
            var textures = DragAndDrop.objectReferences.OfType<Texture2D>()
                .Where(texture => !TextureContainerFile.IsContainer(texture)).ToArray();
            if (textures.Length == 0) return;
            DragAndDrop.AcceptDrag();
            AddTextures(textures);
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

            if (_status != null && _data != null) SetStatus("");
            RefreshLayerList();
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

        private void AddPickedLayer()
        {
            if (_data == null)
            {
                SetStatus("label.texture_container.error_save".S());
                return;
            }

            if (_layerPicker?.value is not Texture2D texture) return;
            if (TextureContainerFile.IsContainer(texture))
            {
                SetStatus("label.texture_container.error_container_layer".S());
                _layerPicker.SetValueWithoutNotify(null);
                return;
            }

            AddTextures(new[] { texture });
            _layerPicker.SetValueWithoutNotify(null);
        }

        private void AddTextures(IEnumerable<Texture2D> textures)
        {
            if (_data == null) return;

            var added = 0;
            foreach (var texture in textures)
            {
                if (texture == null || TextureContainerFile.IsContainer(texture)) continue;
                var layer = new TextureContainerLayer();
                layer.SetTexture(texture);
                _data.layers.Add(layer);
                added++;
            }

            if (added == 0) return;
            SaveContainer();
            RefreshLayerList();
        }

        private void ClearLayers()
        {
            if (_data == null || _data.layers.Count == 0) return;
            _data.layers.Clear();
            SaveContainer();
            RefreshLayerList();
        }

        private void RefreshLayerList()
        {
            if (_layerList == null || _layerCount == null || _emptyLayers == null) return;

            _layerList.Clear();
            var count = _data != null ? _data.layers.Count : 0;
            _layerCount.text = count.ToString();
            _emptyLayers.style.display = count > 0 ? DisplayStyle.None : DisplayStyle.Flex;

            if (_data == null) return;

            for (var i = 0; i < _data.layers.Count; i++)
            {
                var layer = _data.layers[i];
                if (layer == null) continue;
                _layerList.Add(CreateLayerRow(layer, i));
            }
        }

        private VisualElement CreateLayerRow(TextureContainerLayer layer, int index)
        {
            var row = new VisualElement();
            row.AddToClassList("texture-layer");

            var topRow = new VisualElement();
            topRow.AddToClassList("texture-layer__row");
            row.Add(topRow);

            var indexLabel = new Label((index + 1).ToString());
            indexLabel.AddToClassList("texture-layer__index");
            topRow.Add(indexLabel);

            var enabledToggle = new Toggle
            {
                value = layer.enabled,
                tooltip = "label.texture_container.layer_enabled".S()
            };
            enabledToggle.AddToClassList("texture-layer__enabled");
            enabledToggle.RegisterValueChangedCallback(evt =>
            {
                layer.enabled = evt.newValue;
                SaveContainer();
            });
            topRow.Add(enabledToggle);

            var textureField = new ObjectField
            {
                objectType = typeof(Texture2D),
                allowSceneObjects = false,
                value = layer.ResolveTexture()
            };
            textureField.AddToClassList("texture-layer__texture");
            textureField.RegisterValueChangedCallback(evt =>
            {
                var texture = evt.newValue as Texture2D;
                if (texture != null && TextureContainerFile.IsContainer(texture))
                {
                    SetStatus("label.texture_container.error_container_layer".S());
                    textureField.SetValueWithoutNotify(layer.ResolveTexture());
                    return;
                }

                layer.SetTexture(texture);
                SaveContainer();
            });
            topRow.Add(textureField);

            var bottomRow = new VisualElement();
            bottomRow.AddToClassList("texture-layer__row");
            row.Add(bottomRow);

            var blendField = new EnumField(layer.blendMode)
            {
                tooltip = "label.texture_container.layer_blend".S()
            };
            blendField.AddToClassList("texture-layer__blend");
            blendField.RegisterValueChangedCallback(evt =>
            {
                layer.blendMode = (TextureContainerBlendMode)evt.newValue;
                SaveContainer();
            });
            bottomRow.Add(blendField);

            var opacity = new Slider(0f, 1f)
            {
                value = layer.opacity,
                tooltip = "label.texture_container.layer_opacity".S()
            };
            opacity.AddToClassList("texture-layer__opacity");
            opacity.RegisterValueChangedCallback(evt =>
            {
                layer.opacity = evt.newValue;
                ScheduleSave();
            });
            bottomRow.Add(opacity);

            bottomRow.Add(CreateLayerButton("↑", "label.texture_container.move_up", () =>
            {
                var current = _data!.layers.IndexOf(layer);
                if (current <= 0) return;
                _data.layers.RemoveAt(current);
                _data.layers.Insert(current - 1, layer);
                SaveContainer();
                RefreshLayerList();
            }));

            bottomRow.Add(CreateLayerButton("↓", "label.texture_container.move_down", () =>
            {
                var current = _data!.layers.IndexOf(layer);
                if (current < 0 || current >= _data.layers.Count - 1) return;
                _data.layers.RemoveAt(current);
                _data.layers.Insert(current + 1, layer);
                SaveContainer();
                RefreshLayerList();
            }));

            bottomRow.Add(CreateLayerButton("×", "label.texture_container.remove_layer", () =>
            {
                _data!.layers.Remove(layer);
                SaveContainer();
                RefreshLayerList();
            }));

            return row;
        }

        private static Button CreateLayerButton(string glyph, string tooltipKey, Action clicked)
        {
            var button = new Button { text = glyph, tooltip = tooltipKey.S() };
            button.AddToClassList("texture-layer__button");
            button.clicked += clicked;
            return button;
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
