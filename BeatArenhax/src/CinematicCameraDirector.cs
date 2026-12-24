using System;
using System.Collections.Generic;

namespace BeatArenhax
{
    public enum CinematicShot
    {
        Standard,
        ArcUp,
        ArcDown,
        High,
        Low,
        BackLeft,
        BackRight,
        PlayerFirstPerson,
        NpcFirstPerson,
    }

    internal sealed class CinematicCameraDirector
    {
        private readonly Random _random;
        private bool _active;
        private float _started;
        private readonly CinematicShot[] _available = new CinematicShot[Enum.GetValues<CinematicShot>().Length];

        internal CinematicShot Shot { get; private set; }
        internal float Progress { get; private set; }
        internal float Duration { get; private set; }

        internal CinematicCameraDirector(Random random)
        {
            _random = random;
        }

        /// <summary>A random index below <paramref name="count"/> from the director's own generator.</summary>
        internal int NextIndex(int count) => _random.Next(count);

        internal static bool IsMoving(CinematicShot shot) =>
            shot is CinematicShot.ArcUp or CinematicShot.ArcDown or CinematicShot.BackLeft
                or CinematicShot.BackRight or CinematicShot.PlayerFirstPerson or CinematicShot.NpcFirstPerson;

        /// <summary>Reads a comma-separated list of shot names; an empty one means every shot.</summary>
        internal static bool TryParseTypes(string value, out CinematicShot[] shots)
        {
            shots = Enum.GetValues<CinematicShot>();
            if (string.IsNullOrWhiteSpace(value)) return true;
            List<CinematicShot> result = [];
            foreach (string part in value.Split(','))
            {
                string name = part.Trim();
                int index = Array.FindIndex(shots, shot => shot.ToString().Equals(name, StringComparison.OrdinalIgnoreCase));
                if (index < 0) return false;
                if (!result.Contains(shots[index])) result.Add(shots[index]);
            }
            shots = [.. result];
            return true;
        }

        internal void Update(bool playing, float now, bool hasNpc = false, CinematicShot[] allowed = null)
        {
            if (!playing)
            {
                _active = false;
                Shot = CinematicShot.Standard;
                Progress = 0f;
                return;
            }
            allowed ??= Enum.GetValues<CinematicShot>();
            int count = 0;
            bool hasStandard = false;
            bool hasCurrent = false;
            foreach (CinematicShot shot in allowed)
            {
                if (shot == CinematicShot.NpcFirstPerson && !hasNpc) continue;
                _available[count++] = shot;
                hasStandard |= shot == CinematicShot.Standard;
                hasCurrent |= shot == Shot;
            }
            if (count == 0)
            {
                _active = false;
                Shot = CinematicShot.Standard;
                Progress = 0f;
                return;
            }
            if (!_active || !hasCurrent)
            {
                _active = true;
                Shot = hasStandard ? CinematicShot.Standard : _available[_random.Next(count)];
                StartShot(now);
            }
            else if (now - _started >= Duration)
            {
                if (Shot != CinematicShot.Standard && hasStandard)
                    Shot = CinematicShot.Standard;
                else if (count > 1)
                {
                    int index = _random.Next(count - 1);
                    for (int i = 0; i < count; i++)
                        if (_available[i] != Shot && index-- == 0)
                        {
                            Shot = _available[i];
                            break;
                        }
                }
                StartShot(now);
            }
            Progress = Math.Clamp((now - _started) / Duration, 0f, 1f);
        }

        private void StartShot(float now)
        {
            _started = now;
            float minimum = IsMoving(Shot) ? 6f : 3f;
            Duration = minimum + ((float)_random.NextDouble() * (15f - minimum));
        }
    }
}
