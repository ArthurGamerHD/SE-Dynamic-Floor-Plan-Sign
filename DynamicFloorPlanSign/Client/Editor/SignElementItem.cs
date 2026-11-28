using Acrux.Core.Input;
using Adk.Mvvm;

namespace DynamicFloorPlanSign.Client.Editor
{
    /// <summary>A row of the layer list.</summary>
    public sealed class SignElementItem : ObservableObject
    {
        public string Label { get; set; }
        /// <summary>Text and box layers: a letter for the kind; sprite layers show <see cref="Sprite"/> instead.</summary>
        public string Kind { get; set; }
        /// <summary>The sprite layer's sprite, shown as its thumbnail; null for text and boxes.</summary>
        public string Sprite { get; set; }
        public bool HasSprite { get { return !string.IsNullOrEmpty(Sprite); } }
        public bool HasKind { get { return string.IsNullOrEmpty(Sprite); } }
        public string GroupLabel { get; set; }
        public string Classes { get; set; }
        public ICommand SelectCommand { get; set; }
        /// <summary>Not the base: the row's grip drags it up or down the list.</summary>
        public bool CanMove { get; set; }
        /// <summary>Moves the layer by rows down the list (negative: up), as dragged (SignLayerRow).</summary>
        public System.Action<int> Move { get; set; }
        /// <summary>The row's place in the list (0 the topmost layer).</summary>
        public int Index { get; set; }
        /// <summary>The lowest place a layer can be dragged to (above the base).</summary>
        public int LastMovableIndex { get; set; }
    }
}
