namespace SteinAnimation.Engine;

public enum LogLevel
{
    Debug,
    Info,
    Warning,
    Error,
}

/// <summary>Minimal logging sink so the engine stays free of logging frameworks.</summary>
public interface IEngineLog
{
    void Write(LogLevel level, string message);
}

public sealed class NullEngineLog : IEngineLog
{
    public static readonly NullEngineLog Instance = new();

    public void Write(LogLevel level, string message)
    {
    }
}
