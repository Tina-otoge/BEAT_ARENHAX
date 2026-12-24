using System;
using System.Threading.Tasks;
using UnityEngine;

namespace BeatArenhax.Images
{
    /// <summary>Turns PNG and JPEG files into textures and sprites.</summary>
    internal static class ImageLoader
    {
        /// <summary>
        /// Reads and decodes an image on a worker, then calls <paramref name="loaded"/> on the main thread, which owns the
        /// sprite. The sprite is null when there is no image or it cannot be decoded.
        /// </summary>
        internal static void LoadSprite(string description, Func<byte[]> read, Action<Sprite> loaded) => _ = Task.Run(() =>
        {
            byte[] file = null;
            JacketPreloader.Pixels pixels = null;
            try
            {
                file = read();
                if (file != null) pixels = JacketPreloader.DecodePixels(file);
            }
            catch (Exception e) { Plugin.L.LogWarning($"Reading {description} failed: {e.Message}"); }
            Plugin.RunOnMainThread(() =>
            {
                Texture2D texture = null;
                if (file is { Length: > 0 })
                {
                    texture = CreateTexture(file, pixels);
                    if (texture == null) Plugin.L.LogWarning($"Decoding {description} failed: unsupported or invalid image");
                }
                loaded(texture != null ? UnityUi.SpriteFor(texture) : null);
            });
        });

        /// <summary>
        /// Uploads decoded pixels, or lets Unity decode the file when <paramref name="pixels"/> is null (JPEG, unusual PNG).
        /// The texture is clamped and not readable. Returns null when Unity cannot decode it either. Main thread only.
        /// </summary>
        internal static Texture2D CreateTexture(byte[] file, JacketPreloader.Pixels pixels)
        {
            if (pixels != null) return UnityUi.TextureFromRgba(pixels.Rgba, pixels.Width, pixels.Height);
            Texture2D texture = new(2, 2, TextureFormat.RGBA32, false);
            // LoadImage uploads the pixels itself; calling Apply on the now unreadable texture would throw.
            if (!ImageConversion.LoadImage(texture, file, true))
            {
                UnityEngine.Object.Destroy(texture);
                return null;
            }
            texture.wrapMode = TextureWrapMode.Clamp;
            return texture;
        }
    }
}
