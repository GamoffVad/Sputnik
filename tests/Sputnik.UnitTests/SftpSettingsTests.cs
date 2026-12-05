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

public sealed class SshKeysTests
{
    [Fact]
    public void GeneratedKeyIsReadableAndPublicLineIsValid()
    {
        var (privateKey, publicKey) = SshKeys.Generate();
        SshKeys.Validate(privateKey);
        Assert.StartsWith("ssh-rsa AAAA", publicKey);
        Assert.Contains("authorized_keys", SshKeys.InstallCommand(publicKey));
    }

    [Fact]
    public void KeyIsEncryptedInConfigAndRestored()
    {
        var (privateKey, publicKey) = SshKeys.Generate();
        var config = new SftpSettings("h", 22, "u", "", "/a", "", privateKey, publicKey).ToConfig(true);
        Assert.DoesNotContain("PRIVATE", config.ToJsonString());
        var back = SftpSettings.From(config)!;
        Assert.Equal(privateKey, back.Key);
        Assert.Equal(publicKey, back.PublicKey);
        back.Validate();
    }

    [Fact]
    public void GarbageIsNotAKey() => Assert.Throws<InvalidOperationException>(() => SshKeys.Validate("not a key"));

    [Fact]
    public void NeitherPasswordNorKeyIsRejected() =>
        Assert.Throws<InvalidOperationException>(() => new SftpSettings("h", 22, "u", "", "/a", "").Validate());
}

public sealed class SftpFoldersTests
{
    [Theory]
    [InlineData("/home/user/sputnik", "/home/user")]
    [InlineData("/home/user/", "/home")]
    [InlineData("/home", "/")]
    [InlineData("/", "/")]
    public void ParentFolder(string path, string expected) => Assert.Equal(expected, SftpFolders.Parent(path));
}
