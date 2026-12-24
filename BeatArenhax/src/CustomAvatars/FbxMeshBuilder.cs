using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using static BeatArenhax.CustomAvatars.Mat4d;

namespace BeatArenhax.CustomAvatars
{
    // FBX import, mesh stage: geometry, layers and skin weights, written into the document's buffer as
    // glTF accessors.
    internal sealed partial class FbxImporter
    {
        private void BuildMeshes()
        {
            foreach (long modelId in _modelOrder)
            {
                if (!_nodeIndex.TryGetValue(modelId, out int nodeIndex)) continue;
                if (!_geometryOf.TryGetValue(modelId, out long geometryId)) continue;
                FbxNode geometry = _geometries[geometryId];
                if (IsHelper(geometry.Text(1)) || IsHelper(_models[modelId].Text(1))) continue;
                if (geometry.Child("PolygonVertexIndex") == null || geometry.Child("Vertices") == null) continue;

                GltfDocument.Skin skin = null;
                double[] bake = null;
                if (_skinOf.TryGetValue(geometryId, out long skinId))
                {
                    skin = BuildSkin(skinId);
                    if (skin != null) bake = _globals[nodeIndex];
                }
                GltfDocument.Mesh mesh = BuildMesh(modelId, geometry, bake, skin, skinId);
                if (mesh == null || mesh.Primitives.Count == 0) continue;
                _doc.Nodes[nodeIndex].Mesh = _doc.Meshes.Count;
                _doc.Meshes.Add(mesh);
                if (skin != null)
                {
                    _doc.Nodes[nodeIndex].Skin = _doc.Skins.Count;
                    _doc.Skins.Add(skin);
                }
            }
        }

        // Bind-pose data for one skin deformer: the joints are the clusters' bones, in cluster order.
        // Cluster weights index into that same order.
        private GltfDocument.Skin BuildSkin(long skinId)
        {
            if (!_clustersOf.TryGetValue(skinId, out List<long> clusters)) return null;
            List<int> joints = [];
            List<float> inverse = [];
            foreach (long cluster in clusters)
            {
                if (!_boneOf.TryGetValue(cluster, out long bone) || !_nodeIndex.TryGetValue(bone, out int node)) continue;
                joints.Add(node);
                double[] link = _deformers[cluster].Child("TransformLink")?.Doubles() ?? [];
                double[] matrix = link.Length == 16 ? Invert(link) : Invert(_globals[node]);
                if (_mirrored) matrix = MirrorMatrix(matrix);
                foreach (double value in matrix) inverse.Add((float)value);
            }
            return joints.Count == 0 ? null : new GltfDocument.Skin { Joints = [.. joints], InverseBindMatrices = [.. inverse] };
        }

        private sealed class PrimitiveBuilder
        {
            internal readonly List<float> Positions = [];
            internal readonly List<float> Normals = [];
            internal readonly List<float> Uvs = [];
            internal readonly List<float> Joints = [];
            internal readonly List<float> Weights = [];
            internal readonly List<int> Indices = [];
            internal readonly Dictionary<(int, int, int), int> Lookup = [];
            internal int Material = -1;
        }

        private sealed class Layer
        {
            internal string Mapping = "";
            internal string Reference = "";
            internal double[] Data = [];
            internal int[] Index = [];
            internal int Components;

            // Index into Data (in elements, not components) for a polygon corner, or -1.
            internal int Resolve(int corner, int vertex, int polygon)
            {
                int slot = Mapping switch
                {
                    "ByPolygonVertex" => corner,
                    "ByVertice" or "ByVertex" => vertex,
                    "ByPolygon" => polygon,
                    "AllSame" => 0,
                    _ => -1,
                };
                return slot < 0 ? -1 : Reference is "IndexToDirect" or "Index" ? slot < Index.Length ? Index[slot] : -1 : slot;
            }
        }

        private static Layer ReadLayer(FbxNode geometry, string layerName, string dataName, string indexName, int components)
        {
            FbxNode layer = geometry.Child(layerName);
            FbxNode data = layer?.Child(dataName);
            return data == null
                ? null
                : new Layer
                {
                    Mapping = layer.Child("MappingInformationType")?.Text(0) ?? "",
                    Reference = layer.Child("ReferenceInformationType")?.Text(0) ?? "",
                    Data = data.Doubles(),
                    Index = indexName != null ? layer.Child(indexName)?.Ints() ?? [] : [],
                    Components = components,
                };
        }

        private GltfDocument.Mesh BuildMesh(long modelId, FbxNode geometry, double[] bake, GltfDocument.Skin skin, long skinId)
        {
            double[] vertices = geometry.Child("Vertices").Doubles();
            int[] polygonVertices = geometry.Child("PolygonVertexIndex").Ints();
            int vertexCount = vertices.Length / 3;
            if (vertexCount == 0 || polygonVertices.Length < 3) return null;

            Layer normals = ReadLayer(geometry, "LayerElementNormal", "Normals", "NormalsIndex", 3);
            Layer uvs = ReadLayer(geometry, "LayerElementUV", "UV", "UVIndex", 2);
            FbxNode materialLayer = geometry.Child("LayerElementMaterial");
            Layer materials = materialLayer == null ? null : new Layer
            {
                Mapping = materialLayer.Child("MappingInformationType")?.Text(0) ?? "",
                Reference = "Direct",
                Data = materialLayer.Child("Materials")?.Doubles() ?? [],
                Components = 1,
            };
            List<long> slots = _materialsOf.TryGetValue(modelId, out List<long> list) ? list : [];

            float[] jointData = null;
            float[] weightData = null;
            if (skin != null) SkinWeights(skinId, vertexCount, out jointData, out weightData);

            Dictionary<int, PrimitiveBuilder> builders = [];
            List<int> order = [];

            int corner = 0;
            int polygon = 0;
            int skipped = 0;
            List<(int Corner, int Vertex)> current = [];
            for (int i = 0; i < polygonVertices.Length; i++)
            {
                int raw = polygonVertices[i];
                bool last = raw < 0;
                int vertex = last ? ~raw : raw;
                current.Add((corner++, vertex));
                if (!last) continue;

                // A corner past the vertex list cannot be drawn; the whole polygon is dropped. Its
                // corners still count, so the layers of the following polygons stay aligned.
                bool inRange = true;
                foreach ((int Corner, int Vertex) in current)
                    if (Vertex >= vertexCount) { inRange = false; break; }
                if (!inRange) skipped++;

                int slot = 0;
                if (materials != null)
                {
                    int index = materials.Resolve(0, 0, polygon);
                    if (materials.Mapping == "ByPolygon" && index >= 0 && index < materials.Data.Length) slot = (int)materials.Data[index];
                    else if (materials.Data.Length > 0) slot = (int)materials.Data[0];
                }
                int material = -1;
                bool skip = !inRange;
                if (inRange && slot >= 0 && slot < slots.Count)
                {
                    material = Material(slots[slot]);
                    skip = material == -2;
                }
                if (!skip && current.Count >= 3)
                {
                    if (!builders.TryGetValue(slot, out PrimitiveBuilder builder))
                    {
                        builders[slot] = builder = new PrimitiveBuilder { Material = material };
                        order.Add(slot);
                    }
                    for (int k = 1; k + 1 < current.Count; k++)
                    {
                        int a = Emit(builder, current[0], polygon, vertices, normals, uvs, bake, jointData, weightData);
                        int b = Emit(builder, current[k], polygon, vertices, normals, uvs, bake, jointData, weightData);
                        int c = Emit(builder, current[k + 1], polygon, vertices, normals, uvs, bake, jointData, weightData);
                        builder.Indices.Add(a);
                        if (_mirrored) { builder.Indices.Add(c); builder.Indices.Add(b); }
                        else { builder.Indices.Add(b); builder.Indices.Add(c); }
                    }
                }
                current.Clear();
                polygon++;
            }
            if (skipped > 0)
                _doc.Warnings.Add($"FBX mesh '{geometry.Text(1)}': {skipped} polygon(s) with vertex indices past its {vertexCount} vertices skipped");

            GltfDocument.Mesh mesh = new() { Name = geometry.Text(1) };
            foreach (int slot in order)
            {
                PrimitiveBuilder builder = builders[slot];
                if (builder.Indices.Count == 0) continue;
                GltfDocument.Primitive primitive = new()
                {
                    Attributes = new Dictionary<string, int>(StringComparer.Ordinal)
                    {
                        ["POSITION"] = AddFloats(builder.Positions, "VEC3"),
                    },
                    Indices = AddIndices(builder.Indices),
                    Material = builder.Material,
                };
                if (normals != null) primitive.Attributes["NORMAL"] = AddFloats(builder.Normals, "VEC3");
                if (uvs != null) primitive.Attributes["TEXCOORD_0"] = AddFloats(builder.Uvs, "VEC2");
                if (jointData != null)
                {
                    primitive.Attributes["JOINTS_0"] = AddFloats(builder.Joints, "VEC4");
                    primitive.Attributes["WEIGHTS_0"] = AddFloats(builder.Weights, "VEC4");
                }
                mesh.Primitives.Add(primitive);
            }
            return mesh;
        }

        private int Emit(PrimitiveBuilder builder, (int Corner, int Vertex) corner, int polygon, double[] vertices,
            Layer normals, Layer uvs, double[] bake, float[] jointData, float[] weightData)
        {
            int normalIndex = normals?.Resolve(corner.Corner, corner.Vertex, polygon) ?? -1;
            int uvIndex = uvs?.Resolve(corner.Corner, corner.Vertex, polygon) ?? -1;
            (int, int, int) key = (corner.Vertex, normalIndex, uvIndex);
            if (builder.Lookup.TryGetValue(key, out int existing)) return existing;
            int index = builder.Lookup.Count;
            builder.Lookup[key] = index;

            int v = corner.Vertex * 3;
            double x = vertices[v], y = vertices[v + 1], z = vertices[v + 2];
            Transform(bake, ref x, ref y, ref z, true);
            if (_mirrored) x = -x;
            builder.Positions.Add((float)x);
            builder.Positions.Add((float)y);
            builder.Positions.Add((float)z);

            if (normals != null)
            {
                double nx = 0, ny = 1, nz = 0;
                if (normalIndex >= 0 && (normalIndex * 3) + 2 < normals.Data.Length)
                {
                    nx = normals.Data[normalIndex * 3];
                    ny = normals.Data[(normalIndex * 3) + 1];
                    nz = normals.Data[(normalIndex * 3) + 2];
                }
                Transform(bake, ref nx, ref ny, ref nz, false);
                if (_mirrored) nx = -nx;
                builder.Normals.Add((float)nx);
                builder.Normals.Add((float)ny);
                builder.Normals.Add((float)nz);
            }
            if (uvs != null)
            {
                double u = 0, w = 0;
                if (uvIndex >= 0 && (uvIndex * 2) + 1 < uvs.Data.Length)
                {
                    u = uvs.Data[uvIndex * 2];
                    w = uvs.Data[(uvIndex * 2) + 1];
                }
                builder.Uvs.Add((float)u);
                builder.Uvs.Add((float)(1 - w));
            }
            if (jointData != null)
            {
                int b = corner.Vertex * 4;
                for (int k = 0; k < 4; k++)
                {
                    builder.Joints.Add(jointData[b + k]);
                    builder.Weights.Add(weightData[b + k]);
                }
            }
            return index;
        }

        // Keeps the four strongest influences per vertex, normalised, indexed by position in the skin's
        // joint list (clusters whose bone was dropped are skipped so the numbering matches BuildSkin).
        private void SkinWeights(long skinId, int vertexCount, out float[] joints, out float[] weights)
        {
            joints = new float[vertexCount * 4];
            weights = new float[vertexCount * 4];
            int joint = 0;
            foreach (long cluster in _clustersOf[skinId])
            {
                if (!_boneOf.TryGetValue(cluster, out long bone) || !_nodeIndex.ContainsKey(bone)) continue;
                FbxNode node = _deformers[cluster];
                int[] indexes = node.Child("Indexes")?.Ints() ?? [];
                double[] values = node.Child("Weights")?.Doubles() ?? [];
                int count = Math.Min(indexes.Length, values.Length);
                for (int i = 0; i < count; i++)
                {
                    int vertex = indexes[i];
                    float weight = (float)values[i];
                    if (vertex < 0 || vertex >= vertexCount || weight <= 0f) continue;
                    int b = vertex * 4;
                    int weakest = 0;
                    for (int k = 1; k < 4; k++)
                        if (weights[b + k] < weights[b + weakest]) weakest = k;
                    if (weight <= weights[b + weakest]) continue;
                    weights[b + weakest] = weight;
                    joints[b + weakest] = joint;
                }
                joint++;
            }
            for (int v = 0; v < vertexCount; v++)
            {
                int b = v * 4;
                float total = weights[b] + weights[b + 1] + weights[b + 2] + weights[b + 3];
                if (total <= 0f) { weights[b] = 1f; continue; }
                for (int k = 0; k < 4; k++) weights[b + k] /= total;
            }
        }

        private int AddFloats(List<float> values, string type) => AddFloats(CollectionsMarshal.AsSpan(values), type);

        // Values go straight from the list into the buffer, in the machine's (little-endian) byte order.
        private int AddFloats(ReadOnlySpan<float> values, string type)
        {
            int components = type == "VEC4" ? 4 : type == "VEC3" ? 3 : 2;
            int offset = (int)_buffer.Length;
            ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(values);
            _buffer.Write(bytes);
            return AddAccessor(offset, bytes.Length, 5126, values.Length / components, type);
        }

        private int AddIndices(List<int> values)
        {
            int offset = (int)_buffer.Length;
            ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(values));
            _buffer.Write(bytes);
            return AddAccessor(offset, bytes.Length, 5125, values.Count, "SCALAR");
        }

        private int AddAccessor(int offset, int length, int componentType, int count, string type)
        {
            _doc.BufferViews.Add(new GltfDocument.BufferView { Buffer = 0, ByteOffset = offset, ByteLength = length });
            _doc.Accessors.Add(new GltfDocument.Accessor
            {
                BufferView = _doc.BufferViews.Count - 1,
                ComponentType = componentType,
                Count = count,
                Type = type,
            });
            return _doc.Accessors.Count - 1;
        }
    }
}
