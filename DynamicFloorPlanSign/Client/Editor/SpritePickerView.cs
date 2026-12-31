using Acrux.Controls;
using Acrux.Layout;

namespace DynamicFloorPlanSign.Client.Editor
{
    /// <summary>Code-behind of SpritePickerView.xaml; InitializeComponent is generated from the markup.</summary>
    public sealed partial class SpritePickerView : Window
    {
        public SpritePickerView(SpritePickerViewModel model)
        {
            DataContext = model;
            InitializeComponent();
        }

        internal Grid RootElement => Root;

        internal void FocusSearch()
        {
            SearchBox.Focus();
        }
    }
}
