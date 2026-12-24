using System;
using System.IO;
using BeatArenhax.Images;
using UnityEngine;

namespace BeatArenhax.CustomAvatars
{
    // Shader and texture plumbing for custom models. The game renders with the Universal Render
    // Pipeline, so plain "Standard" materials come out magenta; prefer URP shaders and fall back to
    // whatever the game's own skinned characters use.
    internal static class CustomAvatarMaterials
    {
        private static Shader _characterShader;
        private static Shader _unlitShader;
        private static bool _warnedMissing;

        // Shader for a material, honouring KHR_materials_unlit. Falls back to the lit shader when the
        // pipeline provides no unlit one.
        internal static Shader ShaderFor(bool unlit)
        {
            FindShaders();
            return unlit && _unlitShader != null ? _unlitShader : _characterShader;
        }

        // Unity's unused-asset sweep on a scene change cannot see references held by a plugin and would destroy the
        // shaders, so they are pinned. One that is destroyed anyway, or was not loaded yet, is looked up again.
        private static void FindShaders()
        {
            // The game's own avatars use a toon Shader Graph whose per-material keywords and masks we
            // cannot reproduce, so a model it does not expect renders black. URP/Lit is the pipeline's
            // standard shader: it takes the base colour texture and lighting correctly for any model.
            if (_characterShader == null)
            {
                _characterShader = FindPinned("Universal Render Pipeline/Lit", "Universal Render Pipeline/Simple Lit", "Standard");
                if (_characterShader != null)
                    Plugin.L.LogInfo("Custom avatars render with shader '" + _characterShader.name + "'.");
            }
            // KHR_materials_unlit models carry no lighting information at all, so drawing them lit
            // washes their textures out to flat white; URP's unlit shader shows the base colour as
            // authored.
            if (_unlitShader == null)
            {
                _unlitShader = FindPinned("Universal Render Pipeline/Unlit", "Unlit/Texture");
                if (_unlitShader != null)
                    Plugin.L.LogInfo("Custom avatars render unlit materials with shader '" + _unlitShader.name + "'.");
            }
            if (_characterShader != null || _warnedMissing) return;
            _warnedMissing = true;
            Plugin.L.LogWarning("No suitable character shader was found; custom avatars may render incorrectly.");
        }

        private static Shader FindPinned(params string[] names)
        {
            foreach (string name in names)
            {
                Shader shader = Shader.Find(name);
                if (shader == null) continue;
                shader.hideFlags |= HideFlags.DontUnloadUnusedAsset;
                return shader;
            }
            return null;
        }

        // alphaMode is what makes clothing render correctly: garments are usually alpha-cutout (MASK) or
        // blended (BLEND) sheets, and drawing them opaque hides the body underneath or shows the sheet
        // as a solid rectangle.
        internal static void Apply(Material material, Color color, string alphaMode, float alphaCutoff, bool doubleSided)
        {
            if (material == null) return;
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Color")) material.SetColor("_Color", color);
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0.2f);
            if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0f);
            // URP/Lit: double-sided unless the asset asks for back-face culling, so single-sided VRM
            // geometry (hair cards, skirts, coat tails) is not invisible from behind.
            if (material.HasProperty("_Cull"))
                material.SetFloat("_Cull", doubleSided ? 0f : 2f);

            bool blend = string.Equals(alphaMode, "BLEND", StringComparison.OrdinalIgnoreCase);
            bool mask = string.Equals(alphaMode, "MASK", StringComparison.OrdinalIgnoreCase);
            // URP switches alpha handling with keywords, and the property names differ between the Lit
            // and Unlit shaders, so every variant is set: without the keyword the shader ignores the
            // cutoff entirely and the alpha=0 (black) areas of a clothing sheet are drawn as solid black
            // instead of being cut away.
            foreach (string name in AlphaClipProperties)
                if (material.HasProperty(name)) material.SetFloat(name, mask ? 1f : 0f);
            foreach (string name in SurfaceProperties)
                if (material.HasProperty(name)) material.SetFloat(name, blend ? 1f : 0f);
            if (material.HasProperty("_Cutoff")) material.SetFloat("_Cutoff", alphaCutoff);
            if (mask) material.EnableKeyword("_ALPHATEST_ON");
            else material.DisableKeyword("_ALPHATEST_ON");
            if (blend) material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            else material.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
            if (blend)
            {
                // Blend factors and depth writing are plain material properties (not keyword variants),
                // so they work even when the shader's variants were stripped from the build. Without
                // them a BLEND material keeps the opaque defaults and its alpha is ignored.
                material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
                material.SetOverrideTag("RenderType", "Transparent");
                if (material.HasProperty("_SrcBlend")) material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                if (material.HasProperty("_DstBlend")) material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                if (material.HasProperty("_Blend")) material.SetFloat("_Blend", 0f);
                if (material.HasProperty("_ZWrite")) material.SetFloat("_ZWrite", 0f);
            }
            else
            {
                material.renderQueue = -1;
                material.SetOverrideTag("RenderType", mask ? "TransparentCutout" : "Opaque");
                if (material.HasProperty("_SrcBlend")) material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
                if (material.HasProperty("_DstBlend")) material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.Zero);
                if (material.HasProperty("_ZWrite")) material.SetFloat("_ZWrite", 1f);
            }
        }

        // URP names the alpha-clip switch differently per shader version and per Lit/Unlit variant.
        private static readonly string[] AlphaClipProperties = ["_AlphaClip", "_AlphaClipEnable", "_UseAlphaClip"];
        private static readonly string[] SurfaceProperties = ["_Surface", "_SurfaceType"];

        // Prefers the managed PNG path (already used for jackets, and safe off the main thread) and
        // falls back to Unity's decoder for JPEG and anything unusual.
        // `decalMask` turns a coverage sheet into what the game draws from it: white where the sheet is
        // bright, cut away where it is black.
        internal static Texture2D LoadTexture(GltfDocument document, int imageIndex, string modelPath, bool decalMask = false)
        {
            if (imageIndex < 0 || imageIndex >= document.Images.Count) return null;
            GltfDocument.Image image = document.Images[imageIndex];
            byte[] bytes = image.Embedded;
            if (bytes == null && image.FilePath != null)
            {
                try { bytes = File.ReadAllBytes(image.FilePath); }
                catch { return null; }
            }
            if (bytes == null || bytes.Length == 0) return null;
            string name = Path.GetFileNameWithoutExtension(modelPath) + "_" + imageIndex;
            return decalMask ? LoadDecalMask(bytes, name) : LoadTexture(bytes, name);
        }

        // The decal sheet is drawn by the game's toon shader as "paint the ring white here", with the
        // black background invisible. Reproducing that needs white texels and the sheet's own brightness
        // moved into alpha, which an unlit material can then alpha-test.
        private static Texture2D LoadDecalMask(byte[] bytes, string name)
        {
            JacketPreloader.Pixels pixels = JacketPreloader.DecodePixels(bytes);
            if (pixels == null) return LoadTexture(bytes, name);
            byte[] rgba = (byte[])pixels.Rgba.Clone();
            for (int i = 0; i + 3 < rgba.Length; i += 4)
            {
                byte coverage = Math.Max(rgba[i], Math.Max(rgba[i + 1], rgba[i + 2]));
                rgba[i] = 255;
                rgba[i + 1] = 255;
                rgba[i + 2] = 255;
                rgba[i + 3] = Math.Min(rgba[i + 3], coverage);
            }
            return Configure(UnityUi.TextureFromRgba(rgba, pixels.Width, pixels.Height), name);
        }

        internal static Texture2D LoadTexture(byte[] bytes, string name)
        {
            // TGA has no magic number and Unity's decoder does not read it reliably, so it is tried first.
            byte[] tga = TgaDecoder.Decode(bytes, out int width, out int height);
            if (tga != null) return Configure(UnityUi.TextureFromRgba(tga, width, height), name);
            Texture2D texture = ImageLoader.CreateTexture(bytes, JacketPreloader.DecodePixels(bytes));
            if (texture != null) return Configure(texture, name);
            Plugin.L.LogWarning($"Custom avatar texture '{name}' could not be decoded ({bytes.Length} bytes).");
            return null;
        }

        private static Texture2D Configure(Texture2D texture, string name)
        {
            texture.name = name;
            // Repeat, not Clamp: glTF's default is REPEAT and tiled UVs are normal (the MMD-derived
            // Alicia model tiles its clothing texture up to v = 2, and clamping smeared its bottom row
            // over most of the outfit).
            texture.wrapMode = TextureWrapMode.Repeat;
            texture.filterMode = FilterMode.Bilinear;
            return texture;
        }
    }
}
