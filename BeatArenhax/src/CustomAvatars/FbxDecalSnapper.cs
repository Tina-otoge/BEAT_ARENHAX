using System;
using System.Collections.Generic;

namespace BeatArenhax.CustomAvatars
{
    // FBX import, decal stage.
    //
    // Unity rips draw the hair "angelring" as a shell floating a few centimetres off the braids,
    // because the game's shader only ever shows it through the hair's stencil. Our materials have no
    // stencil, so the shell hangs in the air around the head. Each of its vertices is pulled onto the
    // nearest point of the surface beneath it, which makes the ring lie on the hair instead.
    internal sealed partial class FbxImporter
    {
        private void SnapDecalsToBase()
        {
            for (int i = 0; i < _doc.Nodes.Count; i++)
            {
                GltfDocument.Node node = _doc.Nodes[i];
                // Decal meshes are named after the sheet they use ("hair_angelring"), not after the
                // material, so the node name is what identifies them here.
                if (node.Mesh < 0 || node.Name.IndexOf("angelring", StringComparison.OrdinalIgnoreCase) < 0) continue;
                string baseName = node.Name.Replace("angelring", "hair", StringComparison.OrdinalIgnoreCase);
                GltfDocument.Node target = FindBaseNode(baseName);
                if (target == null || target.Mesh < 0) continue;
                _ = SnapMesh(_doc.Meshes[node.Mesh], _doc.Meshes[target.Mesh], 0.25);
            }
        }

        private GltfDocument.Node FindBaseNode(string wanted)
        {
            GltfDocument.Node best = null;
            foreach (GltfDocument.Node node in _doc.Nodes)
            {
                if (node.Mesh < 0) continue;
                if (node.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase)) return node;
                if (node.Name.Contains("hair", StringComparison.OrdinalIgnoreCase)
                    && !node.Name.Contains("angelring", StringComparison.OrdinalIgnoreCase))
                    best ??= node;
            }
            return best;
        }

        // Moves every vertex of `decal` onto the closest triangle of `target`, away from the head, and
        // returns how many were moved. `limit` keeps a stray vertex from being dragged to distant hair.
        private int SnapMesh(GltfDocument.Mesh decal, GltfDocument.Mesh target, double limit)
        {
            List<double[]> tris = [];
            foreach (GltfDocument.Primitive prim in target.Primitives)
            {
                if (!prim.Attributes.TryGetValue("POSITION", out int accessor)) continue;
                float[] points = ReadPositions(accessor, out int count);
                if (points == null) continue;
                int[] indices = prim.Indices >= 0 ? (ReadIndices(prim.Indices) ?? []) : [];
                if (indices.Length == 0)
                {
                    for (int i = 0; i + 2 < count; i += 3) AddTriangle(tris, points, i, i + 1, i + 2);
                }
                else
                {
                    for (int i = 0; i + 2 < indices.Length; i += 3)
                        AddTriangle(tris, points, indices[i], indices[i + 1], indices[i + 2]);
                }
            }
            if (tris.Count == 0) return 0;

            int moved = 0;
            foreach (GltfDocument.Primitive prim in decal.Primitives)
            {
                if (!prim.Attributes.TryGetValue("POSITION", out int accessor)) continue;
                float[] positions = ReadPositions(accessor, out int count);
                if (positions == null) continue;
                for (int v = 0; v < count; v++)
                {
                    double x = positions[v * 3], y = positions[(v * 3) + 1], z = positions[(v * 3) + 2];
                    if (!ClosestPoint(tris, x, y, z, limit, out double qx, out double qy, out double qz)) continue;
                    positions[v * 3] = (float)qx;
                    positions[(v * 3) + 1] = (float)qy;
                    positions[(v * 3) + 2] = (float)qz;
                    moved++;
                }
                // Replace the accessor: the old data stays in the buffer and is simply not referenced.
                prim.Attributes["POSITION"] = AddFloats(positions, "VEC3");
            }
            return moved;
        }

        // Reads a position accessor straight from the stream being written; ReadFloats goes through the
        // document's published Buffers, which do not exist yet during import.
        private float[] ReadPositions(int accessorIndex, out int count)
        {
            count = 0;
            if (accessorIndex < 0 || accessorIndex >= _doc.Accessors.Count) return null;
            GltfDocument.Accessor accessor = _doc.Accessors[accessorIndex];
            if (accessor.BufferView < 0 || accessor.BufferView >= _doc.BufferViews.Count) return null;
            GltfDocument.BufferView view = _doc.BufferViews[accessor.BufferView];
            int elements = accessor.Count * 3;
            long start = (long)view.ByteOffset + accessor.ByteOffset;
            if (accessor.ComponentType != 5126 || start < 0 || start + (elements * 4L) > _buffer.Length) return null;
            float[] values = new float[elements];
            Buffer.BlockCopy(_buffer.GetBuffer(), (int)start, values, 0, elements * 4);
            count = accessor.Count;
            return values;
        }

        // The same, for the 32-bit index accessors AddIndices writes.
        private int[] ReadIndices(int accessorIndex)
        {
            if (accessorIndex < 0 || accessorIndex >= _doc.Accessors.Count) return null;
            GltfDocument.Accessor accessor = _doc.Accessors[accessorIndex];
            if (accessor.BufferView < 0 || accessor.BufferView >= _doc.BufferViews.Count) return null;
            GltfDocument.BufferView view = _doc.BufferViews[accessor.BufferView];
            long start = (long)view.ByteOffset + accessor.ByteOffset;
            if (accessor.ComponentType != 5125 || start < 0 || start + (accessor.Count * 4L) > _buffer.Length) return null;
            int[] values = new int[accessor.Count];
            Buffer.BlockCopy(_buffer.GetBuffer(), (int)start, values, 0, accessor.Count * 4);
            return values;
        }

        private static void AddTriangle(List<double[]> tris, float[] points, int a, int b, int c)
        {
            if (((a * 3) + 2 >= points.Length) || ((b * 3) + 2 >= points.Length) || ((c * 3) + 2 >= points.Length)) return;
            tris.Add(
            [
                points[a * 3], points[(a * 3) + 1], points[(a * 3) + 2],
                points[b * 3], points[(b * 3) + 1], points[(b * 3) + 2],
                points[c * 3], points[(c * 3) + 1], points[(c * 3) + 2],
            ]);
        }

        // Nearest point on any triangle, or false when the nearest is further than `limit`.
        private static bool ClosestPoint(List<double[]> tris, double x, double y, double z, double limit,
            out double qx, out double qy, out double qz)
        {
            qx = qy = qz = 0;
            double best = limit * limit;
            bool found = false;
            foreach (double[] t in tris)
            {
                ClosestOnTriangle(x, y, z, t, out double px, out double py, out double pz, out double distance);
                if (distance >= best) continue;
                best = distance;
                qx = px;
                qy = py;
                qz = pz;
                found = true;
            }
            return found;
        }

        // Closest point on one triangle (Ericson, Real-Time Collision Detection), with squared distance.
        private static void ClosestOnTriangle(double px, double py, double pz, double[] t,
            out double qx, out double qy, out double qz, out double distance)
        {
            double ax = t[0], ay = t[1], az = t[2];
            double bx = t[3], by = t[4], bz = t[5];
            double cx = t[6], cy = t[7], cz = t[8];
            double abx = bx - ax, aby = by - ay, abz = bz - az;
            double acx = cx - ax, acy = cy - ay, acz = cz - az;
            double apx = px - ax, apy = py - ay, apz = pz - az;
            double d1 = (abx * apx) + (aby * apy) + (abz * apz);
            double d2 = (acx * apx) + (acy * apy) + (acz * apz);
            if (d1 <= 0 && d2 <= 0) { qx = ax; qy = ay; qz = az; distance = (apx * apx) + (apy * apy) + (apz * apz); return; }
            double bpx = px - bx, bpy = py - by, bpz = pz - bz;
            double d3 = (abx * bpx) + (aby * bpy) + (abz * bpz);
            double d4 = (acx * bpx) + (acy * bpy) + (acz * bpz);
            if (d3 >= 0 && d4 <= d3) { qx = bx; qy = by; qz = bz; distance = (bpx * bpx) + (bpy * bpy) + (bpz * bpz); return; }
            double vc = (d1 * d4) - (d3 * d2);
            if (vc <= 0 && d1 >= 0 && d3 <= 0)
            {
                double v = d1 / (d1 - d3);
                qx = ax + (v * abx); qy = ay + (v * aby); qz = az + (v * abz);
                distance = Sq(px - qx, py - qy, pz - qz);
                return;
            }
            double cpx = px - cx, cpy = py - cy, cpz = pz - cz;
            double d5 = (abx * cpx) + (aby * cpy) + (abz * cpz);
            double d6 = (acx * cpx) + (acy * cpy) + (acz * cpz);
            if (d6 >= 0 && d5 <= d6) { qx = cx; qy = cy; qz = cz; distance = (cpx * cpx) + (cpy * cpy) + (cpz * cpz); return; }
            double vb = (d5 * d2) - (d1 * d6);
            if (vb <= 0 && d2 >= 0 && d6 <= 0)
            {
                double w = d2 / (d2 - d6);
                qx = ax + (w * acx); qy = ay + (w * acy); qz = az + (w * acz);
                distance = Sq(px - qx, py - qy, pz - qz);
                return;
            }
            double va = (d3 * d6) - (d5 * d4);
            if (va <= 0 && (d4 - d3) >= 0 && (d5 - d6) >= 0)
            {
                double w = (d4 - d3) / (d4 - d3 + (d5 - d6));
                qx = bx + (w * (cx - bx)); qy = by + (w * (cy - by)); qz = bz + (w * (cz - bz));
                distance = Sq(px - qx, py - qy, pz - qz);
                return;
            }
            double denom = 1.0 / (va + vb + vc);
            double vv = vb * denom;
            double ww = vc * denom;
            qx = ax + (abx * vv) + (acx * ww);
            qy = ay + (aby * vv) + (acy * ww);
            qz = az + (abz * vv) + (acz * ww);
            distance = Sq(px - qx, py - qy, pz - qz);
        }

        private static double Sq(double x, double y, double z) => (x * x) + (y * y) + (z * z);
    }
}
