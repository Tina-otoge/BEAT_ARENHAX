using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BeatArenhax.CustomAvatars
{
    // Puts the band's custom avatars into the lobby as NPCs.
    //
    // The band members you just played with are visible in the lobby because the game's own
    // Bvr.HomeNpcController resurrects them: one NPC per replay entry, placed on the lobby's NpcPos
    // markers (the first four are the sitting places), given the male or female idle animator and driven
    // through the NpcInfo state machine, which is what makes them sit on couches and lean on walls.
    //
    // This reuses that machinery rather than placing models by hand: an NPC the game already made is
    // adopted when one is free, and otherwise exactly the NPC the game would have made is built through
    // HomeAvatarBuilder.CreateHomeNPC and registered with HomeNpcController.SetupNpc. The custom rig then
    // mirrors that NPC's animated bones and the vanilla body is hidden - the same approach the stage uses
    // for the band (see CustomAvatarPatches.ApplySlot).
    //
    // Two things are deliberately not mirrored. The NPC state machine also fades a body out and back in on
    // a timer, and a custom avatar the player picked stays on screen through that (see
    // LobbyNpc.Update). And the idle clips move the pelvis as well as turning bones, so the pose driver
    // follows that translation for these NPCs specifically (see CustomAvatarPoseDriver.FollowSourcePelvis)
    // - without it the models stood at their rest height, roughly half a metre above the seats.
    internal static class LobbyBandAvatars
    {
        private const string LobbyScene = "SelectMusicScene";
        // The two band slots the song panel offers.
        private static readonly CustomAvatarSlot[] BandSlots = [CustomAvatarSlot.Second, CustomAvatarSlot.Third];
        private const float DebugDelaySeconds = 3f;
        private const float PendingTimeoutSeconds = 10f;
        // After a performance the game builds its own band NPCs when the lobby loads. Spawning ours in
        // that window would put a second body on the same marker, so the game is given this long to make
        // its own (which are then adopted); a custom avatar picked later spawns immediately.
        private const float SpawnGraceSeconds = 3f;

        // One lobby NPC per band slot that has a custom avatar.
        private static readonly Dictionary<CustomAvatarSlot, LobbyNpc> Slots = [];
        // Slots whose NPC the game's coroutine is still building (with the marker it was given), so they
        // are neither requested twice nor given the same marker twice.
        private static readonly Dictionary<CustomAvatarSlot, (float Since, Transform Marker)> Pending = [];
        // The build callbacks handed to the game, held for as long as the coroutine may still call them:
        // nothing else in the game's state machine keeps the managed side of that delegate alive.
        private static readonly Dictionary<CustomAvatarSlot, Il2CppSystem.Action<GameObject>> Callbacks = [];
        // Reused by LateUpdate, which may drop an entry while walking the slots.
        private static readonly List<LobbyNpc> UpdateBuffer = [];
        private static float _nextScan;
        private static float _lobbySince = -1f;
        private static bool _debugDone;
        private static bool _reportedMissingBuilder;

        // The lobby rigs' key in the shared rebuild backoff (see CustomAvatarPatches.Backoff).
        internal static string BackoffKey(CustomAvatarSlot slot) => "lobby:" + slot;

        internal static void ResetScene()
        {
            if (InLobby())
            {
                // Still in the lobby, so the NPCs the game is driving are kept and only our models go;
                // the next scan tick rebuilds them. This is also what a transient loss of the player's
                // own character triggers (see CustomAvatarPatches.SyncBandAvatars).
                foreach (LobbyNpc npc in Slots.Values) npc.DestroyRig();
            }
            else
            {
                foreach (LobbyNpc npc in Slots.Values) npc.Release();
                Slots.Clear();
                Pending.Clear();
                Callbacks.Clear();
                _lobbySince = -1f;
            }
            _nextScan = 0f;
            _reportedMissingBuilder = false;
        }

        internal static void Update()
        {
            if (!CustomAvatarPatches.Enabled) return;
            float now = Time.realtimeSinceStartup;
            if (now < _nextScan) return;
            _nextScan = now + 1f;
            if (!InLobby())
            {
                if (Slots.Count > 0 || Pending.Count > 0) ResetScene();
                _lobbySince = -1f;
                return;
            }
            if (_lobbySince < 0f) _lobbySince = now;
            ApplyDebugSelection(now);
            try { Reconcile(); }
            catch (Exception e) { Plugin.L.LogError("Lobby band avatars: " + e); }
        }

        // Called from the plugin's LateUpdate, after the game's Animator has written this frame's pose.
        internal static void LateUpdate()
        {
            if (Slots.Count == 0) return;
            UpdateBuffer.Clear();
            UpdateBuffer.AddRange(Slots.Values);
            foreach (LobbyNpc npc in UpdateBuffer)
            {
                try { npc.Update(); }
                catch (Exception e)
                {
                    // Reported once per slot and model; the slot is then held back before the next try.
                    CustomAvatarPatches.RecordFailure(BackoffKey(npc.Slot), npc.ModelId,
                        $"Lobby band avatars: updating {npc.Slot}", e);
                    npc.Release();
                    _ = Slots.Remove(npc.Slot);
                }
            }
            UpdateBuffer.Clear();
        }

        private static bool InLobby()
        {
            try { return SceneManager.GetActiveScene().name == LobbyScene; }
            catch { return false; }
        }

        // ---- debug selection ---------------------------------------------------------------

        // BEAT_ARENHAX_DEBUG_BAND_AVATARS forces custom avatars onto both band slots three seconds after
        // the lobby loads, through the very call the song panel's band picker makes on APPLY - so the
        // choice is written to the ini exactly like a real selection.
        //   =1                  the first two unused models, one per slot
        //   =<second>|<third>   a model id or part of its name per slot ("*" = next unused model)
        //   =<second>           only the first band slot
        private static void ApplyDebugSelection(float now)
        {
            if (_debugDone) return;
            string value = Environment.GetEnvironmentVariable("BEAT_ARENHAX_DEBUG_BAND_AVATARS");
            if (string.IsNullOrWhiteSpace(value)) { _debugDone = true; return; }
            if (now - _lobbySince < DebugDelaySeconds) return;
            // The library scans in the background, so an empty listing is not a failure yet.
            if (CustomAvatarLibrary.Models.Count == 0 && CustomAvatarLibrary.Root != null) return;

            _debugDone = true;
            try
            {
                string[] parts = value.Split('|');
                string first = parts[0].Trim();
                if (parts.Length == 1 && (first.Length == 0 || first == "1" || first == "*"
                    || first.Equals("force", StringComparison.OrdinalIgnoreCase)
                    || first.Equals("true", StringComparison.OrdinalIgnoreCase)))
                    parts = ["*", "*"];
                string[] tokens = [parts[0].Trim(), parts.Length > 1 ? parts[1].Trim() : ""];
                List<string> used = [];
                for (int i = 0; i < BandSlots.Length; i++)
                {
                    string token = tokens[i];
                    if (token.Length == 0) continue;
                    CustomAvatarModel model = Resolve(token, used);
                    if (model == null)
                    {
                        Plugin.L.LogWarning($"BEAT_ARENHAX_DEBUG_BAND_AVATARS: no custom avatar matches '{token}'.");
                        continue;
                    }
                    used.Add(model.Id);
                    Plugin.L.LogInfo($"BEAT_ARENHAX_DEBUG_BAND_AVATARS: selecting '{model.DisplayName}' for {BandSlots[i]}.");
                    CustomAvatarSelection.Select(BandSlots[i], model.Id);
                }
            }
            catch (Exception e) { Plugin.L.LogError("BEAT_ARENHAX_DEBUG_BAND_AVATARS failed: " + e); }
        }

        private static CustomAvatarModel Resolve(string token, List<string> used)
        {
            List<CustomAvatarModel> models = [.. CustomAvatarLibrary.Models.Where(model => model.IsValid)];
            if (token == "*") return models.FirstOrDefault(model => !used.Contains(model.Id));
            foreach (CustomAvatarModel model in models)
                if (string.Equals(model.Id, token, StringComparison.OrdinalIgnoreCase)) return model;
            foreach (CustomAvatarModel model in models)
                if (model.Id.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0
                    || (model.DisplayName != null && model.DisplayName.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0))
                    return model;
            return null;
        }

        // ---- one lobby NPC per band slot ---------------------------------------------------

        private sealed class LobbyNpc
        {
            internal CustomAvatarSlot Slot;
            internal string ModelId;
            internal Bvr.HomeNpcController Controller;
            internal int Index;
            internal Transform Marker;
            // Whether the NPC was spawned for this model (and is therefore removed again) or is one the
            // game made by itself, which is only adopted.
            internal bool Owned;
            internal GameObject Npc;
            internal Transform PoseRoot;
            internal CustomAvatarRig Rig;
            internal CustomAvatarPoseDriver Driver;
            internal VanillaBody Vanilla;

            internal bool Alive
            {
                get
                {
                    try { return Npc != null && PoseRoot != null; }
                    catch { return false; }
                }
            }

            private Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Bvr.HomeNpcController.NpcInfo> Infos() => Controller == null ? null : Controller.m_npcInfoList;

            internal void Update()
            {
                // A rig Unity has destroyed (a scene change) still has to give the vanilla body back.
                if (Rig?.Root == null || !Alive) { DestroyRig(); return; }
                Vanilla?.Update();
                Rig.Follow(PoseRoot);
                Driver?.Apply();
                // The game fades an NPC out and back in on its own timer. The custom model stays in the
                // scene through that instead: an avatar the player picked should not pop out of
                // existence, and its bones are still mirrored while the vanilla body is away, so it is
                // already posed when the game brings its own back.
            }

            internal void DestroyRig()
            {
                Rig?.Destroy();
                Rig = null;
                Driver = null;
                Vanilla?.Restore();
                Vanilla = null;
            }

            // Gives the NPC back: the model is dropped and, when the NPC was spawned for it, the NPC and
            // its NpcInfo entry are removed so the game can reuse the marker and the entry.
            internal void Release()
            {
                DestroyRig();
                if (!Owned) return;
                Owned = false;
                try
                {
                    Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Bvr.HomeNpcController.NpcInfo> infos = Infos();
                    if (infos != null && Index >= 0 && Index < infos.Length) infos[Index] = null;
                }
                catch (Exception e) { Plugin.L.LogWarning("Lobby band avatars: clearing the NPC entry failed: " + e.Message); }
                if (Npc != null) UnityEngine.Object.Destroy(Npc);
                Npc = null;
                PoseRoot = null;
            }
        }

        private static void Reconcile()
        {
            Bvr.HomeNpcController controller = UnityEngine.Object.FindObjectOfType<Bvr.HomeNpcController>();
            if (controller == null)
            {
                if (Slots.Count > 0 || Pending.Count > 0) ResetScene();
                return;
            }
            List<(Bvr.HomeNpcController.NpcInfo Info, int Index)> live = LiveNpcs(controller);

            // A build the game never reports back (a scene change mid-build, a failed load) would block the
            // slot for good, so a request that has not answered in a while is dropped.
            foreach (CustomAvatarSlot slot in Pending.Keys.ToList())
                if (Time.realtimeSinceStartup - Pending[slot].Since > PendingTimeoutSeconds)
                {
                    _ = Pending.Remove(slot);
                    _ = Callbacks.Remove(slot);
                    Plugin.L.LogWarning($"Lobby band avatars: the NPC build for {slot} never finished; retrying.");
                }

            foreach (CustomAvatarSlot slot in BandSlots)
            {
                CustomAvatarModel model = CustomAvatarSelection.ModelFor(slot);
                bool wanted = model != null && model.IsValid;
                _ = Slots.TryGetValue(slot, out LobbyNpc existing);
                // The NPC only goes away when it is no longer wanted, has died, or belongs to a controller
                // from a scene that is gone. A different model keeps it and just swaps our rig.
                if (existing != null && (!wanted || !existing.Alive
                    || existing.Controller == null || existing.Controller.Pointer != controller.Pointer))
                {
                    existing.Release();
                    _ = Slots.Remove(slot);
                    existing = null;
                }
                if (!wanted)
                {
                    _ = Pending.Remove(slot);
                    _ = Callbacks.Remove(slot);
                    continue;
                }
                string key = BackoffKey(slot);
                if (existing != null)
                {
                    if (!string.Equals(existing.ModelId, model.Id, StringComparison.OrdinalIgnoreCase)
                        || existing.Rig == null)
                    {
                        existing.DestroyRig();
                        existing.ModelId = model.Id;
                        // A model that just failed keeps the NPC but is not rebuilt until its delay is over.
                        if (CustomAvatarPatches.Backoff.MayTry(key, model.Id, Time.realtimeSinceStartup))
                            BuildRig(existing, model);
                    }
                    // The rig has survived a whole scan interval, so its build counts as good.
                    else CustomAvatarPatches.Backoff.Succeed(key);
                    continue;
                }
                if (Pending.ContainsKey(slot)) continue;
                if (!CustomAvatarPatches.Backoff.MayTry(key, model.Id, Time.realtimeSinceStartup)) continue;

                // Adopt an NPC the game already made (the band that just came back from a performance)
                // rather than adding a second body beside it.
                (Bvr.HomeNpcController.NpcInfo Info, int Index) claim = Claimable(slot, live);
                if (claim.Info == null)
                {
                    if (MaySpawn(controller)) Spawn(controller, slot, model);
                    continue;
                }
                if (Claim(controller, slot, claim.Index, claim.Info, owned: false) is LobbyNpc claimed)
                {
                    claimed.ModelId = model.Id;
                    Slots[slot] = claimed;
                    BuildRig(claimed, model);
                }
            }
        }

        private static List<(Bvr.HomeNpcController.NpcInfo Info, int Index)> LiveNpcs(Bvr.HomeNpcController controller)
        {
            List<(Bvr.HomeNpcController.NpcInfo, int)> live = [];
            Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Bvr.HomeNpcController.NpcInfo> infos =
                controller.m_npcInfoList;
            if (infos == null) return live;
            for (int i = 0; i < infos.Length; i++)
            {
                Bvr.HomeNpcController.NpcInfo info = infos[i];
                if (info == null || info.m_transform == null) continue;
                live.Add((info, i));
            }
            return live;
        }

        private static bool Taken(int index)
        {
            foreach (LobbyNpc npc in Slots.Values)
                if (npc.Controller != null && npc.Index == index) return true;
            return false;
        }

        // The NPC to adopt for a slot: one nobody has taken yet, preferring the body type that belongs to
        // the slot's instrument, which is the one the game would have put on that marker.
        private static (Bvr.HomeNpcController.NpcInfo Info, int Index) Claimable(CustomAvatarSlot slot, List<(Bvr.HomeNpcController.NpcInfo Info, int Index)> live)
        {
            Bvr.HomeNpcController.ReplayNpcInfo.Type wanted = NpcTypeFor(slot);
            foreach ((Bvr.HomeNpcController.NpcInfo info, int index) in live)
                if (!Taken(index) && info.m_npcType == wanted) return (info, index);
            foreach ((Bvr.HomeNpcController.NpcInfo info, int index) in live)
                if (!Taken(index)) return (info, index);
            return (null, -1);
        }

        private static LobbyNpc Claim(Bvr.HomeNpcController controller, CustomAvatarSlot slot, int index,
            Bvr.HomeNpcController.NpcInfo info, bool owned)
        {
            if (info == null || info.m_transform == null) return null;
            LobbyNpc npc = new()
            {
                Slot = slot,
                Controller = controller,
                Index = index,
                Owned = owned,
                Npc = info.m_transform.gameObject,
                PoseRoot = PoseSource(info.m_transform),
                Marker = MarkerOf(info.m_transform),
            };
            Plugin.L.LogInfo($"Lobby band avatars: {slot} uses the {(owned ? "newly spawned" : "game's own")} NPC '{NameOf(npc.Marker)}' " +
                $"(entry {index}, type {info.m_npcType}, female {info.m_isFemale}).");
            return npc;
        }

        private static void BuildRig(LobbyNpc npc, CustomAvatarModel model)
        {
            if (npc == null || npc.PoseRoot == null || model == null) return;
            // The game can still be building the NPC's body; the next scan tick tries again.
            if (!CustomAvatarPoseDriver.SourceRigPresent(npc.PoseRoot)) return;
            CustomAvatarRig rig = null;
            try
            {
                Transform parent = npc.PoseRoot.parent != null ? npc.PoseRoot.parent : npc.PoseRoot;
                rig = CustomAvatarRig.Build(model, parent, "BeatArenhax_LobbyAvatar_" + npc.Slot);
                rig.Root.transform.SetParent(parent, false);
                rig.SetPositionAndRotation(npc.PoseRoot.position, npc.PoseRoot.rotation * rig.Facing);
                CustomAvatarPoseDriver driver = new();
                driver.Configure(rig.Bones, rig.BoneRotations, npc.PoseRoot, rig.Root.transform, rig.HeadSkeletons);
                // A lobby NPC's clips also move the pelvis: it sits down on a couch, leans on a wall and
                // stands back up by translating that bone, which rotations alone do not carry.
                driver.FollowSourcePelvis();
                npc.Rig = rig;
                npc.Driver = driver;
                npc.Vanilla = new VanillaBody(npc.Npc.transform);
                Plugin.L.LogInfo($"Lobby band avatars: applied '{model.DisplayName}' to {npc.Slot} at '{NameOf(npc.Marker)}' " +
                    $"(pose from '{npc.PoseRoot.name}').");
            }
            catch (Exception e)
            {
                // Anything already hidden is shown again; DestroyRig restores the vanilla renderers.
                if (npc.Rig == rig) npc.DestroyRig();
                else rig?.Destroy();
                npc.Rig = null;
                npc.Driver = null;
                CustomAvatarPatches.RecordFailure(BackoffKey(npc.Slot), model.Id,
                    $"Lobby band avatars: applying the custom avatar to {npc.Slot}", e);
            }
        }

        // ---- spawning the NPC the game would have made --------------------------------------

        // Builds one default home NPC - the same prefab HomeNpcController.AppearNpc uses - and registers it
        // with the controller, which then owns and animates it.
        private static void Spawn(Bvr.HomeNpcController controller, CustomAvatarSlot slot, CustomAvatarModel model)
        {
            HomeAvatarBuilder builder = Builder();
            if (builder == null)
            {
                if (!_reportedMissingBuilder)
                {
                    _reportedMissingBuilder = true;
                    Plugin.L.LogWarning("Lobby band avatars: the lobby's AvatarBuilder was not found; band avatars " +
                        "will be applied only to NPCs the game makes itself.");
                }
                return;
            }
            int index = FreeIndex(controller);
            if (index < 0) return;
            Transform marker = FreeMarker(controller, slot);
            if (marker == null) return;

            Bvr.HomeNpcController.ReplayNpcInfo info = new(PlayTypeFor(slot));
            Plugin.L.LogInfo($"Lobby band avatars: spawning an NPC for {slot} on '{marker.name}' (entry {index}, " +
                $"type {info.m_type}, female {info.m_isFemale}).");
            try
            {
                GameObject player = GameObject.FindWithTag("Player");
                Transform playerTransform = player != null ? player.transform : null;
                Bvr.HomeNpcController owner = controller;
                Pending[slot] = (Time.realtimeSinceStartup, marker);
                Il2CppSystem.Action<GameObject> callback =
                    new System.Action<GameObject>(npc => Spawned(owner, slot, model, index, marker, info, playerTransform, npc));
                Callbacks[slot] = callback;
                _ = builder.StartCoroutine(builder.CreateHomeNPC(callback, info));
            }
            catch (Exception e)
            {
                _ = Pending.Remove(slot);
                Plugin.L.LogError($"Lobby band avatars: spawning the NPC for {slot} failed: {e}");
            }
        }

        // The builder's callback reports the built GameObject; handing it to the controller is what
        // vanilla's own AppearNpc callback does.
        private static void Spawned(Bvr.HomeNpcController controller, CustomAvatarSlot slot, CustomAvatarModel model,
            int index, Transform marker, Bvr.HomeNpcController.ReplayNpcInfo info, Transform playerTransform,
            GameObject npc)
        {
            _ = Pending.Remove(slot);
            LobbyNpc claimed = null;
            try
            {
                if (controller == null || marker == null || npc == null)
                {
                    Plugin.L.LogWarning($"Lobby band avatars: the NPC for {slot} was not built.");
                    return;
                }
                controller.SetupNpc(index, npc, marker, info, playerTransform);
                // SetupNpc reparents and reconfigures the object, so the entry it wrote is what the
                // controller will animate; read that back rather than trusting the argument.
                Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Bvr.HomeNpcController.NpcInfo> infos =
                    controller.m_npcInfoList;
                Bvr.HomeNpcController.NpcInfo registered = infos != null && index >= 0 && index < infos.Length
                    ? infos[index] : null;
                claimed = Claim(controller, slot, index, registered, owned: true);
                if (claimed == null)
                {
                    UnityEngine.Object.Destroy(npc);
                    return;
                }
                // The selection can have changed while the NPC was being built.
                if (!string.Equals(CustomAvatarSelection.IdFor(slot), model.Id, StringComparison.OrdinalIgnoreCase))
                {
                    claimed.Release();
                    return;
                }
                claimed.ModelId = model.Id;
                Slots[slot] = claimed;
                BuildRig(claimed, model);
            }
            catch (Exception e)
            {
                claimed?.Release();
                Plugin.L.LogError($"Lobby band avatars: registering the NPC for {slot} failed: {e}");
            }
            finally { _ = Callbacks.Remove(slot); }
        }

        // The game builds its own band NPCs on the way into the lobby, which takes a few seconds; until it reports it is
        // done, or the grace period is over, an empty list means "not yet" rather than "no band this time".
        private static bool MaySpawn(Bvr.HomeNpcController controller) =>
            controller.IsCompleteInitialize() || _lobbySince < 0f || Time.realtimeSinceStartup - _lobbySince >= SpawnGraceSeconds;

        private static HomeAvatarBuilder Builder()
        {
            try
            {
                GameObject tagged = GameObject.FindWithTag("AvatarBuilder");
                return tagged != null ? tagged.GetComponent<HomeAvatarBuilder>() : null;
            }
            catch { return null; }
        }

        // The band slots are the two play types the player is not using, in the same order the song panel
        // shows them: the stage's left-hand member (Third) then the right-hand one (Second).
        private static PlayType PlayTypeFor(CustomAvatarSlot slot)
        {
            PlayType mine = PlayType.Drum;
            try { mine = PlayerInfoManager.GetInstance()?.CurrentPlayType ?? PlayType.Drum; }
            catch { }
            List<PlayType> others = [];
            foreach (PlayType type in new[] { PlayType.Guitar, PlayType.Drum, PlayType.Keyboard })
                if (type != mine) others.Add(type);
            return slot == CustomAvatarSlot.Second ? others[0] : others[^1];
        }

        // The NPC body type ReplayNpcInfo derives from a play type: drums are the male body, guitar the
        // second female one, everything else the first.
        private static Bvr.HomeNpcController.ReplayNpcInfo.Type NpcTypeFor(CustomAvatarSlot slot) =>
            PlayTypeFor(slot) switch
            {
                PlayType.Drum => Bvr.HomeNpcController.ReplayNpcInfo.Type.DefaultMale,
                PlayType.Guitar => Bvr.HomeNpcController.ReplayNpcInfo.Type.DefaultFemale2,
                _ => Bvr.HomeNpcController.ReplayNpcInfo.Type.DefaultFemale,
            };

        private static int FreeIndex(Bvr.HomeNpcController controller)
        {
            Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Bvr.HomeNpcController.NpcInfo> infos =
                controller.m_npcInfoList;
            if (infos == null) return -1;
            for (int i = 0; i < infos.Length; i++)
                if (infos[i] == null) return i;
            return -1;
        }

        // The markers the game's AppearNpc picks from. Its first four are the sitting places, so taking the
        // lowest free index puts the band member on a couch, like a band that just came back.
        private static Transform FreeMarker(Bvr.HomeNpcController controller, CustomAvatarSlot slot)
        {
            Transform root = controller.m_npcTransformRoot;
            if (root == null) return null;
            List<Transform> markers = [];
            for (int i = 0; i < root.childCount; i++)
            {
                Transform child = root.GetChild(i);
                if (child != null && child.name.StartsWith("NpcPos", StringComparison.Ordinal)) markers.Add(child);
            }
            markers.Sort((a, b) => controller.getTransformIndex(a).CompareTo(controller.getTransformIndex(b)));
            HashSet<IntPtr> used = [];
            foreach ((Bvr.HomeNpcController.NpcInfo info, _) in LiveNpcs(controller))
            {
                Transform marker = MarkerOf(info.m_transform);
                if (marker != null) _ = used.Add(marker.Pointer);
            }
            // Two slots spawning before the controller reports either of them must not pick the same place.
            foreach (LobbyNpc npc in Slots.Values)
                if (npc.Slot != slot && npc.Marker != null) _ = used.Add(npc.Marker.Pointer);
            foreach ((CustomAvatarSlot pendingSlot, (float _, Transform marker)) in Pending)
                if (pendingSlot != slot && marker != null) _ = used.Add(marker.Pointer);
            foreach (Transform marker in markers)
                if (!used.Contains(marker.Pointer)) return marker;
            return null;
        }

        // A home NPC carries its chr_* skeleton under "bone"; the "MainVTuber" node that holds the stage
        // rigs is used when it is there anyway.
        private static Transform PoseSource(Transform npcRoot)
        {
            if (npcRoot == null) return null;
            Transform direct = npcRoot.Find("MainVTuber");
            if (direct != null) return direct;
            Transform nested = UnityUi.FindDeep(npcRoot, "MainVTuber");
            return nested != null ? nested : npcRoot;
        }

        private static string NameOf(Transform transform) => transform != null ? transform.name : null;

        private static Transform MarkerOf(Transform npc)
        {
            if (npc == null) return null;
            Transform anchor = npc.parent;
            return anchor != null && (anchor.name == "Male" || anchor.name == "Female") ? anchor.parent : anchor;
        }
    }
}
