using System;
using System.Collections.Generic;
using System.Globalization;
using Acrux.Core.Input;
using Adk.Mvvm;
using DynamicFloorPlanSign.Common.Warning;
using VRageMath;

namespace DynamicFloorPlanSign.Client.Editor
{
    /// <summary>
    /// The sign editor (<see cref="SignEditorView"/>), for floor plan and warning signs alike: a working copy of the
    /// design's layers, the selection and the tools, client-side only. Points are design units (+Y down; warning signs:
    /// atlas pixels, floor plan signs: tenths of a millimetre, shown as millimetres). Layers sharing a group select and
    /// move together. Apply hands the normalized design XML to the session; the sign's own vanilla design is stored as
    /// nothing.
    /// </summary>
    public sealed partial class SignEditorViewModel : ObservableObject, ISignEditorModel
    {
        // In design units of a warning sign (atlas pixels); a floor plan sign's are tenths of a millimetre, see _unit.
        const float SNAP_DISTANCE = 6f;
        const float SCALE_STEP = 1.05f;
        const int DUPLICATE_OFFSET = 12;
        const string DEFAULT_ICON = "Shapes/Disc";
        const string DEFAULT_COLOR = "#000000";
        // The classic label's line: the band's height, tenths of a millimetre.
        const int FLOOR_PLAN_TEXT_HEIGHT = 796;

        // The color picker's samples: black, white, the sign yellow, red, green, blue, lime and gray.
        static readonly Color[] InkSampleColors =
        {
            new Color(0x00, 0x00, 0x00), new Color(0xFF, 0xFF, 0xFF), new Color(0xF6, 0xBE, 0x0E),
            new Color(0xB9, 0x1A, 0x2A), new Color(0x00, 0x89, 0x54), new Color(0x1F, 0x5A, 0x96),
            new Color(0x7E, 0xBD, 0x42), new Color(0x5D, 0x64, 0x59)
        };
        static readonly string[] AlignNames = { "Left", "Center", "Right" };
        static readonly WarningTextAlign[] AlignValues = { WarningTextAlign.Left, WarningTextAlign.Center, WarningTextAlign.Right };

        readonly WarningSignInfo _info;
        readonly string _initialDesign;
        readonly List<WarningLayerXml> _layers = new List<WarningLayerXml>();
        readonly List<WarningLayerXml> _selection = new List<WarningLayerXml>();
        readonly Dictionary<WarningLayerXml, Vector2I> _dragOrigins = new Dictionary<WarningLayerXml, Vector2I>();
        readonly List<Vector2[]> _guides = new List<Vector2[]>();
        readonly List<string> _fonts = new List<string>();
        readonly List<string> _icons = new List<string>();
        readonly List<string> _images = new List<string>();
        readonly List<SpriteOption> _iconNames = new List<SpriteOption>();
        readonly List<SpriteOption> _imageNames = new List<SpriteOption>();
        // Design units per warning sign pixel, for the tools' sizes and steps.
        readonly float _unit;
        int _designWidth;
        int _designHeight;
        int _designTurn;
        WarningLayerXml _primary;
        string _placing;
        Vector2 _dragStart;
        bool _dragging;
        bool _updating;

        IReadOnlyList<SignElementItem> _elementItems = new SignElementItem[0];
        string _selectionText = string.Empty;
        bool _hasSelection, _isTextSelected, _isSpriteSelected, _isRectSelected, _isColorable;
        string _selectedText = string.Empty;
        int _selectedFontIndex, _selectedAlignIndex = 1;
        bool _ownColorOption;
        // The selected base's original main color; white until the atlas is decoded.
        Color _baseColor = Color.White;
        bool _baseColorRequested;
        string _selectedColor = DEFAULT_COLOR;
        float _selectedHeight, _selectedSpacing, _selectedSqueeze, _selectedSize, _selectedBoxWidth, _selectedRadius,
            _selectedRotation;
        string _selectedSprite = string.Empty, _selectedSpriteName = string.Empty;
        bool _canApply = true;
        // The 2D view first: the frame of the sign square on, the design painted over it exactly.
        bool _isFlat = true;
        string _addToolClasses = "tool-button", _addToolText = ADD_TEXT;
        const string ADD_TEXT = "+ Add";

        internal SignEditorViewModel(string title, string subtitle, WarningSignInfo info, string design)
        {
            Title = title;
            Subtitle = subtitle;
            _info = info;
            _initialDesign = design;
            _unit = info.IsFloorPlan ? 10f : 1f;

            // Fonts: a floor plan sign's own first (the classic label's), then the atlas's; a warning sign's the other way.
            var signFonts = new List<string> { SignFontTextLayout.DEFAULT_FONT };
            Common.Fonts.SignFonts.GetTagNames(signFonts);
            if (info.IsFloorPlan)
            {
                _fonts.AddRange(signFonts);
                _fonts.AddRange(SignAtlasMap.FontNames());
            }
            else
            {
                _fonts.AddRange(SignAtlasMap.FontNames());
                _fonts.AddRange(signFonts);
            }

            // Sprites by kind, each group in name order.
            AddSprites(_icons, _iconNames, SignSpriteKind.Mask, "Icons/");
            AddSprites(_icons, _iconNames, SignSpriteKind.Mask, "Catalog/");
            AddSprites(_icons, _iconNames, SignSpriteKind.Mask, "Shapes/");
            AddSprites(_icons, _iconNames, SignSpriteKind.Mask, "Bases/");
            // A floor plan's frame last, so a deleted frame can still be picked again as an icon.
            if (info.IsFloorPlan)
                AddSprites(_icons, _iconNames, SignSpriteKind.Mask, "FloorPlan/");
            // Other mods' last, color ones too: picking one makes the icon an image.
            AddSprites(_icons, _iconNames, SignAtlasMap.ModSpriteNames());
            AddSprites(_images, _imageNames, SignSpriteKind.Color, "FloorPlan/");
            AddSprites(_images, _imageNames, SignSpriteKind.Color, "Bases/");

            // The sliders' ranges follow the face's size; the boxes at their ends show lengths in the face's units.
            float w = info.DesignWidth, h = info.DesignHeight;
            float length = info.IsFloorPlan ? 0.1f : 1f;
            LengthUnit = info.IsFloorPlan ? "mm" : "px";
            TextHeightMinimum = 6f * _unit;
            TextHeightMaximum = info.IsFloorPlan ? h : 300f;
            SizeMinimum = 8f * _unit;
            SizeMaximum = info.IsFloorPlan ? w : 1000f;
            BoxWidthMinimum = _unit;
            BoxWidthMaximum = info.IsFloorPlan ? w : 1000f;
            BoxHeightMinimum = _unit;
            BoxHeightMaximum = info.IsFloorPlan ? h : 1000f;
            RadiusMaximum = info.IsFloorPlan ? h / 2f : 200f;
            _inputs = new SliderInputs(this);
            _inputs.Add(nameof(SelectedHeight), nameof(SelectedHeightInput), TextHeightMinimum, TextHeightMaximum, () => SelectedHeight, v => SelectedHeight = v, length);
            _inputs.Add(nameof(SelectedSpacing), nameof(SelectedSpacingInput), -20f, 60f, () => SelectedSpacing, v => SelectedSpacing = v);
            _inputs.Add(nameof(SelectedSqueeze), nameof(SelectedSqueezeInput), 40f, 160f, () => SelectedSqueeze, v => SelectedSqueeze = v);
            _inputs.Add(nameof(SelectedSize), nameof(SelectedSizeInput), SizeMinimum, SizeMaximum, () => SelectedSize, v => SelectedSize = v, length);
            _inputs.Add(nameof(SelectedBoxWidth), nameof(SelectedBoxWidthInput), BoxWidthMinimum, BoxWidthMaximum, () => SelectedBoxWidth, v => SelectedBoxWidth = v, length);
            _inputs.Add(nameof(SelectedBoxHeight), nameof(SelectedBoxHeightInput), BoxHeightMinimum, BoxHeightMaximum, () => SelectedBoxHeight, v => SelectedBoxHeight = v, length);
            _inputs.Add(nameof(SelectedRadius), nameof(SelectedRadiusInput), 0f, RadiusMaximum, () => SelectedRadius, v => SelectedRadius = v, length);
            _inputs.Add(nameof(SelectedRotation), nameof(SelectedRotationInput), 0f, 359f, () => SelectedRotation, v => SelectedRotation = v);

            AddTextCommand = new DelegateCommand(_ => PickAdd("text"));
            AddIconCommand = new DelegateCommand(_ => PickAdd("icon"));
            AddBoxCommand = new DelegateCommand(_ => PickAdd("box"));
            AddCircleCommand = new DelegateCommand(_ => PickAdd("circle"));
            AddMarkerCommand = new DelegateCommand(_ => PickAdd("marker"));
            SaveCommand = new DelegateCommand(_ => Save());
            PickSpriteCommand = new DelegateCommand(_ => { if (SpritePickRequested != null) SpritePickRequested(); });
            OpenCommand = new DelegateCommand(_ => { if (OpenRequested != null) OpenRequested(); });
            ImportExportCommand = new DelegateCommand(_ => { if (ImportExportRequested != null) ImportExportRequested(); });
            MoveUpCommand = new DelegateCommand(_ => MoveSelected(1));
            MoveDownCommand = new DelegateCommand(_ => MoveSelected(-1));
            DuplicateCommand = new DelegateCommand(_ => DuplicateSelected());
            DeleteCommand = new DelegateCommand(_ => DeleteSelected());
            GroupCommand = new DelegateCommand(_ => GroupSelected());
            FlipCommand = new DelegateCommand(_ => FlipSelected());
            TurnBaseLeftCommand = new DelegateCommand(_ => TurnBase(90));
            TurnBaseRightCommand = new DelegateCommand(_ => TurnBase(-90));
            OwnColorCommand = new DelegateCommand(_ => UseOwnColor());
            UngroupCommand = new DelegateCommand(_ => UngroupSelected());
            RevertCommand = new DelegateCommand(_ => Load(_initialDesign));
            ResetViewCommand = new DelegateCommand(_ => { if (ResetViewRequested != null) ResetViewRequested(); });
            ToggleFlatCommand = new DelegateCommand(_ => IsFlat = !IsFlat);
            CancelCommand = new DelegateCommand(_ => { if (Closed != null) Closed(); });
            ApplyCommand = new DelegateCommand(_ => Apply());

            Load(_initialDesign);
        }

        static void AddSprites(List<string> values, List<SpriteOption> names, SignSpriteKind kind, string prefix)
        {
            AddSprites(values, names, SignAtlasMap.SpriteNames(kind, prefix));
        }

        static void AddSprites(List<string> values, List<SpriteOption> names, List<string> sprites)
        {
            sprites.Sort((a, b) => string.Compare(SpriteNames.Of(a), SpriteNames.Of(b), StringComparison.CurrentCultureIgnoreCase));
            foreach (string sprite in sprites)
            {
                if (values.Contains(sprite))
                    continue;
                values.Add(sprite);
                names.Add(new SpriteOption { Sprite = sprite, Name = SpriteNames.Of(sprite), Group = SpriteNames.GroupOf(sprite) });
            }
        }

        public string Title { get; private set; }
        public string Subtitle { get; private set; }
        public IReadOnlyList<string> FontOptions { get { return _fonts; } }
        public IReadOnlyList<string> AlignOptions { get { return AlignNames; } }

        /// <summary>The color picker's sample row.</summary>
        public IList<Color> InkSamples { get { return InkSampleColors; } }

        /// <summary>
        /// The selection has a color of its own to go back to (no color set): sign-font text its font's ink (as the
        /// classic labels), a base its original color.
        /// </summary>
        public bool CanUseOwnColor { get { return _ownColorOption; } }

        public string OwnColorText { get { return _primary is WarningImageLayerXml ? "Original" : "Font ink"; } }

        // The sliders' ranges, in design units (see the constructor).
        public float TextHeightMinimum { get; private set; }
        public float TextHeightMaximum { get; private set; }
        public float SizeMinimum { get; private set; }
        public float SizeMaximum { get; private set; }
        public float BoxWidthMinimum { get; private set; }
        public float BoxWidthMaximum { get; private set; }
        public float BoxHeightMinimum { get; private set; }
        public float BoxHeightMaximum { get; private set; }
        public float RadiusMaximum { get; private set; }
        /// <summary>The unit the length boxes show ("mm" on floor plan signs, "px" on warning signs).</summary>
        public string LengthUnit { get; private set; }

        public ICommand AddTextCommand { get; private set; }
        public ICommand AddIconCommand { get; private set; }
        public ICommand AddBoxCommand { get; private set; }
        public ICommand AddCircleCommand { get; private set; }
        public ICommand SaveCommand { get; private set; }
        public ICommand OpenCommand { get; private set; }
        public ICommand ImportExportCommand { get; private set; }

        string _saveName = "My sign";

        /// <summary>The sign as the preview shows it, for a saved design's picture (set by the screen).</summary>
        internal Func<int, byte[]> ThumbnailProvider { get; set; }

        /// <summary>The name Save stores the design under.</summary>
        public string SaveName
        {
            get { return _saveName; }
            set { RaiseAndSetIfChanged(ref _saveName, value ?? string.Empty, nameof(SaveName)); }
        }

        /// <summary>Load... was pressed: the screen shows the file picker (saved signs and vanilla templates).</summary>
        public event Action OpenRequested;
        public ICommand PickSpriteCommand { get; private set; }
        /// <summary>The sprite button: the screen opens the icon dialog with <see cref="SpriteOptions"/>.</summary>
        public event Action SpritePickRequested;
        /// <summary>Import / Export was pressed: the screen opens the text screen with <see cref="ExportText"/>.</summary>
        public event Action ImportExportRequested;
        public ICommand MoveUpCommand { get; private set; }
        public ICommand MoveDownCommand { get; private set; }
        public ICommand DuplicateCommand { get; private set; }
        public ICommand DeleteCommand { get; private set; }
        public ICommand GroupCommand { get; private set; }
        public ICommand FlipCommand { get; private set; }
        public ICommand TurnBaseLeftCommand { get; private set; }
        public ICommand TurnBaseRightCommand { get; private set; }
        public ICommand AddMarkerCommand { get; private set; }

        /// <summary>A floor plan sign: the Add menu offers the classic marker (chevron and brackets).</summary>
        public bool CanAddMarker { get { return _info.IsFloorPlan; } }
        public ICommand OwnColorCommand { get; private set; }
        public ICommand UngroupCommand { get; private set; }
        public ICommand RevertCommand { get; private set; }
        public ICommand ResetViewCommand { get; private set; }
        public ICommand ToggleFlatCommand { get; private set; }
        public ICommand CancelCommand { get; private set; }
        public ICommand ApplyCommand { get; private set; }

        public bool AddToSelection { get; set; }
        public bool Snapping { get; set; } = true;

        public event Action DesignChanged;
        public event Action OutlinesChanged;
        public event Action ResetViewRequested;
        public event Action<string> Applied;
        public event Action Closed;
        /// <summary>The 2D / 3D toggle changed (<see cref="IsFlat"/>).</summary>
        public event Action FlatModeChanged;

        // ---- Bound state ---------------------------------------------------------------------------------------------

        public IReadOnlyList<SignElementItem> Elements
        {
            get { return _elementItems; }
            private set { RaiseAndSetIfChanged(ref _elementItems, value, nameof(Elements)); }
        }

        public string SelectionText
        {
            get { return _selectionText; }
            private set { RaiseAndSetIfChanged(ref _selectionText, value, nameof(SelectionText)); }
        }

        public bool HasSelection
        {
            get { return _hasSelection; }
            private set { RaiseAndSetIfChanged(ref _hasSelection, value, nameof(HasSelection)); }
        }

        public bool IsTextSelected
        {
            get { return _isTextSelected; }
            private set { RaiseAndSetIfChanged(ref _isTextSelected, value, nameof(IsTextSelected)); }
        }

        /// <summary>An icon (mask) or a base (image) is selected: the sprite and size properties.</summary>
        public bool IsSpriteSelected
        {
            get { return _isSpriteSelected; }
            private set { RaiseAndSetIfChanged(ref _isSpriteSelected, value, nameof(IsSpriteSelected)); }
        }

        public bool IsRectSelected
        {
            get { return _isRectSelected; }
            private set { RaiseAndSetIfChanged(ref _isRectSelected, value, nameof(IsRectSelected)); }
        }

        /// <summary>The selection has a color (text, icon, box; not a base).</summary>
        public bool IsColorable
        {
            get { return _isColorable; }
            private set { RaiseAndSetIfChanged(ref _isColorable, value, nameof(IsColorable)); }
        }

        public bool IsFlat
        {
            get { return _isFlat; }
            set
            {
                if (!RaiseAndSetIfChanged(ref _isFlat, value, nameof(IsFlat)))
                    return;
                RaisePropertyChanged<string>(nameof(ViewModeText));
                RaisePropertyChanged<bool>(nameof(IsPerspective));
                if (FlatModeChanged != null)
                    FlatModeChanged();
            }
        }

        public string ViewModeText
        {
            get { return _isFlat ? "3D view" : "2D view"; }
        }

        /// <summary>The Add button: highlighted while placing.</summary>
        public string AddToolClasses
        {
            get { return _addToolClasses; }
            private set { RaiseAndSetIfChanged(ref _addToolClasses, value, nameof(AddToolClasses)); }
        }

        /// <summary>"+ Add", or what is being placed ("+ Text" ...).</summary>
        public string AddToolText
        {
            get { return _addToolText; }
            private set { RaiseAndSetIfChanged(ref _addToolText, value, nameof(AddToolText)); }
        }

        /// <summary>A pick from the Add menu (Text, Icon, Box): the view closes the menu.</summary>
        public event Action AddMenuPicked;

        void PickAdd(string kind)
        {
            Action picked = AddMenuPicked;
            if (picked != null)
                picked();
            BeginPlacing(kind);
        }

        /// <summary>The reset button's icon: a circular arrow in a 16 x 16 box.</summary>
        public Acrux.Media.Geometry ResetViewIcon
        {
            get
            {
                return _resetViewIcon ?? (_resetViewIcon = Acrux.Media.Geometry.Parse(
                    "M10.8 3.2 L8.5 2.5 L6.1 2.8 L4.1 4.1 L2.8 6.1 L2.5 8.5 L3.2 10.8 L4.8 12.5 L7.0 13.4 L9.4 13.3 " +
                    "L11.5 12.2 L13.0 10.3 L13.5 8.0 M11.3 10.2 L13.5 8.0 L15.7 10.2"));
            }
        }

        Acrux.Media.Geometry _resetViewIcon;

        /// <summary>The 3D view (the reset button shows; the 2D view is always head-on).</summary>
        public bool IsPerspective
        {
            get { return !IsFlat; }
        }

        public string SelectedSprite
        {
            get { return _selectedSprite; }
            private set { RaiseAndSetIfChanged(ref _selectedSprite, value, nameof(SelectedSprite)); }
        }

        public string SelectedSpriteName
        {
            get { return _selectedSpriteName; }
            private set { RaiseAndSetIfChanged(ref _selectedSpriteName, value, nameof(SelectedSpriteName)); }
        }

        /// <summary>The sprites the selected icon or base can take.</summary>
        internal List<SpriteOption> SpriteOptions()
        {
            var image = _primary as WarningImageLayerXml;
            if (!IsBase(_primary))
                return image == null || _icons.Contains(image.Sprite) ? _iconNames : _imageNames;
            // A base swaps for another base only, so it stays one.
            return (image == null ? _iconNames : _imageNames)
                .FindAll(o => o.Sprite.StartsWith("Bases/", StringComparison.Ordinal));
        }

        /// <summary>Gives the selected icon or base another sprite.</summary>
        internal void PickSprite(string sprite)
        {
            var mask = _primary as WarningMaskLayerXml;
            var image = _primary as WarningImageLayerXml;
            if (mask == null && image == null || string.Equals(SpriteOf(_primary), sprite, StringComparison.Ordinal))
                return;
            float cx, cy;
            Center(_primary, out cx, out cy);
            SignSprite info;
            SignAtlasMap.TryGetSprite(sprite, out info);
            if (info != null && mask != null && info.Kind == SignSpriteKind.Color)
                Replace(mask, new WarningImageLayerXml { Sprite = sprite });
            else if (info != null && image != null && info.Kind == SignSpriteKind.Mask)
                Replace(image, new WarningMaskLayerXml { Sprite = sprite, Color = DEFAULT_COLOR });
            else if (mask != null)
                mask.Sprite = sprite;
            else
                image.Sprite = sprite;
            // The new sprite at its own proportions, as big as the old one was wide.
            if (info != null && _primary.Width > 0)
                _primary.Height = Math.Max(1, (int)Math.Round(_primary.Width * (float)info.Height / info.Width));
            PlaceCenter(_primary, cx, cy);
            if (IsBase(_primary))
                FitBase();
            Edited(true);
        }

        public string SelectedText
        {
            get { return _selectedText; }
            set
            {
                if (!RaiseAndSetIfChanged(ref _selectedText, value ?? string.Empty, nameof(SelectedText)) || _updating)
                    return;
                var text = _primary as WarningTextLayerXml;
                if (text == null)
                    return;
                text.Text = _selectedText;
                FitTextWidth(text);
                Edited(false);
            }
        }

        public int SelectedFontIndex
        {
            get { return _selectedFontIndex; }
            set
            {
                if (!RaiseAndSetIfChanged(ref _selectedFontIndex, value, nameof(SelectedFontIndex)) || _updating ||
                    value < 0 || value >= _fonts.Count)
                    return;
                var text = _primary as WarningTextLayerXml;
                if (text == null)
                    return;
                text.Font = _fonts[value];
                FitTextWidth(text);
                Edited(false);
            }
        }

        /// <summary>The selection's color as "#RRGGBB"; typed colors apply once they parse.</summary>
        public string SelectedColor
        {
            get { return _selectedColor; }
            set
            {
                if (!RaiseAndSetIfChanged(ref _selectedColor, value ?? string.Empty, nameof(SelectedColor)))
                    return;
                RaisePropertyChanged<Color>(nameof(SelectedInk));
                if (_updating)
                    return;
                int rgb;
                string color;
                if (WarningDesignCodec.TryParseColor(_selectedColor, out rgb))
                    color = WarningDesignCodec.FormatColor(rgb);
                else if (_ownColorOption && _selectedColor.Trim().Length == 0)
                    color = null;
                else
                    return;
                foreach (WarningLayerXml layer in _selection)
                    SetColor(layer, color);
                Edited(false);
            }
        }

        /// <summary>
        /// The selection's color for the color picker (font ink shows as white, a base's own color as it is); a picked
        /// color applies to the selection as <see cref="SelectedColor"/>.
        /// </summary>
        public Color SelectedInk
        {
            get
            {
                int rgb;
                return WarningDesignCodec.TryParseColor(_selectedColor, out rgb)
                    ? new Color((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF)
                    : _primary is WarningImageLayerXml ? _baseColor : Color.White;
            }
            set
            {
                if (_updating)
                    return;
                string color = WarningDesignCodec.FormatColor((value.R << 16) | (value.G << 8) | value.B);
                if (string.Equals(color, _selectedColor, StringComparison.OrdinalIgnoreCase))
                    return;
                SelectedColor = color;
            }
        }

        /// <summary>Back to the font's own ink (sign-font text) or the base's original color.</summary>
        void UseOwnColor()
        {
            if (_ownColorOption)
                SelectedColor = string.Empty;
        }

        void RefreshBaseColor()
        {
            var image = _primary as WarningImageLayerXml;
            SignSprite sprite;
            if (image == null || !SignAtlasMap.TryGetSprite(image.Sprite, out sprite))
                return;
            SignAtlasPixels atlas;
            // One callback is enough, however often the selection refreshes meanwhile.
            Action onReady = _baseColorRequested ? null : (Action)RefreshSelection;
            _baseColorRequested = true;
            if (SignAtlasPixels.TryGet(onReady, out atlas))
                _baseColor = atlas.MainColor(sprite);
        }

        public int SelectedAlignIndex
        {
            get { return _selectedAlignIndex; }
            set
            {
                if (!RaiseAndSetIfChanged(ref _selectedAlignIndex, value, nameof(SelectedAlignIndex)) || _updating ||
                    value < 0 || value >= AlignValues.Length)
                    return;
                foreach (WarningLayerXml layer in _selection)
                {
                    var text = layer as WarningTextLayerXml;
                    if (text != null)
                        text.Align = AlignValues[value];
                }
                Edited(false);
            }
        }

        /// <summary>Text: the letters' height in design pixels.</summary>
        public float SelectedHeight
        {
            get { return _selectedHeight; }
            set
            {
                if (!RaiseAndSetIfChanged(ref _selectedHeight, value, nameof(SelectedHeight)) || _updating)
                    return;
                var text = _primary as WarningTextLayerXml;
                if (text == null)
                    return;
                float cx, cy;
                Center(text, out cx, out cy);
                text.Height = Math.Max(4, (int)Math.Round(value));
                FitTextWidth(text);
                PlaceCenter(text, cx, cy);
                Edited(false);
            }
        }

        /// <summary>Text: the tracking in hundredths of the line height.</summary>
        public float SelectedSpacing
        {
            get { return _selectedSpacing; }
            set
            {
                if (!RaiseAndSetIfChanged(ref _selectedSpacing, value, nameof(SelectedSpacing)) || _updating)
                    return;
                var text = _primary as WarningTextLayerXml;
                if (text == null)
                    return;
                text.Tracking = value / 100f;
                FitTextWidth(text);
                Edited(false);
            }
        }

        /// <summary>Text: the squeeze along the line, in percent.</summary>
        public float SelectedSqueeze
        {
            get { return _selectedSqueeze; }
            set
            {
                if (!RaiseAndSetIfChanged(ref _selectedSqueeze, value, nameof(SelectedSqueeze)) || _updating)
                    return;
                var text = _primary as WarningTextLayerXml;
                if (text == null)
                    return;
                text.Scale = Math.Max(WarningDesignCodec.MIN_SCALE, value / 100f);
                FitTextWidth(text);
                Edited(false);
            }
        }

        /// <summary>Icon or base: its width in design pixels (the height follows the sprite's proportions).</summary>
        public float SelectedSize
        {
            get { return _selectedSize; }
            set
            {
                if (!RaiseAndSetIfChanged(ref _selectedSize, value, nameof(SelectedSize)) || _updating)
                    return;
                if (!(_primary is WarningMaskLayerXml) && !(_primary is WarningImageLayerXml))
                    return;
                float w, h, cx, cy;
                Size(_primary, out w, out h);
                Center(_primary, out cx, out cy);
                float factor = Math.Max(1f, value) / Math.Max(1f, w);
                _primary.Width = Math.Max(1, (int)Math.Round(w * factor));
                _primary.Height = Math.Max(1, (int)Math.Round(h * factor));
                PlaceCenter(_primary, cx, cy);
                if (IsBase(_primary))
                    FitBase();
                Edited(false);
            }
        }

        /// <summary>Box: its width; <see cref="SelectedHeight"/> is the text's, so the box has its own pair.</summary>
        public float SelectedBoxWidth
        {
            get { return _selectedBoxWidth; }
            set
            {
                if (!RaiseAndSetIfChanged(ref _selectedBoxWidth, value, nameof(SelectedBoxWidth)) || _updating)
                    return;
                var rect = _primary as WarningRectLayerXml;
                if (rect == null)
                    return;
                float cx, cy;
                Center(rect, out cx, out cy);
                rect.Width = Math.Max(1, (int)Math.Round(value));
                PlaceCenter(rect, cx, cy);
                Edited(false);
            }
        }

        float _selectedBoxHeight;

        public float SelectedBoxHeight
        {
            get { return _selectedBoxHeight; }
            set
            {
                if (!RaiseAndSetIfChanged(ref _selectedBoxHeight, value, nameof(SelectedBoxHeight)) || _updating)
                    return;
                var rect = _primary as WarningRectLayerXml;
                if (rect == null)
                    return;
                float cx, cy;
                Center(rect, out cx, out cy);
                rect.Height = Math.Max(1, (int)Math.Round(value));
                PlaceCenter(rect, cx, cy);
                Edited(false);
            }
        }

        public float SelectedRadius
        {
            get { return _selectedRadius; }
            set
            {
                if (!RaiseAndSetIfChanged(ref _selectedRadius, value, nameof(SelectedRadius)) || _updating)
                    return;
                var rect = _primary as WarningRectLayerXml;
                if (rect == null)
                    return;
                rect.Radius = Math.Max(0f, Math.Min(value, Math.Min(rect.Width, rect.Height) / 2f));
                Edited(false);
            }
        }

        public float SelectedRotation
        {
            get { return _selectedRotation; }
            set
            {
                if (!RaiseAndSetIfChanged(ref _selectedRotation, value, nameof(SelectedRotation)) || _updating ||
                    _primary == null)
                    return;
                _primary.Rotation = ((int)Math.Round(value) % 360 + 360) % 360;
                if (IsBase(_primary))
                    FitBase();
                Edited(false);
            }
        }

        readonly SliderInputs _inputs;

        public string SelectedHeightInput
        {
            get { return _inputs.Text(nameof(SelectedHeightInput)); }
            set { _inputs.Edit(nameof(SelectedHeightInput), value); }
        }

        public string SelectedSpacingInput
        {
            get { return _inputs.Text(nameof(SelectedSpacingInput)); }
            set { _inputs.Edit(nameof(SelectedSpacingInput), value); }
        }

        public string SelectedSqueezeInput
        {
            get { return _inputs.Text(nameof(SelectedSqueezeInput)); }
            set { _inputs.Edit(nameof(SelectedSqueezeInput), value); }
        }

        public string SelectedSizeInput
        {
            get { return _inputs.Text(nameof(SelectedSizeInput)); }
            set { _inputs.Edit(nameof(SelectedSizeInput), value); }
        }

        public string SelectedBoxWidthInput
        {
            get { return _inputs.Text(nameof(SelectedBoxWidthInput)); }
            set { _inputs.Edit(nameof(SelectedBoxWidthInput), value); }
        }

        public string SelectedBoxHeightInput
        {
            get { return _inputs.Text(nameof(SelectedBoxHeightInput)); }
            set { _inputs.Edit(nameof(SelectedBoxHeightInput), value); }
        }

        public string SelectedRadiusInput
        {
            get { return _inputs.Text(nameof(SelectedRadiusInput)); }
            set { _inputs.Edit(nameof(SelectedRadiusInput), value); }
        }

        public string SelectedRotationInput
        {
            get { return _inputs.Text(nameof(SelectedRotationInput)); }
            set { _inputs.Edit(nameof(SelectedRotationInput), value); }
        }

        public bool CanApply
        {
            get { return _canApply; }
            private set { RaiseAndSetIfChanged(ref _canApply, value, nameof(CanApply)); }
        }

        // ---- The design ----------------------------------------------------------------------------------------------

        /// <summary>The working copy as a normalized design, for the preview; null when nothing would draw.</summary>
        internal WarningDesignXml BuildDesign()
        {
            var design = new WarningDesignXml { Width = _designWidth, Height = _designHeight, Turn = _designTurn };
            for (int i = 0; i < _layers.Count; i++)
                design.Layers.Add(_layers[i].Clone());
            WarningDesignCodec.Normalize(design, _info.DesignWidth, _info.DesignHeight);
            return design;
        }

        void Load(string xml)
        {
            _layers.Clear();
            _selection.Clear();
            _primary = null;
            WarningDesignXml design = DynamicFloorPlanSignSession.ParseFor(_info, xml);
            _designWidth = design != null ? design.Width : _info.DesignWidth;
            _designHeight = design != null ? design.Height : _info.DesignHeight;
            _designTurn = design != null ? design.Turn : 0;
            if (design != null)
                _layers.AddRange(design.Layers);
            EndPlacing();
            Edited(true);
        }

        /// <summary>Loads a vanilla template of this face by name; false when it is unknown.</summary>
        internal bool LoadTemplate(string template)
        {
            string design = DynamicFloorPlanSignSession.WarningTemplateDesign(template, _info);
            if (design.Length == 0)
                return false;
            Load(design);
            SaveName = template;
            return true;
        }

        /// <summary>
        /// Loads a design (or, on a floor plan sign, a classic label) from text: a saved file, an import. False, leaving
        /// the design as it is, when nothing in it draws on this sign.
        /// </summary>
        internal bool Import(string text)
        {
            string design = DynamicFloorPlanSignSession.NormalizeFor(_info, text);
            if (design.Length == 0)
                return false;
            Load(design);
            return true;
        }

        /// <summary>The design as it stands, normalized: what Export shows and Save stores.</summary>
        internal string ExportText()
        {
            return WarningDesignCodec.Serialize(BuildDesign());
        }

        void Save()
        {
            WarningDesignXml design = BuildDesign();
            if (design.Layers.Count == 0)
            {
                DynamicFloorPlanSignSession.Notify("Nothing to save: the design is empty.", VRage.Game.MyFontEnum.Red);
                return;
            }
            string file;
            try
            {
                byte[] preview = null;
                try
                {
                    preview = ThumbnailProvider == null ? null : ThumbnailProvider(SignTemplateStorage.PREVIEW_SIDE);
                }
                catch (Exception e)
                {
                    // A design saves without its picture rather than not at all.
                    VRage.Utils.MyLog.Default.WriteLineAndConsole("DynamicFloorPlanSign: sign preview failed: " + e);
                }
                file = SignTemplateStorage.Save(_saveName, _info, WarningDesignCodec.Serialize(design), preview);
            }
            catch (Exception e)
            {
                DynamicFloorPlanSignSession.Notify("Could not save: " + e.Message, VRage.Game.MyFontEnum.Red);
                return;
            }
            if (file == null)
                DynamicFloorPlanSignSession.Notify("Give the design a name to save it.", VRage.Game.MyFontEnum.Red);
            else
                DynamicFloorPlanSignSession.Notify("Saved " + file);
        }

        void Apply()
        {
            WarningDesignXml design = BuildDesign();
            if (design.Layers.Count == 0)
            {
                return;
            }
            if (Applied != null)
                Applied(WarningDesignCodec.Serialize(design));
        }

        // A change: the list and the selection's properties follow; the preview rebuilds; the history records it.
        void Edited(bool listChanged)
        {
            if (listChanged)
                RefreshElements();
            RefreshSelection();
            CanApply = _layers.Count > 0;
            if (DesignChanged != null)
                DesignChanged();
            if (OutlinesChanged != null)
                OutlinesChanged();
            Record();
        }

        // ---- Undo / Redo ---------------------------------------------------------------------------------------------

        // Steps kept, oldest dropped first.
        const int MAX_UNDO = 100;
        // Edits closer together than this are one step: a slider drag, typing, dragging a layer.
        static readonly TimeSpan MergeWindow = TimeSpan.FromMilliseconds(500);

        readonly List<string> _undo = new List<string>();
        readonly List<string> _redo = new List<string>();
        // The design as the history last saw it (the state Undo returns from).
        string _committed;
        DateTime _lastEdit = DateTime.MinValue;
        bool _restoring;

        /// <summary>
        /// A step for the history when the design changed: the state before it goes on the undo stack, unless the
        /// edit continues the one just before it (then the step just grows). Any new step clears Redo.
        /// </summary>
        void Record()
        {
            if (_restoring)
                return;
            string now = ExportText();
            if (_committed == null)
            {
                _committed = now;
                return;
            }
            if (now == _committed)
                return;
            DateTime time = DateTime.UtcNow;
            if (_undo.Count == 0 || time - _lastEdit > MergeWindow)
            {
                _undo.Add(_committed);
                if (_undo.Count > MAX_UNDO)
                    _undo.RemoveAt(0);
            }
            _redo.Clear();
            _committed = now;
            _lastEdit = time;
        }

        /// <summary>Ctrl+Z: back one step.</summary>
        public void Undo()
        {
            if (_undo.Count == 0)
                return;
            _redo.Add(_committed);
            string state = _undo[_undo.Count - 1];
            _undo.RemoveAt(_undo.Count - 1);
            Restore(state);
        }

        /// <summary>Ctrl+Y (or Ctrl+Shift+Z): forward one undone step.</summary>
        public void Redo()
        {
            if (_redo.Count == 0)
                return;
            _undo.Add(_committed);
            string state = _redo[_redo.Count - 1];
            _redo.RemoveAt(_redo.Count - 1);
            Restore(state);
        }

        void Restore(string state)
        {
            WarningDesignXml design = DynamicFloorPlanSignSession.ParseFor(_info, state);
            if (design == null)
                return;
            _restoring = true;
            try
            {
                _layers.Clear();
                _layers.AddRange(design.Layers);
                _selection.Clear();
                _primary = null;
                _designWidth = design.Width;
                _designHeight = design.Height;
                _designTurn = design.Turn;
                EndPlacing();
                Edited(true);
            }
            finally
            {
                _restoring = false;
            }
            _committed = state;
            // The next edit is a step of its own.
            _lastEdit = DateTime.MinValue;
        }

        void RefreshElements()
        {
            var items = new List<SignElementItem>(_layers.Count);
            int lastMovable = _layers.Count > 0 && IsBase(_layers[0]) ? _layers.Count - 2 : _layers.Count - 1;
            // Topmost first, as a layer list reads.
            for (int i = _layers.Count - 1; i >= 0; i--)
            {
                WarningLayerXml layer = _layers[i];
                items.Add(new SignElementItem
                {
                    Kind = KindOf(layer),
                    Sprite = SpriteOf(layer),
                    Label = LabelOf(layer),
                    GroupLabel = layer.Group > 0 ? "G" + layer.Group : string.Empty,
                    Classes = _selection.Contains(layer) ? "dialog-row selected" : "dialog-row",
                    SelectCommand = new DelegateCommand(_ => Select(layer, AddToSelection)),
                    CanMove = !IsBase(layer),
                    Index = _layers.Count - 1 - i,
                    LastMovableIndex = lastMovable,
                    Move = rows => MoveLayer(layer, rows)
                });
            }
            Elements = items;
        }

        static string KindOf(WarningLayerXml layer)
        {
            if (layer is WarningTextLayerXml)
                return "T";
            if (layer is WarningMaskLayerXml)
                return "I";
            if (layer is WarningImageLayerXml)
                return "B";
            return "R";
        }

        static string SpriteOf(WarningLayerXml layer)
        {
            var mask = layer as WarningMaskLayerXml;
            if (mask != null)
                return mask.Sprite;
            var image = layer as WarningImageLayerXml;
            return image != null ? image.Sprite : null;
        }

        static string LabelOf(WarningLayerXml layer)
        {
            var text = layer as WarningTextLayerXml;
            if (text != null)
                return text.Text;
            var mask = layer as WarningMaskLayerXml;
            if (mask != null)
                return SpriteNames.Of(mask.Sprite);
            var image = layer as WarningImageLayerXml;
            if (image != null)
                return SpriteNames.Of(image.Sprite);
            return "Box";
        }

        void RefreshSelection()
        {
            _updating = true;
            try
            {
                HasSelection = _primary != null;
                SelectionText = _selection.Count == 0 ? _layers.Count + " layers" : _selection.Count + " selected";
                RaisePropertyChanged<bool>(nameof(CanGroup));
                var text = _primary as WarningTextLayerXml;
                var mask = _primary as WarningMaskLayerXml;
                var image = _primary as WarningImageLayerXml;
                var rect = _primary as WarningRectLayerXml;
                IsTextSelected = text != null;
                // A floor plan background and frame are recolored (and the frame flipped) only: no sprite to pick.
                IsSpriteSelected = (mask != null || image != null) && !ClassicLabels.IsBackground(_primary) &&
                                   (mask == null || mask.Sprite != FloorPlanFace.FRAME_SPRITE);
                RaisePropertyChanged<bool>(nameof(CanFlip));
                IsRectSelected = rect != null;
                bool recolorable = image != null && WarningDesignCodec.CanRecolor(image.Sprite);
                IsColorable = text != null || mask != null || rect != null || recolorable;
                RaisePropertyChanged<bool>(nameof(IsBaseSelected));
                RaisePropertyChanged<bool>(nameof(CanResize));
                bool ownColor = recolorable || text != null && SignFontTextLayout.IsSignFont(text.Font);
                if (ownColor != _ownColorOption)
                {
                    _ownColorOption = ownColor;
                    RaisePropertyChanged<bool>(nameof(CanUseOwnColor));
                }
                RaisePropertyChanged<string>(nameof(OwnColorText));
                if (_primary == null)
                    return;
                SelectedRotation = _primary.Rotation;
                string color = ColorOf(_primary);
                if (color != null || ownColor)
                    SelectedColor = color ?? string.Empty;
                if (recolorable)
                    RefreshBaseColor();
                // No color set: what the picker shows depends on the layer, not on SelectedColor.
                if (ownColor && color == null)
                    RaisePropertyChanged<Color>(nameof(SelectedInk));
                if (text != null)
                {
                    SelectedText = text.Text ?? string.Empty;
                    SelectedFontIndex = Math.Max(0, _fonts.IndexOf(text.Font));
                    SelectedAlignIndex = Math.Max(0, Array.IndexOf(AlignValues, text.Align));
                    SelectedHeight = text.Height;
                    SelectedSpacing = text.Tracking * 100f;
                    SelectedSqueeze = text.Scale * 100f;
                }
                if (mask != null || image != null)
                {
                    SelectedSprite = SpriteOf(_primary);
                    SelectedSpriteName = SpriteNames.Of(SelectedSprite);
                    float w, h;
                    Size(_primary, out w, out h);
                    SelectedSize = w;
                }
                if (rect != null)
                {
                    SelectedBoxWidth = rect.Width;
                    SelectedBoxHeight = rect.Height;
                    SelectedRadius = rect.Radius;
                }
            }
            finally
            {
                _updating = false;
            }
        }

        static string ColorOf(WarningLayerXml layer)
        {
            var text = layer as WarningTextLayerXml;
            if (text != null)
                return text.Color;
            var mask = layer as WarningMaskLayerXml;
            if (mask != null)
                return mask.Color;
            var image = layer as WarningImageLayerXml;
            if (image != null)
                return image.Color;
            var rect = layer as WarningRectLayerXml;
            return rect != null ? rect.Color : null;
        }

        static void SetColor(WarningLayerXml layer, string color)
        {
            var text = layer as WarningTextLayerXml;
            if (text != null && (color != null || SignFontTextLayout.IsSignFont(text.Font)))
                text.Color = color;
            var image = layer as WarningImageLayerXml;
            if (image != null && WarningDesignCodec.CanRecolor(image.Sprite))
                image.Color = color;
            if (color == null)
                return;
            var mask = layer as WarningMaskLayerXml;
            if (mask != null)
                mask.Color = color;
            var rect = layer as WarningRectLayerXml;
            if (rect != null)
                rect.Color = color;
        }


        // Puts a layer of another type in the primary layer's place: a sprite's kind is the layer's type.
        void Replace(WarningLayerXml old, WarningLayerXml layer)
        {
            layer.X = old.X;
            layer.Y = old.Y;
            layer.Width = old.Width;
            layer.Height = old.Height;
            layer.Rotation = old.Rotation;
            layer.Group = old.Group;
            layer.FlipX = old.FlipX;
            _layers[_layers.IndexOf(old)] = layer;
            int selected = _selection.IndexOf(old);
            if (selected >= 0)
                _selection[selected] = layer;
            _primary = layer;
        }

        // ---- Geometry ------------------------------------------------------------------------------------------------

        // A layer's box size: sprites at their own size unless sized.
        static void Size(WarningLayerXml layer, out float w, out float h)
        {
            w = layer.Width;
            h = layer.Height;
            if (w > 0 && h > 0)
                return;
            string name = layer is WarningMaskLayerXml ? ((WarningMaskLayerXml)layer).Sprite
                : layer is WarningImageLayerXml ? ((WarningImageLayerXml)layer).Sprite : null;
            SignSprite sprite;
            if (name != null && SignAtlasMap.TryGetSprite(name, out sprite))
            {
                w = sprite.Width;
                h = sprite.Height;
            }
            w = Math.Max(1f, w);
            h = Math.Max(1f, h);
        }

        static void Center(WarningLayerXml layer, out float cx, out float cy)
        {
            float w, h;
            Size(layer, out w, out h);
            cx = layer.X + w / 2f;
            cy = layer.Y + h / 2f;
        }

        static void PlaceCenter(WarningLayerXml layer, float cx, float cy)
        {
            float w, h;
            Size(layer, out w, out h);
            layer.X = (int)Math.Round(cx - w / 2f);
            layer.Y = (int)Math.Round(cy - h / 2f);
        }

        /// <summary>The layer's corners on the face (TL, TR, BR, BL): its box turned about its center.</summary>
        static Vector2[] Corners(WarningLayerXml layer)
        {
            float w, h, cx, cy;
            Size(layer, out w, out h);
            Center(layer, out cx, out cy);
            double radians = layer.Rotation * Math.PI / 180.0;
            float cos = (float)Math.Cos(radians), sin = (float)Math.Sin(radians);
            var local = new[]
            {
                new Vector2(-w / 2f, -h / 2f), new Vector2(w / 2f, -h / 2f), new Vector2(w / 2f, h / 2f),
                new Vector2(-w / 2f, h / 2f)
            };
            var result = new Vector2[4];
            for (int i = 0; i < 4; i++)
                result[i] = new Vector2(cx + local[i].X * cos + local[i].Y * sin, cy - local[i].X * sin + local[i].Y * cos);
            return result;
        }

        static bool Contains(WarningLayerXml layer, Vector2 point)
        {
            float w, h, cx, cy;
            Size(layer, out w, out h);
            Center(layer, out cx, out cy);
            // Back into the box's own axes.
            double radians = -layer.Rotation * Math.PI / 180.0;
            float cos = (float)Math.Cos(radians), sin = (float)Math.Sin(radians);
            float dx = point.X - cx, dy = point.Y - cy;
            float lx = dx * cos + dy * sin, ly = -dx * sin + dy * cos;
            return Math.Abs(lx) <= w / 2f && Math.Abs(ly) <= h / 2f;
        }

        static void Bounds(WarningLayerXml layer, out float x0, out float y0, out float x1, out float y1)
        {
            Vector2[] c = Corners(layer);
            x0 = Math.Min(Math.Min(c[0].X, c[1].X), Math.Min(c[2].X, c[3].X));
            x1 = Math.Max(Math.Max(c[0].X, c[1].X), Math.Max(c[2].X, c[3].X));
            y0 = Math.Min(Math.Min(c[0].Y, c[1].Y), Math.Min(c[2].Y, c[3].Y));
            y1 = Math.Max(Math.Max(c[0].Y, c[1].Y), Math.Max(c[2].Y, c[3].Y));
        }

        // A text box as wide as its ink, so outlines and snapping hug the letters; its center stays.
        static void FitTextWidth(WarningTextLayerXml text)
        {
            SignAtlasFont font;
            if (!SignAtlasMap.TryGetFont(text.Font, out font))
                return;
            float cx, cy;
            Center(text, out cx, out cy);
            var probe = (WarningTextLayerXml)text.Clone();
            probe.Width = 1;
            probe.Text = WarningDesignCodec.NormalizeText(text.Text, font);
            List<WarningGlyphQuad> quads = WarningTextLayout.Layout(probe, font);
            if (quads.Count == 0)
                return;
            float left = float.MaxValue, right = float.MinValue;
            for (int i = 0; i < quads.Count; i++)
            {
                left = Math.Min(left, quads[i].X0);
                right = Math.Max(right, quads[i].X1);
            }
            text.Width = Math.Max(1, (int)Math.Round(right - left));
            PlaceCenter(text, cx, cy);
        }

        // ---- Tools ---------------------------------------------------------------------------------------------------

        void BeginPlacing(string tool)
        {
            _placing = _placing == tool ? null : tool;
            AddToolClasses = _placing != null ? "tool-button active" : "tool-button";
            AddToolText = _placing == "text" ? "+ Text" : _placing == "icon" ? "+ Icon" : _placing == "box" ? "+ Box" : _placing == "circle" ? "+ Circle" :
                _placing == "marker" ? "+ Marker" : ADD_TEXT;
        }

        void EndPlacing()
        {
            _placing = null;
            AddToolClasses = "tool-button";
            AddToolText = ADD_TEXT;
        }

        /// <summary>
        /// The classic floor plan marker (its brackets and chevron, one new group) as the live labels place it,
        /// moved so its center lies at the point.
        /// </summary>
        List<WarningLayerXml> CreateMarker(Vector2 at)
        {
            int group = 0;
            foreach (WarningLayerXml layer in _layers)
                group = Math.Max(group, layer.Group);
            List<WarningLayerXml> marker = ClassicLabels.Marker(group + 1);
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
            foreach (WarningLayerXml layer in marker)
            {
                float w, h;
                Size(layer, out w, out h);
                x0 = Math.Min(x0, layer.X);
                y0 = Math.Min(y0, layer.Y);
                x1 = Math.Max(x1, layer.X + (int)w);
                y1 = Math.Max(y1, layer.Y + (int)h);
            }
            int dx = (int)Math.Round(at.X - (x0 + x1) * 0.5f), dy = (int)Math.Round(at.Y - (y0 + y1) * 0.5f);
            foreach (WarningLayerXml layer in marker)
            {
                layer.X += dx;
                layer.Y += dy;
            }
            return marker;
        }

        WarningLayerXml CreateLayer(string tool, Vector2 at)
        {
            float unit = Math.Min(Math.Max(_designWidth, _designHeight) / 10f, Math.Min(_designWidth, _designHeight) / 5f);
            WarningLayerXml layer;
            if (tool == "text")
            {
                string font = _fonts.Count > 0 ? _fonts[0] : "SignBold";
                bool signFont = SignFontTextLayout.IsSignFont(font);
                var text = new WarningTextLayerXml
                {
                    Font = font, Color = signFont ? null : DEFAULT_COLOR, Text = "TEXT",
                    Height = _info.IsFloorPlan ? FLOOR_PLAN_TEXT_HEIGHT : Math.Max(8, (int)Math.Round(unit * 0.6f)),
                    Width = 1
                };
                if (signFont)
                {
                    // The classic letter gap; the box as wide as the line, which then shrinks to fit when it grows.
                    text.Tracking = 10f / text.Height;
                    text.Width = Math.Max(1, (int)Math.Ceiling(SignFontTextLayout.NaturalWidth(
                        Common.SignTextRules.NormalizeLine(text.Text), text.Font, text.Height, text.Tracking, 1f)));
                }
                else
                {
                    FitTextWidth(text);
                }
                layer = text;
            }
            else if (tool == "icon")
            {
                // The disc (a sprite the picker offers), else the first icon.
                string sprite = _icons.Contains(DEFAULT_ICON) || _icons.Count == 0 ? DEFAULT_ICON : _icons[0];
                int size = Math.Max(8, (int)Math.Round(unit * 2f));
                SignSprite info;
                int height = SignAtlasMap.TryGetSprite(sprite, out info) && info.Width > 0
                    ? Math.Max(1, (int)Math.Round(size * (float)info.Height / info.Width))
                    : size;
                layer = new WarningMaskLayerXml { Sprite = sprite, Color = DEFAULT_COLOR, Width = size, Height = height };
            }
            else if (tool == "circle")
            {
                int size = Math.Max(8, (int)Math.Round(unit * 2f));
                layer = new WarningMaskLayerXml
                {
                    Sprite = SignAtlasMap.DISC_SPRITE, Color = DEFAULT_COLOR, Width = size, Height = size
                };
            }
            else
            {
                layer = new WarningRectLayerXml
                {
                    Color = DEFAULT_COLOR, Width = Math.Max(4, (int)Math.Round(unit * 3f)),
                    Height = Math.Max(4, (int)Math.Round(unit * 0.3f))
                };
            }
            PlaceCenter(layer, at.X, at.Y);
            return layer;
        }

        // ---- Selection and dragging ----------------------------------------------------------------------------------

        void Select(WarningLayerXml layer, bool add)
        {
            if (!add)
                _selection.Clear();
            if (layer != null)
            {
                List<WarningLayerXml> members = GroupOf(layer);
                if (add && _selection.Contains(layer) && _selection.Count > members.Count)
                {
                    foreach (WarningLayerXml member in members)
                        _selection.Remove(member);
                    if (members.Contains(_primary))
                        _primary = _selection[_selection.Count - 1];
                }
                else
                {
                    foreach (WarningLayerXml member in members)
                        if (!_selection.Contains(member))
                            _selection.Add(member);
                    _primary = layer;
                }
            }
            else if (!add)
            {
                _primary = null;
            }
            RefreshElements();
            RefreshSelection();
            if (OutlinesChanged != null)
                OutlinesChanged();
        }

        // The layer and every layer in its group.
        List<WarningLayerXml> GroupOf(WarningLayerXml layer)
        {
            var members = new List<WarningLayerXml> { layer };
            if (layer.Group <= 0)
                return members;
            foreach (WarningLayerXml other in _layers)
                if (other != layer && other.Group == layer.Group)
                    members.Add(other);
            return members;
        }

        WarningLayerXml HitTest(Vector2 point)
        {
            for (int i = _layers.Count - 1; i >= 0; i--)
            {
                if (Contains(_layers[i], point))
                    return _layers[i];
            }
            return null;
        }

        public void PressAt(Vector2 point)
        {
            if (_placing != null)
            {
                if (_layers.Count >= WarningDesignCodec.MAX_LAYERS)
                {
                    EndPlacing();
                    return;
                }
                List<WarningLayerXml> added = _placing == "marker"
                    ? CreateMarker(point)
                    : new List<WarningLayerXml> { CreateLayer(_placing, point) };
                if (_layers.Count + added.Count > WarningDesignCodec.MAX_LAYERS)
                {
                    EndPlacing();
                    return;
                }
                _layers.AddRange(added);
                EndPlacing();
                _selection.Clear();
                _selection.AddRange(added);
                _primary = added[added.Count - 1];
                Edited(true);
                return;
            }

            WarningLayerXml hit = HitTest(point);
            // Pressing an already selected layer keeps the selection, so a group of layers drags together.
            if (hit == null || !_selection.Contains(hit) || AddToSelection)
                Select(hit, AddToSelection);
            _dragOrigins.Clear();
            foreach (WarningLayerXml layer in _selection)
                _dragOrigins[layer] = new Vector2I(layer.X, layer.Y);
            _dragStart = point;
            _dragging = _selection.Count > 0;
        }

        public void DragTo(Vector2 point)
        {
            if (!_dragging || _primary == null)
                return;
            Vector2 delta = point - _dragStart;
            _guides.Clear();
            if (Snapping)
                delta = Snap(delta);
            foreach (KeyValuePair<WarningLayerXml, Vector2I> pair in _dragOrigins)
            {
                pair.Key.X = pair.Value.X + (int)Math.Round(delta.X);
                pair.Key.Y = pair.Value.Y + (int)Math.Round(delta.Y);
            }
            if (TouchesBase())
                FitBase();
            Edited(false);
        }

        public void EndDrag()
        {
            _dragging = false;
            if (_guides.Count == 0)
                return;
            _guides.Clear();
            if (OutlinesChanged != null)
                OutlinesChanged();
        }

        // The primary layer's edges and center snap to the sign's and to the other layers'.
        Vector2 Snap(Vector2 delta)
        {
            Vector2I origin;
            if (!_dragOrigins.TryGetValue(_primary, out origin))
                return delta;
            int keepX = _primary.X, keepY = _primary.Y;
            _primary.X = origin.X + (int)Math.Round(delta.X);
            _primary.Y = origin.Y + (int)Math.Round(delta.Y);
            float x0, y0, x1, y1;
            Bounds(_primary, out x0, out y0, out x1, out y1);
            _primary.X = keepX;
            _primary.Y = keepY;

            var xs = new List<float> { 0f, _designWidth / 2f, _designWidth };
            float snapDistance = SNAP_DISTANCE * _unit;
            var ys = new List<float> { 0f, _designHeight / 2f, _designHeight };
            for (int i = 0; i < _layers.Count; i++)
            {
                if (_selection.Contains(_layers[i]))
                    continue;
                float ox0, oy0, ox1, oy1;
                Bounds(_layers[i], out ox0, out oy0, out ox1, out oy1);
                xs.Add(ox0);
                xs.Add((ox0 + ox1) / 2f);
                xs.Add(ox1);
                ys.Add(oy0);
                ys.Add((oy0 + oy1) / 2f);
                ys.Add(oy1);
            }
            float snapX, guideX, snapY, guideY;
            if (Nearest(new[] { x0, (x0 + x1) / 2f, x1 }, xs, snapDistance, out snapX, out guideX))
            {
                delta.X += snapX;
                _guides.Add(new[] { new Vector2(guideX, 0f), new Vector2(guideX, _designHeight) });
            }
            if (Nearest(new[] { y0, (y0 + y1) / 2f, y1 }, ys, snapDistance, out snapY, out guideY))
            {
                delta.Y += snapY;
                _guides.Add(new[] { new Vector2(0f, guideY), new Vector2(_designWidth, guideY) });
            }
            return delta;
        }

        static bool Nearest(float[] own, List<float> targets, float distance, out float shift, out float guide)
        {
            shift = 0f;
            guide = 0f;
            float best = distance;
            bool found = false;
            for (int i = 0; i < own.Length; i++)
            {
                for (int j = 0; j < targets.Count; j++)
                {
                    float d = targets[j] - own[i];
                    if (Math.Abs(d) < best)
                    {
                        best = Math.Abs(d);
                        shift = d;
                        guide = targets[j];
                        found = true;
                    }
                }
            }
            return found;
        }

        public bool ScaleAt(Vector2 point, int delta)
        {
            if (delta == 0 || _selection.Count == 0)
                return false;
            // The base keeps its size (FitBase): over it alone, the wheel zooms the view.
            bool over = false;
            foreach (WarningLayerXml layer in _selection)
                over |= !IsBase(layer) && Contains(layer, point);
            if (!over)
                return false;
            float factor = delta > 0 ? SCALE_STEP : 1f / SCALE_STEP;
            foreach (WarningLayerXml layer in _selection)
            {
                if (IsBase(layer))
                    continue;
                float w, h, cx, cy;
                Size(layer, out w, out h);
                Center(layer, out cx, out cy);
                var text = layer as WarningTextLayerXml;
                if (text != null && !SignFontTextLayout.IsSignFont(text.Font))
                {
                    text.Height = Math.Max(4, (int)Math.Round(h * factor));
                    FitTextWidth(text);
                }
                else
                {
                    layer.Width = Math.Max(1, (int)Math.Round(w * factor));
                    layer.Height = Math.Max(1, (int)Math.Round(h * factor));
                    var rect = layer as WarningRectLayerXml;
                    if (rect != null)
                        rect.Radius = Math.Min(rect.Radius * factor, Math.Min(rect.Width, rect.Height) / 2f);
                }
                PlaceCenter(layer, cx, cy);
            }
            if (TouchesBase())
                FitBase();
            Edited(false);
            return true;
        }

        // A warning sign's base: its bottom layer when that is a base sprite. It covers the vanilla artwork under the
        // design, so it can be swapped (another base) but not deleted or moved; floor plan plates have no artwork left.
        bool IsBase(WarningLayerXml layer)
        {
            if (_layers.Count == 0 || !ReferenceEquals(_layers[0], layer))
                return false;
            string sprite = SpriteOf(layer);
            return sprite != null && sprite.StartsWith("Bases/", StringComparison.Ordinal);
        }

        // The base stays: a warning sign's covers vanilla artwork, a floor plan sign's background is part of every design.
        bool IsLockedBase(WarningLayerXml layer)
        {
            return IsBase(layer);
        }

        /// <summary>
        /// Keeps the base over the whole plate (the design's rectangle): scaled with its proportions so it covers the
        /// plate, centered on the axis it fits, unturned; on the axis it overflows it may slide, never past an edge.
        /// Runs after edits that touch the base, so a template loaded as it is stays exactly the template.
        /// </summary>
        void FitBase()
        {
            if (_layers.Count == 0 || !IsBase(_layers[0]))
                return;
            WarningLayerXml image = _layers[0];
            if (ClassicLabels.IsBackground(image))
            {
                // A floor plan background lies exactly on the plate (ClassicLabels.EnsureBackground places it).
                var design = new WarningDesignXml { Width = _designWidth, Height = _designHeight, Turn = _designTurn };
                ClassicLabels.EnsureBackground(design);
                WarningLayerXml placed = design.Layers[0];
                image.X = placed.X;
                image.Y = placed.Y;
                image.Width = placed.Width;
                image.Height = placed.Height;
                image.Rotation = placed.Rotation;
                return;
            }
            SignSprite sprite;
            if (!SignAtlasMap.TryGetSprite(SpriteOf(image), out sprite) || sprite.Width <= 0 || sprite.Height <= 0)
                return;
            float w = _designWidth, h = _designHeight;
            // A quarter turn is kept (a turned sign's own base lies in the atlas as the face does); any other is not.
            int rotation = (int)(Math.Round(image.Rotation / 90.0) * 90) % 360;
            bool quarter = rotation == 90 || rotation == 270;
            // Its extent as seen, which covers the plate.
            float sw = quarter ? sprite.Height : sprite.Width, sh = quarter ? sprite.Width : sprite.Height;
            float scale = Math.Max(w / sw, h / sh);
            int vw = Math.Max((int)Math.Ceiling(w), (int)Math.Round(sw * scale));
            int vh = Math.Max((int)Math.Ceiling(h), (int)Math.Round(sh * scale));
            // The layer's own box, before its turn.
            int bw = quarter ? vh : vw, bh = quarter ? vw : vh;
            float left, top;
            Bounds(image, out left, out top);
            if (vw - w >= vh - h)
            {
                // Wider than the plate: centered up and down, free left and right within the overflow.
                top = (h - vh) / 2f;
                left = Math.Max((float)Math.Floor(w - vw), Math.Min(0f, left));
            }
            else
            {
                left = (w - vw) / 2f;
                top = Math.Max((float)Math.Floor(h - vh), Math.Min(0f, top));
            }
            image.Width = bw;
            image.Height = bh;
            image.Rotation = rotation;
            // The box turns about its center, which is the seen extent's center.
            image.X = (int)Math.Round(left + vw / 2f - bw / 2f);
            image.Y = (int)Math.Round(top + vh / 2f - bh / 2f);
        }

        // The layer's seen extent's top-left corner (its turned box's bounds).
        void Bounds(WarningLayerXml layer, out float left, out float top)
        {
            float x0, y0, x1, y1;
            Bounds(layer, out x0, out y0, out x1, out y1);
            left = x0;
            top = y0;
        }

        // The base is among the layers an edit touched.
        bool TouchesBase()
        {
            return _layers.Count > 0 && IsBase(_layers[0]) && _selection.Contains(_layers[0]);
        }

        /// <summary>The selection is the base: the editor keeps its size, and it turns by quarters only (<see cref="TurnBase"/>).</summary>
        public bool IsBaseSelected
        {
            get { return _primary != null && IsBase(_primary); }
        }

        public bool CanResize
        {
            get { return !IsBaseSelected; }
        }

        /// <summary>A sprite (not the base) is selected: it can be mirrored.</summary>
        public bool CanFlip
        {
            get { return _primary != null && !IsBaseSelected && SpriteOf(_primary) != null; }
        }

        /// <summary>Mirrors the selected sprites left to right.</summary>
        void FlipSelected()
        {
            bool changed = false;
            foreach (WarningLayerXml layer in _selection)
            {
                if (IsBase(layer) || SpriteOf(layer) == null)
                    continue;
                layer.FlipX = !layer.FlipX;
                changed = true;
            }
            if (changed)
                Edited(true);
        }

        public void DeleteSelected()
        {
            if (_selection.Count == 0)
                return;
            bool kept = false;
            foreach (WarningLayerXml layer in _selection)
            {
                if (IsLockedBase(layer))
                {
                    kept = true;
                    continue;
                }
                _layers.Remove(layer);
            }
            if (kept)
                DynamicFloorPlanSignSession.Notify("The base stays: pick another base sprite to change it.",
                    VRage.Game.MyFontEnum.Red);
            _selection.Clear();
            _primary = null;
            Edited(true);
        }

        public void RotateSelected(int degrees)
        {
            if (_selection.Count == 0)
                return;
            if (_selection.Count == 1 && TouchesBase())
            {
                TurnBase(degrees > 0 ? 90 : -90);
                return;
            }
            foreach (WarningLayerXml layer in _selection)
            {
                if (!IsBase(layer))
                    layer.Rotation = ((layer.Rotation + degrees) % 360 + 360) % 360;
            }
            Edited(false);
        }

        /// <summary>
        /// The base a quarter turn counter-clockwise (90) or clockwise (-90) as seen, for a sign mounted sideways: the
        /// design turns the other way on its plate, so everything but the base stays upright.
        /// </summary>
        void TurnBase(int degrees)
        {
            var design = new WarningDesignXml { Width = _designWidth, Height = _designHeight, Turn = _designTurn };
            design.Layers.AddRange(_layers);
            WarningDesignCodec.TurnOnPlate(design, -degrees);
            _designWidth = design.Width;
            _designHeight = design.Height;
            _designTurn = design.Turn;
            FitBase();
            Edited(false);
        }

        public void NudgeSelected(int dx, int dy)
        {
            if (_selection.Count == 0)
                return;
            // Keys move by a few design pixels (a millimetre or so); up on screen is up on the sign (y grows downward).
            int step = (int)Math.Round((Math.Max(1, Math.Abs(dx) + Math.Abs(dy)) >= 20 ? 4 : 1) * _unit);
            foreach (WarningLayerXml layer in _selection)
            {
                layer.X += Math.Sign(dx) * step;
                layer.Y -= Math.Sign(dy) * step;
            }
            if (TouchesBase())
                FitBase();
            Edited(false);
        }

        public void DuplicateSelected()
        {
            if (_selection.Count == 0)
                return;
            if (_layers.Count + _selection.Count > WarningDesignCodec.MAX_LAYERS)
            {
                return;
            }
            var copies = new List<WarningLayerXml>();
            // Copied groups become new groups.
            var groups = new Dictionary<int, int>();
            int next = NextGroup();
            int offset = (int)Math.Round(DUPLICATE_OFFSET * _unit);
            foreach (WarningLayerXml layer in _selection)
            {
                if (IsBase(layer))
                    continue;
                WarningLayerXml copy = layer.Clone();
                copy.X += offset;
                copy.Y += offset;
                if (copy.Group > 0)
                {
                    int group;
                    if (!groups.TryGetValue(copy.Group, out group))
                    {
                        group = next++;
                        groups[copy.Group] = group;
                    }
                    copy.Group = group;
                }
                copies.Add(copy);
                _layers.Add(copy);
            }
            // Only the base was selected: it is not copied.
            if (copies.Count == 0)
                return;
            _selection.Clear();
            _selection.AddRange(copies);
            _primary = copies[copies.Count - 1];
            Edited(true);
        }

        int NextGroup()
        {
            int group = 0;
            foreach (WarningLayerXml layer in _layers)
                group = Math.Max(group, layer.Group);
            return group + 1;
        }

        /// <summary>Two or more layers are selected: Group and Ungroup show.</summary>
        public bool CanGroup
        {
            get { return _selection.Count >= 2; }
        }

        /// <summary>The selection becomes one group (Ctrl+G).</summary>
        public void GroupSelected()
        {
            if (_selection.Count < 2)
                return;
            int group = NextGroup();
            foreach (WarningLayerXml layer in _selection)
                layer.Group = group;
            Edited(true);
        }

        /// <summary>The selection's layers leave their groups (Ctrl+Shift+G).</summary>
        public void UngroupSelected()
        {
            bool changed = false;
            foreach (WarningLayerXml layer in _selection)
            {
                changed |= layer.Group != 0;
                layer.Group = 0;
            }
            if (changed)
                Edited(true);
        }

        /// <summary>
        /// A layer dragged in the list by rows (down the list, so toward the bottom of the design; negative: up). The
        /// base stays at the bottom.
        /// </summary>
        void MoveLayer(WarningLayerXml layer, int rows)
        {
            int index = _layers.IndexOf(layer);
            if (index < 0 || IsBase(layer))
                return;
            int lowest = _layers.Count > 0 && IsBase(_layers[0]) ? 1 : 0;
            int target = Math.Max(lowest, Math.Min(_layers.Count - 1, index - rows));
            if (target == index)
                return;
            _layers.RemoveAt(index);
            _layers.Insert(target, layer);
            Edited(true);
        }

        void MoveSelected(int direction)
        {
            if (_primary == null)
                return;
            int index = _layers.IndexOf(_primary);
            int target = index + direction;
            if (index < 0 || target < 0 || target >= _layers.Count)
                return;
            // The base stays at the bottom.
            if (IsBase(_primary) || IsBase(_layers[target]))
                return;
            _layers.RemoveAt(index);
            _layers.Insert(target, _primary);
            Edited(true);
        }

        public List<Vector2[]> SnapGuides()
        {
            return new List<Vector2[]>(_guides);
        }

        public List<Vector2[]> SelectionOutlines()
        {
            var outlines = new List<Vector2[]>(_selection.Count);
            foreach (WarningLayerXml layer in _selection)
                outlines.Add(Corners(layer));
            return outlines;
        }

        public List<Vector2[]> HoverOutlines(Vector2 point)
        {
            var outlines = new List<Vector2[]>(1);
            WarningLayerXml hit = HitTest(point);
            if (hit != null && !_selection.Contains(hit))
                outlines.Add(Corners(hit));
            return outlines;
        }

        internal static string FormatNumber(float value)
        {
            return value.ToString("0", CultureInfo.InvariantCulture);
        }
    }
}
