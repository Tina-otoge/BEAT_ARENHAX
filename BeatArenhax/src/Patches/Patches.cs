using System;
using System.Reflection;
using BeatArenhax.CustomAvatars;
using BeatArenhax.CustomSongs;
using HarmonyLib;

namespace BeatArenhax
{
    internal static class Patches
    {
        [ThreadStatic] private static bool _inCurrentSong;

        // Applied in this order: hooks on the same method run in registration order.
        private static readonly Action<Harmony>[] Features =
        [
            StartupPatches.Apply,
            DemoPlayer.Apply,
            GrabWithoutWaitPatches.Apply,
            SongPanelPatches.Apply,
            ResultMenuPatches.Apply,
            FastSlowPatches.Apply,
            VirtualScreenPatches.Apply,
            PedalPatches.Apply,
            SpectatorPatches.Apply,
            SongDataPatches.Apply,
            PartnerReplayPatches.Apply,
            CustomScorePatches.Apply,
            DecimalLevelPatches.Apply,
            CustomDifficultyPatches.Apply,
            AudioPatches.Apply,
            StageVideoPatches.Apply,
            SongSelectPatches.Apply,
            SongWheelStatsPatches.Apply,
            FolderNamePatches.Apply,
            FolderPickerPatches.Apply,
            SongWheelTouchPatches.Apply,
            OfflineUIPatches.Apply,
            QuitButtonPatches.Apply,
            ModSettingsMenuPatches.Apply,
            ArtworkPatches.Apply,
            SongWheelLazyPatches.Apply,
            PlayerInfoPatches.Apply,
            ResultDifficultyPatches.Apply,
            CustomAvatarPatches.Apply,
        ];

        internal static void Apply(Harmony h)
        {
            foreach (Action<Harmony> apply in Features)
                ErrorLog.Run(apply.Method.DeclaringType?.Name, () => apply(h));
        }

        // Finalizers run even when the original throws; use them to reset state set by a prefix.
        internal static void Patch(Harmony h, Type owner, Type targetType, string method, string prefix, string postfix = null, string finalizer = null, int prefixPriority = Priority.Normal)
        {
            try
            {
                MethodInfo target = AccessTools.Method(targetType, method) ?? throw new MissingMethodException(targetType.Name, method);
                _ = h.Patch(target,
                    prefix: prefix != null ? new HarmonyMethod(owner, prefix) { priority = prefixPriority } : null,
                    postfix: postfix != null ? new HarmonyMethod(owner, postfix) : null,
                    finalizer: finalizer != null ? new HarmonyMethod(owner, finalizer) : null,
                    ilmanipulator: null);
            }
            catch (Exception e)
            {
                Plugin.L.LogError($"Patch {targetType.Name}.{method} failed: {e.Message}");
            }
        }

        /// <summary>Prefixes the hand haptics call. Its GuitarHand overload is not used by buttons.</summary>
        internal static void PatchHandVibration(Harmony h, Type owner, string prefix)
        {
            try
            {
                MethodInfo target = AccessTools.Method(typeof(BInput), nameof(BInput.StartVibration),
                    [typeof(BInput.Hand), typeof(BInput.Vibration), typeof(float)])
                    ?? throw new MissingMethodException(nameof(BInput), nameof(BInput.StartVibration));
                _ = h.Patch(target, prefix: new HarmonyMethod(owner, prefix));
            }
            catch (Exception e)
            {
                Plugin.L.LogError("Patch BInput.StartVibration(Hand) failed: " + e.Message);
            }
        }

        internal static CustomSong SongById(int id) => Plugin.Library.ById.TryGetValue(id, out CustomSong song) ? song : null;

        internal static CustomSong CurrentSong()
        {
            if (_inCurrentSong) return null;
            _inCurrentSong = true;
            try
            {
                PlayerInfoManager playerInfo = PlayerInfoManager.GetInstance();
                return playerInfo == null ? null : SongById(playerInfo.CurrentMusicID);
            }
            catch { return null; }
            finally { _inCurrentSong = false; }
        }

        internal static CustomSong CurrentDrumSong()
        {
            CustomSong song = CurrentSong();
            if (song == null || _inCurrentSong) return null;
            _inCurrentSong = true;
            try { return PlayerInfoManager.GetInstance().CurrentPlayType == PlayType.Drum ? song : null; }
            catch { return null; }
            finally { _inCurrentSong = false; }
        }
    }
}
