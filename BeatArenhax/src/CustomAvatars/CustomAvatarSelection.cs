using System;
using System.Collections.Generic;
using System.IO;

namespace BeatArenhax.CustomAvatars
{
    // Which band slot a custom avatar belongs to. Values match the game's PlayerSlot so the two can be
    // mapped without a lookup table.
    internal enum CustomAvatarSlot
    {
        Player = 0,
        Second = 1,
        Third = 2,
    }

    // Remembers the chosen avatars and writes them straight back into the [CustomAvatars] ini keys, so
    // the selection survives song changes and game restarts (the game keeps its own avatars; ours live
    // only in our settings).
    internal static class CustomAvatarSelection
    {
        private static string _iniPath;
        private static readonly Dictionary<CustomAvatarSlot, string> Ids = [];

        internal static void Initialize(string iniPath, Settings settings)
        {
            _iniPath = iniPath;
            Ids.Clear();
            Ids[CustomAvatarSlot.Player] = settings.CustomAvatarPlayer ?? "";
            Ids[CustomAvatarSlot.Second] = settings.CustomAvatarSecond ?? "";
            Ids[CustomAvatarSlot.Third] = settings.CustomAvatarThird ?? "";
        }

        internal static string IdFor(CustomAvatarSlot slot) => Ids.TryGetValue(slot, out string id) ? id : "";

        internal static CustomAvatarModel ModelFor(CustomAvatarSlot slot) => CustomAvatarLibrary.ById(IdFor(slot));

        private static string KeyFor(CustomAvatarSlot slot) => slot switch
        {
            CustomAvatarSlot.Player => "Player",
            CustomAvatarSlot.Second => "Second",
            CustomAvatarSlot.Third => "Third",
            _ => throw new ArgumentOutOfRangeException(nameof(slot)),
        };

        private static void ApplyToSettings(CustomAvatarSlot slot, string id)
        {
            switch (slot)
            {
                case CustomAvatarSlot.Player: Plugin.Settings.CustomAvatarPlayer = id; break;
                case CustomAvatarSlot.Second: Plugin.Settings.CustomAvatarSecond = id; break;
                case CustomAvatarSlot.Third: Plugin.Settings.CustomAvatarThird = id; break;
                default: throw new ArgumentOutOfRangeException(nameof(slot));
            }
        }

        // An empty id clears the slot and restores the game's own avatar.
        internal static void Select(CustomAvatarSlot slot, string id)
        {
            id ??= "";
            Ids[slot] = id;
            ApplyToSettings(slot, id);
            Plugin.L.LogInfo($"Custom avatar {slot}: '{id}'; vanilla avatar {(id.Length == 0 ? "restored" : "replaced")}.");
            CustomAvatarPatches.NotifySelectionChanged(slot);
            Save(slot);
        }

        // Only the changed slot: the others may come from a --setting override.
        private static void Save(CustomAvatarSlot slot)
        {
            if (string.IsNullOrEmpty(_iniPath) || !File.Exists(_iniPath)) return;
            try
            {
                IniEditor.SetValues(_iniPath, [("CustomAvatars", KeyFor(slot), IdFor(slot))]);
            }
            catch (Exception e) { Plugin.L.LogWarning("Saving the custom avatar selection failed: " + e.Message); }
        }

        // Invalidates ids whose file disappeared so get back to the game's own avatar instead of nothing.
        internal static void Reconcile()
        {
            foreach (CustomAvatarSlot slot in Enum.GetValues(typeof(CustomAvatarSlot)))
            {
                string id = IdFor(slot);
                if (id.Length == 0 || CustomAvatarLibrary.ById(id) != null) continue;
                // The library may still be scanning; only drop ids once it has produced a result.
                if (CustomAvatarLibrary.Models.Count == 0 && CustomAvatarLibrary.Root != null) continue;
                Plugin.L.LogWarning($"Custom avatar '{id}' for {slot} is no longer present; reverting that slot.");
                Ids[slot] = "";
            }
        }
    }
}
