using SteinAnimation.Core.Animation;
using SteinAnimation.Core.Layout;
using SteinAnimation.Core.Settings;

namespace SteinAnimation.Core.Tests;

public class SettingsValidatorTests
{
    [Fact]
    public void Defaults_AreValid()
    {
        var (_, issues) = SettingsValidator.Normalize(new GenieSettings());
        Assert.Empty(issues);
    }

    [Fact]
    public void Null_GivesDefaults()
    {
        var (settings, issues) = SettingsValidator.Normalize(null);
        Assert.NotNull(settings);
        Assert.NotEmpty(issues);
    }

    [Fact]
    public void OutOfRangeValues_AreClamped()
    {
        var input = new GenieSettings { DurationMs = 99999, Speed = 0, Intensity = 3, Curvature = -1 };
        var (s, issues) = SettingsValidator.Normalize(input);
        Assert.Equal(GenieSettings.MaxDurationMs, s.DurationMs);
        Assert.Equal(GenieSettings.MinSpeed, s.Speed);
        Assert.Equal(1, s.Intensity);
        Assert.Equal(0, s.Curvature);
        Assert.Equal(4, issues.Count);
    }

    [Fact]
    public void NaN_UsesDefaults()
    {
        var (s, _) = SettingsValidator.Normalize(new GenieSettings { Speed = double.NaN, Intensity = double.PositiveInfinity });
        Assert.Equal(1.0, s.Speed);
        Assert.Equal(0.75, s.Intensity);
    }

    [Fact]
    public void UnknownEnums_UseDefaults()
    {
        var (s, issues) = SettingsValidator.Normalize(new GenieSettings { Easing = (EasingKind)99, TargetMode = (TargetMode)42, Theme = (ThemePreference)9 });
        Assert.Equal(EasingKind.EaseInOutSine, s.Easing);
        Assert.Equal(TargetMode.Auto, s.TargetMode);
        Assert.Equal(ThemePreference.System, s.Theme);
        Assert.Equal(3, issues.Count);
    }

    [Theory]
    [InlineData("game.exe", "game.exe")]
    [InlineData("  Game  ", "Game.exe")]
    [InlineData(@"C:\Program Files\App\app.EXE", "app.EXE")]
    [InlineData("\"quoted.exe\"", "quoted.exe")]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("bad|name", null)]
    [InlineData(@"C:\dir\", null)]
    public void ProcessNames_AreNormalized(string raw, string? expected)
    {
        Assert.Equal(expected, SettingsValidator.NormalizeProcessName(raw));
    }

    [Fact]
    public void ExcludedProcesses_AreDeduplicatedAndLimited()
    {
        var list = Enumerable.Range(0, 300).Select(i => $"p{i}.exe").Concat(["P0.EXE", "bad<>"]).ToList();
        var (s, issues) = SettingsValidator.Normalize(new GenieSettings { ExcludedProcesses = list });
        Assert.Equal(SettingsValidator.MaxExcludedProcesses, s.ExcludedProcesses.Count);
        Assert.Contains(issues, i => i.Contains("Invalid", StringComparison.Ordinal));
    }

    [Fact]
    public void MonitorOverrides_AreSanitized()
    {
        var input = new GenieSettings();
        input.Monitors[@"\\.\DISPLAY1"] = new MonitorSettings { Enabled = false, TargetMode = (TargetMode)77 };
        input.Monitors[" "] = new MonitorSettings();
        var (s, _) = SettingsValidator.Normalize(input);
        Assert.Single(s.Monitors);
        Assert.Null(s.Monitors[@"\\.\DISPLAY1"].TargetMode);
        Assert.False(s.IsMonitorEnabled(@"\\.\display1"));
        Assert.True(s.IsMonitorEnabled(@"\\.\DISPLAY9"));
        Assert.True(s.IsMonitorEnabled(null));
    }

    [Fact]
    public void PerMonitorTargetMode_OverridesGlobal()
    {
        var s = new GenieSettings { TargetMode = TargetMode.TaskbarCenter };
        s.Monitors["A"] = new MonitorSettings { TargetMode = TargetMode.MouseCursor };
        Assert.Equal(TargetMode.MouseCursor, s.TargetModeFor("A"));
        Assert.Equal(TargetMode.TaskbarCenter, s.TargetModeFor("B"));
    }

    [Fact]
    public void EffectiveDuration_AppliesSpeed()
    {
        Assert.Equal(250, new GenieSettings { DurationMs = 500, Speed = 2 }.EffectiveDurationMs);
        Assert.Equal(1000, new GenieSettings { DurationMs = 500, Speed = 0.5 }.EffectiveDurationMs);
    }

    [Fact]
    public void Clone_IsDeep()
    {
        var a = new GenieSettings();
        a.ExcludedProcesses.Add("x.exe");
        a.Monitors["M"] = new MonitorSettings();
        var b = a.Clone();
        b.ExcludedProcesses.Add("y.exe");
        b.Monitors["M"].Enabled = false;
        Assert.Single(a.ExcludedProcesses);
        Assert.True(a.Monitors["M"].Enabled);
    }

    [Fact]
    public void HigherQuality_MeansThinnerAndMoreStrips()
    {
        var previous = new GenieSettings { EffectQuality = 0 }.Detail;
        for (var q = 10; q <= 100; q += 10)
        {
            var detail = new GenieSettings { EffectQuality = q }.Detail;
            Assert.True(detail.StripPixels < previous.StripPixels);
            Assert.True(detail.MaxStrips > previous.MaxStrips);
            previous = detail;
        }
    }

    [Theory]
    [InlineData(-20, 0)]
    [InlineData(55, 55)]
    [InlineData(900, 100)]
    public void EffectQuality_IsClamped(int value, int expected) =>
        Assert.Equal(expected, SettingsValidator.Normalize(new GenieSettings { EffectQuality = value }).Settings.EffectQuality);

    [Fact]
    public void Dock_InvalidValuesAreClampedAndMissingSectionGetsDefaults()
    {
        var bad = new GenieSettings { Dock = new DockSettings { Intensity = 9, Radius = -1, Speed = double.NaN, Smoothness = 2 } };
        var dock = SettingsValidator.Normalize(bad).Settings.Dock;
        Assert.Equal(1, dock.Intensity);
        Assert.Equal(DockSettings.MinRadius, dock.Radius);
        Assert.Equal(new DockSettings().Speed, dock.Speed);
        Assert.Equal(1, dock.Smoothness);
        Assert.NotNull(SettingsValidator.Normalize(new GenieSettings { Dock = null! }).Settings.Dock);
    }

    [Fact]
    public void DockAndGenie_HaveIndependentSwitches()
    {
        var s = new GenieSettings { Enabled = false };
        s.Dock.Intensity = 0.4;
        var copy = SettingsValidator.Normalize(s).Settings;
        Assert.False(copy.Enabled);
        Assert.True(copy.Dock.Enabled);

        copy.Dock.Enabled = false;
        copy.Enabled = true;
        Assert.True(s.Dock.Enabled); // the clone does not share the section
        Assert.Equal(0.4, copy.Dock.Intensity);
    }

    [Fact]
    public void Clone_KeepsQualityOptions()
    {
        var copy = new GenieSettings { EffectQuality = 33, SmoothEdges = false }.Clone();
        Assert.Equal(33, copy.EffectQuality);
        Assert.False(copy.SmoothEdges);
    }
}

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "SteinAnimationTests", Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(_dir, "settings.json");

    [Fact]
    public void DockSettings_RoundTripAndOldFilesWithoutThemStillLoad()
    {
        var store = new SettingsStore(FilePath);
        var s = new GenieSettings();
        s.Dock.Enabled = false;
        s.Dock.Radius = 3.5;
        store.Save(s);
        var loaded = store.Load().Settings;
        Assert.False(loaded.Dock.Enabled);
        Assert.Equal(3.5, loaded.Dock.Radius);

        File.WriteAllText(FilePath, """{ "DurationMs": 700 }""");
        var old = store.Load().Settings;
        Assert.Equal(700, old.DurationMs);
        Assert.True(old.Dock.Enabled);
    }

    [Fact]
    public void ImportLegacy_CopiesOldSettingsOnceAndIgnoresTheOldQualityField()
    {
        var old = Path.Combine(_dir, "old", "settings.json");
        Assert.False(SettingsStore.ImportLegacy(old, FilePath));
        Directory.CreateDirectory(Path.GetDirectoryName(old)!);
        File.WriteAllText(old, """{ "SchemaVersion": 1, "DurationMs": 900, "Quality": "Performance" }""");

        Assert.True(SettingsStore.ImportLegacy(old, FilePath));
        Assert.Equal(900, new SettingsStore(FilePath).Load().Settings.DurationMs);
        Assert.True(File.Exists(old));

        File.WriteAllText(old, """{ "DurationMs": 300 }""");
        Assert.False(SettingsStore.ImportLegacy(old, FilePath));
        Assert.Equal(900, new SettingsStore(FilePath).Load().Settings.DurationMs);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    [Fact]
    public void MissingFile_GivesDefaults()
    {
        var result = new SettingsStore(FilePath).Load();
        Assert.False(result.WasCorrupt);
        Assert.Empty(result.Issues);
        Assert.Equal(new GenieSettings().DurationMs, result.Settings.DurationMs);
    }

    [Fact]
    public void SaveThenLoad_RoundTrips()
    {
        var store = new SettingsStore(FilePath);
        var s = new GenieSettings { DurationMs = 777, Speed = 1.5, Easing = EasingKind.EaseOutCubic, TargetMode = TargetMode.MouseCursor, Enabled = false };
        s.ExcludedProcesses.Add("game.exe");
        s.Monitors[@"\\.\DISPLAY2"] = new MonitorSettings { Enabled = false, TargetMode = TargetMode.TaskbarStart };
        store.Save(s);

        var loaded = new SettingsStore(FilePath).Load().Settings;
        Assert.Equal(777, loaded.DurationMs);
        Assert.Equal(1.5, loaded.Speed);
        Assert.Equal(EasingKind.EaseOutCubic, loaded.Easing);
        Assert.Equal(TargetMode.MouseCursor, loaded.TargetMode);
        Assert.False(loaded.Enabled);
        Assert.Equal(["game.exe"], loaded.ExcludedProcesses);
        Assert.Equal(TargetMode.TaskbarStart, loaded.Monitors[@"\\.\display2"].TargetMode);
        Assert.False(File.Exists(FilePath + ".tmp"));
    }

    [Fact]
    public void EnumsAreStoredAsReadableStrings()
    {
        new SettingsStore(FilePath).Save(new GenieSettings());
        var json = File.ReadAllText(FilePath);
        Assert.Contains("\"EaseInOutSine\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void CorruptFile_IsQuarantinedAndDefaultsUsed()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, "{ not json");
        var result = new SettingsStore(FilePath).Load();
        Assert.True(result.WasCorrupt);
        Assert.True(File.Exists(FilePath + ".corrupt"));
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void HandEditedOutOfRangeValues_AreClampedOnLoad()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, "{ \"DurationMs\": 5, \"Intensity\": 9, // comment\n \"Easing\": \"EaseInQuad\", }");
        var result = new SettingsStore(FilePath).Load();
        Assert.False(result.WasCorrupt);
        Assert.Equal(GenieSettings.MinDurationMs, result.Settings.DurationMs);
        Assert.Equal(1, result.Settings.Intensity);
        Assert.Equal(EasingKind.EaseInQuad, result.Settings.Easing);
        Assert.Equal(2, result.Issues.Count);
    }

    [Fact]
    public void OversizedFile_IsRejected()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, "{\"x\":\"" + new string('a', (int)SettingsStore.MaxFileBytes) + "\"}");
        Assert.True(new SettingsStore(FilePath).Load().WasCorrupt);
    }

    [Fact]
    public void ConcurrentSaves_DoNotCorruptTheFile()
    {
        var store = new SettingsStore(FilePath);
        Parallel.For(0, 50, i => store.Save(new GenieSettings { DurationMs = 200 + i }));
        var loaded = store.Load();
        Assert.False(loaded.WasCorrupt);
        Assert.InRange(loaded.Settings.DurationMs, 200, 249);
    }
}
