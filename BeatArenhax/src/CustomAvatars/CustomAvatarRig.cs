using System;
using System.Collections.Generic;
using UnityEngine;

namespace BeatArenhax.CustomAvatars
{
    // Turns a parsed glTF/VRM document into a Unity hierarchy. Unity API calls are main-thread only, so
    // this class is only used from the Unity thread; the parsing that feeds it runs on a worker.
    //
    // This IL2CPP build only exports AvatarBuilder.BuildGenericAvatar - there is no humanoid
    // BuildHumanAvatar/HumanDescription - so a custom model cannot own a mecanim humanoid Avatar.
    // Instead the rig is left generic and CustomAvatarPoseDriver copies the pose from the game's own
    // animated band character every frame (see that class for why this still looks correct).
    //
    // Split over several files: building the meshes, skins and materials (CustomAvatarRig.Meshes.cs),
    // the first-person head (.FirstPerson.cs) and measuring whether the model draws its hands (.Hands.cs).
    internal sealed partial class CustomAvatarRig
    {
        internal GameObject Root;
        internal string ModelId;
        internal Transform[] Bones;
        internal Quaternion[] BoneRotations;
        // The head of every parallel skeleton the model was split into (the mapped one first). See
        // FindHeadSkeletons: the pose driver turns all of them, so the face and hair follow the head
        // instead of staying behind.
        internal Transform[] HeadSkeletons;
        internal readonly List<UnityEngine.Object> Owned = [];

        private const float TargetHeight = 1.74f; // the game's characters read a little under this

        internal static CustomAvatarRig Build(CustomAvatarModel model, Transform parent, string name)
        {
            if (model == null || !model.IsValid) throw new ArgumentException("Invalid custom avatar model.", nameof(model));
            GltfDocument document = model.Document;
            CustomAvatarRig rig = new() { ModelId = model.Id };

            GameObject root = new(name);
            rig.Root = root;
            root.transform.SetParent(parent, false);
            // Survive scene loads: the model check spans a scene change, and a scene-loaded rig keeps its
            // skeleton intact instead of leaving a destroyed reference behind.
            if (parent == null) UnityEngine.Object.DontDestroyOnLoad(root);

            // Callers only receive a finished rig, so a failure part-way through would leave the root and
            // whatever was built so far in the scene. The slot is retried, so that leak repeated until the
            // game ran out of memory; clean up here instead.
            try
            {
                rig.BuildInto(model, document);
                return rig;
            }
            catch
            {
                rig.Destroy();
                throw;
            }
        }

        private void BuildInto(CustomAvatarModel model, GltfDocument document)
        {
            // One GameObject per glTF node, so the skeleton keeps its authored transforms.
            Transform[] nodeTransforms = new Transform[document.Nodes.Count];

            for (int i = 0; i < document.Nodes.Count; i++)
            {
                GltfDocument.Node node = document.Nodes[i];
                Transform transform = new GameObject(string.IsNullOrEmpty(node.Name) ? "node_" + i : node.Name).transform;
                nodeTransforms[i] = transform;
                transform.SetParent(Root.transform, false);
                ApplyLocal(node, transform);
            }
            for (int i = 0; i < document.Nodes.Count; i++)
                foreach (int child in document.Nodes[i].Children)
                    if (child >= 0 && child < nodeTransforms.Length && nodeTransforms[child] != null)
                        nodeTransforms[child].SetParent(nodeTransforms[i], false);

            BuildMeshes(document, nodeTransforms, model.Path);

            // Skeleton data the pose driver needs.
            Bones = new Transform[Enum.GetValues(typeof(HumanoidBone)).Length];
            BoneRotations = new Quaternion[Bones.Length];
            foreach ((HumanoidBone bone, int node) in model.Bones)
            {
                if (node < 0 || node >= nodeTransforms.Length) continue;
                if ((int)bone < 0 || (int)bone >= Bones.Length) continue;
                Bones[(int)bone] = nodeTransforms[node];
                BoneRotations[(int)bone] = nodeTransforms[node].localRotation;
            }

            ComputeFacing();
            FitHeight(model.Height);
            MeasureHands();
            // Measured here, in the rest pose: the driver needs every parallel skeleton's head so the
            // face and hair keep turning with the driven one (see CustomAvatarPoseDriver.AimParallelHeads).
            Transform head = Bones[(int)HumanoidBone.Head];
            if (head != null) HeadSkeletons = [.. FindHeadSkeletons(head)];
        }

        // Scales the model to the game's character height. Bone positions are not trustworthy on their
        // own (rigs may store a tiny scale on a parent or place feet oddly), so the built renderers'
        // actual bounds are measured and the root is corrected to match the game's height.
        private void FitHeight(float height)
        {
            float scale = height > 0.01f ? TargetHeight / height : 1f;
            if (scale <= 0f || float.IsNaN(scale) || float.IsInfinity(scale) || scale > 1000f) scale = 1f;
            Root.transform.localScale = Vector3.one * scale;

            float measured = RendererHeight();
            if (measured > 0.01f)
            {
                float correction = TargetHeight / measured;
                if (correction > 0.0001f && !float.IsNaN(correction) && !float.IsInfinity(correction))
                {
                    // Clamp to a plausible range; a wild factor means bounds were unusable.
                    scale *= Mathf.Clamp(correction, 0.02f, 50f);
                    Root.transform.localScale = Vector3.one * scale;
                }
            }
            Height = TargetHeight;
        }

        internal float Height;

        // Vertical size of everything the model draws, in world units.
        private float RendererHeight()
        {
            Bounds bounds = RendererBounds(Root.transform, out bool any);
            return any ? bounds.size.y : 0f;
        }

        // The combined world bounds of every renderer under root, inactive ones included. Shared with the
        // portrait capture, which frames the model from the same measurement.
        internal static Bounds RendererBounds(Transform root, out bool any)
        {
            Bounds bounds = default;
            any = false;
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer == null) continue;
                if (!any) { bounds = renderer.bounds; any = true; }
                else bounds.Encapsulate(renderer.bounds);
            }
            return bounds;
        }

        // Stands the model where one of the game's characters stands, facing the same way. Local space is used when both
        // have the same parent: the player's body hangs under the VR rig, whose own rotation the body does not follow.
        internal void Follow(Transform character)
        {
            if (Root == null || character == null) return;
            Transform root = Root.transform;
            if (root.parent != character.parent) root.SetPositionAndRotation(character.position, character.rotation * Facing);
            else
            {
                root.localPosition = character.localPosition;
                root.localRotation = character.localRotation * Facing;
            }
        }

        internal void SetPositionAndRotation(Vector3 position, Quaternion rotation)
        {
            if (Root == null) return;
            Root.transform.SetPositionAndRotation(position, rotation);
        }

        // The rotation about Y that turns the model's own forward onto +Z, measured from the skeleton:
        // forward is perpendicular to the line between the shoulders and to the spine. VRM 0.x faces +Z
        // after the handedness flip while a plain glTF/GLB faces -Z, so this cannot be a constant.
        internal Quaternion Facing = Quaternion.identity;

        private void ComputeFacing()
        {
            Transform left = Bones[(int)HumanoidBone.LeftUpperArm];
            Transform right = Bones[(int)HumanoidBone.RightUpperArm];
            Transform head = Bones[(int)HumanoidBone.Head];
            Transform hips = Bones[(int)HumanoidBone.Hips];
            if (left == null || right == null || head == null || hips == null) return;
            Transform root = Root.transform;
            Vector3 across = root.InverseTransformPoint(right.position) - root.InverseTransformPoint(left.position);
            Vector3 up = root.InverseTransformPoint(head.position) - root.InverseTransformPoint(hips.position);
            Vector3 forward = Vector3.Cross(across, up);
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.000001f) return;
            float yaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
            Facing = Quaternion.Euler(0f, -yaw, 0f);
        }

        // Every transform that stands in for the mapped head in another of the model's parallel
        // skeletons, driven head first. Unity rips split a character into a body, a face and a hair rig,
        // each with its own bones and each with a bone called "Head", and only the one the humanoid map
        // resolved is reached by the game's animator. The face, eye, mouth and hair meshes are bound to
        // the others, so both the first-person head hiding and the pose driver need all of them. See
        // AvatarHeadSkeleton.IsParallelHead for the name, position and skeleton-role rule.
        private List<Transform> FindHeadSkeletons(Transform head)
        {
            List<Transform> heads = [head];
            // A rip's copies are real skin joints - the meshes they belong to are skinned to them - so
            // being a joint is what separates them from a prop that merely carries the same name.
            HashSet<IntPtr> joints = [];
            foreach (SkinnedPart part in _skinnedParts)
            {
                Transform[] bones = part.Renderer != null ? part.Renderer.bones : null;
                if (bones == null) continue;
                foreach (Transform bone in bones)
                    if (bone != null) _ = joints.Add(bone.Pointer);
            }

            string name = head.name;
            Vector3 position = head.position;
            AvatarHeadTurn.Axis reference = new(position.x, position.y, position.z);
            foreach (Transform candidate in Root.GetComponentsInChildren<Transform>(true))
            {
                if (candidate == null || candidate == head) continue;
                if (IsUnder(candidate, head) || IsUnder(head, candidate)) continue;
                if (!AvatarHeadSkeleton.IsParallelHead(candidate.name,
                        new AvatarHeadTurn.Axis(candidate.position.x, candidate.position.y, candidate.position.z),
                        joints.Contains(candidate.Pointer), name, reference))
                    continue;
                heads.Add(candidate);
            }
            return heads;
        }

        private static bool UnderAny(Transform transform, List<Transform> ancestors)
        {
            foreach (Transform ancestor in ancestors)
                if (IsUnder(transform, ancestor)) return true;
            return false;
        }

        private static bool IsUnder(Transform transform, Transform ancestor)
        {
            for (Transform current = transform; current != null; current = current.parent)
                if (current == ancestor) return true;
            return false;
        }

        internal void Destroy()
        {
            foreach (UnityEngine.Object owned in Owned)
                if (owned != null) UnityEngine.Object.Destroy(owned);
            Owned.Clear();
            if (Root != null) UnityEngine.Object.Destroy(Root);
            Root = null;
        }
    }
}
