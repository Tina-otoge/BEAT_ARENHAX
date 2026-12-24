using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using BeatArenhax.CustomSongs;
using UnityEngine;

namespace BeatArenhax
{
    // The desktop song banner, live score counters and window title of the spectator view.
    internal static partial class SpectatorPatches
    {
        private static string _banner = "";
        // The box above the counters: latest judge and combo.
        private static readonly JudgeFlash Judge = new();
        private static string _combo = "";
        private static string _maxCombo = "";
        private static string _counts = "";
        private static GUIStyle _bannerStyle;
        private static GUIStyle _statsStyle;
        private static GUIStyle _rightStyle;
        private static GUIStyle _judgeStyle;
        private static GUIContent _bannerContent;
        private static GUIContent _judgeContent;
        private static GUIContent _comboContent;
        private static GUIContent _maxComboContent;
        private static GUIContent _namesContent;
        private static GUIContent _countsContent;
        private static bool _drawFailed;
        private static IntPtr _titleWindow;
        private static string _lastWindowTitle;
        private static bool _titleErrorLogged;
        private static float _nextTitle;
        // Keeps the boxes from changing width as the combo grows.
        private const string WidestCombo = "COMBO: 0000 (max: 0000)";
        // The game records every GREAT as a PERFECT, so there is no line for it.
        private const string JudgeNames = "PERFECT\nGOOD\nBAD\nMISS";
        private const string WidestCount = "88888";

        private static void OnJudged_Post(SequencePlayer __instance, SequencePlayer.Note note)
        {
            try
            {
                if (_player == null || note == null || __instance != _player.m_seqPlayer) return;
                Judge.Hit(note.JudgeKind.ToString(), Time.realtimeSinceStartup);
                // Together with the judge, so the two never disagree.
                UpdateCounters(__instance);
            }
            catch (Exception e) { ErrorLog.Throttled("Spectator judge", e); }
        }

        private static void ClearInfo()
        {
            _banner = "";
            _combo = "";
            _maxCombo = "";
            _counts = "";
            Judge.Clear();
        }

        private static void UpdateInfo()
        {
            if (_player == null || _player.m_seqPlayer == null)
            {
                ClearInfo();
                return;
            }
            SequencePlayer sequence = _player.m_seqPlayer;
            PlayerInfoManager playerInfo = PlayerInfoManager.GetInstance();
            MusicInfo music = playerInfo.CurrentMusicInfo();
            if (music == null)
            {
                ClearInfo();
                return;
            }
            CustomSong custom = Patches.SongById(music.Id);
            bool casual = sequence.Difficulty == Difficulty.Basic;
            // Original songs use the game's difficulty names and show no folder.
            string difficulty = casual ? "Casual" : "Advanced";
            string folder = "";
            if (custom != null)
            {
                difficulty = casual ? "BSC" : "ADV";
                if (playerInfo.CurrentPlayType == PlayType.Drum)
                {
                    CustomSongChart chart = CustomScorePatches.Charts(custom)[CustomScorePatches.SelectedIndex(custom)];
                    difficulty = chart.GetDifficultyTag(!casual);
                }
                folder = $" ({(!string.IsNullOrEmpty(custom.DisplayFolderName) ? custom.DisplayFolderName : Path.GetFileName(custom.Folder))})";
            }
            _banner = SingleLine($"{custom?.Artist ?? music.ArtistName} - {custom?.Title ?? music.MusicName} [{difficulty}]{folder}");
            if (Plugin.Settings.SpectatorOverlay) UpdateCounters(sequence);
        }

        private static void UpdateCounters(SequencePlayer sequence)
        {
            SequencePlayer.ResultData result = sequence.Result;
            if (result == null || result.judge == null || result.judge.Length < (int)SequencePlayer.JUDGE_KIND.NUM)
                throw new InvalidOperationException("Live score counters are unavailable.");
            _combo = "COMBO: " + result.combo;
            _maxCombo = $"(max: {result.maxCombo})";
            _counts = $"{result.judge[0]}\n{result.judge[2]}\n{result.judge[3]}\n{result.judge[4]}";
        }

        private static string SingleLine(string text) => text.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');

        // Called on a 0.1 s timer. The window handle is looked up once and reused while it stays valid.
        private static void UpdateWindowTitle()
        {
            string title = string.IsNullOrEmpty(_banner) ? "BEAT ARENA" : "BEAT ARENA | " + _banner;
            try
            {
                if (_titleWindow == IntPtr.Zero || !IsWindow(_titleWindow))
                {
                    using Process process = Process.GetCurrentProcess();
                    _titleWindow = process.MainWindowHandle;
                    _lastWindowTitle = null;
                    if (_titleWindow == IntPtr.Zero) return;
                }
                if (title == _lastWindowTitle) return;
                if (!SetWindowText(_titleWindow, title))
                {
                    if (!_titleErrorLogged)
                        Plugin.L.LogError($"Failed to set spectator window title (Win32 error {Marshal.GetLastWin32Error()}).");
                    _titleErrorLogged = true;
                    return;
                }
                _lastWindowTitle = title;
                _titleErrorLogged = false;
            }
            catch (Exception e)
            {
                if (!_titleErrorLogged) Plugin.L.LogError("Failed to update spectator window title: " + e);
                _titleErrorLogged = true;
            }
        }

        [DllImport("user32.dll", EntryPoint = "SetWindowTextW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWindowText(IntPtr window, string title);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindow(IntPtr window);

        private static Rect Grow(Rect rect, float border) =>
            new(rect.x - border, rect.y - border, rect.width + (border * 2f), rect.height + (border * 2f));

        internal static void Draw()
        {
            if (_drawFailed || Screen.width <= 0 || Screen.height <= 0 || Event.current.type != UnityEngine.EventType.Repaint) return;
            try
            {
                GUI.depth = -100;
                if (!Plugin.Settings.SpectatorOverlay || string.IsNullOrEmpty(_banner)) return;
                if (_bannerStyle == null)
                {
                    _bannerStyle = new GUIStyle { font = GUI.skin.label.font, wordWrap = false, richText = false, alignment = TextAnchor.MiddleCenter };
                    _bannerStyle.normal.textColor = Color.white;
                    _statsStyle = new GUIStyle { font = GUI.skin.label.font, wordWrap = false, richText = false, alignment = TextAnchor.UpperLeft };
                    _statsStyle.normal.textColor = Color.white;
                    _rightStyle = new GUIStyle { font = GUI.skin.label.font, wordWrap = false, richText = false, alignment = TextAnchor.LowerRight };
                    _rightStyle.normal.textColor = Color.white;
                    _judgeStyle = new GUIStyle { font = GUI.skin.label.font, wordWrap = false, richText = false, alignment = TextAnchor.UpperCenter };
                    _judgeStyle.normal.textColor = Color.white;
                    // Reused every repaint instead of allocating new contents.
                    _bannerContent = new GUIContent();
                    _judgeContent = new GUIContent();
                    _comboContent = new GUIContent();
                    _maxComboContent = new GUIContent();
                    _namesContent = new GUIContent(JudgeNames);
                    _countsContent = new GUIContent();
                }
                float scale = Mathf.Clamp(Screen.height / 1080f, 0.5f, 2f);
                int fontSize = Mathf.RoundToInt(22f * scale);
                _bannerStyle.fontSize = fontSize;
                _statsStyle.fontSize = fontSize;
                _rightStyle.fontSize = fontSize;
                _judgeStyle.fontSize = fontSize;
                float margin = 16f * scale;
                float padding = 12f * scale;
                GUIContent banner = _bannerContent;
                banner.text = _banner;
                float availableWidth = Mathf.Max(1f, Screen.width - (padding * 2f));
                // Keep long song metadata on a single line instead of expanding the banner.
                while (_bannerStyle.CalcSize(banner).x > availableWidth && fontSize > 1)
                    _bannerStyle.fontSize = --fontSize;
                float bannerHeight = Mathf.RoundToInt(44f * scale);
                Rect bannerRect = new(0f, Screen.height - bannerHeight, Screen.width, bannerHeight);
                // Two boxes above the banner, one text line apart: judge and combo, then the counters.
                _comboContent.text = WidestCombo;
                Vector2 line = _statsStyle.CalcSize(_comboContent);
                _comboContent.text = _combo + " " + _maxCombo;
                float textWidth = Mathf.Max(line.x, _statsStyle.CalcSize(_comboContent).x);
                _judgeContent.text = Judge.TextAt(Time.realtimeSinceStartup);
                // The first line is left to the judge.
                _comboContent.text = "\n" + _combo;
                _maxComboContent.text = _maxCombo;
                Vector2 comboSize = _statsStyle.CalcSize(_comboContent);
                Vector2 namesSize = _statsStyle.CalcSize(_namesContent);
                _countsContent.text = WidestCount;
                float countersWidth = namesSize.x + padding + _statsStyle.CalcSize(_countsContent).x;
                _countsContent.text = _counts;
                float right = Screen.width - margin - padding;
                Rect countersText = new(right - countersWidth, bannerRect.y - margin - padding - namesSize.y, countersWidth, namesSize.y);
                Rect countersRect = Grow(countersText, padding);
                Rect comboText = new(right - textWidth, countersRect.y - line.y - padding - comboSize.y, textWidth, comboSize.y);
                Rect comboRect = Grow(comboText, padding);
                Color previous = GUI.color;
                try
                {
                    GUI.color = new Color(0f, 0f, 0f, 0.75f);
                    GUI.DrawTexture(bannerRect, Texture2D.whiteTexture);
                    GUI.DrawTexture(comboRect, Texture2D.whiteTexture);
                    GUI.DrawTexture(countersRect, Texture2D.whiteTexture);
                    GUI.color = Color.white;
                    GUI.Label(new Rect(padding, bannerRect.y, availableWidth, bannerHeight), banner, _bannerStyle);
                    GUI.Label(comboText, _judgeContent, _judgeStyle);
                    GUI.Label(comboText, _comboContent, _statsStyle);
                    GUI.Label(comboText, _maxComboContent, _rightStyle);
                    GUI.Label(countersText, _namesContent, _statsStyle);
                    GUI.Label(countersText, _countsContent, _rightStyle);
                }
                finally { GUI.color = previous; }
            }
            catch (Exception e)
            {
                _drawFailed = true;
                Plugin.L.LogError("Spectator desktop drawing failed: " + e);
            }
        }
    }
}
