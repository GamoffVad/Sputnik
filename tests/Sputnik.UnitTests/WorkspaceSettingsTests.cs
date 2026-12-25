using System.Text.Json.Nodes;
using Xunit;

namespace Sputnik.UnitTests;

public sealed class WorkspaceSettingsTests
{
    [Fact]
    public void Defaults_ApplyToNullAndEmpty()
    {
        foreach (var settings in new[] { WorkspaceSettings.Load(null), WorkspaceSettings.Load(new JsonObject()), WorkspaceSettings.Load(new JsonArray()) })
        {
            Assert.Equal("klyaksa", settings.Active);
            Assert.True(settings.ShuffleMotions);
            Assert.True(settings.Interaction);
            Assert.Equal(1, settings.AnimationSpeed);
            Assert.True(settings.Themed);
            Assert.Null(settings.AppearanceMode);
            Assert.Null(settings.Font);
            Assert.Null(settings.NoteColorMode);
            Assert.Equal(100, settings.PetScale);
            Assert.Equal(100, settings.SphereScale);
            Assert.Equal(100, settings.SphereSpread);
            Assert.Equal(DesktopControls.DefaultSphereOffset, settings.SphereOffset);
            Assert.False(settings.StraightSphereRows);
            Assert.False(settings.PetSmoothing);
            Assert.True(settings.PetTopmost);
            Assert.False(settings.WindowGlass);
            Assert.Equal(25, settings.WindowTransparency);
        }
    }

    [Fact]
    public void RoundTrip_WritesSameKeysAndShapes()
    {
        var settings = WorkspaceSettings.Load(null);
        settings.PetScale = 130; settings.PetSmoothing = true; settings.PetTopmost = false;
        settings.Font = "Consolas"; settings.NoteColorMode = "auto"; settings.WindowGlass = true;
        settings.WindowTransparency = 35; settings.AnimationSpeed = 1.5; settings.ShuffleMotions = false;
        settings.Interaction = false;
        settings.StraightSphereRows = true;
        var target = new JsonObject();
        settings.Apply(target);
        Assert.Equal(130, target["petScale"]!.GetValue<double>());
        Assert.True(target["petSmoothing"]!.GetValue<bool>());
        Assert.False(target["petTopmost"]!.GetValue<bool>());
        Assert.Equal("Consolas", target["font"]!.GetValue<string>());
        Assert.Equal("auto", target["noteColorMode"]!.GetValue<string>());
        Assert.True(target["windowGlass"]!.GetValue<bool>());
        Assert.Equal(35, target["windowTransparency"]!.GetValue<double>());
        Assert.Equal(1.5, target["animationSpeed"]!.GetValue<double>());
        Assert.False(target["shuffleMotions"]!.GetValue<bool>());
        Assert.False(target["interaction"]!.GetValue<bool>());

        var again = WorkspaceSettings.Load(target);
        Assert.Equal(130, again.PetScale);
        Assert.False(again.PetTopmost);
        Assert.False(again.Interaction);
        Assert.True(again.StraightSphereRows);
        Assert.Equal("Consolas", again.Font);
    }

    [Fact]
    public void Apply_PreservesUnknownKeysAndUntouchedSettings()
    {
        var target = JsonNode.Parse("""{"reminders":[{"id":"a"}],"future":{"x":1},"petScale":90,"font":"Arial"}""")!.AsObject();
        var settings = WorkspaceSettings.Load(JsonNode.Parse("""{"petScale":90,"font":"Arial"}"""));
        settings.PetScale = 110;
        settings.Apply(target);
        Assert.Equal(110, target["petScale"]!.GetValue<double>());
        Assert.Equal("Arial", target["font"]!.GetValue<string>());
        Assert.Equal("a", target["reminders"]![0]!["id"]!.ToString());
        Assert.Equal(1, target["future"]!["x"]!.GetValue<int>());
        Assert.False(target.ContainsKey("petSmoothing"));
    }

    [Fact]
    public void Load_DoesNotMutateSourceAndKeepsUnknownKeysOnApply()
    {
        var source = JsonNode.Parse("""{"unknown":[1,2],"petScale":120}""")!.AsObject();
        var settings = WorkspaceSettings.Load(source);
        settings.PetScale = 80;
        Assert.Equal(120, source["petScale"]!.GetValue<double>());
        var output = new JsonObject();
        settings.Apply(output);
        Assert.Equal(2, output["unknown"]!.AsArray().Count);
    }

    [Fact]
    public void OldFormatFile_LoadsIdentically()
    {
        var settings = WorkspaceSettings.Load(JsonNode.Parse("""
            {"active":"cat","favorites":[],"themed":false,"appearanceMode":"custom","customTheme":{"accent":"#fff"},
             "font":"Segoe UI","petScale":125,"sphereScale":80,"sphereSpread":50,"sphereOffset":-20,"petSmoothing":true,
             "petTopmost":false,"windowGlass":true,"windowTransparency":40,"noteColorMode":"auto","animationSpeed":0.5,"shuffleMotions":false}
            """));
        Assert.Equal("cat", settings.Active);
        Assert.False(settings.Themed);
        Assert.Equal("custom", settings.AppearanceMode);
        Assert.NotNull(settings.CustomTheme);
        Assert.Empty(settings.Favorites!);
        Assert.Equal(125, settings.PetScale);
        Assert.Equal(80, settings.SphereScale);
        Assert.Equal(50, settings.SphereSpread);
        Assert.Equal(-20, settings.SphereOffset);
        Assert.False(settings.StraightSphereRows);
        Assert.True(settings.PetSmoothing);
        Assert.False(settings.PetTopmost);
        Assert.True(settings.WindowGlass);
        Assert.Equal(40, settings.WindowTransparency);
        Assert.Equal("auto", settings.NoteColorMode);
        Assert.Equal(.5, settings.AnimationSpeed);
        Assert.False(settings.ShuffleMotions);
    }

    [Fact]
    public void InvalidValues_FallBackToDefaults()
    {
        var settings = WorkspaceSettings.Load(JsonNode.Parse("""
            {"petScale":"big","sphereOffset":null,"petSmoothing":"yes","petTopmost":7,"windowGlass":1,
             "windowTransparency":[],"animationSpeed":9,"shuffleMotions":"no","themed":"x","customTheme":"nope"}
            """));
        Assert.Equal(100, settings.PetScale);
        Assert.Equal(DesktopControls.DefaultSphereOffset, settings.SphereOffset);
        Assert.False(settings.PetSmoothing);
        Assert.True(settings.PetTopmost);
        Assert.False(settings.WindowGlass);
        Assert.Equal(25, settings.WindowTransparency);
        Assert.Equal(1, settings.AnimationSpeed);
        Assert.True(settings.ShuffleMotions);
        Assert.True(settings.Themed);
        Assert.Null(settings.CustomTheme);
    }

    [Fact]
    public void PetWindowHelpers_UseTypedLayer()
    {
        Assert.False(DesktopPetWindow.IsSmoothingOn(null));
        Assert.True(DesktopPetWindow.IsTopmostOn(null));
        Assert.True(DesktopPetWindow.IsSmoothingOn(JsonNode.Parse("""{"petSmoothing":true}""")));
        Assert.False(DesktopPetWindow.IsTopmostOn(JsonNode.Parse("""{"petTopmost":false}""")));
    }
}
