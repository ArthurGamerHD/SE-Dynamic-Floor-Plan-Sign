using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Xml.Serialization;
using DynamicFloorPlanSign.Common.Warning;

namespace DynamicFloorPlanSign.Client.Editor
{
    /// <summary>
    /// What the Rider preview shows in <see cref="SpritePickerView"/>: the sign atlas's icons, and a few of them again
    /// as another mod's group. A *.AcruxDesign.cs file, so MDK does not pack it.
    /// </summary>
    public static class SpritePickerDesignData
    {
        static SpritePickerViewModel _default;

        public static SpritePickerViewModel Default
        {
            get { return _default ?? (_default = Create()); }
        }

        static SpritePickerViewModel Create()
        {
            // The preview has no mod files API: the atlas is read from this project's Content folder.
            string content = Path.Combine(ProjectFolder(), "Content");
            using (StreamReader reader = File.OpenText(Path.Combine(content, SignAtlasMap.MAP_PATH)))
                SignAtlasMap.Read((SignAtlasXml)new XmlSerializer(typeof(SignAtlasXml)).Deserialize(reader));
            SignAtlasPixels.SetAtlas(ReadTexture(content, SignAtlasMap.COLOR_TEXTURE),
                ReadTexture(content, SignAtlasMap.ALPHAMASK_TEXTURE));

            var options = new List<SpriteOption>();
            foreach (string folder in new[] { "Icons/", "Catalog/", "Shapes/", "Bases/" })
                foreach (string sprite in SignAtlasMap.SpriteNames(SignSpriteKind.Mask, folder))
                    Add(options, sprite, SpriteNames.GroupOf(sprite));
            Add(options, "Catalog/easter_snowflake", "AnotherMod Icons");
            Add(options, "Catalog/easter_cutlery", "AnotherMod Icons");
            return new SpritePickerViewModel(options, SignAtlasMap.DISC_SPRITE, _ => { });
        }

        static void Add(List<SpriteOption> options, string sprite, string group)
        {
            options.Add(new SpriteOption { Sprite = sprite, Name = SpriteNames.Of(sprite), Group = group });
        }

        static byte[] ReadTexture(string content, string path)
        {
            return File.ReadAllBytes(Path.Combine(content, path.Replace('\\', '/')));
        }

        static string ProjectFolder([CallerFilePath] string file = null)
        {
            return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file), "..", ".."));
        }
    }
}
