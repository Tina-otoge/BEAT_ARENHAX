using System;
using NAudio.Wave;

namespace BeatArenhax.Audio
{
    /// <summary>A decoder that owns its source, knows its length and can start reading at any time.</summary>
    internal interface ISeekableSampleProvider : ISampleProvider, IDisposable
    {
        TimeSpan TotalTime { get; }
        void Seek(TimeSpan time);
    }

    /// <summary>
    /// Shared read loop for decoders that produce audio one block at a time (XA and Microsoft ADPCM).
    /// Derived classes fill <see cref="Decoded"/> in <see cref="ReadBlock"/>.
    /// </summary>
    internal abstract class BlockSampleProvider : ISeekableSampleProvider
    {
        /// <summary>Interleaved float samples of the current block.</summary>
        protected float[] Decoded;
        /// <summary>Next unread sample in <see cref="Decoded"/>.</summary>
        protected int BlockOffset;
        /// <summary>Number of valid samples in <see cref="Decoded"/>; equal to <see cref="BlockOffset"/> when a new block is needed.</summary>
        protected int BlockSamples;
        /// <summary>Interleaved samples returned so far.</summary>
        protected long Position;

        public WaveFormat WaveFormat { get; protected set; }

        /// <summary>Total number of sample frames in the stream.</summary>
        protected abstract long TotalFrames { get; }

        public TimeSpan TotalTime => TimeSpan.FromSeconds((double)TotalFrames / WaveFormat.SampleRate);

        /// <summary>Decodes the next block into <see cref="Decoded"/>, sets <see cref="BlockSamples"/> and resets <see cref="BlockOffset"/>.</summary>
        protected abstract void ReadBlock();

        public int Read(float[] buffer, int offset, int count)
        {
            ArgumentNullException.ThrowIfNull(buffer);
            if (offset < 0 || count < 0 || offset > buffer.Length - count)
                throw new ArgumentOutOfRangeException(nameof(count));
            count -= count % WaveFormat.Channels;
            int remaining = (int)Math.Min(count, (TotalFrames * WaveFormat.Channels) - Position);
            int filled = 0;
            while (filled < remaining)
            {
                if (BlockOffset == BlockSamples) ReadBlock();
                int n = Math.Min(remaining - filled, BlockSamples - BlockOffset);
                Array.Copy(Decoded, BlockOffset, buffer, offset + filled, n);
                BlockOffset += n;
                Position += n;
                filled += n;
            }
            return filled;
        }

        public abstract void Seek(TimeSpan time);

        public abstract void Dispose();
    }
}
