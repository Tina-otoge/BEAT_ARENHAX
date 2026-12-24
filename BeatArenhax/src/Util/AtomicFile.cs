using System;
using System.IO;
using System.Text;

namespace BeatArenhax
{
    /// <summary>Crash-safe file replacement: write a temporary file beside the target, then swap it in.</summary>
    internal static class AtomicFile
    {
        /// <summary>Writes <paramref name="text"/> (UTF-8 without BOM by default) atomically to <paramref name="path"/>.</summary>
        internal static void WriteAllText(string path, string text, Encoding encoding = null) => Write(path, stream =>
                                                                                                          {
                                                                                                              byte[] bytes = (encoding ?? new UTF8Encoding(false)).GetBytes(text);
                                                                                                              stream.Write(bytes, 0, bytes.Length);
                                                                                                          });

        /// <summary>Writes through <paramref name="writer"/> into a temporary file, flushes it to disk, then replaces <paramref name="path"/>.</summary>
        internal static void Write(string path, Action<Stream> writer)
        {
            string fullPath = Path.GetFullPath(path);
            string directory = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
                throw new DirectoryNotFoundException("Directory does not exist: " + directory);
            string temporary = Path.Combine(directory, "." + Path.GetFileName(fullPath) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (FileStream stream = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    writer(stream);
                    stream.Flush(true);
                }
                if (File.Exists(fullPath)) File.Replace(temporary, fullPath, null);
                else File.Move(temporary, fullPath);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
    }
}
