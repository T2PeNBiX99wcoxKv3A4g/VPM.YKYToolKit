#if UNITY_EDITOR
using System;
using System.Collections;
using System.Reflection;
using io.github.ykysnk.utils;
using io.github.ykysnk.utils.NonUdon;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Reflection access to Unity's internal package import wizard types and data. The importer window is not public
    ///     API and its item type is internal, so the window reads the wizard state and item fields without compiling
    ///     against them.
    /// </summary>
    internal static class PackageImportBridge
    {
        private const BindingFlags StaticAny =
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy;

        private const BindingFlags InstanceAny = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        internal static readonly Type? WizardType = ReflectionUtils.FindType("UnityEditor.PackageImportWizard");
        internal static readonly Type? ItemType = ReflectionUtils.FindType("UnityEditor.ImportPackageItem");
        internal static readonly Type? ImportWindowType = ReflectionUtils.FindType("UnityEditor.PackageImport");

        private static readonly PropertyInfo? WizardInstanceProperty =
            WizardType?.GetProperty("instance", StaticAny);

        internal static bool IsSupported => WizardType != null && ItemType != null && ImportWindowType != null;

        internal static object? WizardInstance
        {
            get
            {
                try { return WizardInstanceProperty?.GetValue(null); }
                catch (Exception) { return null; }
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

        internal static void ClearWizardData(object? wizard)
        {
            if (wizard == null) return;
            try { WizardType?.GetMethod("ClearImportData", InstanceAny)?.Invoke(wizard, null); }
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
                var method = WizardType?.GetMethod(methodName, InstanceAny);
                method?.Invoke(wizard, args);
            }
            catch (TargetInvocationException exception)
            {
                var inner = exception.InnerException ?? exception;
                if (inner is UnityEngine.ExitGUIException) throw inner;
                Utils.LogError(nameof(PackageImportBridge),
                    $"Package import wizard method '{methodName}' failed: {inner.Message}\n{inner.StackTrace}");
            }
            catch (Exception exception)
            {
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
                ItemType?.GetField("enabledStatus", InstanceAny)?.SetValue(item, value);
            }
            catch (Exception)
            {
                // Leave the item untouched if the field layout changes.
            }
        }

        internal static bool HasInvalidCharInFilePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            try
            {
                var method = ImportWindowType?.GetMethod("HasInvalidCharInFilePath", StaticAny, null,
                    new[] { typeof(string) }, null);
                if (method?.Invoke(null, new object[] { path }) is bool invalid) return invalid;
            }
            catch (Exception)
            {
                // Fall back to a local check.
            }

            return path.IndexOfAny(System.IO.Path.GetInvalidPathChars()) >= 0;
        }

        private static object? GetFieldValue(object? target, string fieldName)
        {
            if (target == null) return null;
            try
            {
                var field = target.GetType().GetField(fieldName, InstanceAny)
                            ?? WizardType?.GetField(fieldName, InstanceAny);
                return field?.GetValue(target);
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
#endif
