using SteinAnimation.Platform.Windows;

namespace SteinAnimation.Engine;

/// <summary>Reuses a few overlay windows so starting an animation does not create a window each time.</summary>
internal sealed class OverlayPool : IDisposable
{
    private const int MaxIdle = 2;
    private readonly Stack<OverlayWindow> _idle = new();

    public OverlayWindow Rent() => _idle.Count > 0 ? _idle.Pop() : new OverlayWindow();

    public void Return(OverlayWindow overlay)
    {
        overlay.Hide();
        if (_idle.Count < MaxIdle)
        {
            _idle.Push(overlay);
        }
        else
        {
            overlay.Dispose();
        }
    }

    public void Dispose()
    {
        while (_idle.Count > 0)
        {
            _idle.Pop().Dispose();
        }
    }
}
