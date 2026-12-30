using System;
using System.Collections.Generic;
using System.IO;
using DynamicFloorPlanSign.Common.Warning;
using Sandbox.ModAPI;
using VRage.Game;
using VRageMath;

namespace DynamicFloorPlanSign.Client.Rendering
{
    internal static partial class RuntimeMwmBuilder
    {
        // Texture coordinates this close to the texture's edges are the whole texture: a bevel around the flat face
        // often has the last bit of it.
        const float EXPORT_UV_SLACK = 0.01f;
        const float EXPORT_UNITS_PER_METER = 100f;
        const int EXPORT_LONG_SIDE = 600;
        const int EXPORT_MIN_SIDE = 16;
        const int EXPORT_MAX_SIDE = 4096;

        /// <summary>
        /// Describes the sign face a ray meets (from, direction and down in the block's space, down as the viewer sees
        /// it). A null turn is told from down: the sign is taken to be mounted upright. Null with a problem when the
        /// face would not work.
        /// </summary>
        internal static DynamicSignXml DescribeFace(string subtype, string model, MyObjectBuilder_Checkpoint.ModItem mod,
            Vector3 from, Vector3 direction, Vector3 down, int? turn, out string problem)
        {
            float size = WarningSignCatalog.VanillaAtlasSize;
            var info = new WarningSignInfo(subtype, string.Empty, 0f, 0f, size, size, 1, 1, 0, mod, null);
            MwmContainer geometry = ParseContainer(GetGeometryBytes(ResolveGeometryPath(model, info)));
            int count;
            ulong[] vertices = ReadUInt64Stream(Required(geometry, "Vertices").Chunk, "Vertices", out count);
            MeshPart hit = null;
            float distance = float.MaxValue;
            foreach (MeshPart part in ParseMeshParts(Required(geometry, "MeshParts").Chunk, geometry.Version))
            {
                // Decals (screws, stickers) lie on the face.
                if (!part.HasMaterial || ContainsAscii(part.MaterialDescriptor, "DECAL"))
                    continue;
                for (int t = 0; t + 2 < part.Indices.Length; t += 3)
                {
                    float d;
                    if (RayMeets(from, direction, Unpack(vertices[part.Indices[t]]), Unpack(vertices[part.Indices[t + 1]]),
                            Unpack(vertices[part.Indices[t + 2]]), out d) && d < distance)
                    {
                        distance = d;
                        hit = part;
                    }
                }
            }
            if (hit == null)
            {
                problem = "The model was not hit. Look at the middle of the sign's face.";
                return null;
            }
            string path = DescriptorTexture(hit.MaterialDescriptor, "ColorMetalTexture");
            string texture = string.IsNullOrEmpty(path) ? string.Empty : Path.GetFileNameWithoutExtension(path.Replace('\\', '/'));
            if (texture.Length == 0)
            {
                problem = "Material \"" + hit.MaterialName + "\" has no ColorMetal texture.";
                return null;
            }

            info = new WarningSignInfo(subtype, texture, 0f, 0f, size, size, 1, 1, 0, mod, null);
            // The cached face may be another texture's.
            WarningFaces.Remove(model);
            WarningFace face = GetWarningFace(model, info);
            WarningFaces.Remove(model);
            Vector3 point = from + direction * distance;
            if (face.MaterialName != hit.MaterialName)
                problem = "Material \"" + face.MaterialName + "\" also has a texture with \"" + texture + "\" in its name. Rename one of them.";
            else if (Math.Abs(Vector3.Dot(point - face.Origin, face.Toward)) > 0.01f)
                problem = "\"" + texture + "\" has a larger flat area than the one you look at. The sign's face must be the largest.";
            else if (Vector3.Dot(face.Toward, direction) >= 0f)
                problem = "The face's UVs are mirrored.";
            else if (Math.Abs(Vector3.Dot(Vector3.Normalize(face.AxisU), Vector3.Normalize(face.AxisV))) > 0.02f)
                problem = "The face's UVs are skewed.";
            else
                problem = null;
            if (problem != null)
                return null;

            return Measure(face, new DynamicSignXml { Subtype = subtype, Texture = texture }, down, turn, out problem);
        }

        /// <summary>
        /// A mod's sign with the texture, size, turn and UVs it lacks taken from its model; what it has is kept. The face
        /// is the largest flat area turned to one of the fronts (all when empty), the mod's own textures first. Null with
        /// a problem when there is none.
        /// </summary>
        internal static DynamicSignXml CompleteSign(DynamicSignXml given, string model, MyObjectBuilder_Checkpoint.ModItem mod,
            ICollection<Vector3> fronts, out string problem)
        {
            float size = WarningSignCatalog.VanillaAtlasSize;
            string subtype = given.Subtype.Trim();
            bool named = !string.IsNullOrWhiteSpace(given.Texture);
            int? turn = given.TurnSpecified ? given.Turn : (int?)null;
            var info = new WarningSignInfo(subtype, string.Empty, 0f, 0f, size, size, 1, 1, 0, mod, null);
            MwmContainer geometry = ParseContainer(GetGeometryBytes(ResolveGeometryPath(model, info)));
            var own = new Dictionary<string, string>(StringComparer.Ordinal);
            var game = new Dictionary<string, string>(StringComparer.Ordinal);
            if (named)
            {
                own[given.Texture.Trim()] = null;
            }
            else
            {
                foreach (MeshPart part in ParseMeshParts(Required(geometry, "MeshParts").Chunk, geometry.Version))
                {
                    if (!part.HasMaterial || ContainsAscii(part.MaterialDescriptor, "DECAL"))
                        continue;
                    string path = DescriptorTexture(part.MaterialDescriptor, "ColorMetalTexture");
                    if (string.IsNullOrEmpty(path))
                        continue;
                    path = path.Replace('\\', '/');
                    (MyAPIGateway.Utilities.FileExistsInModLocation(path, mod) ? own : game)[Path.GetFileNameWithoutExtension(path)] =
                        part.MaterialName;
                }
            }

            string reason = "no flat area of its model could be a sign's face";
            foreach (Dictionary<string, string> textures in new[] { own, game })
            {
                DynamicSignXml best = null;
                float bestArea = 0f;
                foreach (KeyValuePair<string, string> texture in textures)
                {
                    WarningFace face;
                    WarningFaces.Remove(model);
                    try
                    {
                        face = GetWarningFace(model, new WarningSignInfo(subtype, texture.Key, 0f, 0f, size, size, 1, 1, 0, mod, null));
                    }
                    catch (InvalidOperationException e)
                    {
                        if (named)
                            reason = e.Message;
                        continue;
                    }
                    finally
                    {
                        WarningFaces.Remove(model);
                    }
                    if (!named && (face.MaterialName != texture.Value || !Faces(face.Toward, fronts)))
                        continue;
                    float area = FaceArea(face);
                    if (area <= bestArea)
                        continue;
                    string unfit;
                    var sign = new DynamicSignXml
                    {
                        Subtype = subtype,
                        Texture = texture.Key,
                        Width = given.Width,
                        Height = given.Height,
                        Uv = given.Uv,
                        Design = given.Design
                    };
                    sign = Measure(face, sign, Vector3.Down, turn, out unfit);
                    if (sign == null)
                    {
                        if (named)
                            reason = unfit;
                        continue;
                    }
                    best = sign;
                    bestArea = area;
                }
                if (best != null)
                {
                    problem = null;
                    return best;
                }
            }
            problem = reason;
            return null;
        }

        static bool Faces(Vector3 toward, ICollection<Vector3> fronts)
        {
            if (fronts.Count == 0)
                return true;
            foreach (Vector3 front in fronts)
            {
                if (Vector3.Dot(toward, front) > 0.7f)
                    return true;
            }
            return false;
        }

        static float FaceArea(WarningFace face)
        {
            float area = 0f;
            for (int i = 0; i + 2 < face.PlateUvs.Length; i += 3)
            {
                Vector2 a = face.PlateUvs[i + 1] - face.PlateUvs[i], b = face.PlateUvs[i + 2] - face.PlateUvs[i];
                area += Math.Abs(a.X * b.Y - a.Y * b.X) * 0.5f;
            }
            return area * Vector3.Cross(face.AxisU, face.AxisV).Length();
        }

        // Fills in what the sign lacks: a size, UVs or, without a turn, the one that puts it upright for down.
        static DynamicSignXml Measure(WarningFace face, DynamicSignXml sign, Vector3 down, int? turn, out string problem)
        {
            problem = null;
            float x0 = 0f, y0 = 0f, x1 = 1f, y1 = 1f;
            if (string.IsNullOrWhiteSpace(sign.Uv))
            {
                var min = new Vector2(float.MaxValue);
                var max = new Vector2(float.MinValue);
                foreach (Vector2 uv in face.PlateUvs)
                {
                    min = Vector2.Min(min, uv);
                    max = Vector2.Max(max, uv);
                }
                if (min.X < -EXPORT_UV_SLACK || min.Y < -EXPORT_UV_SLACK || max.X > 1f + EXPORT_UV_SLACK || max.Y > 1f + EXPORT_UV_SLACK)
                {
                    problem = "\"" + sign.Texture + "\" repeats or runs past its edges here. Look at the sign's face, and keep its UVs within 0 to 1.";
                    return null;
                }
                if (min.X >= EXPORT_UV_SLACK || min.Y >= EXPORT_UV_SLACK || max.X <= 1f - EXPORT_UV_SLACK || max.Y <= 1f - EXPORT_UV_SLACK)
                {
                    x0 = min.X;
                    y0 = min.Y;
                    x1 = max.X;
                    y1 = max.Y;
                    sign.Uv = ThirdPartySigns.FormatUv(x0, y0, x1, y1);
                }
            }
            else if (!ThirdPartySigns.TryReadUv(sign.Uv, out x0, out y0, out x1, out y1))
            {
                // The loader says what is wrong with it.
                x0 = y0 = 0f;
                x1 = y1 = 1f;
            }

            int turned = turn.HasValue ? turn.Value : TurnSeen(face, down);
            if (turned != 0 || turn.HasValue)
                sign.SetTurn(turned);
            float width = face.AxisU.Length() * (x1 - x0), height = face.AxisV.Length() * (y1 - y0);
            if (turned == 90 || turned == 270)
            {
                float swap = width;
                width = height;
                height = swap;
            }
            float scale = Math.Max(EXPORT_UNITS_PER_METER, EXPORT_LONG_SIDE / Math.Max(width, height));
            scale = Math.Max(scale, EXPORT_MIN_SIDE / Math.Min(width, height));
            scale = Math.Min(scale, EXPORT_MAX_SIDE / Math.Max(width, height));
            if (sign.Width > 0)
                scale = sign.Width / width;
            else if (sign.Height > 0)
                scale = sign.Height / height;
            if (sign.Width <= 0)
                sign.Width = (int)Math.Round(width * scale);
            if (sign.Height <= 0)
                sign.Height = (int)Math.Round(height * scale);
            return sign;
        }

        // Which way the texture runs down the sign: see WarningSignInfo.Unturn.
        static int TurnSeen(WarningFace face, Vector3 down)
        {
            // A sign lying flat has no up of its own.
            if (Math.Abs(Vector3.Dot(face.Toward, down)) > 0.9f)
                return 0;
            float u = Vector3.Dot(Vector3.Normalize(face.AxisU), down), v = Vector3.Dot(Vector3.Normalize(face.AxisV), down);
            if (Math.Abs(v) >= Math.Abs(u))
                return v >= 0f ? 0 : 180;
            return u > 0f ? 90 : 270;
        }

        static bool RayMeets(Vector3 from, Vector3 direction, Vector3 a, Vector3 b, Vector3 c, out float distance)
        {
            distance = 0f;
            Vector3 e1 = b - a, e2 = c - a, p = Vector3.Cross(direction, e2);
            float det = Vector3.Dot(e1, p);
            if (Math.Abs(det) < 1e-10f)
                return false;
            Vector3 s = from - a;
            float x = Vector3.Dot(s, p) / det;
            if (x < 0f || x > 1f)
                return false;
            Vector3 q = Vector3.Cross(s, e1);
            float y = Vector3.Dot(direction, q) / det;
            if (y < 0f || x + y > 1f)
                return false;
            distance = Vector3.Dot(e2, q) / det;
            return distance > 0f;
        }
    }
}
