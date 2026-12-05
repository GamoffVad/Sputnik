using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;

namespace Sputnik.UnitTests;

public sealed class CoreServicesTests : IDisposable
{
    private readonly string tempDir = Path.Combine(Path.GetTempPath(), "sputnik-unit-" + Guid.NewGuid().ToString("N"));

    public CoreServicesTests() => Directory.CreateDirectory(tempDir);

    public void Dispose()
    {
        if (Directory.Exists(tempDir))
            Directory.Delete(tempDir, true);
    }

    [Fact]
    public void ReadJson_KeepsCopyOfDamagedFileAndReturnsNull()
    {
        string path = Path.Combine(tempDir, "workspace.json");
        File.WriteAllText(path, "{ \"favorites\": [");
        Assert.Null(WorkspaceStore.ReadJson(path));
        Assert.Single(Directory.GetFiles(tempDir, "workspace.json.corrupt-*"));
        Assert.Equal("{ \"favorites\": [", File.ReadAllText(path));
    }

    [Theory]
    [InlineData("localhost:5173", "http://localhost:5173")]
    [InlineData("127.0.0.1:8080/app", "http://127.0.0.1:8080/app")]
    [InlineData("dev.localhost:3000", "http://dev.localhost:3000")]
    [InlineData("example.com", "https://example.com")]
    [InlineData("//example.com/path", "https://example.com/path")]
    [InlineData("https://example.org/a?b=1", "https://example.org/a?b=1")]
    public void TargetLauncher_NormalizesWebsiteAddresses(string input, string expected)
    {
        Assert.Equal(expected, TargetLauncher.WebsiteAddress(input));
    }

    [Fact]
    public void TargetLauncher_RejectsInvalidTargets()
    {
        Assert.Throws<InvalidOperationException>(() => TargetLauncher.OpenTarget("site", "file:///C:/Windows"));
        Assert.Throws<InvalidOperationException>(() => TargetLauncher.OpenTarget("app", Path.Combine(tempDir, "missing.exe")));
        Assert.False(TargetLauncher.IsFileTarget("relative/path.txt"));
        Assert.False(TargetLauncher.IsApplicationTarget(Path.Combine(tempDir, "readme.txt")));
    }

    [Fact]
    public void WorkspaceStore_SavesAndUpdatesAtomically()
    {
        var store = new WorkspaceStore(tempDir);
        store.UpdateWorkspace(ws => ws["font"] = "Consolas");
        var loaded = store.LoadWorkspace();

        Assert.Equal("Consolas", loaded["font"]?.ToString());
        Assert.True(File.Exists(Path.Combine(tempDir, DataTransfer.FileName("settings"))));
    }

    [Fact]
    public void ModelClient_EncryptsKeyAndIsolatesByProvider()
    {
        string settingsPath = Path.Combine(tempDir, "model.json");
        var draft = new JsonObject
        {
            ["url"] = "https://api.example.test/v1",
            ["model"] = "test-model",
            ["key"] = "secret-token-123"
        };

        ModelClient.SaveModel(settingsPath, draft);
        string raw = File.ReadAllText(settingsPath);
        Assert.DoesNotContain("secret-token-123", raw, StringComparison.Ordinal);
        Assert.Equal(new string('•', 12) + "-123", ModelClient.SavedKeyHint(settingsPath));
        Assert.Null(ModelClient.SavedKeyHint(Path.Combine(tempDir, "missing.json")));
        Assert.Equal("secret-token-123", ModelClient.SavedKey(settingsPath));
        ModelClient.ClearSavedKey(settingsPath);
        Assert.Null(ModelClient.SavedKey(settingsPath));
        Assert.Equal("test-model", WorkspaceStore.ReadJson(settingsPath)?["model"]?.ToString());
        ModelClient.SaveModel(settingsPath, draft);

        var saved = WorkspaceStore.ReadJson(settingsPath);
        var (_, reused) = ModelClient.ModelConnection(new JsonObject { ["url"] = "https://api.example.test/v1" }, saved);
        Assert.Equal("secret-token-123", reused);

        var (_, differentProvider) = ModelClient.ModelConnection(new JsonObject { ["url"] = "https://other.example.test/v1" }, saved);
        Assert.True(string.IsNullOrEmpty(differentProvider));

        var (_, cleared) = ModelClient.ModelConnection(new JsonObject { ["url"] = "https://api.example.test/v1", ["clearKey"] = true }, saved);
        Assert.True(string.IsNullOrEmpty(cleared));
    }

    [Fact]
    public void ModelClient_RejectsUrlsWithCredentialsOrQuery()
    {
        Assert.Throws<InvalidOperationException>(() => ModelClient.HttpUri("https://user:pass@api.example.test/v1"));
        Assert.Throws<InvalidOperationException>(() => ModelClient.HttpUri("ftp://api.example.test/v1"));
        Assert.Throws<InvalidOperationException>(() =>
            ModelClient.ModelConnection(new JsonObject { ["url"] = "https://api.example.test/v1?x=1" }, null));
    }

    [Fact]
    public async Task ModelClient_ListModelsFallsBackToV1AndDeduplicates()
    {
        var paths = new List<string>();
        using var http = new HttpClient(new StubHandler(req =>
        {
            paths.Add(req.RequestUri!.AbsolutePath);
            if (req.RequestUri.AbsolutePath == "/models")
                return JsonResponse("{}", HttpStatusCode.NotFound);
            return JsonResponse("{\"data\":[{\"id\":\"m1\"},{\"id\":\"m1\"},{\"id\":\"m2\"},{\"id\":42}]}");
        }));

        string settingsPath = Path.Combine(tempDir, "model.json");
        var catalog = await ModelClient.ListModelsAsync(http, settingsPath, new JsonObject { ["url"] = "http://localhost:11434" });

        Assert.Equal(new[] { "m1", "m2" }, catalog.Models);
        Assert.Equal("http://localhost:11434/v1", catalog.Url);
        Assert.Contains("/models", paths);
        Assert.Contains("/v1/models", paths);
    }

    [Fact]
    public async Task ModelClient_SendAsyncValidatesResponses()
    {
        string settingsPath = Path.Combine(tempDir, "model.json");
        var draft = new JsonObject { ["url"] = "https://api.example.test/v1", ["model"] = "m1" };
        var messages = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = "Hi" });

        using (var okHttp = new HttpClient(new StubHandler(_ => JsonResponse("{\"choices\":[{\"message\":{\"content\":\"Hello!\"}}]}"))))
        {
            Assert.Equal("Hello!", await ModelClient.SendAsync(okHttp, settingsPath, draft, messages, testing: false));
            Assert.Equal("Подключение работает", await ModelClient.SendAsync(okHttp, settingsPath, draft, messages, testing: true));
        }

        using (var errHttp = new HttpClient(new StubHandler(_ => JsonResponse("denied", HttpStatusCode.Unauthorized))))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => ModelClient.SendAsync(errHttp, settingsPath, draft, messages, false));
        }

        using (var emptyHttp = new HttpClient(new StubHandler(_ => JsonResponse("{\"choices\":[]}"))))
        {
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => ModelClient.SendAsync(emptyHttp, settingsPath, draft, messages, false));
            Assert.Equal("Модель вернула пустой ответ.", ex.Message);
        }
    }

    private static HttpResponseMessage JsonResponse(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
