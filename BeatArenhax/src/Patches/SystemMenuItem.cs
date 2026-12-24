using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using TMPro;
using UnityEngine;

namespace BeatArenhax
{
    /// <summary>
    /// One extra entry appended to the lobby system menu (left stick). Each owner keeps its own
    /// instance and calls it from its own Harmony patches, so the patch registration order and
    /// priorities still decide which item gets which index: Quit Game patches HomeSystemMenu.Start
    /// at normal priority and expects the vanilla list, Mod settings runs last and accepts the
    /// vanilla list or the list with Quit Game already appended.
    /// </summary>
    internal sealed class SystemMenuItem
    {
        /// <summary>Number of vanilla system menu items (HomeSystemMenu.Menu.Max).</summary>
        internal const int VanillaCount = (int)HomeSystemMenu.Menu.Max;

        private readonly string _label;
        private readonly string _name;
        private readonly int _maxPrecedingExtras;
        private readonly HomeSystemMenu.Menu? _shownAfter;

        internal HomeSystemMenu Owner { get; private set; }
        internal UIListView Menu { get; private set; }
        internal int Index { get; private set; } = -1;

        /// <param name="label">Text shown on the button.</param>
        /// <param name="name">Name used in log messages ("quit", "Mod settings").</param>
        /// <param name="maxPrecedingExtras">How many other plugin items may already be appended before this one.</param>
        /// <param name="shownAfter">Vanilla item this one is shown below, or null to stay at the bottom. Its index is always the last.</param>
        internal SystemMenuItem(string label, string name, int maxPrecedingExtras, HomeSystemMenu.Menu? shownAfter = null)
        {
            _label = label;
            _name = name;
            _maxPrecedingExtras = maxPrecedingExtras;
            _shownAfter = shownAfter;
        }

        internal void Reset()
        {
            Owner = null;
            Menu = null;
            Index = -1;
        }

        /// <summary>HomeSystemMenu.Start prefix: appends an empty title the label is written into later.</summary>
        internal void Append(HomeSystemMenu instance)
        {
            Reset();
            try
            {
                Il2CppStringArray titles = instance.MENU_TITLE_LABELS;
                if (titles == null || titles.Length < VanillaCount || titles.Length > VanillaCount + _maxPrecedingExtras)
                    throw new InvalidOperationException("Unexpected system menu items.");
                int index = titles.Length;
                Il2CppStringArray expanded = new(index + 1);
                for (int i = 0; i < index; i++) expanded[i] = titles[i];
                expanded[index] = "";
                instance.MENU_TITLE_LABELS = expanded;
                Index = index;
                Owner = instance;
            }
            catch (Exception e) { Plugin.L.LogError($"Adding the {_name} menu item failed: " + e); }
        }

        /// <summary>HomeSystemMenu.Start postfix.</summary>
        internal void StartPost(HomeSystemMenu instance)
        {
            if (!IsOwner(instance)) return;
            Menu = instance.m_SystemMenuView;
            if (Menu != null && Menu.m_btnObj != null) SetLabel(Menu);
        }

        /// <summary>UIListView.MakeList postfix.</summary>
        internal void MakeListPost(UIListView instance)
        {
            if (Menu != null && Menu.Pointer == instance.Pointer) SetLabel(instance);
        }

        /// <summary>HomeSystemMenu.Open prefix.</summary>
        internal void OpenPre(HomeSystemMenu instance)
        {
            if (!IsOwner(instance) || Index < 0) return;
            instance.m_SystemMenuView.SetButtonActive(Index, true);
        }

        internal bool IsOwner(HomeSystemMenu menu) =>
            Owner != null && menu != null && Owner.Pointer == menu.Pointer;

        private void SetLabel(UIListView menu)
        {
            try
            {
                if (menu.m_menuString == null || menu.m_menuString.Count <= Index
                    || menu.m_menuString[Index] != "" || menu.m_btnObj == null
                    || menu.m_btnObj.Count <= Index)
                    throw new InvalidOperationException("Unexpected system menu list.");
                GameObject button = menu.m_btnObj[Index];
                Transform label = button != null ? button.transform.Find("Txt") : null;
                Bvr.TamamoText localizer = label != null ? label.GetComponent<Bvr.TamamoText>() : null;
                TextMeshProUGUI text = label != null ? label.GetComponent<TextMeshProUGUI>() : null;
                if (localizer == null || text == null) throw new InvalidOperationException($"{_label} button label is missing.");
                UnityUi.MuteLocalizer(localizer);
                text.SetText(_label);
                if (_shownAfter != null) MoveBelow(menu, (int)_shownAfter.Value);
                Plugin.L.LogInfo($"Added {_label} to the lobby system menu.");
            }
            catch (Exception e)
            {
                Plugin.L.LogError($"Setting the {_name} menu label failed: " + e);
                if (menu.m_isBtnsDisplay != null && menu.m_isBtnsDisplay.Length > Index)
                    menu.SetButtonDisplay(Index, false);
            }
        }

        // MakeList places the buttons from top to bottom by index. Only the places are exchanged here: touch selection goes by
        // index, so every button keeps its action.
        private void MoveBelow(UIListView menu, int above)
        {
            List<Transform> buttons = [];
            foreach (GameObject button in menu.m_btnObj) buttons.Add(button.transform);
            List<Vector3> places = [.. buttons.Select(button => button.localPosition).OrderByDescending(place => place.y)];
            List<int> siblings = [.. buttons.Select(button => button.GetSiblingIndex()).OrderBy(index => index)];
            Transform moved = buttons[Index];
            buttons.RemoveAt(Index);
            buttons.Insert(above + 1, moved);
            for (int i = 0; i < buttons.Count; i++)
            {
                buttons[i].localPosition = places[i];
                buttons[i].SetSiblingIndex(siblings[i]);
            }
        }
    }
}
