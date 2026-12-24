using System;
using HarmonyLib;
using UnityEngine;

namespace BeatArenhax
{
    // The grabbable song panel (the denmoku where you pick a song and its difficulty) is placed by
    // MusicInfoPlate.RefreshWindowPosition from a saved avatar-relative layout whose vanilla default sits
    // 0.36 m to your left, 0.18 m ahead and yawed -52 degrees, which is why it opens off to the side.
    // This puts the panel straight ahead, turned to face you and further out than vanilla.
    internal static class SongPanelPatches
    {
        // Added to the vanilla distance between the player and the panel, in meters.
        private const float ExtraDistance = 0.34f;

        // Releasing the panel after a drag re-applies the placement the player chose; keep that one.
        [ThreadStatic] private static bool _applyingDrag;

        internal static void Apply(Harmony h)
        {
            if (!Plugin.Settings.ShowSongPanelInFrontByDefault) return;
            Patches.Patch(h, typeof(SongPanelPatches), typeof(MusicInfoPlate), "RefreshWindowPosition",
                null, nameof(RefreshWindowPosition_Post));
            Patches.Patch(h, typeof(SongPanelPatches), typeof(MusicInfoPlate), "SetPlateInfo",
                nameof(SetPlateInfo_Pre), null, nameof(SetPlateInfo_Finalizer));
        }

        private static void SetPlateInfo_Pre() => _applyingDrag = true;
        private static void SetPlateInfo_Finalizer() => _applyingDrag = false;

        private static void RefreshWindowPosition_Post(MusicInfoPlate __instance)
        {
            if (_applyingDrag) return;
            try
            {
                Transform panel = __instance.m_MenuParentObject != null ? __instance.m_MenuParentObject.transform : null;
                Transform head = __instance.m_headTransform;
                Transform parent = panel != null ? panel.parent : null;
                if (head == null || parent == null) return;

                Vector3 headPosition = head.position;
                Vector3 panelPosition = panel.position;
                Vector3 offset = panelPosition - headPosition;
                offset.y = 0f;
                float distance = offset.magnitude + ExtraDistance;
                Vector3 forward = head.forward;
                forward.y = 0f;
                if (forward.sqrMagnitude < 0.0001f) return;
                forward.Normalize();

                // Vanilla already chose the height; keep it and only straighten out the sideways offset.
                Vector3 target = new(headPosition.x + (forward.x * distance), panelPosition.y,
                    headPosition.z + (forward.z * distance));
                if ((target - panelPosition).sqrMagnitude < 0.000001f) return;
                panel.localPosition = parent.InverseTransformPoint(target);
                // Turn it to face the player squarely, the same way the folder picker does: aim the
                // panel's +Z away from the player, which is the side vanilla leaves readable. The look
                // direction stays horizontal because the panel sits below head height; using the 3D
                // direction would tilt it upwards towards the player.
                panel.localRotation = Quaternion.Inverse(parent.rotation)
                    * Quaternion.LookRotation(forward, Vector3.up);
                Plugin.L.LogInfo($"Song panel: placed {distance:0.00} m in front of the player");
            }
            catch (Exception e)
            {
                Plugin.L.LogWarning("Placing the song panel in front of the player failed: " + e.Message);
            }
        }
    }
}
