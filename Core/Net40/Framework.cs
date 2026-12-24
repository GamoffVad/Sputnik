using System.Reflection;
using System.Windows.Threading;

namespace Sputnik;

internal static class AppContext
{
    internal static string BaseDirectory => AppDomain.CurrentDomain.BaseDirectory;
}

internal static class FrameworkExtensions
{
    private const long UnixEpochMilliseconds = 62_135_596_800_000L;

    extension(DateTimeOffset value)
    {
        internal long ToUnixTimeMilliseconds() =>
            value.UtcDateTime.Ticks / TimeSpan.TicksPerMillisecond - UnixEpochMilliseconds;

        internal static DateTimeOffset FromUnixTimeMilliseconds(long milliseconds)
        {
            if (milliseconds is < -UnixEpochMilliseconds or > 253_402_300_799_999L)
                throw new ArgumentOutOfRangeException(nameof(milliseconds));
            return new DateTimeOffset((UnixEpochMilliseconds + milliseconds) * TimeSpan.TicksPerMillisecond, TimeSpan.Zero);
        }
    }

    extension(Task)
    {
        internal static Task Run(Action action) => TaskEx.Run(action);
        internal static Task<T> Run<T>(Func<T> action) => TaskEx.Run(action);
    }

    internal static bool Contains(this string text, string value, StringComparison comparison) =>
        text.IndexOf(value, comparison) >= 0;

    internal static T? GetCustomAttribute<T>(this Assembly assembly) where T : Attribute =>
        (T?)Attribute.GetCustomAttribute(assembly, typeof(T));

    internal static Task InvokeAsync(this Dispatcher dispatcher, Action action)
    {
        var result = new TaskCompletionSource<bool>();
        var operation = dispatcher.BeginInvoke(new Action(() =>
        {
            try { action(); result.TrySetResult(true); }
            catch (Exception e) { result.TrySetException(e); }
        }));
        operation.Aborted += (_, _) => result.TrySetCanceled();
        if (operation.Status == DispatcherOperationStatus.Aborted) result.TrySetCanceled();
        return result.Task;
    }
}
