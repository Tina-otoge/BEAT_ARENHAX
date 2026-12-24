using System;

namespace BeatArenhax.CustomAvatars
{
    // Finger folding maths for a custom avatar: replaying the game's own finger bend on a different rig.
    //
    // The game folds its characters' fingers itself (a FingerController on each of the 30 finger joints,
    // driven by the trigger for the player and by instrument poses for the band members). A custom rig
    // has no such components, so the only thing to do is follow those joints. The catch is that a
    // finger is the one part of the pose that cannot be mirrored in world space: nothing tracks it, and
    // where the bone points in the room carries no meaning - what the game expresses is how far the
    // joint has bent away from an open hand.
    //
    // So the bend is measured as the difference between the source joint's current local rotation and
    // its local rotation in the open hand (the skin's bind pose), and applied on the custom joint as a
    // turn of the same size, about an axis taken from the custom model's own anatomy. Two rigs never
    // share bone axes - a VRM hand bone can have its fingers along any local axis - so "the corresponding
    // axis" is what the custom hand's own geometry says, never what a mapping between the two rigs' bone
    // frames happens to produce. Derived from bone frames, the axis leans out of the plane the finger
    // actually moves in, and the lean swings the fingers across the knuckles instead of into the palm.
    //
    // Kept free of UnityEngine so the standalone self-tests can cover it, as AvatarHeadTurn and
    // AvatarArmStretch are. Quaternions are passed as separate x, y, z, w floats in Unity's order.
    internal static class AvatarFingerFold
    {
        internal const float Epsilon = 0.000001f;

        // A rotation as a unit axis and an angle in degrees (0..180).
        internal readonly struct Turn
        {
            internal readonly float X, Y, Z, Degrees;

            internal Turn(float x, float y, float z, float degrees)
            {
                X = x;
                Y = y;
                Z = z;
                Degrees = degrees;
            }
        }

        // How far a joint has turned away from its open hand, in degrees, read from the two local
        // rotations. The game only ever curls inward, so the size of the turn is the whole answer and
        // its direction needs no interpretation.
        internal static float BendDegrees(
            float restX, float restY, float restZ, float restW,
            float nowX, float nowY, float nowZ, float nowW)
        {
            // inverse(rest) * now is the turn in the joint's own axes, so its size is the bend.
            Multiply(-restX, -restY, -restZ, restW, nowX, nowY, nowZ, nowW,
                out float bendX, out float bendY, out float bendZ, out float bendW);
            return ToTurn(bendX, bendY, bendZ, bendW).Degrees;
        }

        // The axis a finger curls about: perpendicular to the finger, and square to the palm's own
        // normal so the curl stays in the plane the finger actually moves in.
        //
        // The two directions fix the axis only as a line. Which way along it is "inward" is a handed
        // property, and the two hands of one model are mirror images, so the sense is taken from
        // hintAxis - a direction already known to point the right way on this rig.
        internal static void CurlAxis(
            float segmentX, float segmentY, float segmentZ,
            float planeX, float planeY, float planeZ,
            float hintX, float hintY, float hintZ,
            out float x, out float y, out float z)
        {
            x = 0f; y = 0f; z = 0f;
            float cx = (segmentY * planeZ) - (segmentZ * planeY);
            float cy = (segmentZ * planeX) - (segmentX * planeZ);
            float cz = (segmentX * planeY) - (segmentY * planeX);
            float squared = (cx * cx) + (cy * cy) + (cz * cz);
            if (squared < Epsilon * Epsilon)
            {
                // A degenerate hand (a segment along the normal) has no plane to work in; the hint is
                // the only direction left, and it is better than no fold at all.
                _ = Normalize(hintX, hintY, hintZ, out x, out y, out z);
                return;
            }
            float scale = 1f / (float)Math.Sqrt(squared);
            x = cx * scale; y = cy * scale; z = cz * scale;
            if ((x * hintX) + (y * hintY) + (z * hintZ) < 0f) { x = -x; y = -y; z = -z; }
        }

        // Scales a direction to unit length, or reports that there was no direction at all.
        internal static bool Normalize(float x, float y, float z, out float nx, out float ny, out float nz)
        {
            float squared = (x * x) + (y * y) + (z * z);
            if (squared < Epsilon * Epsilon) { nx = 0f; ny = 0f; nz = 0f; return false; }
            float scale = 1f / (float)Math.Sqrt(squared);
            nx = x * scale; ny = y * scale; nz = z * scale;
            return true;
        }

        // q1 * q2, Unity's order, all four components of each.
        internal static void Multiply(float ax, float ay, float az, float aw,
            float bx, float by, float bz, float bw,
            out float x, out float y, out float z, out float w)
        {
            x = (aw * bx) + (ax * bw) + (ay * bz) - (az * by);
            y = (aw * by) - (ax * bz) + (ay * bw) + (az * bx);
            z = (aw * bz) + (ax * by) - (ay * bx) + (az * bw);
            w = (aw * bw) - (ax * bx) - (ay * by) - (az * bz);
        }

        // Axis and angle of a quaternion, folded so that q and -q (the same rotation) read alike.
        internal static Turn ToTurn(float x, float y, float z, float w)
        {
            if (w < 0f) { x = -x; y = -y; z = -z; w = -w; }
            float magnitude = (float)Math.Sqrt((x * x) + (y * y) + (z * z));
            if (magnitude < Epsilon) return default;
            float degrees = (float)(2.0 * Math.Atan2(magnitude, w) * (180.0 / Math.PI));
            return new Turn(x / magnitude, y / magnitude, z / magnitude, degrees);
        }

        // Rotates a vector by a unit quaternion: v + 2w(q x v) + 2q x (q x v).
        internal static void Rotate(float vx, float vy, float vz,
            float qx, float qy, float qz, float qw,
            out float x, out float y, out float z)
        {
            float tx = 2f * ((qy * vz) - (qz * vy));
            float ty = 2f * ((qz * vx) - (qx * vz));
            float tz = 2f * ((qx * vy) - (qy * vx));
            x = vx + (qw * tx) + ((qy * tz) - (qz * ty));
            y = vy + (qw * ty) + ((qz * tx) - (qx * tz));
            z = vz + (qw * tz) + ((qx * ty) - (qy * tx));
        }

        // Turns a joint's open-hand rotation by a bend about a given axis, both in the joint's parent's
        // axes.
        //
        // The order matters: the bend happens in the parent's frame, not the joint's, so it goes on the
        // left (bend * rest). On the right it would turn the joint about its own axes, which are
        // unrelated to the parent's.
        internal static void Apply(float axisX, float axisY, float axisZ, float degrees,
            float restX, float restY, float restZ, float restW,
            out float x, out float y, out float z, out float w)
        {
            if (Math.Abs(degrees) < 0.0001f || !Normalize(axisX, axisY, axisZ, out axisX, out axisY, out axisZ))
            {
                x = restX; y = restY; z = restZ; w = restW;
                return;
            }
            float radians = degrees * (float)(Math.PI / 180.0);
            float sin = (float)Math.Sin(radians * 0.5f), cos = (float)Math.Cos(radians * 0.5f);
            Multiply(axisX * sin, axisY * sin, axisZ * sin, cos, restX, restY, restZ, restW,
                out x, out y, out z, out w);
        }
    }
}
