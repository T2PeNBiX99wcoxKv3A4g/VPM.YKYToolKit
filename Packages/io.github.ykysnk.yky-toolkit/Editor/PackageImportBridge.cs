#if UNITY_EDITOR
using System;
using System.Collections;
using System.Reflection;
using io.github.ykysnk.utils;
using io.github.ykysnk.utils.NonUdon;
using io.github.ykysnk.utils.NonUdon.Reflection;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Reflection access to Unity's internal package import wizard types and data, through the toolkit's
    ///     <see cref="Reflect" /> and <see cref="ReflectionUtils" /> helpers. The importer window is not public API and
    ///     its item type is internal, so the window reads the wizard state and item fields without compiling against
    ///     them.
    /// </summary>
    internal static class PackageImportBridge
    {
        internal static readonly Type? WizardType = ReflectionUtils.FindType("UnityEditor.PackageImportWizard");
        internal static readonly Type? ItemType = ReflectionUtils.FindType("UnityEditor.ImportPackageItem");
        internal static readonly Type? ImportWindowType = ReflectionUtils.FindType("UnityEditor.PackageImport");

        internal static bool IsSupported => WizardType != null && ItemType != null && ImportWindowType != null;

        internal static MethodInfo? ShowImportWindowMethod =>
            WizardType == null ? null : ReflectionUtils.FindMethod(WizardType, "ShowImportWindow");

        internal static MethodInfo? CloseImportWindowMethod =>
            WizardType == null ? null : ReflectionUtils.FindMethod(WizardType, "CloseImportWindow");

        internal static object? WizardInstance
        {
            get
            {
                if (WizardType == null) return null;
                try
                {
                    return Reflect.For(WizardType).Property("instance").TryGet<object>(out var value) ? value : null;
                }
                catch (Exception)
                {
                    return null;
                }
            }
        }

        internal static string GetWizardString(object? wizard, string fieldName) =>
            GetFieldValue(wizard, fieldName) as string ?? string.Empty;

        internal static bool GetWizardBool(object? wizard, string fieldName) =>
            GetFieldValue(wizard, fieldName) is bool value && value;

        internal static IList? GetWizardList(object? wizard, string fieldName) =>
            GetFieldValue(wizard, fieldName) as IList;

        internal static object? GetWizardItems(object? wizard, string fieldName) =>
            GetFieldValue(wizard, fieldName);

        internal static void SetWizardField(object? wizard, string fieldName, object? value)
        {
            if (wizard == null) return;
            try
            {
                Reflect.For(wizard).Field(fieldName).Set(value);
            }
            catch (Exception exception)
            {
                Utils.LogWarning(nameof(PackageImportBridge),
                    $"Failed to set package import wizard field '{fieldName}': {exception.Message}");
            }
        }

        internal static void ClearWizardData(object? wizard)
        {
            if (wizard == null) return;
            try
            {
                Reflect.For(wizard).Method("ClearImportData").TryInvoke(out _);
            }
            catch (Exception exception)
            {
                Utils.LogWarning(nameof(PackageImportBridge),
                    $"Failed to clear package import wizard data: {exception.Message}");
            }
        }

        internal static void DoNextStep(object? wizard, object? items)
        {
            if (wizard == null || items == null) return;
            InvokeWizard(wizard, "DoNextStep", items);
        }

        internal static void DoPreviousStep(object? wizard, object? items)
        {
            if (wizard == null || items == null) return;
            InvokeWizard(wizard, "DoPreviousStep", items);
        }

        internal static void CancelImport(object? wizard)
        {
            if (wizard == null) return;
            InvokeWizard(wizard, "CancelImport");
        }

        internal static void InvokeWizard(object wizard, string methodName, params object?[] args)
        {
            try
            {
                Reflect.For(wizard).Method(methodName, args).TryInvoke(out _);
            }
            catch (Exception exception)
            {
                if (exception is UnityEngine.ExitGUIException) throw;
                Utils.LogError(nameof(PackageImportBridge),
                    $"Package import wizard method '{methodName}' failed: {exception.Message}\n{exception.StackTrace}");
            }
        }

        internal static string GetItemString(object? item, string fieldName) =>
            GetFieldValue(item, fieldName) as string ?? string.Empty;

        internal static bool GetItemBool(object? item, string fieldName) =>
            GetFieldValue(item, fieldName) is bool value && value;

        internal static int GetItemInt(object? item, string fieldName) =>
            GetFieldValue(item, fieldName) is int value ? value : 0;

        internal static void SetItemEnabledStatus(object? item, int value)
        {
            if (item == null) return;
            try
            {
                Reflect.For(item).Field("enabledStatus").Set(value);
            }
            catch (Exception)
            {
                // Leave the item untouched if the field layout changes.
            }
        }

        internal static bool HasInvalidCharInFilePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            if (ImportWindowType != null)
            {
                try
                {
                    if (Reflect.For(ImportWindowType).Method("HasInvalidCharInFilePath", path)
                            .TryInvoke<bool>(out var invalid))
                        return invalid;
                }
                catch (Exception)
                {
                    // Fall back to a local check.
                }
            }

            return path.IndexOfAny(System.IO.Path.GetInvalidPathChars()) >= 0;
        }

        private static object? GetFieldValue(object? target, string fieldName)
        {
            if (target == null) return null;
            try
            {
                return Reflect.For(target).Field(fieldName).TryGet<object>(out var value) ? value : null;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
#endif
