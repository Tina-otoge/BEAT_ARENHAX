using System;
using HarmonyLib;
using UnityEngine;

namespace BeatArenhax
{
    internal static class ModSettingsMenuPatches
    {
        // UiGameSettingWindow buttons 0-5 are the six setting rows; index 6 is its OK/close button.
        private const int NativeCloseButtonIndex = 6;
        // Accepts the vanilla list or the list with Quit Game appended; Start_Pre runs last for that.
        private static readonly SystemMenuItem Item = new("Mod settings", "Mod settings", maxPrecedingExtras: 1, shownAfter: HomeSystemMenu.Menu.Option);
        private static HomeOptionMenu _optionMenu;
        private static UiGameSettingWindow _window;
        private static ModSettingsPanel _panel;
        private static bool _active;
        private static bool _windowOpened;
        private static float _openRequestedAt;

        internal static void Apply(Harmony h)
        {
            Patches.Patch(h, typeof(ModSettingsMenuPatches), typeof(HomeSystemMenu), "Start",
                nameof(Start_Pre), nameof(Start_Post), prefixPriority: Priority.Last);
            Patches.Patch(h, typeof(ModSettingsMenuPatches), typeof(UIListView), "MakeList", null, nameof(MakeList_Post));
            Patches.Patch(h, typeof(ModSettingsMenuPatches), typeof(HomeSystemMenu), nameof(HomeSystemMenu.Open), nameof(Open_Pre));
            Patches.Patch(h, typeof(ModSettingsMenuPatches), typeof(HomeSystemMenu), "SelectItem", nameof(SelectItem_Pre));
            Patches.Patch(h, typeof(ModSettingsMenuPatches), typeof(HomeOptionMenu), "ChildCloseCallback", nameof(ChildCloseCallback_Pre));
            Patches.Patch(h, typeof(ModSettingsMenuPatches), typeof(UiGameSettingWindow), "Open", null, nameof(GameSettingsOpen_Post));
            Patches.Patch(h, typeof(ModSettingsMenuPatches), typeof(UiGameSettingWindow), "SetButtonMessages", null, nameof(SetButtonMessages_Post));
            Patches.Patch(h, typeof(ModSettingsMenuPatches), typeof(UiGameSettingWindow), "SelectIndex", nameof(SelectIndex_Pre));
            Patches.Patch(h, typeof(ModSettingsMenuPatches), typeof(UiGameSettingWindow), "SelectOK", nameof(SelectOK_Pre));
        }

        private static void Start_Pre(HomeSystemMenu __instance)
        {
            _optionMenu = null;
            _window = null;
            _panel = null;
            _active = false;
            _windowOpened = false;
            _openRequestedAt = 0f;
            Item.Append(__instance);
        }

        private static void Start_Post(HomeSystemMenu __instance) => Item.StartPost(__instance);

        private static void MakeList_Post(UIListView __instance) => Item.MakeListPost(__instance);

        private static void Open_Pre(HomeSystemMenu __instance) => Item.OpenPre(__instance);

        private static bool SelectItem_Pre(HomeSystemMenu __instance, ref int index)
        {
            if (!Item.IsOwner(__instance) || index != Item.Index) return true;
            if (_active) return false;
            Begin(__instance);
            return false;
        }

        private static void Begin(HomeSystemMenu instance)
        {
            try
            {
                _optionMenu = instance.m_optionMenu;
                _window = _optionMenu != null ? _optionMenu.m_uiGameSettingWindow : null;
                if (_window == null)
                    throw new InvalidOperationException("The native Game Settings window is unavailable.");

                _active = true;
                _openRequestedAt = Time.realtimeSinceStartup;
                instance.m_SystemMenuView.Close();
                OpenWhenReady();
            }
            catch (Exception e)
            {
                Plugin.L.LogError("Opening Mod settings failed: " + e);
                EndModSettings(true);
            }
        }

        private static bool ChildCloseCallback_Pre(HomeOptionMenu __instance)
        {
            if (!_active || _optionMenu == null || __instance == null
                || _optionMenu.Pointer != __instance.Pointer) return true;
            EndModSettings(true);
            return false;
        }

        private static void GameSettingsOpen_Post(UiGameSettingWindow __instance)
        {
            if (MatchesActiveWindow(__instance)) TryInitializePanel();
        }

        private static void SetButtonMessages_Post(UiGameSettingWindow __instance)
        {
            if (Owns(__instance)) Render();
        }

        private static bool SelectIndex_Pre(UiGameSettingWindow __instance, int index)
        {
            if (!Owns(__instance)) return true;
            if (index == NativeCloseButtonIndex) __instance.Close();
            return false;
        }

        private static bool SelectOK_Pre(UiGameSettingWindow __instance, int index)
        {
            if (!Owns(__instance)) return true;
            if (index == NativeCloseButtonIndex) __instance.Close();
            return false;
        }

        private static void Render()
        {
            try { _panel?.Render(); }
            catch (Exception e) { Plugin.L.LogError("Rendering Mod settings failed: " + e); }
        }

        private static bool Owns(UiGameSettingWindow window) =>
            _active && _panel != null && _window != null && window != null && _window.Pointer == window.Pointer;

        private static bool MatchesActiveWindow(UiGameSettingWindow window) =>
            _active && _window != null && window != null && _window.Pointer == window.Pointer;

        internal static void Update()
        {
            if (!_active) return;
            if (_windowOpened && _window != null && !_window.IsDisplay)
            {
                // The player closed the whole game menu (left stick button) or the native
                // window closed itself; drop our panel so it cannot linger on screen.
                // IsDisplay (m_isDisplay) is the accurate flag: isOpen stays true while closing.
                EndModSettings(false);
                return;
            }
            if (!_windowOpened) OpenWhenReady();
            else if (_panel == null) TryInitializePanel();
            else
            {
                try { _panel.Update(); }
                catch (Exception e) { Plugin.L.LogError("Updating Mod settings failed: " + e); }
            }
        }

        private static void OpenWhenReady()
        {
            if (!_active || _windowOpened || _window == null) return;
            if (!_window.IsReady)
            {
                if (Time.realtimeSinceStartup - _openRequestedAt < 30f) return;
                Plugin.L.LogError("The native Game Settings window did not become ready within 30 seconds.");
                EndModSettings(true);
                return;
            }
            try
            {
                _windowOpened = true;
                _window.Open();
                Plugin.L.LogInfo("Opened Mod settings in the native Game Settings window.");
                TryInitializePanel();
            }
            catch (Exception e)
            {
                Plugin.L.LogError("Opening the native Game Settings window failed: " + e);
                EndModSettings(true);
            }
        }

        private static void TryInitializePanel()
        {
            if (!_active || _panel != null || _window == null || !_window.IsReady) return;
            try
            {
                _panel = new ModSettingsPanel(_window);
                Render();
                Plugin.L.LogInfo("Mod settings controls are ready.");
            }
            catch (Exception e)
            {
                Plugin.L.LogError("Initializing Mod settings controls failed: " + e);
                EndModSettings(true);
            }
        }

        private static void EndModSettings(bool reopenMenu)
        {
            HomeSystemMenu owner = Item.Owner;
            ModSettingsPanel panel = _panel;
            _panel = null;
            _window = null;
            _optionMenu = null;
            _active = false;
            _windowOpened = false;
            _openRequestedAt = 0f;

            try { panel?.Dispose(); }
            catch (Exception e) { Plugin.L.LogError("Restoring the native Game Settings window failed: " + e); }

            if (!reopenMenu || owner == null) return;
            try { owner.Open(); }
            catch (Exception e) { Plugin.L.LogError("Returning to the lobby system menu failed: " + e); }
        }
    }
}
