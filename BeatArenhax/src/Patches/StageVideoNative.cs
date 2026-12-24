using System;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;

namespace BeatArenhax
{
    internal static partial class StageVideoPatches
    {
        // VideoPlayer's managed API was stripped from this game. Use Unity 2019.4's
        // named internal calls, never version-specific native offsets or modified interop DLLs.
        private sealed class NativeVideo
        {
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void ActionCall(IntPtr player);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate byte BoolCall(IntPtr player);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate IntPtr ObjectCall(IntPtr player);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void IntCall(IntPtr player, int value);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void ByteCall(IntPtr player, byte value);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void DoubleCall(IntPtr player, double value);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void StringCall(IntPtr player, IntPtr value);

            internal readonly ActionCall Prepare = Resolve<ActionCall>("Prepare");
            internal readonly ActionCall Play = Resolve<ActionCall>("Play");
            internal readonly ActionCall Pause = Resolve<ActionCall>("Pause");
            internal readonly ActionCall Stop = Resolve<ActionCall>("Stop");
            private readonly BoolCall _prepared = Resolve<BoolCall>("get_isPrepared");
            internal readonly ObjectCall GetTexture = Resolve<ObjectCall>("get_texture");
            internal readonly IntCall SetSource = Resolve<IntCall>("set_source");
            internal readonly IntCall SetAudioMode = Resolve<IntCall>("set_audioOutputMode");
            internal readonly IntCall SetRenderMode = Resolve<IntCall>("set_renderMode");
            internal readonly IntCall SetTimeReference = Resolve<IntCall>("set_timeReference");
            internal readonly ByteCall SetPlayOnAwake = Resolve<ByteCall>("set_playOnAwake");
            internal readonly ByteCall SetLooping = Resolve<ByteCall>("set_isLooping");
            internal readonly DoubleCall SetTime = Resolve<DoubleCall>("set_time");
            internal readonly DoubleCall SetReferenceTime = Resolve<DoubleCall>("set_externalReferenceTime");
            internal readonly StringCall SetUrl = Resolve<StringCall>("set_url");

            internal bool Prepared(IntPtr player) => _prepared(player) != 0;

            private static T Resolve<T>(string method) where T : Delegate =>
                IL2CPP.ResolveICall<T>("UnityEngine.Video.VideoPlayer::" + method);
        }
    }
}
