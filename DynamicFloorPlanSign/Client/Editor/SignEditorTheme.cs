using System;
using System.Collections.Generic;
using Acrux.Styling;
using VRageMath;

namespace DynamicFloorPlanSign.Client.Editor
{
    /// <summary>
    /// The editor's colors, ported from the LCD mod (ColorExtensions.ToTheme, ThemeResourceBuilder): a dark OKLCH
    /// palette from a seed color, with the same resource keys.
    /// </summary>
    internal static class SignEditorTheme
    {
        /// <summary>The LCD mod's seed when a block has no faction.</summary>
        public static readonly Color DefaultSeed = new Color(58, 32, 63);
        public const string TEXT_FONT = "White";

        /// <summary>Every resource of the theme by key: colors, the panel gradient and the text font.</summary>
        public static Dictionary<string, object> Build(Color seed)
        {
            Oklch seedLch = ToOklch(seed);
            // A near-gray seed gets a stable hue instead of noise.
            double hue = seedLch.C < 0.0001d ? Math.PI * 1.5d : seedLch.H;
            double chroma = Clamp(seedLch.C, 0d, 0.32d);
            var primary = new Palette(hue, chroma);
            var secondary = new Palette(hue, Clamp(chroma * 0.45d, 0d, 0.12d));
            var tertiary = new Palette(Wrap(hue + Math.PI / 3d), Clamp(chroma * 0.65d, 0d, 0.16d));
            var neutral = new Palette(hue, Clamp(chroma * 0.08d, 0d, 0.015d));
            var neutralVariant = new Palette(hue, Clamp(chroma * 0.18d, 0d, 0.035d));
            var error = new Palette(25d * Math.PI / 180d, 0.22d);

            Color background = neutral.Tone(6);
            Color onSurface = neutral.Tone(90);
            Color accent = primary.Tone(80);
            Color outlineVariant = neutralVariant.Tone(30);
            var thumb = new Color(accent, 250 / 255f);

            var resources = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                { "accentColor", accent },
                { "onAccentColor", primary.Tone(20) },
                { "accentContainerColor", primary.Tone(30) },
                { "onAccentContainerColor", primary.Tone(90) },
                { "warningColor", tertiary.Tone(80) },
                { "errorColor", error.Tone(80) },
                { "successColor", new Color(129, 199, 132) },
                { "mutedTextColor", neutralVariant.Tone(80) },
                { "dividerColor", outlineVariant },
                { "disabledColor", Overlay(background, onSurface, 0.38d) },
                { "backgroundColor", background },
                { "controlBackgroundColor", new Color(background, 0.75f) },
                { "popupBackgroundColor", new Color(background, 0.9f) },
                { "fontColor", onSurface },
                { "surfaceColor", background },
                { "onSurfaceColor", onSurface },
                { "surfaceVariantColor", neutralVariant.Tone(30) },
                { "onSurfaceVariantColor", neutralVariant.Tone(80) },
                { "surfaceContainerLowestColor", neutral.Tone(4) },
                { "surfaceContainerLowColor", neutral.Tone(10) },
                { "surfaceContainerColor", neutral.Tone(12) },
                { "surfaceContainerHighColor", neutral.Tone(17) },
                { "surfaceContainerHighestColor", neutral.Tone(22) },
                { "secondaryContainerColor", secondary.Tone(30) },
                { "onSecondaryContainerColor", secondary.Tone(90) },
                { "borderColor", neutralVariant.Tone(60) },
                { "borderVariantColor", outlineVariant },
                { "shadowColor", neutral.Tone(0) },
                { "headerColor", seed },
                { "scrollBarTrackColor", new Color(outlineVariant, 127 / 255f) },
                { "scrollBarThumbColor", thumb },
                { "scrollBarThumbHoverColor", primary.Tone(90) },
                { "scrollBarThumbPressedColor", primary.Tone(70) },
                { "textFont", TEXT_FONT }
            };
            resources["panelBackground"] = VerticalGradient(neutral.Tone(22), neutral.Tone(17));
            resources["cardBackground"] = VerticalGradient(Shade(seed, 1.18d), Shade(seed, 0.78d));
            return resources;
        }

        /// <summary>The theme as a stylesheet's resources (see <see cref="SignEditorUi.LoadStyles"/>).</summary>
        public static ResourceDictionary ToResourceDictionary(Dictionary<string, object> resources)
        {
            var dictionary = new ResourceDictionary();
            foreach (KeyValuePair<string, object> entry in resources)
                dictionary.Add(entry.Key, entry.Value);
            return dictionary;
        }

        static LinearGradientBrush VerticalGradient(Color top, Color bottom)
        {
            var brush = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0f, 0f, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0f, 1f, RelativeUnit.Relative)
            };
            brush.GradientStops.Add(top, 0f);
            brush.GradientStops.Add(bottom, 1f);
            return brush;
        }

        // Value through HSV, keeping alpha, as the LCD mod shades its header cards.
        static Color Shade(Color color, double value)
        {
            Vector3 hsv = color.ColorToHSV();
            hsv.Z = (float)Clamp(hsv.Z * value, 0d, 1d);
            Color shaded = hsv.HSVtoColor();
            shaded.A = color.A;
            return shaded;
        }

        static Color Overlay(Color background, Color foreground, double alpha)
        {
            return new Color(
                Blend(background.R, foreground.R, alpha),
                Blend(background.G, foreground.G, alpha),
                Blend(background.B, foreground.B, alpha),
                background.A);
        }

        static byte Blend(byte background, byte foreground, double alpha)
        {
            return ToByte((foreground * alpha + background * (1d - alpha)) / 255d);
        }

        // ---- OKLCH -------------------------------------------------------------------------------------------------

        sealed class Palette
        {
            readonly double _hue;
            readonly double _chroma;

            public Palette(double hue, double chroma)
            {
                _hue = Wrap(hue);
                _chroma = Math.Max(0d, chroma);
            }

            public Color Tone(int tone)
            {
                return FromOklchInGamut(Clamp(tone, 0, 100) / 100d, _chroma, _hue);
            }
        }

        struct Oklch
        {
            public double L;
            public double C;
            public double H;
        }

        static Oklch ToOklch(Color color)
        {
            double r = SrgbToLinear(color.R / 255d);
            double g = SrgbToLinear(color.G / 255d);
            double b = SrgbToLinear(color.B / 255d);
            double l = Cbrt(0.4122214708d * r + 0.5363325363d * g + 0.0514459929d * b);
            double m = Cbrt(0.2119034982d * r + 0.6806995451d * g + 0.1073969566d * b);
            double s = Cbrt(0.0883024619d * r + 0.2817188376d * g + 0.6299787005d * b);
            double labL = 0.2104542553d * l + 0.7936177850d * m - 0.0040720468d * s;
            double labA = 1.9779984951d * l - 2.4285922050d * m + 0.4505937099d * s;
            double labB = 0.0259040371d * l + 0.7827717662d * m - 0.8086757660d * s;
            return new Oklch { L = labL, C = Math.Sqrt(labA * labA + labB * labB), H = Math.Atan2(labB, labA) };
        }

        // Lowers chroma until the color fits sRGB, as the LCD mod does.
        static Color FromOklchInGamut(double lightness, double chroma, double hue)
        {
            for (int i = 0; i < 24; i++)
            {
                double r, g, b;
                OklchToRgb(lightness, chroma, hue, out r, out g, out b);
                if (r >= 0d && r <= 1d && g >= 0d && g <= 1d && b >= 0d && b <= 1d)
                    return new Color((float)r, (float)g, (float)b);
                chroma *= 0.9d;
            }
            double gr, gg, gb;
            OklchToRgb(lightness, 0d, hue, out gr, out gg, out gb);
            return new Color((float)Clamp(gr, 0d, 1d), (float)Clamp(gg, 0d, 1d), (float)Clamp(gb, 0d, 1d));
        }

        static void OklchToRgb(double lightness, double chroma, double hue, out double r, out double g, out double b)
        {
            double a = chroma * Math.Cos(hue);
            double bb = chroma * Math.Sin(hue);
            double l = lightness + 0.3963377774d * a + 0.2158037573d * bb;
            double m = lightness - 0.1055613458d * a - 0.0638541728d * bb;
            double s = lightness - 0.0894841775d * a - 1.2914855480d * bb;
            l = l * l * l;
            m = m * m * m;
            s = s * s * s;
            r = LinearToSrgb(4.0767416621d * l - 3.3077115913d * m + 0.2309699292d * s);
            g = LinearToSrgb(-1.2684380046d * l + 2.6097574011d * m - 0.3413193965d * s);
            b = LinearToSrgb(-0.0041960863d * l - 0.7034186147d * m + 1.7076147010d * s);
        }

        static double SrgbToLinear(double value)
        {
            value = Clamp(value, 0d, 1d);
            return value <= 0.04045d ? value / 12.92d : Math.Pow((value + 0.055d) / 1.055d, 2.4d);
        }

        static double LinearToSrgb(double value)
        {
            value = Math.Max(0d, value);
            return value <= 0.0031308d ? 12.92d * value : 1.055d * Math.Pow(value, 1d / 2.4d) - 0.055d;
        }

        static double Cbrt(double value)
        {
            return value < 0d ? -Math.Pow(-value, 1d / 3d) : Math.Pow(value, 1d / 3d);
        }

        static double Wrap(double radians)
        {
            double twoPi = Math.PI * 2d;
            radians %= twoPi;
            return radians < 0d ? radians + twoPi : radians;
        }

        static double Clamp(double value, double min, double max)
        {
            return value < min ? min : value > max ? max : value;
        }

        static int Clamp(int value, int min, int max)
        {
            return value < min ? min : value > max ? max : value;
        }

        static byte ToByte(double normalized)
        {
            return (byte)Math.Round(Clamp(normalized, 0d, 1d) * 255d);
        }
    }
}
