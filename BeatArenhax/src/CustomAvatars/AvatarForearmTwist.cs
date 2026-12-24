using System;

namespace BeatArenhax.CustomAvatars
{
    // The arm roll a controller-driven hand asks for, which the arm's own swing does not provide: how far
    // to turn about the arm's own length so the hand lands where the controller asks.
    //
    // Aiming a bone with FromToRotation (a swing, the shortest arc from its rest direction to the solved
    // one) fixes where it points but says nothing about its roll. That matters here because the hand
    // hanging off the forearm is aimed separately, by the controller, so the two end up at unrelated rolls
    // and the skin between them is wrung - a fan of creases at the cuff, on both hands, whatever way the
    // palm faces. A real arm does not work that way; the forearm's two bones cross and uncross, carrying
    // the hand's roll down the arm.
    //
    // Only a turn about the arm's own axis can be taken - anything else would tilt a segment off the
    // solved line to the wrist. Where the controller asks for a pose that needs a real wrist bend rather
    // than a twist, the leftover is left to the hand. How the measured twist is then shared between the
    // upper arm and the forearm is AvatarArmSolver.ArmTwist's business, not this class's.
    //
    // Kept free of UnityEngine so the standalone self-tests can cover it, as AvatarArmPole and
    // AvatarHeadTurn are. Quaternions are passed as separate x, y, z, w floats in Unity's order.
    internal static class AvatarForearmTwist
    {
        // The twist angle, in degrees, about the forearm's own direction: the rotation that takes the
        // hand's orientation as the swing alone would have left it to the one the controller asks for.
        //
        //   wanted = handRotation * inverse(swing * restHand)
        //
        // Its component about the arm's direction is 2*atan2(dot(wanted.xyz, axis), wanted.w). It is zero
        // when the swing already agrees, and exactly the requested twist when the pose only needs one.
        internal static float Degrees(
            float restFingersX, float restFingersY, float restFingersZ,
            float fingersX, float fingersY, float fingersZ,
            float restHandX, float restHandY, float restHandZ, float restHandW,
            float handX, float handY, float handZ, float handW)
        {
            if (!AvatarFingerFold.Normalize(fingersX, fingersY, fingersZ,
                out float ax, out float ay, out float az))
            {
                if (!AvatarFingerFold.Normalize(restFingersX, restFingersY, restFingersZ,
                    out ax, out ay, out az))
                    return 0f;
            }

            // swing: the shortest arc from the arm's rest direction to the solved one.
            Swing(restFingersX, restFingersY, restFingersZ, ax, ay, az,
                out float swingX, out float swingY, out float swingZ, out float swingW);
            // swing * restHand
            AvatarFingerFold.Multiply(swingX, swingY, swingZ, swingW,
                restHandX, restHandY, restHandZ, restHandW,
                out float predictedX, out float predictedY, out float predictedZ, out float predictedW);
            // wanted = handRotation * inverse(predicted); the inverse of a unit quaternion is its conjugate.
            AvatarFingerFold.Multiply(handX, handY, handZ, handW,
                -predictedX, -predictedY, -predictedZ, predictedW,
                out float wx, out float wy, out float wz, out float ww);
            float along = (wx * ax) + (wy * ay) + (wz * az);
            return float.IsNaN(along) || float.IsNaN(ww) ? 0f : (float)(2.0 * Math.Atan2(along, ww) * (180.0 / Math.PI));
        }

        // The unit quaternion of the shortest arc from 'from' to 'to' - Unity's FromToRotation. Both are
        // directions; a degenerate input, or one already parallel, gives the identity, and an exactly
        // opposite pair turns about an axis square to them.
        //
        // Internal rather than private so the self-test poses its fixtures with the same swing the solver
        // uses, instead of a second copy that can disagree exactly where it is hardest to see: a forearm
        // pointing exactly opposite its rest direction, where any axis square to it will do.
        internal static void Swing(
            float fromX, float fromY, float fromZ, float toX, float toY, float toZ,
            out float x, out float y, out float z, out float w)
        {
            if (!AvatarFingerFold.Normalize(fromX, fromY, fromZ, out float fx, out float fy, out float fz)
                || !AvatarFingerFold.Normalize(toX, toY, toZ, out float tx, out float ty, out float tz))
            {
                x = 0f; y = 0f; z = 0f; w = 1f;
                return;
            }
            float dot = (fx * tx) + (fy * ty) + (fz * tz);
            if (dot > 0.999999f)
            {
                x = 0f; y = 0f; z = 0f; w = 1f;
                return;
            }
            if (dot < -0.999999f)
            {
                // Half turn: any axis square to 'from' will do.
                AvatarFingerFold.CurlAxis(fx, fy, fz, 1f, 0f, 0f, 0f, 0f, 0f, out x, out y, out z);
                if ((x * x) + (y * y) + (z * z) < 0.5f)
                    AvatarFingerFold.CurlAxis(fx, fy, fz, 0f, 1f, 0f, 0f, 0f, 0f, out x, out y, out z);
                w = 0f;
                return;
            }
            // cross(from, to) gives the axis, its length the sine of the half-angle times two.
            float cx = (fy * tz) - (fz * ty);
            float cy = (fz * tx) - (fx * tz);
            float cz = (fx * ty) - (fy * tx);
            x = cx; y = cy; z = cz;
            w = 1f + dot;
            float length = (float)Math.Sqrt((x * x) + (y * y) + (z * z) + (w * w));
            if (length < 0.000001f)
            {
                x = 0f; y = 0f; z = 0f; w = 1f;
                return;
            }
            x /= length; y /= length; z /= length; w /= length;
        }
    }
}
