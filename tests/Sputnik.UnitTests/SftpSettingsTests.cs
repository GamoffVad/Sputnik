using System.Text.Json.Nodes;
using Xunit;

namespace Sputnik.UnitTests;

public sealed class SftpSettingsTests
{
    [Fact]
    public void PasswordIsEncryptedInConfigAndRestored()
    {
        var settings = new SftpSettings("78.17.130.38", 22, "user", "p@ss word", "/home/user/sputnik", "abc");
        var config = settings.ToConfig(true);
        Assert.DoesNotContain("p@ss", config.ToJsonString());
        var back = SftpSettings.From(config)!;
        Assert.Equal("p@ss word", back.Password);
        Assert.Equal("abc", back.Fingerprint);
        Assert.Equal(22, back.Port);
    }

    [Fact]
    public void FolderConfigIsNotServerMode() =>
        Assert.Null(SftpSettings.From(new JsonObject { ["enabled"] = true, ["folder"] = "D:/x" }));

    [Theory]
    [InlineData("", 22, "u", "/a")]
    [InlineData("h", 0, "u", "/a")]
    [InlineData("h", 22, "", "/a")]
    [InlineData("h", 22, "u", "")]
    [InlineData("h", 22, "u", "/a/../b")]
    [InlineData("h h", 22, "u", "/a")]
    public void InvalidSettingsAreRejected(string host, int port, string user, string remote) =>
        Assert.Throws<InvalidOperationException>(() => new SftpSettings(host, port, user, "p", remote, "").Validate());

    [Fact]
    public void ValidSettingsPass() => new SftpSettings("78.17.130.38", 22, "u", "p", "~/sputnik", "").Validate();
}
