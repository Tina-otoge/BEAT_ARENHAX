using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Extensions.Configuration;

namespace BeatArenhax
{
    public enum ChartDifficultyCut
    {
        Easiest,
        Hardest,
    }

    public enum SpectatorCamera
    {
        VR,
        ThirdPerson,
    }

    public sealed class Settings
    {
        public string SongPath = "DTXFiles";
        public bool LoadVideos = true;
        public float CenterVideoDim = 0.75f;
        public bool DecimalNotation = true;
        public bool DisplayFolderName = true;
        public bool DisplayFolderPicker = true;
        // Vanilla song template to use as a base, affects stage environment (penlights,
        // colors, animations, band members, and other stage elements)
        // Empty = random
        public string TemplateSong = "";
        public int FirstSongId = 5000;
        public ChartDifficultyCut DifficultiesCut = ChartDifficultyCut.Easiest;
        public int MinNoteGapMs = 0;
        public int BeginnerMinNoteGapMs = 0;
        public bool BeginnerOnlyEightNotes = false;
        public bool RideOnRightCymbal = true;
        public int MinimumTimeBeforeFirstNoteMs = 2500;
        public PedalBinding LeftPedal = PedalBinding.Parse("", "", "");
        public PedalBinding RightPedal = PedalBinding.Parse("", "", "");
        public bool LeftPedalEnable = true;
        public bool RightPedalEnable = true;

        // A pedal is playable only when enabled and a binding exists; otherwise its
        // notes play automatically.
        public bool LeftPedalActive => LeftPedalEnable && LeftPedal.Enabled;
        public bool RightPedalActive => RightPedalEnable && RightPedal.Enabled;

        public float MasterVolume = 1.0f;
        public float BgmVolume = 1.0f;
        public float DrumVolume = 1.0f;
        public int AudioLatencyMs = 40;
        public int AudioOffsetMs = 0;
        public bool ForceQuitOnSignal = true;
        public bool QuitButton = true;
        public float GameplayPanelOpacity = 1.0f;
        public float StoolHeight = -0.1f;
        public float StoolOffsetX = 0f;
        public float StoolOffsetZ = -0.3f;
        public bool AutoOfflineMode = true;
        public bool SkipTitleScreen = true;
        public bool SkipCautionScreen = false;
        public bool SkipPostGameGesture = false;
        public bool SkipPreGameGesture = false;
        public bool GrabWithoutWait = true;
        public bool GrabWithoutVibration = true;
        public bool ShowSongPanelInFrontByDefault = true;
        public bool MoveResultMenuToTheSide = true;
        public bool ShowDifficultyOnResultScreen = true;
        public bool DisplayFastSlow = true;
        public bool DisplayFastSlowOnPerfects = false;
        public bool VirtualScreenEnable = false;
        public string VirtualScreen = "";
        public float VirtualScreenScale = 1f;
        public float VirtualScreenOffsetY = 0f;
        public float VirtualScreenDistanceScale = 1f;
        public float VirtualScreenBackgroundOpacity = 0.9f;
        public bool VirtualScreenShowAuto = true;
        public bool VirtualScreenGrayAuto = true;
        public bool UnlockAllAvatarParts = true;
        public bool UnlockCampaignRewards = false;
        public bool HideButtonsUnavailableOffline = true;
        public string PlayerName = "";
        public SpectatorCamera SpectatorCamera = SpectatorCamera.ThirdPerson;
        public bool SpectatorThirdPersonKeyboardMouseControl = true;
        public bool SpectatorCinematicGameplay = false;
        public CinematicShot[] SpectatorCinematicCameraTypes = Enum.GetValues<CinematicShot>();
        public bool SpectatorOverlay = true;
        public bool SpectatorCustomTitle = true;
        public bool SpectatorShowVirtualScreen = false;
        public int SpectatorWidth = 1024;
        public int SpectatorHeight = 768;
        public bool ShowStats = true;
        public int SongWheelColumns = 5;
        public float SongWheelRadiusScale = 1.0f;
        public float SongWheelDistanceScale = 1.2f;
        public bool SongWheelForwardOnly = true;
        public float SongWheelForwardArc = 120f;
        public bool SongWheelRememberPosition = true;
        public bool SongWheelPlayPreviewByTouching = true;
        public int SongWheelTouchSelectTimeMs = 600;
        public bool LazySongWheel = true;
        public bool BackgroundJacketDecoding = true;
        public bool PlayerInfoOnlyPlayedCustomSongs = true;
        public bool PlayerInfoHideCustomSongs = false;
        // Master switch for custom avatars. Off = the game's own avatars, no picker, no song panel slots.
        public bool CustomAvatarsEnable = true;
        // Custom VRM/glTF avatars, dropped into this folder (relative to the game folder).
        public string CustomAvatarsPath = "CustomAvatars";
        // Which custom avatar (file id) is applied to each band slot. Empty = the game's own avatar.
        // Second/Third are the two band members other than you (guitar and bass in most songs).
        public string CustomAvatarPlayer = "";
        public string CustomAvatarSecond = "";
        public string CustomAvatarThird = "";

        /// <summary>Values that could not be read, with what was used instead.</summary>
        public List<string> Warnings { get; } = [];

        internal static readonly string DefaultIni = $"""
            ; BEAT ARENHAX {BuildInfo.Version}, if you are running a different version, read the changelog to review any change in the config file format

            [CustomSongs]
            ; Custom songs folder, recursively scanned for DTX charts
            ; Default = DTXFiles
            Path=DTXFiles

            ; Replaces stage animations with DTX videos
            LoadVideos=1

            ; Makes the center video less bright
            CenterVideoDim=0.75

            ; Replaces level display for custom chart to support decimal notation
            DecimalNotation=1

            ; Displays the DTX folder name from which each chart is from at multiple
            ; locations in the UI
            DisplayFolderName=1

            ; Sub panel displayed when the song wheel is open that allows filtering by
            ; folder and searching using a keyboard.
            DisplayFolderPicker=1

            ; Vanilla song template to use as a base, affects stage environment (penlights,
            ; colors, animations, band members, and other stage elements)
            ; Empty = random
            TemplateSong=

            ; First music id used for custom songs, to avoid collisions with originals.
            FirstSongId=5000

            ; We support up to 4 difficulties for now, use this to select between the bottom
            ; 4 or the top 4
            ; Values = easiest, hardest
            DifficultiesCut=easiest

            ; Minimum gap between notes on the same pad
            MinNoteGapMs=0

            ; Same but only for Beginner charts
            BeginnerMinNoteGapMs=0

            ; Keeps only the eighth notes of Beginner charts, other notes are played
            ; automatically
            BeginnerOnlyEightNotes=0

            ; Ride cymbal goes to the right cymbal pad (0 = played automatically)
            RideOnRightCymbal=1

            ; Charts that start earlier than this get empty measures added at the beginning
            MinimumTimeBeforeFirstNoteMs=2500


            [Pedals]
            ; Add pedal support for custom songs

            ; When all bindings are empty, the notes are played automatically instead

            ; Valid keys: a, b, c, ..., z, 0, 1, ..., 9, space, enter, left, right, up,
            ; down, F1, F2, ..., F15, left ctrl, right ctrl, left shift, right shift, left alt, right alt,
            ; mouseleft, mouseright, mousemiddle, mouse3, mouse4, mouse5, mouse6

            ; Valid buttons: 1...20 or A, B, X, Y, LB, RB, Back, Start, LS, RS.

            ; Valid MIDI notes: 0-127 on any channel/device; positive-velocity Note On.

            ; Enable=0 plays the pedal automatically, even if it has a binding

            LeftPedalEnable=1
            LeftPedalKey=
            LeftPedalButton=
            LeftPedalMIDI=

            RightPedalEnable=1
            RightPedalKey=
            RightPedalButton=
            RightPedalMIDI=


            [Audio]
            ; The mod adds a custom audio engine to be able to play DTX charts audio,
            ; including the various formats and multiple audio channels.
            ; 1 = unchanged, up to 4
            MasterVolume=1
            BgmVolume=1
            DrumVolume=1

            ; WASAPI buffer. Lower = more responsive hit sounds, too low = crackles.
            AudioLatencyMs=40

            ; Positive values make the notes arrive later relative to the music.
            AudioOffsetMs=0


            [Game]
            ; Name shown in game (score boards, replays). Leave empty to use the game's own name.
            ; Default =
            PlayerName=

            ; Used to be provided by the server
            UnlockAllAvatarParts=1

            ; These ones you can get just by playing the game normally
            UnlockCampaignRewards=0

            ; Adds a quit button in the main menu
            QuitButton=1

            ; Skips the popup that asks you to choose between rebooting or going offline at
            ; startup since the servers are down.
            AutoOfflineMode=1

            ; Skips the KONAMI / BEAT ARENA logo intro at startup
            SkipTitleScreen=1

            ; Add a timing indicator (FAST / SLOW) above the drums
            DisplayFastSlow=1
            DisplayFastSlowOnPerfects=0

            ; Makes you able to grab the song panel immediately, without having to wait for
            ; the usual hover activation animation
            GrabWithoutWait=1

            ; Disable vibration on this very same panel
            GrabWithoutVibration=1

            ; The grabbable song panel (where you pick the difficulty) spawns to your left by
            ; default; this places it directly in front of you instead. Dragging still works
            ; and stays put for that lobby session.
            ShowSongPanelInFrontByDefault=1

            ; The quit/retry/save menu that appears when a song ends blocks the view of your
            ; score result, this patch moves it to the side
            MoveResultMenuToTheSide=1

            ; Add the difficulty name and level to the result screen
            ShowDifficultyOnResultScreen=1

            ; Hide all buttons that only work online ("Members search", "Following", ...)
            HideButtonsUnavailableOffline=1

            ; Changes the opacity of the background panel during gameplay, the one under the
            ; judges and combo count. Turn it to 0 for better view of background videos.
            GameplayPanelOpacity=1

            ; In case the drum stool is not properly aligned with your butt
            ; Negative value = lower position
            StoolHeight=-0.1
            ; Positive = left, negative = right
            StoolOffsetX=0
            ; Negative = more behind you, positive = more in front of you
            StoolOffsetZ=-0.3

            ; Skip the caution screen (controller / sitting-down warnings)
            ; NOT RECOMMENDED: This will drop you in the lobby instantly, before objects are
            ; properly initialized. You will see flashing objects as they load. Jarring in
            ; VR.
            SkipCautionScreen=0

            ; Skip the 'make a gesture to each member and start playing' wait before a song.
            ; Not needed if you disable it in the main game options instead.
            SkipPreGameGesture=0

            ; Skip the 'send your impression to the members' countdown after a song and go
            ; straight to the score.
            ; Not needed if you disable it in the main game options instead.
            SkipPostGameGesture=0

            ; Force close the game when a close signal is received
            ForceQuitOnSignal=1


            [VirtualScreen]
            ; When enabled, replaces the 3D note with a flat screen, simulating traditional
            ; DTXMania gameplay. Needs a DTXMania skin to work. See VirtualScreen.Path.
            ; Default = 0
            Enable=0

            ; Path to your DTXMania skin folder, mandatory to enable the virtual screen feature
            ; Default =
            Path=

            Scale=1

            ; Positive = moves the screen up, negative = moves it down
            OffsetY=0

            ; Bigger number = further away from the player
            DistanceScale=1

            ; Lanes background opacity
            ; Default = 0.9
            BackgroundOpacity=0.9

            ; Displays automatic notes (pedals if you didn't bind them)
            ShowAuto=1

            ; Displays automatic notes in black and white
            GrayAuto=1


            [Spectator]
            ; You can customize the desktop window here. These settings do not affect the
            ; VR headset view.

            ; Change the desktop spectator window size
            ; Default = 1024
            Width=1024
            ; Default = 768
            Height=768

            ; Adds an overlay with the current song and current judges
            Overlay=1

            ; Set the desktop window title to BEAT ARENA, and include the current song while it is playing.
            CustomTitle=1

            ; Places the camera behind the player
            ThirdPerson=1

            ; Adds keyboard/mouse controls for the ThirdPerson camera.
            ; Left click + drag = rotate
            ; Right click + drag = Move up and down
            ; WASD or ZQSD or Arrow keys = Move
            ; Space = Reset
            ThirdPersonKeyboardMouseControl=1

            ; Randomly moves around the stage during gameplay, using presets
            CinematicGameplay=0

            ; Allowed values = Standard, ArcUp, ArcDown, High, Low, BackLeft, BackRight,
            ; PlayerFirstPerson, NpcFirstPerson
            ; Separate multiple values with commas.
            ; Empty = allows all camera types
            CinematicCameraTypes=

            ; Show the virtual screen (see section above) in the spectator window.
            ; Otherwise, spectators will see the 3D notes, even if the player is using the
            ; DTXMania virtual screen instead.
            ; Default = 0
            ShowVirtualScreen=0


            [SongSelect]
            ; Show song levels and grades on jackets
            ShowStats=1

            ; Reopen the song wheel where you left it instead of at the first row
            SongWheelRememberPosition=1

            ; Preview songs by touching their jacket, instead of having to select them.
            SongWheelPlayPreviewByTouching=1

            ; How long a song's plate must be touched before the song is selected.
            ; Longer values makes it easier to trigger PreviewByTouching without
            ; accidentally selecting the song.
            ; Vanilla = 300
            SongWheelTouchSelectTimeMs=600

            ; Lay each row on an arc in front of you instead of all around you (rows no
            ; longer spin left/right).
            SongWheelForwardOnly=1

            ; Width of the arc when using Forward mode. 360 = full circle = vanilla.
            SongWheelForwardArc=120

            ; Songs per row, when in forward mode, a lower number is better.
            ; Vanilla = 9.
            SongWheelColumns=5

            ; Expands the circle on which the songs are arranged
            SongWheelRadiusScale=1

            ; Bigger value = song wheel spawns further away from the player
            SongWheelDistanceScale=1.2


            [Performance]
            ; Big libraries cause the games to be slow to load. These patches have no known
            ; negative side effects, so it is recommended to keep them all enabled, no
            ; matter the size of your song library.

            ; Spawn song wheel items as inactive, mark them active only when shown.
            ; On a 1200+ library, sped up loading from 32s to 1s.
            LazySongWheel=1

            ; Decode PNG jackets on background threads at startup.
            ; On a 1200+ library, sped up loading from 7s to 1s.
            BackgroundJacketDecoding=1

            ; In the main menu, there is a "Player Info" button that shows you your score on
            ; every song in the game. This setting restricts the custom songs that appears
            ; there to only the ones you have played.
            ; On a 1200+ library, the cost of loading the entire list was 20s.
            PlayerInfoOnlyPlayedCustomSongs=1

            ; Affects the same list, but removes all custom songs instead, no matter if you
            ; have played them or not.
            PlayerInfoHideCustomSongs=0


            [CustomAvatars]
            ; When disabled, the game's own avatars are used: no custom avatars are
            ; applied, and no avatar menus or song panel slots are added. Needs a restart.
            ; Default = 1
            Enable=1

            ; Drop .vrm (VRM 0.x/1.0), .glb (glTF 2.0 binary) or .fbx (binary or ASCII) avatars into
            ; this folder, relative to the game folder. They appear in the lobby under Main menu >
            ; Switch avatar > Custom, and can be assigned to the guitar and bass players from
            ; the song panel.
            Path=CustomAvatars

            ; Applied avatar files (relative to the folder above). Empty = the game's own avatar.
            ; Player = you. Second/Third = the two band members other than you (the guitar and bass
            ; player in most songs). Assign them by touching their plate on the song panel.
            Player=
            Second=
            Third=

            """.ReplaceLineEndings();

        private delegate bool TryParse<T>(string text, out T value);

        private static HashSet<string> KnownKeys()
        {
            using MemoryStream ini = new(Encoding.UTF8.GetBytes(DefaultIni));
            HashSet<string> keys = new(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, string> entry in new ConfigurationBuilder().AddIniStream(ini).Build().AsEnumerable())
                if (entry.Value != null) _ = keys.Add(entry.Key);
            return keys;
        }

        /// <param name="path">The ini, created with the defaults when it does not exist.</param>
        /// <param name="overrides">Values used instead of the ini's for this session; never written to the ini.</param>
        public static Settings LoadOrCreate(string path, IReadOnlyList<(string Section, string Key, string Value)> overrides = null)
        {
            Settings s = new();
            if (!File.Exists(path)) File.WriteAllText(path, DefaultIni, new UTF8Encoding(false));
            Dictionary<string, string> overridden = new(StringComparer.OrdinalIgnoreCase);
            if (overrides is { Count: > 0 })
            {
                HashSet<string> known = KnownKeys();
                foreach ((string section, string key, string value) in overrides)
                    if (known.Contains($"{section}:{key}")) overridden[$"{section}:{key}"] = value;
                    else s.Warnings.Add($"Setting override ignored: there is no [{section}] {key}.");
            }
            IConfiguration configuration = new ConfigurationBuilder()
                .AddIniFile(path, optional: false, reloadOnChange: false)
                .AddInMemoryCollection(overridden)
                .Build();

            string Get(string section, string key, string defaultValue)
            {
                string value = configuration[$"{section}:{key}"];
                return !string.IsNullOrEmpty(value) ? value : defaultValue;
            }

            // Missing or empty = default. An invalid value also uses the default, and its line in the ini is replaced below.
            List<(string Section, string Key, string Value)> invalid = [];
            T Read<T>(string section, string key, T defaultValue, string defaultText, string expected, TryParse<T> tryParse)
            {
                string text = Get(section, key, "");
                if (text.Length == 0) return defaultValue;
                if (tryParse(text, out T value)) return value;
                s.Warnings.Add($"[{section}] {key}={text} is invalid (expected {expected}); using the default: {key}={defaultText}");
                if (!overridden.ContainsKey($"{section}:{key}")) invalid.Add((section, key, defaultText));
                return defaultValue;
            }

            // Numbers outside the range are clamped.
            int GetInt(string section, string key, int defaultValue, int minimum, int maximum)
            {
                return Math.Clamp(
                    Read(section, key, defaultValue, defaultValue.ToString(CultureInfo.InvariantCulture), $"a whole number from {minimum} to {maximum}",
                        (text, out value) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value)),
                    minimum, maximum);
            }

            float GetFloat(string section, string key, float defaultValue, float minimum, float maximum)
            {
                return Math.Clamp(
                    Read(section, key, defaultValue, defaultValue.ToString(CultureInfo.InvariantCulture),
                        string.Create(CultureInfo.InvariantCulture, $"a number from {minimum} to {maximum}"),
                        (text, out value) => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value)),
                    minimum, maximum);
            }

            bool GetBool(string section, string key, bool defaultValue)
            {
                return Read(section, key, defaultValue, defaultValue ? "1" : "0", "0 or 1",
                    (text, out value) =>
                    {
                        value = text.ToLowerInvariant() is "1" or "true" or "yes" or "on";
                        return value || text.ToLowerInvariant() is "0" or "false" or "no" or "off";
                    });
            }

            string GetPedal(string key, string expected, Func<string, PedalBinding> parse)
            {
                return Read("Pedals", key, "", "", expected,
                    (text, out value) =>
                    {
                        value = text;
                        try { return parse(text) != null; }
                        catch (FormatException) { return false; }
                    });
            }

            PedalBinding GetPedalBinding(string side)
            {
                return PedalBinding.Parse(
                    GetPedal(side + "PedalKey", "a key or mouse button name", text => PedalBinding.Parse(text, "", "")),
                    GetPedal(side + "PedalButton", "1 to 20 or a button name", text => PedalBinding.Parse("", text, "")),
                    GetPedal(side + "PedalMIDI", "a note from 0 to 127", text => PedalBinding.Parse("", "", text)));
            }

            s.SongPath = Get("CustomSongs", "Path", s.SongPath).Trim('"');
            s.LoadVideos = GetBool("CustomSongs", "LoadVideos", s.LoadVideos);
            s.CenterVideoDim = GetFloat("CustomSongs", "CenterVideoDim", s.CenterVideoDim, 0f, 1f);
            s.GameplayPanelOpacity = GetFloat("Game", "GameplayPanelOpacity", s.GameplayPanelOpacity, 0f, 1f);
            s.DecimalNotation = GetBool("CustomSongs", "DecimalNotation", s.DecimalNotation);
            s.DisplayFolderName = GetBool("CustomSongs", "DisplayFolderName", s.DisplayFolderName);
            s.DisplayFolderPicker = GetBool("CustomSongs", "DisplayFolderPicker", s.DisplayFolderPicker);
            s.TemplateSong = (configuration["CustomSongs:TemplateSong"] ?? s.TemplateSong).Trim();
            s.FirstSongId = GetInt("CustomSongs", "FirstSongId", s.FirstSongId, 100, 7000);
            s.DifficultiesCut = Read("CustomSongs", "DifficultiesCut", s.DifficultiesCut, "easiest", "easiest or hardest",
                (text, out value) =>
                {
                    value = text.Equals("hardest", StringComparison.OrdinalIgnoreCase) ? ChartDifficultyCut.Hardest : ChartDifficultyCut.Easiest;
                    return value == ChartDifficultyCut.Hardest || text.Equals("easiest", StringComparison.OrdinalIgnoreCase);
                });
            s.MinNoteGapMs = GetInt("CustomSongs", "MinNoteGapMs", s.MinNoteGapMs, 0, 1000);
            s.BeginnerMinNoteGapMs = GetInt("CustomSongs", "BeginnerMinNoteGapMs", s.BeginnerMinNoteGapMs, 0, 2000);
            s.BeginnerOnlyEightNotes = GetBool("CustomSongs", "BeginnerOnlyEightNotes", s.BeginnerOnlyEightNotes);
            s.RideOnRightCymbal = GetBool("CustomSongs", "RideOnRightCymbal", s.RideOnRightCymbal);
            s.MinimumTimeBeforeFirstNoteMs = GetInt("CustomSongs", "MinimumTimeBeforeFirstNoteMs", s.MinimumTimeBeforeFirstNoteMs, 0, 10000);
            s.LeftPedal = GetPedalBinding("Left");
            s.RightPedal = GetPedalBinding("Right");
            s.LeftPedalEnable = GetBool("Pedals", "LeftPedalEnable", s.LeftPedalEnable);
            s.RightPedalEnable = GetBool("Pedals", "RightPedalEnable", s.RightPedalEnable);
            s.MasterVolume = GetFloat("Audio", "MasterVolume", s.MasterVolume, 0f, 4f);
            s.BgmVolume = GetFloat("Audio", "BgmVolume", s.BgmVolume, 0f, 4f);
            s.DrumVolume = GetFloat("Audio", "DrumVolume", s.DrumVolume, 0f, 4f);
            s.AudioLatencyMs = GetInt("Audio", "AudioLatencyMs", s.AudioLatencyMs, 10, 300);
            s.AudioOffsetMs = GetInt("Audio", "AudioOffsetMs", s.AudioOffsetMs, -500, 500);
            s.ForceQuitOnSignal = GetBool("Game", "ForceQuitOnSignal", s.ForceQuitOnSignal);
            s.QuitButton = GetBool("Game", "QuitButton", s.QuitButton);
            s.StoolHeight = GetFloat("Game", "StoolHeight", s.StoolHeight, -0.5f, 0.5f);
            s.StoolOffsetX = GetFloat("Game", "StoolOffsetX", s.StoolOffsetX, -0.5f, 0.5f);
            s.StoolOffsetZ = GetFloat("Game", "StoolOffsetZ", s.StoolOffsetZ, -0.5f, 0.5f);
            s.AutoOfflineMode = GetBool("Game", "AutoOfflineMode", s.AutoOfflineMode);
            s.SkipTitleScreen = GetBool("Game", "SkipTitleScreen", s.SkipTitleScreen);
            s.SkipCautionScreen = GetBool("Game", "SkipCautionScreen", s.SkipCautionScreen);
            s.SkipPostGameGesture = GetBool("Game", "SkipPostGameGesture", s.SkipPostGameGesture);
            s.SkipPreGameGesture = GetBool("Game", "SkipPreGameGesture", s.SkipPreGameGesture);
            s.GrabWithoutWait = GetBool("Game", "GrabWithoutWait", s.GrabWithoutWait);
            s.GrabWithoutVibration = GetBool("Game", "GrabWithoutVibration", s.GrabWithoutVibration);
            s.ShowSongPanelInFrontByDefault = GetBool("Game", "ShowSongPanelInFrontByDefault", s.ShowSongPanelInFrontByDefault);
            s.MoveResultMenuToTheSide = GetBool("Game", "MoveResultMenuToTheSide", s.MoveResultMenuToTheSide);
            s.ShowDifficultyOnResultScreen = GetBool("Game", "ShowDifficultyOnResultScreen", s.ShowDifficultyOnResultScreen);
            s.DisplayFastSlow = GetBool("Game", "DisplayFastSlow", s.DisplayFastSlow);
            s.DisplayFastSlowOnPerfects = GetBool("Game", "DisplayFastSlowOnPerfects", s.DisplayFastSlowOnPerfects);
            s.VirtualScreenEnable = GetBool("VirtualScreen", "Enable", s.VirtualScreenEnable);
            s.VirtualScreen = Get("VirtualScreen", "Path", s.VirtualScreen).Trim().Trim('"');
            s.VirtualScreenScale = GetFloat("VirtualScreen", "Scale", s.VirtualScreenScale, 0.25f, 4f);
            s.VirtualScreenOffsetY = GetFloat("VirtualScreen", "OffsetY", s.VirtualScreenOffsetY, -5f, 5f);
            s.VirtualScreenDistanceScale = GetFloat("VirtualScreen", "DistanceScale", s.VirtualScreenDistanceScale, 0.25f, 4f);
            s.VirtualScreenBackgroundOpacity = GetFloat("VirtualScreen", "BackgroundOpacity", s.VirtualScreenBackgroundOpacity, 0f, 1f);
            s.VirtualScreenShowAuto = GetBool("VirtualScreen", "ShowAuto", s.VirtualScreenShowAuto);
            s.VirtualScreenGrayAuto = GetBool("VirtualScreen", "GrayAuto", s.VirtualScreenGrayAuto);
            s.UnlockAllAvatarParts = GetBool("Game", "UnlockAllAvatarParts", s.UnlockAllAvatarParts);
            s.UnlockCampaignRewards = GetBool("Game", "UnlockCampaignRewards", s.UnlockCampaignRewards);
            s.HideButtonsUnavailableOffline = GetBool("Game", "HideButtonsUnavailableOffline", s.HideButtonsUnavailableOffline);
            s.PlayerName = configuration["Game:PlayerName"] ?? s.PlayerName;
            s.SpectatorCamera = GetBool("Spectator", "ThirdPerson", s.SpectatorCamera == SpectatorCamera.ThirdPerson)
                ? SpectatorCamera.ThirdPerson
                : SpectatorCamera.VR;
            s.SpectatorThirdPersonKeyboardMouseControl = GetBool("Spectator", "ThirdPersonKeyboardMouseControl", s.SpectatorThirdPersonKeyboardMouseControl);
            s.SpectatorCinematicGameplay = GetBool("Spectator", "CinematicGameplay", s.SpectatorCinematicGameplay);
            s.SpectatorCinematicCameraTypes = Read<CinematicShot[]>("Spectator", "CinematicCameraTypes", s.SpectatorCinematicCameraTypes, "",
                "camera types separated by commas", CinematicCameraDirector.TryParseTypes);
            s.SpectatorOverlay = GetBool("Spectator", "Overlay", s.SpectatorOverlay);
            s.SpectatorCustomTitle = GetBool("Spectator", "CustomTitle", s.SpectatorCustomTitle);
            s.SpectatorShowVirtualScreen = GetBool("Spectator", "ShowVirtualScreen", s.SpectatorShowVirtualScreen);
            s.SpectatorWidth = GetInt("Spectator", "Width", s.SpectatorWidth, 320, 7680);
            s.SpectatorHeight = GetInt("Spectator", "Height", s.SpectatorHeight, 240, 4320);
            s.ShowStats = GetBool("SongSelect", "ShowStats", s.ShowStats);
            s.SongWheelColumns = GetInt("SongSelect", "SongWheelColumns", s.SongWheelColumns, 4, 60);
            s.SongWheelRadiusScale = GetFloat("SongSelect", "SongWheelRadiusScale", s.SongWheelRadiusScale, 0.5f, 2f);
            s.SongWheelDistanceScale = GetFloat("SongSelect", "SongWheelDistanceScale", s.SongWheelDistanceScale, 0.5f, 2f / s.SongWheelRadiusScale);
            s.SongWheelForwardOnly = GetBool("SongSelect", "SongWheelForwardOnly", s.SongWheelForwardOnly);
            s.SongWheelForwardArc = GetFloat("SongSelect", "SongWheelForwardArc", s.SongWheelForwardArc, 30f, 360f);
            s.SongWheelRememberPosition = GetBool("SongSelect", "SongWheelRememberPosition", s.SongWheelRememberPosition);
            s.SongWheelPlayPreviewByTouching = GetBool("SongSelect", "SongWheelPlayPreviewByTouching", s.SongWheelPlayPreviewByTouching);
            s.SongWheelTouchSelectTimeMs = GetInt("SongSelect", "SongWheelTouchSelectTimeMs", s.SongWheelTouchSelectTimeMs, 300, 5000);
            s.LazySongWheel = GetBool("Performance", "LazySongWheel", s.LazySongWheel);
            s.BackgroundJacketDecoding = GetBool("Performance", "BackgroundJacketDecoding", s.BackgroundJacketDecoding);
            s.PlayerInfoOnlyPlayedCustomSongs = GetBool("Performance", "PlayerInfoOnlyPlayedCustomSongs", s.PlayerInfoOnlyPlayedCustomSongs);
            s.PlayerInfoHideCustomSongs = GetBool("Performance", "PlayerInfoHideCustomSongs", s.PlayerInfoHideCustomSongs);
            s.CustomAvatarsEnable = GetBool("CustomAvatars", "Enable", s.CustomAvatarsEnable);
            s.CustomAvatarsPath = Get("CustomAvatars", "Path", s.CustomAvatarsPath).Trim('"');
            s.CustomAvatarPlayer = Get("CustomAvatars", "Player", s.CustomAvatarPlayer);
            s.CustomAvatarSecond = Get("CustomAvatars", "Second", s.CustomAvatarSecond);
            s.CustomAvatarThird = Get("CustomAvatars", "Third", s.CustomAvatarThird);

            if (invalid.Count > 0)
            {
                try { IniEditor.ReplaceLines(path, invalid); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    s.Warnings.Add($"The invalid lines could not be replaced in '{path}': {e.Message}");
                }
            }
            return s;
        }
    }
}
