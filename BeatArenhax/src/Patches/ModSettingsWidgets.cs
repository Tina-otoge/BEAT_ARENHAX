using System;
using TMPro;
using UnityEngine;

namespace BeatArenhax
{
    // Builds the panel's rows, labels and buttons out of the native Game Settings window controls.
    internal sealed partial class ModSettingsPanel
    {
        private static readonly float[] StepDeltas = [-1f, -0.1f, 0.1f, 1f];
        private static readonly string[] StepLabels = ["-1", "-0.1", "+0.1", "+1"];
        private static readonly float[] StepX = [40f, 86f, 132f, 178f];
        private const float StepWidth = 42f;
        private const float StepHeight = 34f;
        private const float PageButtonWidth = 130f;
        private const float PageButtonHeight = 34f;
        private const float ActionButtonWidth = 70f;
        private const float ActionButtonHeight = 34f;
        private const float ActionButtonX = 210f;
        private const float ButtonColliderDepth = 20f;
        private const float DualToggleWidth = 96f;
        private const float DualToggleHeight = 40f;
        private const float DualCaptionWidth = 46f;
        // A dual row reads "Pedals   Left [ON]   Right [ON]", clear of the label and the window edge.
        private static readonly float[] DualCaptionX = [30f, 182f];
        private static readonly float[] DualToggleX = [104f, 256f];
        private static readonly string[] DualCaptions = ["Left", "Right"];

        private sealed class Row
        {
            internal TextMeshProUGUI Label;
            internal Bvr.TamamoText Localizer;
            internal RectTransform LabelRect;
            internal TextMeshProUGUI ValueLabel;
            internal TextMeshProUGUI Description;
            internal TextMeshProUGUI ToggleText;
            internal Bvr.TamamoText ToggleLocalizer;
            internal GameObject Toggle;
            internal ButtonCollider ToggleCollider;
            internal Animator ToggleAnimator;
            // Dual rows hide the native toggle and show two clones side by side.
            internal ToggleControl DualLeft;
            internal ToggleControl DualRight;
            internal TextMeshProUGUI[] DualCaptions;
            internal StepButton[] Steps;
            internal StepButton Action;
            internal LabelState LabelState;
            internal ToggleState ToggleState;
        }

        private sealed class ToggleControl
        {
            internal GameObject Root;
            internal ButtonCollider Collider;
            internal Animator Animator;
            internal TextMeshProUGUI Text;
            internal Bvr.TamamoText Localizer;
        }

        private sealed class StepButton
        {
            internal GameObject Root;
            internal ButtonCollider Collider;
            internal TextMeshProUGUI Label;
        }

        private Row CreateRow(int index)
        {
            Transform labelTransform = _windowRoot.Find($"Text_Message/Text_{index}");
            Transform toggleTransform = _windowRoot.Find($"ToggleButtons/Btn_{index}");
            TextMeshProUGUI label = labelTransform != null ? labelTransform.GetComponent<TextMeshProUGUI>() : null;
            Bvr.TamamoText localizer = labelTransform != null ? labelTransform.GetComponent<Bvr.TamamoText>() : null;
            ButtonCollider toggleCollider = toggleTransform != null ? toggleTransform.GetComponent<ButtonCollider>() : null;
            Animator animator = toggleTransform != null ? toggleTransform.GetComponent<Animator>() : null;
            RectTransform labelRect = labelTransform != null ? labelTransform.GetComponent<RectTransform>() : null;
            if (label == null || localizer == null || toggleTransform == null || toggleCollider == null
                || animator == null || labelRect == null)
                throw new InvalidOperationException($"Native Game Settings row {index} is missing required controls.");

            Row row = new()
            {
                Label = label,
                Localizer = localizer,
                LabelRect = labelRect,
                Toggle = toggleTransform.gameObject,
                ToggleCollider = toggleCollider,
                ToggleAnimator = animator,
                LabelState = CaptureLabel(label, localizer),
                ToggleState = CaptureToggle(toggleTransform.gameObject, toggleCollider, animator),
            };
            _rows[index] = row;
            labelRect.SetParent(_windowRoot, false);
            labelRect.anchorMin = labelRect.anchorMax = new Vector2(0.5f, 0.5f);
            labelRect.pivot = new Vector2(0.5f, 0.5f);
            labelRect.anchoredPosition = new Vector2(-145f, RowY[index] + 12f);
            labelRect.sizeDelta = new Vector2(320f, 40f);
            label.fontSize = 24f;
            label.enableAutoSizing = true;
            label.fontSizeMin = 14f;
            label.fontSizeMax = 24f;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            UnityUi.MuteLocalizer(localizer);

            row.ValueLabel = CloneLabel($"BeatArenhax_ModSettingsValue_{index}", _windowRoot,
                new Vector2(238f, RowY[index] + 12f), new Vector2(66f, 34f), 17f, TextAlignmentOptions.Center);
            row.Description = CloneLabel($"BeatArenhax_ModSettingsDescription_{index}", _windowRoot,
                new Vector2(0f, RowY[index] - 22f), new Vector2(600f, 24f), 14f,
                TextAlignmentOptions.MidlineLeft);
            row.Description.enableAutoSizing = true;
            row.Description.fontSizeMin = 9f;
            row.Description.fontSizeMax = 14f;
            Transform toggleLabel = toggleTransform.Find("Txt");
            TextMeshProUGUI toggleText = toggleLabel != null ? toggleLabel.GetComponent<TextMeshProUGUI>()
                : toggleTransform.GetComponentInChildren<TextMeshProUGUI>(true);
            row.ToggleText = toggleText;
            Bvr.TamamoText toggleLocalizer = toggleText != null ? toggleText.GetComponent<Bvr.TamamoText>() : null;
            row.ToggleLocalizer = toggleLocalizer;
            if (toggleText != null && toggleLocalizer == null)
                throw new InvalidOperationException($"Native Game Settings toggle {index} label is unusable.");
            // The hand pointer only collides with the layers the native UI buttons use, and
            // only native button clones reliably get touch events, so the float controls are
            // cloned native buttons that step the value.
            row.Steps = new StepButton[StepDeltas.Length];
            for (int i = 0; i < StepDeltas.Length; i++)
                row.Steps[i] = CreateStepButton(index, i, toggleTransform, RowY[index] + 12f);
            row.Action = CreateActionButton(index, toggleTransform);
            row.DualLeft = CreateDualToggle(index, 0, toggleTransform);
            row.DualRight = CreateDualToggle(index, 1, toggleTransform);
            row.DualCaptions = new TextMeshProUGUI[DualCaptions.Length];
            for (int i = 0; i < DualCaptions.Length; i++)
            {
                TextMeshProUGUI caption = CloneLabel($"BeatArenhax_ModSettingsDualCaption_{index}_{i}",
                    _windowRoot, new Vector2(DualCaptionX[i], RowY[index] + 12f),
                    new Vector2(DualCaptionWidth, DualToggleHeight), 16f, TextAlignmentOptions.Center);
                caption.SetText(DualCaptions[i]);
                caption.gameObject.SetActive(false);
                row.DualCaptions[i] = caption;
            }
            return row;
        }

        // One of the two toggles of a dual row, which replace the borrowed native toggle: its position is not ours to move.
        private ToggleControl CreateDualToggle(int rowIndex, int side, Transform template)
        {
            (GameObject clone, ButtonCollider collider) = CloneNativeToggle(template,
                $"BeatArenhax_ModSettingsDual{DualCaptions[side]}_{rowIndex}",
                new Vector2(DualToggleWidth, DualToggleHeight), new Vector2(DualToggleX[side], RowY[rowIndex] + 12f),
                rowIndex, () => ToggleTouch(rowIndex, side));
            Animator animator = clone.GetComponent<Animator>();
            TextMeshProUGUI text = clone.GetComponentInChildren<TextMeshProUGUI>(true);
            if (animator == null || text == null) throw new InvalidOperationException("Native Game Settings toggle has no animator or label.");

            // Keep the native graphics and ON/OFF label; only the localizer must not replace the panel's text.
            FitToggleChildren(clone.GetComponent<RectTransform>());
            text.fontSize = 20f;
            text.enableAutoSizing = true;
            text.fontSizeMin = 12f;
            text.fontSizeMax = 20f;
            Bvr.TamamoText localizer = text.GetComponent<Bvr.TamamoText>();
            UnityUi.MuteLocalizer(localizer);
            clone.SetActive(false);
            return new ToggleControl
            {
                Root = clone,
                Collider = collider,
                Animator = animator,
                Text = text,
                Localizer = localizer,
            };
        }

        // Clones a native toggle as a plain push button, without its animation and ON/OFF label.
        private (GameObject Root, ButtonCollider Collider) CloneNativeButton(Transform template, string name,
            Vector2 size, Vector2 position, int id, Action onTouch)
        {
            (GameObject clone, ButtonCollider collider) = CloneNativeToggle(template, name, size, position, id, onTouch);
            Animator animator = clone.GetComponent<Animator>();
            if (animator != null) animator.enabled = false;
            FitChildGraphics(clone.GetComponent<RectTransform>());
            return (clone, collider);
        }

        // Clones a native toggle at a new size and position, with one trigger box of that size and our touch callback.
        private (GameObject Root, ButtonCollider Collider) CloneNativeToggle(Transform template, string name,
            Vector2 size, Vector2 position, int id, Action onTouch)
        {
            GameObject clone = UnityEngine.Object.Instantiate(template.gameObject, _windowRoot, false);
            clone.name = name;
            _created.Add(clone);
            RectTransform rect = clone.GetComponent<RectTransform>();
            ButtonCollider collider = clone.GetComponent<ButtonCollider>();
            if (rect == null || collider == null) throw new InvalidOperationException("Native Game Settings toggle has no transform or touch collider.");
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = size;
            rect.anchoredPosition = position;
            rect.localScale = Vector3.one;

            BoxCollider box = clone.GetComponent<BoxCollider>();
            if (box != null)
            {
                box.center = Vector3.zero;
                box.size = new Vector3(size.x, size.y, ButtonColliderDepth);
                box.isTrigger = true;
            }
            foreach (Collider extra in clone.GetComponents<Collider>())
                if (extra != null && extra != box) extra.enabled = false;

            collider.m_id = id;
            collider.TouchActive = true;
            collider.EnableTouchArea = false;
            collider.VibrationType = BInput.Vibration.UI_TOUCH;
            collider.onTouch = null;
            collider.onRelease = null;
            collider.onReleaseID = null;
            collider.onTouchID = (Action<int, Collider>)((_, _) => onTouch());
            return (clone, collider);
        }

        private ButtonCollider CreatePageButton(int direction, Vector2 position, string label)
        {
            Transform template = _windowRoot.Find("ToggleButtons/Btn_0");
            if (template == null) throw new InvalidOperationException("Native Game Settings toggle was not found.");
            (GameObject clone, ButtonCollider button) = CloneNativeButton(template, $"BeatArenhax_ModSettings{label}",
                new Vector2(PageButtonWidth, PageButtonHeight), position, direction, () => ChangePage(direction));
            TextMeshProUGUI text = CloneLabel($"BeatArenhax_ModSettings{label}Label", clone.transform,
                Vector2.zero, new Vector2(PageButtonWidth - 4f, PageButtonHeight - 4f), 15f,
                TextAlignmentOptions.Center);
            text.SetText(label);
            return button;
        }

        // Action rows reuse the page button style: a native toggle clone sized like a normal button,
        // captioned with its own label, sitting where the setting's value would be.
        private StepButton CreateActionButton(int rowIndex, Transform template)
        {
            (GameObject clone, ButtonCollider collider) = CloneNativeButton(template, $"BeatArenhax_ModSettingsAction_{rowIndex}",
                new Vector2(ActionButtonWidth, ActionButtonHeight), new Vector2(ActionButtonX, RowY[rowIndex] + 12f),
                rowIndex, () => RunAction(rowIndex));
            TextMeshProUGUI label = CloneLabel($"BeatArenhax_ModSettingsActionLabel_{rowIndex}",
                clone.transform, Vector2.zero, new Vector2(ActionButtonWidth - 6f, ActionButtonHeight - 4f), 16f,
                TextAlignmentOptions.Center);
            label.SetText("Start");
            clone.SetActive(false);
            return new StepButton { Root = clone, Collider = collider, Label = label };
        }

        private StepButton CreateStepButton(int rowIndex, int stepIndex, Transform template, float y)
        {
            (GameObject clone, ButtonCollider collider) = CloneNativeButton(template, $"BeatArenhax_ModSettingsStep_{rowIndex}_{stepIndex}",
                new Vector2(StepWidth, StepHeight), new Vector2(StepX[stepIndex], y),
                rowIndex, () => StepValue(rowIndex, stepIndex));

            // Always create our own caption; the cloned toggle's inherited labels (the baked
            // "ON" text) were disabled by FitChildGraphics and must not be reused.
            TextMeshProUGUI label = CloneLabel($"BeatArenhax_ModSettingsStepLabel_{rowIndex}_{stepIndex}",
                clone.transform, Vector2.zero, new Vector2(StepWidth - 4f, StepHeight - 4f), 15f,
                TextAlignmentOptions.Center);
            label.fontSize = 16f;
            label.SetText(StepLabels[stepIndex]);
            clone.SetActive(false);
            return new StepButton { Root = clone, Collider = collider, Label = label };
        }

        // Stretches a cloned toggle's own graphics and caption to the clone; unlike
        // FitChildGraphics it keeps the caption text, which is the native ON/OFF label.
        private static void FitToggleChildren(RectTransform root)
        {
            for (int i = 0; i < root.childCount; i++)
            {
                RectTransform child = root.GetChild(i).TryCast<RectTransform>();
                if (child == null) continue;
                child.anchorMin = Vector2.zero;
                child.anchorMax = Vector2.one;
                child.offsetMin = Vector2.zero;
                child.offsetMax = Vector2.zero;
                child.sizeDelta = Vector2.zero;
                child.localScale = Vector3.one;
            }
        }

        private static void FitChildGraphics(RectTransform root)
        {
            // The children keep the native full-size rects and the baked ON label.
            for (int i = 0; i < root.childCount; i++)
            {
                RectTransform child = root.GetChild(i).TryCast<RectTransform>();
                if (child == null) continue;
                child.anchorMin = Vector2.zero;
                child.anchorMax = Vector2.one;
                child.offsetMin = Vector2.zero;
                child.offsetMax = Vector2.zero;
                child.localScale = Vector3.one;
                child.sizeDelta = Vector2.zero;
                foreach (TextMeshProUGUI text in child.GetComponentsInChildren<TextMeshProUGUI>(true))
                    if (text != null) text.gameObject.SetActive(false);
                FitChildGraphics(child);
            }
        }

        // Clones a native row label; the localizer is muted so it never overwrites the plugin's text.
        private TextMeshProUGUI CloneLabel(string name, Transform parent, Vector2 position, Vector2 size,
            float fontSize, TextAlignmentOptions alignment)
        {
            GameObject clone = UnityEngine.Object.Instantiate(_labelTemplate, parent, false);
            _created.Add(clone);
            clone.name = name;
            clone.SetActive(true);
            UnityUi.MuteLocalizer(clone.GetComponent<Bvr.TamamoText>());
            TextMeshProUGUI text = clone.GetComponent<TextMeshProUGUI>();
            if (text == null) throw new InvalidOperationException("Could not clone native Game Settings text.");
            RectTransform rect = clone.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            text.fontSize = fontSize;
            text.enableAutoSizing = false;
            text.alignment = alignment;
            text.raycastTarget = false;
            text.SetText("");
            return text;
        }
    }
}
