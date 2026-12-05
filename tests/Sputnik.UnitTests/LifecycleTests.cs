using Xunit;

namespace Sputnik.UnitTests;

public sealed class LifecycleTests
{
    [Fact]
    public async Task ObserveLogsFaultedTask()
    {
        var logged = new TaskCompletionSource<(string, string)>();
        UiLifetime.Observe(Task.FromException(new InvalidOperationException("boom")), "stage", (s, d) => logged.TrySetResult((s, d)));
        var (stage, details) = await logged.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("stage", stage);
        Assert.Contains("boom", details);
    }

    [Fact]
    public async Task ObserveIgnoresSuccessfulTask()
    {
        bool called = false;
        UiLifetime.Observe(Task.CompletedTask, "stage", (_, _) => called = true);
        await Task.Delay(100);
        Assert.False(called);
    }
}
