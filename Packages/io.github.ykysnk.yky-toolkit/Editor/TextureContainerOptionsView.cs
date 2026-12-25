using System;
using System.Collections.Generic;
using System.Linq;
using io.github.ykysnk.Localization.Editor;
using io.github.ykysnk.utils;
using io.github.ykysnk.utils.NonUdon;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>Shared Inspector view for the TextureImporter-style options of texture and mask containers.</summary>
    internal sealed class TextureContainerOptionsView
    {
        private sealed class FormatChoices
        {
            internal readonly List<TextureImporterFormat> Values = new();
            internal readonly List<string> Labels = new();
        }

        private static readonly int[] MaxSizeValues = TextureContainerTextureFactory.MaxSizeOptions;
        private static readonly TextureImporterFormat[] DefaultFormatFallback =
        {
            TextureImporterFormat.Automatic,
            TextureImporterFormat.RGBA32,
            TextureImporterFormat.RGB24
        };
        private static readonly TextureImporterFormat[] PlatformFormatFallback =
        {
            TextureImporterFormat.DXT1,
            TextureImporterFormat.DXT5,
            TextureImporterFormat.BC7,
            TextureImporterFormat.RGBA32,
            TextureImporterFormat.RGB24
        };
        private static readonly TextureContainerTextureShape[] ShapeValues =
        {
            TextureContainerTextureShape.Texture2D,
            TextureContainerTextureShape.TextureCube,
            TextureContainerTextureShape.Texture2DArray,
            TextureContainerTextureShape.Texture3D
        };
        private static readonly string[] ShapeLabels = { "2D", "Cube", "Array", "3D" };
        private static readonly TextureContainerEtc2Fallback[] Etc2FallbackValues =
        {
            TextureContainerEtc2Fallback.UseBuildSettings,
            TextureContainerEtc2Fallback.Quality32Bit,
            TextureContainerEtc2Fallback.Quality16Bit,
            TextureContainerEtc2Fallback.Quality32BitDownscaled
        };

        private readonly VisualElement _root;
        private readonly Action _onChanged;
        private TextureContainerTextureOptions? _options;

        private EnumField? _textureTypeField;
        private DropdownField? _textureShapeField;
        private Toggle? _sRGBColorToggle;
        private EnumField? _alphaSourceField;
        private Toggle? _alphaIsTransparencyToggle;
        private EnumField? _npotScaleField;
        private Toggle? _readableToggle;
        private Toggle? _virtualTextureOnlyToggle;
        private Toggle? _mipmapsToggle;
        private Toggle? _useMipmapLimitsToggle;
        private DropdownField? _mipmapLimitGroupField;
        private Toggle? _mipStreamingToggle;
        private IntegerField? _priorityField;
        private EnumField? _mipmapFilterField;
        private Toggle? _preserveCoverageToggle;
        private Slider? _alphaCutoffSlider;
        private Toggle? _replicateBorderToggle;
        private Toggle? _fadeoutToGrayToggle;
        private Toggle? _ignorePngGammaToggle;
        private EnumField? _swizzleRField;
        private EnumField? _swizzleGField;
        private EnumField? _swizzleBField;
        private EnumField? _swizzleAField;
        private EnumField? _wrapModeField;
        private EnumField? _filterModeField;
        private SliderInt? _anisoLevelSlider;

        private readonly Button?[] _tabButtons = new Button?[4];
        private readonly VisualElement?[] _platformPanels = new VisualElement?[4];
        private DropdownField? _defaultMaxSizeField;
        private EnumField? _defaultResizeField;
        private DropdownField? _defaultFormatField;
        private EnumField? _defaultCompressionField;
        private Toggle? _defaultCrunchToggle;
        private SliderInt? _defaultCompressorQualitySlider;
        private Toggle? _standaloneOverrideToggle;
        private DropdownField? _standaloneMaxSizeField;
        private EnumField? _standaloneResizeField;
        private DropdownField? _standaloneFormatField;
        private EnumField? _standaloneCompressorQualityField;
        private Toggle? _androidOverrideToggle;
        private DropdownField? _androidMaxSizeField;
        private EnumField? _androidResizeField;
        private DropdownField? _androidFormatField;
        private EnumField? _androidCompressorQualityField;
        private DropdownField? _androidEtc2FallbackField;
        private Toggle? _iosOverrideToggle;
        private DropdownField? _iosMaxSizeField;
        private EnumField? _iosResizeField;
        private DropdownField? _iosFormatField;
        private EnumField? _iosCompressorQualityField;
        private readonly List<string> _limitGroupValues = new();
        private readonly FormatChoices _defaultFormats = new();
        private readonly FormatChoices _standaloneFormats = new();
        private readonly FormatChoices _androidFormats = new();
        private readonly FormatChoices _iosFormats = new();
        private int _selectedTab;

        internal TextureContainerOptionsView(VisualElement root, Action onChanged)
        {
            _root = root;
            _onChanged = onChanged;
            _root.UILocalize(false);

            _textureTypeField = _root.Q<EnumField>("textureType");
            _textureShapeField = _root.Q<DropdownField>("textureShape");
            _sRGBColorToggle = _root.Q<Toggle>("sRGBColor");
            _alphaSourceField = _root.Q<EnumField>("alphaSource");
            _alphaIsTransparencyToggle = _root.Q<Toggle>("alphaIsTransparency");
            _npotScaleField = _root.Q<EnumField>("npotScale");
            _readableToggle = _root.Q<Toggle>("readable");
            _virtualTextureOnlyToggle = _root.Q<Toggle>("virtualTextureOnly");
            _mipmapsToggle = _root.Q<Toggle>("mipmaps");
            _useMipmapLimitsToggle = _root.Q<Toggle>("useMipmapLimits");
            _mipmapLimitGroupField = _root.Q<DropdownField>("mipmapLimitGroup");
            _mipStreamingToggle = _root.Q<Toggle>("mipStreaming");
            _priorityField = _root.Q<IntegerField>("streamingMipmapsPriority");
            _mipmapFilterField = _root.Q<EnumField>("mipmapFilter");
            _preserveCoverageToggle = _root.Q<Toggle>("preserveCoverage");
            _alphaCutoffSlider = _root.Q<Slider>("alphaCutoff");
            _replicateBorderToggle = _root.Q<Toggle>("replicateBorder");
            _fadeoutToGrayToggle = _root.Q<Toggle>("fadeoutToGray");
            _ignorePngGammaToggle = _root.Q<Toggle>("ignorePngGamma");
            _swizzleRField = _root.Q<EnumField>("swizzleR");
            _swizzleGField = _root.Q<EnumField>("swizzleG");
            _swizzleBField = _root.Q<EnumField>("swizzleB");
            _swizzleAField = _root.Q<EnumField>("swizzleA");
            _wrapModeField = _root.Q<EnumField>("wrapMode");
            _filterModeField = _root.Q<EnumField>("filterMode");
            _anisoLevelSlider = _root.Q<SliderInt>("anisoLevel");

            _tabButtons[0] = _root.Q<Button>("tabDefault");
            _tabButtons[1] = _root.Q<Button>("tabStandalone");
            _tabButtons[2] = _root.Q<Button>("tabAndroid");
            _tabButtons[3] = _root.Q<Button>("tabIos");
            _platformPanels[0] = _root.Q<VisualElement>("platformDefault");
            _platformPanels[1] = _root.Q<VisualElement>("platformStandalone");
            _platformPanels[2] = _root.Q<VisualElement>("platformAndroid");
            _platformPanels[3] = _root.Q<VisualElement>("platformIos");

            _defaultMaxSizeField = _root.Q<DropdownField>("defaultMaxSize");
            _defaultResizeField = _root.Q<EnumField>("defaultResizeAlgorithm");
            _defaultFormatField = _root.Q<DropdownField>("defaultFormat");
            _defaultCompressionField = _root.Q<EnumField>("defaultCompression");
            _defaultCrunchToggle = _root.Q<Toggle>("defaultCrunchCompression");
            _defaultCompressorQualitySlider = _root.Q<SliderInt>("defaultCompressorQuality");
            _standaloneOverrideToggle = _root.Q<Toggle>("standaloneOverride");
            _standaloneMaxSizeField = _root.Q<DropdownField>("standaloneMaxSize");
            _standaloneResizeField = _root.Q<EnumField>("standaloneResizeAlgorithm");
            _standaloneFormatField = _root.Q<DropdownField>("standaloneFormat");
            _standaloneCompressorQualityField = _root.Q<EnumField>("standaloneCompressorQuality");
            _androidOverrideToggle = _root.Q<Toggle>("androidOverride");
            _androidMaxSizeField = _root.Q<DropdownField>("androidMaxSize");
            _androidResizeField = _root.Q<EnumField>("androidResizeAlgorithm");
            _androidFormatField = _root.Q<DropdownField>("androidFormat");
            _androidCompressorQualityField = _root.Q<EnumField>("androidCompressorQuality");
            _androidEtc2FallbackField = _root.Q<DropdownField>("androidEtc2Fallback");
            _iosOverrideToggle = _root.Q<Toggle>("iosOverride");
            _iosMaxSizeField = _root.Q<DropdownField>("iosMaxSize");
            _iosResizeField = _root.Q<EnumField>("iosResizeAlgorithm");
            _iosFormatField = _root.Q<DropdownField>("iosFormat");
            _iosCompressorQualityField = _root.Q<EnumField>("iosCompressorQuality");

            InitializeChoices();
            WireCallbacks();
        }

        internal void Bind(TextureContainerTextureOptions? options)
        {
            _options = options;
            Refresh();
        }

        private static string Etc2Label(TextureContainerEtc2Fallback fallback) => fallback switch
        {
            TextureContainerEtc2Fallback.UseBuildSettings =>
                "label.texture_container.etc2_use_build_settings".S(),
            TextureContainerEtc2Fallback.Quality32Bit => "label.texture_container.etc2_quality32".S(),
            TextureContainerEtc2Fallback.Quality16Bit => "label.texture_container.etc2_quality16".S(),
            TextureContainerEtc2Fallback.Quality32BitDownscaled =>
                "label.texture_container.etc2_quality32_downscaled".S(),
            _ => fallback.ToString()
        };

        private void InitializeChoices()
        {
            SetChoices(_textureShapeField, ShapeLabels);
            SetChoices(_androidEtc2FallbackField, Etc2FallbackValues.Select(Etc2Label).ToList());
            SetMaxSizeChoices(_defaultMaxSizeField);
            SetMaxSizeChoices(_standaloneMaxSizeField);
            SetMaxSizeChoices(_androidMaxSizeField);
            SetMaxSizeChoices(_iosMaxSizeField);
            RefreshFormatChoices(TextureContainerTextureType.Default);
        }

        private void RefreshFormatChoices(TextureContainerTextureType textureType)
        {
            var importerType = TextureContainerFormatCatalog.ToImporterType(textureType);
            LoadFormatChoices(_defaultFormats, _defaultFormatField, true, importerType, default);
            LoadFormatChoices(_standaloneFormats, _standaloneFormatField, false, importerType,
                BuildTarget.StandaloneWindows64);
            LoadFormatChoices(_androidFormats, _androidFormatField, false, importerType, BuildTarget.Android);
            LoadFormatChoices(_iosFormats, _iosFormatField, false, importerType, BuildTarget.iOS);
        }

        private static void LoadFormatChoices(FormatChoices choices, DropdownField? field, bool isDefault,
            TextureImporterType importerType, BuildTarget target)
        {
            choices.Values.Clear();
            choices.Labels.Clear();
            if (!(isDefault
                    ? TextureContainerFormatCatalog.TryGetDefaultFormats(importerType, out var formats,
                        out var labels)
                    : TextureContainerFormatCatalog.TryGetPlatformFormats(importerType, target, out formats,
                        out labels)) || formats.Length == 0)
            {
                formats = isDefault ? DefaultFormatFallback : PlatformFormatFallback;
                labels = formats.Select(format => format.ToString()).ToArray();
            }

            choices.Values.AddRange(formats);
            choices.Labels.AddRange(labels);
            if (field != null) field.choices = new List<string>(choices.Labels);
        }

        private void EnsureFormatChoice(FormatChoices choices, DropdownField? field, TextureImporterFormat format)
        {
            if (choices.Values.Contains(format)) return;
            var label = GetFormatLabel(format);
            choices.Values.Add(format);
            choices.Labels.Add(label);
            if (field != null) field.choices = new List<string>(choices.Labels);
        }

        private string GetFormatLabel(TextureImporterFormat format)
        {
            foreach (var choices in new[] { _defaultFormats, _standaloneFormats, _androidFormats, _iosFormats })
            {
                var index = choices.Values.IndexOf(format);
                if (index >= 0) return choices.Labels[index];
            }

            return TextureContainerFormatCatalog.IsAutomatic(format)
                ? "label.texture_container.format_automatic".S()
                : format.ToString();
        }

        private static void SetChoices(DropdownField? field, IReadOnlyList<string> labels)
        {
            if (field != null) field.choices = labels.ToList();
        }

        private static void SetMaxSizeChoices(DropdownField? field)
        {
            if (field != null) field.choices = MaxSizeValues.Select(value => value.ToString()).ToList();
        }

        private void WireCallbacks()
        {
            if (_textureTypeField != null)
            {
                _textureTypeField.RegisterValueChangedCallback(evt =>
                {
                    if (_options == null || evt.newValue is not TextureContainerTextureType type) return;
                    _options.textureType = type;
                    Refresh();
                    OnChanged();
                });
            }

            BindShape(_textureShapeField, (o, v) => o.textureShape = v);
            BindToggle(_sRGBColorToggle, (o, v) => o.sRGBColor = v);
            BindEnum<TextureContainerAlphaSource>(_alphaSourceField, (o, v) => o.alphaSource = v);
            BindToggle(_alphaIsTransparencyToggle, (o, v) => o.alphaIsTransparency = v);
            BindEnum<TextureContainerNpotScale>(_npotScaleField, (o, v) => o.npotScale = v);
            BindToggle(_readableToggle, (o, v) => o.readable = v);
            BindToggle(_virtualTextureOnlyToggle, (o, v) => o.virtualTextureOnly = v);
            BindToggle(_mipmapsToggle, (o, v) => o.mipmaps = v);
            BindToggle(_useMipmapLimitsToggle, (o, v) => o.useMipmapLimits = v);
            BindMipmapLimitGroup(_mipmapLimitGroupField, (o, v) => o.mipmapLimitGroup = v);
            BindToggle(_mipStreamingToggle, (o, v) => o.mipStreaming = v);
            if (_priorityField != null)
            {
                _priorityField.RegisterValueChangedCallback(evt =>
                {
                    if (_options == null) return;
                    _options.streamingMipmapsPriority = Mathf.Clamp(evt.newValue, 0, 255);
                    OnChanged();
                });
            }

            BindEnum<TextureContainerMipmapFilter>(_mipmapFilterField, (o, v) => o.mipmapFilter = v);
            BindToggle(_preserveCoverageToggle, (o, v) => o.preserveCoverage = v);
            if (_alphaCutoffSlider != null)
            {
                _alphaCutoffSlider.RegisterValueChangedCallback(evt =>
                {
                    if (_options == null) return;
                    _options.alphaCutoff = Mathf.Clamp01(evt.newValue);
                    OnChanged();
                });
            }

            BindToggle(_replicateBorderToggle, (o, v) => o.replicateBorder = v);
            BindToggle(_fadeoutToGrayToggle, (o, v) => o.fadeoutToGray = v);
            BindToggle(_ignorePngGammaToggle, (o, v) => o.ignorePngGamma = v);
            BindEnum<TextureContainerSwizzle>(_swizzleRField, (o, v) => o.swizzleR = v);
            BindEnum<TextureContainerSwizzle>(_swizzleGField, (o, v) => o.swizzleG = v);
            BindEnum<TextureContainerSwizzle>(_swizzleBField, (o, v) => o.swizzleB = v);
            BindEnum<TextureContainerSwizzle>(_swizzleAField, (o, v) => o.swizzleA = v);
            BindEnum<TextureWrapMode>(_wrapModeField, (o, v) => o.wrapMode = v);
            BindEnum<FilterMode>(_filterModeField, (o, v) => o.filterMode = v);
            if (_anisoLevelSlider != null)
            {
                _anisoLevelSlider.RegisterValueChangedCallback(evt =>
                {
                    if (_options == null) return;
                    _options.anisoLevel = Mathf.Clamp(evt.newValue, 0, 16);
                    OnChanged();
                });
            }

            BindMaxSize(_defaultMaxSizeField, o => o.defaultPlatform);
            BindEnum<TextureContainerResizeAlgorithm>(_defaultResizeField, (o, v) => o.defaultPlatform.resizeAlgorithm = v);
            BindFormat(_defaultFormatField, _defaultFormats, o => o.defaultPlatform);
            BindEnum<TextureImporterCompression>(_defaultCompressionField, (o, v) => o.defaultPlatform.compression = v);
            BindToggle(_defaultCrunchToggle, (o, v) => o.defaultPlatform.crunchCompression = v);
            if (_defaultCompressorQualitySlider != null)
            {
                _defaultCompressorQualitySlider.RegisterValueChangedCallback(evt =>
                {
                    if (_options == null) return;
                    _options.defaultPlatform.compressorQualityPercent = Mathf.Clamp(evt.newValue, 0, 100);
                    OnChanged();
                });
            }

            BindPlatformOverride(_standaloneOverrideToggle, o => o.standalone);
            BindMaxSize(_standaloneMaxSizeField, o => o.standalone);
            BindEnum<TextureContainerResizeAlgorithm>(_standaloneResizeField, (o, v) => o.standalone.resizeAlgorithm = v);
            BindFormat(_standaloneFormatField, _standaloneFormats, o => o.standalone);
            BindEnum<TextureCompressionQuality>(_standaloneCompressorQualityField, (o, v) => o.standalone.compressorQuality = v);

            BindPlatformOverride(_androidOverrideToggle, o => o.android);
            BindMaxSize(_androidMaxSizeField, o => o.android);
            BindEnum<TextureContainerResizeAlgorithm>(_androidResizeField, (o, v) => o.android.resizeAlgorithm = v);
            BindFormat(_androidFormatField, _androidFormats, o => o.android);
            BindEnum<TextureCompressionQuality>(_androidCompressorQualityField, (o, v) => o.android.compressorQuality = v);
            BindEtc2Fallback(_androidEtc2FallbackField, (o, v) => o.android.etc2FallbackOverride = v);

            BindPlatformOverride(_iosOverrideToggle, o => o.ios);
            BindMaxSize(_iosMaxSizeField, o => o.ios);
            BindEnum<TextureContainerResizeAlgorithm>(_iosResizeField, (o, v) => o.ios.resizeAlgorithm = v);
            BindFormat(_iosFormatField, _iosFormats, o => o.ios);
            BindEnum<TextureCompressionQuality>(_iosCompressorQualityField, (o, v) => o.ios.compressorQuality = v);

            for (var i = 0; i < _tabButtons.Length; i++)
            {
                var index = i;
                _tabButtons[i]?.RegisterCallback<ClickEvent>(_ => SelectTab(index));
            }

            SelectTab(0);
        }

        private void BindToggle(Toggle? field, Action<TextureContainerTextureOptions, bool> setter)
        {
            if (field == null) return;
            field.RegisterValueChangedCallback(evt =>
            {
                if (_options == null) return;
                setter(_options, evt.newValue);
                OnChanged();
            });
        }

        private void BindEnum<T>(EnumField? field, Action<TextureContainerTextureOptions, T> setter)
            where T : Enum
        {
            if (field == null) return;
            field.RegisterValueChangedCallback(evt =>
            {
                if (_options == null || evt.newValue is not T value) return;
                setter(_options, value);
                OnChanged();
            });
        }

        private void BindShape(DropdownField? field, Action<TextureContainerTextureOptions, TextureContainerTextureShape> setter)
        {
            if (field == null) return;
            field.RegisterValueChangedCallback(evt =>
            {
                if (_options == null) return;
                var index = field.choices.IndexOf(evt.newValue);
                if (index < 0 || index >= ShapeValues.Length) return;
                setter(_options, ShapeValues[index]);
                OnChanged();
            });
        }

        private void BindMaxSize(DropdownField? field, Func<TextureContainerTextureOptions, TextureContainerPlatformSettings> getPlatform)
        {
            if (field == null) return;
            field.RegisterValueChangedCallback(evt =>
            {
                if (_options == null) return;
                var index = field.choices.IndexOf(evt.newValue);
                if (index < 0 || index >= MaxSizeValues.Length) return;
                getPlatform(_options).maxSize = MaxSizeValues[index];
                OnChanged();
            });
        }

        private void BindFormat(DropdownField? field, FormatChoices choices,
            Func<TextureContainerTextureOptions, TextureContainerPlatformSettings> getPlatform)
        {
            if (field == null) return;
            field.RegisterValueChangedCallback(evt =>
            {
                if (_options == null) return;
                var index = field.choices.IndexOf(evt.newValue);
                if (index < 0 || index >= choices.Values.Count) return;
                getPlatform(_options).format = choices.Values[index];
                OnChanged();
            });
        }

        private void BindEtc2Fallback(DropdownField? field,
            Action<TextureContainerTextureOptions, TextureContainerEtc2Fallback> setter)
        {
            if (field == null) return;
            field.RegisterValueChangedCallback(evt =>
            {
                if (_options == null) return;
                var index = field.choices.IndexOf(evt.newValue);
                if (index < 0 || index >= Etc2FallbackValues.Length) return;
                setter(_options, Etc2FallbackValues[index]);
                OnChanged();
            });
        }

        private void BindPlatformOverride(Toggle? field,
            Func<TextureContainerTextureOptions, TextureContainerPlatformSettings> getPlatform)
        {
            if (field == null) return;
            field.RegisterValueChangedCallback(evt =>
            {
                if (_options == null) return;
                getPlatform(_options).overridden = evt.newValue;
                OnChanged();
            });
        }

        private void BindMipmapLimitGroup(DropdownField? field, Action<TextureContainerTextureOptions, string> setter)
        {
            if (field == null) return;
            field.RegisterValueChangedCallback(evt =>
            {
                if (_options == null) return;
                var index = field.choices.IndexOf(evt.newValue);
                if (index < 0 || index >= _limitGroupValues.Count) return;
                setter(_options, _limitGroupValues[index]);
                OnChanged();
            });
        }

        private void OnChanged()
        {
            UpdateEnabledStates();
            _onChanged();
        }

        private void SelectTab(int index)
        {
            _selectedTab = Mathf.Clamp(index, 0, _platformPanels.Length - 1);
            for (var i = 0; i < _platformPanels.Length; i++)
            {
                if (_platformPanels[i] != null)
                    _platformPanels[i]!.style.display =
                        i == _selectedTab ? DisplayStyle.Flex : DisplayStyle.None;
                if (_tabButtons[i] == null) continue;
                _tabButtons[i]!.EnableInClassList("texture-container__tab--active", i == _selectedTab);
            }
        }

        internal void Refresh()
        {
            if (_options == null) return;
            _options.Normalize();
            var o = _options;
            RefreshFormatChoices(o.textureType);

            SetEnum(_textureTypeField, o.textureType);
            SetDropdown(_textureShapeField, ShapeLabels, IndexOf(ShapeValues, o.textureShape));
            _sRGBColorToggle?.SetValueWithoutNotify(o.sRGBColor);
            SetEnum(_alphaSourceField, o.alphaSource);
            _alphaIsTransparencyToggle?.SetValueWithoutNotify(o.alphaIsTransparency);
            SetEnum(_npotScaleField, o.npotScale);
            _readableToggle?.SetValueWithoutNotify(o.readable);
            _virtualTextureOnlyToggle?.SetValueWithoutNotify(o.virtualTextureOnly);
            _mipmapsToggle?.SetValueWithoutNotify(o.mipmaps);
            _useMipmapLimitsToggle?.SetValueWithoutNotify(o.useMipmapLimits);
            RefreshMipmapLimitGroupChoices(o.mipmapLimitGroup);
            _mipStreamingToggle?.SetValueWithoutNotify(o.mipStreaming);
            _priorityField?.SetValueWithoutNotify(o.streamingMipmapsPriority);
            SetEnum(_mipmapFilterField, o.mipmapFilter);
            _preserveCoverageToggle?.SetValueWithoutNotify(o.preserveCoverage);
            _alphaCutoffSlider?.SetValueWithoutNotify(o.alphaCutoff);
            _replicateBorderToggle?.SetValueWithoutNotify(o.replicateBorder);
            _fadeoutToGrayToggle?.SetValueWithoutNotify(o.fadeoutToGray);
            _ignorePngGammaToggle?.SetValueWithoutNotify(o.ignorePngGamma);
            SetEnum(_swizzleRField, o.swizzleR);
            SetEnum(_swizzleGField, o.swizzleG);
            SetEnum(_swizzleBField, o.swizzleB);
            SetEnum(_swizzleAField, o.swizzleA);
            SetEnum(_wrapModeField, o.wrapMode);
            SetEnum(_filterModeField, o.filterMode);
            _anisoLevelSlider?.SetValueWithoutNotify(Mathf.Clamp(o.anisoLevel, 0, 16));

            RefreshPlatform(o.defaultPlatform, _defaultMaxSizeField, _defaultResizeField, _defaultFormatField,
                _defaultFormats);
            SetEnum(_defaultCompressionField, o.defaultPlatform.compression);
            _defaultCrunchToggle?.SetValueWithoutNotify(o.defaultPlatform.crunchCompression);
            _defaultCompressorQualitySlider?.SetValueWithoutNotify(
                Mathf.Clamp(o.defaultPlatform.compressorQualityPercent, 0, 100));

            _standaloneOverrideToggle?.SetValueWithoutNotify(o.standalone.overridden);
            RefreshPlatform(o.standalone, _standaloneMaxSizeField, _standaloneResizeField, _standaloneFormatField,
                _standaloneFormats);
            SetEnum(_standaloneCompressorQualityField, o.standalone.compressorQuality);

            _androidOverrideToggle?.SetValueWithoutNotify(o.android.overridden);
            RefreshPlatform(o.android, _androidMaxSizeField, _androidResizeField, _androidFormatField,
                _androidFormats);
            SetEnum(_androidCompressorQualityField, o.android.compressorQuality);
            RefreshEtc2Fallback(o.android.etc2FallbackOverride);

            _iosOverrideToggle?.SetValueWithoutNotify(o.ios.overridden);
            RefreshPlatform(o.ios, _iosMaxSizeField, _iosResizeField, _iosFormatField, _iosFormats);
            SetEnum(_iosCompressorQualityField, o.ios.compressorQuality);

            UpdateEnabledStates();
        }

        private static void SetEnum<T>(EnumField? field, T value) where T : Enum
        {
            field?.SetValueWithoutNotify(value);
        }

        private static int IndexOf<T>(T[] values, T value)
        {
            return Array.IndexOf(values, value);
        }

        private static void SetDropdown(DropdownField? field, IReadOnlyList<string> labels, int index)
        {
            if (field == null) return;
            if (index < 0 || index >= labels.Count) index = 0;
            field.SetValueWithoutNotify(labels[index]);
        }

        private void RefreshPlatform(TextureContainerPlatformSettings platform, DropdownField? maxSizeField,
            EnumField? resizeField, DropdownField? formatField, FormatChoices formatChoices)
        {
            maxSizeField?.SetValueWithoutNotify(TextureContainerTextureFactory.NormalizeMaxSize(platform.maxSize)
                .ToString());
            if (resizeField != null) resizeField.SetValueWithoutNotify(platform.resizeAlgorithm);
            if (formatField != null)
            {
                if (TextureContainerFormatCatalog.IsAutomatic(platform.format))
                {
                    formatField.SetValueWithoutNotify(GetFormatLabel(platform.format));
                    return;
                }

                EnsureFormatChoice(formatChoices, formatField, platform.format);
                var formatIndex = formatChoices.Values.IndexOf(platform.format);
                formatField.SetValueWithoutNotify(formatChoices.Labels[Mathf.Max(0, formatIndex)]);
            }
        }

        private void RefreshEtc2Fallback(TextureContainerEtc2Fallback fallback)
        {
            if (_androidEtc2FallbackField == null) return;
            var index = IndexOf(Etc2FallbackValues, fallback);
            _androidEtc2FallbackField.SetValueWithoutNotify(Etc2Label(Etc2FallbackValues[Mathf.Clamp(index, 0,
                Etc2FallbackValues.Length - 1)]));
        }

        private void RefreshMipmapLimitGroupChoices(string current)
        {
            if (_mipmapLimitGroupField == null) return;
            var groups = GetMipmapLimitGroups();
            var labels = new List<string> { "label.texture_container.mipmap_limit_group_none".S() };
            _limitGroupValues.Clear();
            _limitGroupValues.Add("");
            foreach (var group in groups)
            {
                if (string.IsNullOrEmpty(group)) continue;
                labels.Add(group);
                _limitGroupValues.Add(group);
            }

            if (!string.IsNullOrEmpty(current) && !_limitGroupValues.Contains(current))
            {
                labels.Add(current);
                _limitGroupValues.Add(current);
            }

            _mipmapLimitGroupField.choices = labels;
            var index = _limitGroupValues.IndexOf(current ?? "");
            if (index < 0) index = 0;
            _mipmapLimitGroupField.SetValueWithoutNotify(labels[index]);
        }

        private static readonly Func<string[]>? MipmapLimitGroupsGetter = CreateMipmapLimitGroupsGetter();

        private static Func<string[]>? CreateMipmapLimitGroupsGetter()
        {
            var type = ReflectionUtils.FindType("UnityEngine.TextureMipmapLimitGroups");
            if (type == null) return null;
            try
            {
                return ReflectionWrapper.GetDelegate<Func<string[]>>(type, "GetGroups");
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string[] GetMipmapLimitGroups()
        {
            try
            {
                return MipmapLimitGroupsGetter?.Invoke() ?? Array.Empty<string>();
            }
            catch (Exception)
            {
                return Array.Empty<string>();
            }
        }

        private void UpdateEnabledStates()
        {
            if (_options == null) return;
            var o = _options;

            _alphaIsTransparencyToggle?.SetEnabled(o.alphaSource != TextureContainerAlphaSource.None);
            _useMipmapLimitsToggle?.SetEnabled(o.mipmaps);
            _mipmapLimitGroupField?.SetEnabled(o.mipmaps && o.useMipmapLimits);
            _mipStreamingToggle?.SetEnabled(o.mipmaps);
            _priorityField?.SetEnabled(o.mipmaps && o.mipStreaming);
            _mipmapFilterField?.SetEnabled(o.mipmaps);
            _preserveCoverageToggle?.SetEnabled(o.mipmaps);
            _alphaCutoffSlider?.SetEnabled(o.mipmaps && o.preserveCoverage);
            _replicateBorderToggle?.SetEnabled(o.mipmaps);
            _fadeoutToGrayToggle?.SetEnabled(o.mipmaps);
            var defaultFormat = o.defaultPlatform.format;
            var defaultAutomatic = TextureContainerFormatCatalog.IsAutomatic(defaultFormat);
            var defaultExplicitCompressed = !defaultAutomatic &&
                                            TextureContainerTextureFactory.IsCompressedFormat(defaultFormat) &&
                                            TextureContainerFormatCatalog.RequiresCompressionQuality(defaultFormat);
            var defaultCompressionUsable =
                o.defaultPlatform.compression != TextureImporterCompression.Uncompressed;
            var defaultCanCrunch = defaultAutomatic || defaultFormat is TextureImporterFormat.DXT1
                or TextureImporterFormat.DXT5 or TextureImporterFormat.ETC2_RGBA8;

            SetVisible(_defaultCompressionField, defaultAutomatic);
            SetVisible(_defaultCrunchToggle, defaultCanCrunch);
            _defaultCrunchToggle?.SetEnabled(defaultCanCrunch &&
                                               (defaultAutomatic ? defaultCompressionUsable : true));
            var defaultCompressorUsable = defaultExplicitCompressed ||
                                          (defaultAutomatic && defaultCompressionUsable &&
                                           o.defaultPlatform.crunchCompression);
            SetVisible(_defaultCompressorQualitySlider, defaultCompressorUsable);
            _defaultCompressorQualitySlider?.SetEnabled(defaultCompressorUsable);

            SetPlatformEnabled(o.standalone.overridden, _standaloneMaxSizeField, _standaloneResizeField,
                _standaloneFormatField, _standaloneCompressorQualityField, null, o.standalone.format);
            SetPlatformEnabled(o.android.overridden, _androidMaxSizeField, _androidResizeField, _androidFormatField,
                _androidCompressorQualityField, _androidEtc2FallbackField, o.android.format);
            SetPlatformEnabled(o.ios.overridden, _iosMaxSizeField, _iosResizeField, _iosFormatField,
                _iosCompressorQualityField, null, o.ios.format);
        }

        private static void SetVisible(VisualElement? element, bool visible)
        {
            if (element != null)
                element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private static void SetPlatformEnabled(bool enabled, DropdownField? maxSize, EnumField? resize,
            DropdownField? format, EnumField? quality, DropdownField? extra, TextureImporterFormat selectedFormat)
        {
            maxSize?.SetEnabled(enabled);
            resize?.SetEnabled(enabled);
            format?.SetEnabled(enabled);
            var showQuality = TextureContainerFormatCatalog.IsAutomatic(selectedFormat) ||
                              TextureContainerFormatCatalog.RequiresCompressionQuality(selectedFormat);
            SetVisible(quality, showQuality);
            quality?.SetEnabled(enabled);
            extra?.SetEnabled(enabled);
        }
    }
}
