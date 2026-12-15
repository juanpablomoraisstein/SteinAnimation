namespace SteinAnimation.Core.Layout;

/// <summary>Where on the taskbar the genie should go.</summary>
public enum TargetMode
{
    /// <summary>The clicked taskbar button when the cursor is on the taskbar, otherwise follows the taskbar alignment.</summary>
    Auto,

    /// <summary>The middle of the taskbar.</summary>
    TaskbarCenter,

    /// <summary>The start of the taskbar (left, or top for vertical taskbars).</summary>
    TaskbarStart,

    /// <summary>The point of the taskbar closest to the mouse cursor.</summary>
    MouseCursor,
}
