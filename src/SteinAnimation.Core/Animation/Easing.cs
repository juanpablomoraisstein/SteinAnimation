namespace SteinAnimation.Core.Animation;

public enum EasingKind
{
    Linear,
    EaseInQuad,
    EaseOutQuad,
    EaseInOutQuad,
    EaseInCubic,
    EaseOutCubic,
    EaseInOutCubic,
    EaseInOutSine,
    EaseInOutQuint,
}

/// <summary>Easing functions mapping linear time 0..1 to progress 0..1. All are monotonic.</summary>
public static class Easing
{
    public static double Apply(EasingKind kind, double t)
    {
        t = double.IsNaN(t) ? 0 : Math.Clamp(t, 0, 1);
        return kind switch
        {
            EasingKind.Linear => t,
            EasingKind.EaseInQuad => t * t,
            EasingKind.EaseOutQuad => 1 - (1 - t) * (1 - t),
            EasingKind.EaseInOutQuad => t < 0.5 ? 2 * t * t : 1 - Math.Pow(-2 * t + 2, 2) / 2,
            EasingKind.EaseInCubic => t * t * t,
            EasingKind.EaseOutCubic => 1 - Math.Pow(1 - t, 3),
            EasingKind.EaseInOutCubic => t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2,
            EasingKind.EaseInOutSine => -(Math.Cos(Math.PI * t) - 1) / 2,
            EasingKind.EaseInOutQuint => t < 0.5 ? 16 * Math.Pow(t, 5) : 1 - Math.Pow(-2 * t + 2, 5) / 2,
            _ => t,
        };
    }

    /// <summary>Hermite smoothstep on 0..1.</summary>
    public static double SmoothStep(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }
}
