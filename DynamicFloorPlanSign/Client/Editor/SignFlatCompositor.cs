using System;
using System.Collections.Generic;
using DynamicFloorPlanSign.Client.Rendering;
using VRageMath;

namespace DynamicFloorPlanSign.Client.Editor
{
    /// <summary>
    /// The 2D mode's frame: a frozen 3D frame of the bare sign with the design painted exactly over its face. The face
    /// is a plane, so design pixels map to canvas pixels by a homography (from where the face's four corners show);
    /// every canvas pixel a layer quad covers is mapped back into the quad and samples the atlas there.
    /// </summary>
    internal static class SignFlatCompositor
    {
        /// <summary>
        /// The homography taking design pixels to canvas pixels, from four correspondences (design corners TL, TR, BL,
        /// BR to their canvas positions); row-major 3x3. False when the corners are degenerate.
        /// </summary>
        public static bool TrySolveHomography(double[] fromX, double[] fromY, double[] toX, double[] toY, out double[] h)
        {
            // h = [a b c; d e f; g k 1]: x' = (a x + b y + c) / (g x + k y + 1), likewise y'.
            var m = new double[8, 9];
            for (int i = 0; i < 4; i++)
            {
                double x = fromX[i], y = fromY[i], u = toX[i], v = toY[i];
                int r = i * 2;
                m[r, 0] = x; m[r, 1] = y; m[r, 2] = 1; m[r, 6] = -u * x; m[r, 7] = -u * y; m[r, 8] = u;
                m[r + 1, 3] = x; m[r + 1, 4] = y; m[r + 1, 5] = 1; m[r + 1, 6] = -v * x; m[r + 1, 7] = -v * y; m[r + 1, 8] = v;
            }
            h = null;
            for (int col = 0; col < 8; col++)
            {
                int pivot = col;
                for (int r = col + 1; r < 8; r++)
                {
                    if (Math.Abs(m[r, col]) > Math.Abs(m[pivot, col]))
                        pivot = r;
                }
                if (Math.Abs(m[pivot, col]) < 1e-12)
                    return false;
                if (pivot != col)
                {
                    for (int c = 0; c < 9; c++)
                    {
                        double t = m[col, c];
                        m[col, c] = m[pivot, c];
                        m[pivot, c] = t;
                    }
                }
                for (int r = 0; r < 8; r++)
                {
                    if (r == col)
                        continue;
                    double f = m[r, col] / m[col, col];
                    if (f == 0)
                        continue;
                    for (int c = col; c < 9; c++)
                        m[r, c] -= f * m[col, c];
                }
            }
            h = new double[9];
            for (int i = 0; i < 8; i++)
                h[i] = m[i, 8] / m[i, i];
            h[8] = 1;
            return true;
        }

        public static bool TryInvert(double[] h, out double[] inverse)
        {
            double a = h[0], b = h[1], c = h[2], d = h[3], e = h[4], f = h[5], g = h[6], k = h[7], l = h[8];
            double det = a * (e * l - f * k) - b * (d * l - f * g) + c * (d * k - e * g);
            inverse = null;
            if (Math.Abs(det) < 1e-12)
                return false;
            inverse = new[]
            {
                (e * l - f * k) / det, (c * k - b * l) / det, (b * f - c * e) / det,
                (f * g - d * l) / det, (a * l - c * g) / det, (c * d - a * f) / det,
                (d * k - e * g) / det, (b * g - a * k) / det, (a * e - b * d) / det
            };
            return true;
        }

        static void Apply(double[] h, double x, double y, out double u, out double v)
        {
            double w = h[6] * x + h[7] * y + h[8];
            u = (h[0] * x + h[1] * y + h[2]) / w;
            v = (h[3] * x + h[4] * y + h[5]) / w;
        }

        /// <summary>
        /// Paints the frame into <paramref name="target"/> (RGBA premultiplied, width x height): the background, then
        /// every quad in order, cut to <paramref name="plate"/> as the model is. <paramref name="toCanvas"/> maps design
        /// pixels to canvas pixels.
        /// </summary>
        public static void Paint(byte[] target, int width, int height, byte[] background, double[] toCanvas,
            List<RuntimeMwmBuilder.WarningQuad> quads, RuntimeMwmBuilder.WarningPlate plate, SignPixelSampler atlas)
        {
            if (background != null && background.Length == target.Length)
                Buffer.BlockCopy(background, 0, target, 0, target.Length);
            double[] toDesign;
            if (quads == null || atlas == null || toCanvas == null || !TryInvert(toCanvas, out toDesign))
                return;
            for (int q = 0; q < quads.Count; q++)
                PaintQuad(target, width, height, toCanvas, toDesign, quads[q], plate, atlas);
        }

        static void PaintQuad(byte[] target, int width, int height, double[] toCanvas, double[] toDesign,
            RuntimeMwmBuilder.WarningQuad quad, RuntimeMwmBuilder.WarningPlate plate, SignPixelSampler atlas)
        {
            // The quad's canvas bounds.
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            double cx, cy;
            Apply(toCanvas, quad.TopLeft.X, quad.TopLeft.Y, out cx, out cy);
            Bound(cx, cy, ref minX, ref minY, ref maxX, ref maxY);
            Apply(toCanvas, quad.TopRight.X, quad.TopRight.Y, out cx, out cy);
            Bound(cx, cy, ref minX, ref minY, ref maxX, ref maxY);
            Apply(toCanvas, quad.BottomLeft.X, quad.BottomLeft.Y, out cx, out cy);
            Bound(cx, cy, ref minX, ref minY, ref maxX, ref maxY);
            Apply(toCanvas, quad.BottomRight.X, quad.BottomRight.Y, out cx, out cy);
            Bound(cx, cy, ref minX, ref minY, ref maxX, ref maxY);
            // A base replaces the whole face: its edge colors run on over the rim, as on the model.
            bool surface = quad.Opaque && plate != null;
            if (surface)
            {
                for (int corner = 0; corner < 4; corner++)
                {
                    Apply(toCanvas, corner % 2 * plate.DesignWidth, corner / 2 * plate.DesignHeight, out cx, out cy);
                    Bound(cx, cy, ref minX, ref minY, ref maxX, ref maxY);
                }
            }
            int x0 = Math.Max(0, (int)Math.Floor(minX)), y0 = Math.Max(0, (int)Math.Floor(minY));
            int x1 = Math.Min(width - 1, (int)Math.Ceiling(maxX)), y1 = Math.Min(height - 1, (int)Math.Ceiling(maxY));
            if (x0 > x1 || y0 > y1)
                return;

            // Design point -> (s, t) in the quad: p - TL = s (TR - TL) + t (BL - TL); a rectangle turned, so affine.
            // A solid quad samples one texel and may be any convex shape (a rounded box's bands).
            bool solid = quad.U0 == quad.U1 && quad.V0 == quad.V1;
            double ex = quad.TopRight.X - quad.TopLeft.X, ey = quad.TopRight.Y - quad.TopLeft.Y;
            double fx = quad.BottomLeft.X - quad.TopLeft.X, fy = quad.BottomLeft.Y - quad.TopLeft.Y;
            double det = ex * fy - ey * fx;
            if (!solid && Math.Abs(det) < 1e-9)
                return;
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    double px, py;
                    Apply(toDesign, x + 0.5, y + 0.5, out px, out py);
                    double s = 0, t = 0;
                    if (solid)
                    {
                        if (!Inside(quad, px, py))
                            continue;
                    }
                    else
                    {
                        double dx = px - quad.TopLeft.X, dy = py - quad.TopLeft.Y;
                        s = (dx * fy - dy * fx) / det;
                        t = (ex * dy - ey * dx) / det;
                        if (surface)
                        {
                            s = Math.Max(0, Math.Min(1, s));
                            t = Math.Max(0, Math.Min(1, t));
                        }
                        else if (s < 0 || s > 1 || t < 0 || t > 1)
                        {
                            continue;
                        }
                    }
                    if (plate != null && !(surface ? plate.SurfaceContains(px, py) : plate.Contains(px, py)))
                        continue;
                    float r, g, b, a;
                    if (!atlas.Sample(quad, (float)(quad.U0 + (quad.U1 - quad.U0) * s),
                            (float)(quad.V0 + (quad.V1 - quad.V0) * t), out r, out g, out b, out a) || (a <= 0f && !surface))
                        continue;
                    if (surface)
                        a = 255f;
                    float alpha = a / 255f, keep = 1f - alpha;
                    int o = (y * width + x) * 4;
                    target[o] = ToByte(r * alpha + target[o] * keep);
                    target[o + 1] = ToByte(g * alpha + target[o + 1] * keep);
                    target[o + 2] = ToByte(b * alpha + target[o + 2] * keep);
                    target[o + 3] = ToByte(a + target[o + 3] * keep);
                }
            }
        }

        static bool Inside(RuntimeMwmBuilder.WarningQuad quad, double x, double y)
        {
            return Side(quad.TopLeft, quad.TopRight, x, y) >= 0 && Side(quad.TopRight, quad.BottomRight, x, y) >= 0
                && Side(quad.BottomRight, quad.BottomLeft, x, y) >= 0 && Side(quad.BottomLeft, quad.TopLeft, x, y) >= 0;
        }

        static double Side(Vector2 a, Vector2 b, double x, double y)
        {
            return ((double)b.X - a.X) * (y - a.Y) - ((double)b.Y - a.Y) * (x - a.X);
        }

        static void Bound(double x, double y, ref double minX, ref double minY, ref double maxX, ref double maxY)
        {
            if (x < minX) minX = x;
            if (y < minY) minY = y;
            if (x > maxX) maxX = x;
            if (y > maxY) maxY = y;
        }

        static byte ToByte(float value)
        {
            return value <= 0f ? (byte)0 : value >= 255f ? (byte)255 : (byte)(value + 0.5f);
        }
    }
}
