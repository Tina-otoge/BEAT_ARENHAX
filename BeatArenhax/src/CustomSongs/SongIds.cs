namespace BeatArenhax.CustomSongs
{
    /// <summary>Music ID ranges shared by the song library, template selection and the music-list patches.</summary>
    internal static class SongIds
    {
        /// <summary>Exclusive upper bound of the game's music ID space; IDs at or above it are not valid songs.</summary>
        internal const int Limit = 8000;

        /// <summary>Highest ID a custom song may receive.</summary>
        internal const int MaxCustom = Limit - 1;
    }
}
