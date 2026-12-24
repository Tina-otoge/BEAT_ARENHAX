using System;
using System.Collections.Generic;
using BeatArenhax.CustomSongs;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace BeatArenhax
{
    internal static partial class FolderPickerPatches
    {
        // The folder panel's touch keys: the search launcher and the on-screen search keyboard.
        private sealed partial class Panel
        {
            private readonly GameObject _keyboard;
            private readonly TextMeshProUGUI _searchText;
            private readonly List<string> _keyActions = [];
            private string _draft = "";
            private bool _keyboardOpen;
            private bool _switchKeyboard;

            private (GameObject Keyboard, TextMeshProUGUI SearchText) BuildKeyboard(TextMeshProUGUI fontSource, RectTransform root)
            {
                RectTransform keyboard = Rect("BeatArenhax_SearchKeyboard", root,
                    new Vector2(SongSearchKeyboardLayout.Width, SongSearchKeyboardLayout.Height));
                keyboard.localScale = Vector3.one * SongSearchKeyboardLayout.Scale;
                Image keyboardBackground = keyboard.gameObject.AddComponent<Image>();
                keyboardBackground.color = new Color(0.025f, 0.035f, 0.045f, 0.98f);
                keyboardBackground.raycastTarget = false;
                TextMeshProUGUI searchText = Label(fontSource, keyboard, "SearchText", new Vector2(SongSearchKeyboardLayout.Width - 32f, 48f), 22f);
                searchText.rectTransform.anchoredPosition = new Vector2(0f, 195f);
                string[] rows = ["1234567890", "QWERTYUIOP", "ASDFGHJKL", "ZXCVBNM"];
                for (int row = 0; row < rows.Length; row++)
                {
                    string keys = rows[row];
                    for (int column = 0; column < keys.Length; column++)
                    {
                        string key = keys[column].ToString();
                        _ = AddKey(fontSource, keyboard, key, key,
                            new Vector2((column - ((keys.Length - 1) * 0.5f)) * SongSearchKeyboardLayout.KeyPitch,
                                SongSearchKeyboardLayout.FirstRowY - (row * SongSearchKeyboardLayout.RowPitch)),
                            new Vector2(SongSearchKeyboardLayout.KeyWidth, SongSearchKeyboardLayout.KeyHeight),
                            SongSearchKeyboardLayout.Scale);
                    }
                }
                _ = AddKey(fontSource, keyboard, "SPACE", " ", new Vector2(-200f, -100f), new Vector2(190f, 46f), SongSearchKeyboardLayout.Scale);
                _ = AddKey(fontSource, keyboard, "BACK", "BACK", new Vector2(0f, -100f), new Vector2(190f, 46f), SongSearchKeyboardLayout.Scale);
                _ = AddKey(fontSource, keyboard, "CLEAR", "CLEAR", new Vector2(200f, -100f), new Vector2(190f, 46f), SongSearchKeyboardLayout.Scale);
                _ = AddKey(fontSource, keyboard, "-", "-", new Vector2(-200f, -155f), new Vector2(190f, 46f), SongSearchKeyboardLayout.Scale);
                _ = AddKey(fontSource, keyboard, "'", "'", new Vector2(0f, -155f), new Vector2(190f, 46f), SongSearchKeyboardLayout.Scale);
                _ = AddKey(fontSource, keyboard, "CLOSE", "CLOSE", new Vector2(200f, -155f), new Vector2(190f, 46f), SongSearchKeyboardLayout.Scale);
                _ = AddKey(fontSource, keyboard, "SEARCH", "SEARCH", new Vector2(0f, -210f), new Vector2(400f, 46f), SongSearchKeyboardLayout.Scale);
                keyboard.gameObject.SetActive(false);
                return (keyboard.gameObject, searchText);
            }

            private RectTransform AddKey(TextMeshProUGUI font, Transform parent, string label, string action, Vector2 position, Vector2 size, float scale = 1f)
            {
                RectTransform key = Rect("Key_" + label, parent, size);
                key.anchoredPosition = position;
                Image image = key.gameObject.AddComponent<Image>();
                image.color = new Color(0.08f, 0.25f, 0.32f, 1f);
                image.raycastTarget = false;
                Label(font, key, "Label", size - new Vector2(4f, 4f), 13f).SetText(label);
                BoxCollider hitbox = key.gameObject.AddComponent<BoxCollider>();
                hitbox.isTrigger = true;
                hitbox.size = new Vector3(size.x, size.y, TouchDepth * 2f / (CanvasScale * scale));
                ButtonCollider button = key.gameObject.AddComponent<ButtonCollider>();
                int index = _items.Count + _keyActions.Count;
                _keyActions.Add(action);
                button.m_id = index;
                button.TouchActive = true;
                button.EnableTouchArea = false;
                button.VibrationType = BInput.Vibration.UI_TOUCH;
                button.onTouchID = (Action<int, Collider>)Press;
                _buttons.Add(button);
                _buttonIndices.Add(button.Pointer, index);
                return key;
            }

            private static void AddSearchIcon(RectTransform parent)
            {
                const int segments = 20;
                const float radius = 19f;
                for (int i = 0; i < segments; i++)
                {
                    float angle = i * Mathf.PI * 2f / segments;
                    RectTransform segment = Rect("MagnifierRing", parent, new Vector2(7f, 4f));
                    segment.anchoredPosition = new Vector2((Mathf.Cos(angle) * radius) - 5f, (Mathf.Sin(angle) * radius) + 16f);
                    segment.localRotation = Quaternion.Euler(0f, 0f, (angle * Mathf.Rad2Deg) + 90f);
                    Image image = segment.gameObject.AddComponent<Image>();
                    image.color = Color.white;
                    image.raycastTarget = false;
                }
                RectTransform handle = Rect("MagnifierHandle", parent, new Vector2(24f, 5f));
                handle.anchoredPosition = new Vector2(16f, -5f);
                handle.localRotation = Quaternion.Euler(0f, 0f, -45f);
                Image handleImage = handle.gameObject.AddComponent<Image>();
                handleImage.color = Color.white;
                handleImage.raycastTarget = false;
            }

            private void PressKey(string action)
            {
                switch (action)
                {
                    case "KEYBOARD":
                        _draft = _search;
                        _keyboardOpen = !_keyboardOpen;
                        _switchKeyboard = true;
                        break;
                    case "CLOSE":
                        _keyboardOpen = false;
                        _switchKeyboard = true;
                        break;
                    case "SEARCH":
                        _search = _draft.Trim();
                        _keyboardOpen = false;
                        _switchKeyboard = true;
                        _needsFilter = true;
                        break;
                    case "CLEAR": _draft = ""; break;
                    case "BACK":
                        if (_draft.Length > 0) _draft = _draft[..^1];
                        break;
                    default:
                        if (_draft.Length < 100) _draft += action;
                        break;
                }
                _searchText.SetText(string.IsNullOrEmpty(_draft) ? "Type a search" : _draft);
            }

            private void UpdateHeading() =>
                _heading.SetText(_keyboardOpen ? "Search songs" :
                    string.IsNullOrEmpty(_search) ? "Select a folder" : "Search: " + _search);
        }
    }
}
