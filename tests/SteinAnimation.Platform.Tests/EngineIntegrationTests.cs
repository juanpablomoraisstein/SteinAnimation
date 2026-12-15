using System.Diagnostics;
using System.Drawing;
using SteinAnimation.Core.Animation;
using SteinAnimation.Core.Settings;
using SteinAnimation.Engine;
using SteinAnimation.Platform.OsServices;

namespace SteinAnimation.Platform.Tests;

internal sealed class ListLog : IEngineLog
{
    public List<string> Lines { get; } = [];

    public void Write(LogLevel level, string message)
    {
        lock (Lines)
        {
            Lines.Add($"{level}: {message}");
        }
    }
}

[Collection("Desktop windows")]
public sealed class EngineIntegrationTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _recoveryPath = Path.Combine(Path.GetTempPath(), "SteinAnimationTests", Guid.NewGuid().ToString("N"), "recovery.json");
    private readonly bool _originalSystemAnimation = SystemAnimation.IsMinimizeAnimationEnabled();

    public EngineIntegrationTests(ITestOutputHelper output)
    {
        _output = output;
        Win32.UsePhysicalPixels();
    }

    public void Dispose()
    {
        SystemAnimation.SetMinimizeAnimationEnabled(_originalSystemAnimation);
        var dir = Path.GetDirectoryName(_recoveryPath)!;
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, true);
        }
    }

    private static GenieSettings Settings(int durationMs = 700) => new()
    {
        DurationMs = durationMs,
        RespectSystemReducedMotion = false,
        FadeOut = false,
    };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Category", Categories.Desktop)]
    public void MinimizeAndRestore_PlayTheGenieOnARealWindow(bool gpu)
    {
        var log = new ListLog();
        using var engine = new GenieEngine(log, new RecoveryStore(_recoveryPath));
        var settings = Settings();
        settings.GpuRendering = gpu;
        engine.Start(settings);
        Assert.Equal(EngineStatus.Running, engine.Status);

        using var target = new TestTargetProcess(200, 150, 640, 420);
        Win32.SetForegroundWindow(target.Handle);
        Thread.Sleep(400);

        var completed = new BlockingCollectionLite<AnimationDirection>();
        engine.AnimationCompleted += (_, d) => completed.Add(d);

        // The area between the window and the taskbar, where the genie must be visible.
        var primary = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        Win32.DwmGetWindowAttribute(target.Handle, 9, out var frame, 16);
        var region = Rectangle.FromLTRB(frame.Left - 50, frame.Top, Math.Min(primary.Right, frame.Right + 700), primary.Bottom);

        Win32.ShowWindow(target.Handle, Win32.SW_MINIMIZE);
        var frames = CaptureDuringAnimation(region, gpu ? "gpu-minimize" : "strips-minimize");
        Assert.True(completed.TryTake(TimeSpan.FromSeconds(5), out var d1), string.Join("\n", log.Lines));
        Assert.Equal(AnimationDirection.Minimize, d1);
        Assert.True(Win32.IsIconic(target.Handle));
        AssertGenieVisible(frames);

        Win32.ShowWindow(target.Handle, Win32.SW_RESTORE);
        var restoreFrames = CaptureDuringAnimation(region, gpu ? "gpu-restore" : "strips-restore");
        Assert.True(completed.TryTake(TimeSpan.FromSeconds(5), out var d2), string.Join("\n", log.Lines));
        Assert.Equal(AnimationDirection.Restore, d2);
        AssertGenieVisible(restoreFrames);

        Thread.Sleep(200);
        Assert.False(Win32.IsLayered(target.Handle), "window must be fully restored (not left transparent)");
        using var final = Screen.Capture(Rectangle.FromLTRB(frame.Left + 20, frame.Top + 60, frame.Right - 20, frame.Bottom - 20));
        Assert.True(Screen.CountTargetColors(final).Green > 1000, "restored window must be visible");

        var stats = engine.GetStats();
        _output.WriteLine($"GPU frames {engine.GpuFramesRendered} of {stats.FramesRendered}\n{string.Join("\n", log.Lines)}");
        Assert.Equal(gpu, engine.GpuFramesRendered > 20);
        Assert.True(engine.IsSystemAnimationOverridden || !_originalSystemAnimation);
        engine.Stop();
        Assert.Equal(_originalSystemAnimation, SystemAnimation.IsMinimizeAnimationEnabled());
        Assert.Equal(EngineStatus.Stopped, engine.Status);
        _output.WriteLine($"Average frame CPU: {engine.GetStats().AverageFrameCpuMs:F3} ms over {engine.GetStats().FramesRendered} frames");
    }

    [Fact]
    [Trait("Category", Categories.Desktop)]
    public void Pause_RestoresWindowsAnimationAndSkipsGenie()
    {
        using var engine = new GenieEngine(null, new RecoveryStore(_recoveryPath));
        engine.Start(Settings());
        var paused = Settings();
        paused.Enabled = false;
        engine.ApplySettings(paused);
        WaitUntil(() => engine.Status == EngineStatus.Paused);
        Assert.False(engine.IsSystemAnimationOverridden);
        Assert.Equal(_originalSystemAnimation, SystemAnimation.IsMinimizeAnimationEnabled());

        using var target = new TestTargetProcess();
        Win32.ShowWindow(target.Handle, Win32.SW_MINIMIZE);
        Thread.Sleep(800);
        Assert.Equal(0, engine.GetStats().AnimationsPlayed);

        engine.ApplySettings(Settings());
        WaitUntil(() => engine.Status == EngineStatus.Running);
    }

    [Fact]
    [Trait("Category", Categories.Desktop)]
    public void ExcludedProcess_IsNotAnimated()
    {
        using var engine = new GenieEngine(null, new RecoveryStore(_recoveryPath));
        var settings = Settings();
        settings.ExcludedProcesses.Add("SteinAnimation.TestTarget.exe");
        engine.Start(settings);
        using var target = new TestTargetProcess();
        Win32.SetForegroundWindow(target.Handle);
        Thread.Sleep(300);
        Win32.ShowWindow(target.Handle, Win32.SW_MINIMIZE);
        Thread.Sleep(900);
        var stats = engine.GetStats();
        Assert.Equal(0, stats.AnimationsPlayed);
        Assert.Equal(Core.Policy.SkipReason.Excluded, stats.LastSkipReason);
    }

    [Fact]
    [Trait("Category", Categories.Desktop)]
    public void ReverseMidFlight_EndsWithAVisibleWindow()
    {
        using var engine = new GenieEngine(null, new RecoveryStore(_recoveryPath));
        engine.Start(Settings(1200));
        using var target = new TestTargetProcess();
        Win32.SetForegroundWindow(target.Handle);
        Thread.Sleep(300);
        Win32.ShowWindow(target.Handle, Win32.SW_MINIMIZE);
        Thread.Sleep(300);
        Win32.ShowWindow(target.Handle, Win32.SW_RESTORE);
        WaitUntil(() => engine.GetStats().ActiveAnimations == 0, TimeSpan.FromSeconds(5));
        Thread.Sleep(200);
        Assert.False(Win32.IsIconic(target.Handle));
        Assert.False(Win32.IsLayered(target.Handle));
    }

    [Fact]
    [Trait("Category", Categories.Desktop)]
    public void RepeatedCycles_DoNotLeakResources()
    {
        using var engine = new GenieEngine(null, new RecoveryStore(_recoveryPath));
        engine.Start(Settings(200));
        using var target = new TestTargetProcess();
        Win32.SetForegroundWindow(target.Handle);
        Thread.Sleep(300);

        void Cycle()
        {
            // Wait for each animation to really finish (events are delivered asynchronously).
            var played = engine.GetStats().AnimationsPlayed;
            Win32.ShowWindow(target.Handle, Win32.SW_MINIMIZE);
            WaitUntil(() => engine.GetStats().AnimationsPlayed > played && engine.GetStats().ActiveAnimations == 0, TimeSpan.FromSeconds(3));
            played = engine.GetStats().AnimationsPlayed;
            Win32.ShowWindow(target.Handle, Win32.SW_RESTORE);
            WaitUntil(() => engine.GetStats().AnimationsPlayed > played && engine.GetStats().ActiveAnimations == 0, TimeSpan.FromSeconds(3));
        }

        Cycle();
        GC.Collect();
        var before = Win32.GuiObjects();
        using var process = Process.GetCurrentProcess();
        var handlesBefore = process.HandleCount;
        for (var i = 0; i < 20; i++)
        {
            Cycle();
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        var after = Win32.GuiObjects();
        process.Refresh();
        _output.WriteLine($"USER {before.User}->{after.User}, GDI {before.Gdi}->{after.Gdi}, handles {handlesBefore}->{process.HandleCount}, played {engine.GetStats().AnimationsPlayed}");
        Assert.True(engine.GetStats().AnimationsPlayed >= 40);
        Assert.InRange(after.User - before.User, -10, 10);
        Assert.InRange(after.Gdi - before.Gdi, -10, 10);
        Assert.InRange(process.HandleCount - handlesBefore, -50, 50);
        Assert.False(Win32.IsLayered(target.Handle));
    }

    [Fact]
    [Trait("Category", Categories.Desktop)]
    public void CrashRecovery_RestoresSystemAnimationAndHiddenWindows()
    {
        var store = new RecoveryStore(_recoveryPath);
        using var target = new TestTargetProcess();
        var hidden = SteinAnimation.Platform.Windows.WindowHider.TryHide(target.Handle);
        Assert.NotNull(hidden);
        store.AddHidden(SteinAnimation.Platform.Windows.HiddenWindowRecord.From(target.Handle));
        if (_originalSystemAnimation)
        {
            store.SetSystemAnimationChanged(true);
            SystemAnimation.SetMinimizeAnimationEnabled(false);
        }

        store.Flush();

        // Simulate the next start after a crash: a fresh store reads the file.
        using var engine = new GenieEngine(null, new RecoveryStore(_recoveryPath));
        engine.RecoverFromPreviousRun();
        Assert.False(Win32.IsLayered(target.Handle));
        Assert.Equal(_originalSystemAnimation, SystemAnimation.IsMinimizeAnimationEnabled());
        Assert.Empty(new RecoveryStore(_recoveryPath).HiddenWindows);
    }

    [Fact]
    [Trait("Category", Categories.Desktop)]
    public void StartTwice_Throws_StopTwice_IsSafe()
    {
        var engine = new GenieEngine(null, new RecoveryStore(_recoveryPath));
        engine.Start(Settings());
        Assert.Throws<InvalidOperationException>(() => engine.Start(Settings()));
        engine.Stop();
        engine.Stop();
        engine.Dispose();
    }

    private static List<Bitmap> CaptureDuringAnimation(Rectangle region, string name)
    {
        var frames = new List<Bitmap>();
        var sw = Stopwatch.StartNew();
        var i = 0;
        foreach (var at in new[] { 120, 280, 450 })
        {
            while (sw.ElapsedMilliseconds < at)
            {
                Thread.Sleep(5);
            }

            var bmp = Screen.Capture(region);
            Screen.Dump(bmp, $"{name}-{i++}-{at}ms");
            frames.Add(bmp);
        }

        return frames;
    }

    private static void AssertGenieVisible(List<Bitmap> frames)
    {
        // Mid-animation the window content must be on screen (drawn by the overlay), deformed:
        // fewer target pixels than the full window, but clearly present.
        var counts = frames.Select(Screen.CountTargetColors).ToList();
        foreach (var f in frames)
        {
            f.Dispose();
        }

        Assert.Contains(counts, c => c.Green + c.Magenta > 500);
    }

    private static void WaitUntil(Func<bool> condition, TimeSpan? timeout = null)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.Elapsed > (timeout ?? TimeSpan.FromSeconds(3)))
            {
                throw new TimeoutException("Condition not met in time.");
            }

            Thread.Sleep(20);
        }
    }
}

/// <summary>Tiny thread-safe queue with timeout, to receive engine events.</summary>
internal sealed class BlockingCollectionLite<T>
{
    private readonly Queue<T> _items = new();
    private readonly SemaphoreSlim _signal = new(0);

    public void Add(T item)
    {
        lock (_items)
        {
            _items.Enqueue(item);
        }

        _signal.Release();
    }

    public bool TryTake(TimeSpan timeout, out T item)
    {
        if (_signal.Wait(timeout))
        {
            lock (_items)
            {
                item = _items.Dequeue();
                return true;
            }
        }

        item = default!;
        return false;
    }
}
