using System;
using System.Collections.Generic;
using DynamicFloorPlanSign.Common;
using VRage.Game;

namespace DynamicFloorPlanSign.Common.Warning
{
    internal enum SignFaceKind
    {
        Warning,
        FloorPlan
    }

    /// <summary>
    /// A sign face the mod edits: where it is in the vanilla atlas its model samples and the design space laid over
    /// it. Warning signs (one per block subtype) and the floor plan face (one for every floor plan sign,
    /// <see cref="FloorPlanFace"/>) are described alike, so one design format, editor and renderer serve both.
    /// </summary>
    internal sealed class WarningSignInfo
    {
        public readonly SignFaceKind Kind;
        public readonly string Subtype;
        /// <summary>
        /// The vanilla design. Warning signs: the name of its template (Data/SignAtlas/Templates/&lt;name&gt;.xml);
        /// floor plan signs: the vanilla label (a classic label, <see cref="ClassicLabels"/>).
        /// </summary>
        public readonly string Template;
        /// <summary>The vanilla atlas the face samples ("WarningSigns", "WarningSignsEaster").</summary>
        public readonly string Atlas;
        /// <summary>The design's rectangle in the vanilla atlas, in pixels.</summary>
        public readonly float X0, Y0, X1, Y1;
        /// <summary>A new design's size, in design units (warning signs: the atlas pixels; floor plan: 1/10 mm).</summary>
        public readonly int DesignWidth, DesignHeight;
        /// <summary>How far in front of the face the design's first layer sits, metres.</summary>
        public readonly float LayerOffset;
        /// <summary>
        /// Degrees counter-clockwise the upright design is turned to lie in the atlas (0, 90, 180 or 270): a few
        /// vanilla signs keep their face turned in the atlas. Designs are always upright as the sign is seen; with a
        /// quarter turn the design's width is the atlas rectangle's height.
        /// </summary>
        public readonly int Turn;
        /// <summary>The block is another mod's (<see cref="ThirdPartySigns"/>): its model and textures are in <see cref="Mod"/>.</summary>
        public readonly bool IsThirdParty;
        public readonly MyObjectBuilder_Checkpoint.ModItem Mod;
        /// <summary>Another mod's own starting design; null for none.</summary>
        public readonly WarningDesignXml DefaultDesign;

        // The vanilla faces stored turned in their atlas, by template (measured from the models: u and v run down
        // and left on LargeWarningSign7/16 and their small ones, up and right on LargeWarningSign6).
        static readonly Dictionary<string, int> Turns = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            { "LargeWarningSign6", 270 },
            { "LargeWarningSign7", 90 },
            { "LargeWarningSign16", 90 }
        };

        public WarningSignInfo(string subtype, string template, string atlas, int x0, int y0, int x1, int y1)
            : this(SignFaceKind.Warning, subtype, template, atlas, x0, y0, x1, y1,
                QuarterTurned(template) ? y1 - y0 : x1 - x0, QuarterTurned(template) ? x1 - x0 : y1 - y0, 0f)
        {
        }

        static bool QuarterTurned(string template)
        {
            int turn;
            return template != null && Turns.TryGetValue(template, out turn) && (turn == 90 || turn == 270);
        }

        public WarningSignInfo(SignFaceKind kind, string subtype, string template, string atlas, float x0, float y0,
            float x1, float y1, int designWidth, int designHeight, float layerOffset)
        {
            Kind = kind;
            Subtype = subtype;
            Template = template;
            Atlas = atlas;
            X0 = x0;
            Y0 = y0;
            X1 = x1;
            Y1 = y1;
            DesignWidth = designWidth;
            DesignHeight = designHeight;
            LayerOffset = layerOffset;
            int turn;
            Turn = kind == SignFaceKind.Warning && template != null && Turns.TryGetValue(template, out turn) ? turn : 0;
        }

        /// <summary>Another mod's sign; the rectangle in pixels of a texture taken as VanillaAtlasSize wide and high.</summary>
        public WarningSignInfo(string subtype, string texture, float x0, float y0, float x1, float y1, int designWidth,
            int designHeight, int turn, MyObjectBuilder_Checkpoint.ModItem mod, WarningDesignXml defaultDesign)
            : this(SignFaceKind.Warning, subtype, subtype, texture, x0, y0, x1, y1, designWidth, designHeight, 0f)
        {
            Turn = turn;
            IsThirdParty = true;
            Mod = mod;
            DefaultDesign = defaultDesign;
        }

        /// <summary>A point of <paramref name="design"/> (design units) in atlas pixels.</summary>
        public void DesignToAtlas(float x, float y, WarningDesignXml design, out float ax, out float ay)
        {
            float s = x / Math.Max(1f, design.Width), t = y / Math.Max(1f, design.Height), a, b;
            switch ((Turn + design.Turn) % 360)
            {
                case 90:
                    a = t;
                    b = 1f - s;
                    break;
                case 180:
                    a = 1f - s;
                    b = 1f - t;
                    break;
                case 270:
                    a = 1f - t;
                    b = s;
                    break;
                default:
                    a = s;
                    b = t;
                    break;
            }
            ax = X0 + a * Width;
            ay = Y0 + b * Height;
        }

        /// <summary>The inverse of <see cref="DesignToAtlas"/>.</summary>
        public void AtlasToDesign(float ax, float ay, WarningDesignXml design, out float x, out float y)
        {
            float s, t;
            Unturn((Turn + design.Turn) % 360, (ax - X0) / Math.Max(1e-6f, Width), (ay - Y0) / Math.Max(1e-6f, Height),
                out s, out t);
            x = s * design.Width;
            y = t * design.Height;
        }

        /// <summary>A point of the atlas rectangle (0..1 across and down) as a point of the upright design (0..1).</summary>
        public static void Unturn(int turn, float a, float b, out float s, out float t)
        {
            switch (turn)
            {
                case 90:
                    s = 1f - b;
                    t = a;
                    break;
                case 180:
                    s = 1f - a;
                    t = 1f - b;
                    break;
                case 270:
                    s = b;
                    t = 1f - a;
                    break;
                default:
                    s = a;
                    t = b;
                    break;
            }
        }

        public bool IsFloorPlan
        {
            get { return Kind == SignFaceKind.FloorPlan; }
        }

        /// <summary>The design rectangle's size in atlas pixels.</summary>
        public float Width
        {
            get { return X1 - X0; }
        }

        public float Height
        {
            get { return Y1 - Y0; }
        }

        /// <summary>The ColorMetal texture's name, as the face's material references it.</summary>
        public string AtlasTextureStem
        {
            get { return IsThirdParty ? Atlas : Atlas + "_cm"; }
        }
    }

    /// <summary>The vanilla warning sign blocks (data generated by Tools/make_warning_catalog.py).</summary>
    internal static partial class WarningSignCatalog
    {
        static Dictionary<string, WarningSignInfo> _bySubtype;

        public static int VanillaAtlasSize
        {
            get { return VANILLA_ATLAS_SIZE; }
        }

        static readonly Dictionary<string, WarningSignInfo> FloorPlans = new Dictionary<string, WarningSignInfo>(StringComparer.Ordinal);

        /// <summary>The face of a warning or floor plan sign subtype.</summary>
        public static bool TryGet(string subtype, out WarningSignInfo info)
        {
            info = null;
            if (string.IsNullOrEmpty(subtype))
                return false;
            if (FloorPlanFace.IsFloorPlanSubtype(subtype))
            {
                if (!FloorPlans.TryGetValue(subtype, out info))
                {
                    string label;
                    if (!VanillaSignCatalog.TryGetLabel(subtype, out label))
                        label = string.Empty;
                    info = new WarningSignInfo(SignFaceKind.FloorPlan, subtype, label, FloorPlanFace.ATLAS,
                        FloorPlanFace.AtlasX0, FloorPlanFace.AtlasY0, FloorPlanFace.AtlasX1, FloorPlanFace.AtlasY1,
                        FloorPlanFace.DESIGN_WIDTH, FloorPlanFace.DESIGN_HEIGHT,
                        (float)(FloorPlanFace.TEXT_Z - FloorPlanFace.PLATE_Z));
                    FloorPlans[subtype] = info;
                }
                return true;
            }
            if (_bySubtype == null)
            {
                var map = new Dictionary<string, WarningSignInfo>(StringComparer.Ordinal);
                for (int i = 0; i < Signs.Length; i++)
                    map[Signs[i].Subtype] = Signs[i];
                _bySubtype = map;
            }
            return _bySubtype.TryGetValue(subtype, out info) || ThirdParty.TryGetValue(subtype, out info);
        }

        static readonly Dictionary<string, WarningSignInfo> ThirdParty = new Dictionary<string, WarningSignInfo>(StringComparer.Ordinal);

        public static bool IsBuiltIn(string subtype)
        {
            WarningSignInfo info;
            return TryGet(subtype, out info) && !info.IsThirdParty;
        }

        public static void AddThirdParty(WarningSignInfo info)
        {
            ThirdParty[info.Subtype] = info;
        }

        public static void ClearThirdParty()
        {
            ThirdParty.Clear();
        }

        public static bool IsWarningSign(string subtype)
        {
            WarningSignInfo info;
            return TryGet(subtype, out info) && !info.IsFloorPlan;
        }

        /// <summary>The editor's templates for a face: warning sign designs by name, or the vanilla floor plan labels.</summary>
        public static List<string> Templates(WarningSignInfo face)
        {
            return face != null && face.IsFloorPlan ? VanillaSignCatalog.Labels() : Templates();
        }

        /// <summary>Every vanilla warning design, once, by name.</summary>
        public static List<string> Templates()
        {
            var names = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < Signs.Length; i++)
            {
                if (seen.Add(Signs[i].Template))
                    names.Add(Signs[i].Template);
            }
            names.Sort(CompareNatural);
            return names;
        }

        // "LargeWarningSign2" before "LargeWarningSign10".
        static int CompareNatural(string a, string b)
        {
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
                {
                    int si = i, sj = j;
                    while (i < a.Length && char.IsDigit(a[i]))
                        i++;
                    while (j < b.Length && char.IsDigit(b[j]))
                        j++;
                    int na = int.Parse(a.Substring(si, i - si));
                    int nb = int.Parse(b.Substring(sj, j - sj));
                    if (na != nb)
                        return na.CompareTo(nb);
                    continue;
                }
                if (a[i] != b[j])
                    return a[i].CompareTo(b[j]);
                i++;
                j++;
            }
            return a.Length.CompareTo(b.Length);
        }
    }
}
