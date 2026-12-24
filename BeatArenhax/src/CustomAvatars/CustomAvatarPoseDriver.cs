using System;
using System.Collections.Generic;
using UnityEngine;

namespace BeatArenhax.CustomAvatars
{
    // Copies the pose of one of the game's own band characters onto a custom rig every frame.
    //
    // Why mirroring instead of a humanoid Avatar: this IL2CPP build only exports
    // AvatarBuilder.BuildGenericAvatar, so we cannot create a mecanim humanoid Avatar for a custom
    // model. Without one, an Animator playing the game's controllers would do nothing. The game's
    // characters are animated by their own Animator, so reading their bone rotations and writing them
    // onto the matching bones of the custom rig reproduces the animation exactly - including the drums
    // and guitar performance motions - and needs no retargeting maths.
    //
    // Rotation is applied around each bone's rest orientation, so the mirror is a rotation delta in
    // bone-local space rather than a raw copy: models whose bones use a different rest pose (common
    // with VRM versus the game's rig) still follow the animation instead of snapping to a T-pose.
    //
    // This is deliberately a plain class rather than a MonoBehaviour: IL2CPP has no runtime type for
    // managed plugin classes, so AddComponent for our own type fails. The rig is driven from the
    // plugin's existing LateUpdate instead.
    //
    // Split over several files: the game's bone names (CustomAvatarPoseDriver.BoneNames.cs), the finger
    // fold (.Fingers.cs), the lobby NPCs' pelvis follow (.Pelvis.cs) and the player's VR anchors
    // (.PlayerAnchors.cs).
    internal sealed partial class CustomAvatarPoseDriver
    {
        // ---- wrist correction -------------------------------------------------------------
        // The wrist correction and controller frame axes live in AvatarArmSolver, which both this driver
        // and the vanilla arm overlay use (see VanillaArms).

        private Transform[] _bones;
        private Transform[] _sources;
        private Quaternion[] _rest;
        private bool _ready;
        private Transform _rigRoot;
        // Each source bone's orientation in its skin's bind pose. This is a fixed rest that does not
        // depend on which animation frame the driver happened to start on.
        private Quaternion[] _sourceBindRotation;
        private Transform[] _sourceBindFrame;

        internal void Configure(Transform[] bones, Quaternion[] rest, Transform sourceRoot, Transform rigRoot,
            Transform[] headSkeletons = null, AvatarSet playerAvatar = null)
        {
            _bones = bones;
            _rest = rest;
            _rigRoot = rigRoot;
            _avatarSet = playerAvatar;
            // The heads of the model's other skeletons (see CustomAvatarRig.HeadSkeletons). They are not
            // part of the humanoid map and nothing drives them, so they are turned along with the mapped
            // head below; otherwise the face, eyes and hair stay where they are while the head turns.
            _parallelHeads = headSkeletons;
            if (sourceRoot == null || bones == null)
            {
                _ready = false;
                return;
            }
            _sources = new Transform[bones.Length];
            _sourceBindRotation = new Quaternion[bones.Length];
            _sourceBindFrame = new Transform[bones.Length];
            _sourceFingerRest = new Quaternion[bones.Length];
            _fingerCurlAxis = new Vector3[bones.Length];
            _fingerHand = new int[bones.Length];
            _fingerSourceParentRest = new Quaternion[bones.Length];
            _fingerCustomParentRest = new Quaternion[bones.Length];
            _sourceWorldRest = new Quaternion[bones.Length];
            _boneRootRest = new Quaternion[bones.Length];
            _ready = true;

            // The game's characters carry no mecanim humanoid Avatar (every one in this build is a
            // generic rig), so GetBoneTransform cannot be used. The rig uses fixed bone names that the
            // game itself looks up (see AvatarSet.SetVRIKReferences), so map humanoid slots to those.
            BoneLookup lookup = new(sourceRoot);
            for (int i = 0; i < bones.Length; i++)
            {
                string[] candidates = GameBoneNames((HumanoidBone)i);
                if (candidates == null) continue;
                Transform found = lookup.Find(candidates);
                if (found == null) continue;
                _sources[i] = found;
            }
            if (playerAvatar != null) CapturePlayerLegs(playerAvatar);

            // The skin's bind pose is the source character's true rest pose. Frame one of an animation is
            // not: using it as the rest made the custom model hold whatever pose the performance began in.
            CaptureBindPose(sourceRoot);
            CaptureFingers();

            int matched = 0;
            foreach (Transform source in _sources) if (source != null) matched++;
            Plugin.L.LogInfo($"Custom avatar pose: {matched}/{bones.Length} bones matched to the source character.");
        }

        // Whether the game's character under this root already carries the bones a pose is copied from.
        //
        // The game builds its own avatar asynchronously: AvatarInitialize.Initialize is a coroutine and
        // AutoAvatarBuilder instantiates the body, so on the first lobby load the tagged character root
        // exists - and its AvatarInitialize is already there to be found - well before the rig with the
        // chr_* bones does. Configuring a driver against that empty hierarchy maps nothing at all, and
        // because the mapping is captured once, the model never recovers for the rest of the session:
        // its body stays in the pose it was imported in and no finger joint is ever recorded, so the
        // hands never fold. The player's arms and head still move because those are solved from the VR
        // anchors rather than from these bones, which is why the failure looked finger-only.
        internal static bool SourceRigPresent(Transform sourceRoot)
        {
            if (sourceRoot == null) return false;
            try
            {
                BoneLookup lookup = new(sourceRoot);
                foreach (HumanoidBone bone in HumanoidMap.Required)
                {
                    string[] candidates = GameBoneNames(bone);
                    if (candidates == null) continue;
                    if (lookup.Find(candidates) == null) return false;
                }
                return true;
            }
            catch { return false; }
        }

        // Whether this driver still mirrors the character under the given root, or has to be rebuilt.
        //
        // The game does not only build its avatar late, it also replaces it (a different instrument for
        // the player, a different lineup for the band - the boot lobby even carries a "Replay" player
        // body that a real one later takes over). A replacement is a fresh hierarchy of fresh Transform
        // objects, so the mapping captured at Configure time points at destroyed bones and the model
        // freezes in the pose it last held - again with working arms and a dead hand fold.
        //
        // A mapping can also simply be incomplete: Configure records whatever bones both rigs had at that
        // moment, so one taken against a half-built hierarchy keeps the gaps forever, even once the body
        // has appeared. Only a gap the custom model could actually use is reported, so a model with no
        // finger bones of its own is not rebuilt for ever.
        //
        // Both questions are answered from one scan, and by object identity rather than by name - looking
        // the names up again is exactly what Configure already did, so it would call a stale mapping
        // valid.
        //
        // 'error' is set when the check itself threw. The driver still reports itself stale then, and the
        // caller holds the rebuild back (see AvatarBuildBackoff) instead of retrying on every tick.
        internal bool IsStaleFor(Transform sourceRoot, out Exception error)
        {
            error = null;
            if (_bones == null || _sources == null || sourceRoot == null) return true;
            try
            {
                BoneLookup lookup = new(sourceRoot);
                if (!SameObject(lookup, HumanoidBone.Hips)) return true;
                for (int i = FirstFingerBone; i < _bones.Length && i < _sources.Length; i++)
                    if (_bones[i] != null && _sources[i] == null && SameObject(lookup, (HumanoidBone)i)) return true;
                return false;
            }
            catch (Exception e)
            {
                error = e;
                return true;
            }
        }

        // Whether the bone the driver captured for a slot is still the object that name resolves to.
        private bool SameObject(BoneLookup lookup, HumanoidBone bone)
        {
            Transform captured = _sources[(int)bone];
            if (captured == null) return false;
            Transform current = lookup.Find(GameBoneNames(bone));
            return current != null && current.Pointer == captured.Pointer;
        }

        // Reads each mapped bone's orientation in the skin's bind pose from the character's skinned
        // meshes: the inverse of a bindpose matrix is the bone's matrix in the renderer's space at bind.
        private void CaptureBindPose(Transform sourceRoot)
        {
            try
            {
                int found = 0;
                foreach (SkinnedMeshRenderer renderer in sourceRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (renderer == null || renderer.sharedMesh == null) continue;
                    Transform[] skinBones = renderer.bones;
                    Matrix4x4[] bindposes = renderer.sharedMesh.bindposes;
                    if (skinBones == null || bindposes == null) continue;
                    for (int k = 0; k < skinBones.Length && k < bindposes.Length; k++)
                    {
                        if (skinBones[k] == null) continue;
                        for (int i = 0; i < _sources.Length; i++)
                        {
                            if (_sources[i] == null || _sourceBindFrame[i] != null) continue;
                            if (_sources[i].Pointer != skinBones[k].Pointer) continue;
                            Matrix4x4 inverse = bindposes[k].inverse;
                            Vector3 forward = inverse.GetColumn(2);
                            Vector3 up = inverse.GetColumn(1);
                            if (forward.sqrMagnitude < 0.000001f || up.sqrMagnitude < 0.000001f) continue;
                            _sourceBindRotation[i] = Quaternion.LookRotation(forward, up);
                            _sourceBindFrame[i] = renderer.transform;
                            // The bind pose also carries the pelvis's authored *position* in the renderer's
                            // space, which is what FollowPelvis measures the animation's own translation
                            // against. A skinning matrix is bone.localToWorld * bindpose, and at bind that
                            // product is identity, so the inverse of the bindpose is the bone's matrix in
                            // the renderer's space - the same matrix the rotation above is read from.
                            if (i == (int)HumanoidBone.Hips)
                            {
                                _sourcePelvisBind = inverse.GetPosition();
                                _sourcePelvisFromBindPose = true;
                            }
                            found++;
                        }
                    }
                }
                Plugin.L.LogInfo($"Custom avatar pose: bind pose read for {found} source bones.");
            }
            catch (Exception e) { Plugin.L.LogWarning("Reading the source bind pose failed: " + e.Message); }
        }

        private AvatarSet _avatarSet;

        private void CapturePlayerLegs(AvatarSet avatarSet)
        {
            RootMotion.FinalIK.VRIK vrik = avatarSet.GetComponent<RootMotion.FinalIK.VRIK>();
            if (vrik == null || vrik.references == null)
                throw new InvalidOperationException("The player's VRIK references are not ready.");
            RootMotion.FinalIK.VRIK.References references = vrik.references;
            if (references.leftThigh == null || references.leftCalf == null || references.leftFoot == null
                || references.rightThigh == null || references.rightCalf == null || references.rightFoot == null)
                throw new InvalidOperationException("The player's VRIK leg references are not ready.");
            // The game selects Leg1 or Leg2 for footwear; only the selected chain receives the IK solve.
            _sources[(int)HumanoidBone.LeftUpperLeg] = references.leftThigh;
            _sources[(int)HumanoidBone.LeftLowerLeg] = references.leftCalf;
            _sources[(int)HumanoidBone.LeftFoot] = references.leftFoot;
            _sources[(int)HumanoidBone.LeftToes] = references.leftToes;
            _sources[(int)HumanoidBone.RightUpperLeg] = references.rightThigh;
            _sources[(int)HumanoidBone.RightLowerLeg] = references.rightCalf;
            _sources[(int)HumanoidBone.RightFoot] = references.rightFoot;
            _sources[(int)HumanoidBone.RightToes] = references.rightToes;
        }

        // World-space bind deltas work across rigs with different local bone axes.
        // The player is applied again after VRIK; plugin LateUpdate alone sees the unsolved pose.
        internal void Apply()
        {
            if (!_ready || _bones == null) return;
            if (!_restCaptured) CaptureRest();
            // The pelvis is the one bone whose motion is not only a rotation; see FollowPelvis. It is
            // opt-in: the lobby NPCs' idle clips sit them down, and the player's own vanilla body lowers
            // its pelvis onto the drum seat through VRIK, so the custom body has to settle by the same
            // offset or it stands up through the seated camera. It is written before the pose below
            // because moving the pelvis moves every bone that hangs off it, and those are read from
            // live world positions - solving the arms before the drop would leave the hands off the
            // controllers by exactly the sitting offset.
            if (_followPelvis) FollowPelvis();
            if (_trackAnchors)
            {
                MirrorBody(trackedAnchors: true);
                SolvePlayerAnchors();
            }
            else MirrorBody(trackedAnchors: false);
            // After the hands, whichever way they were placed: a fold only means anything relative to
            // them. This is the only part of the pose that is written in local space.
            MirrorFingers();
            // The face and hair of a Unity rip hang off their own skeletons' heads, which the humanoid
            // map never resolves and nothing else drives. Turn them by however far the mapped head moved.
            AimParallelHeads();
        }

        private void MirrorBody(bool trackedAnchors)
        {
            for (int i = 0; i < _bones.Length && i < FirstFingerBone; i++)
            {
                HumanoidBone bone = (HumanoidBone)i;
                // Only the head and arms have tracking targets; the body and legs still need VRIK's pose.
                if (trackedAnchors && (bone == HumanoidBone.Head
                    || (bone >= HumanoidBone.LeftUpperArm && bone <= HumanoidBone.LeftHand)
                    || (bone >= HumanoidBone.RightUpperArm && bone <= HumanoidBone.RightHand))) continue;
                Transform destination = _bones[i];
                Transform source = _sources[i];
                if (destination == null || source == null) continue;
                Quaternion sourceBind = _sourceBindFrame[i] != null
                    ? _sourceBindFrame[i].rotation * _sourceBindRotation[i]
                    : _sourceWorldRest[i];
                Quaternion delta = source.rotation * Quaternion.Inverse(sourceBind);
                destination.rotation = delta * (_rigRoot.rotation * _boneRootRest[i]);
            }
        }

        // Places the model's other head bones (the face and hair skeletons of a Unity rip) on the mapped
        // head, so the layers that do not belong to the humanoid rig follow it. Nothing else drives them:
        // only the humanoid map's Head is a bone the game's animator reaches, so without this the body's
        // head turned while the face, eyes, mouth and hair stayed behind, which reads as the head not
        // moving at all and only some accessory layers turning. See AvatarHeadSkeleton for the maths and
        // the self-tests.
        private void AimParallelHeads()
        {
            if (_parallelHeads == null || _parallelHeads.Length == 0) return;
            Transform head = _bones[(int)HumanoidBone.Head];
            if (head == null) return;
            Vector3 headPosition = head.position;
            Quaternion headRotation = head.rotation;
            for (int i = 0; i < _parallelHeads.Length; i++)
            {
                Transform copy = _parallelHeads[i];
                if (copy == null || copy == head) continue;
                if (!_parallelHeadOffset.TryGetValue(copy, out AvatarHeadSkeleton.Offset offset)) continue;
                AvatarHeadSkeleton.Apply(ToAxis(headPosition),
                    headRotation.x, headRotation.y, headRotation.z, headRotation.w, offset,
                    out AvatarHeadTurn.Axis position, out float x, out float y, out float z, out float w);
                copy.SetPositionAndRotation(ToVector(position), new Quaternion(x, y, z, w));
            }
        }

        private Transform[] _parallelHeads;
        private readonly Dictionary<Transform, AvatarHeadSkeleton.Offset> _parallelHeadOffset = [];

        private static AvatarHeadTurn.Axis ToAxis(Vector3 value) => new(value.x, value.y, value.z);

        private static Vector3 ToVector(AvatarHeadTurn.Axis value) => new(value.X, value.Y, value.Z);

        private Quaternion[] _sourceWorldRest;
        private Quaternion[] _boneRootRest;
        private bool _restCaptured;

        // Recorded on the first frame, before any posing: the custom bones' imported orientations, kept
        // relative to the rig root so they stay valid while the root moves and turns. The first-frame
        // source pose is only a fallback for bones the skin's bind pose does not cover.
        private void CaptureRest()
        {
            _restCaptured = true;
            Quaternion inverseRoot = _rigRoot != null ? Quaternion.Inverse(_rigRoot.rotation) : Quaternion.identity;
            for (int i = 0; i < _bones.Length && i < _boneRootRest.Length; i++)
                _boneRootRest[i] = _bones[i] != null ? inverseRoot * _bones[i].rotation : Quaternion.identity;
            for (int i = 0; i < _sources.Length && i < _sourceWorldRest.Length; i++)
                _sourceWorldRest[i] = _sources[i] != null ? _sources[i].rotation : Quaternion.identity;

            // The parallel skeletons' heads are only ever placed relative to this first frame, so their
            // rest has to come from here rather than from a frame that is already posed.
            if (_parallelHeads == null) return;
            Transform head = _bones[(int)HumanoidBone.Head];
            if (head == null) return;
            Vector3 headPosition = head.position;
            Quaternion headRotation = head.rotation;
            foreach (Transform copy in _parallelHeads)
            {
                if (copy == null || copy == head) continue;
                Vector3 copyPosition = copy.position;
                Quaternion copyRotation = copy.rotation;
                _parallelHeadOffset[copy] = AvatarHeadSkeleton.Capture(ToAxis(headPosition),
                    headRotation.x, headRotation.y, headRotation.z, headRotation.w,
                    ToAxis(copyPosition), copyRotation.x, copyRotation.y, copyRotation.z, copyRotation.w);
            }
        }
    }
}
