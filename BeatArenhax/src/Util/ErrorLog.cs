using System;
using System.Collections.Generic;

namespace BeatArenhax
{
    /// <summary>Error logging for steps that run per frame or per note, so one failure cannot flood the log.</summary>
    internal static class ErrorLog
    {
        private const int MaxCauses = 256;
        private const long RepeatMs = 10_000;

        private static readonly HashSet<string> Causes = [];
        private static readonly Dictionary<string, long> NextLog = [];

        /// <summary>Logs each distinct failure of <paramref name="context"/> once.</summary>
        internal static void Once(string context, Exception e)
        {
            lock (Causes)
            {
                if (Causes.Count >= MaxCauses || !Causes.Add($"{context}|{e.GetType().FullName}|{e.Message}")) return;
            }
            Plugin.L.LogError($"{context} failed (repeats are not logged): {e}");
        }

        /// <summary>Logs failures of <paramref name="context"/> at most every 10 seconds.</summary>
        internal static void Throttled(string context, Exception e)
        {
            long now = Environment.TickCount64;
            lock (NextLog)
            {
                if (NextLog.TryGetValue(context, out long next) && now < next) return;
                NextLog[context] = now + RepeatMs;
            }
            Plugin.L.LogError($"{context} failed (repeats are suppressed for 10 s): {e}");
        }

        /// <summary>Runs one independent step: a failure is logged and does not stop the steps after it.</summary>
        internal static void Run(string name, Action step)
        {
            try { step(); }
            catch (Exception e) { Plugin.L.LogError($"{name} failed: {e}"); }
        }

        /// <summary>Like <see cref="Run"/>, for steps that run every frame.</summary>
        internal static void RunEveryFrame(string name, Action step)
        {
            try { step(); }
            catch (Exception e) { Throttled(name, e); }
        }
    }
}
