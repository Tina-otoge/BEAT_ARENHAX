using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace BeatArenhax.CustomAvatars
{
    // The subset of Unity's HumanBodyBones that the game's band avatars actually drive.
    internal enum HumanoidBone
    {
        Hips,
        Spine,
        Chest,
        UpperChest,
        Neck,
        Head,
        LeftShoulder,
        LeftUpperArm,
        LeftLowerArm,
        LeftHand,
        RightShoulder,
        RightUpperArm,
        RightLowerArm,
        RightHand,
        LeftUpperLeg,
        LeftLowerLeg,
        LeftFoot,
        LeftToes,
        RightUpperLeg,
        RightLowerLeg,
        RightFoot,
        RightToes,
        // Fingers are optional: a model without them still poses correctly, its hands just stay rigid.
        // The game folds its own characters' fingers from the controllers, so a custom avatar mirrors
        // them (see CustomAvatarPoseDriver.MirrorFingers). Three joints per finger, from the hand out.
        LeftThumb1, LeftThumb2, LeftThumb3,
        LeftIndex1, LeftIndex2, LeftIndex3,
        LeftMiddle1, LeftMiddle2, LeftMiddle3,
        LeftRing1, LeftRing2, LeftRing3,
        LeftPinky1, LeftPinky2, LeftPinky3,
        RightThumb1, RightThumb2, RightThumb3,
        RightIndex1, RightIndex2, RightIndex3,
        RightMiddle1, RightMiddle2, RightMiddle3,
        RightRing1, RightRing2, RightRing3,
        RightPinky1, RightPinky2, RightPinky3,
    }

    // Resolves humanoid bones for a model. VRM carries an explicit map; plain glTF only has names, so
    // this falls back to normalised bone-name patterns used by the common exporters (Mixamo, Blender,
    // VRoid, Unity/Mecanim, Unreal).
    internal static class HumanoidMap
    {
        // Every bone required before the model can be posed. Missing any of these means the avatar
        // cannot follow the game's animator and would hang as a T-pose.
        internal static readonly HumanoidBone[] Required =
        [
            HumanoidBone.Hips, HumanoidBone.Spine, HumanoidBone.Head,
            HumanoidBone.LeftUpperArm, HumanoidBone.LeftLowerArm, HumanoidBone.LeftHand,
            HumanoidBone.RightUpperArm, HumanoidBone.RightLowerArm, HumanoidBone.RightHand,
            HumanoidBone.LeftUpperLeg, HumanoidBone.LeftLowerLeg, HumanoidBone.LeftFoot,
            HumanoidBone.RightUpperLeg, HumanoidBone.RightLowerLeg, HumanoidBone.RightFoot,
        ];

        private static readonly Dictionary<string, HumanoidBone> VrmNames = new(StringComparer.Ordinal)
        {
            ["hips"] = HumanoidBone.Hips,
            ["spine"] = HumanoidBone.Spine,
            ["chest"] = HumanoidBone.Chest,
            ["upperChest"] = HumanoidBone.UpperChest,
            ["neck"] = HumanoidBone.Neck,
            ["head"] = HumanoidBone.Head,
            ["leftShoulder"] = HumanoidBone.LeftShoulder,
            ["leftUpperArm"] = HumanoidBone.LeftUpperArm,
            ["leftLowerArm"] = HumanoidBone.LeftLowerArm,
            ["leftHand"] = HumanoidBone.LeftHand,
            ["rightShoulder"] = HumanoidBone.RightShoulder,
            ["rightUpperArm"] = HumanoidBone.RightUpperArm,
            ["rightLowerArm"] = HumanoidBone.RightLowerArm,
            ["rightHand"] = HumanoidBone.RightHand,
            ["leftUpperLeg"] = HumanoidBone.LeftUpperLeg,
            ["leftLowerLeg"] = HumanoidBone.LeftLowerLeg,
            ["leftFoot"] = HumanoidBone.LeftFoot,
            ["leftToes"] = HumanoidBone.LeftToes,
            ["rightUpperLeg"] = HumanoidBone.RightUpperLeg,
            ["rightLowerLeg"] = HumanoidBone.RightLowerLeg,
            ["rightFoot"] = HumanoidBone.RightFoot,
            ["rightToes"] = HumanoidBone.RightToes,
            // VRM 0.x finger names. VRM 1.0 renamed the thumb chain to metacarpal/proximal/distal, and
            // writes its humanoid map as a different object shape that the parser does not read, so
            // those models resolve their fingers through Patterns instead.
            ["leftThumbProximal"] = HumanoidBone.LeftThumb1,
            ["leftThumbIntermediate"] = HumanoidBone.LeftThumb2,
            ["leftThumbDistal"] = HumanoidBone.LeftThumb3,
            ["leftIndexProximal"] = HumanoidBone.LeftIndex1,
            ["leftIndexIntermediate"] = HumanoidBone.LeftIndex2,
            ["leftIndexDistal"] = HumanoidBone.LeftIndex3,
            ["leftMiddleProximal"] = HumanoidBone.LeftMiddle1,
            ["leftMiddleIntermediate"] = HumanoidBone.LeftMiddle2,
            ["leftMiddleDistal"] = HumanoidBone.LeftMiddle3,
            ["leftRingProximal"] = HumanoidBone.LeftRing1,
            ["leftRingIntermediate"] = HumanoidBone.LeftRing2,
            ["leftRingDistal"] = HumanoidBone.LeftRing3,
            ["leftLittleProximal"] = HumanoidBone.LeftPinky1,
            ["leftLittleIntermediate"] = HumanoidBone.LeftPinky2,
            ["leftLittleDistal"] = HumanoidBone.LeftPinky3,
            ["rightThumbProximal"] = HumanoidBone.RightThumb1,
            ["rightThumbIntermediate"] = HumanoidBone.RightThumb2,
            ["rightThumbDistal"] = HumanoidBone.RightThumb3,
            ["rightIndexProximal"] = HumanoidBone.RightIndex1,
            ["rightIndexIntermediate"] = HumanoidBone.RightIndex2,
            ["rightIndexDistal"] = HumanoidBone.RightIndex3,
            ["rightMiddleProximal"] = HumanoidBone.RightMiddle1,
            ["rightMiddleIntermediate"] = HumanoidBone.RightMiddle2,
            ["rightMiddleDistal"] = HumanoidBone.RightMiddle3,
            ["rightRingProximal"] = HumanoidBone.RightRing1,
            ["rightRingIntermediate"] = HumanoidBone.RightRing2,
            ["rightRingDistal"] = HumanoidBone.RightRing3,
            ["rightLittleProximal"] = HumanoidBone.RightPinky1,
            ["rightLittleIntermediate"] = HumanoidBone.RightPinky2,
            ["rightLittleDistal"] = HumanoidBone.RightPinky3,
        };

        // MMD (MikuMikuDance) bone names as written by MMD-to-FBX converters: these English names have no
        // relation to Mixamo's, and "leg" means the thigh here while Mixamo's "LeftLeg" is the shin. They
        // are only applied when the skeleton actually uses MMD naming, so Mixamo models keep Mixamo
        // meanings.
        private static readonly Dictionary<string, HumanoidBone> MmdNames = new(StringComparer.Ordinal)
        {
            ["waist"] = HumanoidBone.Hips,
            ["lowerbody"] = HumanoidBone.Hips,
            ["center"] = HumanoidBone.Hips,
            ["upperbody"] = HumanoidBone.Spine,
            ["upperbody1"] = HumanoidBone.Chest,
            ["upperbody2"] = HumanoidBone.UpperChest,
            ["upperbody01"] = HumanoidBone.Chest,
            ["leftarm"] = HumanoidBone.LeftUpperArm,
            ["leftelbow"] = HumanoidBone.LeftLowerArm,
            ["leftwrist"] = HumanoidBone.LeftHand,
            ["leftleg"] = HumanoidBone.LeftUpperLeg,
            ["leftknee"] = HumanoidBone.LeftLowerLeg,
            ["leftankle"] = HumanoidBone.LeftFoot,
            ["lefttoe"] = HumanoidBone.LeftToes,
            ["rightarm"] = HumanoidBone.RightUpperArm,
            ["rightelbow"] = HumanoidBone.RightLowerArm,
            ["rightwrist"] = HumanoidBone.RightHand,
            ["rightleg"] = HumanoidBone.RightUpperLeg,
            ["rightknee"] = HumanoidBone.RightLowerLeg,
            ["rightankle"] = HumanoidBone.RightFoot,
            ["righttoe"] = HumanoidBone.RightToes,
        };

        // Names that only ever appear in an MMD-derived skeleton; seeing at least two of them as an exact
        // bone name enables MmdNames. Substring matches are not enough: Unity rips of the same game name
        // decorative bones "cloth_waist" and "Sub_L_Ankle", which would flip a normal Unity skeleton into
        // MMD reading (and lose the shin, because MMD's "leg" is the thigh).
        private static readonly string[] MmdMarkers =
        [
            "waist", "lowerbody", "center", "upperbody", "upperbody1", "upperbody2", "upperbody01",
            "leftelbow", "rightelbow", "leftwrist", "rightwrist", "leftknee", "rightknee",
            "leftankle", "rightankle", "mituami", "fore3",
        ];
        // Ordered patterns. Earlier entries win, so the long, specific forms are listed first.
        private static readonly (string Pattern, HumanoidBone Bone)[] Patterns =
        [
            ("leftupperarm", HumanoidBone.LeftUpperArm),
            ("leftforearm", HumanoidBone.LeftLowerArm),
            ("leftlowerarm", HumanoidBone.LeftLowerArm),
            ("leftupperleg", HumanoidBone.LeftUpperLeg),
            ("leftlowerleg", HumanoidBone.LeftLowerLeg),
            ("leftupleg", HumanoidBone.LeftUpperLeg),
            ("leftleg1", HumanoidBone.LeftLowerLeg),
            ("leftleg2", HumanoidBone.LeftLowerLeg),
            ("leftfoot", HumanoidBone.LeftFoot),
            ("lefttoe", HumanoidBone.LeftToes),
            ("leftshoulder", HumanoidBone.LeftShoulder),
            ("leftclavicle", HumanoidBone.LeftShoulder),
            ("lefthand", HumanoidBone.LeftHand),
            ("leftarm", HumanoidBone.LeftUpperArm),
            ("leftleg", HumanoidBone.LeftLowerLeg),
            ("rightupperarm", HumanoidBone.RightUpperArm),
            ("rightforearm", HumanoidBone.RightLowerArm),
            ("rightlowerarm", HumanoidBone.RightLowerArm),
            ("rightupperleg", HumanoidBone.RightUpperLeg),
            ("rightlowerleg", HumanoidBone.RightLowerLeg),
            ("rightupleg", HumanoidBone.RightUpperLeg),
            ("rightleg1", HumanoidBone.RightLowerLeg),
            ("rightleg2", HumanoidBone.RightLowerLeg),
            ("rightfoot", HumanoidBone.RightFoot),
            ("righttoe", HumanoidBone.RightToes),
            ("rightshoulder", HumanoidBone.RightShoulder),
            ("rightclavicle", HumanoidBone.RightShoulder),
            ("righthand", HumanoidBone.RightHand),
            ("rightarm", HumanoidBone.RightUpperArm),
            ("rightleg", HumanoidBone.RightLowerLeg),
            ("upperchest", HumanoidBone.UpperChest),
            ("spine2", HumanoidBone.UpperChest),
            ("spine1", HumanoidBone.Chest),
            ("chest", HumanoidBone.Chest),
            ("spine", HumanoidBone.Spine),
            ("hips", HumanoidBone.Hips),
            ("pelvis", HumanoidBone.Hips),
            ("neck", HumanoidBone.Neck),
            ("head", HumanoidBone.Head),
        ];

        // Finger bones are matched by rule rather than listed: exporters spell the side, the finger and
        // the joint in different ways ("LeftHandIndex1", "mixamorig:LeftHandThumb2", "J_Bip_L_Ring3",
        // "LeftIndexProximal"), so one rule covers all of them. Fingers are checked before the general
        // table because that table's substring pass reads "LeftHandIndex1" as the hand.
        private static readonly (string Name, int Finger)[] FingerNames =
        [
            ("thumb", 0), ("index", 1), ("middle", 2), ("ring", 3), ("pinky", 4), ("little", 4),
        ];

        // Joint 1 is the knuckle at the hand; the last joint is the fingertip.
        private static readonly (string Suffix, int Joint)[] FingerJoints =
        [
            ("metacarpal", 1), ("proximal", 1), ("upper", 1),
            ("intermediate", 2), ("lower", 2),
            ("distal", 3), ("tip", 3), ("end", 3),
        ];

        private const int FingersPerHand = 5;
        private const int JointsPerFinger = 3;

        internal static Dictionary<HumanoidBone, int> Resolve(GltfDocument document, out string reason)
        {
            Dictionary<HumanoidBone, int> map = [];
            reason = null;
            if (document.VrmHumanBones.Count > 0)
                foreach ((string name, int node) in document.VrmHumanBones)
                    if (node >= 0 && node < document.Nodes.Count
                        && VrmNames.TryGetValue(name, out HumanoidBone bone) && !map.ContainsKey(bone))
                        map[bone] = node;

            // Fill whatever the VRM map left out (and everything for plain glTF) from node names.
            // Exact names first, so "LeftHand" is never claimed by "LeftHandIndex1" appearing earlier.
            bool mmd = IsMmd(document);
            for (int i = 0; i < document.Nodes.Count; i++)
            {
                string name = document.Nodes[i].Name;
                if (name.Length == 0) continue;
                HumanoidBone? bone = MatchName(name, exactOnly: true, mmd);
                if (bone != null && !map.ContainsKey(bone.Value)) map[bone.Value] = i;
            }
            for (int i = 0; i < document.Nodes.Count; i++)
            {
                string name = document.Nodes[i].Name;
                if (name.Length == 0) continue;
                HumanoidBone? bone = MatchName(name, exactOnly: false, mmd);
                if (bone != null && !map.ContainsKey(bone.Value)) map[bone.Value] = i;
            }

            List<string> missing = [];
            foreach (HumanoidBone bone in Required)
                if (!map.ContainsKey(bone)) missing.Add(bone.ToString());
            if (missing.Count > 0)
            {
                reason = "missing bones: " + string.Join(", ", missing);
                return null;
            }

            // Guard against averaging mistakes: a sane character has hips above the ankles and the
            // hands at shoulder height or below the head.
            if (map.TryGetValue(HumanoidBone.Hips, out int hipsNode) && document.NodeByName.Count > 0)
            {
                GltfDocument.Node hips = document.Nodes[hipsNode];
                if (hips.Translation != null && Math.Abs(hips.Translation[1]) > 100f)
                {
                    reason = "hips bone is far outside the model";
                    return null;
                }
            }
            return map;
        }

        // True when the name is exactly a humanoid bone in some supported naming scheme. Used to keep
        // skeleton bones that a Unity rip writes as leaf "Null" nodes, which are otherwise dropped as
        // physics colliders; colliders ("Magica Capsule Collider (L_UpLeg)") never match exactly.
        internal static bool NamesBone(string raw) =>
            raw.Length > 0 && (MatchName(raw, exactOnly: true, mmd: false) != null
                || MatchName(raw, exactOnly: true, mmd: true) != null);

        // The bone a single name stands for, for diagnostics and self-tests.
        internal static HumanoidBone ResolveName(string raw) => MatchName(raw, exactOnly: false, mmd: false) ?? default;

        private static HumanoidBone? MatchName(string raw, bool exactOnly, bool mmd)
        {
            string name = Normalize(raw);
            // "UpperArm_L", "Hand.R" and "J_Bip_L_Foot" mark the side with a lone L/R token.
            Match side = SideToken.Match(raw);
            if (side.Success && !name.Contains("left", StringComparison.Ordinal) && !name.Contains("right", StringComparison.Ordinal))
            {
                string rest = Normalize(raw.Remove(side.Index, side.Length));
                name = (side.Value == "L" ? "left" : "right") + rest;
            }
            if (name.Length == 0) return null;
            // In an MMD-derived skeleton the MMD table wins: "leg_L" is a thigh there, while the generic
            // patterns read "LeftLeg" as Mixamo's shin.
            if (mmd && MmdNames.TryGetValue(name, out HumanoidBone mmd_name)) return mmd_name;
            // Fingers before the general table, which would otherwise read "LeftHandIndex1" as the hand.
            HumanoidBone? finger = MatchFinger(name);
            if (finger != null) return finger;
            foreach ((string pattern, HumanoidBone bone) in Patterns)
                if (name == pattern) return bone;
            if (exactOnly) return null;
            foreach ((string pattern, HumanoidBone bone) in Patterns)
                if (name.Contains(pattern)) return bone;
            return null;
        }

        // Resolves a normalised bone name to a finger joint, or null when it does not name one.
        //
        // The name has to carry a side, a finger and a joint; anything short of that ("LeftHand", or a
        // decorative bone that happens to say "index") is not a finger and falls through to the general
        // table. Exporters spell the joint as a trailing number ("LeftHandIndex2") or as a word
        // ("LeftIndexIntermediate"), and VRM 1.0 calls the thumb's first joint its metacarpal, so both
        // spellings are read. A finger name with no joint marker at all is taken as the knuckle.
        private static HumanoidBone? MatchFinger(string name)
        {
            bool left = name.Contains("left", StringComparison.Ordinal);
            if (!left && !name.Contains("right", StringComparison.Ordinal)) return null;

            int finger = -1;
            foreach ((string word, int index) in FingerNames)
            {
                if (!name.Contains(word, StringComparison.Ordinal)) continue;
                finger = index;
                break;
            }
            if (finger < 0) return null;

            int joint = 1;
            foreach ((string suffix, int number) in FingerJoints)
            {
                if (!name.Contains(suffix, StringComparison.Ordinal)) continue;
                joint = number;
                break;
            }
            if (joint == 1)
            {
                int numbered = TrailingJointNumber(name);
                if (numbered > 0) joint = numbered;
            }
            // Unity rips and Blender rigs often carry four joints per finger ("LeftHandPinky4"), where
            // the fourth is the fingertip. Only three slots exist, so the extra joint lands on the
            // distal one; anything else would index past the end of the bone table.
            if (joint > JointsPerFinger) joint = JointsPerFinger;

            int side = left ? 0 : 1;
            int offset = ((side * FingersPerHand) + finger) * JointsPerFinger;
            return (HumanoidBone)((int)HumanoidBone.LeftThumb1 + offset + (joint - 1));
        }

        // The joint number a finger name ends in ("...Index2", "...Ring_3"), or 0 when it has none.
        private static int TrailingJointNumber(string name)
        {
            int end = name.Length - 1;
            return end < 0 || name[end] < '1' || name[end] > '9' ? 0 : name[end] - '0';
        }

        // When the skeleton is MMD-derived, MMD names win over the pattern list, which would otherwise
        // read "leg_L" as the shin. Only exact bone names count as markers, and at least two must be
        // present: one lone "center" or a decorative "cloth_waist" is not an MMD skeleton.
        private static bool IsMmd(GltfDocument document)
        {
            int found = 0;
            foreach (GltfDocument.Node node in document.Nodes)
            {
                string name = Normalize(node.Name);
                if (name.Length == 0) continue;
                foreach (string marker in MmdMarkers)
                    if (string.Equals(name, marker, StringComparison.Ordinal) && ++found >= 2) return true;
            }
            return false;
        }

        private static readonly Regex SideToken = new("(?<![A-Za-z])[LR](?![A-Za-z])", RegexOptions.CultureInvariant);

        // Lowercases and strips every separator so "LeftUpperArm", "left_upperarm" and "LEFT UPPER ARM"
        // all reduce to the same key. A Leading "mixamorig" prefix simply disappears into the substring
        // checks above.
        private static string Normalize(string raw)
        {
            StringBuilder builder = new(raw.Length);
            foreach (char c in raw)
                if (char.IsLetterOrDigit(c)) _ = builder.Append(char.ToLowerInvariant(c));
            string text = builder.ToString();
            const string mixamo = "mixamorig";
            return text.StartsWith(mixamo, StringComparison.Ordinal) ? text[mixamo.Length..] : text;
        }
    }
}
