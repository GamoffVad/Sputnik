using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Sputnik;

// A server (or GitHub repository) that mirrors the "Sputnik-sync-v1" peer files.
internal interface IRemoteSync
{
    void Download(string cache);
    void Upload(string localFile);
}

internal sealed class SftpRemote(SftpSettings settings) : IRemoteSync
{
    public void Download(string cache) => SftpSync.Download(settings, cache);
    public void Upload(string localFile) => SftpSync.Upload(settings, localFile);
}

internal sealed record GitHubSettings(string Repo, string Branch, string Folder, string Token) : IRemoteSync
{
    internal const string Mode = "github";
    private const string Sync = "Sputnik-sync-v1";
    private static readonly Regex RepoName = new(@"^[A-Za-z0-9._-]{1,100}/[A-Za-z0-9._-]{1,100}$");
    private static readonly HttpClient Http = Create();

    private static HttpClient Create()
    {
#if NET40
        var http = new HttpClient(new LegacyHttpHandler(limit: 128_000_000)) { Timeout = TimeSpan.FromSeconds(60) };
#else
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
#endif
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Sputnik-sync");
        http.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        return http;
    }

    internal static GitHubSettings? From(JsonObject config) => config["mode"]?.ToString() != Mode ? null :
        new(config["repo"]?.ToString() ?? "", config["branch"]?.ToString() ?? "", config["path"]?.ToString() ?? "",
            SftpSettings.Unprotect(config["secret"]?.ToString() ?? ""));

    internal JsonObject ToConfig(bool enabled) => new()
    {
        ["enabled"] = enabled, ["mode"] = Mode, ["repo"] = Repo, ["branch"] = Branch, ["path"] = Folder,
        ["secret"] = SftpSettings.Protect(Token), ["folder"] = ""
    };

    internal string Directory2 => Folder.Trim().Trim('/').Replace('\\', '/');

    internal void Validate()
    {
        if (!RepoName.IsMatch(Repo.Trim()))
            throw new InvalidOperationException("Укажите репозиторий в виде владелец/название, например ivan/sputnik-data.");
        if (string.IsNullOrWhiteSpace(Token))
            throw new InvalidOperationException("Укажите токен доступа GitHub.");
        if (Token.Any(c => char.IsWhiteSpace(c) || c > 126))
            throw new InvalidOperationException("Токен содержит недопустимые символы.");
        if (Branch.Length > 0 && !Regex.IsMatch(Branch.Trim(), @"^[A-Za-z0-9._/-]{1,100}$"))
            throw new InvalidOperationException("Недопустимое имя ветки.");
        if (Directory2.Contains("..", StringComparison.Ordinal) || Directory2.Any(char.IsControl) || Directory2.Contains('?') || Directory2.Contains('#'))
            throw new InvalidOperationException("Недопустимая папка в репозитории.");
    }

    private string Url(string name = "")
    {
        string path = (Directory2.Length > 0 ? Directory2 + "/" : "") + Sync + (name.Length > 0 ? "/" + name : "");
        return "https://api.github.com/repos/" + Repo.Trim() + "/contents/" + string.Join("/", path.Split('/').Select(Uri.EscapeDataString));
    }

    private string Ref(string separator) => Branch.Trim().Length > 0 ? separator + "ref=" + Uri.EscapeDataString(Branch.Trim()) : "";

    private HttpResponseMessage Send(HttpMethod method, string url, string accept = "application/vnd.github+json", string? body = null)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token.Trim());
        request.Headers.Accept.ParseAdd(accept);
        if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        var response = Http.SendAsync(request).GetAwaiter().GetResult();
        if (response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.NotFound && method == HttpMethod.Get)
            return response;
        string code = ((int)response.StatusCode).ToString();
        var failure = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "GitHub отклонил токен. Проверьте, что он не истёк.",
            HttpStatusCode.Forbidden => "Нет доступа или превышен лимит запросов GitHub. Проверьте права токена (Contents: Read and write).",
            HttpStatusCode.NotFound => "Репозиторий или ветка не найдены, либо токен не имеет к ним доступа.",
            HttpStatusCode.Conflict or (HttpStatusCode)422 => "Файл на GitHub изменился одновременно. Повторите синхронизацию.",
            _ => "GitHub вернул ошибку " + code + "."
        };
        response.Dispose();
        throw new InvalidOperationException(failure);
    }

    // Repositories the token can write to (at most 300, newest activity first).
    internal string[] ListRepos()
    {
        if (string.IsNullOrWhiteSpace(Token)) throw new InvalidOperationException("Укажите токен доступа GitHub.");
        var names = new List<string>();
        for (int page = 1; page <= 3; page++)
        {
            using var response = Send(HttpMethod.Get, "https://api.github.com/user/repos?per_page=100&sort=pushed&page=" + page);
            if (JsonNode.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult()) is not JsonArray list) break;
            foreach (var item in list.OfType<JsonObject>())
                if (item["permissions"]?["push"]?.GetValue<bool>() != false && item["full_name"]?.ToString() is { Length: > 0 } name)
                    names.Add(name);
            if (list.Count < 100) break;
        }
        return names.ToArray();
    }

    internal string CreateRepo(string name)
    {
        name = name.Trim();
        if (!Regex.IsMatch(name, @"^[A-Za-z0-9._-]{1,100}$"))
            throw new InvalidOperationException("Название репозитория: латинские буквы, цифры, точка, дефис и подчёркивание.");
        string login;
        using (var who = Send(HttpMethod.Get, "https://api.github.com/user"))
        {
            login = JsonNode.Parse(who.Content.ReadAsStringAsync().GetAwaiter().GetResult())?["login"]?.ToString() ?? "";
            if (!who.Headers.TryGetValues("X-OAuth-Scopes", out var scopes))
                throw new InvalidOperationException("Токен нового типа (fine-grained) не может создавать репозитории. Создайте классический токен кнопкой ① или создайте репозиторий на github.com/new и выберите его в списке.");
            if (!string.Join(",", scopes).Split(',').Select(s => s.Trim()).Contains("repo"))
                throw new InvalidOperationException("У токена нет права repo. Создайте токен заново кнопкой ① и не снимайте галочку repo.");
        }
        using (var existing = Send(HttpMethod.Get, "https://api.github.com/repos/" + login + "/" + name))
            if (existing.StatusCode != HttpStatusCode.NotFound)
                return login + "/" + name;
        var body = new JsonObject { ["name"] = name, ["private"] = true, ["description"] = "Данные синхронизации приложения Спутник", ["auto_init"] = true };
        using var response = Send(HttpMethod.Post, "https://api.github.com/user/repos", body: body.ToJsonString());
        return JsonNode.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult())?["full_name"]?.ToString()
            ?? throw new InvalidDataException("Неожиданный ответ GitHub.");
    }

    internal string Test()
    {
        Validate();
        using var response = Send(HttpMethod.Get, "https://api.github.com/repos/" + Repo.Trim());
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new InvalidOperationException("Репозиторий не найден или токен не имеет к нему доступа.");
        var info = JsonNode.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
        if (info?["permissions"]?["push"]?.GetValue<bool>() == false)
            throw new InvalidOperationException("У токена нет права записи в этот репозиторий.");
        string visibility = info?["private"]?.GetValue<bool>() == false ? " Внимание: репозиторий публичный, ваши заметки увидят все." : "";
        return "Подключение работает." + visibility;
    }

    public void Download(string cache)
    {
        Validate();
        string target = Path.Combine(cache, Sync);
        var files = new List<(string Name, string Url)>();
        using (var response = Send(HttpMethod.Get, Url() + Ref("?")))
        {
            if (response.StatusCode != HttpStatusCode.NotFound)
            {
                if (JsonNode.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult()) is not JsonArray list)
                    throw new InvalidDataException("Неожиданный ответ GitHub.");
                foreach (var item in list.OfType<JsonObject>())
                {
                    string name = item["name"]?.ToString() ?? "";
                    if (item["type"]?.ToString() != "file" || !name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || name.Any(c => c is '/' or '\\' or ':')) continue;
                    if ((item["size"]?.GetValue<long>() ?? 0) > 90_000_000) throw new InvalidDataException("Файл синхронизации слишком велик.");
                    files.Add((name, Url(name) + Ref("?")));
                }
            }
        }
        if (files.Count > 100) throw new InvalidDataException("Слишком много устройств в репозитории.");
        System.IO.Directory.CreateDirectory(target);
        foreach (string old in System.IO.Directory.GetFiles(target, "*.json")) File.Delete(old);
        foreach (var (name, url) in files)
        {
            using var response = Send(HttpMethod.Get, url, "application/vnd.github.raw+json");
            if (response.StatusCode == HttpStatusCode.NotFound) continue;
            File.WriteAllBytes(Path.Combine(target, name), response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult());
        }
    }

    public void Upload(string localFile)
    {
        string name = Path.GetFileName(localFile);
        string? sha = null;
        using (var response = Send(HttpMethod.Get, Url(name) + Ref("?")))
            if (response.StatusCode != HttpStatusCode.NotFound)
                sha = JsonNode.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult())?["sha"]?.ToString();
        var body = new JsonObject
        {
            ["message"] = "Спутник: синхронизация",
            ["content"] = Convert.ToBase64String(File.ReadAllBytes(localFile))
        };
        if (sha is not null) body["sha"] = sha;
        if (Branch.Trim().Length > 0) body["branch"] = Branch.Trim();
        Send(HttpMethod.Put, Url(name), body: body.ToJsonString()).Dispose();
    }
}
