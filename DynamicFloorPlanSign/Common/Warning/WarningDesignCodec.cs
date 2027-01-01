using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Sandbox.ModAPI;

namespace DynamicFloorPlanSign.Common.Warning
{
    /// <summary>
    /// Reads, normalizes and writes warning sign designs (<see cref="WarningDesignXml"/>). Normalizing keeps only
    /// what the atlas can draw: known sprites of the right kind, known fonts and their characters, clamped geometry,
    /// "#RRGGBB" colors, at most <see cref="MAX_LAYERS"/> layers in <see cref="MAX_SERIALIZED_LENGTH"/> characters.
    /// </summary>
    internal static class WarningDesignCodec
    {
        public const int MAX_LAYERS = 48;
        public const int MAX_SERIALIZED_LENGTH = 8192;
        public const int MAX_TEXT_LENGTH = 48;
        public const float MIN_TRACKING = -0.5f;
        public const float MAX_TRACKING = 2f;
        public const float MIN_SCALE = 0.2f;
        public const float MAX_SCALE = 5f;
        public const int MAX_GROUP = 999;
        // The floor plan face is 11924 x 2002 tenths of a millimetre.
        const int MAX_DESIGN_SIZE = 16384;
        const string ROOT = "<SignRecipe";

        public static bool IsDesign(string text)
        {
            if (text == null)
                return false;
            string start = text.TrimStart();
            return start.StartsWith("<?xml", StringComparison.Ordinal) && start.IndexOf(ROOT, StringComparison.Ordinal) >= 0 ||
                   start.StartsWith(ROOT, StringComparison.Ordinal);
        }

        /// <summary>The design in <paramref name="input"/>, normalized for a face of the given size; null when nothing is left.</summary>
        public static WarningDesignXml Parse(string input, int faceWidth, int faceHeight)
        {
            if (!IsDesign(input))
                return null;
            WarningDesignXml design;
            try
            {
                design = MyAPIGateway.Utilities.SerializeFromXML<WarningDesignXml>(input);
            }
            catch (Exception)
            {
                return null;
            }
            if (design == null)
                return null;
            Normalize(design, faceWidth, faceHeight);
            return design.Layers.Count == 0 ? null : design;
        }

        /// <summary>The canonical stored form; empty when nothing is left to draw.</summary>
        public static string Normalize(string input, int faceWidth, int faceHeight)
        {
            WarningDesignXml design = Parse(input, faceWidth, faceHeight);
            return design == null ? string.Empty : Serialize(design);
        }

        /// <summary>
        /// A design drawn in the atlas's orientation (the vanilla recipes) turned upright for a face whose atlas
        /// rectangle is turned <paramref name="turn"/> degrees counter-clockwise: each layer keeps its size, its center
        /// goes where the turn puts it and its rotation loses the turn (the recipes' sideways text comes out level).
        /// </summary>
        public static void TurnUpright(WarningDesignXml design, int turn)
        {
            turn = NormalizeAngle(turn);
            if (design == null || turn == 0)
                return;
            float atlasW = design.Width, atlasH = design.Height;
            bool quarter = turn == 90 || turn == 270;
            int w = quarter ? design.Height : design.Width, h = quarter ? design.Width : design.Height;
            foreach (WarningLayerXml layer in design.Layers)
            {
                float lw, lh;
                LayerSize(layer, out lw, out lh);
                float s, t;
                WarningSignInfo.Unturn(turn, (layer.X + lw / 2f) / atlasW, (layer.Y + lh / 2f) / atlasH, out s, out t);
                layer.X = (int)Math.Round(s * w - lw / 2f);
                layer.Y = (int)Math.Round(t * h - lh / 2f);
                layer.Rotation = NormalizeAngle(layer.Rotation - turn);
            }
            design.Width = w;
            design.Height = h;
        }

        /// <summary>
        /// Adds <paramref name="degrees"/> (quarter turns) to the design's turn on its plate. What belongs to the plate
        /// (the base, a floor plan's frame) stays where it is on it; every other layer stays upright, its center at the
        /// same share of the design's new width and height.
        /// </summary>
        public static void TurnOnPlate(WarningDesignXml design, int degrees)
        {
            degrees = NormalizeAngle(degrees);
            if (design == null || degrees == 0)
                return;
            var plate = new WarningDesignXml { Width = design.Width, Height = design.Height };
            var upright = new List<WarningLayerXml>();
            for (int i = 0; i < design.Layers.Count; i++)
                (IsPlateLayer(design.Layers[i], i) ? plate.Layers : upright).Add(design.Layers[i]);
            TurnUpright(plate, degrees);
            float sx = plate.Width / (float)design.Width, sy = plate.Height / (float)design.Height;
            foreach (WarningLayerXml layer in upright)
            {
                float lw, lh;
                LayerSize(layer, out lw, out lh);
                layer.X = (int)Math.Round((layer.X + lw / 2f) * sx - lw / 2f);
                layer.Y = (int)Math.Round((layer.Y + lh / 2f) * sy - lh / 2f);
            }
            design.Width = plate.Width;
            design.Height = plate.Height;
            design.Turn = NormalizeAngle(design.Turn + degrees);
        }

        static bool IsPlateLayer(WarningLayerXml layer, int index)
        {
            var image = layer as WarningImageLayerXml;
            var mask = layer as WarningMaskLayerXml;
            string sprite = image != null ? image.Sprite : mask != null ? mask.Sprite : null;
            return sprite != null && (sprite == FloorPlanFace.FRAME_SPRITE ||
                                      index == 0 && sprite.StartsWith("Bases/", StringComparison.Ordinal));
        }

        static void LayerSize(WarningLayerXml layer, out float width, out float height)
        {
            width = layer.Width;
            height = layer.Height;
            if (width > 0 && height > 0)
                return;
            string name = layer is WarningImageLayerXml ? ((WarningImageLayerXml)layer).Sprite
                : layer is WarningMaskLayerXml ? ((WarningMaskLayerXml)layer).Sprite : null;
            SignSprite sprite;
            if (name != null && SignAtlasMap.TryGetSprite(name, out sprite))
            {
                width = sprite.Width;
                height = sprite.Height;
            }
        }

        public static string Serialize(WarningDesignXml design)
        {
            return MyAPIGateway.Utilities.SerializeToXML(design);
        }

        public static void Normalize(WarningDesignXml design, int faceWidth, int faceHeight)
        {
            design.Source = null;
            design.Name = null;
            design.Turn = NormalizeAngle((int)Math.Round(NormalizeAngle(design.Turn) / 90.0) * 90);
            // A design keeps the size it was made for: a template copied to another sign is stretched to its face.
            if (design.Width <= 0 || design.Height <= 0)
            {
                bool quarter = design.Turn == 90 || design.Turn == 270;
                design.Width = quarter ? faceHeight : faceWidth;
                design.Height = quarter ? faceWidth : faceHeight;
            }
            design.Width = Clamp(design.Width, 16, MAX_DESIGN_SIZE);
            design.Height = Clamp(design.Height, 16, MAX_DESIGN_SIZE);
            int w = design.Width, h = design.Height;

            List<WarningLayerXml> layers = design.Layers;
            for (int i = layers.Count - 1; i >= 0; i--)
            {
                if (!NormalizeLayer(layers[i], w, h))
                    layers.RemoveAt(i);
            }
            if (layers.Count > MAX_LAYERS)
                layers.RemoveRange(MAX_LAYERS, layers.Count - MAX_LAYERS);
            while (layers.Count > 0 && Serialize(design).Length > MAX_SERIALIZED_LENGTH)
                layers.RemoveAt(layers.Count - 1);
        }

        static bool NormalizeLayer(WarningLayerXml layer, int w, int h)
        {
            if (layer == null)
                return false;
            layer.X = Clamp(layer.X, -w, 2 * w);
            layer.Y = Clamp(layer.Y, -h, 2 * h);
            layer.Rotation = NormalizeAngle(layer.Rotation);
            layer.Group = Clamp(layer.Group, 0, MAX_GROUP);
            int maxSide = 4 * Math.Max(w, h);

            var image = layer as WarningImageLayerXml;
            if (image != null)
            {
                SignSprite sprite;
                if (!SignAtlasMap.TryGetSprite(image.Sprite, out sprite) || sprite.Kind != SignSpriteKind.Color)
                    return false;
                int rgb;
                image.Color = CanRecolor(image.Sprite) && TryParseColor(image.Color, out rgb) ? FormatColor(rgb) : null;
                NormalizeSpriteSize(layer, maxSide);
                return true;
            }

            var mask = layer as WarningMaskLayerXml;
            if (mask != null)
            {
                SignSprite sprite;
                if (!SignAtlasMap.TryGetSprite(mask.Sprite, out sprite) || sprite.Kind != SignSpriteKind.Mask)
                    return false;
                mask.Color = NormalizeColor(mask.Color);
                NormalizeSpriteSize(layer, maxSide);
                return true;
            }

            var rect = layer as WarningRectLayerXml;
            if (rect != null)
            {
                rect.Color = NormalizeColor(rect.Color);
                rect.Width = Clamp(rect.Width, 1, maxSide);
                rect.Height = Clamp(rect.Height, 1, maxSide);
                rect.Radius = Round2(Clamp(rect.Radius, 0f, Math.Min(rect.Width, rect.Height) / 2f));
                return true;
            }

            var text = layer as WarningTextLayerXml;
            if (text != null)
            {
                if (!Enum.IsDefined(typeof(WarningTextAlign), text.Align))
                    text.Align = WarningTextAlign.Center;
                SignAtlasFont font;
                if (SignAtlasMap.TryGetFont(text.Font, out font))
                {
                    text.Text = NormalizeText(text.Text, font);
                    text.Color = NormalizeColor(text.Color);
                }
                else if (SignFontTextLayout.IsSignFont(text.Font))
                {
                    // The classic label's rules: uppercase, the sign fonts' characters, [font] spans, one line.
                    if (string.Equals(text.Font, SignFontTextLayout.DEFAULT_FONT, StringComparison.OrdinalIgnoreCase))
                        text.Font = SignFontTextLayout.DEFAULT_FONT;
                    text.Text = SignTextRules.NormalizeLine(text.Text);
                    // No color: the fonts' own ink, as the classic labels draw.
                    text.Color = string.IsNullOrEmpty(text.Color) ? null : NormalizeColor(text.Color);
                }
                else
                {
                    return false;
                }
                if (text.Text.Length == 0)
                    return false;
                text.Width = Clamp(text.Width, 1, maxSide);
                text.Height = Clamp(text.Height, 1, maxSide);
                text.Tracking = Round6(Clamp(text.Tracking, MIN_TRACKING, MAX_TRACKING));
                text.Scale = Round4(text.Scale <= 0f ? 1f : Clamp(text.Scale, MIN_SCALE, MAX_SCALE));
                return true;
            }
            return false;
        }

        /// <summary>Whether a color sprite is a base with a main color to replace: the white plates have none.</summary>
        public static bool CanRecolor(string sprite)
        {
            return sprite != null && sprite.StartsWith("Bases/", StringComparison.Ordinal) &&
                   !sprite.StartsWith("Bases/WhitePlate", StringComparison.Ordinal);
        }

        // 0 keeps the sprite's own size (the templates); a size given keeps both sides in range.
        static void NormalizeSpriteSize(WarningLayerXml layer, int maxSide)
        {
            if (layer.Width <= 0 || layer.Height <= 0)
            {
                layer.Width = 0;
                layer.Height = 0;
                return;
            }
            layer.Width = Clamp(layer.Width, 1, maxSide);
            layer.Height = Clamp(layer.Height, 1, maxSide);
        }

        /// <summary>One line: the characters the font has (a space for whitespace), at most <see cref="MAX_TEXT_LENGTH"/>.</summary>
        public static string NormalizeText(string input, SignAtlasFont font)
        {
            if (string.IsNullOrWhiteSpace(input))
                return string.Empty;
            var result = new StringBuilder(Math.Min(input.Length, MAX_TEXT_LENGTH));
            for (int i = 0; i < input.Length && result.Length < MAX_TEXT_LENGTH; i++)
            {
                char c = input[i];
                if (char.IsWhiteSpace(c))
                    c = ' ';
                if (c == ' ' || font.Glyphs.ContainsKey(c))
                    result.Append(c);
            }
            return result.ToString().Trim();
        }

        /// <summary>"#RRGGBB" uppercase; anything else is white.</summary>
        public static string NormalizeColor(string color)
        {
            int rgb;
            return TryParseColor(color, out rgb) ? FormatColor(rgb) : "#FFFFFF";
        }

        public static bool TryParseColor(string color, out int rgb)
        {
            rgb = 0;
            if (string.IsNullOrEmpty(color))
                return false;
            string value = color.Trim();
            if (value.StartsWith("#", StringComparison.Ordinal))
                value = value.Substring(1);
            return value.Length == 6 &&
                   int.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgb);
        }

        public static string FormatColor(int rgb)
        {
            return "#" + (rgb & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture);
        }

        static int NormalizeAngle(int degrees)
        {
            degrees %= 360;
            return degrees < 0 ? degrees + 360 : degrees;
        }

        static int Clamp(int value, int min, int max)
        {
            return value < min ? min : value > max ? max : value;
        }

        static float Clamp(float value, float min, float max)
        {
            if (float.IsNaN(value))
                return min;
            return value < min ? min : value > max ? max : value;
        }

        static float Round2(float value)
        {
            return (float)Math.Round(value, 2);
        }

        static float Round6(float value)
        {
            return (float)Math.Round(value, 6);
        }

        static float Round4(float value)
        {
            return (float)Math.Round(value, 4);
        }
    }
}
