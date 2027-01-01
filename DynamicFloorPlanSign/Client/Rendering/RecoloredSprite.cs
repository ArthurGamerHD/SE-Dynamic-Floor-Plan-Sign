using System;
using System.IO;
using Adk.Image;
using Adk.Image.Dds;
using DynamicFloorPlanSign.Common;
using DynamicFloorPlanSign.Common.Warning;
using Sandbox.ModAPI;
using VRageMath;

namespace DynamicFloorPlanSign.Client.Rendering
{
    /// <summary>
    /// A color sprite of the sign atlas with its main color replaced. Its black, white and gray stay, so a base keeps its
    /// trim. The model samples a texture generated from it; the previews recolor the atlas's own pixels instead, so they
    /// follow the color picker without one.
    /// </summary>
    internal sealed class RecoloredSprite : SignPage
    {
        const int BLOCK = 4;

        public readonly SignSprite Sprite;
        public readonly int Rgb;

        public RecoloredSprite(SignSprite sprite, int rgb)
        {
            Sprite = sprite;
            Rgb = rgb;
        }

        public int Width
        {
            get { return SignSpriteTexture.Padded(Sprite.Width); }
        }

        public int Height
        {
            get { return SignSpriteTexture.Padded(Sprite.Height); }
        }

        public override string Key
        {
            get { return "color|" + Sprite.Name + "|" + Rgb.ToString("X6"); }
        }

        public override string Description
        {
            get { return "sprite " + Sprite.Name + " in color " + Rgb.ToString("X6"); }
        }

        // Every design makes its own instance; the same sprite and color are one page.
        public override bool Equals(object other)
        {
            var page = other as RecoloredSprite;
            return page != null && page.Rgb == Rgb && page.Sprite.Name == Sprite.Name;
        }

        public override int GetHashCode()
        {
            return Key.GetHashCode();
        }

        /// <summary>
        /// Recolors a pixel (0..255 a channel). It counts as a mix of the main color and a gray, and only the main
        /// color's share changes: dirt, and the soft edges to black and white, stay as they were drawn.
        /// </summary>
        public void Recolor(Color main, ref float r, ref float g, ref float b)
        {
            int mainMin = Math.Min(main.R, Math.Min(main.G, main.B));
            int mainRange = Math.Max(main.R, Math.Max(main.G, main.B)) - mainMin;
            if (mainRange == 0)
                return;
            float min = Math.Min(r, Math.Min(g, b));
            float share = (Math.Max(r, Math.Max(g, b)) - min) / mainRange;
            float gray = Math.Max(0f, min - share * mainMin);
            r = Math.Min(255f, gray + share * ((Rgb >> 16) & 0xFF));
            g = Math.Min(255f, gray + share * ((Rgb >> 8) & 0xFF));
            b = Math.Min(255f, gray + share * (Rgb & 0xFF));
        }

        /// <summary>
        /// The color most of a picture's colorful pixels have (RGBA, a part of it): the mean of the fullest cell of a
        /// coarse color histogram. Black when it has none.
        /// </summary>
        public static Color MainColor(byte[] rgba, int pictureWidth, int left, int top, int width, int height)
        {
            const int STEP = 2, COLORFUL = 32, SHIFT = 4, CELLS = 16;
            var count = new int[CELLS * CELLS * CELLS];
            var sum = new int[count.Length * 3];
            int best = 0;
            for (int y = top; y < top + height; y += STEP)
            {
                for (int x = left; x < left + width; x += STEP)
                {
                    int o = (y * pictureWidth + x) * 4;
                    int r = rgba[o], g = rgba[o + 1], b = rgba[o + 2];
                    if (Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) < COLORFUL)
                        continue;
                    int cell = ((r >> SHIFT) * CELLS + (g >> SHIFT)) * CELLS + (b >> SHIFT);
                    sum[cell * 3] += r;
                    sum[cell * 3 + 1] += g;
                    sum[cell * 3 + 2] += b;
                    if (++count[cell] > count[best])
                        best = cell;
                }
            }
            int n = Math.Max(1, count[best]);
            return new Color(sum[best * 3] / n, sum[best * 3 + 1] / n, sum[best * 3 + 2] / n);
        }

        /// <summary>The texture's pixels: the sprite with its margin, coverage as alpha.</summary>
        public RawRgbaBitmap Load()
        {
            int left, top, width, height;
            byte[] color = DecodeSprite(SignAtlasMap.COLOR_TEXTURE, out left, out top, out width, out height);
            byte[] mask = DecodeSprite(SignAtlasMap.ALPHAMASK_TEXTURE, out left, out top, out width, out height);
            Color main = MainColor(color, width, left, top, Sprite.Width, Sprite.Height);
            var result = new RawRgbaBitmap(Width, Height);
            for (int y = 0; y < result.Height; y++)
            {
                int row = (top + Clamp(y - SignSpriteTexture.MARGIN, Sprite.Height)) * width;
                for (int x = 0; x < result.Width; x++)
                {
                    int from = (row + left + Clamp(x - SignSpriteTexture.MARGIN, Sprite.Width)) * 4;
                    float r = color[from], g = color[from + 1], b = color[from + 2];
                    Recolor(main, ref r, ref g, ref b);
                    result.SetPixel(x, y, (byte)(r + 0.5f), (byte)(g + 0.5f), (byte)(b + 0.5f), mask[from]);
                }
            }
            return result;
        }

        // Only the blocks the sprite lies in: decoding the whole atlas takes seconds. (left, top) is where the sprite
        // starts in them.
        byte[] DecodeSprite(string texture, out int left, out int top, out int width, out int height)
        {
            byte[] data;
            using (BinaryReader reader = MyAPIGateway.Utilities.ReadBinaryFileInModLocation(texture.Replace('\\', '/'), SignAtlasMap.Mod))
                data = RuntimeMwmBuilder.ReadAllBytes(reader);
            DdsDecoder.DdsInfo dds;
            string failure;
            int blockBytes;
            if (!DdsDecoder.TryReadInfo(data, out dds, out failure))
                throw new NotSupportedException(failure);
            if (!DdsDecoder.TryGetMipByteCount(dds, BLOCK, BLOCK, out blockBytes))
                throw new NotSupportedException("Unknown block size.");
            int column = Sprite.X / BLOCK, row = Sprite.Y / BLOCK;
            int columns = (Sprite.X + Sprite.Width + BLOCK - 1) / BLOCK - column;
            int rows = (Sprite.Y + Sprite.Height + BLOCK - 1) / BLOCK - row;
            int pitch = (dds.Width + BLOCK - 1) / BLOCK * blockBytes;
            var blocks = new byte[columns * rows * blockBytes];
            for (int i = 0; i < rows; i++)
                Buffer.BlockCopy(data, dds.DataOffset + (row + i) * pitch + column * blockBytes, blocks,
                    i * columns * blockBytes, columns * blockBytes);
            left = Sprite.X - column * BLOCK;
            top = Sprite.Y - row * BLOCK;
            width = columns * BLOCK;
            height = rows * BLOCK;
            var pixels = new byte[width * height * 4];
            if (!DdsDecoder.TryDecodeMip(blocks, 0, dds, width, height, pixels, width * 4, out failure))
                throw new NotSupportedException(failure);
            return pixels;
        }

        static int Clamp(int value, int size)
        {
            return Math.Max(0, Math.Min(size - 1, value));
        }
    }
}
