using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BeatArenhax.CustomAvatars
{
    // One avatar file found in the custom avatar folder. Parsing is done on a worker thread; the
    // resulting document is kept so the main thread only has to create meshes and textures.
    internal sealed class CustomAvatarModel
    {
        private const long MaxFileBytes = 512L * 1024 * 1024;

        internal string Id;          // stable key stored in the ini (path relative to the avatar root)
        internal string Path;        // absolute file path
        internal string DisplayName; // the model's own title (VRM meta, glTF extras), else the file name
        internal string Title;
        internal string Error;
        internal GltfDocument Document;
        internal Dictionary<HumanoidBone, int> Bones;
        internal float Height;       // feet-to-head extent in glTF units, for scaling

        internal bool IsValid => Error == null && Document != null && Bones != null;

        internal static CustomAvatarModel Load(string root, string path)
        {
            CustomAvatarModel model = new()
            {
                Path = path,
                Id = RelativeId(root, path),
                DisplayName = System.IO.Path.GetFileName(path),
            };
            try
            {
                long length = new FileInfo(path).Length;
                if (length is <= 0 or > MaxFileBytes)
                    throw new InvalidDataException($"unexpected file size ({length} bytes)");
                model.Document = string.Equals(System.IO.Path.GetExtension(path), ".fbx", StringComparison.OrdinalIgnoreCase)
                    ? FbxImporter.Import(path, root)
                    : GltfDocument.Load(path);
                model.Title = model.Document.Title?.Trim();
                if (!string.IsNullOrWhiteSpace(model.Title)) model.DisplayName = model.Title;
                model.Bones = HumanoidMap.Resolve(model.Document, out string reason);
                if (model.Bones == null) throw new FormatException(reason ?? "not a humanoid model");
                if (!model.Document.Meshes.Any(mesh => mesh.Primitives.Count > 0))
                    throw new FormatException("contains no meshes");
                model.Measure();
            }
            catch (Exception e)
            {
                model.Error = e.Message;
            }
            return model;
        }

        private static string RelativeId(string root, string path)
        {
            string full = System.IO.Path.GetFullPath(path);
            string directory = System.IO.Path.GetFullPath(root);
            if (!directory.EndsWith(System.IO.Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
                directory += System.IO.Path.DirectorySeparatorChar;
            return full.StartsWith(directory, StringComparison.OrdinalIgnoreCase)
                ? full[directory.Length..].Replace('\\', '/')
                : System.IO.Path.GetFileName(path);
        }

        // Vertical distance from the feet to the top of the head, used to scale the model to the game's
        // characters. Node translations are composed up the chain because glTF nodes transform locally.
        private void Measure()
        {
            float feet = WorldHeight(HumanoidBone.LeftFoot);
            float otherFeet = WorldHeight(HumanoidBone.RightFoot);
            if (!float.IsNaN(otherFeet) && (float.IsNaN(feet) || otherFeet < feet)) feet = otherFeet;
            float head = WorldHeight(HumanoidBone.Head);
            if (float.IsNaN(feet) || float.IsNaN(head)) return;
            Height = Math.Max(0f, head - feet);
        }

        private float WorldHeight(HumanoidBone bone)
        {
            if (!Bones.TryGetValue(bone, out int node)) return float.NaN;
            // Walks up the chain applying each node's full transform, because exporters such as Blender
            // give bones rotated local axes that a plain sum of translations would get wrong.
            float x = 0f, y = 0f, z = 0f;
            int current = node;
            int guard = 0;
            while (current >= 0 && guard++ < 128)
            {
                GltfDocument.Node n = Document.Nodes[current];
                if (n.Scale is { Length: >= 3 }) (x, y, z) = (x * n.Scale[0], y * n.Scale[1], z * n.Scale[2]);
                if (n.Rotation is { Length: >= 4 }) Quatd.Rotate(n.Rotation, ref x, ref y, ref z);
                if (n.Translation is { Length: >= 3 }) (x, y, z) = (x + n.Translation[0], y + n.Translation[1], z + n.Translation[2]);
                current = n.Parent;
            }
            return y;
        }

        private static readonly string[] Extensions = [".vrm", ".glb", ".fbx"];

        // Scans a folder for avatar files. This touches no Unity types, so it is safe on a worker
        // thread and is also exercised by the standalone self-tests. 'enumerated' is false when the
        // folder could not be listed, which callers must not mistake for an empty folder.
        internal static List<CustomAvatarModel> ScanFolder(string root) => ScanFolder(root, out _);

        internal static List<CustomAvatarModel> ScanFolder(string root, out bool enumerated)
        {
            List<CustomAvatarModel> models = [];
            enumerated = false;
            if (!Directory.Exists(root)) return models;
            try
            {
                foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                    if (Extensions.Contains(System.IO.Path.GetExtension(file).ToLowerInvariant()))
                        models.Add(Load(root, file));
            }
            catch (Exception)
            {
                // A folder that vanished or became unreadable mid-scan: the models found so far are
                // still listed, but the result must not be used to decide what to delete.
                return models;
            }
            enumerated = true;
            models.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
            return models;
        }
    }
}
