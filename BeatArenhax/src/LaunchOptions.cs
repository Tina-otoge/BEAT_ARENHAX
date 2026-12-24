using System;
using System.Collections.Generic;
using System.Globalization;

namespace BeatArenhax
{
    internal enum LaunchScene
    {
        None,
        Lobby,
        Performance,
    }

    internal enum LobbyState
    {
        SongPanel,
        SongWheel,
        MainMenu,
        AvatarPicker,
    }

    /// <summary>Command-line flags of beatarena.exe. Also compiled into BeatArenhax.Preloader.</summary>
    internal sealed class LaunchOptions
    {
        internal const string VolumeFlag = "--volume";
        internal const string DoNotFocusWindowFlag = "--do-not-focus-window";
        internal const string SceneFlag = "--scene";
        internal const string StateFlag = "--state";
        internal const string SongFlag = "--song";
        internal const string DifficultyFlag = "--difficulty";
        internal const string SettingFlag = "--setting";
        internal const string HitOffsetFlag = "--hit-offset";
        internal const string PlayerPoseFlag = "--player-pose";
        internal const string HidePlayerFlag = "--hide-player";
        internal const string CameraFlag = "--camera";
        internal const string ScreenshotFlag = "--screenshot";
        internal const string ScreenshotAtFlag = "--screenshot-at";
        internal const string QuitAfterScreenshotFlag = "--quit-after-screenshot";

        private static readonly string[] ValueFlags =
        [
            VolumeFlag, SceneFlag, StateFlag, SongFlag, DifficultyFlag, SettingFlag, HitOffsetFlag, PlayerPoseFlag,
            CameraFlag, ScreenshotFlag, ScreenshotAtFlag,
        ];

        // The game judges a hit up to 160 ms away from its note; later hits would be misses.
        internal const int MaximumHitOffsetMs = 160;

        private static readonly (string Name, LaunchScene Value)[] Scenes =
            [("lobby", LaunchScene.Lobby), ("performance", LaunchScene.Performance)];
        private static readonly (string Name, LobbyState Value)[] States =
        [
            ("song_panel", LobbyState.SongPanel), ("song_wheel", LobbyState.SongWheel),
            ("main_menu", LobbyState.MainMenu), ("avatar_picker", LobbyState.AvatarPicker),
        ];

        /// <summary>Multiplier for all game audio, 0 (silent) to 1 (unchanged).</summary>
        internal float Volume { get; private set; } = 1f;
        internal bool DoNotFocusWindow { get; private set; }

        /// <summary>Where to go after startup; None leaves the game alone.</summary>
        internal LaunchScene Scene { get; private set; }
        /// <summary>What to open in the lobby.</summary>
        internal LobbyState State { get; private set; } = LobbyState.SongPanel;
        /// <summary>Music ID, exact original title, or part of a custom song folder; empty = the song the game selected.</summary>
        internal string Song { get; private set; } = "";
        /// <summary>Button index on the song panel, 0 to 3; null = not set.</summary>
        internal int? Difficulty { get; private set; }
        /// <summary>Ini values replaced for this launch only.</summary>
        internal List<(string Section, string Key, string Value)> SettingOverrides { get; } = [];
        /// <summary>Makes every hit of a performance this many milliseconds late (negative = early); null = perfect.</summary>
        internal int? HitOffsetMs { get; private set; }
        /// <summary>x, y, z (metres), yaw, pitch (degrees) of the player's eyes from the avatar's feet; null = headset.</summary>
        internal float[] PlayerPose { get; private set; }
        /// <summary>Hides the game's own player avatar, for cameras behind it.</summary>
        internal bool HidePlayer { get; private set; }
        /// <summary>x, y, z (metres), yaw, pitch, field of view (degrees) of the desktop camera from the player's eyes.</summary>
        internal float[] CameraPose { get; private set; }
        internal string ScreenshotPath { get; private set; }
        /// <summary>Seconds of song time in a performance, seconds after the requested state opened in the lobby.</summary>
        internal float[] ScreenshotTimes { get; private set; } = [5f];
        internal bool QuitAfterScreenshot { get; private set; }

        /// <summary>Why flags were ignored.</summary>
        internal List<string> Errors { get; } = [];

        internal static LaunchOptions Parse(string[] args)
        {
            LaunchOptions options = new();
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (Is(arg, DoNotFocusWindowFlag)) { options.DoNotFocusWindow = true; continue; }
                if (Is(arg, HidePlayerFlag)) { options.HidePlayer = true; continue; }
                if (Is(arg, QuitAfterScreenshotFlag)) { options.QuitAfterScreenshot = true; continue; }
                int equals = arg.IndexOf('=');
                string flag = (equals < 0 ? arg : arg[..equals]).ToLowerInvariant();
                if (Array.IndexOf(ValueFlags, flag) < 0) continue;
                // A following flag is not this flag's value; a negative number is.
                string value = equals >= 0 ? arg[(equals + 1)..]
                    : i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[++i] : "";
                options.Set(flag, value);
            }
            return options;
        }

        private void Set(string flag, string value)
        {
            switch (flag)
            {
                case VolumeFlag:
                    if (TryNumber(value, out float volume) && volume is >= 0f and <= 1f) Volume = volume;
                    else Ignore(flag, value, "a number from 0 to 1");
                    break;
                case SceneFlag:
                    Scene = Named(flag, value, Scenes, Scene);
                    break;
                case StateFlag:
                    State = Named(flag, value, States, State);
                    break;
                case SongFlag:
                    Song = value.Trim();
                    break;
                case DifficultyFlag:
                    if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int index) && index <= 3) Difficulty = index;
                    else Ignore(flag, value, "0, 1, 2 or 3");
                    break;
                case SettingFlag:
                    AddSetting(value);
                    break;
                case HitOffsetFlag:
                    if (int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int offset)
                        && offset is >= -MaximumHitOffsetMs and <= MaximumHitOffsetMs)
                        HitOffsetMs = offset;
                    else Ignore(flag, value, $"milliseconds from -{MaximumHitOffsetMs} to {MaximumHitOffsetMs}");
                    break;
                case PlayerPoseFlag:
                    PlayerPose = Numbers(flag, value, 5, "x,y,z,yaw,pitch");
                    break;
                case CameraFlag:
                    float[] pose = Numbers(flag, value, 6, "x,y,z,yaw,pitch,fov");
                    if (pose == null || pose[5] is >= 5f and <= 150f) CameraPose = pose;
                    else Ignore(flag, value, "a pose with a field of view from 5 to 150");
                    break;
                case ScreenshotFlag:
                    if (value.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) ScreenshotPath = value;
                    else Ignore(flag, value, "a .png path");
                    break;
                case ScreenshotAtFlag:
                    ScreenshotTimes = Numbers(flag, value, 0, "seconds separated by commas") ?? ScreenshotTimes;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(flag), flag, "Unhandled launch flag.");
            }
        }

        private static bool Is(string arg, string flag) => arg.Equals(flag, StringComparison.OrdinalIgnoreCase);

        private void Ignore(string flag, string value, string expected) => Errors.Add($"{flag} ignored: '{value}' is not {expected}.");

        private static bool TryNumber(string text, out float number) =>
            float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && float.IsFinite(number);

        private T Named<T>(string flag, string value, (string Name, T Value)[] names, T current)
        {
            foreach ((string name, T named) in names)
                if (Is(value, name)) return named;
            Ignore(flag, value, "one of " + string.Join(", ", Array.ConvertAll(names, item => item.Name)));
            return current;
        }

        // count 0 = any number of values.
        private float[] Numbers(string flag, string value, int count, string expected)
        {
            string[] parts = value.Split(',');
            float[] numbers = new float[parts.Length];
            bool valid = count == 0 || parts.Length == count;
            for (int i = 0; i < parts.Length && valid; i++) valid = TryNumber(parts[i], out numbers[i]);
            if (valid) return numbers;
            Ignore(flag, value, expected);
            return null;
        }

        private void AddSetting(string value)
        {
            int dot = value.IndexOf('.');
            int equals = value.IndexOf('=');
            if (dot <= 0 || equals <= dot + 1)
            {
                Ignore(SettingFlag, value, "Section.Key=Value");
                return;
            }
            SettingOverrides.Add((value[..dot].Trim(), value[(dot + 1)..equals].Trim(), value[(equals + 1)..].Trim()));
        }
    }
}
