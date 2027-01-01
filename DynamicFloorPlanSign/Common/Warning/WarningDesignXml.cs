using System.Collections.Generic;
using System.Xml.Serialization;

namespace DynamicFloorPlanSign.Common.Warning
{
    /// <summary>
    /// A warning sign's design, as stored on the block, sent to the server and shipped as the vanilla templates (the
    /// recipes of Tools/make_sign_recipes.py). Layers draw in order over the face; positions are pixels of the vanilla
    /// face (the design's Width x Height), so the vanilla templates fit their blocks exactly. Public for
    /// XmlSerializer.
    /// </summary>
    [XmlRoot("SignRecipe")]
    public class WarningDesignXml
    {
        [XmlAttribute("name")] public string Name;
        [XmlAttribute("width")] public int Width;
        [XmlAttribute("height")] public int Height;
        /// <summary>
        /// Degrees counter-clockwise the upright design lies turned on the sign's plate (0, 90, 180 or 270), on top of
        /// the face's own <see cref="WarningSignInfo.Turn"/>: for a sign mounted sideways or upside down. The plate
        /// stays as it is; Width and Height are the upright design's.
        /// </summary>
        [XmlAttribute("turn")] public int Turn;
        /// <summary>The vanilla sign a template recreates (tools only).</summary>
        [XmlAttribute("source")] public string Source;

        [XmlElement("Image", typeof(WarningImageLayerXml))]
        [XmlElement("Mask", typeof(WarningMaskLayerXml))]
        [XmlElement("Rect", typeof(WarningRectLayerXml))]
        [XmlElement("Text", typeof(WarningTextLayerXml))]
        public List<WarningLayerXml> Layers = new List<WarningLayerXml>();

        public bool ShouldSerializeName()
        {
            return !string.IsNullOrEmpty(Name);
        }

        public bool ShouldSerializeWidth()
        {
            return Width > 0;
        }

        public bool ShouldSerializeHeight()
        {
            return Height > 0;
        }

        public bool ShouldSerializeTurn()
        {
            return Turn != 0;
        }

        public bool ShouldSerializeSource()
        {
            return !string.IsNullOrEmpty(Source);
        }
    }

    /// <summary>
    /// A layer's box before rotation: (X, Y) its top-left, Width x Height its size; Rotation turns it about the box's
    /// center, degrees counter-clockwise as seen.
    /// </summary>
    public abstract class WarningLayerXml
    {
        [XmlAttribute("x")] public int X;
        [XmlAttribute("y")] public int Y;
        [XmlAttribute("width")] public int Width;
        [XmlAttribute("height")] public int Height;
        [XmlAttribute("rotation")] public int Rotation;
        /// <summary>Layers sharing a group above zero are selected and moved as one (a marker and its brackets).</summary>
        [XmlAttribute("group")] public int Group;
        /// <summary>Sprites: mirrored left to right (before the rotation).</summary>
        [XmlAttribute("flip")] public bool FlipX;

        public bool ShouldSerializeFlipX()
        {
            return FlipX;
        }

        public bool ShouldSerializeRotation()
        {
            return Rotation != 0;
        }

        public bool ShouldSerializeGroup()
        {
            return Group != 0;
        }

        public abstract WarningLayerXml Clone();
    }

    /// <summary>A color sprite (a base), drawn in its own colors. Width/Height 0: the sprite's own size.</summary>
    public class WarningImageLayerXml : WarningLayerXml
    {
        [XmlAttribute("sprite")] public string Sprite;
        /// <summary>A base's main color (#RRGGBB) in place of its own; its black and white stay. None: its own.</summary>
        [XmlAttribute("color")] public string Color;

        public bool ShouldSerializeWidth()
        {
            return Width > 0;
        }

        public bool ShouldSerializeHeight()
        {
            return Height > 0;
        }

        public override WarningLayerXml Clone()
        {
            return (WarningLayerXml)MemberwiseClone();
        }
    }

    /// <summary>A mask sprite (an icon, a band) in a color. Width/Height 0: the sprite's own size.</summary>
    public class WarningMaskLayerXml : WarningLayerXml
    {
        [XmlAttribute("sprite")] public string Sprite;
        [XmlAttribute("color")] public string Color;

        public bool ShouldSerializeWidth()
        {
            return Width > 0;
        }

        public bool ShouldSerializeHeight()
        {
            return Height > 0;
        }

        public override WarningLayerXml Clone()
        {
            return (WarningLayerXml)MemberwiseClone();
        }
    }

    /// <summary>A solid box; Radius rounds its corners (half its thickness: round caps).</summary>
    public class WarningRectLayerXml : WarningLayerXml
    {
        [XmlAttribute("color")] public string Color;
        [XmlAttribute("radius")] public float Radius;

        public bool ShouldSerializeRadius()
        {
            return Radius > 0;
        }

        public override WarningLayerXml Clone()
        {
            return (WarningLayerXml)MemberwiseClone();
        }
    }

    public enum WarningTextAlign
    {
        Center,
        Left,
        Right
    }

    /// <summary>
    /// A line of text. In an atlas font (SignAtlas.xml): its ink scaled to the box's height, spaced by Tracking (extra
    /// space after each character, in line heights), squeezed along the line by Scale and aligned in the box. In a
    /// sign font ("Default" or a registered font's name, <see cref="Fonts.SignFonts"/>): the classic floor plan
    /// label's line, drawn at the box's height, Tracking the gap between letters (in box heights), shrunk to the box's
    /// width when longer and aligned in it; [font="name"] spans switch fonts within the line, and no Color keeps the
    /// fonts' own ink (the vanilla letters' colors).
    /// </summary>
    public class WarningTextLayerXml : WarningLayerXml
    {
        [XmlAttribute("font")] public string Font;
        [XmlAttribute("color")] public string Color;
        [XmlAttribute("tracking")] public float Tracking;
        [XmlAttribute("scale")] public float Scale = 1f;
        [XmlAttribute("align")] public WarningTextAlign Align;
        [XmlText] public string Text;

        public bool ShouldSerializeScale()
        {
            return Scale != 1f;
        }

        public bool ShouldSerializeAlign()
        {
            return Align != WarningTextAlign.Center;
        }

        public bool ShouldSerializeColor()
        {
            return !string.IsNullOrEmpty(Color);
        }

        public bool ShouldSerializeTracking()
        {
            return Tracking != 0f;
        }

        public override WarningLayerXml Clone()
        {
            return (WarningLayerXml)MemberwiseClone();
        }
    }
}
