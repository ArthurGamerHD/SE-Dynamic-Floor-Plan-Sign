using System;
using System.Collections.Generic;
using System.Text;

namespace DynamicFloorPlanSign.Common.Warning
{
    /// <summary>
    /// The live mod's floor plan labels ("[90A]DOCK 2", "PORT\nHANGAR -[]", <see cref="SignTextRules"/>) as designs on
    /// the floor plan face (<see cref="FloorPlanFace"/>), placed as the live mod placed them: each line a sign-font
    /// text layer in the label band, the markers the vanilla chevron (or arrow) with its brackets, grouped.
    /// </summary>
    internal static class ClassicLabels
    {
        public const string MARKER_SPRITE = "FloorPlan/Marker";
        public const string ARROW_SPRITE = "FloorPlan/MarkerArrow";
        public const string BRACKETS_SPRITE = "FloorPlan/Brackets";

        /// <summary>The floor plan frame as the template draws it: black, over the whole face, not mirrored.</summary>
        public static WarningMaskLayerXml Frame()
        {
            return new WarningMaskLayerXml
            {
                Sprite = FloorPlanFace.FRAME_SPRITE,
                Color = FloorPlanFace.FRAME_COLOR,
                X = 0,
                Y = 0,
                Width = FloorPlanFace.DESIGN_WIDTH,
                Height = FloorPlanFace.DESIGN_HEIGHT
            };
        }

        static bool IsVanillaFrame(WarningLayerXml layer)
        {
            var mask = layer as WarningMaskLayerXml;
            WarningMaskLayerXml frame = Frame();
            return mask != null && mask.Sprite == frame.Sprite && !mask.FlipX && mask.Rotation == 0 &&
                   string.Equals(mask.Color, frame.Color, StringComparison.OrdinalIgnoreCase) && mask.X == frame.X &&
                   mask.Y == frame.Y && mask.Width == frame.Width && mask.Height == frame.Height;
        }

        /// <summary>A floor plan design's background layer (<see cref="FloorPlanFace.BACKGROUND_SPRITE"/>).</summary>
        public static bool IsBackground(WarningLayerXml layer)
        {
            var mask = layer as WarningMaskLayerXml;
            return mask != null && mask.Sprite == FloorPlanFace.BACKGROUND_SPRITE;
        }

        /// <summary>
        /// Gives a floor plan design its background, as warning signs have a base: the bottom layer, exactly on the
        /// plate, turned only as the design is and ungrouped, in its color (the vanilla yellow when it has none); any other copy goes.
        /// </summary>
        public static void EnsureBackground(WarningDesignXml design)
        {
            string color = null;
            for (int i = design.Layers.Count - 1; i >= 0; i--)
            {
                if (!IsBackground(design.Layers[i]))
                    continue;
                if (color == null || i == 0)
                    color = ((WarningMaskLayerXml)design.Layers[i]).Color;
                design.Layers.RemoveAt(i);
            }
            // Plate units on the design's own size (the floor plan face's, unless a design was stretched onto it).
            bool quarter = design.Turn == 90 || design.Turn == 270;
            var plate = new WarningDesignXml
            {
                Width = quarter ? design.Height : design.Width,
                Height = quarter ? design.Width : design.Height
            };
            float sx = plate.Width / (float)FloorPlanFace.DESIGN_WIDTH, sy = plate.Height / (float)FloorPlanFace.DESIGN_HEIGHT;
            int left = Round(FloorPlanFace.ToDesignX(FloorPlanFace.PLATE_X_MIN) * sx);
            int top = Round(FloorPlanFace.ToDesignY(FloorPlanFace.PLATE_Y_MAX) * sy);
            plate.Layers.Add(new WarningMaskLayerXml
            {
                Sprite = FloorPlanFace.BACKGROUND_SPRITE,
                Color = string.IsNullOrEmpty(color) ? FloorPlanFace.BACKGROUND_COLOR : color,
                X = left,
                Y = top,
                Width = Round(FloorPlanFace.ToDesignX(FloorPlanFace.PLATE_X_MAX) * sx) - left,
                Height = Round(FloorPlanFace.ToDesignY(FloorPlanFace.PLATE_Y_MIN) * sy) - top
            });
            WarningDesignCodec.TurnUpright(plate, design.Turn);
            design.Layers.Insert(0, plate.Layers[0]);
        }

        /// <summary>The design a classic label draws; null when nothing is left to draw.</summary>
        public static WarningDesignXml ToDesign(string label)
        {
            SignTextSpec spec = SignTextRules.Parse(label);
            if (spec == null || string.IsNullOrEmpty(spec.Text))
                return null;

            double xMin = FloorPlanFace.TEXT_X_MIN;
            double xMax = FloorPlanFace.TEXT_X_MAX;
            WarningTextAlign align = WarningTextAlign.Left;
            switch (spec.Alignment)
            {
                case SignTextAlignment.Right:
                    xMin = FloorPlanFace.MIRRORED_TEXT_X_MIN;
                    xMax = FloorPlanFace.MIRRORED_TEXT_X_MAX;
                    align = WarningTextAlign.Right;
                    break;
                case SignTextAlignment.Center:
                    xMin = FloorPlanFace.MIRRORED_TEXT_X_MIN;
                    align = WarningTextAlign.Center;
                    break;
                case SignTextAlignment.CenterFullWidth:
                    xMax = FloorPlanFace.MIRRORED_TEXT_X_MAX;
                    align = WarningTextAlign.Center;
                    break;
            }

            var design = new WarningDesignXml
            {
                Width = FloorPlanFace.DESIGN_WIDTH,
                Height = FloorPlanFace.DESIGN_HEIGHT
            };
            // The vanilla frame, over the background (EnsureBackground puts that under everything).
            design.Layers.Add(Frame());
            string[] lines = spec.Text.Split('\n');
            if (lines.Length == 1)
            {
                AddLine(design, lines[0], align, xMin, xMax, FloorPlanFace.TEXT_Y_MIN, FloorPlanFace.TEXT_Y_MAX);
            }
            else
            {
                // In float, as the live layout computed the band's split.
                float mid = ((float)FloorPlanFace.TEXT_Y_MIN + (float)FloorPlanFace.TEXT_Y_MAX) * 0.5f;
                float gap = ((float)FloorPlanFace.TEXT_Y_MAX - (float)FloorPlanFace.TEXT_Y_MIN) * (float)FloorPlanFace.LINE_GAP;
                AddLine(design, lines[0], align, xMin, xMax, mid + gap * 0.5f, FloorPlanFace.TEXT_Y_MAX);
                AddLine(design, lines[1], align, xMin, xMax, FloorPlanFace.TEXT_Y_MIN, mid - gap * 0.5f);
            }

            if (!spec.RemoveMarker)
            {
                if (spec.Right != null)
                    AddMarker(design, spec.Right, 0d);
                if (spec.Left != null)
                    AddMarker(design, spec.Left, FloorPlanFace.MARKER_LEFT_DX);
            }
            return design;
        }

        static void AddLine(WarningDesignXml design, string line, WarningTextAlign align, double xMin, double xMax,
            double yMin, double yMax)
        {
            int left = Round(FloorPlanFace.ToDesignX(xMin));
            int top = Round(FloorPlanFace.ToDesignY(yMax));
            int width = Round(FloorPlanFace.ToDesignX(xMax)) - left;
            int height = Round(FloorPlanFace.ToDesignY(yMin)) - top;
            design.Layers.Add(new WarningTextLayerXml
            {
                Font = SignFontTextLayout.DEFAULT_FONT,
                Text = line,
                X = left,
                Y = top,
                Width = width,
                Height = height,
                Align = align,
                // The live letter gap: a millimetre, in box heights.
                Tracking = (float)(FloorPlanFace.LETTER_GAP * FloorPlanFace.UNITS_PER_METRE / height)
            });
        }

        // The brackets, then the chevron or arrow (turned clockwise by the label's angle; the brackets never turn).
        static void AddMarker(WarningDesignXml design, SignMarker marker, double dx)
        {
            int group = NextGroup(design);
            design.Layers.Add(Image(BRACKETS_SPRITE, FloorPlanFace.BRACKET_X_MIN + dx, FloorPlanFace.BRACKET_X_MAX + dx,
                FloorPlanFace.BRACKET_Y_MIN, FloorPlanFace.BRACKET_Y_MAX, 0, group));
            design.Layers.Add(Image(marker.Arrow ? ARROW_SPRITE : MARKER_SPRITE, FloorPlanFace.MARKER_X_MIN + dx,
                FloorPlanFace.MARKER_X_MAX + dx, FloorPlanFace.MARKER_Y_MIN, FloorPlanFace.MARKER_Y_MAX,
                (360 - marker.Angle % 360) % 360, group));
        }

        /// <summary>The classic right-hand marker (brackets, then the chevron) as one group, where the live label puts it.</summary>
        public static List<WarningLayerXml> Marker(int group)
        {
            var design = new WarningDesignXml();
            AddMarker(design, new SignMarker(), 0d);
            foreach (WarningLayerXml layer in design.Layers)
                layer.Group = group;
            return design.Layers;
        }

        static WarningImageLayerXml Image(string sprite, double xMin, double xMax, double yMin, double yMax, int rotation,
            int group)
        {
            int left = Round(FloorPlanFace.ToDesignX(xMin));
            int top = Round(FloorPlanFace.ToDesignY(yMax));
            return new WarningImageLayerXml
            {
                Sprite = sprite,
                X = left,
                Y = top,
                Width = Round(FloorPlanFace.ToDesignX(xMax)) - left,
                Height = Round(FloorPlanFace.ToDesignY(yMin)) - top,
                Rotation = rotation,
                Group = group
            };
        }

        static int NextGroup(WarningDesignXml design)
        {
            int group = 0;
            for (int i = 0; i < design.Layers.Count; i++)
                group = Math.Max(group, design.Layers[i].Group);
            return group + 1;
        }

        static int Round(double value)
        {
            return (int)Math.Round(value, MidpointRounding.AwayFromZero);
        }

        /// <summary>
        /// The classic label that draws exactly this design, for the LCD fallback editor; null when the design holds
        /// what a label cannot say.
        /// </summary>
        public static string ToClassic(WarningDesignXml design)
        {
            if (design == null || design.Turn != 0)
                return null;
            var lines = new List<WarningTextLayerXml>();
            WarningImageLayerXml left = null, right = null;
            for (int i = 0; i < design.Layers.Count; i++)
            {
                WarningLayerXml layer = design.Layers[i];
                var text = layer as WarningTextLayerXml;
                if (text != null)
                {
                    lines.Add(text);
                    continue;
                }
                // The frame and the background as the template draws them are what a label shows anyway; changed,
                // a label cannot say it.
                if (IsVanillaFrame(layer))
                    continue;
                if (IsBackground(layer))
                {
                    if (!string.Equals(((WarningMaskLayerXml)layer).Color, FloorPlanFace.BACKGROUND_COLOR,
                            StringComparison.OrdinalIgnoreCase))
                        return null;
                    continue;
                }
                var image = layer as WarningImageLayerXml;
                if (image == null)
                    return null;
                if (image.Sprite == BRACKETS_SPRITE)
                    continue;
                if (image.Sprite != MARKER_SPRITE && image.Sprite != ARROW_SPRITE)
                    return null;
                if (image.X > FloorPlanFace.DESIGN_WIDTH / 2)
                    right = image;
                else
                    left = image;
            }
            if (lines.Count == 0 || lines.Count > 2)
                return null;
            lines.Sort((a, b) => a.Y.CompareTo(b.Y));

            var classic = new StringBuilder();
            if (left != null)
                AppendMarker(classic, left);
            classic.Append(lines[0].Text);
            if (lines.Count == 2)
                classic.Append('\n').Append(lines[1].Text);
            if (right != null)
                AppendMarker(classic, right);
            else if (left == null)
                classic.Append(" -[]");

            string label = classic.ToString();
            WarningDesignXml back = ToDesign(label);
            if (back == null)
                return null;
            WarningDesignCodec.Normalize(back, FloorPlanFace.DESIGN_WIDTH, FloorPlanFace.DESIGN_HEIGHT);
            EnsureBackground(back);
            WarningDesignCodec.Normalize(back, FloorPlanFace.DESIGN_WIDTH, FloorPlanFace.DESIGN_HEIGHT);
            var copy = new WarningDesignXml { Width = design.Width, Height = design.Height };
            copy.Layers.AddRange(design.Layers);
            return string.Equals(WarningDesignCodec.Serialize(back), WarningDesignCodec.Serialize(copy),
                StringComparison.Ordinal) ? label : null;
        }

        static void AppendMarker(StringBuilder classic, WarningImageLayerXml marker)
        {
            classic.Append('[').Append((360 - marker.Rotation % 360) % 360);
            if (marker.Sprite == ARROW_SPRITE)
                classic.Append('A');
            classic.Append(']');
        }

        /// <summary>The design's words, top to bottom (font tags removed): for the best-matching vanilla sign.</summary>
        public static string PlainText(WarningDesignXml design)
        {
            if (design == null)
                return string.Empty;
            var lines = new List<WarningTextLayerXml>();
            for (int i = 0; i < design.Layers.Count; i++)
            {
                var text = design.Layers[i] as WarningTextLayerXml;
                if (text != null && !string.IsNullOrEmpty(text.Text))
                    lines.Add(text);
            }
            lines.Sort((a, b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));
            var words = new StringBuilder();
            for (int i = 0; i < lines.Count; i++)
            {
                if (words.Length > 0)
                    words.Append(' ');
                words.Append(SignTextRules.StripFontTags(lines[i].Text));
            }
            return words.ToString();
        }
    }
}
