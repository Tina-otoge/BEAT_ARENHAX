using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace BeatArenhax.CustomAvatars
{
    // The menu side of the custom avatars: the "Custom" button in the Switch
    // avatar window, the song panel's band member plates and the touch routing for our own picker.
    internal static partial class CustomAvatarPatches
    {
        private const string CustomButtonName = "BeatArenhax_Btn_CustomAvatars";


        private static CustomAvatarPanel _panel;

        private static readonly Dictionary<IntPtr, GameObject> CustomButtons = [];

        private static SongPanelAvatarSlots _slots;
        private static MusicInfoPlate _slotOwner;
        private static float _nextSlotAttempt;
        private static int _slotAttempts;

        [ThreadStatic] private static bool _muteTileVibration;

        // The game only knows its own avatar slots: confirming a plate in the Switch avatar window writes
        // PlayerInfoManager.CurrentAvatarIndex and nothing else, so the custom model stayed in force and
        // kept replacing (and hiding) the vanilla body. That confirmation is how the player goes back to a
        // game avatar, so the player slot's custom model is dropped there; applying a model in the picker
        // sets it again. The CurrentAvatarIndex setter is not hooked instead because it is also called to
        // renumber the saved slots after a delete, which selects nothing.
        private static void GameAvatarSelected_Post()
        {
            try
            {
                if (CustomAvatarSelection.IdFor(CustomAvatarSlot.Player).Length == 0) return;
                Plugin.L.LogInfo("A game avatar was selected; restoring the vanilla avatar for Player.");
                CustomAvatarSelection.Select(CustomAvatarSlot.Player, "");
            }
            catch (Exception e) { Plugin.L.LogError("Restoring the vanilla avatar failed: " + e); }
        }

        private static void RefreshMenu_Post(AvatarSelectWindow __instance)
        {
            try
            {
                AddCustomAvatarButton(__instance);
            }
            catch (Exception e) { Plugin.L.LogError("Patching the Switch avatar window failed: " + e); }
        }

        // Adds a "Custom" entry beside the window's own Back button. Cloning that button keeps the
        // window's exact sprite, animator and touch behaviour instead of inventing a new look.
        private static void AddCustomAvatarButton(AvatarSelectWindow window)
        {
            GameObject menu = window.m_Menu;
            if (menu == null) return;
            if (CustomButtons.TryGetValue(window.Pointer, out GameObject existing) && existing != null) return;

            Transform buttons = UnityUi.FindDeep(menu.transform, "Buttons");
            Transform back = buttons != null ? buttons.Find("Btn_Back") : null;
            if (back == null) { Plugin.L.LogWarning("Switch avatar window has no Btn_Back to copy."); return; }

            GameObject clone = UnityEngine.Object.Instantiate(back.gameObject, buttons, false);
            clone.name = CustomButtonName;
            clone.SetActive(true);

            // Sit to the right of Back, keeping Back's own size and vertical position.
            RectTransform cloneRect = clone.GetComponent<RectTransform>();
            RectTransform backRect = back.GetComponent<RectTransform>();
            if (cloneRect != null && backRect != null)
            {
                cloneRect.anchorMin = backRect.anchorMin;
                cloneRect.anchorMax = backRect.anchorMax;
                cloneRect.pivot = backRect.pivot;
                cloneRect.sizeDelta = backRect.sizeDelta;
                cloneRect.anchoredPosition = backRect.anchoredPosition + new Vector2(backRect.sizeDelta.x + 8f, 0f);
            }

            // The Back button is icon-only, so drop its arrow and draw our own caption cloned from the
            // window title (the only TMP text this window owns).
            Transform icon = clone.transform.Find("Image_Icon");
            if (icon != null) icon.gameObject.SetActive(false);
            Transform titleText = UnityUi.FindDeep(menu.transform, "Tx_Title");
            if (titleText != null)
            {
                GameObject labelObject = UnityEngine.Object.Instantiate(titleText.gameObject, clone.transform, false);
                labelObject.name = "BeatArenhax_Label";
                UnityUi.MuteLocalizer(labelObject.GetComponent<Bvr.TamamoText>());
                TextMeshProUGUI text = labelObject.GetComponent<TextMeshProUGUI>();
                if (text != null)
                {
                    text.rectTransform.anchorMin = text.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
                    text.rectTransform.pivot = new Vector2(0.5f, 0.5f);
                    text.rectTransform.anchoredPosition = Vector2.zero;
                    text.rectTransform.sizeDelta = backRect != null ? backRect.sizeDelta : new Vector2(120f, 40f);
                    text.alignment = TextAlignmentOptions.Center;
                    text.enableAutoSizing = false;
                    text.fontSize = 20f;
                    text.color = Color.white;
                    text.richText = false;
                    text.raycastTarget = false;
                    text.SetText("Custom");
                    labelObject.SetActive(true);
                }
            }

            ButtonCollider button = clone.GetComponentInChildren<ButtonCollider>(true);
            if (button == null)
            {
                UnityEngine.Object.Destroy(clone);
                throw new InvalidOperationException("Back button has no ButtonCollider to copy.");
            }
            // Every other button in this window acts from ButtonCollider.Update once its hold timer
            // (0.3 s) completes, so ours does too instead of firing the moment a hand reaches the
            // collider. Only the press itself is taken over: Back's own callbacks are dropped so the
            // touch cannot close the window, while its release callbacks stay for the button's normal
            // animation. The touch area check is not needed; the collider's own box is the hit area.
            button.onTouch = null;
            button.onTouchID = (Action<int, Collider>)((_, _) => OpenFromAvatarWindow(window));
            button.TouchActive = true;
            button.EnableTouchArea = false;

            CustomButtons[window.Pointer] = clone;
            Plugin.L.LogInfo($"Added the Custom avatars button to the Switch avatar window (pointer {button.Pointer}).");
        }

        // The window only knows its own buttons, so without this the Custom button stays usable while the
        // window animates open/closed or an alert covers it, unlike its siblings.
        private static void SetButtonActive_Post(AvatarSelectWindow __instance, bool isActive)
        {
            if (!CustomButtons.TryGetValue(__instance.Pointer, out GameObject clone) || clone == null) return;
            ButtonCollider button = clone.GetComponentInChildren<ButtonCollider>(true);
            if (button != null) button.TouchActive = isActive;
        }

        internal static void OpenFromAvatarWindow(AvatarSelectWindow window)
        {
            try
            {
                GameObject player = GameObject.FindWithTag("Player");
                Transform head = player != null ? UnityUi.FindDeep(player.transform, "CenterEyeAnchor") : null;
                Camera camera = Camera.main;
                if (head == null && camera != null) head = camera.transform;
                // Place it to the right of the Switch avatar window so both stay readable.
                Transform anchor = window.m_Menu != null ? window.m_Menu.transform : null;
                EnsurePanel().OpenAt(CustomAvatarSlot.Player, head, anchor, new Vector3(0.62f, 0f, 0.02f));
                Plugin.L.LogInfo("Opened the custom avatar picker beside the Switch avatar window.");
            }
            catch (Exception e) { Plugin.L.LogError("Opening the custom avatar picker failed: " + e); }
        }

        // SetPlateInfo runs whenever the panel refreshes; the plates only need building once per panel.
        private static void SetPlateInfo_Post(MusicInfoPlate __instance, bool __runOriginal)
        {
            if (!__runOriginal) return;
            TryAttachSlots(__instance);
        }

        private static void IsReady_Post(MusicInfoPlate __instance, bool __result)
        {
            if (__result) TryAttachSlots(__instance);
        }

        private static void RefreshPlayerThumbnail_Post(MusicInfoPlate __instance)
        {
            if (_slots == null || _slotOwner == null || _slotOwner.Pointer == IntPtr.Zero) return;
            if (_slotOwner.Pointer != __instance.Pointer) return;
            try { _slots.RefreshNow(); }
            catch (Exception e) { Plugin.L.LogWarning("Restoring the custom avatars on the song panel plates failed: " + e.Message); }
        }

        private static void TryAttachSlots(MusicInfoPlate plate)
        {
            if (plate == null) return;
            if (_slots != null && _slotOwner != null && _slotOwner.Pointer == plate.Pointer) return;
            // m_Menu and its player plates are loaded asynchronously; retry quietly until they exist
            // instead of logging a failure every refresh.
            if (Time.realtimeSinceStartup < _nextSlotAttempt) return;
            try
            {
                _slots?.Dispose();
                _slots = null;
                _slotOwner = plate;
                _slots = SongPanelAvatarSlots.Create(plate);
                Plugin.L.LogInfo("Song panel: added the custom avatar slots for the guitar and bass players.");
            }
            catch (Exception e)
            {
                _slots?.Dispose();
                _slots = null;
                _nextSlotAttempt = Time.realtimeSinceStartup + 1f;
                _slotAttempts++;
                if (_slotAttempts == 1) Plugin.L.LogInfo("Song panel: waiting for the denmoku window: " + e.Message);
                else if (_slotAttempts > 30)
                {
                    Plugin.L.LogWarning("Adding the song panel avatar slots failed: " + e.Message);
                    _nextSlotAttempt = float.MaxValue;
                }
            }
        }

        // The song panel's plates place the picker against the panel's own body rect, so it opens
        // beside the panel instead of in front of wherever the player happens to be looking.
        internal static CustomAvatarPanel OpenBesidePanel(CustomAvatarSlot slot, RectTransform panel)
        {
            CustomAvatarPanel picker = EnsurePanel();
            picker.OpenBesidePanel(slot, panel);
            return picker;
        }

        private static CustomAvatarPanel EnsurePanel()
        {
            // The panel is destroyed with the scene that hosted it, while this static reference survives.
            // Recreate it rather than touching dead RectTransforms.
            if (_panel != null && !_panel.IsAlive)
            {
                _panel.Dispose();
                _panel = null;
            }
            return _panel ??= CustomAvatarPanel.Create(FindFontSource());
        }

        private static TextMeshProUGUI FindFontSource()
        {
            // Only the font asset is taken from a scene label, so a destroyed scene cannot break it.
            foreach (TextMeshProUGUI text in Resources.FindObjectsOfTypeAll<TextMeshProUGUI>())
            {
                if (text == null) continue;
                try { if (text.font != null) return text; }
                catch { }
            }
            return null;
        }

        // ---- touch routing for our panel ----

        private static void TouchEnter_Post(ButtonCollider __instance)
        {
            if (_panel != null && _panel.IsOpen && _panel.HasButton(__instance) && __instance.m_touchMyCollider)
                _panel.BeginTouch(__instance);
        }

        private static void TouchExit_Post(ButtonCollider __instance, Collider other)
        {
            if (_panel != null && _panel.IsOpen && _panel.HasButton(__instance)) _panel.EndTouch(__instance, other);
        }

        // A tile is also the list's scroll surface, so the haptics ButtonCollider.Update fires for it
        // (UI_TOUCHING every frame while touched, then its own UI_TOUCH after 0.3 s) read as a selection
        // that scrolling never makes. Only the action buttons signal anything here, so a tile's own
        // Update runs with hand vibration muted for the duration of that call.
        private static bool ButtonUpdate_Pre(ButtonCollider __instance)
        {
            _muteTileVibration = false;
            try
            {
                if (_panel == null || !_panel.IsOpen || !_panel.HasButton(__instance)) return true;
                _muteTileVibration = true;
                return _panel.UpdateButton();
            }
            catch (Exception e)
            {
                _muteTileVibration = false;
                ErrorLog.Throttled("Custom avatar picker button update", e);
                return true;
            }
        }

        private static void ButtonUpdate_Finalizer() => _muteTileVibration = false;

        private static bool StartVibration_Pre() => !_muteTileVibration;
    }
}
