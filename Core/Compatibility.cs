using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
#if NETFRAMEWORK
using System.Diagnostics;
#endif

namespace Sputnik;

internal static class Compatibility
{
#if NET40 || NET461 || NET462
    internal static IEnumerable<T> Append<T>(this IEnumerable<T> items, T last)
    {
        foreach (var item in items) yield return item;
        yield return last;
    }

    // Live regions were added in WPF 4.7.1, which can be installed in place.
    private static readonly DependencyProperty? LiveSetting =
        typeof(AutomationProperties).GetField("LiveSettingProperty")?.GetValue(null) as DependencyProperty;
#endif

    internal static void SetLiveRegion(DependencyObject target, bool assertive = false)
    {
#if NET40 || NET461 || NET462
        if (LiveSetting is { } property)
            target.SetValue(property, Enum.Parse(property.PropertyType, assertive ? "Assertive" : "Polite"));
#else
        AutomationProperties.SetLiveSetting(target, assertive ? AutomationLiveSetting.Assertive : AutomationLiveSetting.Polite);
#endif
    }

    internal static (double DpiScaleX, double DpiScaleY) GetDpi(Visual visual)
    {
#if NET40 || NET461
        var transform = PresentationSource.FromVisual(visual)?.CompositionTarget?.TransformToDevice ?? Matrix.Identity;
        return (transform.M11, transform.M22);
#else
        var scale = VisualTreeHelper.GetDpi(visual);
        return (scale.DpiScaleX, scale.DpiScaleY);
#endif
    }

    internal static string? ProcessPath
    {
        get
        {
#if NETFRAMEWORK
            using var process = Process.GetCurrentProcess();
            return process.MainModule?.FileName;
#else
            return Environment.ProcessPath;
#endif
        }
    }

    internal static void ReplaceFile(string source, string destination)
    {
#if NETFRAMEWORK
        if (File.Exists(destination)) File.Replace(source, destination, null);
        else File.Move(source, destination);
#else
        File.Move(source, destination, overwrite: true);
#endif
    }

    internal static int ProcessId { get; } = GetProcessId();

    private static int GetProcessId()
    {
#if NETFRAMEWORK
        using var process = Process.GetCurrentProcess();
        return process.Id;
#else
        return Environment.ProcessId;
#endif
    }

    internal static double Clamp(double value, double min, double max)
    {
#if NETFRAMEWORK
        if (min > max) throw new ArgumentException("The minimum must not exceed the maximum.", nameof(min));
        if (value < min) return min;
        if (value > max) return max;
        return value;
#else
        return Math.Clamp(value, min, max);
#endif
    }

    internal static bool IsFullyQualifiedPath(string path)
    {
#if NETFRAMEWORK
        static bool IsSeparator(char value) => value is '\\' or '/';
        return path.Length >= 3 &&
               ((path[0] is >= 'A' and <= 'Z' or >= 'a' and <= 'z' && path[1] == ':' && IsSeparator(path[2])) ||
                (IsSeparator(path[0]) && IsSeparator(path[1])));
#else
        return Path.IsPathFullyQualified(path);
#endif
    }

    internal static string NormalizeLineEndings(string text)
    {
#if NETFRAMEWORK
        return text.Replace("\r\n", "\n").Replace('\r', '\n').Replace('\f', '\n')
            .Replace('\u0085', '\n').Replace('\u2028', '\n').Replace('\u2029', '\n');
#else
        return text.ReplaceLineEndings("\n");
#endif
    }
}
