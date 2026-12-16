using System;
using System.Collections.Generic;
using System.Linq;
using io.github.ykysnk.Localization.Editor;
using io.github.ykysnk.utils.Editor;
using io.github.ykysnk.utils.Extensions;
#if YKYTOOLKIT_LILEDITORTOOLBOX
using io.github.ykysnk.ykyToolkit.Editor.Patches;
#endif
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal static class PreferencesPage
    {
        [MenuItem("Tools/YKYToolkit/Preferences", false, Util.Three - 1)]
        private static void OpenPreferences() => SettingsService.OpenUserPreferences("Preferences/YKYToolkit");

        [SettingsProvider]
        public static SettingsProvider CreateMyPreferencesProvider()
        {
            var provider = new SettingsProvider("Preferences/YKYToolkit", SettingsScope.User)
            {
                label = "YKY Toolkit",

                activateHandler = (searchContext, root) =>
                {
                    var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(
                        AssetDatabase.GUIDToAssetPath("a15da8d2cfd690e428145ca535509163"));

                    if (uxml == null)
                    {
                        root.Add(BasicEditor.CreateUxmlImportErrorUI());
                        return;
                    }

                    var tree = uxml.CloneTree();
                    tree.UILocalize(false);
                    YkyTheme.Apply(tree);
                    root.Add(tree);

                    // The Settings window reuses the provider UI, so the scroll view can keep an old offset and hide
                    // the header. Every activation starts at the top.
                    var scroll = tree.Q<ScrollView>();
                    if (scroll != null) scroll.scrollOffset = Vector2.zero;

                    var helper = LocalizationHelper.For(typeof(PreferencesPage).Assembly);
                    var languageHost = tree.Q<VisualElement>("languagePickerHost");
                    if (languageHost != null)
                    {
                        var languages = helper.Languages.ToList();
                        var names = helper.LanguageNames;
                        var selected = Math.Max(0, languages.IndexOf(helper.SelectedLanguage));

                        string Name(string id)
                        {
                            var index = languages.IndexOf(id);
                            return index >= 0 && index < names.Count ? names[index] : id;
                        }

                        var languagePicker = new PopupField<string>("", languages, selected, Name, Name);
                        languagePicker.AddToClassList("yky-language-picker");
                        languagePicker.RegisterValueChangedCallback(evt =>
                        {
                            if (!string.IsNullOrEmpty(evt.newValue)) helper.SelectedLanguage = evt.newValue;
                        });
                        languageHost.Add(languagePicker);
                    }

                    var accentField = tree.Q<ColorField>("accentColor");
                    accentField.showAlpha = false;
                    accentField.SetValueWithoutNotify(YkyTheme.Accent);
                    accentField.RegisterValueChangedCallback(evt => YkyTheme.Accent = evt.newValue);

                    tree.Q<Button>("resetAppearance").clicked += () =>
                    {
                        YkyTheme.Reset();
                        accentField.SetValueWithoutNotify(YkyTheme.Accent);
                    };

                    var allowAsyncCompilationToggle = tree.Q<Toggle>("allowAsyncCompilation");
                    allowAsyncCompilationToggle.SetValueWithoutNotify(ShaderAsync.AllowAsyncCompilation);
                    allowAsyncCompilationToggle.RegisterValueChangedCallback(evt =>
                        ShaderAsync.AllowAsyncCompilation = evt.newValue);

                    var deleteSelectedWarnWindowToggle = tree.Q<Toggle>("deleteSelectedWarnWindow");
                    deleteSelectedWarnWindowToggle.SetValueWithoutNotify(NewDelete.ShowWarnWindow);
                    deleteSelectedWarnWindowToggle.RegisterValueChangedCallback(evt =>
                        NewDelete.ShowWarnWindow = evt.newValue);

                    var protectedDirectories = new List<string>(DeletePathGuard.ExtraProtectedDirectories);
                    var protectedCount = tree.Q<Label>("protectedDirectoryCount");
                    var protectedList = tree.Q<ListView>("extraProtectedDirectories");

                    void UpdateProtectedCount()
                    {
                        if (protectedCount != null) protectedCount.text = protectedDirectories.Count.ToString();
                    }

                    void SaveProtected()
                    {
                        DeletePathGuard.ExtraProtectedDirectories = protectedDirectories;
                        UpdateProtectedCount();
                    }

                    protectedList.makeItem = () =>
                    {
                        var row = new VisualElement();
                        row.AddToClassList("row");

                        var field = new TextField { name = "path" };
                        field.AddToClassList("cell");
                        field.RegisterValueChangedCallback(evt =>
                        {
                            if (row.userData is not int index || index < 0 || index >= protectedDirectories.Count)
                                return;
                            protectedDirectories[index] = evt.newValue;
                            SaveProtected();
                        });

                        row.Add(field);
                        return row;
                    };
                    protectedList.bindItem = (element, index) =>
                    {
                        element.userData = index;
                        var text = index >= 0 && index < protectedDirectories.Count
                            ? protectedDirectories[index]
                            : "";
                        element.Q<TextField>("path").SetValueWithoutNotify(text);
                    };
                    protectedList.itemsSource = protectedDirectories;
                    protectedList.Rebuild();
                    UpdateProtectedCount();

                    void RemoveSelectedProtected()
                    {
                        var selected = protectedList.selectedIndices.OrderByDescending(index => index).ToList();
                        if (selected.Count == 0) return;

                        foreach (var index in selected)
                            if (index >= 0 && index < protectedDirectories.Count)
                                protectedDirectories.RemoveAt(index);

                        SaveProtected();
                        protectedList.Rebuild();
                        UpdateProtectedCount();
                    }

                    protectedList.AddFooterButtons(
                        add: () =>
                        {
                            protectedDirectories.Add("");
                            SaveProtected();
                            protectedList.Rebuild();
                        },
                        remove: RemoveSelectedProtected,
                        reset: () =>
                        {
                            DeletePathGuard.ResetExtras();
                            protectedDirectories.Clear();
                            protectedList.Rebuild();
                            UpdateProtectedCount();
                        },
                        resetTooltip: "label.import_watcher.reset_colors".S());

                    var enableDiscordRichPresenceToggle = tree.Q<Toggle>("enableDiscordRichPresence");
                    enableDiscordRichPresenceToggle.SetValueWithoutNotify(DiscordEditorRPC.EnableDiscordRichPresence);
                    enableDiscordRichPresenceToggle.RegisterValueChangedCallback(evt =>
                        DiscordEditorRPC.EnableDiscordRichPresence = evt.newValue);

                    var enhancedTransformInspectorToggle = tree.Q<Toggle>("enhancedTransformInspector");
                    enhancedTransformInspectorToggle.SetValueWithoutNotify(EnhancedTransformInspector.IsEnabled);
                    enhancedTransformInspectorToggle.RegisterValueChangedCallback(evt =>
                        EnhancedTransformInspector.IsEnabled = evt.newValue);

                    var inspectorComponentIconsToggle = tree.Q<Toggle>("inspectorComponentIcons");
#if YKYTOOLKIT_LILEDITORTOOLBOX
                    inspectorComponentIconsToggle.SetValueWithoutNotify(
                        LilEditorToolboxIconPatches.InspectorIconsEnabled);
                    inspectorComponentIconsToggle.RegisterValueChangedCallback(evt =>
                        LilEditorToolboxIconPatches.InspectorIconsEnabled = evt.newValue);
#else
                    // The icons live in lilEditorToolbox, so the switch has nothing to offer without it.
                    inspectorComponentIconsToggle.style.display = DisplayStyle.None;
#endif

                    var deleteHistoryManagerMaxRecordsField = tree.Q<SliderInt>("deleteHistoryManagerMaxRecords");
                    deleteHistoryManagerMaxRecordsField.SetValueWithoutNotify(DeleteHistoryManager.MaxRecords);
                    deleteHistoryManagerMaxRecordsField.RegisterValueChangedCallback(evt =>
                        DeleteHistoryManager.MaxRecords = evt.newValue);

                    tree.Q<Button>("resetGeneral").clicked += () =>
                    {
                        ShaderAsync.ResetSettings();
                        NewDelete.ResetSettings();
                        DiscordEditorRPC.ResetSettings();
                        EnhancedTransformInspector.ResetSettings();
#if YKYTOOLKIT_LILEDITORTOOLBOX
                        LilEditorToolboxIconPatches.ResetSettings();
#endif
                        allowAsyncCompilationToggle.SetValueWithoutNotify(ShaderAsync.AllowAsyncCompilation);
                        deleteSelectedWarnWindowToggle.SetValueWithoutNotify(NewDelete.ShowWarnWindow);
                        enableDiscordRichPresenceToggle.SetValueWithoutNotify(
                            DiscordEditorRPC.EnableDiscordRichPresence);
                        enhancedTransformInspectorToggle.SetValueWithoutNotify(EnhancedTransformInspector.IsEnabled);
#if YKYTOOLKIT_LILEDITORTOOLBOX
                        inspectorComponentIconsToggle.SetValueWithoutNotify(
                            LilEditorToolboxIconPatches.InspectorIconsEnabled);
#endif
                    };

                    tree.Q<Button>("resetDeleteHistory").clicked += () =>
                    {
                        DeleteHistoryManager.ResetSettings();
                        deleteHistoryManagerMaxRecordsField.SetValueWithoutNotify(DeleteHistoryManager.MaxRecords);
                    };

                    var importWatcherColorField = tree.Q<ColorField>("importWatcherColor");
                    importWatcherColorField.SetValueWithoutNotify(ImportWatcher.HighlightColor);
                    importWatcherColorField.RegisterValueChangedCallback(evt =>
                        ImportWatcher.HighlightColor = evt.newValue);

                    var importWatcherDurationField = tree.Q<SliderInt>("importWatcherDuration");
                    importWatcherDurationField.SetValueWithoutNotify(ImportWatcher.Duration);
                    importWatcherDurationField.RegisterValueChangedCallback(evt =>
                        ImportWatcher.Duration = evt.newValue);

                    var importWatcherMaxSessionsField = tree.Q<SliderInt>("importWatcherMaxSessionsField");
                    importWatcherMaxSessionsField.SetValueWithoutNotify(ImportHistoryManager.MaxSessions);
                    importWatcherMaxSessionsField.RegisterValueChangedCallback(evt =>
                        ImportHistoryManager.MaxSessions = evt.newValue);

                    var colorCount = tree.Q<Label>("fileColorCount");
                    var newColorList = new List<ImportWatcherFileColor?>(ImportWatcher.ColorList);

                    void UpdateColorCount()
                    {
                        if (colorCount != null) colorCount.text = newColorList.Count.ToString();
                    }

                    var fileColorsField = tree.Q<ListView>("importWatcherFileExtensionColors");
                    fileColorsField.makeItem = () => ImportWatcherFileColorRow.Create(
                        _ => SaveColorList(),
                        value =>
                        {
                            newColorList.Remove(value);
                            SaveColorList();
                            fileColorsField.Rebuild();
                        });
                    fileColorsField.bindItem = (element, index) =>
                    {
                        var value = newColorList.GetValueOrDefault(index) ??
                                    new ImportWatcherFileColor("", ImportWatcherFileColor.DefaultColor);
                        element.userData = value;
                        element.Q<TextField>("fileExtension").SetValueWithoutNotify(value.fileExtension);
                        element.Q<ColorField>("color").SetValueWithoutNotify(value.color);
                    };
                    fileColorsField.itemsSource = newColorList;
                    fileColorsField.Rebuild();
                    UpdateColorCount();

                    // Editing a row only writes the value back; rebuilding here would recycle the row and drop focus
                    // while the user is still typing.
                    void SaveColorList()
                    {
                        ImportWatcher.ColorList = newColorList
                            .Select(value => value ?? new ImportWatcherFileColor("", ImportWatcherFileColor.DefaultColor))
                            .ToList();
                        UpdateColorCount();
                    }

                    void SaveAndRebuildColorList()
                    {
                        SaveColorList();
                        fileColorsField.Rebuild();
                    }

                    void RemoveSelectedColors()
                    {
                        var selected = fileColorsField.selectedIndices.OrderByDescending(index => index).ToList();
                        if (selected.Count == 0) return;

                        foreach (var index in selected)
                            if (index >= 0 && index < newColorList.Count)
                                newColorList.RemoveAt(index);

                        SaveAndRebuildColorList();
                    }

                    fileColorsField.AddFooterButtons(
                        add: () =>
                        {
                            newColorList.Add(new ImportWatcherFileColor("", ImportWatcherFileColor.DefaultColor));
                            SaveAndRebuildColorList();
                        },
                        remove: RemoveSelectedColors,
                        reset: () =>
                        {
                            newColorList.Clear();
                            foreach (var color in ImportWatcherFileColor.DefaultColors)
                                newColorList.Add(color);
                            SaveAndRebuildColorList();
                        },
                        resetTooltip: "label.import_watcher.reset_colors".S());

                    tree.Q<Button>("resetImportWatcher").clicked += () =>
                    {
                        ImportWatcher.ResetSettings();
                        ImportHistoryManager.ResetSettings();
                        importWatcherColorField.SetValueWithoutNotify(ImportWatcher.HighlightColor);
                        importWatcherDurationField.SetValueWithoutNotify(ImportWatcher.Duration);
                        importWatcherMaxSessionsField.SetValueWithoutNotify(ImportHistoryManager.MaxSessions);
                    };
                }
            };

            return provider;
        }
    }
}
