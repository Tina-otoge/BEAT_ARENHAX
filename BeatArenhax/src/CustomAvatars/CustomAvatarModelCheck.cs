using System;
using System.IO;
using UnityEngine;

namespace BeatArenhax.CustomAvatars
{
    // Development aid: BEAT_ARENHAX_MODEL_CHECK=<path to a .vrm/.glb> loads that one model in a T-pose
    // in the world and photographs it from front, side and back into the temp folder. It makes model
    // and texture problems diagnosable without a headset session.
    internal static class CustomAvatarModelCheck
    {
        private static bool _started;
        private static bool _done;
        private static float _startedAt;
        private static CustomAvatarRig _rig;
        private static float _baseYaw;
        private static int _shot;

        internal static bool Enabled => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BEAT_ARENHAX_MODEL_CHECK"));

        internal static void Update()
        {
            if (_done) return;
            if (!Enabled) { _done = true; return; }
            if (_started)
            {
                if (Time.realtimeSinceStartup - _startedAt < 1.5f) return;
                Shoot();
                return;
            }
            // Wait for the lobby scene: the caution scene has different lighting/UV handling, so shots
            // taken there do not represent what the player actually sees.
            if (!InLobby()) return;
            Camera camera = Camera.main;
            if (camera == null) return;
            _started = true;
            _startedAt = Time.realtimeSinceStartup;
            try
            {
                string path = Environment.GetEnvironmentVariable("BEAT_ARENHAX_MODEL_CHECK");
                Plugin.L.LogInfo("MODEL_CHECK loading " + path);
                CustomAvatarModel model = CustomAvatarModel.Load(Path.GetDirectoryName(path), path);
                if (!model.IsValid) throw new InvalidOperationException(model.Error);
                Plugin.L.LogInfo($"MODEL_CHECK parsed '{model.DisplayName}' height {model.Height:0.###} " +
                    $"{model.Document.Meshes.Count} meshes/{model.Document.Materials.Count} materials/" +
                    $"{model.Document.Images.Count} images, {model.Bones.Count} bones");
                foreach (HumanoidBone bone in Enum.GetValues<HumanoidBone>())
                    if (!model.Bones.ContainsKey(bone) && bone < HumanoidBone.LeftThumb1)
                        Plugin.L.LogInfo("MODEL_CHECK missing bone " + bone);

                // Stand it a couple of metres ahead of the camera so it is visible from the game camera.
                Transform anchor = camera.transform;
                _rig = CustomAvatarRig.Build(model, null, "BeatArenhax_ModelCheck");
                Vector3 forward = anchor.forward;
                forward.y = 0f;
                if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
                forward.Normalize();
                _rig.Root.transform.position = anchor.position + (forward * 2.5f);
                Quaternion toCamera = Quaternion.LookRotation(-forward, Vector3.up);
                _baseYaw = toCamera.eulerAngles.y;
                _rig.Root.transform.rotation = toCamera * _rig.Facing;
                Plugin.L.LogInfo($"MODEL_CHECK placed at {_rig.Root.transform.position} " +
                    $"localScale {_rig.Root.transform.localScale.x:0.####} measured height {_rig.Height:0.###} " +
                    $"(target {1.58f:0.00})");
                // Layer once, before any shot: re-fetching children between renders tripped over the
                // rig's own objects changing state mid-capture.
                const int ModelLayer = 29;
                foreach (Transform child in _rig.Root.GetComponentsInChildren<Transform>(true))
                    child.gameObject.layer = ModelLayer;
            }
            catch (Exception e)
            {
                Plugin.L.LogError("MODEL_CHECK failed: " + e);
                _done = true;
            }
        }

        private static bool InLobby()
        {
            try
            {
                Bvr.SceneID scene = Bvr.SubSceneManager.GetCurrentSceneID();
                return scene is not (Bvr.SceneID.StartUp or Bvr.SceneID.Title or Bvr.SceneID.None);
            }
            catch { return false; }
        }

        // One camera for every angle; creating and destroying it per shot left a destroyed reference
        // behind (NullReferenceException on the second shot).
        private static Camera _capture;
        private static RenderTexture _target;
        private static Texture2D _shotTexture;

        private static void EnsureCapture()
        {
            const int Layer = 29;
            if (_capture != null) return;
            GameObject cameraObject = new("BeatArenhax_ModelCheckCamera") { layer = Layer };
            _capture = cameraObject.AddComponent<Camera>();
            _capture.clearFlags = CameraClearFlags.SolidColor;
            _capture.backgroundColor = new Color(0.15f, 0.15f, 0.18f, 1f);
            _capture.cullingMask = 1 << Layer;
            _capture.orthographic = true;
            _capture.orthographicSize = 1.1f;
            _capture.nearClipPlane = 0.01f;
            _capture.farClipPlane = 20f;
            _target = new RenderTexture(720, 900, 24, RenderTextureFormat.ARGB32);
            _capture.targetTexture = _target;
            // A standalone camera gets no lighting from the game's light rig, so the model would render
            // black; light it explicitly for these diagnostic shots.
            GameObject lightObject = new("BeatArenhax_ModelCheckLight") { layer = Layer };
            Light light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
            light.color = Color.white;
            light.cullingMask = 1 << Layer;
            lightObject.transform.rotation = Quaternion.Euler(20f, -160f, 0f);
            _light = lightObject;
        }

        private static GameObject _light;

        // One camera per angle, rendering only the model (its own layer) so the shots show just the model.
        private static void Shoot()
        {
            if (_shot >= 3)
            {
                Finish();
                return;
            }
            try
            {
                EnsureCapture();
                // One shot per call: rendering twice within the same frame invalidates the camera's
                // internals inside IL2CPP, so each angle is captured on its own frame.
                float angle = _shot switch { 0 => 180f, 1 => 90f, _ => 0f };
                Vector3 center = _rig.Root.transform.position + (Vector3.up * 0.9f);
                Quaternion orbit = Quaternion.Euler(0f, _baseYaw + angle, 0f);
                _capture.transform.position = center + (orbit * Vector3.forward * 3f);
                _capture.transform.rotation = Quaternion.LookRotation(center - _capture.transform.position, Vector3.up);
                _capture.Render();

                RenderTexture previous = RenderTexture.active;
                RenderTexture.active = _target;
                if (_shotTexture == null) _shotTexture = new Texture2D(720, 900, TextureFormat.RGBA32, false);
                _shotTexture.ReadPixels(new UnityEngine.Rect(0f, 0f, 720, 900), 0, 0);
                _shotTexture.Apply();
                RenderTexture.active = previous;

                string name = _shot switch { 0 => "front", 1 => "side", _ => "back" };
                string path = Path.Combine(Path.GetTempPath(), "beatarenhax-model-" + name + ".png");
                byte[] png = ImageConversion.EncodeToPNG(_shotTexture);
                if (png != null && png.Length > 0) File.WriteAllBytes(path, png);
                Plugin.L.LogInfo($"MODEL_CHECK wrote {path} ({png?.Length ?? 0} bytes) angle {angle}");
                _shot++;
                _startedAt = Time.realtimeSinceStartup;
                if (_shot >= 3) Finish();
            }
            catch (Exception e)
            {
                Plugin.L.LogError("MODEL_CHECK capture failed: " + e);
                Finish();
            }
        }

        private static void Finish()
        {
            _rig?.Destroy();
            _rig = null;
            if (_capture != null) UnityEngine.Object.Destroy(_capture.gameObject);
            if (_light != null) UnityEngine.Object.Destroy(_light);
            _light = null;
            if (_target != null) UnityEngine.Object.Destroy(_target);
            if (_shotTexture != null) UnityEngine.Object.Destroy(_shotTexture);
            _capture = null;
            _target = null;
            _shotTexture = null;
            _done = true;
            Plugin.L.LogInfo("MODEL_CHECK done; images in " + Path.GetTempPath());
        }
    }
}
