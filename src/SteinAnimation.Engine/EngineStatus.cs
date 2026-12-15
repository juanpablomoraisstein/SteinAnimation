using SteinAnimation.Core.Policy;

namespace SteinAnimation.Engine;

public enum EngineStatus
{
    Stopped,
    Running,

    /// <summary>Paused by the user.</summary>
    Paused,

    /// <summary>Windows "Animation effects" is off and the user asked us to respect it.</summary>
    PausedReducedMotion,

    /// <summary>Could not start (e.g. desktop composition unavailable).</summary>
    Faulted,
}

public readonly record struct EngineStats(
    long AnimationsPlayed,
    long AnimationsSkipped,
    long FramesRendered,
    double AverageFrameCpuMs,
    int ActiveAnimations,
    SkipReason LastSkipReason,
    string? LastSkipDetail);
