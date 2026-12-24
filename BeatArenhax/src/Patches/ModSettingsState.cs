using TMPro;
using UnityEngine;

namespace BeatArenhax
{
    // Captures the native Game Settings rows the panel borrows and restores them when it closes.
    internal sealed partial class ModSettingsPanel
    {
        private sealed class LabelState
        {
            internal Transform Parent;
            internal int SiblingIndex;
            internal string Text;
            internal float FontSize;
            internal float FontSizeMin;
            internal float FontSizeMax;
            internal Color Color;
            internal TextAlignmentOptions Alignment;
            internal bool AutoSize;
            internal bool Active;
            internal bool LocalizerEnabled;
            internal string LocalizerLanguageId;
            internal Vector3 LocalPosition;
            internal Quaternion LocalRotation;
            internal Vector3 LocalScale;
            internal Vector2 AnchorMin;
            internal Vector2 AnchorMax;
            internal Vector2 Pivot;
            internal Vector2 Size;
        }

        private sealed class ToggleState
        {
            internal bool Active;
            internal bool TouchActive;
            internal bool EnableTouchArea;
            internal bool AnimatorEnabled;
            internal int Id;
            internal ButtonCollider.OnTouch OnTouch;
            internal ButtonCollider.OnRelease OnRelease;
            internal ButtonCollider.OnTouchID OnTouchId;
            internal ButtonCollider.OnReleaseID OnReleaseId;
            internal AnimatorStateInfo AnimatorState;
            internal bool TextEnabled;
            internal string TextLanguageId;
            internal string Text;
        }

        private static LabelState CaptureLabel(TextMeshProUGUI label, Bvr.TamamoText localizer)
        {
            RectTransform rect = label.rectTransform;
            return new LabelState
            {
                Parent = rect.parent,
                SiblingIndex = rect.GetSiblingIndex(),
                Text = label.text,
                FontSize = label.fontSize,
                FontSizeMin = label.fontSizeMin,
                FontSizeMax = label.fontSizeMax,
                Color = label.color,
                Alignment = label.alignment,
                AutoSize = label.enableAutoSizing,
                Active = label.gameObject.activeSelf,
                LocalizerEnabled = localizer.enabled,
                LocalizerLanguageId = localizer.m_langID,
                LocalPosition = rect.localPosition,
                LocalRotation = rect.localRotation,
                LocalScale = rect.localScale,
                AnchorMin = rect.anchorMin,
                AnchorMax = rect.anchorMax,
                Pivot = rect.pivot,
                Size = rect.sizeDelta,
            };
        }

        private static ToggleState CaptureToggle(GameObject gameObject, ButtonCollider collider, Animator animator)
        {
            Transform label = gameObject.transform.Find("Txt");
            TextMeshProUGUI text = label != null ? label.GetComponent<TextMeshProUGUI>() : null;
            Bvr.TamamoText localizer = label != null ? label.GetComponent<Bvr.TamamoText>() : null;
            return new ToggleState
            {
                Active = gameObject.activeSelf,
                TouchActive = collider.TouchActive,
                EnableTouchArea = collider.EnableTouchArea,
                AnimatorEnabled = animator.enabled,
                Id = collider.m_id,
                OnTouch = collider.onTouch,
                OnRelease = collider.onRelease,
                OnTouchId = collider.onTouchID,
                OnReleaseId = collider.onReleaseID,
                AnimatorState = animator.GetCurrentAnimatorStateInfo(0),
                Text = text != null ? text.text : null,
                TextEnabled = localizer != null && localizer.enabled,
                TextLanguageId = localizer != null ? localizer.m_langID : null,
            };
        }

        internal void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            foreach (Row row in _rows)
            {
                if (row == null) continue;
                RestoreLabel(row);
                RestoreToggle(row);
            }
            foreach (GameObject gameObject in _created)
                if (gameObject != null) UnityEngine.Object.Destroy(gameObject);
            _created.Clear();
        }

        private static void RestoreLabel(Row row)
        {
            if (row.Label == null || row.LabelState == null) return;
            LabelState state = row.LabelState;
            RectTransform rect = row.Label.rectTransform;
            rect.SetParent(state.Parent, false);
            rect.SetSiblingIndex(state.SiblingIndex);
            rect.anchorMin = state.AnchorMin;
            rect.anchorMax = state.AnchorMax;
            rect.pivot = state.Pivot;
            rect.sizeDelta = state.Size;
            rect.localPosition = state.LocalPosition;
            rect.localRotation = state.LocalRotation;
            rect.localScale = state.LocalScale;
            row.Label.SetText(state.Text);
            row.Label.fontSize = state.FontSize;
            row.Label.fontSizeMin = state.FontSizeMin;
            row.Label.fontSizeMax = state.FontSizeMax;
            row.Label.color = state.Color;
            row.Label.alignment = state.Alignment;
            row.Label.enableAutoSizing = state.AutoSize;
            row.Label.gameObject.SetActive(state.Active);
            if (row.Localizer != null)
            {
                row.Localizer.m_langID = state.LocalizerLanguageId;
                row.Localizer.enabled = state.LocalizerEnabled;
            }
        }

        private static void RestoreToggle(Row row)
        {
            if (row.Toggle == null || row.ToggleState == null) return;
            ToggleState state = row.ToggleState;
            row.Toggle.SetActive(state.Active);
            if (row.ToggleCollider != null)
            {
                row.ToggleCollider.TouchActive = state.TouchActive;
                row.ToggleCollider.EnableTouchArea = state.EnableTouchArea;
                row.ToggleCollider.m_id = state.Id;
                row.ToggleCollider.onTouch = state.OnTouch;
                row.ToggleCollider.onRelease = state.OnRelease;
                row.ToggleCollider.onTouchID = state.OnTouchId;
                row.ToggleCollider.onReleaseID = state.OnReleaseId;
            }
            if (row.ToggleText != null)
            {
                row.ToggleText.SetText(state.Text ?? "");
                if (row.ToggleLocalizer != null)
                {
                    row.ToggleLocalizer.m_langID = state.TextLanguageId ?? "";
                    row.ToggleLocalizer.enabled = state.TextEnabled;
                }
            }
            if (row.ToggleAnimator != null)
            {
                row.ToggleAnimator.enabled = state.AnimatorEnabled;
                if (state.AnimatorEnabled)
                    row.ToggleAnimator.Play(state.AnimatorState.fullPathHash, 0, state.AnimatorState.normalizedTime);
            }
        }
    }
}
