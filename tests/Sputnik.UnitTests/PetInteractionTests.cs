using System.Text.Json.Nodes;
using Xunit;

namespace Sputnik.UnitTests;

public sealed class PetInteractionTests
{
    [Fact]
    public void StartsStillAndConsumesOnlyOneInputUntilTheMotionEnds()
    {
        var gate = new PetInteraction();
        gate.Wait(1000, 800, afterMotion: false);
        Assert.False(gate.Accept(1050, 800));
        Assert.False(gate.Accept(1100, 900));
        Assert.True(gate.Accept(1200, 1150));
        Assert.False(gate.Waiting);
        Assert.False(gate.Accept(1300, 1250));
        Assert.False(gate.Accept(50000, 49999));
    }

    [Fact]
    public void CooldownStartsAfterCompletionAndDoesNotQueueEarlierInput()
    {
        var gate = new PetInteraction();
        gate.Wait(3500, 3400, afterMotion: true);
        Assert.False(gate.Accept(13499, 13499));
        Assert.False(gate.Accept(13500, 13499));
        Assert.False(gate.Accept(50000, 13499));
        Assert.True(gate.Accept(50100, 50050));
        gate.Wait(51000, 51000, afterMotion: true);
        Assert.True(gate.Accept(61000, 61000));
    }

    [Fact]
    public void FailedReadsPausedInputAndTickWrapDoNotCauseSpuriousPlayback()
    {
        var gate = new PetInteraction();
        gate.Wait(uint.MaxValue - 4999, null, afterMotion: true);
        Assert.False(gate.Accept(100, null));
        Assert.False(gate.Accept(200, 190));
        Assert.False(gate.Accept(5001, 4999));
        Assert.True(gate.Accept(5002, 5000));
        gate.Wait(6000, 5999, afterMotion: false);
        gate.DiscardInput(9000);
        Assert.False(gate.Accept(9050, 9000));
        gate.Stop();
        Assert.False(gate.Accept(9100, 9051));
    }

    [Fact]
    public void InvalidSavedPreferenceUsesTheDefault()
    {
        Assert.True(WorkspaceSettings.Load(new JsonObject { ["interaction"] = "off" }).Interaction);
    }
}
