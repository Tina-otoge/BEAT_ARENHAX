using System;
using BepInEx.Preloader.Core.Patching;

namespace BeatArenhax.Preloader
{
    /// <summary>
    /// --player-pose: starts the game without VR. OpenVR looks for its runtime in the VR_OVERRIDE folder, so a folder
    /// that does not exist makes it report no runtime, which the game accepts. Only this process sees the variable.
    /// This is a preloader patcher because Unity starts VR before regular plugins load, and stopping VR afterwards
    /// crashes Unity now and then.
    /// </summary>
    [PatcherPluginInfo("beatarenhax.preloader.headset", "BEAT ARENHAX Headset Preloader", "2.0.0")]
    public class HeadsetPatcher : BasePatcher
    {
        public override void Initialize()
        {
            if (LaunchOptions.Parse(Environment.GetCommandLineArgs()).PlayerPose == null) return;
            Environment.SetEnvironmentVariable("VR_OVERRIDE", @"C:\beatarenhax-no-vr");
            Log.LogInfo(LaunchOptions.PlayerPoseFlag + ": the game starts without VR");
        }
    }
}
