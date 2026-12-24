using UnityEngine;

namespace BeatArenhax.CustomAvatars
{
    // Shows one model turning slowly in place, so a touch can preview it before it is applied.
    internal sealed class CustomAvatarPreview : System.IDisposable
    {
        private CustomAvatarRig _rig;
        private Transform _pivot;

        internal static CustomAvatarPreview Create(CustomAvatarModel model, Transform parent, Vector3 position)
        {
            CustomAvatarPreview preview = new()
            {
                _rig = CustomAvatarRig.Build(model, parent, "BeatArenhax_AvatarPreview")
            };
            preview._pivot = preview._rig.Root.transform;
            // Stand it where asked, facing the list, at half scale so it reads as a preview.
            preview._pivot.SetPositionAndRotation(position, parent != null ? parent.rotation : Quaternion.identity);
            preview._pivot.localScale *= 0.5f;
            return preview;
        }

        internal void Update(float deltaTime)
        {
            if (_pivot == null) return;
            _pivot.Rotate(0f, deltaTime * 40f, 0f, Space.Self);
        }

        public void Dispose()
        {
            _rig?.Destroy();
            _rig = null;
            _pivot = null;
        }
    }
}
