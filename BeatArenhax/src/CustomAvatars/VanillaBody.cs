using System;
using System.Collections.Generic;
using UnityEngine;

namespace BeatArenhax.CustomAvatars
{
    /// <summary>Hides the body of one of the game's characters while a custom avatar replaces it.</summary>
    internal sealed class VanillaBody
    {
        private const float ScanInterval = 0.5f;
        // Instruments stay visible, and so do objects added by the mod.
        private static readonly string[] KeptNames = ["GuitarRoot", "BassRoot", "DrumSet", "KeyboardRoot", "L_Stick", "R_Stick"];

        private readonly Transform _root;
        private readonly Dictionary<IntPtr, (Renderer Renderer, bool Enabled)> _hidden = [];
        private float _nextScan;

        internal VanillaBody(Transform root)
        {
            _root = root;
            Update();
        }

        // The game can enable its renderers again at any time, and it adds parts of the body after creating the character.
        internal void Update()
        {
            foreach ((Renderer renderer, _) in _hidden.Values)
                if (renderer != null && renderer.enabled) renderer.enabled = false;
            float now = Time.realtimeSinceStartup;
            if (now < _nextScan || _root == null) return;
            _nextScan = now + ScanInterval;
            foreach (Renderer renderer in _root.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer == null || IsKept(renderer.transform)) continue;
                _ = _hidden.TryAdd(renderer.Pointer, (renderer, renderer.enabled));
                renderer.enabled = false;
            }
        }

        internal void Restore()
        {
            foreach ((Renderer renderer, bool enabled) in _hidden.Values)
                if (renderer != null) renderer.enabled = enabled;
            _hidden.Clear();
        }

        private bool IsKept(Transform transform)
        {
            for (Transform current = transform; current != null && current != _root; current = current.parent)
            {
                string name = current.name;
                if (name.StartsWith("BeatArenhax_", StringComparison.Ordinal)
                    || Array.Exists(KeptNames, kept => name.Contains(kept, StringComparison.OrdinalIgnoreCase))) return true;
            }
            return false;
        }
    }
}
