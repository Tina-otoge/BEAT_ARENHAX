using System;

namespace BeatArenhax.CustomAvatars
{
    // The vanilla stretch curve, plus the minimum scale needed to reach a tracked hand.
    //
    // The game's VRIK pushes the elbow and the wrist out along the arm by the same fraction before it
    // solves the chain: m = stretchCurve.Evaluate(distanceToTarget / armLength), applied to both
    // segments. That is what makes the vanilla upper arm visibly stretch once the real hand reaches
    // past the avatar's arm length, so the forearm keeps up with the controller instead of the hand
    // stopping short.
    //
    // The curve authored on the game's VRIK prefabs (leftArm/rightArm stretchCurve on NPC_Male,
    // NPC_Female and MainVTuber) is keyed (0.9, 0) slope 0.5, (1.0, 0.05) slope 0.667 and (1.3, 0.3)
    // slope 0.833, extrapolated constantly on both ends: nothing stretches until the hand is 10% short
    // of full reach, 5% at full reach, and the stretch caps at 30% from 1.3 arm lengths on. This class
    // repeats that curve as the fallback for a rig whose own curve is left empty (the solver's default),
    // which would otherwise mean no stretch at all.
    //
    // Kept free of UnityEngine so the standalone self-tests can cover it - Unity's AnimationCurve
    // cannot be built in the test runner.
    internal static class AvatarArmStretch
    {
        // Largest stretch the game's authored curve reaches.
        internal const float AuthoredMax = 0.3f;

        // Bound the authored curve independently of the extra length required to reach a tracked hand.
        internal const float Limit = 1f;

        internal const float BendMargin = 0.005f;

        // Keep the authored bend where possible, but never cap a short model's hand below its target.
        internal static float ScaleForReach(float distance, float armLength, float curveStretch) =>
            Math.Max(1f + Clamp(curveStretch), (distance + BendMargin) / armLength);

        private static readonly float[] Times = [0.9f, 1.0f, 1.3f];
        private static readonly float[] Values = [0f, 0.05f, 0.3f];
        private static readonly float[] Slopes = [0.5f, 0.6666667f, 0.8333334f];

        // Clamps an evaluated stretch into the range an arm can be posed with.
        internal static float Clamp(float stretch) =>
            float.IsNaN(stretch) ? 0f : Math.Clamp(stretch, 0f, Limit);

        // The game's authored curve: AnimationCurve.Evaluate's cubic Hermite between the keys, constant
        // outside them, for distanceToTarget / armLength.
        internal static float Evaluate(float stretchFactor)
        {
            if (float.IsNaN(stretchFactor) || stretchFactor <= Times[0]) return Values[0];
            if (stretchFactor >= Times[^1]) return Values[^1];

            int index = stretchFactor < Times[1] ? 0 : 1;
            float span = Times[index + 1] - Times[index];
            float t = (stretchFactor - Times[index]) / span;
            float t2 = t * t;
            float t3 = t2 * t;
            float value = (((2f * t3) - (3f * t2) + 1f) * Values[index])
                + ((t3 - (2f * t2) + t) * (Slopes[index] * span))
                + (((-2f * t3) + (3f * t2)) * Values[index + 1])
                + ((t3 - t2) * (Slopes[index + 1] * span));
            return Math.Clamp(value, 0f, AuthoredMax);
        }
    }
}
