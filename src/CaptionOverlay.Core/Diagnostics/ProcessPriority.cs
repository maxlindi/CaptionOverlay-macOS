using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CaptionOverlay.Core.Diagnostics;

/// <summary>
/// Lets local inference yield to what the user is watching: the whole process runs at below-normal CPU priority (nice).
/// Threads that must stay responsive (UI, audio capture) raise themselves with <see cref="KeepThreadResponsive"/>.
/// </summary>
public static class ProcessPriority
{
    public static bool IsBackground { get; private set; }

    /// <summary>Switches between background priority (local models) and normal priority. Failures are logged, never thrown.</summary>
    public static void SetBackground(bool background, ILogger? logger = null)
    {
        logger ??= NullLogger.Instance;
        if (OperatingSystem.IsMacOS())
        {
            // Apple Silicon schedules by QoS: a lowered nice value can push inference onto the efficiency cores.
            return;
        }
        if (background == IsBackground)
        {
            return;
        }
        IsBackground = background;
        try
        {
            using var process = Process.GetCurrentProcess();
            process.PriorityClass = background ? ProcessPriorityClass.BelowNormal : ProcessPriorityClass.Normal;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            logger.LogDebug(ex, "Could not change the CPU priority");
        }
        logger.LogInformation("Process priority: {Priority}", background ? "below normal, local inference yields to other apps" : "normal");
    }

    /// <summary>
    /// Raises the calling thread so it keeps the priority of a normal app's thread even while the process runs in the
    /// background (below-normal class base 6 + highest 2 = 8, the normal base).
    /// </summary>
    public static void KeepThreadResponsive()
    {
        try
        {
            Thread.CurrentThread.Priority = ThreadPriority.Highest;
        }
        catch (ThreadStateException)
        {
        }
    }
}
