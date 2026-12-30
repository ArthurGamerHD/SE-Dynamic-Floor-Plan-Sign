using System;
using System.Collections.Generic;
using System.Text;
using DynamicFloorPlanSign.Common.Warning;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace DynamicFloorPlanSign
{
    /// <summary>
    /// The signs the mod edits: floor plan signs and warning signs. Both are sign faces (<see cref="WarningSignInfo"/>)
    /// carrying one design format (<see cref="WarningDesignCodec"/>), stored under the same key and sent the same way.
    /// A floor plan sign also reads the live mod's classic labels (<see cref="ClassicLabels"/>): a stored label is
    /// shown as the design it converts to, and typed labels (/sign, the LCD editor) are converted on the way in.
    /// </summary>
    public partial class DynamicFloorPlanSignSession
    {
        static readonly Dictionary<string, string> WarningTemplates = new Dictionary<string, string>(StringComparer.Ordinal);

        static bool IsDynamicSign(IMySlimBlock slim)
        {
            return FaceInfo(slim) != null;
        }

        /// <summary>The block's sign face, or null when the mod does not edit it.</summary>
        internal static WarningSignInfo FaceInfo(IMySlimBlock slim)
        {
            MyCubeBlock block = slim == null ? null : slim.FatBlock as MyCubeBlock;
            return FaceInfo(block);
        }

        internal static WarningSignInfo FaceInfo(MyCubeBlock block)
        {
            if (block == null || block.BlockDefinition == null || !SignAtlasMap.IsLoaded)
                return null;
            WarningSignInfo info;
            return WarningSignCatalog.TryGet(block.BlockDefinition.Id.SubtypeName, out info) ? info : null;
        }

        static bool IsFloorPlan(MyCubeBlock block)
        {
            WarningSignInfo face = FaceInfo(block);
            return face != null && face.IsFloorPlan;
        }

        /// <summary>
        /// The canonical stored form of a design (or, on a floor plan sign, a classic label) for this block's face;
        /// empty when nothing is left.
        /// </summary>
        internal static string NormalizeFor(MyCubeBlock block, string text)
        {
            return NormalizeFor(FaceInfo(block), text);
        }

        internal static string NormalizeFor(WarningSignInfo face, string text)
        {
            if (face == null || string.IsNullOrWhiteSpace(text))
                return string.Empty;
            WarningDesignXml design;
            if (WarningDesignCodec.IsDesign(text))
            {
                if (!face.IsFloorPlan)
                    return WarningDesignCodec.Normalize(text, face.DesignWidth, face.DesignHeight);
                design = WarningDesignCodec.Parse(text, face.DesignWidth, face.DesignHeight);
            }
            else
            {
                design = face.IsFloorPlan ? ClassicLabels.ToDesign(text) : null;
            }
            if (design == null)
                return string.Empty;
            WarningDesignCodec.Normalize(design, face.DesignWidth, face.DesignHeight);
            // Nothing drawn but the background is nothing at all.
            if (design.Layers.Count == 0 || (design.Layers.Count == 1 && ClassicLabels.IsBackground(design.Layers[0])))
                return string.Empty;
            ClassicLabels.EnsureBackground(design);
            WarningDesignCodec.Normalize(design, face.DesignWidth, face.DesignHeight);
            return WarningDesignCodec.Serialize(design);
        }

        /// <summary>The design on <paramref name="face"/>, normalized; null when nothing draws.</summary>
        internal static WarningDesignXml ParseFor(WarningSignInfo face, string text)
        {
            string normalized = NormalizeFor(face, text);
            return normalized.Length == 0 ? null : WarningDesignCodec.Parse(normalized, face.DesignWidth, face.DesignHeight);
        }

        /// <summary>What a design says, for messages.</summary>
        internal static string DescribeFor(MyCubeBlock block, string text)
        {
            WarningSignInfo face = FaceInfo(block);
            WarningDesignXml design = ParseFor(face, text);
            if (design == null)
                return string.Empty;
            string words = ClassicLabels.PlainText(design);
            return words.Length > 0 ? words : "(design)";
        }

        /// <summary>The vanilla design of a sign face, canonical (the editor's start and the "no design" state).</summary>
        internal static string WarningTemplateDesign(WarningSignInfo info)
        {
            if (info == null)
                return string.Empty;
            if (info.IsThirdParty)
                return info.DefaultDesign == null ? string.Empty : NormalizeFor(info, WarningDesignCodec.Serialize(info.DefaultDesign));
            string key = (info.IsFloorPlan ? "floorplan:" : "warning:") + info.Template;
            string design;
            if (WarningTemplates.TryGetValue(key, out design))
                return design;
            design = WarningTemplateDesign(info.Template, info);
            WarningTemplates[key] = design;
            return design;
        }

        /// <summary>
        /// A vanilla template by name, canonical for this face; empty when it is unknown. Floor plan templates are the
        /// vanilla labels, warning sign templates the recipes in Data/SignAtlas/Templates.
        /// </summary>
        internal static string WarningTemplateDesign(string template, WarningSignInfo face)
        {
            if (face == null || string.IsNullOrEmpty(template))
                return string.Empty;
            if (face.IsFloorPlan)
                return NormalizeFor(face, template);
            string xml = SignAtlasMap.ReadTemplate(template);
            if (xml == null)
                return string.Empty;
            // A recipe is drawn as the atlas holds its own sign's face (templates are named by that sign): turned
            // ones are turned upright first, whichever face they are loaded on.
            WarningSignInfo source;
            int turn = WarningSignCatalog.TryGet(template, out source) && source != null ? source.Turn : 0;
            if (turn == 0)
                return WarningDesignCodec.Normalize(xml, face.DesignWidth, face.DesignHeight);
            WarningDesignXml design = WarningDesignCodec.Parse(xml, face.DesignWidth, face.DesignHeight);
            if (design == null)
                return string.Empty;
            WarningDesignCodec.TurnUpright(design, turn);
            WarningDesignCodec.Normalize(design, face.DesignWidth, face.DesignHeight);
            return design.Layers.Count == 0 ? string.Empty : WarningDesignCodec.Serialize(design);
        }

        bool TryResolveSign(long gridId, Vector3I position, out MyCubeBlock block)
        {
            block = null;
            IMyEntity entity;
            if (MyAPIGateway.Entities == null || !MyAPIGateway.Entities.TryGetEntityById(gridId, out entity))
                return false;
            IMyCubeGrid grid = entity as IMyCubeGrid;
            if (grid == null)
                return false;
            IMySlimBlock slim = grid.GetCubeBlock(position);
            if (!IsDynamicSign(slim))
                return false;
            block = slim.FatBlock as MyCubeBlock;
            return block != null;
        }

        /// <summary>A received design normalized for the block it is for; null when the block is not known here.</summary>
        string NormalizeForPosition(long gridId, Vector3I position, string text)
        {
            MyCubeBlock block;
            return TryResolveSign(gridId, position, out block) ? NormalizeFor(block, text) : null;
        }
    }
}
