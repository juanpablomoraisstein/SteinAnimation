using SteinAnimation.Core.Dock;

namespace SteinAnimation.Core.Settings;

/// <summary>Dock Magnification options. Independent from the genie effect.</summary>
public sealed class DockSettings
{
    /// <summary>Largest scale at which magnified icons still do not overlap their neighbours.</summary>
    public const double ScaleLimit = 1.8;
    public const double MinRadius = 0.5;
    public const double MaxRadius = 5;

    public bool Enabled { get; set; } = true;

    /// <summary>0..1; 1 reaches <see cref="ScaleLimit"/>.</summary>
    public double Intensity { get; set; } = 0.85;

    /// <summary>Number of neighbouring icons affected on each side.</summary>
    public double Radius { get; set; } = 2;

    /// <summary>0..1. How quickly icons follow the cursor.</summary>
    public double Speed { get; set; } = 0.6;

    /// <summary>0..1. 0 = straight slopes, 1 = bell-shaped wave.</summary>
    public double Smoothness { get; set; } = 0.8;

    [System.Text.Json.Serialization.JsonIgnore]
    public DockWaveShape Shape => new(1 + (ScaleLimit - 1) * Intensity, Radius, Smoothness);

    /// <summary>Time constant of the easing: 63% of the way in this many milliseconds.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public double TimeConstantMs => 160 - 135 * Speed;

    public DockSettings Clone() => (DockSettings)MemberwiseClone();
}
