using System.Text.Json.Nodes;

namespace Sputnik;

// Typed view over the workspace.json settings object. Reads and writes the exact same
// keys and value shapes as the untyped code did; unknown keys are never touched.
// Absent or invalid values read as the defaults declared here (single source of truth).
internal sealed class WorkspaceSettings
{
    internal static class Keys
    {
        internal const string Active = "active";
        internal const string Favorites = "favorites";
        internal const string ShuffleMotions = "shuffleMotions";
        internal const string Interaction = "interaction";
        internal const string AnimationSpeed = "animationSpeed";
        internal const string Themed = "themed";
        internal const string AppearanceMode = "appearanceMode";
        internal const string CustomTheme = "customTheme";
        internal const string Font = "font";
        internal const string PetScale = "petScale";
        internal const string SphereScale = "sphereScale";
        internal const string SphereSpread = "sphereSpread";
        internal const string SphereOffset = "sphereOffset";
        internal const string StraightSphereRows = "straightSphereRows";
        internal const string PetSmoothing = "petSmoothing";
        internal const string PetTopmost = "petTopmost";
        internal const string WindowGlass = "windowGlass";
        internal const string WindowTransparency = "windowTransparency";
        internal const string NoteColorMode = "noteColorMode";
    }

    internal static class Defaults
    {
        internal const string Active = "klyaksa";
        internal const bool ShuffleMotions = true;
        internal const bool Interaction = true;
        internal const double AnimationSpeed = 1;
        internal const double MinAnimationSpeed = .25;
        internal const double MaxAnimationSpeed = 2;
        internal const bool Themed = true;
        internal const double PetScale = 100;
        internal const double SphereScale = 100;
        internal const double SphereSpread = 100;
        internal const double SphereOffset = 10; // equals DesktopControls.DefaultSphereOffset
        internal const bool StraightSphereRows = false;
        internal const bool PetSmoothing = false;
        internal const bool PetTopmost = true;
        internal const bool WindowGlass = false;
        internal const double WindowTransparency = 25;
    }

    private readonly JsonObject raw;

    private WorkspaceSettings(JsonObject raw) => this.raw = raw;

    // Wraps a copy of the given workspace object; null or a non-object yields all defaults.
    internal static WorkspaceSettings Load(JsonNode? source) =>
        new(source is JsonObject obj ? (JsonObject)obj.DeepClone() : new JsonObject());

    // Copies every key held by this view into target; keys not held here stay untouched.
    internal void Apply(JsonObject target)
    {
        foreach (var entry in raw) target[entry.Key] = entry.Value?.DeepClone();
    }

    internal bool Has(string key) => raw.ContainsKey(key);

    internal string Active => raw[Keys.Active]?.ToString() ?? Defaults.Active;
    internal JsonArray? Favorites => raw[Keys.Favorites] as JsonArray;
    internal bool ShuffleMotions { get => Bool(Keys.ShuffleMotions, Defaults.ShuffleMotions); set => raw[Keys.ShuffleMotions] = value; }
    internal bool Interaction { get => Bool(Keys.Interaction, Defaults.Interaction); set => raw[Keys.Interaction] = value; }
    internal double AnimationSpeed
    {
        get => Number(Keys.AnimationSpeed, Defaults.AnimationSpeed) is var rate && rate is >= Defaults.MinAnimationSpeed and <= Defaults.MaxAnimationSpeed ? rate : Defaults.AnimationSpeed;
        set => raw[Keys.AnimationSpeed] = value;
    }
    internal bool Themed { get => Bool(Keys.Themed, Defaults.Themed); set => raw[Keys.Themed] = value; }
    internal string? AppearanceMode { get => raw[Keys.AppearanceMode]?.ToString(); set => raw[Keys.AppearanceMode] = value; }
    internal JsonObject? CustomTheme => raw[Keys.CustomTheme] as JsonObject;
    internal string? Font { get => raw[Keys.Font]?.ToString(); set => raw[Keys.Font] = value; }
    internal double PetScale { get => Number(Keys.PetScale, Defaults.PetScale); set => raw[Keys.PetScale] = value; }
    internal double SphereScale { get => Number(Keys.SphereScale, Defaults.SphereScale); set => raw[Keys.SphereScale] = value; }
    internal double SphereSpread { get => Number(Keys.SphereSpread, Defaults.SphereSpread); set => raw[Keys.SphereSpread] = value; }
    internal double SphereOffset { get => Number(Keys.SphereOffset, Defaults.SphereOffset); set => raw[Keys.SphereOffset] = value; }
    internal bool StraightSphereRows { get => Bool(Keys.StraightSphereRows, Defaults.StraightSphereRows); set => raw[Keys.StraightSphereRows] = value; }
    internal bool PetSmoothing { get => Bool(Keys.PetSmoothing, Defaults.PetSmoothing); set => raw[Keys.PetSmoothing] = value; }
    internal bool PetTopmost { get => Bool(Keys.PetTopmost, Defaults.PetTopmost); set => raw[Keys.PetTopmost] = value; }
    internal bool WindowGlass { get => Bool(Keys.WindowGlass, Defaults.WindowGlass); set => raw[Keys.WindowGlass] = value; }
    internal double WindowTransparency { get => Number(Keys.WindowTransparency, Defaults.WindowTransparency); set => raw[Keys.WindowTransparency] = value; }
    internal string? NoteColorMode { get => raw[Keys.NoteColorMode]?.ToString(); set => raw[Keys.NoteColorMode] = value; }

    private bool Bool(string key, bool fallback) =>
        raw[key] is JsonValue value && value.TryGetValue<bool>(out bool result) ? result : fallback;

    private double Number(string key, double fallback) =>
        raw[key] is JsonValue value && value.TryGetValue<double>(out double result) ? result : fallback;
}
