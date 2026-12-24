using System;
using System.Collections.Generic;
using UnityEngine;

namespace BeatArenhax.CustomAvatars
{
    // Whether the model draws each hand at all (see AvatarHandGeometry and VanillaArms).
    internal sealed partial class CustomAvatarRig
    {
        // Whether the model draws each hand at all, measured from the skin weights rather than from the
        // skeleton: a rip can carry the hand and finger bones and still bind no vertices to them, which
        // leaves the avatar with arms that end at the wrist and no way to aim at a menu. See
        // AvatarHandGeometry. The rig with no hand has the vanilla one drawn over it (see VanillaArms).
        internal bool LeftHandDrawn { get; private set; } = true;
        internal bool RightHandDrawn { get; private set; } = true;

        internal bool HasHands => LeftHandDrawn && RightHandDrawn;

        // Counts the vertices actually bound to each hand, which is what decides whether the model draws
        // one (see AvatarHandGeometry and VanillaArms).
        //
        // Only joints that are part of the hand itself count: the hand bone and whatever hangs off it -
        // a finger chain, or the separate skeleton a model gives its hand. The finger slots of the
        // humanoid map are deliberately NOT added: on a Unity rip they can resolve to decorative bones
        // that have nothing to do with a hand (Polaris Chord's hair springs carry names like
        // "Spr_Hair_Ring", which the name rules read as a ring finger), and counting those made a model
        // with no hands at all measure as if it had some.
        private void MeasureHands()
        {
            Transform leftHand = Bones != null ? Bones[(int)HumanoidBone.LeftHand] : null;
            Transform rightHand = Bones != null ? Bones[(int)HumanoidBone.RightHand] : null;
            if (leftHand == null || rightHand == null) return;

            HashSet<IntPtr> leftJoints = IsUnder(leftHand, rightHand) ? [] : Subtree(leftHand);
            HashSet<IntPtr> rightJoints = IsUnder(rightHand, leftHand) ? [] : Subtree(rightHand);

            int left = 0, right = 0;
            int parts = 0;
            foreach (SkinnedPart part in _skinnedParts)
            {
                Transform[] joints = part.Renderer != null ? part.Renderer.bones : null;
                if (joints == null || joints.Length == 0 || part.Weights == null) continue;
                bool[] leftMask = new bool[joints.Length];
                bool[] rightMask = new bool[joints.Length];
                bool anyLeft = false, anyRight = false;
                for (int i = 0; i < joints.Length; i++)
                {
                    if (joints[i] == null) continue;
                    leftMask[i] = leftJoints.Contains(joints[i].Pointer);
                    rightMask[i] = rightJoints.Contains(joints[i].Pointer);
                    anyLeft |= leftMask[i];
                    anyRight |= rightMask[i];
                }
                if (!anyLeft && !anyRight) continue;
                int[] indices = JointIndices(part);
                if (indices == null) continue;
                parts++;
                if (anyLeft) left += AvatarHandGeometry.Count(part.Weights.Length, indices, Weights(part), leftMask);
                if (anyRight) right += AvatarHandGeometry.Count(part.Weights.Length, indices, Weights(part), rightMask);
            }

            LeftHandDrawn = AvatarHandGeometry.HasHand(left);
            RightHandDrawn = AvatarHandGeometry.HasHand(right);
            Plugin.L.LogInfo($"Custom avatar hands: {left} vertex(es) bound to the left hand, {right} to the right " +
                $"across {parts} mesh part(s); drawn left={LeftHandDrawn} right={RightHandDrawn}.");
        }

        private static float[] Weights(SkinnedPart part)
        {
            // Flattened once per part: BoneWeights are read a vertex at a time by the counter, which has
            // no Unity types (see AvatarHandGeometry).
            float[] weights = new float[part.Weights.Length * 4];
            for (int i = 0; i < part.Weights.Length; i++)
            {
                BoneWeight weight = part.Weights[i];
                weights[(i * 4) + 0] = weight.weight0;
                weights[(i * 4) + 1] = weight.weight1;
                weights[(i * 4) + 2] = weight.weight2;
                weights[(i * 4) + 3] = weight.weight3;
            }
            return weights;
        }

        private static int[] JointIndices(SkinnedPart part)
        {
            int[] indices = new int[part.Weights.Length * 4];
            for (int i = 0; i < part.Weights.Length; i++)
            {
                BoneWeight weight = part.Weights[i];
                indices[(i * 4) + 0] = weight.boneIndex0;
                indices[(i * 4) + 1] = weight.boneIndex1;
                indices[(i * 4) + 2] = weight.boneIndex2;
                indices[(i * 4) + 3] = weight.boneIndex3;
            }
            return indices;
        }

        private static HashSet<IntPtr> Subtree(Transform root)
        {
            HashSet<IntPtr> joints = [];
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                if (child != null) _ = joints.Add(child.Pointer);
            return joints;
        }
    }
}
