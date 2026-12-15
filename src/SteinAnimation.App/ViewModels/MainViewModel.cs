using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using SteinAnimation.App.Services;
using SteinAnimation.Core.Animation;
using SteinAnimation.Core.Layout;
using SteinAnimation.Core.Policy;
using SteinAnimation.Core.Settings;
using SteinAnimation.Engine;
using SteinAnimation.Platform.OsServices;
using SteinAnimation.Platform.Windows;

namespace SteinAnimation.App.ViewModels;

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private static readonly CultureInfo Pt = CultureInfo.GetCultureInfo("pt-BR");
    private readonly AppController _controller;
    private readonly ThemeManager _themes;
    private readonly ResourceUsage _usage = new();
    private static readonly string[] DockProperties =
    [
        nameof(DockEnabled), nameof(DockIntensity), nameof(DockRadius), nameof(DockSpeed), nameof(DockSmoothness),
        nameof(DockIntensityText), nameof(DockRadiusText), nameof(DockSpeedText), nameof(DockSmoothnessText),
        nameof(DockPreviewSettings), nameof(DockStatusText),
    ];

    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _dockTimer;
    private DockSettings _dock = new();
    private bool _loading;

    // Draft (previewed before applying).
    private int _durationMs;
    private double _speed;
    private double _intensity;
    private double _curvature;
    private EasingKind _easing;
    private bool _fadeOut;
    private TargetMode _targetMode;
    private int _effectQuality;
    private bool _smoothEdges;
    private bool _gpuRendering;
    private bool _animateMinimize;
    private bool _animateRestore;
    private bool _isDirty;
    private GenieSettings _draft = new();

    // Dashboard.
    private string _statusText = string.Empty;
    private string _statusDetail = string.Empty;
    private string _statusKind = "Stopped";
    private string _memoryText = "—";
    private string _cpuText = "—";
    private string _objectsText = "—";
    private string _animationsText = "—";
    private string _frameText = "—";
    private string _newExclusion = string.Empty;
    private string _exclusionError = string.Empty;

    public MainViewModel(AppController controller, ThemeManager themes)
    {
        _controller = controller;
        _themes = themes;
        ApplyCommand = new RelayCommand(Apply, () => IsDirty);
        DiscardCommand = new RelayCommand(LoadFromSettings, () => IsDirty);
        ResetDefaultsCommand = new RelayCommand(ResetDefaults);
        AddExclusionCommand = new RelayCommand(AddExclusion);
        RemoveExclusionCommand = new RelayCommand(p => RemoveExclusion(p as string));
        RefreshMonitorsCommand = new RelayCommand(LoadMonitors);
        OpenLogFolderCommand = new RelayCommand(OpenLogFolder);

        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += (_, _) => RefreshUsage();
        _dockTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
        _dockTimer.Tick += (_, _) => CommitDock();
        _dock = controller.Settings.Dock.Clone();

        controller.Engine.StatusChanged += OnEngineStatusChanged;
        controller.SettingsChanged += OnSettingsChanged;
        LoadFromSettings();
        LoadMonitors();
        RefreshStatus();
    }

    public static IReadOnlyList<Choice<EasingKind>> EasingChoices { get; } =
    [
        new(EasingKind.EaseInOutSine, "Suave (seno)"),
        new(EasingKind.EaseInOutCubic, "Suave acentuada (cúbica)"),
        new(EasingKind.EaseInOutQuad, "Suave leve (quadrática)"),
        new(EasingKind.EaseInOutQuint, "Dramática (quíntica)"),
        new(EasingKind.EaseInCubic, "Acelerando"),
        new(EasingKind.EaseOutCubic, "Desacelerando"),
        new(EasingKind.EaseInQuad, "Acelerando leve"),
        new(EasingKind.EaseOutQuad, "Desacelerando leve"),
        new(EasingKind.Linear, "Linear"),
    ];

    public static IReadOnlyList<Choice<TargetMode>> TargetModeChoices { get; } =
    [
        new(TargetMode.Auto, "Automático (botão clicado ou alinhamento da barra)"),
        new(TargetMode.TaskbarCenter, "Centro da barra de tarefas"),
        new(TargetMode.TaskbarStart, "Início da barra de tarefas"),
        new(TargetMode.MouseCursor, "Posição do mouse"),
    ];

    public static IReadOnlyList<Choice<TargetMode?>> MonitorTargetChoices { get; } =
    [
        new(null, "Usar o padrão global"),
        .. TargetModeChoices.Select(c => new Choice<TargetMode?>(c.Value, c.Label)),
    ];

    public static IReadOnlyList<Choice<ThemePreference>> ThemeChoices { get; } =
    [
        new(ThemePreference.System, "Seguir o Windows"),
        new(ThemePreference.Light, "Claro"),
        new(ThemePreference.Dark, "Escuro"),
    ];

    public RelayCommand ApplyCommand { get; }
    public RelayCommand DiscardCommand { get; }
    public RelayCommand ResetDefaultsCommand { get; }
    public RelayCommand AddExclusionCommand { get; }
    public RelayCommand RemoveExclusionCommand { get; }
    public RelayCommand RefreshMonitorsCommand { get; }
    public RelayCommand OpenLogFolderCommand { get; }

    public ObservableCollection<string> ExcludedProcesses { get; } = [];

    public ObservableCollection<MonitorItemViewModel> Monitors { get; } = [];

    public string Version => typeof(MainViewModel).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    public string SettingsPath => SettingsStore.DefaultPath;

    // ---- Draft personalization ----
    public int DurationMs { get => _durationMs; set => SetDraft(ref _durationMs, Math.Clamp(value, GenieSettings.MinDurationMs, GenieSettings.MaxDurationMs)); }
    public double Speed { get => _speed; set => SetDraft(ref _speed, Math.Round(Math.Clamp(value, GenieSettings.MinSpeed, GenieSettings.MaxSpeed), 2)); }
    public double Intensity { get => _intensity; set => SetDraft(ref _intensity, Math.Round(Math.Clamp(value, 0, 1), 2)); }
    public double Curvature { get => _curvature; set => SetDraft(ref _curvature, Math.Round(Math.Clamp(value, 0, 1), 2)); }
    public EasingKind Easing { get => _easing; set => SetDraft(ref _easing, value); }
    public bool FadeOut { get => _fadeOut; set => SetDraft(ref _fadeOut, value); }
    public TargetMode TargetMode { get => _targetMode; set => SetDraft(ref _targetMode, value); }
    public int EffectQuality
    {
        get => _effectQuality;
        set
        {
            SetDraft(ref _effectQuality, Math.Clamp(value, 0, 100));
            OnPropertyChanged(nameof(EffectQualityText));
        }
    }

    public bool SmoothEdges { get => _smoothEdges; set => SetDraft(ref _smoothEdges, value); }

    public bool GpuRendering
    {
        get => _gpuRendering;
        set
        {
            SetDraft(ref _gpuRendering, value);
            OnPropertyChanged(nameof(UsesStrips));
        }
    }

    /// <summary>The quality options below only affect the compatible (strip) renderer.</summary>
    public bool UsesStrips => !_gpuRendering;

    public string EffectQualityText => string.Format(Pt, "{0}% · {1}", _effectQuality, _effectQuality switch
    {
        < 25 => "Leve",
        < 60 => "Equilibrada",
        < 90 => "Alta",
        _ => "Máxima",
    });
    public bool AnimateMinimize { get => _animateMinimize; set => SetDraft(ref _animateMinimize, value); }
    public bool AnimateRestore { get => _animateRestore; set => SetDraft(ref _animateRestore, value); }

    public string EffectiveDurationText => string.Format(Pt, "{0:0} ms por animação", _draft.EffectiveDurationMs);

    public bool IsDirty { get => _isDirty; private set => Set(ref _isDirty, value); }

    /// <summary>Settings as currently edited (not yet applied); drives the live preview.</summary>
    public GenieSettings DraftSettings { get => _draft; private set => Set(ref _draft, value); }

    // ---- Dock Magnification (applied as you change it; independent from the genie draft) ----
    public bool DockEnabled
    {
        get => _dock.Enabled;
        set
        {
            if (value != _dock.Enabled)
            {
                SetDock(d => d.Enabled = value);
                CommitDock();
            }
        }
    }

    public double DockIntensity { get => _dock.Intensity; set => SetDock(d => d.Intensity = Math.Round(Math.Clamp(value, 0, 1), 2)); }
    public double DockRadius { get => _dock.Radius; set => SetDock(d => d.Radius = Math.Round(Math.Clamp(value, DockSettings.MinRadius, DockSettings.MaxRadius) * 2) / 2); }
    public double DockSpeed { get => _dock.Speed; set => SetDock(d => d.Speed = Math.Round(Math.Clamp(value, 0, 1), 2)); }
    public double DockSmoothness { get => _dock.Smoothness; set => SetDock(d => d.Smoothness = Math.Round(Math.Clamp(value, 0, 1), 2)); }

    public string DockIntensityText => string.Format(Pt, "até {0:0.00}×", _dock.Shape.MaxScale);
    public string DockRadiusText => string.Format(Pt, _dock.Radius == 1 ? "{0:0.#} ícone de cada lado" : "{0:0.#} ícones de cada lado", _dock.Radius);
    public string DockSpeedText => string.Format(Pt, "{0:0}%", _dock.Speed * 100);
    public string DockSmoothnessText => string.Format(Pt, "{0:0}%", _dock.Smoothness * 100);

    public DockSettings DockPreviewSettings => _dock.Clone();

    public string DockStatusText => !_dock.Enabled
        ? "Desligado. A barra de tarefas se comporta como sempre."
        : RespectReducedMotion && !SystemAnimation.AreClientAnimationsEnabled()
            ? "Pausado: os efeitos de animação do Windows estão desligados."
            : "Ativo. Passe o mouse sobre os ícones da barra de tarefas.";

    // ---- Immediate settings ----
    public bool AnimationsEnabled
    {
        get => _controller.Settings.Enabled;
        set
        {
            if (value != _controller.Settings.Enabled)
            {
                _controller.SetPaused(!value);
            }
        }
    }

    public bool StartWithWindows
    {
        get => _controller.IsStartWithWindowsEnabled;
        set
        {
            _controller.SetStartWithWindows(value);
            OnPropertyChanged();
        }
    }

    public bool StartMinimized
    {
        get => _controller.Settings.StartMinimized;
        set
        {
            ApplyImmediate(s => s.StartMinimized = value);
            _controller.RefreshStartupCommand();
        }
    }

    public bool RespectReducedMotion
    {
        get => _controller.Settings.RespectSystemReducedMotion;
        set => ApplyImmediate(s => s.RespectSystemReducedMotion = value);
    }

    public ThemePreference Theme
    {
        get => _controller.Settings.Theme;
        set
        {
            ApplyImmediate(s => s.Theme = value);
            _themes.Apply(value);
        }
    }

    public string NewExclusion { get => _newExclusion; set => Set(ref _newExclusion, value); }

    public string ExclusionError { get => _exclusionError; private set => Set(ref _exclusionError, value); }

    // ---- Dashboard ----
    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }
    public string StatusDetail { get => _statusDetail; private set => Set(ref _statusDetail, value); }
    public string StatusKind { get => _statusKind; private set => Set(ref _statusKind, value); }
    public string MemoryText { get => _memoryText; private set => Set(ref _memoryText, value); }
    public string CpuText { get => _cpuText; private set => Set(ref _cpuText, value); }
    public string ObjectsText { get => _objectsText; private set => Set(ref _objectsText, value); }
    public string AnimationsText { get => _animationsText; private set => Set(ref _animationsText, value); }
    public string FrameText { get => _frameText; private set => Set(ref _frameText, value); }

    /// <summary>Start sampling resource usage (only while the window is visible).</summary>
    public void Activate()
    {
        RefreshUsage();
        _timer.Start();
    }

    public void Deactivate()
    {
        _timer.Stop();
        FlushDock();
    }

    public void Dispose()
    {
        Deactivate();
        _controller.Engine.StatusChanged -= OnEngineStatusChanged;
        _controller.SettingsChanged -= OnSettingsChanged;
    }

    private void SetDock(Action<DockSettings> change)
    {
        var updated = _dock.Clone();
        change(updated);
        _dock = updated;
        NotifyDock();

        // Restarted on every change, so dragging a slider does not write the file at each step.
        _dockTimer.Stop();
        _dockTimer.Start();
    }

    private void CommitDock()
    {
        _dockTimer.Stop();
        var s = _controller.Settings.Clone();
        s.Dock = _dock.Clone();
        _controller.Apply(s);
    }

    private void FlushDock()
    {
        if (_dockTimer.IsEnabled)
        {
            CommitDock();
        }
    }

    private void NotifyDock()
    {
        foreach (var name in DockProperties)
        {
            OnPropertyChanged(name);
        }
    }

    private void SetDraft<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (!Set(ref field, value, name) || _loading)
        {
            return;
        }

        RebuildDraft();
        IsDirty = true;
    }

    private void RebuildDraft()
    {
        var s = _controller.Settings.Clone();
        s.DurationMs = _durationMs;
        s.Speed = _speed;
        s.Intensity = _intensity;
        s.Curvature = _curvature;
        s.Easing = _easing;
        s.FadeOut = _fadeOut;
        s.TargetMode = _targetMode;
        s.EffectQuality = _effectQuality;
        s.SmoothEdges = _smoothEdges;
        s.GpuRendering = _gpuRendering;
        s.AnimateMinimize = _animateMinimize;
        s.AnimateRestore = _animateRestore;
        DraftSettings = s;
        OnPropertyChanged(nameof(EffectiveDurationText));
    }

    private void LoadFromSettings()
    {
        _loading = true;
        var s = _controller.Settings;
        DurationMs = s.DurationMs;
        Speed = s.Speed;
        Intensity = s.Intensity;
        Curvature = s.Curvature;
        Easing = s.Easing;
        FadeOut = s.FadeOut;
        TargetMode = s.TargetMode;
        EffectQuality = s.EffectQuality;
        SmoothEdges = s.SmoothEdges;
        GpuRendering = s.GpuRendering;
        AnimateMinimize = s.AnimateMinimize;
        AnimateRestore = s.AnimateRestore;
        _loading = false;
        RebuildDraft();
        IsDirty = false;

        ExcludedProcesses.Clear();
        foreach (var p in s.ExcludedProcesses)
        {
            ExcludedProcesses.Add(p);
        }
    }

    private void Apply()
    {
        // The draft may predate changes that are saved immediately (theme, exclusions, dock...).
        FlushDock();
        RebuildDraft();
        _controller.Apply(DraftSettings);
        IsDirty = false;
    }

    private void ResetDefaults()
    {
        var answer = MessageBox.Show(
            "Restaurar todas as configurações para os valores padrão?\nA opção \"Iniciar com o Windows\" não é alterada.",
            "Stein Animation", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        _dockTimer.Stop();
        _controller.Apply(new GenieSettings());
        _themes.Apply(ThemePreference.System);
        LoadFromSettings();
        LoadMonitors();
    }

    private void ApplyImmediate(Action<GenieSettings> change, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        var s = _controller.Settings.Clone();
        change(s);
        _controller.Apply(s);
        OnPropertyChanged(name);
    }

    private void AddExclusion()
    {
        var name = SettingsValidator.NormalizeProcessName(NewExclusion);
        if (name is null)
        {
            ExclusionError = "Digite o nome de um executável, por exemplo: jogo.exe";
            return;
        }

        if (ExcludedProcesses.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            ExclusionError = $"{name} já está na lista.";
            return;
        }

        if (ExcludedProcesses.Count >= SettingsValidator.MaxExcludedProcesses)
        {
            ExclusionError = "Limite de exclusões atingido.";
            return;
        }

        ExclusionError = string.Empty;
        ApplyImmediate(s => s.ExcludedProcesses.Add(name), nameof(ExcludedProcesses));
        ExcludedProcesses.Add(name);
        NewExclusion = string.Empty;
    }

    private void RemoveExclusion(string? name)
    {
        if (name is null)
        {
            return;
        }

        ApplyImmediate(s => s.ExcludedProcesses.RemoveAll(p => string.Equals(p, name, StringComparison.OrdinalIgnoreCase)), nameof(ExcludedProcesses));
        ExcludedProcesses.Remove(name);
    }

    private void LoadMonitors()
    {
        Monitors.Clear();
        var monitors = MonitorService.GetMonitors().OrderByDescending(m => m.IsPrimary).ThenBy(m => m.Bounds.Left).ToList();
        for (var i = 0; i < monitors.Count; i++)
        {
            var m = monitors[i];
            _controller.Settings.Monitors.TryGetValue(m.Id, out var overrides);
            var label = string.Format(Pt, "Monitor {0}{1}", i + 1, m.IsPrimary ? " (principal)" : string.Empty);
            var detail = string.Format(Pt, "{0} × {1} px · escala {2:0}% · {3}", m.Bounds.Width, m.Bounds.Height, m.Scale * 100, m.Id);
            Monitors.Add(new MonitorItemViewModel(m.Id, label, detail, overrides?.Enabled ?? true, overrides?.TargetMode, OnMonitorChanged));
        }
    }

    private void OnMonitorChanged(MonitorItemViewModel item)
    {
        var s = _controller.Settings.Clone();
        if (item.Enabled && item.TargetMode is null)
        {
            s.Monitors.Remove(item.Id);
        }
        else
        {
            s.Monitors[item.Id] = new MonitorSettings { Enabled = item.Enabled, TargetMode = item.TargetMode };
        }

        _controller.Apply(s);
    }

    private void OpenLogFolder()
    {
        var dir = FileLog.DefaultDirectory;
        System.IO.Directory.CreateDirectory(dir);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = false });
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(AnimationsEnabled));
        OnPropertyChanged(nameof(StartWithWindows));
        if (!_dockTimer.IsEnabled)
        {
            _dock = _controller.Settings.Dock.Clone();
        }

        NotifyDock();
        RefreshStatus();
    }

    private void OnEngineStatusChanged(object? sender, EventArgs e) =>
        Application.Current?.Dispatcher.BeginInvoke(RefreshStatus);

    private void RefreshStatus()
    {
        var engine = _controller.Engine;
        StatusKind = engine.Status.ToString();
        (StatusText, StatusDetail) = engine.Status switch
        {
            EngineStatus.Running => ("Ativo", engine.IsSystemAnimationOverridden
                ? "As janelas são animadas ao minimizar e restaurar. A animação padrão do Windows fica desligada enquanto o Stein Animation está ativo e volta ao pausar ou sair."
                : "As janelas são animadas ao minimizar e restaurar."),
            EngineStatus.Paused => ("Pausado", "As animações estão pausadas; o Windows usa a animação padrão."),
            EngineStatus.PausedReducedMotion => ("Pausado pelo Windows", "\"Efeitos de animação\" está desativado nas configurações de Acessibilidade do Windows. Desative \"Respeitar efeitos de animação do Windows\" em Sistema para animar mesmo assim."),
            EngineStatus.Faulted => ("Erro", $"O motor de animação não pôde iniciar: {_controller.StartError}"),
            _ => ("Parado", "O motor de animação não está em execução."),
        };
        OnPropertyChanged(nameof(AnimationsEnabled));
    }

    private void RefreshUsage()
    {
        var u = _usage.Sample();
        MemoryText = string.Format(Pt, "{0:0.0} MB (privada {1:0.0} MB)", u.WorkingSetBytes / 1048576.0, u.PrivateBytes / 1048576.0);
        CpuText = string.Format(Pt, "{0:0.0}%", u.CpuPercent);
        ObjectsText = string.Format(Pt, "{0} GDI · {1} USER · {2} threads", u.GdiObjects, u.UserObjects, u.Threads);
        var stats = _controller.Engine.GetStats();
        var skipped = stats.AnimationsSkipped == 0 ? string.Empty : string.Format(Pt, " · {0} ignoradas (última: {1})", stats.AnimationsSkipped, Describe(stats.LastSkipReason));
        AnimationsText = string.Format(Pt, "{0} reproduzidas{1}", stats.AnimationsPlayed, skipped);
        FrameText = stats.FramesRendered == 0 ? "—" : string.Format(Pt, "{0:0.00} ms de CPU por quadro (média)", stats.AverageFrameCpuMs);
    }

    private static string Describe(SkipReason reason) => reason switch
    {
        SkipReason.Excluded => "app excluído",
        SkipReason.SystemWindow => "janela do sistema",
        SkipReason.ProtectedContent => "conteúdo protegido",
        SkipReason.TooSmall => "janela pequena",
        SkipReason.NotTopLevel => "não é janela principal",
        SkipReason.Inaccessible => "janela inacessível",
        SkipReason.Disabled => "desativado",
        _ => reason.ToString(),
    };
}

public sealed class MonitorItemViewModel : ObservableObject
{
    private readonly Action<MonitorItemViewModel> _changed;
    private bool _enabled;
    private TargetMode? _targetMode;

    public MonitorItemViewModel(string id, string label, string detail, bool enabled, TargetMode? targetMode, Action<MonitorItemViewModel> changed)
    {
        Id = id;
        Label = label;
        Detail = detail;
        _enabled = enabled;
        _targetMode = targetMode;
        _changed = changed;
    }

    public string Id { get; }
    public string Label { get; }
    public string Detail { get; }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (Set(ref _enabled, value))
            {
                _changed(this);
            }
        }
    }

    public TargetMode? TargetMode
    {
        get => _targetMode;
        set
        {
            if (Set(ref _targetMode, value))
            {
                _changed(this);
            }
        }
    }
}
