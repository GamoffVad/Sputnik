using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Xunit;

namespace Sputnik.UnitTests;

public sealed class ChatProfilesPetsTests : IDisposable
{
    private readonly string tempDir = Path.Combine(Path.GetTempPath(), "sputnik-cpp-" + Guid.NewGuid().ToString("N"));

    public ChatProfilesPetsTests() => Directory.CreateDirectory(tempDir);

    public void Dispose()
    {
        if (Directory.Exists(tempDir))
            Directory.Delete(tempDir, true);
    }

    [Fact]
    public void ChatHistory_MigratesLegacyMessagesAndIsolatesDeletedChats()
    {
        File.WriteAllText(Path.Combine(tempDir, "workspace.json"),
            "{\"messages\":[{\"role\":\"user\",\"content\":\"Привет\"},{\"role\":\"assistant\",\"content\":\"Здравствуйте\"}]}");

        var history = new ChatHistory(tempDir);
        var active = history.Active();
        Assert.NotNull(active);
        Assert.Equal("Предыдущая переписка", active!["title"]?.ToString());
        Assert.Equal(2, active["messages"]!.AsArray().Count);

        string secondId = history.Create();
        Assert.NotEqual(active["id"]!.ToString(), secondId);
        var appended = history.Append(secondId, "user", "   Первая   строка\nвторая   ");
        Assert.NotNull(appended);
        Assert.Equal("Первая строка вторая", history.Active()!["title"]?.ToString());

        history.Delete(secondId);
        Assert.Null(history.Append(secondId, "assistant", "поздний ответ"));
        Assert.Throws<InvalidOperationException>(() => history.Select(secondId));
    }

    [Fact]
    public void PersonalProfiles_SupportsCreateRenameSwitchAndProtectsActive()
    {
        var profiles = new PersonalProfiles(tempDir);
        var initial = profiles.Load();
        Assert.Equal("default", initial["active"]?.ToString());

        var tasks = new PersonalTasks(tempDir);
        tasks.Add("Задача основного профиля");

        string workId = profiles.Create("Работа", copy: false);
        profiles.Rename(workId, "Рабочий");
        Assert.Throws<InvalidOperationException>(() => profiles.Rename("missing-id", "Новое"));

        profiles.Switch(workId);
        Assert.Empty(tasks.Load());
        tasks.Add("Рабочая задача");

        Assert.Throws<InvalidOperationException>(() => profiles.Delete(workId));

        profiles.Switch("default");
        Assert.Single(tasks.Load());
        Assert.Equal("Задача основного профиля", tasks.Load()[0]!["title"]?.ToString());

        profiles.Delete(workId);
        Assert.Single(profiles.Load()["items"]!.AsArray());
    }

    [Fact]
    public void PetAtlas_LargeSheetsOfDifferentResolutionsReuseTheSameCapacity()
    {
        int small = 3840 * 7680 * 4, large = 7200 * 4320 * 4;
        Assert.Equal(PetAtlas.BufferSize(small), PetAtlas.BufferSize(large));
        Assert.InRange(PetAtlas.BufferSize(small), large, PetPackages.MaximumImagePixels * 4);
        Assert.Equal(128 * 128 * 4, PetAtlas.BufferSize(128 * 128 * 4));
        Assert.Equal(PetPackages.MaximumImagePixels * 4, PetAtlas.BufferSize(PetPackages.MaximumImagePixels * 4));
    }

    [Theory]
    [InlineData(0, 100)]
    [InlineData(8193, 500)]
    [InlineData(1024, 8193)]
    [InlineData(8000, 4001)]
    public void PetAtlas_RejectsInvalidSizesBeforeAllocation(int width, int height) =>
        Assert.Throws<InvalidDataException>(() => PetPackages.ValidateImageSize(width, height));

    [Fact]
    public void PetPackages_StagesInstallsUpdatesRemovesRestoresAndHardensArchive()
    {
        string pending = Path.Combine(tempDir, "preview");
        string library = Path.Combine(tempDir, "pets");
        byte[] png = CreateTinyPng();

        var manifest = JsonNode.Parse("""
        {
          "schemaVersion": 2,
          "id": "unit-pet",
          "name": "Unit Pet",
          "theme": { "name": "Unit", "accent": "#AABBCC", "surface": "#222222", "background": "#111111" },
          "animations": [
            {
              "name": "Idle",
              "file": "sheet.png",
              "frameWidth": 2,
              "frameHeight": 2,
              "columns": 1,
              "frameCount": 1,
              "fps": 1,
              "viewport": { "x": -1, "y": -1, "width": 4, "height": 4 }
            }
          ]
        }
        """)!.AsObject();

        string zipPath = CreatePetZip(manifest, png);
        var staged = PetPackages.Stage(zipPath, pending, library);
        Assert.False(staged["replacesExisting"]!.GetValue<bool>());

        PetPackages.Install(staged["token"]!.ToString(), pending, library);
        Assert.Single(PetPackages.Installed(library));

        // Corrupt folder alongside a valid installed pet must not break Installed().
        string broken = Path.Combine(library, "broken-pet");
        Directory.CreateDirectory(broken);
        File.WriteAllText(Path.Combine(broken, "pet.json"), "{not-valid-json");
        Assert.Single(PetPackages.Installed(library));

        // Remove and restore roundtrip.
        string removedToken = PetPackages.Remove("unit-pet", library);
        Assert.Empty(PetPackages.Installed(library));
        PetPackages.RestoreRemoved(removedToken, library);
        Assert.Single(PetPackages.Installed(library));

        // Duplicate ZIP entries must be rejected with InvalidDataException.
        string dupZip = Path.Combine(tempDir, "dup.pet");
        using (var zip = ZipFile.Open(dupZip, ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(zip.CreateEntry("manifest.json").Open())) w.Write(manifest.ToJsonString());
            using (var w = new StreamWriter(zip.CreateEntry("manifest.json").Open())) w.Write(manifest.ToJsonString());
        }
        Assert.Throws<InvalidDataException>(() => PetPackages.Stage(dupZip, pending, library));

        // Path traversal must be rejected.
        manifest["animations"]![0]!["file"] = "../escape.png";
        string traversalZip = CreatePetZip(manifest, png);
        Assert.Throws<InvalidDataException>(() => PetPackages.Stage(traversalZip, pending, library));
    }

    private string CreatePetZip(JsonNode manifest, byte[] png)
    {
        string path = Path.Combine(tempDir, Guid.NewGuid().ToString("N") + ".pet");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        using (var writer = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
            writer.Write(manifest.ToJsonString());
        using (var stream = zip.CreateEntry("sheet.png").Open())
            stream.Write(png, 0, png.Length);
        return path;
    }

    private static byte[] CreateTinyPng()
    {
        var pixels = new byte[2 * 2 * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 200;
            pixels[i + 1] = 150;
            pixels[i + 2] = 100;
            pixels[i + 3] = 255;
        }
        var bmp = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null, pixels, 8);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }
}
