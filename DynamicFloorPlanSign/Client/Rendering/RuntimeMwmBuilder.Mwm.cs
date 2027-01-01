using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Adk.Utils;
using Sandbox.ModAPI;
using VRage.Library.Utils;
using VRageMath;

namespace DynamicFloorPlanSign.Client.Rendering
{
    /// <summary>
    /// The MWM side of the sign models: the tag container, its streams and mesh parts, material descriptors, the use
    /// detector and outline section, half floats, and the generated files in local storage. The signs themselves are
    /// built in RuntimeMwmBuilder.Warning.cs.
    /// </summary>
    internal static partial class RuntimeMwmBuilder
    {
        const int INDEXED_TAG_VERSION = 1066002;
        const int READ_CHUNK_SIZE = 64 * 1024;

        const string DETECTOR_DUMMY_NAME = "detector_dynsign_text_1";

        const string HIGHLIGHT_SECTION_NAME = "DynSignTextArea_section_1";

        static readonly string[] GeneratedFilePatterns = { "*.mwm", "SignSprite_*.dds", "SignFontMask_*.dds" };

        // Part of the generated files' names. The renderer keeps models and textures by name after the world unloads and
        // asks for them while the next one loads, before they are written again; a texture that failed to load then
        // stays broken until the game restarts. A name of this session's own cannot have failed before.
        internal static string SessionStamp { get; private set; } = NewSessionStamp();

        static string NewSessionStamp()
        {
            return DateTime.UtcNow.Ticks.ToString("X");
        }

        sealed class TagEntry
        {
            public string Name;
            public int Offset;
            public byte[] Chunk;
            public int OffsetPatchPosition;
        }

        sealed class MeshPart
        {
            public int Header;
            public int OldHeader;
            public bool HasOldHeader;
            public int[] Indices;
            public bool HasMaterial;
            public string MaterialName;
            public byte[] MaterialDescriptor;
        }

        sealed class MwmContainer
        {
            public string DebugTag;
            public string[] DebugLines;
            public int Version;
            public readonly List<TagEntry> Tags = new List<TagEntry>();

            public TagEntry Find(string name)
            {
                for (int i = 0; i < Tags.Count; i++)
                    if (string.Equals(Tags[i].Name, name, StringComparison.Ordinal))
                        return Tags[i];
                return null;
            }
        }

        /// <summary>
        /// Small little-endian reader over a byte[] for the MWM structures we patch.
        /// It implements only the BinaryReader-compatible primitives needed by the indexed MWM tags we patch.
        /// </summary>
        sealed class ByteReader
        {
            readonly byte[] _data;
            int _position;

            public ByteReader(byte[] data)
            {
                if (data == null) throw new ArgumentNullException("data");
                _data = data;
            }

            public int Position => _position;
            public int Length => _data.Length;
            public int Remaining => _data.Length - _position;

            void Require(int count)
            {
                if (count < 0 || _position > _data.Length - count)
                    throw new InvalidOperationException("Unexpected end of in-memory MWM buffer.");
            }

            public byte ReadByte()
            {
                Require(1);
                return _data[_position++];
            }

            public bool ReadBoolean()
            {
                return ReadByte() != 0;
            }

            public int ReadInt32()
            {
                Require(4);
                int p = _position;
                _position += 4;
                return _data[p]
                    | (_data[p + 1] << 8)
                    | (_data[p + 2] << 16)
                    | (_data[p + 3] << 24);
            }

            public uint ReadUInt32()
            {
                Require(4);
                int p = _position;
                _position += 4;
                return (uint)(_data[p]
                    | (_data[p + 1] << 8)
                    | (_data[p + 2] << 16)
                    | (_data[p + 3] << 24));
            }

            public ulong ReadUInt64()
            {
                Require(8);
                int p = _position;
                _position += 8;
                return _data[p]
                    | ((ulong)_data[p + 1] << 8)
                    | ((ulong)_data[p + 2] << 16)
                    | ((ulong)_data[p + 3] << 24)
                    | ((ulong)_data[p + 4] << 32)
                    | ((ulong)_data[p + 5] << 40)
                    | ((ulong)_data[p + 6] << 48)
                    | ((ulong)_data[p + 7] << 56);
            }

            public string ReadString()
            {
                int byteCount = Read7BitEncodedInt();
                if (byteCount < 0)
                    throw new InvalidOperationException("Negative MWM string byte count.");
                Require(byteCount);
                string value = Encoding.UTF8.GetString(_data, _position, byteCount);
                _position += byteCount;
                return value;
            }

            int Read7BitEncodedInt()
            {
                int count = 0;
                int shift = 0;
                while (shift != 35)
                {
                    byte b = ReadByte();
                    count |= (b & 0x7F) << shift;
                    shift += 7;
                    if ((b & 0x80) == 0)
                        return count;
                }
                throw new FormatException("Invalid 7-bit encoded integer in MWM buffer.");
            }

            public byte[] ReadBytes(int count)
            {
                Require(count);
                byte[] result = new byte[count];
                if (count != 0)
                    Buffer.BlockCopy(_data, _position, result, 0, count);
                _position += count;
                return result;
            }

            public byte[] ReadRemainingBytes()
            {
                return ReadBytes(Remaining);
            }

            public void Skip(int count)
            {
                Require(count);
                _position += count;
            }
        }

        /// <summary>
        /// Resizable little-endian writer backed only by byte[]. Supports direct patching by array offset,
        /// which lets the builder rewrite indexed offsets without seeking.
        /// </summary>
        sealed class ByteWriter
        {
            byte[] _buffer;
            int _length;

            public ByteWriter(int initialCapacity = 256)
            {
                if (initialCapacity < 1) initialCapacity = 1;
                _buffer = new byte[initialCapacity];
            }

            public int Position => _length;

            void Ensure(int additional)
            {
                int required = _length + additional;
                if (required <= _buffer.Length)
                    return;

                int capacity = _buffer.Length;
                while (capacity < required)
                {
                    int next = capacity << 1;
                    if (next <= capacity)
                    {
                        capacity = required;
                        break;
                    }
                    capacity = next;
                }
                Array.Resize(ref _buffer, capacity);
            }

            public void Write(byte value)
            {
                Ensure(1);
                _buffer[_length++] = value;
            }

            public void Write(bool value)
            {
                Write((byte)(value ? 1 : 0));
            }

            public void Write(int value)
            {
                Ensure(4);
                _buffer[_length++] = (byte)value;
                _buffer[_length++] = (byte)(value >> 8);
                _buffer[_length++] = (byte)(value >> 16);
                _buffer[_length++] = (byte)(value >> 24);
            }

            public void Write(uint value)
            {
                Ensure(4);
                _buffer[_length++] = (byte)value;
                _buffer[_length++] = (byte)(value >> 8);
                _buffer[_length++] = (byte)(value >> 16);
                _buffer[_length++] = (byte)(value >> 24);
            }

            public void Write(float value)
            {
                // BitConverter is used only to encode one IEEE754 value into our byte[] writer;
                // no seekable stream object is used by the in-memory MWM codec.
                byte[] bytes = BitConverter.GetBytes(value);
                Write(bytes, 0, 4);
            }

            public void Write(ulong value)
            {
                Ensure(8);
                _buffer[_length++] = (byte)value;
                _buffer[_length++] = (byte)(value >> 8);
                _buffer[_length++] = (byte)(value >> 16);
                _buffer[_length++] = (byte)(value >> 24);
                _buffer[_length++] = (byte)(value >> 32);
                _buffer[_length++] = (byte)(value >> 40);
                _buffer[_length++] = (byte)(value >> 48);
                _buffer[_length++] = (byte)(value >> 56);
            }

            public void Write(string value)
            {
                if (value == null) throw new ArgumentNullException("value");
                byte[] bytes = Encoding.UTF8.GetBytes(value);
                Write7BitEncodedInt(bytes.Length);
                Write(bytes);
            }

            void Write7BitEncodedInt(int value)
            {
                uint v = (uint)value;
                while (v >= 0x80)
                {
                    Write((byte)(v | 0x80));
                    v >>= 7;
                }
                Write((byte)v);
            }

            public void Write(byte[] data)
            {
                if (data == null) throw new ArgumentNullException("data");
                Write(data, 0, data.Length);
            }

            public void Write(byte[] data, int offset, int count)
            {
                if (data == null) throw new ArgumentNullException("data");
                if (offset < 0 || count < 0 || offset > data.Length - count)
                    throw new ArgumentException();
                Ensure(count);
                if (count != 0)
                    Buffer.BlockCopy(data, offset, _buffer, _length, count);
                _length += count;
            }

            public void PatchInt32(int offset, int value)
            {
                if (offset < 0 || offset > _length - 4)
                    throw new ArgumentException("offset");
                _buffer[offset] = (byte)value;
                _buffer[offset + 1] = (byte)(value >> 8);
                _buffer[offset + 2] = (byte)(value >> 16);
                _buffer[offset + 3] = (byte)(value >> 24);
            }

            public byte[] ToArray()
            {
                byte[] result = new byte[_length];
                if (_length != 0)
                    Buffer.BlockCopy(_buffer, 0, result, 0, _length);
                return result;
            }
        }

        static Vector3 Unpack(ulong packed)
        {
            float x, y, z;
            ReadPosition(packed, out x, out y, out z);
            return new Vector3(x, y, z);
        }

        static void UnpackHalf2(uint packed, out float x, out float y)
        {
            x = HalfToFloat((ushort)(packed & 0xffff));
            y = HalfToFloat((ushort)(packed >> 16));
        }

        public static void ClearSessionCache(Type storageType)
        {
            ClearWarningCache();
            GlyphTextures.ClearSession();
            SessionStamp = NewSessionStamp();

            if (DynamicFloorPlanSignSession.Headless || MyAPIGateway.Utilities.GamePaths == null)
                return;

            // Do not trust only this session's in-memory list. Old game sessions, mod versions,
            // crashes, or disconnected clients may have left generated models behind. Scan this
            // mod's entire LocalStorage scope for them and delete every one.
            foreach (string pattern in GeneratedFilePatterns)
                foreach (string file in FindStorageFiles(pattern))
                    DeleteStorageFile(file, storageType);
        }

        static string[] FindStorageFiles(string pattern)
        {
            try
            {
                return PathUtils.GetFilesRecursively(GetLocalStorageRoot(), pattern) ?? new string[0];
            }
            catch (Exception e)
            {
                VRage.Utils.MyLog.Default.WriteLineAndConsole(
                    "[DynamicFloorPlanSign] failed to enumerate cached " + pattern + " files: " + e);
                return new string[0];
            }
        }

        static void DeleteStorageFile(string fullPath, Type storageType)
        {
            if (string.IsNullOrWhiteSpace(fullPath))
                return;
            string relativePath = MakeLocalStorageRelativePath(GetLocalStorageRoot(), fullPath);
            if (string.IsNullOrWhiteSpace(relativePath))
                return;

            try
            {
                MyAPIGateway.Utilities.DeleteFileInLocalStorage(relativePath, storageType);
            }
            catch (Exception e)
            {
                VRage.Utils.MyLog.Default.WriteLineAndConsole(
                    "[DynamicFloorPlanSign] failed to delete cached file '" + relativePath + "': " + e);
            }
        }

        static string GetLocalStorageRoot()
        {
            return Path.Combine(
                MyAPIGateway.Utilities.GamePaths.UserDataPath,
                "Storage",
                MyAPIGateway.Utilities.GamePaths.ModScopeName);
        }

        internal static string GetLocalStorageAbsolutePath(string fileName)
        {
            if (DynamicFloorPlanSignSession.Headless)
                return null;

            return Path.Combine(GetLocalStorageRoot(), fileName);
        }

        static string MakeLocalStorageRelativePath(string storageRoot, string fullPath)
        {
            if (string.IsNullOrEmpty(storageRoot) || string.IsNullOrEmpty(fullPath))
                return null;

            string root = PathUtils.Normalize(storageRoot);
            string path = PathUtils.Normalize(fullPath);

            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                return null;

            int start = root.Length;
            while (start < path.Length && (path[start] == '\\' || path[start] == '/'))
                start++;

            return start < path.Length ? path.Substring(start) : null;
        }

        internal static byte[] ReadAllBytes(BinaryReader reader)
        {
            byte[] result = new byte[READ_CHUNK_SIZE];
            int length = 0;

            while (true)
            {
                if (result.Length - length < READ_CHUNK_SIZE)
                {
                    int next = result.Length << 1;
                    if (next < result.Length + READ_CHUNK_SIZE)
                        next = result.Length + READ_CHUNK_SIZE;
                    Array.Resize(ref result, next);
                }

                int read = reader.Read(result, length, READ_CHUNK_SIZE);
                if (read <= 0)
                    break;
                length += read;
            }

            if (length != result.Length)
                Array.Resize(ref result, length);
            return result;
        }

        /// <summary>Adds the use-object dummy (a box: <paramref name="matrix"/> scales and places the unit cube).</summary>
        static void EnsureDetectorDummy(MwmContainer model, float[] matrix)
        {
            TagEntry dummies = model.Find("Dummies");
            if (dummies == null)
            {
                int maxOffset = 0;
                for (int i = 0; i < model.Tags.Count; i++)
                    if (model.Tags[i].Offset > maxOffset)
                        maxOffset = model.Tags[i].Offset;

                dummies = new TagEntry
                {
                    Name = "Dummies",
                    Offset = maxOffset + 1,
                    Chunk = BuildDetectorOnlyDummiesChunk(matrix)
                };
                model.Tags.Add(dummies);
                return;
            }

            if (ContainsAscii(dummies.Chunk, DETECTOR_DUMMY_NAME))
                return;

            ByteReader r = new ByteReader(dummies.Chunk);
            if (!string.Equals(r.ReadString(), "Dummies", StringComparison.Ordinal))
                throw new InvalidOperationException("Unexpected Dummies payload.");

            int oldCount = r.ReadInt32();
            int oldEntriesOffset = r.Position;

            ByteWriter w = new ByteWriter(dummies.Chunk.Length + 192);
            w.Write("Dummies");
            w.Write(oldCount + 1);
            w.Write(dummies.Chunk, oldEntriesOffset, dummies.Chunk.Length - oldEntriesOffset);
            WriteDetectorDummy(w, matrix);
            dummies.Chunk = w.ToArray();
        }

        static byte[] BuildDetectorOnlyDummiesChunk(float[] matrix)
        {
            ByteWriter w = new ByteWriter(192);
            w.Write("Dummies");
            w.Write(1);
            WriteDetectorDummy(w, matrix);
            return w.ToArray();
        }

        static void WriteDetectorDummy(ByteWriter w, float[] matrix)
        {
            w.Write(DETECTOR_DUMMY_NAME);
            for (int i = 0; i < matrix.Length; i++)
                w.Write(matrix[i]);

            // Match the modern UseObject highlight path: MyCharacterDetectorComponent looks for
            // dummy.CustomData["highlight"], then resolves that value through the model's Sections tag.
            w.Write(5);
            w.Write("UserProperties");
            w.Write(string.Empty);
            w.Write("IsNull");
            w.Write("True");
            w.Write("highlight");
            w.Write(HIGHLIGHT_SECTION_NAME);
            w.Write("DefaultAttributeIndex");
            w.Write("0");
            w.Write("InheritType");
            w.Write("1");
        }

        /// <summary>Adds the section the use object outlines: the first indices of <paramref name="materialName"/>'s part.</summary>
        static void EnsureHighlightSection(MwmContainer model, int signMaterialIndexCount, string materialName)
        {
            if (signMaterialIndexCount <= 0)
                throw new InvalidOperationException(materialName + " mesh part contains no indices.");

            TagEntry sections = model.Find("Sections");
            if (sections == null)
            {
                int maxOffset = 0;
                for (int i = 0; i < model.Tags.Count; i++)
                    if (model.Tags[i].Offset > maxOffset)
                        maxOffset = model.Tags[i].Offset;

                sections = new TagEntry
                {
                    Name = "Sections",
                    Offset = maxOffset + 1,
                    Chunk = BuildHighlightSectionsChunk(signMaterialIndexCount, materialName)
                };
                model.Tags.Add(sections);
                return;
            }

            if (ContainsAscii(sections.Chunk, HIGHLIGHT_SECTION_NAME))
                return;

            ByteReader r = new ByteReader(sections.Chunk);
            if (!string.Equals(r.ReadString(), "Sections", StringComparison.Ordinal))
                throw new InvalidOperationException("Unexpected Sections payload.");

            int oldCount = r.ReadInt32();
            int oldEntriesOffset = r.Position;

            ByteWriter w = new ByteWriter(sections.Chunk.Length + 128);
            w.Write("Sections");
            w.Write(oldCount + 1);
            w.Write(sections.Chunk, oldEntriesOffset, sections.Chunk.Length - oldEntriesOffset);
            WriteHighlightSection(w, signMaterialIndexCount, materialName);
            sections.Chunk = w.ToArray();
        }

        static byte[] BuildHighlightSectionsChunk(int signMaterialIndexCount, string materialName)
        {
            ByteWriter w = new ByteWriter(128);
            w.Write("Sections");
            w.Write(1);
            WriteHighlightSection(w, signMaterialIndexCount, materialName);
            return w.ToArray();
        }

        static void WriteHighlightSection(ByteWriter w, int signMaterialIndexCount, string materialName)
        {
            w.Write(HIGHLIGHT_SECTION_NAME);
            w.Write(1);
            w.Write(materialName);
            w.Write(0);
            w.Write(signMaterialIndexCount);
        }

        static int GetMaterialIndexCount(byte[] meshPartsChunk, int version, string materialName)
        {
            List<MeshPart> parts = ParseMeshParts(meshPartsChunk, version);
            for (int i = 0; i < parts.Count; i++)
            {
                if (string.Equals(parts[i].MaterialName, materialName, StringComparison.OrdinalIgnoreCase))
                    return parts[i].Indices.Length;
            }

            throw new InvalidOperationException("Mesh part was not found for material: " + materialName);
        }

        static bool ContainsAscii(byte[] data, string text)
        {
            if (data == null || text == null || text.Length == 0)
                return false;

            byte[] needle = Encoding.UTF8.GetBytes(text);
            if (needle.Length > data.Length)
                return false;

            for (int i = 0; i <= data.Length - needle.Length; i++)
            {
                int j = 0;
                while (j < needle.Length && data[i + j] == needle[j])
                    j++;
                if (j == needle.Length)
                    return true;
            }
            return false;
        }

        static TagEntry Required(MwmContainer model, string name)
        {
            TagEntry tag = model.Find(name);
            if (tag == null)
                throw new InvalidOperationException("Template missing required MWM tag: " + name);
            return tag;
        }

        static MwmContainer ParseContainer(byte[] bytes)
        {
            MwmContainer result = new MwmContainer();
            ByteReader reader = new ByteReader(bytes);

            result.DebugTag = reader.ReadString();
            if (!string.Equals(result.DebugTag, "Debug", StringComparison.Ordinal))
                throw new InvalidOperationException("Unexpected MWM header.");

            int debugCount = reader.ReadInt32();
            result.DebugLines = new string[debugCount];
            for (int i = 0; i < debugCount; i++)
            {
                result.DebugLines[i] = reader.ReadString();
                if (result.DebugLines[i].StartsWith("Version:", StringComparison.Ordinal))
                    int.TryParse(result.DebugLines[i].Substring("Version:".Length), out result.Version);
            }

            int tagCount = reader.ReadInt32();
            for (int i = 0; i < tagCount; i++)
            {
                TagEntry tag = new TagEntry();
                tag.Name = reader.ReadString();
                tag.Offset = reader.ReadInt32();
                result.Tags.Add(tag);
            }

            List<TagEntry> physical = new List<TagEntry>(result.Tags);
            physical.Sort(delegate(TagEntry a, TagEntry b) { return a.Offset.CompareTo(b.Offset); });
            for (int i = 0; i < physical.Count; i++)
            {
                int start = physical[i].Offset;
                int end = i + 1 < physical.Count ? physical[i + 1].Offset : bytes.Length;
                if (start < 0 || end < start || end > bytes.Length)
                    throw new InvalidOperationException("Invalid MWM tag offsets.");
                byte[] chunk = new byte[end - start];
                Buffer.BlockCopy(bytes, start, chunk, 0, chunk.Length);
                physical[i].Chunk = chunk;
            }

            return result;
        }

        static byte[] RebuildContainer(MwmContainer model)
        {
            ByteWriter writer = new ByteWriter();
            writer.Write(model.DebugTag);
            writer.Write(model.DebugLines.Length);
            for (int i = 0; i < model.DebugLines.Length; i++)
                writer.Write(model.DebugLines[i]);

            writer.Write(model.Tags.Count);
            for (int i = 0; i < model.Tags.Count; i++)
            {
                writer.Write(model.Tags[i].Name);
                model.Tags[i].OffsetPatchPosition = writer.Position;
                writer.Write(0);
            }

            List<TagEntry> physical = new List<TagEntry>(model.Tags);
            physical.Sort(delegate(TagEntry a, TagEntry b) { return a.Offset.CompareTo(b.Offset); });
            Dictionary<string, int> newOffsets = new Dictionary<string, int>(StringComparer.Ordinal);

            for (int i = 0; i < physical.Count; i++)
            {
                newOffsets[physical[i].Name] = writer.Position;
                writer.Write(physical[i].Chunk);
            }

            for (int i = 0; i < model.Tags.Count; i++)
                writer.PatchInt32(model.Tags[i].OffsetPatchPosition, newOffsets[model.Tags[i].Name]);

            return writer.ToArray();
        }

        static ulong[] ReadUInt64Stream(byte[] chunk, string expectedTag, out int count)
        {
            ByteReader r = new ByteReader(chunk);
            if (r.ReadString() != expectedTag)
                throw new InvalidOperationException("Unexpected tag payload: " + expectedTag);
            count = r.ReadInt32();
            ulong[] values = new ulong[count];
            for (int i = 0; i < count; i++)
                values[i] = r.ReadUInt64();
            return values;
        }

        static uint[] ReadUInt32Stream(byte[] chunk, string expectedTag, out int count)
        {
            ByteReader r = new ByteReader(chunk);
            if (r.ReadString() != expectedTag)
                throw new InvalidOperationException("Unexpected tag payload: " + expectedTag);
            count = r.ReadInt32();
            uint[] values = new uint[count];
            for (int i = 0; i < count; i++)
                values[i] = r.ReadUInt32();
            return values;
        }

        static void ReadPosition(ulong packed, out float x, out float y, out float z)
        {
            float scale = PositionScale(packed);
            x = HalfToFloat((ushort)(packed & 0xffff)) * scale;
            y = HalfToFloat((ushort)((packed >> 16) & 0xffff)) * scale;
            z = HalfToFloat((ushort)((packed >> 32) & 0xffff)) * scale;
        }

        // The game stores a position divided by the whole meters of its largest coordinate, and that divisor as w
        // (VRage.Import.PositionPacker): 1 on every model that stays within two meters of its center.
        static float PositionScale(ulong packed)
        {
            float w = HalfToFloat((ushort)(packed >> 48));
            return w > 0f ? w : 1f;
        }

        // With the source vertex's scale, not the position's own: both then round their depth alike, so the thin steps
        // between the layers and the face hold.
        static void WritePosition(ByteWriter w, float x, float y, float z, ulong source)
        {
            float scale = PositionScale(source);
            ulong packed = source & 0xffff000000000000UL;
            packed |= FloatToHalf(x / scale);
            packed |= (ulong)FloatToHalf(y / scale) << 16;
            packed |= (ulong)FloatToHalf(z / scale) << 32;
            w.Write(packed);
        }

        /// <summary>
        /// A copy of <paramref name="descriptor"/> named <paramref name="materialName"/>, with <paramref name="textures"/>
        /// set and, when <paramref name="technique"/> is given, that technique in place of the source's. The source's
        /// technique decides whether the alphamask is sampled at all: MESH ignores it, ALPHA_MASKED cuts by it.
        /// </summary>
        static byte[] CloneMaterialDescriptor(byte[] descriptor, int version, string materialName,
            Dictionary<string, string> textures, string technique = null)
        {
            if (version < 1052002)
                throw new InvalidOperationException("Template material descriptor predates texture dictionaries.");

            ByteReader r = new ByteReader(descriptor);
            r.ReadString(); // original material name
            int count = r.ReadInt32();
            List<KeyValuePair<string, string>> entries = new List<KeyValuePair<string, string>>(count + textures.Count);
            for (int i = 0; i < count; i++)
            {
                string key = r.ReadString();
                string value = r.ReadString();
                if (!textures.ContainsKey(key))
                    entries.Add(new KeyValuePair<string, string>(key, value));
            }
            foreach (KeyValuePair<string, string> texture in textures)
                entries.Add(texture);

            ByteWriter w = new ByteWriter(descriptor.Length + 512);
            w.Write(materialName);
            w.Write(entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                w.Write(entries[i].Key);
                w.Write(entries[i].Value);
            }

            if (technique == null)
            {
                w.Write(r.ReadRemainingBytes());
                return w.ToArray();
            }

            // What follows the textures: the user data dictionary, the pre-1157001 color block, then the technique
            // (and, for GLASS only, its glass materials, which are dropped along with the GLASS technique).
            int tailStart = r.Position;
            if (version >= 1068001)
                SkipStringDictionary(r);
            if (version < 1157001)
                r.Skip(7 * 4);
            int techniqueStart = r.Position;
            r.ReadString();
            w.Write(descriptor, tailStart, techniqueStart - tailStart);
            w.Write(technique);
            return w.ToArray();
        }

        static List<MeshPart> ParseMeshParts(byte[] chunk, int version)
        {
            List<MeshPart> parts = new List<MeshPart>();
            ByteReader r = new ByteReader(chunk);
            if (r.ReadString() != "MeshParts")
                throw new InvalidOperationException("Unexpected MeshParts payload.");

            int count = r.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                MeshPart p = new MeshPart();
                p.Header = r.ReadInt32();
                if (version < 1052001)
                {
                    p.HasOldHeader = true;
                    p.OldHeader = r.ReadInt32();
                }

                int indexCount = r.ReadInt32();
                p.Indices = new int[indexCount];
                for (int j = 0; j < indexCount; j++)
                    p.Indices[j] = r.ReadInt32();
                p.HasMaterial = r.ReadBoolean();
                if (p.HasMaterial)
                {
                    int start = r.Position;
                    p.MaterialName = ReadMaterialDescriptor(r, version);
                    int end = r.Position;
                    p.MaterialDescriptor = new byte[end - start];
                    Buffer.BlockCopy(chunk, start, p.MaterialDescriptor, 0, p.MaterialDescriptor.Length);
                }
                parts.Add(p);
            }
            return parts;
        }

        static string ReadMaterialDescriptor(ByteReader reader, int version)
        {
            string materialName = reader.ReadString();
            if (version < 1052002)
            {
                reader.ReadString();
                reader.ReadString();
            }
            else
            {
                SkipStringDictionary(reader);
            }

            if (version >= 1068001)
                SkipStringDictionary(reader);

            if (version < 1157001)
                reader.Skip(7 * 4);

            string technique = version < 1052001 ? reader.ReadInt32().ToString() : reader.ReadString();
            if (technique == "GLASS")
            {
                if (version >= 1043001)
                {
                    reader.ReadString();
                    reader.ReadString();
                    reader.ReadBoolean();
                }
                else
                {
                    reader.Skip(4 * 4);
                }
            }
            return materialName;
        }

        static void SkipStringDictionary(ByteReader reader)
        {
            int count = reader.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                reader.ReadString();
                reader.ReadString();
            }
        }

        static byte[] PatchModelInfo(byte[] chunk, int triangleCount, int vertexCount)
        {
            ByteReader r = new ByteReader(chunk);
            if (r.ReadString() != "ModelInfo")
                return chunk;

            r.ReadInt32(); // old triangle count
            r.ReadInt32(); // old vertex count
            byte[] tail = r.ReadRemainingBytes();

            ByteWriter w = new ByteWriter(chunk.Length);
            w.Write("ModelInfo");
            w.Write(triangleCount);
            w.Write(vertexCount);
            w.Write(tail);
            return w.ToArray();
        }

        // The game's ray tests (the use key's among them) find triangles through this prebuilt tree, which names them by
        // their place in the mesh parts: moved triangles must be renamed in it, or rays pass through the sign.
        static void RemapModelBvh(MwmContainer model, int[] movedTriangles)
        {
            TagEntry tag = model.Find("ModelBvh");
            if (tag == null)
                return;
            var r = new ByteReader(tag.Chunk);
            var w = new ByteWriter(tag.Chunk.Length);
            w.Write(r.ReadString());
            int length = r.ReadInt32();
            w.Write(length);
            if (length > 0)
            {
                int nodes = r.ReadInt32();
                w.Write(nodes);
                // Bounds and quantization: three vectors.
                w.Write(r.ReadBytes(9 * 4));
                for (int i = 0; i < nodes; i++)
                {
                    int size = r.ReadInt32();
                    w.Write(size);
                    for (int j = 0; j < size; j++)
                    {
                        // Negative: not a triangle but the distance to the next branch.
                        int triangle = r.ReadInt32();
                        w.Write(triangle >= 0 && triangle < movedTriangles.Length ? movedTriangles[triangle] : triangle);
                    }
                    // The node's quantized box: six ushorts.
                    w.Write(r.ReadBytes(6 * 2));
                }
            }
            w.Write(r.ReadRemainingBytes());
            tag.Chunk = w.ToArray();
        }

        static void SetLods(MwmContainer model, byte[] chunk)
        {
            TagEntry lods = model.Find("LODs");
            if (lods == null)
            {
                int maxOffset = 0;
                foreach (TagEntry tag in model.Tags)
                    maxOffset = Math.Max(maxOffset, tag.Offset);
                lods = new TagEntry { Name = "LODs", Offset = maxOffset + 1 };
                model.Tags.Add(lods);
            }
            lods.Chunk = chunk;
        }

        static byte[] BuildEmptyLodsChunk()
        {
            ByteWriter w = new ByteWriter(16);
            w.Write("LODs");
            w.Write(0);
            return w.ToArray();
        }

        static uint PackHalf2(float x, float y)
        {
            return FloatToHalf(x) | ((uint)FloatToHalf(y) << 16);
        }

        static float HalfToFloat(ushort value)
        {
            uint sign = (uint)(value & 0x8000) << 16;
            int exponent = (value >> 10) & 0x1f;
            uint mantissa = (uint)value & 0x3ff;
            uint bits;

            if (exponent == 0)
            {
                if (mantissa == 0)
                {
                    bits = sign;
                }
                else
                {
                    int e = -14;
                    while ((mantissa & 0x400) == 0)
                    {
                        mantissa <<= 1;
                        e--;
                    }
                    mantissa &= 0x3ff;
                    bits = sign | (uint)((e + 127) << 23) | (mantissa << 13);
                }
            }
            else if (exponent == 31)
            {
                bits = sign | 0x7f800000u | (mantissa << 13);
            }
            else
            {
                bits = sign | (uint)((exponent - 15 + 127) << 23) | (mantissa << 13);
            }

            return BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);
        }

        static ushort FloatToHalf(float value)
        {
            uint f = BitConverter.ToUInt32(BitConverter.GetBytes(value), 0);
            uint sign = (f >> 16) & 0x8000u;
            uint mantissa = f & 0x007fffffu;
            int exponent = (int)((f >> 23) & 0xffu) - 127 + 15;

            if (exponent <= 0)
            {
                if (exponent < -10) return (ushort)sign;
                mantissa = (mantissa | 0x00800000u) >> (1 - exponent);
                if ((mantissa & 0x00001000u) != 0) mantissa += 0x00002000u;
                return (ushort)(sign | (mantissa >> 13));
            }

            if (exponent >= 31)
                return (ushort)(sign | 0x7c00u);

            if ((mantissa & 0x00001000u) != 0)
            {
                mantissa += 0x00002000u;
                if ((mantissa & 0x00800000u) != 0)
                {
                    mantissa = 0;
                    exponent++;
                    if (exponent >= 31) return (ushort)(sign | 0x7c00u);
                }
            }

            return (ushort)(sign | ((uint)exponent << 10) | (mantissa >> 13));
        }

        internal static uint Fnv1A(string value)
        {
            const uint offset = 2166136261u;
            const uint prime = 16777619u;
            uint hash = offset;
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
    }
}
