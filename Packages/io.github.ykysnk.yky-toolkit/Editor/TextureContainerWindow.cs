using System;
using System.Collections.Generic;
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
    ///     Edits the layer list stored in a <c>.ykytexcontainer</c> file. The asset itself is the merged
    ///     <see cref="Texture2D" />, so changing a layer writes the JSON source and reimports it in place.
    /// </summary>
    internal sealed class TextureContainerWindow : EditorWindow
    {
        private const string Title = "Texture Container";
        private const string UxmlPath = "Packages/io.github.ykysnk.yky-toolkit/Editor/TextureContainerWindow.uxml";

        [SerializeField] private string containerPath = "";

        private TextureContainerData? _data;
        private ObjectField? _containerField;
        private ObjectField? _layerPicker;
        private ScrollView? _layerList;
        private Label? _emptyLayers;
        private Label? _layerCount;
        private Label? _status;
        private Label? _containerPathLabel;
        private Image? _preview;
        private Button? _pingTexture;
        private bool _syncing;
        private bool _applyScheduled;
        private double _applyAt;

        internal static void Open(Texture2D? target = null)
        {
            var window = GetWindow<TextureContainerWindow>();
            window.titleContent = ToolkitIcons.Content(Title, "packages");
            window.minSize = new Vector2(680, 460);
            if (target != null && TextureContainerFile.IsContainer(target))
                window.containerPath = AssetDatabase.GetAssetPath(target);
            window.Show();
            // GetWindow may build the UI before the target is assigned.
            if (window._containerField != null)
            {
                window._containerField.SetValueWithoutNotify(window.LoadMainTexture());
                window.LoadContainer();
            }
        }

        private void CreateGUI()
        {
            var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(UxmlPath);
            if (uxml == null)
            {
                rootVisualElement.Add(new Label(UxmlPath));
                return;
            }

            var tree = uxml.CloneTree();
            tree.style.flexGrow = 1;
            tree.UILocalize(false);
            YkyTheme.Apply(tree);
            rootVisualElement.Add(tree);

            _containerField = tree.Q<ObjectField>("container");
            _layerPicker = tree.Q<ObjectField>("layerPicker");
            _layerList = tree.Q<ScrollView>("layerList");
            _emptyLayers = tree.Q<Label>("emptyLayers");
            _layerCount = tree.Q<Label>("layerCount");
            _status = tree.Q<Label>("status");
            _containerPathLabel = tree.Q<Label>("containerPath");
            _preview = tree.Q<Image>("preview");
            _pingTexture = tree.Q<Button>("pingTexture");

            _containerField!.objectType = typeof(Texture2D);
            _containerField.allowSceneObjects = false;
            _containerField.RegisterValueChangedCallback(evt =>
            {
                if (_syncing) return;

                var value = evt.newValue as Texture2D;
                if (value != null && !TextureContainerFile.IsContainer(value))
                {
                    SetStatus("label.texture_container.not_container".S());
                    _syncing = true;
                    _containerField.SetValueWithoutNotify(LoadMainTexture());
                    _syncing = false;
                    return;
                }

                containerPath = value != null ? AssetDatabase.GetAssetPath(value) : "";
                LoadContainer();
            });

            _layerPicker!.objectType = typeof(Texture2D);
            _layerPicker.allowSceneObjects = false;

            if (string.IsNullOrEmpty(containerPath) &&
                Selection.activeObject is Texture2D selected &&
                TextureContainerFile.IsContainer(selected))
                containerPath = AssetDatabase.GetAssetPath(selected);

            _preview!.scaleMode = ScaleMode.ScaleToFit;

            tree.Q<Button>("addLayer").clicked += AddPickedLayer;
            tree.Q<Button>("clearLayers").clicked += ClearLayers;
            _pingTexture!.clicked += PingTexture;

            rootVisualElement.RegisterCallback<DragUpdatedEvent>(OnDragUpdated);
            rootVisualElement.RegisterCallback<DragPerformEvent>(OnDragPerform);

            LoadContainer();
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

        private Texture2D? LoadMainTexture() => TextureContainerFile.LoadTexture(containerPath);

        private void LoadContainer()
        {
            _data = string.IsNullOrEmpty(containerPath) ? null : TextureContainerFile.Load(containerPath);
            if (_data != null)
            {
                foreach (var layer in _data.layers)
                    layer?.ResolveTexture();
            }

            if (_status != null && _data != null) SetStatus("");
            RefreshLayerList();
            UpdateTexturePanel();
            if (_containerField != null)
            {
                _syncing = true;
                _containerField.SetValueWithoutNotify(LoadMainTexture());
                _syncing = false;
            }
        }

        private void AddPickedLayer()
        {
            if (_data == null)
            {
                SetStatus("label.texture_container.error_no_container".S());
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
            row.AddToClassList("yky-row");
            row.AddToClassList("texture-layer");

            var indexLabel = new Label((index + 1).ToString());
            indexLabel.AddToClassList("texture-layer__index");
            row.Add(indexLabel);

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
            row.Add(enabledToggle);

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
            row.Add(textureField);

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
            row.Add(blendField);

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
            row.Add(opacity);

            row.Add(CreateLayerButton("↑", "label.texture_container.move_up", () =>
            {
                var current = _data!.layers.IndexOf(layer);
                if (current <= 0) return;
                _data.layers.RemoveAt(current);
                _data.layers.Insert(current - 1, layer);
                SaveContainer();
                RefreshLayerList();
            }));

            row.Add(CreateLayerButton("↓", "label.texture_container.move_down", () =>
            {
                var current = _data!.layers.IndexOf(layer);
                if (current < 0 || current >= _data.layers.Count - 1) return;
                _data.layers.RemoveAt(current);
                _data.layers.Insert(current + 1, layer);
                SaveContainer();
                RefreshLayerList();
            }));

            row.Add(CreateLayerButton("×", "label.texture_container.remove_layer", () =>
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
            var texture = LoadMainTexture();
            if (_preview != null) _preview.image = texture;

            if (_containerPathLabel != null)
            {
                if (string.IsNullOrEmpty(containerPath))
                    _containerPathLabel.text = "label.texture_container.error_no_container".S();
                else if (texture != null)
                    _containerPathLabel.text = $"{containerPath} ({texture.width} × {texture.height})";
                else
                    _containerPathLabel.text = containerPath;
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

            if (_data == null || string.IsNullOrEmpty(containerPath)) return;

            try
            {
                TextureContainerFile.Save(containerPath, _data);
            }
            catch (Exception e)
            {
                SetStatus("label.texture_container.error_save".S());
                Utils.LogError(nameof(TextureContainerWindow),
                    $"Failed to save the texture container: {e.Message}\n{e.StackTrace}");
                return;
            }

            AssetDatabase.ImportAsset(containerPath, ImportAssetOptions.ForceUpdate);
            SetStatus("");
            UpdateTexturePanel();
        }

        private void OnDisable()
        {
            if (!_applyScheduled) return;
            _applyScheduled = false;
            EditorApplication.update -= ApplyWhenDue;
            if (_data != null && !string.IsNullOrEmpty(containerPath))
            {
                try
                {
                    TextureContainerFile.Save(containerPath, _data);
                    AssetDatabase.ImportAsset(containerPath, ImportAssetOptions.ForceUpdate);
                }
                catch (Exception e)
                {
                    Utils.LogError(nameof(TextureContainerWindow),
                        $"Failed to save the texture container: {e.Message}\n{e.StackTrace}");
                }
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
                Utils.LogError(nameof(TextureContainerWindow),
                    $"Failed to create the texture container: {e.Message}\n{e.StackTrace}");
                return;
            }

            AssetDatabase.Refresh();
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (texture == null) return;
            Selection.activeObject = texture;
            EditorGUIUtility.PingObject(texture);
            Open(texture);
        }

        [MenuItem("Tools/YKYToolkit/Texture Container", false, Util.Three)]
        private static void OpenFromTools()
        {
            var selected = Selection.activeObject as Texture2D;
            Open(selected != null && TextureContainerFile.IsContainer(selected) ? selected : null);
        }

        [MenuItem("Assets/YKYToolkit/Open Texture Container", false, Util.One)]
        private static void OpenFromContext() =>
            Open(Selection.activeObject as Texture2D);

        [MenuItem("Assets/YKYToolkit/Open Texture Container", true)]
        private static bool ValidateOpenFromContext() =>
            Selection.objects.Any(o => o is Texture2D texture && TextureContainerFile.IsContainer(texture));
    }
}
