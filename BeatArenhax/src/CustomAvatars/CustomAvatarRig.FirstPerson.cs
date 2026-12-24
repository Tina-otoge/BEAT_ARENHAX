using System.Collections.Generic;
using UnityEngine;

namespace BeatArenhax.CustomAvatars
{
    // The first-person head: the VR eye draws the model without its head, every other camera with it.
    internal sealed partial class CustomAvatarRig
    {
        // First-person head. Many VRM avatars draw the whole body, head included, from one skinned mesh,
        // so the head cannot be hidden by layer or by renderer. The bone-scale trick fails too: skinning
        // has already run by the time a camera starts rendering, so a scale change made in the render
        // callback only shows up a frame later, after the next camera has changed it again.
        //
        // Instead each skinned mesh that has head triangles gets a second, "headless" renderer built
        // from the same bones with those triangles removed. A render callback then swaps which of the two
        // is enabled per camera - the same renderer toggle the spectator NPC view uses - and a renderer's
        // enabled flag is evaluated when the camera culls, so it takes effect in the same frame.
        internal void PrepareFirstPerson()
        {
            Transform head = Bones != null ? Bones[(int)HumanoidBone.Head] : null;
            if (head == null) return;
            // Unity-ripped characters split the body, the face and the hair into separate skeletons, each with its own
            // Head at the same point, so all of them count as head.
            List<Transform> heads = FindHeadSkeletons(head);
            int split = 0, removedTotal = 0;
            foreach (SkinnedPart part in _skinnedParts)
            {
                Transform[] joints = part.Renderer.bones;
                if (joints == null || joints.Length == 0) continue;
                bool[] isHead = new bool[joints.Length];
                bool anyHead = false;
                for (int i = 0; i < joints.Length; i++)
                {
                    isHead[i] = joints[i] != null && UnderAny(joints[i], heads);
                    anyHead |= isHead[i];
                }
                if (!anyHead) continue;

                BoneWeight[] weights = part.Weights;
                float[] headWeight = new float[weights.Length];
                for (int v = 0; v < weights.Length; v++)
                {
                    BoneWeight w = weights[v];
                    headWeight[v] = HeadShare(isHead, w.boneIndex0, w.weight0) + HeadShare(isHead, w.boneIndex1, w.weight1)
                        + HeadShare(isHead, w.boneIndex2, w.weight2) + HeadShare(isHead, w.boneIndex3, w.weight3);
                }

                // A triangle belongs to the head when, on average, its vertices are mostly bound to it.
                List<int> kept = new(part.Indices.Length);
                int removed = 0;
                for (int t = 0; t + 2 < part.Indices.Length; t += 3)
                {
                    int a = part.Indices[t], b = part.Indices[t + 1], c = part.Indices[t + 2];
                    // BuildMesh only keeps triangles whose corners exist; a stray one is simply kept.
                    if ((uint)a >= (uint)headWeight.Length || (uint)b >= (uint)headWeight.Length
                        || (uint)c >= (uint)headWeight.Length)
                    {
                        kept.Add(a);
                        kept.Add(b);
                        kept.Add(c);
                        continue;
                    }
                    if ((headWeight[a] + headWeight[b] + headWeight[c]) / 3f >= 0.5f) { removed++; continue; }
                    kept.Add(a);
                    kept.Add(b);
                    kept.Add(c);
                }
                if (removed == 0) continue;

                HeadPair pair = new() { Full = part.Renderer };
                if (kept.Count > 0)
                {
                    Mesh clone = UnityEngine.Object.Instantiate(part.Mesh);
                    clone.name = part.Mesh.name + " (headless)";
                    clone.triangles = kept.ToArray();
                    clone.RecalculateBounds();
                    Owned.Add(clone);
                    GameObject obj = new(part.Renderer.gameObject.name + "_Headless") { layer = part.Renderer.gameObject.layer };
                    obj.transform.SetParent(part.Renderer.transform.parent, false);
                    SkinnedMeshRenderer headless = obj.AddComponent<SkinnedMeshRenderer>();
                    headless.sharedMesh = clone;
                    headless.bones = joints;
                    headless.rootBone = part.Renderer.rootBone;
                    headless.sharedMaterial = part.Renderer.sharedMaterial;
                    headless.updateWhenOffscreen = true;
                    headless.enabled = false;
                    pair.Headless = headless;
                }
                _headPairs.Add(pair);
                split++;
                removedTotal += removed;
            }
            Plugin.L.LogInfo($"Custom avatar first-person head: {split} mesh(es) split, {removedTotal} head triangles removed from the VR view; " +
                $"head bones turned together: {heads.Count} ({string.Join(", ", heads.ConvertAll(h => h.parent != null ? h.parent.name + "/" + h.name : h.name))}).");
        }

        private static float HeadShare(bool[] isHead, int index, float weight) =>
            weight > 0f && index >= 0 && index < isHead.Length && isHead[index] ? weight : 0f;

        private sealed class HeadPair
        {
            internal SkinnedMeshRenderer Full;
            internal SkinnedMeshRenderer Headless;
        }

        private readonly List<HeadPair> _headPairs = [];

        internal bool HasFirstPersonView => _headPairs.Count > 0;

        // Called at the start of each camera's render: the VR eye draws the headless meshes, every
        // other camera (the spectator window, mirrors, the desktop view) draws the complete model.
        // Which camera is the eye is decided by CustomAvatarPatches, from the tracked eye anchor rather
        // than from where the camera happens to stand - a head shorter than its own avatar's crown
        // (a chibi scaled below eye height) would otherwise only hide while the player crouched.
        internal void SetHeadHidden(bool hidden)
        {
            foreach (HeadPair pair in _headPairs)
            {
                if (pair.Full != null && pair.Full.enabled == hidden) pair.Full.enabled = !hidden;
                if (pair.Headless != null && pair.Headless.enabled != hidden) pair.Headless.enabled = hidden;
            }
        }
    }
}
