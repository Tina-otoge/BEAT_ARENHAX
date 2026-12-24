using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace BeatArenhax
{
    internal static partial class VirtualScreenPatches
    {
        private static readonly List<(Renderer renderer, bool enabled)> Hidden = [];
        private static readonly HashSet<int> HiddenIds = [];
        private static readonly Dictionary<int, Renderer[]> Renderers = [];
        private static readonly Dictionary<int, (Camera camera, bool included)> CameraMasks = [];
        private static Screen _screen;
        private static bool _failed;
        private static bool _spectatorRendering;
        private static float _nextLayerCheck;
        // Scanning every GameObject is expensive; a conflicting layer user is rare, so check occasionally.
        private const float LayerCheckInterval = 5f;
        private static Il2CppReferenceArray<Camera> _cameraBuffer;
        private static bool _installedRenderPipelineHandlers;
        private static readonly Action<ScriptableRenderContext, Camera> BeginCamera = BeginCameraRendering;
        private static readonly Action<ScriptableRenderContext, Camera> EndCamera = EndCameraRendering;

        internal static int SpectatorMask(int mask) =>
            _screen != null && _screen.Layer >= 0 ? mask & ~(1 << _screen.Layer) : mask;

        private sealed class Screen
        {
            internal DrumPlayer Player;
            internal SequencePlayer Sequence;
            internal bool CustomSong;
            internal GameObject Root;
            internal Image Background;
            internal Renderer Green;
            internal Renderer Red;
            internal int Layer = -1;
            internal RectTransform Viewport;
            internal Texture2D Chips;
            internal Texture2D GrayChips;
            internal Texture2D Pads;
            internal Texture2D Fire;
            internal Texture2D Judgments;
            internal Sprite[] ChipSprites;
            internal Sprite[] GrayChipSprites;
            internal Sprite[] PadSprites;
            internal Sprite[,] Icons;
            internal Sprite[,] GrayIcons;
            internal Sprite[,] FireSprites;
            internal Sprite[,] JudgmentSprites;
            internal RectTransform Effects;
            internal readonly Image[] Fires = new Image[VirtualScreenLayout.LaneCount];
            internal readonly Image[] Judges = new Image[VirtualScreenLayout.LaneCount];
            internal readonly int[] FireStarted = new int[VirtualScreenLayout.LaneCount];
            internal readonly int[] JudgeStarted = new int[VirtualScreenLayout.LaneCount];
            internal readonly int[] JudgeGrades = new int[VirtualScreenLayout.LaneCount];
            internal readonly List<NoteView> Notes = [];
            internal readonly List<(int Time, int Key)> AutomaticNotes = [];
        }

        private sealed class NoteView
        {
            internal Image Base;
            internal Image Bar;
        }

        internal static void Apply(Harmony h)
        {
            // The Enable setting is toggleable live from the Mod settings menu, so always
            // patch and check the current value on each draw instead of at startup.
            Patches.Patch(h, typeof(VirtualScreenPatches), typeof(DrumPlayer), "DrawNotes",
                nameof(DrawNotes_Pre), nameof(DrawNotes_Post), nameof(DrawNotes_Finalizer));
            Patches.Patch(h, typeof(VirtualScreenPatches), typeof(SequencePlayer), "onJudged",
                null, nameof(OnJudged_Post));
            _installedRenderPipelineHandlers = WantsRenderPipelineHandlers();
            if (_installedRenderPipelineHandlers)
            {
                RenderPipelineManager.beginCameraRendering += BeginCamera;
                RenderPipelineManager.endCameraRendering += EndCamera;
            }
        }

        internal static void Shutdown()
        {
            _installedRenderPipelineHandlers = false;
            RenderPipelineManager.beginCameraRendering -= BeginCamera;
            RenderPipelineManager.endCameraRendering -= EndCamera;
            Reset();
        }

        private static bool WantsRenderPipelineHandlers() =>
            Plugin.Settings.VirtualScreenEnable
            && HiddenFromSpectator;

        private static bool HiddenFromSpectator =>
            !Plugin.Settings.SpectatorShowVirtualScreen && SpectatorPatches.NeedsCamera;

        private static void BeginCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            if (_screen == null || !SpectatorPatches.IsSpectatorCamera(camera)) return;
            try
            {
                _spectatorRendering = true;
                foreach ((Renderer renderer, bool enabled) in Hidden)
                    if (renderer != null) renderer.enabled = enabled;
            }
            catch (Exception e)
            {
                _failed = true;
                Reset();
                Plugin.L.LogError("Virtual screen spectator rendering failed; using native notes: " + e);
            }
        }

        private static void EndCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            if (!_spectatorRendering || !SpectatorPatches.IsSpectatorCamera(camera)) return;
            try
            {
                EndSpectatorRendering();
            }
            catch (Exception e)
            {
                _failed = true;
                Reset();
                Plugin.L.LogError("Restoring virtual screen after spectator rendering failed: " + e);
            }
        }

        private static void EndSpectatorRendering()
        {
            if (!_spectatorRendering) return;
            _spectatorRendering = false;
            foreach ((Renderer renderer, bool enabled) in Hidden)
                if (renderer != null && enabled) renderer.enabled = false;
        }

        private static void DrawNotes_Pre()
        {
            try { RestoreRenderers(); }
            catch (Exception e) { ErrorLog.Throttled("Restoring native note renderers", e); }
        }

        private static void DrawNotes_Post(DrumPlayer __instance)
        {
            if (_failed) return;
            try
            {
                SequencePlayer sequence = __instance.m_seqPlayer;
                if (sequence == null || !sequence.IsPlaying) return;
                if (!Plugin.Settings.VirtualScreenEnable)
                {
                    if (_screen != null) Reset();
                    return;
                }
                if (_screen == null || _screen.Player != __instance)
                {
                    Reset();
                    UpdateRenderPipelineHandlers();
                    _screen = CreateScreen(__instance, sequence);
                    if (_screen.Layer >= 0) ApplyCameraLayers();
                }
                Draw(_screen);
                HideNotes(__instance);
            }
            catch (Exception e)
            {
                _failed = true;
                Reset();
                Plugin.L.LogError("Virtual drum screen failed; using native notes: " + e);
            }
        }

        private static void UpdateRenderPipelineHandlers()
        {
            bool wanted = WantsRenderPipelineHandlers();
            if (wanted == _installedRenderPipelineHandlers) return;
            if (wanted)
            {
                RenderPipelineManager.beginCameraRendering += BeginCamera;
                RenderPipelineManager.endCameraRendering += EndCamera;
            }
            else
            {
                RenderPipelineManager.beginCameraRendering -= BeginCamera;
                RenderPipelineManager.endCameraRendering -= EndCamera;
            }
            _installedRenderPipelineHandlers = wanted;
        }

        private static Exception DrawNotes_Finalizer(Exception __exception)
        {
            if (__exception != null) RestoreRenderers();
            return __exception;
        }

        private static void OnJudged_Post(SequencePlayer __instance, SequencePlayer.Note note)
        {
            if (_screen == null || note == null) return;
            try
            {
                if (!VirtualScreenLayout.ShowFeedback(note.Key, note.IsAutoNote, note.IsBackTrack, _screen.CustomSong)) return;
                int column = VirtualScreenLayout.Column(note.Key);
                int grade = (int)note.JudgeKind;
                if (column < 0 || grade < 0 || grade > 4) return;
                if (__instance != _screen.Sequence || !_screen.Sequence.IsPlaying) return;
                int now = _screen.Sequence.RenderMusicCount;
                _screen.JudgeGrades[column] = grade;
                _screen.JudgeStarted[column] = now;
                if (grade < (int)SequencePlayer.JUDGE_KIND.MISS)
                    _screen.FireStarted[column] = now;
            }
            catch (Exception e)
            {
                _failed = true;
                Reset();
                Plugin.L.LogError("Virtual screen judgment feedback failed; using native notes: " + e);
            }
        }

        internal static void Update()
        {
            if (_screen == null) return;
            try
            {
                if (_screen.Player == null || _screen.Root == null
                    || _screen.Sequence == null || !_screen.Sequence.IsPlaying)
                {
                    Reset();
                    return;
                }
                if (_screen.Layer < 0) return;
                ApplyCameraLayers();
                if (Time.realtimeSinceStartup >= _nextLayerCheck)
                {
                    _nextLayerCheck = Time.realtimeSinceStartup + LayerCheckInterval;
                    foreach (GameObject obj in Resources.FindObjectsOfTypeAll<GameObject>())
                    {
                        if (obj != null && obj.layer == _screen.Layer
                            && obj != _screen.Root && !obj.transform.IsChildOf(_screen.Root.transform))
                        {
                            _failed = true;
                            Reset();
                            Plugin.L.LogError("Virtual screen layer is in use by another object; using native notes.");
                            break;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                _failed = true;
                Reset();
                Plugin.L.LogError("Virtual screen update failed; using native notes: " + e);
            }
        }

        internal static void Reset()
        {
            EndSpectatorRendering();
            int bit = _screen != null && _screen.Layer >= 0 ? 1 << _screen.Layer : 0;
            foreach ((Camera camera, bool included) in CameraMasks.Values)
                if (camera != null)
                    camera.cullingMask = included ? camera.cullingMask | bit : camera.cullingMask & ~bit;
            CameraMasks.Clear();
            _cameraBuffer = null;
            RestoreRenderers();
            Renderers.Clear();
            if (_screen == null) return;
            Destroy(_screen);
            _screen = null;
        }

        private static Screen CreateScreen(DrumPlayer player, SequencePlayer sequence)
        {
            string skin = Path.GetFullPath(Path.Combine(Plugin.GameDir, Plugin.Settings.VirtualScreen));
            Screen screen = new() { Player = player, Sequence = sequence, CustomSong = Patches.CurrentDrumSong() != null };
            try
            {
                LoadSkin(screen, skin);
                if (Plugin.Settings.VirtualScreenShowAuto)
                {
                    CustomSongs.CustomSong song = Patches.CurrentDrumSong();
                    if (song != null)
                    {
                        CustomSongs.ConvertedChart chart = song.GetConvertedChart(Plugin.Settings, Plugin.Audio.DurationMs,
                            CustomScorePatches.SelectedIndex(song)).Chart;
                        foreach (CustomSongs.ChartNote note in chart.Notes)
                        {
                            int key = VirtualScreenLayout.AutomaticKey(note);
                            if (key >= 0) screen.AutomaticNotes.Add(((int)Math.Round(note.TimeMs), key));
                        }
                        screen.AutomaticNotes.Sort((a, b) => a.Time.CompareTo(b.Time));
                    }
                    if (screen.AutomaticNotes.Count > 0 && Plugin.Settings.VirtualScreenGrayAuto)
                        LoadGraySkin(screen, skin);
                    Plugin.L.LogInfo($"Virtual screen automatic notes: {screen.AutomaticNotes.Count}, grayscale={Plugin.Settings.VirtualScreenGrayAuto}.");
                }

                DrumInput input = player.Input;
                if (input == null || input.drumObjects == null || input.drumObjects.Count <= 3)
                    throw new InvalidOperationException("The central drums are not initialized.");
                screen.Green = input.drumObjects[2].GetComponent<Renderer>();
                screen.Red = input.drumObjects[3].GetComponent<Renderer>();
                if (screen.Green == null || screen.Red == null)
                    throw new InvalidOperationException("The central drum renderers are unavailable.");
                if (HiddenFromSpectator)
                {
                    screen.Layer = FindScreenLayer();
                    _nextLayerCheck = Time.realtimeSinceStartup + LayerCheckInterval;
                }
                screen.Root = new GameObject("BeatArenhax_VirtualScreen");
                screen.Root.SetActive(false);
                if (screen.Layer >= 0) screen.Root.layer = screen.Layer;
                RectTransform root = screen.Root.AddComponent<RectTransform>();
                root.sizeDelta = new Vector2(VirtualScreenLayout.Width, VirtualScreenLayout.Height);
                root.localScale = Vector3.one * (VirtualScreenLayout.WorldUnitsPerPixel * Plugin.Settings.VirtualScreenScale);
                UpdatePlacement(screen);
                root.SetParent(input.transform, true);
                Canvas canvas = screen.Root.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.WorldSpace;
                Image background = screen.Root.AddComponent<Image>();
                background.color = new Color(0f, 0f, 0f, Plugin.Settings.VirtualScreenBackgroundOpacity);
                background.raycastTarget = false;
                screen.Background = background;
                screen.Viewport = root;
                _ = screen.Root.AddComponent<RectMask2D>();
                float laneWidth = VirtualScreenLayout.Width / VirtualScreenLayout.LaneCount;
                for (int column = 0; column <= VirtualScreenLayout.LaneCount; column++)
                    Solid(root, "Lane", new Vector2(column * laneWidth, VirtualScreenLayout.Height * 0.5f),
                        new Vector2(1f, VirtualScreenLayout.Height), new Color(0.35f, 0.35f, 0.35f, 1f));
                for (int key = 0; key < 8; key++)
                {
                    float x = (VirtualScreenLayout.Column(key) + 0.5f) * laneWidth;
                    Image pad = ImageAt(root, "Pad", new Vector2(x, 45f), new Vector2(laneWidth, 80f));
                    pad.sprite = screen.PadSprites[key];
                }
                Image leftPedal = ImageAt(root, "LeftPedal", new Vector2((VirtualScreenLayout.LeftPedalColumn + 0.5f) * laneWidth, 45f),
                    new Vector2(laneWidth, 80f));
                leftPedal.sprite = screen.PadSprites[8];
                Image bassDrum = ImageAt(root, "BassDrum", new Vector2((VirtualScreenLayout.BassDrumColumn + 0.5f) * laneWidth, 45f),
                    new Vector2(laneWidth, 80f));
                bassDrum.sprite = screen.PadSprites[9];
                Solid(root, "Judge", new Vector2(VirtualScreenLayout.Width * 0.5f, VirtualScreenLayout.JudgeY),
                    new Vector2(VirtualScreenLayout.Width, 3f), Color.yellow);
                GameObject effects = new("Feedback")
                {
                    layer = root.gameObject.layer
                };
                screen.Effects = effects.AddComponent<RectTransform>();
                screen.Effects.SetParent(root, false);
                screen.Effects.anchorMin = screen.Effects.anchorMax = Vector2.zero;
                screen.Effects.pivot = Vector2.zero;
                screen.Effects.anchoredPosition = Vector2.zero;
                screen.Effects.sizeDelta = root.sizeDelta;
                for (int column = 0; column < VirtualScreenLayout.LaneCount; column++)
                {
                    float x = (column + 0.5f) * laneWidth;
                    screen.FireStarted[column] = int.MinValue;
                    screen.JudgeStarted[column] = int.MinValue;
                    screen.Fires[column] = ImageAt(screen.Effects, "Fire", new Vector2(x, VirtualScreenLayout.JudgeY),
                        new Vector2(150f, 150f));
                    screen.Judges[column] = ImageAt(screen.Effects, "Judgment", new Vector2(x, VirtualScreenLayout.JudgeY + 105f),
                        new Vector2(150f, 102f));
                    screen.Fires[column].gameObject.SetActive(false);
                    screen.Judges[column].gameObject.SetActive(false);
                }
                screen.Root.SetActive(true);
                Plugin.L.LogInfo("Virtual drum screen enabled using skin: " + skin);
                return screen;
            }
            catch
            {
                Destroy(screen);
                throw;
            }
        }

        private static int FindScreenLayer()
        {
            bool[] occupied = new bool[32];
            foreach (GameObject obj in Resources.FindObjectsOfTypeAll<GameObject>())
                if (obj != null) occupied[obj.layer] = true;
            for (int layer = 31; layer >= 22; layer--)
                if (!occupied[layer] && string.IsNullOrEmpty(LayerMask.LayerToName(layer)))
                    return layer;
            throw new InvalidOperationException("No unused layer is available for the virtual screen.");
        }

        // Hides the screen layer from the spectator camera and shows it to the other cameras that
        // render the default layer. Runs every frame without allocating and writes a mask only
        // when a camera is new or its mask was changed since.
        private static void ApplyCameraLayers()
        {
            int bit = 1 << _screen.Layer;
            int count = Camera.allCamerasCount;
            if (_cameraBuffer == null || _cameraBuffer.Length < count)
                _cameraBuffer = new Il2CppReferenceArray<Camera>(Math.Max(count, 8));
            count = Camera.GetAllCameras(_cameraBuffer);
            for (int i = 0; i < count; i++)
            {
                Camera camera = _cameraBuffer[i];
                if (camera == null) continue;
                int mask = camera.cullingMask;
                int id = camera.GetInstanceID();
                if (!CameraMasks.ContainsKey(id))
                    CameraMasks.Add(id, (camera, (mask & bit) != 0));
                int wanted = SpectatorPatches.IsSpectatorCamera(camera) ? mask & ~bit
                    : (mask & 1) != 0 ? mask | bit
                    : mask;
                if (wanted != mask) camera.cullingMask = wanted;
            }
        }

        private static Image ImageAt(RectTransform parent, string name, Vector2 position, Vector2 size)
        {
            GameObject obj = new(name)
            {
                layer = parent.gameObject.layer
            };
            RectTransform rect = obj.AddComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = Vector2.zero;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            Image image = obj.AddComponent<Image>();
            image.raycastTarget = false;
            return image;
        }

        private static void Solid(RectTransform parent, string name, Vector2 position, Vector2 size, Color color)
        {
            Image image = ImageAt(parent, name, position, size);
            image.color = color;
        }

        private static void UpdatePlacement(Screen screen)
        {
            if (screen.Green == null || screen.Red == null)
                throw new InvalidOperationException("The central drum renderers are unavailable.");
            Vector3 left = screen.Green.bounds.center;
            Vector3 right = screen.Red.bounds.center;
            (float x, float z) = VirtualScreenLayout.Forward(right.x - left.x, right.z - left.z);
            Vector3 forward = new(x, 0f, z);
            screen.Root.transform.position = ((left + right) * 0.5f)
                + (forward * (VirtualScreenLayout.BaseDistance * Plugin.Settings.VirtualScreenDistanceScale))
                + (Vector3.up * VirtualScreenLayout.CenterHeight(Plugin.Settings.VirtualScreenScale, Plugin.Settings.VirtualScreenOffsetY));
            screen.Root.transform.localScale = Vector3.one
                * (VirtualScreenLayout.WorldUnitsPerPixel * Plugin.Settings.VirtualScreenScale);
            screen.Root.transform.rotation = Quaternion.LookRotation(forward, Vector3.up);
            if (screen.Background != null)
                screen.Background.color = new Color(0f, 0f, 0f, Plugin.Settings.VirtualScreenBackgroundOpacity);
        }

        private static void Draw(Screen screen)
        {
            UpdatePlacement(screen);
            Il2CppSystem.Collections.Generic.List<SequencePlayer.Note> notes = screen.Sequence.m_playableNotes;
            if (notes == null) throw new InvalidOperationException("Playable drum notes are unavailable.");
            int current = screen.Sequence.RenderMusicCount;
            int first = 0, end = notes.Count;
            while (first < end)
            {
                int middle = first + ((end - first) / 2);
                if (notes[middle].MusicCount < current - 200) first = middle + 1;
                else end = middle;
            }
            int used = 0;
            for (int i = first; i < notes.Count; i++)
            {
                SequencePlayer.Note note = notes[i];
                if (note.MusicCount > current + VirtualScreenLayout.TravelMs) break;
                int column = VirtualScreenLayout.Column(note.Key);
                if (column < 0 || note.IsJudged || note.IsAutoNote) continue;
                DrawNote(screen, ref used, note.Key, note.MusicCount, current, false);
            }
            int low = 0, high = screen.AutomaticNotes.Count;
            while (low < high)
            {
                int middle = low + ((high - low) / 2);
                if (screen.AutomaticNotes[middle].Time < current) low = middle + 1;
                else high = middle;
            }
            for (int i = low; i < screen.AutomaticNotes.Count; i++)
            {
                (int time, int key) = screen.AutomaticNotes[i];
                if (time > current + VirtualScreenLayout.TravelMs) break;
                DrawNote(screen, ref used, key, time, current, Plugin.Settings.VirtualScreenGrayAuto);
            }
            for (int i = used; i < screen.Notes.Count; i++) screen.Notes[i].Base.gameObject.SetActive(false);
            DrawFeedback(screen, current);
        }

        private static void DrawNote(Screen screen, ref int used, int key, int time, int current, bool gray)
        {
            float laneWidth = VirtualScreenLayout.Width / VirtualScreenLayout.LaneCount;
            if (used == screen.Notes.Count)
            {
                Image baseImage = ImageAt(screen.Viewport, "Note", Vector2.zero, new Vector2(laneWidth, 64f));
                Image bar = ImageAt(baseImage.rectTransform, "Bar", new Vector2(laneWidth * 0.5f, 32f), new Vector2(laneWidth, 64f));
                screen.Notes.Add(new NoteView { Base = baseImage, Bar = bar });
            }
            NoteView view = screen.Notes[used++];
            Sprite icon = (gray ? screen.GrayIcons : screen.Icons)[key, (int)(Time.time * (1000f / 70f)) % 8];
            Sprite chip = (gray ? screen.GrayChipSprites : screen.ChipSprites)[key];
            view.Base.sprite = icon != null ? icon : chip;
            view.Bar.sprite = chip;
            view.Bar.gameObject.SetActive(icon != null);
            view.Base.rectTransform.anchoredPosition = new Vector2((VirtualScreenLayout.Column(key) + 0.5f) * laneWidth,
                VirtualScreenLayout.NoteY(time, current));
            view.Base.gameObject.SetActive(true);
        }

        private static void DrawFeedback(Screen screen, int current)
        {
            screen.Effects.SetAsLastSibling();
            for (int key = 0; key < VirtualScreenLayout.LaneCount; key++)
            {
                int column = VirtualScreenLayout.Column(key);
                int fireFrame = screen.FireStarted[column] == int.MinValue ? -1
                    : VirtualScreenLayout.EffectFrame(current - screen.FireStarted[column], VirtualScreenLayout.FireFrameMs, VirtualScreenLayout.FireFrameCount);
                Image fire = screen.Fires[column];
                fire.gameObject.SetActive(screen.FireSprites != null && fireFrame >= 0);
                if (fireFrame >= 0 && screen.FireSprites != null) fire.sprite = screen.FireSprites[key, fireFrame];
                int judgeFrame = screen.JudgeStarted[column] == int.MinValue ? -1
                    : VirtualScreenLayout.EffectFrame(current - screen.JudgeStarted[column], VirtualScreenLayout.JudgeFrameMs, VirtualScreenLayout.JudgeFrameCount);
                Image judge = screen.Judges[column];
                judge.gameObject.SetActive(screen.JudgmentSprites != null && judgeFrame >= 0);
                if (judgeFrame >= 0 && screen.JudgmentSprites != null)
                    judge.sprite = screen.JudgmentSprites[screen.JudgeGrades[column], judgeFrame];
            }
        }

        private static void HideNotes(DrumPlayer player)
        {
            PedalPatches.VisitViews(player, Hide);
            foreach (NotesObjectPool.Note note in player.m_useNoteList)
                Hide(note.gameObject);
            foreach (Il2CppSystem.Collections.Generic.List<NotesObjectPool.Note> lane in player.m_sameLineList.notesList)
                foreach (NotesObjectPool.Note note in lane)
                    if (note != null) Hide(note.gameObject);
            foreach (GameObject effect in player.m_synchroGuitarObject) Hide(effect);
            foreach (GameObject effect in player.m_synchroKeyboardObject) Hide(effect);
        }

        private static void Hide(GameObject obj)
        {
            if (obj == null) return;
            int id = obj.GetInstanceID();
            if (!Renderers.TryGetValue(id, out Renderer[] renderers))
            {
                renderers = obj.GetComponentsInChildren<Renderer>(true);
                Renderers.Add(id, renderers);
            }
            foreach (Renderer renderer in renderers)
            {
                if (renderer == null || !HiddenIds.Add(renderer.GetInstanceID())) continue;
                bool enabled = renderer.enabled;
                Hidden.Add((renderer, enabled));
                if (enabled) renderer.enabled = false;
            }
        }

        private static void RestoreRenderers()
        {
            foreach ((Renderer renderer, bool enabled) in Hidden)
                if (renderer != null) renderer.enabled = enabled;
            Hidden.Clear();
            HiddenIds.Clear();
        }
    }
}
