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
    ///     Inspector UI for a <c>.ykytexcontainer</c> asset. The importer produces the merged <see cref="Texture2D" />
    ///     main object; the layer list and texture options edit a draft that is saved and reimported only when Apply
    ///     is pressed.
    /// </summary>
    [CustomEditor(typeof(TextureContainerImporter))]
    internal sealed class TextureContainerImporterEditor : TextureContainerImporterEditorBase
    {
        private const string TextureDropClass = "texture-layer__texture-field--drag";

        [SerializeField] private VisualTreeAsset? uxml;
        [SerializeField] private VisualTreeAsset? layerRowTemplate;

        private TextureContainerData? _data;
        private ListView? _layerList;
        private Label? _layerCount;

        protected override string ContainerPath => (target as TextureContainerImporter)?.assetPath ?? "";

        public override VisualElement CreateInspectorGUI()
        {
            var root = new VisualElement();
            if (uxml == null)
            {
                root.Add(new Label("TextureContainerInspector.uxml"));
                return root;
            }

            var tree = uxml.CloneTree();
            tree.style.flexGrow = 1;
            tree.UILocalize(false);
            YkyTheme.Apply(tree);
            root.Add(tree);

            _layerList = tree.Q<ListView>("layerList");
            _layerCount = tree.Q<Label>("layerCount");

            ConfigureLayerList();
            InitializeSharedUI(root, tree);

            root.RegisterCallback<DragUpdatedEvent>(OnDragUpdated, TrickleDown.TrickleDown);
            root.RegisterCallback<DragPerformEvent>(OnDragPerform, TrickleDown.TrickleDown);

            LoadData();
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
            if (layerRowTemplate == null) return new Label("TextureContainerLayerRow.uxml");

            var row = layerRowTemplate.CloneTree();
            row.style.flexGrow = 1;
            row.UILocalize(false);
            row.AddManipulator(new ContextualMenuManipulator(evt => PopulateLayerContextMenu(evt, row)));

            row.Q<Toggle>("enabled")!.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.enabled = evt.newValue;
                MarkDirty();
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
                layer.useColorMatch = false;
                layer.colorMatchSource = Color.white;
                layer.colorMatchTarget = Color.white;
                layer.colorMatchStrength = 1f;
                row.Q<ColorField>("tint")!.SetValueWithoutNotify(layer.tint);
                row.Q<Toggle>("useTextureAlpha")!.SetValueWithoutNotify(layer.useTextureAlpha);
                row.Q<Slider>("opacity")!.SetValueWithoutNotify(layer.opacity);
                row.Q<Slider>("hue")!.SetValueWithoutNotify(layer.hue);
                row.Q<Slider>("saturation")!.SetValueWithoutNotify(layer.saturation);
                row.Q<Slider>("value")!.SetValueWithoutNotify(layer.value);
                row.Q<Slider>("gamma")!.SetValueWithoutNotify(layer.gamma);
                row.Q<Toggle>("useColorMatch")!.SetValueWithoutNotify(false);
                row.Q<VisualElement>("colorMatchFields")!.style.display = DisplayStyle.None;
                row.Q<ColorField>("colorMatchSource")!.SetValueWithoutNotify(layer.colorMatchSource);
                row.Q<ColorField>("colorMatchTarget")!.SetValueWithoutNotify(layer.colorMatchTarget);
                row.Q<Slider>("colorMatchStrength")!.SetValueWithoutNotify(layer.colorMatchStrength);
                MarkDirty();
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
                MarkDirty();
            });
            BindTextureDropTarget(row, textureField);

            var useMaskToggle = row.Q<Toggle>("useMask")!;
            var maskField = row.Q<ObjectField>("mask")!;
            var maskStrengthSlider = row.Q<Slider>("maskStrength")!;
            maskField.objectType = typeof(Texture2D);
            maskField.allowSceneObjects = false;
            maskField.SetEnabled(false);
            maskStrengthSlider.SetValueWithoutNotify(1f);
            maskStrengthSlider.SetEnabled(false);
            useMaskToggle.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.useMask = evt.newValue;
                maskField.SetEnabled(evt.newValue);
                maskStrengthSlider.SetEnabled(evt.newValue);
                MarkDirty();
            });
            maskStrengthSlider.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.maskStrength = Mathf.Clamp01(evt.newValue);
                MarkDirty();
            });
            maskField.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                var texture = evt.newValue as Texture2D;
                if (texture != null && IsContainerSource(texture))
                {
                    SetStatus("label.texture_container.error_container_mask".S());
                    maskField.SetValueWithoutNotify(layer.ResolveMask());
                    return;
                }

                layer.SetMask(texture);
                MarkDirty();
            });
            BindTextureDropTarget(row, maskField, true);

            var tintField = row.Q<ColorField>("tint")!;
            tintField.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                var color = evt.newValue;
                layer.tint = new Color(color.r, color.g, color.b, color.a);
                MarkDirty();
            });

            row.Q<Toggle>("useTextureAlpha")!.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.useTextureAlpha = evt.newValue;
                MarkDirty();
            });

            var opacitySlider = row.Q<Slider>("opacity")!;
            opacitySlider.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.opacity = Mathf.Clamp01(evt.newValue);
                MarkDirty();
            });

            row.Q<EnumField>("blendMode")!.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                if (evt.newValue is TextureContainerBlendMode mode) layer.blendMode = mode;
                MarkDirty();
            });

            row.Q<Toggle>("clipToLayerBelow")!.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.clipToLayerBelow = evt.newValue;
                MarkDirty();
            });

            row.Q<Slider>("offsetX")!.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.offsetX = Mathf.Clamp(evt.newValue, -1f, 1f);
                MarkDirty();
            });

            row.Q<Slider>("offsetY")!.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.offsetY = Mathf.Clamp(evt.newValue, -1f, 1f);
                MarkDirty();
            });

            row.Q<Slider>("scaleX")!.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.scaleX = Mathf.Clamp(evt.newValue, 0.1f, 4f);
                MarkDirty();
            });

            row.Q<Slider>("scaleY")!.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.scaleY = Mathf.Clamp(evt.newValue, 0.1f, 4f);
                MarkDirty();
            });

            row.Q<Slider>("rotation")!.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.rotation = Mathf.Clamp(evt.newValue, -180f, 180f);
                MarkDirty();
            });

            row.Q<Toggle>("flipX")!.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.flipX = evt.newValue;
                MarkDirty();
            });

            row.Q<Toggle>("flipY")!.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.flipY = evt.newValue;
                MarkDirty();
            });

            var hueSlider = row.Q<Slider>("hue")!;
            hueSlider.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.hue = evt.newValue;
                MarkDirty();
            });

            var saturationSlider = row.Q<Slider>("saturation")!;
            saturationSlider.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.saturation = evt.newValue;
                MarkDirty();
            });

            var valueSlider = row.Q<Slider>("value")!;
            valueSlider.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.value = evt.newValue;
                MarkDirty();
            });

            var gammaSlider = row.Q<Slider>("gamma")!;
            gammaSlider.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.gamma = evt.newValue;
                MarkDirty();
            });

            var colorMatchToggle = row.Q<Toggle>("useColorMatch")!;
            var colorMatchFields = row.Q<VisualElement>("colorMatchFields")!;
            var sourceField = row.Q<ColorField>("colorMatchSource")!;
            var targetField = row.Q<ColorField>("colorMatchTarget")!;
            var matchStrengthSlider = row.Q<Slider>("colorMatchStrength")!;
            colorMatchFields.style.display = DisplayStyle.None;
            colorMatchToggle.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.useColorMatch = evt.newValue;
                colorMatchFields.style.display = evt.newValue ? DisplayStyle.Flex : DisplayStyle.None;
                MarkDirty();
            });
            sourceField.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.colorMatchSource = evt.newValue;
                MarkDirty();
            });
            targetField.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.colorMatchTarget = evt.newValue;
                MarkDirty();
            });
            matchStrengthSlider.RegisterValueChangedCallback(evt =>
            {
                if (RowLayer(row) is not { } layer) return;
                layer.colorMatchStrength = Mathf.Clamp01(evt.newValue);
                MarkDirty();
            });

            return row;
        }

        private void BindTextureDropTarget(VisualElement row, ObjectField field, bool maskField = false)
        {
            field.RegisterCallback<DragEnterEvent>(evt =>
            {
                if (!CanAcceptTextureDrop(row, maskField) || !TryGetDroppedTexture(row, out _)) return;
                DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
                field.AddToClassList(TextureDropClass);
                evt.StopPropagation();
            });

            field.RegisterCallback<DragUpdatedEvent>(evt =>
            {
                if (!CanAcceptTextureDrop(row, maskField) || !TryGetDroppedTexture(row, out _))
                {
                    field.RemoveFromClassList(TextureDropClass);
                    return;
                }

                DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
                field.AddToClassList(TextureDropClass);
                evt.StopPropagation();
            });

            field.RegisterCallback<DragLeaveEvent>(_ => field.RemoveFromClassList(TextureDropClass));
            field.RegisterCallback<DragExitedEvent>(_ => field.RemoveFromClassList(TextureDropClass));
            field.RegisterCallback<DragPerformEvent>(evt =>
            {
                field.RemoveFromClassList(TextureDropClass);
                if (!CanAcceptTextureDrop(row, maskField) || !TryGetDroppedTexture(row, out var texture)) return;
                if (RowLayer(row) is not { } layer) return;

                DragAndDrop.AcceptDrag();
                if (maskField)
                {
                    layer.SetMask(texture);
                    field.SetValueWithoutNotify(layer.ResolveMask());
                }
                else
                {
                    layer.SetTexture(texture);
                    field.SetValueWithoutNotify(layer.ResolveTexture());
                }

                MarkDirty();
                evt.StopPropagation();
            });
        }

        private static bool CanAcceptTextureDrop(VisualElement row, bool maskField) =>
            RowLayer(row) is { } layer && (!maskField || layer.useMask);

        private static bool TryGetDroppedTexture(VisualElement row, out Texture2D? texture)
        {
            texture = null;
            if (RowLayer(row) == null) return false;
            foreach (var obj in DragAndDrop.objectReferences)
            {
                if (obj is not Texture2D candidate || IsContainerSource(candidate)) continue;
                texture = candidate;
                return true;
            }

            return false;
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
            element.Q<Toggle>("useMask")!.SetValueWithoutNotify(layer.useMask);
            var maskField = element.Q<ObjectField>("mask")!;
            maskField.SetEnabled(layer.useMask);
            maskField.SetValueWithoutNotify(layer.ResolveMask());
            var maskStrengthSlider = element.Q<Slider>("maskStrength")!;
            maskStrengthSlider.SetEnabled(layer.useMask);
            maskStrengthSlider.SetValueWithoutNotify(Mathf.Clamp01(layer.maskStrength));
            element.Q<ColorField>("tint")!.SetValueWithoutNotify(layer.tint);
            element.Q<Toggle>("useTextureAlpha")!.SetValueWithoutNotify(layer.useTextureAlpha);
            element.Q<Slider>("opacity")!.SetValueWithoutNotify(layer.opacity);
            element.Q<EnumField>("blendMode")!.SetValueWithoutNotify(layer.blendMode);
            var clipToggle = element.Q<Toggle>("clipToLayerBelow")!;
            clipToggle.SetValueWithoutNotify(layer.clipToLayerBelow);
            clipToggle.SetEnabled(index > 0);
            element.Q<Slider>("offsetX")!.SetValueWithoutNotify(layer.offsetX);
            element.Q<Slider>("offsetY")!.SetValueWithoutNotify(layer.offsetY);
            element.Q<Slider>("scaleX")!.SetValueWithoutNotify(layer.scaleX);
            element.Q<Slider>("scaleY")!.SetValueWithoutNotify(layer.scaleY);
            element.Q<Slider>("rotation")!.SetValueWithoutNotify(layer.rotation);
            element.Q<Toggle>("flipX")!.SetValueWithoutNotify(layer.flipX);
            element.Q<Toggle>("flipY")!.SetValueWithoutNotify(layer.flipY);
            element.Q<Slider>("hue")!.SetValueWithoutNotify(layer.hue);
            element.Q<Slider>("saturation")!.SetValueWithoutNotify(layer.saturation);
            element.Q<Slider>("value")!.SetValueWithoutNotify(layer.value);
            element.Q<Slider>("gamma")!.SetValueWithoutNotify(layer.gamma);
            element.Q<Toggle>("useColorMatch")!.SetValueWithoutNotify(layer.useColorMatch);
            element.Q<VisualElement>("colorMatchFields")!.style.display =
                layer.useColorMatch ? DisplayStyle.Flex : DisplayStyle.None;
            element.Q<ColorField>("colorMatchSource")!.SetValueWithoutNotify(layer.colorMatchSource);
            element.Q<ColorField>("colorMatchTarget")!.SetValueWithoutNotify(layer.colorMatchTarget);
            element.Q<Slider>("colorMatchStrength")!.SetValueWithoutNotify(
                Mathf.Clamp01(layer.colorMatchStrength));
        }

        // ListView's reorder controller already swaps the entries in its itemsSource (_data.layers) before raising this
        // event; moving the entries again here would immediately undo the drag.
        private void OnLayerIndexChanged(int from, int to)
        {
            if (_data == null || from == to) return;
            MarkDirty();
        }

        private void PopulateLayerContextMenu(ContextualMenuPopulateEvent evt, VisualElement row)
        {
            if (_data == null || RowLayer(row) is not { } layer) return;
            var index = _data.layers.IndexOf(layer);
            if (index < 0) return;
            var count = _data.layers.Count;

            evt.menu.AppendAction("label.texture_container.move_up".S(),
                _ => MoveLayer(index, index - 1),
                index > 0 ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
            evt.menu.AppendAction("label.texture_container.move_down".S(),
                _ => MoveLayer(index, index + 1),
                index < count - 1 ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
            evt.menu.AppendSeparator();
            evt.menu.AppendAction("label.texture_container.reset_transform".S(),
                _ => ResetLayerTransform(layer));
            evt.menu.AppendAction("label.texture_container.duplicate_layer".S(),
                _ => DuplicateLayer(index));
            evt.menu.AppendAction("label.texture_container.delete_layer".S(),
                _ => DeleteLayer(index));
        }

        private void ResetLayerTransform(TextureContainerLayer layer)
        {
            layer.offsetX = 0f;
            layer.offsetY = 0f;
            layer.scaleX = 1f;
            layer.scaleY = 1f;
            layer.rotation = 0f;
            layer.flipX = false;
            layer.flipY = false;
            MarkDirty();
            RebuildLayerList();
        }

        private void MoveLayer(int from, int to)
        {
            if (_data == null || from == to) return;
            if (from < 0 || to < 0 || from >= _data.layers.Count || to >= _data.layers.Count) return;

            var layer = _data.layers[from];
            _data.layers.RemoveAt(from);
            _data.layers.Insert(to, layer);
            MarkDirty();
            RebuildLayerList();
        }

        private void DuplicateLayer(int index)
        {
            if (_data == null || index < 0 || index >= _data.layers.Count) return;
            var source = _data.layers[index];
            var copy = new TextureContainerLayer
            {
                textureGuid = source.textureGuid,
                maskGuid = source.maskGuid,
                useMask = source.useMask,
                maskStrength = source.maskStrength,
                enabled = source.enabled,
                clipToLayerBelow = source.clipToLayerBelow,
                blendMode = source.blendMode,
                opacity = source.opacity,
                tint = source.tint,
                useTextureAlpha = source.useTextureAlpha,
                offsetX = source.offsetX,
                offsetY = source.offsetY,
                scaleX = source.scaleX,
                scaleY = source.scaleY,
                rotation = source.rotation,
                flipX = source.flipX,
                flipY = source.flipY,
                hue = source.hue,
                saturation = source.saturation,
                value = source.value,
                gamma = source.gamma,
                useColorMatch = source.useColorMatch,
                colorMatchSource = source.colorMatchSource,
                colorMatchTarget = source.colorMatchTarget,
                colorMatchStrength = source.colorMatchStrength,
                texture = source.ResolveTexture(),
                mask = source.ResolveMask()
            };
            _data.layers.Insert(index + 1, copy);
            MarkDirty();
            RebuildLayerList();
        }

        private void DeleteLayer(int index)
        {
            if (_data == null || index < 0 || index >= _data.layers.Count) return;
            _data.layers.RemoveAt(index);
            MarkDirty();
            RebuildLayerList();
        }

        private void AddEmptyLayer()
        {
            if (_data == null) return;
            _data.layers.Add(new TextureContainerLayer());
            MarkDirty();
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

            MarkDirty();
            RebuildLayerList();
        }

        private void ClearLayers()
        {
            if (_data == null || _data.layers.Count == 0) return;
            _data.layers.Clear();
            MarkDirty();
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

        private static bool IsLayerTextureDropTarget(VisualElement? element)
        {
            while (element != null)
            {
                if (element.ClassListContains("texture-layer__texture-field") ||
                    element.ClassListContains("texture-layer__mask-field")) return true;
                element = element.parent;
            }

            return false;
        }

        private void OnDragUpdated(DragUpdatedEvent evt)
        {
            if (_data == null) return;
            if (IsLayerTextureDropTarget(evt.target as VisualElement)) return;
            if (!DragAndDrop.objectReferences.OfType<Texture2D>().Any(texture => !IsContainerSource(texture))) return;
            DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
            evt.StopPropagation();
        }

        private void OnDragPerform(DragPerformEvent evt)
        {
            if (_data == null) return;
            if (IsLayerTextureDropTarget(evt.target as VisualElement)) return;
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

            MarkDirty();
            RebuildLayerList();
            evt.StopPropagation();
        }

        protected override void LoadData()
        {
            var path = ContainerPath;
            _data = string.IsNullOrEmpty(path) ? null : TextureContainerFile.Load(path);
            if (_data != null)
            {
                foreach (var layer in _data.layers)
                {
                    layer?.ResolveTexture();
                    layer?.ResolveMask();
                }
            }

            if (_layerList != null)
            {
                _layerList.itemsSource = _data?.layers;
                _layerList.Rebuild();
            }

            UpdateLayerCount();
            BindOptions(_data?.options);
        }

        protected override void SaveData()
        {
            var path = CachedPath;
            if (_data == null || string.IsNullOrEmpty(path))
                throw new InvalidOperationException("The texture container is not loaded.");
            TextureContainerFile.Save(path, _data);
        }

        protected override byte[] BakePng()
        {
            if (_data == null) throw new InvalidOperationException("The texture container is not loaded.");
            return TextureContainerPngExporter.BakeTextureContainerPng(_data);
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
