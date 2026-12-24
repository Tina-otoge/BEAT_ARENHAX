using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using BeatArenhax.CustomSongs;
using BeatArenhax.Images;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace BeatArenhax
{
    internal static partial class FolderPickerPatches
    {
        private sealed partial class Panel : IDisposable
        {
            internal readonly MusicSelect Select;
            private readonly List<MusicPlateBase> _allPlates = [];
            private readonly List<GameObject> _allObjects = [];
            private readonly List<FolderSelection> _items = [];
            private readonly List<Image> _tileBackgrounds = [];
            private readonly List<Sprite> _sprites = [];
            private readonly List<ButtonCollider> _buttons = [];
            private readonly List<BoxCollider> _hitboxes = [];
            private readonly Dictionary<IntPtr, int> _buttonIndices = [];
            private readonly GameObject _root;
            private readonly GameObject _storage;
            private readonly RectTransform _viewport;
            private readonly RectTransform _content;
            private readonly TextMeshProUGUI _heading;
            private readonly FolderTouch _touch = new();
            private Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Collider> _contacts = new(32);
            private bool _open;
            private bool _needsFilter;
            private int _selection;
            private float _scroll;
            private Collider _hand;
            private int _touchedTile = -1;
            private bool _dragging;
            private bool _pressed;

            internal RoundMenu Menu => Select.m_musicListMenu;
            internal bool Touching => _hand != null;

            internal Panel(MusicSelect select)
            {
                Select = select;
                for (int i = 0; i < select.m_musicPlateList.Count; i++)
                {
                    _allPlates.Add(select.m_musicPlateList[i]);
                    _allObjects.Add(select.m_musicListObjects[i]);
                }
                if (_allPlates.Count == 0) throw new InvalidOperationException("No song plates to supply the panel font.");
                Transform source = _allObjects[0].transform.Find("Canvas/MP_Txt_Artist");
                TextMeshProUGUI fontSource = source != null ? source.GetComponent<TextMeshProUGUI>() : null;
                if (fontSource == null) throw new InvalidOperationException("Song plate artist font is missing.");
                _items.Add(new FolderSelection { Kind = FolderSelectionKind.All });
                _items.Add(new FolderSelection { Kind = FolderSelectionKind.Custom });
                _items.Add(new FolderSelection { Kind = FolderSelectionKind.Original });
                _items.AddRange(Plugin.Library.Folders.Select(folder => new FolderSelection { Kind = FolderSelectionKind.Folder, Folder = folder }));
                _selection = _items.FindIndex(item => item.Kind == _selectedKind
                    && (item.Kind != FolderSelectionKind.Folder || item.Name == _selectedFolder));
                if (_selection < 0) _selection = 0;
                _needsFilter = _selection != 0 || !string.IsNullOrWhiteSpace(_search);

                _storage = new GameObject("BeatArenhax_HiddenSongs");
                _storage.transform.SetParent(select.transform, false);
                _storage.SetActive(false);
                try
                {
                    RectTransform root = Rect("BeatArenhax_FolderPicker", select.transform, new Vector2(FolderGrid.Width + 24f, FolderGrid.Height + 60f));
                    _root = root.gameObject;
                    root.localScale = Vector3.one * CanvasScale;
                    Rigidbody body = _root.AddComponent<Rigidbody>();
                    body.isKinematic = true;
                    body.useGravity = false;
                    Canvas canvas = _root.AddComponent<Canvas>();
                    canvas.renderMode = RenderMode.WorldSpace;
                    Transform wheelCanvasTransform = _allObjects[0].transform.Find("Canvas");
                    Canvas wheelCanvas = wheelCanvasTransform != null ? wheelCanvasTransform.GetComponent<Canvas>() : null;
                    if (wheelCanvas == null) throw new InvalidOperationException("Song wheel canvas is missing.");
                    canvas.overrideSorting = true;
                    canvas.sortingLayerID = wheelCanvas.sortingLayerID;
                    int wheelOrder = wheelCanvas.sortingOrder;
                    foreach (GameObject plate in _allObjects)
                        foreach (Canvas plateCanvas in plate.GetComponentsInChildren<Canvas>(true))
                            wheelOrder = Math.Max(wheelOrder, plateCanvas.sortingOrder);
                    canvas.sortingOrder = wheelOrder + 1;
                    Image background = _root.AddComponent<Image>();
                    background.color = new Color(0.025f, 0.035f, 0.045f, 0.96f);
                    background.raycastTarget = false;
                    _heading = Label(fontSource, root, "Heading", new Vector2(FolderGrid.Width, 24f), 14f);
                    _heading.rectTransform.anchoredPosition = new Vector2(0f, (FolderGrid.Height * 0.5f) + 16f);
                    RectTransform launcher = AddKey(fontSource, root, "SEARCH", "KEYBOARD",
                        new Vector2(((FolderGrid.Width + 24f + SongSearchKeyboardLayout.LauncherSize) * 0.5f) + 10f,
                            (FolderGrid.Height * 0.5f) - (SongSearchKeyboardLayout.LauncherSize * 0.5f)),
                        Vector2.one * SongSearchKeyboardLayout.LauncherSize);
                    launcher.Find("Label").GetComponent<RectTransform>().anchoredPosition = new Vector2(0f, -30f);
                    AddSearchIcon(launcher);
                    _viewport = Rect("Viewport", root, new Vector2(FolderGrid.Width, FolderGrid.Height));
                    _ = _viewport.gameObject.AddComponent<RectMask2D>();
                    _content = Rect("Content", _viewport, new Vector2(FolderGrid.Width, Math.Max(FolderGrid.Height,
                        ((_items.Count + 2) / 3 * FolderGrid.Pitch) - FolderGrid.Gap)));
                    _content.anchorMin = _content.anchorMax = new Vector2(0f, 1f);
                    _content.pivot = new Vector2(0f, 1f);
                    for (int i = 0; i < _items.Count; i++)
                    {
                        RectTransform tile = Rect("Folder_" + i, _content, new Vector2(FolderGrid.TileSize, FolderGrid.TileSize));
                        tile.anchorMin = tile.anchorMax = new Vector2(0f, 1f);
                        tile.pivot = new Vector2(0f, 1f);
                        tile.anchoredPosition = new Vector2(i % 3 * FolderGrid.Pitch, -(i / 3) * FolderGrid.Pitch);
                        Image image = tile.gameObject.AddComponent<Image>();
                        image.raycastTarget = false;
                        if (_items[i].Folder?.PreImagePath != null)
                            LoadFolderSprite(_items[i].Folder.PreImagePath, image);
                        _tileBackgrounds.Add(image);
                        RectTransform shade = Rect("NameBackground", tile, new Vector2(100f, 38f));
                        Image strip = shade.gameObject.AddComponent<Image>();
                        strip.raycastTarget = false;
                        strip.color = new Color(0f, 0f, 0f, 0.7f);
                        TextMeshProUGUI label = Label(fontSource, shade, "Name", new Vector2(94f, 36f), 11f);
                        label.SetText(_items[i].Name);
                        BoxCollider hitbox = tile.gameObject.AddComponent<BoxCollider>();
                        hitbox.isTrigger = true;
                        hitbox.center = new Vector3(FolderGrid.TileSize * 0.5f, -FolderGrid.TileSize * 0.5f, 0f);
                        hitbox.size = new Vector3(FolderGrid.TileSize, FolderGrid.TileSize, TouchDepth * 2f / CanvasScale);
                        _hitboxes.Add(hitbox);
                        ButtonCollider button = tile.gameObject.AddComponent<ButtonCollider>();
                        button.m_id = i;
                        button.TouchActive = true;
                        button.EnableTouchArea = false;
                        button.VibrationType = BInput.Vibration.UI_TOUCH;
                        button.onTouchID = (Action<int, Collider>)Press;
                        _buttons.Add(button);
                        _buttonIndices.Add(button.Pointer, i);
                    }
                    (_keyboard, _searchText) = BuildKeyboard(fontSource, root);
                    UpdateHeading();
                    RefreshSelection();
                    UpdateHitboxes();
                    _root.SetActive(false);
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            internal void Open()
            {
                Transform head = Menu.m_headTransform;
                if (head == null) throw new InvalidOperationException("Wheel head transform is missing.");
                Quaternion yaw = Quaternion.Euler(0f, head.eulerAngles.y, 0f);
                _root.transform.position = head.position + (yaw * HeadOffset);
                _root.transform.rotation = Quaternion.LookRotation(_root.transform.position - head.position, Vector3.up);
                Vector3 corner = new((FolderGrid.Width + 24f) * 0.5f, -(FolderGrid.Height + 60f) * 0.5f, 0f);
                _root.transform.position += _root.transform.rotation * (corner * CanvasScale);
                _keyboard.transform.position = head.position + (yaw * KeyboardHeadOffset);
                _keyboard.transform.rotation = Quaternion.LookRotation(_keyboard.transform.position - head.position, Vector3.up);
                _open = true;
                _root.SetActive(true);
            }

            internal void Hide()
            {
                _open = false;
                ResetTouch();
                _keyboardOpen = false;
                _switchKeyboard = false;
                if (_keyboard != null) _keyboard.SetActive(false);
                if (_viewport != null) _viewport.gameObject.SetActive(true);
                UpdateHeading();
                RefreshSelection();
                if (_root != null) _root.SetActive(false);
            }

            private void ResetTouch()
            {
                _hand = null;
                _touchedTile = -1;
                _dragging = false;
                _pressed = false;
                ReleaseButtons(true);
            }

            // Cancels any touch in progress on the panel's buttons; touchActive false keeps them from starting new ones.
            private void ReleaseButtons(bool touchActive)
            {
                foreach (ButtonCollider button in _buttons)
                {
                    if (button == null) continue;
                    if (button.isStartTouch || button.m_touchMyCollider)
                    {
                        button.DeactivateHandIndicator();
                        button.SetTouchFlag(false);
                    }
                    button.isStartTouch = false;
                    button.touchTimer = 0f;
                    button.TouchActive = touchActive;
                }
            }

            internal void Update()
            {
                if (!_open) return;
                if (Menu.m_currentStep is RoundMenu.Step.Close or RoundMenu.Step.End)
                {
                    Hide();
                    return;
                }
                if (Menu.m_currentStep != RoundMenu.Step.Select) return;
                if (_switchKeyboard)
                {
                    _switchKeyboard = false;
                    ResetTouch();
                    _viewport.gameObject.SetActive(!_keyboardOpen);
                    _keyboard.SetActive(_keyboardOpen);
                    UpdateHeading();
                    RefreshSelection();
                }
                if (_needsFilter)
                {
                    _needsFilter = false;
                    Filter();
                }
                UpdateTouch();
            }

            internal bool HasButton(ButtonCollider button) => _buttonIndices.ContainsKey(button.Pointer);

            internal void BeginTouch(ButtonCollider button)
            {
                if (!_open || _hand != null || button.m_Hand == null) return;
                if (!_buttonIndices.TryGetValue(button.Pointer, out int index)) return;
                _hand = button.m_Hand;
                _touchedTile = index;
                if (_touchedTile < _items.Count)
                {
                    Vector2 point = Point(_hand);
                    _ = _touch.Start(point.x, point.y, _scroll, _items.Count);
                }
                _dragging = false;
                _pressed = false;
                RefreshSelection();
            }

            internal bool UpdateButton()
            {
                if (!_open || Menu.m_currentStep != RoundMenu.Step.Select) return false;
                if (_hand != null && !_pressed && _touchedTile < _items.Count) MoveTouch();
                return !_dragging;
            }

            internal void EndTouch(ButtonCollider button, Collider hand)
            {
                if (_dragging || _hand == null || hand == null || _hand.Pointer != hand.Pointer
                    || !_buttonIndices.TryGetValue(button.Pointer, out int index) || index != _touchedTile) return;
                _ = _touch.Release();
                _hand = null;
                _touchedTile = -1;
                _pressed = false;
                RefreshSelection();
            }

            private void UpdateHitboxes()
            {
                for (int i = 0; i < _hitboxes.Count; i++)
                {
                    float top = (i / FolderGrid.Columns * FolderGrid.Pitch) - _scroll;
                    float start = Math.Max(0f, -top);
                    float end = Math.Min(FolderGrid.TileSize, FolderGrid.Height - top);
                    BoxCollider hitbox = _hitboxes[i];
                    hitbox.enabled = end > start;
                    if (!hitbox.enabled) continue;
                    hitbox.center = new Vector3(FolderGrid.TileSize * 0.5f, -(start + end) * 0.5f, 0f);
                    hitbox.size = new Vector3(FolderGrid.TileSize, end - start, TouchDepth * 2f / CanvasScale);
                }
            }

            private void MoveTouch()
            {
                Vector2 current = Point(_hand);
                float scroll = _touch.Move(current.x, current.y, _items.Count);
                if (_scroll != scroll)
                {
                    _scroll = scroll;
                    _content.anchoredPosition = new Vector2(0f, _scroll);
                    UpdateHitboxes();
                }
                if (!_dragging && _touch.Dragged)
                {
                    _dragging = true;
                    ReleaseButtons(false);
                }
            }

            private void UpdateTouch()
            {
                if (_hand == null) return;
                if (!_hand.enabled || !_hand.gameObject.activeInHierarchy)
                {
                    Hide();
                    return;
                }
                if (!_pressed && _touchedTile < _items.Count) MoveTouch();
                if (!_dragging) return;
                if (!TouchesViewport(_hand, ReleaseMargin))
                {
                    _ = _touch.Release();
                    _hand = null;
                    _touchedTile = -1;
                    _dragging = false;
                    _pressed = false;
                    foreach (ButtonCollider button in _buttons) button.TouchActive = true;
                    RefreshSelection();
                }
            }

            private void Press(int index, Collider hand)
            {
                if (!_open || _dragging || _pressed || index != _touchedTile) return;
                _pressed = true;
                if (index >= _items.Count)
                {
                    int key = index - _items.Count;
                    if (key < _keyActions.Count) PressKey(_keyActions[key]);
                    return;
                }
                if (index < 0) return;
                _selection = index;
                _selectedKind = _items[index].Kind;
                _selectedFolder = _items[index].Folder?.Name;
                _needsFilter = true;
                RefreshSelection();
                Plugin.L.LogInfo("Folder selected: " + _items[index].Name);
            }

            // Whether the hand's collider is within the viewport's touch box, grown by the margin.
            private bool TouchesViewport(Collider hand, float margin)
            {
                Vector3 scale = _viewport.lossyScale;
                Vector3 halfSize = new((FolderGrid.Width * Math.Abs(scale.x) * 0.5f) + margin,
                    (FolderGrid.Height * Math.Abs(scale.y) * 0.5f) + margin, TouchDepth + margin);
                int count;
                // A full buffer may have dropped the hand, so grow it and query again.
                while ((count = Physics.OverlapBoxNonAlloc(_viewport.position, halfSize, _contacts, _viewport.rotation, -1, QueryTriggerInteraction.Collide)) >= _contacts.Length)
                    _contacts = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Collider>(_contacts.Length * 2);
                for (int i = 0; i < count; i++)
                {
                    Collider collider = _contacts[i];
                    if (collider != null && collider.Pointer == hand.Pointer) return true;
                }
                return false;
            }

            private Vector2 Point(Collider hand)
            {
                // Use the collider surface, not the gesture anchor: sticks and hands have offset collision shapes.
                Vector3 local = _viewport.InverseTransformPoint(hand.bounds.center);
                local.z = 0f;
                local = _viewport.InverseTransformPoint(hand.ClosestPoint(_viewport.TransformPoint(local)));
                return new Vector2(local.x + (FolderGrid.Width * 0.5f), (FolderGrid.Height * 0.5f) - local.y);
            }

            private void Filter()
            {
                Stopwatch elapsed = Stopwatch.StartNew();
                FolderSelection selection = _items[_selection];
                List<int> indices = [];
                MusicInfoManager manager = null;
                for (int i = 0; i < _allPlates.Count; i++)
                    if (selection.Matches(_allPlates[i].MusicID, Plugin.Library))
                    {
                        int id = _allPlates[i].MusicID;
                        if (!string.IsNullOrEmpty(_search))
                        {
                            if (Plugin.Library.ById.TryGetValue(id, out CustomSong song))
                            {
                                if (!SongSearch.Matches(_search, song.Title, song.Artist, song.Folder)) continue;
                            }
                            else
                            {
                                manager ??= MusicInfoManager.GetInstance();
                                if (manager == null) throw new InvalidOperationException("Music info manager is missing.");
                                MusicInfo info = manager.GetMusicInfoByID(id);
                                if (info == null) throw new InvalidOperationException("Music info is missing for music ID " + id);
                                if (!SongSearch.Matches(_search, info.MusicName, info.ArtistName, null)) continue;
                            }
                        }
                        if (_allPlates[i].m_btnCollider == null)
                            throw new InvalidOperationException("Song plate touch collider is missing for music ID " + _allPlates[i].MusicID);
                        indices.Add(i);
                    }
                if (indices.Count == 0)
                {
                    Plugin.L.LogInfo("No songs match the current folder and search.");
                }
                RoundMenu menu = Menu;
                Vector3 position = menu.m_MenuCenterObject.transform.position;
                Quaternion rotation = menu.m_MenuCenterObject.transform.rotation;
                SongWheelTouchPatches.StopForFilter();
                SongWheelLazyPatches.Rebuild(() =>
                {
                    GameObject oldCenter = menu.m_MenuCenterObject;
                    oldCenter.SetActive(false);
                    foreach (GameObject plate in _allObjects)
                    {
                        plate.SetActive(false);
                        plate.transform.SetParent(_storage.transform, false);
                    }
                    menu.StopAllCoroutines();
                    Il2CppSystem.Collections.Generic.List<GameObject> objects = new();
                    Il2CppSystem.Collections.Generic.List<MusicPlateBase> plates = new();
                    foreach (int index in indices)
                    {
                        MusicPlateBase plate = _allPlates[index];
                        plate.Index = objects.Count;
                        // Native TouchIndex forwards the collider's ID, not the plate's m_index.
                        plate.m_btnCollider.m_id = objects.Count;
                        objects.Add(_allObjects[index]);
                        plates.Add(plate);
                    }
                    Select.m_musicListObjects = objects;
                    Select.m_musicPlateList = plates;
                    SongSelectPatches.RebuildSongWheel(menu, Select.m_parentAvatar, objects);
                    SongWheelLazyPatches.PrepareRows(menu, objects);
                    if (!Plugin.Settings.LazySongWheel)
                        foreach (GameObject plate in objects) plate.SetActive(true);
                    UnityEngine.Object.Destroy(oldCenter);
                    menu.m_MenuCenterObject.transform.position = position;
                    menu.m_MenuCenterObject.transform.rotation = rotation;
                    menu.m_MenuCenterObject.SetActive(true);
                    menu.selectedLine = -1;
                    menu.selectedIndex = -1;
                    menu.m_selectedObject = null;
                    menu.m_rowCursor = 0;
                    menu.m_currentStep = RoundMenu.Step.Select;
                    menu.ResetVerticalScrolling();
                    menu.UpdatePanelList();
                    foreach (MusicPlateBase plate in _allPlates) plate.SetTouchActive(false);
                    foreach (MusicPlateBase plate in plates) plate.SetTouchActive(true);
                });
                Plugin.L.LogInfo("Folder filter '" + selection.Name + "', search '" + _search + "': " + indices.Count + " songs (wheel only; " + elapsed.ElapsedMilliseconds + " ms)");
            }

            private void RefreshSelection()
            {
                for (int i = 0; i < _tileBackgrounds.Count; i++)
                    _tileBackgrounds[i].color = i == _touchedTile ? new Color(0.65f, 1f, 1f, 1f)
                        : i == _selection ? new Color(0.25f, 1f, 0.8f, 1f)
                        : _tileBackgrounds[i].sprite != null ? Color.white
                        : i < 3 ? new Color(0.08f, 0.25f, 0.32f, 1f) : new Color(0.16f, 0.16f, 0.18f, 1f);
            }

            public void Dispose()
            {
                if (_root != null) UnityEngine.Object.Destroy(_root);
                if (_storage != null) UnityEngine.Object.Destroy(_storage);
                foreach (Sprite sprite in _sprites) UnityUi.DestroySprite(sprite);
            }

            private static RectTransform Rect(string name, Transform parent, Vector2 size)
            {
                GameObject obj = new(name);
                RectTransform rect = obj.AddComponent<RectTransform>();
                rect.SetParent(parent, false);
                rect.sizeDelta = size;
                return rect;
            }

            private static TextMeshProUGUI Label(TextMeshProUGUI source, Transform parent, string name, Vector2 size, float fontSize)
            {
                GameObject obj = UnityEngine.Object.Instantiate(source.gameObject, parent, false);
                obj.name = name;
                TextMeshProUGUI text = obj.GetComponent<TextMeshProUGUI>();
                text.rectTransform.anchorMin = text.rectTransform.anchorMax = text.rectTransform.pivot = new Vector2(0.5f, 0.5f);
                text.rectTransform.anchoredPosition = Vector2.zero;
                text.rectTransform.sizeDelta = size;
                text.margin = Vector4.zero;
                text.alignment = TextAlignmentOptions.Center;
                text.enableAutoSizing = true;
                text.fontSizeMin = 5f;
                text.fontSizeMax = fontSize;
                text.fontSize = fontSize;
                text.color = Color.white;
                text.richText = false;
                text.raycastTarget = false;
                text.overflowMode = TextOverflowModes.Ellipsis;
                obj.SetActive(true);
                return text;
            }

            private void LoadFolderSprite(string path, Image image) =>
                ImageLoader.LoadSprite($"folder image '{path}'", () => File.ReadAllBytes(path), sprite =>
                {
                    if (sprite == null) return;
                    if (_root == null || image == null)
                    {
                        UnityUi.DestroySprite(sprite);
                        return;
                    }
                    _sprites.Add(sprite);
                    image.sprite = sprite;
                    RefreshSelection();
                });
        }
    }
}
