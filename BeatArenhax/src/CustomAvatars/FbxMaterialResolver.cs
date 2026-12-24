using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace BeatArenhax.CustomAvatars
{
    // FBX import, material stage: turns FBX materials into document materials, reading the Unity
    // material dumps that rippers write next to the model and finding the texture files on disk.
    internal sealed partial class FbxImporter
    {
        // Returns the document material index, -1 for "use the default", or -2 for helper geometry that
        // must not be drawn (the diorama handle ripped out of the same prefab).
        private int Material(long id)
        {
            if (_materialIndex.TryGetValue(id, out int existing)) return existing;
            FbxNode node = _materials[id];
            string name = node.Text(1);
            if (IsHelper(name)) return _materialIndex[id] = -2;
            GltfDocument.Material material = new() { Name = name, DoubleSided = true, Unlit = true };
            string imageName = null;
            bool hasUnityData = false;
            string json = FindMaterialJson(name);
            if (json != null)
            {
                try { hasUnityData = ReadUnityMaterial(json, material, out imageName); }
                catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException) { }
            }

            string imagePath = null;
            if (imageName != null) imagePath = FindImage(imageName);
            if (imagePath == null && !hasUnityData) imagePath = FbxTexturePath(id);
            // Unity rips keep decal sheets in the FBX as Texture objects that are never connected to
            // their material, so the links above find nothing; the sheet is named after the material.
            if (imagePath == null && !hasUnityData) imagePath = FindImageByMaterialName(name);
            // Unity-ripped characters carry inverted-hull outline meshes ("body_line", "face_line",
            // "hair_f_line", "eye_L line") that use an untextured outline material; the game's toon
            // shader draws them as a rim. Untextured as they are, our unlit renderer would paint them as
            // flat dark shells over the real surface, so they are skipped.
            if (imagePath == null && name.Contains("outline", StringComparison.OrdinalIgnoreCase))
                return _materialIndex[id] = -2;
            if (imagePath != null)
            {
                material.BaseColorImage = ImageIndex(imagePath);
                // Without a Unity material dump there is nothing that says whether a texture is cut out,
                // and hair/lash/eye cards are solid rectangles as OPAQUE. Textures that really carry an
                // alpha channel are cut out instead.
                if (!hasUnityData && HasAlphaChannel(imagePath)) material.AlphaMode = "MASK";
                // A decal sheet is a mask, not a picture: the game paints the ring white where the sheet
                // is bright and hides it where the sheet is black. Drawing the sheet verbatim paints red
                // arcs, so the coverage moves into alpha and white becomes the base colour.
                if (!hasUnityData && IsDecalSheet(name))
                {
                    material.AlphaMode = "MASK";
                    material.BaseColorFactor = [1f, 1f, 1f, 1f];
                    material.DecalMask = true;
                }
            }
            else
            {
                // Untextured materials are drawn with the colour the file carries. Unity rips leave
                // decals (the hair "angelring" accessory, brims, badges) with no base texture at all and
                // rely on the material colour; ignoring it painted them solid white over the model.
                ReadFbxColor(node, material);
            }

            _doc.Materials.Add(material);
            return _materialIndex[id] = _doc.Materials.Count - 1;
        }

        // True for the toon decal sheets Unity rips ship unconnected: the hair "angelring" accessories.
        // Their texture is derived from black, so it is a coverage mask and not a colour picture.
        private static bool IsDecalSheet(string materialName) =>
            materialName.Contains("angelring", StringComparison.OrdinalIgnoreCase);

        // Matches a material to a sheet carrying its own name. Unity rips name unconnected decal sheets
        // this way: "cha_hair_angelring_1001_mt" -> "cha_hair_angelring_1001".
        private string FindImageByMaterialName(string materialName)
        {
            string stem = materialName.EndsWith("_mt", StringComparison.OrdinalIgnoreCase)
                ? materialName[..^3]
                : materialName;
            if (stem.Length < 4) return null;
            _imageFiles ??= IndexImages();
            foreach ((string name, string path) in _imageFiles)
                if (string.Equals(Path.GetFileNameWithoutExtension(name), stem, StringComparison.OrdinalIgnoreCase))
                    return path;
            return null;
        }

        // Reads DiffuseColor/Opacity/TransparencyFactor from a material's Properties70, i.e. what the
        // exporter wrote for a material that has no base texture.
        private static void ReadFbxColor(FbxNode node, GltfDocument.Material material)
        {
            FbxNode properties = node.Child("Properties70");
            if (properties == null) return;
            double[] diffuse = null;
            double opacity = 1.0;
            double transparency = 0.0;
            foreach (FbxNode p in properties.ChildrenNamed("P"))
            {
                switch (p.Text(0))
                {
                    case "DiffuseColor": diffuse = [p.Double(4), p.Double(5), p.Double(6)]; break;
                    case "Opacity": opacity = p.Double(4); break;
                    case "TransparencyFactor": transparency = p.Double(4); break;
                    default: break;
                }
            }
            if (diffuse == null) return;
            // Clamped, because exporters can leave HDR values here. Alpha combines the two opacity
            // properties, which different exporters fill in opposite ways.
            material.BaseColorFactor =
            [
                (float)Math.Clamp(diffuse[0], 0.0, 1.0),
                (float)Math.Clamp(diffuse[1], 0.0, 1.0),
                (float)Math.Clamp(diffuse[2], 0.0, 1.0),
                (float)Math.Clamp(opacity * (1.0 - transparency), 0.0, 1.0),
            ];
        }

        private string FindMaterialJson(string name)
        {
            foreach (string folder in new[] { Path.Combine(_directory, "Materials"), _directory })
            {
                string file = Path.Combine(folder, name + ".json");
                if (File.Exists(file)) return file;
            }
            return null;
        }

        private static bool ReadUnityMaterial(string file, GltfDocument.Material material, out string imageName)
        {
            imageName = null;
            using JsonDocument json = JsonDocument.Parse(File.ReadAllBytes(file));
            if (!json.RootElement.TryGetProperty("m_SavedProperties", out JsonElement saved)) return false;

            Dictionary<string, double> floats = new(StringComparer.Ordinal);
            if (saved.TryGetProperty("m_Floats", out JsonElement floatList) && floatList.ValueKind == JsonValueKind.Array)
                foreach (JsonElement entry in floatList.EnumerateArray())
                    if (entry.TryGetProperty("Key", out JsonElement key) && entry.TryGetProperty("Value", out JsonElement value)
                        && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double number))
                        floats[key.GetString() ?? ""] = number;

            // lilToon/MToon style shaders use _AlphaMode, the Standard shader uses _Mode.
            int mode = 0;
            if (floats.TryGetValue("_AlphaMode", out double alphaMode)) mode = (int)alphaMode;
            else if (floats.TryGetValue("_Mode", out double standardMode)) mode = (int)standardMode;
            material.AlphaMode = mode switch { 0 => "OPAQUE", 1 => "MASK", _ => "BLEND" };
            if (floats.TryGetValue("_Cutoff", out double cutoff)) material.AlphaCutoff = (float)cutoff;
            double cull = 2;
            if (floats.TryGetValue("_M_CullMode", out double mCull)) cull = mCull;
            else if (floats.TryGetValue("_Cull", out double plainCull)) cull = plainCull;
            material.DoubleSided = (int)cull == 0;

            if (saved.TryGetProperty("m_Colors", out JsonElement colors) && colors.ValueKind == JsonValueKind.Array)
                foreach (JsonElement entry in colors.EnumerateArray())
                    if (entry.TryGetProperty("Key", out JsonElement key) && key.GetString() == "_Color"
                        && entry.TryGetProperty("Value", out JsonElement c))
                        material.BaseColorFactor =
                        [
                            Channel(c, "r"), Channel(c, "g"), Channel(c, "b"), Channel(c, "a"),
                        ];

            if (saved.TryGetProperty("m_TexEnvs", out JsonElement textures) && textures.ValueKind == JsonValueKind.Array)
                foreach (string wanted in new[] { "_MainTex", "_BaseMap" })
                {
                    foreach (JsonElement entry in textures.EnumerateArray())
                    {
                        if (!entry.TryGetProperty("Key", out JsonElement key) || key.GetString() != wanted) continue;
                        if (!entry.TryGetProperty("Value", out JsonElement value)
                            || !value.TryGetProperty("m_Texture", out JsonElement texture)) continue;
                        if (texture.TryGetProperty("IsNull", out JsonElement isNull) && isNull.ValueKind == JsonValueKind.True) continue;
                        string name = texture.TryGetProperty("Name", out JsonElement n) ? n.GetString() : null;
                        if (!string.IsNullOrEmpty(name)) { imageName = name; break; }
                    }
                    if (imageName != null) break;
                }
            return true;
        }

        private static float Channel(JsonElement color, string name)
        {
            foreach (JsonProperty property in color.EnumerateObject())
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase) && property.Value.ValueKind == JsonValueKind.Number
                    && property.Value.TryGetSingle(out float value))
                    return value;
            return 1f;
        }

        private string FbxTexturePath(long materialId)
        {
            if (!_texturesOf.TryGetValue(materialId, out List<long> textures)) return null;
            foreach (long textureId in textures)
            {
                FbxNode texture = _textures[textureId];
                List<string> names = [];
                names.Add(texture.Child("RelativeFilename")?.Text(0));
                names.Add(texture.Child("FileName")?.Text(0));
                if (_videoOf.TryGetValue(textureId, out long videoId))
                {
                    names.Add(_videos[videoId].Child("RelativeFilename")?.Text(0));
                    names.Add(_videos[videoId].Child("FileName")?.Text(0));
                }
                names.Add(texture.Text(1));
                foreach (string name in names)
                {
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    string found = FindImage(name);
                    if (found != null) return found;
                }
            }
            return null;
        }

        private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".tga"];

        // Looks up an image by file name. Paths in an FBX come from the exporter's machine, so only the
        // last component matters, and the extension can be absent, doubled (".png.png") or point at the
        // wrong format: 3ds Max exports reference the .psd they were painted from next to a .tga of the
        // same name. Matching therefore happens on the name without any extension, preferring formats
        // that decode well.
        private string FindImage(string name)
        {
            _imageFiles ??= IndexImages();
            string file = name.Replace('\\', '/');
            file = file[(file.LastIndexOf('/') + 1)..];
            for (int attempt = 0; attempt < 3 && file.Length > 0; attempt++)
            {
                if (_imageFiles.TryGetValue(file, out string path)) return path;
                int dot = file.LastIndexOf('.');
                if (dot <= 0) break;
                file = file[..dot];
            }
            return null;
        }

        private Dictionary<string, string> IndexImages()
        {
            Dictionary<string, string> files = new(StringComparer.OrdinalIgnoreCase);
            // A model lying directly in the avatar folder only uses the images next to it: searching that
            // folder's subfolders would index every other avatar's textures.
            bool atLibraryRoot = _libraryRoot != null && string.Equals(
                Path.TrimEndingDirectorySeparator(_directory), Path.TrimEndingDirectorySeparator(_libraryRoot),
                StringComparison.OrdinalIgnoreCase);
            SearchOption[] options = atLibraryRoot
                ? [SearchOption.TopDirectoryOnly]
                : [SearchOption.TopDirectoryOnly, SearchOption.AllDirectories];
            try
            {
                // The model's own folder wins over anything found deeper in the tree.
                foreach (SearchOption option in options)
                    foreach (string file in Directory.EnumerateFiles(_directory, "*", option))
                    {
                        string extension = Path.GetExtension(file).ToLowerInvariant();
                        if (!ImageExtensions.Contains(extension)) continue;
                        string name = Path.GetFileName(file);
                        int rank = Array.IndexOf(ImageExtensions, extension);
                        Keep(files, name, file, rank);
                        // Index every extension-less form so a reference to "x.psd" finds "x.tga".
                        string stem = name;
                        for (int depth = 0; depth < 2; depth++)
                        {
                            int dot = stem.LastIndexOf('.');
                            if (dot <= 0) break;
                            stem = stem[..dot];
                            Keep(files, stem, file, rank);
                        }
                    }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return files;
        }

        private static void Keep(Dictionary<string, string> files, string key, string path, int rank)
        {
            if (!files.TryGetValue(key, out string existing)) { files[key] = path; return; }
            // A later file only wins when it is a better format.
            if (Array.IndexOf(ImageExtensions, Path.GetExtension(existing).ToLowerInvariant()) > rank) files[key] = path;
        }

        private static readonly Dictionary<string, bool> AlphaChannels = new(StringComparer.OrdinalIgnoreCase);

        // Reads only the header: PNG colour types 4 (grey+alpha) and 6 (RGBA) and TGA 32-bit images have
        // an alpha channel. Decoding a whole texture here would be wasteful during import.
        private static bool HasAlphaChannel(string path)
        {
            lock (AlphaChannels)
            {
                if (AlphaChannels.TryGetValue(path, out bool known)) return known;
            }
            bool alpha = false;
            try
            {
                using FileStream stream = File.OpenRead(path);
                byte[] header = new byte[33];
                int read = stream.Read(header, 0, header.Length);
                if (read >= 26 && header[0] == 0x89 && header[1] == (byte)'P' && header[2] == (byte)'N' && header[3] == (byte)'G')
                {
                    int colorType = header[25];
                    alpha = colorType is 4 or 6;
                    if (!alpha)
                    {
                        // A palette image can still carry a tRNS chunk; look for it before the pixel data.
                        alpha = ContainsPrefix(stream, "tRNS"u8);
                    }
                }
                else if (read >= 18)
                {
                    int imageType = header[2];
                    alpha = header[16] == 32 && imageType is 2 or 10;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            lock (AlphaChannels) AlphaChannels[path] = alpha;
            return alpha;
        }

        private static bool ContainsPrefix(FileStream stream, ReadOnlySpan<byte> needle)
        {
            byte[] buffer = new byte[4096];
            int carry = 0;
            for (int block = 0; block < 64; block++)
            {
                int read = stream.Read(buffer, carry, buffer.Length - carry);
                if (read <= 0) return false;
                int length = carry + read;
                if (buffer.AsSpan(0, length).IndexOf(needle) >= 0) return true;
                carry = Math.Min(needle.Length - 1, length);
                buffer.AsSpan(length - carry, carry).CopyTo(buffer);
            }
            return false;
        }

        private int ImageIndex(string path)
        {
            if (_imageIndex.TryGetValue(path, out int index)) return index;
            _doc.Images.Add(new GltfDocument.Image { Name = Path.GetFileNameWithoutExtension(path), FilePath = path });
            return _imageIndex[path] = _doc.Images.Count - 1;
        }
    }
}
