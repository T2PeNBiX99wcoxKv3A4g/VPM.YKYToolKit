using System;
using System.Diagnostics.CodeAnalysis;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     One user-configured component icon replacement: a component type full name and the GUID of the Texture2D
    ///     shown for it. The icon is stored by GUID instead of an object reference so EditorPrefs stays plain text and
    ///     moving the texture keeps the mapping working.
    /// </summary>
    [Serializable]
    [SuppressMessage("ReSharper", "NonReadonlyMemberInGetHashCode")]
    public class ComponentIconOverride : IEquatable<ComponentIconOverride>
    {
        public string componentType;
        public string iconGuid;

        public ComponentIconOverride(string componentType, string iconGuid)
        {
            this.componentType = componentType;
            this.iconGuid = iconGuid;
        }

        public bool Equals(ComponentIconOverride? other)
        {
            if (other is null)
                return false;
            return componentType == other.componentType && iconGuid == other.iconGuid;
        }

        public override bool Equals(object? obj) => Equals(obj as ComponentIconOverride);
        public override int GetHashCode() => (componentType, iconGuid).GetHashCode();

        public override string ToString() =>
            $"{nameof(ComponentIconOverride)}(componentType: {componentType}, iconGuid: {iconGuid})";
    }
}
