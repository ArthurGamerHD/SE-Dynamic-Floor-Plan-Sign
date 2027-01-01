using System;
using System.IO;
using System.Xml.Serialization;
using Adk.Image.Dds;
using DynamicFloorPlanSign.Common.Fonts;
using Sandbox.ModAPI;
using VRage.Game;

namespace DynamicFloorPlanSign.Common.Warning
{
    /// <summary>A sprite of another mod, for the sign editor's icon list.</summary>
    public class DynamicSpriteXml
    {
        /// <summary>
        /// The name designs keep, unique among all mods ("MyMod/Moose crossing"). The editor shows what follows the
        /// last slash.
        /// </summary>
        [XmlAttribute("name")] public string Name;
        /// <summary>The picture in the mod, a DDS or PNG with a transparent background.</summary>
        [XmlAttribute("texture")] public string Texture;
        /// <summary>"Mask" (the default): the picture's shape, in a color the player picks. "Color": the picture as it is.</summary>
        [XmlAttribute("kind")] public string Kind;
        /// <summary>The sprite's rectangle in the picture, "left top right bottom" in 0..1; the whole picture by default.</summary>
        [XmlAttribute("uv")] public string Uv;
        /// <summary>The heading the editor's icon dialog lists it under; the mod's name by default.</summary>
        [XmlAttribute("group")] public string Group;
    }

    /// <summary>
    /// A picture that sprites of another mod are cut from. The textures generated from it have a margin of copied edge
    /// texels around it, so a shape that touches the picture's edge is not cut or wrapped there; sprites are placed in
    /// the generated size (<see cref="Width"/> x <see cref="Height"/>).
    /// </summary>
    internal sealed class SignSpriteTexture : SignPage
    {
        public const int MARGIN = 8;
        const int MAX_SIDE = 2048;
        // DDS with its DX10 header; a PNG's size lies in its first 24 bytes.
        const int HEADER_BYTES = 148;

        public readonly MyObjectBuilder_Checkpoint.ModItem Mod;
        public readonly string Path;
        public readonly int PictureWidth, PictureHeight;

        SignSpriteTexture(MyObjectBuilder_Checkpoint.ModItem mod, string path, int width, int height)
        {
            Mod = mod;
            Path = path;
            PictureWidth = width;
            PictureHeight = height;
        }

        public int Width
        {
            get { return Padded(PictureWidth); }
        }

        public int Height
        {
            get { return Padded(PictureHeight); }
        }

        public bool IsPng
        {
            get { return HasExtension(Path, ".png"); }
        }

        public override string Key
        {
            get { return MakeKey(Mod, Path); }
        }

        public override string Description
        {
            get { return "sprite texture " + Path + " of mod " + Mod.Name; }
        }

        public static string MakeKey(MyObjectBuilder_Checkpoint.ModItem mod, string path)
        {
            return "sprite|" + mod.Name + "|" + path.ToUpperInvariant();
        }

        // Block compression needs sides in fours, also after the game has skipped up to two mips (low texture quality);
        // Direct3D on Windows refuses other sizes.
        internal static int Padded(int side)
        {
            return (side + 2 * MARGIN + 15) / 16 * 16;
        }

        /// <summary>Reads the picture's size only: the server has no use for the rest.</summary>
        public static SignSpriteTexture Read(MyObjectBuilder_Checkpoint.ModItem mod, string path, out string problem)
        {
            if (!HasExtension(path, ".dds") && !HasExtension(path, ".png"))
            {
                problem = "the texture must be a .dds or .png file";
                return null;
            }
            if (!MyAPIGateway.Utilities.FileExistsInModLocation(path, mod))
            {
                problem = "the mod has no file " + path;
                return null;
            }
            byte[] header;
            using (BinaryReader reader = MyAPIGateway.Utilities.ReadBinaryFileInModLocation(path, mod))
                header = reader.ReadBytes(HEADER_BYTES);
            int width, height;
            if (HasExtension(path, ".png"))
            {
                if (header.Length < 24 || header[0] != 0x89 || header[1] != 'P' || header[2] != 'N' || header[3] != 'G')
                {
                    problem = path + " is not a PNG picture";
                    return null;
                }
                width = BigEndian(header, 16);
                height = BigEndian(header, 20);
            }
            else
            {
                DdsDecoder.DdsInfo info;
                if (!DdsDecoder.TryReadInfo(header, out info, out problem))
                {
                    problem = path + " cannot be read: " + problem;
                    return null;
                }
                width = info.Width;
                height = info.Height;
            }
            if (width < 1 || height < 1 || width > MAX_SIDE || height > MAX_SIDE)
            {
                problem = path + " is " + width + "x" + height + ", the largest size is " + MAX_SIDE + "x" + MAX_SIDE;
                return null;
            }
            problem = null;
            return new SignSpriteTexture(mod, path, width, height);
        }

        static int BigEndian(byte[] data, int offset)
        {
            return data[offset] << 24 | data[offset + 1] << 16 | data[offset + 2] << 8 | data[offset + 3];
        }

        static bool HasExtension(string path, string extension)
        {
            return path.EndsWith(extension, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Makes sprites of the entries in other mods' files.</summary>
    internal static class ModSprites
    {
        // A sprite named like these would be treated as a sign's own plate.
        static readonly string[] ReservedFolders = { "Bases/", "FloorPlan/" };

        /// <summary>The sprite of an entry, added to the ones designs can use; false when the entry has a problem.</summary>
        public static bool Add(DynamicSpriteXml entry, MyObjectBuilder_Checkpoint.ModItem mod, out string problem)
        {
            problem = null;
            string name = entry.Name == null ? string.Empty : entry.Name.Trim();
            string kind = entry.Kind == null ? string.Empty : entry.Kind.Trim();
            bool color = string.Equals(kind, "Color", StringComparison.OrdinalIgnoreCase);
            float x0 = 0f, y0 = 0f, x1 = 1f, y1 = 1f;
            SignSprite taken;
            if (name.Length == 0)
                problem = "no name";
            else if (name.EndsWith("/", StringComparison.Ordinal))
                problem = "the name ends with a slash";
            else if (Array.Exists(ReservedFolders, f => name.StartsWith(f, StringComparison.OrdinalIgnoreCase)))
                problem = "the name must not start with " + string.Join(" or ", ReservedFolders);
            else if (SignAtlasMap.TryGetSprite(name, out taken))
                problem = "another sprite already has this name";
            else if (string.IsNullOrWhiteSpace(entry.Texture))
                problem = "no texture";
            else if (kind.Length > 0 && !color && !string.Equals(kind, "Mask", StringComparison.OrdinalIgnoreCase))
                problem = "kind must be Mask or Color";
            else if (!string.IsNullOrWhiteSpace(entry.Uv) &&
                     (!ThirdPartySigns.TryReadUv(entry.Uv, out x0, out y0, out x1, out y1) || x0 < 0f || y0 < 0f || x1 > 1f || y1 > 1f))
                problem = "uv must be \"left top right bottom\" in 0 to 1, left < right and top < bottom";
            if (problem != null)
                return false;

            string path = SignFonts.NormalizeContentPath(entry.Texture.Trim()).Replace('\\', '/');
            SignSpriteTexture texture;
            if (!SignAtlasMap.TryGetTexture(SignSpriteTexture.MakeKey(mod, path), out texture))
            {
                texture = SignSpriteTexture.Read(mod, path, out problem);
                if (texture == null)
                    return false;
            }
            int left = (int)Math.Round(x0 * texture.PictureWidth), right = (int)Math.Round(x1 * texture.PictureWidth);
            int top = (int)Math.Round(y0 * texture.PictureHeight), bottom = (int)Math.Round(y1 * texture.PictureHeight);
            SignAtlasMap.AddModSprite(new SignSprite
            {
                Name = name,
                Kind = color ? SignSpriteKind.Color : SignSpriteKind.Mask,
                X = SignSpriteTexture.MARGIN + left,
                Y = SignSpriteTexture.MARGIN + top,
                Width = Math.Max(1, right - left),
                Height = Math.Max(1, bottom - top),
                Texture = texture,
                Group = string.IsNullOrWhiteSpace(entry.Group) ? null : entry.Group.Trim()
            });
            return true;
        }
    }
}
