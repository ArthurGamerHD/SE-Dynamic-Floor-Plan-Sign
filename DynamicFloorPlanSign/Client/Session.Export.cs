using System;
using System.Collections.Generic;
using Adk.Utils;
using DynamicFloorPlanSign.Client.Rendering;
using DynamicFloorPlanSign.Common.Warning;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.Utils;
using VRageMath;

namespace DynamicFloorPlanSign
{
    /// <summary>"/sign export": writes the Data/DynamicSigns.xml of the mod whose sign the player looks at.</summary>
    public partial class DynamicFloorPlanSignSession
    {
        const string EXPORT = "export";
        const string EXPORT_TURN = "turn=";
        const string EXPORT_SENDER = "Dynamic Sign";

        // This session's exports by mod: a mod's signs are exported one at a time into the same file.
        readonly Dictionary<string, List<DynamicSignXml>> _exported = new Dictionary<string, List<DynamicSignXml>>(StringComparer.Ordinal);

        /// <summary>False when the text is a label that only starts with the word.</summary>
        bool TryExport(string text)
        {
            string[] words = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0 || words.Length > 2 || !words[0].Equals(EXPORT, StringComparison.OrdinalIgnoreCase))
                return false;
            int? turn = null;
            if (words.Length == 2)
            {
                if (!words[1].StartsWith(EXPORT_TURN, StringComparison.OrdinalIgnoreCase))
                    return false;
                int degrees;
                if (!int.TryParse(words[1].Substring(EXPORT_TURN.Length), out degrees) ||
                    (degrees != 0 && degrees != 90 && degrees != 180 && degrees != 270))
                {
                    TellExport("turn must be 0, 90, 180 or 270.");
                    return true;
                }
                turn = degrees;
            }
            IMySlimBlock slim;
            if (!TryGetLookedAtBlock("Look at the sign you want to export.", out slim))
                return true;
            try
            {
                ExportSign(slim.FatBlock as MyCubeBlock, turn);
            }
            catch (Exception e)
            {
                LogHelper.Log(MyLogSeverity.Error, "Sign export failed: " + e);
                TellExport("Failed: " + e.Message);
            }
            return true;
        }

        void ExportSign(MyCubeBlock block, int? turn)
        {
            if (block == null || block.BlockDefinition.Context == null || block.BlockDefinition.Context.IsBaseGame)
            {
                TellExport("This block is not from a mod.");
                return;
            }
            string subtype = block.BlockDefinition.Id.SubtypeName;
            MyObjectBuilder_Checkpoint.ModItem mod = block.BlockDefinition.Context.ModItem;

            DynamicSignsXml file = ThirdPartySigns.ReadFile(mod) ?? new DynamicSignsXml();
            List<DynamicSignXml> exported;
            if (!_exported.TryGetValue(mod.Name, out exported))
                exported = new List<DynamicSignXml>();
            foreach (DynamicSignXml earlier in exported)
                ReplaceSign(file.Signs, earlier);

            // The mod's own values stay: they may be set by hand, and the sign's designs are drawn on them.
            DynamicSignXml known = FindSign(file.Signs, subtype), sign = known;
            string problem = null;
            if (known == null || turn.HasValue || !ThirdPartySigns.IsComplete(known))
            {
                MatrixD camera = MyAPIGateway.Session.Camera.WorldMatrix, toBlock = block.PositionComp.WorldMatrixNormalizedInv;
                sign = RuntimeMwmBuilder.DescribeFace(subtype, block.BlockDefinition.Model, mod,
                    (Vector3)Vector3D.Transform(camera.Translation, toBlock),
                    (Vector3)Vector3D.TransformNormal(camera.Forward, toBlock),
                    (Vector3)Vector3D.TransformNormal(camera.Down, toBlock), turn, out problem);
                if (sign != null && known != null)
                    sign.Design = known.Design;
            }
            if (sign != null)
                problem = ThirdPartySigns.Problem(sign, mod);
            if (problem != null)
            {
                TellExport(problem);
                return;
            }

            WarningSignInfo face = FaceInfo(block);
            string stored;
            if (face != null && TryGetStoredText(block, out stored))
            {
                WarningDesignXml design = ParseFor(face, stored);
                if (design != null)
                    sign.Design = design;
            }

            ReplaceSign(file.Signs, sign);
            ReplaceSign(exported, sign);
            _exported[mod.Name] = exported;
            string path = ThirdPartySigns.WriteToStorage("DynamicSigns_", file, mod);

            TellExport(subtype + ": texture " + sign.Texture + ", " + sign.Width + "x" + sign.Height + ", turn " + sign.Turn +
                       (string.IsNullOrEmpty(sign.Uv) ? string.Empty : ", uv " + sign.Uv) +
                       (sign.Design == null ? ", no design" : ", with design"));
            TellExport(file.Signs.Count + " sign(s) written. Copy it to your mod as Data/DynamicSigns.xml and reload the world: " +
                       path);
        }

        static DynamicSignXml FindSign(List<DynamicSignXml> signs, string subtype)
        {
            // The last of two entries is the one the loader keeps.
            for (int i = signs.Count - 1; i >= 0; i--)
            {
                if (signs[i].Subtype != null && signs[i].Subtype.Trim() == subtype)
                    return signs[i];
            }
            return null;
        }

        static void ReplaceSign(List<DynamicSignXml> signs, DynamicSignXml sign)
        {
            DynamicSignXml old = FindSign(signs, sign.Subtype.Trim());
            if (old == null)
                signs.Add(sign);
            else
                signs[signs.IndexOf(old)] = sign;
        }

        void ShowSignNotices()
        {
            foreach (string notice in ThirdPartySigns.Notices)
                TellExport(notice);
            ThirdPartySigns.Notices.Clear();
        }

        static void TellExport(string text)
        {
            MyAPIGateway.Utilities.ShowMessage(EXPORT_SENDER, text);
        }
    }
}
