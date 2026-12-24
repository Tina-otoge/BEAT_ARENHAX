using UnityEngine;

namespace BeatArenhax.CustomAvatars
{
    // The player's own avatar: the head follows the headset and the arms are solved to the controllers.
    internal sealed partial class CustomAvatarPoseDriver
    {
        // The game's lobby VRIK does not actually move the hand bones in this scene, so mirroring can
        // never show tracked hands. Instead the player's arms are solved to the real VR anchors with a
        // two-bone IK, and the head follows the camera.
        internal void TrackPlayerAnchors(Transform cameraAnchor, Transform leftAnchor, Transform rightAnchor)
        {
            _cameraAnchor = cameraAnchor;
            _trackAnchors = cameraAnchor != null || leftAnchor != null || rightAnchor != null;
            // Capture the arm rest frames before mirroring a seated or crouched source body.
            ConfigureArm(_leftArm, HumanoidBone.LeftUpperArm, HumanoidBone.LeftLowerArm, HumanoidBone.LeftHand, leftAnchor);
            ConfigureArm(_rightArm, HumanoidBone.RightUpperArm, HumanoidBone.RightLowerArm, HumanoidBone.RightHand, rightAnchor);
        }

        private Transform _cameraAnchor;
        private bool _trackAnchors;

        private void SolvePlayerAnchors()
        {
            if (!_trackAnchors) return;
            // Head: turn the head bone the same way the camera turned; the neck keeps the body upright.
            Transform head = _bones[(int)HumanoidBone.Head];
            if (head != null && _cameraAnchor != null) AimHead(head);
            if (!_stretchCaptured) CaptureStretch();
            _leftArm.Solve();
            _rightArm.Solve();
        }

        // Use the source rig's stretch curve; the arm solver adds reach when a short model needs more.
        private void CaptureStretch()
        {
            _stretchCaptured = true;
            if (_avatarSet == null) return;
            AvatarArmSolver.ApplyVrikStretch(_leftArm, _avatarSet);
            AvatarArmSolver.ApplyVrikStretch(_rightArm, _avatarSet);
            Plugin.L.LogInfo("Custom avatar arms stretch with the game's own VRIK curve.");
        }

        private readonly AvatarArmSolver _leftArm = new();
        private readonly AvatarArmSolver _rightArm = new();

        private bool _stretchCaptured;

        private void ConfigureArm(AvatarArmSolver solver, HumanoidBone upper, HumanoidBone lower, HumanoidBone hand,
            Transform target)
        {
            if (target == null) return;
            Transform upperBone = _bones[(int)upper];
            Transform lowerBone = _bones[(int)lower];
            Transform handBone = _bones[(int)hand];
            if (upperBone == null || lowerBone == null || handBone == null) return;
            bool left = upper == HumanoidBone.LeftUpperArm;
            solver.Configure(upperBone, lowerBone, handBone,
                _bones[(int)(left ? HumanoidBone.RightUpperArm : HumanoidBone.LeftUpperArm)], left,
                _bones[(int)HumanoidBone.Head], _bones[(int)HumanoidBone.Hips], target);
        }

        // Turns the head by the yaw and pitch the camera moved through since the rest look was captured.
        //
        // The head's "look" axis differs per rig and the model is turned to face the same way as the
        // player, so the rest head orientation is turned by however far the camera turned rather than
        // copied. The turn itself is built by AvatarHeadTurn: aiming the rest look direction at the
        // current one with one minimal-arc rotation flipped the head right over on a tiny nod once the
        // camera was about half a circle from where that direction was captured, and rolled it at
        // in-between headings. See that class for the details and the self-tests.
        private void AimHead(Transform head)
        {
            Vector3 wanted = _cameraAnchor.forward;
            if (!_headRestCaptured)
            {
                _headRest = head.rotation;
                _cameraRestLook = wanted;
                Vector3 restForward = Vector3.ProjectOnPlane(_cameraRestLook, Vector3.up);
                _headYaw = 0f;
                if (restForward.sqrMagnitude > AvatarHeadTurn.Epsilon)
                {
                    _headSide = Vector3.Cross(Vector3.up, restForward).normalized;
                }
                else
                {
                    // Looking straight up or down: no heading to measure from, so any horizontal axis
                    // will do; the first yaw sets the real one.
                    Vector3 right = Vector3.ProjectOnPlane(head.right, Vector3.up);
                    _headSide = right.sqrMagnitude > AvatarHeadTurn.Epsilon ? right.normalized : Vector3.right;
                }
                _headRestCaptured = true;
            }

            AvatarHeadTurn.Solve(ToAxis(_cameraRestLook), ToAxis(_headSide), ToAxis(wanted),
                ref _headYaw, out float pitch, out AvatarHeadTurn.Axis axis);
            Vector3 side = ToVector(axis);
            head.rotation = Quaternion.AngleAxis(pitch, side)
                * Quaternion.AngleAxis(_headYaw, Vector3.up) * _headRest;
        }

        private Quaternion _headRest;
        private Vector3 _cameraRestLook;
        private Vector3 _headSide;
        private float _headYaw;
        private bool _headRestCaptured;
    }
}
