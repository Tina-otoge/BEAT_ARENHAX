using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEngine;

namespace BeatArenhax
{
    // The Mod settings page, drawn inside the native Game Settings window. The setting list is in
    // ModSettingsDefinitions.cs, the controls in ModSettingsWidgets.cs and the restore of the
    // borrowed native rows in ModSettingsState.cs.
    internal sealed partial class ModSettingsPanel
    {
        private const int RowsPerPage = 6;
        private static readonly float[] RowY = [249f, 164f, 79f, -6f, -91f, -176f];

        private readonly Transform _windowRoot;
        private readonly GameObject _labelTemplate;
        private readonly List<SettingEntry> _entries;
        private readonly Row[] _rows = new Row[RowsPerPage];
        private readonly List<GameObject> _created = [];
        private readonly TextMeshProUGUI _notice;
        private readonly TextMeshProUGUI _status;
        private readonly TextMeshProUGUI _pageLabel;
        private readonly ButtonCollider _previousButton;
        private readonly ButtonCollider _nextButton;
        private int _page;
        private bool _disposed;
        private bool _batchWasRunning;
        private int _batchTotalSeen;

        internal ModSettingsPanel(UiGameSettingWindow window)
        {
            _entries =
            [
                .. Definitions.Select(definition => new SettingEntry { Definition = definition }),
                .. Actions.Select(action => new SettingEntry { Action = action }),
            ];

            GameObject menu = window.m_Menu;
            Transform menuTransform = menu != null ? menu.transform : null;
            _windowRoot = menuTransform != null ? menuTransform.Find("Canvas/Object/Window/Window_00") : null;
            if (_windowRoot == null) throw new InvalidOperationException("Native Game Settings window body was not found.");
            Transform labelTemplate = _windowRoot.Find("Text_Message/Text_0");
            _labelTemplate = labelTemplate != null ? labelTemplate.gameObject : null;
            if (_labelTemplate == null) throw new InvalidOperationException("Native Game Settings row text was not found.");

            try
            {
                for (int i = 0; i < RowsPerPage; i++) _rows[i] = CreateRow(i);
                _notice = CloneLabel("BeatArenhax_ModSettingsNotice", _windowRoot, new Vector2(0f, 319f),
                    new Vector2(640f, 30f), 18f, TextAlignmentOptions.Center);
                _status = CloneLabel("BeatArenhax_ModSettingsStatus", _windowRoot, new Vector2(0f, -300f),
                    new Vector2(610f, 28f), 16f, TextAlignmentOptions.Center);
                _pageLabel = CloneLabel("BeatArenhax_ModSettingsPage", _windowRoot, new Vector2(0f, -262f),
                    new Vector2(150f, 26f), 16f, TextAlignmentOptions.Center);
                _previousButton = CreatePageButton(-1, new Vector2(-210f, -262f), "Previous");
                _nextButton = CreatePageButton(1, new Vector2(210f, -262f), "Next");
                _notice.SetText("All changes save automatically and apply immediately.");
                Render();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal void Render()
        {
            if (_disposed) return;
            for (int i = 0; i < RowsPerPage; i++)
            {
                int entryIndex = (_page * RowsPerPage) + i;
                SettingEntry entry = entryIndex < _entries.Count ? _entries[entryIndex] : null;
                RenderRow(i, entry);
            }
            int pageCount = PageCount();
            _pageLabel.SetText(pageCount > 1 ? $"Page {_page + 1} / {pageCount}" : "");
            _previousButton.gameObject.SetActive(_page > 0);
            _nextButton.gameObject.SetActive(_page + 1 < pageCount);
            _status.gameObject.SetActive(!string.IsNullOrEmpty(_status.text));
        }

        private int PageCount() => Mathf.Max(1, (_entries.Count + RowsPerPage - 1) / RowsPerPage);

        private void ChangePage(int direction)
        {
            if (_disposed) return;
            int page = Mathf.Clamp(_page + direction, 0, PageCount() - 1);
            if (page == _page) return;
            _page = page;
            Render();
        }

        // The entry shown on a row of the current page, or null for an empty row.
        private SettingEntry EntryAt(int rowIndex)
        {
            if (rowIndex is < 0 or >= RowsPerPage) return null;
            int entryIndex = (_page * RowsPerPage) + rowIndex;
            return entryIndex < _entries.Count ? _entries[entryIndex] : null;
        }

        private void RunAction(int rowIndex)
        {
            if (_disposed) return;
            SettingEntry entry = EntryAt(rowIndex);
            if (entry == null || entry.Action == null) return;
            try
            {
                SetStatus("");
                entry.Action.Start(this);
            }
            catch (Exception e)
            {
                Plugin.L.LogError($"Mod settings action '{entry.Action.Label}' failed: {e}");
                SetStatus("The action failed; see the log.");
            }
            Render();
        }

        // Action rows keep their button enabled; the status line reports their progress.
        private static void RenderAction(Row row)
        {
            if (row.Action == null || row.Action.Collider == null) return;
            row.Action.Collider.TouchActive = true;
            if (row.Action.Label != null) row.Action.Label.SetText("Start");
        }

        // Progress of the bulk thumbnail run, shown on the status line while the window is open.
        private void UpdateActionStatus()
        {
            int remaining = CustomAvatars.CustomAvatarCapture.BatchRemaining;
            if (remaining > 0)
            {
                _batchWasRunning = true;
                _batchTotalSeen = Math.Max(_batchTotalSeen, CustomAvatars.CustomAvatarCapture.BatchTotal);
                SetStatus(_batchTotalSeen > 0
                    ? $"Generating avatar thumbnails: {_batchTotalSeen - remaining} of {_batchTotalSeen} done"
                    : $"Generating avatar thumbnails: {remaining} left");
                return;
            }
            if (!_batchWasRunning) return;
            _batchWasRunning = false;
            if (_batchTotalSeen > 0) SetStatus($"Generated {_batchTotalSeen} avatar thumbnails.");
            _batchTotalSeen = 0;
        }

        // Called every frame while the window is open, so the progress line keeps up without a touch.
        internal void Update()
        {
            if (_disposed) return;
            UpdateActionStatus();
        }

        private void RenderRow(int rowIndex, SettingEntry entry)
        {
            Row row = _rows[rowIndex];
            bool visible = entry != null;
            bool action = visible && entry.Action != null;
            bool setting = visible && !action;
            row.Label.gameObject.SetActive(visible);
            bool dual = setting && entry.Definition.IsDualBoolean;
            row.Toggle.SetActive(setting && entry.Definition.IsBoolean && !dual);
            if (row.DualLeft != null)
            {
                row.DualLeft.Root.SetActive(dual);
                row.DualRight.Root.SetActive(dual);
                if (row.DualCaptions != null)
                    foreach (TextMeshProUGUI caption in row.DualCaptions)
                        if (caption != null) caption.gameObject.SetActive(dual);
            }
            row.ValueLabel.gameObject.SetActive(setting && entry.Definition.IsFloat);
            if (row.Action != null) row.Action.Root.SetActive(action);
            if (row.Steps != null)
                foreach (StepButton step in row.Steps)
                    step.Root.SetActive(setting && entry.Definition.IsFloat);
            if (!visible)
            {
                row.Description.gameObject.SetActive(false);
                return;
            }

            row.Label.SetText(action ? entry.Action.Label : entry.Definition.Label);
            // The action's label is a full sentence, so it gets the room the value controls would take.
            // A dual row's label stops short of the two toggles on its right.
            row.LabelRect.anchoredPosition = new Vector2(action ? -95f : dual ? -195f : -145f, RowY[rowIndex] + 12f);
            row.LabelRect.sizeDelta = new Vector2(action ? 470f : dual ? 250f : 320f, 40f);
            row.Description.SetText(action ? entry.Action.Description
                : entry.Definition.Description);
            row.Description.gameObject.SetActive(!string.IsNullOrEmpty(row.Description.text));
            row.Localizer.enabled = false;
            if (action)
            {
                RenderAction(row);
                return;
            }
            if (dual)
            {
                RenderToggle(row.DualLeft, (bool)entry.Definition.Field.GetValue(Plugin.Settings));
                RenderToggle(row.DualRight, (bool)entry.Definition.SecondField.GetValue(Plugin.Settings));
                return;
            }
            if (entry.Definition.IsBoolean)
            {
                row.ToggleCollider.m_id = rowIndex;
                row.ToggleCollider.TouchActive = true;
                row.ToggleCollider.EnableTouchArea = false;
                row.ToggleCollider.VibrationType = BInput.Vibration.UI_TOUCH;
                row.ToggleCollider.onTouch = null;
                row.ToggleCollider.onRelease = null;
                row.ToggleCollider.onReleaseID = null;
                row.ToggleCollider.onTouchID = (Action<int, Collider>)((_, _) => ToggleTouch(rowIndex, 0));
                row.ToggleAnimator.enabled = true;
                SetToggleVisual(row.ToggleAnimator, row.ToggleText, row.ToggleLocalizer,
                    (bool)entry.Definition.Field.GetValue(Plugin.Settings));
                return;
            }

            UpdateValue(rowIndex, entry);
        }

        private static void RenderToggle(ToggleControl control, bool on)
        {
            if (control == null || control.Root == null) return;
            control.Collider.TouchActive = true;
            control.Animator.enabled = true;
            SetToggleVisual(control.Animator, control.Text, control.Localizer, on);
        }

        private static void SetToggleVisual(Animator animator, TextMeshProUGUI text,
            Bvr.TamamoText localizer, bool on)
        {
            animator.Play(on ? "Btn_Timing_default_On" : "Btn_Timing_default_Off", 0, 1f);
            animator.Update(0f);
            if (text == null) return;
            UnityUi.MuteLocalizer(localizer);
            text.SetText(on ? "ON" : "OFF");
        }

        private void UpdateValue(int rowIndex, SettingEntry entry)
        {
            Row row = _rows[rowIndex];
            SettingDefinition definition = entry.Definition;
            float value = Mathf.Clamp((float)definition.Field.GetValue(Plugin.Settings), definition.Minimum, definition.Maximum);
            row.ValueLabel.SetText(FormatFloat(value));
        }

        private void ToggleTouch(int rowIndex, int side)
        {
            if (_disposed) return;
            SettingEntry entry = EntryAt(rowIndex);
            if (entry == null || entry.Definition == null || !entry.Definition.IsBoolean) return;
            FieldInfo field = side == 0 || !entry.Definition.IsDualBoolean ? entry.Definition.Field : entry.Definition.SecondField;
            string key = field == entry.Definition.Field ? entry.Definition.Key : entry.Definition.SecondKey;
            bool value = !(bool)field.GetValue(Plugin.Settings);
            Commit(entry.Definition.Section, key, field, value, value ? "1" : "0");
        }

        private void StepValue(int rowIndex, int stepIndex)
        {
            if (_disposed) return;
            SettingEntry entry = EntryAt(rowIndex);
            if (entry == null || entry.Definition == null || !entry.Definition.IsFloat) return;
            SettingDefinition definition = entry.Definition;
            float current = (float)definition.Field.GetValue(Plugin.Settings);
            float value = Mathf.Clamp(current + StepDeltas[stepIndex], definition.Minimum, definition.Maximum);
            value = Mathf.Round(value * 100f) / 100f;
            value = Mathf.Clamp(value, definition.Minimum, definition.Maximum);
            if (Mathf.Abs(value - current) < 0.0005f) return;
            Commit(definition.Section, definition.Key, definition.Field, value, FormatFloat(value));
        }

        // Saved before it is applied, so what is active always matches the ini.
        private void Commit(string section, string key, FieldInfo field, object value, string text)
        {
            try
            {
                IniEditor.SetValues(Plugin.IniPath, [(section, key, text)]);
                field.SetValue(Plugin.Settings, value);
                if (section == "Pedals") ReleaseConvertedCharts();
                SetStatus("");
            }
            catch (Exception e)
            {
                Plugin.L.LogError($"Saving [{section}] {key} failed: {e}");
                SetStatus("Save failed; the setting was not changed.");
            }
            Render();
        }

        // Changing which pedal is playable changes the converted charts, so drop the caches
        // rather than leaving charts converted with the previous pedal state.
        private static void ReleaseConvertedCharts()
        {
            foreach (CustomSongs.CustomSong song in Plugin.Library.Songs) song.ReleaseConverted();
            Plugin.Audio?.ReleaseArmedChart();
        }

        private void SetStatus(string message)
        {
            if (_status == null) return;
            _status.SetText(message);
            _status.gameObject.SetActive(!string.IsNullOrEmpty(message));
        }

        private static string FormatFloat(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
