using System;
using System.Collections.Generic;
using Acrux.Render3D;
using DynamicFloorPlanSign.Client.Editor.Preview;
using DynamicFloorPlanSign.Client.Rendering;
using DynamicFloorPlanSign.Common.Warning;
using Sandbox.Game.Entities;
using VRage.Game.ModAPI;
using VRage.Utils;
using VRageMath;

namespace DynamicFloorPlanSign.Client.Editor
{
    /// <summary>
    /// The warning sign editor's preview. 3D: the sign alone (Acrux draws only this block) with the design as
    /// flat-colored triangles (<see cref="SignPreviewMesh"/>). 2D: the camera turns to face the sign head-on and
    /// upright, and one frame of the bare sign is frozen with the design painted exactly over its face
    /// (<see cref="SignFlatCompositor"/>); leaving 2D brings the 3D view back.
    /// Points are design pixels. Game thread.
    /// </summary>
    internal sealed class SignPreviewScene : ISignPreviewScene
    {
        static readonly Vector2I TextureSize = new Vector2I(1024, 576);
        const double FIELD_OF_VIEW = Math.PI / 4.5d;
        // The face plus a margin across the canvas when the view is reset.
        const double FRAME_MARGIN = 1.3d;
        const float ZOOM_STEP = 1.15f;

        readonly MyCubeBlock _block;
        readonly WarningSignInfo _info;
        readonly RuntimeMwmBuilder.WarningFace _face;
        readonly GridSceneRenderer _renderer = new GridSceneRenderer();
        readonly GridSceneState _state = new GridSceneState();
        // The bare vanilla sign, drawn in place of the block: the block's own model is the generated one, which lives
        // in this mod's local storage where the toolkit cannot read it (it drew as a black box).
        readonly SceneModel _sign = new SceneModel();
        readonly SceneModel _design = new SceneModel();
        readonly SignPreviewMesh _mesh = new SignPreviewMesh();
        readonly PreviewTexture _texture;
        WarningDesignXml _designXml;
        float _fitZoom = 1f;
        bool _framePending = true;
        bool _meshPending;
        bool _disposed;

        // 2D mode.
        bool _flat;
        byte[] _background;
        bool _captureRequested;
        // Bumped whenever the frozen frame is dropped: a capture still painting for an older view is thrown away.
        int _captureGeneration;
        bool _flatDirty;
        // The 3D view while in 2D, to return to.
        float _savedYaw, _savedPitch, _savedRoll, _savedZoom;
        Vector3 _savedPan;

        public SignPreviewScene(MyCubeBlock block, WarningSignInfo info)
        {
            _block = block;
            _info = info;
            try
            {
                Matrix orientation;
                _face = RuntimeMwmBuilder.GetWarningFace(block.CalculateCurrentModel(out orientation), info);
            }
            catch (Exception e)
            {
                MyLog.Default.WriteLineAndConsole("DynamicFloorPlanSign: sign face not found: " + e);
            }
            _state.GridId = block.CubeGrid.EntityId;
            _state.IsolateBlock(0, block.Position);
            // The face's geometry: the model itself, or the LOD0 its GeometryDataAsset names (the toolkit's reader does
            // not follow that link); a floor plan sign's is the bare template, built here, and another mod's is out of the
            // toolkit's reach, so they go as their bytes. The
            // face and the design's mesh are placed from this same geometry.
            if (_face != null && (info.IsFloorPlan || info.IsThirdParty
                    ? _sign.SetModel(RuntimeMwmBuilder.GetFaceGeometryBytes(_face))
                    : _sign.SetModel(_face.GeometryPath, 0)))
            {
                _state.HideBlock(0, block.Position);
                _renderer.AddModel(_sign);
            }
            _renderer.AddModel(_design);
            _texture = new PreviewTexture("DynamicFloorPlanSign_WarningPreview", TextureSize);
            _texture.Published = () =>
            {
                if (FramePublished != null)
                    FramePublished();
            };
            ResetView();
        }

        public IMyGeneratedTexture Texture
        {
            get { return _texture.Texture; }
        }

        public Vector2 CanvasSize
        {
            get
            {
                Vector2I size = _texture.Size;
                return new Vector2(size.X, size.Y);
            }
        }

        public Action FramePublished { get; set; }

        public bool IsFlat
        {
            get { return _flat; }
        }

        /// <summary>Shows <paramref name="design"/> (normalized) on the sign; null shows the bare sign.</summary>
        public void SetDesign(WarningDesignXml design)
        {
            int turn = _designXml != null ? _designXml.Turn : 0;
            _designXml = design;
            // The 2D view keeps the design upright: turned on the plate, the camera turns with it.
            if (_flat && design != null && design.Turn != turn)
                ResetView();
            RebuildMesh();
            _flatDirty = true;
        }

        /// <summary>
        /// 2D on: turns the camera square onto the face, upright, freezes that frame of the bare sign and paints the
        /// design over it exactly. 2D off: the 3D view as it was.
        /// </summary>
        public void SetFlat(bool flat)
        {
            if (_flat == flat)
                return;
            if (flat)
            {
                _savedYaw = _state.Yaw;
                _savedPitch = _state.Pitch;
                _savedRoll = _state.Roll;
                _savedZoom = _state.Zoom;
                _savedPan = _state.Pan;
            }
            _flat = flat;
            DropBackground();
            if (flat)
            {
                ResetView();
            }
            else
            {
                _state.Yaw = _savedYaw;
                _state.Pitch = _savedPitch;
                _state.Roll = _savedRoll;
                _state.Zoom = _savedZoom;
                _state.Pan = _savedPan;
            }
            RebuildMesh();
            _framePending = true;
        }

        void RebuildMesh()
        {
            if (_disposed)
                return;
            // In 2D the frozen frame is of the bare sign: the design is painted over it instead.
            List<RuntimeMwmBuilder.WarningQuad> quads = _flat || _designXml == null || _face == null
                ? null
                : RuntimeMwmBuilder.BuildPreviewQuads(_designXml, _info, _face);
            SignPixelSampler sampler;
            if (quads == null || !SignPixelSampler.TryCreate(quads, () => _meshPending = true, out sampler))
            {
                _design.ClearMesh();
            }
            else
            {
                _mesh.Build(_designXml, _info, _face, quads, sampler);
                if (_mesh.Indices.Length == 0)
                    _design.ClearMesh();
                else
                    _design.SetMesh(_mesh.Vertices, _mesh.Indices, _mesh.Colors);
            }
            _framePending = true;
        }

        public void Tick()
        {
            if (_disposed || _block.MarkedForClose)
                return;
            if (_meshPending)
            {
                _meshPending = false;
                RebuildMesh();
                _flatDirty = true;
            }
            MatrixD world = _block.WorldMatrix;
            if (_design.WorldMatrix != world)
            {
                _design.WorldMatrix = world;
                // As the design, the picking and the projection: the face was found in this model's own space.
                _sign.WorldMatrix = world;
                // The camera is in grid axes, so the grid moving does not change the frozen 2D frame: it is kept.
                // (Dropping it here re-took it on every network position update on dedicated servers, and each
                // retake showed the bare sign for a frame: the design flickered.)
                _framePending = true;
            }
            if (_renderer.Update(_state))
                _framePending = true;
            _renderer.CompleteFinishedRender();

            if (_flat)
            {
                TickFlat();
                return;
            }
            if (!_framePending && !_renderer.IsSceneLoading)
                return;
            if (_texture.Request((canvas, completed) => _renderer.RequestRender(canvas, _state, completed)))
                _framePending = false;
        }

        void TickFlat()
        {
            if (_background == null)
            {
                // One frame of the bare sign, kept: wait until no older frame (with the design) is still painting.
                if (_captureRequested || !_texture.IsIdle || _renderer.IsSceneLoading)
                    return;
                int generation = _captureGeneration;
                if (_texture.RequestCapture((canvas, completed) => _renderer.RequestRender(canvas, _state, completed),
                        pixels =>
                        {
                            if (generation != _captureGeneration)
                                return; // Taken for a view that has changed since: TickFlat asks again.
                            _background = pixels;
                            _captureRequested = false;
                            _flatDirty = true;
                        }))
                    _captureRequested = true;
                return;
            }
            if (!_flatDirty)
                return;
            List<RuntimeMwmBuilder.WarningQuad> quads = _designXml == null
                ? null
                : RuntimeMwmBuilder.BuildPreviewQuads(_designXml, _info, _face);
            SignPixelSampler atlas;
            if (!SignPixelSampler.TryCreate(quads, () => _flatDirty = true, out atlas))
                return;
            double[] toCanvas;
            if (_designXml == null || !TrySolveToCanvas(_designXml, out toCanvas))
                toCanvas = null;
            RuntimeMwmBuilder.WarningPlate plate = _designXml == null || _face == null ? null : _face.GetPlate(_info, _designXml);
            byte[] background = _background;
            if (_texture.Paint((pixels, width, height) =>
                    SignFlatCompositor.Paint(pixels, width, height, background, toCanvas, quads, plate, atlas)))
                _flatDirty = false;
        }

        /// <summary>
        /// The sign as the 2D view shows it (the frozen frame of the bare sign with the design painted over it, cut to
        /// the face), fitted in a square <paramref name="side"/> pixels wide: straight RGBA, for a saved sign's picture.
        /// In 3D, or before the frame is taken, the design alone over a neutral backdrop. Null when nothing draws yet.
        /// </summary>
        internal byte[] RenderThumbnail(int side)
        {
            if (_designXml == null || _face == null || side <= 0)
                return null;
            List<RuntimeMwmBuilder.WarningQuad> quads = RuntimeMwmBuilder.BuildPreviewQuads(_designXml, _info, _face);
            SignPixelSampler sampler;
            if (!SignPixelSampler.TryCreate(quads, null, out sampler))
                return null;
            RuntimeMwmBuilder.WarningPlate plate = _face.GetPlate(_info, _designXml);
            float w = _designXml.Width, h = _designXml.Height;

            double[] toCanvas;
            byte[] canvas;
            int cw, ch;
            float x0, y0, x1, y1;
            if (_flat && _background != null && TrySolveToCanvas(_designXml, out toCanvas))
            {
                Vector2I size = _texture.Size;
                cw = size.X;
                ch = size.Y;
                canvas = new byte[cw * ch * 4];
                SignFlatCompositor.Paint(canvas, cw, ch, _background, toCanvas, quads, plate, sampler);
                // The face's extent on the canvas.
                x0 = y0 = float.MaxValue;
                x1 = y1 = float.MinValue;
                foreach (Vector2 corner in new[] { new Vector2(0f, 0f), new Vector2(w, 0f), new Vector2(0f, h), new Vector2(w, h) })
                {
                    Vector2 pixel;
                    if (!Project(_designXml, corner, out pixel))
                        return null;
                    x0 = Math.Min(x0, pixel.X);
                    y0 = Math.Min(y0, pixel.Y);
                    x1 = Math.Max(x1, pixel.X);
                    y1 = Math.Max(y1, pixel.Y);
                }
            }
            else
            {
                // The design straight on, the face filling a canvas of its own proportions.
                float scale = 512f / Math.Max(w, h);
                cw = Math.Max(1, (int)Math.Round(w * scale));
                ch = Math.Max(1, (int)Math.Round(h * scale));
                canvas = new byte[cw * ch * 4];
                var backdrop = new byte[canvas.Length];
                for (int i = 0; i < backdrop.Length; i += 4)
                {
                    backdrop[i] = backdrop[i + 1] = backdrop[i + 2] = 150;
                    backdrop[i + 3] = 255;
                }
                if (!SignFlatCompositor.TrySolveHomography(new double[] { 0, w, 0, w }, new double[] { 0, 0, h, h },
                        new double[] { 0, cw, 0, cw }, new double[] { 0, 0, ch, ch }, out toCanvas))
                    return null;
                SignFlatCompositor.Paint(canvas, cw, ch, backdrop, toCanvas, quads, plate, sampler);
                x0 = 0f;
                y0 = 0f;
                x1 = cw;
                y1 = ch;
            }
            return FitSquare(canvas, cw, ch, x0, y0, x1, y1, side);
        }

        // The canvas region (premultiplied RGBA) fitted in a transparent square, its proportions kept: straight RGBA.
        static byte[] FitSquare(byte[] canvas, int cw, int ch, float x0, float y0, float x1, float y1, int side)
        {
            float rw = Math.Max(1f, x1 - x0), rh = Math.Max(1f, y1 - y0);
            float scale = Math.Max(rw, rh) / side;
            float ox = (side - rw / scale) * 0.5f, oy = (side - rh / scale) * 0.5f;
            const int SAMPLES = 3;
            var result = new byte[side * side * 4];
            for (int y = 0; y < side; y++)
            {
                for (int x = 0; x < side; x++)
                {
                    float r = 0f, g = 0f, b = 0f, a = 0f;
                    for (int sy = 0; sy < SAMPLES; sy++)
                    {
                        for (int sx = 0; sx < SAMPLES; sx++)
                        {
                            float px = x0 + (x + (sx + 0.5f) / SAMPLES - ox) * scale;
                            float py = y0 + (y + (sy + 0.5f) / SAMPLES - oy) * scale;
                            if (px < x0 || py < y0 || px >= x1 || py >= y1)
                                continue;
                            int cx = Math.Min(cw - 1, Math.Max(0, (int)px)), cy = Math.Min(ch - 1, Math.Max(0, (int)py));
                            int o = (cy * cw + cx) * 4;
                            r += canvas[o];
                            g += canvas[o + 1];
                            b += canvas[o + 2];
                            a += canvas[o + 3];
                        }
                    }
                    int n = SAMPLES * SAMPLES;
                    int t = (y * side + x) * 4;
                    a /= n;
                    if (a > 0f)
                    {
                        // Premultiplied sums back to straight color.
                        result[t] = ToByte(r / n * 255f / a);
                        result[t + 1] = ToByte(g / n * 255f / a);
                        result[t + 2] = ToByte(b / n * 255f / a);
                    }
                    result[t + 3] = ToByte(a);
                }
            }
            return result;
        }

        static byte ToByte(float value)
        {
            return value <= 0f ? (byte)0 : value >= 255f ? (byte)255 : (byte)(value + 0.5f);
        }

        // Design pixels -> canvas pixels, from where the design's corners show on the face.
        bool TrySolveToCanvas(WarningDesignXml design, out double[] h)
        {
            h = null;
            float w = design.Width, ht = design.Height;
            var corners = new[] { new Vector2(0, 0), new Vector2(w, 0), new Vector2(0, ht), new Vector2(w, ht) };
            var fromX = new double[4];
            var fromY = new double[4];
            var toX = new double[4];
            var toY = new double[4];
            for (int i = 0; i < 4; i++)
            {
                Vector2 pixel;
                if (!Project(design, corners[i], out pixel))
                    return false;
                fromX[i] = corners[i].X;
                fromY[i] = corners[i].Y;
                toX[i] = pixel.X;
                toY[i] = pixel.Y;
            }
            return SignFlatCompositor.TrySolveHomography(fromX, fromY, toX, toY, out h);
        }

        // ---- Camera ------------------------------------------------------------------------------------------------

        /// <summary>
        /// Fills the view with the face: in 3D a little from the side so it reads as 3D, in 2D square onto it and
        /// upright (its texture's right along the screen's right), however the block is mounted.
        /// </summary>
        public void ResetView()
        {
            if (_face == null)
                return;
            IMyCubeGrid grid = _block.CubeGrid;
            Matrix local = _block.PositionComp.LocalMatrixRef;
            Vector3 normal = Vector3.TransformNormal(_face.Toward, local);
            normal.Normalize();
            // The renderer puts the camera at (cos p sin y, sin p, cos p cos y) from the target, in grid axes.
            float yaw = (float)Math.Atan2(normal.X, normal.Z);
            float pitch = (float)Math.Asin(MathHelper.Clamp(normal.Y, -1f, 1f));
            if (_flat)
            {
                _state.Yaw = yaw;
                _state.Pitch = pitch;
                _state.Roll = UprightRoll(local, normal, yaw);
            }
            else
            {
                _state.Yaw = yaw + 0.28f;
                _state.Pitch = pitch + 0.14f;
                _state.Roll = 0f;
            }

            Vector3 origin, designRight, designDown;
            DesignAxes(out origin, out designRight, out designDown);
            Vector3 center = origin + designRight * 0.5f + designDown * 0.5f;
            Vector3D onGrid = Vector3D.Transform((Vector3D)center, (MatrixD)local);
            double cell = grid.GridSize;
            Vector3D boxCenter = (new Vector3D(grid.Min) + new Vector3D(grid.Max)) * cell * 0.5d;
            _state.Pan = (Vector3)(onGrid - boxCenter);

            // The renderer frames the grid's bounding sphere at zoom 1; this frames the face instead.
            double faceWidth = designRight.Length();
            double faceHeight = designDown.Length();
            double aspect = TextureSize.X / (double)TextureSize.Y;
            double framed = Math.Max(faceWidth, faceHeight * aspect) * FRAME_MARGIN;
            double radius = Math.Max(cell, ((new Vector3D(grid.Max - grid.Min) + 1d) * cell * 0.5d).Length());
            double halfAngle = FIELD_OF_VIEW * 0.5d;
            double distance = framed / (2d * Math.Tan(halfAngle) * aspect);
            _fitZoom = (float)(radius / Math.Sin(halfAngle) / distance);
            _state.Zoom = _fitZoom;
            Moved();
        }

        // The design's corner (0, 0) on the face and its whole width and height as vectors, in the block's model
        // space: upright as the sign is seen, whatever turn the face has in its atlas.
        void DesignAxes(out Vector3 origin, out Vector3 right, out Vector3 down)
        {
            var design = _designXml ?? new WarningDesignXml { Width = _info.DesignWidth, Height = _info.DesignHeight };
            origin = RuntimeMwmBuilder.WarningPosition(_face, _info, design, Vector2.Zero, 0);
            right = RuntimeMwmBuilder.WarningPosition(_face, _info, design, new Vector2(design.Width, 0f), 0) - origin;
            down = RuntimeMwmBuilder.WarningPosition(_face, _info, design, new Vector2(0f, design.Height), 0) - origin;
        }

        // The roll that turns the camera's right (the renderer's: set by the yaw alone, its up = right x forward) onto
        // the design's right as seen from the front.
        float UprightRoll(Matrix local, Vector3 normal, float yaw)
        {
            Vector3 origin, designRight, designDown;
            DesignAxes(out origin, out designRight, out designDown);
            Vector3 faceRight = Vector3.TransformNormal(designRight, local);
            faceRight -= normal * Vector3.Dot(faceRight, normal);
            if (faceRight.LengthSquared() < 1e-12f)
                return 0f;
            faceRight.Normalize();
            var right = new Vector3((float)Math.Cos(yaw), 0f, -(float)Math.Sin(yaw));
            Vector3 up = Vector3.Normalize(Vector3.Cross(right, -normal));
            // Rolled right = right cos r + up sin r.
            return (float)Math.Atan2(Vector3.Dot(faceRight, up), Vector3.Dot(faceRight, right));
        }

        public void Orbit(Vector2 delta)
        {
            if (_flat)
                return;
            _renderer.Orbit(_state, delta);
            _framePending = true;
        }

        public void Pan(Vector2 canvasDelta)
        {
            if (_flat)
                return;
            _renderer.Pan(_state, canvasDelta, Math.Min(TextureSize.X, TextureSize.Y));
            _framePending = true;
        }

        public void Zoom(int delta)
        {
            if (_flat || delta == 0)
                return;
            float zoom = delta > 0 ? _state.Zoom * ZOOM_STEP : _state.Zoom / ZOOM_STEP;
            _state.Zoom = MathHelper.Clamp(zoom, _fitZoom * 0.2f, _fitZoom * 6f);
            _framePending = true;
        }

        // A new view: in 2D the frozen frame is taken again.
        void Moved()
        {
            _framePending = true;
            if (_flat)
                DropBackground();
        }

        void DropBackground()
        {
            _background = null;
            _captureRequested = false;
            _captureGeneration++;
            _flatDirty = true;
        }

        // ---- Picking -------------------------------------------------------------------------------------------------

        public bool TryPickFace(Vector2 canvasPixel, out Vector2 point)
        {
            point = Vector2.Zero;
            if (_face == null || _designXml == null)
                return false;
            RayD ray;
            if (!_renderer.TryGetViewRay(_state, CanvasSize, canvasPixel, out ray))
                return false;
            MatrixD toModel = MatrixD.Invert(_block.WorldMatrix);
            Vector3D origin = Vector3D.Transform(ray.Position, toModel);
            Vector3D direction = Vector3D.TransformNormal(ray.Direction, toModel);
            Vector3D normal = _face.Toward;
            double along = Vector3D.Dot(direction, normal);
            if (Math.Abs(along) < 1e-6d)
                return false;
            double t = Vector3D.Dot((Vector3D)_face.Origin - origin, normal) / along;
            if (t < 0d)
                return false;
            Vector3D offset = origin + direction * t - _face.Origin;
            // offset = u AxisU + v AxisV: the 2x2 normal equations.
            Vector3D a = _face.AxisU, b = _face.AxisV;
            double aa = Vector3D.Dot(a, a), ab = Vector3D.Dot(a, b), bb = Vector3D.Dot(b, b);
            double ao = Vector3D.Dot(a, offset), bo = Vector3D.Dot(b, offset);
            double det = aa * bb - ab * ab;
            if (Math.Abs(det) < 1e-18d)
                return false;
            double u = (ao * bb - bo * ab) / det, v = (bo * aa - ao * ab) / det;
            float size = WarningSignCatalog.VanillaAtlasSize;
            float x, y;
            _info.AtlasToDesign((float)(u * size), (float)(v * size), _designXml, out x, out y);
            point = new Vector2(x, y);
            return true;
        }

        public bool TryProject(Vector2 point, out Vector2 canvasPixel)
        {
            canvasPixel = Vector2.Zero;
            return _designXml != null && Project(_designXml, point, out canvasPixel);
        }

        bool Project(WarningDesignXml design, Vector2 point, out Vector2 canvasPixel)
        {
            canvasPixel = Vector2.Zero;
            if (_face == null)
                return false;
            Vector3 model = RuntimeMwmBuilder.WarningPosition(_face, _info, design, point, 0);
            return _renderer.TryProject(_state, CanvasSize, Vector3D.Transform((Vector3D)model, _block.WorldMatrix),
                out canvasPixel);
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _state.ClearIsolation();
            _state.ClearHiddenBlocks();
            _renderer.ClearModels();
            _renderer.Dispose();
            _texture.Dispose();
        }
    }
}
