using System;
using System.Collections.Generic;

namespace BeatArenhax.CustomAvatars
{
    // Work list for the portrait camera (CustomAvatarCapture): which models still need a picture, in
    // which order, and how much of a bulk run is left. Requests from PREVIEW and APPLY are served on the
    // next frame and jump ahead of the bulk run asked for by the Mod settings button.
    //
    // Plain bookkeeping with no Unity types, so the standalone self-tests cover the skipping and
    // de-duplication rules. Time is handed in rather than read, so a test can advance it.
    internal sealed class CustomAvatarThumbnailQueue
    {
        private readonly Queue<CustomAvatarModel> _soon = [];
        private readonly List<CustomAvatarModel> _bulk = [];
        // Ids waiting in either list, so the same model is never queued twice.
        private readonly HashSet<string> _queued = new(StringComparer.OrdinalIgnoreCase);
        // Ids the current bulk run still owes a picture for, including the one being drawn.
        private readonly HashSet<string> _runIds = new(StringComparer.OrdinalIgnoreCase);

        private CustomAvatarModel _active;
        private float _nextBulkAt;
        private int _runCaptured;
        private int _runFailed;

        // Portraits the current bulk run still owes, counting the one being drawn right now.
        internal int BulkRemaining => _runIds.Count;

        // How many models the current bulk run took on, for its progress line.
        internal int BulkTotal { get; private set; }

        // A model that still needs a picture: usable, and not already photographed.
        internal static bool Needs(CustomAvatarModel model, string root) =>
            model != null && model.IsValid && !CustomAvatarThumbnailCache.Exists(root, model.Id);

        // PREVIEW and APPLY: photograph this model next, ahead of the bulk run. A model the run already
        // queued is pulled forward rather than added twice.
        internal void Request(CustomAvatarModel model, string root)
        {
            if (!Needs(model, root) || IsActive(model)) return;
            if (_queued.Contains(model.Id))
            {
                for (int i = 0; i < _bulk.Count; i++)
                {
                    if (!SameModel(_bulk[i], model)) continue;
                    _bulk.RemoveAt(i);
                    _soon.Enqueue(model);
                    return;
                }
                // Already waiting for the next frame.
                return;
            }
            _ = _queued.Add(model.Id);
            _soon.Enqueue(model);
        }

        // The Mod settings button: take on every model that still has no picture. A second press adds
        // only what the first run has not reached, so it never repeats work or restarts the run.
        internal int AddMissing(IEnumerable<CustomAvatarModel> models, string root)
        {
            if (models == null) return 0;
            int added = 0;
            foreach (CustomAvatarModel model in models)
            {
                if (!Needs(model, root) || IsActive(model)) continue;
                if (!_runIds.Add(model.Id)) continue;
                BulkTotal++;
                added++;
                // A model a preview already queued still counts as run work; it is photographed once.
                if (!_queued.Add(model.Id)) continue;
                _bulk.Add(model);
            }
            return added;
        }

        // The model to photograph next, or false when there is nothing to do yet: a request is served
        // immediately, while the bulk run waits out the interval that keeps it from hitching the game
        // and stops entirely while it is not allowed to work (a performance is running).
        internal bool TryTake(float now, float interval, string root, bool bulkPaused,
            out CustomAvatarModel model, out bool fromBulk)
        {
            model = null;
            fromBulk = false;
            if (_active != null) return false;

            while (_soon.Count > 0)
            {
                CustomAvatarModel candidate = _soon.Dequeue();
                _ = _queued.Remove(candidate.Id);
                // A picture captured in the meantime makes this entry stale.
                if (!Needs(candidate, root)) continue;
                _active = candidate;
                model = candidate;
                return true;
            }

            if (bulkPaused) return false;
            if (now < _nextBulkAt) return false;
            // Entries whose model was photographed by other means (or is gone) are dropped as they are
            // reached, which keeps this to one picture check per capture instead of one per queued model.
            while (_bulk.Count > 0)
            {
                CustomAvatarModel next = _bulk[0];
                _bulk.RemoveAt(0);
                _ = _queued.Remove(next.Id);
                if (!Needs(next, root))
                {
                    _ = _runIds.Remove(next.Id);
                    continue;
                }
                _active = next;
                _nextBulkAt = now + interval;
                model = next;
                fromBulk = true;
                return true;
            }
            return false;
        }

        // Frees the camera and reports whether the model belonged to the bulk run.
        internal bool Complete(bool failed)
        {
            if (_active == null) return false;
            bool inRun = _runIds.Remove(_active.Id);
            if (inRun)
            {
                if (failed) _runFailed++;
                else _runCaptured++;
            }
            _active = null;
            return inRun;
        }

        // True once, right after a bulk run has nothing left to owe, reporting what it did. A failed
        // model is not retried until the button is pressed again.
        internal bool TryFinishBulk(out int total, out int captured, out int failed)
        {
            total = BulkTotal;
            captured = _runCaptured;
            failed = _runFailed;
            if (BulkTotal == 0 || _runIds.Count > 0) return false;
            BulkTotal = 0;
            _runCaptured = 0;
            _runFailed = 0;
            return true;
        }

        private bool IsActive(CustomAvatarModel model) => _active != null && SameModel(_active, model);

        private static bool SameModel(CustomAvatarModel a, CustomAvatarModel b) =>
            a == b || (a != null && b != null && string.Equals(a.Id, b.Id, StringComparison.OrdinalIgnoreCase));
    }
}
