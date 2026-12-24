using System;

namespace BeatArenhax.CustomAvatars
{
    // Head aim maths for the player's own custom avatar: how far the head has to turn from its rest
    // orientation to look where the headset looks.
    //
    // Kept free of UnityEngine so the standalone self-tests can cover it.
    //
    // A single minimal-arc rotation that aims the rest look direction at the current one
    // (Quaternion.FromToRotation) is not usable here. The axis of such a rotation is the cross product
    // of the two directions, which shrinks to nothing as they approach opposite (a half-turn from where
    // the rest look was captured), so the smallest nod decided the axis: nodding a fraction of a degree
    // flipped the head a full turn around, and at other headings the slanted arc rolled it. Yaw about
    // up followed by pitch about the yawed horizontal axis stays continuous and adds no roll.
    internal static class AvatarHeadTurn
    {
        internal const float Epsilon = 0.000001f;

        // A bare 3-component vector. Duplicated here rather than shared with the caller so this file has
        // no Unity or System.Numerics dependency (the latter is not part of the game's shipped runtime).
        internal readonly struct Axis
        {
            internal readonly float X, Y, Z;

            internal Axis(float x, float y, float z) { X = x; Y = y; Z = z; }

            internal static readonly Axis Up = new(0f, 1f, 0f);
            internal static readonly Axis Right = new(1f, 0f, 0f);

            internal float SqrMagnitude => (X * X) + (Y * Y) + (Z * Z);

            internal Axis Normalized
            {
                get
                {
                    float magnitude = (float)Math.Sqrt(SqrMagnitude);
                    return magnitude > Epsilon ? new Axis(X / magnitude, Y / magnitude, Z / magnitude) : default;
                }
            }

            internal static float Dot(Axis a, Axis b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

            internal static Axis Cross(Axis a, Axis b) => new(
                (a.Y * b.Z) - (a.Z * b.Y),
                (a.Z * b.X) - (a.X * b.Z),
                (a.X * b.Y) - (a.Y * b.X));

            internal static Axis ProjectOnPlane(Axis vector, Axis normal) =>
                Axis.Subtract(vector, Axis.Scale(normal, Dot(vector, normal)));

            internal static Axis Add(Axis a, Axis b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
            internal static Axis Subtract(Axis a, Axis b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
            internal static Axis Scale(Axis value, float scale) => new(value.X * scale, value.Y * scale, value.Z * scale);
        }

        // Rotates a vector about a unit axis, in degrees. Same convention as Quaternion.AngleAxis.
        internal static Axis Rotate(Axis vector, float degrees, Axis axis)
        {
            float radians = degrees * (float)(Math.PI / 180.0);
            float cos = (float)Math.Cos(radians), sin = (float)Math.Sin(radians);
            Axis cross = Axis.Cross(axis, vector);
            return Axis.Add(Axis.Add(Axis.Scale(vector, cos), Axis.Scale(cross, sin)),
                Axis.Scale(axis, Axis.Dot(axis, vector) * (1f - cos)));
        }

        // Angle from one direction to another about an axis, signed the same way as Vector3.SignedAngle.
        internal static float SignedAngle(Axis from, Axis to, Axis axis)
        {
            float cosine = Math.Clamp(Axis.Dot(from.Normalized, to.Normalized), -1f, 1f);
            float degrees = (float)(Math.Acos(cosine) * (180.0 / Math.PI));
            return Axis.Dot(axis, Axis.Cross(from, to)) < 0f ? -degrees : degrees;
        }

        // Fills in yawDegrees (heading) and pitchDegrees plus the horizontal axis the pitch turns about.
        //
        // restLook is the view direction when the rest orientation was captured and restSide the unit
        // horizontal axis perpendicular to its heading (so the pitch plane is the one the head started
        // in). The yaw is kept in yawDegrees between calls: looking straight up or down leaves the
        // heading undefined, and the last heading is reused then instead of letting the head spin.
        internal static void Solve(Axis restLook, Axis restSide, Axis wanted, ref float yawDegrees,
            out float pitchDegrees, out Axis pitchAxis)
        {
            Axis restForward = Axis.ProjectOnPlane(restLook, Axis.Up);
            Axis forward = Axis.ProjectOnPlane(wanted, Axis.Up);
            if (forward.SqrMagnitude > Epsilon && restForward.SqrMagnitude > Epsilon)
                yawDegrees = SignedAngle(restForward, forward, Axis.Up);

            // The pitch axis turns with the yaw, so the tilt stays in one vertical plane.
            pitchAxis = Rotate(restSide, yawDegrees, Axis.Up).Normalized;
            if (pitchAxis.SqrMagnitude <= Epsilon) pitchAxis = restSide;
            Axis yawedRestLook = Rotate(restLook, yawDegrees, Axis.Up);
            pitchDegrees = SignedAngle(yawedRestLook, wanted, pitchAxis);
        }
    }
}
