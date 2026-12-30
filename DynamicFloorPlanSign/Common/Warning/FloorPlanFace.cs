namespace DynamicFloorPlanSign.Common.Warning
{
    /// <summary>
    /// The floor plan sign's face as a sign face like the warning signs': the template (FloorPlanMaintenance_LOD0)
    /// draws its plate from the vanilla WarningSignsEaster atlas. Measured by Tools/measure_floor_plan.py.
    /// <para>
    /// Floor plan designs are in tenths of a millimetre from the face's top-left corner (+X right, +Y down), so the
    /// classic labels (<see cref="ClassicLabels"/>) keep the live mod's placement to well below the model's
    /// half-float precision.
    /// </para>
    /// </summary>
    internal static class FloorPlanFace
    {
        // Names the template's LODs.
        public const string TEMPLATE_MODEL = @"Models\Cubes\large\FloorPlanMaintenance.mwm";
        public const string TEMPLATE_PATH = @"Models\Cubes\large\FloorPlanMaintenance_LOD0.mwm";
        public const string ATLAS = "WarningSignsEaster";
        public const string SUBTYPE_PREFIX = "LargeBlockFloorPlanSign";

        // The face, model metres: the frame's outer edge (the classic layout's frame of reference).
        public const double FACE_X_MIN = -0.59619140625d;
        public const double FACE_X_MAX = 0.59619140625d;
        public const double FACE_Y_MIN = 0.927734375d;
        public const double FACE_Y_MAX = 1.1279296875d;
        /// <summary>The plane the classic text lies on, in front of the plate (-1.1796875).</summary>
        public const double TEXT_Z = -1.1767578125d;
        public const double PLATE_Z = -1.1796875d;

        // The classic label band: left-aligned text stops short of the right marker; mirrored for the left one.
        public const double TEXT_X_MIN = -0.433349609375d;
        public const double TEXT_X_MAX = 0.263916015625d;
        public const double TEXT_Y_MIN = 0.98974609375d;
        public const double TEXT_Y_MAX = 1.0693359375d;
        public const double MIRRORED_TEXT_X_MIN = -TEXT_X_MAX;
        public const double MIRRORED_TEXT_X_MAX = -TEXT_X_MIN;
        // The two classic lines leave a gutter of this share of the band between them.
        public const double LINE_GAP = 0.08d;
        /// <summary>The classic letter gap, metres (shrinks with the line).</summary>
        public const double LETTER_GAP = 0.001d;

        // The vanilla marker quad and its brackets (template vertices 2493..2496, 2517..2556); the left marker is
        // the same moved by MARKER_LEFT_DX.
        public const double MARKER_X_MIN = 0.365966796875d, MARKER_X_MAX = 0.463134765625d;
        public const double MARKER_Y_MIN = 0.98583984375d, MARKER_Y_MAX = 1.0751953125d;
        public const double BRACKET_X_MIN = 0.348388671875d, BRACKET_X_MAX = 0.478271484375d;
        public const double BRACKET_Y_MIN = 0.96435546875d, BRACKET_Y_MAX = 1.08984375d;
        public const double MARKER_LEFT_DX = -0.8291015625d;

        // The plate (the template's face without its frame), model metres: where the background lies.
        public const double PLATE_X_MIN = -0.58984375d, PLATE_X_MAX = 0.58984375d;
        public const double PLATE_Y_MIN = 0.93310546875d, PLATE_Y_MAX = 1.1142578125d;

        /// <summary>
        /// Every floor plan design's bottom layer, as a warning sign's base: the plate in a color people pick (the
        /// vanilla yellow by default), its hazard stripes in the same color at <see cref="STRIPE_SHADE"/>.
        /// </summary>
        public const string BACKGROUND_SPRITE = "Bases/FloorPlan_Plate_Mask";
        public const string BACKGROUND_COLOR = "#F6BE0E";
        /// <summary>
        /// The template's black bracket frame (sides and a bottom bar off to the left), as a layer over the whole face
        /// rectangle: the vanilla frame is taken out of the model and drawn this way, so it lies over the background.
        /// </summary>
        public const string FRAME_SPRITE = "FloorPlan/Frame_Mask";
        public const string FRAME_COLOR = "#000000";

        /// <summary>The stripes' color as a share of the plate's (measured: 184/246, 142/190).</summary>
        public const float STRIPE_SHADE = 0.748f;

        /// <summary>Design units per metre.</summary>
        public const double UNITS_PER_METRE = 10000d;
        public const int DESIGN_WIDTH = 11924;
        public const int DESIGN_HEIGHT = 2002;

        // WarningSignsEaster pixels from model metres on the plate: u = U_PER_X x + U_AT_0, v = V_PER_Y y + V_AT_0.
        const double U_PER_X = 311.52317880794703d;
        const double U_AT_0 = 786.25d;
        const double V_PER_Y = -309.1320754716981d;
        const double V_AT_0 = 2319.4528301886794d;

        /// <summary>The design's rectangle in the vanilla atlas, so a design unit is exactly 1/10 mm.</summary>
        public static readonly float AtlasX0 = (float)(U_PER_X * FACE_X_MIN + U_AT_0);
        public static readonly float AtlasY0 = (float)(V_PER_Y * FACE_Y_MAX + V_AT_0);
        public static readonly float AtlasX1 = (float)(U_PER_X * (FACE_X_MIN + DESIGN_WIDTH / UNITS_PER_METRE) + U_AT_0);
        public static readonly float AtlasY1 = (float)(V_PER_Y * (FACE_Y_MAX - DESIGN_HEIGHT / UNITS_PER_METRE) + V_AT_0);

        public static double ToDesignX(double metresX)
        {
            return (metresX - FACE_X_MIN) * UNITS_PER_METRE;
        }

        public static double ToDesignY(double metresY)
        {
            return (FACE_Y_MAX - metresY) * UNITS_PER_METRE;
        }

        public static double ToMetresX(double designX)
        {
            return FACE_X_MIN + designX / UNITS_PER_METRE;
        }

        public static double ToMetresY(double designY)
        {
            return FACE_Y_MAX - designY / UNITS_PER_METRE;
        }

        public static bool IsFloorPlanSubtype(string subtype)
        {
            return !string.IsNullOrEmpty(subtype) &&
                   subtype.StartsWith(SUBTYPE_PREFIX, System.StringComparison.Ordinal);
        }
    }
}
