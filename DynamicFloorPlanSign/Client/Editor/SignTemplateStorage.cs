using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Acrux.Dialogs;
using Acrux.ScreenSpace;
using Adk.Compression.Zip;
using Adk.Image;
using Adk.Image.Dds;
using DynamicFloorPlanSign.Common;
using DynamicFloorPlanSign.Common.Warning;
using Sandbox.ModAPI;
using VRage.Game;
using VRageMath;

namespace DynamicFloorPlanSign.Client.Editor
{
    /// <summary>
    /// Saved sign designs: one zip per design in the player's local game storage (design.xml, the normalized design;
    /// sign.txt, what it was made for; preview.dds, the sign as the editor showed it), listed by the file picker
    /// through Acrux's storage index, each with its preview as its icon. The picker's "Vanilla" root lists the face's
    /// vanilla templates with their blocks' own icons. Client only, with the Acrux UI mod.
    /// </summary>
    internal static class SignTemplateStorage
    {
        public const string VANILLA_ROOT = "Vanilla";
        const string SAVED_ROOT = "Saved signs";
        const string DESIGN_ENTRY = "design.xml";
        const string INFO_ENTRY = "sign.txt";
        const string PREVIEW_ENTRY = "preview.dds";
        /// <summary>The saved preview's side, pixels (a power of two, as generated textures need).</summary>
        public const int PREVIEW_SIDE = 128;
        const string EXTENSION = ".zip";
        const int MAX_NAME_LENGTH = 48;

        static ModStorage _storage;
        static readonly Dictionary<string, DynamicMapTexture> Previews = new Dictionary<string, DynamicMapTexture>(StringComparer.OrdinalIgnoreCase);
        static int _nextPreview;

        static Type StorageType
        {
            get { return typeof(DynamicFloorPlanSignSession); }
        }

        /// <summary>The player's saved signs, as the file picker's storage.</summary>
        public static ModStorage Storage
        {
            get
            {
                if (_storage == null)
                {
                    _storage = new ModStorage(SAVED_ROOT,
                        path => MyAPIGateway.Utilities.FileExistsInLocalStorage(path, StorageType),
                        path =>
                        {
                            using (TextReader reader = MyAPIGateway.Utilities.ReadFileInLocalStorage(path, StorageType))
                                return reader == null ? null : reader.ReadToEnd();
                        },
                        (path, text) =>
                        {
                            using (TextWriter writer = MyAPIGateway.Utilities.WriteFileInLocalStorage(path, StorageType))
                                writer.Write(text);
                        },
                        path => MyAPIGateway.Utilities.DeleteFileInLocalStorage(path, StorageType));
                }
                return _storage;
            }
        }

        /// <summary>The vanilla template a picked path names (under the Vanilla root); null for a saved sign's path.</summary>
        public static string VanillaTemplate(string path)
        {
            string prefix = VANILLA_ROOT + "/";
            return path != null && path.StartsWith(prefix, StringComparison.Ordinal) ? path.Substring(prefix.Length) : null;
        }

        public static void Clear()
        {
            _storage = null;
            foreach (DynamicMapTexture texture in Previews.Values)
                texture.Dispose();
            Previews.Clear();
        }

        /// <summary>A file name for a design name: letters, digits, spaces, '-' and '_' kept, the rest dropped.</summary>
        public static string FileName(string name)
        {
            var clean = new StringBuilder();
            foreach (char c in (name ?? string.Empty).Trim())
            {
                if (clean.Length >= MAX_NAME_LENGTH)
                    break;
                if (char.IsLetterOrDigit(c) || c == ' ' || c == '-' || c == '_')
                    clean.Append(c);
            }
            string stem = clean.ToString().Trim();
            return stem.Length == 0 ? null : stem + EXTENSION;
        }

        /// <summary>
        /// Saves a normalized design as <paramref name="name"/>, with its preview (<see cref="PREVIEW_SIDE"/> square,
        /// straight RGBA; null for none); the file name, or null when the name is empty.
        /// </summary>
        public static string Save(string name, WarningSignInfo face, string design, byte[] preview)
        {
            string file = FileName(name);
            if (file == null || string.IsNullOrEmpty(design))
                return null;
            string info = "name=" + name.Trim() + "\nkind=" + face.Kind + "\nsubtype=" + face.Subtype + "\nwidth=" +
                          face.DesignWidth + "\nheight=" + face.DesignHeight + "\n";
            var entries = new List<MinimalZip.Entry>
            {
                new MinimalZip.Entry(DESIGN_ENTRY, Encoding.UTF8.GetBytes(design), MinimalZip.CompressionMode.Deflate),
                new MinimalZip.Entry(INFO_ENTRY, Encoding.UTF8.GetBytes(info), MinimalZip.CompressionMode.Deflate)
            };
            if (preview != null && preview.Length == PREVIEW_SIDE * PREVIEW_SIDE * 4)
            {
                var bitmap = new RawRgbaBitmap(PREVIEW_SIDE, PREVIEW_SIDE);
                Buffer.BlockCopy(preview, 0, bitmap.Pixels, 0, preview.Length);
                byte[] dds = DdsEncoder.Encode(bitmap, SpaceEngineersTextureProfiles.CreateTexture(SpaceEngineersTextureKind.TransparentColor));
                entries.Add(new MinimalZip.Entry(PREVIEW_ENTRY, dds, MinimalZip.CompressionMode.Stored));
            }
            byte[] zip = MinimalZip.WriteBytes(entries);
            using (BinaryWriter writer = MyAPIGateway.Utilities.WriteBinaryFileInLocalStorage(file, StorageType))
            {
                writer.Write(zip);
                writer.Flush();
            }
            Storage.Register(file);
            DropPreview(file);
            return file;
        }

        /// <summary>The design text in a saved zip; null with <paramref name="error"/> when it cannot be read.</summary>
        public static string Load(string file, out string error)
        {
            error = null;
            try
            {
                if (!MyAPIGateway.Utilities.FileExistsInLocalStorage(file, StorageType))
                {
                    error = "The file is gone.";
                    return null;
                }
                using (BinaryReader reader = MyAPIGateway.Utilities.ReadBinaryFileInLocalStorage(file, StorageType))
                {
                    foreach (MinimalZip.Entry entry in MinimalZip.Read(reader.BaseStream))
                    {
                        if (string.Equals(entry.Name, DESIGN_ENTRY, StringComparison.OrdinalIgnoreCase))
                            return Encoding.UTF8.GetString(entry.Data);
                    }
                }
                error = "The file holds no " + DESIGN_ENTRY + ".";
            }
            catch (Exception e)
            {
                error = "The file could not be read: " + e.Message;
            }
            return null;
        }

        public static bool Delete(string file)
        {
            DropPreview(file);
            return Storage.Delete(file);
        }

        static void DropPreview(string file)
        {
            DynamicMapTexture texture;
            if (!Previews.TryGetValue(file, out texture))
                return;
            texture.Dispose();
            Previews.Remove(file);
        }

        // A saved sign's preview as a texture the picker draws by name; null when it has none.
        static string PreviewIcon(string file)
        {
            DynamicMapTexture texture;
            if (Previews.TryGetValue(file, out texture))
                return texture.IsAvailable ? texture.Texture.Name : null;
            texture = null;
            try
            {
                byte[] dds = ReadEntry(file, PREVIEW_ENTRY);
                RawRgbaBitmap bitmap = dds == null ? null : DdsDecoder.Decode(dds);
                if (bitmap != null && bitmap.Width == PREVIEW_SIDE && bitmap.Height == PREVIEW_SIDE)
                {
                    texture = new DynamicMapTexture("DynamicFloorPlanSign_SavedSign_" + (_nextPreview++),
                        new Vector2I(PREVIEW_SIDE, PREVIEW_SIDE));
                    // Generated textures are drawn premultiplied.
                    byte[] pixels = bitmap.Pixels;
                    for (int i = 0; i < pixels.Length; i += 4)
                    {
                        int a = pixels[i + 3];
                        pixels[i] = (byte)(pixels[i] * a / 255);
                        pixels[i + 1] = (byte)(pixels[i + 1] * a / 255);
                        pixels[i + 2] = (byte)(pixels[i + 2] * a / 255);
                    }
                    if (!texture.IsAvailable || texture.Size.X != PREVIEW_SIDE || texture.Size.Y != PREVIEW_SIDE ||
                        !texture.UploadPixels(pixels))
                    {
                        texture.Dispose();
                        texture = null;
                    }
                }
            }
            catch (Exception)
            {
                texture = null;
            }
            if (texture == null)
                return null;
            Previews[file] = texture;
            return texture.Texture.Name;
        }

        static byte[] ReadEntry(string file, string entryName)
        {
            if (!MyAPIGateway.Utilities.FileExistsInLocalStorage(file, StorageType))
                return null;
            using (BinaryReader reader = MyAPIGateway.Utilities.ReadBinaryFileInLocalStorage(file, StorageType))
            {
                foreach (MinimalZip.Entry entry in MinimalZip.Read(reader.BaseStream))
                {
                    if (string.Equals(entry.Name, entryName, StringComparison.OrdinalIgnoreCase))
                        return entry.Data;
                }
            }
            return null;
        }

        // A vanilla template's block, whose icon the picker draws ("TypeId/SubtypeId" reaches definition icons).
        static string VanillaIcon(string template, WarningSignInfo face)
        {
            string subtype = template;
            if (face.IsFloorPlan && !VanillaSignCatalog.TryGetSubtype(template, out subtype))
                return null;
            return new MyDefinitionId(typeof(MyObjectBuilder_CubeBlock), subtype).ToString();
        }

        static void SetIcons(FolderModel folder)
        {
            foreach (FileModel file in folder.Files)
            {
                string icon = PreviewIcon(file.FullPath);
                if (icon != null)
                    file.Icon = icon;
            }
            foreach (FolderModel child in folder.Folders)
                SetIcons(child);
        }

        /// <summary>The picker's roots: the saved signs, then the face's vanilla templates.</summary>
        public static List<FolderModel> Roots(WarningSignInfo face)
        {
            FolderModel saved = Storage.ToFolder();
            SetIcons(saved);
            var roots = new List<FolderModel> { saved };
            // The picker names a result's root by its path's first segment, so the vanilla files live under it.
            var vanilla = new FolderModel { Name = VANILLA_ROOT, FullPath = VANILLA_ROOT };

            foreach (string template in WarningSignCatalog.Templates(face))
            {
                var file = new FileModel { Name = template, FullPath = VANILLA_ROOT + "/" + template };
                string icon = VanillaIcon(template, face);
                if (icon != null)
                    file.Icon = icon;
                vanilla.Files.Add(file);
            }
            roots.Add(vanilla);
            return roots;
        }
    }
}
