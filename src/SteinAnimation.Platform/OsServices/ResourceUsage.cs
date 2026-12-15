using System.Diagnostics;
using SteinAnimation.Platform.Native;

namespace SteinAnimation.Platform.OsServices;

public readonly record struct ResourceSnapshot(long WorkingSetBytes, long PrivateBytes, double CpuPercent, int GdiObjects, int UserObjects, int Threads);

/// <summary>Samples this process' CPU and memory usage. Not thread-safe; sample from one thread.</summary>
public sealed class ResourceUsage
{
    private TimeSpan _lastCpu;
    private long _lastTicks;

    public ResourceSnapshot Sample()
    {
        using var process = Process.GetCurrentProcess();
        var now = Stopwatch.GetTimestamp();
        var cpu = process.TotalProcessorTime;
        double percent = 0;
        if (_lastTicks != 0)
        {
            var wall = Stopwatch.GetElapsedTime(_lastTicks, now).TotalMilliseconds;
            if (wall > 0)
            {
                percent = (cpu - _lastCpu).TotalMilliseconds / wall / Environment.ProcessorCount * 100;
            }
        }

        _lastCpu = cpu;
        _lastTicks = now;
        var self = NativeMethods.GetCurrentProcess();
        return new ResourceSnapshot(
            process.WorkingSet64,
            process.PrivateMemorySize64,
            Math.Max(0, percent),
            (int)NativeMethods.GetGuiResources(self, NativeMethods.GR_GDIOBJECTS),
            (int)NativeMethods.GetGuiResources(self, NativeMethods.GR_USEROBJECTS),
            process.Threads.Count);
    }
}
