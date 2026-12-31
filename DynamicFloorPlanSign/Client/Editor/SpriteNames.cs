using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DynamicFloorPlanSign.Common.Warning;
using Sandbox.ModAPI;
using VRage;
using VRage.Game;
using VRage.Utils;

namespace DynamicFloorPlanSign.Client.Editor
{
    /// <summary>
    /// The sprites' names in the game's language. A sprite cut from a vanilla warning sign ("Icons/LargeWarningSign10_icon",
    /// "Bases/Signs/LargeWarningSign1_base") takes that block's own localized name, without the words every warning
    /// sign's name starts with ("Warning Sign Construction" reads "Construction", "Warnschild Baustelle" "Baustelle"),
    /// and its part; every other sprite has a DynamicFloorPlanSign_Sprite_* text in Data/Localization.
    /// </summary>
    internal static class SpriteNames
    {
        const string SPRITE_PREFIX = "DynamicFloorPlanSign_Sprite_";
        const string GROUP_PREFIX = "DynamicFloorPlanSign_IconGroup_";
        const string PART_PREFIX = "DynamicFloorPlanSign_SpritePart_";
        // Not localized: Dynamic Sign Extras names the same group in its DynamicSigns.xml, and groups merge by heading.
        const string LOGO_GROUP = "Logo";
        static readonly HashSet<string> Logos = new HashSet<string>(StringComparer.Ordinal)
        {
            "Icons/LargeWarningSignEaster11_icon", "Icons/LargeWarningSignEaster11_icon2", "Catalog/decals_goodai"
        };
        static readonly Regex SignSprite = new Regex(@"^(?:Icons|Bases/Signs)/(Large|Small)WarningSign(Easter)?(\d+)_(\w+)$");
        static readonly Dictionary<string, string> Cache = new Dictionary<string, string>(StringComparer.Ordinal);
        static string _commonPrefix;
        static MyLanguagesEnum? _loaded;

        /// <summary>Loads the mod's texts for the game's language (English when it has none), once per language.</summary>
        public static void LoadTexts(string modPath)
        {
            if (string.IsNullOrEmpty(modPath) || MyAPIGateway.Session == null || MyAPIGateway.Session.Config == null)
                return;
            try
            {
                string path = Path.Combine(Path.Combine(modPath, "Data"), "Localization");
                if (path.EndsWith("/Localization", StringComparison.Ordinal))
                    path = path.Replace("\\", "/");
                var supported = new HashSet<MyLanguagesEnum>();
                MyTexts.LoadSupportedLanguages(path, supported);
                MyLanguagesEnum language = supported.Contains(MyAPIGateway.Session.Config.Language)
                    ? MyAPIGateway.Session.Config.Language
                    : MyLanguagesEnum.English;
                if (_loaded.HasValue && _loaded.Value == language)
                    return;
                MyTexts.MyLanguageDescription description = MyTexts.Languages
                    .Where(x => x.Key == language).Select(x => x.Value).FirstOrDefault();
                if (description == null)
                    return;
                MyTexts.LoadTexts(path,
                    string.IsNullOrWhiteSpace(description.CultureName) ? null : description.CultureName,
                    string.IsNullOrWhiteSpace(description.SubcultureName) ? null : description.SubcultureName);
                _loaded = language;
                Cache.Clear();
                _commonPrefix = null;
            }
            catch (Exception e)
            {
                MyLog.Default.WriteLineAndConsole("DynamicFloorPlanSign: localization failed to load: " + e.Message);
            }
        }

        public static void Clear()
        {
            Cache.Clear();
            _commonPrefix = null;
            _loaded = null;
        }

        /// <summary>The sprite's display name.</summary>
        public static string Of(string sprite)
        {
            if (string.IsNullOrEmpty(sprite))
                return string.Empty;
            string name;
            if (Cache.TryGetValue(sprite, out name))
                return name;

            Match sign = SignSprite.Match(sprite);
            if (sign.Success)
            {
                string signName = SignName(sign.Groups[2].Value, sign.Groups[3].Value);
                string part = sign.Groups[4].Value;
                string format = Text(PART_PREFIX + part, null);
                name = format != null
                    ? string.Format(format, signName)
                    : string.Format(Text(PART_PREFIX + "other", "{0} ({1})"), signName, part);
            }
            else
            {
                name = Text(SPRITE_PREFIX + Regex.Replace(sprite, "[^A-Za-z0-9]", "_"), Fallback(sprite));
            }
            Cache[sprite] = name;
            return name;
        }

        /// <summary>The heading of the sprites this mod ships, except the logos.</summary>
        public static string VanillaGroup
        {
            get { return Text(GROUP_PREFIX + "Vanilla", "Vanilla Icons"); }
        }

        /// <summary>The heading the sprite is listed under: its mod's own choice, else the mod's name.</summary>
        public static string GroupOf(string sprite)
        {
            SignSprite info;
            if (!SignAtlasMap.TryGetSprite(sprite, out info) || info.Texture == null)
                return Logos.Contains(sprite) ? LOGO_GROUP : VanillaGroup;
            if (info.Group != null)
                return info.Group;
            MyObjectBuilder_Checkpoint.ModItem mod = info.Texture.Mod;
            return string.Format(Text(GROUP_PREFIX + "Mod", "{0} Icons"),
                string.IsNullOrWhiteSpace(mod.FriendlyName) ? mod.Name : mod.FriendlyName.Trim());
        }

        // A warning sign's localized name, the words all of them share taken off.
        static string SignName(string easter, string number)
        {
            string full = Text("DisplayName_Block_WarningSign" + easter + number, null)
                          ?? "Warning sign " + easter + number;
            string prefix = CommonPrefix();
            return prefix.Length > 0 && full.StartsWith(prefix, StringComparison.Ordinal) && full.Length > prefix.Length
                ? full.Substring(prefix.Length).Trim()
                : full;
        }

        static string CommonPrefix()
        {
            if (_commonPrefix != null)
                return _commonPrefix;
            string prefix = null;
            for (int i = 1; i <= 16; i++)
            {
                string name = Text("DisplayName_Block_WarningSign" + i, null);
                if (name == null)
                    continue;
                if (prefix == null)
                {
                    prefix = name;
                    continue;
                }
                int n = 0;
                while (n < prefix.Length && n < name.Length && prefix[n] == name[n])
                    n++;
                prefix = prefix.Substring(0, n);
            }
            // Whole words only.
            prefix = prefix ?? string.Empty;
            int space = prefix.LastIndexOf(' ');
            _commonPrefix = space > 0 ? prefix.Substring(0, space + 1) : string.Empty;
            return _commonPrefix;
        }

        // The key's text; fallback when the game has no text for it (MyTexts returns the key itself).
        static string Text(string key, string fallback)
        {
            string value = MyTexts.GetString(MyStringId.GetOrCompute(key));
            return string.IsNullOrEmpty(value) || string.Equals(value, key, StringComparison.Ordinal) ? fallback : value;
        }

        static string Fallback(string sprite)
        {
            string stem = sprite.Substring(sprite.LastIndexOf('/') + 1);
            if (stem.EndsWith("_Mask", StringComparison.Ordinal))
                stem = stem.Substring(0, stem.Length - 5);
            return Regex.Replace(stem, "([a-z])([A-Z0-9])", "$1 $2").Replace('_', ' ');
        }
    }
}
