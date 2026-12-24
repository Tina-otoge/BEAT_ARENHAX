using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace BeatArenhax.CustomAvatars
{
    // Scans the configured folder for .vrm, .glb and .fbx models and keeps the last result. Parsing and
    // validation live in CustomAvatarModel, which touches no Unity types.
    internal static class CustomAvatarLibrary
    {
        private static CustomAvatarModel[] _models = [];
        internal static IReadOnlyList<CustomAvatarModel> Models => _models;
        internal static string Root { get; private set; }

        // Where the captured portraits are cached. Generated files, so they live in BepInEx's cache folder.
        internal static string ThumbnailRoot { get; } =
            Path.GetFullPath(Path.Combine(BepInEx.Paths.CachePath, CustomAvatarThumbnailCache.FolderName));

        internal static CustomAvatarModel ById(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            foreach (CustomAvatarModel model in _models)
                if (model.IsValid && string.Equals(model.Id, id, StringComparison.OrdinalIgnoreCase))
                    return model;
            return null;
        }

        /// <summary>Scans the avatar folder on a worker and publishes the result on the main thread.</summary>
        internal static void Start(string root)
        {
            Root = Path.GetFullPath(root);
            _ = Task.Run(() =>
            {
                try
                {
                    _ = Directory.CreateDirectory(Root);
                    List<CustomAvatarModel> models = CustomAvatarModel.ScanFolder(Root, out bool enumerated);
                    // Portraits of models that are gone are deleted, unless the folder could not be listed.
                    List<string> orphans = enumerated ? CustomAvatarThumbnailCache.Prune(ThumbnailRoot, models.Select(model => model.Id)) : [];
                    Plugin.RunOnMainThread(() =>
                    {
                        _models = [.. models];
                        LogResult(models, orphans);
                    });
                }
                catch (Exception e) { Plugin.L.LogError("Scanning custom avatars failed: " + e); }
            });
        }

        private static void LogResult(List<CustomAvatarModel> models, List<string> orphans)
        {
            const int shown = 10;
            Plugin.L.LogInfo($"Custom avatars: {models.Count(model => model.IsValid)} usable of {models.Count} found in {Root}");
            foreach (CustomAvatarModel model in models)
            {
                if (!model.IsValid) Plugin.L.LogWarning($"Custom avatar '{model.Id}' skipped: {model.Error}");
                if (model.Document == null) continue;
                foreach (string warning in model.Document.Warnings)
                    Plugin.L.LogWarning($"Custom avatar '{model.Id}': {warning}");
            }
            if (orphans.Count == 0) return;
            string more = orphans.Count > shown ? $", and {orphans.Count - shown} more" : "";
            Plugin.L.LogInfo($"Custom avatar thumbnails: deleted {orphans.Count} without a matching avatar: '{string.Join("', '", orphans.Take(shown))}'{more}");
        }
    }
}
