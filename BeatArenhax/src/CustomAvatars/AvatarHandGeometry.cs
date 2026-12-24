namespace BeatArenhax.CustomAvatars
{
    // Measures how much of a model's skin is actually bound to its hands.
    //
    // A humanoid model can carry the hand bones - so it maps, poses and passes every validity check like
    // any other - and still draw nothing there. The Polaris Chord rips ship one layer per costume part,
    // and a body layer can end at the forearm: 0005 DAIKAISHO ORUKA c4.fbx has L_Arm and L_ForeArm
    // vertices and not one bound to a hand or a finger, because that layer is drawn without hands. The
    // model is fine as an avatar but impossible to aim with, since every menu in this game is touched
    // with the hands and nothing shows where they are. See VanillaArms for what is drawn instead.
    //
    // Kept free of UnityEngine so the standalone self-tests can cover the counting rule.
    internal static class AvatarHandGeometry
    {
        // A hand drawn with fewer vertices than this is not drawn at all. A real hand has hundreds
        // (VRoid's are in the thousands) and a simple one a few dozen; a rip that only kept the hand
        // bones of its skeleton has none.
        internal const int MinimumVertices = 8;

        // A vertex belongs to the hand when most of it does: at least this much of its weight is on the
        // hand joint or on one of the finger joints hanging off it.
        internal const float MinimumWeight = 0.5f;

        // Counts the vertices of one skinned mesh whose weight on the marked joints reaches the
        // threshold. 'joints' holds four joint indices per vertex and 'weights' the matching weights,
        // which is how a skinned mesh stores them (JOINTS_0/WEIGHTS_0 order).
        internal static int Count(int vertexCount, int[] joints, float[] weights, bool[] isHand)
        {
            if (joints == null || weights == null || isHand == null) return 0;
            int found = 0;
            for (int vertex = 0; vertex < vertexCount; vertex++)
            {
                float total = 0f;
                for (int slot = 0; slot < 4; slot++)
                {
                    int row = (vertex * 4) + slot;
                    if (row >= joints.Length || row >= weights.Length) break;
                    int joint = joints[row];
                    if (joint < 0 || joint >= isHand.Length || !isHand[joint]) continue;
                    total += weights[row];
                }
                if (total >= MinimumWeight) found++;
            }
            return found;
        }

        // True when enough vertices are bound to the hand for it to be visible at all.
        internal static bool HasHand(int vertices) => vertices >= MinimumVertices;
    }
}
