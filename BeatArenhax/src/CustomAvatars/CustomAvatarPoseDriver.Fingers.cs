using System.Collections.Generic;
using UnityEngine;

namespace BeatArenhax.CustomAvatars
{
    // The finger fold: each custom finger joint is bent by however far the game's matching joint has
    // bent away from an open hand. See AvatarFingerFold.
    internal sealed partial class CustomAvatarPoseDriver
    {
        // Finger joints both rigs have: the source's open-hand rotation for each, and the axis that joint
        // curls about, in its hand's frame. See AvatarFingerFold.
        private readonly List<int> _fingers = [];
        private Quaternion[] _sourceFingerRest;
        private Vector3[] _fingerCurlAxis;
        private int[] _fingerHand;
        // The two parents' rest orientations, used only by the fallback path for a hand with no plane.
        private Quaternion[] _fingerSourceParentRest;
        private Quaternion[] _fingerCustomParentRest;

        // Fingers are the last entries of the enum, so one range check covers them all.
        private static int FirstFingerBone => (int)HumanoidBone.LeftThumb1;

        // The joint a finger hangs off: the first joint of every finger is parented to the hand, and each
        // later joint to the previous joint of the same finger.
        private static int FingerParent(int index)
        {
            int offset = index - FirstFingerBone;
            return offset % 3 == 0
                ? (int)(offset / 3 < 5 ? HumanoidBone.LeftHand : HumanoidBone.RightHand)
                : index - 1;
        }

        // Records the finger joints both rigs have, and the axis each one curls about.
        //
        // Fingers are the one part of the pose that is not mirrored in world space. A finger has no
        // tracker: the game's FingerController only turns each joint, so what carries meaning is how far
        // a joint has bent away from an open hand, not where the bone points in the room. World-space
        // copying would also be wrong for the player's avatar, whose wrist this driver aims itself
        // instead of following the game's hand bone (see SolveArm).
        //
        // The axis is measured from the custom model's own geometry - square to the finger and to that
        // hand's palm plane - and kept in the hand's frame, which is where it is anatomically fixed.
        // A rig's bone axes say nothing about its palm, so they are not used for this. The hand's frame is used rather than
        // the joint parent's because a parent finger joint rotates with the fold.
        private void CaptureFingers()
        {
            _fingers.Clear();
            if (_rest == null || _bones == null || _sources == null) return;

            // Each hand's own palm plane, from the knuckles of its index and little fingers and the
            // index's first joint, plus which way along that plane's normal a fold should go.
            Vector3[] palmNormals = new Vector3[2];
            bool[] havePalm = new bool[2];
            float[] inward = new float[2];
            for (int side = 0; side < 2; side++)
            {
                int knuckle = (int)(side == 0 ? HumanoidBone.LeftIndex1 : HumanoidBone.RightIndex1);
                int little = (int)(side == 0 ? HumanoidBone.LeftPinky1 : HumanoidBone.RightPinky1);
                int next = (int)(side == 0 ? HumanoidBone.LeftIndex2 : HumanoidBone.RightIndex2);
                int third = (int)(side == 0 ? HumanoidBone.LeftIndex3 : HumanoidBone.RightIndex3);
                int thumb3 = (int)(side == 0 ? HumanoidBone.LeftThumb3 : HumanoidBone.RightThumb3);
                if (_bones[knuckle] == null || _bones[little] == null || _bones[next] == null) continue;
                if (_bones[third] == null || _bones[thumb3] == null) continue;
                Vector3 along = _bones[next].position - _bones[knuckle].position;
                Vector3 across = _bones[little].position - _bones[knuckle].position;
                Vector3 normal = Vector3.Cross(along, across);
                if (normal.sqrMagnitude < 0.0000001f) continue;
                palmNormals[side] = normal.normalized;
                havePalm[side] = true;

                // The cross product fixes the normal's sense from whichever way round the model puts
                // index and little finger, which is opposite on the two hands because they are mirror
                // images. Closing a hand brings a fingertip toward that hand's thumb, so whichever sign
                // does that is the inward one.
                Vector3 axis = Vector3.Cross(along, palmNormals[side]);
                Vector3 towardThumb = _bones[thumb3].position - _bones[third].position;
                Vector3 moved = Vector3.Cross(axis.normalized, _bones[third].position - _bones[knuckle].position);
                inward[side] = Vector3.Dot(moved, towardThumb) >= 0f ? 1f : -1f;
            }

            for (int i = FirstFingerBone; i < _bones.Length && i < _sources.Length; i++)
            {
                if (_bones[i] == null || _sources[i] == null) continue;
                int parent = FingerParent(i);
                if (parent < 0 || parent >= _sources.Length) continue;
                if (_sources[parent] == null || _bones[parent] == null) continue;

                // The bind pose is the open hand the model was authored in, which is the right baseline
                // for measuring a bend. It only gives world orientations, so both joints have to come
                // from the same renderer for their relative rotation to mean anything; otherwise the
                // pose as loaded is sampled for both at once, so the difference is still a delta.
                bool bind = _sourceBindFrame[i] != null && _sourceBindFrame[parent] == _sourceBindFrame[i];
                Quaternion sourceParentRest = bind
                    ? _sourceBindFrame[parent].rotation * _sourceBindRotation[parent]
                    : _sources[parent].rotation;
                _sourceFingerRest[i] = bind
                    ? Quaternion.Inverse(sourceParentRest) * (_sourceBindFrame[i].rotation * _sourceBindRotation[i])
                    : _sources[i].localRotation;
                _fingerSourceParentRest[i] = sourceParentRest;
                _fingerCustomParentRest[i] = _bones[parent].rotation;

                // Which axis this joint hinges about.
                //
                // The four fingers are a straight chain, so they all share the fold axis of the whole
                // finger's reach - knuckle to tip. The thumb is not: its segments point differently, and
                // it opposes the others, folding across the palm rather than along the palm's normal.
                // Measured on the game's own rig, its tip travels -0.60 away from the index knuckle and
                // +0.30 toward the palm, so it hinges about the palm normal itself; the opposite sense of
                // what the four fingers use, which is why it is flipped here.
                int side = i < (int)HumanoidBone.RightThumb1 ? 0 : 1;
                int hand = (int)(side == 0 ? HumanoidBone.LeftHand : HumanoidBone.RightHand);
                _fingerHand[i] = hand;
                int offset = i - FirstFingerBone;
                int finger = offset % 15 / 3;
                int knuckle = FirstFingerBone + (offset / 15 * 15) + (finger * 3);
                _fingerCurlAxis[i] = Vector3.zero;
                if (havePalm[side] && _bones[hand] != null && _bones[knuckle] != null
                    && _bones[knuckle + 2] != null)
                {
                    Vector3 inward2 = palmNormals[side] * inward[side];
                    Vector3 axis;
                    if (finger == 0)
                    {
                        // The thumb sweeps across the palm, so its hinge is the palm normal, with its
                        // sense read from the direction that carries its tip toward the index finger.
                        Vector3 towardIndex = _bones[(int)(side == 0
                            ? HumanoidBone.LeftIndex1 : HumanoidBone.RightIndex1)].position
                            - _bones[knuckle].position;
                        Vector3 sweep = Vector3.Cross(inward2, _bones[knuckle + 2].position - _bones[knuckle].position);
                        axis = Vector3.Dot(sweep, towardIndex) >= 0f ? inward2 : -inward2;
                    }
                    else
                    {
                        Vector3 lever = _bones[knuckle + 2].position - _bones[knuckle].position;
                        AvatarFingerFold.CurlAxis(lever.x, lever.y, lever.z,
                            inward2.x, inward2.y, inward2.z, 0f, 0f, 0f,
                            out float lx, out float ly, out float lz);
                        axis = new Vector3(lx, ly, lz);
                    }
                    if (axis.sqrMagnitude > 0.5f)
                    {
                        // Held in the hand's frame, the frame the axis is anatomically fixed in.
                        _fingerCurlAxis[i] = Quaternion.Inverse(_bones[hand].rotation) * axis;
                    }
                }
                _fingers.Add(i);
            }
            if (_fingers.Count > 0)
                Plugin.L.LogInfo($"Custom avatar pose: {_fingers.Count} finger joints follow the source character's hands.");
        }

        // Turns each custom finger joint by however far the matching source joint has turned away from
        // its open hand, about the axis that joint's own hand curls about. See AvatarFingerFold.
        //
        // Called after the hands have been placed for the frame, since a fold only means anything
        // relative to the hand it hangs off.
        private void MirrorFingers()
        {
            if (_fingers.Count == 0 || _rest == null || !_restCaptured) return;
            for (int k = 0; k < _fingers.Count; k++)
            {
                int index = _fingers[k];
                Transform destination = _bones[index];
                Transform source = _sources[index];
                int parent = FingerParent(index);
                if (destination == null || source == null || parent < 0) continue;
                if (parent >= _bones.Length || _bones[parent] == null) continue;

                float degrees = AvatarFingerFold.BendDegrees(
                    _sourceFingerRest[index].x, _sourceFingerRest[index].y,
                    _sourceFingerRest[index].z, _sourceFingerRest[index].w,
                    source.localRotation.x, source.localRotation.y,
                    source.localRotation.z, source.localRotation.w);

                Vector3 axis = _fingerCurlAxis[index];
                if (axis == Vector3.zero)
                {
                    // No palm plane to measure a curl axis from, so fall back to the game's own axis
                    // carried over by the mapping between the two parents' rest orientations. This is
                    // the crooked path, kept only so a hand with no usable plane still moves.
                    Quaternion map = Quaternion.Inverse(_fingerCustomParentRest[index]) * _fingerSourceParentRest[index];
                    axis = map * CurlFallback(index);
                    _fingerCurlAxis[index] = axis;
                }
                else
                {
                    // Out of the hand's frame into this joint's parent as it stands this frame, because a
                    // local rotation composes against the live parent, not the rest one.
                    Transform hand = _bones[_fingerHand[index]];
                    if (hand == null) continue;
                    axis = Quaternion.Inverse(_bones[parent].rotation) * (hand.rotation * axis);
                }
                if (axis.sqrMagnitude < 0.0000001f) continue;

                Quaternion rest = _rest[index];
                AvatarFingerFold.Apply(axis.x, axis.y, axis.z, degrees,
                    rest.x, rest.y, rest.z, rest.w, out float x, out float y, out float z, out float w);
                destination.localRotation = new Quaternion(x, y, z, w);
            }
        }

        // The game's own curl axis for a joint, in the joint's parent's frame, used only where a hand has
        // no palm plane to measure a better one from.
        private Vector3 CurlFallback(int index)
        {
            // The game curls every finger joint about its own local z (see FingerController.LateUpdate),
            // so that is the source joint's z axis turned into its parent's frame.
            int parent = FingerParent(index);
            Transform sourceParent = _sources[parent];
            Transform sourceJoint = _sources[index];
            if (sourceParent == null || sourceJoint == null) return Vector3.forward;
            Vector3 z = Quaternion.Inverse(sourceParent.rotation) * (sourceJoint.rotation * Vector3.forward);
            return AvatarFingerFold.Normalize(z.x, z.y, z.z, out float x, out float y, out float nz)
                ? new Vector3(x, y, nz) : Vector3.forward;
        }
    }
}
