using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace BeatArenhax.CustomAvatars
{
    // Read-only glTF 2.0 / GLB / VRM 0.0x reader. Only what is needed to rebuild a skinned character in
    // Unity: nodes, skins, meshes, materials, images and the VRM humanoid bone map. This never touches
    // Unity, so it runs on a worker thread.
    internal sealed class GltfDocument
    {
        internal sealed class Node
        {
            internal string Name = "";
            internal int[] Children = [];
            internal int Mesh = -1;
            internal int Skin = -1;
            internal float[] Translation;
            internal float[] Rotation;
            internal float[] Scale;
            internal int Parent = -1;
        }

        internal sealed class Skin
        {
            internal int[] Joints = [];
            internal float[] InverseBindMatrices;
        }

        internal sealed class Primitive
        {
            internal Dictionary<string, int> Attributes;
            internal int Indices = -1;
            internal int Material = -1;
            internal int Mode = 4;
        }

        internal sealed class Mesh
        {
            internal string Name = "";
            internal readonly List<Primitive> Primitives = [];
        }

        internal sealed class Material
        {
            internal string Name = "";
            internal int BaseColorImage = -1;
            internal float[] BaseColorFactor;
            internal float AlphaCutoff = 0.5f;
            internal bool DoubleSided;
            internal string AlphaMode = "OPAQUE";
            // KHR_materials_unlit: VRoid and most VRM tooling export flat toon materials this way. They
            // carry no lighting information, so they must not be lit or they read as flat white.
            internal bool Unlit;
            // A decal sheet rather than a picture: the game's toon shader paints the material colour
            // where the sheet is bright and hides it where the sheet is dark (the hair "angelring"
            // accessories). The texture has to be converted to white plus that coverage in alpha.
            internal bool DecalMask;
        }

        // An accessor plus the stride information needed to read it straight out of the buffer.
        internal sealed class Accessor
        {
            internal int BufferView = -1;
            internal int ByteOffset;
            internal int ComponentType = 5126;
            internal int Count;
            internal string Type = "";
            internal bool Normalized;

            internal int ComponentSize => ComponentType switch
            {
                5120 or 5121 => 1,
                5122 or 5123 => 2,
                5125 or 5126 => 4,
                _ => 0,
            };

            internal int ComponentCount => Type switch
            {
                "SCALAR" => 1,
                "VEC2" => 2,
                "VEC3" => 3,
                "VEC4" => 4,
                "MAT2" => 4,
                "MAT3" => 9,
                "MAT4" => 16,
                _ => 0,
            };
        }

        internal sealed class BufferView
        {
            internal int Buffer;
            internal int ByteOffset;
            internal int ByteLength;
            internal int ByteStride;
        }

        internal sealed class Image
        {
            internal string Name = "";
            internal string FilePath;
            internal byte[] Embedded;
        }

        internal readonly List<Node> Nodes = [];
        internal readonly List<Skin> Skins = [];
        internal readonly List<Mesh> Meshes = [];
        internal readonly List<Material> Materials = [];
        internal readonly List<Accessor> Accessors = [];
        internal readonly List<BufferView> BufferViews = [];
        internal readonly List<byte[]> Buffers = [];
        internal readonly List<Image> Images = [];
        internal readonly List<int> TextureImages = [];
        internal readonly Dictionary<string, int> NodeByName = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, int> VrmHumanBones = new(StringComparer.Ordinal);
        internal string Title = "";
        internal string SourcePath;
        // Problems that did not stop the model from loading (a missing buffer, a dropped primitive).
        internal readonly List<string> Warnings = [];

        private byte[] _glbBinary;

        internal static GltfDocument Load(string path)
        {
            byte[] file = File.ReadAllBytes(path);
            if (file.Length < 12) throw new InvalidDataException("File is too small to be a glTF or VRM model.");
            GltfDocument doc = new() { SourcePath = System.IO.Path.GetFullPath(path) };
            int jsonOffset;
            int jsonLength;
            if (file[0] == (byte)'g' && file[1] == (byte)'l' && file[2] == (byte)'T' && file[3] == (byte)'F')
            {
                uint version = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(4));
                if (version != 2) throw new InvalidDataException($"Unsupported GLB version {version}.");
                uint declared = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(8));
                if (declared != 0 && declared > file.Length) throw new InvalidDataException("GLB length header does not match the file.");
                if (file.Length < 20) throw new InvalidDataException("GLB header is corrupt.");
                // Lengths are unsigned 32-bit, so every bound is checked in long arithmetic.
                long declaredJson = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(12));
                jsonOffset = 20;
                if (declaredJson <= 0 || jsonOffset + declaredJson > file.Length) throw new InvalidDataException("GLB header is corrupt.");
                jsonLength = (int)declaredJson;
                long chunkEnd = jsonOffset + declaredJson;
                if (chunkEnd + 8 <= file.Length)
                {
                    long binLength = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan((int)chunkEnd));
                    long binOffset = chunkEnd + 8;
                    if (binLength > 0 && binOffset + binLength <= file.Length)
                        doc._glbBinary = file.AsSpan((int)binOffset, (int)binLength).ToArray();
                }
            }
            else
            {
                jsonOffset = file.Length > 3 && file[0] == 0xEF && file[1] == 0xBB && file[2] == 0xBF ? 3 : 0;
                jsonLength = file.Length - jsonOffset;
            }

            doc.Parse(file.AsMemory(jsonOffset, jsonLength), System.IO.Path.GetDirectoryName(doc.SourcePath));
            return doc;
        }

        // The GLB JSON chunk is space-padded to a 4-byte boundary; tolerate nulls from other writers.
        private void Parse(ReadOnlyMemory<byte> json, string directory)
        {
            ReadOnlySpan<byte> bytes = json.Span;
            int end = bytes.Length;
            while (end > 0 && (bytes[end - 1] is 0 or (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')) end--;
            using JsonDocument document = JsonDocument.Parse(json[..end]);
            JsonElement root = document.RootElement;

            if (root.TryGetProperty("buffers", out JsonElement buffers) && buffers.ValueKind == JsonValueKind.Array)
            {
                int index = 0;
                foreach (JsonElement buffer in buffers.EnumerateArray())
                {
                    Buffers.Add(LoadBuffer(buffer, index, directory, index == 0 ? _glbBinary : null));
                    index++;
                }
            }

            if (root.TryGetProperty("bufferViews", out JsonElement bufferViews) && bufferViews.ValueKind == JsonValueKind.Array)
                foreach (JsonElement view in bufferViews.EnumerateArray())
                    BufferViews.Add(new BufferView
                    {
                        Buffer = GetInt(view, "buffer"),
                        ByteOffset = GetInt(view, "byteOffset"),
                        ByteLength = GetInt(view, "byteLength"),
                        ByteStride = GetInt(view, "byteStride"),
                    });

            if (root.TryGetProperty("accessors", out JsonElement accessors) && accessors.ValueKind == JsonValueKind.Array)
                foreach (JsonElement accessor in accessors.EnumerateArray())
                    Accessors.Add(new Accessor
                    {
                        BufferView = GetInt(accessor, "bufferView", -1),
                        ByteOffset = GetInt(accessor, "byteOffset"),
                        ComponentType = GetInt(accessor, "componentType", 5126),
                        Count = GetInt(accessor, "count"),
                        Type = GetString(accessor, "type") ?? "",
                        Normalized = GetBool(accessor, "normalized"),
                    });

            if (root.TryGetProperty("images", out JsonElement images) && images.ValueKind == JsonValueKind.Array)
                foreach (JsonElement image in images.EnumerateArray())
                    Images.Add(LoadImage(image, directory));

            if (root.TryGetProperty("textures", out JsonElement textures) && textures.ValueKind == JsonValueKind.Array)
                foreach (JsonElement texture in textures.EnumerateArray())
                    TextureImages.Add(GetInt(texture, "source", -1));

            if (root.TryGetProperty("materials", out JsonElement materials) && materials.ValueKind == JsonValueKind.Array)
                foreach (JsonElement material in materials.EnumerateArray())
                    Materials.Add(ParseMaterial(material));

            if (root.TryGetProperty("meshes", out JsonElement meshes) && meshes.ValueKind == JsonValueKind.Array)
                foreach (JsonElement mesh in meshes.EnumerateArray())
                    Meshes.Add(ParseMesh(mesh));

            if (root.TryGetProperty("skins", out JsonElement skins) && skins.ValueKind == JsonValueKind.Array)
                foreach (JsonElement skin in skins.EnumerateArray())
                {
                    Skin parsed = new();
                    if (skin.TryGetProperty("joints", out JsonElement joints) && joints.ValueKind == JsonValueKind.Array)
                    {
                        List<int> list = [];
                        foreach (JsonElement joint in joints.EnumerateArray())
                            if (joint.ValueKind == JsonValueKind.Number && joint.TryGetInt32(out int value)) list.Add(value);
                        parsed.Joints = [.. list];
                    }
                    int inverse = GetInt(skin, "inverseBindMatrices", -1);
                    if (inverse >= 0 && inverse < Accessors.Count)
                        parsed.InverseBindMatrices = ReadFloats(inverse, out _);
                    Skins.Add(parsed);
                }

            if (root.TryGetProperty("nodes", out JsonElement nodes) && nodes.ValueKind == JsonValueKind.Array)
                foreach (JsonElement node in nodes.EnumerateArray())
                {
                    Node parsed = new()
                    {
                        Name = GetString(node, "name") ?? "",
                        Mesh = GetInt(node, "mesh", -1),
                        Skin = GetInt(node, "skin", -1),
                        Translation = GetFloats(node, "translation"),
                        Rotation = GetFloats(node, "rotation"),
                        Scale = GetFloats(node, "scale"),
                    };
                    if (node.TryGetProperty("children", out JsonElement children) && children.ValueKind == JsonValueKind.Array)
                    {
                        List<int> list = [];
                        foreach (JsonElement child in children.EnumerateArray())
                            if (child.ValueKind == JsonValueKind.Number && child.TryGetInt32(out int value)) list.Add(value);
                        parsed.Children = [.. list];
                    }
                    Nodes.Add(parsed);
                }

            for (int i = 0; i < Nodes.Count; i++)
                foreach (int child in Nodes[i].Children)
                    if (child >= 0 && child < Nodes.Count) Nodes[child].Parent = i;

            for (int i = 0; i < Nodes.Count; i++)
            {
                if (string.IsNullOrEmpty(Nodes[i].Name)) continue;
                _ = NodeByName.TryAdd(Nodes[i].Name, i);
            }

            Validate();
            ParseVrm(root);
        }

        // A buffer that cannot be read is left empty and reported; accessors into it then read nothing.
        private byte[] LoadBuffer(JsonElement buffer, int index, string directory, byte[] glbBinary)
        {
            string what = $"buffer {index}";
            string uri = GetString(buffer, "uri");
            if (string.IsNullOrEmpty(uri))
            {
                if (glbBinary == null) Warnings.Add(what + " has no data");
                return glbBinary ?? [];
            }
            if (uri.StartsWith("data:", StringComparison.Ordinal)) return DecodeDataUri(uri, what) ?? [];
            string file = ResolveFile(directory, uri, what);
            if (file == null) return [];
            try { return File.ReadAllBytes(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Warnings.Add($"{what} could not be read: {e.Message}");
                return [];
            }
        }

        // Images go through the same URI handling as buffers: a bad data URI or a missing file leaves the
        // image empty (the material falls back to its colour) and is reported, instead of failing the model.
        private Image LoadImage(JsonElement element, string directory)
        {
            Image image = new() { Name = GetString(element, "name") ?? "" };
            string uri = GetString(element, "uri");
            if (!string.IsNullOrEmpty(uri))
            {
                string what = $"image '{image.Name}'";
                if (uri.StartsWith("data:", StringComparison.Ordinal)) image.Embedded = DecodeDataUri(uri, what);
                else image.FilePath = ResolveFile(directory, uri, what);
            }
            else
            {
                int viewIndex = GetInt(element, "bufferView", -1);
                if (viewIndex >= 0 && viewIndex < BufferViews.Count)
                {
                    BufferView view = BufferViews[viewIndex];
                    if (view.Buffer >= 0 && view.Buffer < Buffers.Count)
                    {
                        byte[] buffer = Buffers[view.Buffer];
                        int start = view.ByteOffset;
                        int length = view.ByteLength;
                        if (buffer != null && start >= 0 && length > 0 && (long)start + length <= buffer.Length)
                            image.Embedded = buffer.AsSpan(start, length).ToArray();
                    }
                }
            }
            return image;
        }

        private byte[] DecodeDataUri(string uri, string what)
        {
            int comma = uri.IndexOf(',');
            if (comma <= 0)
            {
                Warnings.Add(what + " has a malformed data URI");
                return null;
            }
            try { return Convert.FromBase64String(uri[(comma + 1)..]); }
            catch (FormatException)
            {
                Warnings.Add(what + " has invalid base64 data");
                return null;
            }
        }

        private string ResolveFile(string directory, string uri, string what)
        {
            try
            {
                string file = ResolveRelative(directory, Uri.UnescapeDataString(uri));
                if (File.Exists(file)) return file;
                Warnings.Add($"{what}: file '{uri}' not found");
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException)
            {
                Warnings.Add($"{what}: invalid path '{uri}'");
            }
            return null;
        }

        private Material ParseMaterial(JsonElement material)
        {
            Material parsed = new() { Name = GetString(material, "name") ?? "" };
            if (material.TryGetProperty("pbrMetallicRoughness", out JsonElement pbr) && pbr.ValueKind == JsonValueKind.Object)
            {
                parsed.BaseColorFactor = GetFloats(pbr, "baseColorFactor");
                if (pbr.TryGetProperty("baseColorTexture", out JsonElement baseColor) && baseColor.ValueKind == JsonValueKind.Object)
                    parsed.BaseColorImage = ImageForTexture(GetInt(baseColor, "index", -1));
            }
            parsed.DoubleSided = GetBool(material, "doubleSided");
            string alpha = GetString(material, "alphaMode");
            if (!string.IsNullOrEmpty(alpha)) parsed.AlphaMode = alpha;
            parsed.AlphaCutoff = GetFloat(material, "alphaCutoff", 0.5f);
            parsed.Unlit = material.TryGetProperty("extensions", out JsonElement extensions)
                && extensions.ValueKind == JsonValueKind.Object
                && extensions.TryGetProperty("KHR_materials_unlit", out _);
            return parsed;
        }

        private Mesh ParseMesh(JsonElement mesh)
        {
            Mesh parsed = new() { Name = GetString(mesh, "name") ?? "" };
            if (!mesh.TryGetProperty("primitives", out JsonElement primitives) || primitives.ValueKind != JsonValueKind.Array)
                return parsed;
            foreach (JsonElement primitive in primitives.EnumerateArray())
            {
                Primitive parsedPrimitive = new()
                {
                    Indices = GetInt(primitive, "indices", -1),
                    Material = GetInt(primitive, "material", -1),
                    Mode = GetInt(primitive, "mode", 4),
                    Attributes = new Dictionary<string, int>(StringComparer.Ordinal),
                };
                if (primitive.TryGetProperty("attributes", out JsonElement attributes) && attributes.ValueKind == JsonValueKind.Object)
                    foreach (JsonProperty property in attributes.EnumerateObject())
                        if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt32(out int value))
                            parsedPrimitive.Attributes[property.Name] = value;
                parsed.Primitives.Add(parsedPrimitive);
            }
            return parsed;
        }

        private int ImageForTexture(int texture) => texture < 0 || texture >= TextureImages.Count ? -1 : TextureImages[texture];

        private void ParseVrm(JsonElement root)
        {
            if (!root.TryGetProperty("extensions", out JsonElement extensions) || extensions.ValueKind != JsonValueKind.Object)
                return;
            // VRM 0.x keeps the title in meta.title; VRM 1.0 (VRMC_vrm) uses meta.name. Both spellings are
            // read so either file names its model in the picker instead of falling back to the file name.
            if (extensions.TryGetProperty("VRMC_vrm", out JsonElement vrm1) && vrm1.ValueKind == JsonValueKind.Object
                && vrm1.TryGetProperty("meta", out JsonElement meta1) && meta1.ValueKind == JsonValueKind.Object)
                Title = (GetString(meta1, "name") ?? "").Trim();
            if (!extensions.TryGetProperty("VRM", out JsonElement vrm) || vrm.ValueKind != JsonValueKind.Object)
                return;
            if (vrm.TryGetProperty("meta", out JsonElement meta) && meta.ValueKind == JsonValueKind.Object)
            {
                string title = (GetString(meta, "title") ?? "").Trim();
                if (title.Length > 0) Title = title;
            }
            if (!vrm.TryGetProperty("humanoid", out JsonElement humanoid) || humanoid.ValueKind != JsonValueKind.Object)
                return;
            if (!humanoid.TryGetProperty("humanBones", out JsonElement bones) || bones.ValueKind != JsonValueKind.Array)
                return;
            foreach (JsonElement bone in bones.EnumerateArray())
            {
                string name = GetString(bone, "bone");
                int node = GetInt(bone, "node", -1);
                if (string.IsNullOrEmpty(name) || node < 0) continue;
                if (node >= Nodes.Count)
                {
                    Warnings.Add($"VRM bone '{name}' points at missing node {node}");
                    continue;
                }
                VrmHumanBones[name] = node;
            }
        }

        // ---- validation ----

        // Checks every cross-reference once, right after loading, so the rig never indexes past the end
        // of a list: node mesh/skin/parent links, skin joints, primitive materials and vertex indices.
        // What cannot be repaired is dropped and reported in Warnings. FbxImporter runs it as well.
        internal void Validate()
        {
            int nodeCount = Nodes.Count;
            BreakParentCycles();
            for (int i = 0; i < nodeCount; i++)
            {
                Node node = Nodes[i];
                // A node listed under several parents keeps the last one, which is also the one the
                // rig would have ended up with; children lists are made to agree with Parent.
                int kept = 0;
                foreach (int child in node.Children)
                    if (child >= 0 && child < nodeCount && Nodes[child].Parent == i) kept++;
                if (kept != node.Children.Length)
                {
                    int[] children = new int[kept];
                    kept = 0;
                    foreach (int child in node.Children)
                        if (child >= 0 && child < nodeCount && Nodes[child].Parent == i) children[kept++] = child;
                    node.Children = children;
                }
                if (node.Mesh < -1 || node.Mesh >= Meshes.Count)
                {
                    Warnings.Add($"node '{node.Name}' points at missing mesh {node.Mesh}");
                    node.Mesh = -1;
                }
                if (node.Skin < -1 || node.Skin >= Skins.Count)
                {
                    Warnings.Add($"node '{node.Name}' points at missing skin {node.Skin}");
                    node.Skin = -1;
                }
            }

            // Joints past the node list are replaced by the skin's first valid joint, which keeps the
            // JOINTS_0 numbering intact; a skin without any valid joint is not used at all.
            for (int s = 0; s < Skins.Count; s++)
            {
                Skin skin = Skins[s];
                int fallback = Array.FindIndex(skin.Joints, joint => joint >= 0 && joint < nodeCount);
                int replaced = 0;
                for (int j = 0; j < skin.Joints.Length; j++)
                {
                    if (skin.Joints[j] >= 0 && skin.Joints[j] < nodeCount) continue;
                    if (fallback >= 0) skin.Joints[j] = skin.Joints[fallback];
                    replaced++;
                }
                if (fallback < 0 && skin.Joints.Length > 0) skin.Joints = [];
                if (replaced > 0) Warnings.Add($"skin {s} has {replaced} joint(s) pointing at missing nodes");
            }
            foreach (Node node in Nodes)
                if (node.Skin >= 0 && Skins[node.Skin].Joints.Length == 0) node.Skin = -1;

            foreach (Mesh mesh in Meshes)
                for (int p = mesh.Primitives.Count - 1; p >= 0; p--)
                {
                    Primitive primitive = mesh.Primitives[p];
                    if (primitive.Material < -1 || primitive.Material >= Materials.Count) primitive.Material = -1;
                    if (primitive.Indices < 0 || primitive.Attributes == null
                        || !primitive.Attributes.TryGetValue("POSITION", out int position)) continue;
                    int[] indices = ReadIndices(primitive.Indices, out _);
                    if (indices == null) continue;
                    uint vertexCount = (uint)ReadableCount(position);
                    bool valid = true;
                    foreach (int index in indices)
                        if ((uint)index >= vertexCount) { valid = false; break; }
                    if (valid) continue;
                    Warnings.Add($"mesh '{mesh.Name}' primitive {p} dropped: vertex index past its {vertexCount} vertices");
                    mesh.Primitives.RemoveAt(p);
                }
        }

        // Cuts every parent chain that loops back on itself at the link that closes the loop, so walks
        // up the hierarchy always end.
        private void BreakParentCycles()
        {
            const byte Unknown = 0, OnPath = 1, Done = 2;
            byte[] state = new byte[Nodes.Count];
            List<int> path = [];
            for (int i = 0; i < Nodes.Count; i++)
            {
                int current = i;
                while (current >= 0 && state[current] == Unknown)
                {
                    state[current] = OnPath;
                    path.Add(current);
                    Node node = Nodes[current];
                    if (node.Parent >= Nodes.Count) node.Parent = -1;
                    int parent = node.Parent;
                    if (parent >= 0 && state[parent] == OnPath)
                    {
                        Warnings.Add($"node '{node.Name}' is its own ancestor; parent link removed");
                        node.Parent = -1;
                        break;
                    }
                    current = parent;
                }
                foreach (int visited in path) state[visited] = Done;
                path.Clear();
            }
        }

        // ---- accessor readers, all returning plain managed arrays ----

        // The accessor's bytes from its first element to the end of its view, the distance between
        // elements, the element size and how many whole elements that data really holds (at most the
        // declared count). Empty when the accessor cannot be read: a bad view or buffer, an unknown
        // type, or a stride smaller than one element.
        private ReadOnlySpan<byte> View(Accessor accessor, out int stride, out int elementSize, out int count)
        {
            stride = 0;
            count = 0;
            elementSize = accessor.ComponentCount * accessor.ComponentSize;
            if (elementSize <= 0 || accessor.Count <= 0) return default;
            if (accessor.BufferView < 0 || accessor.BufferView >= BufferViews.Count) return default;
            BufferView view = BufferViews[accessor.BufferView];
            if (view.Buffer < 0 || view.Buffer >= Buffers.Count) return default;
            byte[] buffer = Buffers[view.Buffer];
            if (buffer == null || buffer.Length == 0) return default;
            if (view.ByteStride > 0 && view.ByteStride < elementSize) return default;
            stride = view.ByteStride > 0 ? view.ByteStride : elementSize;
            long start = (long)view.ByteOffset + accessor.ByteOffset;
            long end = view.ByteLength > 0 ? (long)view.ByteOffset + view.ByteLength : buffer.Length;
            end = Math.Min(end, buffer.Length);
            if (start < 0 || start >= end) return default;
            ReadOnlySpan<byte> data = buffer.AsSpan((int)start, (int)(end - start));
            if (data.Length < elementSize) return default;
            long available = ((data.Length - elementSize) / stride) + 1;
            count = (int)Math.Min(accessor.Count, available);
            return data;
        }

        // Number of elements ReadFloats/ReadIndices would return, without reading them.
        internal int ReadableCount(int accessorIndex)
        {
            if (accessorIndex < 0 || accessorIndex >= Accessors.Count) return 0;
            _ = View(Accessors[accessorIndex], out _, out _, out int count);
            return count;
        }

        // `count` is the number of elements read; the array holds exactly count * components values.
        // A declared count larger than the buffer data is clamped to the data that is really there.
        internal float[] ReadFloats(int accessorIndex, out int count)
        {
            count = 0;
            if (accessorIndex < 0 || accessorIndex >= Accessors.Count) return null;
            Accessor accessor = Accessors[accessorIndex];
            ReadOnlySpan<byte> data = View(accessor, out int stride, out _, out int readable);
            if (data.IsEmpty || readable <= 0) return null;
            int components = accessor.ComponentCount;
            float[] values = new float[readable * components];
            for (int i = 0; i < readable; i++)
            {
                int row = i * stride;
                for (int c = 0; c < components; c++)
                    values[(i * components) + c] = ReadComponent(data, row + (c * accessor.ComponentSize), accessor);
            }
            count = readable;
            return values;
        }

        // Same clamping as ReadFloats; `count` equals the returned array's length.
        internal int[] ReadIndices(int accessorIndex, out int count)
        {
            count = 0;
            if (accessorIndex < 0 || accessorIndex >= Accessors.Count) return null;
            Accessor accessor = Accessors[accessorIndex];
            ReadOnlySpan<byte> data = View(accessor, out int stride, out _, out int readable);
            if (data.IsEmpty || readable <= 0) return null;
            int[] values = new int[readable];
            for (int i = 0; i < readable; i++)
            {
                int row = i * stride;
                values[i] = accessor.ComponentType switch
                {
                    5120 => (sbyte)data[row],
                    5121 => data[row],
                    5122 => BinaryPrimitives.ReadInt16LittleEndian(data[row..]),
                    5123 => BinaryPrimitives.ReadUInt16LittleEndian(data[row..]),
                    5125 => (int)BinaryPrimitives.ReadUInt32LittleEndian(data[row..]),
                    _ => 0,
                };
            }
            count = readable;
            return values;
        }

        private static float ReadComponent(ReadOnlySpan<byte> data, int offset, Accessor accessor)
        {
            switch (accessor.ComponentType)
            {
                case 5120:
                    {
                        float value = (sbyte)data[offset];
                        return accessor.Normalized ? Math.Max(value / 127f, -1f) : value;
                    }
                case 5121:
                    return accessor.Normalized ? data[offset] / 255f : data[offset];
                case 5122:
                    {
                        float value = BinaryPrimitives.ReadInt16LittleEndian(data[offset..]);
                        return accessor.Normalized ? Math.Max(value / 32767f, -1f) : value;
                    }
                case 5123:
                    {
                        float value = BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);
                        return accessor.Normalized ? value / 65535f : value;
                    }
                case 5125:
                    return BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]);
                default:
                    return BinaryPrimitives.ReadSingleLittleEndian(data[offset..]);
            }
        }

        private static string ResolveRelative(string directory, string uri)
        {
            string normalized = uri.Replace('/', System.IO.Path.DirectorySeparatorChar);
            return string.IsNullOrEmpty(directory) ? normalized : System.IO.Path.GetFullPath(System.IO.Path.Combine(directory, normalized));
        }

        private static string GetString(JsonElement element, string name) =>
            element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() : null;

        // Non-integer or out-of-range numbers ("1.5", "1e12") fall back instead of throwing.
        private static int GetInt(JsonElement element, string name, int fallback = 0) =>
            element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number
                && value.TryGetInt32(out int result) ? result : fallback;

        private static float GetFloat(JsonElement element, string name, float fallback = 0f) =>
            element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number
                && value.TryGetSingle(out float result) ? result : fallback;

        private static bool GetBool(JsonElement element, string name) =>
            element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.True;

        private static float[] GetFloats(JsonElement element, string name)
        {
            if (!element.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.Array
                || value.GetArrayLength() == 0)
                return null;
            float[] result = new float[value.GetArrayLength()];
            int index = 0;
            foreach (JsonElement item in value.EnumerateArray())
                result[index++] = item.ValueKind == JsonValueKind.Number && item.TryGetSingle(out float number) ? number : 0f;
            return result;
        }
    }
}
