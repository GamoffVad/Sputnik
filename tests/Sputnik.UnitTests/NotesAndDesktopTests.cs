using System.IO;
using System.Text;
using System.Windows;
using Xunit;

namespace Sputnik.UnitTests;

public sealed class NotesAndDesktopTests : IDisposable
{
    private readonly string tempDir = Path.Combine(Path.GetTempPath(), "sputnik-notes-" + Guid.NewGuid().ToString("N"));

    public NotesAndDesktopTests() => Directory.CreateDirectory(tempDir);

    public void Dispose()
    {
        if (Directory.Exists(tempDir))
            Directory.Delete(tempDir, true);
    }

    [Fact]
    public void NoteSharing_LoadsDefaultsEncodesAndPersists()
    {
        var sharing = new NoteSharing(tempDir);
        var defaults = sharing.Load();
        Assert.Equal(3, defaults.Length);

        foreach (var channel in defaults)
        {
            string uri = NoteSharing.BuildUri(channel, "Заголовок", "Привет & # ?\nстрока");
            Assert.Contains("%26", uri);
            Assert.Contains("%23", uri);
            Assert.Contains("%0A", uri);
        }

        var (primary, fallback) = NoteSharing.Targets(defaults[1], "Тест");
        Assert.StartsWith("tg://msg_url?", primary);
        Assert.StartsWith("https://t.me/share/url?", fallback);

        var updated = defaults.Append(new NoteSharing.Channel("Custom", "https://example.test/share?text={text}")).ToArray();
        sharing.Save(updated);
        Assert.Equal(4, sharing.Load().Length);
    }

    [Theory]
    [InlineData("javascript:{text}")]
    [InlineData("http://example.test/?text={text}")]
    [InlineData("https://example.test/{text}")]
    [InlineData("https://user:pass@example.test/?t={text}")]
    [InlineData("https://example.test/")]
    public void NoteSharing_RejectsInvalidTemplates(string template)
    {
        Assert.Throws<InvalidOperationException>(() =>
            NoteSharing.BuildUri(new NoteSharing.Channel("Bad", template), "Title", "Text"));
    }

    [Fact]
    public void QuickCommand_ParsesNotesTimersAndReminders()
    {
        var now = new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 11, 30, 10, 0, 0)));

        var note = QuickCommand.Parse("заметка: купить молоко", now);
        Assert.Equal("note", note.Kind);
        Assert.Equal("купить молоко", note.Text);

        var focus = QuickCommand.Parse("фокус на 25 минут", now);
        Assert.Equal("focus", focus.Kind);
        Assert.Equal(25, focus.Minutes);

        var relative = QuickCommand.Parse("напомни через 2 часа позвонить", now);
        Assert.Equal("reminder", relative.Kind);
        Assert.Equal("позвонить", relative.Text);
        Assert.Equal(now.AddHours(2).ToUnixTimeMilliseconds(), relative.Due);

        var dated = QuickCommand.Parse("напомнить завтра в 09:30 проверить почту", now);
        Assert.Equal("reminder", dated.Kind);
        Assert.Equal("проверить почту", dated.Text);
        Assert.Equal(new DateTime(2026, 12, 1, 9, 30, 0), DateTimeOffset.FromUnixTimeMilliseconds(dated.Due).LocalDateTime);

        Assert.Throws<InvalidOperationException>(() => QuickCommand.Parse("напомни сегодня в 08:00 опоздал", now));
        Assert.Throws<InvalidOperationException>(() => QuickCommand.Parse("напомни завтра в 25:00 неверно", now));
        Assert.Throws<InvalidOperationException>(() => QuickCommand.Parse("непонятный текст", now));
    }

    [Fact]
    public void DesktopControls_ArrangeKeepsAllSpheresInsideWorkArea()
    {
        var area = new Rect(0, 0, 1280, 720);
        foreach (var sprite in new[]
        {
            new Rect(540, 260, 200, 200),
            new Rect(0, 0, 200, 200),
            new Rect(1080, 520, 200, 200),
        })
        {
            var points = DesktopControls.Arrange(sprite, area, count: 6, orbSize: 52);
            Assert.Equal(6, points.Length);
            foreach (var p in points)
            {
                Assert.True(p.X >= area.Left - 0.5 && p.X + 52 <= area.Right + 0.5, $"X out of bounds: {p.X}");
                Assert.True(p.Y >= area.Top - 0.5 && p.Y + 52 <= area.Bottom + 0.5, $"Y out of bounds: {p.Y}");
            }
        }
    }

    [Fact]
    public void DesktopControls_PlaceBesideMenuAvoidsOverlapAndClampsToScreen()
    {
        var area = new Rect(0, 0, 1000, 700);
        var menu = new Rect(400, 100, 210, 380);
        var row = new Rect(400, 160, 210, 24);
        var placed = DesktopControls.PlaceBesideMenu(menu, row, new Size(360, 300), area, new Size(300, 240));

        Assert.True(placed.Left >= menu.Right);
        Assert.True(area.Contains(placed));

        // Near right edge, panel must flip to the left of the menu.
        var rightMenu = new Rect(780, 100, 210, 380);
        var flipped = DesktopControls.PlaceBesideMenu(rightMenu, new Rect(780, 160, 210, 24), new Size(360, 300), area, new Size(300, 240));
        Assert.True(flipped.Right <= rightMenu.Left);
        Assert.True(area.Contains(flipped));
    }

    [Fact]
    public void SiteSvgIcon_SanitizesDangerousElementsAndRejectsDtd()
    {
        string dtdSvg = "<!DOCTYPE svg [<!ENTITY xxe SYSTEM \"file:///C:/Windows/win.ini\">]><svg xmlns=\"http://www.w3.org/2000/svg\"><text>&xxe;</text></svg>";
        Assert.Null(SiteSvgIcon.Decode(Encoding.UTF8.GetBytes(dtdSvg)));

        string safeWithScript = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 32 32\"><script>alert(1)</script><rect width=\"32\" height=\"32\" fill=\"#4F46E5\"/></svg>";
        var bitmap = SiteSvgIcon.Decode(Encoding.UTF8.GetBytes(safeWithScript));
        Assert.NotNull(bitmap);
        Assert.Equal(192, bitmap!.PixelWidth);
        Assert.Equal(192, bitmap.PixelHeight);
    }
}
