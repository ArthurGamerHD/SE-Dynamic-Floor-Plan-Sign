using System;
using System.Collections.Generic;
using Acrux.Core;
using Acrux.Core.Input;
using Acrux.Core.Invalidation;
using Acrux.Rendering;
using VRage.Game.ModAPI;
using VRageMath;

namespace DynamicFloorPlanSign.Client.Editor.Preview
{
    /// <summary>
    /// Shows the preview texture, letterboxed to its aspect, with outlines over it (the selection, the element under
    /// the pointer), and reports pointer input in the texture's canvas pixels: primary drag edits, secondary drag
    /// orbits, middle drag pans, the wheel scales or zooms.
    /// </summary>
    public sealed class SignPreviewView : VisualElement
    {
        static readonly TextureSource Bar = TextureSource.FromKey("SquareSimple");

        readonly List<Vector2[]> _outlines = new List<Vector2[]>();
        readonly List<Color> _outlineColors = new List<Color>();
        readonly List<float> _outlineWidths = new List<float>();
        Vector2 _lastSecondary;
        bool _pointerDown;
        Vector2 _lastMiddle;

        public IMyGeneratedTexture Texture { get; set; }
        public Vector2 CanvasSize { get; set; }
        public Color BackgroundColor { get; set; } = new Color(8, 10, 14);
        public Color FrameColor { get; set; } = new Color(60, 66, 76);

        /// <summary>Primary press at a canvas pixel.</summary>
        public Action<Vector2> Pressed { get; set; }
        /// <summary>Primary drag: the canvas pixel the pointer is at now.</summary>
        public Action<Vector2> Dragged { get; set; }
        public Action Released { get; set; }
        /// <summary>The canvas pixel under the pointer, or NaN when it left.</summary>
        public Action<Vector2> Hovered { get; set; }
        /// <summary>Secondary drag, in screen pixels.</summary>
        public Action<Vector2> Orbited { get; set; }
        /// <summary>Middle drag, in canvas pixels.</summary>
        public Action<Vector2> Panned { get; set; }
        /// <summary>Wheel over a canvas pixel. True when used.</summary>
        public Func<Vector2, int, bool> Scrolled { get; set; }

        /// <summary>Replaces the outlines: closed polygons in canvas pixels.</summary>
        public void SetOutlines(IList<Vector2[]> polygons, IList<Color> colors, IList<float> widths)
        {
            _outlines.Clear();
            _outlineColors.Clear();
            _outlineWidths.Clear();
            for (int i = 0; i < polygons.Count; i++)
            {
                _outlines.Add(polygons[i]);
                _outlineColors.Add(colors[i]);
                _outlineWidths.Add(widths[i]);
            }
            Invalidate(UiInvalidation.Render);
        }

        /// <summary>A new frame is on the texture.</summary>
        public void Refresh()
        {
            Invalidate(UiInvalidation.Render);
        }

        // The texture's place inside the bounds, keeping its aspect.
        RectangleF ImageRect
        {
            get
            {
                RectangleF bounds = Bounds;
                if (CanvasSize.X <= 0f || CanvasSize.Y <= 0f || bounds.Width <= 0f || bounds.Height <= 0f)
                    return bounds;
                float scale = Math.Min(bounds.Width / CanvasSize.X, bounds.Height / CanvasSize.Y);
                float width = CanvasSize.X * scale;
                float height = CanvasSize.Y * scale;
                return new RectangleF(bounds.X + (bounds.Width - width) * 0.5f, bounds.Y + (bounds.Height - height) * 0.5f,
                    width, height);
            }
        }

        Vector2 ToCanvas(Vector2 point)
        {
            RectangleF image = ImageRect;
            if (image.Width <= 0f || image.Height <= 0f)
                return Vector2.Zero;
            return new Vector2((point.X - image.X) / image.Width * CanvasSize.X,
                (point.Y - image.Y) / image.Height * CanvasSize.Y);
        }

        Vector2 FromCanvas(Vector2 pixel)
        {
            RectangleF image = ImageRect;
            return new Vector2(image.X + pixel.X / CanvasSize.X * image.Width,
                image.Y + pixel.Y / CanvasSize.Y * image.Height);
        }

        protected override bool HitTestSelf(Vector2 point)
        {
            return true;
        }

        protected override void DrawSelf(RenderContext context)
        {
            context.Fill(Bounds, BackgroundColor);
            if (Texture != null && Texture.IsValid)
                context.Texture(Texture.MaterialId, ImageRect, Color.White);
            for (int i = 0; i < _outlines.Count; i++)
            {
                Vector2[] polygon = _outlines[i];
                for (int p = 0; p < polygon.Length; p++)
                    DrawLine(context, FromCanvas(polygon[p]), FromCanvas(polygon[(p + 1) % polygon.Length]),
                        _outlineColors[i], _outlineWidths[i]);
            }
            context.Border(Bounds, FrameColor, 1);
        }

        static void DrawLine(RenderContext context, Vector2 from, Vector2 to, Color color, float width)
        {
            Vector2 delta = to - from;
            float length = delta.Length();
            if (length < 0.5f)
                return;
            Vector2 center = (from + to) * 0.5f;
            var bar = new RectangleF(center.X - length * 0.5f, center.Y - width * 0.5f, length, width);
            context.DrawTexture(Bar, bar, color, (float)Math.Atan2(delta.Y, delta.X));
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            if (e.Source != this || e.Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed)
                return;
            Vector2 point = e.GetPosition(this) + Bounds.Position;
            _pointerDown = true;
            if (Pressed != null)
                Pressed(ToCanvas(point));
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            if (e.Source != this || !e.Properties.IsLeftButtonPressed)
                return;
            Vector2 point = e.GetPosition(this) + Bounds.Position;
            if (IsPressed && Dragged != null)
                Dragged(ToCanvas(point));
        }

        internal override void PointerHovered(Vector2 point)
        {
            if (Hovered != null)
                Hovered(ToCanvas(point));
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            if (e.Source != this || e.InitialPressMouseButton != MouseButton.Left)
                return;
            _pointerDown = false;
            if (Released != null)
                Released();
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            // Also raised after every release: only a press that ended without one (the view left the tree).
            if (!_pointerDown)
                return;
            _pointerDown = false;
            if (Released != null)
                Released();
            if (Hovered != null)
                Hovered(new Vector2(float.NaN, float.NaN));
        }

        internal override void SecondaryPointerPressed(Vector2 point)
        {
            _lastSecondary = point;
        }

        internal override void SecondaryPointerMoved(Vector2 point, Vector2 delta)
        {
            if (Orbited != null)
                Orbited(point - _lastSecondary);
            _lastSecondary = point;
        }

        internal override void MiddlePointerPressed(Vector2 point)
        {
            _lastMiddle = point;
        }

        internal override void MiddlePointerMoved(Vector2 point, Vector2 delta)
        {
            if (Panned != null)
                Panned(ToCanvas(point) - ToCanvas(_lastMiddle));
            _lastMiddle = point;
        }

        internal override bool PointerScrolled(Vector2 point, int delta)
        {
            return Scrolled != null && Scrolled(ToCanvas(point), delta);
        }
    }
}
