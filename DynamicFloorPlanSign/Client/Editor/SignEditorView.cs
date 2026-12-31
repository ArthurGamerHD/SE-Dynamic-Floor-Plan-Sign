using Acrux.Controls;
using Acrux.Layout;
using DynamicFloorPlanSign.Client.Editor.Preview;

namespace DynamicFloorPlanSign.Client.Editor
{
    /// <summary>Code-behind of SignEditorView.xaml; InitializeComponent is generated from the markup.</summary>
    public sealed partial class SignEditorView : Window
    {
        public SignEditorView()
        {
            InitializeComponent();
        }

        internal Grid RootElement => Root;

        // The screen drives the preview and closes open drop-downs before the window on Escape.
        internal SignPreviewView PreviewElement => Preview;

        /// <summary>Closes the Add menu (after a pick).</summary>
        internal void HideAddMenu()
        {
            AddMenu.Hide();
        }

        internal ComboBox[] DropDowns => new[] { FontChoice, AlignChoice };
    }
}
