using System;

namespace BeatArenhax.CustomAvatars
{
    // Keeps a model's other head bones - the face and hair skeletons a Unity rip splits a character into
    // - locked to the one the humanoid map resolved.
    //
    // Only the mapped head is a bone the game's animator reaches, so nothing else moves the copies. Left
    // alone they stay where they were imported while the body's head turns, which reads as the head not
    // moving at all and only some accessory layer turning.
    //
    // They are held at a fixed offset from the driven head rather than having their local rotation copied,
    // because the two skeletons share no parent: a copy's local rotation says nothing about where the
    // body's head is. The offset is measured once, in the driven head's own frame, and re-applied every
    // frame - measuring it per frame would make the copies follow their own previous turn and drift.
    //
    // Kept free of UnityEngine so the standalone self-tests can cover it, as AvatarHeadTurn and
    // AvatarArmStretch are. Quaternions are passed as separate x, y, z, w floats in Unity's order.
    internal static class AvatarHeadSkeleton
    {
        // The copies sit on the same point as the driven head, so this only absorbs rounded transforms. It stays far
        // below the distance to a genuinely separate head.
        internal const float Tolerance = 0.01f;

        // True when candidate is another skeleton's copy of the head: same name, same point, and a real skin joint
        // rather than a prop that shares the name.
        internal static bool IsParallelHead(string candidateName, AvatarHeadTurn.Axis candidate, bool candidateIsJoint,
            string headName, AvatarHeadTurn.Axis head) =>
            candidateIsJoint && candidateName != null && string.Equals(candidateName, headName, StringComparison.Ordinal)
                && AvatarHeadTurn.Axis.Subtract(candidate, head).SqrMagnitude <= Tolerance * Tolerance;

        // A copy's fixed placement relative to the driven head: where it sits and how it is turned, both
        // in the driven head's own frame.
        internal readonly struct Offset
        {
            internal readonly AvatarHeadTurn.Axis Position;
            internal readonly float X, Y, Z, W;

            internal Offset(AvatarHeadTurn.Axis position, float x, float y, float z, float w)
            {
                Position = position;
                X = x;
                Y = y;
                Z = z;
                W = w;
            }
        }

        // Records where a copy stands relative to the driven head, for Apply to re-establish each frame.
        internal static Offset Capture(
            AvatarHeadTurn.Axis headPosition, float headX, float headY, float headZ, float headW,
            AvatarHeadTurn.Axis copyPosition, float copyX, float copyY, float copyZ, float copyW)
        {
            // Conjugating by the driven head's rotation moves the measurement into its frame; the inverse
            // of a unit quaternion is its conjugate.
            AvatarHeadTurn.Axis delta = AvatarHeadTurn.Axis.Subtract(copyPosition, headPosition);
            AvatarFingerFold.Rotate(delta.X, delta.Y, delta.Z, -headX, -headY, -headZ, headW,
                out float px, out float py, out float pz);
            AvatarFingerFold.Multiply(-headX, -headY, -headZ, headW, copyX, copyY, copyZ, copyW,
                out float qx, out float qy, out float qz, out float qw);
            return new Offset(new AvatarHeadTurn.Axis(px, py, pz), qx, qy, qz, qw);
        }

        // Where the copy belongs this frame: the stored offset carried along by the driven head.
        internal static void Apply(
            AvatarHeadTurn.Axis headPosition, float headX, float headY, float headZ, float headW, in Offset offset,
            out AvatarHeadTurn.Axis position, out float x, out float y, out float z, out float w)
        {
            AvatarFingerFold.Rotate(offset.Position.X, offset.Position.Y, offset.Position.Z,
                headX, headY, headZ, headW, out float px, out float py, out float pz);
            position = AvatarHeadTurn.Axis.Add(headPosition, new AvatarHeadTurn.Axis(px, py, pz));
            AvatarFingerFold.Multiply(headX, headY, headZ, headW, offset.X, offset.Y, offset.Z, offset.W,
                out x, out y, out z, out w);
        }
    }
}
