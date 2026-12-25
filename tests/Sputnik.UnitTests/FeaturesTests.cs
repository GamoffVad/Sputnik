using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;

namespace Sputnik.UnitTests;

public sealed class FeaturesTests : IDisposable
{
    private readonly string tempDir = Path.Combine(Path.GetTempPath(), "sputnik-feat-" + Guid.NewGuid().ToString("N"));

    public FeaturesTests() => Directory.CreateDirectory(tempDir);

    public void Dispose()
    {
        if (Directory.Exists(tempDir))
            Directory.Delete(tempDir, true);
    }

    [Fact]
    public void FocusClock_TransitionsFromWorkToShortBreakAndEnqueuesNotification()
    {
        var clock = new FocusClock(tempDir);
        var start = new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

        clock.Start(start, minutes: 1);
        Assert.True(clock.Remaining(start.AddSeconds(30)) > 0);

        clock.Tick(start.AddMinutes(2));
        var state = clock.Load();

        Assert.Equal("short", state["phase"]?.ToString());
        Assert.Equal(1, state["completed"]?.GetValue<int>());
        Assert.False(state["running"]?.GetValue<bool>());

        var inbox = new NotificationInbox(tempDir).Load();
        Assert.Single(inbox);
    }

    [Fact]
    public void PersonalDates_HandlesLeapDayRulesAndAge()
    {
        var feb28 = new PersonalDate("d1", "День X", "birthday", 2, 29, 2000, 540, [0], "feb28");
        var mar1 = new PersonalDate("d2", "День Y", "birthday", 2, 29, 2000, 540, [0], "mar1");

        Assert.Equal(new DateTime(2026, 2, 28), feb28.InYear(2026));
        Assert.Equal(new DateTime(2026, 3, 1), mar1.InYear(2026));
        Assert.Equal(new DateTime(2028, 2, 29), feb28.InYear(2028));
        Assert.Equal(26, feb28.Age(2026));
    }

    [Fact]
    public void PersonalTasks_SupportsCrudAndValidation()
    {
        var tasks = new PersonalTasks(tempDir);
        tasks.Add("Проверить сборку");
        var all = tasks.Load();
        Assert.Single(all);
        string id = all[0]!["id"]!.ToString();
        Assert.False(all[0]!["done"]!.GetValue<bool>());

        tasks.Change(id);
        Assert.True(tasks.Load()[0]!["done"]!.GetValue<bool>());

        tasks.Change(id, delete: true);
        Assert.Empty(tasks.Load());

        Assert.Throws<InvalidOperationException>(() => tasks.Add("   "));
    }

    [Fact]
    public void NotificationSettings_EvaluatesManualAndOvernightQuietHours()
    {
        var now = new DateTimeOffset(2026, 11, 30, 23, 30, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 11, 30, 23, 30, 0)));
        var manual = new JsonObject { ["manual"] = true };
        Assert.True(NotificationSettings.IsQuiet(manual, now));

        var overnight = new JsonObject
        {
            ["schedule"] = true,
            ["start"] = 22 * 60,
            ["end"] = 7 * 60,
            ["days"] = new JsonArray(0, 1, 2, 3, 4, 5, 6)
        };
        Assert.True(NotificationSettings.IsQuiet(overnight, now));
        Assert.False(NotificationSettings.IsQuiet(overnight, now.AddHours(-10)));
    }

    [Fact]
    public async Task WeatherModule_ReadsAndFallsBackToCacheWhenOffline()
    {
        FeatureFiles.Write(tempDir, "modules.json", new JsonObject
        {
            ["weather"] = true,
            ["city"] = new JsonObject { ["name"] = "Москва", ["latitude"] = 55.75, ["longitude"] = 37.62 }
        });

        using var onlineClient = new HttpClient(new StubHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"current\":{\"temperature_2m\":-2.5,\"weather_code\":3,\"wind_speed_10m\":4.1}}", Encoding.UTF8, "application/json")
            }));

        var fresh = await new WeatherModule(tempDir, onlineClient).Read(force: true);
        Assert.NotNull(fresh);
        Assert.Equal(-2.5, fresh!.Temperature);
        Assert.False(fresh.Cached);
        Assert.Equal("Пасмурно", WeatherModule.Description(fresh.Code));

        using var offlineClient = new HttpClient(new StubHandler(_ => throw new HttpRequestException("offline")));
        var fallback = await new WeatherModule(tempDir, offlineClient).Read(force: true);
        Assert.NotNull(fallback);
        Assert.True(fallback!.Cached);
        Assert.Equal(-2.5, fallback.Temperature);
    }

    [Fact]
    public void DataTransfer_RestoresInteractionAndShuffleWithoutResettingOlderSettings()
    {
        var source = new WorkspaceStore(tempDir);
        source.UpdateWorkspace(settings =>
        {
            settings["interaction"] = false;
            settings["shuffleMotions"] = true;
            settings["straightSphereRows"] = true;
        });
        var package = new DataTransfer(tempDir).Create("settings");
        string peer = Directory.CreateDirectory(Path.Combine(tempDir, "other")).FullName;
        var transfer = new DataTransfer(peer);
        transfer.Import(package);
        var path = Path.Combine(peer,"workspace.json");
        JsonObject Read() => JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        Assert.False(Read()["interaction"]!.GetValue<bool>());
        Assert.True(Read()["shuffleMotions"]!.GetValue<bool>());
        Assert.True(Read()["straightSphereRows"]!.GetValue<bool>());
        var settings = package["data"]!["workspace"]!.AsObject();
        settings.Remove("interaction");
        settings.Remove("straightSphereRows");
        settings["shuffleMotions"] = false;
        transfer.Import(package);
        Assert.False(Read()["interaction"]!.GetValue<bool>());
        Assert.False(Read()["shuffleMotions"]!.GetValue<bool>());
        Assert.True(Read()["straightSphereRows"]!.GetValue<bool>());
        settings["straightSphereRows"] = "rows";
        Assert.Throws<InvalidOperationException>(() => transfer.Import(package));
        settings.Remove("straightSphereRows");
        settings["interaction"] = "false";
        Assert.Throws<InvalidOperationException>(() => transfer.Import(package));
        Assert.False(Read()["interaction"]!.GetValue<bool>());
    }

    [Fact]
    public void DataTransfer_RejectsNativeOverwriteAndCachesUnchangedSync()
    {
        var store = new WorkspaceStore(tempDir);
        store.UpdateWorkspace(ws => ws["font"] = "Segoe UI");

        string portable = Path.Combine(tempDir, DataTransfer.FileName("settings"));
        Assert.True(File.Exists(portable));
        DateTime firstWrite = File.GetLastWriteTimeUtc(portable);

        // Repeating SyncAll with unchanged data must not rewrite the portable file.
        Thread.Sleep(25);
        DataTransfer.SyncAll(tempDir);
        Assert.Equal(firstWrite, File.GetLastWriteTimeUtc(portable));

        var transfer = new DataTransfer(tempDir);
        Assert.Throws<InvalidOperationException>(() => transfer.Export("settings", Path.Combine(tempDir, "workspace.json")));
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
