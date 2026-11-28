using System;
using System.Collections.Generic;
using DynamicFloorPlanSign.Common.Fonts;

namespace DynamicFloorPlanSign.Common.Warning
{
    /// <summary>
    /// One quad of a sign-font line: its corners in the layer's box (design units, +Y down, before the layer's own
    /// rotation), its texture rectangle, and the bitmap it samples (null: the vanilla WarningSignsEaster atlas, the
    /// native letters' own texture).
    /// </summary>
    internal struct SignFontQuad
    {
        public float TopLeftX, TopLeftY, TopRightX, TopRightY, BottomLeftX, BottomLeftY, BottomRightX, BottomRightY;
        public float U0, V0, U1, V1;
        public SignFontBitmap Bitmap;
    }

    /// <summary>
    /// The classic floor plan label's line layout, moved here from the live mod's RuntimeMwmBuilder with its arithmetic
    /// unchanged, so a classic label converted to a design draws as the live mod drew it: every character at the box's
    /// height (glyph advance x height; a space 0.45 heights), the letter gap after each drawable character, all shrunk
    /// together when the line is wider than the box, aligned in it and centered vertically. '|' '/' '\' '+' '-' '='
    /// '_' are strokes of the native 'I', '&lt;' '&gt;' the native '^' turned. Works in the box's own frame with +Y up
    /// (as the live layout did in model metres) and hands back corners with +Y down.
    /// </summary>
    internal static class SignFontTextLayout
    {
        public const string DEFAULT_FONT = "Default";
        public const string NATIVE_ALPHAMASK = @"Textures\Models\Cubes\WarningSignsEaster_alphamask.dds";
        public const string NATIVE_COLOR_METAL = @"Textures\Models\Cubes\WarningSignsEaster_cm.dds";
        public const string NATIVE_NORMAL_GLOSS = @"Textures\Models\Cubes\WarningSignsEaster_ng.dds";
        public const string NATIVE_ADD_MAPS = @"Textures\Models\Cubes\WarningSignsEaster_add.dds";
        const float SPACE_ADVANCE = 0.45f;

        /// <summary>True for "Default" and for any registered sign font's name (a [font] tag name).</summary>
        public static bool IsSignFont(string font)
        {
            if (string.IsNullOrEmpty(font))
                return false;
            return string.Equals(font, DEFAULT_FONT, StringComparison.OrdinalIgnoreCase) || SignFonts.IsKnownFont(font);
        }

        /// <summary>Glyphs drawn from the vanilla sign atlas (the native letters), not a generated page.</summary>
        public static bool IsNative(SignFontGlyph g)
        {
            return g != null && g.Bitmap != null && !g.Bitmap.InMod &&
                   string.Equals(g.Bitmap.Path, NATIVE_ALPHAMASK, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The line's quads; empty when nothing draws. <paramref name="baseFont"/>: the layer's font.</summary>
        public static List<SignFontQuad> Layout(string text, string baseFont, float width, float height, float tracking,
            float squeeze, WarningTextAlign align)
        {
            var result = new List<SignFontQuad>();
            if (string.IsNullOrEmpty(text) || width <= 0f || height <= 0f)
                return result;
            string font0 = string.Equals(baseFont, DEFAULT_FONT, StringComparison.OrdinalIgnoreCase) ? null : baseFont;
            float squeezeX = squeeze > 0f ? squeeze : 1f;

            float maxHeight = height;
            float letterGap = tracking * height;
            float naturalWidth = 0f;
            int drawableCount = 0;
            string font = font0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (SkipFontTag(text, ref i, ref font, font0))
                    continue;
                if (c == ' ')
                {
                    naturalWidth += maxHeight * SPACE_ADVANCE * squeezeX;
                    continue;
                }
                float advance;
                if (!TryGetAdvance(c, font, out advance))
                    continue;
                naturalWidth += maxHeight * advance * squeezeX;
                drawableCount++;
            }
            if (drawableCount > 1)
                naturalWidth += letterGap * (drawableCount - 1);
            if (drawableCount == 0)
                return result;

            float layoutMin = 0f, layoutMax = width;
            float availableWidth = layoutMax - layoutMin;
            float scale = naturalWidth > availableWidth ? availableWidth / naturalWidth : 1f;
            float lineHeight = maxHeight * scale;
            float gap = letterGap * scale;

            float totalWidth = 0f;
            drawableCount = 0;
            font = font0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (SkipFontTag(text, ref i, ref font, font0))
                    continue;
                if (c == ' ')
                {
                    totalWidth += lineHeight * SPACE_ADVANCE * squeezeX;
                    continue;
                }
                float advance;
                if (!TryGetAdvance(c, font, out advance))
                    continue;
                totalWidth += lineHeight * advance * squeezeX;
                drawableCount++;
            }
            if (drawableCount > 1)
                totalWidth += gap * (drawableCount - 1);

            float x = layoutMin;
            if (align == WarningTextAlign.Right)
                x = layoutMax - totalWidth;
            else if (align == WarningTextAlign.Center)
                x = layoutMin + (availableWidth - totalWidth) * 0.5f;

            float yMin = 0f, yMax = height;
            float lineY0 = (yMin + yMax - lineHeight) * 0.5f;
            float lineY1 = lineY0 + lineHeight;
            var local = new List<LocalQuad>();
            font = font0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (SkipFontTag(text, ref i, ref font, font0))
                    continue;
                if (c == ' ')
                {
                    x += lineHeight * SPACE_ADVANCE * squeezeX;
                    continue;
                }
                float advance;
                if (!TryGetAdvance(c, font, out advance))
                    continue;
                float w = lineHeight * advance * squeezeX;
                AppendCharacterQuads(local, c, font, x, x + w, lineY0, lineY1, squeezeX);
                x += w + gap;
            }

            for (int i = 0; i < local.Count; i++)
                result.Add(ToBox(local[i], height));
            return result;
        }

        /// <summary>The line's natural width at the box's height (before any shrinking), for the editor.</summary>
        public static float NaturalWidth(string text, string baseFont, float height, float tracking, float squeeze)
        {
            if (string.IsNullOrEmpty(text) || height <= 0f)
                return 0f;
            string font0 = string.Equals(baseFont, DEFAULT_FONT, StringComparison.OrdinalIgnoreCase) ? null : baseFont;
            float squeezeX = squeeze > 0f ? squeeze : 1f;
            float width = 0f;
            int drawable = 0;
            string font = font0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (SkipFontTag(text, ref i, ref font, font0))
                    continue;
                if (c == ' ')
                {
                    width += height * SPACE_ADVANCE * squeezeX;
                    continue;
                }
                float advance;
                if (!TryGetAdvance(c, font, out advance))
                    continue;
                width += height * advance * squeezeX;
                drawable++;
            }
            if (drawable > 1)
                width += tracking * height * (drawable - 1);
            return width;
        }

        // ---- The live layout's pieces --------------------------------------------------------------------------------

        struct LocalQuad
        {
            public float X0, X1, Y0, Y1;
            public float U0, U1, V0, V1;
            // Clockwise degrees seen from the front, about the quad's own center (the live GlyphQuad's).
            public float RotationDegrees;
            public SignFontBitmap Bitmap;
        }

        // A [font] tag at i: the span's font, or the layer's font again after [/font].
        static bool SkipFontTag(string text, ref int i, ref string font, string baseFont)
        {
            string tagFont;
            int tagLength;
            if (!SignTextRules.TryReadFontTag(text, i, out tagFont, out tagLength))
                return false;
            font = tagFont ?? baseFont;
            i += tagLength - 1;
            return true;
        }

        static bool TryGetAdvance(char c, string font, out float advance)
        {
            switch (c)
            {
                case '|':
                    advance = 0.24f;
                    return true;
                case '/':
                case '\\':
                case '+':
                case '-':
                case '=':
                case '_':
                case '<':
                case '>':
                    advance = 0.68f;
                    return true;
            }
            SignFontGlyph g;
            if (SignFonts.TryGetGlyph(c, font, out g))
            {
                advance = (float)g.Advance / g.Height;
                return true;
            }
            advance = 0f;
            return false;
        }

        static bool TryGetNativeGlyph(char c, out SignFontGlyph g)
        {
            return SignFonts.TryGetGlyph(c, out g) && IsNative(g);
        }

        static float GetAspect(SignFontGlyph g)
        {
            return (float)g.Width / g.Height;
        }

        static void AppendCharacterQuads(List<LocalQuad> result, char c, string font, float x0, float x1, float y0,
            float y1, float squeezeX)
        {
            if (c == '<' || c == '>')
            {
                SignFontGlyph chevron;
                if (!TryGetNativeGlyph('^', out chevron))
                    return;
                float u0, v0, u1, v1;
                chevron.GetUv(out u0, out v0, out u1, out v1);

                float boxWidth = x1 - x0;
                float boxHeight = y1 - y0;
                float cx = (x0 + x1) * 0.5f;
                float cy = (y0 + y1) * 0.5f;

                // A compact upright chevron, then only its geometry turned.
                float preWidth = Math.Min(boxHeight * 0.82f, boxWidth * GetAspect(chevron));
                float preHeight = preWidth / GetAspect(chevron);
                float angle = c == '>' ? 90f : -90f;
                result.Add(MakeQuad(cx - preWidth * 0.5f, cx + preWidth * 0.5f, cy - preHeight * 0.5f,
                    cy + preHeight * 0.5f, u0, u1, v0, v1, angle, null));
                return;
            }

            if (!SignTextRules.IsRuntimePrimitive(c))
            {
                AppendFontGlyphQuad(result, c, font, x0, y0, y1, squeezeX);
                return;
            }

            // Primitives are narrow rectangles of the native 'I', so they share its material and alpha.
            SignFontGlyph strokeGlyph;
            if (!TryGetNativeGlyph('I', out strokeGlyph))
                return;
            float su0, sv0, su1, sv1;
            strokeGlyph.GetUv(out su0, out sv0, out su1, out sv1);

            float width = x1 - x0;
            float height = y1 - y0;
            float centerX = (x0 + x1) * 0.5f;
            float centerY = (y0 + y1) * 0.5f;
            float thickness = height * 0.28f;
            float strokeLength = height * 0.95f;
            float horizontalLength = width * 0.88f;

            if (c == '|')
            {
                AddStroke(result, centerX, centerY, thickness, strokeLength, 0f, su0, su1, sv0, sv1);
            }
            else if (c == '/')
            {
                AddStroke(result, centerX, centerY, thickness, strokeLength, 30f, su0, su1, sv0, sv1);
            }
            else if (c == '\\')
            {
                AddStroke(result, centerX, centerY, thickness, strokeLength, -30f, su0, su1, sv0, sv1);
            }
            else if (c == '-')
            {
                AddStroke(result, centerX, centerY, thickness, horizontalLength, 90f, su0, su1, sv0, sv1);
            }
            else if (c == '_')
            {
                AddStroke(result, centerX, y0 + height * 0.10f, thickness, horizontalLength, 90f, su0, su1, sv0, sv1);
            }
            else if (c == '+')
            {
                // Three adjoining rectangles so the center has one surface; the I's side padding is removed while its
                // visible stroke width is kept, and the horizontal UVs cropped so the joins sample the middle of the I.
                float visibleThickness = thickness * (strokeGlyph.Width - 2f) / strokeGlyph.Width;
                float strokeU0 = (strokeGlyph.X + 1f) / strokeGlyph.Bitmap.Width;
                float strokeU1 = (strokeGlyph.X + strokeGlyph.Width - 1f) / strokeGlyph.Bitmap.Width;
                float armLength = (horizontalLength - visibleThickness) * 0.5f;
                float armOffset = (horizontalLength + visibleThickness) * 0.25f;
                float armUvLength = (sv1 - sv0) * armLength / horizontalLength;

                AddStroke(result, centerX, centerY, visibleThickness, horizontalLength, 0f,
                    strokeU0, strokeU1, sv0, sv1);
                AddStroke(result, centerX - armOffset, centerY, visibleThickness, armLength, 90f,
                    strokeU0, strokeU1, sv1 - armUvLength, sv1);
                AddStroke(result, centerX + armOffset, centerY, visibleThickness, armLength, 90f,
                    strokeU0, strokeU1, sv0, sv0 + armUvLength);
            }
            else if (c == '=')
            {
                AddStroke(result, centerX, y0 + height * 0.35f, thickness, horizontalLength, 90f, su0, su1, sv0, sv1);
                AddStroke(result, centerX, y0 + height * 0.67f, thickness, horizontalLength, 90f, su0, su1, sv0, sv1);
            }
        }

        static void AppendFontGlyphQuad(List<LocalQuad> result, char c, string font, float penX, float y0, float y1,
            float squeezeX)
        {
            SignFontGlyph g;
            if (!SignFonts.TryGetGlyph(c, font, out g))
                return;
            float scale = (y1 - y0) / g.Height;
            float x0 = penX + g.LeftBearing * scale * squeezeX;
            float u0, v0, u1, v1;
            g.GetUv(out u0, out v0, out u1, out v1);
            result.Add(MakeQuad(x0, x0 + g.Width * scale * squeezeX, y0, y1, u0, u1, v0, v1, 0f,
                IsNative(g) ? null : g.Bitmap));
        }

        static void AddStroke(List<LocalQuad> result, float cx, float cy, float thickness, float length, float angle,
            float u0, float u1, float v0, float v1)
        {
            result.Add(MakeQuad(cx - thickness * 0.5f, cx + thickness * 0.5f, cy - length * 0.5f, cy + length * 0.5f,
                u0, u1, v0, v1, angle, null));
        }

        static LocalQuad MakeQuad(float x0, float x1, float y0, float y1, float u0, float u1, float v0, float v1,
            float rotationDegrees, SignFontBitmap bitmap)
        {
            return new LocalQuad
            {
                X0 = x0, X1 = x1, Y0 = y0, Y1 = y1, U0 = u0, U1 = u1, V0 = v0, V1 = v1,
                RotationDegrees = rotationDegrees, Bitmap = bitmap
            };
        }

        // The live corners (TL = (X0, Y1), TR = (X1, Y1), BL = (X0, Y0), BR = (X1, Y0), +Y up, turned clockwise about
        // the quad's center as WriteQuadPosition did), then +Y down in the box.
        static SignFontQuad ToBox(LocalQuad q, float boxHeight)
        {
            float tlx = q.X0, tly = q.Y1, trx = q.X1, try_ = q.Y1, blx = q.X0, bly = q.Y0, brx = q.X1, bry = q.Y0;
            if (q.RotationDegrees != 0f)
            {
                float cx = (q.X0 + q.X1) * 0.5f;
                float cy = (q.Y0 + q.Y1) * 0.5f;
                float radians = -q.RotationDegrees * (float)Math.PI / 180f;
                float cos = (float)Math.Cos(radians);
                float sin = (float)Math.Sin(radians);
                Turn(ref tlx, ref tly, cx, cy, cos, sin);
                Turn(ref trx, ref try_, cx, cy, cos, sin);
                Turn(ref blx, ref bly, cx, cy, cos, sin);
                Turn(ref brx, ref bry, cx, cy, cos, sin);
            }
            return new SignFontQuad
            {
                TopLeftX = tlx, TopLeftY = boxHeight - tly,
                TopRightX = trx, TopRightY = boxHeight - try_,
                BottomLeftX = blx, BottomLeftY = boxHeight - bly,
                BottomRightX = brx, BottomRightY = boxHeight - bry,
                U0 = q.U0, V0 = q.V0, U1 = q.U1, V1 = q.V1,
                Bitmap = q.Bitmap
            };
        }

        static void Turn(ref float x, ref float y, float cx, float cy, float cos, float sin)
        {
            float ox = x - cx;
            float oy = y - cy;
            x = cx + ox * cos - oy * sin;
            y = cy + ox * sin + oy * cos;
        }
    }
}
