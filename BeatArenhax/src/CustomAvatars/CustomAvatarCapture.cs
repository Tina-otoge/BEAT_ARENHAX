using System;
using UnityEngine;

namespace BeatArenhax.CustomAvatars
{
    // Photographs a model the first time it is previewed or applied and caches the picture for the avatar
    // list. The rig is built on a private layer and drawn by a camera that sees only that layer, so the
    // shot never depends on the scene, its lighting rig or where the player stands. Every object created
    // here is destroyed before the function returns, so nothing leaks into the scene.
    //
    // The frame covers the top of the head down to the hips, so the legs stay out of the picture. The
    // model is built in its rest pose, where the arms point straight out and the portrait crop would cut
    // them off, so the arms are aimed down along the body first.
    internal static class CustomAvatarCapture
    {
        private const int Height = 640;
        private const int JpegQuality = 90;
        // The width follows the posed model so its arms stay in frame; these are the bounds of that.
        private const float MinAspect = 0.62f;
        private const float MaxAspect = 1.05f;
        // Extra room around the outermost bones for sleeve, hand and hair geometry.
        private const float HalfWidthMargin = 1.18f;
        // The temporary rig exists for one frame while the game's cameras may already be rendering.
        // Building it far below the stage keeps it outside every frustum, so it can never be seen.
        private static readonly Vector3 ParkingPosition = new(0f, -5000f, 0f);
        // Seconds between two shots of a bulk run, so generating a whole library's portraits trickles
        // instead of hitching the game on every frame. A preview or an apply is never delayed.
        private const float BatchInterval = 0.1f;
        private static int _layer = -1;

        private static readonly CustomAvatarThumbnailQueue Queue = new();

        // Portraits left in the bulk run and how many it has queued, for the Mod settings progress line.
        internal static int BatchRemaining => Queue.BulkRemaining;
        internal static int BatchTotal => Queue.BulkTotal;

        // Building a rig for a large VRM costs the whole main thread, which would be felt in VR while a
        // song plays. A bulk run therefore waits while a performance scene is loaded and resumes in the
        // lobby; a preview or an apply is never held back.
        // Asked every frame, so the scene's name is only read again when the active scene changes.
        internal static bool InPerformance()
        {
            try
            {
                UnityEngine.SceneManagement.Scene active = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                if (_sceneName == null || active.handle != _sceneHandle)
                {
                    _sceneHandle = active.handle;
                    _sceneName = active.name ?? "";
                    _sceneIsPerformance = _sceneName.EndsWith("GameScene", StringComparison.Ordinal)
                        || _sceneName == "ReplayTheaterScene";
                }
                return _sceneIsPerformance;
            }
            catch { return false; }
        }

        private static int _sceneHandle;
        private static string _sceneName;
        private static bool _sceneIsPerformance;

        internal static void Request(CustomAvatarModel model) =>
            Queue.Request(model, CustomAvatarLibrary.ThumbnailRoot);

        // Queues a portrait for every usable model that has none yet and returns how many were added.
        // Pictures that already exist are never regenerated, and a second press neither repeats work
        // nor restarts the run.
        internal static int GenerateMissing()
        {
            int queued = Queue.AddMissing(CustomAvatarLibrary.Models, CustomAvatarLibrary.ThumbnailRoot);
            if (queued > 0) Plugin.L.LogInfo($"Custom avatar thumbnails: queueing {queued} missing portraits.");
            return queued;
        }

        // Called every frame by the plugin. One model per frame, because building a rig for a large VRM
        // is expensive on the main thread and a burst of them would hitch the game.
        internal static void Update()
        {
            if (!Plugin.Settings.CustomAvatarsEnable) return;
            float now = Time.realtimeSinceStartup;
            if (Queue.TryTake(now, BatchInterval, CustomAvatarLibrary.ThumbnailRoot, InPerformance(),
                out CustomAvatarModel model, out _))
            {
                bool captureFailed = false;
                try { Capture(model); }
                catch (Exception e)
                {
                    captureFailed = true;
                    Plugin.L.LogError($"Custom avatar thumbnail for '{model.DisplayName}' failed: {e}");
                }
                finally { _ = Queue.Complete(captureFailed); }
            }

            if (!Queue.TryFinishBulk(out int total, out int captured, out int failed)) return;
            Plugin.L.LogInfo(failed == 0
                ? $"Custom avatar thumbnails: generated {captured} of {total} missing portraits."
                : $"Custom avatar thumbnails: generated {captured} of {total} missing portraits, "
                    + $"{failed} failed (see the errors above).");
        }

        private static void Capture(CustomAvatarModel model)
        {
            GameObject holder = new("BeatArenhax_AvatarThumbnail");
            holder.transform.SetPositionAndRotation(ParkingPosition, Quaternion.identity);
            CustomAvatarRig rig = null;
            GameObject cameraObject = null;
            GameObject keyObject = null;
            GameObject fillObject = null;
            RenderTexture target = null;
            Texture2D shot = null;
            Camera camera = null;
            try
            {
                rig = CustomAvatarRig.Build(model, holder.transform, "BeatArenhax_ThumbnailModel");
                int layer = Layer();
                foreach (Transform child in rig.Root.GetComponentsInChildren<Transform>(true))
                    child.gameObject.layer = layer;

                // The crown is measured before the arms move: renderer bounds can still describe the rest
                // pose for a frame after the bones are turned, while the top of the head is unaffected by
                // posing the arms anyway.
                Bounds bounds = CustomAvatarRig.RendererBounds(rig.Root.transform, out bool anyBounds);
                // Turned to face the camera. This is a rotation about Y only, so it cannot change heights.
                rig.Root.transform.rotation = Quaternion.LookRotation(Vector3.back) * rig.Facing;
                RelaxArms(rig);

                Transform hips = Bone(rig, HumanoidBone.Hips);
                Transform head = Bone(rig, HumanoidBone.Head);
                if (hips == null || head == null) throw new InvalidOperationException("the model has no hips or head bone");

                float characterHeight = Mathf.Max(0.5f, rig.Height);
                float crown = anyBounds ? bounds.max.y : head.position.y + (0.12f * characterHeight);
                // A little headroom above the crown, and a crop just under the hips so the legs and feet
                // stay out of the picture.
                float top = crown + (0.02f * characterHeight);
                float bottom = hips.position.y - (0.03f * characterHeight);
                float span = Mathf.Max(0.05f, top - bottom);
                Vector3 body = new(hips.position.x, (top + bottom) * 0.5f, hips.position.z);

                // The picture is as tall as the head-to-hips crop and only as wide as it has to be to keep
                // the posed arms inside it. The width comes from the bones rather than from renderer
                // bounds, because a skinned mesh's bounds lag a frame behind the pose; the margin covers
                // the thickness of sleeves, hands and hair around those bones.
                float halfWidth = Mathf.Max(BoneHalfWidth(rig, body.x), span * 0.32f) * HalfWidthMargin;
                float aspect = Mathf.Clamp(halfWidth * 2f / span, MinAspect, MaxAspect);
                int width = Mathf.Clamp(Mathf.RoundToInt(Height * aspect), Height / 2, Height * 2);

                cameraObject = new("BeatArenhax_ThumbnailCamera");
                camera = cameraObject.AddComponent<Camera>();
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.08f, 0.16f, 0.20f, 1f);
                camera.cullingMask = 1 << layer;
                camera.orthographic = true;
                camera.orthographicSize = span * 0.5f;
                camera.nearClipPlane = 0.01f;
                camera.farClipPlane = 20f;
                // The model is turned to face +Z, so the camera stands in front of it looking along +Z.
                camera.transform.SetPositionAndRotation(body - (Vector3.forward * 3f), Quaternion.identity);

                // A standalone camera gets none of the game's lighting, so light the model explicitly.
                keyObject = DirectionalLight(layer, camera.transform.rotation * Quaternion.Euler(12f, 20f, 0f), 1.15f);
                fillObject = DirectionalLight(layer, camera.transform.rotation * Quaternion.Euler(18f, -140f, 0f), 0.4f);

                target = new RenderTexture(width, Height, 24, RenderTextureFormat.ARGB32);
                camera.targetTexture = target;
                camera.Render();

                RenderTexture previous = RenderTexture.active;
                RenderTexture.active = target;
                try
                {
                    shot = new Texture2D(width, Height, TextureFormat.RGBA32, false);
                    shot.ReadPixels(new UnityEngine.Rect(0f, 0f, width, Height), 0, 0);
                    shot.Apply();
                }
                finally { RenderTexture.active = previous; }

                byte[] jpeg = ImageConversion.EncodeToJPG(shot, JpegQuality);
                if (jpeg == null || jpeg.Length == 0) throw new InvalidOperationException("the picture could not be encoded");
                if (!CustomAvatarThumbnailCache.Write(CustomAvatarLibrary.ThumbnailRoot, model.Id, jpeg, out string error))
                    throw new InvalidOperationException(error);
                Plugin.L.LogInfo($"Custom avatar thumbnail saved for '{model.DisplayName}' ({width}x{Height}, {jpeg.Length} bytes).");
            }
            finally
            {
                if (shot != null) UnityEngine.Object.Destroy(shot);
                if (target != null)
                {
                    if (camera != null && camera.targetTexture == target) camera.targetTexture = null;
                    target.Release();
                    UnityEngine.Object.Destroy(target);
                }
                if (keyObject != null) UnityEngine.Object.Destroy(keyObject);
                if (fillObject != null) UnityEngine.Object.Destroy(fillObject);
                if (cameraObject != null) UnityEngine.Object.Destroy(cameraObject);
                rig?.Destroy();
                UnityEngine.Object.Destroy(holder);
            }
        }

        private static GameObject DirectionalLight(int layer, Quaternion rotation, float intensity)
        {
            GameObject lightObject = new("BeatArenhax_ThumbnailLight") { layer = layer };
            Light light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = intensity;
            light.color = Color.white;
            light.cullingMask = 1 << layer;
            lightObject.transform.rotation = rotation;
            return lightObject;
        }

        // A layer no other object and no named layer uses, so the capture camera sees only the model.
        // Reused for every capture and never reclaimed, because objects may still be on it for a frame.
        // Layers 22-31 are left alone: that is the range the virtual drum screen claims from.
        private static int Layer()
        {
            if (_layer >= 0) return _layer;
            bool[] occupied = new bool[32];
            foreach (GameObject obj in Resources.FindObjectsOfTypeAll<GameObject>())
                if (obj != null) occupied[obj.layer] = true;
            for (int layer = 21; layer >= 8; layer--)
                if (!occupied[layer] && string.IsNullOrEmpty(LayerMask.LayerToName(layer)))
                {
                    _layer = layer;
                    return layer;
                }
            // Every user layer is taken: fall back to the one the model check tool uses, which is only
            // active while that development tool runs.
            _layer = 29;
            return _layer;
        }

        private static Transform Bone(CustomAvatarRig rig, HumanoidBone bone)
        {
            int index = (int)bone;
            return rig.Bones != null && index < rig.Bones.Length ? rig.Bones[index] : null;
        }

        // How far the arms reach to either side of the body's centre line, in world units. Read from the
        // bone positions, which the pose has already updated.
        private static float BoneHalfWidth(CustomAvatarRig rig, float centreX)
        {
            if (rig.Bones == null) return 0f;
            float half = 0f;
            foreach (HumanoidBone bone in ArmBones)
            {
                int index = (int)bone;
                if (index >= rig.Bones.Length) continue;
                Transform transform = rig.Bones[index];
                if (transform == null) continue;
                half = Mathf.Max(half, Mathf.Abs(transform.position.x - centreX));
            }
            return half;
        }

        private static readonly HumanoidBone[] ArmBones =
        [
            HumanoidBone.LeftUpperArm, HumanoidBone.LeftLowerArm, HumanoidBone.LeftHand,
            HumanoidBone.RightUpperArm, HumanoidBone.RightLowerArm, HumanoidBone.RightHand,
        ];

        private static void RelaxArms(CustomAvatarRig rig)
        {
            Transform hips = Bone(rig, HumanoidBone.Hips);
            RelaxArm(rig, hips, HumanoidBone.LeftUpperArm, HumanoidBone.LeftLowerArm, HumanoidBone.LeftHand);
            RelaxArm(rig, hips, HumanoidBone.RightUpperArm, HumanoidBone.RightLowerArm, HumanoidBone.RightHand);
        }

        // A rest-pose model holds its arms straight out, which a portrait crop cuts off. Arms hanging
        // straight down are just as bad: they fall inside the torso silhouette and behind the hair that
        // hangs in front of the shoulders, so they vanish from the picture. The upper arm is therefore
        // angled down and out past the body, and the forearm brought forward and slightly in, which keeps
        // both clear of the torso and in front of it.
        private static void RelaxArm(CustomAvatarRig rig, Transform hips, HumanoidBone upper, HumanoidBone lower,
            HumanoidBone hand)
        {
            Transform upperArm = Bone(rig, upper);
            Transform lowerArm = Bone(rig, lower);
            Transform handBone = Bone(rig, hand);
            if (upperArm == null || lowerArm == null) return;

            // Which side this arm is on is measured from the rest pose rather than assumed, so a mirrored
            // or oddly oriented rig still gets the same pose.
            Vector3 outward = Vector3.zero;
            Vector3 reference = handBone != null ? handBone.position : lowerArm.position;
            if (hips != null) outward = reference - hips.position;
            outward.y = 0f;
            outward = outward.sqrMagnitude > 0.000001f ? outward.normalized : rig.Root.transform.right;
            // The camera looks along +Z, so -Z is towards it: the arms need to sit in front of the body.
            Vector3 towardsCamera = Vector3.back;

            Vector3 upperTarget = (Vector3.down + (outward * 0.40f) + (towardsCamera * 0.18f)).normalized;
            Aim(upperArm, lowerArm.position - upperArm.position, upperTarget);
            if (handBone == null) return;
            Vector3 lowerTarget = (Vector3.down + (outward * 0.16f) + (towardsCamera * 0.45f)).normalized;
            Aim(lowerArm, handBone.position - lowerArm.position, lowerTarget);
        }

        private static void Aim(Transform bone, Vector3 from, Vector3 to)
        {
            if (bone == null || from.sqrMagnitude < 0.000001f || to.sqrMagnitude < 0.000001f) return;
            Vector3 current = from.normalized;
            // A near-reversal has no stable rotation axis; leave that bone alone rather than twist it.
            if (Vector3.Dot(current, to) < -0.999f) return;
            bone.rotation = Quaternion.FromToRotation(current, to) * bone.rotation;
        }
    }
}
