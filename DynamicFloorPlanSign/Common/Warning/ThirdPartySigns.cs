using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml.Serialization;
using Adk.Utils;
using DynamicFloorPlanSign.Common.Fonts;
using Sandbox.Definitions;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Utils;
using VRageMath;

namespace DynamicFloorPlanSign.Common.Warning
{
    /// <summary>
    /// What a mod ships as Data/DynamicSigns.xml: its sign blocks to be edited, and fonts and sprites for the editor of
    /// every sign. Public for XmlSerializer.
    /// </summary>
    [XmlRoot("DynamicSigns")]
    public class DynamicSignsXml
    {
        [XmlElement("Font")] public List<DynamicFontXml> Fonts = new List<DynamicFontXml>();
        [XmlElement("Sprite")] public List<DynamicSpriteXml> Sprites = new List<DynamicSpriteXml>();
        [XmlElement("Sign")] public List<DynamicSignXml> Signs = new List<DynamicSignXml>();
    }

    /// <summary>A bitmap font in the game's own format, for the text of every sign.</summary>
    public class DynamicFontXml
    {
        /// <summary>The font's XML in the mod, next to its bitmaps.</summary>
        [XmlAttribute("path")] public string Path;
        /// <summary>The Workshop id of the mod the font is in, when it is another one; it must be in the world.</summary>
        [XmlAttribute("mod")] public string Mod;
        /// <summary>Which font a character that several have comes from: the lowest one's.</summary>
        [XmlAttribute("priority")] public int Priority;
        /// <summary>Pixels to thicken the strokes by, 0 to 8: thin ones vanish at a distance.</summary>
        [XmlAttribute("maskDilation")] public int MaskDilation;
        /// <summary>The characters to take, hex code points and ranges ("3130-318F,AC00-D7A3"); all by default.</summary>
        [XmlAttribute("characters")] public string Characters;

        public bool ShouldSerializePriority()
        {
            return Priority != 0;
        }

        public bool ShouldSerializeMaskDilation()
        {
            return MaskDilation != 0;
        }
    }

    /// <summary>One sign block of another mod.</summary>
    public class DynamicSignXml
    {
        /// <summary>The block's SubtypeId.</summary>
        [XmlAttribute("subtype")] public string Subtype;
        /// <summary>The face's ColorMetal texture, by file name without folder or extension: it tells the face's part.</summary>
        [XmlAttribute("texture")] public string Texture;
        /// <summary>The design's size in design units, in the proportions of the face as it is seen.</summary>
        [XmlAttribute("width")] public int Width;
        [XmlAttribute("height")] public int Height;
        /// <summary>The face's rectangle in its texture, "left top right bottom" in 0..1; the whole texture by default.</summary>
        [XmlAttribute("uv")] public string Uv;
        /// <summary>Degrees counter-clockwise the upright face lies turned in its texture: 0, 90, 180 or 270.</summary>
        [XmlAttribute("turn")] public int Turn;
        /// <summary>Whether the file has a turn (XmlSerializer's own convention).</summary>
        [XmlIgnore] public bool TurnSpecified;
        /// <summary>
        /// The design the editor starts from; without one it starts empty, over the sign's own face. Without a width and
        /// height it has the sign's.
        /// </summary>
        [XmlElement("SignRecipe")] public WarningDesignXml Design;

        /// <summary>Sets a turn that is written to the file.</summary>
        public void SetTurn(int turn)
        {
            Turn = turn;
            TurnSpecified = true;
        }
    }

    /// <summary>
    /// What the world's other mods add: every mod's Data/DynamicSigns.xml, in load order (a later mod replaces an
    /// earlier one's block; the first sprite of a name stays). Every machine has the same mods, so each reads them for itself.
    /// </summary>
    internal static class ThirdPartySigns
    {
        const string FILE = "Data/DynamicSigns.xml";
        const int MAX_DESIGN_SIDE = 4096;

        /// <summary>What to tell a mod's author in chat once the world runs; nothing for published mods.</summary>
        public static readonly List<string> Notices = new List<string>();

        public static void Load(MyObjectBuilder_Checkpoint.ModItem self)
        {
            Notices.Clear();
            WarningSignCatalog.ClearThirdParty();
            List<MyObjectBuilder_Checkpoint.ModItem> mods = MyAPIGateway.Session == null ? null : MyAPIGateway.Session.Mods;
            if (mods == null)
                return;
            foreach (MyObjectBuilder_Checkpoint.ModItem mod in mods)
            {
                if (mod.Name == self.Name && mod.PublishedFileId == self.PublishedFileId)
                    continue;
                try
                {
                    LoadMod(mod);
                }
                catch (Exception e)
                {
                    LogHelper.Log(MyLogSeverity.Error, FILE + " of mod " + mod.Name + " ignored: " + e);
                }
            }
        }

        /// <summary>The mod's file as it is; null when it has none.</summary>
        public static DynamicSignsXml ReadFile(MyObjectBuilder_Checkpoint.ModItem mod)
        {
            if (!MyAPIGateway.Utilities.FileExistsInModLocation(FILE, mod))
                return null;
            string xml;
            using (TextReader reader = MyAPIGateway.Utilities.ReadFileInModLocation(FILE, mod))
                xml = reader.ReadToEnd().TrimStart('\uFEFF');
            return MyAPIGateway.Utilities.SerializeFromXML<DynamicSignsXml>(xml);
        }

        public static string Serialize(DynamicSignsXml file)
        {
            // Serialized to a string, it calls itself UTF-16; the file is written as UTF-8.
            return MyAPIGateway.Utilities.SerializeToXML(file).Replace("encoding=\"utf-16\"", "encoding=\"utf-8\"");
        }

        /// <summary>Why the loader would not take the sign; null when it would.</summary>
        public static string Problem(DynamicSignXml sign, MyObjectBuilder_Checkpoint.ModItem mod)
        {
            string problem;
            Read(sign, mod, out problem);
            return problem;
        }

        public static string FormatUv(float x0, float y0, float x1, float y1)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:0.####} {1:0.####} {2:0.####} {3:0.####}", x0, y0, x1, y1);
        }

        static void LoadMod(MyObjectBuilder_Checkpoint.ModItem mod)
        {
            DynamicSignsXml file = ReadFile(mod);
            if (file == null)
                return;
            // Before the signs: their designs may use them.
            int fonts = AddFonts(file, mod), sprites = AddSprites(file, mod);
            CompleteSigns(file, mod);
            int added = 0;
            foreach (DynamicSignXml sign in file.Signs)
            {
                string problem;
                WarningSignInfo info = Read(sign, mod, out problem);
                if (info == null)
                {
                    LogHelper.Log(MyLogSeverity.Error, FILE + " of mod " + mod.Name + ": sign \"" + sign.Subtype + "\" ignored: " + problem);
                    continue;
                }
                WarningSignCatalog.AddThirdParty(info);
                added++;
            }
            LogHelper.LogInfo(FILE + " of mod " + mod.Name + ": " + added + " signs, " + fonts + " fonts, " + sprites + " sprites");
        }

        static int AddFonts(DynamicSignsXml file, MyObjectBuilder_Checkpoint.ModItem mod)
        {
            int added = 0;
            foreach (DynamicFontXml font in file.Fonts)
            {
                string problem = null;
                MyObjectBuilder_Checkpoint.ModItem source = mod;
                // As a script would register it: the same font registered again replaces the first one.
                string path = font.Path == null ? string.Empty : font.Path.Trim().Replace('/', '\\');
                if (path.Length == 0)
                    problem = "no path";
                else if (!string.IsNullOrWhiteSpace(font.Mod) && !TryFindMod(font.Mod.Trim(), out source))
                    problem = "mod " + font.Mod.Trim() + " is not in this world";
                else if (!MyAPIGateway.Utilities.FileExistsInModLocation(path, source))
                    problem = "the mod has no file " + path;
                if (problem == null && SignFonts.AddFont(font.Priority, path, font.MaskDilation, font.Characters, source, out problem))
                    added++;
                else
                    Skipped("font", path, problem, mod);
            }
            return added;
        }

        static int AddSprites(DynamicSignsXml file, MyObjectBuilder_Checkpoint.ModItem mod)
        {
            int added = 0;
            foreach (DynamicSpriteXml sprite in file.Sprites)
            {
                string problem;
                try
                {
                    if (ModSprites.Add(sprite, mod, out problem))
                    {
                        added++;
                        continue;
                    }
                }
                catch (Exception e)
                {
                    problem = e.Message;
                }
                Skipped("sprite", sprite.Name, problem, mod);
            }
            return added;
        }

        static bool TryFindMod(string id, out MyObjectBuilder_Checkpoint.ModItem found)
        {
            foreach (MyObjectBuilder_Checkpoint.ModItem mod in MyAPIGateway.Session.Mods)
            {
                if (mod.PublishedFileId == 0 || mod.PublishedFileId.ToString() != id)
                    continue;
                found = mod;
                return true;
            }
            found = default(MyObjectBuilder_Checkpoint.ModItem);
            return false;
        }

        static void Skipped(string what, string name, string problem, MyObjectBuilder_Checkpoint.ModItem mod)
        {
            string message = "The " + what + " \"" + name + "\" in " + FILE + " of " + mod.Name + " was skipped: " + problem.TrimEnd('.') + ".";
            LogHelper.Log(MyLogSeverity.Error, message);
            if (IsAuthor(mod))
                Notices.Add(message);
        }

        // Players of a published mod can do nothing about its mistakes.
        static bool IsAuthor(MyObjectBuilder_Checkpoint.ModItem mod)
        {
            return mod.PublishedFileId == 0 && !MyAPIGateway.Utilities.IsDedicated;
        }

        public static bool IsComplete(DynamicSignXml sign)
        {
            return !string.IsNullOrWhiteSpace(sign.Texture) && sign.Width > 0 && sign.Height > 0;
        }

        // A help while a mod is made: signs lacking required fields work with values read from their models, and the
        // finished file is written for the author to copy.
        static void CompleteSigns(DynamicSignsXml file, MyObjectBuilder_Checkpoint.ModItem mod)
        {
            var completed = new List<string>();
            var failed = new List<string>();
            for (int i = 0; i < file.Signs.Count; i++)
            {
                DynamicSignXml sign = file.Signs[i];
                if (string.IsNullOrWhiteSpace(sign.Subtype) || IsComplete(sign) || WarningSignCatalog.IsBuiltIn(sign.Subtype.Trim()))
                    continue;
                string problem;
                DynamicSignXml full = null;
                try
                {
                    full = Complete(sign, mod, out problem);
                }
                catch (Exception e)
                {
                    problem = e.Message;
                    LogHelper.Log(MyLogSeverity.Error, FILE + " of mod " + mod.Name + ": " + sign.Subtype + " could not be read: " + e);
                }
                if (full == null)
                {
                    failed.Add(sign.Subtype.Trim() + " (" + problem + ")");
                    continue;
                }
                file.Signs[i] = full;
                completed.Add(full.Subtype);
            }
            if (completed.Count == 0 && failed.Count == 0)
                return;

            bool author = IsAuthor(mod);
            string warning = string.Empty;
            if (completed.Count > 0)
            {
                warning = Blocks(completed) + " missing required fields in " + FILE + " of " + mod.Name + ".";
                if (author)
                {
                    warning += " A report with the calculated values was written to your mod storage folder: " +
                               WriteToStorage("DynamicSignsReport_", file, mod);
                }
                LogHelper.Log(MyLogSeverity.Warning, warning);
                if (author)
                    Notices.Add(warning);
            }
            if (failed.Count > 0)
            {
                warning = Blocks(failed) + " missing required fields in " + FILE + " of " + mod.Name +
                          ", and the values could not be calculated.";
                LogHelper.Log(MyLogSeverity.Error, warning);
                if (author)
                    Notices.Add(warning);
            }
        }

        /// <summary>Writes a mod's file to the mod storage folder; returns where, from the game's user folder on.</summary>
        public static string WriteToStorage(string prefix, DynamicSignsXml file, MyObjectBuilder_Checkpoint.ModItem mod)
        {
            foreach (DynamicSignXml sign in file.Signs)
            {
                WarningDesignXml design = sign.Design;
                bool quarter = design != null && (design.Turn == 90 || design.Turn == 270);
                if (design == null || design.Width != (quarter ? sign.Height : sign.Width) ||
                    design.Height != (quarter ? sign.Width : sign.Height))
                    continue;
                design.Width = 0;
                design.Height = 0;
            }
            var name = new StringBuilder(prefix);
            foreach (char c in mod.Name)
                name.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_');
            name.Append(".xml");
            using (TextWriter writer = MyAPIGateway.Utilities.WriteFileInLocalStorage(name.ToString(), typeof(DynamicFloorPlanSignSession)))
                writer.Write(Serialize(file));
            // The full path is a Windows one even where the game runs on Linux.
            string path = Client.Rendering.RuntimeMwmBuilder.GetLocalStorageAbsolutePath(name.ToString()).Replace('\\', '/');
            int start = path.LastIndexOf("/Storage/", StringComparison.Ordinal);
            return start < 0 ? path : "SpaceEngineers" + path.Substring(start);
        }

        static string Blocks(List<string> names)
        {
            return (names.Count == 1 ? "Block " : "Blocks ") + string.Join(", ", names) + (names.Count == 1 ? " is" : " are");
        }

        static DynamicSignXml Complete(DynamicSignXml sign, MyObjectBuilder_Checkpoint.ModItem mod, out string problem)
        {
            string subtype = sign.Subtype.Trim();
            foreach (MyDefinitionBase any in MyDefinitionManager.Static.GetAllDefinitions())
            {
                var block = any as MyCubeBlockDefinition;
                if (block == null || block.Id.SubtypeName != subtype)
                    continue;
                // A sign faces away from what it is mounted on.
                var fronts = new HashSet<Vector3>();
                if (block.MountPoints != null)
                {
                    foreach (MyCubeBlockDefinition.MountPoint mount in block.MountPoints)
                        fronts.Add(-(Vector3)mount.Normal);
                }
                return Client.Rendering.RuntimeMwmBuilder.CompleteSign(sign, block.Model, mod, fronts, out problem);
            }
            problem = "no block has this SubtypeId";
            return null;
        }

        static WarningSignInfo Read(DynamicSignXml sign, MyObjectBuilder_Checkpoint.ModItem mod, out string problem)
        {
            problem = null;
            float x0 = 0f, y0 = 0f, x1 = 1f, y1 = 1f;
            if (string.IsNullOrWhiteSpace(sign.Subtype))
                problem = "no subtype";
            else if (WarningSignCatalog.IsBuiltIn(sign.Subtype))
                problem = "it is a vanilla sign";
            else if (string.IsNullOrWhiteSpace(sign.Texture))
                problem = "no texture";
            else if (sign.Width < 16 || sign.Height < 16 || sign.Width > MAX_DESIGN_SIDE || sign.Height > MAX_DESIGN_SIDE)
                problem = "width and height must be 16 to " + MAX_DESIGN_SIDE;
            else if (sign.Turn != 0 && sign.Turn != 90 && sign.Turn != 180 && sign.Turn != 270)
                problem = "turn must be 0, 90, 180 or 270";
            else if (!string.IsNullOrWhiteSpace(sign.Uv) && !TryReadUv(sign.Uv, out x0, out y0, out x1, out y1))
                problem = "uv must be \"left top right bottom\", left < right and top < bottom";
            if (problem != null)
                return null;
            float size = WarningSignCatalog.VanillaAtlasSize;
            return new WarningSignInfo(sign.Subtype.Trim(), sign.Texture.Trim(), x0 * size, y0 * size, x1 * size, y1 * size,
                sign.Width, sign.Height, sign.Turn, mod, sign.Design);
        }

        public static bool TryReadUv(string text, out float x0, out float y0, out float x1, out float y1)
        {
            x0 = y0 = x1 = y1 = 0f;
            string[] parts = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length == 4 && TryFloat(parts[0], out x0) && TryFloat(parts[1], out y0) &&
                   TryFloat(parts[2], out x1) && TryFloat(parts[3], out y1) && x0 < x1 && y0 < y1;
        }

        static bool TryFloat(string text, out float value)
        {
            return float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }
    }
}
