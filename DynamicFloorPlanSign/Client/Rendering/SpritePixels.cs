using System;
using System.IO;
using Adk.Image;
using Adk.Image.Dds;
using Adk.Image.Png;
using DynamicFloorPlanSign.Common.Warning;
using Sandbox.ModAPI;

namespace DynamicFloorPlanSign.Client.Rendering
{
    internal static class SpritePixels
    {
        /// <summary>
        /// A mod sprite's picture in its generated size: straight RGBA, the margin filled with its edge texels, and
        /// transparent texels in the color of the drawn texel nearest along their row, since blending and the distant
        /// mips mix them into the shape's edge.
        /// </summary>
        public static RawRgbaBitmap Load(SignSpriteTexture sprite)
        {
            byte[] data;
            using (BinaryReader reader = MyAPIGateway.Utilities.ReadBinaryFileInModLocation(sprite.Path, sprite.Mod))
                data = RuntimeMwmBuilder.ReadAllBytes(reader);
            byte[] source;
            int width, height;
            if (sprite.IsPng)
            {
                RawPngBitmap png = RawPngBitmap.Load(data);
                source = png.Pixels;
                width = png.Width;
                height = png.Height;
            }
            else
            {
                RawRgbaBitmap dds = DdsDecoder.Decode(data);
                source = dds.Pixels;
                width = dds.Width;
                height = dds.Height;
            }
            if (width != sprite.PictureWidth || height != sprite.PictureHeight)
                throw new InvalidOperationException("The picture is " + width + "x" + height + ", its header says otherwise.");
            FillTransparent(source, width, height);

            var result = new RawRgbaBitmap(sprite.Width, sprite.Height);
            for (int y = 0; y < result.Height; y++)
            {
                int row = Math.Max(0, Math.Min(height - 1, y - SignSpriteTexture.MARGIN)) * width;
                for (int x = 0; x < result.Width; x++)
                {
                    int from = (row + Math.Max(0, Math.Min(width - 1, x - SignSpriteTexture.MARGIN))) * 4;
                    int to = (y * result.Width + x) * 4;
                    result.Pixels[to] = source[from];
                    result.Pixels[to + 1] = source[from + 1];
                    result.Pixels[to + 2] = source[from + 2];
                    result.Pixels[to + 3] = source[from + 3];
                }
            }
            return result;
        }

        static void FillTransparent(byte[] rgba, int width, int height)
        {
            // Below half coverage a texel is not drawn, and its color is often left over from the drawing program.
            const byte DRAWN = 128;
            var filled = new bool[height];
            for (int y = 0; y < height; y++)
            {
                int row = y * width, last = -1;
                for (int x = 0; x < width; x++)
                {
                    if (rgba[(row + x) * 4 + 3] < DRAWN)
                        continue;
                    for (int gap = last + 1; gap < x; gap++)
                        CopyColor(rgba, row + (last >= 0 && gap - last <= x - gap ? last : x), row + gap);
                    last = x;
                }
                if (last < 0)
                    continue;
                for (int gap = last + 1; gap < width; gap++)
                    CopyColor(rgba, row + last, row + gap);
                filled[y] = true;
            }
            int previous = -1;
            for (int y = 0; y < height; y++)
            {
                if (!filled[y])
                    continue;
                for (int gap = previous + 1; gap < y; gap++)
                    CopyRow(rgba, width, previous >= 0 && gap - previous <= y - gap ? previous : y, gap);
                previous = y;
            }
            for (int gap = previous + 1; previous >= 0 && gap < height; gap++)
                CopyRow(rgba, width, previous, gap);
        }

        static void CopyRow(byte[] rgba, int width, int from, int to)
        {
            for (int x = 0; x < width; x++)
                CopyColor(rgba, from * width + x, to * width + x);
        }

        static void CopyColor(byte[] rgba, int from, int to)
        {
            rgba[to * 4] = rgba[from * 4];
            rgba[to * 4 + 1] = rgba[from * 4 + 1];
            rgba[to * 4 + 2] = rgba[from * 4 + 2];
        }
    }
}
