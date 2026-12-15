using SteinAnimation.Core.Policy;
using SteinAnimation.Core.Settings;

namespace SteinAnimation.Core.Tests;

public class WindowPolicyTests
{
    private const int Own = 1000;

    private static WindowCandidate Normal(string cls = "Notepad", string? process = "notepad.exe") => new()
    {
        ClassName = cls,
        ProcessName = process,
        ProcessId = 42,
        IsVisible = true,
        Width = 800,
        Height = 600,
    };

    [Fact]
    public void NormalWindow_IsAnimatedAndCanBeHidden()
    {
        var d = WindowPolicy.Evaluate(Normal(), new GenieSettings(), Own);
        Assert.True(d.Animate);
        Assert.True(d.CanHideForRestore);
    }

    [Fact]
    public void Disabled_SkipsEverything()
    {
        Assert.Equal(SkipReason.Disabled, WindowPolicy.Evaluate(Normal(), new GenieSettings { Enabled = false }, Own).Reason);
    }

    [Theory]
    [InlineData("consent.exe")]
    [InlineData("LogonUI.exe")]
    [InlineData("credentialuibroker.exe")]
    [InlineData("LockApp.exe")]
    public void SecurityUi_IsNeverTouched(string process)
    {
        var d = WindowPolicy.Evaluate(Normal(process: process), new GenieSettings(), Own);
        Assert.False(d.Animate);
        Assert.Equal(SkipReason.SystemWindow, d.Reason);
    }

    [Theory]
    [InlineData("Shell_TrayWnd")]
    [InlineData("Progman")]
    [InlineData("Credential Dialog Xaml Host")]
    public void ShellAndCredentialClasses_AreSkipped(string cls)
    {
        Assert.Equal(SkipReason.SystemWindow, WindowPolicy.Evaluate(Normal(cls), new GenieSettings(), Own).Reason);
    }

    [Fact]
    public void ProtectedContent_IsSkipped()
    {
        var d = WindowPolicy.Evaluate(Normal() with { DisplayAffinity = 0x11 }, new GenieSettings(), Own);
        Assert.Equal(SkipReason.ProtectedContent, d.Reason);
    }

    [Fact]
    public void UserExclusions_AreCaseInsensitive()
    {
        var s = new GenieSettings { ExcludedProcesses = ["NOTEPAD.EXE"] };
        Assert.Equal(SkipReason.Excluded, WindowPolicy.Evaluate(Normal(), s, Own).Reason);
    }

    [Fact]
    public void OwnProcess_ChildAndToolWindows_AreSkipped()
    {
        var s = new GenieSettings();
        Assert.Equal(SkipReason.OwnProcess, WindowPolicy.Evaluate(Normal() with { ProcessId = Own }, s, Own).Reason);
        Assert.Equal(SkipReason.NotTopLevel, WindowPolicy.Evaluate(Normal() with { IsChild = true }, s, Own).Reason);
        Assert.Equal(SkipReason.NotTopLevel, WindowPolicy.Evaluate(Normal() with { IsToolWindow = true }, s, Own).Reason);
    }

    [Fact]
    public void TinyWindows_AreSkipped()
    {
        Assert.Equal(SkipReason.TooSmall, WindowPolicy.Evaluate(Normal() with { Width = 50 }, new GenieSettings(), Own).Reason);
    }

    [Fact]
    public void LayeredUwpOrInaccessibleWindows_AnimateButAreNeverModified()
    {
        var s = new GenieSettings();
        Assert.False(WindowPolicy.Evaluate(Normal() with { IsLayered = true }, s, Own).CanHideForRestore);
        Assert.False(WindowPolicy.Evaluate(Normal("ApplicationFrameWindow"), s, Own).CanHideForRestore);
        var elevated = WindowPolicy.Evaluate(Normal(process: null), s, Own);
        Assert.True(elevated.Animate);
        Assert.False(elevated.CanHideForRestore);
    }
}
