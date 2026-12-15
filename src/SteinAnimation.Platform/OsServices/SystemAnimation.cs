using SteinAnimation.Platform.Native;
using static SteinAnimation.Platform.Native.NativeMethods;

namespace SteinAnimation.Platform.OsServices;

/// <summary>Reads and changes the Windows "animate windows when minimizing and maximizing" option.</summary>
public static class SystemAnimation
{
    public static bool IsMinimizeAnimationEnabled()
    {
        var info = new ANIMATIONINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<ANIMATIONINFO>() };
        return SystemParametersInfo(SPI_GETANIMATION, info.cbSize, ref info, 0) && info.iMinAnimate != 0;
    }

    /// <summary>
    /// Changes the option for the current session only (not written to the user profile), so a
    /// crash can never leave it permanently changed: it resets at the next sign-in.
    /// </summary>
    public static bool SetMinimizeAnimationEnabled(bool enabled)
    {
        var info = new ANIMATIONINFO
        {
            cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<ANIMATIONINFO>(),
            iMinAnimate = enabled ? 1 : 0,
        };
        return SystemParametersInfo(SPI_SETANIMATION, info.cbSize, ref info, SPIF_SENDCHANGE);
    }

    /// <summary>False when the user turned off "Animation effects" (Accessibility → Visual effects).</summary>
    public static bool AreClientAnimationsEnabled()
    {
        var enabled = true;
        return !SystemParametersInfo(SPI_GETCLIENTAREAANIMATION, 0, ref enabled, 0) || enabled;
    }
}
