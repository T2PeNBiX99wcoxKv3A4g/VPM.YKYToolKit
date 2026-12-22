#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using io.github.ykysnk.utils;
using UnityEngine;
using VRC.SDKBase.Editor.Api;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Caches the VRChat avatar style list fetched through the VRChat SDK API so the Inspector can show style
    ///     dropdowns without requesting the list on every repaint.
    /// </summary>
    internal static class AvatarUploadStyleCatalog
    {
        private static readonly List<VRCAvatarStyle> StylesList = new();
        private static readonly Dictionary<string, string> NameById = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> IdByName = new(StringComparer.OrdinalIgnoreCase);
        private static bool _warnedFailure;

        internal static bool Loaded { get; private set; }
        internal static bool Loading { get; private set; }

        internal static event Action? Changed;

        internal static IReadOnlyList<VRCAvatarStyle> Styles => StylesList;

        internal static void RequestRefresh()
        {
            if (Loading) return;
            Loading = true;
            NotifyChanged();
            RefreshAsync().Forget();
        }

        internal static string? GetStyleName(string? id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            var key = id!.Trim();
            return NameById.TryGetValue(key, out var name) ? name : null;
        }

        internal static string? GetStyleId(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            var key = name!.Trim();
            return IdByName.TryGetValue(key, out var id) ? id : null;
        }

        private static async UniTask RefreshAsync()
        {
            List<VRCAvatarStyle>? fetched = null;
            Exception? failure = null;
            try
            {
                fetched = await VRCApi.GetAvatarStyles();
            }
            catch (Exception exception)
            {
                failure = exception;
            }

            // The SDK task may complete on a worker thread; all catalog state and listeners are main-thread only.
            await UniTask.SwitchToMainThread();
            StylesList.Clear();
            NameById.Clear();
            IdByName.Clear();
            if (failure != null)
            {
                if (!_warnedFailure)
                {
                    _warnedFailure = true;
                    Utils.LogWarning(nameof(AvatarUploadStyleCatalog),
                        $"Failed to fetch the VRChat avatar style list: {failure.Message}");
                }
            }
            else
            {
                if (fetched != null)
                {
                    foreach (var style in fetched)
                    {
                        var id = style.ID ?? string.Empty;
                        if (id.Length == 0) continue;
                        StylesList.Add(style);
                        var displayName = string.IsNullOrWhiteSpace(style.StyleName) ? id : style.StyleName;
                        if (!NameById.ContainsKey(id)) NameById[id] = displayName;
                        if (!IdByName.ContainsKey(displayName)) IdByName[displayName] = id;
                        if (!string.IsNullOrWhiteSpace(style.StyleName) && !IdByName.ContainsKey(style.StyleName))
                            IdByName[style.StyleName] = id;
                    }
                }

                _warnedFailure = false;
            }

            Loaded = true;
            Loading = false;
            NotifyChanged();
        }

        private static void NotifyChanged()
        {
            try
            {
                Changed?.Invoke();
            }
            catch (Exception exception)
            {
                Utils.LogWarning(nameof(AvatarUploadStyleCatalog), $"A style catalog listener failed: {exception.Message}");
            }
        }
    }
}
#endif
