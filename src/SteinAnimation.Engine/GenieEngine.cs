using System.Collections.Concurrent;
using System.Diagnostics;
using SteinAnimation.Core.Animation;
using SteinAnimation.Core.Layout;
using SteinAnimation.Core.Policy;
using SteinAnimation.Core.Settings;
using SteinAnimation.Platform.Native;
using SteinAnimation.Platform.OsServices;
using SteinAnimation.Platform.Windows;
using static SteinAnimation.Platform.Native.NativeMethods;

namespace SteinAnimation.Engine;

/// <summary>
/// Listens to minimize/restore events of every top-level window and plays the genie effect with
/// DWM thumbnails in a transparent overlay. Runs on its own thread; it sleeps in GetMessage when
/// idle (no polling) and renders in step with DWM composition only while animations run.
/// </summary>
public sealed class GenieEngine : IDisposable
{
    public const int MaxConcurrentAnimations = 8;

    private readonly IEngineLog _log;
    private readonly RecoveryStore _recovery;
    private readonly SystemAnimationGuard _guard;
    private readonly ConcurrentQueue<Action> _commands = new();
    private readonly ConcurrentDictionary<IntPtr, byte> _hiddenWindows = new();
    private readonly int _ownProcessId = Environment.ProcessId;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly object _statsGate = new();

    // Engine-thread state.
    private readonly Dictionary<IntPtr, GenieAnimation> _animations = [];
    private readonly WindowStateCache _cache = new();
    private readonly WindowInspector _inspector = new();
    private OverlayPool? _overlays;
    private WinEventHook? _minimizeHook;
    private WinEventHook? _foregroundHook;
    private WinEventHook? _locationHook;
    private uint _locationHookPid;
    private IntPtr _foreground;

    private Thread? _thread;
    private uint _threadId;
    private volatile GenieSettings _settings = new();
    private volatile EngineStatus _status = EngineStatus.Stopped;
    private long _played;
    private long _skipped;
    private long _frames;
    private long _gpuFrames;
    private GpuStagePool? _gpu;
    private double _avgFrameMs;
    private SkipReason _lastSkip;
    private string? _lastSkipDetail;

    public GenieEngine(IEngineLog? log = null, RecoveryStore? recovery = null)
    {
        _log = log ?? NullEngineLog.Instance;
        _recovery = recovery ?? new RecoveryStore(null);
        _guard = new SystemAnimationGuard(_recovery, _log);
    }

    public event EventHandler? StatusChanged;

    /// <summary>Raised on the engine thread after each animation finishes (used by tests and stats).</summary>
    public event EventHandler<AnimationDirection>? AnimationCompleted;

    public EngineStatus Status => _status;

    public bool IsSystemAnimationOverridden => _guard.IsEngaged;

    public GenieSettings Settings => _settings;

    /// <summary>Frames drawn by the GPU renderer (the others used thumbnail strips).</summary>
    public long GpuFramesRendered => Interlocked.Read(ref _gpuFrames);

    /// <summary>Repairs changes left by a previous run that crashed. Safe to call at every start.</summary>
    public void RecoverFromPreviousRun()
    {
        _guard.RecoverFromPreviousRun();
        foreach (var record in _recovery.HiddenWindows)
        {
            if (record.TryRecover())
            {
                _log.Write(LogLevel.Warning, $"Made a window visible again after an interrupted animation ({record.ClassName}).");
            }
        }

        _recovery.ClearHidden();
    }

    public void Start(GenieSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (_thread is not null)
        {
            throw new InvalidOperationException("Engine already started.");
        }

        _settings = SettingsValidator.Normalize(settings).Settings;
        using var started = new ManualResetEventSlim();
        Exception? failure = null;
        _thread = new Thread(() => ThreadMain(started, e => failure = e))
        {
            IsBackground = true,
            Name = "Genie engine",
            Priority = ThreadPriority.AboveNormal,
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        started.Wait();
        if (failure is not null)
        {
            _thread.Join();
            _thread = null;
            SetStatus(EngineStatus.Faulted);
            throw new InvalidOperationException("The animation engine could not start.", failure);
        }
    }

    /// <summary>Applies new settings. Thread-safe; takes effect for the next animation.</summary>
    public void ApplySettings(GenieSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = SettingsValidator.Normalize(settings).Settings;
        Post(RefreshStatus);
        Post(WarmGpu);
    }

    public EngineStats GetStats()
    {
        lock (_statsGate)
        {
            return new EngineStats(_played, _skipped, _frames, _avgFrameMs, ActiveCountSnapshot, _lastSkip, _lastSkipDetail);
        }
    }

    public void Stop()
    {
        var thread = _thread;
        if (thread is null)
        {
            return;
        }

        PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        if (!thread.Join(TimeSpan.FromSeconds(3)))
        {
            // The engine thread is stuck: undo system changes from here (these calls are thread-agnostic).
            _log.Write(LogLevel.Error, "Engine thread did not stop in time; restoring system state directly.");
            EmergencyRestore();
        }

        _thread = null;
        SetStatus(EngineStatus.Stopped);
    }

    /// <summary>Undoes every temporary system change immediately. Callable from any thread.</summary>
    public void EmergencyRestore()
    {
        foreach (var hwnd in _hiddenWindows.Keys)
        {
            WindowHider.ForceShow(hwnd);
        }

        _hiddenWindows.Clear();
        _recovery.ClearHidden();
        _guard.Release();
    }

    public void Dispose() => Stop();

    private int ActiveCountSnapshot { get; set; }

    private void ThreadMain(ManualResetEventSlim started, Action<Exception> fail)
    {
        try
        {
            // Physical pixels everywhere, regardless of the host process' DPI awareness.
            SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            _threadId = GetCurrentThreadId();
            _overlays = new OverlayPool();
            _gpu = new GpuStagePool(_log, "Genie");
            _minimizeHook = new WinEventHook(EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND, OnWinEvent);
            _foregroundHook = new WinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_MOVESIZEEND, OnWinEvent);
            OnForeground(GetForegroundWindow());
            RefreshStatus();
        }
        catch (Exception ex)
        {
            Cleanup();
            fail(ex);
            started.Set();
            return;
        }

        started.Set();
        WarmGpu();
        try
        {
            RunLoop();
        }
        catch (Exception ex)
        {
            _log.Write(LogLevel.Error, $"Engine loop crashed: {ex}");
        }
        finally
        {
            Cleanup();
        }
    }

    private void RunLoop()
    {
        while (true)
        {
            MSG msg;
            if (_animations.Count == 0)
            {
                var result = GetMessage(out msg, IntPtr.Zero, 0, 0);
                if (result == 0 || result == -1)
                {
                    return;
                }

                Dispatch(ref msg);
                continue;
            }

            while (PeekMessage(out msg, IntPtr.Zero, 0, 0, PM_REMOVE))
            {
                if (msg.message == WM_QUIT)
                {
                    return;
                }

                Dispatch(ref msg);
            }

            RenderFrame();
            if (DwmFlush() != 0)
            {
                Thread.Sleep(8); // Composition unavailable: fall back to a timer-paced loop.
            }
        }
    }

    private void Dispatch(ref MSG msg)
    {
        if (msg.hwnd == IntPtr.Zero && msg.message == WM_APP)
        {
            while (_commands.TryDequeue(out var command))
            {
                try
                {
                    command();
                }
                catch (Exception ex)
                {
                    _log.Write(LogLevel.Error, $"Engine command failed: {ex.Message}");
                }
            }

            return;
        }

        TranslateMessage(ref msg);
        DispatchMessage(ref msg);
    }

    private void Post(Action action)
    {
        _commands.Enqueue(action);
        if (_threadId != 0)
        {
            PostThreadMessage(_threadId, WM_APP, IntPtr.Zero, IntPtr.Zero);
        }
    }

    private void OnWinEvent(uint eventType, IntPtr hwnd, int idObject, int idChild)
    {
        if (hwnd == IntPtr.Zero || idObject != OBJID_WINDOW || idChild != CHILDID_SELF)
        {
            return;
        }

        try
        {
            switch (eventType)
            {
                case EVENT_SYSTEM_MINIMIZESTART:
                    OnMinimizeStart(hwnd);
                    break;
                case EVENT_SYSTEM_MINIMIZEEND:
                    OnMinimizeEnd(hwnd);
                    break;
                case EVENT_SYSTEM_FOREGROUND:
                    OnForeground(hwnd);
                    break;
                case EVENT_SYSTEM_MOVESIZEEND:
                case EVENT_OBJECT_LOCATIONCHANGE:
                    if (GetAncestor(hwnd, GA_ROOT) == hwnd)
                    {
                        _cache.Update(hwnd);
                    }

                    break;
            }
        }
        catch (Exception ex)
        {
            // Never let an exception unwind into the native callback.
            _log.Write(LogLevel.Error, $"Event 0x{eventType:X} failed: {ex}");
        }
    }

    private void OnForeground(IntPtr hwnd)
    {
        _cache.Update(_foreground);
        _foreground = hwnd;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        _cache.Update(hwnd);

        // Track moves/resizes of the foreground application only, so global mouse-cursor
        // location events never wake this thread.
        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == _locationHookPid || pid == (uint)_ownProcessId)
        {
            return;
        }

        _locationHook?.Dispose();
        _locationHook = null;
        _locationHookPid = 0;
        try
        {
            _locationHook = new WinEventHook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE, OnWinEvent, pid);
            _locationHookPid = pid;
        }
        catch (InvalidOperationException)
        {
            // Cache falls back to foreground/move-size events.
        }
    }

    private void OnMinimizeStart(IntPtr hwnd)
    {
        RefreshStatus();
        var now = Now;
        if (_animations.TryGetValue(hwnd, out var existing))
        {
            if (existing.Direction == AnimationDirection.Restore)
            {
                ForgetHidden(existing.HiddenHandle);
                existing.ReleaseHiddenWindow();
                existing.Reverse(now);
            }

            return;
        }

        var settings = _settings;
        if (_status != EngineStatus.Running || !settings.AnimateMinimize)
        {
            return;
        }

        StartAnimation(hwnd, AnimationDirection.Minimize, settings, now);
    }

    private void OnMinimizeEnd(IntPtr hwnd)
    {
        RefreshStatus();
        var live = WindowInspector.GetLiveGeometry(hwnd);
        if (live is { } geometry)
        {
            _cache.Set(hwnd, geometry);
        }

        var now = Now;
        if (_animations.TryGetValue(hwnd, out var existing))
        {
            if (existing.Direction == AnimationDirection.Minimize)
            {
                var hidden = TryHide(hwnd);
                if (hidden is null)
                {
                    EndAnimation(existing);
                    return;
                }

                existing.AttachHiddenWindow(hidden);
                existing.Reverse(now);
            }

            return;
        }

        var settings = _settings;
        if (_status != EngineStatus.Running || !settings.AnimateRestore)
        {
            return;
        }

        StartAnimation(hwnd, AnimationDirection.Restore, settings, now);
    }

    private void StartAnimation(IntPtr hwnd, AnimationDirection direction, GenieSettings settings, double now)
    {
        if (_animations.Count >= MaxConcurrentAnimations)
        {
            Skip(SkipReason.Disabled, "too many simultaneous animations");
            return;
        }

        var candidate = _inspector.GetCandidate(hwnd);
        if (candidate is null)
        {
            return;
        }

        var decision = WindowPolicy.Evaluate(candidate, settings, _ownProcessId);
        if (!decision.Animate)
        {
            Skip(decision.Reason, candidate.ProcessName ?? candidate.ClassName);
            return;
        }

        var layout = MonitorService.GetLayout();
        WindowGeometry geometry;
        if (direction == AnimationDirection.Restore)
        {
            if (!decision.CanHideForRestore)
            {
                Skip(SkipReason.Inaccessible, $"{candidate.ProcessName ?? candidate.ClassName}: cannot hide for restore");
                return;
            }

            if (!_cache.TryGet(hwnd, out geometry))
            {
                return;
            }
        }
        else if (!_cache.TryGet(hwnd, out geometry))
        {
            var primaryWork = layout.Primary?.WorkArea;
            var ownWork = MonitorService.GetWorkAreaOf(hwnd);
            if (WindowInspector.GetPlacementGeometry(hwnd, primaryWork, ownWork) is not { } placement)
            {
                Skip(SkipReason.Inaccessible, "unknown window position");
                return;
            }

            geometry = placement;
        }

        var frame = geometry.Frame.ToRectD();
        var monitor = layout.MonitorFor(frame);
        if (!settings.IsMonitorEnabled(monitor?.Id))
        {
            Skip(SkipReason.Disabled, $"monitor {monitor?.Id} disabled");
            return;
        }

        var resolved = TargetResolver.Resolve(layout, frame, MonitorService.GetCursorPosition(), settings.TargetModeFor(monitor?.Id));

        HiddenWindow? hidden = null;
        if (direction == AnimationDirection.Restore)
        {
            hidden = TryHide(hwnd);
            if (hidden is null)
            {
                Skip(SkipReason.Inaccessible, $"{candidate.ProcessName}: window could not be hidden");
                return;
            }
        }

        GenieAnimation? animation;
        try
        {
            animation = GenieAnimation.Create(
                hwnd, geometry, resolved.Target, settings.Shape, settings.Detail,
                settings.EffectiveDurationMs, settings.Easing, direction, now, hidden, _overlays!,
                settings.GpuRendering ? _gpu : null);
        }
        catch (Exception ex)
        {
            _log.Write(LogLevel.Error, $"Could not create animation: {ex.Message}");
            animation = null;
        }

        if (animation is null)
        {
            if (hidden is not null)
            {
                ForgetHidden(hidden.Handle);
                hidden.Dispose();
            }

            Skip(SkipReason.Inaccessible, "DWM thumbnail unavailable");
            return;
        }

        _animations[hwnd] = animation;
        ActiveCountSnapshot = _animations.Count;
    }

    private HiddenWindow? TryHide(IntPtr hwnd)
    {
        var record = HiddenWindowRecord.From(hwnd);
        _recovery.AddHidden(record);
        _hiddenWindows[hwnd] = 0;
        var hidden = WindowHider.TryHide(hwnd);
        if (hidden is null)
        {
            ForgetHidden(hwnd);
        }

        return hidden;
    }

    private void ForgetHidden(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        _hiddenWindows.TryRemove(hwnd, out _);
        _recovery.RemoveHidden(hwnd.ToInt64());
    }

    private void RenderFrame()
    {
        var start = Stopwatch.GetTimestamp();
        var now = Now;
        List<GenieAnimation>? finished = null;
        foreach (var animation in _animations.Values)
        {
            bool running;
            try
            {
                running = animation.Render(now);
            }
            catch (Exception ex)
            {
                _log.Write(LogLevel.Error, $"Frame failed: {ex.Message}");
                running = false;
            }

            if (animation.IsGpuActive)
            {
                Interlocked.Increment(ref _gpuFrames);
            }

            if (!running)
            {
                (finished ??= []).Add(animation);
            }
            else if (animation.HiddenHandle == IntPtr.Zero)
            {
                ForgetHiddenIfReleased(animation);
            }
        }

        if (finished is not null)
        {
            foreach (var animation in finished)
            {
                EndAnimation(animation);
            }
        }

        var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        lock (_statsGate)
        {
            _frames++;
            _avgFrameMs = _avgFrameMs == 0 ? elapsed : _avgFrameMs * 0.95 + elapsed * 0.05;
        }
    }

    private void ForgetHiddenIfReleased(GenieAnimation animation)
    {
        if (_hiddenWindows.ContainsKey(animation.Source))
        {
            ForgetHidden(animation.Source);
        }
    }

    private void EndAnimation(GenieAnimation animation)
    {
        var direction = animation.Direction;
        _animations.Remove(animation.Source);
        ActiveCountSnapshot = _animations.Count;
        animation.Dispose();
        ForgetHidden(animation.Source);
        lock (_statsGate)
        {
            _played++;
        }

        try
        {
            AnimationCompleted?.Invoke(this, direction);
        }
        catch (Exception ex)
        {
            _log.Write(LogLevel.Error, $"AnimationCompleted handler failed: {ex.Message}");
        }
    }

    private void Skip(SkipReason reason, string? detail)
    {
        lock (_statsGate)
        {
            _skipped++;
            _lastSkip = reason;
            _lastSkipDetail = detail;
        }

        _log.Write(LogLevel.Debug, $"Skipped animation: {reason} ({detail})");
    }

    private void WarmGpu()
    {
        var settings = _settings;
        if (_animations.Count > 0)
        {
            return;
        }

        if (settings.Enabled && settings.GpuRendering)
        {
            _gpu?.Warm();
        }
        else
        {
            _gpu?.Clear();
        }
    }

    private void RefreshStatus()
    {
        var settings = _settings;
        EngineStatus status;
        if (!settings.Enabled)
        {
            status = EngineStatus.Paused;
        }
        else if (settings.RespectSystemReducedMotion && !SystemAnimation.AreClientAnimationsEnabled())
        {
            status = EngineStatus.PausedReducedMotion;
        }
        else
        {
            status = EngineStatus.Running;
        }

        if (status == EngineStatus.Running && (settings.AnimateMinimize || settings.AnimateRestore))
        {
            _guard.Engage();
        }
        else
        {
            _guard.Release();
        }

        SetStatus(status);
    }

    private void SetStatus(EngineStatus status)
    {
        if (_status == status)
        {
            return;
        }

        _status = status;
        try
        {
            StatusChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _log.Write(LogLevel.Error, $"StatusChanged handler failed: {ex.Message}");
        }
    }

    private void Cleanup()
    {
        foreach (var animation in _animations.Values.ToList())
        {
            animation.Dispose();
        }

        _animations.Clear();
        ActiveCountSnapshot = 0;
        _locationHook?.Dispose();
        _foregroundHook?.Dispose();
        _minimizeHook?.Dispose();
        _locationHook = _foregroundHook = _minimizeHook = null;
        _overlays?.Dispose();
        _overlays = null;
        _gpu?.Dispose();
        _gpu = null;
        EmergencyRestore();
    }

    private double Now => _clock.Elapsed.TotalMilliseconds;
}
