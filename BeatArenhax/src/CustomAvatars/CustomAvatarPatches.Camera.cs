using System;
using System.Collections.Generic;
using UnityEngine;

namespace BeatArenhax.CustomAvatars
{
    // Per-camera decisions for the player's own custom avatar: the first-person head and the controller
    // hands are drawn for the VR eye only.
    internal static partial class CustomAvatarPatches
    {
        private static readonly Action<UnityEngine.Rendering.ScriptableRenderContext, Camera> BeginCameraHook = OnBeginCamera;
        private static readonly Action<UnityEngine.Rendering.ScriptableRenderContext, Camera> EndCameraHook = OnEndCamera;

        // Reused between camera renders; the anchor's chain is rebuilt each time.
        private static readonly List<IntPtr> _eyeChain = [];

        private static void OnBeginCamera(UnityEngine.Rendering.ScriptableRenderContext context, Camera camera)
        {
            try { BeginCamera(camera); }
            catch (Exception e) { ErrorLog.Throttled("Custom avatar camera hook", e); }
        }

        private static void OnEndCamera(UnityEngine.Rendering.ScriptableRenderContext context, Camera camera)
        {
            try { EndCamera(camera); }
            catch (Exception e) { ErrorLog.Throttled("Custom avatar camera hook", e); }
        }

        // Head hiding and the borrowed vanilla arm both have to be decided per camera, at render time: the
        // same frame is drawn by the VR eye and by the desktop spectator camera. This mirrors the NPC
        // first-person trick in SpectatorPatches.
        internal static void BeginCamera(Camera camera)
        {
            if (camera == null) return;
            if (!Spawned.TryGetValue(CustomAvatarSlot.Player, out SpawnedAvatar spawned) || spawned?.Rig == null) return;
            bool eye = IsPlayerEyeCamera(camera, spawned);
            // The controller hands are a VR aiming aid, so the desktop spectator view does not draw them -
            // the same rule the game's own hidden elements get (see VirtualScreenPatches). A vanilla
            // avatar keeps its arms in both views, because there they are the body rather than an overlay.
            spawned.Arms?.SetVisible(eye);
            CustomAvatarRig rig = spawned.Rig;
            if (!rig.HasFirstPersonView) return;
            rig.SetHeadHidden(eye);
        }

        // True when this is the camera the player is looking out of.
        // Read from the tracked eye rather than from the camera's position: a model scaled to the game's height can have
        // its whole head below a standing player's eyes. See AvatarEyeCamera.
        private static bool IsPlayerEyeCamera(Camera camera, SpawnedAvatar spawned)
        {
            bool spectator = SpectatorPatches.IsSpectatorCamera(camera);
            if (spectator && SpectatorPatches.ShowsHeadsetView) return true;
            Transform eye = spawned?.Eye;
            if (eye == null) return false;
            _eyeChain.Clear();
            for (Transform current = eye; current != null; current = current.parent)
                _eyeChain.Add(current.Pointer);
            // Looked up once per spawned avatar instead of on every camera render.
            if (!spawned.EyeCameraResolved)
            {
                spawned.EyeCamera = eye.GetComponent<Camera>();
                spawned.EyeCameraResolved = true;
            }
            Camera anchorCamera = spawned.EyeCamera;
            return AvatarEyeCamera.IsEyeCamera(spectator, camera.Pointer,
                camera.transform.Pointer, _eyeChain,
                anchorCamera != null ? anchorCamera.Pointer : IntPtr.Zero);
        }

        internal static void EndCamera(Camera camera)
        {
            if (camera == null || !Spawned.TryGetValue(CustomAvatarSlot.Player, out SpawnedAvatar spawned)) return;
            // Leave the complete model enabled between cameras so nothing else sees a headless one.
            spawned?.Rig?.SetHeadHidden(false);
        }
    }
}
