using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using io.github.ykysnk.Localization.Editor;
using io.github.ykysnk.utils;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>Shared Inspector view for the TextureImporter-style options of texture and mask containers.</summary>
    internal sealed class TextureContainerOptionsView
    {
        private static readonly int[] MaxSizeValues = TextureContainerTextureFactory.MaxSizeOptions;
        private static readonly TextureContainerTextureShape[] ShapeValues =
        {
            TextureContainerTextureShape.Texture2D,
            TextureContainerTextureShape.TextureCube,
            TextureContainerTextureShape.Texture2DArray,
            TextureContainerTextureShape.Texture3D
        };
        private static readonly string[] ShapeLabels = { "2D", "Cube", "Array", "3D" };
        private static readonly TextureContainerFormat[] FormatValues =
        {
            TextureContainerFormat.Automatic,
            TextureContainerFormat.DXT1,
            TextureContainerFormat.DXT5,
            TextureContainerFormat.BC7,
            TextureContainerFormat.ASTC4x4,
            TextureContainerFormat.ASTC6x6,
            TextureContainerFormat.ASTC8x8,
            TextureContainerFormat.ETC2RGBA8,
            TextureContainerFormat.RGBA32,
            TextureContainerFormat.RGB24
        };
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

        private static string FormatLabel(TextureContainerFormat format) => format switch
        {
            TextureContainerFormat.Automatic => "label.texture_container.format_automatic".S(),
            TextureContainerFormat.DXT1 => "label.texture_container.format_dxt1".S(),
            TextureContainerFormat.DXT5 => "label.texture_container.format_dxt5".S(),
            TextureContainerFormat.BC7 => "label.texture_container.format_bc7".S(),
            TextureContainerFormat.ASTC4x4 => "label.texture_container.format_astc4x4".S(),
            TextureContainerFormat.ASTC6x6 => "label.texture_container.format_astc6x6".S(),
            TextureContainerFormat.ASTC8x8 => "label.texture_container.format_astc8x8".S(),
            TextureContainerFormat.ETC2RGBA8 => "label.texture_container.format_etc2".S(),
            TextureContainerFormat.RGBA32 => "label.texture_container.format_rgba32".S(),
            TextureContainerFormat.RGB24 => "label.texture_container.format_rgb24".S(),
            _ => format.ToString()
        };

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
            SetChoices(_defaultFormatField, FormatValues.Select(FormatLabel).ToList());
            SetChoices(_standaloneFormatField, FormatValues.Select(FormatLabel).ToList());
            SetChoices(_androidFormatField, FormatValues.Select(FormatLabel).ToList());
            SetChoices(_iosFormatField, FormatValues.Select(FormatLabel).ToList());
            SetChoices(_androidEtc2FallbackField, Etc2FallbackValues.Select(Etc2Label).ToList());
            SetMaxSizeChoices(_defaultMaxSizeField);
            SetMaxSizeChoices(_standaloneMaxSizeField);
            SetMaxSizeChoices(_androidMaxSizeField);
            SetMaxSizeChoices(_iosMaxSizeField);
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
            BindEnum<TextureContainerTextureType>(_textureTypeField, (o, v) => o.textureType = v);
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
            BindFormat(_defaultFormatField, o => o.defaultPlatform);
            BindEnum<TextureContainerCompressionMode>(_defaultCompressionField, (o, v) => o.defaultPlatform.compression = v);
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
            BindFormat(_standaloneFormatField, o => o.standalone);
            BindEnum<TextureCompressionQuality>(_standaloneCompressorQualityField, (o, v) => o.standalone.compressorQuality = v);

            BindPlatformOverride(_androidOverrideToggle, o => o.android);
            BindMaxSize(_androidMaxSizeField, o => o.android);
            BindEnum<TextureContainerResizeAlgorithm>(_androidResizeField, (o, v) => o.android.resizeAlgorithm = v);
            BindFormat(_androidFormatField, o => o.android);
            BindEnum<TextureCompressionQuality>(_androidCompressorQualityField, (o, v) => o.android.compressorQuality = v);
            BindEtc2Fallback(_androidEtc2FallbackField, (o, v) => o.android.etc2FallbackOverride = v);

            BindPlatformOverride(_iosOverrideToggle, o => o.ios);
            BindMaxSize(_iosMaxSizeField, o => o.ios);
            BindEnum<TextureContainerResizeAlgorithm>(_iosResizeField, (o, v) => o.ios.resizeAlgorithm = v);
            BindFormat(_iosFormatField, o => o.ios);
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

        private void BindFormat(DropdownField? field, Func<TextureContainerTextureOptions, TextureContainerPlatformSettings> getPlatform)
        {
            if (field == null) return;
            field.RegisterValueChangedCallback(evt =>
            {
                if (_options == null) return;
                var index = field.choices.IndexOf(evt.newValue);
                if (index < 0 || index >= FormatValues.Length) return;
                getPlatform(_options).format = FormatValues[index];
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

            RefreshPlatform(o.defaultPlatform, _defaultMaxSizeField, _defaultResizeField, _defaultFormatField);
            SetEnum(_defaultCompressionField, o.defaultPlatform.compression);
            _defaultCrunchToggle?.SetValueWithoutNotify(o.defaultPlatform.crunchCompression);
            _defaultCompressorQualitySlider?.SetValueWithoutNotify(
                Mathf.Clamp(o.defaultPlatform.compressorQualityPercent, 0, 100));

            _standaloneOverrideToggle?.SetValueWithoutNotify(o.standalone.overridden);
            RefreshPlatform(o.standalone, _standaloneMaxSizeField, _standaloneResizeField, _standaloneFormatField);
            SetEnum(_standaloneCompressorQualityField, o.standalone.compressorQuality);

            _androidOverrideToggle?.SetValueWithoutNotify(o.android.overridden);
            RefreshPlatform(o.android, _androidMaxSizeField, _androidResizeField, _androidFormatField);
            SetEnum(_androidCompressorQualityField, o.android.compressorQuality);
            RefreshEtc2Fallback(o.android.etc2FallbackOverride);

            _iosOverrideToggle?.SetValueWithoutNotify(o.ios.overridden);
            RefreshPlatform(o.ios, _iosMaxSizeField, _iosResizeField, _iosFormatField);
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

        private static void RefreshPlatform(TextureContainerPlatformSettings platform, DropdownField? maxSizeField,
            EnumField? resizeField, DropdownField? formatField)
        {
            maxSizeField?.SetValueWithoutNotify(TextureContainerTextureFactory.NormalizeMaxSize(platform.maxSize)
                .ToString());
            if (resizeField != null) resizeField.SetValueWithoutNotify(platform.resizeAlgorithm);
            var formatIndex = IndexOf(FormatValues, platform.format);
            if (formatField != null)
                formatField.SetValueWithoutNotify(FormatLabel(FormatValues[Mathf.Clamp(formatIndex, 0,
                    FormatValues.Length - 1)]));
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

        private static string[] GetMipmapLimitGroups()
        {
            try
            {
                var type = typeof(QualitySettings).Assembly.GetType("UnityEngine.TextureMipmapLimitGroups");
                var method = type?.GetMethod("GetGroups",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                return method?.Invoke(null, null) as string[] ?? Array.Empty<string>();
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
            var defaultAutomatic = defaultFormat == TextureContainerFormat.Automatic;
            var defaultUncompressed = defaultFormat is TextureContainerFormat.RGBA32 or TextureContainerFormat.RGB24;
            var defaultExplicitCompressed = !defaultAutomatic && !defaultUncompressed;
            var defaultCompressionUsable =
                o.defaultPlatform.compression != TextureContainerCompressionMode.Uncompressed;
            var defaultCanCrunch = defaultFormat is TextureContainerFormat.Automatic or TextureContainerFormat.DXT1
                or TextureContainerFormat.DXT5 or TextureContainerFormat.ETC2RGBA8;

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
            DropdownField? format, EnumField? quality, DropdownField? extra, TextureContainerFormat selectedFormat)
        {
            maxSize?.SetEnabled(enabled);
            resize?.SetEnabled(enabled);
            format?.SetEnabled(enabled);
            var uncompressed = selectedFormat is TextureContainerFormat.RGBA32 or TextureContainerFormat.RGB24;
            SetVisible(quality, !uncompressed);
            quality?.SetEnabled(enabled);
            extra?.SetEnabled(enabled);
        }
    }
}
