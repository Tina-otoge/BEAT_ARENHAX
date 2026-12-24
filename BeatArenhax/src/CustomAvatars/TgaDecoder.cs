using System;

namespace BeatArenhax.CustomAvatars
{
    // Minimal TGA decoder to RGBA32 (bottom row first, as Texture2D.LoadRawTextureData expects). 3ds Max / niconico MMD exports and many FBX rips
    // reference .tga textures, which Unity's decoder does not read reliably in this build. Handles the
    // uncompressed and RLE true-colour formats and 8-bit greyscale, at 8/16/24/32 bits per pixel, and
    // both image origins. Returns null for anything unusual so the caller can fall back.
    internal static class TgaDecoder
    {
        internal static byte[] Decode(byte[] file, out int width, out int height)
        {
            width = height = 0;
            try { return DecodeCore(file, out width, out height); }
            catch { return null; }
        }

        private static byte[] DecodeCore(byte[] file, out int width, out int height)
        {
            width = height = 0;
            if (file.Length < 18) return null;
            int idLength = file[0];
            int colorMapType = file[1];
            int imageType = file[2];
            if (colorMapType != 0) return null;
            int bitsPerPixel = file[16];
            int descriptor = file[17];
            width = file[12] | (file[13] << 8);
            height = file[14] | (file[15] << 8);
            if (width <= 0 || height <= 0 || width * (long)height > 64L * 1024 * 1024) return null;

            bool rle = imageType is 10 or 11;
            bool grey = imageType is 3 or 11 or 33;
            if (imageType is not (2 or 3 or 10 or 11 or 33)) return null;
            int bytesPerPixel = bitsPerPixel switch
            {
                32 => 4,
                24 => 3,
                16 => 2,
                8 => 1,
                _ => 0,
            };
            if (bytesPerPixel == 0) return null;
            if (grey && bytesPerPixel != 1 && bytesPerPixel != 2) return null;

            int start = 18 + idLength;
            int pixels = width * height;
            // Size checks come before any allocation, so a header claiming a huge image cannot make the
            // decoder reserve memory the file could never fill. RLE packets carry at most 128 pixels
            // each, so even a perfectly compressed image needs this many bytes.
            long minimum = rle
                ? (pixels + 127L) / 128 * (1 + bytesPerPixel)
                : (long)pixels * bytesPerPixel;
            if (start + minimum > file.Length) return null;

            // Uncompressed pixels are converted straight from the file; RLE is expanded first.
            byte[] source = file;
            int sourceStart = start;
            if (rle)
            {
                source = new byte[pixels * bytesPerPixel];
                sourceStart = 0;
                int position = start;
                int written = 0;
                while (written < pixels)
                {
                    if (position >= file.Length) return null;
                    int header = file[position++];
                    int count = (header & 0x7F) + 1;
                    if (written + count > pixels) count = pixels - written;
                    if ((header & 0x80) != 0)
                    {
                        if (position + bytesPerPixel > file.Length) return null;
                        for (int i = 0; i < count; i++)
                        {
                            Buffer.BlockCopy(file, position, source, (written + i) * bytesPerPixel, bytesPerPixel);
                        }
                        position += bytesPerPixel;
                    }
                    else
                    {
                        int length = count * bytesPerPixel;
                        if (position + length > file.Length) return null;
                        Buffer.BlockCopy(file, position, source, written * bytesPerPixel, length);
                        position += length;
                    }
                    written += count;
                }
            }

            // Bit 5 of the descriptor marks a file whose first row is the top one. Bit 4 mirrors each row.
            bool topDown = (descriptor & 0x20) != 0;
            bool mirrored = (descriptor & 0x10) != 0;
            byte[] rgba = new byte[pixels * 4];
            for (int i = 0; i < pixels; i++)
            {
                int s = sourceStart + (i * bytesPerPixel);
                int row = i / width;
                int column = i - (row * width);
                if (topDown) row = height - 1 - row;
                if (mirrored) column = width - 1 - column;
                int d = ((row * width) + column) * 4;
                switch (bytesPerPixel)
                {
                    case 1:
                        rgba[d] = rgba[d + 1] = rgba[d + 2] = source[s];
                        rgba[d + 3] = 255;
                        break;
                    case 2:
                        {
                            // 5 bits per channel: blue in the lowest bits, then green, red and one attribute bit.
                            int value = source[s] | (source[s + 1] << 8);
                            rgba[d] = Expand5((value >> 10) & 0x1F);
                            rgba[d + 1] = Expand5((value >> 5) & 0x1F);
                            rgba[d + 2] = Expand5(value & 0x1F);
                            rgba[d + 3] = 255;
                            break;
                        }
                    default:
                        rgba[d] = source[s + 2];
                        rgba[d + 1] = source[s + 1];
                        rgba[d + 2] = source[s];
                        rgba[d + 3] = bytesPerPixel == 4 ? source[s + 3] : (byte)255;
                        break;
                }
            }
            return rgba;
        }

        private static byte Expand5(int value) => (byte)((value << 3) | (value >> 2));
    }
}
