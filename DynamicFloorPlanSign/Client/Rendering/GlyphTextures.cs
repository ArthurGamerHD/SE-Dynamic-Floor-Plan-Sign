using System;
using System.Collections.Generic;
using System.IO;
using Adk.Image;
using Adk.Image.Dds;
using Adk.Utils;
using DynamicFloorPlanSign.Common;
using DynamicFloorPlanSign.Common.Fonts;
using DynamicFloorPlanSign.Common.Warning;
using Sandbox.ModAPI;
using VRage.Utils;
using VRageMath;

namespace DynamicFloorPlanSign.Client.Rendering
{
    internal static class GlyphTextures
    {
        const string COLOR_METAL_FILE = "SignGlyph_cm.dds";
        const string ADD_MAPS_FILE = "SignGlyph_add.dds";
        const string NORMAL_GLOSS_PREFIX = "SignGlyph_ng_";
        // The vanilla sign atlas's average, for a face whose own gloss cannot be read.
        const byte DEFAULT_GLOSS = 200;
        // Gloss is averaged over the face, so a small mip gives the same as the full texture.
        const int GLOSS_MIP_SIDE = 128;
        const int GLOSS_SAMPLES = 16;
        const string MASK_PREFIX = "SignFontMask_";
        const string SPRITE_PREFIX = "SignSprite_";
        const int DDS_HEADER_BYTES = 148;
        const int BC7_BLOCK_BYTES = 16;

        sealed class MaskJob
        {
            public SignPage Page;
            public Type StorageType;
            public string FileName;
            public Exception Error;
            public readonly List<Action> Waiters = new List<Action>();
        }

        static readonly Dictionary<SignPage, string> Masks = new Dictionary<SignPage, string>();
        static readonly Dictionary<SignPage, MaskJob> Pending = new Dictionary<SignPage, MaskJob>();
        static readonly HashSet<SignPage> Failed = new HashSet<SignPage>();
        static readonly Dictionary<string, string> Solids = new Dictionary<string, string>(StringComparer.Ordinal);

        public static string ColorMetal(Type storageType)
        {
            return EnsureSolid(COLOR_METAL_FILE, 0, 0, 0, 33, SpaceEngineersTextureKind.ColorMetal, storageType);
        }

        public static string AddMaps(Type storageType)
        {
            return EnsureSolid(ADD_MAPS_FILE, 255, 0, 255, 0, SpaceEngineersTextureKind.Add, storageType);
        }

        /// <summary>Flat normals with one gloss: the one the sign's own face has.</summary>
        public static string NormalGloss(byte gloss, Type storageType)
        {
            return EnsureSolid(NORMAL_GLOSS_PREFIX + gloss.ToString("X2") + ".dds", 128, 128, 255, gloss,
                SpaceEngineersTextureKind.NormalGloss, storageType);
        }

        /// <summary>
        /// The average gloss of a NormalGloss texture over the given triangles (three texture coordinates each).
        /// </summary>
        public static byte DetectGloss(string texture, WarningSignInfo info, Vector2[] triangles)
        {
            try
            {
                byte[] data = ReadTexture(texture, info);
                DdsDecoder.DdsInfo dds;
                string failure;
                if (!DdsDecoder.TryReadInfo(data, out dds, out failure))
                    throw new NotSupportedException(failure);

                int offset = dds.DataOffset, width = dds.Width, height = dds.Height;
                for (int mip = 1; mip < dds.MipCount && Math.Max(width, height) > GLOSS_MIP_SIDE; mip++)
                {
                    int size;
                    if (!DdsDecoder.TryGetMipByteCount(dds, width, height, out size))
                        throw new NotSupportedException("Unknown mip size.");
                    offset += size;
                    width = Math.Max(1, width / 2);
                    height = Math.Max(1, height / 2);
                }
                var pixels = new byte[width * height * 4];
                if (!DdsDecoder.TryDecodeMip(data, offset, dds, width, height, pixels, width * 4, out failure))
                    throw new NotSupportedException(failure);

                double sum = 0, weight = 0;
                for (int t = 0; t + 2 < triangles.Length; t += 3)
                {
                    Vector2 a = triangles[t], ab = triangles[t + 1] - a, ac = triangles[t + 2] - a;
                    double area = Math.Abs(ab.X * ac.Y - ab.Y * ac.X);
                    for (int i = 0; i < GLOSS_SAMPLES; i++)
                    {
                        for (int j = 0; i + j < GLOSS_SAMPLES; j++)
                        {
                            Vector2 uv = a + ab * ((i + 1f / 3f) / GLOSS_SAMPLES) + ac * ((j + 1f / 3f) / GLOSS_SAMPLES);
                            sum += pixels[(Texel(uv.Y, height) * width + Texel(uv.X, width)) * 4 + 3] * area;
                            weight += area;
                        }
                    }
                }
                if (weight <= 0)
                    throw new InvalidOperationException("The face has no area in the texture.");
                return (byte)Math.Round(sum / weight);
            }
            catch (Exception e)
            {
                LogHelper.Log(MyLogSeverity.Warning, "could not read the gloss of a sign's face from '" + texture + "': " + e.Message);
                return DEFAULT_GLOSS;
            }
        }

        // Textures repeat past 0..1.
        static int Texel(float coordinate, int size)
        {
            return Math.Min(size - 1, (int)((coordinate - Math.Floor(coordinate)) * size));
        }

        static byte[] ReadTexture(string texture, WarningSignInfo info)
        {
            if (string.IsNullOrEmpty(texture))
                throw new FileNotFoundException("The material names no NormalGloss texture.");
            string file = texture;
            if (info.IsThirdParty)
            {
                // ModTexturePath made it absolute when it is the mod's own.
                string root = info.Mod.GetPath();
                if (file.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    file = file.Substring(root.Length).TrimStart('\\', '/').Replace('\\', '/');
            }
            BinaryReader reader = file.Length != texture.Length
                ? MyAPIGateway.Utilities.ReadBinaryFileInModLocation(file, info.Mod)
                : MyAPIGateway.Utilities.ReadBinaryFileInGameContent(file);
            if (reader == null)
                throw new FileNotFoundException("Texture not found: " + texture);
            using (reader)
                return RuntimeMwmBuilder.ReadAllBytes(reader);
        }

        /// <summary>A solid ColorMetal texture of one color (0xRRGGBB, metalness 0): a warning sign layer's tint.</summary>
        public static string SolidColorMetal(int rgb, Type storageType)
        {
            return EnsureSolid("SignTint_" + (rgb & 0xFFFFFF).ToString("X6") + "_cm.dds", (byte)(rgb >> 16),
                (byte)(rgb >> 8), (byte)rgb, 0, SpaceEngineersTextureKind.ColorMetal, storageType);
        }

        /// <summary>
        /// Returns the alphamask for <paramref name="page"/> when it is ready (a mod sprite's
        /// <see cref="SpriteColorMetal"/> is ready with it). Otherwise starts (or joins) its background generation,
        /// calls <paramref name="onReady"/> on the main thread once it finishes, and returns false. Pages whose
        /// generation failed stay unavailable for the session.
        /// </summary>
        public static bool TryGetMask(SignPage page, Type storageType, Action onReady, out string path)
        {
            path = null;
            if (DynamicFloorPlanSignSession.Headless)
                return false;

            if (Masks.TryGetValue(page, out path))
                return true;

            path = null;
            if (Failed.Contains(page))
                return false;

            MaskJob job;
            if (!Pending.TryGetValue(page, out job))
            {
                job = new MaskJob { Page = page, StorageType = storageType };
                Pending[page] = job;
                MyAPIGateway.Parallel.StartBackground(() => GenerateMask(job), () => CompleteMask(job));
            }

            if (onReady != null)
                job.Waiters.Add(onReady);
            return false;
        }

        public static bool IsUnavailable(SignPage page)
        {
            return Failed.Contains(page);
        }

        /// <summary>
        /// Forgets this session's textures. The page textures' files are deleted with the models; the solid ones stay:
        /// their names are the same in every session, and the renderer asks for them again while the next world loads.
        /// </summary>
        public static void ClearSession()
        {
            Masks.Clear();
            Pending.Clear();
            Failed.Clear();
            Solids.Clear();
        }

        static void GenerateMask(MaskJob job)
        {
            if (DynamicFloorPlanSignSession.Headless)
                return;

            try
            {
                var sprite = job.Page as SignSpriteTexture;
                if (sprite != null)
                {
                    GenerateSprite(job, sprite);
                    return;
                }
                var bitmap = (SignFontBitmap)job.Page;
                job.FileName = PageFileName(MASK_PREFIX, bitmap.Path,
                    bitmap.Key + "|" + bitmap.Font.Name + "|" + bitmap.Font.MaskDilation, "_alphamask");

                byte[] source = ReadBitmapBytes(bitmap);
                RawRgbaBitmap decoded = DdsDecoder.Decode(source);
                byte[] pixels = decoded.Pixels;
                byte[] mask = new byte[decoded.Width * decoded.Height];
                for (int i = 0; i < mask.Length; i++)
                    mask[i] = pixels[i * 4 + 3];

                mask = Dilate(mask, decoded.Width, decoded.Height, bitmap.Font.MaskDilation);
                WriteMask(job, decoded, mask);
            }
            catch (Exception e)
            {
                job.Error = e;
            }
        }

        // Overwrites the bitmap's pixels.
        static void WriteMask(MaskJob job, RawRgbaBitmap bitmap, byte[] mask)
        {
            byte[] pixels = bitmap.Pixels;
            for (int i = 0; i < mask.Length; i++)
            {
                pixels[i * 4] = mask[i];
                pixels[i * 4 + 1] = mask[i];
                pixels[i * 4 + 2] = mask[i];
                pixels[i * 4 + 3] = 255;
            }
            var options = new DdsEncodeOptions { Format = DdsOutputFormat.Bc7Typeless };
            byte[] dds = DdsEncoder.Encode(bitmap, options);
            ClearPlaceholderMips(dds, options);
            WriteStorageFile(job.FileName, dds, job.StorageType);
        }

        // Until a texture has streamed in, the game draws the smaller half of its mips (MyFileTexture's low mip cache).
        // A mask that coarse cuts blobs out of the sign; an empty one shows the bare plate. From a distance, those mips
        // are only sampled where a whole symbol is a few pixels wide.
        static void ClearPlaceholderMips(byte[] dds, DdsEncodeOptions options)
        {
            int height = BitConverter.ToInt32(dds, 12), width = BitConverter.ToInt32(dds, 16);
            int mips = BitConverter.ToInt32(dds, 28);
            int cached = Math.Max(mips / 2, 3);
            if (width >> (mips - cached) < 4 || height >> (mips - cached) < 4)
                cached++;

            var black = new RawRgbaBitmap(4, 4);
            for (int i = 3; i < black.Pixels.Length; i += 4)
                black.Pixels[i] = 255;
            byte[] block = DdsEncoder.Encode(black, options);
            for (int i = PageBytes(width, height, Math.Max(1, mips - cached)); i < dds.Length; i++)
                dds[i] = block[DDS_HEADER_BYTES + (i - DDS_HEADER_BYTES) % BC7_BLOCK_BYTES];
        }

        static int PageBytes(int width, int height, int mips)
        {
            int length = DDS_HEADER_BYTES;
            for (int i = 0; i < mips; i++)
                length += (Math.Max(1, width >> i) + 3) / 4 * ((Math.Max(1, height >> i) + 3) / 4) * BC7_BLOCK_BYTES;
            return length;
        }

        // The game may have been closed while the file was being written.
        static bool IsComplete(string fileName, Type storageType)
        {
            if (!MyAPIGateway.Utilities.FileExistsInLocalStorage(fileName, storageType))
                return false;
            byte[] dds;
            using (BinaryReader reader = MyAPIGateway.Utilities.ReadBinaryFileInLocalStorage(fileName, storageType))
                dds = RuntimeMwmBuilder.ReadAllBytes(reader);
            return dds.Length > DDS_HEADER_BYTES && dds.Length ==
                PageBytes(BitConverter.ToInt32(dds, 16), BitConverter.ToInt32(dds, 12), BitConverter.ToInt32(dds, 28));
        }

        static string PageFileName(string prefix, string path, string key, string part)
        {
            return prefix + SafeFileName(FileStem(path)) + "_" + RuntimeMwmBuilder.Fnv1A(key).ToString("X8") + "_" +
                   RuntimeMwmBuilder.SessionStamp + part + ".dds";
        }

        static void GenerateSprite(MaskJob job, SignSpriteTexture sprite)
        {
            job.FileName = PageFileName(SPRITE_PREFIX, sprite.Path, sprite.Key, "_alphamask");
            RawRgbaBitmap bitmap = SpritePixels.Load(sprite);
            byte[] pixels = bitmap.Pixels;
            var mask = new byte[bitmap.Width * bitmap.Height];
            for (int i = 0; i < mask.Length; i++)
            {
                mask[i] = pixels[i * 4 + 3];
                // Alpha is the metalness of a ColorMetal texture.
                pixels[i * 4 + 3] = 0;
            }
            if (SignAtlasMap.HasColorSprite(sprite))
            {
                WriteStorageFile(PageFileName(SPRITE_PREFIX, sprite.Path, sprite.Key, "_cm"),
                    DdsEncoder.Encode(bitmap, SpaceEngineersTextureProfiles.CreateTexture(SpaceEngineersTextureKind.ColorMetal)),
                    job.StorageType);
            }
            WriteMask(job, bitmap, mask);
        }

        /// <summary>A mod sprite texture's colors, once <see cref="TryGetMask"/> has its alphamask.</summary>
        public static string SpriteColorMetal(SignSpriteTexture sprite)
        {
            return RuntimeMwmBuilder.GetLocalStorageAbsolutePath(PageFileName(SPRITE_PREFIX, sprite.Path, sprite.Key, "_cm"));
        }

        static void CompleteMask(MaskJob job)
        {
            if (DynamicFloorPlanSignSession.Headless)
                return;

            MaskJob current;
            if (!Pending.TryGetValue(job.Page, out current) || current != job)
                return; // The session was cleared while the job ran.
            Pending.Remove(job.Page);

            if (job.Error != null)
            {
                Failed.Add(job.Page);
                LogHelper.Log(MyLogSeverity.Error, "failed to generate the alphamask for " + job.Page.Description + ": " + job.Error);
            }
            else
            {
                Masks[job.Page] = RuntimeMwmBuilder.GetLocalStorageAbsolutePath(job.FileName);
            }

            for (int i = 0; i < job.Waiters.Count; i++)
            {
                try
                {
                    job.Waiters[i]();
                }
                catch (Exception e)
                {
                    LogHelper.Log(MyLogSeverity.Error, "glyph texture callback failed: " + e);
                }
            }
        }

        public static byte[] Dilate(byte[] values, int width, int height, int radius)
        {
            if (radius <= 0)
                return values;

            byte[] horizontal = new byte[values.Length];
            for (int y = 0; y < height; y++)
            {
                int row = y * width;
                for (int x = 0; x < width; x++)
                {
                    int x0 = Math.Max(0, x - radius);
                    int x1 = Math.Min(width - 1, x + radius);
                    byte max = 0;
                    for (int k = x0; k <= x1; k++)
                        if (values[row + k] > max)
                            max = values[row + k];
                    horizontal[row + x] = max;
                }
            }

            byte[] result = new byte[values.Length];
            for (int y = 0; y < height; y++)
            {
                int y0 = Math.Max(0, y - radius);
                int y1 = Math.Min(height - 1, y + radius);
                for (int x = 0; x < width; x++)
                {
                    byte max = 0;
                    for (int k = y0; k <= y1; k++)
                        if (horizontal[k * width + x] > max)
                            max = horizontal[k * width + x];
                    result[y * width + x] = max;
                }
            }
            return result;
        }

        internal static byte[] ReadBitmapBytes(SignFontBitmap bitmap)
        {
            BinaryReader reader = bitmap.InMod
                ? MyAPIGateway.Utilities.ReadBinaryFileInModLocation(bitmap.Path, bitmap.Font.ModItem)
                : MyAPIGateway.Utilities.ReadBinaryFileInGameContent(bitmap.Path);
            if (reader == null)
                throw new FileNotFoundException("Sign font bitmap not found: " + bitmap.Path);

            using (reader)
                return RuntimeMwmBuilder.ReadAllBytes(reader);
        }

        static string EnsureSolid(string fileName, byte r, byte g, byte b, byte a, SpaceEngineersTextureKind kind,
            Type storageType)
        {
            if (DynamicFloorPlanSignSession.Headless)
                return null;

            string path;
            if (Solids.TryGetValue(fileName, out path))
                return path;

            if (!IsComplete(fileName, storageType))
            {
                RawRgbaBitmap solid = new RawRgbaBitmap(4, 4);
                for (int y = 0; y < 4; y++)
                    for (int x = 0; x < 4; x++)
                        solid.SetPixel(x, y, r, g, b, a);
                WriteStorageFile(fileName, DdsEncoder.Encode(solid, SpaceEngineersTextureProfiles.CreateTexture(kind)), storageType);
            }

            path = RuntimeMwmBuilder.GetLocalStorageAbsolutePath(fileName);
            Solids[fileName] = path;
            return path;
        }

        static void WriteStorageFile(string fileName, byte[] data, Type storageType)
        {
            if (DynamicFloorPlanSignSession.Headless)
                return;

            using (BinaryWriter writer = MyAPIGateway.Utilities.WriteBinaryFileInLocalStorage(fileName, storageType))
            {
                writer.Write(data);
                writer.Flush();
            }
        }

        static string FileStem(string path)
        {
            int slash = Math.Max(path.LastIndexOf('\\'), path.LastIndexOf('/'));
            string name = path.Substring(slash + 1);
            int dot = name.LastIndexOf('.');
            return dot > 0 ? name.Substring(0, dot) : name;
        }

        static string SafeFileName(string value)
        {
            char[] chars = value.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                char c = chars[i];
                if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '-' || c == '_'))
                    chars[i] = '_';
            }
            return new string(chars);
        }
    }
}
