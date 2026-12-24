namespace BeatArenhax
{
    /// <summary>The latest judge, shown for a moment. A new one first blanks the text, so that every hit is visible.</summary>
    internal sealed class JudgeFlash
    {
        internal const float ShownSeconds = 0.5f;
        internal const float BlankSeconds = 0.05f;

        private string _text = "";
        private float _from;
        private float _until;

        /// <summary>Records a hit; times are in seconds.</summary>
        internal void Hit(string text, float now)
        {
            // Hits during the blank do not extend it, or fast notes would never show anything.
            if (now >= _from) _from = now < _until ? now + BlankSeconds : now;
            _text = text;
            _until = _from + ShownSeconds;
        }

        internal string TextAt(float now) => now >= _from && now < _until ? _text : "";

        internal void Clear() => _from = _until = 0f;
    }
}
