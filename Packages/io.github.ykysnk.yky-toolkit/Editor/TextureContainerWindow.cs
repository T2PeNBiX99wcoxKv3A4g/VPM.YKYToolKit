using System.Collections.Generic;
using System.Linq;
using io.github.ykysnk.Localization.Editor;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>Edits a <see cref="TextureContainer" />: layer stack, blend settings and baking to a PNG.</summary>
    internal sealed class TextureContainerWindow : EditorWindow
    {
        private const string Title = "Texture Container";
        private const string UxmlPath = "Packages/io.github.ykysnk.yky-toolkit/Editor/TextureContainerWindow.uxml";

        [SerializeField] private TextureContainer? container;

        private ObjectField? _containerField;
        private ObjectField? _layerPicker;
        private ScrollView? _layerList;
        private Label? _emptyLayers;
        private Label? _layerCount;
        private Label? _status;
        private Label? _outputPath;
        private Image? _preview;
        private Button? _pingOutput;

        internal static void Open(TextureContainer? target = null)
        {
            var window = GetWindow<TextureContainerWindow>();
            window.titleContent = ToolkitIcons.Content(Title, "packages");
            window.minSize = new Vector2(680, 460);
            if (target != null) window.container = target;
            window.Show();
            // GetWindow may build the UI before the container is assigned.
            if (window._containerField != null)
            {
                window._containerField.SetValueWithoutNotify(window.container);
                window.RefreshAll();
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
            _outputPath = tree.Q<Label>("outputPath");
            _preview = tree.Q<Image>("preview");
            _pingOutput = tree.Q<Button>("pingOutput");

            _containerField!.objectType = typeof(TextureContainer);
            _containerField.allowSceneObjects = false;
            _containerField.RegisterValueChangedCallback(evt =>
            {
                container = evt.newValue as TextureContainer;
                SetStatus("");
                RefreshAll();
            });

            _layerPicker!.objectType = typeof(Texture2D);
            _layerPicker.allowSceneObjects = false;

            if (container == null && Selection.activeObject is TextureContainer selected)
                container = selected;
            _containerField.SetValueWithoutNotify(container);
            _preview!.scaleMode = ScaleMode.ScaleToFit;

            tree.Q<Button>("addLayer").clicked += AddPickedLayer;
            tree.Q<Button>("clearLayers").clicked += ClearLayers;
            tree.Q<Button>("bake").clicked += Bake;
            _pingOutput!.clicked += PingOutput;

            rootVisualElement.RegisterCallback<DragUpdatedEvent>(OnDragUpdated);
            rootVisualElement.RegisterCallback<DragPerformEvent>(OnDragPerform);

            RefreshAll();
        }

        private void OnDragUpdated(DragUpdatedEvent evt)
        {
            if (container == null || !DragAndDrop.objectReferences.OfType<Texture2D>().Any()) return;
            DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
            evt.StopPropagation();
        }

        private void OnDragPerform(DragPerformEvent evt)
        {
            if (container == null) return;
            var textures = DragAndDrop.objectReferences.OfType<Texture2D>().ToArray();
            if (textures.Length == 0) return;
            DragAndDrop.AcceptDrag();
            foreach (var texture in textures)
                container.layers.Add(new TextureContainerLayer { texture = texture });
            SaveContainer();
            RefreshLayerList();
            evt.StopPropagation();
        }

        private void AddPickedLayer()
        {
            if (container == null)
            {
                SetStatus("label.texture_container.error_no_container".S());
                return;
            }

            if (_layerPicker?.value is not Texture2D texture) return;
            container.layers.Add(new TextureContainerLayer { texture = texture });
            _layerPicker.SetValueWithoutNotify(null);
            SaveContainer();
            RefreshLayerList();
        }

        private void ClearLayers()
        {
            if (container == null || container.layers.Count == 0) return;
            container.layers.Clear();
            SaveContainer();
            RefreshLayerList();
        }

        private void RefreshAll()
        {
            RefreshLayerList();
            UpdateOutputPanel();
            if (_containerField != null) _containerField.SetValueWithoutNotify(container);
        }

        private void RefreshLayerList()
        {
            if (_layerList == null || _layerCount == null || _emptyLayers == null) return;

            _layerList.Clear();
            var count = container != null ? container.layers.Count(layer => layer != null) : 0;
            _layerCount.text = count.ToString();
            _emptyLayers.style.display = count > 0 ? DisplayStyle.None : DisplayStyle.Flex;

            if (container == null) return;

            for (var i = 0; i < container.layers.Count; i++)
            {
                var layer = container.layers[i];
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

            var enabledToggle = new Toggle { value = layer.enabled, tooltip = "label.texture_container.layer_enabled".S() };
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
                value = layer.texture
            };
            textureField.AddToClassList("texture-layer__texture");
            textureField.RegisterValueChangedCallback(evt =>
            {
                layer.texture = evt.newValue as Texture2D;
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
                SaveContainer();
            });
            row.Add(opacity);

            row.Add(CreateLayerButton("↑", "label.texture_container.move_up", () =>
            {
                var current = container!.layers.IndexOf(layer);
                if (current <= 0) return;
                container.layers.RemoveAt(current);
                container.layers.Insert(current - 1, layer);
                SaveContainer();
                RefreshLayerList();
            }));

            row.Add(CreateLayerButton("↓", "label.texture_container.move_down", () =>
            {
                var current = container!.layers.IndexOf(layer);
                if (current < 0 || current >= container.layers.Count - 1) return;
                container.layers.RemoveAt(current);
                container.layers.Insert(current + 1, layer);
                SaveContainer();
                RefreshLayerList();
            }));

            row.Add(CreateLayerButton("×", "label.texture_container.remove_layer", () =>
            {
                container!.layers.Remove(layer);
                SaveContainer();
                RefreshLayerList();
            }));

            return row;
        }

        private static Button CreateLayerButton(string glyph, string tooltipKey, System.Action clicked)
        {
            var button = new Button { text = glyph, tooltip = tooltipKey.S() };
            button.AddToClassList("texture-layer__button");
            button.clicked += clicked;
            return button;
        }

        private void UpdateOutputPanel()
        {
            if (_outputPath == null || _preview == null || _pingOutput == null) return;

            if (container == null)
            {
                _outputPath.text = "label.texture_container.no_output".S();
                _preview.image = null;
                _pingOutput.SetEnabled(false);
                return;
            }

            var path = TextureContainerBaker.ResolveOutputPath(container);
            var texture = string.IsNullOrEmpty(path)
                ? null
                : AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            _outputPath.text = string.IsNullOrEmpty(path) ? "label.texture_container.no_output".S() : path;
            _preview.image = texture;
            _pingOutput.SetEnabled(texture != null);
        }

        private void Bake()
        {
            if (container == null)
            {
                SetStatus("label.texture_container.error_no_container".S());
                return;
            }

            if (!TextureContainerBaker.TryBake(container, out var output, out var error))
            {
                SetStatus(error.StartsWith("label.") ? error.S() : error);
                return;
            }

            SetStatus("label.texture_container.baked".S());
            UpdateOutputPanel();
            if (output != null) EditorGUIUtility.PingObject(output);
        }

        private void PingOutput()
        {
            if (container == null) return;
            var path = TextureContainerBaker.ResolveOutputPath(container);
            var texture = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (texture != null) EditorGUIUtility.PingObject(texture);
        }

        private void SetStatus(string text)
        {
            if (_status != null) _status.text = text;
        }

        private void SaveContainer()
        {
            if (container == null) return;
            EditorUtility.SetDirty(container);
            AssetDatabase.SaveAssetIfDirty(container);
        }

        [MenuItem("Tools/YKYToolkit/Texture Container", false, Util.Three)]
        private static void OpenFromTools() =>
            Open(Selection.activeObject as TextureContainer);

        [MenuItem("Assets/YKYToolkit/Open Texture Container", false, Util.One)]
        private static void OpenFromContext() =>
            Open(Selection.activeObject as TextureContainer);

        [MenuItem("Assets/YKYToolkit/Open Texture Container", true)]
        private static bool ValidateOpenFromContext() =>
            Selection.objects.Any(o => o is TextureContainer);
    }
}
