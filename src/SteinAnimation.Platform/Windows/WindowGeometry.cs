using SteinAnimation.Core.Geometry;

namespace SteinAnimation.Platform.Windows;

/// <summary>
/// Visible frame of a window (DWM extended frame bounds, without the invisible resize borders)
/// and the full window rectangle, both in physical screen pixels.
/// </summary>
public readonly record struct WindowGeometry(RectI Frame, RectI WindowRect, bool WasMaximized)
{
    public bool IsValid => !Frame.IsEmpty && !WindowRect.IsEmpty;
}
