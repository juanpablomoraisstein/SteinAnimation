using SteinAnimation.Platform.OsServices;

namespace SteinAnimation.Engine;

/// <summary>
/// Turns off the built-in Windows minimize/maximize animation while Genie animations are active
/// (otherwise both would play), and turns it back on afterwards. The change is session-only and
/// recorded in <see cref="RecoveryStore"/> so a crash is repaired on the next start.
/// </summary>
public sealed class SystemAnimationGuard
{
    private readonly RecoveryStore _recovery;
    private readonly IEngineLog _log;
    private readonly object _gate = new();

    public SystemAnimationGuard(RecoveryStore recovery, IEngineLog log)
    {
        _recovery = recovery;
        _log = log;
    }

    public bool IsEngaged { get; private set; }

    /// <summary>Undo a change left behind by a previous run that did not exit cleanly.</summary>
    public void RecoverFromPreviousRun()
    {
        lock (_gate)
        {
            if (!_recovery.SystemAnimationChanged)
            {
                return;
            }

            if (!SystemAnimation.IsMinimizeAnimationEnabled())
            {
                SystemAnimation.SetMinimizeAnimationEnabled(true);
                _log.Write(LogLevel.Warning, "Restored the Windows minimize animation left disabled by a previous run.");
            }

            _recovery.SetSystemAnimationChanged(false);
        }
    }

    public void Engage()
    {
        lock (_gate)
        {
            if (IsEngaged)
            {
                return;
            }

            if (SystemAnimation.IsMinimizeAnimationEnabled())
            {
                _recovery.SetSystemAnimationChanged(true);
                if (!SystemAnimation.SetMinimizeAnimationEnabled(false))
                {
                    _recovery.SetSystemAnimationChanged(false);
                    _log.Write(LogLevel.Warning, "Could not disable the Windows minimize animation; both animations may play.");
                    return;
                }
            }

            IsEngaged = true;
        }
    }

    public void Release()
    {
        lock (_gate)
        {
            if (!IsEngaged)
            {
                return;
            }

            IsEngaged = false;
            if (_recovery.SystemAnimationChanged)
            {
                SystemAnimation.SetMinimizeAnimationEnabled(true);
                _recovery.SetSystemAnimationChanged(false);
            }
        }
    }
}
