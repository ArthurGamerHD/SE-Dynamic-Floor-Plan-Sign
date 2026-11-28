using System;
using System.Collections.Generic;

namespace DynamicFloorPlanSign.Common.Warning
{
    /// <summary>One glyph of a laid out line: its cell's box in the layer's box (before rotation) and its atlas cell.</summary>
    internal struct WarningGlyphQuad
    {
        public float X0, Y0, X1, Y1;
        public SignAtlasGlyph Glyph;
    }

    /// <summary>
    /// Lays a text layer out as compose_sign.py does: glyphs at the font's own size (advance and bearing, plus the
    /// tracking after each character), then the line's ink scaled to the box's height, squeezed along the line by the
    /// layer's scale and centered in the box. Glyph cells are the font's line height tall, so a quad reaches past the
    /// ink above and below; the cell's blank rows are transparent.
    /// </summary>
    internal static class WarningTextLayout
    {
        public static List<WarningGlyphQuad> Layout(WarningTextLayerXml layer, SignAtlasFont font)
        {
            var quads = new List<WarningGlyphQuad>();
            if (layer == null || font == null || string.IsNullOrEmpty(layer.Text) || layer.Width <= 0 || layer.Height <= 0)
                return quads;

            int height = font.LineHeight;
            float extra = layer.Tracking * height;
            float pen = 0f;
            float inkLeft = float.MaxValue, inkRight = float.MinValue;
            int inkTop = int.MaxValue, inkBottom = int.MinValue;
            var placed = new List<KeyValuePair<int, SignAtlasGlyph>>();
            for (int i = 0; i < layer.Text.Length; i++)
            {
                SignAtlasGlyph glyph;
                if (!font.Glyphs.TryGetValue(layer.Text[i], out glyph))
                {
                    pen += height / 3 + extra;
                    continue;
                }
                if (glyph.Width > 0)
                {
                    int left = (int)Math.Round(pen) + glyph.Lsb;
                    placed.Add(new KeyValuePair<int, SignAtlasGlyph>(left, glyph));
                    inkLeft = Math.Min(inkLeft, left);
                    inkRight = Math.Max(inkRight, left + glyph.Width);
                    inkTop = Math.Min(inkTop, glyph.InkTop);
                    inkBottom = Math.Max(inkBottom, glyph.InkBottom);
                }
                pen += glyph.Advance + extra;
            }
            if (placed.Count == 0 || inkBottom <= inkTop)
                return quads;

            float scaleY = layer.Height / (float)(inkBottom - inkTop);
            float squeeze = layer.Scale > 0f ? layer.Scale : 1f;
            float scaleX = scaleY * squeeze;
            float inkWidth = (inkRight - inkLeft) * scaleX;
            float offsetX = layer.Align == WarningTextAlign.Left ? 0f
                : layer.Align == WarningTextAlign.Right ? layer.Width - inkWidth
                : (layer.Width - inkWidth) / 2f;
            for (int i = 0; i < placed.Count; i++)
            {
                SignAtlasGlyph glyph = placed[i].Value;
                float x0 = offsetX + (placed[i].Key - inkLeft) * scaleX;
                float y0 = -inkTop * scaleY;
                quads.Add(new WarningGlyphQuad
                {
                    X0 = x0, Y0 = y0, X1 = x0 + glyph.Width * scaleX, Y1 = y0 + height * scaleY, Glyph = glyph
                });
            }
            return quads;
        }

        /// <summary>
        /// The tracking at which the text, at the box's height, fills the box's width (its ink), as the recipes are
        /// measured; for the editor when a line's box is resized.
        /// </summary>
        public static float FitTracking(WarningTextLayerXml layer, SignAtlasFont font)
        {
            if (layer == null || font == null || string.IsNullOrEmpty(layer.Text) || layer.Text.Length < 2)
                return 0f;
            var plain = (WarningTextLayerXml)layer.Clone();
            plain.Tracking = 0f;
            plain.Scale = 1f;
            List<WarningGlyphQuad> quads = Layout(plain, font);
            if (quads.Count == 0)
                return 0f;
            float plainWidth = InkWidth(quads);
            float scaleY = (quads[0].Y1 - quads[0].Y0) / font.LineHeight;
            float squeeze = layer.Scale > 0f ? layer.Scale : 1f;
            // Each of the len - 1 gaps grows by the tracking; ink width is linear in it.
            float target = layer.Width / (scaleY * squeeze);
            return (target - plainWidth / scaleY) / ((layer.Text.Length - 1) * font.LineHeight);
        }

        static float InkWidth(List<WarningGlyphQuad> quads)
        {
            float left = float.MaxValue, right = float.MinValue;
            for (int i = 0; i < quads.Count; i++)
            {
                left = Math.Min(left, quads[i].X0);
                right = Math.Max(right, quads[i].X1);
            }
            return right - left;
        }
    }
}
