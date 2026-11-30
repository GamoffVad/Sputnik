using System.Diagnostics;
using System.IO;

namespace Sputnik;

internal static class TargetLauncher
{
    internal static bool IsApplicationTarget(string path) =>
        IsFileTarget(path) &&
        Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase);

    internal static bool IsFileTarget(string path) =>
        Compatibility.IsFullyQualifiedPath(path) && File.Exists(path);

    internal static void OpenTarget(string kind, string target)
    {
        if (kind == "site")
        {
            if (!Uri.TryCreate(WebsiteAddress(target), UriKind.Absolute, out var website) || website.Scheme is not ("http" or "https"))
                throw new InvalidOperationException("Браузер не может открыть этот адрес.");
            target = website.AbsoluteUri;
        }
        else if (kind != "app" || !IsFileTarget(target))
            throw new InvalidOperationException("Выберите существующий файл, программу или ярлык.");

        Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    }

    internal static string WebsiteAddress(string address)
    {
        address = address.Trim();
        if (address.StartsWith("//", StringComparison.Ordinal)) address = address[2..];
        if (address.IndexOf("://", StringComparison.Ordinal) >= 0) return address;
        if (Uri.TryCreate("http://" + address, UriKind.Absolute, out var local) &&
            (local.IsLoopback || local.Host.Equals("0.0.0.0", StringComparison.Ordinal) || local.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)))
            return "http://" + address;
        return "https://" + address;
    }
}
