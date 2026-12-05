using System.Text.Json.Nodes;
using Xunit;

namespace Sputnik.UnitTests;

public sealed class GitHubSettingsTests
{
    [Fact]
    public void TokenIsEncryptedInConfigAndRestored()
    {
        var config = new GitHubSettings("ivan/sputnik-data", "", "", "ghp_secret123").ToConfig(true);
        Assert.DoesNotContain("ghp_secret123", config.ToJsonString());
        var back = GitHubSettings.From(config)!;
        Assert.Equal("ghp_secret123", back.Token);
        Assert.Equal("ivan/sputnik-data", back.Repo);
    }

    [Fact]
    public void OtherModesAreNotGitHub() => Assert.Null(GitHubSettings.From(new JsonObject { ["mode"] = "sftp" }));

    [Theory]
    [InlineData("ivan", "t", "")]
    [InlineData("a/b/c", "t", "")]
    [InlineData("a/b", "", "")]
    [InlineData("a/b", "t t", "")]
    [InlineData("a/b", "t", "../x")]
    public void InvalidSettingsAreRejected(string repo, string token, string folder) =>
        Assert.Throws<InvalidOperationException>(() => new GitHubSettings(repo, "", folder, token).Validate());

    [Fact]
    public void ValidSettingsPass() => new GitHubSettings("ivan/data.repo", "main", "sputnik", "ghp_x").Validate();
}
