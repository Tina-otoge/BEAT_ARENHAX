using System;

namespace BeatArenhax.CustomSongs
{
    internal static class TemplateSelection
    {
        internal static int ChooseIndex(int count, Func<int, int> next)
        {
            if (count <= 0) throw new InvalidOperationException("No compatible template songs are available.");
            int index = next(count);
            return index < 0 || index >= count ? throw new InvalidOperationException("Template random index is out of range.") : index;
        }

        internal static bool Compatible(int id, string cue, int dataType, int thirdPlayType,
            int expectedDataType, int expectedThirdPlayType) =>
            id >= 0 && id < SongIds.Limit && !string.IsNullOrWhiteSpace(cue)
            && dataType == expectedDataType && thirdPlayType == expectedThirdPlayType;
    }
}
