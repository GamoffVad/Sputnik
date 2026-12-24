using System.IO;

namespace Sputnik;

internal sealed class SftpClient : IDisposable
{
    private readonly NativeTransport transport = new();
    internal string WorkingDirectory { get; }
    internal sealed record Entry(string Name, long Length, bool IsDirectory, bool IsRegularFile);

    internal SftpClient(SftpSettings settings, string? expected, out string fingerprint)
    {
        try
        {
            var reply = transport.Call<string[]>(new
            {
                op = "connect", host = settings.Host.Trim(), settings.Port, user = settings.User.Trim(),
                settings.Password, settings.Key, fingerprint = expected
            });
            fingerprint = reply[0];
            WorkingDirectory = reply[1];
        }
        catch { transport.Dispose(); throw; }
    }

    internal bool Exists(string path) => transport.Call<bool>(new { op = "exists", path });
    internal void CreateDirectory(string path) => transport.Call<bool>(new { op = "mkdir", path });
    internal Entry[] ListDirectory(string path) => transport.Call<Entry[]>(new { op = "list", path });
    internal void DownloadFile(string path, Stream target)
    {
        transport.Call<bool>(new { op = "download", path });
        using var stream = transport.Body(128_000_000);
        stream.CopyTo(target);
    }
    internal void UploadFile(Stream source, string path, bool overwrite) =>
        transport.Call<bool>(new { op = "upload", path, length = source.Length - source.Position, overwrite }, source);
    internal void RenameFile(string path, string destination, bool overwrite) =>
        transport.Call<bool>(new { op = "rename", path, destination, overwrite });
    public void Dispose() => transport.Dispose();
}

internal sealed class ZipFile : IDisposable
{
    private readonly NativeTransport transport = new();
    internal List<ZipArchiveEntry> Entries { get; }
    private sealed record Entry(string Name, long Length);
    private ZipFile(string path)
    {
        try
        {
            var files = transport.Call<Entry[]>(new { op = "zip", path = Path.GetFullPath(path) });
            Entries = files.Select((item, index) => new ZipArchiveEntry(transport, index, item.Name, item.Length)).ToList();
        }
        catch { transport.Dispose(); throw; }
    }
    internal static ZipFile OpenRead(string path) => new(path);
    public void Dispose() => transport.Dispose();
}

internal sealed record ZipArchiveEntry(NativeTransport Transport, int Index, string FullName, long Length)
{
    internal Stream Open()
    {
        Transport.Call<bool>(new { op = "entry", Index });
        return Transport.Body(Length);
    }
}
