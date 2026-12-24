using System;
using System.Collections.Generic;
using BeatArenhax.CustomSongs;
using Bvr;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Video;

namespace BeatArenhax
{
    internal static partial class StageVideoPatches
    {
        private const string MonitorTexture = "Texture2D_15597B87";
        private const int VideoBackgroundQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry - 2;
        private static readonly Dictionary<int, MonitorState> Monitors = [];
        private static ConvertedChart _chart;
        private static StageDirector _director;
        private static GameObject _object;
        private static VideoPlayer _player;
        private static NativeVideo _native;
        private static Shader _videoShader;
        private static int _event = -1;
        private static int _loadedEvent = -1;
        private static float _prepareAt;
        private static bool _started, _paused, _failed, _ended;
        private static double _lastTime;
        // Wraps the decoder's current native texture; re-wrapped only when the pointer changes.
        private static Texture _videoTexture;
        private static IntPtr _videoTexturePointer;

        private sealed class MonitorState
        {
            internal Material Material;
            internal Texture Original, Replacement;
            internal Shader Shader;
            internal int RenderQueue;
        }

        internal static void Apply(Harmony harmony) =>
            Patches.Patch(harmony, typeof(StageVideoPatches), typeof(StageDirector), "Update", nameof(Update_Pre), nameof(Update_Post));

        private static void Update_Pre(StageDirector __instance)
        {
            try
            {
                if (_director != __instance) return;
                foreach (MonitorState state in Monitors.Values)
                {
                    if (state.Material == null) continue;
                    state.Material.shader = state.Shader;
                    state.Material.renderQueue = state.RenderQueue;
                    state.Material.SetTexture(MonitorTexture, state.Original);
                }
            }
            catch (Exception e)
            {
                ErrorLog.Once("Restoring stage monitors before the director update", e);
            }
        }

        private static void Update_Post(StageDirector __instance)
        {
            if (!Plugin.Settings.LoadVideos || Plugin.Audio == null) return;
            ConvertedChart chart = Plugin.Audio.ArmedChart;
            if (chart == null || chart.Videos.Count == 0) return;
            try
            {
                if (_chart != chart || _director != __instance)
                {
                    Stop();
                    _chart = chart;
                    _director = __instance;
                    int first = chart.Videos.FindIndex(video => video.Path != null);
                    if (first >= 0) Load(first);
                }
                if (!Plugin.Audio.Mixer.SongActive) return;
                double now = Plugin.Audio.Mixer.SongTimeMs + Plugin.Settings.AudioOffsetMs;
                int index = -1;
                while (index + 1 < chart.Videos.Count && chart.Videos[index + 1].TimeMs <= now) index++;
                if (index != _event)
                {
                    RestoreMonitors();
                    _event = index;
                    _started = false;
                    if (index >= 0 && index != _loadedEvent) Load(index);
                    else if (index < 0 && _player != null) _native.Pause(_player.Pointer);
                }
                if (index < 0 || _player == null || _failed) return;
                if (!_native.Prepared(_player.Pointer))
                {
                    if (Time.realtimeSinceStartup - _prepareAt > 15)
                        Fail("Video preparation timed out");
                    return;
                }
                double elapsed = Math.Max(0, (now - chart.Videos[index].TimeMs) / 1000);
                bool paused = InGameTimer.isPaused;
                if (!_started || now < _lastTime - 100 || now > _lastTime + 1000)
                {
                    _native.SetTime(_player.Pointer, elapsed);
                    _native.Play(_player.Pointer);
                    _started = true;
                    _paused = false;
                    _ended = false;
                    Plugin.L.LogInfo($"DTX video started: {chart.Videos[index].Path} at {now:0} ms (trigger {chart.Videos[index].TimeMs:0} ms)");
                }
                _native.SetReferenceTime(_player.Pointer, elapsed);
                _lastTime = now;
                if (_ended) return;
                if (paused != _paused)
                {
                    if (paused) _native.Pause(_player.Pointer);
                    else _native.Play(_player.Pointer);
                    _paused = paused;
                }
                IntPtr pointer = _native.GetTexture(_player.Pointer);
                if (pointer != IntPtr.Zero && __instance.m_helper != null)
                {
                    if (pointer != _videoTexturePointer || _videoTexture == null)
                    {
                        _videoTexture = new Texture(pointer);
                        _videoTexturePointer = pointer;
                    }
                    Render(__instance.m_helper, _videoTexture);
                }
            }
            catch (Exception error)
            {
                Fail("Stage video playback: " + error);
            }
        }

        private static void Load(int index)
        {
            _loadedEvent = index;
            _started = false;
            _failed = false;
            _ended = false;
            string path = _chart.Videos[index].Path;
            if (_player != null) _native.Stop(_player.Pointer);
            if (path == null)
            {
                _failed = true;
                Plugin.L.LogWarning("DTX video trigger has no readable file; keeping vanilla monitors");
                return;
            }
            _native ??= new NativeVideo();
            if (_player == null)
            {
                _object = new GameObject("BeatArenhax Stage Video");
                _object.SetActive(false);
                _player = _object.AddComponent<VideoPlayer>();
                _native.SetPlayOnAwake(_player.Pointer, 0);
                _native.SetAudioMode(_player.Pointer, (int)VideoAudioOutputMode.None);
                _native.SetRenderMode(_player.Pointer, (int)VideoRenderMode.APIOnly);
                _native.SetSource(_player.Pointer, (int)VideoSource.Url);
                _native.SetLooping(_player.Pointer, 0);
                _native.SetTimeReference(_player.Pointer, (int)VideoTimeReference.ExternalTime);
                _player.errorReceived = DelegateSupport.ConvertDelegate<VideoPlayer.ErrorEventHandler>(
                    new Action<VideoPlayer, string>((player, message) => Fail("DTX video decoder: " + message)));
                _player.loopPointReached = DelegateSupport.ConvertDelegate<VideoPlayer.EventHandler>(
                    new Action<VideoPlayer>(player =>
                    {
                        _ended = true;
                        RestoreMonitors();
                        Plugin.L.LogInfo("DTX video ended; restored vanilla stage animation");
                    }));
                _object.SetActive(true);
            }
            _native.SetUrl(_player.Pointer, IL2CPP.ManagedStringToIl2Cpp(System.IO.Path.GetFullPath(path)));
            _prepareAt = Time.realtimeSinceStartup;
            _native.Prepare(_player.Pointer);
            Plugin.L.LogInfo("Preparing DTX video: " + path);
        }

        private static void Render(Bvr.StageHelper helper, Texture texture)
        {
            if (_videoShader == null)
            {
                _videoShader = Shader.Find("Hidden/VideoComposite");
                if (_videoShader == null) throw new InvalidOperationException("The stereo-compatible video shader Hidden/VideoComposite is unavailable.");
                Plugin.L.LogInfo("DTX video shader: Hidden/VideoComposite (2D video in mono and stereo)");
            }
            Il2CppReferenceArray<Il2CppSystem.Collections.Generic.List<StageHelper.Monitor>> lists = helper.m_monitorLists;
            if (lists == null) return;
            if (Monitors.Count == 0)
            {
                foreach (Il2CppSystem.Collections.Generic.List<StageHelper.Monitor> list in lists)
                {
                    if (list == null) continue;
                    foreach (StageHelper.Monitor monitor in list) CaptureMonitor(monitor.m_material);
                }
            }
            foreach (MonitorState state in Monitors.Values)
            {
                Material material = state.Material;
                if (material == null) continue;
                Texture current = material.GetTexture(MonitorTexture);
                if (current != state.Replacement) state.Original = current;
                ConfigureVideoMaterial(material, VideoBackgroundQueue);
                material.SetTexture("_MainTex", texture);
                state.Replacement = texture;
            }
            if (Plugin.Settings.CenterVideoDim > 0f)
            {
                EnsureCenterOverlay(helper);
                _centerMaterial.SetTexture("_MainTex", DimCenterVideo(texture));
            }
        }

        private static void ConfigureVideoMaterial(Material material, int renderQueue)
        {
            // BlitCopy expects a texture array in instanced VR. VideoComposite samples
            // the decoder's 2D texture in both eyes, without fog or mesh vertex tint.
            material.shader = _videoShader;
            material.renderQueue = renderQueue;
            material.SetFloat("_AlphaParam", 1f);
            material.SetVector("_RightEyeUVOffset", Vector4.zero);
            material.SetTextureScale("_MainTex", Vector2.one);
            material.SetTextureOffset("_MainTex", Vector2.zero);
        }

        private static void CaptureMonitor(Material material)
        {
            if (material == null || Monitors.ContainsKey(material.GetInstanceID())) return;
            Monitors.Add(material.GetInstanceID(), new MonitorState
            {
                Material = material,
                Original = material.GetTexture(MonitorTexture),
                Shader = material.shader,
                RenderQueue = material.renderQueue,
            });
            Plugin.L.LogInfo("DTX video monitor: " + material.name);
        }

        private static void RestoreMonitors()
        {
            DestroyCenterOverlay();
            foreach (MonitorState state in Monitors.Values)
            {
                if (state.Material == null) continue;
                state.Material.shader = state.Shader;
                state.Material.renderQueue = state.RenderQueue;
                state.Material.SetTexture(MonitorTexture, state.Original);
            }
            Monitors.Clear();
            ReleaseDimmedVideo();
        }

        private static void Fail(string message)
        {
            _failed = true;
            Plugin.L.LogError(message + "; keeping vanilla stage animation");
            RestoreMonitors();
            if (_player != null) _native.Stop(_player.Pointer);
        }

        internal static void Stop()
        {
            RestoreMonitors();
            if (_player != null)
            {
                _player.errorReceived = null;
                _player.loopPointReached = null;
                _native.Stop(_player.Pointer);
            }
            if (_object != null) UnityEngine.Object.Destroy(_object);
            _object = null;
            _player = null;
            _chart = null;
            _director = null;
            _event = _loadedEvent = -1;
            _started = _paused = _failed = _ended = false;
            _lastTime = 0;
            _videoTexture = null;
            _videoTexturePointer = IntPtr.Zero;
            if (_dimOverlay != null) UnityEngine.Object.Destroy(_dimOverlay);
            _dimOverlay = null;
        }
    }
}
