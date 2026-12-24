using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace BeatArenhax
{
    /// <summary>
    /// --screenshot: saves the game's own desktop window at the --screenshot-at times. Windows draws the copy, so it
    /// works behind other windows. Unity's ScreenCapture is not used: in VR it saves a stretched headset eye.
    /// </summary>
    internal static class DemoScreenshots
    {
        private const uint ClientOnly = 1;
        private const uint RenderFullContent = 2;

        [StructLayout(LayoutKind.Sequential)]
        private struct Rectangle
        {
            internal int Left;
            internal int Top;
            internal int Right;
            internal int Bottom;
        }

        // BITMAPINFOHEADER
        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapHeader
        {
            internal uint Size;
            internal int Width;
            internal int Height;
            internal ushort Planes;
            internal ushort BitCount;
            internal uint Compression;
            internal uint ImageSize;
            internal int HorizontalResolution;
            internal int VerticalResolution;
            internal uint ColorsUsed;
            internal uint ColorsImportant;
        }

        private static int _next;

        internal static void Update()
        {
            LaunchOptions launch = Plugin.Launch;
            if (launch.ScreenshotPath == null || _next >= launch.ScreenshotTimes.Length || DebugCommands.Clock is not float clock
                || clock < launch.ScreenshotTimes[_next]) return;
            // Several times: name-1.png, name-2.png...
            string path = Path.GetFullPath(Path.Combine(Plugin.GameDir, launch.ScreenshotPath));
            _next++;
            if (launch.ScreenshotTimes.Length > 1) path = $"{path[..^4]}-{_next}.png";
            try
            {
                _ = Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, CaptureWindow());
                Plugin.L.LogInfo(string.Create(CultureInfo.InvariantCulture, $"Screenshot at {clock:0.000} s: {path}"));
            }
            finally
            {
                if (_next == launch.ScreenshotTimes.Length && launch.QuitAfterScreenshot) Plugin.QuitGame();
            }
        }

        private static byte[] CaptureWindow()
        {
            using Process process = Process.GetCurrentProcess();
            IntPtr window = process.MainWindowHandle;
            if (window == IntPtr.Zero || !GetClientRect(window, out Rectangle client)) throw new Win32Exception();
            int width = client.Right, height = client.Bottom;
            // A positive height stores the bottom row first, which is Unity's order.
            BitmapHeader header = new()
            {
                Size = (uint)Marshal.SizeOf<BitmapHeader>(),
                Width = width,
                Height = height,
                Planes = 1,
                BitCount = 32,
            };
            IntPtr context = CreateCompatibleDC(IntPtr.Zero);
            IntPtr bitmap = CreateDIBSection(context, ref header, 0, out IntPtr bits, IntPtr.Zero, 0);
            try
            {
                if (bitmap == IntPtr.Zero) throw new Win32Exception();
                _ = SelectObject(context, bitmap);
                if (!PrintWindow(window, context, ClientOnly | RenderFullContent)) throw new Win32Exception();
                byte[] pixels = new byte[width * height * 4];
                Marshal.Copy(bits, pixels, 0, pixels.Length);
                return Encode(pixels, width, height);
            }
            finally
            {
                _ = DeleteDC(context);
                _ = DeleteObject(bitmap);
            }
        }

        private static unsafe byte[] Encode(byte[] pixels, int width, int height)
        {
            // GDI leaves the alpha bytes at 0.
            for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
            Texture2D texture = new(width, height, TextureFormat.BGRA32, false);
            try
            {
                fixed (byte* data = pixels) texture.LoadRawTextureData((IntPtr)data, pixels.Length);
                return ImageConversion.EncodeToPNG(texture);
            }
            finally { UnityEngine.Object.Destroy(texture); }
        }

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetClientRect(IntPtr window, out Rectangle rectangle);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PrintWindow(IntPtr window, IntPtr context, uint flags);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr CreateCompatibleDC(IntPtr context);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr CreateDIBSection(IntPtr context, ref BitmapHeader header, uint usage, out IntPtr bits, IntPtr section, uint offset);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr context, IntPtr item);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteDC(IntPtr context);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteObject(IntPtr item);
    }
}
