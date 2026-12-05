using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Xunit;
using static Sputnik.StickyNoteContent;

namespace Sputnik.UnitTests;

/// <summary>
/// Runs the language-neutral vectors from tests/vectors against the Windows implementation.
/// The macOS client consumes the same files (see macos/tests/check_vectors.py).
/// </summary>
public sealed class FormatVectorsTests : IDisposable
{
    private readonly string tempDir = Path.Combine(Path.GetTempPath(), "sputnik-vec-" + Guid.NewGuid().ToString("N"));

    public FormatVectorsTests() => Directory.CreateDirectory(tempDir);

    public void Dispose()
    {
        if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
    }

    private static string VectorsDirectory()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "tests", "vectors");
            if (File.Exists(Path.Combine(candidate, "pet-manifest.json"))) return candidate;
        }
        throw new DirectoryNotFoundException("tests/vectors was not found above " + AppContext.BaseDirectory);
    }

    private static JsonObject Load(string file) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(VectorsDirectory(), file)))!.AsObject();

    public static IEnumerable<object[]> PetCases() =>
        Load("pet-manifest.json")["cases"]!.AsArray().Select(c => new object[] { c!["name"]!.GetValue<string>() });

    public static IEnumerable<object[]> NoteCases() =>
        Load("note-content.json")["cases"]!.AsArray().Select(c => new object[] { c!["name"]!.GetValue<string>() });

    private static JsonObject Case(string file, string name) =>
        Load(file)["cases"]!.AsArray().Select(c => c!.AsObject()).Single(c => c["name"]!.GetValue<string>() == name);

    [Fact]
    public void PetVectors_ReservedIdsMatchBundledLibrary()
    {
        var reserved = Load("pet-manifest.json")["reservedIds"]!.AsArray().Select(n => n!.GetValue<string>()).ToArray();
        string bundled = Path.Combine(AppContext.BaseDirectory, "wwwroot", "assets", "pets.json");
        var ids = JsonNode.Parse(File.ReadAllText(bundled))!.AsArray().Select(p => p!["id"]!.GetValue<string>()).ToHashSet();
        Assert.All(reserved, id => Assert.Contains(id, ids));
    }

    [Theory]
    [MemberData(nameof(PetCases))]
    public void PetManifestVector_AgreesWithWindowsValidator(string name)
    {
        var vector = Case("pet-manifest.json", name);
        string zip = BuildPetZip(vector);
        string pending = Path.Combine(tempDir, "pending-" + Guid.NewGuid().ToString("N"));
        string library = Path.Combine(tempDir, "library");
        bool strict = vector["strictErrorType"]?.GetValue<bool>() ?? true;

        if (vector["expect"]!.GetValue<string>() == "valid")
        {
            var staged = PetPackages.Stage(zip, pending, library);
            Assert.Equal(vector["manifest"]!["id"]!.GetValue<string>(), staged["id"]!.GetValue<string>());
        }
        else if (strict)
        {
            Assert.Throws<InvalidDataException>(() => PetPackages.Stage(zip, pending, library));
        }
        else
        {
            // Must still be rejected; the exception class is a known deviation (reported separately).
            Assert.ThrowsAny<Exception>(() => PetPackages.Stage(zip, pending, library));
        }
    }

    private string BuildPetZip(JsonObject vector)
    {
        var archive = vector["archive"]?.AsObject();
        string path = Path.Combine(tempDir, Guid.NewGuid().ToString("N") + ".pet");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            string json = vector["manifest"]!.ToJsonString();
            if (archive?["manifestPadBytes"] is { } pad) json += new string(' ', pad.GetValue<int>());
            if (archive?["omitManifest"]?.GetValue<bool>() != true)
            {
                int copies = archive?["duplicateManifest"]?.GetValue<bool>() == true ? 2 : 1;
                for (int i = 0; i < copies; i++)
                    using (var writer = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
                        writer.Write(json);
            }
            foreach (var (file, size) in vector["files"]!.AsObject())
            {
                byte[] png = TinyPng(size![0]!.GetValue<int>(), size[1]!.GetValue<int>());
                using var stream = zip.CreateEntry(file).Open();
                stream.Write(png, 0, png.Length);
            }
        }
        return path;
    }

    private static byte[] TinyPng(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (int i = 0; i < pixels.Length; i += 4) { pixels[i] = 200; pixels[i + 1] = 150; pixels[i + 2] = 100; pixels[i + 3] = 255; }
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4)));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    // ---- note content model ----

    [Theory]
    [MemberData(nameof(NoteCases))]
    public void NoteContentVector_RoundTripsThroughWindowsNoteDocument(string name)
    {
        var vector = Case("note-content.json", name);
        var input = vector["blocks"]!.AsArray().Select(b => ReadBlock(b!.AsObject())).ToArray();
        string expected = Canonical((vector["expected"] ?? vector["blocks"])!.AsArray().Select(b => ReadBlock(b!.AsObject())));

        string? actual = null;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var document = new FlowDocument();
                Write(document.Blocks, input, check => new CheckBox { IsChecked = check });
                actual = Canonical(Read(document.Blocks));
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new Xunit.Sdk.XunitException("Note round trip threw: " + failure);
        Assert.Equal(expected, actual);
    }

    private static string Canonical(IEnumerable<BlockData> blocks) =>
        new JsonArray(blocks.Select(WriteBlock).ToArray()).ToJsonString();

    private static BlockData ReadBlock(JsonObject o) => new(
        o["kind"]!.GetValue<string>(),
        o["inlines"]?.AsArray().Select(i => ReadInline(i!.AsObject())).ToArray(),
        o["items"]?.AsArray().Select(item => item!.AsArray().Select(b => ReadBlock(b!.AsObject())).ToArray()).ToArray(),
        o["numbered"]?.GetValue<bool>() ?? false,
        o["columns"]?.GetValue<int>() ?? 0);

    private static InlineData ReadInline(JsonObject o) => new(
        o["kind"]!.GetValue<string>(),
        o["text"]?.GetValue<string>(),
        o["bold"]?.GetValue<bool>() ?? false,
        o["italic"]?.GetValue<bool>() ?? false,
        o["underline"]?.GetValue<bool>() ?? false,
        o["strike"]?.GetValue<bool>() ?? false,
        o["checked"]?.GetValue<bool>() ?? false,
        o["png"] is { } png ? Convert.FromBase64String(png.GetValue<string>()) : null,
        o["mono"]?.GetValue<bool>() ?? false,
        o["size"]?.GetValue<double>(),
        o["width"]?.GetValue<double>());

    private static JsonNode WriteBlock(BlockData b)
    {
        var o = new JsonObject { ["kind"] = b.Kind };
        if (b.Inlines is not null) o["inlines"] = new JsonArray(b.Inlines.Select(WriteInline).ToArray());
        if (b.Items is not null) o["items"] = new JsonArray(b.Items.Select(item => (JsonNode)new JsonArray(item.Select(WriteBlock).ToArray())).ToArray());
        if (b.Numbered) o["numbered"] = true;
        if (b.Columns != 0) o["columns"] = b.Columns;
        return o;
    }

    private static JsonNode WriteInline(InlineData i)
    {
        var o = new JsonObject { ["kind"] = i.Kind };
        if (i.Text is not null) o["text"] = i.Text;
        if (i.Bold) o["bold"] = true;
        if (i.Italic) o["italic"] = true;
        if (i.Underline) o["underline"] = true;
        if (i.Strike) o["strike"] = true;
        if (i.Checked) o["checked"] = true;
        if (i.Png is not null) o["png"] = Convert.ToBase64String(i.Png);
        if (i.Mono) o["mono"] = true;
        if (i.Size is { } size) o["size"] = size;
        if (i.Width is { } width) o["width"] = width;
        return o;
    }
}
