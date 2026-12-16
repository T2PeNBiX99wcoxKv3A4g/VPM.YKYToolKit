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
                        CommitDiscrete();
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
                        CommitDiscrete();
                    });
                }
            }

            _preview!.scaleMode = ScaleMode.ScaleToFit;
            tree.Q<Button>("clearMasks").clicked += ClearMasks;
            _pingTexture!.clicked += PingTexture;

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

        private static string MaxSizeLabel(int value) => value.ToString();

        private void BindCommitCallbacks(VisualElement element)
        {
            element.RegisterCallback<PointerUpEvent>(_ => CommitContinuous(), TrickleDown.TrickleDown);
            element.RegisterCallback<PointerCancelEvent>(_ => CommitContinuous(), TrickleDown.TrickleDown);
            element.RegisterCallback<KeyUpEvent>(_ => CommitContinuous(), TrickleDown.TrickleDown);
            element.RegisterCallback<FocusOutEvent>(_ => CommitContinuous(), TrickleDown.TrickleDown);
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
            CommitDiscrete();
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

        private void ClearMasks()
        {
            if (_data == null) return;
            _data.r = new TextureMaskChannel();
            _data.g = new TextureMaskChannel();
            _data.b = new TextureMaskChannel();
            _data.a = new TextureMaskChannel();
            CommitDiscrete();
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

        private void MarkDataDirty() => _dataDirty = true;

        private void WriteJson()
        {
            var path = ContainerPath;
            if (_data == null || string.IsNullOrEmpty(path)) return;

            try
            {
                TextureMaskFile.Save(path, _data);
                _dataDirty = false;
            }
            catch (Exception e)
            {
                SetStatus("label.texture_container.error_save".S());
                Utils.LogError(nameof(TextureMaskImporterEditor),
                    $"Failed to save the mask container: {e.Message}\n{e.StackTrace}");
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
                TextureMaskFile.Save(path, _data);
                _dataDirty = false;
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
