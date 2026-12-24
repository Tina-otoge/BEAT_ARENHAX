using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BeatArenhax;
using BeatArenhax.CustomSongs;
using BeatArenhax.DTX;

internal partial class Program
{
    private static void RunCustomAvatarSettingsSelfTest(string settingsPath)
    {
        File.Delete(settingsPath);
        Settings created = Settings.LoadOrCreate(settingsPath);
        if (!created.CustomAvatarsEnable || !new Settings().CustomAvatarsEnable
            || !Settings.LoadOrCreate(settingsPath).CustomAvatarsEnable)
            throw new InvalidOperationException("CustomAvatars.Enable must default to enabled.");
        if (created.CustomAvatarsPath != "CustomAvatars" || created.CustomAvatarPlayer != ""
            || created.CustomAvatarSecond != "" || created.CustomAvatarThird != "")
            throw new InvalidOperationException("Custom avatar settings defaults are wrong.");
        string defaultIni = File.ReadAllText(settingsPath);
        foreach (string expected in new[] { "[CustomAvatars]", "Enable=1", "Path=CustomAvatars", "Player=", "Second=", "Third=" })
            if (!defaultIni.Contains(expected))
                throw new InvalidOperationException("Missing custom avatar INI default: " + expected);

        // The master switch parses like every other boolean and leaves the ini untouched.
        foreach (string value in new[] { "1", "true", "yes", "on", "0", "false", "no", "off" })
        {
            string ini = $"[CustomAvatars]\nEnable={value}\n";
            File.WriteAllText(settingsPath, ini);
            if (Settings.LoadOrCreate(settingsPath).CustomAvatarsEnable != (value is "1" or "true" or "yes" or "on")
                || File.ReadAllText(settingsPath) != ini)
                throw new InvalidOperationException("CustomAvatars.Enable parsing/INI preservation failed: " + value);
        }

        // Selections round-trip, and are written back into the same keys.
        File.WriteAllText(settingsPath, "[CustomAvatars]\nEnable=0\nPath=D:\\Avatars\nPlayer=foo/bar.vrm\nSecond=second.glb\nThird=\n");
        Settings loaded = Settings.LoadOrCreate(settingsPath);
        if (loaded.CustomAvatarsEnable || loaded.CustomAvatarsPath != @"D:\Avatars" || loaded.CustomAvatarPlayer != "foo/bar.vrm"
            || loaded.CustomAvatarSecond != "second.glb" || loaded.CustomAvatarThird != "")
            throw new InvalidOperationException("Custom avatar settings were not parsed.");

        IniEditor.SetValues(settingsPath, [("CustomAvatars", "Second", ""), ("CustomAvatars", "Third", "baz.vrm")]);
        Settings saved = Settings.LoadOrCreate(settingsPath);
        if (saved.CustomAvatarSecond != "" || saved.CustomAvatarThird != "baz.vrm"
            || saved.CustomAvatarPlayer != "foo/bar.vrm" || saved.CustomAvatarsPath != @"D:\Avatars"
            || saved.CustomAvatarsEnable)
            throw new InvalidOperationException("Custom avatar selections were not saved correctly.");

        // Missing keys keep their defaults instead of resurrecting another section's value.
        File.WriteAllText(settingsPath, "[Game]\nCustomAvatarPlayer=ignored.vrm\nCustomAvatarsEnable=0\n");
        Settings missing = Settings.LoadOrCreate(settingsPath);
        if (missing.CustomAvatarPlayer != "" || missing.CustomAvatarsPath != "CustomAvatars" || !missing.CustomAvatarsEnable)
            throw new InvalidOperationException("Custom avatar keys must live in [CustomAvatars].");
    }

    private static void RunVirtualScreenSelfTest(string settingsPath)
    {
        Settings defaults = new();
        if (defaults.VirtualScreenOffsetY != 0f || defaults.VirtualScreenDistanceScale != 1f
            || !Settings.DefaultIni.Contains("OffsetY=0") || !Settings.DefaultIni.Contains("DistanceScale=1"))
            throw new Exception("Virtual screen placement defaults self-test failed");
        foreach ((string offset, string distance, float expectedOffset, float expectedDistance) in new[]
        {
            ("0.3", "2", 0.3f, 2f), ("-0.4", "0.5", -0.4f, 0.5f),
            ("-6", "0", -5f, 0.25f), ("6", "5", 5f, 4f),
        })
        {
            string placementIni = $"[VirtualScreen]\nOffsetY={offset}\nDistanceScale={distance}\n";
            File.WriteAllText(settingsPath, placementIni);
            Settings settings = Settings.LoadOrCreate(settingsPath);
            if (settings.VirtualScreenOffsetY != expectedOffset || settings.VirtualScreenDistanceScale != expectedDistance
                || File.ReadAllText(settingsPath) != placementIni)
                throw new Exception("Virtual screen placement settings self-test failed");
        }
        foreach (float scale in new[] { 0.25f, 0.5f, 1f, 2f, 3f, 4f })
        {
            foreach (float offset in new[] { -5f, 0f, 0.3f, 5f })
            {
                float height = VirtualScreenLayout.Height * VirtualScreenLayout.WorldUnitsPerPixel * scale;
                float center = VirtualScreenLayout.CenterHeight(scale, offset);
                if (MathF.Abs(center - (height * 0.5f) - (-0.15f + offset)) > 0.00001f)
                    throw new Exception("Virtual screen bottom must stay fixed when scaling");
            }
        }
        if (MathF.Abs(VirtualScreenLayout.CenterHeight(1f, 0f) - 0.65f) > 0.00001f
            || VirtualScreenLayout.BaseDistance != 1.5f)
            throw new Exception("Virtual screen default placement changed");
        if (!defaults.VirtualScreenShowAuto || !defaults.VirtualScreenGrayAuto
            || !Settings.DefaultIni.Contains("ShowAuto=1") || !Settings.DefaultIni.Contains("GrayAuto=1"))
            throw new Exception("Virtual screen automatic-note defaults self-test failed");
        foreach (string value in new[] { "0", "false", "1", "true" })
        {
            bool expected = value is "1" or "true";
            File.WriteAllText(settingsPath, $"[VirtualScreen]\nShowAuto={value}\nGrayAuto={value}\n");
            Settings settings = Settings.LoadOrCreate(settingsPath);
            if (settings.VirtualScreenShowAuto != expected || settings.VirtualScreenGrayAuto != expected)
                throw new Exception("Virtual screen automatic-note settings self-test failed");
        }
        if (defaults.VirtualScreen != "" || defaults.VirtualScreenScale != 1f || defaults.VirtualScreenBackgroundOpacity != 0.9f
            || defaults.VirtualScreenEnable
            || !Settings.DefaultIni.Contains("[VirtualScreen]")
            || !Settings.DefaultIni.Contains("Enable=0")
            || !Settings.DefaultIni.Contains("Scale=1")
            || !Settings.DefaultIni.Contains("BackgroundOpacity=0.9"))
            throw new Exception("Virtual screen default self-test failed");
        string ini = "[VirtualScreen]\nPath=\"G:\\Games\\PC\\DTXMania\\skins\\GALAXY WAVE\"\nScale=1.5\nBackgroundOpacity=0.25\n";
        File.WriteAllText(settingsPath, ini);
        Settings configured = Settings.LoadOrCreate(settingsPath);
        if (configured.VirtualScreen != "G:\\Games\\PC\\DTXMania\\skins\\GALAXY WAVE"
            || configured.VirtualScreenScale != 1.5f || configured.VirtualScreenBackgroundOpacity != 0.25f
            || configured.VirtualScreenEnable
            || File.ReadAllText(settingsPath) != ini)
            throw new Exception("Virtual screen settings self-test failed");
        File.WriteAllText(settingsPath, "[Game]\n");
        Settings missing = Settings.LoadOrCreate(settingsPath);
        if (missing.VirtualScreenOffsetY != 0f || missing.VirtualScreenDistanceScale != 1f)
            throw new Exception("Virtual screen placement missing-key self-test failed");
        if (!missing.VirtualScreenShowAuto || !missing.VirtualScreenGrayAuto)
            throw new Exception("Virtual screen automatic-note missing-key self-test failed");
        if (missing.VirtualScreen != "" || missing.VirtualScreenScale != 1f || missing.VirtualScreenBackgroundOpacity != 0.9f
            || missing.VirtualScreenEnable)
            throw new Exception("Virtual screen missing-key self-test failed");
        foreach (string value in new[] { "0", "false", "1", "true" })
        {
            bool expected = value is "1" or "true";
            File.WriteAllText(settingsPath, $"[VirtualScreen]\nEnable={value}\n");
            if (Settings.LoadOrCreate(settingsPath).VirtualScreenEnable != expected)
                throw new Exception("Virtual screen enable self-test failed for " + value);
        }
        File.WriteAllText(settingsPath, "[Game]\nVirtualScreen=old\nVirtualScreenScale=2\nVirtualScreenBackgroundOpacity=0.5\n");
        Settings legacy = Settings.LoadOrCreate(settingsPath);
        if (legacy.VirtualScreen != "" || legacy.VirtualScreenScale != 1f || legacy.VirtualScreenBackgroundOpacity != 0.9f)
            throw new Exception("Obsolete virtual screen keys must be ignored.");
        foreach ((string scale, string opacity, float expectedScale, float expectedOpacity) in new[]
        {
            ("0", "-1", 0.25f, 0f), ("8", "2", 4f, 1f), ("0.25", "0", 0.25f, 0f), ("4", "1", 4f, 1f),
        })
        {
            File.WriteAllText(settingsPath, $"[VirtualScreen]\nScale={scale}\nBackgroundOpacity={opacity}\n");
            Settings settings = Settings.LoadOrCreate(settingsPath);
            if (settings.VirtualScreenScale != expectedScale || settings.VirtualScreenBackgroundOpacity != expectedOpacity)
                throw new Exception("Virtual screen settings range self-test failed");
        }
        foreach (string key in new[] { "Scale", "BackgroundOpacity", "OffsetY", "DistanceScale" })
        {
            foreach (string value in new[] { "NaN", "Infinity", "-Infinity", "not-a-number" })
            {
                ExpectInvalidValueReplaced(settingsPath, "VirtualScreen", key, value);
            }
        }
        int[] columns = [1, 3, 4, 6, 7, 8, 9, 0];
        foreach ((int channel, int key) in new[] { (0x13, 9), (0x1B, 8), (0x1C, 8), (0x12, 1), (0x19, 6), (0x01, -1) })
        {
            ChartNote automatic = new() { Channel = channel, Playable = false };
            if (VirtualScreenLayout.AutomaticKey(automatic) != key)
                throw new Exception("Virtual screen automatic-note mapping self-test failed");
            automatic.Playable = true;
            if (VirtualScreenLayout.AutomaticKey(automatic) != -1)
                throw new Exception("Virtual screen automatic notes duplicated a playable note");
        }
        if (VirtualScreenLayout.GrayPixel(255, 0, 0) != 76
            || VirtualScreenLayout.GrayPixel(0, 255, 0) != 150
            || VirtualScreenLayout.GrayPixel(0, 0, 255) != 29
            || VirtualScreenLayout.GrayPixel(0, 0, 0) != 0
            || VirtualScreenLayout.GrayPixel(255, 255, 255) != 255)
            throw new Exception("Virtual screen grayscale self-test failed");
        foreach (float angle in new[] { 0f, 0.5f, 1.5707964f, 3.1415927f, -1.5707964f })
        {
            float rightX = MathF.Cos(angle), rightZ = MathF.Sin(angle);
            (float x, float z) = VirtualScreenLayout.Forward(rightX * 0.4f, rightZ * 0.4f);
            if (MathF.Abs(x + rightZ) > 0.0001f || MathF.Abs(z - rightX) > 0.0001f
                || MathF.Abs((x * rightX) + (z * rightZ)) > 0.0001f)
                throw new Exception("Virtual screen drum-relative direction self-test failed");
        }
        foreach ((float x, float z) in new[] { (0f, 0f), (float.NaN, 0f), (0f, float.PositiveInfinity) })
        {
            try { _ = VirtualScreenLayout.Forward(x, z); throw new Exception("Invalid drum direction accepted."); }
            catch (InvalidOperationException) { }
        }
        if (Math.Abs((VirtualScreenLayout.Width * VirtualScreenLayout.WorldUnitsPerPixel) - 1.4f) > 0.0001f
            || Math.Abs((VirtualScreenLayout.Height * VirtualScreenLayout.WorldUnitsPerPixel) - 1.6f) > 0.0001f
            || Math.Abs((VirtualScreenLayout.Width * VirtualScreenLayout.WorldUnitsPerPixel * 0.5f) - 0.7f) > 0.0001f
            || Math.Abs((VirtualScreenLayout.Height * VirtualScreenLayout.WorldUnitsPerPixel * 0.5f) - 0.8f) > 0.0001f)
            throw new Exception("Virtual screen physical scale self-test failed");
        if (VirtualScreenLayout.LaneCount != 10 || VirtualScreenLayout.LeftPedalColumn != 2 || VirtualScreenLayout.BassDrumColumn != 5)
            throw new Exception("Virtual screen foot lanes self-test failed");
        if (VirtualScreenLayout.LeftPedalChipX != 663 || VirtualScreenLayout.LeftPedalChipWidth != 55)
            throw new Exception("Virtual screen left-pedal sprite self-test failed");
        int[] fireRows = [1, 2, 4, 5, 6, 7, 9, 0, 8, 3];
        for (int key = 0; key < fireRows.Length; key++)
            if (VirtualScreenLayout.FireRow(key) != fireRows[key])
                throw new Exception("Virtual screen fire row mapping self-test failed");
        if (!VirtualScreenLayout.ShowFeedback(8, false, true, true)
            || !VirtualScreenLayout.ShowFeedback(9, false, true, true)
            || !VirtualScreenLayout.ShowFeedback(1, false, true, true)
            || !VirtualScreenLayout.ShowFeedback(0, false, false, false)
            || VirtualScreenLayout.ShowFeedback(0, false, true, false)
            || VirtualScreenLayout.ShowFeedback(8, true, true, true)
            || VirtualScreenLayout.ShowFeedback(9, true, false, true)
            || VirtualScreenLayout.ShowFeedback(-1, false, true, true))
            throw new Exception("Virtual screen feedback filtering self-test failed");
        if (VirtualScreenLayout.FireRow(-1) != -1 || VirtualScreenLayout.FireRow(10) != -1
            || VirtualScreenLayout.EffectFrame(-1, 50, 12) != -1
            || VirtualScreenLayout.EffectFrame(0, 50, 12) != 0
            || VirtualScreenLayout.EffectFrame(599, 50, 12) != 11
            || VirtualScreenLayout.EffectFrame(600, 50, 12) != -1
            || VirtualScreenLayout.EffectFrame(335, 14, 24) != 23
            || VirtualScreenLayout.EffectFrame(336, 14, 24) != -1)
            throw new Exception("Virtual screen feedback animation self-test failed");
        byte r = 0, g = 0, b = 0, a = 255;
        VirtualScreenLayout.FirePixel(ref r, ref g, ref b, ref a);
        if (a != 0) throw new Exception("Virtual screen fire black transparency self-test failed");
        r = 128; g = 64; b = 0; a = 128;
        VirtualScreenLayout.FirePixel(ref r, ref g, ref b, ref a);
        if (r != 255 || g != 128 || b != 0 || a != 64)
            throw new Exception("Virtual screen fire color and alpha self-test failed");
        for (int key = 0; key < VirtualScreenLayout.PlayableLaneCount; key++)
            if (VirtualScreenLayout.Column(key) != columns[key])
                throw new Exception("Virtual screen lane mapping self-test failed");
        if (VirtualScreenLayout.Column(-1) != -1 || VirtualScreenLayout.Column(10) != -1
            || VirtualScreenLayout.Column(VirtualScreenLayout.LeftPedalKey) != VirtualScreenLayout.LeftPedalColumn
            || VirtualScreenLayout.Column(VirtualScreenLayout.RightPedalKey) != VirtualScreenLayout.BassDrumColumn
            || VirtualScreenLayout.NoteY(1000, 1000) != VirtualScreenLayout.JudgeY
            || VirtualScreenLayout.NoteY(2800, 1000) != VirtualScreenLayout.Height)
            throw new Exception("Virtual screen timing self-test failed");
    }

    private static void RunShowStatsSettingsSelfTest(string settingsPath)
    {
        File.Delete(settingsPath);
        Settings created = Settings.LoadOrCreate(settingsPath);
        if (!new Settings().ShowStats || !created.ShowStats || !Settings.LoadOrCreate(settingsPath).ShowStats
            || !File.ReadAllText(settingsPath).Contains("ShowStats=1"))
            throw new InvalidOperationException("ShowStats defaults must be enabled.");
        foreach ((string value, bool expected) in new[] { ("0", false), ("1", true), ("false", false), ("true", true) })
        {
            string ini = "[SongSelect]\nShowStats=" + value + "\n";
            File.WriteAllText(settingsPath, ini);
            if (Settings.LoadOrCreate(settingsPath).ShowStats != expected || File.ReadAllText(settingsPath) != ini)
                throw new InvalidOperationException("ShowStats parsing must preserve existing settings: " + value);
        }
        File.WriteAllText(settingsPath, "[SongSelect]\n");
        if (!Settings.LoadOrCreate(settingsPath).ShowStats)
            throw new InvalidOperationException("Missing ShowStats must use the default.");
        string stats = SongWheelStatsText.FormatLine("5.20", "AA", Colors.BeginnerDifficulty, "#FFFFFF") + "\n"
            + SongWheelStatsText.FormatLine("10.00", "--", Colors.AdvancedDifficulty, "#FFFFFF");
        if (stats != "<color=#33FF33>5.20</color> <color=#FFFFFF>AA</color>\n"
            + "<color=#FF9900>10.00</color> <color=#FFFFFF>--</color>")
            throw new InvalidOperationException("Song wheel stats must color only the levels and omit difficulty prefixes.");
    }

    private static void RunGrabSettingsSelfTest(string settingsPath)
    {
        File.Delete(settingsPath);
        Settings created = Settings.LoadOrCreate(settingsPath);
        if (!new Settings().GrabWithoutWait || !created.GrabWithoutWait
            || !Settings.LoadOrCreate(settingsPath).GrabWithoutWait
            || !new Settings().GrabWithoutVibration || !created.GrabWithoutVibration
            || !Settings.LoadOrCreate(settingsPath).GrabWithoutVibration
            || !File.ReadAllText(settingsPath).Contains("GrabWithoutWait=1")
            || !File.ReadAllText(settingsPath).Contains("GrabWithoutVibration=1"))
            throw new InvalidOperationException("Grab settings defaults should be enabled");

        foreach (string wait in new[] { "0", "1", "false", "true" })
            foreach (string vibration in new[] { "0", "1", "false", "true" })
            {
                string ini = $"[Game]\nGrabWithoutWait={wait}\nGrabWithoutVibration={vibration}\n";
                File.WriteAllText(settingsPath, ini);
                Settings settings = Settings.LoadOrCreate(settingsPath);
                if (settings.GrabWithoutWait != (wait is "1" or "true")
                    || settings.GrabWithoutVibration != (vibration is "1" or "true")
                    || File.ReadAllText(settingsPath) != ini)
                    throw new InvalidOperationException($"Grab settings parsing/preservation failed for {wait}/{vibration}");
            }

        const string unrelated = "[SongSelect]\nGrabWithoutWait=0\nGrabWithoutVibration=0\n";
        File.WriteAllText(settingsPath, unrelated);
        Settings missing = Settings.LoadOrCreate(settingsPath);
        if (!missing.GrabWithoutWait || !missing.GrabWithoutVibration || File.ReadAllText(settingsPath) != unrelated)
            throw new InvalidOperationException("Missing Game grab settings should use defaults without rewriting the ini");
    }

    private static void RunStoolSettingsSelfTest(string settingsPath)
    {
        File.Delete(settingsPath);
        Settings created = Settings.LoadOrCreate(settingsPath);
        foreach (Settings defaults in new[] { new Settings(), created, Settings.LoadOrCreate(settingsPath) })
            if (defaults.StoolHeight != -0.1f || defaults.StoolOffsetX != 0f || defaults.StoolOffsetZ != -0.3f)
                throw new InvalidOperationException("Vanilla stool default offsets must be X=0, Y=-0.1, Z=-0.3 metres.");
        foreach (string entry in new[] { "StoolHeight=-0.1", "StoolOffsetX=0", "StoolOffsetZ=-0.3" })
            if (!File.ReadAllText(settingsPath).Contains(entry))
                throw new InvalidOperationException("Missing stool INI default: " + entry);

        foreach (string key in new[] { "StoolHeight", "StoolOffsetX", "StoolOffsetZ" })
        {
            foreach ((string value, float expected) in new[] { ("0", 0f), ("-0.1", -0.1f), ("0.25", 0.25f), ("-2", -0.5f), ("2", 0.5f) })
            {
                string ini = "[Game]\n" + key + "=" + value + "\n";
                File.WriteAllText(settingsPath, ini);
                Settings loaded = Settings.LoadOrCreate(settingsPath);
                float actual = key == "StoolHeight" ? loaded.StoolHeight : key == "StoolOffsetX" ? loaded.StoolOffsetX : loaded.StoolOffsetZ;
                if (actual != expected || File.ReadAllText(settingsPath) != ini)
                    throw new InvalidOperationException(key + " parsing/clamping must preserve existing settings: " + value);
            }

            foreach (string value in new[] { "NaN", "Infinity", "-Infinity", "invalid" })
            {
                ExpectInvalidValueReplaced(settingsPath, "Game", key, value);
            }
        }
        File.WriteAllText(settingsPath, "[Game]\nStoolHeight=0\nStoolOffsetX=0.2\nStoolOffsetZ=-0.30\n");
        Settings combined = Settings.LoadOrCreate(settingsPath);
        if (combined.StoolHeight != 0f || combined.StoolOffsetX != 0.2f || combined.StoolOffsetZ != -0.3f)
            throw new InvalidOperationException("Horizontal stool offsets must be independent of height.");
        const string unrelated = "[Game]\nStool=0\nStoolHeigt=0.4\n[SongSelect]\nStoolHeight=0\nStoolOffsetX=0.2\nStoolOffsetZ=0.4\n";
        File.WriteAllText(settingsPath, unrelated);
        Settings missing = Settings.LoadOrCreate(settingsPath);
        if (missing.StoolHeight != -0.1f || missing.StoolOffsetX != 0f || missing.StoolOffsetZ != -0.3f || File.ReadAllText(settingsPath) != unrelated)
            throw new InvalidOperationException("Missing Game.StoolHeight must default without using removed keys or rewriting the ini.");
    }

    private static void RunSpectatorSettingsSelfTest(string settingsPath)
    {
        foreach ((string label, string tag) in new[] {
            ("BASIC", "BSC"), ("advanced", "ADV"), ("EXTREME", "EXT"),
            ("MASTER", "MAS"), ("INSANE", "INS"), ("song_ext", "EXT"),
            ("BSC", "BSC"), ("ADV", "ADV"), ("EXT", "EXT"), ("MAS", "MAS"), ("INS", "INS"),
        })
        {
            CustomSongChart chart = new() { Label = label };
            if (chart.GetDifficultyTag(false) != tag || chart.GetDifficultyTag(true) != tag)
                throw new InvalidOperationException("Spectator chart tag self-test failed: " + label);
        }
        foreach (string label in new[] { null, "", "L3", "chart" })
        {
            CustomSongChart chart = new() { Label = label };
            if (chart.GetDifficultyTag(false) != "BSC" || chart.GetDifficultyTag(true) != "ADV")
                throw new InvalidOperationException("Spectator unlabeled chart tag self-test failed.");
        }
        File.Delete(settingsPath);
        Settings created = Settings.LoadOrCreate(settingsPath);
        foreach (Settings settings in new[] { new Settings(), created, Settings.LoadOrCreate(settingsPath) })
            if (settings.SpectatorCamera != SpectatorCamera.ThirdPerson || !settings.SpectatorOverlay
                || !settings.SpectatorCustomTitle || !settings.SpectatorThirdPersonKeyboardMouseControl
                || settings.SpectatorShowVirtualScreen || settings.SpectatorCinematicGameplay
                || settings.SpectatorWidth != 1024 || settings.SpectatorHeight != 768)
                throw new InvalidOperationException("Spectator defaults self-test failed.");
        string defaults = File.ReadAllText(settingsPath);
        if (!defaults.Contains("[Spectator]") || !defaults.Contains("ThirdPerson=1") || defaults.Contains("Camera=") || !defaults.Contains("Overlay=1")
            || !defaults.Contains("CustomTitle=1") || !defaults.Contains("ShowVirtualScreen=0") || !defaults.Contains("CinematicGameplay=0")
            || !defaults.Contains("CinematicCameraTypes=") || !defaults.Contains("ThirdPersonKeyboardMouseControl=1")
            || !defaults.Contains("Width=1024") || !defaults.Contains("Height=768"))
            throw new InvalidOperationException("Spectator default ini self-test failed.");
        foreach (string value in new[] { "0", "1", "false", "true" })
            foreach (string info in new[] { "0", "1", "false", "true" })
            {
                string ini = $"[Spectator]\nThirdPerson={value}\nOverlay={info}\n";
                File.WriteAllText(settingsPath, ini);
                Settings settings = Settings.LoadOrCreate(settingsPath);
                SpectatorCamera expected = value is "1" or "true" ? SpectatorCamera.ThirdPerson : SpectatorCamera.VR;
                if (settings.SpectatorCamera != expected
                    || settings.SpectatorOverlay != (info is "1" or "true") || File.ReadAllText(settingsPath) != ini)
                    throw new InvalidOperationException("Spectator third-person parsing self-test failed.");
            }
        // Removed legacy key: [Spectator] Camera is no longer read; the default (ThirdPerson) applies.
        foreach (string legacy in new[] { "VR", "vr", "ThirdPerson", "thirdperson" })
        {
            string ini = $"[Spectator]\nCamera={legacy}\n";
            File.WriteAllText(settingsPath, ini);
            if (Settings.LoadOrCreate(settingsPath).SpectatorCamera != SpectatorCamera.ThirdPerson
                || File.ReadAllText(settingsPath) != ini)
                throw new InvalidOperationException("Removed [Spectator] Camera key must be ignored.");
        }
        const string precedenceIni = "[Spectator]\nThirdPerson=0\nCamera=ThirdPerson\n";
        File.WriteAllText(settingsPath, precedenceIni);
        if (Settings.LoadOrCreate(settingsPath).SpectatorCamera != SpectatorCamera.VR)
            throw new InvalidOperationException("Spectator third-person key precedence self-test failed.");
        string missingIni = "[Game]\nCamera=VR\nOverlay=0\n";
        File.WriteAllText(settingsPath, missingIni);
        Settings missing = Settings.LoadOrCreate(settingsPath);
        if (missing.SpectatorCamera != SpectatorCamera.ThirdPerson || !missing.SpectatorOverlay
            || !missing.SpectatorCustomTitle || !missing.SpectatorThirdPersonKeyboardMouseControl
            || missing.SpectatorShowVirtualScreen || missing.SpectatorCinematicGameplay
            || missing.SpectatorWidth != 1024 || missing.SpectatorHeight != 768
            || File.ReadAllText(settingsPath) != missingIni)
            throw new InvalidOperationException("Spectator missing keys self-test failed.");
        foreach (string value in new[] { "0", "1", "false", "true" })
        {
            string controlIni = $"[Spectator]\nThirdPersonKeyboardMouseControl={value}\n";
            File.WriteAllText(settingsPath, controlIni);
            Settings controlSettings = Settings.LoadOrCreate(settingsPath);
            if (controlSettings.SpectatorThirdPersonKeyboardMouseControl != (value is "1" or "true")
                || File.ReadAllText(settingsPath) != controlIni)
                throw new InvalidOperationException("Spectator keyboard/mouse parsing self-test failed.");
        }
        foreach (string value in new[] { "0", "1", "false", "true" })
        {
            string cinematicIni = $"[Spectator]\nCinematicGameplay={value}\n";
            File.WriteAllText(settingsPath, cinematicIni);
            Settings cinematicSettings = Settings.LoadOrCreate(settingsPath);
            if (cinematicSettings.SpectatorCinematicGameplay != (value is "1" or "true")
                || File.ReadAllText(settingsPath) != cinematicIni)
                throw new InvalidOperationException("Spectator cinematic parsing self-test failed.");
        }
        foreach (string value in new[] { "", "  ", "Standard,High, arcup,high", "PlayerFirstPerson", "NpcFirstPerson" })
        {
            string ini = $"[Spectator]\nCinematicCameraTypes={value}\n";
            File.WriteAllText(settingsPath, ini);
            CinematicShot[] types = Settings.LoadOrCreate(settingsPath).SpectatorCinematicCameraTypes;
            if (!CinematicCameraDirector.TryParseTypes(value, out CinematicShot[] expected) || !types.SequenceEqual(expected) || File.ReadAllText(settingsPath) != ini)
                throw new InvalidOperationException("Cinematic camera type parsing failed.");
        }
        foreach (string value in new[] { "unknown", "1", "High,", ",High", "High,,Low" })
        {
            ExpectInvalidValueReplaced(settingsPath, "Spectator", "CinematicCameraTypes", value);
        }
        foreach (string value in new[] { "0", "1", "false", "true" })
        {
            string screenIni = $"[Spectator]\nShowVirtualScreen={value}\n";
            File.WriteAllText(settingsPath, screenIni);
            Settings screenSettings = Settings.LoadOrCreate(settingsPath);
            if (screenSettings.SpectatorShowVirtualScreen != (value is "1" or "true")
                || File.ReadAllText(settingsPath) != screenIni)
                throw new InvalidOperationException("Spectator virtual-screen parsing self-test failed.");
        }
        foreach (string value in new[] { "0", "1", "false", "true" })
        {
            string titleIni = $"[Spectator]\nCustomTitle={value}\n";
            File.WriteAllText(settingsPath, titleIni);
            Settings titleSettings = Settings.LoadOrCreate(settingsPath);
            if (titleSettings.SpectatorCustomTitle != (value is "1" or "true")
                || File.ReadAllText(settingsPath) != titleIni)
                throw new InvalidOperationException("Spectator custom-title parsing self-test failed.");
        }
        const string resolutionIni = "[Spectator]\nWidth=1920\nHeight=1080\n";
        File.WriteAllText(settingsPath, resolutionIni);
        Settings resolution = Settings.LoadOrCreate(settingsPath);
        if (resolution.SpectatorWidth != 1920 || resolution.SpectatorHeight != 1080
            || File.ReadAllText(settingsPath) != resolutionIni)
            throw new InvalidOperationException("Spectator resolution parsing self-test failed.");
        File.WriteAllText(settingsPath, "[Spectator]\nWidth=1\nHeight=99999\n");
        Settings clamped = Settings.LoadOrCreate(settingsPath);
        if (clamped.SpectatorWidth != 320 || clamped.SpectatorHeight != 4320)
            throw new InvalidOperationException("Spectator resolution range self-test failed.");
        // The removed Camera key is ignored entirely, so values it used to reject no longer throw.
        foreach (string invalid in new[] { "FirstPerson", "ThirdPersonCinematic", "2" })
        {
            File.WriteAllText(settingsPath, $"[Spectator]\nCamera={invalid}\n");
            if (Settings.LoadOrCreate(settingsPath).SpectatorCamera != SpectatorCamera.ThirdPerson)
                throw new InvalidOperationException("Removed [Spectator] Camera key must be ignored: " + invalid);
        }
    }

    private static void RunSpectatorCameraControlSelfTest()
    {
        SpectatorCameraControl control = new();
        static bool Near(float actual, float expected)
        {
            return Math.Abs(actual - expected) < 0.0001f;
        }

        control.Update(0, 1, 0.5f, 0, 0, false, false, false);
        if (!Near(control.X, 0) || !Near(control.Z, 1))
            throw new InvalidOperationException("Spectator forward movement failed.");
        control.Update(0, 0, 0, 450, 25, true, true, false);
        if (!Near(control.Yaw, 90) || !Near(control.Pitch, -5) || !Near(control.Y, -0.125f))
            throw new InvalidOperationException("Spectator mouse controls failed.");
        control.Update(0, 0, 0, 0, -50, false, true, false);
        if (!Near(control.Y, 0.125f))
            throw new InvalidOperationException("Spectator downward drag failed.");
        control.Update(0, 1, 0.5f, 0, 0, false, false, false);
        if (!Near(control.X, 1) || !Near(control.Z, 1))
            throw new InvalidOperationException("Spectator heading-relative movement failed.");
        control.Reset();
        control.Update(1, 1, 0.5f, 0, 0, false, false, false);
        if (!Near(MathF.Sqrt((control.X * control.X) + (control.Z * control.Z)), 1))
            throw new InvalidOperationException("Spectator diagonal movement speed failed.");
        control.Update(0, 0, 0, 0, 10000, true, false, false);
        if (!Near(control.Pitch + SpectatorCameraControl.DefaultPitch, -89))
            throw new InvalidOperationException("Spectator pitch clamp failed.");
        control.Update(1, 1, 1, 20, 20, true, true, true);
        if (!Near(control.X, 0) || !Near(control.Y, 0) || !Near(control.Z, 0)
            || !Near(control.Yaw, 0) || !Near(control.Pitch, 0))
            throw new InvalidOperationException("Spectator camera reset failed.");
    }

    private static void RunCinematicCameraSelfTest()
    {
        CinematicCameraDirector director = new(new Random(42));
        HashSet<CinematicShot> seen = [];
        float start = 10f;
        director.Update(true, start, true);
        for (int i = 0; i < 300; i++)
        {
            CinematicShot expected = director.Shot;
            if (expected == CinematicShot.Standard != (i % 2 == 0))
                throw new InvalidOperationException("Cinematic camera did not alternate with the standard view.");
            _ = seen.Add(expected);
            float duration = director.Duration;
            float minimum = CinematicCameraDirector.IsMoving(expected) ? 6f : 3f;
            if (duration < minimum || duration > 15f)
                throw new InvalidOperationException("Cinematic camera delay outside the shot's allowed range.");
            director.Update(true, start + (duration * 0.5f), true);
            if (director.Shot != expected || Math.Abs(director.Progress - 0.5f) > 0.001f)
                throw new InvalidOperationException("Cinematic camera shot progress is incorrect.");
            director.Update(true, start + duration - 0.001f, true);
            if (director.Shot != expected)
                throw new InvalidOperationException("Cinematic camera switched too early.");
            start += duration + 0.001f;
            director.Update(true, start, true);
            if (director.Shot == expected || director.Progress != 0f)
                throw new InvalidOperationException("Cinematic camera did not switch at its deadline.");
        }
        if (seen.Count != 9)
            throw new InvalidOperationException("Cinematic camera did not select all shot types.");
        director.Update(false, start);
        if (director.Shot != CinematicShot.Standard)
            throw new InvalidOperationException("Cinematic camera did not restore the standard view.");
        director.Update(true, start + 100f);
        if (director.Shot != CinematicShot.Standard || director.Progress != 0f)
            throw new InvalidOperationException("Cinematic camera did not restart on the standard view.");
        for (int i = 0; i < 200; i++)
        {
            start += 16f;
            director.Update(true, start + 100f, false);
            if (director.Shot == CinematicShot.NpcFirstPerson)
                throw new InvalidOperationException("Cinematic camera selected an unavailable NPC.");
        }
        foreach (CinematicShot[] allowed in new[] {
            new[] { CinematicShot.High },
            [CinematicShot.ArcUp, CinematicShot.Low],
            [CinematicShot.Standard, CinematicShot.PlayerFirstPerson],
        })
        {
            director.Update(false, start);
            HashSet<CinematicShot> selected = [];
            for (int i = 0; i < 100; i++)
            {
                start += 16f;
                director.Update(true, start, true, allowed);
                if (!allowed.Contains(director.Shot))
                    throw new InvalidOperationException("Cinematic director selected a disallowed shot.");
                _ = selected.Add(director.Shot);
            }
            if (selected.Count != allowed.Length)
                throw new InvalidOperationException("Cinematic director did not select all allowed shots.");
        }
        director.Update(false, start);
        CinematicShot[] npcOnly = [CinematicShot.NpcFirstPerson];
        director.Update(true, start, false, npcOnly);
        if (director.Shot != CinematicShot.Standard)
            throw new InvalidOperationException("Unavailable NPC did not use the safe spectator fallback.");
        director.Update(true, start + 1, true, npcOnly);
        if (director.Shot != CinematicShot.NpcFirstPerson)
            throw new InvalidOperationException("Available NPC shot was not resumed.");
        director.Update(true, start + 2, false, npcOnly);
        if (director.Shot != CinematicShot.Standard)
            throw new InvalidOperationException("Lost NPC did not restore the spectator fallback.");
    }

    private static void RunSongPanelSettingsSelfTest(string settingsPath)
    {
        File.Delete(settingsPath);
        Settings created = Settings.LoadOrCreate(settingsPath);
        foreach (Settings settings in new[] { new Settings(), created, Settings.LoadOrCreate(settingsPath) })
            if (!settings.ShowSongPanelInFrontByDefault)
                throw new InvalidOperationException("ShowSongPanelInFrontByDefault must default to enabled.");
        if (!File.ReadAllText(settingsPath).Contains("ShowSongPanelInFrontByDefault=1"))
            throw new InvalidOperationException("Missing ShowSongPanelInFrontByDefault INI default.");

        foreach (string value in new[] { "1", "true", "yes", "on", "0", "false", "no", "off" })
        {
            string ini = $"[Game]\nShowSongPanelInFrontByDefault={value}\n";
            File.WriteAllText(settingsPath, ini);
            if (Settings.LoadOrCreate(settingsPath).ShowSongPanelInFrontByDefault != (value is "1" or "true" or "yes" or "on")
                || File.ReadAllText(settingsPath) != ini)
                throw new InvalidOperationException("ShowSongPanelInFrontByDefault parsing/INI preservation failed: " + value);
        }
        const string unrelated = "[SongSelect]\nShowSongPanelInFrontByDefault=0\n";
        File.WriteAllText(settingsPath, unrelated);
        if (!Settings.LoadOrCreate(settingsPath).ShowSongPanelInFrontByDefault || File.ReadAllText(settingsPath) != unrelated)
            throw new InvalidOperationException("ShowSongPanelInFrontByDefault must be in [Game] and missing keys must use the default.");
    }

    private static void RunQuitButtonSettingsSelfTest(string settingsPath)
    {
        File.Delete(settingsPath);
        Settings created = Settings.LoadOrCreate(settingsPath);
        if (!new Settings().QuitButton || !created.QuitButton
            || !Settings.LoadOrCreate(settingsPath).QuitButton
            || !File.ReadAllText(settingsPath).Contains("QuitButton=1"))
            throw new InvalidOperationException("Quit button defaults/INI creation self-test failed");
        foreach (string value in new[] { "1", "true", "yes", "on", "0", "false", "no", "off" })
        {
            string ini = $"[Game]\nQuitButton={value}\n";
            File.WriteAllText(settingsPath, ini);
            if (Settings.LoadOrCreate(settingsPath).QuitButton != (value is "1" or "true" or "yes" or "on")
                || File.ReadAllText(settingsPath) != ini)
                throw new InvalidOperationException("Quit button parsing/INI preservation self-test failed");
        }
        File.WriteAllText(settingsPath, "[SongSelect]\nQuitButton=0\n");
        if (!Settings.LoadOrCreate(settingsPath).QuitButton)
            throw new InvalidOperationException("QuitButton must be in [Game]");
    }

    private static void RunFastSlowSettingsSelfTest(string settingsPath)
    {
        File.Delete(settingsPath);
        Settings created = Settings.LoadOrCreate(settingsPath);
        foreach (Settings settings in new[] { new Settings(), created, Settings.LoadOrCreate(settingsPath) })
            if (!settings.DisplayFastSlow || settings.DisplayFastSlowOnPerfects)
                throw new InvalidOperationException("FAST/SLOW defaults self-test failed");
        string defaults = File.ReadAllText(settingsPath);
        if (!defaults.Contains("DisplayFastSlow=1") || !defaults.Contains("DisplayFastSlowOnPerfects=0"))
            throw new InvalidOperationException("FAST/SLOW INI creation self-test failed");

        foreach (string display in new[] { "1", "true", "0", "false" })
            foreach (string perfects in new[] { "1", "true", "0", "false" })
            {
                string ini = $"[Game]\nDisplayFastSlow={display}\nDisplayFastSlowOnPerfects={perfects}\n";
                File.WriteAllText(settingsPath, ini);
                Settings settings = Settings.LoadOrCreate(settingsPath);
                if (settings.DisplayFastSlow != (display is "1" or "true")
                    || settings.DisplayFastSlowOnPerfects != (perfects is "1" or "true")
                    || File.ReadAllText(settingsPath) != ini)
                    throw new InvalidOperationException("FAST/SLOW parsing/INI preservation self-test failed");
            }
        File.WriteAllText(settingsPath, "[SongSelect]\nDisplayFastSlow=0\nDisplayFastSlowOnPerfects=1\n");
        Settings missing = Settings.LoadOrCreate(settingsPath);
        if (!missing.DisplayFastSlow || missing.DisplayFastSlowOnPerfects)
            throw new InvalidOperationException("FAST/SLOW settings must be in [Game]");
    }

    private static void RunResultMenuSettingsSelfTest(string settingsPath)
    {
        File.Delete(settingsPath);
        Settings created = Settings.LoadOrCreate(settingsPath);
        if (!new Settings().MoveResultMenuToTheSide || !created.MoveResultMenuToTheSide
            || !Settings.LoadOrCreate(settingsPath).MoveResultMenuToTheSide
            || !File.ReadAllText(settingsPath).Contains("MoveResultMenuToTheSide=1")
            || File.ReadAllText(settingsPath).Contains("DisplayResultMenuOnSide="))
            throw new InvalidOperationException("Result menu side offset defaults/INI creation self-test failed");

        foreach (string value in new[] { "1", "true", "yes", "on", "0", "false", "no", "off" })
        {
            string ini = $"[Game]\nMoveResultMenuToTheSide={value}\n";
            File.WriteAllText(settingsPath, ini);
            if (Settings.LoadOrCreate(settingsPath).MoveResultMenuToTheSide != (value is "1" or "true" or "yes" or "on")
                || File.ReadAllText(settingsPath) != ini)
                throw new InvalidOperationException($"Result menu side offset parsing/INI preservation self-test failed: {value}");
        }

        foreach (string value in new[] { "0", "invalid" })
        {
            string ini = $"[Game]\nDisplayResultMenuOnSide={value}\n";
            File.WriteAllText(settingsPath, ini);
            if (!Settings.LoadOrCreate(settingsPath).MoveResultMenuToTheSide || File.ReadAllText(settingsPath) != ini)
                throw new InvalidOperationException("Obsolete result menu setting must be ignored.");
        }
        foreach ((string current, string legacy) in new[] { ("0", "1"), ("1", "0") })
        {
            string ini = $"[Game]\nMoveResultMenuToTheSide={current}\nDisplayResultMenuOnSide={legacy}\n";
            File.WriteAllText(settingsPath, ini);
            if (Settings.LoadOrCreate(settingsPath).MoveResultMenuToTheSide != (current == "1")
                || File.ReadAllText(settingsPath) != ini)
                throw new InvalidOperationException("Current result menu setting should take precedence over the legacy key");
        }

        const string unrelated = "[SongSelect]\nMoveResultMenuToTheSide=0\nDisplayResultMenuOnSide=0\n";
        File.WriteAllText(settingsPath, unrelated);
        if (!Settings.LoadOrCreate(settingsPath).MoveResultMenuToTheSide || File.ReadAllText(settingsPath) != unrelated)
            throw new InvalidOperationException("Missing Game.MoveResultMenuToTheSide should use the default");
    }

    private static void RunResultDifficultySettingsSelfTest(string settingsPath)
    {
        File.Delete(settingsPath);
        Settings created = Settings.LoadOrCreate(settingsPath);
        if (!new Settings().ShowDifficultyOnResultScreen || !created.ShowDifficultyOnResultScreen
            || !Settings.LoadOrCreate(settingsPath).ShowDifficultyOnResultScreen
            || !File.ReadAllText(settingsPath).Contains("ShowDifficultyOnResultScreen=1"))
            throw new InvalidOperationException("Result difficulty defaults/INI creation self-test failed");

        foreach (string value in new[] { "1", "true", "0", "false" })
        {
            string ini = $"[Game]\nShowDifficultyOnResultScreen={value}\n";
            File.WriteAllText(settingsPath, ini);
            if (Settings.LoadOrCreate(settingsPath).ShowDifficultyOnResultScreen != (value is "1" or "true")
                || File.ReadAllText(settingsPath) != ini)
                throw new InvalidOperationException("Result difficulty parsing/INI preservation self-test failed: " + value);
        }

        const string unrelated = "[SongSelect]\nShowDifficultyOnResultScreen=0\n";
        File.WriteAllText(settingsPath, unrelated);
        if (!Settings.LoadOrCreate(settingsPath).ShowDifficultyOnResultScreen || File.ReadAllText(settingsPath) != unrelated)
            throw new InvalidOperationException("Missing Game.ShowDifficultyOnResultScreen should use the default");
    }

    private static void RunModSettingsIniSaveSelfTest()
    {
        string path = Path.Combine(Path.GetTempPath(), "beatarenhax-mod-menu-selftest-" + Guid.NewGuid().ToString("N") + ".ini");
        const string original = "; preserve this comment\n[CustomSongs]\n; keep the path setting\nPath=D:\\Songs\nLoadVideos=1\n\n[Game]\nPlayerName=Tester\n[Other]\nKeep=unchanged\n";
        try
        {
            File.WriteAllText(path, original);
            IniEditor.SetValues(path,
            [
                ("CustomSongs", "LoadVideos", "0"),
                ("CustomSongs", "CenterVideoDim", "0.25"),
                ("Game", "ForceQuitOnSignal", "0"),
            ]);

            string updated = File.ReadAllText(path);
            Settings parsed = Settings.LoadOrCreate(path);
            if (!updated.Contains("; preserve this comment") || !updated.Contains("; keep the path setting")
                || !updated.Contains("Path=D:\\Songs") || !updated.Contains("[Other]\nKeep=unchanged")
                || parsed.LoadVideos || Math.Abs(parsed.CenterVideoDim - 0.25f) > 0.0001f
                || parsed.ForceQuitOnSignal || parsed.PlayerName != "Tester")
                throw new InvalidOperationException("Mod settings ini save self-test failed");
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static void RunPedalEnableSettingsSelfTest(string settingsPath)
    {
        File.Delete(settingsPath);
        Settings created = Settings.LoadOrCreate(settingsPath);
        foreach (Settings settings in new[] { new Settings(), created, Settings.LoadOrCreate(settingsPath) })
            if (!settings.LeftPedalEnable || !settings.RightPedalEnable)
                throw new InvalidOperationException("Pedal enable keys must default to enabled.");
        string defaults = File.ReadAllText(settingsPath);
        if (!defaults.Contains("LeftPedalEnable=1") || !defaults.Contains("RightPedalEnable=1"))
            throw new InvalidOperationException("Missing pedal enable INI defaults.");

        foreach (string value in new[] { "1", "true", "yes", "on", "0", "false", "no", "off" })
        {
            bool expected = value is "1" or "true" or "yes" or "on";
            string ini = $"[Pedals]\nLeftPedalEnable={value}\nRightPedalEnable={value}\n";
            File.WriteAllText(settingsPath, ini);
            Settings settings = Settings.LoadOrCreate(settingsPath);
            if (settings.LeftPedalEnable != expected || settings.RightPedalEnable != expected
                || File.ReadAllText(settingsPath) != ini)
                throw new InvalidOperationException("Pedal enable parsing/INI preservation failed: " + value);
        }

        // A disabled pedal is inactive; an enabled one needs a binding to be played.
        File.WriteAllText(settingsPath, "[Pedals]\nLeftPedalKey=left\nRightPedalMIDI=36\n");
        Settings bound = Settings.LoadOrCreate(settingsPath);
        if (!bound.LeftPedalActive || !bound.RightPedalActive)
            throw new InvalidOperationException("Enabled and bound pedals must be active.");
        IniEditor.SetValues(settingsPath, [("Pedals", "RightPedalEnable", "0")]);
        Settings saved = Settings.LoadOrCreate(settingsPath);
        if (saved.RightPedalEnable || saved.RightPedalActive || !saved.LeftPedalActive)
            throw new InvalidOperationException("Saving a pedal On/Off switch failed.");
        File.WriteAllText(settingsPath, "[Game]\nLeftPedalEnable=0\nRightPedalEnable=0\n");
        if (!Settings.LoadOrCreate(settingsPath).LeftPedalEnable
            || !Settings.LoadOrCreate(settingsPath).RightPedalEnable)
            throw new InvalidOperationException("Pedal enable keys must live in [Pedals].");
    }

    private static void RunLaunchOptionsSelfTest()
    {
        static void Expect(string args, float volume, bool background, bool error)
        {
            LaunchOptions options = LaunchOptions.Parse(args.Split(' '));
            if (options.Volume != volume || options.DoNotFocusWindow != background || (options.Errors.Count > 0) != error)
                throw new InvalidOperationException($"Launch options self-test failed: '{args}' -> {options.Volume}, {options.DoNotFocusWindow}, {string.Join(' ', options.Errors)}");
        }
        Expect("beatarena.exe", 1f, false, false);
        Expect("beatarena.exe --volume 0 --do-not-focus-window", 0f, true, false);
        Expect("beatarena.exe --do-not-focus-window --volume=0.25", 0.25f, true, false);
        Expect("beatarena.exe --volume 0,5", 1f, false, true);
        Expect("beatarena.exe --volume 50", 1f, false, true);
        Expect("beatarena.exe --volume NaN", 1f, false, true);
        Expect("beatarena.exe --volume", 1f, false, true);
        Expect("beatarena.exe --volume --do-not-focus-window", 1f, true, true);
    }

    private static void RunDemoLaunchOptionsSelfTest()
    {
        static void Require(bool condition, string what)
        {
            if (!condition) throw new InvalidOperationException("Demo launch options self-test failed: " + what);
        }

        LaunchOptions none = LaunchOptions.Parse(["beatarena.exe", "--enable-console", "false"]);
        Require(none.Scene == LaunchScene.None && none.Song == "" && none.Difficulty == null && none.HitOffsetMs == null
            && none.PlayerPose == null && none.CameraPose == null && none.ScreenshotPath == null && !none.QuitAfterScreenshot
            && none.SettingOverrides.Count == 0 && none.Errors.Count == 0, "no flags");

        LaunchOptions lobby = LaunchOptions.Parse(["x", "--scene", "lobby", "--state=song_wheel", "--song", "Some folder",
            "--difficulty", "3", "--setting", "VirtualScreen.Enable=0", "--setting=VirtualScreen.Path=C:\\a=b.c",
            "--screenshot", "a b.png", "--screenshot-at", "1,2.5", "--quit-after-screenshot"]);
        Require(lobby.Scene == LaunchScene.Lobby && lobby.State == LobbyState.SongWheel && lobby.Song == "Some folder"
            && lobby.Difficulty == 3 && lobby.ScreenshotPath == "a b.png" && lobby.ScreenshotTimes.SequenceEqual([1f, 2.5f])
            && lobby.QuitAfterScreenshot && lobby.Errors.Count == 0, "lobby flags");
        Require(lobby.SettingOverrides.SequenceEqual([("VirtualScreen", "Enable", "0"), ("VirtualScreen", "Path", "C:\\a=b.c")]), "setting overrides");

        LaunchOptions play = LaunchOptions.Parse(["x", "--scene", "performance", "--hit-offset", "-100",
            "--player-pose", "0,1.2,-0.1,0,15", "--camera", "0,0.3,-1.5,0,8,60"]);
        Require(play.Scene == LaunchScene.Performance && play.HitOffsetMs == -100 && play.PlayerPose[4] == 15f
            && play.CameraPose[2] == -1.5f && play.Errors.Count == 0, "performance flags");

        foreach (string invalid in new[] { "--scene=moon", "--state=", "--difficulty=4", "--difficulty=-1", "--setting=Enable=1",
            "--setting=A.=1", "--hit-offset=161", "--player-pose=1,2,3", "--player-pose=1,2,3,4,x", "--camera=0,0,0,0,0,0",
            "--screenshot=a.jpg", "--screenshot-at=1,,2" })
            Require(LaunchOptions.Parse(["x", invalid]).Errors.Count == 1, invalid);
    }

    // Overrides replace ini values for one session: they are never written, not even when they are invalid.
    private static void RunSettingOverridesSelfTest(string settingsPath)
    {
        const string ini = "[VirtualScreen]\nEnable=1\nScale=2\n[Game]\nPlayerName=Someone\n[CustomAvatars]\nPlayer=a.vrm\n";
        File.WriteAllText(settingsPath, ini);
        Settings settings = Settings.LoadOrCreate(settingsPath, [("VirtualScreen", "Enable", "0"), ("virtualscreen", "scale", "abc"),
            ("Game", "PlayerName", "Demo"), ("CustomAvatars", "Player", ""), ("VirtualScreen", "Enabel", "1")]);
        if (settings.VirtualScreenEnable || settings.VirtualScreenScale != 1f || settings.PlayerName != "Demo" || settings.CustomAvatarPlayer != "")
            throw new InvalidOperationException("Setting overrides were not applied.");
        if (settings.Warnings.Count != 2)
            throw new InvalidOperationException("Expected a warning for the unknown key and one for the invalid value: " + string.Join(" | ", settings.Warnings));
        if (File.ReadAllText(settingsPath) != ini) throw new InvalidOperationException("Setting overrides were written to the ini.");

        File.Delete(settingsPath);
        if (Settings.LoadOrCreate(settingsPath, [("Spectator", "Width", "1920")]).SpectatorWidth != 1920
            || File.ReadAllText(settingsPath) != Settings.DefaultIni)
            throw new InvalidOperationException("Setting overrides failed with a new ini.");
    }

    private static void RunJudgeFlashSelfTest()
    {
        static void Expect(JudgeFlash flash, float now, string expected)
        {
            if (flash.TextAt(now) != expected) throw new InvalidOperationException($"Judge flash at {now}: '{flash.TextAt(now)}' instead of '{expected}'.");
        }
        JudgeFlash flash = new();
        Expect(flash, 10f, "");
        // Nothing was shown, so the first judge appears at once.
        flash.Hit("PERFECT", 10f);
        Expect(flash, 10f, "PERFECT");
        Expect(flash, 10.49f, "PERFECT");
        Expect(flash, 10.51f, "");
        // The same judge again is blank first, then shown for the full time.
        flash.Hit("PERFECT", 11f);
        flash.Hit("PERFECT", 11.2f);
        Expect(flash, 11.21f, "");
        Expect(flash, 11.24f, "");
        Expect(flash, 11.26f, "PERFECT");
        Expect(flash, 11.74f, "PERFECT");
        Expect(flash, 11.76f, "");
        // Hits closer together than the blank: the latest one still gets shown.
        flash.Hit("GOOD", 12f);
        flash.Hit("BAD", 12.1f);
        flash.Hit("MISS", 12.13f);
        Expect(flash, 12.14f, "");
        Expect(flash, 12.16f, "MISS");
        flash.Clear();
        Expect(flash, 12.16f, "");
    }

    private static void RegisterNewSettingsTests()
    {
        Check("Judge flash", RunJudgeFlashSelfTest);
        Check("Launch options", RunLaunchOptionsSelfTest);
        Check("Demo launch options", RunDemoLaunchOptionsSelfTest);
        Check("Setting overrides", RunSettingOverridesSelfTest);
        Check("Default ini parses to the field defaults", RunDefaultIniMatchesFieldsSelfTest);
        Check("Default ini text", RunDefaultIniTextSelfTest);
        Check("Chart, audio and performance key parsing", RunMiscKeyParsingSelfTest);
        Check("Removed legacy keys are ignored", RunRemovedLegacyKeysSelfTest);
        Check("Empty float values use their defaults", RunEmptyFloatSelfTest);
        Check("Invalid values are replaced by their defaults", RunInvalidValueSelfTest);
        Check("Mod menu saves values containing ';' literally", RunModSettingsLiteralSemicolonSelfTest);
        Check("Pedal enable settings", RunPedalEnableSettingsSelfTest);
    }

    // Covers: every Settings field parsed from DefaultIni equals the value of a fresh Settings, so the
    // three surfaces (field default, DefaultIni, parser) agree.
    private static void RunDefaultIniMatchesFieldsSelfTest(string settingsPath)
    {
        File.WriteAllText(settingsPath, Settings.DefaultIni);
        Settings parsed = Settings.LoadOrCreate(settingsPath);
        Settings fresh = new();
        List<string> mismatches = [];
        foreach (System.Reflection.FieldInfo field in typeof(Settings).GetFields(
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
        {
            object a = field.GetValue(fresh), b = field.GetValue(parsed);
            bool equal = (a, b) switch
            {
                (Array x, Array y) => x.Cast<object>().SequenceEqual(y.Cast<object>()),
                (PedalBinding x, PedalBinding y) => x.Key == y.Key && x.Button == y.Button && x.MIDI == y.MIDI,
                _ => Equals(a, b),
            };
            if (!equal) mismatches.Add($"{field.Name}: field={a}, DefaultIni={b}");
        }
        if (mismatches.Count > 0)
            throw new InvalidOperationException("DefaultIni disagrees with field defaults: " + string.Join("; ", mismatches));
    }

    private static void RunDefaultIniTextSelfTest()
    {
        string ini = Settings.DefaultIni;
        foreach (string expected in new[] { "F1, F2, ..., F15", "RideOnRightCymbal=1", "MinimumTimeBeforeFirstNoteMs=2500", "[Audio]" })
            if (!ini.Contains(expected)) throw new InvalidOperationException("DefaultIni is missing: " + expected);
        foreach (string unexpected in new[] { "SongWheelTouchSelectTimeMs=300", "..., F12", "=true", "=false", "CasualMinNoteGapMs", "CasualOnlyEighthNotes", "Camera=" })
            if (ini.Contains(unexpected)) throw new InvalidOperationException("DefaultIni still contains: " + unexpected);
    }

    // Covers: parsing and clamping of RideOnRightCymbal, MinimumTimeBeforeFirstNoteMs, FirstSongId,
    // AudioLatencyMs, LazySongWheel and PlayerInfo*, each in its own section.
    private static void RunMiscKeyParsingSelfTest(string settingsPath)
    {
        Settings defaults = new();
        if (!defaults.RideOnRightCymbal || defaults.MinimumTimeBeforeFirstNoteMs != 2500 || defaults.FirstSongId != 5000
            || defaults.AudioLatencyMs != 40 || !defaults.LazySongWheel || !defaults.PlayerInfoOnlyPlayedCustomSongs
            || defaults.PlayerInfoHideCustomSongs)
            throw new InvalidOperationException("Unexpected field defaults.");

        Settings Load(string ini)
        {
            File.WriteAllText(settingsPath, ini);
            Settings loaded = Settings.LoadOrCreate(settingsPath);
            return File.ReadAllText(settingsPath) != ini ? throw new InvalidOperationException("Loading rewrote the ini.") : loaded;
        }

        foreach ((string value, bool expected) in new[] { ("0", false), ("1", true), ("false", false), ("true", true) })
        {
            Settings s = Load($"[CustomSongs]\nRideOnRightCymbal={value}\n[Performance]\nLazySongWheel={value}\n"
                + $"PlayerInfoOnlyPlayedCustomSongs={value}\nPlayerInfoHideCustomSongs={value}\n");
            if (s.RideOnRightCymbal != expected || s.LazySongWheel != expected
                || s.PlayerInfoOnlyPlayedCustomSongs != expected || s.PlayerInfoHideCustomSongs != expected)
                throw new InvalidOperationException("Boolean parsing failed for " + value);
        }
        // The keys only count in their own section.
        Settings misplaced = Load("[Game]\nRideOnRightCymbal=0\nLazySongWheel=0\nPlayerInfoHideCustomSongs=1\n"
            + "[SongSelect]\nPlayerInfoOnlyPlayedCustomSongs=0\n[CustomSongs]\nAudioLatencyMs=100\n");
        if (!misplaced.RideOnRightCymbal || !misplaced.LazySongWheel || misplaced.PlayerInfoHideCustomSongs
            || !misplaced.PlayerInfoOnlyPlayedCustomSongs || misplaced.AudioLatencyMs != 40)
            throw new InvalidOperationException("A key outside its section was honored.");

        foreach ((string value, int expected) in new[] { ("0", 0), ("5000", 5000), ("-5", 0), ("20000", 10000) })
            if (Load($"[CustomSongs]\nMinimumTimeBeforeFirstNoteMs={value}\n").MinimumTimeBeforeFirstNoteMs != expected)
                throw new InvalidOperationException("MinimumTimeBeforeFirstNoteMs parsing/clamping failed for " + value);
        foreach ((string value, int expected) in new[] { ("6000", 6000), ("50", 100), ("9999", 7000) })
            if (Load($"[CustomSongs]\nFirstSongId={value}\n").FirstSongId != expected)
                throw new InvalidOperationException("FirstSongId parsing/clamping failed for " + value);
        foreach ((string value, int expected) in new[] { ("100", 100), ("5", 10), ("999", 300) })
            if (Load($"[Audio]\nAudioLatencyMs={value}\n").AudioLatencyMs != expected)
                throw new InvalidOperationException("AudioLatencyMs parsing/clamping failed for " + value);

        // MinimumTimeBeforeFirstNoteMs drives the lead-in: a chart starting at once gets empty measures.
        DtxChart chart = new() { Directory = Path.GetTempPath(), MaxMeasure = 1, Bpm = 120 };
        chart.Chips.Add(new DtxChip { Measure = 0, Frac = 0, Channel = 0x12, Value = 1 });
        foreach (int leadIn in new[] { 2500, 6000 })
        {
            double first = new ChartConverter(new Settings { MinimumTimeBeforeFirstNoteMs = leadIn }, _ => 0)
                .Prepare(chart, false).Notes[0].TimeMs;
            if (first < leadIn) throw new InvalidOperationException($"First note at {first} ms with a {leadIn} ms lead-in.");
        }
        // RideOnRightCymbal decides whether the ride is playable.
        chart.Chips[0].Channel = 0x19;
        if (!new ChartConverter(new Settings { RideOnRightCymbal = true }, _ => 0).Prepare(chart, false).Notes[0].Playable
            || new ChartConverter(new Settings { RideOnRightCymbal = false }, _ => 0).Prepare(chart, false).Notes[0].Playable)
            throw new InvalidOperationException("RideOnRightCymbal did not control the ride lane.");
    }

    // Covers: the removed legacy keys CasualMinNoteGapMs, CasualOnlyEighthNotes and [Spectator] Camera
    // are no longer honored, never throw, and are left in the ini untouched.
    private static void RunRemovedLegacyKeysSelfTest(string settingsPath)
    {
        foreach (string camera in new[] { "VR", "ThirdPerson", "FirstPerson", "" })
        {
            string ini = $"[CustomSongs]\nCasualMinNoteGapMs=321\nCasualOnlyEighthNotes=1\n[Spectator]\nCamera={camera}\n";
            File.WriteAllText(settingsPath, ini);
            Settings s = Settings.LoadOrCreate(settingsPath);
            if (s.BeginnerMinNoteGapMs != 0 || s.BeginnerOnlyEightNotes || s.SpectatorCamera != SpectatorCamera.ThirdPerson
                || File.ReadAllText(settingsPath) != ini)
                throw new InvalidOperationException("A removed legacy key was honored (Camera=" + camera + ").");
        }
        File.WriteAllText(settingsPath, "[Spectator]\nThirdPerson=0\nCamera=ThirdPerson\n");
        if (Settings.LoadOrCreate(settingsPath).SpectatorCamera != SpectatorCamera.VR)
            throw new InvalidOperationException("ThirdPerson=0 must win over the removed Camera key.");
    }

    private static readonly (string Section, string Key, Func<Settings, float> Field)[] FloatKeys =
    [
        ("CustomSongs", "CenterVideoDim", s => s.CenterVideoDim),
        ("Game", "GameplayPanelOpacity", s => s.GameplayPanelOpacity),
        ("Game", "StoolHeight", s => s.StoolHeight),
        ("Game", "StoolOffsetX", s => s.StoolOffsetX),
        ("Game", "StoolOffsetZ", s => s.StoolOffsetZ),
        ("Audio", "MasterVolume", s => s.MasterVolume),
        ("Audio", "BgmVolume", s => s.BgmVolume),
        ("Audio", "DrumVolume", s => s.DrumVolume),
        ("VirtualScreen", "Scale", s => s.VirtualScreenScale),
        ("VirtualScreen", "OffsetY", s => s.VirtualScreenOffsetY),
        ("VirtualScreen", "DistanceScale", s => s.VirtualScreenDistanceScale),
        ("VirtualScreen", "BackgroundOpacity", s => s.VirtualScreenBackgroundOpacity),
        ("SongSelect", "SongWheelRadiusScale", s => s.SongWheelRadiusScale),
        ("SongSelect", "SongWheelDistanceScale", s => s.SongWheelDistanceScale),
        ("SongSelect", "SongWheelForwardArc", s => s.SongWheelForwardArc),
    ];

    // Covers: an empty float value (e.g. "CenterVideoDim=") falls back to the field default instead of throwing.
    private static void RunEmptyFloatSelfTest(string settingsPath)
    {
        Settings defaults = new();
        foreach ((string section, string key, Func<Settings, float> field) in FloatKeys)
        {
            File.WriteAllText(settingsPath, $"[{section}]\n{key}=\n");
            float actual = field(Settings.LoadOrCreate(settingsPath));
            if (actual != field(defaults))
                throw new InvalidOperationException($"Empty [{section}] {key} gave {actual}, expected {field(defaults)}.");
        }
        File.WriteAllText(settingsPath, "[Game]\nStoolHeight=\n");
        if (Settings.LoadOrCreate(settingsPath).StoolHeight != -0.1f)
            throw new InvalidOperationException("Empty StoolHeight must give -0.1.");
    }

    // Loads an ini holding one invalid value: the field keeps its default, a warning names the key, and the ini has
    // the old line commented out with the default under it. The repaired ini then loads without a warning.
    private static void ExpectInvalidValueReplaced(string settingsPath, string section, string key, string value)
    {
        string defaults = Settings.DefaultIni.ReplaceLineEndings("\n");
        string line = defaults[defaults.IndexOf($"[{section}]", StringComparison.Ordinal)..].Split('\n')
            .First(text => text.StartsWith(key + "=", StringComparison.Ordinal));
        File.WriteAllText(settingsPath, $"; mine\n[{section}]\n{key}={value}\n\n[Other]\n{key}={value}\n");
        Settings loaded = Settings.LoadOrCreate(settingsPath);
        string repaired = File.ReadAllText(settingsPath);
        if (loaded.Warnings.Count != 1 || !loaded.Warnings[0].Contains($"[{section}] {key}={value}"))
            throw new InvalidOperationException($"[{section}] {key}={value} was accepted: {string.Join("; ", loaded.Warnings)}");
        if (repaired != $"; mine\n[{section}]\n; {key}={value}\n{line}\n\n[Other]\n{key}={value}\n")
            throw new InvalidOperationException($"[{section}] {key}={value} was not replaced correctly:\n{repaired}");
        if (Settings.LoadOrCreate(settingsPath).Warnings.Count != 0)
            throw new InvalidOperationException($"[{section}] {key}={value}: the repaired ini still has a warning.");
        loaded.Warnings.Clear();
        if (DescribeFields(loaded) != DescribeFields(new Settings()))
            throw new InvalidOperationException($"[{section}] {key}={value} did not fall back to the default.");
    }

    private static string DescribeFields(Settings settings) => System.Text.Json.JsonSerializer.Serialize(settings,
        new System.Text.Json.JsonSerializerOptions { IncludeFields = true });

    private static void RunInvalidValueSelfTest(string settingsPath)
    {
        foreach ((string section, string key, _) in FloatKeys)
            foreach (string value in new[] { "NaN", "Infinity", "-Infinity", "garbage", "0,75" })
                ExpectInvalidValueReplaced(settingsPath, section, key, value);
        foreach ((string section, string key) in new[] { ("CustomSongs", "FirstSongId"), ("Audio", "AudioOffsetMs"), ("Spectator", "Width") })
            foreach (string value in new[] { "1.5", "600ms", "garbage" })
                ExpectInvalidValueReplaced(settingsPath, section, key, value);
        foreach ((string section, string key) in new[] { ("Game", "QuitButton"), ("VirtualScreen", "Enable"), ("Pedals", "LeftPedalEnable") })
            ExpectInvalidValueReplaced(settingsPath, section, key, "maybe");

        // One bad value does not affect the others.
        File.WriteAllText(settingsPath, "[CustomSongs]\r\nPath=D:\\Songs\r\nCenterVideoDim=0,75\r\n[Game]\r\nQuitButton=0");
        Settings mixed = Settings.LoadOrCreate(settingsPath);
        if (mixed.SongPath != "D:\\Songs" || mixed.CenterVideoDim != 0.75f || mixed.QuitButton
            || File.ReadAllText(settingsPath) != "[CustomSongs]\r\nPath=D:\\Songs\r\n; CenterVideoDim=0,75\r\nCenterVideoDim=0.75\r\n[Game]\r\nQuitButton=0")
            throw new InvalidOperationException("An invalid value must only affect its own key.");

        // A read-only ini is left alone, and the defaults still apply.
        File.WriteAllText(settingsPath, "[Audio]\nMasterVolume=loud\n");
        File.SetAttributes(settingsPath, FileAttributes.ReadOnly);
        try
        {
            Settings locked = Settings.LoadOrCreate(settingsPath);
            if (locked.MasterVolume != 1f || locked.Warnings.Count != 2 || File.ReadAllText(settingsPath) != "[Audio]\nMasterVolume=loud\n")
                throw new InvalidOperationException("A read-only ini must not stop the settings from loading.");
        }
        finally { File.SetAttributes(settingsPath, FileAttributes.Normal); }

        File.WriteAllText(settingsPath, "[Audio]\nMasterVolume=9\nBgmVolume=-1\n[SongSelect]\nSongWheelForwardArc=10\n");
        Settings clamped = Settings.LoadOrCreate(settingsPath);
        if (clamped.MasterVolume != 4f || clamped.BgmVolume != 0f || clamped.SongWheelForwardArc != 30f)
            throw new InvalidOperationException("Valid float values were not clamped.");
    }

    // Covers: IniEditor.SetValues writes values verbatim; ';' is not treated as an inline comment.
    private static void RunModSettingsLiteralSemicolonSelfTest(string settingsPath)
    {
        File.WriteAllText(settingsPath, "[Game]\nPlayerName=old\n");
        IniEditor.SetValues(settingsPath, [("Game", "PlayerName", "a;b #c")]);
        string text = File.ReadAllText(settingsPath);
        if (!text.Contains("PlayerName=a;b #c") || Settings.LoadOrCreate(settingsPath).PlayerName != "a;b #c")
            throw new InvalidOperationException("A value containing ';' was not saved literally: " + text);
    }
}
