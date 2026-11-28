using System;
using System.Collections.Generic;
using System.IO;
using Adk.Image;
using Adk.Image.Dds;
using Adk.Image.Png;
using DynamicFloorPlanSign.Common.Fonts;
using Sandbox.ModAPI;
using VRage.Game;

namespace DynamicFloorPlanSign.Client.Rendering
{
    /// <summary>
    /// Where an alpha mask comes from. <see cref="BuildCoverage"/> runs on a background thread and returns one coverage
    /// byte per texel: encoded as an alphamask for the sign model (<see cref="GlyphTextures"/>), or sampled by the
    /// editor's preview.
    /// </summary>
    internal abstract class MaskSource
    {
        /// <summary>Unique per mask, also the base of its file name.</summary>
        public abstract string Key { get; }

        public abstract byte[] BuildCoverage(out int width, out int height);

        protected static byte[] ReadContent(string path, bool inMod, MyObjectBuilder_Checkpoint.ModItem mod)
        {
            BinaryReader reader = inMod
                ? MyAPIGateway.Utilities.ReadBinaryFileInModLocation(path, mod)
                : MyAPIGateway.Utilities.ReadBinaryFileInGameContent(path);
            if (reader == null)
                throw new FileNotFoundException("Texture not found: " + path);
            using (reader)
                return RuntimeMwmBuilder.ReadAllBytes(reader);
        }

        /// <summary>DDS or PNG, by extension, as RGBA.</summary>
        protected static byte[] DecodeRgba(byte[] data, string path, out int width, out int height)
        {
            if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                RawPngBitmap png = RawPngBitmap.Load(data);
                width = png.Width;
                height = png.Height;
                return png.Pixels;
            }
            RawRgbaBitmap dds = DdsDecoder.Decode(data);
            width = dds.Width;
            height = dds.Height;
            return dds.Pixels;
        }

        protected static byte[] Channel(byte[] rgba, int channel)
        {
            var values = new byte[rgba.Length / 4];
            for (int i = 0; i < values.Length; i++)
                values[i] = rgba[i * 4 + channel];
            return values;
        }

        /// <summary>Box-averages coverage down until neither side exceeds <paramref name="maxSide"/>.</summary>
        protected static byte[] Downscale(byte[] values, ref int width, ref int height, int maxSide)
        {
            int factor = 1;
            while (width / factor > maxSide || height / factor > maxSide)
                factor *= 2;
            if (factor == 1)
                return values;
            int w = width / factor;
            int h = height / factor;
            var result = new byte[w * h];
            int area = factor * factor;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int sum = 0;
                    for (int dy = 0; dy < factor; dy++)
                    {
                        int row = (y * factor + dy) * width + x * factor;
                        for (int dx = 0; dx < factor; dx++)
                            sum += values[row + dx];
                    }
                    result[y * w + x] = (byte)(sum / area);
                }
            }
            width = w;
            height = h;
            return result;
        }

        protected static string Stem(string path)
        {
            int slash = Math.Max(path.LastIndexOf('\\'), path.LastIndexOf('/'));
            string name = path.Substring(slash + 1);
            int dot = name.LastIndexOf('.');
            return dot > 0 ? name.Substring(0, dot) : name;
        }
    }

    /// <summary>A sign font's page: its glyphs' alpha, thickened by the font's mask dilation.</summary>
    internal sealed class FontPageMask : MaskSource
    {
        readonly SignFontBitmap _bitmap;

        public FontPageMask(SignFontBitmap bitmap)
        {
            _bitmap = bitmap;
        }

        public override string Key
        {
            get { return "Font_" + Stem(_bitmap.Path) + "_d" + _bitmap.Font.MaskDilation + "_" + _bitmap.Font.Name; }
        }

        public override byte[] BuildCoverage(out int width, out int height)
        {
            byte[] rgba = DecodeRgba(GlyphTextures.ReadBitmapBytes(_bitmap), _bitmap.Path, out width, out height);
            return GlyphTextures.Dilate(Channel(rgba, 3), width, height, _bitmap.Font.MaskDilation);
        }
    }

    /// <summary>An existing alphamask texture, for the preview of what the model samples directly.</summary>
    internal sealed class AlphamaskTextureMask : MaskSource
    {
        const int MAX_SIDE = 1024;
        readonly string _path;

        public AlphamaskTextureMask(string path)
        {
            _path = path;
        }

        public override string Key
        {
            get { return "Alphamask_" + Stem(_path); }
        }

        public override byte[] BuildCoverage(out int width, out int height)
        {
            byte[] rgba = DecodeRgba(ReadContent(_path, false, default(MyObjectBuilder_Checkpoint.ModItem)), _path,
                out width, out height);
            return Downscale(Channel(rgba, 0), ref width, ref height, MAX_SIDE);
        }
    }

    /// <summary>A color texture as RGB, for the preview to color stickers and atlas symbols as the model will.</summary>
    internal sealed class ColorSource : MaskSource
    {
        const int MAX_SIDE = 512;
        readonly string _path;

        public ColorSource(string path)
        {
            _path = path;
        }

        public override string Key
        {
            get { return "Color_" + Stem(_path); }
        }

        /// <summary>Three bytes per texel (RGB), not coverage.</summary>
        public override byte[] BuildCoverage(out int width, out int height)
        {
            byte[] rgba = DecodeRgba(ReadContent(_path, false, default(MyObjectBuilder_Checkpoint.ModItem)), _path,
                out width, out height);
            int factor = 1;
            while (width / factor > MAX_SIDE || height / factor > MAX_SIDE)
                factor *= 2;
            int w = width / factor;
            int h = height / factor;
            var rgb = new byte[w * h * 3];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int source = ((y * factor) * width + x * factor) * 4;
                    int target = (y * w + x) * 3;
                    rgb[target] = rgba[source];
                    rgb[target + 1] = rgba[source + 1];
                    rgb[target + 2] = rgba[source + 2];
                }
            }
            width = w;
            height = h;
            return rgb;
        }
    }
}
