using System;
using System.Collections.Generic;
using Acrux.Core;
using Acrux.Core.Invalidation;
using Acrux.Rendering;
using Acrux.ScreenSpace;
using Adk.Mvvm;
using DynamicFloorPlanSign.Common.Warning;
using VRageMath;

namespace DynamicFloorPlanSign.Client.Editor
{
    /// <summary>A sprite in a list (the sprite combo box): its atlas name and its display name.</summary>
    public sealed class SpriteOption : ObservableObject
    {
        public string Sprite { get; set; }
        public string Name { get; set; }

        public override string ToString()
        {
            return Name;
        }
    }

    /// <summary>
    /// A sprite's thumbnail, as RoadCrafter's voxel material thumbnails: painted once from the decoded sign atlas
    /// or the mod sprite's picture (<see cref="SignAtlasPixels"/>) into a small generated texture, the sprite fitted in a square with its
    /// proportions kept (mask sprites in white, color sprites in their colors). Game thread.
    /// </summary>
    internal static class SpriteThumbnails
    {
        // A power of two: the toolkit rounds a generated texture's longer side up to one (Direct3D 11 needs it).
        const int SIZE = 64;
        static readonly Dictionary<string, DynamicMapTexture> Textures = new Dictionary<string, DynamicMapTexture>(StringComparer.Ordinal);
        static readonly HashSet<string> Unavailable = new HashSet<string>(StringComparer.Ordinal);
        static readonly List<Action> Waiters = new List<Action>();
        static int _next;

        /// <summary>
        /// The sprite's thumbnail; null while its texture is still decoding (<paramref name="onReady"/> runs once it is)
        /// or when the sprite has none.
        /// </summary>
        public static DynamicMapTexture Get(string sprite, Action onReady)
        {
            if (string.IsNullOrEmpty(sprite) || Unavailable.Contains(sprite))
                return null;
            DynamicMapTexture texture;
            if (Textures.TryGetValue(sprite, out texture))
                return texture.IsAvailable ? texture : null;
            SignSprite info;
            SignSpriteTexture page = SignAtlasMap.TryGetSprite(sprite, out info) ? info.Texture : null;
            SignAtlasPixels atlas;
            if (!(page != null
                    ? SignAtlasPixels.TryGetPage(page, OnAtlasReady, out atlas)
                    : SignAtlasPixels.TryGet(OnAtlasReady, out atlas)))
            {
                if (page != null && SignAtlasPixels.PageFailed(page))
                {
                    Unavailable.Add(sprite);
                    return null;
                }
                if (onReady != null && !Waiters.Contains(onReady))
                    Waiters.Add(onReady);
                return null;
            }
            texture = Paint(sprite, atlas);
            if (texture == null)
            {
                Unavailable.Add(sprite);
                return null;
            }
            Textures[sprite] = texture;
            return texture;
        }

        static void OnAtlasReady()
        {
            var waiters = new List<Action>(Waiters);
            Waiters.Clear();
            foreach (Action waiter in waiters)
                waiter();
        }

        public static void Clear()
        {
            foreach (DynamicMapTexture texture in Textures.Values)
                texture.Dispose();
            Textures.Clear();
            Unavailable.Clear();
            Waiters.Clear();
        }

        static DynamicMapTexture Paint(string sprite, SignAtlasPixels atlas)
        {
            SignSprite info;
            if (!SignAtlasMap.TryGetSprite(sprite, out info) || info.Width <= 0 || info.Height <= 0)
                return null;
            var texture = new DynamicMapTexture("DynamicFloorPlanSign_SpriteThumb_" + (_next++), new Vector2I(SIZE, SIZE));
            if (!texture.IsAvailable || texture.Size.X != SIZE || texture.Size.Y != SIZE)
            {
                texture.Dispose();
                return null;
            }
            // Fitted in the square, centered; each pixel the average of a few atlas samples.
            float scale = Math.Max(info.Width, info.Height) / (float)(SIZE - 2);
            float offsetX = (SIZE - info.Width / scale) * 0.5f, offsetY = (SIZE - info.Height / scale) * 0.5f;
            bool mask = info.Kind == SignSpriteKind.Mask;
            var pixels = new byte[SIZE * SIZE * 4];
            const int SAMPLES = 3;
            for (int y = 0; y < SIZE; y++)
            {
                for (int x = 0; x < SIZE; x++)
                {
                    float r = 0f, g = 0f, b = 0f, a = 0f;
                    for (int sy = 0; sy < SAMPLES; sy++)
                    {
                        for (int sx = 0; sx < SAMPLES; sx++)
                        {
                            float px = (x + (sx + 0.5f) / SAMPLES - offsetX) * scale;
                            float py = (y + (sy + 0.5f) / SAMPLES - offsetY) * scale;
                            if (px < 0f || py < 0f || px > info.Width || py > info.Height)
                                continue;
                            float cr, cg, cb, ca;
                            atlas.Sample((info.X + px) / atlas.Width, (info.Y + py) / atlas.Height, out cr, out cg, out cb, out ca);
                            if (mask)
                                cr = cg = cb = 255f;
                            r += cr * ca;
                            g += cg * ca;
                            b += cb * ca;
                            a += ca;
                        }
                    }
                    int n = SAMPLES * SAMPLES;
                    int o = (y * SIZE + x) * 4;
                    // Premultiplied, as generated textures are drawn.
                    pixels[o] = ToByte(r / 255f / n);
                    pixels[o + 1] = ToByte(g / 255f / n);
                    pixels[o + 2] = ToByte(b / 255f / n);
                    pixels[o + 3] = ToByte(a / n);
                }
            }
            if (!texture.UploadPixels(pixels))
            {
                texture.Dispose();
                return null;
            }
            return texture;
        }

        static byte ToByte(float value)
        {
            return value <= 0f ? (byte)0 : value >= 255f ? (byte)255 : (byte)(value + 0.5f);
        }
    }

    /// <summary>A sprite's thumbnail (<see cref="SpriteThumbnails"/>), <see cref="Size"/> pixels square.</summary>
    public sealed class SpriteThumbnail : VisualElement
    {
        string _sprite;
        float _size = 20f;

        public SpriteThumbnail()
        {
            VerticalAlignment = VerticalAlignment.Center;
            HorizontalAlignment = HorizontalAlignment.Left;
            Width = Height = _size;
        }

        /// <summary>The sprite's atlas name; empty shows nothing.</summary>
        public string Sprite
        {
            get { return _sprite; }
            set
            {
                if (string.Equals(_sprite, value, StringComparison.Ordinal))
                    return;
                _sprite = value;
                Invalidate(UiInvalidation.Render);
            }
        }

        /// <summary>Side length in pixels.</summary>
        public float Size
        {
            get { return _size; }
            set
            {
                if (Math.Abs(_size - value) < 0.001f)
                    return;
                _size = value;
                Width = Height = value;
            }
        }

        protected override void DrawSelf(RenderContext context)
        {
            DynamicMapTexture texture = SpriteThumbnails.Get(_sprite, () => Invalidate(UiInvalidation.Render));
            if (texture != null && texture.Texture != null && texture.Texture.IsValid)
                context.Texture(texture.Texture.MaterialId, Bounds, Color.White);
        }
    }
}
