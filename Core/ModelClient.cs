using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Sputnik;

internal sealed record ModelCatalog(string[] Models, string? Url);

internal static class ModelClient
{
    internal static HttpClient CreateHttpClient() =>
#if NET40
        new(new LegacyHttpHandler()) { Timeout = TimeSpan.FromSeconds(60) };
#else
        new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(60) };
#endif

    internal static Uri HttpUri(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") ||
            !string.IsNullOrEmpty(uri.UserInfo))
            throw new InvalidOperationException("Укажите полный адрес HTTP или HTTPS без учётных данных.");
        return uri;
    }

    internal static void SaveModel(string settingsPath, JsonNode payload)
    {
        var (uri, model, key) = ResolveModel(settingsPath, payload);
        string? secret = string.IsNullOrEmpty(key) ? null :
            Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key), null, DataProtectionScope.CurrentUser));
        WorkspaceStore.SaveJson(settingsPath, JsonSerializer.Serialize(new { url = uri.AbsoluteUri, model, secret }));
    }

    // The saved key, decrypted for the "show key" button of the settings page; null when none is stored.
    internal static string? SavedKey(string settingsPath)
    {
        try
        {
            if (WorkspaceStore.ReadJson(settingsPath)?["secret"] is not JsonValue encrypted) return null;
            string key = Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(encrypted.ToString()), null, DataProtectionScope.CurrentUser));
            return key.Length == 0 ? null : key;
        }
        catch (Exception error) when (error is FormatException or CryptographicException) { return null; }
    }

    // Removes only the stored key; URL and model stay.
    internal static void ClearSavedKey(string settingsPath)
    {
        if (WorkspaceStore.ReadJson(settingsPath) is not JsonObject saved || !saved.ContainsKey("secret")) return;
        saved.Remove("secret");
        WorkspaceStore.SaveJson(settingsPath, saved.ToJsonString());
    }

    // Masked form of the saved key ("••••••••••••abcd"): it shows that a key is stored without revealing it.
    internal static string? SavedKeyHint(string settingsPath) =>
        SavedKey(settingsPath) is { } key ? new string('•', 12) + (key.Length > 8 ? key[^4..] : "") : null;

    internal static (Uri, string, string?) ResolveModel(string settingsPath, JsonNode? draft)
    {
        var saved = WorkspaceStore.ReadJson(settingsPath);
        string model = (draft?["model"] ?? saved?["model"])?.ToString().Trim() ?? "";
        if (model.Length == 0)
            throw new InvalidOperationException("Укажите базовый URL и ID модели в настройках.");
        var (uri, key) = ModelConnection(draft, saved);
        return (uri, model, key);
    }

    internal static (Uri, string?) ModelConnection(JsonNode? draft, JsonNode? saved)
    {
        string url = (draft?["url"] ?? saved?["url"])?.ToString().Trim() ?? "";
        var uri = HttpUri(url);
        if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
            throw new InvalidOperationException("Базовый URL должен быть без параметров и фрагмента.");
        string? key = draft?["key"]?.ToString().Trim();
        bool sameProvider = saved?["url"]?.ToString() == uri.AbsoluteUri;
        if (string.IsNullOrEmpty(key) && sameProvider && draft?["clearKey"]?.GetValue<bool>() != true && saved?["secret"] is JsonValue encrypted)
            key = Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(encrypted.ToString()), null, DataProtectionScope.CurrentUser));
        return (uri, key);
    }

    internal static async Task<ModelCatalog> ListModelsAsync(HttpClient http, string settingsPath, JsonNode? draft)
    {
        var (uri, key) = ModelConnection(draft, WorkspaceStore.ReadJson(settingsPath));
        var bases = uri.AbsolutePath == "/" ? new[] { uri, new Uri(uri, "v1") } : new[] { uri };
        foreach (var baseUri in bases)
        {
            bool claude = baseUri.GetLeftPart(UriPartial.Authority) == "https://api.anthropic.com" && baseUri.AbsolutePath.TrimEnd('/') == "/v1";
            using var request = new HttpRequestMessage(HttpMethod.Get,
                new Uri(baseUri.AbsoluteUri.TrimEnd('/') + (claude ? "/models?limit=1000" : "/models")));
            if (claude) request.Headers.Add("anthropic-version", "2026-10-21");
            if (!string.IsNullOrEmpty(key))
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            using var result = await http.SendAsync(request);
            if (!result.IsSuccessStatusCode)
            {
                if (result.StatusCode == System.Net.HttpStatusCode.NotFound && baseUri != bases[bases.Length - 1])
                    continue;
                throw new InvalidOperationException($"Список моделей недоступен (HTTP {(int)result.StatusCode}). Проверьте URL и ключ или укажите ID вручную.");
            }
            JsonNode? response;
            try { response = await result.Content.ReadFromJsonAsync<JsonNode>(); }
            catch (JsonException) { response = null; }
            var models = response is JsonObject catalog ? catalog["data"] as JsonArray : response as JsonArray;
            if (models is null) continue;
            var ids = models.OfType<JsonObject>()
                .Select(model => model["id"] is JsonValue value && value.TryGetValue<string>(out var id) ? id : null)
                .OfType<string>().Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.Ordinal).ToArray();
            return new ModelCatalog(ids, baseUri == uri ? null : baseUri.AbsoluteUri);
        }
        throw new InvalidOperationException("Сервер не вернул каталог моделей в формате API. Проверьте базовый URL (например, http://localhost:11434/v1) или укажите ID вручную.");
    }

    internal static async Task<string> SendAsync(HttpClient http, string settingsPath, JsonNode? draft, JsonArray messages, bool testing)
    {
        var (uri, model, key) = ResolveModel(settingsPath, draft);
        if (messages.Count is < 1 or > 40 || messages.Any(message => message?["role"]?.ToString() is not ("user" or "assistant") ||
            message?["content"] is null || message["content"]!.ToString().Length > 20000))
            throw new InvalidOperationException("Сообщение или история слишком длинные.");
        var endpoint = new Uri(uri.AbsoluteUri.TrimEnd('/') + "/chat/completions");
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        if (!string.IsNullOrEmpty(key))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        request.Content = JsonContent.Create(new { model, messages, stream = false });
        using var result = await http.SendAsync(request);
        if (!result.IsSuccessStatusCode)
            throw new InvalidOperationException($"Модель вернула HTTP {(int)result.StatusCode}. Проверьте URL, модель и ключ.");
        JsonNode? response;
        try { response = await result.Content.ReadFromJsonAsync<JsonNode>(); }
        catch (JsonException) { throw new InvalidOperationException("Сервер вернул ответ в формате, отличном от JSON. Проверьте базовый URL API."); }
        if (response is not JsonObject resultObject || resultObject["choices"] is not JsonArray choices ||
            choices.Count == 0 || choices[0] is not JsonObject choice || choice["message"] is not JsonObject message ||
            message["content"] is not JsonValue content || !content.TryGetValue<string>(out var reply) ||
            string.IsNullOrWhiteSpace(reply))
            throw new InvalidOperationException("Модель вернула пустой ответ.");
        return testing ? "Подключение работает" : reply!;
    }
}
