using System.Diagnostics;
using SteinAnimation.Core.Dock;
using SteinAnimation.Core.Geometry;
using SteinAnimation.Core.Settings;
using SteinAnimation.Platform.Native;
using SteinAnimation.Platform.OsServices;
using SteinAnimation.Platform.Windows;
using static SteinAnimation.Platform.Native.NativeMethods;

namespace SteinAnimation.Engine;

/// <summary>
/// Dock Magnification: while the cursor is over a taskbar, draws magnified live copies (DWM
/// thumbnails) of its icons on a click-through overlay, exactly on top of the native ones. The
/// taskbar itself is never modified and keeps receiving every click.
/// Runs on its own thread, independent from <see cref="GenieEngine"/>. With the cursor elsewhere it
/// only checks the cursor position; when the effect is off, the thread sleeps.
/// </summary>
public sealed class DockMagnifier : IDisposable
{
    private const int IdlePollMs = 50;
    private const int SettledPollMs = 15;

    private readonly IEngineLog _log;
    private readonly Func<PointI?> _cursor;
    private readonly AutoResetEvent _wake = new(false);
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private Thread? _thread;
    private volatile bool _stopping;
    private volatile GenieSettings _settings = new();
    private long _frames;
    private volatile int _activeBars;

    public DockMagnifier(IEngineLog? log = null, Func<PointI?>? cursor = null)
    {
        _log = log ?? NullEngineLog.Instance;
        _cursor = cursor ?? TaskbarIcons.CursorPosition;
    }

    public bool IsRunning => _thread is not null;

    /// <summary>True while magnified icons are (or are about to be) on screen.</summary>
    public bool IsMagnifying => _activeBars > 0;

    public long FramesRendered => Interlocked.Read(ref _frames);

    /// <summary>Current icon scales, for tests and diagnostics.</summary>
    internal volatile IReadOnlyList<double> LastScales = [];

    public void Start(GenieSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (_thread is not null)
        {
            throw new InvalidOperationException("Dock magnifier already started.");
        }

        _settings = SettingsValidator.Normalize(settings).Settings;
        _stopping = false;
        _thread = new Thread(ThreadMain) { IsBackground = true, Name = "Dock magnifier", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    /// <summary>Applies new settings. Thread-safe; takes effect on the next frame.</summary>
    public void ApplySettings(GenieSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = SettingsValidator.Normalize(settings).Settings;
        _wake.Set();
    }

    public void Stop()
    {
        if (_thread is not { } thread)
        {
            return;
        }

        _stopping = true;
        _wake.Set();
        if (!thread.Join(TimeSpan.FromSeconds(3)))
        {
            _log.Write(LogLevel.Error, "Dock magnifier thread did not stop in time.");
        }

        _thread = null;
    }

    public void Dispose()
    {
        Stop();
        _wake.Dispose();
    }

    private static bool IsEnabled(GenieSettings s) =>
        s.Dock.Enabled && !(s.RespectSystemReducedMotion && !SystemAnimation.AreClientAnimationsEnabled());

    private void ThreadMain()
    {
        SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        var bars = new Dictionary<IntPtr, DockBar>();
        using var gpu = new GpuStagePool(_log, "Dock");
        while (!_stopping)
        {
            try
            {
                RunLoop(bars, gpu);
            }
            catch (Exception ex)
            {
                _log.Write(LogLevel.Error, $"Dock magnifier failed: {ex}");
                _wake.WaitOne(2000);
            }
            finally
            {
                foreach (var bar in bars.Values)
                {
                    bar.Dispose();
                }

                bars.Clear();
                _activeBars = 0;
                LastScales = [];
            }
        }
    }

    private void RunLoop(Dictionary<IntPtr, DockBar> bars, GpuStagePool gpu)
    {
        PointI? lastIdle = null;
        var lastFrame = _clock.Elapsed.TotalMilliseconds;
        while (!_stopping)
        {
            var settings = _settings;
            if (bars.Count == 0)
            {
                if (!IsEnabled(settings))
                {
                    gpu.Clear();
                    _wake.WaitOne();
                    continue;
                }

                if (settings.GpuRendering)
                {
                    gpu.Warm();
                }
                else
                {
                    gpu.Clear();
                }

                var position = _cursor();
                // A held button means something is being dragged: do not start on top of it.
                if (position is null || position == lastIdle || TaskbarIcons.IsMouseButtonDown())
                {
                    _wake.WaitOne(IdlePollMs);
                    continue;
                }

                lastIdle = position;
            }

            while (PeekMessage(out var msg, IntPtr.Zero, 0, 0, PM_REMOVE))
            {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }

            var cursor = _cursor();
            var hovered = cursor is { } c && IsEnabled(settings) ? TaskbarIcons.TaskbarAt(c) : IntPtr.Zero;
            if (hovered != IntPtr.Zero && !bars.ContainsKey(hovered))
            {
                bars.Add(hovered, new DockBar(hovered, _log, settings.GpuRendering ? gpu : null));
            }

            var now = _clock.Elapsed.TotalMilliseconds;
            var moving = false;
            foreach (var (handle, bar) in bars.ToList())
            {
                var state = bar.Render(handle == hovered ? cursor!.Value.X : null, settings.Dock, now, now - lastFrame);
                moving |= state == DockBarState.Moving;
                if (state == DockBarState.Finished)
                {
                    bar.Dispose();
                    bars.Remove(handle);
                }
                else if (handle == hovered)
                {
                    LastScales = bar.Scales;
                }
            }

            _activeBars = bars.Count;
            lastFrame = now;
            if (bars.Count == 0)
            {
                LastScales = [];
                lastIdle = null; // The cursor may come back to the very same pixel.
                _wake.WaitOne(IdlePollMs);
                lastFrame = _clock.Elapsed.TotalMilliseconds;
            }
            else if (!moving)
            {
                _wake.WaitOne(SettledPollMs);
            }
            else
            {
                Interlocked.Increment(ref _frames);
                if (DwmFlush() != 0)
                {
                    Thread.Sleep(8);
                }
            }
        }
    }
}
