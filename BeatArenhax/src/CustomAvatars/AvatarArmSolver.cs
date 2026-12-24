using UnityEngine;

namespace BeatArenhax.CustomAvatars
{
    // Analytic two-bone IK that puts a character's arm on the real controller.
    //
    // Written for a custom avatar, whose rig is not the game's and therefore cannot be driven by the
    // game's VRIK, but the same maths is what puts the game's own arm on the controller when that body is
    // hidden and only its arm is drawn over the model (see VanillaArms). Keeping it in one place means
    // both arms stretch, bend and frame the wrist the same way, so the borrowed hand lands exactly where
    // the custom arm's hand would have been.
    //
    // Bone axes differ per rig (VRM bones often point down their own axis), so the solve measures the rest
    // directions, lengths and orientations from the rig itself instead of assuming any local axis.
    internal sealed class AvatarArmSolver
    {
        // Controller target axes that correspond to a real hand's fingers and back of the hand, measured
        // in game (see Solve). The right target is the left frame rolled 180 degrees about its forward
        // axis, which negates both axes: fingers along +X and the back of the hand along -Y. Flipping only
        // the back to +Y is the left frame rolled 180 about X instead, which is a different pose and turns
        // the right hand over on a real controller.
        private static readonly Vector3 LeftFingersAxis = Vector3.left;
        private static readonly Vector3 LeftBackAxis = Vector3.up;
        private static readonly Vector3 RightFingersAxis = Vector3.right;
        private static readonly Vector3 RightBackAxis = Vector3.down;

        // How the discrepancy between the arm's swing and the hand's controller-driven roll is shared out,
        // as the fraction taken by the upper arm; the forearm takes the rest.
        //
        // A joint that takes the whole discrepancy bunches up its skin. With a share of u the torsion is 2u on the shoulder,
        // a*(1-2u) on the elbow and a*(1-u) on the wrist; at 0.35 the worst of the three is smallest.
        private const float UpperArmTwistShare = 0.35f;

        private Transform _upper, _lower, _hand, _otherUpper, _head, _hips, _target;
        private bool _left;
        // The solved upper-arm direction for this frame, kept so the roll sharing below can turn about it.
        private Vector3 _upperSolvedDirection;
        private ArmRest _rest;
        private AnimationCurve _stretchCurve;
        private float _stretchWeight = 1f;

        internal void Configure(Transform upper, Transform lower, Transform hand, Transform otherUpper,
            bool left, Transform head, Transform hips, Transform target)
        {
            // A different rig (the game replaced the character) invalidates the measured rest pose.
            if (upper != _upper) _rest = default;
            _upper = upper;
            _lower = lower;
            _hand = hand;
            _otherUpper = otherUpper;
            _left = left;
            _head = head;
            _hips = hips;
            _target = target;
            if (Ready && !_rest.Captured) CaptureRest();
        }

        // Empty VRIK curves use the game's authored default; short arms can still add reach beyond it.
        internal void SetStretchCurve(AnimationCurve curve, float weight)
        {
            _stretchCurve = curve != null && curve.length >= 2 ? curve : null;
            _stretchWeight = Mathf.Clamp01(weight);
        }

        // Reads a character's arm stretch tuning off the game rig that owns it.
        internal static void ApplyVrikStretch(AvatarArmSolver solver, AvatarSet set)
        {
            if (solver == null || set == null) return;
            try
            {
                RootMotion.FinalIK.VRIK vrik = set.GetComponent<RootMotion.FinalIK.VRIK>();
                if (vrik == null || vrik.solver == null || vrik.solver.leftArm == null) return;
                AnimationCurve curve = vrik.solver.leftArm.stretchCurve;
                if (curve == null || curve.length < 2) return;
                solver.SetStretchCurve(curve, vrik.solver.leftArm.positionWeight);
            }
            catch (System.Exception e)
            {
                Plugin.L.LogWarning("Reading the VRIK stretch curve failed: " + e.Message);
            }
        }

        internal bool Ready =>
            _upper != null && _lower != null && _hand != null && _target != null;

        // Places the wrist on the target, bends the elbow towards a relaxed arm's pole, and frames the hand
        // on the controller. Called after the game's Animator wrote this frame's pose.
        internal void Solve()
        {
            if (!Ready) return;
            // Measure once, from the rig's own rest pose, before any solving has happened.
            if (!_rest.Captured) CaptureRest();

            Vector3 root = _upper.position;
            Vector3 wanted = _target.position;
            float restUpperLength = _rest.UpperLength;
            float restLowerLength = _rest.LowerLength;
            if (restUpperLength < 0.0001f || restLowerLength < 0.0001f) return;

            Vector3 targetOffset = wanted - root;
            float distance = targetOffset.magnitude;
            if (distance < 0.0001f) return;
            Vector3 toTarget = targetOffset / distance;
            float stretch = StretchAt(distance / (restUpperLength + restLowerLength));
            // The vanilla curve caps at 30%, but a short custom arm must still reach the controller.
            float scale = AvatarArmStretch.ScaleForReach(distance, restUpperLength + restLowerLength, stretch);
            float upperLength = restUpperLength * scale;
            float lowerLength = restLowerLength * scale;

            float reach = Mathf.Clamp(distance, Mathf.Abs(upperLength - lowerLength) + AvatarArmStretch.BendMargin,
                upperLength + lowerLength - AvatarArmStretch.BendMargin);

            // Bend the elbow towards the side, down and back, which is where a relaxed arm's elbow sits.
            // The direction comes from the shoulder line, so both arms lean outwards and backwards - see
            // AvatarArmPole, which also covers why reading "outwards" and "backwards" off that line
            // without a shared side turned the right arm inside out.
            Vector3 across = _otherUpper != null ? _otherUpper.position - root : Vector3.zero;
            if (!AvatarArmPole.ElbowDirection(toTarget.x, toTarget.y, toTarget.z, reach, upperLength, lowerLength,
                across.x, across.y, across.z, _left,
                out float upperX, out float upperY, out float upperZ)) return;
            Vector3 upperDirection = new(upperX, upperY, upperZ);
            _upperSolvedDirection = upperDirection;
            Vector3 elbow = root + (upperDirection * upperLength);
            Vector3 handDirection = root + (toTarget * reach) - elbow;
            if (handDirection.sqrMagnitude < 0.000001f) return;
            handDirection.Normalize();

            // The wrist follows the controller by mapping two frames onto each other. The rest hand has its
            // fingers along the arm and the back of the hand up (palm on the floor in a T-pose). The
            // controller target's axes were measured in game with a real hand held palm down, fingers
            // forward: the left target has the fingers along -X and the back of the hand along +Y, and the
            // right target is the same frame rolled 180 degrees (fingers along +X, back of the hand along
            // -Y). Its forward axis is not the fingers' direction. The rest frame is measured from the
            // skeleton, so it does not depend on how the exporter oriented the hand bone.
            Vector3 restFingers = _rest.LowerDir;
            Vector3 restBack = -_rest.PalmDir;
            Vector3 nowFingers = _target.rotation * (_left ? LeftFingersAxis : RightFingersAxis);
            Vector3 nowBack = _target.rotation * (_left ? LeftBackAxis : RightBackAxis);
            Quaternion restFrame = Quaternion.LookRotation(restFingers, restBack);
            Quaternion nowFrame = Quaternion.LookRotation(nowFingers, nowBack);
            Quaternion handRotation = nowFrame * Quaternion.Inverse(restFrame) * _rest.HandRot;

            ArmTwist(restFingers, handDirection, handRotation,
                out Quaternion upperRotation, out Quaternion lowerRotation);
            _upper.rotation = upperRotation;
            _lower.rotation = lowerRotation;
            // Rotations alone would place the elbow and wrist at the rig's own segment lengths, so a
            // stretched arm would never actually reach further. The solved positions are written out
            // instead, which is exactly what the game's VRIK does for the stretchable arm bones - that is
            // what makes the arm visibly lengthen when the real hand reaches past it. They are written even
            // when nothing is stretched, both because that is then the same position the rotations already
            // imply and because it restores the rest offsets after a frame that did stretch. World-space
            // writes, so the rotation order above does not matter to the result.
            _lower.position = elbow;
            _hand.position = root + (toTarget * reach);
            _hand.rotation = handRotation;
        }

        // Shares the arm's roll between the upper arm and the forearm (see UpperArmTwistShare), so a wrist that does not
        // agree with its forearm does not put the whole difference into one joint. Each part turns about its own bone.
        private void ArmTwist(Vector3 restFingers, Vector3 fingers, Quaternion handRotation,
            out Quaternion upperRotation, out Quaternion lowerRotation)
        {
            Quaternion upperSwing = Quaternion.FromToRotation(_rest.UpperDir, _upperSolvedDirection);
            upperRotation = upperSwing * _rest.UpperRot;
            Quaternion swing = Quaternion.FromToRotation(restFingers, fingers);
            lowerRotation = swing * _rest.LowerRot;

            // Only the part of the disagreement about the arm's own line can be taken: anything else would
            // tilt a segment off the solved line to the wrist. What is left is a real wrist bend, and the
            // hand has to do that itself.
            float angle = AvatarForearmTwist.Degrees(
                restFingers.x, restFingers.y, restFingers.z,
                fingers.x, fingers.y, fingers.z,
                _rest.HandRot.x, _rest.HandRot.y, _rest.HandRot.z, _rest.HandRot.w,
                handRotation.x, handRotation.y, handRotation.z, handRotation.w);
            if (float.IsNaN(angle) || Mathf.Abs(angle) < 0.0001f) return;

            // The upper arm's share, about its own length: it turns the whole arm below it, which is what
            // moves the elbow's roll without moving the elbow itself.
            Vector3 upperAxis = _upperSolvedDirection.sqrMagnitude > 0.000001f
                ? _upperSolvedDirection.normalized : _rest.UpperDir;
            float upperShare = angle * UpperArmTwistShare;
            upperRotation = Quaternion.AngleAxis(upperShare, upperAxis) * upperRotation;
            // The forearm takes the rest about its own length. Twisting the upper arm has already carried
            // the forearm's line round with it, so this remainder is what the hand still sees; the two
            // shares add up to the whole discrepancy, so the hand lands where the controller asks.
            Vector3 lowerAxis = fingers.sqrMagnitude > 0.000001f ? fingers.normalized : restFingers;
            lowerRotation = Quaternion.AngleAxis(angle - upperShare, lowerAxis) * lowerRotation;
        }

        // Reads, from the pose the arm is in before anything has been solved: the directions and lengths of
        // both segments, their orientations, the hand's orientation and which way is "down" for the palm.
        // Captured once because the stretch moves the child bones out, so measuring them on a later frame
        // would feed last frame's stretch back in.
        private void CaptureRest()
        {
            _rest.UpperDir = (_lower.position - _upper.position).normalized;
            _rest.LowerDir = (_hand.position - _lower.position).normalized;
            _rest.UpperRot = _upper.rotation;
            _rest.LowerRot = _lower.rotation;
            _rest.HandRot = _hand.rotation;
            // A T-posed rig has its fingers pointing out along the arm and its palm facing the floor, so the
            // hand's rest frame is built from exactly those two directions - not from the hand bone's own
            // axes, which differ per exporter.
            _rest.PalmDir = -ModelUp();
            _rest.UpperLength = (_lower.position - _upper.position).magnitude;
            _rest.LowerLength = (_hand.position - _lower.position).magnitude;
            _rest.Captured = true;
        }

        private float StretchAt(float stretchFactor) => _stretchCurve == null
                ? AvatarArmStretch.Evaluate(stretchFactor)
                : AvatarArmStretch.Clamp(_stretchCurve.Evaluate(stretchFactor) * _stretchWeight);

        // True up for the rig, measured from its own skeleton: a VRM's scene root is often rotated for a
        // Z-up conversion, so the root transform's up axis is not a reliable "up".
        private Vector3 ModelUp()
        {
            if (_head != null && _hips != null)
            {
                Vector3 up = _head.position - _hips.position;
                if (up.sqrMagnitude > 0.0001f) return up.normalized;
            }
            return Vector3.up;
        }

        private struct ArmRest
        {
            internal Vector3 UpperDir, LowerDir, PalmDir;
            internal Quaternion UpperRot, LowerRot, HandRot;
            internal float UpperLength, LowerLength;
            internal bool Captured;
        }
    }
}
