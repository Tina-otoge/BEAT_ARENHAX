using System;
using System.Collections.Generic;
using static BeatArenhax.CustomAvatars.Mat4d;
using static BeatArenhax.CustomAvatars.Quatd;

namespace BeatArenhax.CustomAvatars
{
    // FBX import, scene graph stage: node hierarchy and local transforms, the skin bind pose, and the
    // handedness of the file.
    internal sealed partial class FbxImporter
    {
        private void BuildNodes()
        {
            BreakParentCycles();
            HashSet<long> hasChildren = [.. _parentOf.Values];
            foreach (long id in _modelOrder)
            {
                FbxNode model = _models[id];
                // Leaf Null nodes are physics colliders and markers. Keeping them would only confuse
                // bone-name matching ("Magica Capsule Collider (LeftLeg)" is not the left leg). Unity
                // rips also write real skeleton bones as Null, though, so a leaf Null that is exactly a
                // humanoid bone name ("L_Hand", "L_Foot") is kept.
                if (model.Text(2) == "Null" && !hasChildren.Contains(id) && !_geometryOf.ContainsKey(id)
                    && !HumanoidMap.NamesBone(model.Text(1))) continue;
                GltfDocument.Node node = new() { Name = model.Text(1) };
                ReadTransform(model, node);
                _nodeIndex[id] = _doc.Nodes.Count;
                _doc.Nodes.Add(node);
            }

            Dictionary<int, List<int>> children = [];
            foreach (long id in _modelOrder)
            {
                if (!_nodeIndex.TryGetValue(id, out int index)) continue;
                if (_parentOf.TryGetValue(id, out long parent) && _nodeIndex.TryGetValue(parent, out int parentIndex))
                {
                    _doc.Nodes[index].Parent = parentIndex;
                    if (!children.TryGetValue(parentIndex, out List<int> list)) children[parentIndex] = list = [];
                    list.Add(index);
                }
            }
            foreach ((int parent, List<int> list) in children) _doc.Nodes[parent].Children = [.. list];
            for (int i = 0; i < _doc.Nodes.Count; i++)
                if (_doc.Nodes[i].Name.Length > 0) _ = _doc.NodeByName.TryAdd(_doc.Nodes[i].Name, i);
        }

        // A corrupt file can connect models in a loop (A under B under A). Each parent chain is walked
        // once; the link that closes a loop is removed, which makes that model a scene root.
        private void BreakParentCycles()
        {
            HashSet<long> done = [];
            HashSet<long> path = [];
            foreach (long id in _modelOrder)
            {
                long current = id;
                while (!done.Contains(current) && path.Add(current))
                {
                    if (!_parentOf.TryGetValue(current, out long parent)) break;
                    if (path.Contains(parent))
                    {
                        _ = _parentOf.Remove(current);
                        string name = _models.TryGetValue(current, out FbxNode model) ? model.Text(1) : current.ToString();
                        _doc.Warnings.Add($"FBX model '{name}' is its own ancestor; parent link removed");
                        break;
                    }
                    current = parent;
                }
                done.UnionWith(path);
                path.Clear();
            }
        }

        private static double[] Property(FbxNode model, string name, double x, double y, double z, out bool found)
        {
            found = false;
            FbxNode properties = model.Child("Properties70");
            if (properties != null)
                foreach (FbxNode p in properties.ChildrenNamed("P"))
                    if (p.Text(0) == name)
                    {
                        found = true;
                        return [p.Double(4), p.Double(5), p.Double(6)];
                    }
            return [x, y, z];
        }

        private static int RotationOrder(FbxNode model)
        {
            FbxNode properties = model.Child("Properties70");
            if (properties != null)
                foreach (FbxNode p in properties.ChildrenNamed("P"))
                    if (p.Text(0) == "RotationOrder") return (int)p.Long(4);
            return 0;
        }

        private static void ReadTransform(FbxNode model, GltfDocument.Node node)
        {
            double[] translation = Property(model, "Lcl Translation", 0, 0, 0, out _);
            double[] rotation = Property(model, "Lcl Rotation", 0, 0, 0, out _);
            double[] scale = Property(model, "Lcl Scaling", 1, 1, 1, out _);
            int order = RotationOrder(model);
            double[] q = EulerToQuaternion(rotation, order);
            double[] pre = Property(model, "PreRotation", 0, 0, 0, out bool hasPre);
            double[] post = Property(model, "PostRotation", 0, 0, 0, out bool hasPost);
            if (hasPre) q = QuaternionMultiply(EulerToQuaternion(pre, 0), q);
            if (hasPost) q = QuaternionMultiply(q, Conjugate(EulerToQuaternion(post, 0)));
            double length = Math.Sqrt((q[0] * q[0]) + (q[1] * q[1]) + (q[2] * q[2]) + (q[3] * q[3]));
            if (length > 0) for (int i = 0; i < 4; i++) q[i] /= length;
            node.Translation = [(float)translation[0], (float)translation[1], (float)translation[2]];
            node.Rotation = [(float)q[0], (float)q[1], (float)q[2], (float)q[3]];
            node.Scale = [(float)scale[0], (float)scale[1], (float)scale[2]];
        }

        // Collects `index` and its uncached ancestors into `chain`, nearest first, and returns the first
        // cached ancestor or -1. Iterative and bounded by the node count, so neither a deep hierarchy nor
        // a loop can overflow the stack.
        private int UncachedChain(int index, double[][] cache, List<int> chain)
        {
            chain.Clear();
            int current = index;
            while (current >= 0 && cache[current] == null && chain.Count < cache.Length)
            {
                chain.Add(current);
                int parent = _doc.Nodes[current].Parent;
                current = parent == current ? -1 : parent;
            }
            return current >= 0 && cache[current] != null ? current : -1;
        }

        // ---- bind pose ----

        // The node transforms in an FBX can be a posed or animated state, while the skin is only correct
        // for the pose the clusters were bound in (TransformLink, the bone's global matrix at bind time).
        // Rippers exporting a prefab often leave the nodes in a different pose. The bind pose is what the
        // mesh is authored for, so bones with a cluster take their rest transform from it.
        private void ApplyBindPose()
        {
            Dictionary<int, double[]> links = [];
            foreach (List<long> clusters in _clustersOf.Values)
                foreach (long cluster in clusters)
                {
                    if (!_boneOf.TryGetValue(cluster, out long bone) || !_nodeIndex.TryGetValue(bone, out int node)) continue;
                    double[] link = _deformers[cluster].Child("TransformLink")?.Doubles();
                    if (link is { Length: 16 }) _ = links.TryAdd(node, link);
                }
            if (links.Count == 0) return;

            // Resolved root first, so every node sees its parent's corrected bind global.
            double[][] bind = new double[_doc.Nodes.Count][];
            List<int> chain = [];
            for (int i = 0; i < bind.Length; i++)
            {
                if (bind[i] != null) continue;
                int ancestor = UncachedChain(i, bind, chain);
                double[] parent = ancestor >= 0 ? bind[ancestor] : Identity();
                for (int k = chain.Count - 1; k >= 0; k--)
                {
                    int index = chain[k];
                    GltfDocument.Node node = _doc.Nodes[index];
                    double[] global = Multiply(parent, TrsMatrix(node));
                    if (links.TryGetValue(index, out double[] link) && MaxDifference(global, link) > 1e-4)
                    {
                        SetTransform(node, Multiply(Invert(parent), link));
                        global = link;
                    }
                    bind[index] = global;
                    parent = global;
                }
            }
        }

        private static void SetTransform(GltfDocument.Node node, double[] m)
        {
            double[] scale =
            [
                Math.Sqrt((m[0] * m[0]) + (m[1] * m[1]) + (m[2] * m[2])),
                Math.Sqrt((m[4] * m[4]) + (m[5] * m[5]) + (m[6] * m[6])),
                Math.Sqrt((m[8] * m[8]) + (m[9] * m[9]) + (m[10] * m[10])),
            ];
            for (int i = 0; i < 3; i++) if (scale[i] < 1e-9) scale[i] = 1;
            double[] r = new double[9];
            for (int c = 0; c < 3; c++)
                for (int row = 0; row < 3; row++)
                    r[(c * 3) + row] = m[(c * 4) + row] / scale[c];
            // r is column-major: r[c * 3 + row]
            double trace = r[0] + r[4] + r[8];
            double x, y, z, w;
            if (trace > 0)
            {
                double s = Math.Sqrt(trace + 1) * 2;
                w = 0.25 * s;
                x = (r[5] - r[7]) / s;
                y = (r[6] - r[2]) / s;
                z = (r[1] - r[3]) / s;
            }
            else if (r[0] > r[4] && r[0] > r[8])
            {
                double s = Math.Sqrt(1 + r[0] - r[4] - r[8]) * 2;
                w = (r[5] - r[7]) / s;
                x = 0.25 * s;
                y = (r[3] + r[1]) / s;
                z = (r[6] + r[2]) / s;
            }
            else if (r[4] > r[8])
            {
                double s = Math.Sqrt(1 + r[4] - r[0] - r[8]) * 2;
                w = (r[6] - r[2]) / s;
                x = (r[3] + r[1]) / s;
                y = 0.25 * s;
                z = (r[7] + r[5]) / s;
            }
            else
            {
                double s = Math.Sqrt(1 + r[8] - r[0] - r[4]) * 2;
                w = (r[1] - r[3]) / s;
                x = (r[6] + r[2]) / s;
                y = (r[7] + r[5]) / s;
                z = 0.25 * s;
            }
            double length = Math.Sqrt((x * x) + (y * y) + (z * z) + (w * w));
            node.Translation = [(float)m[12], (float)m[13], (float)m[14]];
            node.Rotation = [(float)(x / length), (float)(y / length), (float)(z / length), (float)(w / length)];
            node.Scale = [(float)scale[0], (float)scale[1], (float)scale[2]];
        }

        // ---- handedness ----

        // Unity rippers write left-handed Unity coordinates into a file that claims to be right-handed,
        // Blender and Mixamo write genuinely right-handed data. The skeleton tells which one this is: in
        // a right-handed Y-up world the character's left side is cross(up, forward).
        private void DetectHandedness()
        {
            Dictionary<HumanoidBone, int> map = HumanoidMap.Resolve(_doc, out _);
            if (map == null
                || !map.TryGetValue(HumanoidBone.LeftUpperLeg, out int leftLeg)
                || !map.TryGetValue(HumanoidBone.RightUpperLeg, out int rightLeg)
                || !map.TryGetValue(HumanoidBone.LeftFoot, out int foot)
                || !map.TryGetValue(HumanoidBone.LeftToes, out int toes))
                return;
            double[] left = _globals[leftLeg];
            double[] right = _globals[rightLeg];
            double[] footMatrix = _globals[foot];
            double[] toeMatrix = _globals[toes];
            double forwardX = toeMatrix[12] - footMatrix[12];
            double forwardZ = toeMatrix[14] - footMatrix[14];
            double sideX = left[12] - right[12];
            double sideZ = left[14] - right[14];
            if ((forwardX * forwardX) + (forwardZ * forwardZ) < 1e-10) return;
            _mirrored = (sideX * forwardZ) - (sideZ * forwardX) < 0;
        }

        // Global matrix of every node from its local TRS; roots keep their local matrix as is.
        private double[][] Globals()
        {
            double[][] globals = new double[_doc.Nodes.Count][];
            List<int> chain = [];
            for (int i = 0; i < globals.Length; i++)
            {
                if (globals[i] != null) continue;
                int ancestor = UncachedChain(i, globals, chain);
                double[] parent = ancestor >= 0 ? globals[ancestor] : null;
                for (int k = chain.Count - 1; k >= 0; k--)
                {
                    int index = chain[k];
                    double[] local = TrsMatrix(_doc.Nodes[index]);
                    globals[index] = parent != null ? Multiply(parent, local) : local;
                    parent = globals[index];
                }
            }
            return globals;
        }

        private void MirrorNodes()
        {
            foreach (GltfDocument.Node node in _doc.Nodes)
            {
                node.Translation[0] = -node.Translation[0];
                node.Rotation[1] = -node.Rotation[1];
                node.Rotation[2] = -node.Rotation[2];
            }
        }
    }
}
