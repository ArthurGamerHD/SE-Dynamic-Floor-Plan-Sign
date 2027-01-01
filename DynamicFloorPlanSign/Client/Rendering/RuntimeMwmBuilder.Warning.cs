using System;
using System.Collections.Generic;
using System.IO;
using Adk.Utils;
using DynamicFloorPlanSign.Common.Warning;
using Sandbox.ModAPI;
using VRage.Utils;
using VRageMath;

namespace DynamicFloorPlanSign.Client.Rendering
{
    /// <summary>
    /// Sign models: the vanilla model (warning signs) or the bare floor plan template with the design's layers drawn
    /// over its face. Sprites, boxes and atlas text sample the mod's sign atlas (Textures/SignAtlas); sign-font text
    /// the vanilla WarningSignsEaster atlas (the native letters) or generated font pages. One mesh part per material
    /// (color source and alphamask), all cut to the model's plate.
    /// </summary>
    internal static partial class RuntimeMwmBuilder
    {
        const string WARNING_MATERIAL_PREFIX = "DynSign_";
        // Same technique as the floor plan template's sign material, which cuts its glyphs by the alphamask.
        const string WARNING_OVERLAY_TECHNIQUE = "ALPHA_MASKED";
        // The base that replaces the face: no alpha cut, so its edges never open onto what is behind in far mips.
        const string WARNING_OPAQUE_TECHNIQUE = "MESH";
        // Layers that overlap stand apart by at least this much (meters): positions are half floats, so the step is
        // also never below one half-float step at the face's depth.
        const float WARNING_LAYER_GAP = 0.0005f;
        // The use detector's box, metres along the face's normal: from a little behind the face to well in front of it,
        // past the sign's housing (the floor plan's stands 6 cm out), where the use ray meets the block.
        const float WARNING_DETECTOR_BEHIND = 0.02f;
        const float WARNING_DETECTOR_FRONT = 0.30f;
        // Past the face on every side: over the frame, which is part of the sign too.
        const float WARNING_DETECTOR_MARGIN = 0.10f;

        static readonly Dictionary<string, string> WarningModelCache = new Dictionary<string, string>(StringComparer.Ordinal);
        static readonly Dictionary<string, string> WarningDetectorCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, WarningFace> WarningFaces = new Dictionary<string, WarningFace>(StringComparer.OrdinalIgnoreCase);
        // Other mods' models copied to this mod's storage this session, by mod and file.
        static readonly Dictionary<string, string> ModModelCopies = new Dictionary<string, string>(StringComparer.Ordinal);
        static readonly Dictionary<string, byte[]> WarningGeometry = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Where a warning sign's face is in its model: position = Origin + AxisU * u + AxisV * v for the vanilla
        /// atlas's texture coordinates (u, v), and Toward, the unit normal pointing at the viewer.
        /// </summary>
        internal sealed class WarningFace
        {
            public string GeometryPath;
            public string MaterialName;
            /// <summary>The gloss of the face's own texture, which a design's paint takes over.</summary>
            public byte Gloss;
            public int SourceVertex;
            public Vector3 Origin, AxisU, AxisV, Toward;
            /// <summary>One layer step along <see cref="Toward"/>, in meters.</summary>
            public float LayerStep;
            /// <summary>
            /// The plate's front, as triangles (three corners each) in the vanilla atlas's texture coordinates: the only
            /// place on the model a design can show. Layers past it are cut off (<see cref="WarningPlate"/>).
            /// </summary>
            public Vector2[] PlateUvs;
            /// <summary>
            /// Everything a base colors: the plate's triangles, then the beveled rim's around it. The offsets of their
            /// first index in the sign part, and three corners per triangle: vertex, texture coordinates, position.
            /// </summary>
            public int[] SurfaceTriangleOffsets;
            public int[] SurfaceVertices;
            public Vector2[] SurfaceUvs;
            public Vector3[] SurfacePositions;
            /// <summary>
            /// More of the face a design may draw on besides the plate (three corners per triangle, as the face's own
            /// texture coordinates would place them): the floor plan frame's footprint, taken out of the model.
            /// </summary>
            public Vector2[] ExtraUvs;
            /// <summary>The model's further LODs that show the face, nearest first (<see cref="GetWarningLods"/>).</summary>
            public List<WarningLod> Lods;

            /// <summary>The face's texture coordinates of a point of its plane (the inverse of <see cref="At"/>).</summary>
            public Vector2 UvOf(Vector3 p)
            {
                Vector3 offset = p - Origin;
                float aa = Vector3.Dot(AxisU, AxisU), ab = Vector3.Dot(AxisU, AxisV), bb = Vector3.Dot(AxisV, AxisV);
                float ao = Vector3.Dot(AxisU, offset), bo = Vector3.Dot(AxisV, offset);
                float det = aa * bb - ab * ab;
                return Math.Abs(det) < 1e-18f ? Vector2.Zero
                    : new Vector2((ao * bb - bo * ab) / det, (bo * aa - ao * ab) / det);
            }

            WarningPlate _plate;

            public Vector3 At(float u, float v)
            {
                return Origin + AxisU * u + AxisV * v;
            }

            /// <summary>The plate in <paramref name="design"/>'s pixels (cached for the last design size and turn).</summary>
            public WarningPlate GetPlate(WarningSignInfo info, WarningDesignXml design)
            {
                if (_plate == null || _plate.DesignWidth != design.Width || _plate.DesignHeight != design.Height ||
                    _plate.Turn != design.Turn)
                    _plate = new WarningPlate(this, info, design);
                return _plate;
            }
        }

        internal sealed class WarningLod
        {
            public float Distance;
            public string RenderQuality;
            public WarningFace Face;
        }

        /// <summary>
        /// A warning sign's plate in design pixels: its triangles, to cut the model's quads exactly
        /// (<see cref="ClipWarningQuads"/>), and a coverage mask for the editor's previews, which test points.
        /// </summary>
        internal sealed class WarningPlate
        {
            // Mask cells per design unit, along each side, at most; a large design (the floor plan face's tenths of a
            // millimetre) gets at most MAX_MASK_SIDE cells along its longer side.
            const float MAX_MASK_SCALE = 2f;
            const int MAX_MASK_SIDE = 2048;
            readonly float MASK_SCALE;

            public readonly int DesignWidth, DesignHeight, Turn;
            /// <summary>Corners of the triangles a design may draw on (the plate's and any extra), three per triangle.</summary>
            public readonly Vector2[] Triangles;
            /// <summary>The plate's own extent (what a base must cover to replace the face).</summary>
            public BoundingBox2 PlateBounds;
            readonly BoundingBox2[] _bounds;
            readonly WarningFace _face;
            readonly WarningSignInfo _info;
            readonly WarningDesignXml _design;
            // Made on first use: only the editor's previews test points, and filling them takes longer than a model.
            bool[] _mask;
            // The plate and its rim, as seen from the front.
            bool[] _surfaceMask;
            readonly int _maskWidth, _maskHeight;

            public WarningPlate(WarningFace face, WarningSignInfo info, WarningDesignXml design)
            {
                int designWidth = design.Width, designHeight = design.Height;
                _face = face;
                _info = info;
                // The size and turn the masks are placed by: the design itself may change before they are made.
                _design = new WarningDesignXml { Width = design.Width, Height = design.Height, Turn = design.Turn };
                Turn = design.Turn;
                DesignWidth = designWidth;
                DesignHeight = designHeight;
                MASK_SCALE = Math.Min(MAX_MASK_SCALE, MAX_MASK_SIDE / (float)Math.Max(1, Math.Max(designWidth, designHeight)));
                float size = WarningSignCatalog.VanillaAtlasSize;
                Vector2[] plate = face.PlateUvs ?? new Vector2[0];
                Vector2[] extra = face.ExtraUvs ?? new Vector2[0];
                Triangles = new Vector2[plate.Length + extra.Length];
                PlateBounds = BoundingBox2.CreateInvalid();
                for (int i = 0; i < Triangles.Length; i++)
                {
                    Vector2 uv = i < plate.Length ? plate[i] : extra[i - plate.Length];
                    float x, y;
                    info.AtlasToDesign(uv.X * size, uv.Y * size, design, out x, out y);
                    Triangles[i] = new Vector2(x, y);
                    if (i < plate.Length)
                        PlateBounds.Include(Triangles[i]);
                }
                _bounds = new BoundingBox2[Triangles.Length / 3];
                for (int t = 0; t < _bounds.Length; t++)
                {
                    BoundingBox2 box = BoundingBox2.CreateInvalid();
                    box.Include(Triangles[t * 3]);
                    box.Include(Triangles[t * 3 + 1]);
                    box.Include(Triangles[t * 3 + 2]);
                    _bounds[t] = box;
                }

                _maskWidth = Math.Max(1, (int)Math.Ceiling(designWidth * MASK_SCALE));
                _maskHeight = Math.Max(1, (int)Math.Ceiling(designHeight * MASK_SCALE));
            }

            void MakeMasks()
            {
                float size = WarningSignCatalog.VanillaAtlasSize;
                var mask = new bool[_maskWidth * _maskHeight];
                for (int t = 0; t < _bounds.Length; t++)
                    Fill(mask, Triangles[t * 3], Triangles[t * 3 + 1], Triangles[t * 3 + 2]);
                var surfaceMask = (bool[])mask.Clone();
                Vector3[] surface = _face.SurfacePositions ?? new Vector3[0];
                var corners = new Vector2[3];
                for (int i = _face.PlateUvs == null ? 0 : _face.PlateUvs.Length; i + 2 < surface.Length; i += 3)
                {
                    for (int c = 0; c < 3; c++)
                    {
                        Vector2 uv = _face.UvOf(surface[i + c]);
                        _info.AtlasToDesign(uv.X * size, uv.Y * size, _design, out corners[c].X, out corners[c].Y);
                    }
                    Fill(surfaceMask, corners[0], corners[1], corners[2]);
                }
                // Once filled: the previews paint on other threads.
                _mask = mask;
                _surfaceMask = surfaceMask;
            }

            void Fill(bool[] mask, Vector2 a, Vector2 b, Vector2 c)
            {
                if (Math.Abs(Cross(b - a, c - a)) < 1e-6f)
                    return;
                BoundingBox2 box = BoundingBox2.CreateInvalid();
                box.Include(a);
                box.Include(b);
                box.Include(c);
                int x0 = Math.Max(0, (int)Math.Floor(box.Min.X * MASK_SCALE));
                int y0 = Math.Max(0, (int)Math.Floor(box.Min.Y * MASK_SCALE));
                int x1 = Math.Min(_maskWidth - 1, (int)Math.Ceiling(box.Max.X * MASK_SCALE));
                int y1 = Math.Min(_maskHeight - 1, (int)Math.Ceiling(box.Max.Y * MASK_SCALE));
                for (int y = y0; y <= y1; y++)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        var p = new Vector2((x + 0.5f) / MASK_SCALE, (y + 0.5f) / MASK_SCALE);
                        if (InTriangle(p, a, b, c))
                            mask[y * _maskWidth + x] = true;
                    }
                }
            }

            public int TriangleCount
            {
                get { return _bounds.Length; }
            }

            public BoundingBox2 TriangleBounds(int t)
            {
                return _bounds[t];
            }

            /// <summary>Whether a design pixel position is on the plate (to the mask's resolution).</summary>
            public bool Contains(double x, double y)
            {
                if (_mask == null)
                    MakeMasks();
                return Contains(_mask, x, y);
            }

            /// <summary>As <see cref="Contains(double, double)"/>, the plate's rim included: where a base shows.</summary>
            public bool SurfaceContains(double x, double y)
            {
                if (_surfaceMask == null)
                    MakeMasks();
                return Contains(_surfaceMask, x, y);
            }

            bool Contains(bool[] mask, double x, double y)
            {
                if (x < 0 || y < 0)
                    return false;
                int mx = (int)(x * MASK_SCALE), my = (int)(y * MASK_SCALE);
                return mx < _maskWidth && my < _maskHeight && mask[my * _maskWidth + mx];
            }

            /// <summary>Whether <paramref name="p"/> is in triangle <paramref name="t"/>, edges included.</summary>
            public bool InTriangle(Vector2 p, int t)
            {
                return InTriangle(p, Triangles[t * 3], Triangles[t * 3 + 1], Triangles[t * 3 + 2]);
            }

            static bool InTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
            {
                float d1 = Cross(b - a, p - a), d2 = Cross(c - b, p - b), d3 = Cross(a - c, p - c);
                bool negative = d1 < 0f || d2 < 0f || d3 < 0f, positive = d1 > 0f || d2 > 0f || d3 > 0f;
                return !(negative && positive);
            }
        }

        static float Cross(Vector2 a, Vector2 b)
        {
            return a.X * b.Y - a.Y * b.X;
        }

        /// <summary>Where a quad's color comes from.</summary>
        internal enum WarningColorSource
        {
            /// <summary>The sign atlas's own colors (color sprites).</summary>
            Atlas,
            /// <summary>The vanilla WarningSignsEaster atlas's colors (the native letters, as the classic labels).</summary>
            Vanilla,
            /// <summary><see cref="WarningQuad.Tint"/>, a solid color.</summary>
            Tint,
            /// <summary>The classic labels' ink for mod fonts (GlyphTextures.ColorMetal).</summary>
            Ink,
            /// <summary><see cref="WarningQuad.Page"/>'s own colors (another mod's color sprite, a recolored base).</summary>
            Page
        }

        /// <summary>Which alphamask cuts a quad.</summary>
        internal enum WarningMaskSource
        {
            /// <summary>The sign atlas's.</summary>
            Atlas,
            /// <summary>The vanilla WarningSignsEaster atlas's (the native letters).</summary>
            Vanilla,
            /// <summary>A sign font page's or a mod sprite's, generated (<see cref="WarningQuad.Page"/>).</summary>
            Page
        }

        /// <summary>
        /// A quad of a design: corners in design units (TL, TR, BL, BR), its texture rectangle, and the material it is
        /// drawn with (color source and alphamask).
        /// </summary>
        internal struct WarningQuad
        {
            public Vector2 TopLeft, TopRight, BottomLeft, BottomRight;
            public float U0, V0, U1, V1;
            public WarningColorSource Color;
            /// <summary>0xRRGGBB, for <see cref="WarningColorSource.Tint"/>.</summary>
            public int Tint;
            public WarningMaskSource Mask;
            public Common.SignPage Page;
            public int Level;
            /// <summary>The design layer the quad belongs to.</summary>
            public int LayerIndex;
            /// <summary>Drawn without the alpha cut: the base when it covers the whole plate (it replaces the face).</summary>
            public bool Opaque;
            /// <summary>A floor plan background's solid backing (its stripes lie one level above it).</summary>
            public bool Backing;
            /// <summary>Drawn one level above the rest of its layer (a floor plan background's stripes).</summary>
            public bool Lift;
            /// <summary>
            /// The base: its levels count from the face itself, without the face's layer offset (the floor plan text's
            /// depth), so it lies under the plate's border instead of floating in front of it.
            /// </summary>
            public bool OnPlate;
        }

        /// <summary>The key of a quad's material: quads that share it share a mesh part.</summary>
        static string MaterialKey(WarningColorSource color, int tint, WarningMaskSource mask, Common.SignPage page,
            bool opaque)
        {
            return MaterialKey(color, tint, mask, page) + (opaque ? "_O" : string.Empty);
        }

        static string MaterialKey(WarningColorSource color, int tint, WarningMaskSource mask, Common.SignPage page)
        {
            string c = color == WarningColorSource.Tint ? "T" + tint.ToString("X6") : color.ToString();
            string m = mask == WarningMaskSource.Page && page != null
                ? "P" + Fnv1A(page.Key).ToString("X8")
                : mask.ToString();
            return c + "_" + m;
        }

        /// <summary>
        /// Builds (or returns the cached) model for a warning sign: <paramref name="vanillaModel"/> (the block's current
        /// model) with <paramref name="design"/> on its face. Null on a dedicated server.
        /// </summary>
        public static string BuildWarningModel(string vanillaModel, WarningSignInfo info, WarningDesignXml design,
            Type storageType, Action onTexturesReady)
        {
            if (DynamicFloorPlanSignSession.Headless)
                return null;
            if (string.IsNullOrWhiteSpace(vanillaModel) || info == null || design == null)
                throw new ArgumentException("vanillaModel/info/design");

            // One model per distinct sign: everything the model is made from (the face's geometry, where the design
            // lies on it, the normalized design), hashed. Identical signs share the file, so the game loads it once;
            // floor plan signs of every subtype share the template's face.
            WarningFace face = GetWarningFace(vanillaModel, info);
            List<WarningLod> lods = GetWarningLods(face, vanillaModel, info);
            string cacheKey = SignModelKey(face, lods, info, design);
            string cached;
            if (WarningModelCache.TryGetValue(cacheKey, out cached))
                return cached;

            List<WarningQuad> quads = BuildWarningQuads(design, info);
            UseRecoloredTextures(quads);
            Dictionary<Common.SignPage, string> pages;
            if (!ResolvePages(quads, storageType, onTexturesReady, out pages))
                return null;
            WarningPlate plate = face.GetPlate(info, design);
            bool replaceFace = MarkOpaqueBase(quads, design, plate, face);
            WarningQuad baseQuad = default(WarningQuad);
            if (replaceFace)
            {
                // The base goes into the model: the face's own triangles draw it, at the face, so whatever the model
                // draws over its face (the corner screws' decals) still shows. Only the rest lies in front.
                int index = quads.FindIndex(q => q.Opaque);
                baseQuad = quads[index];
                quads.RemoveAt(index);
                // The face draws it now: the rest stacks again, from the face.
                AssignLevels(quads);
            }
            string name = "DynamicSign_" + cacheKey + "_" + SessionStamp;
            var lodsWriter = new ByteWriter();
            lodsWriter.Write("LODs");
            lodsWriter.Write(lods.Count);
            for (int i = 0; i < lods.Count; i++)
            {
                // The base replaces the face on every LOD or on none: their plates run a little past LOD0's.
                string lodFile = name + "_LOD" + (i + 1) + ".mwm";
                WriteSignModel(lodFile, BuildWarningFaceBytes(lods[i].Face, info, design, quads, baseQuad, pages,
                    replaceFace, BuildEmptyLodsChunk(), storageType), storageType);
                lodsWriter.Write(lods[i].Distance);
                lodsWriter.Write(GetLocalStorageAbsolutePath(lodFile));
                lodsWriter.Write(lods[i].RenderQuality);
            }

            string fileName = name + ".mwm";
            WriteSignModel(fileName, BuildWarningFaceBytes(face, info, design, quads, baseQuad, pages, replaceFace,
                lodsWriter.ToArray(), storageType), storageType);
            string path = GetLocalStorageAbsolutePath(fileName);
            WarningModelCache[cacheKey] = path;
            return path;
        }

        // Recolored sprites lie in the atlas for the previews; the model samples each from a texture of its own.
        static void UseRecoloredTextures(List<WarningQuad> quads)
        {
            for (int i = 0; i < quads.Count; i++)
            {
                WarningQuad quad = quads[i];
                var recolored = quad.Page as RecoloredSprite;
                if (recolored == null)
                    continue;
                float x = SignSpriteTexture.MARGIN - recolored.Sprite.X, y = SignSpriteTexture.MARGIN - recolored.Sprite.Y;
                quad.U0 = (quad.U0 * SignAtlasMap.Width + x) / recolored.Width;
                quad.U1 = (quad.U1 * SignAtlasMap.Width + x) / recolored.Width;
                quad.V0 = (quad.V0 * SignAtlasMap.Height + y) / recolored.Height;
                quad.V1 = (quad.V1 * SignAtlasMap.Height + y) / recolored.Height;
                quad.Color = WarningColorSource.Page;
                quad.Mask = WarningMaskSource.Page;
                quads[i] = quad;
            }
        }

        static byte[] BuildWarningFaceBytes(WarningFace face, WarningSignInfo info, WarningDesignXml design,
            List<WarningQuad> quads, WarningQuad baseQuad, Dictionary<Common.SignPage, string> pages, bool replaceFace,
            byte[] lodsChunk, Type storageType)
        {
            List<WarningTriangle> triangles = ClipWarningQuads(quads, face.GetPlate(info, design));
            if (replaceFace)
                triangles.AddRange(FaceBaseTriangles(face, info, design, baseQuad));
            return BuildWarningModelBytes(face, info, design, triangles, pages, replaceFace, lodsChunk, storageType);
        }

        static void WriteSignModel(string fileName, byte[] bytes, Type storageType)
        {
            using (BinaryWriter writer = MyAPIGateway.Utilities.WriteBinaryFileInLocalStorage(fileName, storageType))
            {
                writer.Write(bytes);
                writer.Flush();
            }
        }

        // Bump when the model's layout changes, so files of an older build are never taken for this one's.
        const int SIGN_MODEL_FORMAT = 14;

        /// <summary>
        /// The hash naming a sign's model: the model format, the geometry of the face and its LODs, the face's place in
        /// its atlas, the design's size, turn and depth, and the normalized design. 64 bits, so distinct signs do not meet.
        /// </summary>
        static string SignModelKey(WarningFace face, List<WarningLod> lods, WarningSignInfo info, WarningDesignXml design)
        {
            string settings = SIGN_MODEL_FORMAT + "|" + face.GeometryPath.ToUpperInvariant() + "|" + info.Atlas + "|" +
                              info.X0.ToString("R") + "," + info.Y0.ToString("R") + "," + info.X1.ToString("R") + "," +
                              info.Y1.ToString("R") + "|" + info.Turn + "|" + info.LayerOffset.ToString("R") + "|" + face.Gloss + "|" +
                              WarningDesignCodec.Serialize(design);
            foreach (WarningLod lod in lods)
                settings += "|" + lod.Distance.ToString("R") + "," + lod.RenderQuality + "," + lod.Face.GeometryPath.ToUpperInvariant();
            // A mod sprite's name alone does not tell what is drawn.
            foreach (WarningLayerXml layer in design.Layers)
            {
                var image = layer as WarningImageLayerXml;
                var mask = layer as WarningMaskLayerXml;
                SignSprite sprite;
                if (SignAtlasMap.TryGetSprite(image != null ? image.Sprite : mask != null ? mask.Sprite : null, out sprite) &&
                    sprite.Texture != null)
                {
                    settings += "|" + sprite.Texture.Key + "|" + sprite.Texture.Width + "," + sprite.Texture.Height + "|" +
                                sprite.X + "," + sprite.Y + "," + sprite.Width + "," + sprite.Height;
                }
            }
            return Fnv1A64(settings).ToString("X16");
        }

        static ulong Fnv1A64(string value)
        {
            const ulong offset = 14695981039346656037UL;
            const ulong prime = 1099511628211UL;
            ulong hash = offset;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                hash ^= (byte)(c & 0xff);
                hash *= prime;
                hash ^= (byte)(c >> 8);
                hash *= prime;
            }
            return hash;
        }

        /// <summary>The untouched vanilla warning sign, with the use detector and its outline section added.</summary>
        public static string BuildWarningDetectorModel(string vanillaModel, WarningSignInfo info, Type storageType)
        {
            if (DynamicFloorPlanSignSession.Headless)
                return null;
            string cached;
            if (WarningDetectorCache.TryGetValue(vanillaModel, out cached))
                return cached;

            WarningFace face = GetWarningFace(vanillaModel, info);
            MwmContainer model = ParseContainer(ReadSignModel(vanillaModel, info));
            if (model.Version < INDEXED_TAG_VERSION)
                throw new InvalidOperationException("Vanilla sign MWM is not an indexed-tag model: " + vanillaModel);

            // The outline section counts the block's own sign part (a floor plan face comes from the template, whose
            // part differs from the subtype's).
            MwmContainer geometry = ParseContainer(GetGeometryBytes(ResolveGeometryPath(vanillaModel, info)));
            List<MeshPart> ownParts = ParseMeshParts(Required(geometry, "MeshParts").Chunk, geometry.Version);
            string signMaterial = face.MaterialName;
            for (int i = 0; i < ownParts.Count; i++)
            {
                if (ownParts[i].HasMaterial && ContainsAscii(ownParts[i].MaterialDescriptor, info.AtlasTextureStem))
                {
                    signMaterial = ownParts[i].MaterialName;
                    break;
                }
            }
            int indexCount = GetMaterialIndexCount(Required(geometry, "MeshParts").Chunk, geometry.Version, signMaterial);
            EnsureHighlightSection(model, indexCount, signMaterial);
            EnsureDetectorDummy(model, WarningDetectorMatrix(face, info));
            byte[] generated = RebuildContainer(model);

            string fileName = "InteractiveWarningSign_" + Fnv1A(SIGN_MODEL_FORMAT + "|" + vanillaModel.ToUpperInvariant()).ToString("X8") + "_" + SessionStamp + ".mwm";
            using (BinaryWriter writer = MyAPIGateway.Utilities.WriteBinaryFileInLocalStorage(fileName, storageType))
            {
                writer.Write(generated);
                writer.Flush();
            }
            string path = GetLocalStorageAbsolutePath(fileName);
            WarningDetectorCache[vanillaModel] = path;
            return path;
        }

        internal static void ClearWarningCache()
        {
            WarningModelCache.Clear();
            WarningDetectorCache.Clear();
            WarningFaces.Clear();
            WarningGeometry.Clear();
            ModModelCopies.Clear();
        }

        // ---- The face ---------------------------------------------------------------------------------------------

        /// <summary>
        /// The face of a sign model (cached per model): found from its geometry, see <see cref="WarningFace"/>. Every
        /// floor plan sign shares the template's face, the template without its vanilla label and marker
        /// (<see cref="FloorPlanBareGeometry"/>).
        /// </summary>
        internal static WarningFace GetWarningFace(string vanillaModel, WarningSignInfo info)
        {
            string faceKey = info.IsFloorPlan ? FLOOR_PLAN_BARE : vanillaModel;
            WarningFace face;
            if (WarningFaces.TryGetValue(faceKey, out face))
                return face;

            string geometryPath = info.IsFloorPlan ? FLOOR_PLAN_BARE : ResolveGeometryPath(vanillaModel, info);
            face = FindFace(geometryPath, info, null);
            WarningFaces[faceKey] = face;
            return face;
        }

        /// <summary>
        /// The LODs of a sign's model the design can be drawn on (cached with the face). One without the face where LOD0
        /// has it is left out: the LOD before it then shows from there on, so the design never vanishes.
        /// </summary>
        static List<WarningLod> GetWarningLods(WarningFace face, string vanillaModel, WarningSignInfo info)
        {
            if (face.Lods != null)
                return face.Lods;
            face.Lods = new List<WarningLod>();
            MwmContainer model = ParseContainer(ReadSignModel(info.IsFloorPlan ? FloorPlanFace.TEMPLATE_MODEL : vanillaModel, info));
            TagEntry tag = model.Find("LODs");
            if (tag == null)
                return face.Lods;
            var r = new ByteReader(tag.Chunk);
            r.ReadString();
            int count = r.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                float distance = BitConverter.ToSingle(r.ReadBytes(4), 0);
                string path = r.ReadString(), quality = r.ReadString();
                try
                {
                    WarningFace lod = FindFace(info.IsFloorPlan ? FLOOR_PLAN_BARE + MwmPath(path) : LodGeometryPath(path),
                        info, face.Gloss);
                    if (!SamePlace(face, lod, info))
                        throw new InvalidOperationException("Its face is not where LOD0's is.");
                    face.Lods.Add(new WarningLod { Distance = distance, RenderQuality = quality, Face = lod });
                }
                catch (Exception e)
                {
                    LogHelper.Log(MyLogSeverity.Warning, "sign LOD left out: " + path + ": " + e.Message);
                }
            }
            return face.Lods;
        }

        static string MwmPath(string path)
        {
            return path.EndsWith(".mwm", StringComparison.OrdinalIgnoreCase) ? path : path + ".mwm";
        }

        static string LodGeometryPath(string path)
        {
            path = MwmPath(path);
            MwmContainer model = ParseContainer(GetGeometryBytes(path));
            return model.Find("MeshParts") != null ? path : GeometryAssetPath(model);
        }

        // Vanilla LOD faces differ from LOD0's by up to 4% of their diagonal (the floor plan's LOD3 stands forward).
        static bool SamePlace(WarningFace face, WarningFace lod, WarningSignInfo info)
        {
            float size = WarningSignCatalog.VanillaAtlasSize;
            float u0 = info.X0 / size, v0 = info.Y0 / size, u1 = info.X1 / size, v1 = info.Y1 / size;
            float slack = 0.1f * Vector3.Distance(face.At(u0, v0), face.At(u1, v1));
            return Vector3.Dot(face.Toward, lod.Toward) > 0.9f &&
                   Vector3.Distance(face.At(u0, v0), lod.At(u0, v0)) <= slack &&
                   Vector3.Distance(face.At(u1, v0), lod.At(u1, v0)) <= slack &&
                   Vector3.Distance(face.At(u0, v1), lod.At(u0, v1)) <= slack &&
                   Vector3.Distance(face.At(u1, v1), lod.At(u1, v1)) <= slack;
        }

        // A null gloss is read from the face's texture.
        static WarningFace FindFace(string geometryPath, WarningSignInfo info, byte? gloss)
        {
            MwmContainer geometry = ParseContainer(GetGeometryBytes(geometryPath));
            if (geometry.Version < INDEXED_TAG_VERSION)
                throw new InvalidOperationException("Sign geometry is not an indexed-tag model: " + geometryPath);
            int vertexCount;
            ulong[] vertices = ReadUInt64Stream(Required(geometry, "Vertices").Chunk, "Vertices", out vertexCount);
            int uvCount;
            uint[] uvs = ReadUInt32Stream(Required(geometry, "TexCoords0").Chunk, "TexCoords0", out uvCount);
            List<MeshPart> parts = ParseMeshParts(Required(geometry, "MeshParts").Chunk, geometry.Version);

            MeshPart signPart = null;
            for (int i = 0; i < parts.Count && signPart == null; i++)
            {
                if (parts[i].HasMaterial && ContainsAscii(parts[i].MaterialDescriptor, info.AtlasTextureStem))
                    signPart = parts[i];
            }
            if (signPart == null)
                throw new InvalidOperationException("No part samples " + info.AtlasTextureStem + " in " + geometryPath);

            // The face: the largest set of triangles sharing one plane and facing one way. The plate's edges and back
            // map into the same texture island, so the island alone does not tell the face.
            int[] indices = signPart.Indices;
            Dictionary<long, List<int>> planes;
            long best = LargestPlane(indices, vertices, out planes);
            if (planes.Count == 0)
                throw new InvalidOperationException("The sign part of " + geometryPath + " has no face.");

            // The affine map from texture coordinates to positions, from the face's largest triangle.
            int bestTriangle = -1;
            float bestTriangleArea = -1f;
            foreach (int t in planes[best])
            {
                Vector3 a = Unpack(vertices[indices[t]]), b = Unpack(vertices[indices[t + 1]]), c = Unpack(vertices[indices[t + 2]]);
                float area = Vector3.Cross(b - a, c - a).Length();
                if (area > bestTriangleArea)
                {
                    bestTriangleArea = area;
                    bestTriangle = t;
                }
            }
            int i0 = indices[bestTriangle], i1 = indices[bestTriangle + 1], i2 = indices[bestTriangle + 2];
            Vector3 p0 = Unpack(vertices[i0]), p1 = Unpack(vertices[i1]), p2 = Unpack(vertices[i2]);
            float u0, v0, u1, v1, u2, v2;
            UnpackHalf2(uvs[i0], out u0, out v0);
            UnpackHalf2(uvs[i1], out u1, out v1);
            UnpackHalf2(uvs[i2], out u2, out v2);
            float du1 = u1 - u0, dv1 = v1 - v0, du2 = u2 - u0, dv2 = v2 - v0;
            float det = du1 * dv2 - du2 * dv1;
            if (Math.Abs(det) < 1e-12f)
                throw new InvalidOperationException("The face of " + geometryPath + " has degenerate texture coordinates.");
            Vector3 e1 = p1 - p0, e2 = p2 - p0;
            Vector3 axisU = (e1 * dv2 - e2 * dv1) / det;
            Vector3 axisV = (e2 * du1 - e1 * du2) / det;
            Vector3 origin = p0 - axisU * u0 - axisV * v0;

            // Toward the viewer: the side the texture reads unmirrored from (u to the right, v down), which every
            // vanilla sign face is. (Away from the rest of the part fails on the floor plan template, whose frame
            // stands in front of its plate.)
            Vector3 normal = Vector3.Normalize(Vector3.Cross(axisV, axisU));

            List<int> faceTriangles = planes[best];
            // The same plane a millimeter off: corners stored at different scales round to different depths.
            foreach (long neighbor in new[] { best - 1, best + 1 })
            {
                List<int> list;
                if (planes.TryGetValue(neighbor, out list))
                    faceTriangles.AddRange(list);
            }
            var plateUvs = new Vector2[faceTriangles.Count * 3];
            var plateVertices = new int[faceTriangles.Count * 3];
            for (int k = 0; k < faceTriangles.Count; k++)
            {
                for (int corner = 0; corner < 3; corner++)
                {
                    int vertex = indices[faceTriangles[k] + corner];
                    float u, v;
                    UnpackHalf2(uvs[vertex], out u, out v);
                    plateUvs[k * 3 + corner] = new Vector2(u, v);
                    plateVertices[k * 3 + corner] = vertex;
                }
            }

            var plateTriangles = new HashSet<int>(faceTriangles);
            var surfaceTriangles = new List<int>(faceTriangles);
            if (!info.IsFloorPlan)
            {
                for (int t = 0; t + 2 < indices.Length; t += 3)
                {
                    Vector3 a = Unpack(vertices[indices[t]]), b = Unpack(vertices[indices[t + 1]]), c = Unpack(vertices[indices[t + 2]]);
                    // Front faces wind clockwise.
                    Vector3 outward = Vector3.Cross(c - a, b - a);
                    // The bevel and its outer edge, but nothing facing back.
                    if (!plateTriangles.Contains(t) && Vector3.Dot(outward, normal) >= -0.05f * outward.Length())
                        surfaceTriangles.Add(t);
                }
            }
            var surfaceVertices = new int[surfaceTriangles.Count * 3];
            var surfaceUvs = new Vector2[surfaceVertices.Length];
            var surfacePositions = new Vector3[surfaceVertices.Length];
            for (int i = 0; i < surfaceVertices.Length; i++)
            {
                int vertex = indices[surfaceTriangles[i / 3] + i % 3];
                float u, v;
                UnpackHalf2(uvs[vertex], out u, out v);
                surfaceVertices[i] = vertex;
                surfaceUvs[i] = new Vector2(u, v);
                surfacePositions[i] = Unpack(vertices[vertex]);
            }

            var face = new WarningFace
            {
                GeometryPath = geometryPath,
                MaterialName = signPart.MaterialName,
                Gloss = gloss ?? GlyphTextures.DetectGloss(DescriptorTexture(signPart.MaterialDescriptor, "NormalGlossTexture"), info,
                    plateUvs),
                SourceVertex = i0,
                Origin = origin,
                AxisU = axisU,
                AxisV = axisV,
                Toward = normal,
                LayerStep = Math.Max(WARNING_LAYER_GAP, LayerRounding(vertices, plateVertices, i0, normal)),
                PlateUvs = plateUvs,
                SurfaceTriangleOffsets = surfaceTriangles.ToArray(),
                SurfaceVertices = surfaceVertices,
                SurfaceUvs = surfaceUvs,
                SurfacePositions = surfacePositions
            };
            if (info.IsFloorPlan)
                face.ExtraUvs = FloorPlanFrameUvs(face);
            return face;
        }

        // The triangles (their first index's offset) by plane and side, and the key of the plane with the largest area.
        static long LargestPlane(int[] indices, ulong[] vertices, out Dictionary<long, List<int>> planes)
        {
            planes = new Dictionary<long, List<int>>();
            var areas = new Dictionary<long, float>();
            for (int t = 0; t + 2 < indices.Length; t += 3)
            {
                Vector3 a = Unpack(vertices[indices[t]]), b = Unpack(vertices[indices[t + 1]]), c = Unpack(vertices[indices[t + 2]]);
                Vector3 n = Vector3.Cross(b - a, c - a);
                float area = n.Length() * 0.5f;
                if (area < 1e-8f)
                    continue;
                n /= area * 2f;
                long key = PlaneKey(n, Vector3.Dot(n, a));
                List<int> list;
                if (!planes.TryGetValue(key, out list))
                {
                    list = new List<int>();
                    planes[key] = list;
                    areas[key] = 0f;
                }
                list.Add(t);
                areas[key] += area;
            }
            long best = 0;
            float bestArea = -1f;
            foreach (KeyValuePair<long, float> pair in areas)
            {
                if (pair.Value > bestArea)
                {
                    bestArea = pair.Value;
                    best = pair.Key;
                }
            }
            return best;
        }

        static long PlaneKey(Vector3 n, float d)
        {
            // Normals to 0.05, distances to a millimeter.
            long x = (long)Math.Round(n.X * 20f) + 32, y = (long)Math.Round(n.Y * 20f) + 32, z = (long)Math.Round(n.Z * 20f) + 32;
            long dist = (long)Math.Round(d * 1000f) + 100000;
            return (((x * 64 + y) * 64 + z) << 20) ^ dist;
        }

        // The least step off the face that survives the rounding of positions. Corners stored at different scales round
        // their depth differently, by up to half a step each: one more step then.
        static float LayerRounding(ulong[] vertices, int[] plateVertices, int source, Vector3 normal)
        {
            float step = DepthStep(vertices[source], normal);
            bool mixed = false;
            foreach (int vertex in plateVertices)
            {
                mixed |= PositionScale(vertices[vertex]) != PositionScale(vertices[source]);
                step = Math.Max(step, DepthStep(vertices[vertex], normal));
            }
            return mixed ? step * 2f : step;
        }

        static float DepthStep(ulong packed, Vector3 normal)
        {
            float scale = PositionScale(packed);
            Vector3 p = Unpack(packed) / scale;
            return scale * Math.Max(Math.Abs(normal.X) * HalfStep(p.X),
                Math.Max(Math.Abs(normal.Y) * HalfStep(p.Y), Math.Abs(normal.Z) * HalfStep(p.Z)));
        }

        // The gap between neighboring half floats around a value: moving less than it may round to nothing.
        static float HalfStep(float value)
        {
            float m = Math.Abs(value);
            if (m < 6.1e-5f)
                return 6e-8f;
            int exponent = (int)Math.Floor(Math.Log(m, 2));
            return (float)Math.Pow(2, exponent - 10);
        }

        static string ResolveGeometryPath(string vanillaModel, WarningSignInfo info)
        {
            byte[] bytes = ReadSignModel(vanillaModel, info);
            MwmContainer model = ParseContainer(bytes);
            if (model.Find("MeshParts") != null)
            {
                WarningGeometry[vanillaModel] = bytes;
                return vanillaModel;
            }
            return GeometryAssetPath(model);
        }

        static string GeometryAssetPath(MwmContainer model)
        {
            TagEntry asset = Required(model, "GeometryDataAsset");
            ByteReader reader = new ByteReader(asset.Chunk);
            if (!string.Equals(reader.ReadString(), "GeometryDataAsset", StringComparison.Ordinal))
                throw new InvalidOperationException("Unexpected GeometryDataAsset payload.");
            return MwmPath(reader.ReadString());
        }

        /// <summary>
        /// A sign block's model. Another mod's comes with its texture paths made absolute and the models it names (LODs,
        /// geometry) replaced by copies treated alike: the generated model lies in this mod's storage, where the game
        /// would not find them.
        /// </summary>
        static byte[] ReadSignModel(string path, WarningSignInfo info)
        {
            string file = path.Replace('\\', '/');
            if (!info.IsThirdParty || !MyAPIGateway.Utilities.FileExistsInModLocation(file, info.Mod))
                return ReadGameFile(path);
            byte[] bytes;
            using (BinaryReader reader = MyAPIGateway.Utilities.ReadBinaryFileInModLocation(file, info.Mod))
                bytes = ReadAllBytes(reader);
            MwmContainer model = ParseContainer(bytes);
            TagEntry asset = model.Find("GeometryDataAsset");
            if (asset != null)
            {
                var r = new ByteReader(asset.Chunk);
                var w = new ByteWriter(asset.Chunk.Length + 256);
                w.Write(r.ReadString());
                w.Write(ModModelPath(r.ReadString(), info));
                asset.Chunk = w.ToArray();
            }
            TagEntry lods = model.Find("LODs");
            if (lods != null)
            {
                var r = new ByteReader(lods.Chunk);
                var w = new ByteWriter(lods.Chunk.Length + 1024);
                w.Write(r.ReadString());
                int count = r.ReadInt32();
                w.Write(count);
                for (int i = 0; i < count; i++)
                {
                    // The distance, a float, as its bits.
                    w.Write(r.ReadInt32());
                    w.Write(ModModelPath(r.ReadString(), info));
                    w.Write(r.ReadString());
                }
                lods.Chunk = w.ToArray();
            }
            TagEntry meshParts = model.Find("MeshParts");
            if (meshParts != null)
            {
                List<MeshPart> parts = ParseMeshParts(meshParts.Chunk, model.Version);
                foreach (MeshPart part in parts)
                {
                    if (part.HasMaterial)
                        part.MaterialDescriptor = CloneMaterialDescriptor(part.MaterialDescriptor, model.Version,
                            part.MaterialName, ModTextures(part.MaterialDescriptor, info));
                }
                meshParts.Chunk = WriteMeshParts(parts, meshParts.Chunk.Length + 1024);
            }
            return RebuildContainer(model);
        }

        static string DescriptorTexture(byte[] descriptor, string name)
        {
            var r = new ByteReader(descriptor);
            r.ReadString();
            int count = r.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                string key = r.ReadString(), value = r.ReadString();
                if (string.Equals(key, name, StringComparison.Ordinal))
                    return value;
            }
            return null;
        }

        static Dictionary<string, string> ModTextures(byte[] descriptor, WarningSignInfo info)
        {
            var textures = new Dictionary<string, string>(StringComparer.Ordinal);
            var r = new ByteReader(descriptor);
            r.ReadString();
            int count = r.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                string key = r.ReadString();
                textures[key] = ModTexturePath(r.ReadString(), info);
            }
            return textures;
        }

        // A texture as a mod's model names it: the mod's own file, absolute, or the game's, as it is.
        static string ModTexturePath(string path, WarningSignInfo info)
        {
            string file = path.Replace('\\', '/');
            return file.Length > 0 && MyAPIGateway.Utilities.FileExistsInModLocation(file, info.Mod)
                ? Path.Combine(info.Mod.GetPath(), file)
                : path;
        }

        // The mod's file itself would not do, even by its absolute path: the game finds a model's textures from the
        // model's own path only when that path is rooted, and the Windows paths mods are given on Linux are not.
        static string ModModelPath(string path, WarningSignInfo info)
        {
            string file = path.Replace('\\', '/');
            if (!file.EndsWith(".mwm", StringComparison.OrdinalIgnoreCase))
                file += ".mwm";
            if (!MyAPIGateway.Utilities.FileExistsInModLocation(file, info.Mod))
                return path;
            string key = SIGN_MODEL_FORMAT + "|" + info.Mod.Name + "|" + file.ToUpperInvariant();
            string copy;
            if (ModModelCopies.TryGetValue(key, out copy))
                return copy;
            string fileName = "ModSignPart_" + Fnv1A64(key).ToString("X16") + "_" + SessionStamp + ".mwm";
            copy = GetLocalStorageAbsolutePath(fileName);
            ModModelCopies[key] = copy;
            byte[] bytes = ReadSignModel(file, info);
            using (BinaryWriter writer = MyAPIGateway.Utilities.WriteBinaryFileInLocalStorage(fileName,
                       typeof(DynamicFloorPlanSignSession)))
            {
                writer.Write(bytes);
                writer.Flush();
            }
            WarningGeometry[copy] = bytes;
            return copy;
        }

        static byte[] GetGeometryBytes(string path)
        {
            byte[] bytes;
            if (!WarningGeometry.TryGetValue(path, out bytes))
            {
                bytes = path.StartsWith(FLOOR_PLAN_BARE, StringComparison.Ordinal)
                    ? FloorPlanBareGeometry(path.Length > FLOOR_PLAN_BARE.Length
                        ? path.Substring(FLOOR_PLAN_BARE.Length)
                        : FloorPlanFace.TEMPLATE_PATH)
                    : ReadGameFile(path);
                WarningGeometry[path] = bytes;
            }
            return bytes;
        }

        /// <summary>The geometry a face's designs are built on, as an MWM (also the editor's bare sign).</summary>
        internal static byte[] GetFaceGeometryBytes(WarningFace face)
        {
            return GetGeometryBytes(face.GeometryPath);
        }

        // ---- The floor plan template --------------------------------------------------------------------------------

        // The key of the bare template's geometry (and face): not a file. A LOD's is followed by its model's path.
        const string FLOOR_PLAN_BARE = "FloorPlanFace|bare|";

        // The template's black bracket frame: drawn by the design (FloorPlanFace.FRAME_SPRITE) over its background.
        const int FRAME_START = 2497, FRAME_END = 2516;

        /// <summary>
        /// The floor plan template with its vanilla label letters, marker and frame taken out of the sign part: the
        /// plate every floor plan design is drawn on (the design draws the frame again, over its background).
        /// </summary>
        static byte[] FloorPlanBareGeometry(string path)
        {
            MwmContainer model = ParseContainer(ReadGameFile(path));
            int vertexCount;
            ulong[] vertices = ReadUInt64Stream(Required(model, "Vertices").Chunk, "Vertices", out vertexCount);
            TagEntry meshParts = Required(model, "MeshParts");
            List<MeshPart> parts = ParseMeshParts(meshParts.Chunk, model.Version);
            int triangles = 0;
            var movedTriangles = new List<int>();
            bool found = false;
            for (int i = 0; i < parts.Count; i++)
            {
                MeshPart part = parts[i];
                int partStart = movedTriangles.Count;
                for (int t = 0; t < part.Indices.Length / 3; t++)
                    movedTriangles.Add(triangles + t);
                if (string.Equals(part.MaterialName, FloorPlanFace.ATLAS, StringComparison.OrdinalIgnoreCase))
                {
                    // The letters, marker and frame lie on planes of their own, 1 to 3 mm in front of the plate.
                    Dictionary<long, List<int>> planes;
                    long plate = LargestPlane(part.Indices, vertices, out planes);
                    if (planes.Count == 0)
                        throw new InvalidOperationException(path + " has no plate.");
                    var kept = new List<int>();
                    // What is taken out has no triangle of its own any more: it stands for one of the plate.
                    for (int t = 0; t < part.Indices.Length / 3; t++)
                        movedTriangles[partStart + t] = triangles;
                    foreach (int t in planes[plate])
                    {
                        movedTriangles[partStart + t / 3] = triangles + kept.Count / 3;
                        kept.Add(part.Indices[t]);
                        kept.Add(part.Indices[t + 1]);
                        kept.Add(part.Indices[t + 2]);
                    }
                    part.Indices = kept.ToArray();
                    found = true;
                }
                triangles += part.Indices.Length / 3;
            }
            if (!found)
                throw new InvalidOperationException("The floor plan template has no " + FloorPlanFace.ATLAS + " part.");
            meshParts.Chunk = WriteMeshParts(parts, meshParts.Chunk.Length);
            RemapModelBvh(model, movedTriangles.ToArray());
            TagEntry modelInfo = model.Find("ModelInfo");
            if (modelInfo != null)
                modelInfo.Chunk = PatchModelInfo(modelInfo.Chunk, triangles, vertexCount);
            return RebuildContainer(model);
        }

        // The template frame's triangles, placed by the face's texture coordinates (its own map elsewhere in the atlas).
        static Vector2[] FloorPlanFrameUvs(WarningFace face)
        {
            MwmContainer model = ParseContainer(ReadGameFile(FloorPlanFace.TEMPLATE_PATH));
            int count;
            ulong[] vertices = ReadUInt64Stream(Required(model, "Vertices").Chunk, "Vertices", out count);
            var result = new List<Vector2>();
            foreach (MeshPart part in ParseMeshParts(Required(model, "MeshParts").Chunk, model.Version))
            {
                if (!string.Equals(part.MaterialName, FloorPlanFace.ATLAS, StringComparison.OrdinalIgnoreCase))
                    continue;
                for (int t = 0; t + 2 < part.Indices.Length; t += 3)
                {
                    int a = part.Indices[t], b = part.Indices[t + 1], c = part.Indices[t + 2];
                    if (a < FRAME_START || a > FRAME_END || b < FRAME_START || b > FRAME_END || c < FRAME_START || c > FRAME_END)
                        continue;
                    result.Add(face.UvOf(Unpack(vertices[a])));
                    result.Add(face.UvOf(Unpack(vertices[b])));
                    result.Add(face.UvOf(Unpack(vertices[c])));
                }
            }
            return result.ToArray();
        }

        static byte[] WriteMeshParts(List<MeshPart> parts, int capacity)
        {
            ByteWriter w = new ByteWriter(capacity + 256);
            w.Write("MeshParts");
            w.Write(parts.Count);
            for (int i = 0; i < parts.Count; i++)
            {
                MeshPart p = parts[i];
                w.Write(p.Header);
                if (p.HasOldHeader)
                    w.Write(p.OldHeader);
                w.Write(p.Indices.Length);
                for (int j = 0; j < p.Indices.Length; j++)
                    w.Write(p.Indices[j]);
                w.Write(p.HasMaterial);
                if (p.HasMaterial)
                    w.Write(p.MaterialDescriptor);
            }
            return w.ToArray();
        }

        static byte[] ReadGameFile(string path)
        {
            using (BinaryReader reader = MyAPIGateway.Utilities.ReadBinaryFileInGameContent(path))
            {
                if (reader == null)
                    throw new FileNotFoundException("Could not open model: " + path);
                return ReadAllBytes(reader);
            }
        }

        /// <summary>The use detector: a box over the face, from just behind it to well in front of it.</summary>
        static float[] WarningDetectorMatrix(WarningFace face, WarningSignInfo info)
        {
            float size = WarningSignCatalog.VanillaAtlasSize;
            Vector3 a = face.At(info.X0 / size, info.Y0 / size);
            Vector3 b = face.At(info.X1 / size, info.Y0 / size);
            Vector3 c = face.At(info.X0 / size, info.Y1 / size);
            // Up, not down as the texture runs: the game takes the box's rotation from this matrix, and a mirrored one
            // gives it a box turned some other way.
            Vector3 right = b - a, up = a - c;
            Vector3 depth = face.Toward * (WARNING_DETECTOR_BEHIND + WARNING_DETECTOR_FRONT);
            Vector3 center = a + right * 0.5f - up * 0.5f +
                             face.Toward * ((WARNING_DETECTOR_FRONT - WARNING_DETECTOR_BEHIND) * 0.5f);
            right += Vector3.Normalize(right) * (2f * WARNING_DETECTOR_MARGIN);
            up += Vector3.Normalize(up) * (2f * WARNING_DETECTOR_MARGIN);
            return new[]
            {
                right.X, right.Y, right.Z, 0f,
                up.X, up.Y, up.Z, 0f,
                depth.X, depth.Y, depth.Z, 0f,
                center.X, center.Y, center.Z, 1f
            };
        }

        // ---- The design's quads -----------------------------------------------------------------------------------

        /// <summary>
        /// The design as quads in design pixels, in drawing order, each with the depth level it needs: one above the
        /// highest earlier layer it overlaps, so layers that never cover each other stay on the same level.
        /// </summary>
        internal static List<WarningQuad> BuildWarningQuads(WarningDesignXml design, WarningSignInfo info)
        {
            var quads = new List<WarningQuad>();
            float atlasW = SignAtlasMap.Width, atlasH = SignAtlasMap.Height;
            for (int l = 0; l < design.Layers.Count; l++)
            {
                WarningLayerXml layer = design.Layers[l];
                int start = quads.Count;
                AddLayerQuads(layer, quads, atlasW, atlasH);
                if (quads.Count == start)
                    continue;
                for (int q = start; q < quads.Count; q++)
                {
                    WarningQuad tagged = quads[q];
                    tagged.LayerIndex = l;
                    quads[q] = tagged;
                }
                bool onPlate = (l == 0 && IsBaseLayer(layer)) || IsPlateDecoration(layer);
                for (int q = start; q < quads.Count; q++)
                {
                    WarningQuad quad = quads[q];
                    quad.OnPlate = onPlate;
                    quads[q] = quad;
                }
            }
            AssignLevels(quads);
            return quads;
        }

        /// <summary>The design's quads for the editor's previews: a base that replaces the face is marked opaque.</summary>
        internal static List<WarningQuad> BuildPreviewQuads(WarningDesignXml design, WarningSignInfo info, WarningFace face)
        {
            List<WarningQuad> quads = BuildWarningQuads(design, info);
            if (face != null)
                MarkOpaqueBase(quads, design, face.GetPlate(info, design), face);
            return quads;
        }

        /// <summary>
        /// The depth step of every quad, by collision: in drawing order, a quad lies one step in front of the highest
        /// earlier quad it overlaps that has another color, and on the first step (just in front of the face) when
        /// there is none. Overlaps of the same color share a plane (they draw the same either way), so text lies a
        /// single step over its background, and a layer clear of another never stacks over it. Overlaps are tested
        /// on axis-aligned boxes: a glyph's or solid quad's own box, a sprite's drawn cells (SignSprite.Cover).
        /// </summary>
        static void AssignLevels(List<WarningQuad> quads)
        {
            var boxes = new List<BoundingBox2>[quads.Count];
            var bounds = new BoundingBox2[quads.Count];
            for (int i = 0; i < quads.Count; i++)
            {
                boxes[i] = CollisionBoxes(quads[i]);
                bounds[i] = BoundingBox2.CreateInvalid();
                foreach (BoundingBox2 box in boxes[i])
                {
                    bounds[i].Include(box.Min);
                    bounds[i].Include(box.Max);
                }
                int level = 1;
                for (int j = 0; j < i; j++)
                {
                    if (quads[j].Level < level || SameColor(quads[i], quads[j]) || !Overlaps(bounds[i], bounds[j]) ||
                        !Overlaps(boxes[i], boxes[j]))
                        continue;
                    level = quads[j].Level + 1;
                }
                WarningQuad quad = quads[i];
                quad.Level = level;
                quads[i] = quad;
            }
        }

        // Same color: solid tints of one color, or the same font ink.
        static bool SameColor(WarningQuad a, WarningQuad b)
        {
            if (a.Color != b.Color)
                return false;
            switch (a.Color)
            {
                case WarningColorSource.Tint:
                    return a.Tint == b.Tint;
                case WarningColorSource.Vanilla:
                case WarningColorSource.Ink:
                    return true;
                default:
                    // A color sprite's texels are its own.
                    return false;
            }
        }

        // Overlapping areas; boxes that only touch do not overlap.
        static bool Overlaps(BoundingBox2 a, BoundingBox2 b)
        {
            const float EPSILON = 1e-3f;
            return a.Min.X < b.Max.X - EPSILON && b.Min.X < a.Max.X - EPSILON &&
                   a.Min.Y < b.Max.Y - EPSILON && b.Min.Y < a.Max.Y - EPSILON;
        }

        static bool Overlaps(List<BoundingBox2> a, List<BoundingBox2> b)
        {
            foreach (BoundingBox2 x in a)
                foreach (BoundingBox2 y in b)
                    if (Overlaps(x, y))
                        return true;
            return false;
        }

        /// <summary>
        /// Where a quad draws, as design-unit boxes: the box of each drawn cell of the atlas sprite it samples (its
        /// texture rectangle cut to the quad), or the quad's own box.
        /// </summary>
        static List<BoundingBox2> CollisionBoxes(WarningQuad quad)
        {
            var result = new List<BoundingBox2>();
            float aw = SignAtlasMap.Width, ah = SignAtlasMap.Height;
            float u0 = quad.U0 * aw, u1 = quad.U1 * aw, v0 = quad.V0 * ah, v1 = quad.V1 * ah;
            SignSprite sprite = null;
            bool atlas = quad.Mask == WarningMaskSource.Atlas || quad.Color == WarningColorSource.Atlas;
            if (atlas && Math.Abs(u1 - u0) > 0.5f && Math.Abs(v1 - v0) > 0.5f)
                sprite = SignAtlasMap.SpriteAt((u0 + u1) * 0.5f, (v0 + v1) * 0.5f);
            if (sprite == null || sprite.Cover == null)
            {
                result.Add(QuadBox(quad, 0f, 0f, 1f, 1f));
                return result;
            }
            float uMin = Math.Min(u0, u1), uMax = Math.Max(u0, u1), vMin = Math.Min(v0, v1), vMax = Math.Max(v0, v1);
            const int N = SignSprite.COVER_CELLS;
            for (int r = 0; r < N; r++)
            {
                for (int c = 0; c < N; c++)
                {
                    if (!sprite.IsCellDrawn(c, r))
                        continue;
                    float cx0 = Math.Max(uMin, sprite.X + sprite.Width * c / (float)N);
                    float cx1 = Math.Min(uMax, sprite.X + sprite.Width * (c + 1) / (float)N);
                    float cy0 = Math.Max(vMin, sprite.Y + sprite.Height * r / (float)N);
                    float cy1 = Math.Min(vMax, sprite.Y + sprite.Height * (r + 1) / (float)N);
                    if (cx1 <= cx0 || cy1 <= cy0)
                        continue;
                    // The cell in the quad's own coordinates (0-1 from its top-left corner; a flipped quad runs
                    // its u backwards).
                    result.Add(QuadBox(quad, (cx0 - u0) / (u1 - u0), (cy0 - v0) / (v1 - v0),
                        (cx1 - u0) / (u1 - u0), (cy1 - v0) / (v1 - v0)));
                }
            }
            return result;
        }

        // The design box of the part (s0..s1, t0..t1) of a quad.
        static BoundingBox2 QuadBox(WarningQuad quad, float s0, float t0, float s1, float t1)
        {
            BoundingBox2 box = BoundingBox2.CreateInvalid();
            box.Include(QuadPoint(quad, s0, t0));
            box.Include(QuadPoint(quad, s1, t0));
            box.Include(QuadPoint(quad, s0, t1));
            box.Include(QuadPoint(quad, s1, t1));
            return box;
        }

        static Vector2 QuadPoint(WarningQuad quad, float s, float t)
        {
            return Vector2.Lerp(Vector2.Lerp(quad.TopLeft, quad.TopRight, s),
                Vector2.Lerp(quad.BottomLeft, quad.BottomRight, s), t);
        }

        // The floor plan frame: part of the plate, under the design proper.
        static bool IsPlateDecoration(WarningLayerXml layer)
        {
            var mask = layer as WarningMaskLayerXml;
            return mask != null && mask.Sprite == FloorPlanFace.FRAME_SPRITE;
        }

        /// <summary>The material part of a quad.</summary>
        struct QuadMaterial
        {
            public WarningColorSource Color;
            public int Tint;
            public WarningMaskSource Mask;
            public Common.SignPage Page;

            public static readonly QuadMaterial AtlasColors = new QuadMaterial
            {
                Color = WarningColorSource.Atlas, Mask = WarningMaskSource.Atlas
            };

            public static QuadMaterial Tinted(int rgb, WarningMaskSource mask = WarningMaskSource.Atlas,
                Common.SignPage page = null)
            {
                return new QuadMaterial { Color = WarningColorSource.Tint, Tint = rgb & 0xFFFFFF, Mask = mask, Page = page };
            }
        }

        static bool IsBaseLayer(WarningLayerXml layer)
        {
            var image = layer as WarningImageLayerXml;
            var mask = layer as WarningMaskLayerXml;
            string sprite = image != null ? image.Sprite : mask != null ? mask.Sprite : null;
            return sprite != null && sprite.StartsWith("Bases/", StringComparison.Ordinal);
        }

        static void AddLayerQuads(WarningLayerXml layer, List<WarningQuad> quads, float atlasW, float atlasH)
        {
            var image = layer as WarningImageLayerXml;
            var mask = layer as WarningMaskLayerXml;
            if (image != null || mask != null)
            {
                SignSprite sprite;
                if (!SignAtlasMap.TryGetSprite(image != null ? image.Sprite : mask.Sprite, out sprite))
                    return;
                float w = layer.Width > 0 ? layer.Width : sprite.Width;
                float h = layer.Height > 0 ? layer.Height : sprite.Height;
                QuadMaterial material = QuadMaterial.AtlasColors;
                if (mask != null)
                {
                    material = QuadMaterial.Tinted(ColorOr(mask.Color, 0xFFFFFF),
                        sprite.Texture != null ? WarningMaskSource.Page : WarningMaskSource.Atlas, sprite.Texture);
                }
                else if (sprite.Texture != null)
                {
                    material = new QuadMaterial
                    {
                        Color = WarningColorSource.Page, Mask = WarningMaskSource.Page, Page = sprite.Texture
                    };
                }
                else if (!string.IsNullOrEmpty(image.Color))
                {
                    material.Page = new RecoloredSprite(sprite, ColorOr(image.Color, 0xFFFFFF));
                }
                if (mask != null && mask.Sprite == FloorPlanFace.BACKGROUND_SPRITE)
                {
                    AddFloorPlanBackground(quads, mask, w, h, sprite, ColorOr(mask.Color, 0xF6BE0E), atlasW, atlasH);
                    return;
                }
                if (mask != null && mask.Sprite == SignAtlasMap.DISC_SPRITE && Math.Max(w, h) > MAX_SPRITE_RADIUS * 2f)
                {
                    float solidU, solidV;
                    if (TryGetSolidTexel(atlasW, atlasH, out solidU, out solidV))
                    {
                        AddRoundedBands(quads, mask, w, h, w * 0.5f, h * 0.5f, solidU, solidV, material);
                        return;
                    }
                }
                float textureW = sprite.TextureWidth, textureH = sprite.TextureHeight;
                float u0 = sprite.X / textureW, u1 = (sprite.X + sprite.Width) / textureW;
                if (layer.FlipX)
                {
                    float swap = u0;
                    u0 = u1;
                    u1 = swap;
                }
                AddQuad(quads, layer, w, h, 0f, 0f, w, h, u0, sprite.Y / textureH, u1,
                    (sprite.Y + sprite.Height) / textureH, material);
                return;
            }

            var rect = layer as WarningRectLayerXml;
            if (rect != null)
            {
                AddRectQuads(quads, rect, ColorOr(rect.Color, 0xFFFFFF), atlasW, atlasH);
                return;
            }

            var text = layer as WarningTextLayerXml;
            if (text == null)
                return;
            SignAtlasFont font;
            if (SignAtlasMap.TryGetFont(text.Font, out font))
            {
                QuadMaterial material = QuadMaterial.Tinted(ColorOr(text.Color, 0xFFFFFF));
                List<WarningGlyphQuad> glyphs = WarningTextLayout.Layout(text, font);
                for (int i = 0; i < glyphs.Count; i++)
                {
                    WarningGlyphQuad g = glyphs[i];
                    AddQuad(quads, layer, layer.Width, layer.Height, g.X0, g.Y0, g.X1, g.Y1, g.Glyph.X / atlasW,
                        g.Glyph.Y / atlasH, (g.Glyph.X + g.Glyph.Width) / atlasW, (g.Glyph.Y + font.LineHeight) / atlasH,
                        material);
                }
                return;
            }
            if (!SignFontTextLayout.IsSignFont(text.Font))
                return;

            // A sign font: the native letters from the vanilla atlas (in its colors unless the layer has one), the mod
            // fonts' letters from their generated pages (in the classic ink unless the layer has a color).
            int tint;
            bool colored = WarningDesignCodec.TryParseColor(text.Color, out tint);
            List<SignFontQuad> line = SignFontTextLayout.Layout(text.Text, text.Font, text.Width, text.Height,
                text.Tracking, text.Scale, text.Align);
            for (int i = 0; i < line.Count; i++)
            {
                SignFontQuad q = line[i];
                QuadMaterial material;
                if (q.Bitmap == null)
                    material = colored
                        ? QuadMaterial.Tinted(tint, WarningMaskSource.Vanilla)
                        : new QuadMaterial { Color = WarningColorSource.Vanilla, Mask = WarningMaskSource.Vanilla };
                else
                    material = colored
                        ? QuadMaterial.Tinted(tint, WarningMaskSource.Page, q.Bitmap)
                        : new QuadMaterial { Color = WarningColorSource.Ink, Mask = WarningMaskSource.Page, Page = q.Bitmap };
                AddCorners(quads, layer, text.Width, text.Height,
                    new Vector2(q.TopLeftX, q.TopLeftY), new Vector2(q.TopRightX, q.TopRightY),
                    new Vector2(q.BottomLeftX, q.BottomLeftY), new Vector2(q.BottomRightX, q.BottomRightY),
                    q.U0, q.V0, q.U1, q.V1, material);
            }
        }

        // The floor plan background: the plate as a solid backing in the color, then its hazard stripes (the sprite's
        // coverage) in the color darkened as the vanilla stripes are.
        static void AddFloorPlanBackground(List<WarningQuad> quads, WarningMaskLayerXml layer, float w, float h,
            SignSprite stripes, int rgb, float atlasW, float atlasH)
        {
            SignSprite solid;
            if (SignAtlasMap.TryGetSprite(SignAtlasMap.SOLID_SPRITE, out solid))
            {
                float su = (solid.X + solid.Width * 0.5f) / atlasW, sv = (solid.Y + solid.Height * 0.5f) / atlasH;
                AddQuad(quads, layer, w, h, 0f, 0f, w, h, su, sv, su, sv, QuadMaterial.Tinted(rgb));
                WarningQuad backing = quads[quads.Count - 1];
                backing.Backing = true;
                quads[quads.Count - 1] = backing;
            }
            int shade = Shade(rgb, FloorPlanFace.STRIPE_SHADE);
            AddQuad(quads, layer, w, h, 0f, 0f, w, h, stripes.X / atlasW, stripes.Y / atlasH,
                (stripes.X + stripes.Width) / atlasW, (stripes.Y + stripes.Height) / atlasH, QuadMaterial.Tinted(shade));
            WarningQuad lifted = quads[quads.Count - 1];
            lifted.Lift = true;
            quads[quads.Count - 1] = lifted;
        }

        static int Shade(int rgb, float factor)
        {
            int r = (int)Math.Round(((rgb >> 16) & 0xFF) * factor);
            int g = (int)Math.Round(((rgb >> 8) & 0xFF) * factor);
            int b = (int)Math.Round((rgb & 0xFF) * factor);
            return (r << 16) | (g << 8) | b;
        }

        static int ColorOr(string color, int fallback)
        {
            int rgb;
            return WarningDesignCodec.TryParseColor(color, out rgb) ? rgb : fallback;
        }

        // Above this radius (design pixels) a corner is cut as geometry: the disc sprite is 32 texels to a quarter, and
        // stretched further its alpha-tested edge turns ragged.
        const float MAX_SPRITE_RADIUS = 32f;
        // How far a corner's straight pieces may stray from the arc (design pixels).
        const double ARC_TOLERANCE = 0.1;
        const int MAX_ARC_STEPS = 32;

        // A rounded box: three bands and four quarter discs, none overlapping.
        static void AddRectQuads(List<WarningQuad> quads, WarningRectLayerXml rect, int tint, float atlasW, float atlasH)
        {
            float w = rect.Width, h = rect.Height;
            QuadMaterial material = QuadMaterial.Tinted(tint);
            float su, sv;
            if (!TryGetSolidTexel(atlasW, atlasH, out su, out sv))
                return;
            float r = Math.Min(rect.Radius, Math.Min(w, h) * 0.5f);
            if (r > MAX_SPRITE_RADIUS)
            {
                AddRoundedBands(quads, rect, w, h, r, r, su, sv, material);
                return;
            }
            SignSprite disc;
            if (r <= 0f || !SignAtlasMap.TryGetSprite(SignAtlasMap.DISC_SPRITE, out disc))
            {
                AddQuad(quads, rect, w, h, 0f, 0f, w, h, su, sv, su, sv, material);
                return;
            }
            AddQuad(quads, rect, w, h, 0f, r, w, h - r, su, sv, su, sv, material);
            if (w - 2f * r > 0f)
            {
                AddQuad(quads, rect, w, h, r, 0f, w - r, r, su, sv, su, sv, material);
                AddQuad(quads, rect, w, h, r, h - r, w - r, h, su, sv, su, sv, material);
            }
            float du0 = disc.X / atlasW, dv0 = disc.Y / atlasH;
            float du1 = (disc.X + disc.Width) / atlasW, dv1 = (disc.Y + disc.Height) / atlasH;
            float dum = (du0 + du1) * 0.5f, dvm = (dv0 + dv1) * 0.5f;
            AddQuad(quads, rect, w, h, 0f, 0f, r, r, du0, dv0, dum, dvm, material);
            AddQuad(quads, rect, w, h, w - r, 0f, w, r, dum, dv0, du1, dvm, material);
            AddQuad(quads, rect, w, h, 0f, h - r, r, h, du0, dvm, dum, dv1, material);
            AddQuad(quads, rect, w, h, w - r, h - r, w, h, dum, dvm, du1, dv1, material);
        }

        // The solid sprite's middle: its edges are copies, so any texel of it is fully covered.
        static bool TryGetSolidTexel(float atlasW, float atlasH, out float u, out float v)
        {
            u = v = 0f;
            SignSprite solid;
            if (!SignAtlasMap.TryGetSprite(SignAtlasMap.SOLID_SPRITE, out solid))
                return false;
            u = (solid.X + solid.Width * 0.5f) / atlasW;
            v = (solid.Y + solid.Height * 0.5f) / atlasH;
            return true;
        }

        // A box with elliptic corners (an ellipse when the radii are half its sides), as bands across it.
        // Neighboring bands share their corners exactly, so no crack opens between them.
        static void AddRoundedBands(List<WarningQuad> quads, WarningLayerXml rect, float w, float h, float rx,
            float ry, float u, float v, QuadMaterial material)
        {
            int steps = (int)Math.Ceiling(Math.PI / 4.0 / Math.Acos(1.0 - ARC_TOLERANCE / Math.Max(rx, ry)));
            steps = Math.Max(4, Math.Min(MAX_ARC_STEPS, steps));
            float inset = rx, y = 0f;
            for (int i = 1; i <= steps; i++)
            {
                double angle = Math.PI * 0.5 * i / steps;
                float nextInset = i == steps ? 0f : rx - rx * (float)Math.Sin(angle);
                float nextY = i == steps ? ry : ry - ry * (float)Math.Cos(angle);
                AddCorners(quads, rect, w, h, new Vector2(inset, y), new Vector2(w - inset, y),
                    new Vector2(nextInset, nextY), new Vector2(w - nextInset, nextY), u, v, u, v, material);
                AddCorners(quads, rect, w, h, new Vector2(nextInset, h - nextY), new Vector2(w - nextInset, h - nextY),
                    new Vector2(inset, h - y), new Vector2(w - inset, h - y), u, v, u, v, material);
                inset = nextInset;
                y = nextY;
            }
            if (h - 2f * ry > 0f)
                AddQuad(quads, rect, w, h, 0f, ry, w, h - ry, u, v, u, v, material);
        }

        /// <summary>
        /// A quad given in the layer's box (before rotation; boxW x boxH): turned with the layer about the box's center,
        /// counter-clockwise as seen, and placed at the layer's position.
        /// </summary>
        static void AddQuad(List<WarningQuad> quads, WarningLayerXml layer, float boxW, float boxH, float x0, float y0,
            float x1, float y1, float u0, float v0, float u1, float v1, QuadMaterial material)
        {
            AddCorners(quads, layer, boxW, boxH, new Vector2(x0, y0), new Vector2(x1, y0), new Vector2(x0, y1),
                new Vector2(x1, y1), u0, v0, u1, v1, material);
        }

        /// <summary>As <see cref="AddQuad"/>, for a quad that is already turned in the box (a sign font's strokes).</summary>
        static void AddCorners(List<WarningQuad> quads, WarningLayerXml layer, float boxW, float boxH, Vector2 topLeft,
            Vector2 topRight, Vector2 bottomLeft, Vector2 bottomRight, float u0, float v0, float u1, float v1,
            QuadMaterial material)
        {
            float cx = layer.X + boxW * 0.5f, cy = layer.Y + boxH * 0.5f;
            double radians = layer.Rotation * Math.PI / 180.0;
            float cos = (float)Math.Cos(radians), sin = (float)Math.Sin(radians);
            quads.Add(new WarningQuad
            {
                TopLeft = Turn(layer.X + topLeft.X, layer.Y + topLeft.Y, cx, cy, cos, sin),
                TopRight = Turn(layer.X + topRight.X, layer.Y + topRight.Y, cx, cy, cos, sin),
                BottomLeft = Turn(layer.X + bottomLeft.X, layer.Y + bottomLeft.Y, cx, cy, cos, sin),
                BottomRight = Turn(layer.X + bottomRight.X, layer.Y + bottomRight.Y, cx, cy, cos, sin),
                U0 = u0, V0 = v0, U1 = u1, V1 = v1,
                Color = material.Color,
                Tint = material.Tint,
                Mask = material.Mask,
                Page = material.Page
            });
        }

        // Counter-clockwise as seen with y down: a point right of the center goes up.
        static Vector2 Turn(float x, float y, float cx, float cy, float cos, float sin)
        {
            float dx = x - cx, dy = y - cy;
            return new Vector2(cx + dx * cos + dy * sin, cy - dx * sin + dy * cos);
        }

        /// <summary>A triangle of the model's design: corners in design units, their texture coordinates, its material.</summary>
        internal struct WarningTriangle
        {
            public Vector2 A, B, C;
            public Vector2 TexA, TexB, TexC;
            public WarningColorSource Color;
            public int Tint;
            public WarningMaskSource Mask;
            public Common.SignPage Page;
            public int Level;
            public bool Opaque;
            /// <summary>
            /// One of the face's own triangles drawing the base (<see cref="SourceA"/>.. its vertices, kept where they
            /// are), instead of a triangle of the design laid in front of the face.
            /// </summary>
            public bool OnFace;
            public int SourceA, SourceB, SourceC;
            public bool OnPlate;

            public string MaterialKey
            {
                get { return RuntimeMwmBuilder.MaterialKey(Color, Tint, Mask, Page, Opaque); }
            }
        }

        /// <summary>
        /// The design's base, when its bottom layer is one (a base sprite or base mask, all opaque) and covers the
        /// whole plate: its quads are marked opaque (no alpha cut, so no vanilla texel shows at its edges in the
        /// distant mips) and the vanilla face is taken out under it. True when the face is replaced.
        /// </summary>
        static bool MarkOpaqueBase(List<WarningQuad> quads, WarningDesignXml design, WarningPlate plate, WarningFace face)
        {
            if (design.Layers.Count == 0 || plate.TriangleCount == 0 || face.SurfaceTriangleOffsets == null ||
                face.SurfaceTriangleOffsets.Length == 0)
                return false;
            // A base sprite: a color one, or a tintable mask (every one of them opaque all over).
            var image = design.Layers[0] as WarningImageLayerXml;
            var mask = design.Layers[0] as WarningMaskLayerXml;
            string sprite = image != null ? image.Sprite : mask != null ? mask.Sprite : null;
            if (sprite == null || !sprite.StartsWith("Bases/", StringComparison.Ordinal))
                return false;
            float x0 = plate.PlateBounds.Min.X, y0 = plate.PlateBounds.Min.Y;
            float x1 = plate.PlateBounds.Max.X, y1 = plate.PlateBounds.Max.Y;
            var corners = new[] { new Vector2(x0, y0), new Vector2(x1, y0), new Vector2(x0, y1), new Vector2(x1, y1) };
            // The base's one quad, or a floor plan background's solid backing (its stripes stay alpha-cut over it).
            int found = -1;
            for (int q = 0; q < quads.Count; q++)
            {
                if (quads[q].LayerIndex != 0 || quads[q].Lift)
                    continue;
                if (found >= 0)
                    return false;
                found = q;
            }
            if (found < 0)
                return false;
            WarningQuad quad = quads[found];
            foreach (Vector2 corner in corners)
            {
                if (!Covers(quad, corner))
                    return false;
            }
            quad.Opaque = true;
            quads[found] = quad;
            return true;
        }

        /// <summary>
        /// The face's triangles textured with the base (its quad's atlas rectangle, mapped across the plate as the
        /// quad lies on it): the same vertices and winding, new texture coordinates, the base's opaque material.
        /// </summary>
        static List<WarningTriangle> FaceBaseTriangles(WarningFace face, WarningSignInfo info, WarningDesignXml design,
            WarningQuad baseQuad)
        {
            var result = new List<WarningTriangle>(face.SurfaceVertices.Length / 3);
            float size = WarningSignCatalog.VanillaAtlasSize;
            for (int t = 0; t + 2 < face.SurfaceVertices.Length; t += 3)
            {
                var corners = new Vector2[3];
                for (int c = 0; c < 3; c++)
                {
                    Vector2 uv = face.SurfaceUvs[t + c];
                    float x, y;
                    info.AtlasToDesign(uv.X * size, uv.Y * size, design, out x, out y);
                    corners[c] = QuadTexCoord(baseQuad, new Vector2(x, y));
                }
                result.Add(new WarningTriangle
                {
                    TexA = corners[0], TexB = corners[1], TexC = corners[2],
                    Color = baseQuad.Color, Tint = baseQuad.Tint, Mask = baseQuad.Mask, Page = baseQuad.Page,
                    Opaque = true,
                    OnFace = true,
                    SourceA = face.SurfaceVertices[t], SourceB = face.SurfaceVertices[t + 1],
                    SourceC = face.SurfaceVertices[t + 2]
                });
            }
            return result;
        }

        // Whether a point lies in the quad (a turned rectangle), within a design unit.
        static bool Covers(WarningQuad quad, Vector2 p)
        {
            Vector2 e = quad.TopRight - quad.TopLeft, f = quad.BottomLeft - quad.TopLeft, d = p - quad.TopLeft;
            float det = Cross(e, f);
            if (Math.Abs(det) < 1e-6f)
                return false;
            float s = Cross(d, f) / det, t = Cross(e, d) / det;
            float slackS = 1f / Math.Max(1f, e.Length()), slackT = 1f / Math.Max(1f, f.Length());
            return s >= -slackS && s <= 1f + slackS && t >= -slackT && t <= 1f + slackT;
        }

        /// <summary>
        /// The quads cut to the plate: whatever lies off the model's plate (a base of another sign's shape, a turned
        /// layer, a layer dragged past the edge) is dropped, so nothing draws in the air around the sign. Every
        /// triangle winds as the quads do (clockwise in design pixels, y down).
        /// </summary>
        internal static List<WarningTriangle> ClipWarningQuads(List<WarningQuad> quads, WarningPlate plate)
        {
            var triangles = new List<WarningTriangle>(quads.Count * 2);
            var polygon = new List<Vector2>(8);
            var scratch = new List<Vector2>(8);
            for (int q = 0; q < quads.Count; q++)
            {
                WarningQuad quad = quads[q];
                BoundingBox2 box = BoundingBox2.CreateInvalid();
                box.Include(quad.TopLeft);
                box.Include(quad.TopRight);
                box.Include(quad.BottomLeft);
                box.Include(quad.BottomRight);

                // Wholly on one plate triangle (most glyphs and icons): the quad as it is.
                bool whole = false;
                for (int t = 0; t < plate.TriangleCount && !whole; t++)
                {
                    whole = plate.TriangleBounds(t).Contains(box) == ContainmentType.Contains
                        && plate.InTriangle(quad.TopLeft, t) && plate.InTriangle(quad.TopRight, t)
                        && plate.InTriangle(quad.BottomLeft, t) && plate.InTriangle(quad.BottomRight, t);
                }
                if (whole)
                {
                    AddClippedTriangle(triangles, quad, quad.TopLeft, quad.TopRight, quad.BottomLeft);
                    AddClippedTriangle(triangles, quad, quad.TopRight, quad.BottomRight, quad.BottomLeft);
                    continue;
                }

                for (int t = 0; t < plate.TriangleCount; t++)
                {
                    if (!plate.TriangleBounds(t).Intersects(ref box))
                        continue;
                    polygon.Clear();
                    polygon.Add(quad.TopLeft);
                    polygon.Add(quad.TopRight);
                    polygon.Add(quad.BottomRight);
                    polygon.Add(quad.BottomLeft);
                    Vector2 a = plate.Triangles[t * 3], b = plate.Triangles[t * 3 + 1], c = plate.Triangles[t * 3 + 2];
                    ClipByEdge(polygon, scratch, a, b, c);
                    ClipByEdge(polygon, scratch, b, c, a);
                    ClipByEdge(polygon, scratch, c, a, b);
                    for (int i = 1; i + 1 < polygon.Count; i++)
                        AddClippedTriangle(triangles, quad, polygon[0], polygon[i], polygon[i + 1]);
                }
            }
            return triangles;
        }

        // Sutherland-Hodgman against the line through a and b, keeping the side the third corner is on.
        static void ClipByEdge(List<Vector2> polygon, List<Vector2> scratch, Vector2 a, Vector2 b, Vector2 inside)
        {
            if (polygon.Count == 0)
                return;
            Vector2 edge = b - a;
            float side = Math.Sign(Cross(edge, inside - a));
            if (side == 0f)
            {
                polygon.Clear();
                return;
            }
            scratch.Clear();
            for (int i = 0; i < polygon.Count; i++)
            {
                Vector2 p = polygon[i], n = polygon[(i + 1) % polygon.Count];
                float dp = Cross(edge, p - a) * side, dn = Cross(edge, n - a) * side;
                if (dp >= 0f)
                    scratch.Add(p);
                if ((dp >= 0f) != (dn >= 0f))
                    scratch.Add(Intersect(p, dp, n, dn));
            }
            polygon.Clear();
            polygon.AddRange(scratch);
        }

        // Where segment p-n crosses the line (dp, dn: their signed distances). Computed from the lesser end, so the
        // two plate triangles sharing an edge cut a quad at the very same point and leave no crack.
        static Vector2 Intersect(Vector2 p, float dp, Vector2 n, float dn)
        {
            if (n.X < p.X || (n.X == p.X && n.Y < p.Y))
            {
                Vector2 tp = p;
                p = n;
                n = tp;
                float td = dp;
                dp = dn;
                dn = td;
            }
            float t = dp / (dp - dn);
            return p + (n - p) * t;
        }

        static void AddClippedTriangle(List<WarningTriangle> triangles, WarningQuad quad, Vector2 a, Vector2 b, Vector2 c)
        {
            float area = Cross(b - a, c - a);
            if (Math.Abs(area) < 1e-4f)
                return;
            // The quads' winding: TL, TR, BL turns positive with y down.
            if (area < 0f)
            {
                Vector2 t = b;
                b = c;
                c = t;
            }
            triangles.Add(new WarningTriangle
            {
                A = a, B = b, C = c,
                TexA = QuadTexCoord(quad, a), TexB = QuadTexCoord(quad, b), TexC = QuadTexCoord(quad, c),
                Color = quad.Color,
                Tint = quad.Tint,
                Mask = quad.Mask,
                Page = quad.Page,
                Level = quad.Level,
                Opaque = quad.Opaque,
                OnPlate = quad.OnPlate
            });
        }

        // A design point's atlas coordinates in the quad: p - TL = s (TR - TL) + t (BL - TL), a turned rectangle.
        internal static Vector2 QuadTexCoord(WarningQuad quad, Vector2 p)
        {
            Vector2 e = quad.TopRight - quad.TopLeft, f = quad.BottomLeft - quad.TopLeft, d = p - quad.TopLeft;
            float det = Cross(e, f);
            float s = 0f, t = 0f;
            if (Math.Abs(det) > 1e-9f)
            {
                s = MathHelper.Clamp(Cross(d, f) / det, 0f, 1f);
                t = MathHelper.Clamp(Cross(e, d) / det, 0f, 1f);
            }
            return new Vector2(quad.U0 + (quad.U1 - quad.U0) * s, quad.V0 + (quad.V1 - quad.V0) * t);
        }

        /// <summary>A design pixel's position on the face, <paramref name="level"/> layer steps in front of it.</summary>
        internal static Vector3 WarningPosition(WarningFace face, WarningSignInfo info, WarningDesignXml design, Vector2 px,
            int level, bool onPlate = false)
        {
            float size = WarningSignCatalog.VanillaAtlasSize;
            float ax, ay;
            info.DesignToAtlas(px.X, px.Y, design, out ax, out ay);
            // Every quad by its step (AssignLevels).
            return face.At(ax / size, ay / size) + face.Toward * (face.LayerStep * level);
        }

        // ---- The model --------------------------------------------------------------------------------------------

        /// <summary>
        /// The generated alphamask of every page (sign font or mod sprite) the quads use. False while one is still being generated
        /// (<paramref name="onReady"/> runs when it is); quads of a page that cannot be generated are dropped.
        /// </summary>
        static bool ResolvePages(List<WarningQuad> quads, Type storageType, Action onReady,
            out Dictionary<Common.SignPage, string> pages)
        {
            pages = new Dictionary<Common.SignPage, string>();
            bool pending = false;
            var unavailable = new HashSet<Common.SignPage>();
            for (int i = 0; i < quads.Count; i++)
            {
                Common.SignPage page = quads[i].Mask == WarningMaskSource.Page ? quads[i].Page : null;
                if (page == null || pages.ContainsKey(page) || unavailable.Contains(page))
                    continue;
                string path;
                if (GlyphTextures.TryGetMask(page, storageType, onReady, out path))
                    pages[page] = path;
                else if (GlyphTextures.IsUnavailable(page))
                    unavailable.Add(page);
                else
                    pending = true;
            }
            if (pending)
                return false;
            if (unavailable.Count > 0)
                quads.RemoveAll(q => q.Mask == WarningMaskSource.Page && unavailable.Contains(q.Page));
            return true;
        }

        static byte[] BuildWarningModelBytes(WarningFace face, WarningSignInfo info, WarningDesignXml design,
            List<WarningTriangle> triangles, Dictionary<Common.SignPage, string> pages, bool replaceFace,
            byte[] lodsChunk, Type storageType)
        {
            MwmContainer model = ParseContainer(GetGeometryBytes(face.GeometryPath));
            if (model.Version < INDEXED_TAG_VERSION)
                throw new InvalidOperationException("Warning sign geometry is not an indexed-tag model: " + face.GeometryPath);

            TagEntry verticesTag = Required(model, "Vertices");
            TagEntry texCoordsTag = Required(model, "TexCoords0");
            TagEntry meshPartsTag = Required(model, "MeshParts");
            int oldVertexCount;
            ulong[] oldVertices = ReadUInt64Stream(verticesTag.Chunk, "Vertices", out oldVertexCount);
            int oldUvCount;
            uint[] oldUvs = ReadUInt32Stream(texCoordsTag.Chunk, "TexCoords0", out oldUvCount);
            if (oldUvCount != oldVertexCount)
                throw new InvalidOperationException("Warning sign TexCoords0 count does not match Vertices.");

            ulong source = oldVertices[face.SourceVertex];
            int newVertexCount = triangles.Count * 3;
            var vertexWriter = new ByteWriter(16 + (oldVertexCount + newVertexCount) * 8);
            vertexWriter.Write("Vertices");
            vertexWriter.Write(oldVertexCount + newVertexCount);
            for (int i = 0; i < oldVertexCount; i++)
                vertexWriter.Write(oldVertices[i]);
            var uvWriter = new ByteWriter(16 + (oldVertexCount + newVertexCount) * 4);
            uvWriter.Write("TexCoords0");
            uvWriter.Write(oldVertexCount + newVertexCount);
            for (int i = 0; i < oldVertexCount; i++)
                uvWriter.Write(oldUvs[i]);
            for (int t = 0; t < triangles.Count; t++)
            {
                WarningTriangle tri = triangles[t];
                if (tri.OnFace)
                {
                    // The face's own corners, where they are (copies: the plate's edges keep the originals' UVs).
                    vertexWriter.Write(oldVertices[tri.SourceA]);
                    vertexWriter.Write(oldVertices[tri.SourceB]);
                    vertexWriter.Write(oldVertices[tri.SourceC]);
                }
                else
                {
                    WriteWarningCorner(vertexWriter, face, info, design, tri.A, tri.Level, tri.OnPlate, source);
                    WriteWarningCorner(vertexWriter, face, info, design, tri.B, tri.Level, tri.OnPlate, source);
                    WriteWarningCorner(vertexWriter, face, info, design, tri.C, tri.Level, tri.OnPlate, source);
                }
                uvWriter.Write(PackHalf2(tri.TexA.X, tri.TexA.Y));
                uvWriter.Write(PackHalf2(tri.TexB.X, tri.TexB.Y));
                uvWriter.Write(PackHalf2(tri.TexC.X, tri.TexC.Y));
            }
            verticesTag.Chunk = vertexWriter.ToArray();
            texCoordsTag.Chunk = uvWriter.ToArray();
            // Normals, binormals and tangents: the face's own, for every new corner.
            foreach (string stream in new[] { "Normals", "Binormals", "Tangents" })
            {
                TagEntry tag = model.Find(stream);
                if (tag != null)
                    tag.Chunk = AppendRepeatedVertex(tag.Chunk, stream, oldVertexCount, 4, face.SourceVertex, newVertexCount);
            }

            int newTriangleCount;
            int[] movedTriangles;
            meshPartsTag.Chunk = BuildWarningMeshParts(meshPartsTag.Chunk, model.Version, face, oldVertexCount, triangles,
                pages, replaceFace, storageType, out newTriangleCount, out movedTriangles);
            RemapModelBvh(model, movedTriangles);

            TagEntry modelInfo = model.Find("ModelInfo");
            if (modelInfo != null)
                modelInfo.Chunk = PatchModelInfo(modelInfo.Chunk, newTriangleCount, oldVertexCount + newVertexCount);
            SetLods(model, lodsChunk);

            // The outline follows the face: the vanilla sign part, or the base drawn on the face's own triangles.
            string outlined = face.MaterialName;
            WarningTriangle onFace = triangles.Find(t => t.OnFace);
            if (onFace.OnFace)
                outlined = WARNING_MATERIAL_PREFIX + onFace.MaterialKey;
            EnsureHighlightSection(model, GetMaterialIndexCount(meshPartsTag.Chunk, model.Version, outlined), outlined);
            EnsureDetectorDummy(model, WarningDetectorMatrix(face, info));
            return RebuildContainer(model);
        }

        static void WriteWarningCorner(ByteWriter w, WarningFace face, WarningSignInfo info, WarningDesignXml design,
            Vector2 px, int level, bool onPlate, ulong source)
        {
            Vector3 p = WarningPosition(face, info, design, px, level, onPlate);
            WritePosition(w, p.X, p.Y, p.Z, source);
        }

        static byte[] AppendRepeatedVertex(byte[] chunk, string expectedTag, int expectedCount, int elementSize,
            int sourceIndex, int newCount)
        {
            ByteReader r = new ByteReader(chunk);
            if (r.ReadString() != expectedTag)
                throw new InvalidOperationException("Unexpected tag payload: " + expectedTag);
            int count = r.ReadInt32();
            if (count != expectedCount)
                throw new InvalidOperationException(expectedTag + " count does not match Vertices.");
            byte[] data = r.ReadBytes(count * elementSize);
            ByteWriter w = new ByteWriter(chunk.Length + newCount * elementSize + 32);
            w.Write(expectedTag);
            w.Write(count + newCount);
            w.Write(data);
            for (int i = 0; i < newCount; i++)
                w.Write(data, sourceIndex * elementSize, elementSize);
            return w.ToArray();
        }

        // A material's textures: the color source as ColorMetal (the vanilla atlas brings its own normal and add maps),
        // the alphamask that cuts it.
        static Dictionary<string, string> MaterialTextures(WarningTriangle t, byte gloss,
            Dictionary<Common.SignPage, string> pages, Type storageType)
        {
            string modPath = DynamicFloorPlanSignSession.ModPath;
            string colorMetal, normalGloss = GlyphTextures.NormalGloss(gloss, storageType), addMaps = GlyphTextures.AddMaps(storageType);
            switch (t.Color)
            {
                case WarningColorSource.Atlas:
                    colorMetal = Path.Combine(modPath, SignAtlasMap.COLOR_TEXTURE);
                    break;
                case WarningColorSource.Vanilla:
                    colorMetal = SignFontTextLayout.NATIVE_COLOR_METAL;
                    normalGloss = SignFontTextLayout.NATIVE_NORMAL_GLOSS;
                    addMaps = SignFontTextLayout.NATIVE_ADD_MAPS;
                    break;
                case WarningColorSource.Ink:
                    colorMetal = GlyphTextures.ColorMetal(storageType);
                    break;
                case WarningColorSource.Page:
                    colorMetal = GlyphTextures.SpriteColorMetal(t.Page);
                    break;
                default:
                    colorMetal = GlyphTextures.SolidColorMetal(t.Tint, storageType);
                    break;
            }
            string alphamask;
            if (t.Mask == WarningMaskSource.Vanilla)
                alphamask = SignFontTextLayout.NATIVE_ALPHAMASK;
            else if (t.Mask == WarningMaskSource.Page && t.Page != null && pages.ContainsKey(t.Page))
                alphamask = pages[t.Page];
            else
                alphamask = Path.Combine(modPath, SignAtlasMap.ALPHAMASK_TEXTURE);
            return new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "ColorMetalTexture", colorMetal },
                { "NormalGlossTexture", normalGloss },
                { "AddMapsTexture", addMaps },
                { "AlphamaskTexture", alphamask }
            };
        }

        // The vanilla parts, then one part per material of the design (its color source and alphamask).
        static byte[] BuildWarningMeshParts(byte[] chunk, int version, WarningFace face, int vertexStart,
            List<WarningTriangle> triangles, Dictionary<Common.SignPage, string> pages, bool replaceFace,
            Type storageType, out int triangleCount, out int[] movedTriangles)
        {
            List<MeshPart> parts = ParseMeshParts(chunk, version);
            MeshPart signPart = null;
            int signStart = 0, oldTriangleCount = 0;
            for (int i = 0; i < parts.Count; i++)
            {
                if (string.Equals(parts[i].MaterialName, face.MaterialName, StringComparison.Ordinal))
                {
                    signPart = parts[i];
                    signStart = oldTriangleCount;
                }
                oldTriangleCount += parts[i].Indices.Length / 3;
            }
            if (signPart == null)
                throw new InvalidOperationException("Warning sign part " + face.MaterialName + " was not found.");
            movedTriangles = new int[oldTriangleCount];
            for (int i = 0; i < oldTriangleCount; i++)
                movedTriangles[i] = i;
            if (replaceFace)
            {
                // The base covers the plate: the vanilla face goes, rim and all, and the design replaces it.
                var surfaceTriangles = new HashSet<int>(face.SurfaceTriangleOffsets);
                var kept = new List<int>(signPart.Indices.Length);
                int signEnd = signStart + signPart.Indices.Length / 3;
                for (int t = 0; t + 2 < signPart.Indices.Length; t += 3)
                {
                    if (surfaceTriangles.Contains(t))
                        continue;
                    movedTriangles[signStart + t / 3] = signStart + kept.Count / 3;
                    kept.Add(signPart.Indices[t]);
                    kept.Add(signPart.Indices[t + 1]);
                    kept.Add(signPart.Indices[t + 2]);
                }
                // A part left with nothing (the floor plan template's, whose plate is all that is left of it) keeps
                // one degenerate triangle, which draws nothing: keeping the face would leave the vanilla plate under
                // the base, on the very same vertices, z-fighting it.
                if (kept.Count == 0 && signPart.Indices.Length > 0)
                {
                    int vertex = signPart.Indices[0];
                    kept.Add(vertex);
                    kept.Add(vertex);
                    kept.Add(vertex);
                }
                signPart.Indices = kept.ToArray();
                int shift = signStart + kept.Count / 3 - signEnd;
                for (int i = signEnd; i < oldTriangleCount; i++)
                    movedTriangles[i] = i + shift;
            }
            triangleCount = 0;
            for (int i = 0; i < parts.Count; i++)
                triangleCount += parts[i].Indices.Length / 3;

            var byMaterial = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            var order = new List<WarningTriangle>();
            // Where the face's own triangles go, in the order of the face's surface triangles (FaceBaseTriangles).
            var onFace = new List<int>();
            string onFaceKey = null;
            for (int t = 0; t < triangles.Count; t++)
            {
                string key = triangles[t].MaterialKey;
                List<int> list;
                if (!byMaterial.TryGetValue(key, out list))
                {
                    list = new List<int>();
                    byMaterial[key] = list;
                    order.Add(triangles[t]);
                }
                int b = vertexStart + t * 3;
                if (triangles[t].OnFace)
                {
                    onFace.Add(list.Count / 3);
                    onFaceKey = key;
                }
                list.Add(b);
                list.Add(b + 1);
                list.Add(b + 2);
            }

            for (int i = 0; i < order.Count; i++)
            {
                WarningTriangle first = order[i];
                string key = first.MaterialKey;
                string name = WARNING_MATERIAL_PREFIX + key;
                Dictionary<string, string> textures = MaterialTextures(first, face.Gloss, pages, storageType);
                int[] indices = byMaterial[key].ToArray();
                if (key == onFaceKey)
                {
                    for (int k = 0; k < onFace.Count; k++)
                        movedTriangles[signStart + face.SurfaceTriangleOffsets[k] / 3] = triangleCount + onFace[k];
                }
                parts.Add(new MeshPart
                {
                    Header = (int)Fnv1A(name),
                    OldHeader = signPart.OldHeader,
                    HasOldHeader = signPart.HasOldHeader,
                    Indices = indices,
                    HasMaterial = true,
                    MaterialName = name,
                    // The vanilla WarningSigns material is MESH, which ignores the alphamask and would draw every
                    // quad as a solid box.
                    MaterialDescriptor = CloneMaterialDescriptor(signPart.MaterialDescriptor, version, name, textures,
                        first.Opaque ? WARNING_OPAQUE_TECHNIQUE : WARNING_OVERLAY_TECHNIQUE)
                });
                triangleCount += indices.Length / 3;
            }

            ByteWriter w = new ByteWriter(chunk.Length + triangles.Count * 12 + 256 * order.Count);
            w.Write("MeshParts");
            w.Write(parts.Count);
            for (int i = 0; i < parts.Count; i++)
            {
                MeshPart p = parts[i];
                w.Write(p.Header);
                if (p.HasOldHeader)
                    w.Write(p.OldHeader);
                w.Write(p.Indices.Length);
                for (int j = 0; j < p.Indices.Length; j++)
                    w.Write(p.Indices[j]);
                w.Write(p.HasMaterial);
                if (p.HasMaterial)
                    w.Write(p.MaterialDescriptor);
            }
            return w.ToArray();
        }
    }
}
