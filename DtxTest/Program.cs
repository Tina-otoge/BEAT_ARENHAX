using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BeatArenhax;
using BeatArenhax.CustomSongs;
using BeatArenhax.DTX;

namespace BeatArenhax
{
    internal static class BuildInfo
    {
        public const string Version = "test";
    }
}

// Standalone test runner. Commands:
//   selftest                      run every self-test; exit code 0 only when all checks pass
//   audio-check <file|folder>     verify WAV/XA decoding
//   fbx-<command> <file>          FBX/avatar diagnostics (see Diagnostics.cs)
//   <songRoot> [outDir] [mode]    scan and convert a song library (modes: convert, folders, play)
internal partial class Program
{
    private static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "selftest") return RunSelfTest();
        if (args.Length == 2 && args[0] == "audio-check") return AudioDecoderTests.VerifyFolder(args[1]);
        if (args.Length == 2 && FbxCommands.TryGetValue(args[0], out Func<string, int> command)) return command(args[1]);
        if (args.Length == 0)
        {
            Console.Error.WriteLine("Usage: DtxTest selftest | audio-check <path> | fbx-<command> <file> | <songRoot> [outDir] [convert|folders|play] [folder]");
            Console.Error.WriteLine("FBX commands: " + string.Join(", ", FbxCommands.Keys));
            return 2;
        }
        return RunLibrary(args);
    }

    // ---- runner ----

    private static readonly List<(string Name, Exception Error)> Failures = [];
    private static int _checkCount;

    // Runs one test, recording a failure instead of stopping, so every failure is reported.
    private static void Check(string name, Action test)
    {
        _checkCount++;
        try
        {
            test();
            Console.WriteLine("[pass] " + name);
        }
        catch (Exception e)
        {
            Failures.Add((name, e));
            Console.WriteLine("[FAIL] " + name + ": " + e.Message);
        }
    }

    // A test that needs a settings ini gets its own fresh temp path (the file does not exist yet).
    private static void Check(string name, Action<string> testWithIni)
    {
        string ini = TempPath("beatarenhax-settings-selftest-", ".ini");
        try { Check(name, () => testWithIni(ini)); }
        finally { TryDelete(ini); }
    }

    private static string TempPath(string prefix, string extension) =>
        Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N") + extension);

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static int RunSelfTest()
    {
        Check("Partner replay loop timing", RunReplayLoopSelfTest);
        Check("Automatic-lane priority", RunAutomaticLanePrioritySelfTest);
        Check("DTX parser and conversion", RunDtxCoreSelfTest);
        Check("ForceQuitOnSignal default and opt-out", RunForceQuitSelfTest);
        Check("Mod settings ini save", RunModSettingsIniSaveSelfTest);
        Check("Difficulty settings, selection and conversion", RunDifficultySelfTest);
        Check("Custom chart selection", RunCustomChartSelectionSelfTest);
        Check("Custom score store", RunCustomScoreStoreSelfTest);
        Check("Line endings of DTX and def files", RunLineEndingsSelfTest);
        Check("Corrupt custom score file", RunCorruptScoreFileSelfTest);
        Check("Decimal notation", ini =>
        {
            string chart = TempPath("beatarenhax-dtx-selftest-", ".dtx");
            try { RunDecimalNotationSelfTest(ini, chart); }
            finally { TryDelete(chart); }
        });
        Check("Stool settings", RunStoolSettingsSelfTest);
        Check("Grab settings", RunGrabSettingsSelfTest);
        Check("Song panel settings", RunSongPanelSettingsSelfTest);
        Check("Quit button settings", RunQuitButtonSettingsSelfTest);
        Check("Result menu settings", RunResultMenuSettingsSelfTest);
        Check("Result difficulty settings", RunResultDifficultySettingsSelfTest);
        Check("FAST/SLOW settings", RunFastSlowSettingsSelfTest);
        Check("Virtual screen", RunVirtualScreenSelfTest);
        Check("Pedals", RunPedalSelfTest);
        Check("Spectator settings", RunSpectatorSettingsSelfTest);
        Check("Spectator camera control", RunSpectatorCameraControlSelfTest);
        Check("Cinematic camera", RunCinematicCameraSelfTest);
        Check("Song wheel stats settings", RunShowStatsSettingsSelfTest);
        Check("Folder names, picker and search", RunFolderNameSelfTest);
        Check("DTX videos and video settings", RunVideoSelfTest);
        Check("Template song selection", RunTemplateSelfTest);

        int failuresBeforeAvatars = Failures.Count;
        Check("Custom avatar settings", RunCustomAvatarSettingsSelfTest);
        Check("Custom avatar model (VRM/glTF)", RunCustomAvatarModelSelfTest);
        Check("Custom avatar FBX import", RunCustomAvatarFbxSelfTest);
        Check("Custom avatar thumbnail cache", RunCustomAvatarThumbnailCacheSelfTest);
        Check("Custom avatar thumbnail queue", RunCustomAvatarThumbnailQueueSelfTest);
        Check("Custom avatar head turn", RunCustomAvatarHeadTurnSelfTest);
        Check("Custom avatar arm stretch", RunCustomAvatarArmStretchSelfTest);
        Check("Custom avatar arm pole", RunCustomAvatarArmPoleSelfTest);
        Check("Custom avatar forearm twist", RunCustomAvatarForearmTwistSelfTest);
        Check("Custom avatar finger fold", RunCustomAvatarFingerFoldSelfTest);
        Check("Custom avatar eye camera", RunCustomAvatarEyeCameraSelfTest);
        Check("Custom avatar head skeleton", RunCustomAvatarHeadSkeletonSelfTest);
        Check("Custom avatar parallel head", RunCustomAvatarParallelHeadSelfTest);
        Check("Custom avatar hand geometry", RunCustomAvatarHandGeometrySelfTest);
        if (Failures.Count == failuresBeforeAvatars) Console.WriteLine("Custom avatar parsing/selection self-test passed");
        Check("Audio decoders (XA/ADPCM)", AudioDecoderTests.Run);

        RegisterNewChartTests();
        RegisterNewSettingsTests();
        RegisterNewAvatarTests();

        if (Failures.Count == 0)
        {
            Console.WriteLine($"DTX parser/conversion/settings self-test passed ({_checkCount} checks)");
            return 0;
        }
        Console.Error.WriteLine();
        Console.Error.WriteLine($"{Failures.Count} of {_checkCount} self-test checks failed:");
        foreach ((string name, Exception error) in Failures)
            Console.Error.WriteLine($"--- {name}{Environment.NewLine}{error}");
        return 1;
    }

    private static void RunAutomaticLanePrioritySelfTest()
    {
        foreach (GameLane lane in new[] { GameLane.None, GameLane.BD, GameLane.LP, (GameLane)(-1) })
        {
            if (ChartNoteSimplifier.Priority(new ChartNote { Lane = lane }) == 0) continue;
            throw new InvalidOperationException("Automatic-lane priority self-test failed: " + lane);
        }
    }

    private static void RunDtxCoreSelfTest()
    {
        string path = TempPath("beatarenhax-dtx-selftest-", ".dtx");
        string text = string.Join("\n",
        [
            "#RANDOM 3",
            "#IF 1",
            "#TITLE First",
            "#00004:01",
            "#ELSEIF 2",
            "#IF 2",
            "#TITLE Second",
            "#00004:02",
            "#ELSE",
            "#TITLE Wrong nested branch",
            "#ENDIF",
            "#ELSE",
            "#TITLE Third",
            "#00004:03",
            "#ENDIF",
            "#ENDRANDOM",
            "#STOP01 192",
            "#00009:0001",
            "#WAV01 hit.wav",
            "#00112:01",
            "#BMP01 first.png",
            "#BMP02 second.png",
            "#BMP03 third.png",
        ]);
        try
        {
            File.WriteAllText(path, text);
            DtxChart chart = DtxChart.Load(path, random: new FixedRandom(2));
            DtxChart firstBranch = DtxChart.Load(path, random: new FixedRandom(1));
            DtxChart thirdBranch = DtxChart.Load(path, random: new FixedRandom(3));
            ChartTimeline timeline = ChartTimeline.Build(chart, 0, 1);
            int measureEndTick = timeline.MeasureTick(0, 1);
            double measureEndMs = timeline.TickToMs(measureEndTick);
            ChartConverter converter = new(new Settings(), file => 0);
            ConvertedChart converted = converter.Prepare(chart, false);
            Dictionary<int, int> noteMap = GameParamWriter.AssignNotes([converted.Notes]);
            ChartConverter.Finish(converted, noteMap);
            if (chart.Title != "Second" || firstBranch.Title != "First" || thirdBranch.Title != "Third"
                || chart.Chips.Count != 3 || chart.Chips[0].Value != 2
                || chart.VisualAssets.Count != 3 || Math.Abs(measureEndMs - 2500) > 1)
                throw new InvalidOperationException($"DTX self-test failed: title='{chart.Title}', chips={chart.Chips.Count}, value={(chart.Chips.Count > 0 ? chart.Chips[0].Value : 0)}, visual assets={chart.VisualAssets.Count}, measure end={measureEndMs:0.0}ms");
            if (converted.PlayableCount != 1 || converted.Midi == null || converted.Midi[0] != (byte)'M'
                || !converted.Warnings.Any(warning => warning.Contains("preserved but not rendered")))
                throw new InvalidOperationException("DTX conversion self-test failed");
        }
        finally
        {
            TryDelete(path);
        }
    }

    private static void RunForceQuitSelfTest(string settingsPath)
    {
        string defaultSettings = Settings.DefaultIni;
        if (!defaultSettings.Contains("ForceQuitOnSignal=1"))
            throw new InvalidOperationException("ForceQuitOnSignal default self-test failed");
        File.WriteAllText(settingsPath, defaultSettings.Replace("ForceQuitOnSignal=1", "ForceQuitOnSignal=0"));
        if (Settings.LoadOrCreate(settingsPath).ForceQuitOnSignal)
            throw new InvalidOperationException("ForceQuitOnSignal opt-out self-test failed");
    }

    private sealed class FixedRandom(int value) : Random
    {
        private readonly int _value = value;

        public override int Next(int minValue, int maxValue) => Math.Clamp(_value, minValue, maxValue - 1);
    }
}
