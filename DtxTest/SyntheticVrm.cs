using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace BeatArenhax.CustomAvatars
{
    // Builds a small but complete GLB/VRM in memory for the standalone self-tests: a hierarchical
    // humanoid skeleton, one skinned quad and (optionally) the VRM humanoid extension. Keeping the
    // fixture synthetic means the repository needs no binary avatar file.
    internal static class SyntheticVrm
    {
        // Name, parent index, local translation (glTF Y up), VRM humanoid id.
        internal static readonly (string Name, int Parent, float X, float Y, float Z, string Vrm)[] Skeleton =
        [
            ("Hips", -1, 0f, 0.9f, 0f, "hips"),
            ("Spine", 0, 0f, 0.15f, 0f, "spine"),
            ("Chest", 1, 0f, 0.15f, 0f, "chest"),
            ("Neck", 2, 0f, 0.15f, 0f, "neck"),
            ("Head", 3, 0f, 0.15f, 0f, "head"),
            ("LeftShoulder", 2, 0.06f, 0.12f, 0f, "leftShoulder"),
            ("LeftUpperArm", 5, 0.12f, 0f, 0f, "leftUpperArm"),
            ("LeftLowerArm", 6, 0.25f, 0f, 0f, "leftLowerArm"),
            ("LeftHand", 7, 0.22f, 0f, 0f, "leftHand"),
            ("RightShoulder", 2, -0.06f, 0.12f, 0f, "rightShoulder"),
            ("RightUpperArm", 9, -0.12f, 0f, 0f, "rightUpperArm"),
            ("RightLowerArm", 10, -0.25f, 0f, 0f, "rightLowerArm"),
            ("RightHand", 11, -0.22f, 0f, 0f, "rightHand"),
            ("LeftUpperLeg", 0, 0.09f, -0.05f, 0f, "leftUpperLeg"),
            ("LeftLowerLeg", 13, 0f, -0.45f, 0f, "leftLowerLeg"),
            ("LeftFoot", 14, 0f, -0.45f, 0f, "leftFoot"),
            ("LeftToes", 15, 0f, -0.05f, 0.1f, "leftToes"),
            ("RightUpperLeg", 0, -0.09f, -0.05f, 0f, "rightUpperLeg"),
            ("RightLowerLeg", 17, 0f, -0.45f, 0f, "rightLowerLeg"),
            ("RightFoot", 18, 0f, -0.45f, 0f, "rightFoot"),
            ("RightToes", 19, 0f, -0.05f, 0.1f, "rightToes"),
            ("Unrelated", 0, 0f, 0f, 0f, null),
        ];

        // Feet are at 0.9 - 0.05 - 0.45 - 0.45 = -0.05; the head tip is 0.9 + 0.45 + 0.15 = 1.5 above
        // the feet, because the head bone's own height is not counted by design.
        internal const float ExpectedHeight = 1.55f;

        // Finger chains as VRoid names them, hung off the hand bones already in the skeleton (left is
        // node 8, right is node 12). VRM 0.x humanoid maps commonly leave fingers out - VRoid's does - so
        // these exist to prove the name-based resolution finds them anyway.
        private static readonly string[] FingerStems = ["Thumb", "Index", "Middle", "Ring", "Little"];

        // `patchJson` rewrites the finished glTF JSON text, so tests can inject malformed values.
        internal static byte[] Build(bool withVrmExtension = true, int boneCount = -1, string vrm1Title = null,
            bool fingers = false, int fingerJoints = 3, Func<string, string> patchJson = null)
        {
            int count = boneCount < 0 ? Skeleton.Length : Math.Clamp(boneCount, 1, Skeleton.Length);
            List<(string Name, int Parent)> nodes = [];
            for (int i = 0; i < count; i++) nodes.Add((Skeleton[i].Name, Skeleton[i].Parent));
            if (fingers)
                for (int side = 0; side < 2; side++)
                    foreach (string stem in FingerStems)
                        for (int joint = 1; joint <= fingerJoints; joint++)
                        {
                            int hand = side == 0 ? 8 : 12;
                            nodes.Add(($"J_Bip_{(side == 0 ? "L" : "R")}_{stem}{joint}",
                                joint == 1 ? hand : nodes.Count - 1));
                        }
            int nodeCount = nodes.Count;
            List<byte> binary = [];
            List<(int Offset, int Length)> views = [];

            float[] positions =
            [
                -0.2f, 0f, 0f,
                0.2f, 0f, 0f,
                0.2f, 1.7f, 0f,
                -0.2f, 1.7f, 0f,
            ];
            ushort[] indices = [0, 1, 2, 0, 2, 3];
            ushort[] joints =
            [
                0, 1, 2, 3,
                0, 0, 0, 0,
                0, 0, 0, 0,
                0, 0, 0, 0,
            ];
            float[] weights =
            [
                1f, 0f, 0f, 0f,
                1f, 0f, 0f, 0f,
                1f, 0f, 0f, 0f,
                1f, 0f, 0f, 0f,
            ];
            float[] uvs = [0f, 0f, 1f, 0f, 1f, 1f, 0f, 1f];
            float[] inverseBind = new float[count * 16];
            for (int i = 0; i < count; i++)
                inverseBind[(i * 16) + 0] = inverseBind[(i * 16) + 5]
                    = inverseBind[(i * 16) + 10] = inverseBind[(i * 16) + 15] = 1f;

            int positionView = AddView(views, binary, Floats(positions));
            int indexView = AddView(views, binary, UShorts(indices));
            int jointView = AddView(views, binary, UShorts(joints));
            int weightView = AddView(views, binary, Floats(weights));
            int uvView = AddView(views, binary, Floats(uvs));
            int bindView = AddView(views, binary, Floats(inverseBind));
            int imageView = AddView(views, binary, TinyPng);

            // Accessors: positions, indices, joints, weights, uvs, inverse bind matrices.
            const int positionAccessor = 0, indexAccessor = 1, jointAccessor = 2, weightAccessor = 3,
                uvAccessor = 4, bindAccessor = 5;

            StringBuilder json = new();
            _ = json.Append('{');
            _ = json.Append("\"asset\":{\"version\":\"2.0\",\"generator\":\"BeatArenhax selftest\"},");
            _ = json.Append("\"scene\":0,\"scenes\":[{\"nodes\":[0]}],");

            _ = json.Append("\"nodes\":[");
            for (int i = 0; i < nodeCount; i++)
            {
                if (i > 0) _ = json.Append(',');
                (string name, int parent) = nodes[i];
                (_, _, float x, float y, float z, _) = i < count
                    ? Skeleton[i]
                    : (null, 0, 0.02f, 0f, 0f, null);
                _ = json.Append("{\"name\":\"").Append(name).Append("\",\"translation\":[")
                    .Append(F(x)).Append(',').Append(F(y)).Append(',').Append(F(z)).Append(']');
                int[] children = [.. Enumerable.Range(i + 1, nodeCount - i - 1).Where(c => nodes[c].Parent == i)];
                if (children.Length > 0)
                    _ = json.Append(",\"children\":[").Append(string.Join(',', children)).Append(']');
                if (i == 0) _ = json.Append(",\"mesh\":0,\"skin\":0");
                _ = json.Append('}');
            }
            _ = json.Append("],");

            _ = json.Append("\"skins\":[{\"skeleton\":0,\"joints\":[")
                .Append(string.Join(',', Enumerable.Range(0, count)))
                .Append("],\"inverseBindMatrices\":").Append(bindAccessor).Append("}],");

            _ = json.Append("\"meshes\":[{\"name\":\"Body\",\"primitives\":[{");
            _ = json.Append("\"attributes\":{");
            _ = json.Append("\"POSITION\":").Append(positionAccessor).Append(',');
            _ = json.Append("\"JOINTS_0\":").Append(jointAccessor).Append(',');
            _ = json.Append("\"WEIGHTS_0\":").Append(weightAccessor).Append(',');
            _ = json.Append("\"TEXCOORD_0\":").Append(uvAccessor).Append("},");
            _ = json.Append("\"indices\":").Append(indexAccessor).Append(',');
            _ = json.Append("\"material\":0}]}],");

            _ = json.Append("\"materials\":[{\"name\":\"Skin\",\"pbrMetallicRoughness\":{\"baseColorTexture\":{\"index\":0}}}],");
            _ = json.Append("\"textures\":[{\"source\":0}],");
            _ = json.Append("\"images\":[{\"name\":\"SkinTex\",\"bufferView\":").Append(imageView)
                .Append(",\"mimeType\":\"image/png\"}],");

            _ = json.Append("\"accessors\":[");
            _ = json.Append("{\"bufferView\":").Append(positionView)
                .Append(",\"componentType\":5126,\"count\":4,\"type\":\"VEC3\",\"min\":[-0.2,0,0],\"max\":[0.2,1.7,0]},");
            _ = json.Append("{\"bufferView\":").Append(indexView)
                .Append(",\"componentType\":5123,\"count\":6,\"type\":\"SCALAR\"},");
            _ = json.Append("{\"bufferView\":").Append(jointView)
                .Append(",\"componentType\":5123,\"count\":4,\"type\":\"VEC4\"},");
            _ = json.Append("{\"bufferView\":").Append(weightView)
                .Append(",\"componentType\":5126,\"count\":4,\"type\":\"VEC4\"},");
            _ = json.Append("{\"bufferView\":").Append(uvView)
                .Append(",\"componentType\":5126,\"count\":4,\"type\":\"VEC2\"},");
            _ = json.Append("{\"bufferView\":").Append(bindView)
                .Append(",\"componentType\":5126,\"count\":").Append(count).Append(",\"type\":\"MAT4\"}");
            _ = json.Append("],");

            _ = json.Append("\"bufferViews\":[");
            for (int i = 0; i < views.Count; i++)
            {
                if (i > 0) _ = json.Append(',');
                _ = json.Append("{\"buffer\":0,\"byteOffset\":").Append(views[i].Offset)
                    .Append(",\"byteLength\":").Append(views[i].Length).Append('}');
            }
            _ = json.Append("],");

            _ = json.Append("\"buffers\":[{\"byteLength\":").Append(binary.Count).Append("}]");

            if (withVrmExtension)
            {
                _ = json.Append(",\"extensionsUsed\":[\"VRM\"],\"extensions\":{\"VRM\":{");
                _ = json.Append("\"meta\":{\"title\":\"Selftest Avatar\",\"texture\":\"SkinTex\"},");
                _ = json.Append("\"humanoid\":{\"humanBones\":[");
                bool first = true;
                for (int i = 0; i < count; i++)
                {
                    string bone = Skeleton[i].Vrm;
                    if (bone == null) continue;
                    if (!first) _ = json.Append(',');
                    first = false;
                    _ = json.Append("{\"bone\":\"").Append(bone).Append("\",\"node\":").Append(i).Append('}');
                }
                _ = json.Append("]}}}");
            }
            else if (vrm1Title != null)
                _ = json.Append(",\"extensionsUsed\":[\"VRMC_vrm\"],\"extensions\":{\"VRMC_vrm\":{\"meta\":{\"name\":\"")
                    .Append(vrm1Title).Append("\"},\"humanoid\":{\"humanBones\":{}}}}");
            _ = json.Append('}');

            string jsonText = json.ToString();
            if (patchJson != null) jsonText = patchJson(jsonText);
            byte[] jsonBytes = Encoding.UTF8.GetBytes(jsonText);
            int jsonPadding = (4 - (jsonBytes.Length % 4)) % 4;
            byte[] bin = [.. binary];
            int binPadding = (4 - (bin.Length % 4)) % 4;
            int total = 12 + 8 + jsonBytes.Length + jsonPadding + 8 + bin.Length + binPadding;

            using MemoryStream output = new();
            using BinaryWriter writer = new(output);
            writer.Write(Encoding.ASCII.GetBytes("glTF"));
            writer.Write(2u);
            writer.Write((uint)total);
            writer.Write((uint)(jsonBytes.Length + jsonPadding));
            writer.Write(0x4E4F534Au); // "JSON"
            writer.Write(jsonBytes);
            writer.Write(Enumerable.Repeat((byte)' ', jsonPadding).ToArray());
            writer.Write((uint)(bin.Length + binPadding));
            writer.Write(0x004E4942u); // "BIN"
            writer.Write(bin);
            writer.Write(new byte[binPadding]);
            writer.Flush();
            return output.ToArray();
        }

        private static int AddView(List<(int Offset, int Length)> views, List<byte> binary, byte[] bytes)
        {
            while (binary.Count % 4 != 0) binary.Add(0);
            views.Add((binary.Count, bytes.Length));
            binary.AddRange(bytes);
            return views.Count - 1;
        }

        private static byte[] Floats(float[] values)
        {
            byte[] bytes = new byte[values.Length * 4];
            for (int i = 0; i < values.Length; i++)
                BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * 4), values[i]);
            return bytes;
        }

        private static byte[] UShorts(ushort[] values)
        {
            byte[] bytes = new byte[values.Length * 2];
            for (int i = 0; i < values.Length; i++)
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(i * 2), values[i]);
            return bytes;
        }

        private static string F(float value) => value.ToString("0.######", CultureInfo.InvariantCulture);

        internal static readonly byte[] TinyPng =
        [
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
            0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x02, 0x08, 0x06, 0x00, 0x00, 0x00, 0x72, 0xB6, 0x0D,
            0x24, 0x00, 0x00, 0x00, 0x15, 0x49, 0x44, 0x41, 0x54, 0x78, 0xDA, 0x63, 0xF8, 0xCF, 0xC0, 0xF0,
            0x1F, 0x08, 0x1B, 0x18, 0x80, 0x34, 0x08, 0x30, 0x00, 0x00, 0x43, 0xD3, 0x08, 0x79, 0x78, 0xCE,
            0x21, 0xCC, 0x00, 0x00, 0x00, 0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82,
        ];
    }
}
