using System.Windows;
using System.Windows.Threading;

namespace Sputnik;

internal static class UiLifetime
{
    // Stops the timer when the window closes so no tick can fire against a closed window.
    internal static DispatcherTimer StopOnClosed(this DispatcherTimer timer, Window window)
    {
        window.Closed += (_, _) => timer.Stop();
        return timer;
    }

    // Fire-and-forget guard: faults are logged (never rethrown on the finalizer thread).
    internal static void Observe(Task task, string stage, Action<string, string>? log = null)
    {
        log ??= (s, d) => App.WriteDiagnostic(s, d);
        task.ContinueWith(t => log(stage, t.Exception!.GetBaseException().ToString()),
            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }
}
