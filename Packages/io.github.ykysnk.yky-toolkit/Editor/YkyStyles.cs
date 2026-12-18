using System;
using System.Linq;
using UnityEngine.UIElements;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Applies the toolkit's shared inspector styles to UI Toolkit trees. Unity only puts the message type on the
    ///     help box icon, so the box itself is tagged here to let the stylesheet colour it.
    /// </summary>
    internal static class YkyStyles
    {
        private const string HelpBoxIconPrefix = "unity-help-box__icon--";

        internal static void ApplyInspector(VisualElement root)
        {
            if (root == null) return;
            root.AddToClassList("yky-inspector");
            StyleHelpBoxes(root);
        }

        internal static void StyleHelpBoxes(VisualElement root)
        {
            if (root == null) return;
            foreach (var box in root.Query<HelpBox>().ToList())
            {
                box.AddToClassList("yky-help-box");
                var icon = box.Q(className: "unity-help-box__icon");
                if (icon == null) continue;

                foreach (var iconClass in icon.GetClasses())
                {
                    if (!iconClass.StartsWith(HelpBoxIconPrefix, StringComparison.Ordinal)) continue;
                    box.AddToClassList($"yky-help-box--{iconClass.Substring(HelpBoxIconPrefix.Length)}");
                    break;
                }
            }
        }
    }
}
