using System;
using DynamicFloorPlanSign.Client.Editor;
using DynamicFloorPlanSign.Client.UI;
using DynamicFloorPlanSign.Common;
using DynamicFloorPlanSign.Common.Networking;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using DynamicFloorPlanSign.Common.Warning;
using VRageMath;

namespace DynamicFloorPlanSign
{
    // todo: remove partial class and split to dedicated editor class
    public partial class DynamicFloorPlanSignSession
    {
        // I could use ADK command for this, but why bother?
        const string COMMAND = "/sign";

        const double RAY_LENGTH = 20.0;
        
        const string RAYCAST_FAIL = "Look at a floor plan or warning sign to edit it.";

        internal static void Notify(string text, string font = MyFontEnum.Green)
        {
            if (MyAPIGateway.Utilities != null && !string.IsNullOrWhiteSpace(text))
                MyAPIGateway.Utilities.ShowNotification(text, 1500, font);
        }

        internal static void OpenEditorFromUseObject(MyCubeBlock block, IMyEntity user)
        {
            if (Instance == null || block == null || user == null || MyAPIGateway.Session == null)
                return;

            IMyPlayer localPlayer = MyAPIGateway.Session.LocalHumanPlayer;
            if (localPlayer == null || localPlayer.Character == null || localPlayer.Character.EntityId != user.EntityId)
                return;

            Instance.OpenEditor(block);
        }

        void OpenEditor(MyCubeBlock block)
        {
            if (!IsDynamicSign(block?.SlimBlock))
                return;

            if (!CanLocalPlayerEditSign(block))
            {
                Notify(EDIT_DENIED, MyFontEnum.Red);
                return;
            }

            long gridId = block.CubeGrid.EntityId;
            Vector3I position = block.Position;

            // The design editor needs the Acrux UI mod; without it a floor plan sign falls back to the LCD editor and
            // its classic label.
            if (SignEditorUi.IsReady)
            {
                new SignEditorScreen(block, delegate(string edited) { SubmitText(gridId, position, edited); }).Open();
                return;
            }
            WarningSignInfo face = FaceInfo(block);
            if (face == null || !face.IsFloorPlan)
            {
                Notify("Editing warning signs needs the Acrux UI mod in this world.", MyFontEnum.Red);
                return;
            }

            WarningDesignXml design = ParseFor(face, GetCurrentLabel(block));
            string classic = ClassicLabels.ToClassic(design);
            string hint = "A-Z, spaces, | / \\ + - = _ < >, [font=\"name\"]...[/font]; max " + SignTextRules.MAX_LINE_LENGTH +
                          " chars/line, 2 lines";
            if (classic == null)
            {
                classic = ClassicLabels.PlainText(design);
                hint = "This sign has a design made in the editor; saving here replaces it. " + hint;
            }

            TextInputHelper.SpawnForLocalPlayer(
                "Floor Plan Sign editor",
                delegate(string entered) { SubmitText(gridId, position, entered); },
                classic,
                hint);
        }

        void OnMessageEntered(string messageText, ref bool sendToOthers)
        {
            if (messageText == null)
                return;

            string trimmed = messageText.Trim();
            if (!trimmed.StartsWith(COMMAND, StringComparison.OrdinalIgnoreCase))
                return;

            if (trimmed.Length > COMMAND.Length && !char.IsWhiteSpace(trimmed[COMMAND.Length]))
                return;

            sendToOthers = false;

            MyCubeBlock block;
            if (!TryGetLookedAtFloorPlan(out block))
                return;

            string text = trimmed.Length > COMMAND.Length
                ? trimmed.Substring(COMMAND.Length).Trim()
                : string.Empty;

            if (text.Length == 0)
            {
                OpenEditor(block);
                return;
            }

            SubmitText(block.CubeGrid.EntityId, block.Position, text);
        }

        public void SubmitText(long gridId, Vector3I position, string rawText)
        {
            MyCubeBlock currentBlock;
            if (!TryResolveSign(gridId, position, out currentBlock))
                return;

            WarningSignInfo face = FaceInfo(currentBlock);
            bool warning = face == null || !face.IsFloorPlan;
            if (!WarningDesignCodec.IsDesign(rawText))
            {
                if (warning)
                {
                    Notify("That is a floor plan label: warning signs take designs from the editor.", MyFontEnum.Red);
                    return;
                }
                string unknownFont = SignTextRules.FindUnknownFont(rawText);
                if (unknownFont != null)
                    Notify("Unknown sign font '" + unknownFont + "'; using the default font.", MyFontEnum.Red);
            }

            string normalized = NormalizeFor(currentBlock, rawText);
            if (normalized.Length == 0)
            {
                Notify(warning ? "The design is empty after filtering." : "Sign text is empty after filtering.",
                    MyFontEnum.Red);
                return;
            }

            if (!CanLocalPlayerEditSign(currentBlock))
            {
                Notify(EDIT_DENIED, MyFontEnum.Red);
                return;
            }

            if (string.Equals(GetCurrentLabel(currentBlock), normalized, StringComparison.Ordinal))
                return;

            if (MyAPIGateway.Multiplayer != null && MyAPIGateway.Multiplayer.MultiplayerActive &&
                !MyAPIGateway.Multiplayer.IsServer)
            {
                if (_network != null)
                    _network.TransmitToServer(new SignTextUpdate
                    {
                        GridId = gridId,
                        X = position.X,
                        Y = position.Y,
                        Z = position.Z,
                        Text = normalized
                    }, sendToAllPlayers: false);
                return;
            }

            ProcessServerRequest(gridId, position, normalized, MyAPIGateway.Multiplayer != null ? MyAPIGateway.Multiplayer.MyId : 0UL);
        }

        bool TryGetLookedAtFloorPlan(out MyCubeBlock fat)
        {
            fat = null;
            if (MyAPIGateway.Session == null || MyAPIGateway.Session.Camera == null)
            {
                Notify("No camera available.", MyFontEnum.Red);
                return false;
            }

            Vector3D from = MyAPIGateway.Session.Camera.WorldMatrix.Translation;
            Vector3D to = from + MyAPIGateway.Session.Camera.WorldMatrix.Forward * RAY_LENGTH;
            IHitInfo hit;
            if (!MyAPIGateway.Physics.CastRay(from, to, out hit) || hit == null)
            {
                Notify(RAYCAST_FAIL, MyFontEnum.Red);
                return false;
            }

            IMyCubeGrid grid = hit.HitEntity as IMyCubeGrid;
            if (grid == null)
            {
                Notify(RAYCAST_FAIL, MyFontEnum.Red);
                return false;
            }

            Vector3I? cell = grid.RayCastBlocks(from, to);
            if (!cell.HasValue)
            {
                Notify(RAYCAST_FAIL, MyFontEnum.Red);
                return false;
            }

            IMySlimBlock slim = grid.GetCubeBlock(cell.Value);
            if (!IsDynamicSign(slim))
            {
                Notify(RAYCAST_FAIL, MyFontEnum.Red);
                return false;
            }

            fat = slim.FatBlock as MyCubeBlock;
            return fat != null;
        }

        void NotifyIfLocalSender(ulong sender, string message)
        {
            if (MyAPIGateway.Multiplayer == null || !MyAPIGateway.Multiplayer.MultiplayerActive ||
                sender == MyAPIGateway.Multiplayer.MyId)
                Notify(message);
        }
    }
}
