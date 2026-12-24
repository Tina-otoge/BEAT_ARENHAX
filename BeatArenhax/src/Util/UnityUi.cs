using System;
using UnityEngine;

namespace BeatArenhax
{
    /// <summary>Small Unity helpers shared by the patch and custom avatar code. Main thread only.</summary>
    internal static class UnityUi
    {
        internal const string CenterEyePath = "OVRCameraRig/TrackingSpace/CameraEyeRoot/CenterEyeAnchor";

        /// <summary>Stops a cloned label's localizer from overwriting text the plugin sets itself.</summary>
        internal static void MuteLocalizer(Bvr.TamamoText localizer)
        {
            if (localizer == null) return;
            localizer.StopAllCoroutines();
            localizer.m_langID = "";
            localizer.enabled = false;
        }

        /// <summary>First descendant (including inactive ones and <paramref name="root"/> itself) named exactly <paramref name="name"/>.</summary>
        internal static Transform FindDeep(Transform root, string name)
        {
            if (root == null) return null;
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                if (child != null && child.name == name) return child;
            return null;
        }

        /// <summary>The tracked VR center-eye anchor under the "Player"-tagged avatar, or null.</summary>
        internal static Transform FindCenterEye()
        {
            GameObject avatar = GameObject.FindWithTag("Player");
            return avatar != null ? avatar.transform.Find(CenterEyePath) : null;
        }

        /// <summary>Uploads tightly packed RGBA32 pixels (already in Unity's bottom-up row order) to a non-readable, clamped texture.</summary>
        internal static Texture2D TextureFromRgba(byte[] rgba, int width, int height)
        {
            if (rgba == null) throw new ArgumentNullException(nameof(rgba));
            if (width <= 0 || height <= 0 || rgba.Length < width * height * 4)
                throw new ArgumentException($"RGBA buffer does not hold {width}x{height} pixels.");
            Texture2D texture = new(width, height, TextureFormat.RGBA32, false);
            unsafe { fixed (byte* data = rgba) texture.LoadRawTextureData((IntPtr)data, width * height * 4); }
            texture.Apply(false, true);
            texture.wrapMode = TextureWrapMode.Clamp;
            return texture;
        }

        /// <summary>A full-texture sprite with a centred pivot.</summary>
        internal static Sprite SpriteFor(Texture2D texture, float pixelsPerUnit = 100f) =>
            Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f), pixelsPerUnit);

        /// <summary>Destroys a sprite together with the texture it owns.</summary>
        internal static void DestroySprite(Sprite sprite)
        {
            if (sprite == null) return;
            if (sprite.texture != null) UnityEngine.Object.Destroy(sprite.texture);
            UnityEngine.Object.Destroy(sprite);
        }
    }
}
