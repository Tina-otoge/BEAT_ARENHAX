using UnityEngine;

namespace BeatArenhax.CustomAvatars
{
    // The pelvis follow: the lobby NPCs' idle clips translate the pelvis, which rotations alone do not
    // carry, and the player's vanilla body sits down onto the drum seat the same way.
    internal sealed partial class CustomAvatarPoseDriver
    {
        // Measures the two pelvises against each other while both rigs are still in their authored rest
        // pose, which is what the world-space offset in FollowPelvis is scaled by.
        //
        // The heights are taken in world space from each rig's own root - the marker the rigs stand on -
        // so the two numbers are directly comparable: the hierarchies carry different node scales, and a
        // ratio of raw local coordinates would mix those in. The game's side is read from the bind pose
        // rather than from the current pose, because an NPC that is already sitting when the model is
        // selected would otherwise be measured as sitting and the correction would never apply.
        private void CapturePelvis()
        {
            _pelvisReady = false;
            if (_sources == null || _bones == null || _rigRoot == null) return;
            int hips = (int)HumanoidBone.Hips;
            Transform source = _sources[hips];
            Transform destination = _bones[hips];
            Transform frame = _sourceBindFrame[hips];
            if (source == null || destination == null || frame == null) return;
            // Without the authored position from the bind pose there is no standing reference to measure
            // the animation's translation against.
            if (!_sourcePelvisFromBindPose) return;

            _customPelvisRest = _rigRoot.InverseTransformPoint(destination.position);
            // Both rigs are compared from the same origin: the offset between the two roots is what the
            // rig follow applies every frame, so only the shape above the ground matters here.
            _sourcePelvisStandingHeight = frame.TransformPoint(_sourcePelvisBind).y - _rigRoot.position.y;
            _customPelvisStandingHeight = _rigRoot.TransformPoint(_customPelvisRest).y - _rigRoot.position.y;
            _pelvisReady = _sourcePelvisStandingHeight > 0.05f && _customPelvisStandingHeight > 0.05f;
        }

        // Asks the driver to carry the source pelvis's translation as well as its rotation.
        //
        // The lobby NPCs need this: their idle clips lift the pelvis onto a couch and back up, and
        // the model was otherwise left standing at the height the skeleton was authored at. On stage the
        // band members' clips keep the pelvis where the rig follow already puts it, so the extra write is
        // not wanted there. The player's own body needs it in the drum scene, where the vanilla VRIK
        // lowers its pelvis onto the seat - without the follow the custom model stands up through the
        // seated camera. In the lobby the player's pelvis stays at its bind-pose height, so the delta
        // is zero and the write is a no-op. See FollowPelvis, and the callers in LobbyBandAvatars and
        // BandAvatarSync.ApplySlot.
        internal void FollowSourcePelvis()
        {
            CapturePelvis();
            _followPelvis = _pelvisReady;
            if (!_followPelvis)
                Plugin.L.LogInfo("Custom avatar pose: the source pelvis has no bind pose to follow; the model keeps its rest height.");
        }

        // Places the custom model's pelvis where the game's character has it.
        //
        // Every other bone is mirrored as a rotation, and the rig root follows the character's own root,
        // which covers walking and turning. The game's idle clips, however, also *translate* the bones:
        // an NPC sitting on a couch, leaning on a wall or standing back up is authored as position
        // curves, and the pelvis travels about 0.6 m between standing and sitting. Mirroring rotations
        // alone left the custom avatar at its rest height while the vanilla body it replaced had already
        // sat down, so the models floated roughly half a metre above the furniture.
        //
        // The motion is measured in the skinned renderer's own space. That node is a child of the
        // character root the rig root already follows, so it carries the character's placement along and
        // the difference against the bind pose is exactly the animation's own translation - the root's
        // movement is not counted twice. Only the pelvis is followed: on every other bone those position
        // curves repeat the authored rest position, so their rotations describe them completely.
        //
        // The scale is the ratio of the two pelvises' standing heights, because the custom rig is
        // normalised to a different body height; a shorter model has to settle by proportionally less or
        // it sinks into the seat.
        private void FollowPelvis()
        {
            if (!_pelvisReady || _sources == null || _bones == null || _rigRoot == null) return;
            int hips = (int)HumanoidBone.Hips;
            Transform source = _sources[hips];
            Transform destination = _bones[hips];
            Transform frame = _sourceBindFrame[hips];
            if (source == null || destination == null || frame == null) return;

            Vector3 moved = source.position - frame.TransformPoint(_sourcePelvisBind);
            // A wild offset means the source hierarchy is no longer the one the bind pose came from.
            if (moved.sqrMagnitude > 25f) return;
            float scale = Mathf.Clamp(_customPelvisStandingHeight / _sourcePelvisStandingHeight, 0.5f, 2f);
            destination.position = _rigRoot.TransformPoint(_customPelvisRest) + (moved * scale);
        }

        // The pelvis as the bind pose authored it in the renderer's frame, the custom pelvis at rest
        // relative to its rig root, and each rig's pelvis height standing - all read before anything is
        // posed.
        private Vector3 _sourcePelvisBind;
        private Vector3 _customPelvisRest;
        private float _sourcePelvisStandingHeight;
        private float _customPelvisStandingHeight;
        private bool _pelvisReady;
        private bool _sourcePelvisFromBindPose;
        private bool _followPelvis;
    }
}
