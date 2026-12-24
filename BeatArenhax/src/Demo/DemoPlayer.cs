using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace BeatArenhax
{
    /// <summary>
    /// Stands in for the player during a --scene launch: plays the chart, --hit-offset milliseconds late, and
    /// replaces the headset and controllers when --player-pose is used.
    /// </summary>
    internal static class DemoPlayer
    {
        private const string TrackingPath = "OVRCameraRig/TrackingSpace/";
        private const int LaneCount = 8;
        private const int FrameRate = 60;
        // Two hits closer than this are shared between the hands.
        private const int SameHandGapMs = 170;
        private const float FullSwingMs = 350f;
        private const float SwingHeight = 0.18f;
        private const float StrikePitch = 12f;
        private const float RaisedPitch = -35f;

        private sealed class Hand
        {
            internal int Side;
            internal Transform Anchor;
            // The controller's child that the game's arm IK moves the hand bone to.
            internal Transform Target;
            internal Transform StickTip;
            // The stick tip seen from the hand bone, which holds the stick rigidly.
            internal Vector3 TipInHand;
            internal readonly List<(int Time, int Lane)> Strikes = [];
            internal int Next;
        }

        private static Transform _avatar;
        private static Transform _eye;
        private static Hand[] _hands;
        private static DrumPlayer _drums;
        private static bool _planned;
        private static float _nextFind;

        private static int HitOffset => Plugin.Launch.HitOffsetMs ?? 0;

        internal static void Apply(Harmony h)
        {
            if (Plugin.Launch.Scene == LaunchScene.None) return;
            // The song, difficulty and options of a demo must not replace the player's own.
            Patches.Patch(h, typeof(DemoPlayer), typeof(PlayerPrefsWrapper), "save", nameof(SkipSave_Pre));
            Patches.Patch(h, typeof(DemoPlayer), typeof(SequencePlayer), "LateUpdate", nameof(Input_Pre));
        }

        private static bool SkipSave_Pre() => false;

        private static void Input_Pre(SequencePlayer __instance)
        {
            try
            {
                if (!DebugCommands.AutoplayActive || !__instance.IsPlaying || __instance.IsReplay || __instance.m_forceAutoPlay
                    || InGameTimer.isPaused) return;
                int now = __instance.MusicCount;
                // One hit per key and frame: SetKeyDown keeps only the last time of a key.
                HashSet<int> handled = [];
                foreach (SequencePlayer.Note note in __instance.m_playableNotes)
                {
                    int at = note.MusicCount + HitOffset;
                    // Notes are in time order.
                    if (at > now) break;
                    if (note.IsJudged || note.IsAutoNote) continue;
                    int key = note.Key + (note.Width / 2);
                    // A hit only counts when the key was up on the previous frame, which is too long to wait at a low frame rate.
                    __instance.m_pressed &= ~(1L << key);
                    if (handled.Add(key)) __instance.SetKeyDown(key, at);
                }
            }
            catch (Exception e) { ErrorLog.Throttled("Simulated hits", e); }
        }

        internal static void Reset()
        {
            _avatar = null;
            _eye = null;
            _hands = null;
            _drums = null;
            _planned = false;
            _nextFind = 0f;
        }

        internal static void Update()
        {
            if (Plugin.Launch.Scene == LaunchScene.None || Plugin.Launch.PlayerPose is not float[] pose) return;
            if (_eye == null && !Find()) return;
            if (Plugin.Launch.HidePlayer) Hide();
            if (Plugin.Launch.CameraPose != null && DebugCommands.Wheel != null) ShowWholeWheel(DebugCommands.Wheel);
            Quaternion heading = Quaternion.Euler(0f, _avatar.eulerAngles.y, 0f);
            _eye.SetPositionAndRotation(_avatar.position + (heading * new Vector3(pose[0], pose[1], pose[2])),
                heading * Quaternion.Euler(pose[4], pose[3], 0f));
            SequencePlayer sequence = DebugCommands.AutoplayActive ? DebugCommands.Sequence : null;
            bool drumming = _drums != null && sequence != null && sequence.IsPlaying;
            if (drumming && !_planned) Plan(sequence);
            foreach (Hand hand in _hands)
                if (drumming && hand.StickTip != null) Drum(hand, heading, sequence.MusicCount);
                else Rest(hand, heading);
        }

        // The game turns off the plates outside the player's sight every frame; another camera sees that they are missing.
        private static void ShowWholeWheel(RoundMenu wheel)
        {
            for (int row = 0; row < wheel.m_panelCanvasGroups.Count; row++)
            {
                if (wheel.m_panelCanvasGroups[row].alpha <= 0f) continue;
                int end = Math.Min((row + 1) * wheel.m_panelColumnSize, wheel.m_floatPanels.Count);
                for (int i = row * wheel.m_panelColumnSize; i < end; i++) wheel.m_floatPanels[i].m_canvas.enabled = true;
            }
        }

        // Repeated because the avatar's parts load one by one.
        private static void Hide()
        {
            if (Time.realtimeSinceStartup < _nextFind) return;
            _nextFind = Time.realtimeSinceStartup + 0.25f;
            Transform body = _avatar.Find("MainVTuber");
            if (body == null) return;
            foreach (Renderer renderer in body.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = true;
        }

        private static bool Find()
        {
            if (Time.realtimeSinceStartup < _nextFind) return false;
            _nextFind = Time.realtimeSinceStartup + 0.25f;
            GameObject avatar = GameObject.FindWithTag("Player");
            if (avatar == null) return false;
            AvatarInitialize initialize = avatar.GetComponent<AvatarInitialize>();
            if (initialize == null || !initialize.IsInitialized) return false;
            Transform eye = avatar.transform.Find(UnityUi.CenterEyePath);
            if (eye == null) return false;
            // The headset sets the pace in VR; vertical sync does not limit a covered window.
            Application.targetFrameRate = FrameRate;
            _avatar = avatar.transform;
            _hands = [FindHand(0, "Left"), FindHand(1, "Right")];
            _drums = UnityEngine.Object.FindObjectOfType<DrumPlayer>();
            // The headset and controllers would move their transforms back.
            foreach (Behaviour behaviour in avatar.GetComponentsInChildren<Behaviour>(true))
                if (behaviour.GetIl2CppType().Name is "TrackedPoseDriver" or "SteamVR_Behaviour_Pose" or "SteamHandFixer") behaviour.enabled = false;
            // Hits come from the chart, not from the simulated sticks.
            if (_drums != null) DrumInput.EnableCollision = false;
            _eye = eye;
            return true;
        }

        private static Hand FindHand(int side, string name)
        {
            Transform anchor = _avatar.Find(TrackingPath + name + "HandAnchor");
            Hand hand = new() { Side = side, Anchor = anchor, Target = anchor.Find(name + "HandTarget") };
            Transform bone = UnityUi.FindDeep(_avatar, "chr_" + name + "Hand");
            Transform stick = UnityUi.FindDeep(bone, side == 0 ? "L_Stick" : "R_Stick");
            hand.StickTip = UnityUi.FindDeep(stick, "StartPoint");
            if (hand.StickTip != null)
                hand.TipInHand = Quaternion.Inverse(bone.rotation) * (hand.StickTip.position - bone.position);
            return hand;
        }

        // Gives every note of the chart to a hand once, so the motion does not depend on the frame rate.
        private static void Plan(SequencePlayer sequence)
        {
            _planned = true;
            int[] last = [int.MinValue / 2, int.MinValue / 2];
            List<(int Time, int Lane)> notes = [];
            foreach (SequencePlayer.Note note in sequence.m_playableNotes)
                if (!note.IsAutoNote && note.Key is >= 0 and < LaneCount) notes.Add((note.MusicCount + HitOffset, note.Key));
            for (int i = 0; i < notes.Count; i++)
            {
                (int time, int lane) = notes[i];
                float x = LanePosition(lane).x;
                int side = x < 0f ? 0 : 1;
                int twin = i + 1 < notes.Count && notes[i + 1].Time == time ? i + 1 : i > 0 && notes[i - 1].Time == time ? i - 1 : -1;
                if (twin >= 0)
                {
                    float other = LanePosition(notes[twin].Lane).x;
                    side = x < other || (x == other && twin > i) ? 0 : 1;
                }
                else if (time - last[side] < SameHandGapMs && last[1 - side] < last[side]) side = 1 - side;
                last[side] = time;
                _hands[side].Strikes.Add((time, lane));
            }
            Plugin.L.LogInfo($"Demo player: {_hands[0].Strikes.Count} left and {_hands[1].Strikes.Count} right strikes.");
        }

        // The middle of a drum's top, from the avatar.
        private static Vector3 LanePosition(int lane)
        {
            Bounds bounds = _drums.Input.drumObjects[lane].GetComponent<Renderer>().bounds;
            Vector3 top = bounds.center;
            // Cymbals are tilted, so the top of their box is above the metal.
            top.y = lane is 1 or 4 ? bounds.max.y : Mathf.Lerp(bounds.center.y, bounds.max.y, 0.5f);
            return Quaternion.Inverse(Quaternion.Euler(0f, _avatar.eulerAngles.y, 0f)) * (top - _avatar.position);
        }

        private static void Drum(Hand hand, Quaternion heading, int now)
        {
            while (hand.Next < hand.Strikes.Count && hand.Strikes[hand.Next].Time <= now) hand.Next++;
            bool hasLast = hand.Next > 0, hasNext = hand.Next < hand.Strikes.Count;
            int homeLane = hand.Side == 0 ? 1 : 4;
            Vector3 from = LanePosition(hasLast ? hand.Strikes[hand.Next - 1].Lane : homeLane);
            Vector3 to = LanePosition(hasNext ? hand.Strikes[hand.Next].Lane : homeLane);
            float since = hasLast ? now - hand.Strikes[hand.Next - 1].Time : FullSwingMs;
            float until = hasNext ? hand.Strikes[hand.Next].Time - now : FullSwingMs;
            // Up after a hit, waiting raised over the next drum, down in time for it.
            float raise = Mathf.SmoothStep(0f, 1f, Mathf.Min(since, until) / (FullSwingMs * 0.5f));
            float travel = Mathf.SmoothStep(0f, 1f, since / Mathf.Max(1f, Mathf.Min(FullSwingMs, since + until)));
            Vector3 tip = Vector3.Lerp(from, to, travel) + (Vector3.up * (raise * SwingHeight));
            Quaternion aim = heading * Quaternion.Euler(Mathf.Lerp(StrikePitch, RaisedPitch, raise), hand.Side == 0 ? 20f : -20f, 0f);

            Quaternion toHand = hand.Target.localRotation;
            Quaternion anchor = Quaternion.FromToRotation(heading * toHand * hand.TipInHand, aim * Vector3.forward) * heading;
            Vector3 anchorToTip = anchor * (hand.Target.localPosition + (toHand * hand.TipInHand));
            hand.Anchor.SetPositionAndRotation(_avatar.position + (heading * tip) - anchorToTip, anchor);
        }

        private static void Rest(Hand hand, Quaternion heading)
        {
            Vector3 fromEye = new(hand.Side == 0 ? -0.24f : 0.24f, -0.62f, 0.16f);
            hand.Anchor.SetPositionAndRotation(_eye.position + (heading * fromEye), heading * Quaternion.Euler(35f, 0f, 0f));
        }
    }
}
