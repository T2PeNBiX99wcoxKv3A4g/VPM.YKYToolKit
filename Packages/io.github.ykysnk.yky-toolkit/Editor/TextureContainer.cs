using System;
using System.Collections.Generic;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>How one layer is combined with the layers below it in a <see cref="TextureContainer" />.</summary>
    public enum TextureContainerBlendMode
    {
        Normal,
        Multiply,
        Add,
        Screen,
        Overlay
    }

    /// <summary>One source texture in a <see cref="TextureContainer" />, with the settings used when baking it.</summary>
    [Serializable]
    public sealed class TextureContainerLayer
    {
        public Texture2D? texture;
        public bool enabled = true;
        public TextureContainerBlendMode blendMode = TextureContainerBlendMode.Normal;
        [Range(0f, 1f)] public float opacity = 1f;
    }

    /// <summary>
    ///     A project asset that keeps its source layers and bakes them into one texture. The layers stay in this asset
    ///     after baking, and the baked PNG keeps its path and GUID so existing material references update in place.
    /// </summary>
    [CreateAssetMenu(fileName = "New Texture Container", menuName = "YKYToolkit/Texture Container")]
    public sealed class TextureContainer : ScriptableObject
    {
        public List<TextureContainerLayer> layers = new();

        /// <summary>Project-relative path of the baked PNG; empty means <c>&lt;asset name&gt;_Baked.png</c> next to this asset.</summary>
        public string outputPath = "";
    }
}
