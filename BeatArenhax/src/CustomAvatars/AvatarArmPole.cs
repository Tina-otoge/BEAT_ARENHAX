using System;

namespace BeatArenhax.CustomAvatars
{
    // Which way a relaxed arm's elbow leans: outwards from the chest, downwards, and a little behind it.
    //
    // A two-bone chain can put its elbow anywhere on a circle around the line from shoulder to hand, so the circle needs
    // a preferred point - the pole. It is measured from the line between the shoulders. That line points to the model's
    // right on the left arm and to its left on the right arm, so "outwards" and "behind" are both taken from one shared
    // "to the model's right"; mixing the two turns one arm inside out.
    //
    // Kept free of UnityEngine so the standalone self-tests can cover it, as AvatarArmStretch,
    // AvatarHeadTurn and AvatarFingerFold are.
    internal static class AvatarArmPole
    {
        internal const float Epsilon = 0.000001f;

        // How much of the elbow's lean is sideways, straight down and back. A relaxed arm's elbow hangs
        // below the shoulder, outside the chest, and slightly behind it.
        private const float OutwardShare = 0.5f;
        private const float DownShare = 0.7f;
        private const float BackShare = 0.5f;

        // The direction "to the model's right", from the line between its shoulders.
        //
        // 'across' runs from the shoulder being solved to the other one, so it points to the model's
        // right on the left arm and to its left on the right arm. A degenerate line - both shoulders in
        // the same place, or no other shoulder at all - falls back to the usual rig's own +X.
        internal static void BodyRight(float acrossX, float acrossY, float acrossZ, bool left,
            out float x, out float y, out float z)
        {
            if (!AvatarFingerFold.Normalize(acrossX, acrossY, acrossZ, out x, out y, out z))
            {
                x = 1f;
                y = 0f;
                z = 0f;
                return;
            }
            if (!left) { x = -x; y = -y; z = -z; }
        }

        // The direction the upper arm points so the elbow leans outwards, downwards and backwards, for a
        // chain of the two segment lengths reaching 'reach' towards the hand target.
        //
        // 'reach' is the distance to the controller already limited to what the chain can span, and the
        // target its direction from the shoulder. Returns false when the geometry leaves nothing to bend
        // about, which the caller treats as "leave the arm alone this frame".
        internal static bool ElbowDirection(
            float targetX, float targetY, float targetZ,
            float reach, float upperLength, float lowerLength,
            float acrossX, float acrossY, float acrossZ, bool left,
            out float x, out float y, out float z)
        {
            x = 0f;
            y = 0f;
            z = 0f;
            if (!AvatarFingerFold.Normalize(targetX, targetY, targetZ, out float tx, out float ty, out float tz))
                return false;
            if (upperLength < Epsilon || reach < Epsilon) return false;

            BodyRight(acrossX, acrossY, acrossZ, left, out float rx, out float ry, out float rz);
            // Away from the body's midline: the model's right on the right arm, its left on the left.
            float outwardX = left ? -rx : rx;
            float outwardY = left ? -ry : ry;
            float outwardZ = left ? -rz : rz;
            // Behind the model, which is -Cross(right, up) for the world's own up.
            float backX = rz;
            float backZ = -rx;

            float px = (outwardX * OutwardShare) + (backX * BackShare);
            float py = (outwardY * OutwardShare) - DownShare;
            float pz = (outwardZ * OutwardShare) + (backZ * BackShare);

            // The elbow leans towards the pole, which is a turn of the shoulder away from the line to the
            // hand, about the axis square to both.
            if (!AvatarFingerFold.Normalize((ty * pz) - (tz * py), (tz * px) - (tx * pz), (tx * py) - (ty * px),
                out float ax, out float ay, out float az))
            {
                // A pole parallel to the arm says nothing about which way round to bend, so lean straight
                // outwards instead of giving up.
                if (!AvatarFingerFold.Normalize((ty * outwardZ) - (tz * outwardY), (tz * outwardX) - (tx * outwardZ),
                    (tx * outwardY) - (ty * outwardX), out ax, out ay, out az))
                    return false;
            }

            // Law of cosines: how far the shoulder has to turn from the line to the hand for the two
            // segments to meet at the controller.
            float cosine = ((upperLength * upperLength) + (reach * reach) - (lowerLength * lowerLength))
                / (2f * upperLength * reach);
            if (float.IsNaN(cosine)) return false;
            cosine = cosine < -1f ? -1f : (cosine > 1f ? 1f : cosine);
            float degrees = (float)(Math.Acos(cosine) * (180.0 / Math.PI));

            AvatarHeadTurn.Axis turned = AvatarHeadTurn.Rotate(
                new AvatarHeadTurn.Axis(tx, ty, tz), degrees, new AvatarHeadTurn.Axis(ax, ay, az));
            x = turned.X;
            y = turned.Y;
            z = turned.Z;
            return AvatarFingerFold.Normalize(x, y, z, out x, out y, out z);
        }
    }
}
