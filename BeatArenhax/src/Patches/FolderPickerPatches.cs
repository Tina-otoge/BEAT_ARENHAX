using System;
using BeatArenhax.CustomSongs;
using HarmonyLib;
using UnityEngine;

namespace BeatArenhax
{
    // The folder/search panel next to the song wheel. The panel itself is in FolderPickerPanel.cs and its
    // search keyboard in FolderPickerKeyboard.cs.
    internal static partial class FolderPickerPatches
    {
        private const float CanvasScale = 0.0006f;
        private const float TouchDepth = 0.01f;
        private const float ReleaseMargin = 0.025f;
        private static readonly Vector3 HeadOffset = new(0.50f, -0.42f, 0.42f);
        private static readonly Vector3 KeyboardHeadOffset = new(0f, SongSearchKeyboardLayout.HeadOffsetY, SongSearchKeyboardLayout.HeadOffsetZ);
        private static FolderSelectionKind _selectedKind;
        private static string _selectedFolder;
        private static string _search = "";
        private static Panel _panel;

        internal static void Apply(Harmony h)
        {
            if (!Plugin.Settings.DisplayFolderPicker) return;
            Patches.Patch(h, typeof(FolderPickerPatches), typeof(MusicSelect), "ReadyMusicPlateList", null, nameof(Ready_Post));
            Patches.Patch(h, typeof(FolderPickerPatches), typeof(MusicSelect), nameof(MusicSelect.Open), null, nameof(Open_Post));
            Patches.Patch(h, typeof(FolderPickerPatches), typeof(RoundMenu), nameof(RoundMenu.Close), null, nameof(Close_Post));
            Patches.Patch(h, typeof(FolderPickerPatches), typeof(RoundMenu), nameof(RoundMenu.SelectClose), null, nameof(Close_Post));
            Patches.Patch(h, typeof(FolderPickerPatches), typeof(RoundMenu), "UpdateHorizontalControll", nameof(Control_Pre));
            Patches.Patch(h, typeof(FolderPickerPatches), typeof(RoundMenu), "UpdateVerticalControll", nameof(Control_Pre));
            Patches.Patch(h, typeof(FolderPickerPatches), typeof(ButtonCollider), "OnTriggerEnter", null, nameof(TouchEnter_Post));
            Patches.Patch(h, typeof(FolderPickerPatches), typeof(ButtonCollider), "OnTriggerExit", null, nameof(TouchExit_Post));
            Patches.Patch(h, typeof(FolderPickerPatches), typeof(ButtonCollider), "Update", nameof(ButtonUpdate_Pre));
        }

        private static void TouchEnter_Post(ButtonCollider __instance)
        {
            try
            {
                if (_panel != null && _panel.HasButton(__instance) && __instance.m_touchMyCollider)
                    _panel.BeginTouch(__instance);
            }
            catch (Exception e) { ErrorLog.Once("Folder panel touch start", e); }
        }

        // Runs for every ButtonCollider every frame; returning false skips the original while a panel drag is active.
        private static bool ButtonUpdate_Pre(ButtonCollider __instance)
        {
            try
            {
                return _panel == null || !_panel.HasButton(__instance) || _panel.UpdateButton();
            }
            catch (Exception e)
            {
                ErrorLog.Once("Folder panel button update", e);
                return true;
            }
        }

        private static void TouchExit_Post(ButtonCollider __instance, Collider other)
        {
            try
            {
                if (_panel != null && _panel.HasButton(__instance)) _panel.EndTouch(__instance, other);
            }
            catch (Exception e) { ErrorLog.Once("Folder panel touch end", e); }
        }

        private static void Ready_Post(MusicSelect __instance)
        {
            try
            {
                _panel?.Dispose();
                _panel = null;
                _panel = new Panel(__instance);
            }
            catch (Exception e) { Plugin.L.LogError("Creating folder panel failed: " + e); }
        }

        private static void Open_Post(MusicSelect __instance, bool __result)
        {
            if (!__result || _panel == null || _panel.Select.Pointer != __instance.Pointer) return;
            try { _panel.Open(); }
            catch (Exception e) { Plugin.L.LogError("Opening folder panel failed: " + e); }
        }

        private static void Close_Post(RoundMenu __instance, bool __result)
        {
            try
            {
                if (__result && _panel != null && _panel.Menu.Pointer == __instance.Pointer) _panel.Hide();
            }
            catch (Exception e) { ErrorLog.Once("Hiding the folder panel", e); }
        }

        // Runs every frame while the wheel is open; returning false keeps the thumbstick from scrolling the wheel
        // while the panel is touched.
        private static bool Control_Pre(RoundMenu __instance)
        {
            try
            {
                return _panel == null || _panel.Menu.Pointer != __instance.Pointer || !_panel.Touching;
            }
            catch (Exception e)
            {
                ErrorLog.Once("Folder panel wheel control", e);
                return true;
            }
        }

        internal static void Update()
        {
            if (_panel == null) return;
            if (_panel.Select == null)
            {
                _panel.Dispose();
                _panel = null;
                return;
            }
            try { _panel.Update(); }
            catch (Exception e)
            {
                Plugin.L.LogError("Folder panel update failed: " + e);
                try { _panel.Hide(); }
                catch (Exception hide) { ErrorLog.Once("Hiding the folder panel", hide); }
            }
        }
    }
}
