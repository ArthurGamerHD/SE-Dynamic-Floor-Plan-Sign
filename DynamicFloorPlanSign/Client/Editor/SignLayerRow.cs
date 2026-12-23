using System;
using System.Collections.Generic;
using Acrux.Core;
using Acrux.Core.Input;
using Acrux.Layout;
using Acrux.Styling;
using VRageMath;

namespace DynamicFloorPlanSign.Client.Editor
{
    /// <summary>
    /// A row of the layer list (as the LCD mod's playlist rows): a click selects the layer, a drag on the grip at its
    /// right end moves it up or down the list. The row follows the pointer while dragged and the layer moves by the
    /// rows it passed when released. While it is dragged, the rows between its place and the one it would drop at
    /// slide a row up or down to make room, so the list shows where it lands.
    /// </summary>
    internal sealed class SignLayerRow : Acrux.Controls.Button
    {
        /// <summary>The grip's width, at the row's right end.</summary>
        const float HANDLE_WIDTH = 30f;
        /// <summary>The list's spacing between rows (SignEditorView.xaml).</summary>
        const float ROW_SPACING = 4f;

        bool _dragging;
        // How far the pointer moved since the press. Summed from the moves' deltas, taken in the parent's space:
        // the row's own space moves along with the drag's translation.
        float _offsetY;
        Vector2 _lastPoint;

        SignElementItem Item
        {
            get { return DataContext as SignElementItem; }
        }

        protected override void UpdatePseudoClasses()
        {
            base.UpdatePseudoClasses();
            PseudoClasses.Set(":dragging", _dragging);
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            if (e.Source != this || e.Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed)
                return;
            Vector2 point = e.GetPosition(this) + Bounds.Position;
            SignElementItem item = Item;
            _dragging = item != null && item.CanMove && point.X >= Bounds.Right - HANDLE_WIDTH;
            _offsetY = 0f;
            _lastPoint = e.GetPosition(Parent);
            if (_dragging)
                UpdatePseudoClasses();
            else
                base.OnPointerPressed(e);
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            if (e.Source != this || !e.Properties.IsLeftButtonPressed)
                return;
            if (!_dragging)
            {
                base.OnPointerMoved(e);
                return;
            }
            Vector2 current = e.GetPosition(Parent);
            _offsetY += current.Y - _lastPoint.Y;
            _lastPoint = current;
            RenderTransform = new TranslateTransform(0f, _offsetY);
            ShiftSiblings(DropRows());
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            if (e.Source != this || e.InitialPressMouseButton != MouseButton.Left)
                return;
            if (!_dragging)
            {
                base.OnPointerReleased(e);
                return;
            }
            _dragging = false;
            RenderTransform = null;
            UpdatePseudoClasses();
            int rows = DropRows();
            ShiftSiblings(0);
            SignElementItem item = Item;
            if (item != null && item.Move != null && rows != 0)
                item.Move(rows);
        }

        // Button clicks on release, before OnPointerReleased: no click for a drag by the handle.
        protected override void OnClick()
        {
            if (!_dragging)
                base.OnClick();
        }

        float Pitch
        {
            get { return Bounds.Height + ROW_SPACING; }
        }

        // The rows the layer would move by if dropped now: down the list positive, kept within the movable rows.
        int DropRows()
        {
            SignElementItem item = Item;
            float pitch = Pitch;
            if (item == null || pitch <= 0f)
                return 0;
            int rows = (int)Math.Round(_offsetY / pitch);
            int target = Math.Max(0, Math.Min(item.LastMovableIndex, item.Index + rows));
            return target - item.Index;
        }

        // The other rows make room: those between the row's place and its drop place slide one row toward the gap.
        void ShiftSiblings(int rows)
        {
            SignElementItem item = Item;
            IReadOnlyList<VisualElement> rowsInList = ListRows();
            if (item == null || rowsInList == null)
                return;
            float pitch = Pitch;
            int from = item.Index, to = item.Index + rows;
            for (int k = 0; k < rowsInList.Count; k++)
            {
                if (k == from)
                    continue;
                float shift = 0f;
                if (rows > 0 && k > from && k <= to)
                    shift = -pitch;
                else if (rows < 0 && k < from && k >= to)
                    shift = pitch;
                VisualElement other = rowsInList[k];
                other.RenderTransform = shift == 0f ? null : new TranslateTransform(0f, shift);
            }
        }

        // The list's rows in order (each the panel's child holding one row): the nearest StackPanel above the row.
        IReadOnlyList<VisualElement> ListRows()
        {
            for (VisualElement current = Parent; current != null; current = current.Parent)
            {
                if (current is StackPanel)
                    return current.VisualChildren;
            }
            return null;
        }
    }
}
