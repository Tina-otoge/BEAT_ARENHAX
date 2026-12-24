using System;
using System.Collections.Generic;
using UnityEngine;

namespace BeatArenhax.CustomAvatars
{
    // Builds the model's meshes, skins and materials from the parsed document.
    internal sealed partial class CustomAvatarRig
    {
        // glTF is right-handed and Unity is left-handed, so the model has to be mirrored across Z on the
        // way in: positions and normals negate z, rotations negate x and y, triangle winding reverses and
        // bind poses are conjugated by the same flip. Without this the model is a mirror image of the
        // original (its humanoid-left arm stands on the right of the body), which is what made the hands
        // come out swapped and the palms inverted.
        private static Vector3 FlipZ(Vector3 value) => new(value.x, value.y, -value.z);

        private static void ApplyLocal(GltfDocument.Node node, Transform transform)
        {
            transform.localPosition = FlipZ(ToVector(node.Translation, Vector3.zero));
            // glTF rotations are (x, y, z, w); mirroring across Z negates the x and y components.
            float[] rotation = node.Rotation;
            transform.localRotation = rotation != null && rotation.Length >= 4
                ? new Quaternion(-rotation[0], -rotation[1], rotation[2], rotation[3])
                : Quaternion.identity;
            transform.localScale = ToVector(node.Scale, Vector3.one);
        }

        private static Vector3 ToVector(float[] values, Vector3 fallback) =>
            values != null && values.Length >= 3 ? new Vector3(values[0], values[1], values[2]) : fallback;

        private void BuildMeshes(GltfDocument document, Transform[] nodeTransforms, string modelPath)
        {
            List<(GltfDocument.Mesh Mesh, int Node)> renderNodes = [];
            for (int i = 0; i < document.Nodes.Count; i++)
                if (document.Nodes[i].Mesh >= 0 && document.Nodes[i].Mesh < document.Meshes.Count
                    && nodeTransforms[i] != null)
                    renderNodes.Add((document.Meshes[document.Nodes[i].Mesh], i));

            Dictionary<int, Material> materialCache = [];
            // Materials often share one image (a body atlas used by several slots), so each image is
            // decoded and uploaded once per rig.
            Dictionary<(int Image, bool Decal), Texture2D> textureCache = [];
            foreach ((GltfDocument.Mesh mesh, int nodeIndex) in renderNodes)
            {
                if (mesh.Primitives.Count == 0) continue;
                GltfDocument.Node node = document.Nodes[nodeIndex];
                GltfDocument.Skin skin = node.Skin >= 0 && node.Skin < document.Skins.Count ? document.Skins[node.Skin] : null;
                foreach (GltfDocument.Primitive primitive in mesh.Primitives)
                {
                    if (primitive.Mode != 4) continue; // triangles only
                    Mesh built = BuildMesh(document, primitive, skin != null ? skin.Joints.Length : 0,
                        out BoneWeight[] builtWeights, out int[] builtIndices);
                    if (built == null) continue;
                    Owned.Add(built);
                    // Skinned meshes are authored in model space: per spec the mesh node's own transform
                    // is ignored, and the inverse bind matrices are relative to that same model space.
                    // Parenting the renderer to the rig root with an identity local transform makes
                    // renderer space and model space identical, so the glTF bindposes transfer as-is.
                    GameObject obj = new(mesh.Name.Length > 0 ? mesh.Name : "mesh_" + nodeIndex);
                    obj.transform.SetParent(skin != null ? Root.transform : nodeTransforms[nodeIndex], false);
                    obj.transform.localPosition = Vector3.zero;
                    obj.transform.localRotation = Quaternion.identity;
                    obj.transform.localScale = Vector3.one;
                    Material material = ResolveMaterial(document, primitive.Material, modelPath, materialCache, textureCache);
                    if (skin != null)
                    {
                        SkinnedMeshRenderer renderer = AttachSkinnedRenderer(obj, built, material, skin, nodeTransforms);
                        if (builtWeights != null)
                            _skinnedParts.Add(new SkinnedPart { Renderer = renderer, Mesh = built, Weights = builtWeights, Indices = builtIndices });
                    }
                    else
                    {
                        // Unskinned parts (rip models often leave eyes and lash cards that way) would
                        // otherwise stand still while the skeleton animates. Hanging them under the
                        // nearest bone makes them follow the head or hand they belong to.
                        Transform anchor = NearestBoneTransform(document, nodeIndex, primitive, nodeTransforms);
                        if (anchor != null)
                        {
                            Vector3 position = nodeTransforms[nodeIndex].position;
                            Quaternion rotation = nodeTransforms[nodeIndex].rotation;
                            obj.transform.SetParent(anchor, true);
                            obj.transform.SetPositionAndRotation(position, rotation);
                        }
                        _ = obj.AddComponent<MeshFilter>().sharedMesh = built;
                        _ = obj.AddComponent<MeshRenderer>().sharedMaterial = material;
                    }
                }
            }
        }

        // Picks the skeleton node whose rest position is nearest the middle of an unskinned mesh, so the
        // part can hang under the bone it visually belongs to (eyes under the head, a spare prop under
        // the hand). Returns null when the mesh has no usable vertices.
        private Transform NearestBoneTransform(GltfDocument document, int nodeIndex, GltfDocument.Primitive primitive, Transform[] nodeTransforms)
        {
            if (primitive.Attributes == null || !primitive.Attributes.TryGetValue("POSITION", out int accessor)) return null;
            float[] positions = document.ReadFloats(accessor, out int count);
            if (positions == null) return null;
            count = Math.Min(count, positions.Length / 3);
            if (count <= 0) return null;
            Vector3 centre = Vector3.zero;
            for (int i = 0; i < count; i++) centre += new Vector3(positions[i * 3], positions[(i * 3) + 1], positions[(i * 3) + 2]);
            centre /= count;
            Vector3 world = nodeTransforms[nodeIndex].TransformPoint(FlipZ(centre));

            Transform best = null;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < document.Nodes.Count; i++)
            {
                if (document.Nodes[i].Mesh >= 0 || nodeTransforms[i] == null) continue;
                if (document.Nodes[i].Children.Length == 0 && document.Nodes[i].Parent < 0 && document.Nodes.Count > 1) continue;
                float distance = (nodeTransforms[i].position - world).sqrMagnitude;
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                best = nodeTransforms[i];
            }
            return best;
        }

        // 'jointCount' is the number of joints in the mesh's skin (0 when unskinned), so a weight that
        // names a joint the skin does not have is dropped instead of reaching the renderer.
        private static Mesh BuildMesh(GltfDocument document, GltfDocument.Primitive primitive, int jointCount,
            out BoneWeight[] meshWeights, out int[] meshIndices)
        {
            meshWeights = null;
            meshIndices = null;
            Dictionary<string, int> attributes = primitive.Attributes;
            if (attributes == null || !attributes.TryGetValue("POSITION", out int positionAccessor)) return null;
            float[] positions = document.ReadFloats(positionAccessor, out int vertexCount);
            if (positions == null) return null;
            vertexCount = Math.Min(vertexCount, positions.Length / 3);
            if (vertexCount <= 0) return null;

            Vector3[] vertices = new Vector3[vertexCount];
            for (int i = 0; i < vertexCount; i++)
                vertices[i] = FlipZ(new Vector3(positions[i * 3], positions[(i * 3) + 1], positions[(i * 3) + 2]));

            int[] indices = primitive.Indices >= 0 ? document.ReadIndices(primitive.Indices, out _) : null;
            if (indices == null)
            {
                indices = new int[vertexCount];
                for (int i = 0; i < vertexCount; i++) indices[i] = i;
            }
            else indices = ValidTriangles(indices, vertexCount);
            // Mirroring reverses the winding, so the back faces would be the ones drawn.
            for (int i = 0; i + 2 < indices.Length; i += 3)
                (indices[i + 1], indices[i + 2]) = (indices[i + 2], indices[i + 1]);

            Vector2[] uv = null;
            if (attributes.TryGetValue("TEXCOORD_0", out int uvAccessor))
            {
                float[] raw = document.ReadFloats(uvAccessor, out int uvCount);
                if (raw != null && uvCount >= vertexCount && raw.Length >= vertexCount * 2)
                {
                    uv = new Vector2[vertexCount];
                    // glTF puts UV (0,0) at the top-left of the image; Unity puts it at the bottom-left,
                    // so the vertical coordinate has to be flipped or every texture lands wrong.
                    for (int i = 0; i < vertexCount; i++)
                        uv[i] = new Vector2(raw[i * 2], 1f - raw[(i * 2) + 1]);
                }
            }

            Vector3[] normals = null;
            if (attributes.TryGetValue("NORMAL", out int normalAccessor))
            {
                float[] raw = document.ReadFloats(normalAccessor, out int normalCount);
                if (raw != null && normalCount >= vertexCount && raw.Length >= vertexCount * 3)
                {
                    normals = new Vector3[vertexCount];
                    for (int i = 0; i < vertexCount; i++) normals[i] = FlipZ(new Vector3(raw[i * 3], raw[(i * 3) + 1], raw[(i * 3) + 2]));
                }
            }

            BoneWeight[] weights = null;
            if (attributes.ContainsKey("JOINTS_0") && attributes.ContainsKey("WEIGHTS_0"))
                weights = BuildWeights(document, attributes, vertexCount, jointCount);

            Mesh mesh = new() { name = "BeatArenhax custom avatar mesh" };
            // 16-bit indices address only 65536 vertices; a larger mesh drew its far vertices as garbage.
            if (vertexCount > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = vertices;
            if (uv != null) mesh.uv = uv;
            if (normals != null) mesh.normals = normals;
            if (weights != null) mesh.boneWeights = weights;
            mesh.triangles = indices;
            if (normals == null) mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            meshWeights = weights;
            meshIndices = indices;
            return mesh;
        }

        private static BoneWeight[] BuildWeights(GltfDocument document, Dictionary<string, int> attributes, int vertexCount,
            int skinJoints)
        {
            float[] joints = document.ReadFloats(attributes["JOINTS_0"], out int jointCount);
            float[] weightValues = document.ReadFloats(attributes["WEIGHTS_0"], out int weightCount);
            if (joints == null || weightValues == null) return null;
            if (jointCount < vertexCount || weightCount < vertexCount) return null;
            if (joints.Length < vertexCount * 4 || weightValues.Length < vertexCount * 4) return null;
            BoneWeight[] weights = new BoneWeight[vertexCount];
            for (int i = 0; i < vertexCount; i++)
            {
                int b = i * 4;
                BoneWeight weight = default;
                // A joint the skin does not have would index past the renderer's bones; its share of the
                // vertex is dropped and the rest renormalised below.
                weight.boneIndex0 = Joint(joints[b], skinJoints, weightValues[b], out float w0);
                weight.boneIndex1 = Joint(joints[b + 1], skinJoints, weightValues[b + 1], out float w1);
                weight.boneIndex2 = Joint(joints[b + 2], skinJoints, weightValues[b + 2], out float w2);
                weight.boneIndex3 = Joint(joints[b + 3], skinJoints, weightValues[b + 3], out float w3);
                weight.weight0 = w0;
                weight.weight1 = w1;
                weight.weight2 = w2;
                weight.weight3 = w3;
                float total = weight.weight0 + weight.weight1 + weight.weight2 + weight.weight3;
                if (total <= 0f) weight.weight0 = 1f;
                else if (Math.Abs(total - 1f) > 0.001f)
                {
                    weight.weight0 /= total;
                    weight.weight1 /= total;
                    weight.weight2 /= total;
                    weight.weight3 /= total;
                }
                weights[i] = weight;
            }
            return weights;
        }

        private static int Joint(float value, int skinJoints, float weight, out float kept)
        {
            int index = (int)value;
            if (index >= 0 && (skinJoints <= 0 || index < skinJoints))
            {
                kept = weight;
                return index;
            }
            kept = 0f;
            return 0;
        }

        // Drops the triangles that name a vertex the mesh does not have, which Mesh.triangles would
        // otherwise reject for the whole mesh. Returns the input itself when every index is valid.
        private static int[] ValidTriangles(int[] indices, int vertexCount)
        {
            int usable = indices.Length - (indices.Length % 3);
            bool valid = usable == indices.Length;
            for (int i = 0; valid && i < usable; i++)
                if ((uint)indices[i] >= (uint)vertexCount) valid = false;
            if (valid) return indices;
            List<int> kept = new(usable);
            for (int t = 0; t + 2 < usable; t += 3)
            {
                int a = indices[t], b = indices[t + 1], c = indices[t + 2];
                if ((uint)a >= (uint)vertexCount || (uint)b >= (uint)vertexCount || (uint)c >= (uint)vertexCount) continue;
                kept.Add(a);
                kept.Add(b);
                kept.Add(c);
            }
            return [.. kept];
        }

        private sealed class SkinnedPart
        {
            internal SkinnedMeshRenderer Renderer;
            internal Mesh Mesh;
            internal BoneWeight[] Weights;
            internal int[] Indices;
        }

        private readonly List<SkinnedPart> _skinnedParts = [];

        private SkinnedMeshRenderer AttachSkinnedRenderer(GameObject obj, Mesh mesh, Material material, GltfDocument.Skin skin,
            Transform[] nodeTransforms)
        {
            Transform[] joints = new Transform[skin.Joints.Length];
            for (int i = 0; i < skin.Joints.Length; i++)
            {
                int node = skin.Joints[i];
                // A joint that names no node follows the root rather than throwing the whole model away.
                joints[i] = node >= 0 && node < nodeTransforms.Length && nodeTransforms[node] != null
                    ? nodeTransforms[node] : Root.transform;
            }

            // glTF inverse bind matrices are column-major and relative to model space, which is the space
            // the renderer lives in (see BuildMeshes). They are conjugated by the same Z flip as the rest
            // of the model.
            Matrix4x4[] bindposes = new Matrix4x4[joints.Length];
            float[] inverse = skin.InverseBindMatrices;
            for (int i = 0; i < joints.Length; i++)
                bindposes[i] = inverse != null && (i * 16) + 15 < inverse.Length
                    ? GltfMatrix(inverse, i * 16)
                    : Matrix4x4.identity;

            SkinnedMeshRenderer renderer = obj.AddComponent<SkinnedMeshRenderer>();
            mesh.bindposes = bindposes;
            renderer.sharedMesh = mesh;
            renderer.bones = joints;
            renderer.rootBone = joints.Length > 0 ? joints[0] : obj.transform;
            renderer.sharedMaterial = material;
            // The game animates bones directly; skinned bounds are stale otherwise.
            renderer.updateWhenOffscreen = true;
            return renderer;
        }

        // Conjugates the matrix by diag(1, 1, -1, 1): an entry changes sign when exactly one of its row and
        // column is the Z axis.
        private static Matrix4x4 GltfMatrix(float[] values, int offset)
        {
            Matrix4x4 matrix = default;
            matrix.m00 = values[offset];
            matrix.m10 = values[offset + 1];
            matrix.m20 = -values[offset + 2];
            matrix.m30 = values[offset + 3];
            matrix.m01 = values[offset + 4];
            matrix.m11 = values[offset + 5];
            matrix.m21 = -values[offset + 6];
            matrix.m31 = values[offset + 7];
            matrix.m02 = -values[offset + 8];
            matrix.m12 = -values[offset + 9];
            matrix.m22 = values[offset + 10];
            matrix.m32 = -values[offset + 11];
            matrix.m03 = values[offset + 12];
            matrix.m13 = values[offset + 13];
            matrix.m23 = -values[offset + 14];
            matrix.m33 = values[offset + 15];
            return matrix;
        }

        private Material ResolveMaterial(GltfDocument document, int materialIndex, string modelPath, Dictionary<int, Material> cache,
            Dictionary<(int Image, bool Decal), Texture2D> textureCache)
        {
            if (materialIndex >= 0 && cache.TryGetValue(materialIndex, out Material cached)) return cached;
            GltfDocument.Material source = materialIndex >= 0 && materialIndex < document.Materials.Count
                ? document.Materials[materialIndex] : null;
            Shader shader = CustomAvatarMaterials.ShaderFor(source?.Unlit ?? false);
            Material material = shader != null ? new Material(shader) : null;
            if (material == null) material = new Material(Shader.Find("UI/Default"));
            material.name = source != null && source.Name.Length > 0 ? source.Name : "custom_avatar_material";
            Color color = Color.white;
            if (source?.BaseColorFactor is { Length: 4 })
                color = new Color(source.BaseColorFactor[0], source.BaseColorFactor[1], source.BaseColorFactor[2], source.BaseColorFactor[3]);
            CustomAvatarMaterials.Apply(material, color, source?.AlphaMode ?? "OPAQUE",
                source?.AlphaCutoff ?? 0.5f, source?.DoubleSided ?? true);

            if (source != null)
            {
                if (source.BaseColorImage >= 0 && source.BaseColorImage < document.Images.Count)
                {
                    (int, bool) key = (source.BaseColorImage, source.DecalMask);
                    if (!textureCache.TryGetValue(key, out Texture2D texture))
                    {
                        texture = CustomAvatarMaterials.LoadTexture(document, source.BaseColorImage, modelPath,
                            source.DecalMask);
                        // A failed image is remembered too, so it is not decoded again for the next slot.
                        textureCache[key] = texture;
                        if (texture != null) Owned.Add(texture);
                    }
                    if (texture != null)
                    {
                        material.mainTexture = texture;
                        if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
                    }
                }
            }

            if (materialIndex >= 0) cache[materialIndex] = material;
            Owned.Add(material);
            return material;
        }
    }
}
