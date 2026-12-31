using System;
using System.Collections.Generic;
using Acrux.Controls;
using Acrux.Core;
using Acrux.Core.Input;
using Acrux.Core.Invalidation;
using Acrux.Dialogs;
using Acrux.Extensions.SpaceEngineers;
using Acrux.ScreenSpace;
using Acrux.Styling;
using DynamicFloorPlanSign.Client.Editor.Preview;
using DynamicFloorPlanSign.Common.Warning;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.Input;
using VRageMath;
using GuiHost = Acrux.Gui;

namespace DynamicFloorPlanSign.Client.Editor
{
    /// <summary>
    /// The sign editor on the game's screen stack: hosts the editor's window (<see cref="SignEditorView"/>, the same
    /// for floor plan and warning signs), drives its preview and turns pointer and keyboard input into edits. Entirely
    /// client-side: Apply hands the design to <c>submit</c>.
    /// </summary>
    internal sealed class SignEditorScreen : MyModScreen
    {
        const float WINDOW_WIDTH = 1180f;
        const float WINDOW_HEIGHT = 700f;
        const float SCREEN_MARGIN = 48f;
        const int ROTATE_STEP = 15;
        const int NUDGE_STEP = 20;

        readonly MyCubeBlock _block;
        readonly Action<string> _submit;
        readonly GuiHost _gui = GuiHost.PrepareRender(new ScreenSpaceRenderer());
        readonly List<Vector2[]> _outlines = new List<Vector2[]>();
        readonly List<Color> _outlineColors = new List<Color>();
        readonly List<float> _outlineWidths = new List<float>();
        VisualTree _tree;
        Window _view;
        SignPreviewView _preview;
        SpritePickerView _spritePicker;
        WindowScaler _scaler;
        ComboBox[] _dropDowns = new ComboBox[0];
        ISignEditorModel _model;
        ISignPreviewScene _scene;
        ScreenSpaceInputSource _input;
        Color _accent;
        Color _guide;
        Dictionary<string, object> _theme;
        Vector2 _hover = new Vector2(float.NaN, float.NaN);
        bool _closing;

        public SignEditorScreen(MyCubeBlock block, Action<string> submit)
            : base(IsFloorPlan(block) ? "Floor Plan Sign Editor" : "Warning Sign Editor",
                new Vector2(0.5f, 0.5f), new Vector2(1f, 1f), Vector4.Zero)
        {
            _block = block;
            _submit = submit;
            CloseButtonEnabled = false;
            CloseOnEscape = false;
            EnabledBackgroundFade = true;
            PausesGameInSinglePlayer = false;
        }

        protected override void OnOpened()
        {
            _closing = false;
            Dictionary<string, object> theme = SignEditorTheme.Build(SeedColor(_block));
            _theme = theme;
            _accent = (Color)theme["accentColor"];
            _guide = (Color)theme["warningColor"];

            OpenEditor();
            _view.DataContext = _model;
            SpaceEngineersWindow.SetCloseOnEscape(_view, false);
            _view.Platform = HostedWindowPlatform.Instance;
            _view.HorizontalAlignment = HorizontalAlignment.Center;
            _view.VerticalAlignment = VerticalAlignment.Center;
            _view.Styles = SignEditorUi.LoadStyles(SignEditorTheme.ToResourceDictionary(theme));
            // The caption's close button closes the window; the screen follows it.
            _view.Closed += () =>
            {
                if (!_closing)
                    Close();
            };

            SignPreviewView preview = _preview;
            preview.Texture = _scene.Texture;
            preview.CanvasSize = _scene.CanvasSize;
            preview.BackgroundColor = (Color)theme["surfaceContainerLowestColor"];
            preview.FrameColor = (Color)theme["borderVariantColor"];
            _scene.FramePublished = () =>
            {
                preview.Texture = _scene.Texture;
                preview.Refresh();
                UpdateOutlines();
            };

            preview.Pressed = pixel =>
            {
                Vector2 units;
                if (_scene.TryPickFace(pixel, out units))
                    _model.PressAt(units);
            };
            preview.Dragged = pixel =>
            {
                Vector2 units;
                if (_scene.TryPickFace(pixel, out units))
                    _model.DragTo(units);
            };
            preview.Released = () => _model.EndDrag();
            preview.Hovered = pixel =>
            {
                _hover = pixel;
                UpdateOutlines();
            };
            preview.Orbited = delta => _scene.Orbit(delta);
            preview.Panned = delta => _scene.Pan(delta);
            preview.Scrolled = (pixel, delta) =>
            {
                Vector2 units;
                if (!_scene.TryPickFace(pixel, out units) || !_model.ScaleAt(units, delta))
                    _scene.Zoom(delta);
                return true;
            };

            _model.OutlinesChanged += UpdateOutlines;
            _model.ResetViewRequested += () => _scene.ResetView();
            _model.Applied += design =>
            {
                _submit(design);
                Close();
            };
            _model.Closed += Close;

            _tree = _gui.CreateVisualTree(_view);
            _view.Show();
            Layout();
        }

        protected override void OnLayoutChanged()
        {
            Layout();
        }

        protected override void OnUpdate(bool hasFocus)
        {
            if (_view == null)
                return;
            if (_block.MarkedForClose || _block.Closed)
            {
                Close();
                return;
            }
            _scene.Tick();
            if (_scaler.NeedsArrange || (_view.PendingInvalidation & (UiInvalidation.Measure | UiInvalidation.Arrange)) != 0)
                Layout();
        }

        protected override void OnHandleInput()
        {
            VRage.ModAPI.IMyInput input = MyAPIGateway.Input;
            if (input == null || _tree == null)
                return;
            // The text screen (Import / Export) is in front: its keys are not the editor's.
            if (NativeDialogs.IsNativeTextBoxOpen)
                return;

            if (input.IsNewKeyPressed(MyKeys.Escape))
            {
                if (_spritePicker != null)
                    _spritePicker.Close();
                else if (!CloseDropDowns())
                    Close();
                return;
            }

            bool ctrl = input.IsAnyCtrlKeyPressed();
            _model.AddToSelection = ctrl;
            _model.Snapping = !input.IsAnyAltKeyPressed();
            if (_input == null)
                _input = new ScreenSpaceInputSource(input);
            _input.AdvanceFrame();
            _tree.HandleInput(_input);

            // Shortcuts only while neither a text field nor the icon dialog takes the keys.
            if (_tree.HasKeyboardFocus || _spritePicker != null)
                return;
            bool fine = input.IsAnyShiftKeyPressed();
            if (input.IsNewKeyPressed(MyKeys.Delete))
                _model.DeleteSelected();
            if (input.IsNewKeyPressed(MyKeys.Q))
                _model.RotateSelected(fine ? -1 : -ROTATE_STEP);
            if (input.IsNewKeyPressed(MyKeys.E))
                _model.RotateSelected(fine ? 1 : ROTATE_STEP);
            int nudge = fine ? NUDGE_STEP / 4 : NUDGE_STEP;
            if (input.IsNewKeyPressed(MyKeys.Left))
                _model.NudgeSelected(-nudge, 0);
            if (input.IsNewKeyPressed(MyKeys.Right))
                _model.NudgeSelected(nudge, 0);
            if (input.IsNewKeyPressed(MyKeys.Up))
                _model.NudgeSelected(0, nudge);
            if (input.IsNewKeyPressed(MyKeys.Down))
                _model.NudgeSelected(0, -nudge);
            if (ctrl && input.IsNewKeyPressed(MyKeys.D))
                _model.DuplicateSelected();
            if (ctrl && (input.IsNewKeyPressed(MyKeys.Y) || (fine && input.IsNewKeyPressed(MyKeys.Z))))
                _model.Redo();
            else if (ctrl && input.IsNewKeyPressed(MyKeys.Z))
                _model.Undo();
            if (ctrl && input.IsNewKeyPressed(MyKeys.G))
            {
                if (fine)
                    _model.UngroupSelected();
                else
                    _model.GroupSelected();
            }
        }

        protected override void OnDraw(float transitionAlpha)
        {
            if (_tree == null)
                return;
            if ((_view.PendingInvalidation & (UiInvalidation.Measure | UiInvalidation.Arrange)) != 0)
                Layout();
            _tree.Draw(transitionAlpha);
        }

        protected override void OnClosed(bool isUnloading)
        {
            _closing = true;
            if (_tree != null)
                _tree.ResetInput();
            if (_spritePicker != null)
                _spritePicker.Close();
            if (_scaler != null)
                _scaler.Save();
            if (_scene != null)
                _scene.Dispose();
            if (_view != null)
                _view.Dispose();
            _tree = null;
            _view = null;
            _scaler = null;
            _scene = null;
            _model = null;
            _preview = null;
            _input = null;
        }

        static bool IsFloorPlan(MyCubeBlock block)
        {
            WarningSignInfo face = DynamicFloorPlanSignSession.FaceInfo(block);
            return face != null && face.IsFloorPlan;
        }

        void OpenEditor()
        {
            var info = DynamicFloorPlanSignSession.FaceInfo(_block);
            var model = new SignEditorViewModel(info.IsFloorPlan ? "FLOOR PLAN SIGN" : "WARNING SIGN", Subtitle(_block), info,
                DynamicFloorPlanSignSession.GetCurrentLabel(_block));
            var view = new SignEditorView();
            var scene = new SignPreviewScene(_block, info);
            model.DesignChanged += () => scene.SetDesign(model.BuildDesign());
            model.FlatModeChanged += () => scene.SetFlat(model.IsFlat);
            scene.SetFlat(model.IsFlat);
            model.SpritePickRequested += () => ShowSpritePicker(model);
            model.OpenRequested += () => ShowPicker(model);
            model.ThumbnailProvider = side => scene.RenderThumbnail(side);
            model.ImportExportRequested += () => ImportExport(model);
            model.AddMenuPicked += view.HideAddMenu;
            scene.SetDesign(model.BuildDesign());
            _model = model;
            _view = view;
            _scaler = new WindowScaler();
            _scaler.AddGrips(view, view.RootElement);
            _scene = scene;
            _preview = view.PreviewElement;
            _dropDowns = view.DropDowns;
        }

        void ShowSpritePicker(SignEditorViewModel model)
        {
            if (_view == null || _spritePicker != null)
                return;
            SpritePickerView dialog = null;
            dialog = new SpritePickerView(new SpritePickerViewModel(model.SpriteOptions(), model.SelectedSprite, sprite =>
            {
                dialog.Close();
                model.PickSprite(sprite);
            }));
            dialog.Closed += () =>
            {
                _spritePicker = null;
                dialog.Dispose();
            };
            dialog.Platform = HostedWindowPlatform.Instance;
            dialog.Styles = SignEditorUi.LoadStyles(SignEditorTheme.ToResourceDictionary(_theme));
            _spritePicker = dialog;
            _scaler.AddGrips(dialog, dialog.RootElement);
            Acrux.Extensions.WindowDialogs.ShowModal(dialog, _view);
            dialog.FocusSearch();
        }

        // ---- Save / Load / Import / Export --------------------------------------------------------------------------

        // The file picker over the editor: the player's saved signs and this face's vanilla templates.
        void ShowPicker(SignEditorViewModel model)
        {
            if (_view == null)
                return;
            WarningSignInfo face = DynamicFloorPlanSignSession.FaceInfo(_block);
            Acrux.Dialogs.FilePickerViewModel picker = null;
            picker = new Acrux.Dialogs.FilePickerViewModel("Load a sign", Acrux.Dialogs.FilePickerMode.PickFile,
                SignTemplateStorage.Roots(face), result => LoadPicked(model, result), null, null,
                result => PickerActions(model, picker, result));
            var dialog = new Acrux.Dialogs.FilePickerView(picker);
            picker.FontSize = 0.62f;
            picker.CloseRequested = dialog.Close;
            dialog.Closed += () =>
            {
                picker.CloseRequested = null;
                picker.OnClosed();
                dialog.Dispose();
            };
            dialog.Platform = HostedWindowPlatform.Instance;
            dialog.Styles = SignEditorUi.LoadStyles(SignEditorTheme.ToResourceDictionary(_theme));
            Acrux.Extensions.WindowDialogs.ShowModal(dialog, _view);
        }

        static void LoadPicked(SignEditorViewModel model, Acrux.Dialogs.FilePickerResult result)
        {
            if (result == null || result.File == null)
                return;
            string template = SignTemplateStorage.VanillaTemplate(result.File.FullPath);
            if (template != null)
            {
                if (!model.LoadTemplate(template))
                    DynamicFloorPlanSignSession.Notify("That template could not be read.", MyFontEnum.Red);
                return;
            }
            string error;
            string text = SignTemplateStorage.Load(result.File.FullPath, out error);
            if (text == null)
            {
                DynamicFloorPlanSignSession.Notify(error, MyFontEnum.Red);
                return;
            }
            if (!model.Import(text))
                DynamicFloorPlanSignSession.Notify("That design has nothing that draws on this sign.", MyFontEnum.Red);
            else
            {
                string name = result.File.Name ?? string.Empty;
                model.SaveName = name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 4) : name;
            }
        }

        List<Acrux.Dialogs.FilePickerContextAction> PickerActions(SignEditorViewModel model,
            Acrux.Dialogs.FilePickerViewModel picker, Acrux.Dialogs.FilePickerResult result)
        {
            var actions = new List<Acrux.Dialogs.FilePickerContextAction>();
            if (result == null || result.File == null || SignTemplateStorage.VanillaTemplate(result.File.FullPath) != null)
                return actions;
            string file = result.File.FullPath;
            actions.Add(new Acrux.Dialogs.FilePickerContextAction("Delete", delegate
            {
                SignTemplateStorage.Delete(file);
                // The picker lists what it was opened with: open it again to show the change.
                if (picker != null)
                    picker.Close();
                ShowPicker(model);
            }) { UseErrorTextStyle = true });
            return actions;
        }

        // The vanilla text screen with the design's XML: Ctrl+C exports it; a design or classic label pasted (Ctrl+V)
        // there is imported when the screen closes.
        static void ImportExport(SignEditorViewModel model)
        {
            string exported = model.ExportText();
            NativeDialogs.OpenNativeTextBox("Sign design", "Ctrl+C to export. Paste a design (Ctrl+V) and close to import.",
                exported, delegate(string text)
            {
                if (text == null || string.Equals(text.Trim(), exported.Trim(), StringComparison.Ordinal))
                    return;
                if (!model.Import(text))
                    DynamicFloorPlanSignSession.Notify("The text is not a design (or label) for this sign.", MyFontEnum.Red);
            });
        }

        bool CloseDropDowns()
        {
            bool closed = false;
            ComboBox[] choices = _dropDowns;
            for (int i = 0; i < choices.Length; i++)
            {
                if (choices[i] == null || !choices[i].IsDropDownOpen)
                    continue;
                choices[i].IsDropDownOpen = false;
                closed = true;
            }
            return closed;
        }

        // The window at the editor's size on a 1080p screen, sized with the screen, kept inside it and scaled as the
        // player dragged it.
        void Layout()
        {
            if (_view == null)
                return;
            RectangleF viewport = Viewport();
            float scale = MathHelper.Clamp(viewport.Height / 1080f, 0.75f, 1.4f);
            var maximum = new Vector2(Math.Max(480f, viewport.Width - SCREEN_MARGIN), Math.Max(360f, viewport.Height - SCREEN_MARGIN));
            Vector2 size = Vector2.Min(new Vector2(WINDOW_WIDTH, WINDOW_HEIGHT) * scale, maximum);
            _view.Width = size.X;
            _view.Height = size.Y;
            _scaler.Arrange(_tree, viewport, size, maximum);
        }

        static RectangleF Viewport()
        {
            var camera = MyAPIGateway.Session != null ? MyAPIGateway.Session.Camera : null;
            if (camera != null && camera.ViewportSize.X > 0f && camera.ViewportSize.Y > 0f)
                return new RectangleF(camera.ViewportOffset, camera.ViewportSize);
            return MyScreenSpace.GetSafeGuiArea();
        }

        void UpdateOutlines()
        {
            if (_view == null || _scene == null)
                return;
            _outlines.Clear();
            _outlineColors.Clear();
            _outlineWidths.Clear();
            List<Vector2[]> guides = _model.SnapGuides();
            for (int i = 0; i < guides.Count; i++)
                AddOutline(guides[i], _guide, 1f);
            List<Vector2[]> selected = _model.SelectionOutlines();
            for (int i = 0; i < selected.Count; i++)
                AddOutline(selected[i], _accent, 2f);
            Vector2 units;
            if (!float.IsNaN(_hover.X) && _scene.TryPickFace(_hover, out units))
            {
                List<Vector2[]> hovered = _model.HoverOutlines(units);
                for (int i = 0; i < hovered.Count; i++)
                    AddOutline(hovered[i], new Color(_accent, 0.5f), 1f);
            }
            _preview.SetOutlines(_outlines, _outlineColors, _outlineWidths);
        }

        void AddOutline(Vector2[] corners, Color color, float width)
        {
            if (corners == null)
                return;
            var pixels = new Vector2[corners.Length];
            for (int i = 0; i < corners.Length; i++)
            {
                if (!_scene.TryProject(corners[i], out pixels[i]))
                    return;
            }
            _outlines.Add(pixels);
            _outlineColors.Add(color);
            _outlineWidths.Add(width);
        }

        static string Subtitle(MyCubeBlock block)
        {
            string grid = block.CubeGrid != null ? block.CubeGrid.DisplayName : string.Empty;
            string name = ((IMyCubeBlock)block).DisplayNameText;
            return string.IsNullOrEmpty(grid) ? name : grid + " - " + name;
        }

        // As the LCD mod themes a block's apps: the owner's faction color, else the player's, else its default seed.
        static Color SeedColor(MyCubeBlock block)
        {
            IMyFactionCollection factions = MyAPIGateway.Session != null ? MyAPIGateway.Session.Factions : null;
            if (factions == null)
                return SignEditorTheme.DefaultSeed;
            IMyFaction faction = factions.TryGetPlayerFaction(block.OwnerId);
            if (faction == null && MyAPIGateway.Session.Player != null)
                faction = factions.TryGetPlayerFaction(MyAPIGateway.Session.Player.IdentityId);
            if (faction == null)
                return SignEditorTheme.DefaultSeed;
            return MyColorPickerConstants.HSVOffsetToHSV(faction.IconColor).HSVtoColor();
        }

        /// <summary>The window is drawn by this screen's own visual tree: its platform only tracks whether it is open.</summary>
        sealed class HostedWindowPlatform : IWindowPlatform
        {
            public static readonly HostedWindowPlatform Instance = new HostedWindowPlatform();

            public IWindowImpl CreateWindowImpl(Window window)
            {
                return new HostedWindowImpl();
            }

            sealed class HostedWindowImpl : IWindowImpl
            {
                public bool IsOpen { get; private set; }
                public void Open() { IsOpen = true; }
                public void Close() { IsOpen = false; }
                public void BindOpen(Key key) { }
                public bool UnbindOpen(Key key) { return false; }
                public void Dispose() { IsOpen = false; }
            }
        }
    }
}
