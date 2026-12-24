using System;
using HarmonyLib;
using TMPro;

namespace BeatArenhax
{
    internal static class QuitButtonPatches
    {
        private static readonly SystemMenuItem Item = new("Quit Game", "quit", maxPrecedingExtras: 0);
        private static HomeSystemMenu _confirming;

        internal static void Apply(Harmony h)
        {
            if (!Plugin.Settings.QuitButton) return;
            Patches.Patch(h, typeof(QuitButtonPatches), typeof(HomeSystemMenu), "Start", nameof(Start_Pre), nameof(Start_Post));
            Patches.Patch(h, typeof(QuitButtonPatches), typeof(UIListView), "MakeList", null, nameof(MakeList_Post));
            Patches.Patch(h, typeof(QuitButtonPatches), typeof(HomeSystemMenu), nameof(HomeSystemMenu.Open), nameof(Open_Pre));
            Patches.Patch(h, typeof(QuitButtonPatches), typeof(HomeSystemMenu), "SelectItem", nameof(SelectItem_Pre), nameof(SelectItem_Post));
            Patches.Patch(h, typeof(QuitButtonPatches), typeof(HomeSystemMenu), "CancelBackTitle", nameof(CancelBackTitle_Pre));
            Patches.Patch(h, typeof(QuitButtonPatches), typeof(HomeSystemMenu), "BackTitle", nameof(BackTitle_Pre));
        }

        // Runs before ModSettingsMenuPatches.Start_Pre (Priority.Last), so Quit Game takes the first extra index.
        private static void Start_Pre(HomeSystemMenu __instance)
        {
            _confirming = null;
            Item.Append(__instance);
        }

        private static void Start_Post(HomeSystemMenu __instance) => Item.StartPost(__instance);

        private static void MakeList_Post(UIListView __instance) => Item.MakeListPost(__instance);

        private static void Open_Pre(HomeSystemMenu __instance) => Item.OpenPre(__instance);

        private static bool SelectItem_Pre(HomeSystemMenu __instance, ref int index, out bool __state)
        {
            __state = false;
            if (index != Item.Index || !Item.IsOwner(__instance)) return true;
            UIAlertView dialog = __instance.m_backToTitle;
            if (dialog == null || !dialog.IsReady || dialog.m_messageText == null
                || dialog.m_alertButtons == null || dialog.m_alertButtons.Count < 2)
            {
                Plugin.L.LogError("Cannot open quit confirmation: the system dialog is not ready.");
                return false;
            }

            __state = true;
            index = (int)HomeSystemMenu.Menu.Title;
            return true;
        }

        private static void SelectItem_Post(HomeSystemMenu __instance, bool __state)
        {
            if (!__state) return;
            UIAlertView dialog = __instance.m_backToTitle;
            try
            {
                SetDialogText(dialog.m_messageText, "Are you sure you want to quit the game?");
                SetDialogText(dialog.m_alertButtons[0].tamamoText, "NO");
                SetDialogText(dialog.m_alertButtons[1].tamamoText, "YES");
                _confirming = __instance;
            }
            catch (Exception e)
            {
                Plugin.L.LogError("Opening quit confirmation failed: " + e);
                RestoreDialog(dialog);
                __instance.CancelBackTitle();
            }
        }

        private static void SetDialogText(Bvr.TamamoText localizer, string value)
        {
            if (localizer == null) throw new InvalidOperationException("Confirmation label is missing.");
            TextMeshProUGUI text = localizer.GetComponent<TextMeshProUGUI>();
            if (text == null) throw new InvalidOperationException("Confirmation text is missing.");
            localizer.StopAllCoroutines();
            localizer.enabled = false;
            text.SetText(value);
        }

        private static void RestoreDialog(UIAlertView dialog)
        {
            if (dialog.m_messageText != null) dialog.m_messageText.enabled = true;
            for (int i = 0; i < 2 && i < dialog.m_alertButtons.Count; i++)
            {
                Bvr.TamamoText localizer = dialog.m_alertButtons[i].tamamoText;
                if (localizer != null) localizer.enabled = true;
            }
            dialog.Message = "system_dialog_back_to_title";
            dialog.SetButtonText(UIAlertView.Btn.Left, "common_dialog_btn_cancel");
            dialog.SetButtonText(UIAlertView.Btn.Right, "common_dialog_btn_ok");
        }

        private static void CancelBackTitle_Pre(HomeSystemMenu __instance)
        {
            if (_confirming == null || _confirming.Pointer != __instance.Pointer) return;
            _confirming = null;
            RestoreDialog(__instance.m_backToTitle);
        }

        private static bool BackTitle_Pre(HomeSystemMenu __instance)
        {
            if (_confirming == null || _confirming.Pointer != __instance.Pointer) return true;
            _confirming = null;
            Plugin.QuitGame();
            return false;
        }
    }
}
