using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     Serialized marker stored as <c>FolderIcon.asset</c> inside a folder that has a custom icon. The
    ///     <see cref="icon" /> reference is saved by Unity as the texture's asset GUID, so the assignment travels with
    ///     the project as long as the YKY Toolkit editor package is installed.
    /// </summary>
    [Icon("Packages/io.github.ykysnk.yky-toolkit/Editor/Icons/folder-icon.png")]
    public sealed class FolderIconData : ScriptableObject
    {
        public Texture2D? icon;
    }
}
