using System;

namespace DynamicFloorPlanSign.Client.Rendering
{
    /// <summary>
    /// Writes coverage as a BC4 DDS, the format of the vanilla alphamasks. A typeless format must not be used: the game
    /// makes the texture's view without naming a format, which Direct3D on Windows refuses (DXVK does not), and a mask
    /// that fails to load cuts nothing. BC7 UNORM would load, but as sRGB, which moves the edge the game cuts at.
    /// </summary>
    internal static class AlphamaskDds
    {
        const int HEADER_BYTES = 128;
        const int BLOCK_BYTES = 8;

        public static byte[] Encode(byte[] mask, int width, int height)
        {
            int mips = 1;
            while (Math.Max(width, height) >> mips > 0)
                mips++;
            int length = HEADER_BYTES;
            for (int i = 0; i < mips; i++)
                length += Blocks(Math.Max(1, width >> i)) * Blocks(Math.Max(1, height >> i)) * BLOCK_BYTES;

            var dds = new byte[length];
            WriteHeader(dds, width, height, mips);
            int offset = HEADER_BYTES;
            // The placeholder mips stay zero, which decodes as an empty mask.
            int drawn = Math.Max(1, mips - PlaceholderMips(width, height, mips));
            for (int i = 0; i < drawn; i++)
            {
                if (i > 0)
                    mask = Halve(mask, ref width, ref height);
                for (int y = 0; y < height; y += 4)
                {
                    for (int x = 0; x < width; x += 4)
                    {
                        WriteBlock(mask, width, height, x, y, dds, offset);
                        offset += BLOCK_BYTES;
                    }
                }
            }
            return dds;
        }

        // Until a texture has streamed in, the game draws the smaller half of its mips (MyFileTexture's low mip cache).
        // A mask that coarse cuts blobs out of the sign; an empty one shows the bare plate. From a distance, those mips
        // are only sampled where a whole symbol is a few pixels wide.
        static int PlaceholderMips(int width, int height, int mips)
        {
            int cached = Math.Max(mips / 2, 3);
            if (width >> Math.Max(0, mips - cached) < 4 || height >> Math.Max(0, mips - cached) < 4)
                cached++;
            return cached;
        }

        static int Blocks(int side)
        {
            return (side + 3) / 4;
        }

        static void WriteHeader(byte[] dds, int width, int height, int mips)
        {
            WriteInt(dds, 0, 0x20534444); // "DDS "
            WriteInt(dds, 4, 124);
            WriteInt(dds, 8, 0x000A1007); // caps, height, width, pixel format, mip count, linear size
            WriteInt(dds, 12, height);
            WriteInt(dds, 16, width);
            WriteInt(dds, 20, Blocks(width) * Blocks(height) * BLOCK_BYTES);
            WriteInt(dds, 28, mips);
            WriteInt(dds, 76, 32);
            WriteInt(dds, 80, 4); // FourCC
            WriteInt(dds, 84, 0x55344342); // "BC4U"
            WriteInt(dds, 108, 0x00401008); // complex, texture, mipmap
        }

        static void WriteInt(byte[] data, int offset, int value)
        {
            for (int i = 0; i < 4; i++)
                data[offset + i] = (byte)(value >> (8 * i));
        }

        static byte[] Halve(byte[] mask, ref int width, ref int height)
        {
            int w = Math.Max(1, width / 2), h = Math.Max(1, height / 2);
            var result = new byte[w * h];
            for (int y = 0; y < h; y++)
            {
                int row0 = y * 2 * width, row1 = Math.Min(height - 1, y * 2 + 1) * width;
                for (int x = 0; x < w; x++)
                {
                    int x0 = x * 2, x1 = Math.Min(width - 1, x * 2 + 1);
                    result[y * w + x] = (byte)((mask[row0 + x0] + mask[row0 + x1] + mask[row1 + x0] + mask[row1 + x1] + 2) / 4);
                }
            }
            width = w;
            height = h;
            return result;
        }

        static void WriteBlock(byte[] mask, int width, int height, int left, int top, byte[] dds, int offset)
        {
            int min = 255, max = 0;
            for (int i = 0; i < 16; i++)
            {
                int value = Texel(mask, width, height, left, top, i);
                min = Math.Min(min, value);
                max = Math.Max(max, value);
            }
            dds[offset] = (byte)max;
            dds[offset + 1] = (byte)min;
            if (max == min)
                return;

            ulong indices = 0;
            int range = max - min;
            for (int i = 0; i < 16; i++)
            {
                int step = ((max - Texel(mask, width, height, left, top, i)) * 14 + range) / (range * 2);
                // The end values have codes 0 and 1, the six between them 2 to 7.
                int code = step == 0 ? 0 : step == 7 ? 1 : step + 1;
                indices |= (ulong)code << (3 * i);
            }
            for (int i = 0; i < 6; i++)
                dds[offset + 2 + i] = (byte)(indices >> (8 * i));
        }

        static int Texel(byte[] mask, int width, int height, int left, int top, int index)
        {
            return mask[Math.Min(height - 1, top + index / 4) * width + Math.Min(width - 1, left + index % 4)];
        }
    }
}
