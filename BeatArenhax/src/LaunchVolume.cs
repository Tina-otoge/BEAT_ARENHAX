using System;
using UnityEngine;

namespace BeatArenhax
{
    /// <summary>
    /// Applies --volume to the game's CRI output and to Unity audio. CustomAudioEngine applies it to custom songs.
    /// The Windows mixer volume is not used because Windows would remember it for the next launch.
    /// </summary>
    internal static class LaunchVolume
    {
        private const string MasterBus = "MasterOut";

        private static float _gameVolume = 1f;
        private static float _applied = -1f;
        private static bool _logged;

        // Called every frame: CRI starts after the plugin, and loading its settings resets the bus volume.
        internal static void Update()
        {
            float scale = Plugin.Launch.Volume;
            if (scale >= 1f) return;
            if (AudioListener.volume != scale) AudioListener.volume = scale;
            if (!CriAtomPlugin.IsLibraryInitialized()) return;
            CriAtomExAsr.GetBusVolume(MasterBus, out float current);
            if (Math.Abs(current - _applied) < 0.0001f) return;
            _gameVolume = current;
            _applied = _gameVolume * scale;
            CriAtomExAsr.SetBusVolume(MasterBus, _applied);
            if (_logged) return;
            _logged = true;
            Plugin.L.LogInfo($"Launch volume {scale} applied (CRI {MasterBus}: {_gameVolume} -> {_applied})");
        }
    }
}
