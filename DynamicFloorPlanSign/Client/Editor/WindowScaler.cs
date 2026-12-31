using System;
using System.IO;
using System.Xml.Serialization;
using Acrux.Controls;
using Acrux.Controls.Primitives;
using Acrux.Core;
using Acrux.Core.Input;
using Acrux.Layout;
using Acrux.Styling;
using Sandbox.ModAPI;
using VRage.Utils;
using VRageMath;

namespace DynamicFloorPlanSign.Client.Editor
{
    /// <summary>The editor's window settings, as kept in the player's local storage. Public for XmlSerializer.</summary>
    [XmlRoot("SignEditorWindow")]
    public class SignEditorWindowXml
    {
        [XmlAttribute("scale")] public float Scale = 1f;
    }

    /// <summary>
    /// The scale of the editor's screen: its window tree's render scaling, so the editor and its dialogs grow with
    /// everything in them. Dragging the invisible grips on a window's left, right and bottom edges and bottom corners
    /// raises it from 1; it is kept in the player's local storage.
    /// </summary>
    internal sealed class WindowScaler
    {
        const string FILE = "SignEditorWindow.xml";
        const float GRIP = 10f;
        const float CORNER = 20f;

        // As dragged; a smaller screen shows less of it without forgetting it.
        float _wanted;
        float _saved;
        float _maximum = 1f;
        float _applied = 1f;
        Vector2 _origin;

        public WindowScaler()
        {
            _wanted = _saved = Load();
        }

        /// <summary>Whether a drag changed the scale since the last <see cref="Arrange"/>.</summary>
        public bool NeedsArrange
        {
            get { return _applied != Scale; }
        }

        float Scale
        {
            get { return MathHelper.Clamp(_wanted, 1f, _maximum); }
        }

        /// <summary>Lays the tree out in the viewport, scaled as far as a window of this size stays within the room.</summary>
        public void Arrange(VisualTree tree, RectangleF viewport, Vector2 windowSize, Vector2 room)
        {
            _maximum = Math.Max(1f, Math.Min(room.X / windowSize.X, room.Y / windowSize.Y));
            _applied = Scale;
            _origin = viewport.Position;
            tree.ArrangeViewport(viewport, _applied);
        }

        /// <param name="window">A window centered on the screen.</param>
        /// <param name="root">The panel that fills its client area.</param>
        public void AddGrips(Window window, Grid root)
        {
            AddGrip(window, root, HorizontalAlignment.Left, VerticalAlignment.Stretch, PointerCursor.SizeWestEast, -1, 0);
            AddGrip(window, root, HorizontalAlignment.Right, VerticalAlignment.Stretch, PointerCursor.SizeWestEast, 1, 0);
            AddGrip(window, root, HorizontalAlignment.Stretch, VerticalAlignment.Bottom, PointerCursor.SizeNorthSouth, 0, 1);
            AddGrip(window, root, HorizontalAlignment.Left, VerticalAlignment.Bottom, PointerCursor.BottomLeftCorner, -1, 1);
            AddGrip(window, root, HorizontalAlignment.Right, VerticalAlignment.Bottom, PointerCursor.BottomRightCorner, 1, 1);
        }

        void AddGrip(Window window, Grid root, HorizontalAlignment horizontal, VerticalAlignment vertical, PointerCursor cursor, int x, int y)
        {
            bool corner = x != 0 && y != 0;
            var grip = new Thumb
            {
                HorizontalAlignment = horizontal,
                VerticalAlignment = vertical,
                Cursor = cursor,
                Background = new SolidColorBrush(new Color(0, 0, 0, 0))
            };
            if (x != 0)
                grip.Width = corner ? CORNER : GRIP;
            if (y != 0)
                grip.Height = corner ? CORNER : GRIP;

            var point = Vector2.Zero;
            var startPixel = Vector2.Zero;
            float startScale = 1f;
            grip.DragStarted += (sender, e) =>
            {
                point = e.Vector;
                startPixel = ToPixels(point);
                startScale = _applied;
            };
            grip.DragDelta += (sender, e) =>
            {
                // Measured in pixels: the units of the events change with the scale during the drag.
                point += e.Vector;
                Vector2 moved = ToPixels(point) - startPixel;
                Vector2 half = (window.FrameSize ?? Vector2.One) * 0.5f;
                float byWidth = moved.X * x / half.X, byHeight = moved.Y * y / half.Y;
                float change = corner ? Math.Max(byWidth, byHeight) : byWidth + byHeight;
                _wanted = MathHelper.Clamp(startScale + change, 1f, _maximum);
            };
            root.AddChild(grip);
        }

        Vector2 ToPixels(Vector2 point)
        {
            return _origin + (point - _origin) * _applied;
        }

        /// <summary>Keeps the scale for the next opening.</summary>
        public void Save()
        {
            if (_wanted == _saved)
                return;
            _saved = _wanted;
            try
            {
                using (TextWriter writer = MyAPIGateway.Utilities.WriteFileInLocalStorage(FILE, typeof(DynamicFloorPlanSignSession)))
                    writer.Write(MyAPIGateway.Utilities.SerializeToXML(new SignEditorWindowXml { Scale = _wanted }));
            }
            catch (Exception e)
            {
                MyLog.Default.WriteLineAndConsole("DynamicFloorPlanSign: could not save the editor's scale: " + e.Message);
            }
        }

        static float Load()
        {
            try
            {
                if (!MyAPIGateway.Utilities.FileExistsInLocalStorage(FILE, typeof(DynamicFloorPlanSignSession)))
                    return 1f;
                using (TextReader reader = MyAPIGateway.Utilities.ReadFileInLocalStorage(FILE, typeof(DynamicFloorPlanSignSession)))
                {
                    float scale = MyAPIGateway.Utilities.SerializeFromXML<SignEditorWindowXml>(reader.ReadToEnd()).Scale;
                    return scale >= 1f ? scale : 1f;
                }
            }
            catch (Exception e)
            {
                MyLog.Default.WriteLineAndConsole("DynamicFloorPlanSign: could not read the editor's scale: " + e.Message);
                return 1f;
            }
        }
    }
}
