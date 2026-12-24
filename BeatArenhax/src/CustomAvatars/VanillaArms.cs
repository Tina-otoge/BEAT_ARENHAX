using System;
using System.Collections.Generic;
using UnityEngine;

namespace BeatArenhax.CustomAvatars
{
    // Shows where the controllers are when a custom avatar draws no hands of its own.
    //
    // A character rip can carry the hand bones and still bind no vertices to them: Polaris Chord's
    // "DAIKAISHO ORUKA c4" is a costume layer authored without hands, so the avatar ends at the wrist.
    // Fine to look at, but every menu in this game is touched with the hands and nothing shows where they
    // are, so the player aims blindly.
    //
    // The hand drawn here is a copy of the game's own hand mesh, hung under the controller anchors of the VR rig. The
    // vanilla character's bones are never moved: the colliders that touch the menus ride on them.
    //
    // The copy is baked once into a plain, unskinned mesh per hand, so it costs one draw call each and
    // needs no skeleton. The game's hands are already held in a closed grip by its own finger controllers,
    // which is what a controller should look like.
    //
    // It is shown to the VR eye only, like the plugin's other VR-only elements (the virtual drum screen):
    // the desktop spectator view does not draw it, so nobody watching the window sees hands floating in
    // front of the avatar.
    internal sealed class VanillaArms
    {
        private const string LeftAnchorPath = "OVRCameraRig/TrackingSpace/LeftHandAnchor";
        private const string RightAnchorPath = "OVRCameraRig/TrackingSpace/RightHandAnchor";

        private readonly List<Renderer> _parts = [];
        private readonly List<GameObject> _objects = [];
        private readonly List<Mesh> _meshes = [];
        private bool _built;
        private bool _visible = true;

        // Builds the overlay for a model whose skin does not reach its hands. 'sourceRoot' is the vanilla
        // character the rig mirrors, whose hand mesh is copied; 'player' is the tagged player root, under
        // which the tracking rig lives. Runs after the rig exists (see CustomAvatarPatches.ApplySlot).
        internal bool Build(Transform sourceRoot, Transform player)
        {
            if (sourceRoot == null || player == null) return false;
            Transform left = FindPath(player, LeftAnchorPath);
            Transform right = FindPath(player, RightAnchorPath);
            if (left == null || right == null)
            {
                Plugin.L.LogWarning("The VR hand anchors are unavailable; no controller hands are drawn.");
                return false;
            }

            SkinnedMeshRenderer source = FindHandRenderer(sourceRoot);
            if (source == null)
            {
                Plugin.L.LogWarning("No vanilla hand mesh was found; no controller hands are drawn.");
                return false;
            }

            // The game draws both hands in one mesh, so it is baked once and each anchor keeps the half
            // that belongs to it.
            Mesh baked = Bake(source);
            if (baked == null)
            {
                Plugin.L.LogWarning("Baking the vanilla hand mesh failed; no controller hands are drawn.");
                return false;
            }
            _meshes.Add(baked);

            // Where each hand is and which way it points, measured from the character's own skeleton so
            // no exporter convention has to be guessed (a VRM may face +Z while a plain glTF faces -Z).
            HandFrame leftFrame = HandFrame.Measure(source.transform, UnityUi.FindDeep(sourceRoot, "chr_LeftHand"));
            HandFrame rightFrame = HandFrame.Measure(source.transform, UnityUi.FindDeep(sourceRoot, "chr_RightHand"));
            if (!leftFrame.Valid || !rightFrame.Valid)
            {
                Plugin.L.LogWarning("The vanilla hand bones are unavailable; no controller hands are drawn.");
                return false;
            }

            if (!AddHand(baked, source, leftFrame, rightFrame, "Left", left, leftSide: true)) return false;
            if (!AddHand(baked, source, rightFrame, leftFrame, "Right", right, leftSide: false)) return false;

            _built = true;
            Plugin.L.LogInfo($"Controller hands drawn for the custom avatar's missing ones ({_parts.Count} mesh(es)).");
            return true;
        }

        // One hand's placement, in the baked mesh's own space: its wrist, the direction its fingers point
        // and the back of its hand - a full frame, so the copy can be aimed at the controller without
        // assuming any particular export orientation.
        private readonly struct HandFrame
        {
            internal readonly Vector3 Wrist, Fingers, Back;
            internal bool Valid => Fingers.sqrMagnitude > 0f && Back.sqrMagnitude > 0f;

            private HandFrame(Vector3 wrist, Vector3 fingers, Vector3 back)
            {
                Wrist = wrist;
                Fingers = fingers;
                Back = back;
            }

            internal static HandFrame Measure(Transform space, Transform hand)
            {
                if (space == null || hand == null) return default;
                Quaternion inverseSpace = Quaternion.Inverse(space.rotation);
                Quaternion local = inverseSpace * hand.rotation;
                Vector3 wrist = space.InverseTransformPoint(hand.position);
                // A hand's bone points down the arm, out through the fingers, which is what the copy's
                // fingers should follow; its own up axis is the back of the hand.
                Vector3 fingers = local * Vector3.forward;
                Vector3 back = local * Vector3.up;
                if (fingers.sqrMagnitude < 1e-8f || back.sqrMagnitude < 1e-8f) return default;
                fingers.Normalize();
                // Keep the two axes perpendicular, so the frame stays a rotation and does not shear.
                back -= Vector3.Dot(back, fingers) * fingers;
                if (back.sqrMagnitude < 1e-8f) return default;
                back.Normalize();
                return new HandFrame(wrist, fingers, back);
            }
        }

        private static Mesh Bake(SkinnedMeshRenderer source)
        {
            Mesh mesh = new();
            try
            {
                source.BakeMesh(mesh);
            }
            catch (Exception e)
            {
                Plugin.L.LogWarning("Baking the vanilla hand mesh failed: " + e.Message);
                return null;
            }
            return mesh != null && mesh.vertexCount > 0 ? mesh : null;
        }

        // Adds one hand: the half of the baked mesh nearest this hand's wrist, placed on its controller.
        private bool AddHand(Mesh all, SkinnedMeshRenderer source, HandFrame mine, HandFrame other, string side,
            Transform anchor, bool leftSide)
        {
            Vector3[] vertices = all.vertices;
            Vector3[] normals = all.normals;
            Vector2[] uv = all.uv;
            int[] triangles = all.triangles;
            bool hasNormals = normals != null && normals.Length == vertices.Length;
            bool hasUv = uv != null && uv.Length == vertices.Length;
            if (vertices.Length == 0 || triangles.Length == 0) return false;

            // Which half of the mesh this hand is: the vertices nearer its own wrist than the other hand's.
            // Measured per vertex rather than by a fixed axis, because the mesh is the character's own and
            // covers both hands.
            int[] remap = new int[vertices.Length];
            for (int i = 0; i < remap.Length; i++) remap[i] = -1;
            List<int> keptTriangles = [];
            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
                if ((uint)a >= (uint)vertices.Length || (uint)b >= (uint)vertices.Length
                    || (uint)c >= (uint)vertices.Length) continue;
                bool aMine = Nearer(vertices[a], mine.Wrist, other.Wrist);
                bool bMine = Nearer(vertices[b], mine.Wrist, other.Wrist);
                bool cMine = Nearer(vertices[c], mine.Wrist, other.Wrist);
                // A triangle straddling the middle between the two hands belongs to neither.
                if (!aMine || !bMine || !cMine) continue;
                foreach (int index in (int[])[a, b, c]) if (remap[index] < 0) remap[index] = -2;
                keptTriangles.Add(a);
                keptTriangles.Add(b);
                keptTriangles.Add(c);
            }
            if (keptTriangles.Count == 0) return false;

            // Compact the vertices that survived, so the copy carries only its own hand.
            int kept = 0;
            for (int i = 0; i < remap.Length; i++) if (remap[i] == -2) remap[i] = kept++;
            Vector3[] newVertices = new Vector3[kept];
            Vector3[] newNormals = hasNormals ? new Vector3[kept] : null;
            Vector2[] newUv = hasUv ? new Vector2[kept] : null;
            for (int i = 0; i < remap.Length; i++)
            {
                int target = remap[i];
                if (target < 0) continue;
                newVertices[target] = vertices[i];
                if (newNormals != null) newNormals[target] = normals[i];
                if (newUv != null) newUv[target] = uv[i];
            }
            int[] finalTriangles = new int[keptTriangles.Count];
            for (int i = 0; i < finalTriangles.Length; i++) finalTriangles[i] = remap[keptTriangles[i]];

            // Centre the copy on its own wrist, so placing it at the anchor lands the palm on the
            // controller instead of half a metre away from it.
            Vector3 wrist = mine.Wrist;
            for (int i = 0; i < newVertices.Length; i++) newVertices[i] -= wrist;

            Mesh mesh = new() { name = "BeatArenhax_ControllerHand_" + side };
            // 16-bit indices address only 65536 vertices.
            if (newVertices.Length > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = newVertices;
            if (newNormals != null) mesh.normals = newNormals;
            if (newUv != null) mesh.uv = newUv;
            mesh.triangles = finalTriangles;
            mesh.RecalculateBounds();
            _meshes.Add(mesh);

            GameObject hand = new("BeatArenhax_ControllerHand_" + side);
            hand.transform.SetParent(anchor, false);
            hand.transform.localPosition = Vector3.zero;
            // The copy's fingers point along its own frame; the controller's forward is what fingers should
            // follow and its up the back of the hand, so the copy is turned from one frame to the other.
            Quaternion from = Quaternion.LookRotation(mine.Fingers, mine.Back);
            Quaternion to = Quaternion.LookRotation(anchor.forward, anchor.up);
            hand.transform.localRotation = to * Quaternion.Inverse(from);
            // The game draws both hands from one mesh, and the two hands are mirror images of each other,
            // so the right copy is the left one mirrored. A mirror inverts the winding, so its triangles
            // are emitted reversed to keep its faces outwards.
            hand.transform.localScale = leftSide ? Vector3.one : new Vector3(1f, 1f, -1f);
            _ = hand.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = hand.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = FirstMaterial(source);
            // A floating hand without a body would throw a hand-shaped shadow onto the stage.
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.enabled = _visible;
            _parts.Add(renderer);
            _objects.Add(hand);
            return true;
        }

        // True when a vertex lies nearer this hand's wrist than the other hand's.
        private static bool Nearer(Vector3 vertex, Vector3 mine, Vector3 other) =>
            (vertex - mine).sqrMagnitude <= (vertex - other).sqrMagnitude;

        private static Material FirstMaterial(SkinnedMeshRenderer source)
        {
            try
            {
                Material[] materials = source.sharedMaterials;
                return materials != null && materials.Length > 0 ? materials[0] : null;
            }
            catch { return null; }
        }

        // The character's hand mesh. The forearm mesh (mesh_arm) is skipped: drawing it would put a
        // vanilla forearm over the model's own.
        private static SkinnedMeshRenderer FindHandRenderer(Transform sourceRoot)
        {
            foreach (Renderer renderer in sourceRoot.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer == null || renderer.TryCast<SkinnedMeshRenderer>() is not SkinnedMeshRenderer skin) continue;
                Mesh mesh = skin.sharedMesh;
                if (mesh == null) continue;
                if (!string.Equals(mesh.name, "mesh_hand", StringComparison.OrdinalIgnoreCase)) continue;
                return skin;
            }
            return null;
        }

        private static Transform FindPath(Transform root, string path)
        {
            Transform current = root;
            foreach (string part in path.Split('/'))
            {
                current = current != null ? current.Find(part) : null;
                if (current == null) return null;
            }
            return current;
        }

        // Called from the same LateUpdate as the pose driver. The copies are parented to the controller
        // anchors, so their placement needs no update; only visibility can change per camera.
        internal void Apply()
        {
            if (!_built) return;
            foreach (Renderer renderer in _parts)
                if (renderer != null && renderer.enabled != _visible) renderer.enabled = _visible;
        }

        // Whether the overlay is drawn right now. It is a VR aiming aid, so the desktop spectator view
        // does not draw it - the same rule the game's own hidden elements get (see VirtualScreenPatches).
        // A vanilla avatar is unaffected: there the hand is the body rather than an overlay.
        internal void SetVisible(bool visible)
        {
            if (_visible == visible) return;
            _visible = visible;
            if (!_built) return;
            foreach (Renderer renderer in _parts)
                if (renderer != null) renderer.enabled = visible;
        }

        // Destroys the copies. The vanilla character was never touched, so nothing has to be restored -
        // the interaction colliders never left the controller anchors.
        internal void Release()
        {
            _built = false;
            _parts.Clear();
            foreach (GameObject obj in _objects)
                if (obj != null) UnityEngine.Object.Destroy(obj);
            _objects.Clear();
            foreach (Mesh mesh in _meshes)
                if (mesh != null) UnityEngine.Object.Destroy(mesh);
            _meshes.Clear();
        }
    }
}
