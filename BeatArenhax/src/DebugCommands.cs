using System;
using BeatArenhax.CustomAvatars;
using BeatArenhax.CustomSongs;
using UnityEngine;

namespace BeatArenhax
{
    /// <summary>
    /// Development aids: opens the scene requested by --scene, --state, --song and --difficulty.
    /// The BEAT_ARENHAX_DEBUG_* variables request the same scenes when --scene is not used.
    /// </summary>
    internal static class DebugCommands
    {
        private const string SelectVariable = "BEAT_ARENHAX_DEBUG_SELECT";
        private const string AutoplayVariable = "BEAT_ARENHAX_DEBUG_AUTOPLAY";
        private const string DifficultyVariable = "BEAT_ARENHAX_DEBUG_DIFF";
        // The title and lobby scenes finish loading in the background for a few seconds.
        private const float SceneSettleSeconds = 8f;
        private const float LobbySettleSeconds = 3f;
        private const float StepTimeoutSeconds = 20f;

        private enum Step
        {
            Start,
            WaitForScene,
            WaitForLobby,
            OpenState,
            WaitForWheel,
            WaitForMenu,
            WaitForAvatarWindow,
            Ready,
            Done,
        }

        private static LaunchScene _scene;
        private static LobbyState _state;
        private static string _song = "";
        private static int? _difficulty;
        private static Step _step;
        private static float _stepSince;
        private static float _settledSince = -1f;
        private static bool _previousAutoplay;
        private static Bvr.Player _player;
        private static float _nextPlayerFind;

        /// <summary>True during a debug performance, whose score must not be saved or submitted.</summary>
        internal static bool AutoplayActive { get; private set; }

        /// <summary>The song wheel opened by --state song_wheel, or null.</summary>
        internal static RoundMenu Wheel { get; private set; }

        /// <summary>Song time in a performance, or seconds since the requested lobby state opened; null before that.</summary>
        internal static float? Clock
        {
            get
            {
                SequencePlayer sequence = AutoplayActive ? Sequence : null;
                return sequence != null && sequence.IsPlaying ? sequence.MusicCount / 1000f
                    : _step == Step.Ready ? Time.realtimeSinceStartup - _stepSince : null;
            }
        }

        /// <summary>The player's own sequence during a performance, or null.</summary>
        internal static SequencePlayer Sequence
        {
            get
            {
                if (_player == null && Time.realtimeSinceStartup >= _nextPlayerFind)
                {
                    _nextPlayerFind = Time.realtimeSinceStartup + 0.5f;
                    _player = UnityEngine.Object.FindObjectOfType<Bvr.Player>();
                }
                return _player != null && _player.m_seqPlayer != null ? _player.m_seqPlayer : null;
            }
        }

        internal static void Update()
        {
            if (_step is Step.Ready or Step.Done) return;
            try { Advance(Time.realtimeSinceStartup); }
            catch (Exception e)
            {
                Go(Step.Done);
                if (AutoplayActive) EndAutoplay();
                Plugin.L.LogError("Opening the requested scene failed: " + e);
                if (Plugin.Launch.QuitAfterScreenshot) Plugin.QuitGame();
            }
        }

        internal static void OnSceneChanged(string scene)
        {
            if (!AutoplayActive || scene is not ("TitleScene" or "SelectMusicScene" or "LockerRoomScene")) return;
            EndAutoplay();
            Plugin.L.LogInfo("Debug autoplay ended; normal score saving resumed.");
        }

        private static void EndAutoplay()
        {
            AutoplayActive = false;
            SequencePlayer.IsAutoPlay = _previousAutoplay;
        }

        private static void Go(Step step)
        {
            _step = step;
            _stepSince = Time.realtimeSinceStartup;
        }

        private static void ReadRequest()
        {
            LaunchOptions launch = Plugin.Launch;
            _scene = launch.Scene;
            _state = launch.State;
            _song = launch.Song;
            _difficulty = launch.Difficulty;
            if (_scene != LaunchScene.None) return;
            string autoplay = Environment.GetEnvironmentVariable(AutoplayVariable);
            string select = Environment.GetEnvironmentVariable(SelectVariable);
            if (!string.IsNullOrEmpty(autoplay))
            {
                _scene = LaunchScene.Performance;
                _song = autoplay;
                _difficulty = Environment.GetEnvironmentVariable(DifficultyVariable) == "0" ? 0 : 1;
            }
            else if (!string.IsNullOrEmpty(select))
            {
                _scene = LaunchScene.Lobby;
                _state = LobbyState.SongPanel;
                _song = select;
            }
        }

        private static void Advance(float now)
        {
            if (_step == Step.Start)
            {
                ReadRequest();
                Go(_scene == LaunchScene.None ? Step.Done : Step.WaitForScene);
                return;
            }
            if (_step > Step.WaitForLobby && now - _stepSince > StepTimeoutSeconds) throw new TimeoutException($"Step {_step} did not finish.");
            switch (_step)
            {
                case Step.WaitForScene:
                    Bvr.SceneID scene = Bvr.SubSceneManager.GetCurrentSceneID();
                    if (scene is not Bvr.SceneID.Title and not Bvr.SceneID.MusicSelect) { _settledSince = -1f; return; }
                    if (_settledSince < 0f) _settledSince = now;
                    if (now - _settledSince < SceneSettleSeconds) return;
                    if (_scene == LaunchScene.Performance)
                    {
                        Go(Step.Done);
                        StartPerformance();
                        return;
                    }
                    if (scene == Bvr.SceneID.Title && !Bvr.SubSceneManager.LoadScene(Bvr.SceneID.MusicSelect)) return;
                    Go(Step.WaitForLobby);
                    return;
                case Step.WaitForLobby:
                    HomeMain home = UnityEngine.Object.FindObjectOfType<HomeMain>();
                    if (home == null || home.m_currentStep != HomeMain.Step.Wait || !home.m_musicInfoPlate.IsReady()) { _stepSince = now; return; }
                    if (now - _stepSince < LobbySettleSeconds) return;
                    Go(Step.OpenState);
                    return;
                case Step.OpenState:
                    OpenState(UnityEngine.Object.FindObjectOfType<HomeMain>());
                    return;
                case Step.WaitForWheel:
                    MusicSelect select = UnityEngine.Object.FindObjectOfType<MusicSelect>();
                    if (select.m_musicListMenu == null || select.m_musicListMenu.m_currentStep != RoundMenu.Step.Select) return;
                    Wheel = select.m_musicListMenu;
                    Ready();
                    return;
                case Step.WaitForMenu:
                    HomeSystemMenu menu = UnityEngine.Object.FindObjectOfType<HomeSystemMenu>();
                    UIListView list = menu.m_SystemMenuView;
                    // IsOpenClose is true during the opening and closing animations. The menu also ignores selections
                    // for half a second after opening.
                    if (list.IsOpenClose || list.m_currentWindowState != UIListView.WindowState.Open || menu.m_InputWaitTime > 0f) return;
                    if (_state == LobbyState.MainMenu) { Ready(); return; }
                    menu.SelectItem((int)HomeSystemMenu.Menu.Avatar);
                    Go(Step.WaitForAvatarWindow);
                    return;
                case Step.WaitForAvatarWindow:
                    AvatarSelectWindow window = UnityEngine.Object.FindObjectOfType<HomeSystemMenu>().m_AvatarSelect;
                    if (window.IsBusy() || window.m_Menu == null || !window.m_Menu.activeInHierarchy) return;
                    CustomAvatarPatches.OpenFromAvatarWindow(window);
                    Ready();
                    return;
                case Step.Start:
                case Step.Ready:
                case Step.Done:
                default:
                    throw new InvalidOperationException("Unexpected step " + _step);
            }
        }

        private static void Ready()
        {
            Go(Step.Ready);
            Plugin.L.LogInfo($"Lobby state {_state} is open.");
        }

        private static void OpenState(HomeMain home)
        {
            MusicInfoPlate plate = home.m_musicInfoPlate;
            if (_song.Length > 0) SelectSong(plate);
            switch (_state)
            {
                case LobbyState.SongPanel:
                    Ready();
                    break;
                case LobbyState.SongWheel:
                    plate.MusicListOpen(true);
                    Go(Step.WaitForWheel);
                    break;
                case LobbyState.MainMenu:
                case LobbyState.AvatarPicker:
                    home.SwitchWindowType(false);
                    Go(Step.WaitForMenu);
                    break;
                default:
                    throw new InvalidOperationException("Unknown lobby state " + _state);
            }
        }

        private static void SelectSong(MusicInfoPlate plate)
        {
            MusicInfo info = FindSong();
            plate.SetMusicInfo(info.Id, false);
            ApplyDifficulty(info);
            plate.SetUpDifficultyPlate();
            Plugin.L.LogInfo($"Selected '{info.MusicName}' ({info.Id}).");
        }

        // An ID or an exact original title comes first, because many custom folders contain an original's title.
        private static MusicInfo FindSong()
        {
            if (!Plugin.ScanTask.IsCompleted) Plugin.ScanTask.Wait();
            MusicInfoManager songs = MusicInfoManager.GetInstance();
            PlayerInfoManager player = PlayerInfoManager.GetInstance();
            if (_song.Length == 0) return songs.GetMusicInfoByID(player.SelectedMusicID);
            bool isId = int.TryParse(_song, out int id);
            for (int i = 0; i < songs.GetAllMusicListSize(); i++)
            {
                MusicInfo info = songs.GetMusicInfoFromAll(i);
                if (isId ? info.Id == id
                    : Patches.SongById(info.Id) == null && info.MusicName.Equals(_song, StringComparison.OrdinalIgnoreCase)) return info;
            }
            CustomSong custom = Plugin.Library.Songs.Find(x => x.Folder.IndexOf(_song, StringComparison.OrdinalIgnoreCase) >= 0);
            return custom != null ? songs.GetMusicInfoByID(custom.Id) : throw new InvalidOperationException("Song not found: " + _song);
        }

        private static void ApplyDifficulty(MusicInfo info)
        {
            if (_difficulty is not int index) return;
            CustomSong custom = Patches.SongById(info.Id);
            if (custom != null)
            {
                index = Math.Min(index, CustomScorePatches.Charts(custom).Count - 1);
                CustomScorePatches.Select(custom, index);
            }
            PlayerInfoManager.GetInstance().CurrentDifficulty = index == 0 ? Difficulty.Basic : Difficulty.Advanced;
        }

        private static void StartPerformance()
        {
            MusicInfo info = FindSong();
            PlayerInfoManager player = PlayerInfoManager.GetInstance();
            player.SelectedMusicID = info.Id;
            player.CurrentMusicID = info.Id;
            ApplyDifficulty(info);
            player.CurrentPlayerSlot = info.GetPlayerSlot(PlayType.Drum);
            _previousAutoplay = SequencePlayer.IsAutoPlay;
            // DemoPlayer plays --scene performances: the game's autoplay misses notes at a low frame rate and has no timing error.
            SequencePlayer.IsAutoPlay = Plugin.Launch.Scene == LaunchScene.None;
            AutoplayActive = true;
            Plugin.L.LogInfo($"Debug autoplay: starting '{info.MusicName}' ({info.Id}) {player.CurrentDifficulty}, slot {player.CurrentPlayerSlot}, play type {player.CurrentPlayType}");
            if (!Bvr.SubSceneManager.LoadScene(Bvr.SceneID.DrumGameScene)) throw new InvalidOperationException("The game scene failed to load.");
        }
    }
}
