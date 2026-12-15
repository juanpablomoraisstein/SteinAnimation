using System.Diagnostics;
using SteinAnimation.Core.Geometry;
using SteinAnimation.Platform.Windows;

namespace SteinAnimation.Platform.Tests;

[Collection("Desktop windows")]
public class PerformanceTests
{
    private readonly ITestOutputHelper _output;

    public PerformanceTests(ITestOutputHelper output) => _output = output;

    [Fact]
    [Trait("Category", Categories.Performance)]
    public void MeshBuild_IsFarBelowAFrameBudget()
    {
        var strips = new GenieStrip[160];
        var window = new RectD(100, 100, 1700, 1000);
        var target = new DockTarget(DockEdge.Bottom, new PointD(960, 1056), 40);
        for (var i = 0; i < 1000; i++)
        {
            GenieMesh.Build(window, target, i / 1000.0, GenieShape.Default, strips);
        }

        const int Iterations = 20_000;
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < Iterations; i++)
        {
            GenieMesh.Build(window, target, (i % 1000) / 1000.0, GenieShape.Default, strips);
        }

        var perFrameUs = sw.Elapsed.TotalMilliseconds * 1000 / Iterations;
        _output.WriteLine($"GenieMesh.Build (160 strips): {perFrameUs:F2} µs/frame");
        Assert.True(perFrameUs < 200, $"{perFrameUs} µs");
    }

    [Theory]
    [InlineData(96, false)] // default quality
    [InlineData(240, false)] // maximum quality
    [InlineData(240, true)] // maximum quality with smoothed edges
    [Trait("Category", Categories.Desktop)]
    public void ThumbnailUpdates_FitInAFrameBudget(int count, bool smoothEdges)
    {
        Win32.UsePhysicalPixels();
        using var target = new TestTargetProcess(200, 150, 800, 600);
        var geometry = WindowInspector.GetLiveGeometry(target.Handle)!.Value;
        using var overlay = new OverlayWindow();
        var frame = geometry.Frame.ToRectD();
        var dock = new DockTarget(DockEdge.Bottom, new PointD(960, 1056), 40);
        var bounds = frame.Union(new RectD(900, 1000, 1020, 1080)).ToRectI();
        overlay.Show(bounds);

        var sw = Stopwatch.StartNew();
        using var strips = ThumbnailStrips.Create(overlay.Handle, target.Handle, geometry, count, smoothEdges)!;
        var registerMs = sw.Elapsed.TotalMilliseconds;

        var mesh = new GenieStrip[count];
        sw.Restart();
        const int Frames = 120;
        for (var i = 0; i < Frames; i++)
        {
            var opacity = GenieMesh.Build(frame, dock, i / (double)Frames, GenieShape.Default, mesh, smoothEdges);
            strips.Update(mesh, opacity, bounds);
        }

        var perFrameMs = sw.Elapsed.TotalMilliseconds / Frames;
        _output.WriteLine($"{count} strips, smooth={smoothEdges}: register {registerMs:F2} ms; update per frame: {perFrameMs:F3} ms");
        Assert.True(registerMs < 100, $"register {registerMs} ms");
        Assert.True(perFrameMs < 14, $"update {perFrameMs} ms");
    }
}
