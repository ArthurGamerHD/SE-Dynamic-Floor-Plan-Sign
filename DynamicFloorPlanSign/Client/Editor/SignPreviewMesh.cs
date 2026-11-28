using System;
using System.Collections.Generic;
using DynamicFloorPlanSign.Client.Rendering;
using DynamicFloorPlanSign.Common.Warning;
using VRageMath;

namespace DynamicFloorPlanSign.Client.Editor
{
    /// <summary>
    /// A warning sign design as flat-colored triangles for Acrux's untextured 3D preview: every quad the model gets
    /// (<see cref="RuntimeMwmBuilder.BuildWarningQuads"/>) is sampled from the atlas on a grid, and each row's runs of
    /// one color become quads, placed on the face as the model places them.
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
            float texelsWide = Math.Abs(quad.U1 - quad.U0) * texture.Width;
            float texelsHigh = Math.Abs(quad.V1 - quad.V0) * texture.Height;
            bool solid = texelsWide < 1f && texelsHigh < 1f;
            int limit = quad.Color != RuntimeMwmBuilder.WarningColorSource.Atlas && texelsHigh < 128f ? GLYPH_CELLS : MAX_CELLS;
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
                    // Off the plate, as the model cuts it (RuntimeMwmBuilder.ClipWarningQuads), to the cell.
                    bool covered = c < columns && OnPlate(quad, plate, c, r, columns, rows)
                        && Cell(quad, atlas, c, r, columns, rows, out color);
                    if (runStart >= 0 && (!covered || color != runColor))
                    {
                        AddRun(quad, design, info, face, (float)runStart / columns, (float)c / columns,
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

        static bool OnPlate(RuntimeMwmBuilder.WarningQuad quad, RuntimeMwmBuilder.WarningPlate plate, int column,
            int row, int columns, int rows)
        {
            float s = (column + 0.5f) / columns, t = (row + 0.5f) / rows;
            Vector2 top = Vector2.Lerp(quad.TopLeft, quad.TopRight, s);
            Vector2 bottom = Vector2.Lerp(quad.BottomLeft, quad.BottomRight, s);
            Vector2 p = Vector2.Lerp(top, bottom, t);
            return plate.Contains(p.X, p.Y);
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
            RuntimeMwmBuilder.WarningFace face, float s0, float s1, float t0, float t1, Color color)
        {
            Vector3 topLeft = Place(quad, design, info, face, s0, t0);
            Vector3 topRight = Place(quad, design, info, face, s1, t0);
            Vector3 bottomLeft = Place(quad, design, info, face, s0, t1);
            Vector3 bottomRight = Place(quad, design, info, face, s1, t1);
            AddTriangle(topLeft, topRight, bottomLeft, color);
            AddTriangle(topRight, bottomRight, bottomLeft, color);
        }

        // s across from the quad's left edge, t down from its top edge.
        static Vector3 Place(RuntimeMwmBuilder.WarningQuad quad, WarningDesignXml design, WarningSignInfo info,
            RuntimeMwmBuilder.WarningFace face, float s, float t)
        {
            Vector2 top = Vector2.Lerp(quad.TopLeft, quad.TopRight, s);
            Vector2 bottom = Vector2.Lerp(quad.BottomLeft, quad.BottomRight, s);
            return RuntimeMwmBuilder.WarningPosition(face, info, design, Vector2.Lerp(top, bottom, t), quad.Level, quad.OnPlate);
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
