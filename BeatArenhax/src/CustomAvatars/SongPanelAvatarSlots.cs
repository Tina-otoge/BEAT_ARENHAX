using System;
using System.Collections.Generic;
using BeatArenhax.Images;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace BeatArenhax.CustomAvatars
{
    // Uses the song panel's existing spare player plates. In FREE mode the denmoku already draws a
    // plate for every playable slot; the two that are not you appear as empty "+" slots (the guitar
    // and bass players). This decorates those plates instead of adding new ones, and a touch on
    // either opens the custom avatar picker for that band member.
    internal sealed class SongPanelAvatarSlots : IDisposable
    {
        private const string WindowName = "PL_Win";
        private const string ThumbnailName = "PL_Thumbnail";
        // The plates sit under the denmoku canvas, which is scaled so 1 local unit is 1 mm. The touch
        // volume is one centimetre either side of the plate (2 cm total, the same convention the folder
        // picker and avatar picker use): thick enough that hand-tracking jitter does not miss, shallow
        // enough that the press happens at the panel. Vanilla's own plate collider is only 1 mm thick.
        private const float TouchHalfDepthMeters = 0.01f;
        private static readonly string[] OrderedPlates = ["PL_Guitar", "PL_Drum", "PL_Keyboard"];

        private sealed class Plate
        {
            internal CustomAvatarSlot Slot;
            // Set for your own plate. It is the one vanilla draws a picture on, so ours only replaces that
            // picture while this slot has a custom avatar; the vanilla portrait is remembered to restore it.
            internal bool IsPlayerPlate;
            internal GameObject Root;
            internal Image Thumbnail;
            internal TextMeshProUGUI Label;
            internal Transform Plus;
            internal ButtonCollider Button;
            internal BoxCollider Box;
            internal bool BoxWasEnabled;
            internal bool BoxCreated;
            internal Vector3 BoxOriginalCenter;
            internal Vector3 BoxOriginalSize;
            internal string PortraitId;
            internal Sprite Sprite;
            internal Sprite OriginalSprite;
            // The game's own avatar portrait, which our picture replaces while a custom avatar is set.
            internal Sprite VanillaSprite;
            internal Color OriginalColor;
        }

        private readonly MusicInfoPlate _plate;
        private readonly List<Plate> _plates = [];
        private readonly List<GameObject> _created = [];
        private float _nextRefresh;
        private int _thumbnailVersion;

        internal static SongPanelAvatarSlots Create(MusicInfoPlate plate) => new(plate);

        private SongPanelAvatarSlots(MusicInfoPlate plate)
        {
            _plate = plate;
            try
            {
                Transform window = UnityUi.FindDeep(plate.m_Menu != null ? plate.m_Menu.transform : plate.transform, WindowName);
                if (window == null) throw new InvalidOperationException("The song panel's player window was not found.");
                Attach(window);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        // Vanilla draws one plate per playable slot. Two are always the other band members; picking by
        // their play type keeps the assignment stable across songs.
        private void Attach(Transform window)
        {
            List<(string Name, Transform Transform)> found = [];
            foreach (string name in OrderedPlates)
            {
                Transform child = window.Find(name);
                if (child != null) found.Add((name, child));
            }
            if (found.Count < 2) throw new InvalidOperationException("The song panel has fewer than two band plates.");

            // Vanilla draws one plate per playable slot. The plate matching your own play type is you
            // (it keeps its instrument icon); the other two are the band members you can substitute.
            // The plates run left to right, but Third is the character on the left of the stage and
            // Second the one on the right, so the list is consumed in reverse of panel order.
            PlayType mine = PlayType.Drum;
            try { mine = PlayerInfoManager.GetInstance()?.CurrentPlayType ?? PlayType.Drum; } catch { }
            string minePlate = mine switch
            {
                PlayType.Guitar => "PL_Guitar",
                PlayType.Drum => "PL_Drum",
                _ => "PL_Keyboard",
            };

            List<(string Name, Transform Transform)> band = [];
            foreach ((string name, Transform transform) in found)
                if (!string.Equals(name, minePlate, StringComparison.Ordinal)) band.Add((name, transform));
            if (band.Count < 2)
                foreach ((string name, Transform transform) in found)
                    if (band.Count < 2 && !Contains(band, transform)) band.Add((name, transform));

            // Panel order is left-to-right; the stage's left-hand player is Third.
            // The plate for your own play type is you, and opens the picker for your own avatar. Vanilla manages that plate's
            // collider and switches it off, so the touch target is a child object.
            if (window.Find(minePlate) is Transform minePlateTransform)
                _plates.Add(AddOwnPlateShortcut(minePlateTransform));

            CustomAvatarSlot[] slots = [CustomAvatarSlot.Third, CustomAvatarSlot.Second];
            for (int i = 0; i < slots.Length && i < band.Count; i++)
                _plates.Add(Decorate(band[i].Name, band[i].Transform, slots[i]));
        }

        private static bool Contains(List<(string Name, Transform Transform)> list, Transform transform)
        {
            foreach ((_, Transform candidate) in list)
                if (candidate == transform) return true;
            return false;
        }

        private Plate Decorate(string name, Transform plateRoot, CustomAvatarSlot slot)
        {
            Transform thumbnailTransform = plateRoot.Find(ThumbnailName);
            Image thumbnail = thumbnailTransform != null ? thumbnailTransform.GetComponent<Image>() : null;
            if (thumbnail == null) throw new InvalidOperationException("Player plate '" + name + "' has no thumbnail.");

            // Hide the vanilla instrument icons so the slot reads as a substitute player.
            foreach (string icon in new[] { "PL_Icon", "PL_Icon2" })
            {
                Transform iconTransform = plateRoot.Find(icon);
                if (iconTransform != null) iconTransform.gameObject.SetActive(false);
            }

            TextMeshProUGUI label = ReplaceLabel(plateRoot, "Player");

            // The empty plate already shows a "+"; keep it and add our own only when it is missing so the
            // visual matches the other spare slot.
            Transform plus = null;
            for (int i = 0; i < thumbnail.transform.childCount; i++)
            {
                Transform child = thumbnail.transform.GetChild(i);
                if (!child.name.Contains("plus", StringComparison.OrdinalIgnoreCase)) continue;
                plus = child;
                break;
            }

            Plate plate = SizeTouchTarget(plateRoot, thumbnail);
            plate.Slot = slot;
            plate.Label = label;
            plate.Plus = plus;
            // Vanilla plates fire onTouchID into the panel's own slot selection, which is what showed
            // "No valid play data found". Route the press to the picker instead.
            SetTouchHandler(plate, (_, _) => Open(slot));
            return plate;
        }

        // Your own plate (the one matching your play type) keeps its instrument icon and name, and gains
        // a touch target that opens the picker for your own avatar.
        // The plate's own collider is managed by vanilla, which deliberately switches it off and re-applies
        // that on every refresh, so the shortcut is a child GameObject with its own collider and
        // ButtonCollider; vanilla only ever looks at the plate's own collider.
        // Its picture is also the one place the panel draws your own face, so a custom avatar for your slot
        // replaces that portrait - vanilla keeps rewriting it, so the swap is re-applied on every write.
        private Plate AddOwnPlateShortcut(Transform plateRoot)
        {
            Transform thumbnailTransform = plateRoot.Find(ThumbnailName);
            Image thumbnail = thumbnailTransform != null ? thumbnailTransform.GetComponent<Image>() : null;
            if (thumbnail == null) throw new InvalidOperationException("Your own player plate has no thumbnail.");

            GameObject hitbox = new(ShortcutName);
            hitbox.transform.SetParent(plateRoot, false);
            _created.Add(hitbox);

            // The child is a bare transform under the plate; the collider is sized in the plate's local
            // units, which the canvas makes millimetres.
            RectTransform thumbRect = thumbnail.rectTransform;
            float unitScale = Mathf.Max(0.0001f, Mathf.Abs(plateRoot.lossyScale.z));
            BoxCollider box = hitbox.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.center = plateRoot.InverseTransformPoint(thumbRect.position);
            box.size = new Vector3(thumbRect.rect.width * 0.9f, thumbRect.rect.height * 0.9f,
                TouchHalfDepthMeters * 2f / unitScale);

            ButtonCollider button = hitbox.AddComponent<ButtonCollider>();
            button.TouchActive = true;
            button.EnableTouchArea = false;
            button.onTouch = null;
            button.onTouchID = (Action<int, Collider>)((_, _) => Open(CustomAvatarSlot.Player));

            return new Plate
            {
                IsPlayerPlate = true,
                Slot = CustomAvatarSlot.Player,
                Root = plateRoot.gameObject,
                Thumbnail = thumbnail,
                Button = button,
                Box = box,
                OriginalSprite = thumbnail.sprite,
                VanillaSprite = thumbnail.sprite,
                OriginalColor = thumbnail.color,
            };
        }

        private const string ShortcutName = "BeatArenhax_OwnPlateShortcut";

        // Replaces the plate's localised caption with our own text. The localiser is switched off or it
        // would overwrite the caption on the next language refresh.
        private static TextMeshProUGUI ReplaceLabel(Transform plateRoot, string caption)
        {
            Transform name = plateRoot.Find("PL_Txt_Name");
            TextMeshProUGUI text = name != null ? name.GetComponent<TextMeshProUGUI>() : null;
            if (text == null) return null;
            UnityUi.MuteLocalizer(text.GetComponent<Bvr.TamamoText>());
            text.raycastTarget = false;
            text.SetText(caption);
            return text;
        }

        private static void SetTouchHandler(Plate plate, Action<int, Collider> handler)
        {
            plate.BoxWasEnabled = plate.Box.enabled;
            plate.Button.TouchActive = true;
            plate.Button.EnableTouchArea = false;
            plate.Button.onTouch = null;
            plate.Button.onTouchID = handler;
        }

        // Turns the plate's own collider into the touch target. The depth has to be converted from
        // metres into the plate's local units (the denmoku canvas is scaled 0.001, so one local unit is
        // a millimetre); using a raw pixel count here produced a trigger volume tens of metres deep,
        // which fired while the hand was still far away.
        private static Plate SizeTouchTarget(Transform plateRoot, Image thumbnail)
        {
            ButtonCollider button = plateRoot.GetComponent<ButtonCollider>();
            BoxCollider box = plateRoot.GetComponent<BoxCollider>();
            bool boxCreated = box == null;
            if (button == null) button = plateRoot.gameObject.AddComponent<ButtonCollider>();
            if (boxCreated) box = plateRoot.gameObject.AddComponent<BoxCollider>();
            // Captured before the touch target overwrites them so Dispose can hand the prefab back as
            // it was; the panel object is shared by the whole scene.
            Vector3 originalCenter = box.center;
            Vector3 originalSize = box.size;
            bool wasEnabled = box.enabled;

            RectTransform thumbRect = thumbnail.rectTransform;
            float unitScale = Mathf.Max(0.0001f, Mathf.Abs(plateRoot.lossyScale.z));
            box.isTrigger = true;
            box.center = plateRoot.InverseTransformPoint(thumbRect.position);
            box.size = new Vector3(thumbRect.rect.width * 0.9f, thumbRect.rect.height * 0.9f,
                TouchHalfDepthMeters * 2f / unitScale);

            return new Plate
            {
                Root = plateRoot.gameObject,
                Thumbnail = thumbnail,
                Button = button,
                Box = box,
                BoxWasEnabled = wasEnabled,
                BoxCreated = boxCreated,
                BoxOriginalCenter = originalCenter,
                BoxOriginalSize = originalSize,
                OriginalSprite = thumbnail.sprite,
                OriginalColor = thumbnail.color,
            };
        }

        private void Open(CustomAvatarSlot slot)
        {
            try
            {
                // The picker is placed from the song panel's own rect, never from where the player is
                // looking: it opens just right of the denmoku's body, angled back towards the player.
                RectTransform panel = PanelBody();
                if (panel == null) throw new InvalidOperationException("The song panel's body rect was not found.");
                _ = CustomAvatarPatches.OpenBesidePanel(slot, panel);
                Plugin.L.LogInfo($"Song panel: opened the custom avatar picker for {slot}.");
            }
            catch (Exception e) { Plugin.L.LogError("Opening the song panel avatar picker failed: " + e); }
        }

        // The denmoku's visible body, not its canvas: the canvas is 800x600 px, mostly empty space around
        // the 440x570 px plate the player actually sees, so measuring against it would put the picker a
        // long way off the panel. Denmoku_Win_base is that back plate; Image_Disabled is its disabled
        // twin, which shares the same rect and is the fallback if the base image is ever absent.
        private static readonly string[] PanelBodyPaths = ["Canvas/Denmoku_Win_base", "Canvas/Image_Disabled"];

        private RectTransform PanelBody()
        {
            foreach (GameObject root in new[] { _plate.m_Menu, _plate.m_MenuParentObject, _plate.gameObject })
            {
                if (root == null) continue;
                foreach (string path in PanelBodyPaths)
                {
                    Transform found = root.transform.Find(path);
                    if (found == null) continue;
                    RectTransform rect = found.GetComponent<RectTransform>();
                    if (rect != null) return rect;
                }
            }
            return null;
        }

        internal void Update()
        {
            if (Time.realtimeSinceStartup < _nextRefresh) return;
            _nextRefresh = Time.realtimeSinceStartup + 0.5f;
            Refresh();
        }

        // Called right after the game has rewritten every plate's picture from its own avatar data, so
        // the custom portraits go back before the frame is drawn instead of up to half a second later.
        internal void RefreshNow()
        {
            _nextRefresh = Time.realtimeSinceStartup + 0.5f;
            Refresh();
        }

        private void Refresh()
        {
            bool portraitWritten = CustomAvatarThumbnailCache.Version != _thumbnailVersion;
            _thumbnailVersion = CustomAvatarThumbnailCache.Version;
            foreach (Plate plate in _plates)
            {
                if (plate.Root == null) continue;
                RefreshPlate(plate, portraitWritten);
            }
        }

        private void RefreshPlate(Plate plate, bool portraitWritten)
        {
            CustomAvatarModel model = CustomAvatarSelection.ModelFor(plate.Slot);
            if (plate.Plus != null) plate.Plus.gameObject.SetActive(model == null);
            // Taken before anything of ours is drawn, so the game's own portrait is what gets remembered
            // when it replaces the picture (a new avatar, or a panel refresh).
            if (plate.IsPlayerPlate) CaptureVanillaPortrait(plate);

            if (model == null)
            {
                // Only a plate we had drawn on needs the game's own picture put back; otherwise the
                // game's own write is left exactly as it is.
                bool wasOurs = plate.IsPlayerPlate && plate.Sprite != null;
                ReleasePortrait(plate);
                if (plate.IsPlayerPlate)
                {
                    if (wasOurs) RestoreVanillaPortrait(plate);
                }
                else
                {
                    SetSprite(plate, null);
                    if (plate.Label != null) plate.Label.SetText("Player");
                }
                return;
            }

            // The band plates are named after the model that replaces the member. Your own plate keeps the
            // game's own caption: it is still you, and that caption is the player name.
            if (plate.Label != null && !plate.IsPlayerPlate) plate.Label.SetText(model.DisplayName);
            // The plate shows the portrait captured from the model. Your own plate keeps the game's own
            // portrait until ours exists, so a slot whose model has no picture yet is not left blank.
            bool sameModel = string.Equals(plate.PortraitId, model.Id, StringComparison.OrdinalIgnoreCase);
            if (!sameModel || (portraitWritten && plate.Sprite == null)) LoadThumbnail(plate, model);
            else ShowCustomPortrait(plate);
        }

        // Remembers the picture the game drew on your plate, so it can be put back when the slot is
        // cleared. Read before anything of ours is drawn on that frame.
        private void CaptureVanillaPortrait(Plate plate)
        {
            if (plate.Thumbnail == null) return;
            Sprite current = plate.Thumbnail.sprite;
            // Our own portrait is not the game's; only a different sprite is worth remembering.
            if (current == null || current == plate.VanillaSprite || current == plate.Sprite) return;
            plate.VanillaSprite = current;
        }

        private void RestoreVanillaPortrait(Plate plate)
        {
            if (plate.Thumbnail == null) return;
            // OriginalSprite is the plate's own prefab image, used only if the game never assigned one,
            // so the compartment is never left blank.
            Sprite vanilla = plate.VanillaSprite != null ? plate.VanillaSprite : plate.OriginalSprite;
            plate.Thumbnail.enabled = vanilla != null;
            plate.Thumbnail.sprite = vanilla;
            plate.Thumbnail.color = plate.OriginalColor;
        }

        // Puts the model's captured portrait back on the plate after the game or a slot change moved it.
        private static void ShowCustomPortrait(Plate plate)
        {
            if (plate.Sprite == null || plate.Thumbnail == null) return;
            if (plate.Thumbnail.enabled && plate.Thumbnail.sprite == plate.Sprite) return;
            plate.Thumbnail.enabled = true;
            plate.Thumbnail.sprite = plate.Sprite;
            plate.Thumbnail.color = Color.white;
        }

        private void LoadThumbnail(Plate plate, CustomAvatarModel model)
        {
            string id = model.Id;
            string root = CustomAvatarLibrary.ThumbnailRoot;
            plate.PortraitId = id;
            ImageLoader.LoadSprite($"the thumbnail of '{id}'", () => CustomAvatarThumbnailCache.Read(root, id), sprite =>
            {
                // The panel was closed, or another model was assigned in the meantime.
                if (plate.Root == null || plate.Thumbnail == null
                    || !string.Equals(plate.PortraitId, id, StringComparison.OrdinalIgnoreCase))
                {
                    UnityUi.DestroySprite(sprite);
                    return;
                }
                // Without a picture the plate stays marked as this model, so one captured later is picked up.
                DestroySprite(plate);
                plate.Sprite = sprite;
                ShowPortrait(plate, sprite);
            });
        }

        // An assigned band slot shows its portrait, or nothing at all until one has been captured. Your
        // own plate has the game's own portrait underneath and keeps it until ours exists.
        private void ShowPortrait(Plate plate, Sprite sprite)
        {
            if (plate.Thumbnail == null) return;
            if (sprite == null && plate.IsPlayerPlate)
            {
                RestoreVanillaPortrait(plate);
                return;
            }
            plate.Thumbnail.enabled = sprite != null;
            plate.Thumbnail.sprite = sprite;
            plate.Thumbnail.color = Color.white;
        }

        private void ReleasePortrait(Plate plate)
        {
            plate.PortraitId = null;
            DestroySprite(plate);
            if (plate.Thumbnail != null) plate.Thumbnail.enabled = true;
        }

        private static void DestroySprite(Plate plate)
        {
            if (plate.Sprite == null) return;
            UnityUi.DestroySprite(plate.Sprite);
            plate.Sprite = null;
        }

        private void SetSprite(Plate plate, Sprite sprite)
        {
            if (plate.Thumbnail == null) return;
            // Null restores the vanilla plate's own "+" image rather than blanking the compartment.
            plate.Thumbnail.sprite = sprite != null ? sprite : plate.OriginalSprite;
            plate.Thumbnail.color = sprite != null ? Color.white : plate.OriginalColor;
        }

        // Restores the vanilla plate look, because the panel object is shared by the whole scene.
        public void Dispose()
        {
            foreach (Plate plate in _plates)
            {
                if (plate.Root == null) continue;
                try
                {
                    // Your own plate is only borrowed: vanilla owns its picture and collider, so ours is
                    // dropped and the game's own portrait put back. The child hitbox goes with _created.
                    if (plate.IsPlayerPlate)
                    {
                        DestroySprite(plate);
                        RestoreVanillaPortrait(plate);
                        continue;
                    }
                    if (plate.Thumbnail != null) plate.Thumbnail.enabled = true;
                    DestroySprite(plate);
                    SetSprite(plate, null);
                    if (plate.Button != null) { plate.Button.onTouch = null; plate.Button.onTouchID = null; }
                    if (plate.Box != null)
                    {
                        if (plate.BoxCreated)
                        {
                            UnityEngine.Object.Destroy(plate.Box);
                            plate.Box = null;
                        }
                        else
                        {
                            plate.Box.center = plate.BoxOriginalCenter;
                            plate.Box.size = plate.BoxOriginalSize;
                            plate.Box.enabled = plate.BoxWasEnabled;
                        }
                    }
                    if (plate.Plus != null) plate.Plus.gameObject.SetActive(true);
                }
                catch { }
            }
            _plates.Clear();
            foreach (GameObject created in _created)
                if (created != null) UnityEngine.Object.Destroy(created);
            _created.Clear();
        }
    }
}
