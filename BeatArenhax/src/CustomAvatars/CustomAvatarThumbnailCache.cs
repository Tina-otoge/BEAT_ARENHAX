using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace BeatArenhax.CustomAvatars
{
    // Portraits photographed from the models (see CustomAvatarCapture) are cached in
    // BepInEx/cache/CustomAvatars_thumbnails (CustomAvatarLibrary.ThumbnailRoot, the root passed to
    // these methods), mirroring the avatar folder's tree: 100Avatars_001/Crimson.vrm caches to
    // 100Avatars_001/Crimson.vrm.jpg. Keeping the whole file name in the cached file's name means two
    // models sharing a base name never share a portrait.
    //
    // Plain file IO with no Unity types, so the standalone self-tests cover the path mapping and pruning.
    internal static class CustomAvatarThumbnailCache
    {
        internal const string FolderName = "CustomAvatars_thumbnails";
        internal const string Extension = ".jpg";

        private static int _version;

        // Bumped whenever a portrait is written, so windows showing the list can reload their images.
        internal static int Version => Volatile.Read(ref _version);

        // Absolute path of a model's cached portrait, or null when the id could name a file outside the
        // cache folder.
        internal static string PathFor(string root, string id) => Combine(root, id);

        internal static bool Exists(string root, string id) =>
            PathFor(root, id) is string path && File.Exists(path);

        internal static byte[] Read(string root, string id)
        {
            string path = PathFor(root, id);
            if (path == null) return null;
            try { return File.Exists(path) ? File.ReadAllBytes(path) : null; }
            catch (Exception) { return null; }
        }

        // Writes a captured portrait, replacing any older one for the same model.
        internal static bool Write(string root, string id, byte[] bytes, out string error)
        {
            error = null;
            string path = PathFor(root, id);
            if (path == null) { error = "no cache location for '" + id + "'"; return false; }
            if (bytes == null || bytes.Length == 0) { error = "the picture is empty"; return false; }
            try
            {
                string directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory)) _ = Directory.CreateDirectory(directory);
                File.WriteAllBytes(path, bytes);
            }
            catch (Exception e)
            {
                error = e.Message;
                return false;
            }
            _ = Interlocked.Increment(ref _version);
            return true;
        }

        // Deletes cached portraits whose model file is no longer present at the same relative path, and
        // the folders that leaves empty. Runs from the avatar folder scan (the boot scan) and needs no
        // confirmation: a deleted picture is regenerated the next time that model is previewed or applied.
        internal static List<string> Prune(string root, IEnumerable<string> ids, List<string> errors = null)
        {
            List<string> removed = [];
            if (root == null || ids == null || !Directory.Exists(root)) return removed;

            HashSet<string> keep = new(StringComparer.OrdinalIgnoreCase);
            foreach (string id in ids)
                if (!string.IsNullOrWhiteSpace(id)) _ = keep.Add(id.Replace('\\', '/'));

            string prefix = WithSeparator(root);
            List<string> files;
            try { files = [.. Directory.EnumerateFiles(root, "*" + Extension, SearchOption.AllDirectories)]; }
            catch (Exception e)
            {
                errors?.Add("listing the custom avatar thumbnails failed: " + e.Message);
                return removed;
            }
            foreach (string file in files)
            {
                string full;
                try { full = Path.GetFullPath(file); }
                catch (Exception) { continue; }
                if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                string relative = full[prefix.Length..].Replace('\\', '/');
                if (!relative.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)) continue;
                if (keep.Contains(relative[..^Extension.Length])) continue;
                try
                {
                    File.Delete(full);
                    removed.Add(relative);
                }
                catch (Exception e) { errors?.Add($"deleting the orphaned custom avatar thumbnail '{relative}' failed: {e.Message}"); }
            }

            if (removed.Count > 0) RemoveEmptyFolders(root, errors);
            return removed;
        }

        // Deepest first, so a folder that only held deleted pictures is empty by the time it is checked.
        private static void RemoveEmptyFolders(string root, List<string> errors)
        {
            List<string> directories;
            try { directories = [.. Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories)]; }
            catch (Exception e)
            {
                errors?.Add("listing the custom avatar thumbnail folders failed: " + e.Message);
                return;
            }
            directories.Sort((a, b) => b.Length.CompareTo(a.Length));
            foreach (string directory in directories)
            {
                try
                {
                    if (Directory.Exists(directory) && Directory.GetFileSystemEntries(directory).Length == 0)
                        Directory.Delete(directory);
                }
                catch (Exception e) { errors?.Add($"deleting the empty custom avatar thumbnail folder '{directory}' failed: {e.Message}"); }
            }
        }

        private static string Combine(string root, string id)
        {
            if (root == null || string.IsNullOrWhiteSpace(id)) return null;
            string relative = id.Replace('\\', '/');
            foreach (string segment in relative.Split('/'))
                if (segment.Length == 0 || segment == "." || segment == "..") return null;
            string path;
            try
            {
                path = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar) + Extension));
            }
            catch (Exception) { return null; }
            // An id must never be able to escape the cache folder.
            return path.StartsWith(WithSeparator(root), StringComparison.OrdinalIgnoreCase) ? path : null;
        }

        private static string WithSeparator(string path) =>
            path.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                ? path
                : path + Path.DirectorySeparatorChar;
    }
}
