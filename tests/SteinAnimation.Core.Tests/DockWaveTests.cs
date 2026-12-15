using SteinAnimation.Core.Dock;
using SteinAnimation.Core.Geometry;
using SteinAnimation.Core.Settings;

namespace SteinAnimation.Core.Tests;

public class DockWaveTests
{
    private static readonly DockWaveShape Shape = new(1.6, 2, 0.8);
    private static readonly RectI[] Buttons = [.. Enumerable.Range(0, 9).Select(i => new RectI(700 + i * 44, 0, 744 + i * 44, 48))];

    private static double[] ScalesAt(double cursor, DockWaveShape shape) =>
        [.. Buttons.Select(b => DockWave.Scale(cursor - (b.Left + b.Right) / 2.0, DockWave.Pitch(Buttons), shape))];

    [Fact]
    public void IconUnderTheCursor_ReachesTheMaximumScale() => Assert.Equal(1.6, DockWave.Scale(0, 44, Shape), 9);

    [Theory]
    [InlineData(0)]
    [InlineData(0.5)]
    [InlineData(1)]
    public void Scale_DecreasesWithDistanceAndEndsAtOne(double smoothness)
    {
        var shape = Shape with { Smoothness = smoothness };
        var previous = double.MaxValue;
        for (var d = 0.0; d <= 200; d += 2)
        {
            var scale = DockWave.Scale(d, 44, shape);
            Assert.True(scale <= previous);
            Assert.InRange(scale, 1, 1.6);
            Assert.Equal(scale, DockWave.Scale(-d, 44, shape), 12); // same on both sides
            previous = scale;
        }

        Assert.Equal(1, DockWave.Scale(44 * 2.5, 44, shape), 9);
    }

    [Fact]
    public void Wave_NeighboursGrowLessAndSymmetrically()
    {
        var s = ScalesAt(700 + 4 * 44 + 22, Shape);
        Assert.Equal(1.6, s[4], 9);
        Assert.True(s[4] > s[3] && s[3] > s[2] && s[2] > 1);
        Assert.Equal(s[3], s[5], 9);
        Assert.Equal(1, s[0], 9);
    }

    [Fact]
    public void Wave_FollowsTheCursorWithoutJumps()
    {
        var previous = ScalesAt(650, Shape);
        for (var x = 651.0; x < 1150; x++)
        {
            var current = ScalesAt(x, Shape);
            Assert.All(current.Zip(previous), pair => Assert.True(Math.Abs(pair.First - pair.Second) < 0.03));
            previous = current;
        }
    }

    [Fact]
    public void Radius_ControlsHowManyNeighboursGrow()
    {
        int Grown(double radius) => ScalesAt(700 + 4 * 44 + 22, Shape with { RadiusIcons = radius }).Count(s => s > 1.0001);
        Assert.Equal(1, Grown(0.5));
        Assert.Equal(3, Grown(1));
        Assert.Equal(5, Grown(2));
    }

    [Fact]
    public void MaximumIntensity_DoesNotMakeIconsOverlap()
    {
        var shape = new DockSettings { Intensity = 1, Radius = DockSettings.MaxRadius }.Shape;
        var icons = Buttons.Select(DockWave.IconArea).Zip(ScalesAt(700 + 4 * 44 + 22, shape), DockWave.Magnify).ToArray();
        for (var i = 1; i < icons.Length; i++)
        {
            // The crop has a 6 px margin for badges on each side of the 24 px icon.
            var gap = icons[i].Left - icons[i - 1].Right + (icons[i].Width + icons[i - 1].Width) / 6;
            Assert.True(gap >= 0, $"{icons[i - 1]} {icons[i]}");
        }
    }

    [Theory]
    [InlineData(double.NaN, 100)]
    [InlineData(double.PositiveInfinity, 100)]
    [InlineData(10, 0)]
    [InlineData(10, double.NaN)]
    public void Falloff_InvalidInputMeansNoEffect(double distance, double radius) =>
        Assert.Equal(0, DockWave.Falloff(distance, radius, 0.5));

    [Fact]
    public void Transition_IsSmoothMonotonicAndLandsOnTheTarget()
    {
        var value = 1.0;
        var steps = 0;
        while (value != 1.6 && steps++ < 1000)
        {
            var next = DockWave.Approach(value, 1.6, 8, 60);
            Assert.InRange(next, value, 1.6);
            Assert.True(next - value < 0.1);
            value = next;
        }

        Assert.Equal(1.6, value);
        Assert.Equal(1, Enumerable.Range(0, 200).Aggregate(value, (v, _) => DockWave.Approach(v, 1, 8, 60)));
    }

    [Fact]
    public void Transition_DoesNotDependOnTheFrameRate()
    {
        var slow = DockWave.Approach(1, 1.6, 40, 60);
        var fast = Enumerable.Range(0, 10).Aggregate(1.0, (v, _) => DockWave.Approach(v, 1.6, 4, 60));
        Assert.Equal(slow, fast, 6);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void IconArea_FollowsTheDpiScale(double dpi)
    {
        var button = new RectD(100 * dpi, 0, 144 * dpi, 48 * dpi).ToRectI();
        var icon = DockWave.IconArea(button);
        Assert.InRange(icon.Width, 36 * dpi - 1, 36 * dpi + 1);
        Assert.InRange(icon.Bottom, 38 * dpi - 1, 38 * dpi + 1);
        Assert.Equal((button.Left + button.Right) / 2.0, (icon.Left + icon.Right) / 2.0, 0.6);
    }

    [Theory]
    [InlineData(1.0, 0, 1032)]
    [InlineData(1.0, -1080, 1454)] // second monitor, negative coordinates
    [InlineData(1.5, 0, 2000)]
    public void Magnify_CoversTheNativeIconAndStaysInsideTheBar(double dpi, int x, int y)
    {
        var button = new RectD(300 * dpi, 0, 344 * dpi, 48 * dpi).ToRectI().Offset(x, y);
        var icon = DockWave.IconArea(button);
        for (var s = 1.0; s <= 1.8; s += 0.01)
        {
            var big = DockWave.Magnify(icon, s);
            Assert.True(big.Left <= icon.Left && big.Right >= icon.Right && big.Top <= icon.Top && big.Bottom >= icon.Bottom, $"{s}: {big}");
            Assert.True(big.Bottom <= button.Bottom);

            // The picture itself starts 5 px below the crop, which leaves room for badges.
            Assert.True(big.Top + 5 * dpi * s >= button.Top - 2 * dpi, $"{s}: {big}");
        }
    }

    [Fact]
    public void CarryOver_KeepsScalesByPositionWhenButtonsChange()
    {
        double[] scales = [1, 1, 1.2, 1.6, 1.2, 1, 1, 1, 1];
        Assert.Equal(scales, DockWave.CarryOver(Buttons, scales, Buttons));

        // An app was closed: a centered taskbar shifts by half a button.
        RectI[] fewer = [.. Buttons.Take(8).Select(b => b.Offset(20, 0))];
        var moved = DockWave.CarryOver(Buttons, scales, fewer);
        Assert.Equal(8, moved.Length);
        Assert.Equal(1.6, moved[3]);
        Assert.Equal([1.0, 1.0], DockWave.CarryOver([], [], Buttons[..2]));
    }

    [Fact]
    public void Speed_HigherMeansFaster() =>
        Assert.True(new DockSettings { Speed = 1 }.TimeConstantMs < new DockSettings { Speed = 0 }.TimeConstantMs);
}
