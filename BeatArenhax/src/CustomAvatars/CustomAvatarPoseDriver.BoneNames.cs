using System;
using System.Collections.Generic;
using UnityEngine;

namespace BeatArenhax.CustomAvatars
{
    // The bone names the game's own character rigs use, and the lookup that resolves them.
    internal sealed partial class CustomAvatarPoseDriver
    {
        // One scan of a character's hierarchy, indexed by exact name, so resolving every humanoid slot
        // costs a single pass over the transforms instead of one pass per slot and candidate name. The
        // rule is unchanged: an exact name first (the first such transform in hierarchy order), then a
        // case-insensitive partial match, each in candidate preference order.
        private sealed class BoneLookup
        {
            private readonly Transform[] _all;
            private readonly string[] _names;
            private readonly Dictionary<string, Transform> _byName = new(StringComparer.Ordinal);

            internal BoneLookup(Transform root)
            {
                _all = root.GetComponentsInChildren<Transform>(true);
                _names = new string[_all.Length];
                for (int i = 0; i < _all.Length; i++)
                {
                    Transform transform = _all[i];
                    if (transform == null) continue;
                    _names[i] = transform.name;
                    _ = _byName.TryAdd(_names[i], transform);
                }
            }

            internal Transform Find(string[] candidates)
            {
                if (candidates == null) return null;
                foreach (string candidate in candidates)
                    if (_byName.TryGetValue(candidate, out Transform transform)) return transform;
                foreach (string candidate in candidates)
                    for (int i = 0; i < _all.Length; i++)
                        if (_names[i] != null && _names[i].IndexOf(candidate, StringComparison.OrdinalIgnoreCase) >= 0)
                            return _all[i];
                return null;
            }
        }

        // Bone names used by the game's own character rigs, in preference order. The leg and foot
        // names come from AvatarSet.SetVRIKReferences; the rest match the MainVTuber hierarchy.
        private static string[] GameBoneNames(HumanoidBone bone) => bone switch
        {
            HumanoidBone.Hips => ["chr_Hips"],
            HumanoidBone.Spine => ["chr_Spine"],
            HumanoidBone.Chest => ["chr_Spine1"],
            HumanoidBone.UpperChest => ["chr_Spine2"],
            HumanoidBone.Neck => ["chr_Neck"],
            HumanoidBone.Head => ["chr_Head"],
            HumanoidBone.LeftShoulder => ["chr_LeftShoulder"],
            HumanoidBone.LeftUpperArm => ["chr_LeftArm"],
            HumanoidBone.LeftLowerArm => ["chr_LeftForeArm"],
            HumanoidBone.LeftHand => ["chr_LeftHand"],
            HumanoidBone.RightShoulder => ["chr_RightShoulder"],
            HumanoidBone.RightUpperArm => ["chr_RightArm"],
            HumanoidBone.RightLowerArm => ["chr_RightForeArm"],
            HumanoidBone.RightHand => ["chr_RightHand"],
            HumanoidBone.LeftUpperLeg => ["chr_LeftUpLeg"],
            // The game keeps two parallel leg chains; Leg2 is the animated one.
            HumanoidBone.LeftLowerLeg => ["chr_LeftLeg2", "chr_LeftLeg1"],
            HumanoidBone.LeftFoot => ["chr_LeftFoot2", "chr_LeftFoot1"],
            HumanoidBone.LeftToes => ["chr_LeftToeBase2", "chr_LeftToeBase1"],
            HumanoidBone.RightUpperLeg => ["chr_RightUpLeg"],
            HumanoidBone.RightLowerLeg => ["chr_RightLeg2", "chr_RightLeg1"],
            HumanoidBone.RightFoot => ["chr_RightFoot2", "chr_RightFoot1"],
            HumanoidBone.RightToes => ["chr_RightToeBase2", "chr_RightToeBase1"],
            // Finger chains. These are the bones the game's FingerController components are attached to:
            // AvatarSet.AttachComponents looks each first joint up by this exact name and drives the
            // chain below it, so mirroring them reproduces the trigger fold (player) and the instrument
            // poses (band members) without reading the input devices ourselves.
            HumanoidBone.LeftThumb1 => ["chr_LeftHandThumb1"],
            HumanoidBone.LeftThumb2 => ["chr_LeftHandThumb2"],
            HumanoidBone.LeftThumb3 => ["chr_LeftHandThumb3"],
            HumanoidBone.LeftIndex1 => ["chr_LeftHandIndex1"],
            HumanoidBone.LeftIndex2 => ["chr_LeftHandIndex2"],
            HumanoidBone.LeftIndex3 => ["chr_LeftHandIndex3"],
            HumanoidBone.LeftMiddle1 => ["chr_LeftHandMiddle1"],
            HumanoidBone.LeftMiddle2 => ["chr_LeftHandMiddle2"],
            HumanoidBone.LeftMiddle3 => ["chr_LeftHandMiddle3"],
            HumanoidBone.LeftRing1 => ["chr_LeftHandRing1"],
            HumanoidBone.LeftRing2 => ["chr_LeftHandRing2"],
            HumanoidBone.LeftRing3 => ["chr_LeftHandRing3"],
            HumanoidBone.LeftPinky1 => ["chr_LeftHandPinky1"],
            HumanoidBone.LeftPinky2 => ["chr_LeftHandPinky2"],
            HumanoidBone.LeftPinky3 => ["chr_LeftHandPinky3"],
            HumanoidBone.RightThumb1 => ["chr_RightHandThumb1"],
            HumanoidBone.RightThumb2 => ["chr_RightHandThumb2"],
            HumanoidBone.RightThumb3 => ["chr_RightHandThumb3"],
            HumanoidBone.RightIndex1 => ["chr_RightHandIndex1"],
            HumanoidBone.RightIndex2 => ["chr_RightHandIndex2"],
            HumanoidBone.RightIndex3 => ["chr_RightHandIndex3"],
            HumanoidBone.RightMiddle1 => ["chr_RightHandMiddle1"],
            HumanoidBone.RightMiddle2 => ["chr_RightHandMiddle2"],
            HumanoidBone.RightMiddle3 => ["chr_RightHandMiddle3"],
            HumanoidBone.RightRing1 => ["chr_RightHandRing1"],
            HumanoidBone.RightRing2 => ["chr_RightHandRing2"],
            HumanoidBone.RightRing3 => ["chr_RightHandRing3"],
            HumanoidBone.RightPinky1 => ["chr_RightHandPinky1"],
            HumanoidBone.RightPinky2 => ["chr_RightHandPinky2"],
            HumanoidBone.RightPinky3 => ["chr_RightHandPinky3"],
            _ => null,
        };
    }
}
