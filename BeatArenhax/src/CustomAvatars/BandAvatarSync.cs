using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace BeatArenhax.CustomAvatars
{
    // Keeps one custom rig per band slot beside the game's own animated character: finds the characters,
    // builds the rigs, hides the vanilla bodies and follows them every frame.
    internal static partial class CustomAvatarPatches
    {
        private const string MainVTuberName = "MainVTuber";

        // One live rig per band slot, keyed by the vanilla avatar it replaces, so scene changes rebuild.
        private static readonly Dictionary<CustomAvatarSlot, SpawnedAvatar> Spawned = [];

        // Failing rigs are not rebuilt on every sync tick; see AvatarBuildBackoff. Shared with the lobby
        // NPCs, which use their own keys (LobbyBandAvatars.BackoffKey).
        internal static readonly AvatarBuildBackoff Backoff = new();

        private static string StageKey(CustomAvatarSlot slot) => "stage:" + slot;

        // Records a rig failure for a slot and model: the first one is logged in full, the rest only at
        // debug level, and the slot is held back before the next attempt.
        internal static void RecordFailure(string key, string modelId, string what, Exception e)
        {
            bool first = Backoff.Fail(key, modelId, Time.realtimeSinceStartup, out float delay);
            if (!first)
            {
                Plugin.L.LogDebug($"{what} failed again ({e.GetType().Name}: {e.Message}); retrying in {delay:0} s.");
                return;
            }
            Plugin.L.LogError($"{what} failed; retrying in {delay:0} s, then less and less often " +
                $"(up to every {AvatarBuildBackoff.MaxDelaySeconds:0} s). Only this first failure is logged in full: {e}");
            for (Exception inner = e.InnerException; inner != null; inner = inner.InnerException)
                Plugin.L.LogError("  caused by: " + inner.GetType().Name + ": " + inner.Message
                    + "\n" + inner.StackTrace);
        }

        // Finds the live band characters in the current scene and attaches a custom rig beside each
        // slot that has one selected. The vanilla avatar keeps animating the performance; the custom
        // model mirrors it and the original renderers are hidden.
        // Everywhere except the boot scenes. TitleScene is excluded on purpose: that is where the "check
        // your surroundings" caution is shown, with different lighting, and the custom model looked wrong
        // there. The scenes are excluded rather than listed because performances run in an instrument
        // specific scene (DrumGameScene, ...) whose name must not need to be known in advance.
        private static bool InAvatarScene()
        {
            try
            {
                return UnityEngine.SceneManagement.SceneManager.GetActiveScene().name
                    is not ("StartUpScene" or "TransitionScene" or "TitleScene" or "");
            }
            catch { return false; }
        }

        private static void ClearSpawned()
        {
            foreach (SpawnedAvatar spawned in Spawned.Values) spawned.Destroy();
            Spawned.Clear();
        }

        private static void SyncBandAvatars()
        {
            if (CustomAvatarLibrary.Root == null) return;
            // The caution/boot scene renders models with different lighting and texture handling, and
            // nothing there is the player's avatar yet, so custom models are not spawned until the lobby.
            if (!InAvatarScene())
            {
                if (Spawned.Count > 0) ClearSpawned();
                return;
            }
            List<Character> characters = FindCharacters();
            int members = characters.Count(character => !character.Initialize.isPlayer);

            // The lobby has only the player's own body (the one driving the VR rig). It is mirrored too,
            // and the game's body is hidden, so a custom avatar is visible in the lobby and in mirrors.
            if (members == 0)
            {
                Character player = characters.FirstOrDefault(character => character.Initialize.isPlayer);
                if (player == null)
                {
                    if (Spawned.Count > 0) ResetScene();
                    return;
                }
                ApplySlot(CustomAvatarSlot.Player, [player]);
                return;
            }

            ApplySlot(CustomAvatarSlot.Player, characters);
            ApplySlot(CustomAvatarSlot.Second, characters);
            ApplySlot(CustomAvatarSlot.Third, characters);
        }

        private sealed class Character
        {
            internal AvatarInitialize Initialize;
            internal AvatarSet Set;
            internal Transform Root;
        }

        // Band members are tagged "Member" and the player "Player"; each carries an AvatarInitialize
        // (player flag, play type) and an AvatarSet (the rig to mirror). Reading the tags is what the
        // game itself uses, and it does not depend on scene or component scan timing.
        private static List<Character> FindCharacters()
        {
            List<Character> characters = [];
            foreach (GameObject go in Tagged("Player"))
            {
                AvatarInitialize initialize = go.GetComponentInChildren<AvatarInitialize>(true);
                AvatarSet set = go.GetComponentInChildren<AvatarSet>(true);
                if (initialize != null) characters.Add(new Character { Initialize = initialize, Set = set, Root = initialize.transform });
            }
            foreach (GameObject go in Tagged("Member"))
            {
                AvatarInitialize initialize = go.GetComponentInChildren<AvatarInitialize>(true);
                AvatarSet set = go.GetComponentInChildren<AvatarSet>(true);
                if (initialize != null) characters.Add(new Character { Initialize = initialize, Set = set, Root = initialize.transform });
            }
            return characters;
        }

        private static GameObject[] Tagged(string tag)
        {
            try
            {
                GameObject[] found = GameObject.FindGameObjectsWithTag(tag);
                return found ?? [];
            }
            catch { return []; }
        }

        private static void ApplySlot(CustomAvatarSlot slot, List<Character> characters)
        {
            CustomAvatarModel model = CustomAvatarSelection.ModelFor(slot);
            bool wanted = model != null && model.IsValid;
            string key = StageKey(slot);

            // Resolve the vanilla character this slot belongs to; without one the model cannot be
            // posed, so a slot with no band member stays empty.
            Character source = wanted ? SlotCharacter(characters, slot) : null;

            // The NPC prefab root (NPCAvatarGuitar) holds "MainVTuber", the actual rig the animator
            // drives; the player root (PlayerAvatarDrum) does the same. Mirror that one.
            Transform sourceRoot = source?.Root;
            Transform poseSource = sourceRoot != null ? sourceRoot.Find(MainVTuberName) : null;
            if (poseSource == null) poseSource = sourceRoot;

            // The game fills its own avatar in asynchronously on the first lobby load, and replaces it
            // when the player changes instrument (see CustomAvatarPoseDriver.SourceRigPresent). Spawning
            // against the empty root would capture an empty bone map for good - the body then stays in
            // the pose it was imported in and the fingers never fold, while the arms and head still move
            // because those come from the VR anchors instead. So nothing is built, and no working rig is
            // torn down, until the character's own bones are there; the next sync tick tries again.
            bool ready = wanted && CustomAvatarPoseDriver.SourceRigPresent(poseSource);

            if (Spawned.TryGetValue(slot, out SpawnedAvatar existing))
            {
                // Keeping the old rig while a replacement loads avoids the model blinking out; a slot
                // that is no longer wanted is dropped straight away.
                bool stale = false;
                Exception failure = null;
                if (existing != null && wanted) stale = existing.IsStale(out failure);
                bool keep = existing != null && wanted && (!stale || !ready);
                if (keep)
                {
                    existing.Refresh();
                    // The rig has survived a whole sync interval, so its build counts as good.
                    if (!stale) Backoff.Succeed(key);
                    return;
                }
                // A stale check that threw is a failure of this model, like a throwing build.
                if (failure != null && existing != null)
                    RecordFailure(key, existing.ModelId, $"Checking the custom avatar for {slot}", failure);
                existing?.Destroy();
                _ = Spawned.Remove(slot);
            }

            if (!ready) return;
            // A model that just failed is held back for a while instead of being rebuilt every tick.
            if (!Backoff.MayTry(key, model.Id, Time.realtimeSinceStartup)) return;

            CustomAvatarRig rig = null;
            VanillaArms arms = null;
            Transform eye = null;
            try
            {
                Transform parent = sourceRoot.parent != null ? sourceRoot.parent : sourceRoot;
                rig = CustomAvatarRig.Build(model, parent, "BeatArenhax_CustomAvatar_" + slot);
                // The player's body hangs under the VR rig; a band member sits directly in the stage
                // hierarchy. Duplicate whichever it is so the follow update can work in local space.
                rig.Root.transform.SetParent(poseSource.parent, false);
                rig.SetPositionAndRotation(poseSource.position, poseSource.rotation * rig.Facing);
                CustomAvatarPoseDriver driver = new();
                driver.Configure(rig.Bones, rig.BoneRotations, poseSource, rig.Root.transform, rig.HeadSkeletons,
                    slot == CustomAvatarSlot.Player ? source.Set : null);
                GameObject player = slot == CustomAvatarSlot.Player ? GameObject.FindWithTag("Player") : null;
                if (slot == CustomAvatarSlot.Player)
                {
                    // Hand/head targets come from the VR rig itself, not from the game's bones: in the
                    // lobby those bones are not driven, so only the anchors reflect the controllers.
                    Transform tracking = player != null ? player.transform.Find("OVRCameraRig/TrackingSpace") : null;
                    eye = UnityUi.FindCenterEye();
                    Transform left = tracking != null ? tracking.Find("LeftHandAnchor") : null;
                    Transform right = tracking != null ? tracking.Find("RightHandAnchor") : null;
                    // The hand anchors are the controllers; their "Target" children add the palm offset.
                    left = left != null && left.Find("LeftHandTarget") != null ? left.Find("LeftHandTarget") : left;
                    right = right != null && right.Find("RightHandTarget") != null ? right.Find("RightHandTarget") : right;
                    driver.TrackPlayerAnchors(eye, left, right);
                    // The player's vanilla body is lowered onto the drum seat by its own VRIK, and the
                    // seated camera sits inside the custom model's belly without this offset. Follow the
                    // source pelvis so the custom body crouches by the same amount; in the lobby the
                    // vanilla pelvis stays at its bind-pose height, so the delta is zero there.
                    driver.FollowSourcePelvis();
                }
                // A model whose skin stops at the wrist gets the game's own hand drawn on each
                // controller, so the player can still aim at menus. Only the player's own body needs it:
                // a band member's hands touch nothing. Nothing in the vanilla character is moved - see
                // VanillaArms for why that matters.
                if (slot == CustomAvatarSlot.Player && !rig.HasHands)
                {
                    arms = new VanillaArms();
                    if (!arms.Build(poseSource, player != null ? player.transform : null))
                    {
                        // A build that stopped part-way may already own a baked mesh or one hand.
                        arms.Release();
                        arms = null;
                    }
                }
                Spawned[slot] = new SpawnedAvatar
                {
                    Slot = slot,
                    ModelId = model.Id,
                    Rig = rig,
                    Driver = driver,
                    Follow = poseSource,
                    Vanilla = new VanillaBody(source.Root),
                    SourceRoot = source.Root,
                    PoseRoot = poseSource,
                    Eye = eye,
                    Arms = arms,
                };
                if (slot == CustomAvatarSlot.Player) rig.PrepareFirstPerson();
                Plugin.L.LogInfo($"Custom avatar applied to {slot}: '{model.DisplayName}' (vanilla {sourceRoot.name}, play type {(source.Initialize != null ? source.Initialize.playType.ToString() : "unknown")}).");
            }
            catch (Exception e)
            {
                // The spawned entry (if it got that far) owns the rig; otherwise destroy it here.
                if (Spawned.TryGetValue(slot, out SpawnedAvatar spawnedPartly) && spawnedPartly.Rig == rig)
                {
                    spawnedPartly.Destroy();
                    _ = Spawned.Remove(slot);
                }
                else
                {
                    arms?.Release();
                    rig?.Destroy();
                }
                RecordFailure(key, model.Id, $"Applying the custom avatar to {slot}", e);
            }
        }

        private static Character SlotCharacter(List<Character> characters, CustomAvatarSlot slot)
        {
            // The song panel shows one plate per playable slot, and the one matching your own play type
            // is you. The other two, in the same left-to-right order as the plates, are the band
            // members the custom avatars replace.
            PlayType mine = PlayType.Drum;
            foreach (Character character in characters)
                if (character.Initialize.isPlayer) mine = character.Initialize.playType;
            if (slot == CustomAvatarSlot.Player)
            {
                foreach (Character character in characters)
                    if (character.Initialize.isPlayer) return character;
                GameObject tagged = GameObject.FindWithTag("Player");
                return tagged == null ? null : new Character { Root = tagged.transform };
            }

            PlayType[] panelOrder = [PlayType.Guitar, PlayType.Drum, PlayType.Keyboard];
            Character first = null, second = null;
            foreach (PlayType type in panelOrder)
            {
                if (type == mine) continue;
                foreach (Character character in characters)
                {
                    if (character.Initialize.isPlayer || character.Initialize.playType != type) continue;
                    if (first == null) first = character;
                    else second ??= character;
                    break;
                }
            }
            // The panel names only guitar/drum/keyboard, but a drum song's band is guitar and bass.
            // Fill any empty slot with whichever band members are left.
            foreach (Character character in characters)
            {
                if (character.Initialize.isPlayer || first == character || second == character) continue;
                if (first == null) first = character;
                else if (second == null) second = character;
                else break;
            }
            return slot == CustomAvatarSlot.Second ? first : second;
        }

        // VRIK solves after the plugin's LateUpdate; copy the player's final body and leg pose here.
        internal static void UpdateSolver_Post(RootMotion.FinalIK.VRIK __instance)
        {
            if (!Spawned.TryGetValue(CustomAvatarSlot.Player, out SpawnedAvatar player)) return;
            try
            {
                if (player.Rig?.Root == null || player.SourceRoot == null || __instance == null) return;
                Transform solved = __instance.transform;
                if (solved == null || (solved != player.SourceRoot && !solved.IsChildOf(player.SourceRoot))) return;
                player.PoseAfterVrikSolve();
            }
            catch (Exception e) { ErrorLog.Throttled("Custom avatar post-VRIK pose", e); }
        }

        private sealed class SpawnedAvatar
        {
            internal CustomAvatarSlot Slot;
            internal string ModelId;
            internal CustomAvatarRig Rig;
            internal CustomAvatarPoseDriver Driver;
            internal Transform Follow;
            internal VanillaBody Vanilla;
            internal Transform SourceRoot;
            internal Transform PoseRoot;
            // The tracked VR eye, for the player slot only. Null for a band member, whose head is never
            // the one the player is looking out of.
            internal Transform Eye;
            // The Camera on the eye anchor, looked up once (see IsPlayerEyeCamera).
            internal Camera EyeCamera;
            internal bool EyeCameraResolved;
            // The game's own arm drawn over a model that has no hands of its own (see VanillaArms). Null
            // whenever the model draws its own hands, which is the normal case.
            internal VanillaArms Arms;

            // A fallen rig, or one whose captured bones belong to a hierarchy the game has since replaced
            // or has since grown further (see CustomAvatarPoseDriver.IsStaleFor), is torn down so the
            // next sync tick spawns a fresh one. Keeping it would leave the model frozen with a pose
            // copied from destroyed bones, or with rigid hands. 'failure' is set when the check itself
            // threw, which the caller treats as a failure of the model rather than a normal replacement.
            internal bool IsStale(out Exception failure)
            {
                failure = null;
                return Rig?.Root == null || Driver == null || Driver.IsStaleFor(PoseRoot, out failure);
            }

            internal void Refresh()
            {
                // The hierarchy can be rebuilt by the game between songs; a destroyed rig is replaced
                // by the next ApplySlot call instead of being kept.
                if (Rig?.Root == null) Destroy();
            }

            // Re-poses after the vanilla player body's VRIK has solved (see CustomAvatarPatches.
            // UpdateSolver_Post). The root follow runs again because the solved pelvis has moved the
            // whole vanilla hierarchy the rig is placed against; skipping it would leave the custom
            // model one root-follow behind the body it is replacing.
            internal void PoseAfterVrikSolve()
            {
                Rig.Follow(Follow);
                Driver?.Apply();
                Arms?.Apply();
            }

            internal void Update()
            {
                if (Rig?.Root == null) return;
                try
                {
                    Vanilla?.Update();
                    Rig.Follow(Follow);
                    Driver?.Apply();
                    // After the rig, so the borrowed vanilla wrist lands on the custom one.
                    Arms?.Apply();
                }
                catch (Exception e)
                {
                    // Reported once per slot and model; the next sync tick sees the missing driver and
                    // rebuilds the rig once the backoff allows it.
                    if (Driver != null) RecordFailure(StageKey(Slot), ModelId, $"Custom avatar pose update for {Slot}", e);
                    Driver = null;
                }
            }

            internal void Destroy()
            {
                Arms?.Release();
                Arms = null;
                Rig?.Destroy();
                Rig = null;
                Driver = null;
                Vanilla?.Restore();
                Vanilla = null;
            }
        }
    }
}
