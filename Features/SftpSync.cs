using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
#if !NET40
using Renci.SshNet;
#endif

namespace Sputnik;

// Server transport for FolderSync: the server keeps the same "Sputnik-sync-v1" peer files that a
// shared folder would hold; they are mirrored through a local cache so merge logic stays unchanged.
internal sealed record SftpSettings(string Host, int Port, string User, string Password, string Remote, string Fingerprint, string Key = "", string PublicKey = "")
{
    internal const string Mode = "sftp";

    internal static string Protect(string password) => password.Length == 0 ? "" :
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(password), null, DataProtectionScope.CurrentUser));

    internal static string Unprotect(string secret)
    {
        if (secret.Length == 0) return "";
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(secret), null, DataProtectionScope.CurrentUser)); }
        catch (Exception error) when (error is CryptographicException or FormatException)
        { throw new InvalidOperationException("Не удалось расшифровать пароль. Введите его заново."); }
    }

    internal static SftpSettings? From(JsonObject config) => config["mode"]?.ToString() != Mode ? null :
        new(config["host"]?.ToString() ?? "", config["port"]?.GetValue<int>() ?? 22, config["user"]?.ToString() ?? "",
            Unprotect(config["secret"]?.ToString() ?? ""), config["remote"]?.ToString() ?? "", config["fingerprint"]?.ToString() ?? "",
            Unprotect(config["keySecret"]?.ToString() ?? ""), config["pub"]?.ToString() ?? "");

    internal JsonObject ToConfig(bool enabled) => new()
    {
        ["enabled"] = enabled, ["mode"] = Mode, ["host"] = Host, ["port"] = Port, ["user"] = User,
        ["secret"] = Protect(Password), ["keySecret"] = Protect(Key), ["pub"] = PublicKey, ["remote"] = Remote, ["fingerprint"] = Fingerprint, ["folder"] = ""
    };

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(Host) || Host.Any(char.IsWhiteSpace) || Host.Length > 253)
            throw new InvalidOperationException("Укажите адрес сервера, например 78.17.130.38.");
        if (Port is < 1 or > 65535)
            throw new InvalidOperationException("Порт должен быть числом от 1 до 65535.");
        if (string.IsNullOrWhiteSpace(User))
            throw new InvalidOperationException("Укажите логин.");
        if (Key.Length == 0 && Password.Length == 0)
            throw new InvalidOperationException("Укажите пароль или создайте SSH-ключ.");
        if (string.IsNullOrWhiteSpace(Remote))
            throw new InvalidOperationException("Укажите папку на сервере, например /home/user/sputnik.");
        if (Remote.Contains("..", StringComparison.Ordinal) || Remote.Any(char.IsControl))
            throw new InvalidOperationException("Недопустимый путь к папке на сервере.");
    }
}

internal static class SftpSync
{
    private const string Folder = "Sputnik-sync-v1";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    internal static string CacheDirectory(string data, string profile) =>
        Path.Combine(data, "sync-remote", string.Concat(profile.Select(c => char.IsLetterOrDigit(c) ? c : '_')));

    // expected == null: accept any key and report it (first contact); otherwise it must match.
    internal static SftpClient Connect(SftpSettings settings, string? expected, out string fingerprint)
    {
#if NET40
        return new SftpClient(settings, expected, out fingerprint);
#else
        string seen = "";
        bool mismatch = false;
        string login = settings.User.Trim();
        AuthenticationMethod method;
        if (settings.Key.Length > 0)
        {
            try { method = new PrivateKeyAuthenticationMethod(login, new PrivateKeyFile(new MemoryStream(Encoding.UTF8.GetBytes(settings.Key)))); }
            catch (Exception) { throw new InvalidOperationException("Не удалось прочитать ключ. Нужен закрытый ключ без парольной фразы."); }
        }
        else method = new PasswordAuthenticationMethod(login, settings.Password);
        var info = new ConnectionInfo(settings.Host.Trim(), settings.Port, login, method) { Timeout = Timeout };
        var client = new SftpClient(info) { OperationTimeout = TimeSpan.FromSeconds(60) };
        client.HostKeyReceived += (_, e) =>
        {
            seen = e.FingerPrintSHA256;
            e.CanTrust = string.IsNullOrEmpty(expected) || string.Equals(expected, seen, StringComparison.Ordinal);
            mismatch = !e.CanTrust;
        };
        try { client.Connect(); }
        catch (Exception error)
        {
            client.Dispose();
            throw Translate(error, mismatch, settings.Key.Length > 0);
        }
        fingerprint = seen;
        return client;
#endif
    }

#if !NET40
    private static Exception Translate(Exception error, bool mismatch, bool keyAuth = false)
    {
        if (mismatch)
            return new InvalidOperationException("Ключ сервера изменился. Если вы не меняли сервер, подключение небезопасно. Нажмите «Проверить подключение», чтобы подтвердить новый ключ.");
        return error switch
        {
            Renci.SshNet.Common.SshAuthenticationException => new InvalidOperationException(keyAuth ? "Сервер не принял ключ. Добавьте открытый ключ на сервер командой из окна синхронизации." : "Сервер отклонил логин или пароль."),
            Renci.SshNet.Common.SshConnectionException or System.Net.Sockets.SocketException => new InvalidOperationException("Не удалось подключиться к серверу. Проверьте адрес, порт и интернет."),
            Renci.SshNet.Common.SshOperationTimeoutException => new InvalidOperationException("Сервер не отвечает."),
            _ => error
        };
    }
#endif

    private static string Root(SftpClient client, SftpSettings settings)
    {
        string remote = settings.Remote.Trim().Replace('\\', '/');
        if (remote == "~") remote = client.WorkingDirectory;
        else if (remote.StartsWith("~/", StringComparison.Ordinal)) remote = client.WorkingDirectory.TrimEnd('/') + "/" + remote.Substring(2);
        else if (!remote.StartsWith("/", StringComparison.Ordinal)) remote = client.WorkingDirectory.TrimEnd('/') + "/" + remote;
        return remote.TrimEnd('/');
    }

    private static void EnsureDirectory(SftpClient client, string path)
    {
        string current = "";
        foreach (string part in path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
        {
            current += "/" + part;
            if (!client.Exists(current)) client.CreateDirectory(current);
        }
    }

    // Checks login and folder access without changing anything.
    internal static string Test(SftpSettings settings, out string fingerprint)
    {
        settings.Validate();
        using var client = Connect(settings, settings.Fingerprint.Length > 0 ? settings.Fingerprint : null, out fingerprint);
        string root = Root(client, settings);
        return client.Exists(root + "/" + Folder) ? "Подключение работает, папка найдена." :
            client.Exists(root) ? "Подключение работает. Данные в папке появятся после первой синхронизации." :
            "Подключение работает. Папка " + root + " будет создана при первой синхронизации.";
    }

    internal static void Download(SftpSettings settings, string cache)
    {
        using var client = Connect(settings, settings.Fingerprint.Length > 0 ? settings.Fingerprint : null, out _);
        string sync = Root(client, settings) + "/" + Folder;
        string target = Path.Combine(cache, Folder);
        var names = new List<string>();
        if (client.Exists(sync))
        {
            foreach (var file in client.ListDirectory(sync))
            {
                if (!file.IsRegularFile || !file.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || file.Name.Any(c => c is '/' or '\\' or ':')) continue;
                if (file.Length > 128_000_000) throw new InvalidDataException("Файл синхронизации слишком велик.");
                names.Add(file.Name);
            }
            if (names.Count > 100) throw new InvalidDataException("Слишком много устройств на сервере.");
        }
        Directory.CreateDirectory(target);
        foreach (string old in Directory.GetFiles(target, "*.json")) File.Delete(old);
        foreach (string name in names)
        {
            using var stream = File.Create(Path.Combine(target, name));
            client.DownloadFile(sync + "/" + name, stream);
        }
    }

    internal static void Upload(SftpSettings settings, string localFile)
    {
        using var client = Connect(settings, settings.Fingerprint.Length > 0 ? settings.Fingerprint : null, out _);
        string sync = Root(client, settings) + "/" + Folder;
        EnsureDirectory(client, sync);
        string name = Path.GetFileName(localFile), temp = sync + "/" + name + ".tmp";
        using (var stream = File.OpenRead(localFile))
            client.UploadFile(stream, temp, true);
        client.RenameFile(temp, sync + "/" + name, true);
    }
}

internal static class SftpKeyInstall
{
    // Reads the server's host key without sending any credentials (the connection is refused on purpose).
    internal static string ProbeFingerprint(string host, int port)
    {
#if NET40
        using var transport = new NativeTransport();
        return transport.Call<string>(new { op = "probe", host = host.Trim(), port });
#else
        string seen = "";
        var info = new ConnectionInfo(host.Trim(), port, "probe", new PasswordAuthenticationMethod("probe", "probe")) { Timeout = TimeSpan.FromSeconds(15) };
        using var client = new SshClient(info);
        client.HostKeyReceived += (_, e) => { seen = e.FingerPrintSHA256; e.CanTrust = false; };
        try { client.Connect(); } catch (Exception) { }
        if (seen.Length == 0) throw new InvalidOperationException("Не удалось подключиться к серверу. Проверьте адрес и порт.");
        return seen;
#endif
    }

    // Logs in once with the password and appends the public key to authorized_keys.
    internal static void Install(string host, int port, string user, string password, string fingerprint, string publicKey)
    {
        if (publicKey.Any(c => c is '\'' or '\n' or '\r')) throw new InvalidOperationException("Недопустимый ключ.");
#if NET40
        using var transport = new NativeTransport();
        transport.Call<bool>(new { op = "install", host = host.Trim(), port, user = user.Trim(), password, fingerprint, publicKey });
#else
        bool mismatch = false;
        var info = new ConnectionInfo(host.Trim(), port, user.Trim(), new PasswordAuthenticationMethod(user.Trim(), password)) { Timeout = TimeSpan.FromSeconds(20) };
        using var client = new SshClient(info);
        client.HostKeyReceived += (_, e) => { e.CanTrust = string.Equals(e.FingerPrintSHA256, fingerprint, StringComparison.Ordinal); mismatch = !e.CanTrust; };
        try { client.Connect(); }
        catch (Exception error)
        {
            throw mismatch ? new InvalidOperationException("Ключ сервера изменился. Подключение остановлено.") :
                error is Renci.SshNet.Common.SshAuthenticationException ? new InvalidOperationException("Сервер отклонил логин или пароль.") :
                new InvalidOperationException("Не удалось подключиться к серверу: " + error.Message);
        }
        var result = client.RunCommand(SshKeys.InstallCommand(publicKey));
        if (result.ExitStatus != 0)
            throw new InvalidOperationException("Не удалось добавить ключ на сервер: " + result.Error.Trim());
#endif
    }
}

internal static class SftpFolders
{
    private static string Resolve(SftpClient client, string path)
    {
        path = (path ?? "").Trim().Replace((char)92, '/');
        if (path.Length == 0 || path == "~") return client.WorkingDirectory;
        if (path.StartsWith("~/", StringComparison.Ordinal)) return client.WorkingDirectory.TrimEnd('/') + "/" + path.Substring(2);
        if (!path.StartsWith("/", StringComparison.Ordinal)) return client.WorkingDirectory.TrimEnd('/') + "/" + path;
        return path.Length > 1 ? path.TrimEnd('/') : path;
    }

    internal static string Parent(string path)
    {
        int cut = path.TrimEnd('/').LastIndexOf('/');
        return cut <= 0 ? "/" : path.Substring(0, cut);
    }

    // Subfolders of a server folder; a folder that does not exist yet falls back to its nearest existing parent.
    internal static (string Path, string[] Folders) List(SftpSettings settings, string path)
    {
        using var client = SftpSync.Connect(settings, settings.Fingerprint.Length > 0 ? settings.Fingerprint : null, out _);
        string current = Resolve(client, path);
        while (current != "/" && !client.Exists(current)) current = Parent(current);
        var names = client.ListDirectory(current)
            .Where(e => e.IsDirectory && e.Name != "." && e.Name != ".." && !e.Name.StartsWith(".", StringComparison.Ordinal))
            .Select(e => e.Name).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToArray();
        return (current, names);
    }

    internal static string Create(SftpSettings settings, string parent, string name)
    {
        name = name.Trim();
        if (name.Length == 0 || name.Length > 100 || name is "." or ".." || name.Any(c => c == '/' || c == (char)92 || char.IsControl(c)))
            throw new InvalidOperationException("Недопустимое имя папки.");
        using var client = SftpSync.Connect(settings, settings.Fingerprint.Length > 0 ? settings.Fingerprint : null, out _);
        string path = Resolve(client, parent).TrimEnd('/') + "/" + name;
        if (client.Exists(path)) throw new InvalidOperationException("Такая папка уже есть.");
        client.CreateDirectory(path);
        return path;
    }
}
