using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Sputnik;

internal sealed partial class DesktopPetWindow : Window
{
    private const double DefaultPetSize = 230;
    private sealed record AnimationSheet(string File, int Frames);
    private sealed class NeutralPose
    {
        public required string File { get; init; }
        public PetViewport? Viewport { get; init; }
        public int BlendFrames { get; init; } = 3;
    }
    private sealed class AnimationClip
    {
        public required string Name { get; init; }
        public string File { get; init; } = "";
        public AnimationSheet[]? Sheets { get; init; }
        public int FrameWidth { get; init; }
        public int FrameHeight { get; init; }
        public int Columns { get; init; } = 1;
        public int FrameCount { get; init; }
        public int Fps { get; init; }
        public PetViewport? Viewport { get; init; }

        public NeutralPose? Neutral { get; init; }

        public (string File, int Index, string? Next) Locate(int index)
        {
            if (Sheets is null) return (File, index, null);
            for (int sheet = 0; sheet < Sheets.Length; sheet++)
            {
                var part = Sheets[sheet];
                if (index < part.Frames)
                    return (part.File, index, Sheets.ElementAtOrDefault(sheet + 1)?.File);
                index -= part.Frames;
            }
            throw new InvalidDataException("В PNG-листах не хватает кадров питомца.");
        }
    }

    private sealed class Pet
    {
        public required string Id { get; init; }
        public required string Name { get; init; }
        public required AnimationClip[] Animations { get; init; }
        public PetTheme? Theme { get; init; }
        public double DisplayScale { get; init; } = 1;
        public NeutralPose? Neutral { get; init; }
    }


    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private static readonly string Assets = Path.Combine(AppContext.BaseDirectory, "wwwroot");
    private readonly Pet[] builtins = JsonSerializer.Deserialize<Pet[]>(System.IO.File.ReadAllText(Path.Combine(Assets, "assets", "pets.json")), Json)!;
    private readonly Image sprite = new() { Stretch = Stretch.Uniform, RenderTransformOrigin = new Point(.5, 1) };
    private readonly ScaleTransform idle = new();
    private readonly ScaleTransform pulse = new();
    private DispatcherTimer? attention;
    private readonly DesktopControls controls;
    private readonly Stopwatch elapsed = new();
    private double playbackSpeed = 1;
    private double animationOffset;
    internal double AnimationSeconds => animationOffset + elapsed.Elapsed.TotalSeconds * playbackSpeed;
    internal void ApplyPlaybackSpeed(double speed)
    {
        if(double.IsNaN(speed) || double.IsInfinity(speed) || speed is < .25 or > 2) throw new ArgumentOutOfRangeException(nameof(speed));
        if(speed == playbackSpeed) return;
        double seconds = AnimationSeconds; bool running = elapsed.IsRunning;
        elapsed.Reset(); if(running) elapsed.Start();
        animationOffset = seconds; playbackSpeed = speed;
    }
    private readonly Random random = new();
    private static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(16);
    private static readonly TimeSpan RestInterval = TimeSpan.FromMilliseconds(120);
    private readonly DispatcherTimer timer = new() { Interval = FrameInterval };
    private readonly PetInteraction interaction = new();
    private bool interactionEnabled = WorkspaceSettings.Defaults.Interaction;
    private BitmapSource? restingFrame;
    private PetViewport? restingViewport;
    private ImageSource? restingImage;
    private bool firstReaction;
    private readonly Queue<AnimationClip> upcoming = new();
    private readonly HashSet<AnimationClip> unavailable = new();
    private HashSet<string> disabledMotions = new(StringComparer.Ordinal);
    private Pet? active;
    private AnimationClip? current;
    private PetAtlas? sheet;
    private byte[]? spareSheet;
    private readonly PetFrameRenderer renderer = new();
    private bool lowMemory;
    internal Action<string, string> PlaybackDiagnostic { get; set; } =
        (stage, details) => App.WriteDiagnostic(stage, details);
    private BitmapSource? displayedFrame;
    private BitmapSource? neutralFrame;
    private ImageSource? entryFrame;
    private NeutralPose? CurrentNeutral => current?.Neutral ?? active?.Neutral;
    private PetViewport? displayedViewport;
    private string? sheetFile;
    private string? preloadedFile;
    private Task<PetAtlas?>? preloaded;
    private string root = Assets;
    private DateTime loadedManifestUtc;
    private int lastFrame = -1;
    private bool paused;
    private double preferredSize = DefaultPetSize;
    private AnimationClip? pinned;
    private bool dragging;
    private readonly DesktopLayer layer;
    private Point? restingOrigin;
    private Point? standingAnchor;
    private double groundLevel = 1;
    private readonly Dictionary<string, double> groundLevels = new(StringComparer.Ordinal);
    internal Point GroundAnchor => new(Left + Width / 2, Top + Height * groundLevel);
    private Rect placementArea;
    private readonly Dictionary<AnimationClip, Rect?[]> visibleBounds = new();
    private byte[] alphaScan = [];

    public DesktopPetWindow(Action<string> openWorkspace, Action exitApp)
    {
        Title = "Питомец Спутника";
        Width = Height = DefaultPetSize;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        layer = new DesktopLayer(this);
        UseLayoutRounding = true;
        sprite.RenderTransform = new TransformGroup { Children = { idle, pulse } };
        RenderOptions.SetBitmapScalingMode(sprite, BitmapScalingMode.NearestNeighbor);
        Content = sprite;
        sprite.SizeChanged += (_, _) =>
        {
            if (interaction.Waiting || CurrentNeutral is not { BlendFrames: > 0 } || current is null || lastFrame < 0) return;
            int frame = lastFrame;
            lastFrame = -1;
            ShowFrame(frame);
        };
        controls = new DesktopControls(this, openWorkspace, exitApp);
        sprite.MouseRightButtonUp += (_, args) =>
        {
            args.Handled = true;
            controls.ShowMenu(active?.Name ?? "Спутник", (Application.Current as App)?.NotesMode ?? NoteMode.Hidden);
        };

        Point dragStart = default;
        int clickCount = 0;
        bool pressed = false;
        bool resumeAfterDrag = false;
        PreviewMouseLeftButtonDown += (_, args) =>
        {
            dragStart = args.GetPosition(this);
            clickCount = args.ClickCount;
            pressed = true;
            sprite.CaptureMouse();
        };
        sprite.MouseMove += (_, args) =>
        {
            if (!pressed || !sprite.IsMouseCaptured) return;
            if (args.LeftButton != MouseButtonState.Pressed) { FinishDrag(); return; }
            Point pointer = args.GetPosition(this);
            Vector delta = pointer - dragStart;
            if (!dragging)
            {
                if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                resumeAfterDrag = elapsed.IsRunning;
                elapsed.Stop();
                dragging = true;
                controls.HideSpheres();
            }
            if (!MoveDragTo(PointToScreen(pointer), dragStart))
            {
                App.WriteDiagnostic("pet-drag", $"SetWindowPos failed: {Marshal.GetLastWin32Error()}");
                FinishDrag();
            }
            args.Handled = true;
        };
        sprite.LostMouseCapture += (_, _) => FinishDrag();
        PreviewMouseLeftButtonUp += (_, args) =>
        {
            if (!pressed) return;
            bool moved = dragging;
            FinishDrag();
            args.Handled = true;
            if (moved) return;
            if (clickCount == 3) openWorkspace("quick");
            else if (clickCount == 2 && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) openWorkspace("notes");
            else if (!controls.ShowSpheres()) openWorkspace("favorites");
        };

        void FinishDrag()
        {
            bool moved = dragging;
            dragging = false;
            pressed = false;
            if (sprite.IsMouseCaptured) sprite.ReleaseMouseCapture();
            if (!moved) return;
            restingOrigin = new Point(Left, Top);
            standingAnchor = GroundAnchor;
            if (resumeAfterDrag && !paused && !interaction.Waiting) elapsed.Start();
            controls.FollowPet();
        }

        Loaded += (_, _) =>
        {
            if (interaction.Waiting) interaction.DiscardInput(SessionActivity.Read());
            Rect area = SystemParameters.WorkArea;
            double size = Math.Min(preferredSize, Math.Min(area.Width, area.Height));
            var frame = DesktopControls.ClampPetFrame(new Rect(area.Right - size - 24, area.Bottom - size - 18, size, size), area);
            Width = Height = frame.Width;
            Left = frame.Left;
            Top = frame.Top;
            placementArea = area;
            restingOrigin = frame.TopLeft;
            standingAnchor = GroundAnchor;
        };
        SourceInitialized += (_, _) => HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(HandleScreenChange);
        timer.Tick += (_, _) => RenderFrame();
        timer.Start();
        LocationChanged += (_, _) => Follow();
        SizeChanged += (_, _) => Follow();
#if !NET40 && !NET461
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(() => { ApplyPetSize(); Follow(); });
#endif

        void Follow()
        {
            controls.FollowPet();
            (Application.Current as App)?.FollowQuickChat();
        }
        Closed += (_, _) => { timer.Stop(); controls.Dispose(); layer.Dispose(); };
    }

    internal void PositionPanel(Window panel, string section) => controls.PositionPanel(panel, section);
    internal bool HasContextMenu => controls.HasContextMenu;
    internal void ShowFavoriteSpheres() => controls.ShowSpheres();
    internal void PositionBubble(Window bubble) => controls.PositionBubble(bubble);
    internal void WatchQuickChat(QuickChatWindow window) => controls.WatchQuickChat(window);
    internal void SetNotesMode(NoteMode mode) => controls.SetNotesMode(mode);

    internal int AnimationCount => active?.Animations.Length ?? 0;
    internal (string Pet, (string Name, bool Enabled)[] Clips) MotionSettings() =>
        (active?.Id ?? "", active?.Animations.Select(clip => (clip.Name, MotionEnabled(clip))).ToArray() ?? []);

    private bool MotionEnabled(AnimationClip clip) => !disabledMotions.Contains(clip.Name);
    private bool HasEnabledMotion => active?.Animations.Any(MotionEnabled) == true;

    internal void SetPlayback(string command, int index)
    {
        if (command == "toggle-pause") command = paused ? "resume" : "pause";
        if (command == "shuffle")
        {
            SetShufflePreference(!shuffleMotions);
            return;
        }
        if (command is "pause" or "resume")
        {
            paused = command == "pause";
            if (paused || !HasEnabledMotion) elapsed.Stop();
            else if (interaction.Waiting) interaction.DiscardInput(SessionActivity.Read());
            else if (current is not null && sheet is not null && MotionEnabled(current)) elapsed.Start();
            else PlayNext();
            return;
        }

        var choice = command == "clip" ? active?.Animations.ElementAtOrDefault(index) : null;
        if (!HasEnabledMotion || (command == "clip" && (choice is null || !MotionEnabled(choice)))) return;
        paused = false;
        upcoming.Clear();
        pinned = choice;
        PlayNext();
        pinned = null;
    }

    // Draws attention while a reminder is open: a squash-and-stretch pulse and a random motion, repeated until it is closed.
    internal void Attention(bool on)
    {
        attention?.Stop();
        attention = null;
        pulse.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        pulse.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        if (!on) return;
        void Nudge()
        {
            if (interactionEnabled || paused) return;
            if (SystemParameters.ClientAreaAnimation)
            {
                var beat = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(900) };
                foreach (var (ms, value) in new[] { (0, 1d), (150, 1.09), (300, 1d), (450, 1.09), (600, 1d), (900, 1d) })
                    beat.KeyFrames.Add(new LinearDoubleKeyFrame(value, TimeSpan.FromMilliseconds(ms)));
                pulse.BeginAnimation(ScaleTransform.ScaleXProperty, beat);
                pulse.BeginAnimation(ScaleTransform.ScaleYProperty, beat.Clone());
            }
            var clips = Enumerable.Range(0, AnimationCount).Where(i => MotionEnabled(active!.Animations[i])).ToArray();
            if (clips.Length > 0) SetPlayback("clip", clips[random.Next(clips.Length)]);
        }
        Nudge();
        attention = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        attention.Tick += (_, _) => Nudge();
        attention.Start();
    }

    internal void RefreshFavoriteIcons() => controls.RefreshSiteIcons();
    private bool shuffleMotions = true;
    internal (bool Paused, bool Shuffle) PlaybackState => (paused, shuffleMotions);
    internal void SetShufflePreference(bool enabled)
    {
        if (shuffleMotions == enabled) return;
        shuffleMotions = enabled; upcoming.Clear(); pinned = null;
    }
    private bool resumeFromTray;
    internal void PrepareForTray()
    {
        controls.HideSpheres();
        controls.CloseMenu();
        resumeFromTray = elapsed.IsRunning;
        elapsed.Stop();
        timer.Stop();
    }
    internal void ReturnFromTray()
    {
        timer.Start();
        if (interaction.Waiting) interaction.DiscardInput(SessionActivity.Read());
        else if (resumeFromTray && !paused && HasEnabledMotion) elapsed.Start();
        resumeFromTray = false;
    }

    private bool straightSphereRows;

    public void UpdateFromStore()
    {
        var workspace = ReadWorkspace();
        var settings = WorkspaceSettings.Load(workspace);
        SetShufflePreference(settings.ShuffleMotions);
        bool interactionChanged = interactionEnabled != settings.Interaction;
        interactionEnabled = settings.Interaction;
        ApplyPlaybackSpeed(settings.AnimationSpeed);
        ApplyTopmost(settings.PetTopmost);
        string desired = settings.Active;
        if (desired != active?.Id || (root != Assets && File.GetLastWriteTimeUtc(Path.Combine(root, "pet.json")) != loadedManifestUtc)) SelectFromStore(desired, workspace);
        else ApplyMotionSettings(workspace, interactionChanged);
        var favorites = settings.Favorites?.OfType<JsonObject>()
            .Select(DesktopControls.Favorite.FromSettings)
            .Where(item => item.Kind is "site" or "app" && item.Title.Length > 0 && item.Target.Length > 0)
            .ToArray() ?? [];
        var manual = settings.CustomTheme;
        var theme = settings.AppearanceMode == "custom" && manual is not null
            ? manual.Deserialize<PetTheme>(Json)
            : !settings.Themed ? null : active?.Theme;
        ThemePalette.Apply(theme);
        ThemePalette.ApplyFont(settings.Font);
        straightSphereRows = settings.StraightSphereRows;
        ApplyAppearanceSizes(settings.PetScale, settings.SphereScale,
            settings.SphereSpread, settings.SphereOffset, settings.PetSmoothing);
        controls.SetFavorites(favorites);
    }

    internal static bool IsSmoothingOn(JsonNode? workspace) => WorkspaceSettings.Load(workspace).PetSmoothing;

    internal static bool IsTopmostOn(JsonNode? workspace) => WorkspaceSettings.Load(workspace).PetTopmost;

    internal void ApplyTopmost(bool enabled) => layer.Apply(enabled);

    internal static BitmapScalingMode PetScalingMode(bool smoothing) =>
        smoothing ? BitmapScalingMode.HighQuality : BitmapScalingMode.NearestNeighbor;

    internal void ApplyAppearanceSizes(double petPercent, double spherePercent, double spreadPercent, double offset, bool smoothing)
    {
        ApplyPetAppearance(petPercent, smoothing);
        ApplySphereSizes(spherePercent, spreadPercent, offset);
    }

    internal void ApplyPetAppearance(double percent, bool smoothing)
    {
        RenderOptions.SetBitmapScalingMode(sprite, PetScalingMode(smoothing));
        ResizePet(Compatibility.Clamp(percent, 60, 160) / 100);
    }

    internal void ApplySphereSizes(double spherePercent, double spreadPercent, double offset)
    {
        controls.SetSphereAppearance(DesktopControls.DefaultOrbSize * Compatibility.Clamp(spherePercent, 60, 160) / 100,
            Compatibility.Clamp(spreadPercent, 0, 100) / 100,
            Compatibility.Clamp(offset, DesktopControls.MinimumSphereOffset, DesktopControls.MaximumSphereOffset),
            straightSphereRows);
    }

    private bool MoveDragTo(Point pointerOnScreen, Point grabbedPoint)
    {
        // Physical screen coordinates keep the grabbed point under the cursor across DPI boundaries.
        Point origin = PointToScreen(new Point());
        Vector movement = pointerOnScreen - PointToScreen(grabbedPoint);
        const uint noSize = 0x0001, noZOrder = 0x0004, noActivate = 0x0010;
        return SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero,
            (int)Math.Round(origin.X + movement.X), (int)Math.Round(origin.Y + movement.Y),
            0, 0, noSize | noZOrder | noActivate);
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    private IntPtr HandleScreenChange(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int displayChange = 0x007E, settingChange = 0x001A;
        const int setWorkArea = 0x002F;
        if (message == displayChange || (message == settingChange && wParam.ToInt64() == setWorkArea))
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(ApplyPetSize));
        return IntPtr.Zero;
    }

    private void ResizePet(double scale)
    {
        double displayScale = active?.DisplayScale ?? 1;
        preferredSize = DefaultPetSize * scale * Compatibility.Clamp(displayScale, 0.75, PetPackages.MaximumDisplayScale);
        if (IsLoaded) ApplyPetSize();
    }

    private void ApplyPetSize()
    {
        if (!IsLoaded || !IsVisible || dragging) return;
        placementArea = controls.WorkArea();
        double size = Math.Min(preferredSize, Math.Min(placementArea.Width, placementArea.Height));
        Point origin = restingOrigin ?? new Point(Left, Top);
        standingAnchor ??= new Point(origin.X + Width / 2, origin.Y + Height * groundLevel);
        restingOrigin = new Point(standingAnchor.Value.X - size / 2, standingAnchor.Value.Y - size * groundLevel);
        Width = Height = size;
        PositionAtRest();
    }

    private void PositionAtRest()
    {
        if (dragging || restingOrigin is not { } origin) return;
        if (Math.Abs(Left - origin.X) > .01) Left = origin.X;
        if (Math.Abs(Top - origin.Y) > .01) Top = origin.Y;
    }

    // Use the full canvas so animation frames cannot change placement or menu anchors.
    internal Rect VisibleContent() => new(0, 0, 1, 1);

    internal Rect VisibleBounds()
    {
        if (current is null || lastFrame < 0 || displayedFrame is not { } image)
            return new Rect(0, 0, 1, 1);
        if (!visibleBounds.TryGetValue(current, out var bounds))
            visibleBounds[current] = bounds = new Rect?[current.FrameCount];
        if (bounds[lastFrame] is { } cached) return cached;
        if (image.Format != PixelFormats.Bgra32 && image.Format != PixelFormats.Pbgra32)
            image = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        int width = image.PixelWidth, height = image.PixelHeight, stride = width * 4;
        if (alphaScan.Length < stride * height) alphaScan = new byte[stride * height];
        image.CopyPixels(alphaScan, stride, 0);
        int left = width, right = -1, top = height, bottom = -1;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0, address = y * stride + 3; x < width; x++, address += 4)
            {
                if (alphaScan[address] == 0) continue;
                left = Math.Min(left, x);
                right = Math.Max(right, x);
                top = Math.Min(top, y);
                bottom = y;
            }
        }
        var viewport = displayedViewport?.Bounds ?? new Rect(0, 0, width, height);
        double ratio = viewport.Width / viewport.Height;
        double w = Math.Min(1, ratio), h = Math.Min(1, 1 / ratio);
        var visible = right < left ? new Rect(.5, .5, 0, 0) : new Rect(
            (1 - w) / 2 + w * (left - viewport.X) / viewport.Width,
            (1 - h) / 2 + h * (top - viewport.Y) / viewport.Height,
            w * (right - left + 1) / viewport.Width, h * (bottom - top + 1) / viewport.Height);
        bounds[lastFrame] = visible;
        return visible;
    }
}
