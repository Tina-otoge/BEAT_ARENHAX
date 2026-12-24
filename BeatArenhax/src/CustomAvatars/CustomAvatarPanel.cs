using System;
using System.Collections.Generic;
using BeatArenhax.Images;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace BeatArenhax.CustomAvatars
{
    // A world-space list of the avatars found in the custom avatar folder. It is built from scratch
    // (own canvas, boxes and ButtonColliders) because the vanilla AvatarSelectWindow only knows about
    // the game's own saved avatar slots, and its prefab is loaded from an addressable bundle we cannot
    // inject slots into.
    //
    // Trigger handling matches FolderPickerPatches: ButtonCollider's own Update is suppressed for our
    // buttons, and this panel decides between "press" and "drag to scroll".
    internal sealed class CustomAvatarPanel : IDisposable
    {
        private const float Width = 520f;
        // Tall enough to show about 4.6 tile rows at once (PitchY is 190), i.e. twice the avatars of
        // the original 440 view. The width and the tiles are unchanged.
        private const float ViewHeight = 880f;
        private const float HeaderHeight = 46f;
        private const float FooterHeight = 90f;
        private const float Height = ViewHeight + HeaderHeight + FooterHeight;
        private const float TileWidth = 150f;
        private const float TileHeight = 178f;
        private const float PitchX = 166f;
        private const float PitchY = 190f;
        private const int Columns = 3;
        private const float CanvasScale = 0.0006f;
        private const float TouchDepth = 0.01f;
        private const float ReleaseMargin = 0.025f;

        private readonly List<Row> _rows = [];
        private readonly List<Sprite> _sprites = [];
        private readonly HashSet<string> _loading = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<IntPtr, int> _buttonIndices = [];
        private readonly List<ButtonCollider> _buttons = [];
        private readonly List<BoxCollider> _hitboxes = [];
        private readonly GameObject _root;
        private readonly GameObject _holder;
        private readonly RectTransform _viewport;
        private readonly RectTransform _content;
        private readonly TextMeshProUGUI _heading;
        private readonly TextMeshProUGUI _hint;
        private readonly GameObject _clearButton;
        private CustomAvatarSlot _slot;
        private float _scroll;
        private float _scrollMax;
        private Collider _hand;
        private int _touched;
        private bool _dragging;
        private bool _pressed;
        private int _selected = -1;
        private float _lastPointerY;
        private int _thumbnailVersion = -1;

        private sealed class Row
        {
            internal CustomAvatarModel Model;
            internal RectTransform Tile;
            internal Image Background;
            internal Image Thumbnail;
            internal TextMeshProUGUI Label;
            internal TextMeshProUGUI Detail;
        }

        internal bool IsOpen { get; private set; }
        // Half the list's width in metres: the canvas is 0.6 mm per pixel, so callers placing the list
        // beside a window can put its edge against that window instead of guessing.
        internal static float HalfWidthMeters => Width * CanvasScale * 0.5f;
        // False once Unity destroyed the hierarchy (scene change), though the C# object still exists.
        internal bool IsAlive => _root != null && _holder != null;

        internal static CustomAvatarPanel Create(TextMeshProUGUI fontSource) =>
            new(fontSource);

        private CustomAvatarPanel(TextMeshProUGUI fontSource)
        {
            // Own root: never parent under the player or a menu window, whose scale can be zero.
            GameObject holder = new("BeatArenhax_CustomAvatarRoot");
            _holder = holder;
            holder.layer = 0;
            // Survive scene loads: the list is reopened from several scenes, and a destroyed holder would
            // leave a dead static reference behind.
            UnityEngine.Object.DontDestroyOnLoad(holder);

            RectTransform root = Rect("BeatArenhax_CustomAvatars", holder.transform, new Vector2(Width, Height));
            _root = root.gameObject;
            root.anchorMin = root.anchorMax = root.pivot = new Vector2(0.5f, 0.5f);
            root.sizeDelta = new Vector2(Width, Height);
            // A world-space canvas needs a real scale on itself; 1 unit = 1 metre here.
            root.localScale = Vector3.one * CanvasScale;

            Rigidbody body = _root.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
            Canvas canvas = _root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = Camera.main;
            canvas.overrideSorting = true;
            // The player camera's culling mask excludes the vanilla UI layer, so a world-space canvas
            // placed there is never drawn. Layer 0 is in every camera mask; overrideSorting keeps the
            // panel above the scene geometry's UI ordering.
            _root.layer = 0;
            canvas.sortingOrder = 32000;
            Image background = _root.AddComponent<Image>();
            background.color = new Color(0.02f, 0.03f, 0.04f, 0.97f);
            background.raycastTarget = false;

            float top = Height * 0.5f;
            float bottom = -Height * 0.5f;
            _heading = Label(fontSource, root, "Heading", new Vector2(Width - 40f, 34f), 24f);
            _heading.rectTransform.anchoredPosition = new Vector2(0f, top - 28f);
            _hint = Label(fontSource, root, "Hint", new Vector2(Width - 40f, 26f), 15f);
            _hint.rectTransform.anchoredPosition = new Vector2(0f, bottom + 62f);

            _ = AddButton(fontSource, root, "CLOSE", new Vector2(-Width * 0.30f, bottom + 24f), new Vector2(130f, 38f), Close);
            _ = AddButton(fontSource, root, "PREVIEW", new Vector2(0f, bottom + 24f), new Vector2(150f, 38f), PreviewSelected);
            _ = AddButton(fontSource, root, "APPLY", new Vector2(Width * 0.30f, bottom + 24f), new Vector2(130f, 38f), ApplySelected);
            _clearButton = AddButton(fontSource, root, "CLEAR", new Vector2(0f, top + 29f), new Vector2(130f, 38f), ClearSlot).gameObject;

            _viewport = Rect("Viewport", root, new Vector2(Width - 24f, ViewHeight));
            _viewport.anchoredPosition = new Vector2(0f, (FooterHeight - HeaderHeight) * 0.5f);
            _ = _viewport.gameObject.AddComponent<RectMask2D>();
            _content = Rect("Content", _viewport, new Vector2(Width - 24f, ViewHeight));
            _content.anchorMin = _content.anchorMax = new Vector2(0.5f, 1f);
            _content.pivot = new Vector2(0.5f, 1f);
            _content.anchoredPosition = Vector2.zero;

            _root.SetActive(false);
        }

        // Places the list beside a world anchor (the window the player touched) instead of in front of
        // their face, so it does not cover what they are looking at.
        internal void OpenAt(CustomAvatarSlot slot, Transform head, Transform anchor, Vector3 offset)
        {
            _slot = slot;
            Rebuild();
            Vector3 forward = anchor != null ? anchor.forward : (head != null ? head.forward : Vector3.forward);
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
            forward.Normalize();
            Vector3 position = (anchor != null ? anchor.position : head.position) + (anchor != null ? anchor.rotation * offset : offset);
            Show(position, Quaternion.LookRotation(position - (head != null ? head.position : position - forward), Vector3.up));
        }

        // Places the list beside the song panel's own body rect instead of in front of the player's face
        // (which is what Open/OpenAt do). The list's inner edge sits PanelGapMeters to the right of the
        // rect's right edge, vertically centred on it, and it is yawed PanelYawDegrees about the rect's up
        // axis so its readable face angles back towards whoever stands in front of the panel, the way the
        // right-hand page of an open book does. Position, size and angle all come from the rect's live
        // transform, so the list stays with the panel when the player drags it, and nothing depends on
        // where they happen to be looking.
        internal const float PanelGapMeters = 0.05f;
        internal const float PanelYawDegrees = 25f;

        internal void OpenBesidePanel(CustomAvatarSlot slot, RectTransform panel)
        {
            _slot = slot;
            Rebuild();

            // The rect's own width in metres. Its world corners are not reliable here: the panel is often
            // still being laid out on the frame a band plate is touched, and GetWorldCorners then returns
            // four identical points.
            float width = Math.Abs(panel.rect.width * panel.lossyScale.x);
            if (width < 0.01f) width = Math.Abs(panel.sizeDelta.x * panel.lossyScale.x);
            if (width < 0.01f) throw new InvalidOperationException("The song panel's rect has no measurable width.");

            // The panel's local +X, which is also the player's right: the panel is turned to face them.
            Vector3 right = panel.right;
            right.y = 0f;
            if (right.sqrMagnitude < 0.0001f) right = Vector3.right;
            right.Normalize();

            Vector3 position = panel.position + (right * ((width * 0.5f) + PanelGapMeters + HalfWidthMeters));

            // The panel and this list are both read from their -Z side, so starting from the panel's own
            // rotation keeps them coplanar; the yaw then turns the list's readable face back towards the
            // player standing in front of the panel, since the list sits to their right.
            Vector3 forward = panel.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
            forward.Normalize();
            Quaternion rotation = Quaternion.LookRotation(forward, Vector3.up) * Quaternion.Euler(0f, PanelYawDegrees, 0f);

            Show(position, rotation);
            Plugin.L.LogInfo($"Custom avatar picker: beside '{panel.name}' ({width:0.000} m wide), " +
                $"{(width * 0.5f) + PanelGapMeters + HalfWidthMeters:0.000} m right of its centre, " +
                $"yawed {PanelYawDegrees:0} degrees towards the player.");
        }

        private void Show(Vector3 position, Quaternion rotation)
        {
            _root.transform.SetPositionAndRotation(position, rotation);
            _scroll = 0f;
            _content.anchoredPosition = new Vector2(0f, 0f);
            IsOpen = true;
            _root.SetActive(true);
            // Buttons start disabled: touch state from a previous open otherwise leaks in and the list
            // reacts to hands that are merely nearby.
            ResetTouch();
            foreach (ButtonCollider button in _buttons) button.TouchActive = true;
            RefreshSelection();
            UpdateHitboxes();
        }

        internal void Close()
        {
            IsOpen = false;
            ResetTouch();
            _preview?.Dispose();
            _preview = null;
            _root.SetActive(false);
        }

        // Rebuilds the tiles from the library, for the slot the list is opened for.
        private void Rebuild()
        {
            _clearButton.SetActive(_slot is CustomAvatarSlot.Second or CustomAvatarSlot.Third);
            foreach (Row row in _rows)
            {
                if (row.Tile != null) UnityEngine.Object.Destroy(row.Tile.gameObject);
            }
            _rows.Clear();
            _buttons.Clear();
            _hitboxes.Clear();
            _buttonIndices.Clear();
            foreach (Sprite sprite in _sprites) UnityUi.DestroySprite(sprite);
            _sprites.Clear();
            _loading.Clear();

            List<CustomAvatarModel> models = [];
            foreach (CustomAvatarModel model in CustomAvatarLibrary.Models)
                if (model.IsValid) models.Add(model);

            _heading.SetText(_slot switch
            {
                CustomAvatarSlot.Player => "Custom avatar for you",
                CustomAvatarSlot.Second => "Custom avatar for the second player",
                _ => "Custom avatar for the third player",
            });
            _hint.SetText(models.Count == 0
                ? "No avatars found. Drop .vrm, .glb or .fbx files into " + (CustomAvatarLibrary.Root ?? "CustomAvatars")
                : "Touch a model to select it, then PREVIEW to view it or APPLY to use it.");

            TextMeshProUGUI fontSource = _heading;
            for (int i = 0; i < models.Count; i++)
            {
                CustomAvatarModel model = models[i];
                int column = i % Columns;
                int line = i / Columns;
                RectTransform tile = Rect("Avatar_" + i, _content, new Vector2(TileWidth, TileHeight));
                tile.anchorMin = tile.anchorMax = new Vector2(0.5f, 1f);
                tile.pivot = new Vector2(0.5f, 1f);
                tile.anchoredPosition = new Vector2((column - ((Columns - 1) * 0.5f)) * PitchX, -line * PitchY);
                Image background = tile.gameObject.AddComponent<Image>();
                background.color = new Color(0.08f, 0.16f, 0.20f, 1f);
                background.raycastTarget = false;

                // Thumbnail on top, name and format underneath, all inside the tile rect. The tile pivots
                // on its top edge, so its children are anchored there too; centring them and offsetting
                // from the tile's own centre put the captions below it, behind the next row.
                const float thumbSide = TileWidth - 10f;
                const float stripHeight = 26f;
                RectTransform thumbRect = Rect("Thumbnail", tile, new Vector2(thumbSide, thumbSide));
                Top(thumbRect, new Vector2(0f, -6f));
                Image thumbnail = thumbRect.gameObject.AddComponent<Image>();
                thumbnail.color = Color.white;
                thumbnail.raycastTarget = false;
                // The captured portrait is taller than it is wide; keep its aspect instead of stretching.
                thumbnail.preserveAspect = true;
                // No picture has been captured for this model yet, so the compartment stays empty.
                thumbnail.enabled = false;

                // Name over the bottom of the artwork inside a dark strip, the way the folder picker
                // captions its tiles.
                RectTransform strip = Rect("NameBackground", tile, new Vector2(thumbSide, stripHeight));
                Top(strip, new Vector2(0f, -6f - thumbSide + stripHeight));
                Image stripImage = strip.gameObject.AddComponent<Image>();
                stripImage.color = new Color(0f, 0f, 0f, 0.7f);
                stripImage.raycastTarget = false;
                TextMeshProUGUI label = Label(fontSource, strip, "Name", new Vector2(thumbSide - 8f, stripHeight - 4f), 13f);
                label.SetText(model.DisplayName);

                TextMeshProUGUI detail = Label(fontSource, tile, "Detail", new Vector2(TileWidth - 12f, 14f), 10f);
                Top(detail.rectTransform, new Vector2(0f, -6f - thumbSide - 4f));
                detail.SetText(System.IO.Path.GetExtension(model.Path).TrimStart('.').ToUpperInvariant());
                detail.color = new Color(0.6f, 0.75f, 0.8f, 1f);

                BoxCollider hitbox = tile.gameObject.AddComponent<BoxCollider>();
                hitbox.isTrigger = true;
                hitbox.center = new Vector3(0f, -TileHeight * 0.5f, 0f);
                hitbox.size = new Vector3(TileWidth, TileHeight, TouchDepth * 2f / CanvasScale);
                _hitboxes.Add(hitbox);

                ButtonCollider button = tile.gameObject.AddComponent<ButtonCollider>();
                button.m_id = i;
                button.TouchActive = true;
                button.EnableTouchArea = false;
                button.VibrationType = BInput.Vibration.UI_TOUCH;
                button.onTouchID = (Action<int, Collider>)Press;
                _buttons.Add(button);
                _buttonIndices.Add(button.Pointer, i);

                _rows.Add(new Row { Model = model, Tile = tile, Background = background, Thumbnail = thumbnail, Label = label, Detail = detail });
                LoadThumbnail(model, thumbnail);
            }
            _thumbnailVersion = CustomAvatarThumbnailCache.Version;

            int lines = Math.Max(1, (_rows.Count + Columns - 1) / Columns);
            float contentHeight = Math.Max(ViewHeight, lines * PitchY);
            _content.sizeDelta = new Vector2(Width - 24f, contentHeight);
            _scrollMax = Math.Max(0f, contentHeight - ViewHeight);
        }

        // Shows the portrait captured for this model, if there is one: it is made the first time the model is previewed or applied.
        private void LoadThumbnail(CustomAvatarModel model, Image image)
        {
            string root = CustomAvatarLibrary.ThumbnailRoot;
            string id = model.Id;
            if (!_loading.Add(id)) return;
            ImageLoader.LoadSprite($"the thumbnail of '{id}'", () => CustomAvatarThumbnailCache.Read(root, id), sprite =>
            {
                _ = _loading.Remove(id);
                if (sprite == null) return;
                if (image == null || _root == null)
                {
                    UnityUi.DestroySprite(sprite);
                    return;
                }
                _sprites.Add(sprite);
                image.sprite = sprite;
                image.color = Color.white;
                image.enabled = true;
            });
        }

        // A portrait is written a frame or more after PREVIEW or APPLY asked for it. Reloading the tiles
        // here is what makes it appear without closing and reopening the list.
        private void RefreshThumbnails()
        {
            int version = CustomAvatarThumbnailCache.Version;
            if (version == _thumbnailVersion) return;
            _thumbnailVersion = version;
            string root = CustomAvatarLibrary.ThumbnailRoot;
            foreach (Row row in _rows)
            {
                if (row.Thumbnail == null || row.Model == null) continue;
                // Already showing a picture, or none was captured for this model.
                if (row.Thumbnail.sprite != null) continue;
                if (!CustomAvatarThumbnailCache.Exists(root, row.Model.Id)) continue;
                LoadThumbnail(row.Model, row.Thumbnail);
            }
        }

        internal void Update()
        {
            _preview?.Update(Time.unscaledDeltaTime);
            if (!IsOpen) return;
            RefreshThumbnails();
            // The list selects on touch and acts through the action buttons, so a hand
            // no longer applies an avatar by holding it.
            if (_hand == null) return;
            if (!_hand.enabled || !_hand.gameObject.activeInHierarchy)
            {
                Close();
                return;
            }
            if (!_pressed) MoveTouch();
            if (!_dragging) return;
            bool contact = false;
            foreach (Collider collider in Contacts(ReleaseMargin))
                if (collider.Pointer == _hand.Pointer) { contact = true; break; }
            if (contact) return;
            ResetTouch();
        }

        internal bool HasButton(ButtonCollider button) => _buttonIndices.ContainsKey(button.Pointer);
        internal void BeginTouch(ButtonCollider button)
        {
            if (!IsOpen || _hand != null || button.m_Hand == null) return;
            if (!_buttonIndices.TryGetValue(button.Pointer, out int touched)) return;
            _hand = button.m_Hand;
            _touched = touched;
            _lastPointerY = _hand.bounds.center.y;
            _dragging = false;
            _pressed = false;
            _selected = _touched;
            RefreshSelection();
        }

        // Returning false suppresses ButtonCollider's own press/animator handling for our buttons.
        internal bool UpdateButton()
        {
            if (!IsOpen) return false;
            if (_hand != null && !_pressed && _touched < _rows.Count) MoveTouch();
            return !_dragging;
        }

        internal void EndTouch(ButtonCollider button, Collider hand)
        {
            if (_dragging || _hand == null || hand == null || _hand.Pointer != hand.Pointer) return;
            if (!_buttonIndices.TryGetValue(button.Pointer, out int index) || index != _touched) return;
            _hand = null;
            _touched = -1;
            _pressed = false;
            RefreshSelection();
        }

        private void MoveTouch()
        {
            float y = _hand.bounds.center.y;
            float delta = y - _lastPointerY;
            _lastPointerY = y;
            // Scrolling is driven by world-space movement so it feels the same at any canvas scale.
            float scale = Math.Max(0.0001f, Math.Abs(_viewport.lossyScale.y));
            float scroll = Mathf.Clamp(_scroll + (delta / scale), 0f, _scrollMax);
            if (!Mathf.Approximately(scroll, _scroll))
            {
                _scroll = scroll;
                _content.anchoredPosition = new Vector2(0f, _scroll);
                UpdateHitboxes();
            }
            if (!_dragging && Mathf.Abs(delta / scale) > 6f)
            {
                _dragging = true;
                ReleaseButtons(false);
            }
        }

        private void ResetTouch()
        {
            _hand = null;
            _touched = -1;
            _dragging = false;
            _pressed = false;
            ReleaseButtons(true);
        }

        // Cancels any touch in progress on the list's buttons; touchActive false keeps them from starting new ones.
        private void ReleaseButtons(bool touchActive)
        {
            foreach (ButtonCollider button in _buttons)
            {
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

        private void UpdateHitboxes()
        {
            for (int i = 0; i < _hitboxes.Count; i++)
            {
                float top = i / Columns * PitchY;
                // A row is visible in the clipped viewport for the part of its height that has scrolled
                // into view; the hitbox covers only that part so touches outside are ignored.
                float start = Math.Max(0f, _scroll - top);
                float end = Math.Min(TileHeight, _scroll + ViewHeight - top);
                BoxCollider hitbox = _hitboxes[i];
                hitbox.enabled = end > start;
                if (!hitbox.enabled) continue;
                hitbox.center = new Vector3(0f, -start - ((end - start) * 0.5f), 0f);
                hitbox.size = new Vector3(TileWidth, end - start, TouchDepth * 2f / CanvasScale);
            }
        }

        private void Press(int index, Collider hand)
        {
            if (!IsOpen || _dragging || index != _touched) return;
            if (index < 0 || index >= _rows.Count) return;
            // Touching a tile only selects it and highlights it. PREVIEW shows the model beside the list
            // and APPLY saves the choice; nothing happens merely by touching a thumbnail.
            _selected = index;
            RefreshSelection();
        }

        // PREVIEW shows the model beside the list without changing the saved selection.
        private void PreviewSelected()
        {
            int index = _selected >= 0 ? _selected : SelectedRow();
            if (index >= 0) Preview(index);
        }

        // APPLY saves the highlighted model and closes the list.
        private void ApplySelected()
        {
            int index = _selected >= 0 ? _selected : SelectedRow();
            if (index < 0 || index >= _rows.Count)
            {
                if (_hint != null) _hint.SetText("Select an avatar first");
                return;
            }
            CustomAvatarModel model = _rows[index].Model;
            CustomAvatarSelection.Select(_slot, model.Id);
            // The first time this model is applied is one of the two moments its portrait is made.
            CustomAvatarCapture.Request(model);
            Plugin.L.LogInfo($"Custom avatar applied to {_slot}: '{model.DisplayName}'.");
            Close();
        }

        private void ClearSlot()
        {
            if (!IsOpen || (_slot != CustomAvatarSlot.Second && _slot != CustomAvatarSlot.Third)) return;
            CustomAvatarSelection.Select(_slot, "");
            Close();
        }

        // The row already assigned to this slot, used when APPLY is pressed without touching a tile.
        private int SelectedRow()
        {
            string selected = CustomAvatarSelection.IdFor(_slot);
            for (int i = 0; i < _rows.Count; i++)
                if (string.Equals(_rows[i].Model.Id, selected, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        private void Preview(int index)
        {
            if (index < 0 || index >= _rows.Count) return;
            CustomAvatarModel model = _rows[index].Model;
            if (model == null || !model.IsValid) return;
            try
            {
                _preview?.Dispose();
                // Offset in the panel's own space: the canvas is only 0.0006 units per pixel, so a
                // world-space offset would place the preview metres away.
                Vector3 position = _root.transform.TransformPoint(new Vector3((Width * 0.5f) + 160f, 0f, 0f));
                _preview = CustomAvatarPreview.Create(model, _holder.transform, position);
                // The first time this model is previewed is the other moment its portrait is made.
                CustomAvatarCapture.Request(model);
                Plugin.L.LogInfo($"Custom avatar preview: '{model.DisplayName}' at {position}.");
            }
            catch (Exception e)
            {
                Plugin.L.LogError("Custom avatar preview failed: " + e);
                _preview?.Dispose();
                _preview = null;
            }
        }

        private CustomAvatarPreview _preview;

        private void RefreshSelection()
        {
            string selected = CustomAvatarSelection.IdFor(_slot);
            for (int i = 0; i < _rows.Count; i++)
            {
                Row row = _rows[i];
                bool isSelected = string.Equals(row.Model.Id, selected, StringComparison.OrdinalIgnoreCase);
                // The highlighted row is what PREVIEW and APPLY act on; the saved one is marked green.
                row.Background.color = i == _selected ? new Color(0.55f, 0.95f, 1f, 1f)
                    : isSelected ? new Color(0.20f, 0.95f, 0.75f, 1f)
                    : new Color(0.08f, 0.16f, 0.20f, 1f);
                row.Label.color = Color.white;
            }
        }

        private Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Collider> Contacts(float margin)
        {
            Vector3 scale = _viewport.lossyScale;
            Vector3 halfSize = new((Width * Math.Abs(scale.x) * 0.5f) + margin,
                (ViewHeight * Math.Abs(scale.y) * 0.5f) + margin, TouchDepth + margin);
            return Physics.OverlapBox(_viewport.position, halfSize, _viewport.rotation, -1, QueryTriggerInteraction.Collide);
        }

        private RectTransform AddButton(TextMeshProUGUI font, Transform parent, string text, Vector2 position, Vector2 size, Action action)
        {
            RectTransform button = Rect("Btn_" + text, parent, size);
            button.anchoredPosition = position;
            Image image = button.gameObject.AddComponent<Image>();
            image.color = new Color(0.08f, 0.30f, 0.38f, 1f);
            image.raycastTarget = false;
            Label(font, button, "Label", size - new Vector2(6f, 6f), 16f).SetText(text);
            BoxCollider hitbox = button.gameObject.AddComponent<BoxCollider>();
            hitbox.isTrigger = true;
            hitbox.size = new Vector3(size.x, size.y, TouchDepth * 2f / CanvasScale);
            ButtonCollider collider = button.gameObject.AddComponent<ButtonCollider>();
            collider.TouchActive = true;
            collider.EnableTouchArea = false;
            collider.VibrationType = BInput.Vibration.UI_TOUCH;
            collider.onTouch = (Action<string, Collider>)((_, _) => action());
            return button;
        }

        // Anchors a child to its parent's top edge, so offsets are measured down from that edge no
        // matter where the parent's own pivot is.
        private static void Top(RectTransform rect, Vector2 offset)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = offset;
        }

        private static RectTransform Rect(string name, Transform parent, Vector2 size)
        {
            GameObject obj = new(name)
            {
                // Match the camera-visible layer the panel root uses.
                layer = 0
            };
            RectTransform rect = obj.AddComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.sizeDelta = size;
            return rect;
        }

        // Builds text from scratch using a font asset, instead of cloning a live scene label: cloned
        // objects die with their scene and were the reason the list failed to open after a scene change.
        private static TextMeshProUGUI Label(TextMeshProUGUI source, Transform parent, string name, Vector2 size, float fontSize)
        {
            GameObject obj = new(name) { layer = 0 };
            RectTransform rect = obj.AddComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = size;
            TextMeshProUGUI text = obj.AddComponent<TextMeshProUGUI>();
            TMP_FontAsset font = FontAsset(source);
            if (font != null) text.font = font;
            text.margin = Vector4.zero;
            text.alignment = TextAlignmentOptions.Center;
            text.enableAutoSizing = true;
            text.fontSizeMin = 6f;
            text.fontSizeMax = fontSize;
            text.fontSize = fontSize;
            text.color = Color.white;
            text.richText = false;
            text.raycastTarget = false;
            text.overflowMode = TextOverflowModes.Ellipsis;
            obj.SetActive(true);
            return text;
        }

        private static TMP_FontAsset FontAsset(TextMeshProUGUI source)
        {
            try
            {
                if (source != null && source.font != null) return source.font;
            }
            catch { }
            try { return TMP_Settings.defaultFontAsset; }
            catch { return null; }
        }

        public void Dispose()
        {
            _preview?.Dispose();
            _preview = null;
            foreach (Sprite sprite in _sprites) UnityUi.DestroySprite(sprite);
            _sprites.Clear();
            if (_root != null) UnityEngine.Object.Destroy(_root);
            if (_holder != null) UnityEngine.Object.Destroy(_holder);
        }
    }
}
