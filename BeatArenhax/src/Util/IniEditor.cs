using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace BeatArenhax
{
    /// <summary>Changes single lines of an ini file and keeps everything else as the user wrote it.</summary>
    internal static class IniEditor
    {
        /// <summary>Sets each value, adding the section or key when it is missing.</summary>
        internal static void SetValues(string path, IReadOnlyList<(string Section, string Key, string Value)> values) =>
            Edit(path, values, static (lines, section, key, value) =>
            {
                int index = FindKey(lines, section, key);
                if (index >= 0)
                {
                    lines[index] = ReplaceValue(lines[index], value);
                    return;
                }

                int start = lines.FindIndex(line => IsHeaderOf(line, section));
                if (start < 0)
                {
                    if (lines.Count > 0 && !string.IsNullOrWhiteSpace(lines[^1])) lines.Add("");
                    lines.Add($"[{section}]");
                    start = lines.Count - 1;
                }
                int end = lines.FindIndex(start + 1, IsHeader);
                if (end < 0) end = lines.Count;
                while (end > start + 1 && string.IsNullOrWhiteSpace(lines[end - 1])) end--;
                lines.Insert(end, $"{key}={value}");
            });

        /// <summary>Comments out the line of each key and adds one with the given value under it.</summary>
        internal static void ReplaceLines(string path, IReadOnlyList<(string Section, string Key, string Value)> values) =>
            Edit(path, values, static (lines, section, key, value) =>
            {
                int index = FindKey(lines, section, key);
                if (index < 0) return;
                lines[index] = "; " + lines[index].TrimStart();
                lines.Insert(index + 1, $"{key}={value}");
            });

        private static void Edit(string path, IReadOnlyList<(string Section, string Key, string Value)> values,
            Action<List<string>, string, string, string> edit)
        {
            ArgumentNullException.ThrowIfNull(values);
            string original = File.ReadAllText(path);
            string newline = original.Contains("\r\n", StringComparison.Ordinal) ? "\r\n"
                : original.Contains('\r') ? "\r" : "\n";
            List<string> lines = [];
            using (StringReader reader = new(original))
            {
                string line;
                while ((line = reader.ReadLine()) != null) lines.Add(line);
            }

            foreach ((string section, string key, string value) in values)
            {
                if (string.IsNullOrWhiteSpace(section) || string.IsNullOrWhiteSpace(key)
                    || value == null || value.Contains('\r') || value.Contains('\n'))
                    throw new ArgumentException($"Invalid ini entry: [{section}] {key}={value}");
                edit(lines, section, key, value);
            }

            string updated = string.Join(newline, lines);
            if (original.EndsWith('\n') || original.EndsWith('\r')) updated += newline;
            AtomicFile.WriteAllText(path, updated, new UTF8Encoding(false));
        }

        // A section can be split over several places of the file.
        private static int FindKey(List<string> lines, string section, string key)
        {
            bool inSection = false;
            for (int i = 0; i < lines.Count; i++)
            {
                if (IsHeader(lines[i])) inSection = IsHeaderOf(lines[i], section);
                int equals = lines[i].IndexOf('=');
                if (inSection && equals > 0 && lines[i][..equals].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        private static bool IsHeader(string line)
        {
            string trimmed = line.Trim();
            return trimmed.Length >= 3 && trimmed[0] == '[' && trimmed[^1] == ']';
        }

        private static bool IsHeaderOf(string line, string section) =>
            line.Trim().Equals($"[{section}]", StringComparison.OrdinalIgnoreCase);

        // Keeps the spacing around the value. The ini provider has no inline comments, so everything after '=' is the value.
        private static string ReplaceValue(string line, string value)
        {
            int start = line.IndexOf('=') + 1;
            string tail = line[start..];
            string trimmed = tail.Trim();
            if (trimmed.Length == 0) return line[..start] + value + tail;
            int offset = tail.IndexOf(trimmed, StringComparison.Ordinal);
            return line[..start] + tail[..offset] + value + tail[(offset + trimmed.Length)..];
        }
    }
}
