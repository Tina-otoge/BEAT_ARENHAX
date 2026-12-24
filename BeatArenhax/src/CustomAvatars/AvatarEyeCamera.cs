using System;
using System.Collections.Generic;

namespace BeatArenhax.CustomAvatars
{
    // Decides which camera is the player's own eye, so the first-person head is hidden for exactly that
    // camera and no other.
    //
    // The answer comes from the eye anchor the game tracks, not from the model's head: every model is scaled to the
    // game's height, so the whole head of a chibi can be below a standing player's eyes.
    //
    // Unity-free, like AvatarHeadTurn and AvatarHeadVolume, so the standalone self-tests can cover it.
    // Transforms are identified by their native pointers, which is what the caller has anyway.
    internal static class AvatarEyeCamera
    {
        // isSpectator: the plugin's own spectator camera, which is never the eye.
        // cameraObject: the Camera component being rendered, as a native pointer.
        // cameraTransform: that camera's Transform, as a native pointer (a different object).
        // anchorChain: the tracked eye anchor's Transform followed by its parents' Transforms, nearest
        //   first. Covers a rig that puts the camera on a child of the anchor.
        // anchorCamera: the Camera component on the anchor itself, when the rig puts it there. Pass
        //   IntPtr.Zero when there is none.
        //
        // A camera merely close to the anchor in world space - a mirror, the desktop view, the spectator
        // window - is not the eye and keeps the complete model.
        internal static bool IsEyeCamera(bool isSpectator, IntPtr cameraObject, IntPtr cameraTransform,
            IReadOnlyList<IntPtr> anchorChain, IntPtr anchorCamera)
        {
            if (isSpectator || cameraObject == IntPtr.Zero) return false;
            // The camera component on the anchor (measured in game: the VR eye is exactly this).
            if (anchorCamera != IntPtr.Zero && anchorCamera == cameraObject) return true;
            // Or a camera parented to the anchor rather than sitting on it.
            if (anchorChain != null && cameraTransform != IntPtr.Zero)
                for (int i = 0; i < anchorChain.Count; i++)
                    if (anchorChain[i] != IntPtr.Zero && anchorChain[i] == cameraTransform) return true;
            return false;
        }
    }
}
