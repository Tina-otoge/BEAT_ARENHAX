using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace BeatArenhax.CustomAvatars
{
    // Writes a small binary FBX (version 7400) for the standalone self-tests: the SyntheticVrm skeleton
    // with Mixamo-style names, a leaf collider node, a skinned quad, a helper mesh that must be ignored
    // and one material. With `mirrored` the data is the left-handed (x negated, winding reversed) version
    // of the same model, which is how Unity rippers write it.
    internal static class SyntheticFbx
    {
        private sealed class N
        {
            internal string Name;
            internal readonly List<object> Props = [];
            internal readonly List<N> Children = [];
            internal bool Compress;
        }

        private static N Node(string name, params object[] props)
        {
            N node = new() { Name = name };
            node.Props.AddRange(props);
            return node;
        }

        private static string ObjectName(string name, string klass) => name + "\0\u0001" + klass;

        private static readonly Dictionary<string, string> MixamoNames = new()
        {
            ["Chest"] = "Spine1",
            ["LeftUpperArm"] = "LeftArm",
            ["LeftLowerArm"] = "LeftForeArm",
            ["RightUpperArm"] = "RightArm",
            ["RightLowerArm"] = "RightForeArm",
            ["LeftUpperLeg"] = "LeftUpLeg",
            ["LeftLowerLeg"] = "LeftLeg",
            ["LeftToes"] = "LeftToeBase",
            ["RightUpperLeg"] = "RightUpLeg",
            ["RightLowerLeg"] = "RightLeg",
            ["RightToes"] = "RightToeBase",
        };

        // MMD naming, as written by MMD-to-FBX converters. Its "leg" is the thigh and its "knee" is the
        // shin, so it cannot go through the Mixamo names at all.
        private static readonly Dictionary<string, string> MmdBoneNames = new()
        {
            ["Hips"] = "waist",
            ["Spine"] = "upperbody",
            ["Chest"] = "upperbody01",
            ["LeftShoulder"] = "shoulder_L",
            ["LeftUpperArm"] = "arm_L",
            ["LeftLowerArm"] = "elbow_L",
            ["LeftHand"] = "wrist_L",
            ["RightShoulder"] = "shoulder_R",
            ["RightUpperArm"] = "arm_R",
            ["RightLowerArm"] = "elbow_R",
            ["RightHand"] = "wrist_R",
            ["LeftUpperLeg"] = "leg_L",
            ["LeftLowerLeg"] = "knee_L",
            ["LeftFoot"] = "ankle_L",
            ["LeftToes"] = "toe_L",
            ["RightUpperLeg"] = "leg_R",
            ["RightLowerLeg"] = "knee_R",
            ["RightFoot"] = "ankle_R",
            ["RightToes"] = "toe_R",
        };

        internal static string BoneName(int index, bool mmdNames = false)
        {
            string name = SyntheticVrm.Skeleton[index].Name;
            return mmdNames && MmdBoneNames.TryGetValue(name, out string mmd)
                ? mmd
                : MixamoNames.TryGetValue(name, out string mixamo) ? mixamo : name;
        }

        // Unity-ripped character names, as Polaris Chord's charactermodel bundles use them.
        private static readonly Dictionary<string, string> UnityRipNames = new()
        {
            ["Chest"] = "Spine1",
            ["LeftShoulder"] = "L_Shoulder",
            ["LeftUpperArm"] = "L_Arm",
            ["LeftLowerArm"] = "L_ForeArm",
            ["LeftHand"] = "L_Hand",
            ["RightShoulder"] = "R_Shoulder",
            ["RightUpperArm"] = "R_Arm",
            ["RightLowerArm"] = "R_ForeArm",
            ["RightHand"] = "R_Hand",
            ["LeftUpperLeg"] = "L_UpLeg",
            ["LeftLowerLeg"] = "L_Leg",
            ["LeftFoot"] = "L_Foot",
            ["LeftToes"] = "L_Toe",
            ["RightUpperLeg"] = "R_UpLeg",
            ["RightLowerLeg"] = "R_Leg",
            ["RightFoot"] = "R_Foot",
            ["RightToes"] = "R_Toe",
        };

        private static string RipBoneName(int index) =>
            UnityRipNames.TryGetValue(SyntheticVrm.Skeleton[index].Name, out string name)
                ? name
                : SyntheticVrm.Skeleton[index].Name;

        internal const string MaterialName = "Skin";
        internal const string TextureName = "skin_tex";

        private static N Properties(params (string Name, double X, double Y, double Z)[] values)
        {
            N properties = Node("Properties70");
            foreach ((string name, double x, double y, double z) in values)
                properties.Children.Add(Node("P", name, name, "", "A", x, y, z));
            return properties;
        }

        internal static byte[] Build(bool mirrored) => Build(mirrored, ascii: false, mmdNames: false);

        // `ascii` writes the same model as a "; FBX 7.1.0 project file" text document instead of the
        // binary container, which is what older 3ds Max/Maya exports look like. `mmdNames` renames the
        // bones the way an MMD-to-FBX conversion does (waist/upperbody/arm_L/leg_L/knee_L/ankle_L), which
        // is a separate naming scheme with its own meanings.
        // `parentCycle` adds models whose parents form a loop (and one that parents itself), and
        // `outOfRangeVertex` adds a polygon referencing a vertex that does not exist: malformed input the
        // importer must survive.
        internal static byte[] Build(bool mirrored, bool ascii, bool mmdNames = false, bool parentCycle = false,
            bool outOfRangeVertex = false)
        {
            N root = BuildTree(mirrored, mmdNames, unityRip: false, parentCycle, outOfRangeVertex);
            if (!ascii) return WriteBinary(root);
            StringBuilder text = new();
            _ = text.Append("; FBX 7.1.0 project file\n; Test fixture\n\n");
            foreach (N top in root.Children) WriteText(text, top, 0);
            return new UTF8Encoding(false).GetBytes(text.ToString());
        }

        // A Unity-ripped character, as AssetStudio writes one: the skeleton uses the game's own names
        // (L_UpLeg/L_Leg/L_Foot, L_Arm/L_ForeArm, Spine1), most bones are typed "Null" rather than
        // LimbNode, decorative physics bones ("cloth_waist") and colliders share the hierarchy, and an
        // inverted-hull outline mesh ("Body_line") uses an untextured outline material.
        internal static byte[] BuildUnityRip(bool ascii)
        {
            N root = BuildTree(mirrored: false, mmdNames: false, unityRip: true);
            if (!ascii) return WriteBinary(root);
            StringBuilder text = new();
            _ = text.Append("; FBX 7.1.0 project file\n; Unity rip test fixture\n\n");
            foreach (N top in root.Children) WriteText(text, top, 0);
            return new UTF8Encoding(false).GetBytes(text.ToString());
        }

        internal const string OutlineMaterialName = "cha_body_outline_0000_mt";

        // An untextured decal material, the way Unity rips leave the hair "angelring" accessories: it
        // has no base texture and relies on the material colour.
        internal const string DecalMaterialName = "cha_hair_angelring_0000_mt";

        private static N BuildTree(bool mirrored, bool mmdNames, bool unityRip, bool parentCycle = false,
            bool outOfRangeVertex = false)
        {
            double sign = mirrored ? -1 : 1;
            int boneCount = SyntheticVrm.Skeleton.Length;
            N objects = Node("Objects");
            N connections = Node("Connections");
            void Connect(string kind, long child, long parent)
            {
                connections.Children.Add(Node("C", kind, child, parent));
            }

            double[][] globals = new double[boneCount][];
            for (int i = 0; i < boneCount; i++)
            {
                (string _, int parent, float x, float y, float z, string _) = SyntheticVrm.Skeleton[i];
                double[] local = [x * sign, y, z];
                globals[i] = parent >= 0
                    ? [globals[parent][0] + local[0], globals[parent][1] + local[1], globals[parent][2] + local[2]]
                    : local;
                N model = Node("Model", (long)(100 + i), ObjectName(unityRip ? RipBoneName(i) : BoneName(i, mmdNames), "Model"),
                    unityRip ? "Null" : "LimbNode");
                model.Children.Add(Properties(("Lcl Translation", local[0], local[1], local[2])));
                objects.Children.Add(model);
                Connect("OO", 100 + i, parent >= 0 ? 100 + parent : 0);
            }

            N collider = Node("Model", 500L, ObjectName("Magica Capsule Collider (LeftLeg)", "Model"), "Null");
            objects.Children.Add(collider);
            Connect("OO", 500, 100);

            if (parentCycle)
            {
                foreach ((long id, string name) in new[] { (600L, "CycleA"), (601L, "CycleB"), (602L, "SelfParent") })
                    objects.Children.Add(Node("Model", id, ObjectName(name, "Model"), "LimbNode"));
                Connect("OO", 600, 601);
                Connect("OO", 601, 600);
                Connect("OO", 602, 602);
            }

            if (unityRip)
            {
                // A decorative deformation bone whose name contains an MMD marker, and fingers and a toe
                // end bone hanging off real bones: none of these may change the skeleton's interpretation.
                N cloth = Node("Model", 501L, ObjectName("cloth_waist", "Model"), "Null");
                objects.Children.Add(cloth);
                Connect("OO", 501, 100);
                foreach ((long id, string name, long parent) in new[]
                {
                    (502L, "L_IndexFinger_1", 100L + 8), (503L, "L_Toe_End", 100L + 16),
                })
                {
                    objects.Children.Add(Node("Model", id, ObjectName(name, "Model"), "Null"));
                    Connect("OO", id, parent);
                }
            }

            double[] positions = [-0.2, 0, 0, 0.2, 0, 0, 0.2, 1.7, 0, -0.2, 1.7, 0];
            for (int i = 0; i < positions.Length; i += 3) positions[i] *= sign;
            int[] polygon = mirrored ? [3, 2, 1, ~0] : [0, 1, 2, ~3];
            if (outOfRangeVertex) polygon = [.. polygon, 0, 1, 99, ~2];
            double[] normals = new double[polygon.Length * 3];
            for (int i = 0; i < polygon.Length; i++) normals[(i * 3) + 2] = 1;
            double[] uvs = [0, 0, 1, 0, 1, 1, 0, 1];

            foreach ((long modelId, long geometryId, string name) in new[] { (1000L, 2000L, "Body"), (1001L, 2001L, "Sphere Handle") })
            {
                objects.Children.Add(Node("Model", modelId, ObjectName(name, "Model"), "Mesh"));
                N geometry = Node("Geometry", geometryId, ObjectName(name, "Geometry"), "Mesh");
                N vertices = Node("Vertices", positions);
                vertices.Compress = true;
                geometry.Children.Add(vertices);
                geometry.Children.Add(Node("PolygonVertexIndex", polygon));
                N normalLayer = Node("LayerElementNormal", 0);
                normalLayer.Children.Add(Node("MappingInformationType", "ByPolygonVertex"));
                normalLayer.Children.Add(Node("ReferenceInformationType", "Direct"));
                normalLayer.Children.Add(Node("Normals", normals));
                geometry.Children.Add(normalLayer);
                N uvLayer = Node("LayerElementUV", 0);
                uvLayer.Children.Add(Node("MappingInformationType", "ByPolygonVertex"));
                uvLayer.Children.Add(Node("ReferenceInformationType", "IndexToDirect"));
                uvLayer.Children.Add(Node("UV", uvs));
                uvLayer.Children.Add(Node("UVIndex", mirrored ? new[] { 3, 2, 1, 0 } : [0, 1, 2, 3]));
                geometry.Children.Add(uvLayer);
                N materialLayer = Node("LayerElementMaterial", 0);
                materialLayer.Children.Add(Node("MappingInformationType", "AllSame"));
                materialLayer.Children.Add(Node("ReferenceInformationType", "IndexToDirect"));
                materialLayer.Children.Add(Node("Materials", new[] { 0 }));
                geometry.Children.Add(materialLayer);
                objects.Children.Add(geometry);
                Connect("OO", geometryId, modelId);
                Connect("OO", modelId, 0);
            }

            objects.Children.Add(Node("Material", 3000L, ObjectName(MaterialName, "Material"), ""));
            Connect("OO", 3000, 1000);
            objects.Children.Add(Node("Material", 3001L, ObjectName("DioramaHandle", "Material"), ""));
            Connect("OO", 3001, 1001);

            if (unityRip)
            {
                // Inverted-hull outline geometry sharing the skinned Body's vertices, with its own
                // untextured outline material. It must not be drawn.
                N outlineModel = Node("Model", 1002L, ObjectName("Body_line", "Model"), "Mesh");
                objects.Children.Add(outlineModel);
                N outlineGeometry = Node("Geometry", 2002L, ObjectName("Body_line", "Geometry"), "Mesh");
                N outlineVertices = Node("Vertices", positions);
                outlineVertices.Compress = true;
                outlineGeometry.Children.Add(outlineVertices);
                outlineGeometry.Children.Add(Node("PolygonVertexIndex", new[] { 0, 1, 2, ~3 }));
                N outlineMaterials = Node("LayerElementMaterial", 0);
                outlineMaterials.Children.Add(Node("MappingInformationType", "AllSame"));
                outlineMaterials.Children.Add(Node("ReferenceInformationType", "IndexToDirect"));
                outlineMaterials.Children.Add(Node("Materials", new[] { 0 }));
                outlineGeometry.Children.Add(outlineMaterials);
                objects.Children.Add(outlineGeometry);
                Connect("OO", 2002, 1002);
                Connect("OO", 1002, 0);
                objects.Children.Add(Node("Material", 3002L, ObjectName(OutlineMaterialName, "Material"), ""));
                Connect("OO", 3002, 1002);

                // An untextured decal mesh whose material is dark. Before the colour was read from the
                // FBX it was drawn solid white over the hair.
                N decalModel = Node("Model", 1003L, ObjectName("hair_angelring", "Model"), "Mesh");
                objects.Children.Add(decalModel);
                N decalGeometry = Node("Geometry", 2003L, ObjectName("hair_angelring", "Geometry"), "Mesh");
                // Its own vertex block: sharing the outline's indices produced degenerate triangles.
                double[] decalPositions = [-0.1, 1.5, 0, 0.1, 1.5, 0, 0.1, 1.7, 0, -0.1, 1.7, 0];
                N decalVertices = Node("Vertices", decalPositions);
                decalVertices.Compress = true;
                decalGeometry.Children.Add(decalVertices);
                decalGeometry.Children.Add(Node("PolygonVertexIndex", new[] { 0, 1, 2, ~3 }));
                N decalNormals = Node("LayerElementNormal", 0);
                decalNormals.Children.Add(Node("MappingInformationType", "ByPolygonVertex"));
                decalNormals.Children.Add(Node("ReferenceInformationType", "Direct"));
                decalNormals.Children.Add(Node("Normals", new double[] { 0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1 }));
                decalGeometry.Children.Add(decalNormals);
                N decalUvs = Node("LayerElementUV", 0);
                decalUvs.Children.Add(Node("MappingInformationType", "ByPolygonVertex"));
                decalUvs.Children.Add(Node("ReferenceInformationType", "Direct"));
                decalUvs.Children.Add(Node("UV", new double[] { 0, 0, 1, 0, 1, 1, 0, 1 }));
                decalGeometry.Children.Add(decalUvs);
                N decalMaterials = Node("LayerElementMaterial", 0);
                decalMaterials.Children.Add(Node("MappingInformationType", "AllSame"));
                decalMaterials.Children.Add(Node("ReferenceInformationType", "IndexToDirect"));
                decalMaterials.Children.Add(Node("Materials", new[] { 0 }));
                decalGeometry.Children.Add(decalMaterials);
                objects.Children.Add(decalGeometry);
                Connect("OO", 2003, 1003);
                Connect("OO", 1003, 0);
                N decalMaterial = Node("Material", 3003L, ObjectName(DecalMaterialName, "Material"), "");
                decalMaterial.Children.Add(Properties(("DiffuseColor", 0.0, 0.0, 0.0), ("Opacity", 1.0, 0.0, 0.0)));
                objects.Children.Add(decalMaterial);
                Connect("OO", 3003, 1003);
            }

            objects.Children.Add(Node("Deformer", 4000L, ObjectName("", "Deformer"), "Skin"));
            Connect("OO", 4000, 2000);
            (int Bone, int[] Vertices, double[] Weights)[] clusters =
            [
                (0, [0, 1, 2, 3], [1, 1, 0.5, 0.5]),
                (1, [2, 3], [0.5, 0.5]),
            ];
            for (int i = 0; i < clusters.Length; i++)
            {
                long id = 4100 + i;
                N cluster = Node("Deformer", id, ObjectName("", "SubDeformer"), "Cluster");
                cluster.Children.Add(Node("Indexes", clusters[i].Vertices));
                cluster.Children.Add(Node("Weights", clusters[i].Weights));
                double[] global = globals[clusters[i].Bone];
                cluster.Children.Add(Node("Transform", new double[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 }));
                cluster.Children.Add(Node("TransformLink", new double[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, global[0], global[1], global[2], 1 }));
                objects.Children.Add(cluster);
                Connect("OO", id, 4000);
                Connect("OO", 100 + clusters[i].Bone, id);
            }

            N root = Node("");
            root.Children.Add(Node("FBXHeaderExtension"));
            root.Children.Add(objects);
            root.Children.Add(connections);
            return root;
        }

        // An array property that claims `Count` elements but carries only `Payload` (zlib-compressed).
        private sealed class ClaimedArray
        {
            internal char Type;
            internal int Count;
            internal byte[] Payload;
        }

        // A binary FBX whose only geometry has a zlib-compressed vertex array claiming `claimedCount`
        // doubles while holding a few bytes. Reading it must fail cleanly without allocating the claim.
        internal static byte[] BuildHugeArray(int claimedCount)
        {
            using MemoryStream packed = new();
            using (ZLibStream zlib = new(packed, CompressionLevel.Optimal, true)) zlib.Write(new byte[64], 0, 64);
            N geometry = Node("Geometry", 2000L, ObjectName("Body", "Geometry"), "Mesh");
            geometry.Children.Add(Node("Vertices", new ClaimedArray { Type = 'd', Count = claimedCount, Payload = packed.ToArray() }));
            N objects = Node("Objects");
            objects.Children.Add(Node("Model", 1000L, ObjectName("Body", "Model"), "Mesh"));
            objects.Children.Add(geometry);
            N connections = Node("Connections");
            connections.Children.Add(Node("C", "OO", 2000L, 1000L));
            connections.Children.Add(Node("C", "OO", 1000L, 0L));
            N root = Node("");
            root.Children.Add(Node("FBXHeaderExtension"));
            root.Children.Add(objects);
            root.Children.Add(connections);
            return WriteBinary(root);
        }

        private static byte[] WriteBinary(N root)
        {
            using MemoryStream stream = new();
            using BinaryWriter writer = new(stream);
            writer.Write(Encoding.ASCII.GetBytes("Kaydara FBX Binary  \0\u001a\0"));
            writer.Write(7400u);
            foreach (N top in root.Children) Write(writer, top);
            writer.Write(new byte[13]);
            writer.Flush();
            return stream.ToArray();
        }

        private static void WriteText(StringBuilder text, N node, int depth)
        {
            string indent = new(' ', depth * 3);
            _ = text.Append(indent).Append(node.Name).Append(": ");
            bool first = true;
            foreach (object prop in node.Props)
            {
                if (!first) _ = text.Append(',');
                first = false;
                switch (prop)
                {
                    case string s:
                        _ = text.Append('"').Append(s.Replace("\\", "\\\\").Replace("\"", "\\\"")).Append('"');
                        break;
                    case double d: _ = text.Append(d.ToString("R", CultureInfo.InvariantCulture)); break;
                    case int i: _ = text.Append(i); break;
                    case long l: _ = text.Append(l); break;
                    // Written as the size marker plus an `a:` block, like the real format.
                    case double[] doubles:
                        _ = text.Append('*').Append(doubles.Length).Append(" { a: ");
                        for (int i = 0; i < doubles.Length; i++)
                        {
                            if (i > 0) _ = text.Append(',');
                            _ = text.Append(doubles[i].ToString("R", CultureInfo.InvariantCulture));
                        }
                        _ = text.Append(" }");
                        break;
                    case int[] ints:
                        _ = text.Append('*').Append(ints.Length).Append(" { a: ");
                        for (int i = 0; i < ints.Length; i++)
                        {
                            if (i > 0) _ = text.Append(',');
                            _ = text.Append(ints[i]);
                        }
                        _ = text.Append(" }");
                        break;
                    default: throw new InvalidOperationException("Unsupported FBX test property " + prop.GetType());
                }
            }
            if (node.Children.Count == 0)
            {
                _ = text.Append('\n');
                return;
            }
            _ = text.Append(" {\n");
            foreach (N child in node.Children) WriteText(text, child, depth + 1);
            _ = text.Append(indent).Append("}\n");
        }

        private static void Write(BinaryWriter writer, N node)
        {
            long start = writer.BaseStream.Position;
            writer.Write(0u); // end offset, patched below
            writer.Write((uint)node.Props.Count);
            writer.Write(0u); // property list length, patched below
            byte[] name = Encoding.ASCII.GetBytes(node.Name);
            writer.Write((byte)name.Length);
            writer.Write(name);
            long propertiesStart = writer.BaseStream.Position;
            foreach (object prop in node.Props) WriteProperty(writer, prop, node.Compress);
            long propertiesEnd = writer.BaseStream.Position;
            foreach (N child in node.Children) Write(writer, child);
            if (node.Children.Count > 0) writer.Write(new byte[13]);
            long end = writer.BaseStream.Position;
            writer.BaseStream.Position = start;
            writer.Write((uint)end);
            writer.Write((uint)node.Props.Count);
            writer.Write((uint)(propertiesEnd - propertiesStart));
            writer.BaseStream.Position = end;
        }

        private static void WriteProperty(BinaryWriter writer, object value, bool compress)
        {
            switch (value)
            {
                case int i: writer.Write((byte)'I'); writer.Write(i); break;
                case long l: writer.Write((byte)'L'); writer.Write(l); break;
                case double d: writer.Write((byte)'D'); writer.Write(d); break;
                case string s:
                    {
                        byte[] bytes = Encoding.UTF8.GetBytes(s);
                        writer.Write((byte)'S'); writer.Write((uint)bytes.Length); writer.Write(bytes);
                        break;
                    }
                case double[] doubles: WriteArray(writer, 'd', doubles.Length, compress, w => { foreach (double d in doubles) w.Write(d); }); break;
                case int[] ints: WriteArray(writer, 'i', ints.Length, compress, w => { foreach (int i in ints) w.Write(i); }); break;
                case ClaimedArray claimed:
                    writer.Write((byte)claimed.Type);
                    writer.Write((uint)claimed.Count);
                    writer.Write(1u);
                    writer.Write((uint)claimed.Payload.Length);
                    writer.Write(claimed.Payload);
                    break;
                default: throw new InvalidOperationException("Unsupported FBX test property " + value.GetType());
            }
        }

        private static void WriteArray(BinaryWriter writer, char type, int count, bool compress, Action<BinaryWriter> write)
        {
            using MemoryStream raw = new();
            using (BinaryWriter inner = new(raw, Encoding.UTF8, true)) write(inner);
            byte[] data = raw.ToArray();
            if (compress)
            {
                using MemoryStream packed = new();
                using (ZLibStream zlib = new(packed, CompressionLevel.Optimal, true)) zlib.Write(data, 0, data.Length);
                data = packed.ToArray();
            }
            writer.Write((byte)type);
            writer.Write((uint)count);
            writer.Write(compress ? 1u : 0u);
            writer.Write((uint)data.Length);
            writer.Write(data);
        }
    }
}
