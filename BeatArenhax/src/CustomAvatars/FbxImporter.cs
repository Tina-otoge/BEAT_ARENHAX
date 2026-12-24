using System;
using System.Collections.Generic;
using System.IO;

namespace BeatArenhax.CustomAvatars
{
    // Builds a GltfDocument from a binary FBX so the rest of the avatar pipeline (humanoid mapping, rig,
    // pose driver) treats it exactly like a glTF/VRM model. The output follows glTF conventions: right-
    // handed, Y up, v measured from the top of the image.
    //
    // The importer targets what Unity asset rippers and Blender/Mixamo exports produce: a node hierarchy
    // with Lcl TRS values, triangulated or polygonal meshes with Direct or IndexToDirect layers, and
    // skin deformers with clusters. Unity materials exported next to the FBX ("Materials/<name>.json", as
    // written by AssetStudio) supply what FBX cannot: texture, alpha mode, cutoff and culling.
    //
    // The work is split by stage: FbxScene (nodes, bind pose, handedness), FbxMeshBuilder (meshes and
    // skins), FbxMaterialResolver (materials and image lookup) and FbxDecalSnapper (decal shells).
    internal sealed partial class FbxImporter
    {
        private readonly string _path;
        private readonly string _directory;
        private readonly string _libraryRoot;
        private readonly GltfDocument _doc = new();
        private readonly MemoryStream _buffer = new();

        private readonly Dictionary<long, FbxNode> _models = [];
        private readonly List<long> _modelOrder = [];
        private readonly Dictionary<long, FbxNode> _geometries = [];
        private readonly Dictionary<long, FbxNode> _materials = [];
        private readonly Dictionary<long, FbxNode> _textures = [];
        private readonly Dictionary<long, FbxNode> _videos = [];
        private readonly Dictionary<long, FbxNode> _deformers = [];

        private readonly Dictionary<long, long> _parentOf = [];
        private readonly Dictionary<long, long> _geometryOf = [];
        private readonly Dictionary<long, List<long>> _materialsOf = [];
        private readonly Dictionary<long, long> _skinOf = [];
        private readonly Dictionary<long, List<long>> _clustersOf = [];
        private readonly Dictionary<long, long> _boneOf = [];
        private readonly Dictionary<long, List<long>> _texturesOf = [];
        private readonly Dictionary<long, long> _videoOf = [];

        private readonly Dictionary<long, int> _nodeIndex = [];
        private readonly Dictionary<long, int> _materialIndex = [];
        private readonly Dictionary<string, int> _imageIndex = new(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, string> _imageFiles;
        private double[][] _globals;
        private bool _mirrored;

        private FbxImporter(string path, string libraryRoot)
        {
            _path = Path.GetFullPath(path);
            _directory = Path.GetDirectoryName(_path) ?? "";
            _libraryRoot = string.IsNullOrEmpty(libraryRoot) ? null : Path.GetFullPath(libraryRoot);
        }

        // `libraryRoot` is the avatar folder the file was found in, if any: a model lying directly in it
        // only looks for textures next to itself, not through every other avatar's folder.
        internal static GltfDocument Import(string path, string libraryRoot = null) => new FbxImporter(path, libraryRoot).Run();

        private GltfDocument Run()
        {
            FbxNode root = FbxReader.Read(File.ReadAllBytes(_path));
            Index(root);

            _doc.SourcePath = _path;
            BuildNodes();
            ApplyBindPose();
            // Bind-pose globals in file space, before any mirroring: skin matrices and vertex data are
            // authored in this space and are mirrored separately.
            _globals = Globals();
            DetectHandedness();
            if (_mirrored) MirrorNodes();
            BuildMeshes();
            SnapDecalsToBase();

            _doc.Buffers.Add(_buffer.ToArray());
            _doc.Validate();
            return _doc;
        }

        private void Index(FbxNode root)
        {
            FbxNode objects = root.Child("Objects") ?? throw new InvalidDataException("the FBX file has no objects");
            foreach (FbxNode node in objects.Children)
            {
                long id = node.Long(0);
                switch (node.Name)
                {
                    case "Model": _models[id] = node; _modelOrder.Add(id); break;
                    case "Geometry": _geometries[id] = node; break;
                    case "Material": _materials[id] = node; break;
                    case "Texture": _textures[id] = node; break;
                    case "Video": _videos[id] = node; break;
                    case "Deformer": _deformers[id] = node; break;
                    default: break;
                }
            }

            FbxNode connections = root.Child("Connections");
            if (connections == null) return;
            foreach (FbxNode c in connections.ChildrenNamed("C"))
            {
                string kind = c.Text(0);
                long child = c.Long(1);
                long parent = c.Long(2);
                if (kind == "OO")
                {
                    if (_models.ContainsKey(child))
                    {
                        if (_models.ContainsKey(parent)) _parentOf[child] = parent;
                        else if (_clustersOf.ContainsKey(parent) || _deformers.ContainsKey(parent)) _boneOf[parent] = child;
                    }
                    else if (_geometries.ContainsKey(child) && _models.ContainsKey(parent)) _geometryOf[parent] = child;
                    else if (_materials.ContainsKey(child) && _models.ContainsKey(parent)) Add(_materialsOf, parent, child);
                    else if (_deformers.TryGetValue(child, out FbxNode deformer) && _geometries.ContainsKey(parent))
                    {
                        if (deformer.Text(2) == "Skin") _skinOf[parent] = child;
                    }
                    else if (_deformers.ContainsKey(child) && _deformers.ContainsKey(parent)) Add(_clustersOf, parent, child);
                    else if (_videos.ContainsKey(child) && _textures.ContainsKey(parent)) _videoOf[parent] = child;
                }
                else if (kind == "OP" && _textures.ContainsKey(child) && _materials.ContainsKey(parent))
                {
                    Add(_texturesOf, parent, child);
                }
            }
        }

        private static void Add(Dictionary<long, List<long>> map, long key, long value)
        {
            if (!map.TryGetValue(key, out List<long> list)) map[key] = list = [];
            list.Add(value);
        }

        // Geometry that must not be drawn. "handle" is the diorama grip ripped out of the same prefab.
        private static bool IsHelper(string name) =>
            name.Contains("handle", StringComparison.OrdinalIgnoreCase);
    }
}
