using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using BeatArenhax.Audio;
using BeatArenhax.CustomAvatars;
using BeatArenhax.CustomSongs;
using BeatArenhax.Images;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BeatArenhax
{
    [BepInPlugin(Guid, Name, "2.0.0")]
    public class Plugin : BasePlugin
    {
        public const string Guid = "beatarenhax";
        public const string Name = "BEAT ARENHAX";
        /// <summary>From the BEAT_ARENHAX_VERSION environment variable at build time.</summary>
        public static readonly string Version = BuildInfo.Version;

        internal static ManualLogSource L;
        internal static Settings Settings;
        internal static LaunchOptions Launch = new();
        internal static SongLibrary Library = new();
        internal static CustomAudioEngine Audio;
        internal static Task ScanTask = Task.CompletedTask;
        internal static string GameDir;
        internal static string IniPath;
        internal static readonly ConcurrentQueue<Action> MainThread = new();

        public override void Load()
        {
            L = Log;
            GameDir = Paths.GameRootPath;
            Launch = LaunchOptions.Parse(Environment.GetCommandLineArgs());
            foreach (string error in Launch.Errors) L.LogError(error);
            IniPath = Path.Combine(GameDir, "beat_arenhax.ini");
            string idsPath = Path.Combine(GameDir, "custom_songs_ids.txt");
            try { Settings = Settings.LoadOrCreate(IniPath, Launch.SettingOverrides); }
            catch (Exception e)
            {
                L.LogError($"Could not load settings from '{IniPath}', using the defaults for this session. Fix or delete the ini and restart. {e}");
                Settings = new Settings();
            }
            foreach (string warning in Settings.Warnings) L.LogWarning(warning);
            if (Settings.ForceQuitOnSignal)
            {
                Application.wantsToQuit += new Func<bool>(OnWantsToQuit);
            }
            string songRoot = Path.GetFullPath(Path.Combine(GameDir, Settings.SongPath));
            L.LogInfo($"BeatArenhax {Version}; settings: {IniPath}; song folder: {songRoot}; template: {Settings.TemplateSong}");
            if (!Directory.Exists(songRoot))
            {
                try { _ = Directory.CreateDirectory(songRoot); } catch { }
            }

            ScanTask = Task.Run(() =>
            {
                try
                {
                    Stopwatch sw = Stopwatch.StartNew();
                    Library.Scan(songRoot, Settings, idsPath);
                    foreach (string warning in Library.Warnings) L.LogWarning(warning);
                    L.LogInfo($"Found {Library.Songs.Count} DTX songs in {sw.ElapsedMilliseconds} ms");
                    if (Settings.BackgroundJacketDecoding) JacketPreloader.Start(Library.Songs);
                }
                catch (Exception e) { L.LogError("Scan failed: " + e); }
            });

            try { Audio = new CustomAudioEngine(Settings, s => L.LogInfo(s), Launch.Volume); }
            catch (Exception e) { L.LogError("Audio init failed: " + e); }

            ErrorLog.Run("CustomAvatarPatches.Initialize", CustomAvatarPatches.Initialize);

            _ = AddComponent<BeatArenhaxRunner>();
            Patches.Apply(new Harmony(Guid));
        }

        internal static void RunOnMainThread(Action a) => MainThread.Enqueue(a);

        private static bool OnWantsToQuit()
        {
            L.LogWarning("Quit signal received; forcing exit if the game does not close.");
            ScheduleForcedQuit();
            return true;
        }

        internal static void QuitGame()
        {
            L.LogInfo("Quit requested from the lobby menu.");
            ScheduleForcedQuit();
            Application.Quit();
        }

        private static void ScheduleForcedQuit() => _ = Task.Run(async () =>
                                                             {
                                                                 await Task.Delay(1000);
                                                                 try
                                                                 {
                                                                     using Process process = Process.GetCurrentProcess();
                                                                     process.Kill();
                                                                 }
                                                                 catch (Exception e)
                                                                 {
                                                                     L.LogError("Could not force process exit: " + e.Message);
                                                                 }
                                                             });

    }

    public class BeatArenhaxRunner(IntPtr ptr) : MonoBehaviour(ptr)
    {
        private string _lastScene;
        private float _nextMonitorCheck;
        private HomeBackMonitor _monitor;

#pragma warning disable IDE0051 // Invoked by Unity.
        private void Update()
        {
            int n = 0;
            while (n++ < 64 && Plugin.MainThread.TryDequeue(out Action action))
            {
                try { action(); } catch (Exception e) { Plugin.L.LogError(e); }
            }
            ErrorLog.RunEveryFrame("Scene check", CheckScene);
            ErrorLog.RunEveryFrame("LaunchVolume.Update", LaunchVolume.Update);
            ErrorLog.RunEveryFrame("DebugCommands.Update", DebugCommands.Update);
            ErrorLog.RunEveryFrame("DemoScreenshots.Update", DemoScreenshots.Update);
            ErrorLog.RunEveryFrame("FolderPickerPatches.Update", FolderPickerPatches.Update);
            ErrorLog.RunEveryFrame("ModSettingsMenuPatches.Update", ModSettingsMenuPatches.Update);
            ErrorLog.RunEveryFrame("CustomAvatarPatches.Update", CustomAvatarPatches.Update);
            ErrorLog.RunEveryFrame("CustomAvatarCapture.Update", CustomAvatarCapture.Update);
            ErrorLog.RunEveryFrame("PedalPatches.Update", PedalPatches.Update);
            ErrorLog.RunEveryFrame("Hub monitor text", UpdateHubMonitorText);
        }

        private void LateUpdate()
        {
            // Moves the player before anything reads where they are.
            ErrorLog.RunEveryFrame("DemoPlayer.Update", DemoPlayer.Update);
            ErrorLog.RunEveryFrame("StoolPatches.Update", StoolPatches.Update);
            ErrorLog.RunEveryFrame("GameplayPanelPatches.Update", GameplayPanelPatches.Update);
            ErrorLog.RunEveryFrame("FastSlowPatches.Update", FastSlowPatches.Update);
            ErrorLog.RunEveryFrame("VirtualScreenPatches.Update", VirtualScreenPatches.Update);
            ErrorLog.RunEveryFrame("SpectatorPatches.Update", SpectatorPatches.Update);
            ErrorLog.RunEveryFrame("CustomAvatarPatches.LateUpdate", CustomAvatarPatches.LateUpdate);
        }

        private void OnGUI() => ErrorLog.RunEveryFrame("SpectatorPatches.Draw", SpectatorPatches.Draw);

        private void OnDestroy()
        {
            ErrorLog.Run("GameplayPanelPatches.Reset", GameplayPanelPatches.Reset);
            ErrorLog.Run("VirtualScreenPatches.Shutdown", VirtualScreenPatches.Shutdown);
            ErrorLog.Run("PedalPatches.Shutdown", PedalPatches.Shutdown);
            ErrorLog.Run("SpectatorPatches.Shutdown", SpectatorPatches.Shutdown);
            ErrorLog.Run("StoolPatches.Reset", StoolPatches.Reset);
            ErrorLog.Run("CustomAvatarPatches.Shutdown", CustomAvatarPatches.Shutdown);
        }
#pragma warning restore IDE0051

        private void CheckScene()
        {
            string scene = SceneManager.GetActiveScene().name;
            if (scene == _lastScene) return;
            if (_lastScene != null)
            {
                ErrorLog.Run("AudioPatches.StopAllCustomAudio", AudioPatches.StopAllCustomAudio);
                DebugCommands.OnSceneChanged(scene);
            }
            _lastScene = scene;
            ErrorLog.Run("GameplayPanelPatches.Reset", GameplayPanelPatches.Reset);
            ErrorLog.Run("SpectatorPatches.ResetScene", SpectatorPatches.ResetScene);
            ErrorLog.Run("StoolPatches.Reset", StoolPatches.Reset);
            ErrorLog.Run("DemoPlayer.Reset", DemoPlayer.Reset);
            ErrorLog.Run("PedalPatches.Reset", PedalPatches.Reset);
            ErrorLog.Run("PartnerReplayPatches.Reset", PartnerReplayPatches.Reset);
            ErrorLog.Run("CustomScorePatches.Reset", CustomScorePatches.Reset);
            ErrorLog.Run("CustomAvatarPatches.ResetScene", CustomAvatarPatches.ResetScene);
            Plugin.L.LogInfo("Scene: " + scene);
            ErrorLog.Run("SongDataPatches.EnsureInjected", SongDataPatches.EnsureInjected);
            // GameInfoManager must not be created by us during startup.
            if (scene is not "StartUpScene" and not "TransitionScene") ErrorLog.Run("StartupPatches.ApplyUnlocks", StartupPatches.ApplyUnlocks);
        }

        private void UpdateHubMonitorText()
        {
            float now = Time.realtimeSinceStartup;
            if (now < _nextMonitorCheck) return;
            _nextMonitorCheck = now + 0.5f;
            try
            {
                if (_monitor == null) _monitor = FindObjectOfType<HomeBackMonitor>();
                if (_monitor == null) return;
                HomeBackMonitor.LineCommentView view = _monitor.m_lineCommentView;
                if (view == null) return;
                string msg = $"Running BEAT ARENHAX {Plugin.Version} | {Plugin.Library.Songs.Count} Custom songs loaded";
                Il2CppSystem.Collections.Generic.List<string> list = view.m_commentList;
                if (list == null || list.Count != 1 || list[0] != msg)
                {
                    Il2CppSystem.Collections.Generic.List<string> comments = new();
                    comments.Add(msg);
                    view.SetLineCommentList(comments);
                }
            }
            catch (Exception e)
            {
                _nextMonitorCheck = now + 10f;
                Plugin.L.LogWarning("Hub monitor text: " + e.Message);
            }
        }
    }
}
