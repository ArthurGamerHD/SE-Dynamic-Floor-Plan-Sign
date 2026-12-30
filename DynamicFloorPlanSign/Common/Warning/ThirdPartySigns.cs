using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Xml.Serialization;
using Adk.Utils;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Utils;

namespace DynamicFloorPlanSign.Common.Warning
{
    /// <summary>What a mod ships as Data/DynamicSigns.xml to have its sign blocks edited. Public for XmlSerializer.</summary>
    [XmlRoot("DynamicSigns")]
    public class DynamicSignsXml
    {
        [XmlElement("Sign")] public List<DynamicSignXml> Signs = new List<DynamicSignXml>();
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
        /// <summary>The design the editor starts from; without one it starts empty, over the sign's own face.</summary>
        [XmlElement("SignRecipe")] public WarningDesignXml Design;
    }

    /// <summary>
    /// The sign blocks of the world's other mods: every mod's Data/DynamicSigns.xml, in load order (a later mod
    /// replaces an earlier one's block). Every machine has the same mods, so each reads them for itself.
    /// </summary>
    internal static class ThirdPartySigns
    {
        const string FILE = "Data/DynamicSigns.xml";
        const int MAX_DESIGN_SIDE = 4096;

        public static void Load(MyObjectBuilder_Checkpoint.ModItem self)
        {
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
                    if (MyAPIGateway.Utilities.FileExistsInModLocation(FILE, mod))
                        LoadMod(mod);
                }
                catch (Exception e)
                {
                    LogHelper.Log(MyLogSeverity.Error, FILE + " of mod " + mod.Name + " ignored: " + e);
                }
            }
        }

        static void LoadMod(MyObjectBuilder_Checkpoint.ModItem mod)
        {
            string xml;
            using (TextReader reader = MyAPIGateway.Utilities.ReadFileInModLocation(FILE, mod))
                xml = reader.ReadToEnd().TrimStart('\uFEFF');
            DynamicSignsXml file = MyAPIGateway.Utilities.SerializeFromXML<DynamicSignsXml>(xml);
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
            LogHelper.LogInfo(FILE + " of mod " + mod.Name + ": " + added + " signs");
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

        static bool TryReadUv(string text, out float x0, out float y0, out float x1, out float y1)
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
