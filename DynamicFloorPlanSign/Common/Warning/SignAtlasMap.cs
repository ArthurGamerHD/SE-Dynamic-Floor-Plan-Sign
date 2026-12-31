using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Serialization;
using Sandbox.ModAPI;
using VRage.Game;

namespace DynamicFloorPlanSign.Common.Warning
{
    /// <summary>Data/SignAtlas/SignAtlas.xml as written by Tools/pack_sign_atlas.py. Public for XmlSerializer.</summary>
    [XmlRoot("SignAtlas")]
    public class SignAtlasXml
    {
        [XmlAttribute("texture")] public string Texture;
        [XmlAttribute("width")] public int Width;
        [XmlAttribute("height")] public int Height;
        [XmlAttribute("padding")] public int Padding;
        [XmlElement("Sprite")] public List<SignAtlasSpriteXml> Sprites = new List<SignAtlasSpriteXml>();
        [XmlElement("Font")] public List<SignAtlasFontXml> Fonts = new List<SignAtlasFontXml>();
    }

    public class SignAtlasSpriteXml
    {
        [XmlAttribute("name")] public string Name;
        [XmlAttribute("kind")] public string Kind;
        [XmlAttribute("x")] public int X;
        [XmlAttribute("y")] public int Y;
        [XmlAttribute("width")] public int Width;
        [XmlAttribute("height")] public int Height;
        /// <summary>The drawn cells (pack_sign_atlas.py cover()): 16 rows of 4 hex digits; absent when all are drawn.</summary>
        [XmlAttribute("cover")] public string Cover;
    }

    public class SignAtlasFontXml
    {
        [XmlAttribute("name")] public string Name;
        [XmlAttribute("face")] public string Face;
        [XmlAttribute("lineHeight")] public int LineHeight;
        [XmlElement("Glyph")] public List<SignAtlasGlyphXml> Glyphs = new List<SignAtlasGlyphXml>();
    }

    public class SignAtlasGlyphXml
    {
        [XmlAttribute("ch")] public string Character;
        [XmlAttribute("x")] public int X;
        [XmlAttribute("y")] public int Y;
        [XmlAttribute("width")] public int Width;
        [XmlAttribute("advance")] public int Advance;
        [XmlAttribute("lsb")] public int Lsb;
        [XmlAttribute("inkTop")] public int InkTop;
        [XmlAttribute("inkBottom")] public int InkBottom;
    }

    internal enum SignSpriteKind
    {
        /// <summary>Drawn with its own colors.</summary>
        Color,
        /// <summary>White with coverage in alpha: drawn in a color.</summary>
        Mask
    }

    internal sealed class SignSprite
    {
        public string Name;
        public SignSpriteKind Kind;
        public int X, Y, Width, Height;

        /// <summary>The texture of another mod it lies in; null in the sign atlas.</summary>
        public SignSpriteTexture Texture;

        /// <summary>The icon dialog's heading its mod chose; null for the mod's name.</summary>
        public string Group;

        public int TextureWidth
        {
            get { return Texture != null ? Texture.Width : SignAtlasMap.Width; }
        }

        public int TextureHeight
        {
            get { return Texture != null ? Texture.Height : SignAtlasMap.Height; }
        }

        /// <summary>The sprite cut in COVER_CELLS x COVER_CELLS cells.</summary>
        public const int COVER_CELLS = 16;

        /// <summary>Per row of cells, a bit per drawn cell (bit 0 the left one); null when every cell is drawn.</summary>
        public ushort[] Cover;

        public bool IsCellDrawn(int column, int row)
        {
            return Cover == null || (Cover[row] & (1 << column)) != 0;
        }

        internal static ushort[] ParseCover(string text)
        {
            if (string.IsNullOrEmpty(text) || text.Length != COVER_CELLS * 4)
                return null;
            var rows = new ushort[COVER_CELLS];
            for (int r = 0; r < COVER_CELLS; r++)
            {
                ushort bits;
                if (!ushort.TryParse(text.Substring(r * 4, 4), System.Globalization.NumberStyles.HexNumber,
                        System.Globalization.CultureInfo.InvariantCulture, out bits))
                    return null;
                rows[r] = bits;
            }
            return rows;
        }
    }

    internal sealed class SignAtlasGlyph
    {
        public char Character;
        /// <summary>The cell in the atlas (line height tall); Width 0 for a blank.</summary>
        public int X, Y, Width;
        public int Advance, Lsb, InkTop, InkBottom;
    }

    internal sealed class SignAtlasFont
    {
        public string Name;
        public int LineHeight;
        public readonly Dictionary<char, SignAtlasGlyph> Glyphs = new Dictionary<char, SignAtlasGlyph>();
    }

    /// <summary>
    /// The sign atlas the mod ships (Textures/SignAtlas/SignAtlas_cm.dds, _alphamask.dds) and its map: every sprite
    /// and font glyph by name, and the sprites other mods add to them. Loaded on every machine: the server validates
    /// designs against it.
    /// </summary>
    internal static class SignAtlasMap
    {
        public const string MAP_PATH = "Data/SignAtlas/SignAtlas.xml";
        public const string TEMPLATE_FOLDER = "Data/SignAtlas/Templates/";
        public const string COLOR_TEXTURE = @"Textures\SignAtlas\SignAtlas_cm.dds";
        public const string ALPHAMASK_TEXTURE = @"Textures\SignAtlas\SignAtlas_alphamask.dds";
        public const string SOLID_SPRITE = "Shapes/Solid";
        public const string DISC_SPRITE = "Shapes/Disc";

        static readonly Dictionary<string, SignSprite> Sprites = new Dictionary<string, SignSprite>(StringComparer.Ordinal);
        static readonly Dictionary<string, SignAtlasFont> Fonts = new Dictionary<string, SignAtlasFont>(StringComparer.Ordinal);
        static readonly Dictionary<string, SignSpriteTexture> Textures = new Dictionary<string, SignSpriteTexture>(StringComparer.Ordinal);
        static MyObjectBuilder_Checkpoint.ModItem _mod;

        public static bool IsLoaded { get; private set; }

        /// <summary>The mod the atlas ships in (to read its textures).</summary>
        public static MyObjectBuilder_Checkpoint.ModItem Mod
        {
            get { return _mod; }
        }
        public static int Width { get; private set; }
        public static int Height { get; private set; }

        public static void Load(MyObjectBuilder_Checkpoint.ModItem mod)
        {
            _mod = mod;
            Sprites.Clear();
            Fonts.Clear();
            Textures.Clear();
            IsLoaded = false;
            string xml;
            using (TextReader reader = MyAPIGateway.Utilities.ReadFileInModLocation(MAP_PATH, mod))
                xml = reader.ReadToEnd();
            Read(MyAPIGateway.Utilities.SerializeFromXML<SignAtlasXml>(xml.TrimStart('﻿')));
        }

        internal static void Read(SignAtlasXml data)
        {
            Width = data.Width;
            Height = data.Height;
            foreach (SignAtlasSpriteXml s in data.Sprites)
            {
                if (string.IsNullOrEmpty(s.Name))
                    continue;
                Sprites[s.Name] = new SignSprite
                {
                    Name = s.Name,
                    Kind = string.Equals(s.Kind, "Mask", StringComparison.Ordinal) ? SignSpriteKind.Mask : SignSpriteKind.Color,
                    X = s.X, Y = s.Y, Width = s.Width, Height = s.Height,
                    Cover = SignSprite.ParseCover(s.Cover)
                };
            }
            foreach (SignAtlasFontXml f in data.Fonts)
            {
                var font = new SignAtlasFont { Name = f.Name, LineHeight = f.LineHeight };
                foreach (SignAtlasGlyphXml g in f.Glyphs)
                {
                    if (string.IsNullOrEmpty(g.Character))
                        continue;
                    font.Glyphs[g.Character[0]] = new SignAtlasGlyph
                    {
                        Character = g.Character[0], X = g.X, Y = g.Y, Width = g.Width, Advance = g.Advance, Lsb = g.Lsb,
                        InkTop = g.InkTop, InkBottom = g.InkBottom
                    };
                }
                Fonts[f.Name] = font;
            }
            IsLoaded = Width > 0 && Height > 0;
        }

        public static void Unload()
        {
            Sprites.Clear();
            Fonts.Clear();
            Textures.Clear();
            IsLoaded = false;
        }

        /// <summary>The sprite whose atlas rectangle holds the pixel (x, y), or null.</summary>
        public static SignSprite SpriteAt(float x, float y)
        {
            foreach (SignSprite sprite in Sprites.Values)
                if (sprite.Texture == null && x >= sprite.X && x <= sprite.X + sprite.Width && y >= sprite.Y && y <= sprite.Y + sprite.Height)
                    return sprite;
            return null;
        }

        public static bool TryGetSprite(string name, out SignSprite sprite)
        {
            sprite = null;
            return name != null && Sprites.TryGetValue(name, out sprite);
        }

        public static bool TryGetFont(string name, out SignAtlasFont font)
        {
            font = null;
            return name != null && Fonts.TryGetValue(name, out font);
        }

        public static bool TryGetTexture(string key, out SignSpriteTexture texture)
        {
            return Textures.TryGetValue(key, out texture);
        }

        public static void AddModSprite(SignSprite sprite)
        {
            Sprites[sprite.Name] = sprite;
            Textures[sprite.Texture.Key] = sprite.Texture;
        }

        /// <summary>Whether a sprite draws the texture's colors, not only its shape.</summary>
        public static bool HasColorSprite(SignSpriteTexture texture)
        {
            foreach (SignSprite sprite in Sprites.Values)
            {
                if (sprite.Texture == texture && sprite.Kind == SignSpriteKind.Color)
                    return true;
            }
            return false;
        }

        /// <summary>The names of the sprites other mods add.</summary>
        public static List<string> ModSpriteNames()
        {
            var names = new List<string>();
            foreach (KeyValuePair<string, SignSprite> pair in Sprites)
            {
                if (pair.Value.Texture != null)
                    names.Add(pair.Key);
            }
            return names;
        }

        /// <summary>The atlas's sprite names, sorted: the editor's pickers.</summary>
        public static List<string> SpriteNames(SignSpriteKind kind, string folderPrefix)
        {
            var names = new List<string>();
            foreach (KeyValuePair<string, SignSprite> pair in Sprites)
            {
                if (pair.Value.Texture == null && pair.Value.Kind == kind && (folderPrefix == null || pair.Key.StartsWith(folderPrefix, StringComparison.Ordinal)))
                    names.Add(pair.Key);
            }
            names.Sort(StringComparer.Ordinal);
            return names;
        }

        public static List<string> FontNames()
        {
            var names = new List<string>(Fonts.Keys);
            names.Sort(StringComparer.Ordinal);
            return names;
        }

        /// <summary>A vanilla template's design XML, or null when it is missing.</summary>
        public static string ReadTemplate(string name)
        {
            if (string.IsNullOrEmpty(name) || name.IndexOfAny(new[] { '/', '\\', '.' }) >= 0)
                return null;
            string path = TEMPLATE_FOLDER + name + ".xml";
            if (!MyAPIGateway.Utilities.FileExistsInModLocation(path, _mod))
                return null;
            using (TextReader reader = MyAPIGateway.Utilities.ReadFileInModLocation(path, _mod))
                return reader.ReadToEnd().TrimStart('﻿');
        }
    }
}
