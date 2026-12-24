using System;

namespace BeatArenhax.CustomAvatars
{
    // 4x4 matrices as double[16], column-major like FBX and glTF: element (row, column) is at
    // [column * 4 + row]. Shared by the FBX importer's scene, mesh and skin code.
    internal static class Mat4d
    {
        internal static double[] Identity() => [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1];

        internal static double[] TrsMatrix(GltfDocument.Node node)
        {
            double x = node.Rotation[0], y = node.Rotation[1], z = node.Rotation[2], w = node.Rotation[3];
            double[] m = new double[16];
            double sx = node.Scale[0], sy = node.Scale[1], sz = node.Scale[2];
            m[0] = (1 - (2 * ((y * y) + (z * z)))) * sx;
            m[1] = 2 * ((x * y) + (z * w)) * sx;
            m[2] = 2 * ((x * z) - (y * w)) * sx;
            m[4] = 2 * ((x * y) - (z * w)) * sy;
            m[5] = (1 - (2 * ((x * x) + (z * z)))) * sy;
            m[6] = 2 * ((y * z) + (x * w)) * sy;
            m[8] = 2 * ((x * z) + (y * w)) * sz;
            m[9] = 2 * ((y * z) - (x * w)) * sz;
            m[10] = (1 - (2 * ((x * x) + (y * y)))) * sz;
            m[12] = node.Translation[0];
            m[13] = node.Translation[1];
            m[14] = node.Translation[2];
            m[15] = 1;
            return m;
        }

        internal static double[] Multiply(double[] a, double[] b)
        {
            double[] result = new double[16];
            for (int column = 0; column < 4; column++)
                for (int row = 0; row < 4; row++)
                {
                    double sum = 0;
                    for (int k = 0; k < 4; k++) sum += a[(k * 4) + row] * b[(column * 4) + k];
                    result[(column * 4) + row] = sum;
                }
            return result;
        }

        internal static double[] Invert(double[] m)
        {
            double[] inv = new double[16];
            inv[0] = (m[5] * m[10] * m[15]) - (m[5] * m[11] * m[14]) - (m[9] * m[6] * m[15]) + (m[9] * m[7] * m[14]) + (m[13] * m[6] * m[11]) - (m[13] * m[7] * m[10]);
            inv[4] = (-m[4] * m[10] * m[15]) + (m[4] * m[11] * m[14]) + (m[8] * m[6] * m[15]) - (m[8] * m[7] * m[14]) - (m[12] * m[6] * m[11]) + (m[12] * m[7] * m[10]);
            inv[8] = (m[4] * m[9] * m[15]) - (m[4] * m[11] * m[13]) - (m[8] * m[5] * m[15]) + (m[8] * m[7] * m[13]) + (m[12] * m[5] * m[11]) - (m[12] * m[7] * m[9]);
            inv[12] = (-m[4] * m[9] * m[14]) + (m[4] * m[10] * m[13]) + (m[8] * m[5] * m[14]) - (m[8] * m[6] * m[13]) - (m[12] * m[5] * m[10]) + (m[12] * m[6] * m[9]);
            inv[1] = (-m[1] * m[10] * m[15]) + (m[1] * m[11] * m[14]) + (m[9] * m[2] * m[15]) - (m[9] * m[3] * m[14]) - (m[13] * m[2] * m[11]) + (m[13] * m[3] * m[10]);
            inv[5] = (m[0] * m[10] * m[15]) - (m[0] * m[11] * m[14]) - (m[8] * m[2] * m[15]) + (m[8] * m[3] * m[14]) + (m[12] * m[2] * m[11]) - (m[12] * m[3] * m[10]);
            inv[9] = (-m[0] * m[9] * m[15]) + (m[0] * m[11] * m[13]) + (m[8] * m[1] * m[15]) - (m[8] * m[3] * m[13]) - (m[12] * m[1] * m[11]) + (m[12] * m[3] * m[9]);
            inv[13] = (m[0] * m[9] * m[14]) - (m[0] * m[10] * m[13]) - (m[8] * m[1] * m[14]) + (m[8] * m[2] * m[13]) + (m[12] * m[1] * m[10]) - (m[12] * m[2] * m[9]);
            inv[2] = (m[1] * m[6] * m[15]) - (m[1] * m[7] * m[14]) - (m[5] * m[2] * m[15]) + (m[5] * m[3] * m[14]) + (m[13] * m[2] * m[7]) - (m[13] * m[3] * m[6]);
            inv[6] = (-m[0] * m[6] * m[15]) + (m[0] * m[7] * m[14]) + (m[4] * m[2] * m[15]) - (m[4] * m[3] * m[14]) - (m[12] * m[2] * m[7]) + (m[12] * m[3] * m[6]);
            inv[10] = (m[0] * m[5] * m[15]) - (m[0] * m[7] * m[13]) - (m[4] * m[1] * m[15]) + (m[4] * m[3] * m[13]) + (m[12] * m[1] * m[7]) - (m[12] * m[3] * m[5]);
            inv[14] = (-m[0] * m[5] * m[14]) + (m[0] * m[6] * m[13]) + (m[4] * m[1] * m[14]) - (m[4] * m[2] * m[13]) - (m[12] * m[1] * m[6]) + (m[12] * m[2] * m[5]);
            inv[3] = (-m[1] * m[6] * m[11]) + (m[1] * m[7] * m[10]) + (m[5] * m[2] * m[11]) - (m[5] * m[3] * m[10]) - (m[9] * m[2] * m[7]) + (m[9] * m[3] * m[6]);
            inv[7] = (m[0] * m[6] * m[11]) - (m[0] * m[7] * m[10]) - (m[4] * m[2] * m[11]) + (m[4] * m[3] * m[10]) + (m[8] * m[2] * m[7]) - (m[8] * m[3] * m[6]);
            inv[11] = (-m[0] * m[5] * m[11]) + (m[0] * m[7] * m[9]) + (m[4] * m[1] * m[11]) - (m[4] * m[3] * m[9]) - (m[8] * m[1] * m[7]) + (m[8] * m[3] * m[5]);
            inv[15] = (m[0] * m[5] * m[10]) - (m[0] * m[6] * m[9]) - (m[4] * m[1] * m[10]) + (m[4] * m[2] * m[9]) + (m[8] * m[1] * m[6]) - (m[8] * m[2] * m[5]);
            double det = (m[0] * inv[0]) + (m[1] * inv[4]) + (m[2] * inv[8]) + (m[3] * inv[12]);
            if (Math.Abs(det) < 1e-20) return Identity();
            for (int i = 0; i < 16; i++) inv[i] /= det;
            return inv;
        }

        // Conjugates by the X reflection: an entry changes sign when exactly one of its row and column is X.
        internal static double[] MirrorMatrix(double[] m)
        {
            double[] result = (double[])m.Clone();
            for (int column = 0; column < 4; column++)
                for (int row = 0; row < 4; row++)
                    if (column == 0 != (row == 0)) result[(column * 4) + row] = -result[(column * 4) + row];
            return result;
        }

        internal static double MaxDifference(double[] a, double[] b)
        {
            double max = 0;
            for (int i = 0; i < 16; i++) max = Math.Max(max, Math.Abs(a[i] - b[i]));
            return max;
        }

        // Applies `m` to a point (translate) or a direction; a null matrix leaves the vector unchanged.
        internal static void Transform(double[] m, ref double x, ref double y, ref double z, bool translate)
        {
            if (m == null) return;
            double tx = (m[0] * x) + (m[4] * y) + (m[8] * z) + (translate ? m[12] : 0);
            double ty = (m[1] * x) + (m[5] * y) + (m[9] * z) + (translate ? m[13] : 0);
            double tz = (m[2] * x) + (m[6] * y) + (m[10] * z) + (translate ? m[14] : 0);
            (x, y, z) = (tx, ty, tz);
        }
    }

    // Quaternions as [x, y, z, w].
    internal static class Quatd
    {
        private static readonly int[][] EulerAxes =
        [
            [0, 1, 2], [0, 2, 1], [1, 2, 0], [1, 0, 2], [2, 0, 1], [2, 1, 0],
        ];

        // FBX composes rotations in the order named by RotationOrder with the first axis applied first,
        // so XYZ means Rz * Ry * Rx.
        internal static double[] EulerToQuaternion(double[] degrees, int order)
        {
            int[] axes = EulerAxes[order is >= 0 and < 6 ? order : 0];
            double[] result = [0, 0, 0, 1];
            foreach (int axis in axes)
            {
                double half = degrees[axis] * Math.PI / 360.0;
                double[] q = [0, 0, 0, Math.Cos(half)];
                q[axis] = Math.Sin(half);
                result = QuaternionMultiply(q, result);
            }
            return result;
        }

        internal static double[] QuaternionMultiply(double[] a, double[] b) =>
        [
            (a[3] * b[0]) + (a[0] * b[3]) + (a[1] * b[2]) - (a[2] * b[1]),
            (a[3] * b[1]) - (a[0] * b[2]) + (a[1] * b[3]) + (a[2] * b[0]),
            (a[3] * b[2]) + (a[0] * b[1]) - (a[1] * b[0]) + (a[2] * b[3]),
            (a[3] * b[3]) - (a[0] * b[0]) - (a[1] * b[1]) - (a[2] * b[2]),
        ];

        internal static double[] Conjugate(double[] q) => [-q[0], -q[1], -q[2], q[3]];

        // Rotates (x, y, z) by the unit quaternion q, in single precision:
        // v' = v + 2 * cross(q.xyz, cross(q.xyz, v) + w * v)
        internal static void Rotate(float[] q, ref float x, ref float y, ref float z)
        {
            float qx = q[0], qy = q[1], qz = q[2], qw = q[3];
            float cx = (qy * z) - (qz * y) + (qw * x);
            float cy = (qz * x) - (qx * z) + (qw * y);
            float cz = (qx * y) - (qy * x) + (qw * z);
            (x, y, z) = (x + (2f * ((qy * cz) - (qz * cy))), y + (2f * ((qz * cx) - (qx * cz))), z + (2f * ((qx * cy) - (qy * cx))));
        }
    }
}
