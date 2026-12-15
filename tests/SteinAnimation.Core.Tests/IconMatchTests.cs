using SteinAnimation.Core.Dock;
using SteinAnimation.Core.Geometry;

namespace SteinAnimation.Core.Tests;

public class IconMatchTests
{
    private const int BarWidth = 60;
    private const int BarHeight = 48;
    private static readonly RectI Place = new(18, 12, 42, 36);

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, -1)]
    [InlineData(-1, 1)]
    public void SameIcon_IsFoundWhereItWasDrawn(int dx, int dy)
    {
        var bar = Bar(Place.Offset(dx, dy), swapped: false);
        Assert.Equal(Place.Offset(dx, dy), IconMatch.Find(Art(), bar, BarWidth, BarHeight, Place));
    }

    [Fact]
    public void Badge_DoesNotPreventTheMatch()
    {
        var bar = Bar(Place, swapped: false);
        Fill(bar, new RectI(Place.Right - 10, Place.Top - 4, Place.Right + 4, Place.Top + 10), 0);
        Assert.Equal(Place, IconMatch.Find(Art(), bar, BarWidth, BarHeight, Place));
    }

    [Fact]
    public void AnotherPicture_IsRejected() =>
        Assert.Null(IconMatch.Find(Art(), Bar(Place, swapped: true), BarWidth, BarHeight, Place));

    [Fact]
    public void EmptyOrOutsideArea_IsRejected()
    {
        var bar = Bar(Place, swapped: false);
        Assert.Null(IconMatch.Find(new IconArt(128, new byte[128 * 128 * 4]), bar, BarWidth, BarHeight, Place));
        Assert.Null(IconMatch.Find(Art(), bar, BarWidth, BarHeight, Place.Offset(100, 0)));
        Assert.Null(IconMatch.Find(Art(), bar, BarWidth, BarHeight, default));
    }

    [Theory]
    [InlineData(48)]
    [InlineData(60)]
    [InlineData(72)]
    [InlineData(96)]
    public void PlainIcon_IsCenteredInsideTheCrop(int height)
    {
        var button = new RectI(100, 0, 100 + height * 11 / 12, height);
        var icon = DockWave.PlainIcon(button);
        var crop = DockWave.IconArea(button);
        Assert.Equal(height / 2, icon.Width);
        Assert.InRange(icon.Left + icon.Right - button.Left - button.Right, -1, 1);
        Assert.True(icon.Left >= crop.Left && icon.Top >= crop.Top && icon.Right <= crop.Right && icon.Bottom <= crop.Bottom);
    }

    [Fact]
    public void StartLogo_IsRedrawnFromTheColorsOfTheBar()
    {
        var bar = new byte[BarWidth * BarHeight * 4];
        Array.Fill(bar, (byte)255);
        for (var y = 0; y < 23; y++)
        {
            for (var x = 0; x < 23; x++)
            {
                if (x != 11 && y != 11)
                {
                    var at = ((Place.Top + y) * BarWidth + Place.Left + x) * 4;
                    bar[at + 1] = (byte)(240 - 2 * (x + y));
                    bar[at + 2] = (byte)(110 - 2 * (x + y));
                }
            }
        }

        var logo = StartLogo.Create(bar, BarWidth, BarHeight, Place);
        Assert.NotNull(logo);
        Assert.Equal(Place, IconMatch.Find(logo, bar, BarWidth, BarHeight, Place));
        Assert.Equal(0, logo.Pixels[(30 * 128 + 61) * 4 + 3]); // gap between the squares
    }

    [Fact]
    public void StartLogo_IsNotInventedForAnotherPicture() =>
        Assert.Null(StartLogo.Create(Bar(Place, swapped: false), BarWidth, BarHeight, Place));

    /// <summary>Opaque picture with a gradient and a sharp diagonal, so shifts are visible.</summary>
    private static byte Color(double u, double v, int channel, bool swapped)
    {
        if (swapped)
        {
            (u, v) = (1 - v, u);
        }

        return (byte)(channel switch { 0 => 255 * u, 1 => 255 * v, _ => u > v ? 230 : 20 });
    }

    private static IconArt Art()
    {
        var pixels = new byte[128 * 128 * 4];
        for (var i = 0; i < 128 * 128; i++)
        {
            for (var c = 0; c < 3; c++)
            {
                pixels[i * 4 + c] = Color((i % 128 + 0.5) / 128, (i / 128 + 0.5) / 128, c, false);
            }

            pixels[i * 4 + 3] = 255;
        }

        return new IconArt(128, pixels);
    }

    private static byte[] Bar(RectI icon, bool swapped)
    {
        var bar = new byte[BarWidth * BarHeight * 4];
        Array.Fill(bar, (byte)128);
        for (var y = 0; y < icon.Height; y++)
        {
            for (var x = 0; x < icon.Width; x++)
            {
                for (var c = 0; c < 3; c++)
                {
                    bar[((icon.Top + y) * BarWidth + icon.Left + x) * 4 + c] = Color((x + 0.5) / icon.Width, (y + 0.5) / icon.Height, c, swapped);
                }
            }
        }

        return bar;
    }

    private static void Fill(byte[] bar, RectI area, byte value)
    {
        for (var y = area.Top; y < area.Bottom; y++)
        {
            bar.AsSpan((y * BarWidth + area.Left) * 4, area.Width * 4).Fill(value);
        }
    }
}
