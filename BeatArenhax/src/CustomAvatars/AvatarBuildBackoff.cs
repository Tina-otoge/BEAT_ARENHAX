using System;
using System.Collections.Generic;

namespace BeatArenhax.CustomAvatars
{
    // Holds back rebuilding a custom avatar whose rig keeps failing.
    //
    // The band slots are re-synced on a timer, so a model whose rig throws would be rebuilt, and logged, on every tick.
    // A failure holds that slot's model back for 2 s, 4 s, 8 s ... up to 60 s, and only the first failure of each slot
    // and model is reported in full.
    //
    // Keyed by a caller-chosen slot key (stage and lobby rigs use different keys) and the model id. A
    // different model in the slot, or an explicit Reset (the selection changed), starts afresh; Succeed
    // (the rig has worked for a while) clears the delay but keeps the "already reported" mark, so a model
    // that fails now and then is not logged in full again until it is selected anew.
    //
    // Kept free of UnityEngine: the caller passes the clock in, so the rules can be self-tested.
    internal sealed class AvatarBuildBackoff
    {
        internal const float FirstDelaySeconds = 2f;
        internal const float MaxDelaySeconds = 60f;

        private sealed class Entry
        {
            internal string ModelId;
            internal int Failures;
            internal float RetryAt;
        }

        private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
        private readonly HashSet<string> _reported = new(StringComparer.OrdinalIgnoreCase);

        // Whether a build of this model may run for this slot now.
        internal bool MayTry(string slot, string modelId, float now)
        {
            if (!_entries.TryGetValue(slot, out Entry entry)) return true;
            if (!string.Equals(entry.ModelId, modelId ?? "", StringComparison.OrdinalIgnoreCase))
            {
                // Another model took the slot: the old one's failures say nothing about it.
                _ = _entries.Remove(slot);
                return true;
            }
            return now >= entry.RetryAt;
        }

        // Records a failure and returns true the first time this slot and model fail, which is when the
        // caller should report it in full. 'delay' is how long the slot is now held back.
        internal bool Fail(string slot, string modelId, float now, out float delay)
        {
            modelId ??= "";
            if (!_entries.TryGetValue(slot, out Entry entry)
                || !string.Equals(entry.ModelId, modelId, StringComparison.OrdinalIgnoreCase))
            {
                entry = new Entry { ModelId = modelId };
                _entries[slot] = entry;
            }
            entry.Failures++;
            delay = DelayFor(entry.Failures);
            entry.RetryAt = now + delay;
            return _reported.Add(ReportKey(slot, modelId));
        }

        // The rig has been working: the next failure starts the delay from the beginning again.
        internal void Succeed(string slot) => _entries.Remove(slot);

        // The slot's selection changed: everything about it is forgotten, including the report mark.
        internal void Reset(string slot)
        {
            _ = _entries.Remove(slot);
            _ = _reported.RemoveWhere(key => key.StartsWith(slot + "\n", StringComparison.Ordinal));
        }

        internal void Clear()
        {
            _entries.Clear();
            _reported.Clear();
        }

        // 2, 4, 8, ... seconds, never more than the cap.
        internal static float DelayFor(int failures)
        {
            if (failures <= 1) return FirstDelaySeconds;
            int doublings = Math.Min(failures - 1, 16);
            return Math.Min(MaxDelaySeconds, FirstDelaySeconds * (1 << doublings));
        }

        private static string ReportKey(string slot, string modelId) => slot + "\n" + modelId;
    }
}
