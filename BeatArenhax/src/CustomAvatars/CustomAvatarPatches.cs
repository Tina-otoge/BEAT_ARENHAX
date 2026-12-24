using System;
using HarmonyLib;
using UnityEngine;

namespace BeatArenhax.CustomAvatars
{
    // Adds a "Custom" button to the lobby's Switch avatar window, shows our own picker for it, and keeps one spawned custom rig per band slot in sync with the game's animated characters.
    //
    // Split over several files: the menu, button and song panel hooks (CustomAvatarPatches.Menu.cs), the
    // per-camera head hiding (CustomAvatarPatches.Camera.cs) and the band rigs themselves
    // (BandAvatarSync.cs).
    internal static partial class CustomAvatarPatches
    {
        internal static bool Enabled => Plugin.Settings.CustomAvatarsEnable;

        internal static void Apply(Harmony h)
        {
            // CustomAvatars.Enable is read once, at startup: with it off, none of the hooks that replace
            // the vanilla body, replace the band members, add the song panel slots or add the "Custom"
            // button to the Switch avatar window are installed at all.
            if (!Enabled) return;
            Patches.Patch(h, typeof(CustomAvatarPatches), typeof(ButtonCollider), "OnTriggerEnter", null, nameof(TouchEnter_Post));
            Patches.Patch(h, typeof(CustomAvatarPatches), typeof(ButtonCollider), "OnTriggerExit", null, nameof(TouchExit_Post));
            Patches.Patch(h, typeof(CustomAvatarPatches), typeof(ButtonCollider), "Update",
                nameof(ButtonUpdate_Pre), null, nameof(ButtonUpdate_Finalizer));
            // The tiles mute their own haptics; see ButtonUpdate_Pre.
            Patches.PatchHandVibration(h, typeof(CustomAvatarPatches), nameof(StartVibration_Pre));
            // Band-member plates at the bottom of the song panel.
            Patches.Patch(h, typeof(CustomAvatarPatches), typeof(MusicInfoPlate), "SetPlateInfo",
                null, nameof(SetPlateInfo_Post));
            Patches.Patch(h, typeof(CustomAvatarPatches), typeof(MusicInfoPlate), "IsReady", null, nameof(IsReady_Post));
            // The game rewrites every plate's picture from its own avatar data whenever the panel refreshes;
            // your own plate shows the custom avatar's portrait instead, so the swap is re-applied right
            // after that write rather than up to half a second later on the slots' own tick.
            Patches.Patch(h, typeof(CustomAvatarPatches), typeof(MusicInfoPlate), "RefreshPlayerThumbnail",
                null, nameof(RefreshPlayerThumbnail_Post));
            Patches.Patch(h, typeof(CustomAvatarPatches), typeof(AvatarSelectWindow), "RefreshMenu",
                null, nameof(RefreshMenu_Post));
            // SetButtonActive disables the window's own Back / Delete / Create buttons while the window
            // animates or an alert is up; the cloned Custom button is not in that list, so it follows here.
            Patches.Patch(h, typeof(CustomAvatarPatches), typeof(AvatarSelectWindow), "SetButtonActive",
                null, nameof(SetButtonActive_Post));
            // Picking one of the game's own avatars instead of a custom one.
            Patches.Patch(h, typeof(CustomAvatarPatches), typeof(HomeSystemMenu), "SelectAvatar",
                null, nameof(GameAvatarSelected_Post));
            // Copy the player's seated body and legs after VRIK, which solves after plugin LateUpdate.
            Patches.Patch(h, typeof(CustomAvatarPatches), typeof(RootMotion.FinalIK.VRIK), "UpdateSolver",
                null, nameof(UpdateSolver_Post));
        }

        internal static void Initialize()
        {
            // Off = the game's own avatars only: no folder scan, no library, no per-camera head hiding.
            if (!Enabled) return;
            string configured = Plugin.Settings.CustomAvatarsPath;
            string root = string.IsNullOrWhiteSpace(configured)
                ? System.IO.Path.Combine(Plugin.GameDir, "CustomAvatars")
                : System.IO.Path.Combine(Plugin.GameDir, configured);
            CustomAvatarSelection.Initialize(Plugin.IniPath, Plugin.Settings);
            CustomAvatarLibrary.Start(root);
            UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering += BeginCameraHook;
            UnityEngine.Rendering.RenderPipelineManager.endCameraRendering += EndCameraHook;
        }

        // ---- per-frame ----

        internal static void Update()
        {
            if (!Enabled) return;
            CustomAvatarModelCheck.Update();
            if (_panel != null && !_panel.IsAlive)
            {
                _panel = null;
            }
            if (_panel != null)
            {
                try { _panel.Update(); }
                catch (Exception e)
                {
                    Plugin.L.LogError("Custom avatar picker update failed: " + e);
                    _panel.Close();
                }
            }
            try
            {
                if (_slots != null)
                {
                    // The song panel is destroyed and rebuilt when leaving the lobby scene.
                    if (_slotOwner == null || _slotOwner.Pointer == IntPtr.Zero)
                    {
                        _slots.Dispose();
                        _slots = null;
                        _slotOwner = null;
                    }
                    else _slots.Update();
                }
                else if (_slotOwner != null && _slotOwner.Pointer != IntPtr.Zero) TryAttachSlots(_slotOwner);
            }
            catch (Exception e)
            {
                Plugin.L.LogError("Updating the song panel avatar slots failed: " + e);
                _slots?.Dispose();
                _slots = null;
                _slotOwner = null;
            }
            LobbyBandAvatars.Update();
            if (!TwicePerSecond()) return;
            CustomAvatarSelection.Reconcile();
            SyncBandAvatars();
        }

        private static float _nextSync;

        private static bool TwicePerSecond()
        {
            float now = Time.realtimeSinceStartup;
            if (now < _nextSync) return false;
            _nextSync = now + 0.5f;
            return true;
        }

        // Called from the plugin's LateUpdate, after the game's Animator has written this frame's pose.
        internal static void LateUpdate()
        {
            foreach (SpawnedAvatar spawned in Spawned.Values) spawned.Update();
            LobbyBandAvatars.LateUpdate();
        }

        internal static void NotifySelectionChanged(CustomAvatarSlot slot)
        {
            // A new choice gets a fresh start, even when it is the model that failed before.
            Backoff.Reset(StageKey(slot));
            Backoff.Reset(LobbyBandAvatars.BackoffKey(slot));
            // Force a rebuild of that slot's rig on the next sync tick.
            if (Spawned.TryGetValue(slot, out SpawnedAvatar spawned))
            {
                spawned.Destroy();
                _ = Spawned.Remove(slot);
            }
        }

        internal static void ResetScene()
        {
            ClearSpawned();
            LobbyBandAvatars.ResetScene();
            _nextSync = 0f;
            // The song panel and its plates belong to the scene that is going away.
            _slots?.Dispose();
            _slots = null;
            _slotOwner = null;
            _nextSlotAttempt = 0f;
            _slotAttempts = 0;
        }

        internal static void Shutdown()
        {
            ResetScene();
            _panel?.Dispose();
            _panel = null;
            _slots?.Dispose();
            _slots = null;
            _slotOwner = null;
            Backoff.Clear();
        }
    }
}
