using System;
using System.Collections.Generic;
using System.IO;
using Adk.Image;
using Adk.Image.Dds;
using DynamicFloorPlanSign.Client.Rendering;
using DynamicFloorPlanSign.Common;
using DynamicFloorPlanSign.Common.Fonts;
using DynamicFloorPlanSign.Common.Warning;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Utils;
using VRageMath;

namespace DynamicFloorPlanSign.Client.Editor
{
    /// <summary>
    /// A texture a sign samples, as pixels for the editor's previews: straight RGBA (not premultiplied), decoded once
    /// per session on a background thread. The sign atlas (its colors with its alphamask's coverage as alpha), the
    /// vanilla WarningSignsEaster atlas the native letters come from (likewise), sign font pages (white, their
    /// generated coverage as alpha), and mod sprites' pictures. <see cref="TryGet"/> calls back on the game thread when one is ready.
    /// </summary>
    internal sealed class SignAtlasPixels
    {
        const string ATLAS = "atlas";
        const string VANILLA = "vanilla";

        public readonly byte[] Rgba;
        public readonly int Width;
        public readonly int Height;
        readonly Dictionary<string, Color> _mainColors = new Dictionary<string, Color>(StringComparer.Ordinal);

        SignAtlasPixels(byte[] rgba, int width, int height)
        {
            Rgba = rgba;
            Width = width;
            Height = height;
        }

        sealed class State
        {
            public SignAtlasPixels Pixels;
            public bool Loading, Failed;
            public readonly List<Action> Waiters = new List<Action>();
        }

        static readonly Dictionary<string, State> States = new Dictionary<string, State>(StringComparer.Ordinal);

        /// <summary>The sign atlas when decoded; otherwise starts decoding and calls <paramref name="onReady"/> when done.</summary>
        public static bool TryGet(Action onReady, out SignAtlasPixels pixels)
        {
            return TryGet(ATLAS, DecodeAtlas, onReady, out pixels);
        }

        /// <summary>The vanilla WarningSignsEaster atlas (the native letters' texture).</summary>
        public static bool TryGetVanilla(Action onReady, out SignAtlasPixels pixels)
        {
            return TryGet(VANILLA, DecodeVanilla, onReady, out pixels);
        }

        /// <summary>A sign font page's coverage, or a mod sprite's picture.</summary>
        public static bool TryGetPage(SignPage page, Action onReady, out SignAtlasPixels pixels)
        {
            var sprite = page as SignSpriteTexture;
            if (sprite != null)
                return TryGet(PageKey(page), () => DecodeSprite(sprite), onReady, out pixels);
            var source = new FontPageMask((SignFontBitmap)page);
            return TryGet(PageKey(page), () => DecodeCoverage(source), onReady, out pixels);
        }

        static string PageKey(SignPage page)
        {
            var font = page as SignFontBitmap;
            return "page:" + (font != null ? new FontPageMask(font).Key : page.Key);
        }

        /// <summary>True once a texture's decoding has failed (it stays unavailable for the session).</summary>
        public static bool AtlasFailed
        {
            get { return Failed(ATLAS); }
        }

        public static bool VanillaFailed
        {
            get { return Failed(VANILLA); }
        }

        public static bool PageFailed(SignPage page)
        {
            return Failed(PageKey(page));
        }

        static bool Failed(string key)
        {
            State state;
            return States.TryGetValue(key, out state) && state.Failed;
        }

        static bool TryGet(string key, Func<SignAtlasPixels> decode, Action onReady, out SignAtlasPixels pixels)
        {
            State state;
            if (!States.TryGetValue(key, out state))
            {
                state = new State();
                States[key] = state;
            }
            pixels = state.Pixels;
            if (pixels != null)
                return true;
            if (state.Failed)
                return false;
            if (onReady != null)
                state.Waiters.Add(onReady);
            if (state.Loading)
                return false;
            state.Loading = true;
            SignAtlasPixels result = null;
            Exception error = null;
            MyAPIGateway.Parallel.StartBackground(() =>
            {
                try
                {
                    result = decode();
                }
                catch (Exception e)
                {
                    error = e;
                }
            }, () =>
            {
                state.Loading = false;
                if (error != null || result == null)
                {
                    state.Failed = true;
                    MyLog.Default.WriteLineAndConsole("DynamicFloorPlanSign: preview texture '" + key +
                                                      "' could not be decoded: " + error);
                }
                state.Pixels = result;
                var waiters = new List<Action>(state.Waiters);
                state.Waiters.Clear();
                for (int i = 0; i < waiters.Count; i++)
                {
                    try
                    {
                        waiters[i]();
                    }
                    catch (Exception e)
                    {
                        MyLog.Default.WriteLineAndConsole("DynamicFloorPlanSign: preview texture callback failed: " + e);
                    }
                }
            });
            return false;
        }

        public static void Clear()
        {
            States.Clear();
        }

        static SignAtlasPixels DecodeAtlas()
        {
            return DecodeAtlas(ReadMod(SignAtlasMap.COLOR_TEXTURE), ReadMod(SignAtlasMap.ALPHAMASK_TEXTURE));
        }

        static SignAtlasPixels DecodeAtlas(byte[] color, byte[] alphamask)
        {
            return Combine(DdsDecoder.Decode(color), DdsDecoder.Decode(alphamask));
        }

        // For design data: the Rider preview has no mod files to read the atlas from.
        internal static void SetAtlas(byte[] color, byte[] alphamask)
        {
            States[ATLAS] = new State { Pixels = DecodeAtlas(color, alphamask) };
        }

        static SignAtlasPixels DecodeVanilla()
        {
            return Combine(DdsDecoder.Decode(ReadGame(SignFontTextLayout.NATIVE_COLOR_METAL)),
                DdsDecoder.Decode(ReadGame(SignFontTextLayout.NATIVE_ALPHAMASK)));
        }

        // Colors from one texture, coverage (its red channel) from the other.
        static SignAtlasPixels Combine(RawRgbaBitmap color, RawRgbaBitmap mask)
        {
            if (color.Width != mask.Width || color.Height != mask.Height)
                throw new InvalidOperationException("The color and alphamask textures differ in size.");
            byte[] rgba = color.Pixels;
            byte[] coverage = mask.Pixels;
            for (int i = 3; i < rgba.Length; i += 4)
                rgba[i] = coverage[i - 3];
            return new SignAtlasPixels(rgba, color.Width, color.Height);
        }

        static SignAtlasPixels DecodeSprite(SignSpriteTexture sprite)
        {
            RawRgbaBitmap bitmap = SpritePixels.Load(sprite);
            return new SignAtlasPixels(bitmap.Pixels, bitmap.Width, bitmap.Height);
        }

        static SignAtlasPixels DecodeCoverage(MaskSource source)
        {
            int width, height;
            byte[] coverage = source.BuildCoverage(out width, out height);
            var rgba = new byte[width * height * 4];
            for (int i = 0; i < coverage.Length; i++)
            {
                rgba[i * 4] = rgba[i * 4 + 1] = rgba[i * 4 + 2] = 255;
                rgba[i * 4 + 3] = coverage[i];
            }
            return new SignAtlasPixels(rgba, width, height);
        }

        static byte[] ReadMod(string path)
        {
            BinaryReader reader = MyAPIGateway.Utilities.ReadBinaryFileInModLocation(path.Replace('\\', '/'), SignAtlasMap.Mod);
            if (reader == null)
                throw new FileNotFoundException("Sign atlas texture not found: " + path);
            using (reader)
                return RuntimeMwmBuilder.ReadAllBytes(reader);
        }

        static byte[] ReadGame(string path)
        {
            BinaryReader reader = MyAPIGateway.Utilities.ReadBinaryFileInGameContent(path);
            if (reader == null)
                throw new FileNotFoundException("Game texture not found: " + path);
            using (reader)
                return RuntimeMwmBuilder.ReadAllBytes(reader);
        }

        /// <summary>A sprite's main color, the one a recolored base replaces. Game thread.</summary>
        public Color MainColor(SignSprite sprite)
        {
            Color color;
            if (!_mainColors.TryGetValue(sprite.Name, out color))
            {
                color = RecoloredSprite.MainColor(Rgba, Width, sprite.X, sprite.Y, sprite.Width, sprite.Height);
                _mainColors[sprite.Name] = color;
            }
            return color;
        }

        /// <summary>Bilinear sample at texture coordinates (0..1): straight RGBA as 0..255 floats.</summary>
        public void Sample(float u, float v, out float r, out float g, out float b, out float a)
        {
            float x = u * Width - 0.5f, y = v * Height - 0.5f;
            int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
            float fx = x - x0, fy = y - y0;
            r = g = b = a = 0f;
            for (int j = 0; j < 2; j++)
            {
                int py = Clamp(y0 + j, Height);
                float wy = j == 0 ? 1f - fy : fy;
                for (int i = 0; i < 2; i++)
                {
                    int px = Clamp(x0 + i, Width);
                    float w = wy * (i == 0 ? 1f - fx : fx);
                    int o = (py * Width + px) * 4;
                    // Colors weighted by coverage, so transparent texels' colors do not bleed into edges.
                    float alpha = Rgba[o + 3] * w;
                    r += Rgba[o] * alpha;
                    g += Rgba[o + 1] * alpha;
                    b += Rgba[o + 2] * alpha;
                    a += alpha;
                }
            }
            if (a > 0f)
            {
                r /= a;
                g /= a;
                b /= a;
            }
        }

        static int Clamp(int value, int size)
        {
            return value < 0 ? 0 : value >= size ? size - 1 : value;
        }
    }

    /// <summary>
    /// What a design's quads look like, for the previews: each quad's color and coverage from the textures its material
    /// samples (<see cref="RuntimeMwmBuilder.WarningColorSource"/>, <see cref="RuntimeMwmBuilder.WarningMaskSource"/>).
    /// </summary>
    internal sealed class SignPixelSampler
    {
        // The classic labels' ink for mod fonts (GlyphTextures.ColorMetal).
        const float INK = 0f;

        readonly SignAtlasPixels _atlas;
        readonly SignAtlasPixels _vanilla;
        readonly Dictionary<SignPage, SignAtlasPixels> _pages;
        // Filled up front: the previews sample from several threads.
        readonly Dictionary<SignPage, Color> _mainColors = new Dictionary<SignPage, Color>();

        SignPixelSampler(SignAtlasPixels atlas, SignAtlasPixels vanilla, Dictionary<SignPage, SignAtlasPixels> pages)
        {
            _atlas = atlas;
            _vanilla = vanilla;
            _pages = pages;
        }

        /// <summary>
        /// A sampler for these quads once every texture they need is decoded; otherwise false, and
        /// <paramref name="onReady"/> runs when one finishes (call again then). Textures that fail are left out.
        /// </summary>
        public static bool TryCreate(List<RuntimeMwmBuilder.WarningQuad> quads, Action onReady, out SignPixelSampler sampler)
        {
            sampler = null;
            bool atlasNeeded = false, vanillaNeeded = false;
            var pages = new Dictionary<SignPage, SignAtlasPixels>();
            bool pending = false;
            for (int i = 0; quads != null && i < quads.Count; i++)
            {
                RuntimeMwmBuilder.WarningQuad q = quads[i];
                atlasNeeded |= q.Color == RuntimeMwmBuilder.WarningColorSource.Atlas || q.Mask == RuntimeMwmBuilder.WarningMaskSource.Atlas;
                vanillaNeeded |= q.Color == RuntimeMwmBuilder.WarningColorSource.Vanilla || q.Mask == RuntimeMwmBuilder.WarningMaskSource.Vanilla;
                if (q.Mask == RuntimeMwmBuilder.WarningMaskSource.Page && q.Page != null && !pages.ContainsKey(q.Page))
                {
                    SignAtlasPixels page;
                    if (SignAtlasPixels.TryGetPage(q.Page, onReady, out page))
                        pages[q.Page] = page;
                    else if (!SignAtlasPixels.PageFailed(q.Page))
                        pending = true;
                }
            }
            SignAtlasPixels atlas = null, vanilla = null;
            if (atlasNeeded && !SignAtlasPixels.TryGet(onReady, out atlas) && !SignAtlasPixels.AtlasFailed)
                pending = true;
            if (vanillaNeeded && !SignAtlasPixels.TryGetVanilla(onReady, out vanilla) && !SignAtlasPixels.VanillaFailed)
                pending = true;
            if (pending)
                return false;
            sampler = new SignPixelSampler(atlas, vanilla, pages);
            for (int i = 0; atlas != null && quads != null && i < quads.Count; i++)
            {
                var recolored = quads[i].Page as RecoloredSprite;
                if (recolored != null)
                    sampler._mainColors[recolored] = atlas.MainColor(recolored.Sprite);
            }
            return true;
        }

        /// <summary>The texture a quad's coverage comes from, or null when it is unavailable.</summary>
        public SignAtlasPixels MaskTexture(RuntimeMwmBuilder.WarningQuad q)
        {
            switch (q.Mask)
            {
                case RuntimeMwmBuilder.WarningMaskSource.Vanilla:
                    return _vanilla;
                case RuntimeMwmBuilder.WarningMaskSource.Page:
                    SignAtlasPixels page;
                    return q.Page != null && _pages.TryGetValue(q.Page, out page) ? page : null;
                default:
                    return _atlas;
            }
        }

        /// <summary>The quad at texture coordinates (u, v): straight color 0..255 and coverage 0..255. False when unavailable.</summary>
        public bool Sample(RuntimeMwmBuilder.WarningQuad q, float u, float v, out float r, out float g, out float b, out float a)
        {
            r = g = b = a = 0f;
            SignAtlasPixels mask = MaskTexture(q);
            if (mask == null)
                return false;
            mask.Sample(u, v, out r, out g, out b, out a);
            switch (q.Color)
            {
                case RuntimeMwmBuilder.WarningColorSource.Tint:
                    r = (q.Tint >> 16) & 0xFF;
                    g = (q.Tint >> 8) & 0xFF;
                    b = q.Tint & 0xFF;
                    break;
                case RuntimeMwmBuilder.WarningColorSource.Ink:
                    r = g = b = INK;
                    break;
                case RuntimeMwmBuilder.WarningColorSource.Vanilla:
                    if (_vanilla != null && mask != _vanilla)
                    {
                        float va;
                        _vanilla.Sample(u, v, out r, out g, out b, out va);
                    }
                    break;
                case RuntimeMwmBuilder.WarningColorSource.Atlas:
                    if (_atlas != null && mask != _atlas)
                    {
                        float aa;
                        _atlas.Sample(u, v, out r, out g, out b, out aa);
                    }
                    break;
            }
            var recolored = q.Page as RecoloredSprite;
            if (recolored != null && _atlas != null)
                recolored.Recolor(_mainColors[recolored], ref r, ref g, ref b);
            return true;
        }
    }
}
