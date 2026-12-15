namespace SteinAnimation.Core.Animation;

public enum AnimationDirection
{
    /// <summary>Window goes into the taskbar (progress 0 → 1).</summary>
    Minimize,

    /// <summary>Window comes out of the taskbar (progress 1 → 0).</summary>
    Restore,
}

/// <summary>
/// Maps elapsed time to genie progress. Restore is the exact time-reversal of minimize, and the
/// direction can be flipped mid-flight without a visual jump.
/// </summary>
public sealed class AnimationTimeline
{
    private double _startMs;

    public AnimationTimeline(double durationMs, EasingKind easing, AnimationDirection direction, double nowMs)
    {
        if (double.IsNaN(durationMs) || durationMs <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(durationMs));
        }

        DurationMs = durationMs;
        Easing = easing;
        Direction = direction;
        _startMs = nowMs;
    }

    public double DurationMs { get; }
    public EasingKind Easing { get; }
    public AnimationDirection Direction { get; private set; }

    /// <summary>Linear time fraction 0..1.</summary>
    public double TimeFraction(double nowMs) => Math.Clamp((nowMs - _startMs) / DurationMs, 0, 1);

    public bool IsComplete(double nowMs) => TimeFraction(nowMs) >= 1;

    /// <summary>Genie progress for the mesh: 0 = window fully shown, 1 = inside the taskbar.</summary>
    public double Progress(double nowMs)
    {
        var t = TimeFraction(nowMs);
        return Direction == AnimationDirection.Minimize
            ? Animation.Easing.Apply(Easing, t)
            : Animation.Easing.Apply(Easing, 1 - t);
    }

    /// <summary>Flips direction keeping the current progress continuous.</summary>
    public void Reverse(double nowMs)
    {
        var t = TimeFraction(nowMs);
        Direction = Direction == AnimationDirection.Minimize ? AnimationDirection.Restore : AnimationDirection.Minimize;
        _startMs = nowMs - (1 - t) * DurationMs;
    }
}
