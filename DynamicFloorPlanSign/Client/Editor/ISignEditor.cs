using System;
using System.Collections.Generic;
using VRage.Game.ModAPI;
using VRageMath;

namespace DynamicFloorPlanSign.Client.Editor
{
    /// <summary>
    /// What <see cref="SignEditorScreen"/> asks of the editor's model. Points are design units on the sign face (+Y
    /// down); the preview scene converts.
    /// </summary>
    internal interface ISignEditorModel
    {
        /// <summary>Set by the screen while Ctrl is held: clicks add to the selection instead of replacing it.</summary>
        bool AddToSelection { get; set; }
        /// <summary>Set by the screen: false while Alt is held, so a drag places freely.</summary>
        bool Snapping { get; set; }

        void PressAt(Vector2 point);
        void DragTo(Vector2 point);
        void EndDrag();
        /// <summary>Wheel over the sign: true when it resized the selection (otherwise the view zooms).</summary>
        bool ScaleAt(Vector2 point, int delta);
        void DeleteSelected();
        void RotateSelected(int degrees);
        /// <summary>Arrow keys: <paramref name="dy"/> positive moves up on screen.</summary>
        void NudgeSelected(int dx, int dy);
        void DuplicateSelected();
        void Undo();
        void Redo();
        void GroupSelected();
        void UngroupSelected();

        List<Vector2[]> SnapGuides();
        List<Vector2[]> SelectionOutlines();
        List<Vector2[]> HoverOutlines(Vector2 point);

        event Action DesignChanged;
        event Action OutlinesChanged;
        event Action ResetViewRequested;
        /// <summary>Apply with the normalized design.</summary>
        event Action<string> Applied;
        event Action Closed;
    }

    /// <summary>What <see cref="SignEditorScreen"/> asks of an editor's preview.</summary>
    internal interface ISignPreviewScene : IDisposable
    {
        IMyGeneratedTexture Texture { get; }
        Vector2 CanvasSize { get; }
        Action FramePublished { get; set; }

        void Tick();
        void ResetView();
        void Orbit(Vector2 delta);
        void Pan(Vector2 canvasDelta);
        void Zoom(int delta);
        /// <summary>The point on the face under a canvas pixel, in the model's units.</summary>
        bool TryPickFace(Vector2 canvasPixel, out Vector2 point);
        /// <summary>Where a point on the face (the model's units) shows on the canvas.</summary>
        bool TryProject(Vector2 point, out Vector2 canvasPixel);
    }
}
