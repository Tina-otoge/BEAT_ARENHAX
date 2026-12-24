using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using BeatArenhax.DTX;

namespace BeatArenhax.CustomSongs
{
    public sealed class CustomSongChart
    {
        public string Path;
        public string Label;
        public double DLevel;
        public int SetIndex;

        public string GetDecimalLevelText() => (DLevel / 10).ToString("0.00", CultureInfo.InvariantCulture);

        /// <summary>The label from set.def, with the usual abbreviations written out.</summary>
        public string GetDisplayLabel() => (Label ?? "").Trim().ToUpperInvariant() switch
        {
            "BSC" or "BAS" => "BASIC",
            "ADV" => "ADVANCED",
            "EXT" => "EXTREME",
            "MAS" or "MST" or "MSTR" => "MASTER",
            _ => (Label ?? "").Trim(),
        };

        public string GetDifficultyTag(bool advanced)
        {
            foreach (string token in (Label ?? "").ToUpperInvariant().Split([' ', '_', '-', '.', '(', ')', '[', ']']))
            {
                string tag = token switch
                {
                    "BSC" or "BAS" or "BASIC" or "BEGINNER" => "BSC",
                    "ADV" or "ADVANCED" => "ADV",
                    "EXT" or "EXTREME" => "EXT",
                    "MAS" or "MST" or "MSTR" or "MASTER" => "MAS",
                    "INS" or "INSANE" => "INS",
                    _ => null,
                };
                if (tag != null) return tag;
            }
            return advanced ? "ADV" : "BSC";
        }
    }

    public sealed class ConvertedCustomChart
    {
        public CustomSongChart Definition { get; init; }
        public ConvertedChart Chart { get; init; }
        public string ParamJson { get; init; }
        public Dictionary<int, int> WavToNote { get; init; }
    }

    public sealed class FolderInfo
    {
        public string Name;
        public string Directory;
        public string PreImagePath;
        public readonly List<int> SongIds = [];
    }

    public sealed class CustomSong
    {
        public int Id;
        public string Folder;
        public string RelativeFolder;
        public string DisplayFolderName;
        public string Title;
        public string Artist;
        public List<CustomSongChart> Charts = [];
        public CustomSongChart CasualChart;
        public CustomSongChart AdvancedChart;
        public int CasualLevel;
        public int AdvancedLevel;
        public string PreviewPath;
        public string PreImagePath;

        private readonly object _lock = new();
        private readonly Dictionary<(int SetIndex, bool Casual), ConvertedCustomChart> _convertedCharts = [];

        public ConvertedCustomChart GetConvertedChart(Settings settings, Func<string, double> durationMs, int visibleIndex)
        {
            ArgumentNullException.ThrowIfNull(settings);
            ArgumentNullException.ThrowIfNull(durationMs);
            lock (_lock)
            {
                IReadOnlyList<CustomSongChart> visible = CustomChartSelection.Select(Charts, settings.DifficultiesCut);
                if (visibleIndex < 0 || visibleIndex >= visible.Count)
                    throw new ArgumentOutOfRangeException(nameof(visibleIndex), "No custom chart exists at this position.");
                CustomSongChart definition = visible[visibleIndex];
                bool casual = visibleIndex == 0;
                (int SetIndex, bool casual) key = (definition.SetIndex, casual);
                if (_convertedCharts.TryGetValue(key, out ConvertedCustomChart cached)) return cached;

                ChartConverter converter = new(settings, durationMs);
                ConvertedChart chart = converter.Prepare(DtxChart.Load(definition.Path), casual);
                Dictionary<int, int> map = GameParamWriter.AssignNotes([chart.Notes]);
                ChartConverter.Finish(chart, map);
                ConvertedCustomChart result = new()
                {
                    Definition = definition,
                    Chart = chart,
                    WavToNote = map,
                    ParamJson = GameParamWriter.BuildJson(map, chart.Notes),
                };
                _convertedCharts.Add(key, result);
                return result;
            }
        }

        public void ReleaseConverted()
        {
            lock (_lock) _convertedCharts.Clear();
        }
    }

    public sealed class SongLibrary
    {
        // Published together when a scan finishes, so readers on other threads never observe a half-built library.
        // Treat the published collections as read-only; a rescan replaces them instead of mutating them.
        private sealed record Snapshot(List<CustomSong> Songs, Dictionary<int, CustomSong> ById, List<FolderInfo> Folders);
        private volatile Snapshot _snapshot = new([], [], []);

        public List<CustomSong> Songs => _snapshot.Songs;
        public Dictionary<int, CustomSong> ById => _snapshot.ById;
        public List<FolderInfo> Folders => _snapshot.Folders;
        public readonly List<string> Warnings = [];
        private readonly Dictionary<string, FolderInfo> _folderNames = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, FolderInfo> _foldersByName = new(StringComparer.OrdinalIgnoreCase);

        public static string ReadSetDefValue(string line, string key)
        {
            if (!line.StartsWith("#" + key, StringComparison.OrdinalIgnoreCase)) return null;
            string v = line[(key.Length + 1)..];
            return v.Length > 0 && v[0] != ' ' && v[0] != '\t' && v[0] != ':' ? null : v.TrimStart(':', ' ', '\t').Trim();
        }

        public void Scan(string root, Settings settings, string idFile)
        {
            _folderNames.Clear();
            _foldersByName.Clear();
            List<CustomSong> songs = [];
            Dictionary<int, CustomSong> byId = [];
            List<FolderInfo> folders = [];
            if (!Directory.Exists(root))
            {
                Warnings.Add("Song folder does not exist: " + root);
                _snapshot = new Snapshot(songs, byId, folders);
                return;
            }

            Dictionary<string, int> ids = LoadIds(idFile);
            HashSet<int> usedIds = [.. ids.Values];
            bool idsChanged = false;

            SortedSet<string> dirs = new(StringComparer.OrdinalIgnoreCase);
            foreach (string file in SafeEnumerate(root, "*.dtx")) _ = dirs.Add(Path.GetDirectoryName(file));
            foreach (string file in SafeEnumerate(root, "set.def")) _ = dirs.Add(Path.GetDirectoryName(file));

            foreach (string dir in dirs)
            {
                try
                {
                    CustomSong song = LoadSongFolder(root, dir, settings);
                    if (song == null) continue;
                    string key = song.RelativeFolder.ToLowerInvariant();
                    if (!ids.TryGetValue(key, out int id))
                    {
                        id = settings.FirstSongId;
                        while (usedIds.Contains(id) && id <= SongIds.MaxCustom) id++;
                        if (id > SongIds.MaxCustom) { Warnings.Add("Too many custom songs, skipping " + dir); continue; }
                        ids[key] = id; _ = usedIds.Add(id); idsChanged = true;
                    }
                    song.Id = id;
                    songs.Add(song);
                    byId[id] = song;
                    if (settings.DisplayFolderName || settings.DisplayFolderPicker)
                        AddToFolder(folders, GetFolder(root, song.Folder), song);
                }
                catch (Exception e)
                {
                    Warnings.Add("Failed to read " + dir + ": " + e.Message);
                }
            }
            if (idsChanged)
            {
                try { SaveIds(idFile, ids); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    Warnings.Add("Failed to save custom song IDs to " + idFile + ": " + e.Message);
                }
            }
            folders.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            _snapshot = new Snapshot(songs, byId, folders);
        }

        private void AddToFolder(List<FolderInfo> folders, FolderInfo source, CustomSong song)
        {
            if (!_foldersByName.TryGetValue(source.Name, out FolderInfo folder))
            {
                folder = source;
                _foldersByName[folder.Name] = folder;
                folders.Add(folder);
            }
            else if (folder.PreImagePath == null && source.PreImagePath != null)
                folder.PreImagePath = source.PreImagePath;
            folder.SongIds.Add(song.Id);
        }

        private static IEnumerable<string> SafeEnumerate(string root, string pattern)
        {
            Stack<string> stack = new();
            stack.Push(root);
            while (stack.Count > 0)
            {
                string directory = stack.Pop();
                string[] files = [], subs = [];
                try { files = Directory.GetFiles(directory, pattern); } catch { }
                try { subs = Directory.GetDirectories(directory); } catch { }
                foreach (string file in files) yield return file;
                foreach (string subdirectory in subs) stack.Push(subdirectory);
            }
        }

        private CustomSong LoadSongFolder(string root, string dir, Settings settings)
        {
            CustomSong song = new() { Folder = dir, RelativeFolder = Path.GetRelativePath(root, dir) };
            string setDef = FindFile(dir, "set.def");
            string setTitle = null;
            if (setDef != null)
            {
                Dictionary<int, string> labels = [];
                Dictionary<int, string> files = [];
                foreach (string raw in DtxChart.ReadLines(setDef))
                {
                    string line = raw.Trim();
                    string title = ReadSetDefValue(line, "TITLE");
                    if (title != null) { setTitle ??= title; continue; }
                    for (int i = 1; i <= 5; i++)
                    {
                        string chartFile = ReadSetDefValue(line, "L" + i + "FILE");
                        if (chartFile != null) files[i] = chartFile;
                        string label = ReadSetDefValue(line, "L" + i + "LABEL");
                        if (label != null) labels[i] = label;
                    }
                }
                foreach (KeyValuePair<int, string> entry in files)
                {
                    string chartPath = Path.Combine(dir, entry.Value.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(chartPath)) continue;
                    string label = labels.TryGetValue(entry.Key, out string chartLabel) ? chartLabel : "L" + entry.Key;
                    song.Charts.Add(new CustomSongChart { Path = chartPath, SetIndex = entry.Key, Label = label });
                }
            }
            if (song.Charts.Count == 0)
            {
                int idx = 0;
                foreach (string chartPath in Directory.GetFiles(dir, "*.dtx").OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
                    song.Charts.Add(new CustomSongChart { Path = chartPath, SetIndex = ++idx, Label = Path.GetFileNameWithoutExtension(chartPath) });
            }
            if (song.Charts.Count == 0) return null;

            DtxChart firstHeader = null;
            foreach (CustomSongChart chart in song.Charts)
            {
                DtxChart header = DtxChart.Load(chart.Path, headerOnly: true);
                chart.DLevel = header.DLevel;
                if (firstHeader == null || (string.IsNullOrEmpty(firstHeader.Title) && !string.IsNullOrEmpty(header.Title))) firstHeader = header;
                if (song.PreviewPath == null && !string.IsNullOrEmpty(header.Preview)) song.PreviewPath = header.ResolveFile(header.Preview, true);
                if (song.PreImagePath == null && !string.IsNullOrEmpty(header.PreImage)) song.PreImagePath = header.ResolveFile(header.PreImage, false);
                if (string.IsNullOrEmpty(song.Artist) && !string.IsNullOrEmpty(header.Artist)) song.Artist = header.Artist;
            }
            song.Charts = [.. song.Charts.OrderBy(c => c.DLevel).ThenBy(c => c.SetIndex)];
            song.Title = !string.IsNullOrWhiteSpace(setTitle) ? setTitle
                : !string.IsNullOrWhiteSpace(firstHeader?.Title) ? firstHeader.Title
                : Path.GetFileName(dir);
            song.Artist ??= "";
            if (settings.DisplayFolderName) song.DisplayFolderName = GetFolder(root, dir).Name;

            song.CasualChart = Pick(song.Charts, settings.DifficultiesCut, false);
            song.AdvancedChart = Pick(song.Charts, settings.DifficultiesCut, true);
            song.AdvancedLevel = ChartConverter.ToGameLevel(song.AdvancedChart.DLevel);
            song.CasualLevel = Math.Min(song.AdvancedLevel, ChartConverter.ToGameLevel(song.CasualChart.DLevel));
            return song;
        }

        // The folder a song is listed under: its nearest ancestor with a titled box.def, else the topmost folder below the root.
        private FolderInfo GetFolder(string root, string songFolder)
        {
            const string prefix = "DTXFiles.";
            DirectoryInfo scanRoot = new(Path.GetFullPath(root));
            DirectoryInfo songDirectory = new(Path.GetFullPath(songFolder));
            bool isRoot = SamePath(songDirectory, scanRoot);
            string cacheKey = (isRoot ? songDirectory : songDirectory.Parent ?? songDirectory).FullName;
            if (_folderNames.TryGetValue(cacheKey, out FolderInfo cached)) return cached;

            FolderInfo result = null;
            DirectoryInfo group = songDirectory;
            for (DirectoryInfo ancestor = isRoot ? null : songDirectory.Parent; ancestor != null; ancestor = ancestor.Parent)
            {
                string title = ReadBoxValue(ancestor.FullName, "TITLE", out string box);
                if (title != null)
                {
                    result = new FolderInfo { Name = title, Directory = ancestor.FullName };
                    break;
                }
                if (box != null) Warnings.Add("No non-empty #TITLE in " + box + "; using the folder name.");
                if (SamePath(ancestor, scanRoot)) break;
                group = ancestor;
            }
            if (result == null)
            {
                if (scanRoot.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) group = scanRoot;
                string name = group.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? group.Name[prefix.Length..] : group.Name;
                result = new FolderInfo { Name = name, Directory = group.FullName };
            }
            result.PreImagePath = FindFolderImage(result.Directory);
            _folderNames[cacheKey] = result;
            return result;
        }

        private static bool SamePath(DirectoryInfo a, DirectoryInfo b) => a.FullName.Equals(b.FullName, StringComparison.OrdinalIgnoreCase);

        private string FindFolderImage(string directory)
        {
            string image = ReadBoxValue(directory, "PREIMAGE", out _);
            if (image != null)
            {
                string path = Path.GetFullPath(Path.Combine(directory, image.Trim('"')
                    .Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar)));
                if (File.Exists(path)) return path;
                Warnings.Add("Folder image does not exist: " + path + "; trying pre.png.");
            }
            return FindFile(directory, "pre.png");
        }

        // First non-empty value of a box.def key, or null. Also returns the box.def itself, or null when there is none.
        private string ReadBoxValue(string directory, string key, out string box)
        {
            box = FindFile(directory, "box.def");
            if (box == null) return null;
            try
            {
                return DtxChart.ReadLines(box).Select(line => ReadSetDefValue(line.Trim(), key))
                    .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Warnings.Add("Reading " + box + ": " + e.Message);
                box = null;
                return null;
            }
        }

        private string FindFile(string directory, string name)
        {
            try
            {
                return Directory.GetFiles(directory).FirstOrDefault(file => Path.GetFileName(file).Equals(name, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Warnings.Add("Reading " + directory + ": " + e.Message);
                return null;
            }
        }

        // The charts are already sorted from easiest to hardest.
        private static CustomSongChart Pick(List<CustomSongChart> charts, ChartDifficultyCut cut, bool advanced)
        {
            int chartIndex = cut == ChartDifficultyCut.Easiest
                ? (advanced ? Math.Min(1, charts.Count - 1) : 0)
                : (advanced ? charts.Count - 1 : Math.Max(0, charts.Count - 2));
            return charts[chartIndex];
        }

        private static Dictionary<string, int> LoadIds(string file)
        {
            Dictionary<string, int> d = [];
            if (!File.Exists(file)) return d;
            foreach (string line in File.ReadAllLines(file, Encoding.UTF8))
            {
                int tab = line.IndexOf('\t');
                if (tab <= 0) continue;
                if (!int.TryParse(line[..tab], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)) continue;
                d[line[(tab + 1)..].Trim().ToLowerInvariant()] = id;
            }
            return d;
        }

        private static void SaveIds(string file, Dictionary<string, int> ids)
        {
            StringBuilder sb = new();
            _ = sb.AppendLine("; music id <TAB> song folder (relative to the song path). Keeps scores attached to the right song.");
            foreach (KeyValuePair<string, int> entry in ids.OrderBy(item => item.Value))
                _ = sb.Append(entry.Value.ToString(CultureInfo.InvariantCulture)).Append('\t').AppendLine(entry.Key);
            AtomicFile.WriteAllText(file, sb.ToString(), new UTF8Encoding(false));
        }
    }
}
