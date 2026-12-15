using SteinAnimation.Core.Geometry;

namespace SteinAnimation.Core.Dock;

/// <summary>Shape of the magnification wave around the cursor.</summary>
/// <param name="MaxScale">Scale of the icon right under the cursor (1 = no magnification).</param>
/// <param name="RadiusIcons">How many neighbours grow on each side.</param>
/// <param name="Smoothness">0 = straight slopes, 1 = bell-shaped wave.</param>
public readonly record struct DockWaveShape(double MaxScale, double RadiusIcons, double Smoothness);

/// <summary>Pure math of the Dock Magnification effect. All lengths are physical pixels.</summary>
public static class DockWave
{
    /// <summary>Taskbar metrics the icon position is derived from: a 48 px button with a 24 px icon.</summary>
    private const double ReferenceButton = 48;
    private const double IconHalfWidth = 18;
    private const double IconTop = 17;
    private const double IconBottom = 14;

    private const double GrowDownShare = 0.3;
    private const double SettleEpsilon = 0.002;

    /// <summary>Strength of the effect (0..1) at a distance from the cursor.</summary>
    public static double Falloff(double distance, double radius, double smoothness)
    {
        if (!(radius > 0) || !double.IsFinite(distance))
        {
            return 0;
        }

        var d = Math.Abs(distance) / radius;
        if (d >= 1)
        {
            return 0;
        }

        var bell = 0.5 + 0.5 * Math.Cos(Math.PI * d);
        var s = Math.Clamp(smoothness, 0, 1);
        return (1 - d) * (1 - s) + bell * s;
    }

    /// <summary>Scale an icon should have when its center is <paramref name="distance"/> away from the cursor.</summary>
    public static double Scale(double distance, double iconPitch, DockWaveShape shape) =>
        1 + (Math.Max(1, shape.MaxScale) - 1) * Falloff(distance, iconPitch * (shape.RadiusIcons + 0.5), shape.Smoothness);

    /// <summary>
    /// Moves <paramref name="current"/> towards <paramref name="target"/>. Exponential, so the motion
    /// is the same at any frame rate; lands exactly on the target once the difference is invisible.
    /// </summary>
    public static double Approach(double current, double target, double elapsedMs, double timeConstantMs)
    {
        if (Math.Abs(target - current) < SettleEpsilon || timeConstantMs <= 0)
        {
            return target;
        }

        return current + (target - current) * (1 - Math.Exp(-Math.Max(0, elapsedMs) / timeConstantMs));
    }

    /// <summary>
    /// The part of a taskbar button that holds the icon and its badge, without the running
    /// indicator. Derived from the button height, so it follows the monitor's DPI scale.
    /// </summary>
    public static RectI IconArea(RectI button)
    {
        var k = button.Height / ReferenceButton;
        var cx = (button.Left + button.Right) / 2.0;
        var cy = (button.Top + button.Bottom) / 2.0;
        return new RectD(cx - IconHalfWidth * k, cy - IconTop * k, cx + IconHalfWidth * k, cy + IconBottom * k).ToRectI();
    }

    /// <summary>Where the taskbar draws the application icon itself, without room for badges.</summary>
    public static RectI PlainIcon(RectI button)
    {
        var size = (int)Math.Round(24 * button.Height / ReferenceButton);
        var left = (int)Math.Round((button.Left + button.Right - size) / 2.0);
        var top = (int)Math.Round((button.Top + button.Bottom - size) / 2.0);
        return new RectI(left, top, left + size, top + size);
    }

    /// <summary>
    /// Grows an icon mostly upwards and slightly downwards, so that it covers the native icon and
    /// still fits inside the bar at the largest scale instead of spilling over the apps above it.
    /// </summary>
    public static RectD Magnify(RectI icon, double scale)
    {
        var half = icon.Width * scale / 2;
        var cx = (icon.Left + icon.Right) / 2.0;
        var bottom = icon.Bottom + icon.Height * (scale - 1) * GrowDownShare;
        return new RectD(cx - half, bottom - icon.Height * scale, cx + half, bottom);
    }

    /// <summary>Typical distance between neighbouring icons.</summary>
    public static double Pitch(IReadOnlyList<RectI> buttons) =>
        buttons.Count == 0 ? 0 : buttons.Select(b => (double)b.Width).Order().ElementAt(buttons.Count / 2);

    /// <summary>
    /// Carries the current scales over to a changed set of buttons (an app was opened or closed),
    /// matching by position so running icons do not jump.
    /// </summary>
    public static double[] CarryOver(IReadOnlyList<RectI> oldButtons, IReadOnlyList<double> oldScales, IReadOnlyList<RectI> newButtons)
    {
        var scales = new double[newButtons.Count];
        for (var i = 0; i < scales.Length; i++)
        {
            var cx = (newButtons[i].Left + newButtons[i].Right) / 2.0;
            scales[i] = 1;
            for (var j = 0; j < oldButtons.Count; j++)
            {
                if (cx >= oldButtons[j].Left && cx < oldButtons[j].Right)
                {
                    scales[i] = oldScales[j];
                    break;
                }
            }
        }

        return scales;
    }
}
