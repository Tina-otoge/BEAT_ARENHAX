using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using BeatArenhax;
using BeatArenhax.Audio;
using BeatArenhax.CustomAvatars;
using BeatArenhax.CustomSongs;
using BeatArenhax.DTX;

internal partial class Program
{
    private static void RunReplayLoopSelfTest()
    {
        int period = ReplayLoopTiming.Period(999);
        if (period != 1000 || ReplayLoopTiming.Period(0) != 0
            || ReplayLoopTiming.Period(int.MaxValue) != 0
            || ReplayLoopTiming.Wrap(-10, period) != -10
            || ReplayLoopTiming.Wrap(999, period) != 999
            || ReplayLoopTiming.Wrap(1000, period) != 0
            || ReplayLoopTiming.Wrap(2500, period) != 500
            || ReplayLoopTiming.Wrap(2500, 0) != 2500
            || ReplayLoopTiming.NeedsCursorReset(998, 999, period)
            || !ReplayLoopTiming.NeedsCursorReset(999, 1000, period)
            || ReplayLoopTiming.NeedsCursorReset(1000, 1001, period)
            || !ReplayLoopTiming.NeedsCursorReset(1001, 3500, period)
            || !ReplayLoopTiming.NeedsCursorReset(1900, 1500, period))
            throw new InvalidOperationException("Partner replay loop timing self-test failed");
    }

    private static void RunTemplateSelfTest(string settingsPath)
    {
        File.WriteAllText(settingsPath, "[CustomSongs]\nTemplateSong=\n");
        if (Settings.LoadOrCreate(settingsPath).TemplateSong != "")
            throw new InvalidOperationException("Empty template setting was not preserved.");
        File.WriteAllText(settingsPath, "[CustomSongs]\n");
        if (Settings.LoadOrCreate(settingsPath).TemplateSong != "")
            throw new InvalidOperationException("Missing template setting changed its default.");
        File.WriteAllText(settingsPath, "[CustomSongs]\nTemplateSong=custom\n");
        if (Settings.LoadOrCreate(settingsPath).TemplateSong != "custom")
            throw new InvalidOperationException("Fixed template setting was not preserved.");
        if (TemplateSelection.ChooseIndex(3, count => count - 1) != 2
            || !TemplateSelection.Compatible(47, "fuego", 1, 4, 1, 4)
            || TemplateSelection.Compatible(8000, "tutorial", 1, 4, 1, 4)
            || TemplateSelection.Compatible(47, "", 1, 4, 1, 4)
            || TemplateSelection.Compatible(47, "other", 1, 3, 1, 4)
            || TemplateSelection.Compatible(47, "other", 2, 4, 1, 4))
            throw new InvalidOperationException("Template eligibility self-test failed.");
        try { _ = TemplateSelection.ChooseIndex(0, _ => 0); throw new Exception("Empty template list accepted."); }
        catch (InvalidOperationException) { }
    }

    private static void RunPedalSelfTest(string settingsPath)
    {
        File.WriteAllText(settingsPath, Settings.DefaultIni);
        Settings defaults = Settings.LoadOrCreate(settingsPath);
        if (defaults.LeftPedal.Enabled || defaults.RightPedal.Enabled)
            throw new Exception("Pedals must default to automatic");
        foreach (string key in new[] { "LeftPedalKey", "LeftPedalButton", "LeftPedalMIDI", "RightPedalKey", "RightPedalButton", "RightPedalMIDI" })
            if (!Settings.DefaultIni.Contains(key + "=")) throw new Exception("Missing pedal default: " + key);
        File.WriteAllText(settingsPath, "[Pedals]\nLeftPedalKey=left\nLeftPedalButton=A\nLeftPedalMIDI=0\nRightPedalKey=R\nRightPedalButton=20\nRightPedalMIDI=127\n");
        Settings bound = Settings.LoadOrCreate(settingsPath);
        if (bound.LeftPedal.Key != 276 || bound.LeftPedal.Button != 0 || bound.LeftPedal.MIDI != 0
            || bound.RightPedal.Key != 'r' || bound.RightPedal.Button != 19 || bound.RightPedal.MIDI != 127)
            throw new Exception("Pedal binding parsing failed");
        foreach ((string name, int code) in new[] { ("a", 97), ("Left Arrow", 276), ("left ctrl", 306), ("space", 32), ("F15", 296), ("keypad0", 256), ("-", 45), ("caps lock", 301), ("keypad enter", 271), ("print screen", 316), ("mouseleft", 323), ("Right Mouse", 324), ("mouse2", 325), ("LMB", 323) })
            if (PedalBinding.Parse(name, "", "").Key != code) throw new Exception("Pedal keyboard alias failed: " + name);
        foreach ((string name, bool mouse) in new[] { ("left", false), ("mouseleft", true), ("middleclick", true), ("mouse6", true) })
            if (PedalBinding.Parse(name, "", "").IsMouse != mouse) throw new Exception("Pedal mouse binding detection failed: " + name);
        string[] buttons = ["A", "B", "X", "Y", "LB", "RB", "Back", "Start", "LS", "RS"];
        for (int i = 0; i < buttons.Length; i++)
            if (PedalBinding.Parse("", buttons[i], "").Button != i || PedalBinding.Parse("", (i + 1).ToString(), "").Button != i)
                throw new Exception("Pedal button alias failed: " + buttons[i]);
        foreach ((string key, string value) in new[]
        {
            ("LeftPedalKey", "notakey"), ("LeftPedalButton", "0"), ("LeftPedalButton", "21"),
            ("LeftPedalButton", "-1"), ("RightPedalMIDI", "-1"), ("RightPedalMIDI", "128"), ("RightPedalMIDI", "10:36"),
            ("LeftPedalKey", "F+5"), // F-keys parse with NumberStyles.None
        })
        {
            ExpectInvalidValueReplaced(settingsPath, "Pedals", key, value);
        }
        if (!PedalMidiInput.IsHit(0x012490, out int firstNote) || firstNote != 36)
            throw new Exception("MIDI Note On failed");
        for (uint channel = 0; channel < 16; channel++)
            if (!PedalMidiInput.IsHit(0x7F2490 | channel, out int note) || note != 36
                || PedalMidiInput.IsHit(0x002490 | channel, out _)
                || PedalMidiInput.IsHit(0x7F2480 | channel, out _)
                || PedalMidiInput.IsHit(0x7F24B0 | channel, out _))
                throw new Exception("MIDI channel/velocity filtering failed");

        DtxChart chart = new() { Directory = Path.GetTempPath(), MaxMeasure = 1 };
        int[] channels = [0x11, 0x12, 0x13, 0x1B, 0x1C];
        for (int i = 0; i < channels.Length; i++)
        {
            chart.Wavs[i + 1] = new DtxWav { File = "pedal-selftest-missing.wav" };
            chart.Chips.Add(new DtxChip { Measure = 1, Frac = i == 4 ? 0.5 : 0, Channel = channels[i], Value = i + 1 });
        }
        ConvertedChart automatic = new ChartConverter(new Settings(), _ => 0).Prepare(chart, false);
        if (automatic.Notes.Count(note => note.Playable) != 2 || automatic.Schedule.Count(sound => sound.FromNote) != 3)
            throw new Exception("Unbound pedal audio changed");
        ConvertedChart enabled = new ChartConverter(bound, _ => 0).Prepare(chart, false);
        if (enabled.Notes.Count(note => note.Playable) != 5 || enabled.Schedule.Any(sound => sound.FromNote)
            || enabled.Notes.Single(note => note.Channel == 0x1C).Lane != GameLane.LP)
            throw new Exception("Bound pedal conversion failed");
        Dictionary<int, int> map = GameParamWriter.AssignNotes([enabled.Notes]);
        ChartConverter.Finish(enabled, map);
        if (enabled.PlayableCount != 5 || enabled.AutoCount != 0 || enabled.Midi == null)
            throw new Exception("Pedals missing from MIDI / scoring count");
        PedalNoteMap pedalMap = new(enabled, map);
        foreach (ChartNote note in enabled.Notes.Where(note => note.Playable && note.Lane is GameLane.BD or GameLane.LP))
            if (!pedalMap.TryTake(map[note.WavId], out int key)
                || key != (note.Lane == GameLane.LP ? VirtualScreenLayout.LeftPedalKey : VirtualScreenLayout.RightPedalKey))
                throw new Exception("Native pedal lane restoration failed");
        if (pedalMap.Remaining != 0 || pedalMap.TryTake(999, out _))
            throw new Exception("Native pedal mapping consumption failed");
        ConvertedChart sharedSound = new()
        {
            Notes =
            [
                new() { Tick = 0, WavId = 1, Lane = GameLane.LP, Playable = true },
                new() { Tick = 120, WavId = 1, Lane = GameLane.BD, Playable = true },
                new() { Tick = 120, WavId = 1, Lane = GameLane.LP, Playable = true },
            ],
        };
        PedalNoteMap sharedMap = new(sharedSound, new Dictionary<int, int> { [1] = 36 });
        foreach (int expected in new[] { VirtualScreenLayout.LeftPedalKey, VirtualScreenLayout.RightPedalKey, VirtualScreenLayout.LeftPedalKey })
            if (!sharedMap.TryTake(36, out int key) || key != expected)
                throw new Exception("Shared-sample / simultaneous foot mapping failed");
        if (sharedMap.TryTake(36, out _) || sharedMap.Remaining != 0)
            throw new Exception("Pedal map reused a consumed note");
        bound.RightPedal = PedalBinding.Parse("", "", "");
        ConvertedChart leftOnly = new ChartConverter(bound, _ => 0).Prepare(chart, false);
        if (leftOnly.Notes.Single(note => note.Channel == 0x13).Playable
            || leftOnly.Notes.Count(note => note.Playable) != 4)
            throw new Exception("Independent pedal enablement failed");

        // The On/Off switch disables a pedal even when it has a binding, and re-enabling restores it.
        File.WriteAllText(settingsPath, "[Pedals]\nLeftPedalKey=left\nRightPedalKey=R\n");
        Settings both = Settings.LoadOrCreate(settingsPath);
        if (!both.LeftPedalEnable || !both.RightPedalEnable || !both.LeftPedalActive || !both.RightPedalActive)
            throw new Exception("Pedals must default to enabled");
        both.RightPedalEnable = false;
        if (both.RightPedalActive || !both.LeftPedalActive)
            throw new Exception("Disabling a pedal must only drop that side");
        ConvertedChart rightOff = new ChartConverter(both, _ => 0).Prepare(chart, false);
        if (rightOff.Notes.Single(note => note.Channel == 0x13).Playable
            || rightOff.Notes.Count(note => note.Playable) != 4
            || rightOff.Schedule.Count(sound => sound.FromNote) != 1)
            throw new Exception("Disabled right pedal must play automatically");
        both.RightPedalEnable = true;
        both.LeftPedalEnable = false;
        ConvertedChart leftOff = new ChartConverter(both, _ => 0).Prepare(chart, false);
        if (leftOff.Notes.Where(note => note.Channel is 0x1B or 0x1C).Any(note => note.Playable)
            || leftOff.Notes.Count(note => note.Playable) != 3
            || leftOff.Schedule.Count(sound => sound.FromNote) != 2)
            throw new Exception("Disabled left pedal must play automatically");
        both.LeftPedalEnable = true;
        if (new ChartConverter(both, _ => 0).Prepare(chart, false).Notes.Count(note => note.Playable) != 5)
            throw new Exception("Re-enabling both pedals must restore every pedal note");

        bound.BeginnerOnlyEightNotes = true;
        bound.BeginnerMinNoteGapMs = 2000;
        chart.Chips.Add(new DtxChip { Measure = 1, Frac = 0.03125, Channel = 0x1B, Value = 4 });
        ConvertedChart casual = new ChartConverter(bound, _ => 0).Prepare(chart, true);
        ConvertedChart advanced = new ChartConverter(bound, _ => 0).Prepare(chart, false);
        if (casual.Notes.Count(note => note.Playable && note.Lane == GameLane.LP) != 1
            || advanced.Notes.Count(note => note.Playable && note.Lane == GameLane.LP) != 3
            || casual.Schedule.Count(sound => sound.FromNote) != 3)
            throw new Exception("Pedal Casual filtering / automatic sounds failed");
    }

    private static void RunVideoSelfTest(string settingsPath)
    {
        File.Delete(settingsPath);
        Settings created = Settings.LoadOrCreate(settingsPath);
        string defaults = File.ReadAllText(settingsPath);
        if (!defaults.Contains("GameplayPanelOpacity=1") || !defaults.Contains("CenterVideoDim=0.75")
            || defaults.Contains("CenterScreenOpacity"))
            throw new InvalidOperationException("New ini files must use separate panel opacity and video dimming keys.");
        if (!new Settings().LoadVideos || !created.LoadVideos
            || !Settings.LoadOrCreate(settingsPath).LoadVideos || !File.ReadAllText(settingsPath).Contains("LoadVideos=1"))
            throw new InvalidOperationException("LoadVideos must be enabled by default.");
        foreach ((string value, bool expected) in new[] { ("0", false), ("false", false), ("1", true), ("true", true) })
        {
            string ini = "[CustomSongs]\nLoadVideos=" + value + "\nTemplateSong=custom\n";
            File.WriteAllText(settingsPath, ini);
            if (Settings.LoadOrCreate(settingsPath).LoadVideos != expected || File.ReadAllText(settingsPath) != ini)
                throw new InvalidOperationException("LoadVideos must parse without rewriting existing settings.");
        }
        File.WriteAllText(settingsPath, "[CustomSongs]\n");
        if (!Settings.LoadOrCreate(settingsPath).LoadVideos)
            throw new InvalidOperationException("A missing LoadVideos key must use the enabled default.");
        if (created.GameplayPanelOpacity != 1f || Settings.LoadOrCreate(settingsPath).GameplayPanelOpacity != 1f
            || new Settings().CenterVideoDim != 0.75f
            || created.CenterVideoDim != 0.75f || Settings.LoadOrCreate(settingsPath).CenterVideoDim != 0.75f)
            throw new InvalidOperationException("Panel opacity and video dimming defaults are incorrect.");
        foreach ((string value, float expected) in new[] { ("0", 0f), ("0.25", 0.25f), ("1", 1f), ("-1", 0f), ("2", 1f) })
        {
            string ini = "[CustomSongs]\nCenterVideoDim=" + value + "\n[Game]\nGameplayPanelOpacity=" + value + "\n";
            File.WriteAllText(settingsPath, ini);
            Settings loaded = Settings.LoadOrCreate(settingsPath);
            if (loaded.GameplayPanelOpacity != expected || loaded.CenterVideoDim != expected || File.ReadAllText(settingsPath) != ini)
                throw new InvalidOperationException("Panel opacity and video dimming must clamp to 0-1 without rewriting ini files.");
        }
        foreach (string invalid in new[] { "NaN", "Infinity", "-Infinity", "invalid" })
        {
            ExpectInvalidValueReplaced(settingsPath, "CustomSongs", "CenterVideoDim", invalid);
            ExpectInvalidValueReplaced(settingsPath, "Game", "GameplayPanelOpacity", invalid);
        }
        // An empty float value falls back to the field default instead of throwing.
        File.WriteAllText(settingsPath, "[CustomSongs]\nCenterVideoDim=\n[Game]\nGameplayPanelOpacity=\n");
        Settings emptyValues = Settings.LoadOrCreate(settingsPath);
        if (emptyValues.CenterVideoDim != 0.75f || emptyValues.GameplayPanelOpacity != 1f)
            throw new InvalidOperationException("Empty opacity/dimming values must use their defaults.");
        foreach (string value in new[] { "0.25", "invalid" })
        {
            string obsolete = "[CustomSongs]\nCenterScreenOpacity=" + value + "\n";
            File.WriteAllText(settingsPath, obsolete);
            if (Settings.LoadOrCreate(settingsPath).GameplayPanelOpacity != 1f || File.ReadAllText(settingsPath) != obsolete)
                throw new InvalidOperationException("Obsolete center opacity must be ignored without rewriting the ini.");
        }
        File.WriteAllText(settingsPath, "[CustomSongs]\nCenterScreenOpacity=invalid\n[Game]\nGameplayPanelOpacity=0\n");
        if (Settings.LoadOrCreate(settingsPath).GameplayPanelOpacity != 0f)
            throw new InvalidOperationException("An obsolete invalid key must not override a valid new panel setting.");

        string folder = Path.Combine(Path.GetTempPath(), "beatarenhax-video-selftest-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(folder);
        string chartPath = Path.Combine(folder, "test.dtx");
        string firstPath = Path.Combine(folder, "bg.mp4");
        string secondPath = Path.Combine(folder, "second.avi");
        try
        {
            File.WriteAllBytes(firstPath, []);
            File.WriteAllBytes(secondPath, []);
            File.WriteAllText(chartPath, string.Join("\n",
            [
                "#BPM:120",
                "#BPM01:240",
                "#STOP01:192",
                "#PATH_WAV:audio",
                "#AVIZZ:bg.mp4 ; comment",
                "#AVI01:second.avi",
                "#VIDEOAZ:bg.mp4",
                "#AVI02:missing.mp4",
                "#AVI00:ignored.mp4",
                "#RANDOM 2",
                "#IF 1",
                "#AVI01:wrong.mp4",
                "#ENDIF",
                "#ENDRANDOM",
                "#00012:01",
                "#00054:ZZ",
                "#00008:0001",
                "#00109:0001",
                "#00154:0001",
                "#0025A:AZ",
                "#00354:02",
                "#00454:03",
                "#00554:ZZ",
            ]));
            DtxChart source = DtxChart.Load(chartPath, random: new FixedRandom(2));
            if (source.Videos.Count != 4 || source.Videos[DtxChart.Base36("ZZ", 0)] != "bg.mp4"
                || source.Videos[1] != "second.avi" || source.ResolveFile(source.Videos[1], false) != secondPath)
                throw new InvalidOperationException("AVI IDs, VIDEO aliases, comments and conditional definitions must be respected.");
            ChartConverter converter = new(new Settings(), _ => 0);
            ConvertedChart advanced = converter.Prepare(source, false);
            ConvertedChart casual = converter.Prepare(source, true);
            ChartTimeline raw = ChartTimeline.Build(source, 0, 5);
            double leadIn = advanced.Notes[0].TimeMs;
            double[] expected = [leadIn, leadIn + raw.TickToMs(raw.MeasureTick(1, 0.5)),
                leadIn + raw.TickToMs(raw.MeasureTick(2, 0)), leadIn + raw.TickToMs(raw.MeasureTick(3, 0)),
                leadIn + raw.TickToMs(raw.MeasureTick(4, 0)), leadIn + raw.TickToMs(raw.MeasureTick(5, 0))];
            if (advanced.Videos.Count != 6 || casual.Videos.Count != 6 || leadIn < 2500)
                throw new InvalidOperationException("All video triggers must survive conversion in both difficulties with the chart lead-in.");
            for (int i = 0; i < expected.Length; i++)
                if (Math.Abs(advanced.Videos[i].TimeMs - expected[i]) > 0.001 || advanced.Videos[i].TimeMs != casual.Videos[i].TimeMs)
                    throw new InvalidOperationException("Video timing must include BPM changes, measure positions and STOPs.");
            if (advanced.Videos[0].Path != firstPath || advanced.Videos[1].Path != secondPath
                || advanced.Videos[2].Path != firstPath || advanced.Videos[3].Path != null || advanced.Videos[4].Path != null
                || advanced.Videos[5].Path != firstPath || advanced.Warnings.Count(w => w.Contains("DTX video")) != 2)
                throw new InvalidOperationException("Missing/undefined videos must be explicit fallback events; later triggers must remain playable.");
            ConvertedChart disabled = new ChartConverter(new Settings { LoadVideos = false }, _ => 0).Prepare(source, false);
            if (disabled.Videos.Count != 0 || disabled.Warnings.Any(w => w.Contains("DTX video"))
                || disabled.LengthMs != advanced.LengthMs || disabled.Notes.Count != advanced.Notes.Count
                || disabled.Schedule.Count != advanced.Schedule.Count)
                throw new InvalidOperationException("Disabling videos must leave notes, audio and song length unchanged.");
            Console.WriteLine("DTX AVI definitions, timed video triggers and LoadVideos settings self-test passed");
        }
        finally
        {
            foreach (string file in new[] { chartPath, firstPath, secondPath })
                if (File.Exists(file)) File.Delete(file);
            Directory.Delete(folder);
        }
    }

    private static void RunCustomChartSelectionSelfTest()
    {
        CustomSongChart[] charts = [.. Enumerable.Range(1, 5)
            .Select(index => new CustomSongChart { SetIndex = index, DLevel = index })];
        foreach ((ChartDifficultyCut cut, int[] expected) in new[]
        {
            (ChartDifficultyCut.Easiest, new[] { 1, 2, 3, 4 }),
            (ChartDifficultyCut.Hardest, new[] { 2, 3, 4, 5 }),
        })
        {
            int[] actual = [.. CustomChartSelection.Select(charts.Reverse(), cut).Select(chart => chart.SetIndex)];
            if (!actual.SequenceEqual(expected)) throw new InvalidOperationException("Four-chart selection failed: " + cut);
        }
        int[] sparse = [.. CustomChartSelection.Select([charts[3], charts[0]], ChartDifficultyCut.Hardest)
            .Select(chart => chart.SetIndex)];
        if (!sparse.SequenceEqual([1, 4])) throw new InvalidOperationException("Sparse chart selection failed.");
        for (int count = 0; count <= 4; count++)
        {
            foreach (ChartDifficultyCut cut in Enum.GetValues<ChartDifficultyCut>())
            {
                int[] actual = [.. CustomChartSelection.Select(charts.Take(count), cut).Select(chart => chart.SetIndex)];
                if (!actual.SequenceEqual(Enumerable.Range(1, count)))
                    throw new InvalidOperationException("Small chart-set selection failed: " + count + ", " + cut);
            }
        }
        foreach ((string label, string expected) in new[]
        {
            ("casual", "#33B5FF"), ("beginner", "#33FF33"), ("basic", "#33FF33"), ("BSC", "#33FF33"),
            ("Advanced", "#FF9900"), ("adv", "#FF9900"), ("EXTREME", "#FF3333"), ("ext", "#FF3333"),
            ("master", "#CC66FF"), ("MAS", "#CC66FF"), ("MST", "#CC66FF"), ("song_EXT", "#FF3333"), ("bas", "#33FF33"), ("mstr", "#CC66FF"),
            ("extreme2", null), ("unknown", null),
        })
            if (Colors.DifficultyColor(label) != expected)
                throw new InvalidOperationException("Chart label color failed: " + label);
        foreach ((string label, string expected, string tag) in new[]
        {
            ("bsc", "BASIC", "BSC"), ("BAS", "BASIC", "BSC"), (" adv ", "ADVANCED", "ADV"), ("ext", "EXTREME", "EXT"),
            ("mas", "MASTER", "MAS"), ("MST", "MASTER", "MAS"), ("mstr", "MASTER", "MAS"),
            ("Extreme", "Extreme", "EXT"), ("ext mix", "ext mix", "EXT"), ("REAL", "REAL", "ADV"), (null, "", "ADV"),
        })
        {
            CustomSongChart chart = new() { Label = label };
            if (chart.GetDisplayLabel() != expected || chart.GetDifficultyTag(true) != tag)
                throw new InvalidOperationException($"Chart label failed: '{label}' -> '{chart.GetDisplayLabel()}', {chart.GetDifficultyTag(true)}");
        }
        Console.WriteLine("Four-chart selection and label color self-test passed");
    }

    private static void RunLineEndingsSelfTest()
    {
        string root = TempPath("beatarenhax-line-endings-", "");
        string song = Path.Combine(root, "Pack", "Song");
        _ = Directory.CreateDirectory(song);
        try
        {
            string[] names = ["adv", "bsc"];
            foreach (string ending in new[] { "\r", "\n", "\r\n" })
                foreach (System.Text.Encoding encoding in new System.Text.Encoding[] { new System.Text.UTF8Encoding(false), System.Text.Encoding.Unicode })
                {
                    void Write(string path, params string[] lines)
                    {
                        File.WriteAllText(path, string.Join(ending, lines) + ending, encoding);
                    }
                    foreach (string name in names)
                        Write(Path.Combine(song, name + ".dtx"), "#TITLE " + name, "#DLEVEL " + (name == "bsc" ? 20 : 50), "#WAV01 hit.wav", "#00012:0101");
                    Write(Path.Combine(song, "set.def"), "#TITLE: Set title", "", "#L1LABEL: BASIC", "#L1FILE: bsc.dtx", "", "#L2LABEL: ADVANCED", "#L2FILE: adv.dtx");
                    Write(Path.Combine(root, "Pack", "box.def"), "#TITLE: Box title", "#ARTIST: nobody");
                    SongLibrary library = new();
                    library.Scan(root, new Settings(), Path.Combine(root, "ids.txt"));
                    CustomSong loaded = library.Songs.Single();
                    string charts = string.Join(",", loaded.Charts.Select(chart => $"{chart.SetIndex}:{chart.Label}:{Path.GetFileName(chart.Path)}:{chart.DLevel}"));
                    if (loaded.Title != "Set title" || loaded.DisplayFolderName != "Box title"
                        || charts != "1:BASIC:bsc.dtx:20,2:ADVANCED:adv.dtx:50"
                        || loaded.GetConvertedChart(new Settings(), file => 0, 0).Chart.PlayableCount != 2)
                        throw new InvalidOperationException($"Line endings self-test failed for {ending.Replace("\r", "CR").Replace("\n", "LF")} {encoding.WebName}: {loaded.Title}, {loaded.DisplayFolderName}, {charts}");
                }
        }
        finally { Directory.Delete(root, true); }
    }

    private static void RunCorruptScoreFileSelfTest()
    {
        string folder = TempPath("beatarenhax-broken-scores-", "");
        _ = Directory.CreateDirectory(folder);
        try
        {
            string file = Path.Combine(folder, "scores.json");
            CustomScoreKey key = new(5000, 0, 1);
            foreach (string content in new[] { "", "{", "[]", "{\"Version\":99,\"Scores\":[]}", "{\"Version\":1,\"Scores\":[null]}" })
            {
                foreach (string old in Directory.GetFiles(folder)) File.Delete(old);
                File.WriteAllText(file, content);
                CustomScoreStore store = CustomScoreStore.Open(file, out string problem);
                string broken = Directory.GetFiles(folder).SingleOrDefault();
                if (problem == null || broken == null || !broken.StartsWith(file + ".broken-") || File.ReadAllText(broken) != content)
                    throw new InvalidOperationException("A corrupt score file was not set aside: " + content);
                if (!store.Update(key, 100, [1, 0, 0, 0, 0]) || new CustomScoreStore(file).Get(key).Score != 100)
                    throw new InvalidOperationException("Scores were not saved after setting a corrupt file aside.");
            }

            // A file another program holds is not corrupt: it stays, and the scores are kept in memory.
            byte[] valid = File.ReadAllBytes(file);
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                CustomScoreStore memory = CustomScoreStore.Open(file, out string problem);
                if (problem == null || !memory.Update(key, 200, [1, 0, 0, 0, 0]) || memory.Get(key).Score != 200)
                    throw new InvalidOperationException("Scores must work in memory while the file is locked.");
            }
            if (!File.ReadAllBytes(file).SequenceEqual(valid) || CustomScoreStore.Open(file, out string none).Get(key).Score != 100 || none != null)
                throw new InvalidOperationException("A locked score file was modified.");
        }
        finally { Directory.Delete(folder, true); }
    }

    private static void RunCustomScoreStoreSelfTest()
    {
        string file = Path.Combine(Path.GetTempPath(), "beatarenhax-scores-selftest-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            CustomScoreKey first = new(5000, 1, 1);
            CustomScoreKey second = new(5000, 1, 4);
            CustomScoreKey instrument = new(5000, 0, 1);
            CustomScoreStore store = new(file);
            int[] judges = [1, 2, 3, 4, 5];
            if (!store.Update(first, 200, judges) || store.Update(first, 100, [9, 9, 9, 9, 9])
                || !store.Update(second, 300, judges) || !store.Update(instrument, 400, judges))
                throw new InvalidOperationException("Custom score update failed.");
            judges[0] = 99;
            CustomScoreStore loaded = new(file);
            CustomScore record = loaded.Get(first);
            if (record.PlayCount != 2 || record.Score != 200 || record.Judges[0] != 1
                || loaded.Get(second).Score != 300 || loaded.Get(instrument).Score != 400
                || loaded.GetSongScores(5000).Count != 3 || loaded.Get(new CustomScoreKey(5001, 1, 1)) != null)
                throw new InvalidOperationException("Custom score round-trip or slot isolation failed.");
            record.Judges[0] = 99;
            if (loaded.Get(first).Judges[0] != 1) throw new InvalidOperationException("Custom score leaked a mutable reference.");
            if (!loaded.Update(first, 250, [2, 3, 4, 5, 6])
                || new CustomScoreStore(file).Get(first).Score != 250)
                throw new InvalidOperationException("Custom score atomic replacement failed.");
            try { _ = loaded.Update(first, 100, [1, 2]); throw new InvalidOperationException("Invalid judges were accepted."); }
            catch (ArgumentException) { }
            if (new CustomScoreStore(file).Get(first).PlayCount != 3)
                throw new InvalidOperationException("Rejected score modified the file.");
            File.WriteAllText(file, "{\"Version\":2,\"Scores\":[]}");
            try { _ = new CustomScoreStore(file); throw new InvalidOperationException("Unknown score version was accepted."); }
            catch (InvalidDataException) { }
            if (File.ReadAllText(file) != "{\"Version\":2,\"Scores\":[]}")
                throw new InvalidOperationException("Invalid score file was modified.");
            Console.WriteLine("Custom score persistence self-test passed");
        }
        finally { if (File.Exists(file)) File.Delete(file); }
    }

    private static void RunDecimalNotationSelfTest(string settingsPath, string chartPath)
    {
        File.Delete(settingsPath);
        Settings created = Settings.LoadOrCreate(settingsPath);
        if (!new Settings().DecimalNotation || !created.DecimalNotation
            || !Settings.LoadOrCreate(settingsPath).DecimalNotation
            || !File.ReadAllText(settingsPath).Contains("DecimalNotation=1"))
            throw new InvalidOperationException("DecimalNotation defaults must be enabled.");
        foreach ((string value, bool expected) in new[] { ("0", false), ("1", true), ("false", false), ("true", true) })
        {
            string ini = "[CustomSongs]\nDecimalNotation=" + value + "\n";
            File.WriteAllText(settingsPath, ini);
            if (Settings.LoadOrCreate(settingsPath).DecimalNotation != expected || File.ReadAllText(settingsPath) != ini)
                throw new InvalidOperationException("DecimalNotation parsing must preserve existing settings: " + value);
        }
        File.WriteAllText(settingsPath, "[CustomSongs]\n");
        if (!Settings.LoadOrCreate(settingsPath).DecimalNotation)
            throw new InvalidOperationException("Missing DecimalNotation must use the default.");

        CultureInfo previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            foreach ((string source, string expected) in new[] { ("52", "5.20"), ("28", "2.80"), ("84", "8.40"),
                ("99", "9.90"), ("5.2", "5.20"), ("78.5", "7.85"), ("0", "0.00"), ("10", "10.00"),
                ("100", "1.00"), ("425", "4.25"), ("520", "5.20"), ("999", "9.99"), ("425 ; comment", "4.25") })
            {
                File.WriteAllText(chartPath, "#TITLE Decimal test\n#DLEVEL: " + source + "\n#BPM 120\n");
                foreach (bool headerOnly in new[] { false, true })
                {
                    DtxChart parsed = DtxChart.Load(chartPath, headerOnly);
                    CustomSongChart chart = new() { DLevel = parsed.DLevel };
                    if (chart.GetDecimalLevelText() != expected)
                        throw new InvalidOperationException("Decimal level mismatch for " + source + ": " + chart.GetDecimalLevelText());
                    double normalized = double.Parse(expected, CultureInfo.InvariantCulture) * 10;
                    if (Math.Abs(parsed.DLevel - normalized) > 0.000001
                        || ChartConverter.ToGameLevel(parsed.DLevel) != ChartConverter.ToGameLevel(normalized))
                        throw new InvalidOperationException("Normalized level mismatch for " + source);
                }
            }
        }
        finally { CultureInfo.CurrentCulture = previousCulture; }
    }

    private static void RunFolderNameSelfTest(string settingsPath)
    {
        File.Delete(settingsPath);
        Settings created = Settings.LoadOrCreate(settingsPath);
        if (!new Settings().DisplayFolderName || !created.DisplayFolderName
            || !Settings.LoadOrCreate(settingsPath).DisplayFolderName
            || !File.ReadAllText(settingsPath).Contains("DisplayFolderName=1"))
            throw new InvalidOperationException("Folder caption defaults/INI creation self-test failed");
        foreach (string value in new[] { "1", "true", "0", "false" })
        {
            string ini = $"[CustomSongs]\nDisplayFolderName={value}\n";
            File.WriteAllText(settingsPath, ini);
            if (Settings.LoadOrCreate(settingsPath).DisplayFolderName != (value is "1" or "true")
                || File.ReadAllText(settingsPath) != ini)
                throw new InvalidOperationException("Folder caption parsing/INI preservation self-test failed: " + value);
        }
        File.WriteAllText(settingsPath, "[SongSelect]\nDisplayFolderName=0\n");
        if (!Settings.LoadOrCreate(settingsPath).DisplayFolderName)
            throw new InvalidOperationException("Missing CustomSongs.DisplayFolderName should use the default");

        string fixture = Path.Combine(Path.GetTempPath(), "beatarenhax-folder-selftest-" + Guid.NewGuid().ToString("N"));
        string root = Path.Combine(fixture, "DTXFiles");
        string approved = Path.Combine(root, "DTXFiles.APPROVEDDTX");
        string numbered = Path.Combine(approved, "DTXFiles.101-150");
        string galaxy = Path.Combine(root, "GITADORA GALAXY WAVE");
        string crimson = Path.Combine(numbered, "Crimson Fighter");
        string arcadia = Path.Combine(galaxy, "Arcadia");
        string ids = Path.Combine(fixture, "ids.txt");
        try
        {
            foreach (string folder in new[] { crimson, arcadia })
            {
                _ = Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "chart.dtx"),
                    "#TITLE Test song\n#ARTIST Original artist\n#DLEVEL 50\n#BPM 120\n");
            }
            File.WriteAllText(Path.Combine(galaxy, "BoX.DeF"), "#TITLEsuffix: Wrong\n#title: BOX collection\n",
                new System.Text.UTF8Encoding(true));
            SongLibrary library = new();
            Settings settings = new();
            void Check(string scanRoot, params string[] expected)
            {
                library.Scan(scanRoot, settings, ids);
                string[] names = [.. library.Songs.Select(song => song.DisplayFolderName).OrderBy(name => name)];
                if (library.Warnings.Count != 0 || !names.SequenceEqual(expected.OrderBy(name => name))
                    || library.Songs.Any(song => song.Title != "Test song" || song.Artist != "Original artist"))
                    throw new InvalidOperationException("Folder resolution self-test failed: "
                        + string.Join(", ", names) + "; " + string.Join("; ", library.Warnings));
            }
            Check(root, "APPROVEDDTX", "BOX collection");
            string savedIds = File.ReadAllText(ids);
            Check(root, "APPROVEDDTX", "BOX collection");
            if (File.ReadAllText(ids) != savedIds)
                throw new InvalidOperationException("Folder captions must not change stable IDs");
            Check(approved, "APPROVEDDTX");
            File.Delete(Path.Combine(galaxy, "BoX.DeF"));
            Check(root, "APPROVEDDTX", "GITADORA GALAXY WAVE");
            File.WriteAllText(Path.Combine(approved, "box.def"), "#TITLE: Parent BOX\n");
            Check(root, "Parent BOX", "GITADORA GALAXY WAVE");
            File.WriteAllText(Path.Combine(numbered, "box.def"), "#TITLE Nearest BOX\n");
            Check(root, "Nearest BOX", "GITADORA GALAXY WAVE");
            Check(crimson, "Crimson Fighter");
            File.WriteAllText(Path.Combine(galaxy, "box.def"), "#TITLE:   \n");
            library.Scan(root, settings, ids);
            if (!library.Warnings.Any(warning => warning.Contains("No non-empty #TITLE"))
                || library.Songs.Single(song => song.Folder == arcadia).DisplayFolderName != "GITADORA GALAXY WAVE")
                throw new InvalidOperationException("Empty BOX title must warn and use the folder name");
            settings.DisplayFolderName = false;
            settings.DisplayFolderPicker = false;
            library.Warnings.Clear();
            Check(root, null, null);
            File.WriteAllText(Path.Combine(galaxy, "box.def"), "#TITLE: Galaxy\n#PREIMAGE: tile.png\n");
            File.WriteAllBytes(Path.Combine(galaxy, "tile.png"), [1, 2, 3]);
            File.WriteAllBytes(Path.Combine(galaxy, "pre.png"), [4, 5, 6]);
            settings.DisplayFolderPicker = true;
            library.Scan(root, settings, ids);
            FolderInfo galaxyFolder = library.Folders.Single(folder => folder.Name == "Galaxy");
            if (galaxyFolder.PreImagePath != Path.Combine(galaxy, "tile.png") || galaxyFolder.SongIds.Count != 1
                || library.Songs.Any(song => song.DisplayFolderName != null))
                throw new InvalidOperationException("Folder panel metadata must work with captions disabled and prefer BOX artwork.");
            File.WriteAllText(Path.Combine(galaxy, "box.def"), "#TITLE: Galaxy\n");
            library.Scan(root, settings, ids);
            galaxyFolder = library.Folders.Single(folder => folder.Name == "Galaxy");
            if (galaxyFolder.PreImagePath != Path.Combine(galaxy, "pre.png"))
                throw new InvalidOperationException("Folder pre.png fallback failed.");
            File.WriteAllText(Path.Combine(galaxy, "box.def"), "#TITLE: Galaxy\n#PREIMAGE: missing.png\n");
            library.Warnings.Clear();
            library.Scan(root, settings, ids);
            if (!library.Warnings.Any(warning => warning.Contains("missing.png"))
                || library.Folders.Single(folder => folder.Name == "Galaxy").PreImagePath != Path.Combine(galaxy, "pre.png"))
                throw new InvalidOperationException("Missing BOX artwork must warn and fall back to pre.png.");
            File.WriteAllText(Path.Combine(galaxy, "box.def"), "#PREIMAGE: tile.png\n");
            library.Scan(root, settings, ids);
            if (library.Folders.Single(folder => folder.Name == "GITADORA GALAXY WAVE").PreImagePath != Path.Combine(galaxy, "tile.png"))
                throw new InvalidOperationException("BOX artwork must not depend on a TITLE entry.");
            File.WriteAllText(Path.Combine(galaxy, "box.def"), "#TITLE: Galaxy\n");
            string other = Path.Combine(galaxy, "Second song");
            _ = Directory.CreateDirectory(other);
            File.Copy(Path.Combine(arcadia, "chart.dtx"), Path.Combine(other, "chart.dtx"));
            library.Scan(root, settings, ids);
            galaxyFolder = library.Folders.Single(folder => folder.Name == "Galaxy");
            if (galaxyFolder.SongIds.Count != 2 || galaxyFolder.SongIds.Distinct().Count() != 2)
                throw new InvalidOperationException("Collection grouping must include every accepted song ID once.");
            int customId = library.Songs.Single(song => song.Folder == arcadia).Id;
            foreach ((FolderSelectionKind kind, bool custom, bool original) in new[]
                { (FolderSelectionKind.All, true, true), (FolderSelectionKind.Custom, true, false),
                    (FolderSelectionKind.Original, false, true), (FolderSelectionKind.Folder, true, false) })
            {
                FolderSelection selection = new() { Kind = kind, Folder = galaxyFolder };
                if (selection.Matches(customId, library) != custom || selection.Matches(1, library) != original)
                    throw new InvalidOperationException("Folder selection scope failed: " + kind);
            }
            FolderSelection collision = new()
            {
                Kind = FolderSelectionKind.Folder,
                Folder = new FolderInfo { Name = "ALL", SongIds = { customId } }
            };
            if (!collision.Matches(customId, library) || collision.Matches(1, library))
                throw new InvalidOperationException("A collection named ALL must not become the special ALL filter.");
            string dadaFolder = Path.Combine(galaxy, "Dadadadadadadadadada");
            if (!SongSearch.Matches("dada", "隰・瑳驕隰・瑳驕隰・瑳驕隰・瑳驕隰・瑳驕", "Artist", dadaFolder)
                || !SongSearch.Matches("  TEST  ", "Test song", "Artist", arcadia)
                || !SongSearch.Matches("artist", "Title", "Original Artist", arcadia)
                || !SongSearch.Matches("arcadia", "Title", "Artist", arcadia + Path.DirectorySeparatorChar)
                || SongSearch.Matches("galaxy", "Title", "Artist", arcadia)
                || SongSearch.Matches("missing", "Title", "Artist", null)
                || !SongSearch.Matches("  ", null, null, null)
                || !SongSearch.Matches("", null, null, null))
                throw new InvalidOperationException("Title, artist and song-directory search self-test failed.");
            if (!new FolderSelection { Kind = FolderSelectionKind.Custom }.Matches(customId, library)
                || !SongSearch.Matches("arcadia", "Test song", "Original artist", arcadia)
                || SongSearch.Matches("arcadia", "Test song", "Original artist", crimson))
                throw new InvalidOperationException("Search must combine with the selected folder.");
            _ = Directory.CreateDirectory(dadaFolder);
            File.WriteAllText(Path.Combine(dadaFolder, "set.def"), "#TITLE: 隰・瑳驕隰・瑳驕隰・瑳驕隰・瑳驕隰・瑳驕\n#L1FILE: chart.dtx\n");
            File.WriteAllText(Path.Combine(dadaFolder, "chart.dtx"), "#TITLE 隰・瑳驕隰・瑳驕隰・瑳驕隰・瑳驕隰・瑳驕\n#ARTIST Artist\n#DLEVEL 50\n#BPM 120\n");
            library.Scan(root, settings, ids);
            CustomSong dada = library.Songs.Single(song => song.Folder == dadaFolder);
            if (dada.Title != "隰・瑳驕隰・瑳驕隰・瑳驕隰・瑳驕隰・瑳驕" || !SongSearch.Matches("dada", dada.Title, dada.Artist, dada.Folder))
                throw new InvalidOperationException("Set title must not hide a matching song-directory name.");
            if (FolderGrid.Columns != 3 || FolderGrid.Height != (FolderGrid.Pitch * 4) + (FolderGrid.TileSize / 2)
                || FolderGrid.MaxScroll(12) != 0f || FolderGrid.MaxScroll(15) != 50f
                || FolderGrid.Hit(1, FolderGrid.Height - 1, 0, 15) != 12
                || FolderGrid.Hit(101, 1, 0, 15) != -1 || FolderGrid.Hit(1, FolderGrid.Height, 0, 15) != -1)
                throw new InvalidOperationException("Three-column, 4.5-row viewport/clipping self-test failed.");
            if (SongSearchKeyboardLayout.Scale != 2f * 0.8f
                || SongSearchKeyboardLayout.HeadOffsetY != -0.30f
                || SongSearchKeyboardLayout.HeadOffsetZ != 0.48f
                || SongSearchKeyboardLayout.Scale * SongSearchKeyboardLayout.Width < 1.6f * FolderGrid.Width
                || SongSearchKeyboardLayout.Scale * SongSearchKeyboardLayout.Height < 1.6f * FolderGrid.Height
                || SongSearchKeyboardLayout.Width <= SongSearchKeyboardLayout.Height
                || SongSearchKeyboardLayout.Scale * SongSearchKeyboardLayout.KeyWidth < 1.6f * 29f
                || SongSearchKeyboardLayout.Scale * SongSearchKeyboardLayout.KeyHeight < 1.6f * 38f
                || (9f * SongSearchKeyboardLayout.KeyPitch) + SongSearchKeyboardLayout.KeyWidth > SongSearchKeyboardLayout.Width
                || SongSearchKeyboardLayout.FirstRowY + (SongSearchKeyboardLayout.KeyHeight * 0.5f) > SongSearchKeyboardLayout.Height * 0.5f
                || -210f - (SongSearchKeyboardLayout.KeyHeight * 0.5f) < -SongSearchKeyboardLayout.Height * 0.5f
                || SongSearchKeyboardLayout.LauncherSize <= 84f)
                throw new InvalidOperationException("Search keyboard size, position, landscape layout, or key bounds failed.");
            FolderTouch touch = new();
            if (!touch.Start(10f, 10f, 0f, 15) || touch.Move(10f, 11f, 15) != 0f || touch.Dragged || touch.Release() != 0)
                throw new InvalidOperationException("Folder tap must select its starting tile.");
            if (!touch.Start(10f, 120f, 0f, 15) || touch.Move(10f, 20f, 15) != 50f || touch.Release() != -1)
                throw new InvalidOperationException("Folder drag must scroll to its limit without selecting.");
            if (!touch.Start(10f, 120f, 50f, 15) || touch.Move(10f, 220f, 15) != 0f || touch.Release() != -1)
                throw new InvalidOperationException("Folder downward drag must restore the first row.");
            if (!touch.Start(10f, 120f, 0f, 15) || touch.Move(10f + FolderGrid.DragThreshold, 120f, 15) != 0f
                || !touch.Dragged || touch.Release() != -1
                || FolderGrid.Hit(230f, 470f, 0f, 13) != -1
                || FolderGrid.Hit(1f, 481f, FolderGrid.MaxScroll(18), 18) != 15)
                throw new InvalidOperationException("Folder drag threshold, unused cell, or final scrolled row hit failed.");
            if (!touch.Start(10f, 120f, 0f, 15) || touch.Dragged
                || touch.Move(10f + FolderGrid.DragThreshold - 1f, 120f, 15) != 0f || touch.Dragged)
                throw new InvalidOperationException("Small hand movement must not cancel the native dwell timer.");
            File.Delete(settingsPath);
            if (!Settings.LoadOrCreate(settingsPath).DisplayFolderPicker
                || !File.ReadAllText(settingsPath).Contains("DisplayFolderPicker=1"))
                throw new InvalidOperationException("Folder panel default creation failed.");
            foreach (string value in new[] { "0", "1", "false", "true" })
            {
                string ini = "[CustomSongs]\nDisplayFolderPicker=" + value + "\nDisplayFolderName=0\n";
                File.WriteAllText(settingsPath, ini);
                if (Settings.LoadOrCreate(settingsPath).DisplayFolderPicker != (value is "1" or "true")
                    || File.ReadAllText(settingsPath) != ini)
                    throw new InvalidOperationException("Folder panel settings must preserve existing INI values.");
            }
            string legacyIni = "[CustomSongs]\nDisplayFolderPanel=0\n";
            File.WriteAllText(settingsPath, legacyIni);
            if (!Settings.LoadOrCreate(settingsPath).DisplayFolderPicker
                || File.ReadAllText(settingsPath) != legacyIni)
                throw new InvalidOperationException("Legacy DisplayFolderPanel must remain ignored without migration.");
        }
        finally
        {
            if (Directory.Exists(fixture)) Directory.Delete(fixture, recursive: true);
        }
    }

    private static void RunDifficultySelfTest(string settingsPath)
    {
        File.Delete(settingsPath);
        Settings defaults = Settings.LoadOrCreate(settingsPath);
        if (defaults.DifficultiesCut != ChartDifficultyCut.Easiest
            || File.ReadAllText(settingsPath) != Settings.DefaultIni)
            throw new InvalidOperationException("Difficulty defaults/INI creation self-test failed");

        foreach (Settings settings in new[] { new Settings(), defaults, Settings.LoadOrCreate(settingsPath) })
        {
            if (settings.MinNoteGapMs != 0 || settings.BeginnerMinNoteGapMs != 0 || settings.BeginnerOnlyEightNotes)
                throw new InvalidOperationException("Note filtering defaults self-test failed");
        }
        File.WriteAllText(settingsPath, "[Charts]\nMinNoteGapMs=99\n");
        Settings missingSettings = Settings.LoadOrCreate(settingsPath);
        if (missingSettings.MinNoteGapMs != 0 || missingSettings.BeginnerMinNoteGapMs != 0 || missingSettings.BeginnerOnlyEightNotes)
            throw new InvalidOperationException("Settings in unrelated sections should be ignored");

        File.WriteAllText(settingsPath, "[SongSelect]\nSongWheelDistanceScale=1.75\n");
        if (Settings.LoadOrCreate(settingsPath).SongWheelDistanceScale != 1.75f
            || defaults.SongWheelDistanceScale != 1.2f)
            throw new InvalidOperationException("Song wheel distance scale parsing/default self-test failed");

        foreach ((int Value, int Expected) in new[] { (300, 300), (750, 750), (100, 300), (6000, 5000) })
        {
            File.WriteAllText(settingsPath, $"[SongSelect]\nSongWheelTouchSelectTimeMs={Value}\n");
            Settings loaded = Settings.LoadOrCreate(settingsPath);
            if (loaded.SongWheelTouchSelectTimeMs != Expected
                || defaults.SongWheelTouchSelectTimeMs != 600
                || Math.Abs((loaded.SongWheelTouchSelectTimeMs / 1000f) - (Expected / 1000.0)) > 0.000001)
                throw new InvalidOperationException("Song wheel touch time parsing/units self-test failed");
        }

        foreach (ChartDifficultyCut cut in Enum.GetValues<ChartDifficultyCut>())
        {
            File.WriteAllText(settingsPath, $"[CustomSongs]\nDifficultiesCut={cut.ToString().ToLowerInvariant()}\n"
                + "MinNoteGapMs=45\nBeginnerOnlyEightNotes=true\nBeginnerMinNoteGapMs=234\n"
                + "[Charts]\nDifficultiesCut=invalid\nMinNoteGapMs=99\n"
                + "[Audio]\nMasterVolume=2\nMinNoteGapMs=88\n"
                + "[Game]\nPlayerName=SectionTest\n");
            Settings loaded = Settings.LoadOrCreate(settingsPath);
            if (loaded.DifficultiesCut != cut
                || loaded.MinNoteGapMs != 45 || loaded.BeginnerMinNoteGapMs != 234 || !loaded.BeginnerOnlyEightNotes
                || loaded.MasterVolume != 2 || loaded.PlayerName != "SectionTest")
                throw new InvalidOperationException("Difficulty INI parsing self-test failed: " + cut);
        }
        // Removed legacy keys: CasualOnlyEighthNotes / CasualMinNoteGapMs are no longer read.
        File.WriteAllText(settingsPath, "[CustomSongs]\nCasualOnlyEighthNotes=true\nCasualMinNoteGapMs=321\n");
        Settings legacySettings = Settings.LoadOrCreate(settingsPath);
        if (legacySettings.BeginnerMinNoteGapMs != 0 || legacySettings.BeginnerOnlyEightNotes)
            throw new InvalidOperationException("Removed Casual* beginner keys must be ignored");
        File.WriteAllText(settingsPath, "[CustomSongs]\nBeginnerOnlyEightNotes=false\nBeginnerMinNoteGapMs=123\n"
            + "CasualOnlyEighthNotes=true\nCasualMinNoteGapMs=321\n");
        Settings renamedSettings = Settings.LoadOrCreate(settingsPath);
        if (renamedSettings.BeginnerMinNoteGapMs != 123 || renamedSettings.BeginnerOnlyEightNotes)
            throw new InvalidOperationException("Renamed beginner settings should take precedence over legacy keys");
        foreach (string value in new[] { "invalid", "1", "BSC" })
        {
            ExpectInvalidValueReplaced(settingsPath, "CustomSongs", "DifficultiesCut", value);
        }

        string folder = Path.Combine(Path.GetTempPath(), "beatarenhax-difficulty-selftest-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(folder);
        try
        {
            for (int index = 1; index <= 4; index++)
                File.WriteAllText(Path.Combine(folder, $"chart{index}.dtx"),
                    $"#TITLE Difficulty test\n#DLEVEL {index}\n#BPM 120\n"
                    + "#WAV01 hit.wav\n#00012:01010000000000000000000000000000\n");

            (int[] Available, ChartDifficultyCut Cut, int ExpectedCasual, int ExpectedAdvanced, bool ReverseDLevels)[] cases =
            [
                (new[] { 1, 2, 3, 4 }, ChartDifficultyCut.Easiest, 1, 2, false),
                (new[] { 1, 2, 3, 4 }, ChartDifficultyCut.Hardest, 3, 4, false),
                (new[] { 1, 3, 4 }, ChartDifficultyCut.Easiest, 1, 3, false),
                (new[] { 1, 3, 4 }, ChartDifficultyCut.Hardest, 3, 4, false),
                (new[] { 1, 2 }, ChartDifficultyCut.Easiest, 1, 2, false),
                (new[] { 1, 2 }, ChartDifficultyCut.Hardest, 1, 2, false),
                (new[] { 3, 4 }, ChartDifficultyCut.Easiest, 3, 4, false),
                (new[] { 3, 4 }, ChartDifficultyCut.Hardest, 3, 4, false),
                (new[] { 1 }, ChartDifficultyCut.Easiest, 1, 1, false),
                (new[] { 1 }, ChartDifficultyCut.Hardest, 1, 1, false),
                (new[] { 1, 2, 3, 4 }, ChartDifficultyCut.Easiest, 4, 3, true),
                (new[] { 1, 2, 3, 4 }, ChartDifficultyCut.Hardest, 2, 1, true),
            ];
            foreach ((int[] Available, ChartDifficultyCut Cut, int ExpectedCasual, int ExpectedAdvanced, bool ReverseDLevels) in cases)
            {
                File.WriteAllText(Path.Combine(folder, "set.def"), "#TITLE Difficulty test\n"
                    + string.Join("\n", Available.AsEnumerable().Reverse().Select(index => $"#L{index}FILE: chart{index}.dtx")));
                if (ReverseDLevels)
                {
                    for (int index = 1; index <= 4; index++)
                        File.WriteAllText(Path.Combine(folder, $"chart{index}.dtx"),
                            $"#TITLE Difficulty test\n#DLEVEL {5 - index}\n#BPM 120\n"
                            + "#WAV01 hit.wav\n#00012:01010000000000000000000000000000\n");
                }
                Settings settings = new() { DifficultiesCut = Cut };
                SongLibrary library = new();
                library.Scan(folder, settings, Path.Combine(folder, "ids.txt"));
                if (library.Warnings.Count != 0 || library.Songs.Count != 1)
                    throw new InvalidOperationException("Difficulty fixture scan failed: " + string.Join("; ", library.Warnings));
                CustomSong song = library.Songs[0];
                if (song.CasualChart.SetIndex != ExpectedCasual || song.AdvancedChart.SetIndex != ExpectedAdvanced)
                    throw new InvalidOperationException($"Difficulty selection failed: available={string.Join(",", Available)}, "
                        + $"cut={Cut}; got {song.CasualChart.SetIndex}/{song.AdvancedChart.SetIndex} "
                        + $"with levels {string.Join(",", song.Charts.Select(chart => $"{chart.SetIndex}:{chart.DLevel}"))}");

                // The first visible chart gets the Beginner filters, the others do not.
                IReadOnlyList<CustomSongChart> visible = CustomChartSelection.Select(song.Charts, Cut);
                ConvertedChart Convert(int index)
                {
                    song.ReleaseConverted();
                    return song.GetConvertedChart(settings, file => 0, index).Chart;
                }
                int[] unfiltered = new int[visible.Count];
                for (int index = 0; index < visible.Count; index++)
                {
                    ConvertedChart converted = Convert(index);
                    unfiltered[index] = converted.AutoCount;
                    if (converted.PlayableCount != 2 || converted.Source.FilePath != visible[index].Path)
                        throw new InvalidOperationException($"Chart conversion self-test failed: cut={Cut}, index={index}, playable={converted.PlayableCount}");
                }
                foreach ((bool eighths, int beginnerGap, int gap, bool allFiltered) in new[]
                    { (true, 0, 0, false), (false, 234, 0, false), (true, 234, 0, false), (false, 0, 234, true), (false, 1, 234, true) })
                {
                    settings.BeginnerOnlyEightNotes = eighths;
                    settings.BeginnerMinNoteGapMs = beginnerGap;
                    settings.MinNoteGapMs = gap;
                    for (int index = 0; index < visible.Count; index++)
                    {
                        int removed = index == 0 || allFiltered ? 1 : 0;
                        ConvertedChart filtered = Convert(index);
                        if (filtered.PlayableCount != 2 - removed || filtered.AutoCount != unfiltered[index] + removed)
                            throw new InvalidOperationException($"Note filtering self-test failed: cut={Cut}, index={index}, eighths={eighths}, gaps={beginnerGap}/{gap}");
                    }
                }
            }

            File.WriteAllText(Path.Combine(folder, "chart1.dtx"),
                "#TITLE Single chart test\n#DLEVEL 80\n#BPM 120\n"
                + "#WAV01 hit.wav\n#00012:01010000000000000000000000000000\n"
                + "#00011:01010000000000000000000000000000\n");
            File.WriteAllText(Path.Combine(folder, "set.def"), "#TITLE Single chart test\n#L1FILE: chart1.dtx\n");
            foreach (ChartDifficultyCut cut in Enum.GetValues<ChartDifficultyCut>())
            {
                File.WriteAllText(settingsPath, $"[CustomSongs]\nDifficultiesCut={cut.ToString().ToLowerInvariant()}\n");
                Settings settings = Settings.LoadOrCreate(settingsPath);
                SongLibrary library = new();
                library.Scan(folder, settings, Path.Combine(folder, "ids.txt"));
                CustomSong song = library.Songs.Single();
                if (song.CasualChart != song.AdvancedChart || song.CasualLevel != song.AdvancedLevel
                    || song.CasualLevel != ChartConverter.ToGameLevel(80)
                    || song.GetConvertedChart(settings, file => 0, 0).Chart.PlayableCount != 4)
                    throw new InvalidOperationException("Single-chart equivalence self-test failed: " + cut);
            }

            for (int index = 1; index <= 4; index++)
                File.WriteAllText(Path.Combine(folder, $"chart{index}.dtx"),
                    $"#TITLE Difficulty test\n#DLEVEL {index}\n#BPM 120\n"
                    + "#WAV01 hit.wav\n#00012:01010000000000000000000000000000\n");
            File.Delete(Path.Combine(folder, "set.def"));
            SongLibrary standalone = new();
            standalone.Scan(folder, defaults, Path.Combine(folder, "ids.txt"));
            if (standalone.Songs.Count != 1 || standalone.Songs[0].CasualChart.SetIndex != 1
                || standalone.Songs[0].AdvancedChart.SetIndex != 2)
                throw new InvalidOperationException("Standalone DTX difficulty self-test failed");
            File.WriteAllText(Path.Combine(folder, "chart5.dtx"),
                "#TITLE Difficulty test\n#DLEVEL 5\n#BPM 120\n"
                + "#WAV01 hit.wav\n#00012:01010000000000000000000000000000\n");
            File.WriteAllText(Path.Combine(folder, "set.def"), "#TITLE Difficulty test\n"
                + string.Join("\n", Enumerable.Range(1, 5).Reverse()
                    .Select(index => $"#L{index}LABEL: Label {index}\n#L{index}FILE: chart{index}.dtx")));
            foreach ((ChartDifficultyCut cut, int[] expected) in new[]
            {
                (ChartDifficultyCut.Easiest, new[] { 1, 2, 3, 4 }),
                (ChartDifficultyCut.Hardest, new[] { 2, 3, 4, 5 }),
            })
            {
                SongLibrary fiveChartLibrary = new();
                fiveChartLibrary.Scan(folder, new Settings { DifficultiesCut = cut }, Path.Combine(folder, "ids.txt"));
                CustomSong set = fiveChartLibrary.Songs.Single();
                IReadOnlyList<CustomSongChart> selected = CustomChartSelection.Select(set.Charts, cut);
                if (!selected.Select(chart => chart.SetIndex).SequenceEqual(expected)
                    || selected.Any(chart => chart.Label != "Label " + chart.SetIndex))
                    throw new InvalidOperationException("Five-chart set.def selection failed: " + cut);
                Settings conversionSettings = new() { DifficultiesCut = cut, BeginnerMinNoteGapMs = 234 };
                for (int i = 0; i < selected.Count; i++)
                {
                    ConvertedCustomChart converted = set.GetConvertedChart(conversionSettings, file => 0, i);
                    if (converted.Definition.SetIndex != expected[i]
                        || converted.Chart.Source.FilePath != selected[i].Path
                        || converted.Chart.PlayableCount != (i == 0 ? 1 : 2)
                        || converted.Chart.Midi == null
                        || !converted.ParamJson.Contains(ChartConverter.ChipLabelPrefix + "1")
                        || converted.WavToNote.Count != 1
                        || !ReferenceEquals(converted, set.GetConvertedChart(conversionSettings, file => 0, i)))
                        throw new InvalidOperationException($"Four-chart conversion failed: {cut}, index {i}");
                }
                try
                {
                    _ = set.GetConvertedChart(conversionSettings, file => 0, selected.Count);
                    throw new InvalidOperationException("Unavailable chart was converted.");
                }
                catch (ArgumentOutOfRangeException) { }
                if (cut == ChartDifficultyCut.Easiest)
                {
                    ConvertedCustomChart advanced = set.GetConvertedChart(conversionSettings, file => 0, 1);
                    conversionSettings.DifficultiesCut = ChartDifficultyCut.Hardest;
                    ConvertedCustomChart casual = set.GetConvertedChart(conversionSettings, file => 0, 0);
                    if (advanced.Definition.SetIndex != 2 || casual.Definition.SetIndex != 2
                        || advanced.Chart.PlayableCount != 2 || casual.Chart.PlayableCount != 1
                        || casual.Chart.AutoCount != advanced.Chart.AutoCount + 1
                        || ReferenceEquals(advanced, casual))
                        throw new InvalidOperationException("First-chart filtering must follow the selected cut.");
                    conversionSettings.DifficultiesCut = cut;
                }
                set.ReleaseConverted();
                if (set.GetConvertedChart(conversionSettings, file => 0, 0).Chart.PlayableCount != 1)
                    throw new InvalidOperationException("Four-chart conversion after release failed.");
            }
            Console.WriteLine($"Difficulty settings/selection/conversion self-test passed ({cases.Length} chart combinations)");
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    // ---- tests added in the code-health pass ----

    private static void RegisterNewChartTests()
    {
        Check("Mid-measure #STOP delays later chips", RunMidMeasureStopSelfTest);
        Check("BPM <= 0 changes are ignored", RunInvalidBpmSelfTest);
        Check("Audio mixer clock after pause -> stop -> start", RunMixerClockSelfTest);
        Check("DTX text encoding detection", RunTextEncodingSelfTest);
        Check("DTX #SETRANDOM", RunSetRandomSelfTest);
        Check("Custom song ID file round trip and collisions", RunSongIdFileSelfTest);
        Check("Sound overflow remapping (>127 sounds)", RunRemapOverflowSelfTest);
        Check("PNG decoder", RunPngDecoderSelfTest);
    }

    private static DtxChart SyntheticChart(int maxMeasure) => new()
    {
        Directory = Path.GetTempPath(),
        FilePath = Path.Combine(Path.GetTempPath(), "selftest.dtx"),
        MaxMeasure = maxMeasure,
        Bpm = 120,
    };

    // Covers: ChartConverter placing chips through ChartTimeline.MeasureTick, so a #STOP in the middle
    // of a measure delays the chips after it in the same measure (and later measures), but not a chip
    // exactly on the stop.
    private static void RunMidMeasureStopSelfTest()
    {
        DtxChart chart = SyntheticChart(2);
        chart.Wavs[1] = new DtxWav { File = "stop-selftest-missing.wav" };
        chart.StopDefs[1] = 192; // a quarter note: 500 ms at 120 BPM
        chart.Chips.Add(new DtxChip { Measure = 1, Frac = 0.25, Channel = 0x09, Value = 1 });
        foreach ((int measure, double frac) in new[] { (1, 0.0), (1, 0.25), (1, 0.5), (1, 0.75), (2, 0.0) })
            chart.Chips.Add(new DtxChip { Measure = measure, Frac = frac, Channel = 0x12, Value = 1 });
        chart.Chips.Add(new DtxChip { Measure = 1, Frac = 0.5, Channel = 0x01, Value = 1 });

        ConvertedChart converted = new ChartConverter(new Settings(), _ => 0).Prepare(chart, false);
        double[] times = [.. converted.Notes.Where(note => note.Channel == 0x12).Select(note => note.TimeMs).OrderBy(t => t)];
        if (times.Length != 5) throw new InvalidOperationException($"Expected 5 snare notes, got {times.Length}.");
        double[] expected = [0, 500, 1500, 2000, 2500];
        for (int i = 0; i < expected.Length; i++)
            if (Math.Abs(times[i] - times[0] - expected[i]) > 1)
                throw new InvalidOperationException(
                    $"Note {i} is {times[i] - times[0]:0.#} ms after the first, expected {expected[i]} ms (STOP ignored?).");
        ScheduledSound bgm = converted.Schedule.Single(sound => !sound.FromNote);
        if (Math.Abs(bgm.TimeMs - times[2]) > 1)
            throw new InvalidOperationException("An automatic sound after a mid-measure STOP was not delayed.");
    }

    // Covers: ChartTimeline ignoring BPM changes <= 0 (with a warning) instead of producing Infinity/NaN.
    private static void RunInvalidBpmSelfTest()
    {
        DtxChart chart = SyntheticChart(4);
        chart.Wavs[1] = new DtxWav { File = "bpm-selftest-missing.wav" };
        chart.BpmDefs[1] = 0;
        chart.BpmDefs[2] = -60;
        chart.Chips.Add(new DtxChip { Measure = 1, Frac = 0, Channel = 0x08, Value = 1 });
        chart.Chips.Add(new DtxChip { Measure = 2, Frac = 0.5, Channel = 0x08, Value = 2 });
        for (int measure = 1; measure <= 4; measure++)
            chart.Chips.Add(new DtxChip { Measure = measure, Frac = 0, Channel = 0x12, Value = 1 });

        ConvertedChart converted = new ChartConverter(new Settings(), _ => 0).Prepare(chart, false);
        ChartConverter.Finish(converted, GameParamWriter.AssignNotes([converted.Notes]));
        double[] times = [.. converted.Notes.Select(note => note.TimeMs).OrderBy(t => t)];
        if (times.Length != 4 || times.Any(t => !double.IsFinite(t)) || !double.IsFinite(converted.LengthMs)
            || converted.Midi == null)
            throw new InvalidOperationException("An invalid BPM produced non-finite note times or no MIDI.");
        for (int i = 1; i < times.Length; i++)
            if (Math.Abs(times[i] - times[i - 1] - 2000) > 1)
                throw new InvalidOperationException($"An invalid BPM changed the tempo: measure gap {times[i] - times[i - 1]:0.#} ms.");
        if (!chart.Warnings.Concat(converted.Warnings).Any(w => w.Contains("BPM", StringComparison.OrdinalIgnoreCase)
            && w.Contains("invalid", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("An ignored BPM change did not produce a warning.");
    }

    // Covers: AudioMixer clearing its frozen (paused) clock in StartSong/StopSong. The mixer is used
    // without a device: Dispose stops any WASAPI thread, then Read is driven by hand.
    private static void RunMixerClockSelfTest()
    {
        using AudioMixer mixer = new(40);
        mixer.Dispose();
        System.Threading.Thread.Sleep(50);
        int channels = mixer.WaveFormat.Channels;
        int frames = mixer.SampleRate / 10; // 100 ms per Read
        float[] buffer = new float[frames * channels];
        void Render(int times)
        {
            for (int i = 0; i < times; i++) _ = mixer.Read(buffer, 0, buffer.Length);
        }
        void Expect(double expectedMs, string stage)
        {
            double actual = mixer.SongTimeMs;
            if (Math.Abs(actual - expectedMs) > 1)
                throw new InvalidOperationException($"{stage}: song time {actual:0.#} ms, expected {expectedMs} ms.");
        }

        mixer.StartSong([], 1f);
        Render(10);
        Expect(1000, "playing");
        mixer.PauseSong();
        Render(3);
        Expect(1000, "paused");
        mixer.StopSong();
        Render(1);
        Expect(0, "stopped");
        mixer.StartSong([], 1f);
        Render(2);
        Expect(200, "restarted after pause -> stop");
        mixer.PauseSong();
        mixer.StartSong([], 1f);
        Render(1);
        Expect(100, "restarted straight from pause");
    }

    // Covers: BOM, UTF-8 and Shift-JIS detection in DtxChart.ReadText, including 0xF8-0xFF lead bytes
    // that are never valid UTF-8.
    private static void RunTextEncodingSelfTest()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Encoding shiftJis = Encoding.GetEncoding(932);
        const string title = "テスト曲 ♪";
        string path = TempPath("beatarenhax-encoding-selftest-", ".dtx");
        try
        {
            void Expect(byte[] bytes, string expected, string label)
            {
                File.WriteAllBytes(path, bytes);
                string text = DtxChart.ReadText(path);
                if (text != expected) throw new InvalidOperationException($"{label}: read '{text}', expected '{expected}'.");
            }
            string line = "#TITLE " + title + "\n";
            Expect(new UTF8Encoding(false).GetBytes(line), line, "UTF-8 without BOM");
            Expect([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(line)], line, "UTF-8 with BOM");
            Expect([0xFF, 0xFE, .. Encoding.Unicode.GetBytes(line)], line, "UTF-16 LE BOM");
            Expect(shiftJis.GetBytes(line), shiftJis.GetString(shiftJis.GetBytes(line)), "Shift-JIS");
            Expect(Encoding.UTF8.GetBytes("#TITLE \U0001F3B5\n"), "#TITLE \U0001F3B5\n", "UTF-8 four-byte sequence");
            Expect(Encoding.ASCII.GetBytes("#TITLE plain\n"), "#TITLE plain\n", "ASCII");
            byte[] invalidLead = [.. Encoding.ASCII.GetBytes("#TITLE "), 0xF8, 0x80, 0x80, (byte)'\n'];
            Expect(invalidLead, shiftJis.GetString(invalidLead), "0xF8 lead byte (not UTF-8)");

            File.WriteAllBytes(path, shiftJis.GetBytes(line));
            if (DtxChart.Load(path, headerOnly: true).Title != title)
                throw new InvalidOperationException("A Shift-JIS title was not decoded.");
        }
        finally { TryDelete(path); }
    }

    // Covers: #SETRANDOM fixing the value tested by #IF, inside and outside #RANDOM, ignored in an
    // inactive branch, and warning on invalid values.
    private static void RunSetRandomSelfTest()
    {
        string path = TempPath("beatarenhax-setrandom-selftest-", ".dtx");
        try
        {
            File.WriteAllText(path, string.Join("\n",
            [
                "#SETRANDOM 2",
                "#IF 1",
                "#TITLE One",
                "#ENDIF",
                "#IF 2",
                "#TITLE Two",
                "#ENDIF",
                "#SETRANDOM 1",
                "#IF 2",
                "#SETRANDOM 2",
                "#ENDIF",
                "#IF 1",
                "#ARTIST Kept",
                "#ENDIF",
                "#RANDOM 5",
                "#SETRANDOM 3",
                "#IF 3",
                "#WAV01 hit.wav",
                "#00112:01",
                "#ENDIF",
                "#ENDRANDOM",
                "#SETRANDOM x",
            ]));
            foreach (int fixedValue in new[] { 1, 5 })
            {
                DtxChart chart = DtxChart.Load(path, random: new FixedRandom(fixedValue));
                if (chart.Title != "Two" || chart.Artist != "Kept" || chart.Chips.Count != 1
                    || !chart.Warnings.Any(w => w.Contains("Invalid #SETRANDOM")))
                    throw new InvalidOperationException($"#SETRANDOM self-test failed (random {fixedValue}): title='{chart.Title}', "
                        + $"artist='{chart.Artist}', chips={chart.Chips.Count}, warnings={string.Join("; ", chart.Warnings)}");
            }
        }
        finally { TryDelete(path); }
    }

    // Covers: SongLibrary ID file round trip (stable IDs, file unchanged on rescan), new songs skipping
    // IDs already in the file (including folders that disappeared), and the custom ID upper limit.
    private static void RunSongIdFileSelfTest()
    {
        string root = Path.Combine(Path.GetTempPath(), "beatarenhax-ids-selftest-" + Guid.NewGuid().ToString("N"));
        string ids = Path.Combine(Path.GetTempPath(), "beatarenhax-ids-selftest-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            foreach (string name in new[] { "A", "B" })
            {
                _ = Directory.CreateDirectory(Path.Combine(root, name));
                File.WriteAllText(Path.Combine(root, name, "chart.dtx"), "#TITLE Song " + name + "\n#DLEVEL 50\n#BPM 120\n");
            }
            Dictionary<string, int> Scan(Settings settings, out SongLibrary library)
            {
                library = new SongLibrary();
                library.Scan(root, settings, ids);
                return library.Songs.ToDictionary(song => Path.GetFileName(song.Folder), song => song.Id);
            }

            Dictionary<string, int> first = Scan(new Settings(), out _);
            if (first.Count != 2 || first["A"] != 5000 || first["B"] != 5001)
                throw new InvalidOperationException("Initial IDs: " + string.Join(", ", first.Select(p => p.Key + "=" + p.Value)));
            string saved = File.ReadAllText(ids);
            Dictionary<string, int> again = Scan(new Settings(), out _);
            if (again["A"] != 5000 || again["B"] != 5001 || File.ReadAllText(ids) != saved)
                throw new InvalidOperationException("A rescan changed stable IDs or rewrote the ID file.");

            // A stale entry keeps its ID reserved, and a song already listed keeps its ID.
            File.WriteAllText(ids, "; header\n5000\tgone\n5002\tb\n");
            Dictionary<string, int> collided = Scan(new Settings(), out SongLibrary library);
            if (collided["A"] != 5001 || collided["B"] != 5002 || library.ById[5001] != library.Songs.Single(song => Path.GetFileName(song.Folder) == "A"))
                throw new InvalidOperationException("ID collision handling: " + string.Join(", ", collided.Select(p => p.Key + "=" + p.Value)));
            string rewritten = File.ReadAllText(ids);
            if (!rewritten.Contains("5000\tgone") || !rewritten.Contains("5001\ta") || !rewritten.Contains("5002\tb"))
                throw new InvalidOperationException("The ID file lost an entry: " + rewritten);

            // The last valid custom ID is used, past it songs are skipped with a warning.
            File.Delete(ids);
            Dictionary<string, int> limited = Scan(new Settings { FirstSongId = SongIds.MaxCustom }, out library);
            if (limited.Count != 1 || limited["A"] != SongIds.MaxCustom
                || !library.Warnings.Any(w => w.Contains("Too many custom songs")))
                throw new InvalidOperationException("Custom ID limit self-test failed.");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
            TryDelete(ids);
        }
    }

    // Covers: GameParamWriter.AssignNotes capping at 127 game notes, and ChartNoteSimplifier.RemapOverflow
    // moving the remaining playable notes to their lane's most-used mapped sound (or making them
    // automatic when the lane has none), so MIDI is still written.
    private static void RunRemapOverflowSelfTest()
    {
        List<ChartNote> notes = [];
        int tick = 0;
        for (int wav = 1; wav <= 140; wav++)
        {
            int repeats = wav == 1 ? 5 : wav <= 127 ? 2 : 1;
            for (int i = 0; i < repeats; i++)
                notes.Add(new ChartNote { Tick = tick += 120, WavId = wav, Lane = GameLane.SD, Playable = true });
        }
        Dictionary<int, int> map = GameParamWriter.AssignNotes([notes]);
        if (map.Count != 127 || map.Values.Distinct().Count() != 127 || map.Values.Min() != 1 || map.Values.Max() != 127
            || !map.ContainsKey(1) || map.Keys.Any(wav => wav > 127))
            throw new InvalidOperationException("AssignNotes did not keep the 127 most used sounds.");

        ChartNoteSimplifier.RemapOverflow(notes, map);
        if (notes.Any(note => note.Playable && !map.ContainsKey(note.WavId))
            || notes.Count(note => note.Playable) != notes.Count
            || notes.Skip(notes.Count - 13).Any(note => note.WavId != 1))
            throw new InvalidOperationException("Overflow notes were not remapped to the lane's most used sound.");

        List<ChartNote> orphan = [new ChartNote { Tick = 0, WavId = 500, Lane = GameLane.HT, Playable = true }];
        ChartNoteSimplifier.RemapOverflow(orphan, map);
        if (orphan[0].Playable) throw new InvalidOperationException("An unmapped note on a lane without sounds stayed playable.");
    }

    // Covers: PngDecoder producing full-resolution RGBA rows bottom-up (Unity's texture order), the
    // Sub/Up filters, and null for non-PNG or corrupt data.
    private static void RunPngDecoderSelfTest()
    {
        // 2x2 RGBA8. Top row: red, half-transparent green. Bottom row: blue, transparent white.
        byte[] top = [255, 0, 0, 255, 0, 255, 0, 128];
        byte[] bottom = [0, 0, 255, 255, 255, 255, 255, 0];
        byte[] raw = new byte[2 * 9];
        raw[0] = 1; // Sub
        for (int i = 0; i < 8; i++) raw[1 + i] = (byte)(top[i] - (i >= 4 ? top[i - 4] : 0));
        raw[9] = 2; // Up
        for (int i = 0; i < 8; i++) raw[10 + i] = (byte)(bottom[i] - top[i]);
        byte[] png = BuildPng(2, 2, 8, 6, raw);

        byte[] rgba = BeatArenhax.Images.PngDecoder.Decode(png, out int width, out int height);
        if (rgba == null || width != 2 || height != 2 || rgba.Length != 16)
            throw new InvalidOperationException("A valid 2x2 RGBA PNG was not decoded.");
        byte[] expected = [.. bottom, .. top];
        if (!rgba.SequenceEqual(expected))
            throw new InvalidOperationException("Decoded pixels are wrong or not bottom-up: " + string.Join(",", rgba));

        if (BeatArenhax.Images.PngDecoder.Decode(SyntheticVrm.TinyPng, out width, out height) == null || width != 2 || height != 2)
            throw new InvalidOperationException("The fixture PNG was not decoded.");
        foreach (byte[] junk in new[] { png[..20], [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, 0x4A, 0x46, 0x49, 0x46], [] })
            if (BeatArenhax.Images.PngDecoder.Decode(junk, out _, out _) != null)
                throw new InvalidOperationException("Non-PNG data was decoded.");
    }

    private static byte[] BuildPng(int width, int height, byte bitDepth, byte colorType, byte[] filteredRows)
    {
        using MemoryStream png = new();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        void Chunk(string type, byte[] data)
        {
            byte[] header = new byte[8];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header, data.Length);
            _ = Encoding.ASCII.GetBytes(type, 0, 4, header, 4);
            png.Write(header);
            png.Write(data);
            byte[] crc = new byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32([.. header[4..], .. data]));
            png.Write(crc);
        }
        byte[] ihdr = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = bitDepth;
        ihdr[9] = colorType;
        Chunk("IHDR", ihdr);
        using MemoryStream compressed = new();
        using (System.IO.Compression.ZLibStream zlib = new(compressed, System.IO.Compression.CompressionLevel.Optimal, true))
            zlib.Write(filteredRows);
        Chunk("IDAT", compressed.ToArray());
        Chunk("IEND", []);
        return png.ToArray();
    }

    private static uint Crc32(byte[] data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }
        return ~crc;
    }
}
