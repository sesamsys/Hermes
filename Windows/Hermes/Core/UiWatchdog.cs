using System.Diagnostics;
using Microsoft.UI.Dispatching;

namespace Hermes.Core;

/// <summary>
/// Logs when the UI thread was busy for a while (the window then can't be moved, scrolled or
/// typed in): a background thread asks it to run a tiny task four times a second, and how late
/// that ran is logged once the UI thread gets to it ("the window was busy for 1200 ms").
/// Diagnostics only.
/// </summary>
public static class UiWatchdog
{
    private const int IntervalMs = 250;
    private const int ReportOverMs = 300;

    public static void Start(DispatcherQueue ui, HermesCore core)
    {
        var started = Stopwatch.StartNew();
        // When the last reported stretch ended: the tasks that queued up during it aren't reported again.
        long reportedUntil = 0;
        var thread = new Thread(() =>
        {
            while (true)
            {
                var asked = Stopwatch.GetTimestamp();
                ui.TryEnqueue(DispatcherQueuePriority.High, () =>
                {
                    var late = Stopwatch.GetElapsedTime(asked).TotalMilliseconds;
                    if (late > ReportOverMs && asked > reportedUntil)
                    {
                        reportedUntil = Stopwatch.GetTimestamp();
                        core.Log($"Windows: the window was busy for {late:0} ms ({started.Elapsed.TotalSeconds:0} s after launch)");
                    }
                });
                Thread.Sleep(IntervalMs);
            }
        })
        {
            IsBackground = true,
            Name = "UI watchdog",
        };
        thread.Start();
    }
}
