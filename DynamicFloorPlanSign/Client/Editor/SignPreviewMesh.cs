using System;
using System.Collections.Generic;
using DynamicFloorPlanSign.Client.Rendering;
using DynamicFloorPlanSign.Common.Warning;
using VRageMath;

namespace DynamicFloorPlanSign.Client.Editor
{
    /// <summary>
    /// A warning sign design as flat-colored triangles for Acrux's untextured 3D preview: every quad the model gets
    /// (<see cref="RuntimeMwmBuilder.BuildPreviewQuads"/>) is sampled from the atlas on a grid, and each row's runs of
    /// one color become quads, cut to the plate and placed on the face as the model places them. A flat base colors the
    /// face's own triangles.
    /// </summary>
    internal sealed class SignPreviewMesh
    {
        // Cells across a quad's longer side: big sprites (bases, icons) and glyphs.
        const int MAX_CELLS = 72;
        const int GLYPH_CELLS = 18;
        const float COVERED = 127f;
        // Colors are compared at 5 bits a channel, so a flat panel merges into long runs.
        const int COLOR_STEP = 8;

        readonly List<Vector3> _vertices = new List<Vector3>();
        readonly List<int> _indices = new List<int>();
        readonly List<Color> _colors = new List<Color>();
        readonly List<RuntimeMwmBuilder.WarningQuad> _run = new List<RuntimeMwmBuilder.WarningQuad>();

        public Vector3[] Vertices { get; private set; }
        public int[] Indices { get; private set; }
        public Color[] Colors { get; private set; }

        public void Build(WarningDesignXml design, WarningSignInfo info, RuntimeMwmBuilder.WarningFace face,
            List<RuntimeMwmBuilder.WarningQuad> quads, SignPixelSampler atlas)
        {
            _vertices.Clear();
            _indices.Clear();
            _colors.Clear();
            if (design != null && atlas != null && face != null && quads != null)
            {
                RuntimeMwmBuilder.WarningPlate plate = face.GetPlate(info, design);
                for (int i = 0; i < quads.Count; i++)
                    AddQuad(quads[i], design, info, face, plate, atlas);
            }
            Vertices = _vertices.ToArray();
            Indices = _indices.ToArray();
            Colors = _colors.ToArray();
        }

        void AddQuad(RuntimeMwmBuilder.WarningQuad quad, WarningDesignXml design, WarningSignInfo info,
            RuntimeMwmBuilder.WarningFace face, RuntimeMwmBuilder.WarningPlate plate, SignPixelSampler atlas)
        {
            SignAtlasPixels texture = atlas.MaskTexture(quad);
            if (texture == null)
                return;
            if (quad.Opaque)
            {
                bool flat = quad.Color == RuntimeMwmBuilder.WarningColorSource.Tint;
                AddSurface(quad, design, info, face, atlas, flat ? 0 : face.PlateUvs.Length);
                if (flat)
                    return;
            }
            float texelsWide = Math.Abs(quad.U1 - quad.U0) * texture.Width;
            float texelsHigh = Math.Abs(quad.V1 - quad.V0) * texture.Height;
            bool solid = texelsWide < 1f && texelsHigh < 1f;
            bool colors = quad.Color == RuntimeMwmBuilder.WarningColorSource.Atlas || quad.Color == RuntimeMwmBuilder.WarningColorSource.Page;
            int limit = !colors && texelsHigh < 128f ? GLYPH_CELLS : MAX_CELLS;
            int columns, rows;
            if (solid)
            {
                columns = rows = 1;
            }
            else if (texelsWide >= texelsHigh)
            {
                columns = Math.Max(1, Math.Min(limit, (int)Math.Round(texelsWide)));
                rows = Math.Max(1, (int)Math.Round(columns * texelsHigh / Math.Max(1f, texelsWide)));
            }
            else
            {
                rows = Math.Max(1, Math.Min(limit, (int)Math.Round(texelsHigh)));
                columns = Math.Max(1, (int)Math.Round(rows * texelsWide / Math.Max(1f, texelsHigh)));
            }

            for (int r = 0; r < rows; r++)
            {
                int runStart = -1;
                Color runColor = Color.Black;
                for (int c = 0; c <= columns; c++)
                {
                    Color color = Color.Black;
                    bool covered = c < columns && Cell(quad, atlas, c, r, columns, rows, out color);
                    if (runStart >= 0 && (!covered || color != runColor))
                    {
                        AddRun(quad, design, info, face, plate, (float)runStart / columns, (float)c / columns,
                            (float)r / rows, (float)(r + 1) / rows, runColor);
                        runStart = -1;
                    }
                    if (covered && runStart < 0)
                    {
                        runStart = c;
                        runColor = color;
                    }
                }
            }
        }

        // The base on the face's own triangles from the given corner on (the rim's follow the plate's), each in the color
        // at its middle.
        void AddSurface(RuntimeMwmBuilder.WarningQuad quad, WarningDesignXml design, WarningSignInfo info,
            RuntimeMwmBuilder.WarningFace face, SignPixelSampler atlas, int first)
        {
            float size = WarningSignCatalog.VanillaAtlasSize, step = face.LayerStep * quad.Level;
            Vector3[] corners = face.SurfacePositions;
            // Lifted off the bare sign under it along the corners' mean normals: the rim slopes away, and triangles
            // lifted each along its own would part at the creases.
            var normals = new Dictionary<Vector3, Vector3>();
            for (int i = 0; i + 2 < corners.Length; i += 3)
            {
                Vector3 outward = Vector3.Cross(corners[i + 2] - corners[i], corners[i + 1] - corners[i]);
                if (outward.LengthSquared() < 1e-16f)
                    continue;
                outward.Normalize();
                for (int c = 0; c < 3; c++)
                {
                    Vector3 sum;
                    normals.TryGetValue(corners[i + c], out sum);
                    normals[corners[i + c]] = sum + outward;
                }
            }
            for (int i = first; i + 2 < corners.Length; i += 3)
            {
                Vector2 uv = (face.SurfaceUvs[i] + face.SurfaceUvs[i + 1] + face.SurfaceUvs[i + 2]) / 3f;
                float x, y, r, g, b, a;
                info.AtlasToDesign(uv.X * size, uv.Y * size, design, out x, out y);
                Vector2 texel = RuntimeMwmBuilder.QuadTexCoord(quad, new Vector2(x, y));
                // Whatever its alpha: the model draws the base opaque.
                if (!atlas.Sample(quad, texel.X, texel.Y, out r, out g, out b, out a))
                    continue;
                AddTriangle(Lift(corners[i], normals, step), Lift(corners[i + 1], normals, step),
                    Lift(corners[i + 2], normals, step),
                    new Color(Quantize(r), Quantize(g), Quantize(b)));
            }
        }

        static Vector3 Lift(Vector3 corner, Dictionary<Vector3, Vector3> normals, float step)
        {
            Vector3 normal;
            return normals.TryGetValue(corner, out normal) && normal.LengthSquared() > 1e-6f
                ? corner + Vector3.Normalize(normal) * step
                : corner;
        }

        // A cell's color: the atlas at its center (the tint for masks), when covered.
        static bool Cell(RuntimeMwmBuilder.WarningQuad quad, SignPixelSampler atlas, int column, int row, int columns,
            int rows, out Color color)
        {
            float s = (column + 0.5f) / columns, t = (row + 0.5f) / rows;
            float u = quad.U0 + (quad.U1 - quad.U0) * s, v = quad.V0 + (quad.V1 - quad.V0) * t;
            float r, g, b, a;
            if (!atlas.Sample(quad, u, v, out r, out g, out b, out a) || a < COVERED)
            {
                color = Color.Black;
                return false;
            }
            color = new Color(Quantize(r), Quantize(g), Quantize(b));
            return true;
        }

        static int Quantize(float value)
        {
            int v = (int)Math.Round(value / COLOR_STEP) * COLOR_STEP;
            return v > 255 ? 255 : v;
        }

        void AddRun(RuntimeMwmBuilder.WarningQuad quad, WarningDesignXml design, WarningSignInfo info,
            RuntimeMwmBuilder.WarningFace face, RuntimeMwmBuilder.WarningPlate plate, float s0, float s1, float t0, float t1, Color color)
        {
            RuntimeMwmBuilder.WarningQuad run = quad;
            run.TopLeft = Point(quad, s0, t0);
            run.TopRight = Point(quad, s1, t0);
            run.BottomLeft = Point(quad, s0, t1);
            run.BottomRight = Point(quad, s1, t1);
            _run.Clear();
            _run.Add(run);
            foreach (RuntimeMwmBuilder.WarningTriangle triangle in RuntimeMwmBuilder.ClipWarningQuads(_run, plate))
                AddTriangle(Place(triangle.A, quad, design, info, face), Place(triangle.B, quad, design, info, face),
                    Place(triangle.C, quad, design, info, face), color);
        }

        // s across from the quad's left edge, t down from its top edge.
        static Vector2 Point(RuntimeMwmBuilder.WarningQuad quad, float s, float t)
        {
            return Vector2.Lerp(Vector2.Lerp(quad.TopLeft, quad.TopRight, s),
                Vector2.Lerp(quad.BottomLeft, quad.BottomRight, s), t);
        }

        static Vector3 Place(Vector2 point, RuntimeMwmBuilder.WarningQuad quad, WarningDesignXml design,
            WarningSignInfo info, RuntimeMwmBuilder.WarningFace face)
        {
            return RuntimeMwmBuilder.WarningPosition(face, info, design, point, quad.Level, quad.OnPlate);
        }

        void AddTriangle(Vector3 a, Vector3 b, Vector3 c, Color color)
        {
            int start = _vertices.Count;
            _vertices.Add(a);
            _vertices.Add(b);
            _vertices.Add(c);
            _indices.Add(start);
            _indices.Add(start + 1);
            _indices.Add(start + 2);
            _colors.Add(color);
        }
    }
}
