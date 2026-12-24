using System;
using System.Runtime.InteropServices;
using BepInEx.Preloader.Core.Patching;

namespace BeatArenhax.Preloader
{
    /// <summary>
    /// --do-not-focus-window: opens the game window behind the others without activating it.
    /// This is a preloader patcher because regular plugins load after Unity has created its window.
    /// Only calls made by Unity and Direct3D are redirected, so Alt-Tab, clicks and the taskbar still focus the window.
    /// </summary>
    [PatcherPluginInfo("beatarenhax.preloader", "BEAT ARENHAX Preloader", "2.0.0")]
    public unsafe class WindowFocusPatcher : BasePatcher
    {
        private const int SwShowNormal = 1, SwShowMaximized = 3, SwShowNoActivate = 4, SwShow = 5, SwShowNa = 8, SwRestore = 9, SwShowDefault = 10;
        private const uint SwpNoSize = 0x1, SwpNoMove = 0x2, SwpNoActivate = 0x10;
        private const uint PageReadWrite = 0x04;
        private static readonly IntPtr HwndBottom = new(1);

        public override void Initialize()
        {
            if (!LaunchOptions.Parse(Environment.GetCommandLineArgs()).DoNotFocusWindow) return;
            try
            {
                IntPtr unity = GetModuleHandle("UnityPlayer.dll");
                if (unity == IntPtr.Zero) throw new DllNotFoundException("UnityPlayer.dll is not loaded");
                IntPtr setWindowPos = (IntPtr)(delegate* unmanaged<IntPtr, IntPtr, int, int, int, int, uint, int>)&SetWindowPosHook;
                IntPtr setForegroundWindow = (IntPtr)(delegate* unmanaged<IntPtr, int>)&SetForegroundWindowHook;
                Redirect(unity, "ShowWindow", (IntPtr)(delegate* unmanaged<IntPtr, int, int>)&ShowWindowHook);
                Redirect(unity, "SetWindowPos", setWindowPos);
                Redirect(unity, "SetForegroundWindow", setForegroundWindow);
                Redirect(unity, "SetFocus", (IntPtr)(delegate* unmanaged<IntPtr, IntPtr>)&SetFocusHook);
                // Direct3D activates the window while Unity creates its swap chain. Unity loads dxgi.dll later, so load it now.
                IntPtr dxgi = NativeLibrary.Load("dxgi.dll");
                Redirect(dxgi, "SetWindowPos", setWindowPos);
                Redirect(dxgi, "SetForegroundWindow", setForegroundWindow);
                Log.LogInfo(LaunchOptions.DoNotFocusWindowFlag + ": the game window will open in the background");
            }
            catch (Exception e) { Log.LogError(LaunchOptions.DoNotFocusWindowFlag + " failed: " + e); }
        }

        // Once the user has focused the window, every call goes through unchanged.
        private static bool IsFocused(IntPtr window) => GetForegroundWindow() == window;

        [UnmanagedCallersOnly]
        private static int ShowWindowHook(IntPtr window, int command)
        {
            if (IsFocused(window)) return ShowWindow(window, command);
            int background = command switch
            {
                SwShowNormal or SwRestore or SwShowDefault => SwShowNoActivate,
                SwShow or SwShowMaximized => SwShowNa,
                _ => command
            };
            if (background == command) return ShowWindow(window, command);
            // Also before showing, so that the window never flashes over the others.
            _ = SetWindowPos(window, HwndBottom, 0, 0, 0, 0, SwpNoSize | SwpNoMove | SwpNoActivate);
            int result = ShowWindow(window, background);
            _ = SetWindowPos(window, HwndBottom, 0, 0, 0, 0, SwpNoSize | SwpNoMove | SwpNoActivate);
            return result;
        }

        [UnmanagedCallersOnly]
        private static int SetWindowPosHook(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags) =>
            IsFocused(window)
                ? SetWindowPos(window, after, x, y, width, height, flags)
                : SetWindowPos(window, HwndBottom, x, y, width, height, flags | SwpNoActivate);

        [UnmanagedCallersOnly]
        private static int SetForegroundWindowHook(IntPtr window) => IsFocused(window) ? SetForegroundWindow(window) : 1;

        [UnmanagedCallersOnly]
        private static IntPtr SetFocusHook(IntPtr window) => IsFocused(window) ? SetFocus(window) : IntPtr.Zero;

        private void Redirect(IntPtr module, string function, IntPtr replacement)
        {
            byte* image = (byte*)module;
            // PE32+ data directories: 1 = imports, 13 = delay-loaded imports.
            uint* directories = (uint*)(image + *(int*)(image + 0x3C) + 24 + 112);
            bool found = false;
            if (directories[1 * 2] != 0)
            {
                for (uint* d = (uint*)(image + directories[1 * 2]); d[3] != 0; d += 5)
                    found |= RedirectIn(image, names: d[0], addresses: d[4], function, replacement);
            }
            if (directories[13 * 2] != 0)
            {
                for (uint* d = (uint*)(image + directories[13 * 2]); d[1] != 0; d += 8)
                    found |= RedirectIn(image, names: d[4], addresses: d[3], function, replacement);
            }
            // Expected with other Direct3D implementations, such as Proton's.
            if (!found) Log.LogWarning($"{LaunchOptions.DoNotFocusWindowFlag}: no {function} import to redirect; the window may still take focus");
        }

        private static bool RedirectIn(byte* image, uint names, uint addresses, string function, IntPtr replacement)
        {
            if (names == 0) return false;
            long* name = (long*)(image + names);
            IntPtr* address = (IntPtr*)(image + addresses);
            for (; *name != 0; name++, address++)
            {
                // Negative entries are imports by ordinal; named ones start with a 2-byte hint.
                if (*name < 0 || Marshal.PtrToStringAnsi((IntPtr)(image + *name + 2)) != function) continue;
                if (!VirtualProtect((IntPtr)address, (UIntPtr)IntPtr.Size, PageReadWrite, out uint previous))
                    throw new InvalidOperationException($"Cannot patch {function} (Win32 error {Marshal.GetLastWin32Error()})");
                *address = replacement;
                _ = VirtualProtect((IntPtr)address, (UIntPtr)IntPtr.Size, previous, out _);
                return true;
            }
            return false;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint protection, out uint previous);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern int ShowWindow(IntPtr window, int command);
        [DllImport("user32.dll")] private static extern int SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] private static extern int SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern IntPtr SetFocus(IntPtr window);
    }
}
