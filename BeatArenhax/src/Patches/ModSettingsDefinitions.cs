using System;
using System.Reflection;

namespace BeatArenhax
{
    // The settings and commands listed in the Mod settings panel.
    internal sealed partial class ModSettingsPanel
    {
        // Everything listed here is read from Plugin.Settings when it is used, so it applies without a restart.
        private static readonly SettingDefinition[] Definitions =
        [
            new(nameof(Settings.LeftPedalEnable), "Pedals", "LeftPedalEnable", "Pedals",
                "Left and right pedal On/Off. Off = plays automatically even with a binding.")
            {
                SecondField = Find(nameof(Settings.RightPedalEnable)),
                SecondKey = "RightPedalEnable",
            },
            new(nameof(Settings.VirtualScreenEnable), "VirtualScreen", "Enable", "Virtual screen",
                "Replaces the 3D notes with a flat screen. Needs a DTXMania skin folder."),
            new(nameof(Settings.VirtualScreenScale), "VirtualScreen", "Scale", "Virtual screen size",
                "Scales the screen", 0.25f, 4f),
            new(nameof(Settings.VirtualScreenOffsetY), "VirtualScreen", "OffsetY", "Virtual screen offset Y",
                "Positive moves the screen up, negative moves it down", -5f, 5f),
            new(nameof(Settings.VirtualScreenDistanceScale), "VirtualScreen", "DistanceScale", "Virtual screen distance",
                "Bigger number = further away from the player", 0.25f, 4f),
            new(nameof(Settings.VirtualScreenBackgroundOpacity), "VirtualScreen", "BackgroundOpacity", "Virtual screen opacity",
                "Lane background opacity", 0f, 1f),
            new(nameof(Settings.VirtualScreenShowAuto), "VirtualScreen", "ShowAuto", "Show automatic notes",
                "Displays automatic notes (pedals you did not bind)"),
            new(nameof(Settings.VirtualScreenGrayAuto), "VirtualScreen", "GrayAuto", "Gray automatic notes",
                "Displays automatic notes in black and white"),
            new(nameof(Settings.DisplayFastSlow), "Game", "DisplayFastSlow", "Show FAST / SLOW",
                "Adds a FAST / SLOW timing indicator above the drums"),
            new(nameof(Settings.DisplayFastSlowOnPerfects), "Game", "DisplayFastSlowOnPerfects", "Show timing on Perfect",
                "Also shows the timing indicator on Perfect hits"),
            new(nameof(Settings.GameplayPanelOpacity), "Game", "GameplayPanelOpacity", "Gameplay panel opacity",
                "Opacity of the gameplay panel under the judges and combo. 0 shows videos best.", 0f, 1f),
        ];

        // Commands rather than settings: they write nothing and are listed after every setting.
        private static readonly RowAction[] Actions =
        [
            new("Generate missing thumbnail for all custom avatars",
                "Photographs every custom avatar that has no portrait yet, one every 0.1 s. Existing portraits are kept.",
                GenerateMissingThumbnails),
        ];

        private static FieldInfo Find(string name) =>
            typeof(Settings).GetField(name, BindingFlags.Instance | BindingFlags.Public)
                ?? throw new MissingFieldException(typeof(Settings).FullName, name);

        /// <summary>One row: a boolean, a number, or two booleans sharing a row (left and right).</summary>
        private sealed class SettingDefinition(string field, string section, string key, string label, string description,
            float minimum = 0f, float maximum = 1f)
        {
            internal readonly FieldInfo Field = Find(field);
            internal readonly string Section = section;
            internal readonly string Key = key;
            internal readonly string Label = label;
            internal readonly string Description = description;
            internal readonly float Minimum = minimum;
            internal readonly float Maximum = maximum;
            internal FieldInfo SecondField { get; init; }
            internal string SecondKey { get; init; }

            internal bool IsDualBoolean => SecondField != null;
            internal bool IsBoolean => Field.FieldType == typeof(bool);
            internal bool IsFloat => Field.FieldType == typeof(float);
        }

        private sealed class RowAction(string label, string description, Action<ModSettingsPanel> start)
        {
            internal readonly string Label = label;
            internal readonly string Description = description;
            internal readonly Action<ModSettingsPanel> Start = start;
        }

        /// <summary>What a row shows: a setting or an action.</summary>
        private sealed class SettingEntry
        {
            internal SettingDefinition Definition { get; init; }
            internal RowAction Action { get; init; }
        }

        private static void GenerateMissingThumbnails(ModSettingsPanel panel)
        {
            if (!Plugin.Settings.CustomAvatarsEnable)
            {
                panel.SetStatus("Custom avatars are disabled ([CustomAvatars] Enable=0).");
                return;
            }
            int missing = CustomAvatars.CustomAvatarCapture.GenerateMissing();
            panel.SetStatus(missing == 0
                ? "Every custom avatar already has a thumbnail."
                : $"Generating {missing} avatar thumbnails.");
        }
    }
}
