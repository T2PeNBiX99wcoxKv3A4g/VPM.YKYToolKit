using System;
using System.Collections.Generic;
using io.github.ykysnk.Localization.Editor;
using io.github.ykysnk.utils.Editor;
using io.github.ykysnk.utils.Extensions;
using io.github.ykysnk.utils.NonUdon.Reflection;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    [CustomPropertyDrawer(typeof(UpmPackageListWrapper))]
    public class UpmPackageListWrapperEditor : PropertyDrawer
    {
        public override VisualElement CreatePropertyGUI(SerializedProperty property)
        {
            var uxml =
                AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(
                    AssetDatabase.GUIDToAssetPath("7271de2a351dc6441afe753991cb0c25"));

            if (uxml == null) return BasicEditor.CreateUxmlImportErrorUI();

            var tree = uxml.CloneTree();
            tree.UILocalize(false);
            YkyTheme.Apply(tree);
            tree.Bind(property.serializedObject);

            var importButton = tree.Q<Button>("import");
            importButton.clicked += () =>
            {
                var indexStr = property.propertyPath.MiddlePath('[', ']');
                if (!int.TryParse(indexStr, out var index)) return;
                var path = property.propertyPath;
                var arrayMarker = path.IndexOf(".Array.data[", StringComparison.Ordinal);
                var fieldName = arrayMarker >= 0 ? path.Substring(0, arrayMarker) : path;
                if (!Reflect.For(property.serializedObject.targetObject).Field(fieldName)
                        .TryGet<List<UpmPackageListWrapper>>(out var list) || list == null)
                    return;
                UpmInstallerWindow.ImportPackages(list[index]);
            };

            var foldout = tree.Q<Foldout>();
            foldout.schedule.Execute(() => foldout.value = false);

            // The built-in count is an editable int field that reads as a black box; a read-only pill matches the
            // localization list header instead.
            var packagesProperty = property.FindPropertyRelative("wrapPackages");
            var countLabel = new Label(packagesProperty.arraySize.ToString());
            countLabel.AddToClassList("yky-count");
            foldout.Q<VisualElement>(className: "unity-foldout__input")?.Add(countLabel);
            countLabel.TrackPropertyValue(packagesProperty, p => countLabel.text = p.arraySize.ToString());

            return tree;
        }
    }
}