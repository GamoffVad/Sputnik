using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Sputnik;

internal sealed partial class DesktopControls
{
    internal sealed record Favorite(string Kind, string Title, string Target, string Icon, string SiteIcon = "", bool Monochrome = false)
    {
        internal string IconSource { get; init; } = "";

        internal static Favorite FromSettings(JsonObject item) =>
            new(item["kind"]?.ToString() ?? "", item["title"]?.ToString() ?? "", item["target"]?.ToString() ?? "",
                item["icon"]?.ToString() ?? "", item["siteIcon"]?.ToString() ?? "", item["monochrome"]?.GetValue<bool>() == true)
            { IconSource = item["iconSource"]?.ToString() ?? "" };
    }

    public void SetFavorites(Favorite[] items)
    {
        if (items.SequenceEqual(favorites)) return;
        favorites = items;
        spherePage = 0;
        bool wasVisible = spheresVisible;
        RebuildSpheres();
        if (wasVisible) ShowSpheres();
    }

    internal void RefreshSiteIcons()
    {
        bool wasVisible = spheresVisible;
        RebuildSpheres();
        if (wasVisible) ShowSpheres();
    }

    public void SetSphereSize(double size)
    {
        if (orbSize == size) return;
        orbSize = size;
        sphereTemplate = OrbTemplate(size);
        int pageSize = SpherePageSize();
        if (spheresPerPage != pageSize)
        {
            int first = spherePage * spheresPerPage;
            spherePage = first / pageSize;
            bool wasVisible = spheresVisible;
            RebuildSpheres();
            if (wasVisible) ShowSpheres();
            return;
        }
        foreach (var sphere in spheres) ResizeSphere(sphere);
        PositionSpheres();
    }

    public void SetSphereSpread(double spread)
    {
        if (sphereSpread == spread) return;
        sphereSpread = spread;
        PositionSpheres();
    }

    public void SetSphereOffset(double offset)
    {
        if (sphereOffset == offset) return;
        sphereOffset = offset;
        PositionSpheres();
    }

    private void ResizeSphere(Window sphere)
    {
        sphere.Width = sphere.Height = orbSize;
        var button = (Button)sphere.Content;
        button.Width = button.Height = orbSize;
        button.Template = sphereTemplate ??= OrbTemplate(orbSize);
        var icon = (Viewbox)button.Content;
        icon.Width = icon.Height = orbSize * (((FrameworkElement)icon.Child).Width / DefaultOrbSize);
    }

    private int SpherePageSize()
    {
        Rect area = SphereArea(WorkArea(), orbSize, MinimumSphereGap);
        double diameter = Math.Min(area.Width, area.Height);
        double radius = Math.Max(orbSize, (diameter - orbSize) / 2);
        return (int)Compatibility.Clamp((int)(Math.PI / (2 * Math.Asin((orbSize + MinimumSphereGap) / (2 * radius)))) + 1, 1, MaxSpheresPerArc);
    }

    private void RebuildSpheres()
    {
        spheresVisible = false;
        visibilityRevision++;
        foreach (var sphere in spheres) sphere.Close();
        int size = spheresPerPage = SpherePageSize();
        int pages = Math.Max(1, (favorites.Length + size - 1) / size);
        spheres = favorites.Skip(spherePage * size).Take(size).Select(item =>
        {
            var icon = new System.Windows.Shapes.Path
            {
                Data = FavoriteIcons.Get(item.Icon) ?? FavoriteIcons.Get(item.Kind == "site" ? "globe" : "cpu"),
                Width = 21, Height = 21, StrokeThickness = 1.55,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round, Stretch = Stretch.Uniform,
            };
            icon.UseTheme(Shape.StrokeProperty, "Accent");
            var toggle = new Button
            {
                Cursor = Cursors.Hand,
                Content = new Viewbox { Child = ReadFavoriteIcon(item) ?? icon, Stretch = Stretch.Uniform },
            };
            var popover = HoverCard.Attach(toggle, item.Title,
                pages == 1 ? null : $"{spherePage + 1}/{pages} · Колесо мыши — следующая страница");
            AutomationProperties.SetName(toggle, item.Title);
            toggle.Click += (_, _) =>
            {
                try { MainWindow.OpenTarget(item.Kind, item.Target); }
                catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
                { popover.ShowMessage(error.Message); }
            };
            toggle.PreviewMouseWheel += (_, args) =>
            {
                if (pages <= 1) return;
                args.Handled = true;
                spherePage = (spherePage + (args.Delta > 0 ? pages - 1 : 1)) % pages;
                RebuildSpheres();
                ShowSpheres();
            };
            var sphere = FloatingWindow(toggle, orbSize, orbSize, activate: false);
            sphere.Topmost = pet.Topmost;
            ResizeSphere(sphere);
            return sphere;
        }).ToArray();
        StopWatchingWhenIdle();
    }

    internal static FrameworkElement? ReadFavoriteIcon(Favorite item) =>
        ReadFavoriteIconFromFolder(item, System.IO.Path.Combine(App.DataDirectory, "site-icons"));

    internal static FrameworkElement? ReadFavoriteIconFromFolder(Favorite item, string folder)
    {
        try
        {
            BitmapSource? source;
            if (item.Kind == "app" && item.IconSource == "app")
            {
                source = FavoriteIcons.ReadFileIcon(item.Target);
                if (source is not null && item.Monochrome) source = SiteIconMask.Create(source);
            }
            else if (item.Kind == "site" && item.IconSource != "library" && SiteIcons.IsCachedName(item.SiteIcon))
            {
                string? name = item.Monochrome ? SiteIconMask.Ensure(folder, item.SiteIcon) : item.SiteIcon;
                if (name is null) return null;
                using var stream = System.IO.File.OpenRead(System.IO.Path.Combine(folder, name));
                source = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            }
            else return null;
            if (source is null) return null;
            if (!item.Monochrome)
            {
                var image = new Image { Width = 26, Height = 26, Source = source, Stretch = Stretch.Uniform,
                    UseLayoutRounding = true, SnapsToDevicePixels = true };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                return image;
            }
            var shape = new Rectangle { Width = 24, Height = 24, OpacityMask = new ImageBrush(source) { Stretch = Stretch.Uniform } };
            RenderOptions.SetBitmapScalingMode(shape, BitmapScalingMode.HighQuality);
            shape.UseLayoutRounding = shape.SnapsToDevicePixels = true;
            shape.UseTheme(Shape.FillProperty, "Accent");
            return shape;
        }
        catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException or NotSupportedException or
            ArgumentException or System.IO.FileFormatException or ExternalException) { return null; }
    }

    public bool ShowSpheres()
    {
        if (quickChat is { IsPresented: true }) return false;
        if (spheres.Length == 0) return false;
        if (spheresVisible) return true;
        spheresVisible = true;
        visibilityRevision++;
        PositionSpheres();

        for (int index = 0; index < spheres.Length; index++)
        {
            Window sphere = spheres[index];
            sphere.Topmost = pet.Topmost;
            if (!sphere.IsVisible)
            {
                sphere.Opacity = 0;
                sphere.Owner = pet;
                sphere.Show();
            }
            SetInteractive(sphere, true);
            Animate(sphere, true, index * 24);
        }
        WatchOutside();
        return true;
    }

    internal void HideSpheres()
    {
        if (!spheresVisible) return;
        spheresVisible = false;
        int revision = ++visibilityRevision;
        for (int index = 0; index < spheres.Length; index++)
        {
            Window sphere = spheres[index];
            SetInteractive(sphere, false);
            Animate(sphere, false, index * 12, () =>
            {
                if (revision == visibilityRevision) sphere.Hide();
            });
        }
        StopWatchingWhenIdle();
    }

    private void PositionSpheres()
    {
        if (!spheresVisible && !spheres.Any(sphere => sphere.IsVisible)) return;
        Rect area = WorkArea();
        Rect sprite = SpherePetBounds();
        Point[] positions = Arrange(sprite, area, spheres.Length, orbSize, sphereSpread, sphereOffset);
        for (int index = 0; index < spheres.Length; index++)
        {
            spheres[index].Left = positions[index].X;
            spheres[index].Top = positions[index].Y;
        }
    }

    private static Rect SphereArea(Rect area, double orbSize, double margin)
    {
        double horizontal = Math.Min(margin, Math.Max(0, (area.Width - orbSize) / 2));
        double vertical = Math.Min(margin, Math.Max(0, (area.Height - orbSize) / 2));
        area.Inflate(-horizontal, -vertical);
        return area;
    }

    // Keep the circle centered on the character; only use angles whose spheres fit on screen.
    internal static Point[] Arrange(Rect sprite, Rect area, int count, double orbSize = DefaultOrbSize,
        double spread = 1, double offsetFromPet = DefaultSphereOffset, double? visibleRadius = null)
    {
        if (count == 0) return [];
        double halfOrb = orbSize / 2;
        Point center = new(sprite.Left + sprite.Width / 2, sprite.Top + sprite.Height / 2);
        double gap = MinimumSphereGap + Compatibility.Clamp(spread, 0, 1) * orbSize / 2;
        Rect allowed = SphereArea(area, orbSize, gap);
        allowed = new Rect(allowed.Left + halfOrb, allowed.Top + halfOrb,
            Math.Max(0, allowed.Width - orbSize), Math.Max(0, allowed.Height - orbSize));
        Point nearest = new(Compatibility.Clamp(center.X, allowed.Left, allowed.Right),
            Compatibility.Clamp(center.Y, allowed.Top, allowed.Bottom));
        double minimumRadius = (nearest - center).Length;
        double maximumRadius = new[] { allowed.TopLeft, allowed.TopRight, allowed.BottomLeft, allowed.BottomRight }
            .Max(point => (point - center).Length);
        double spacingRadius = count <= 1 ? 0 : (orbSize + gap) / (2 * Math.Sin(Math.PI / (count - 1) / 2));
        double silhouetteRadius = visibleRadius ?? Math.Sqrt(sprite.Width * sprite.Width + sprite.Height * sprite.Height) / 2;
        double preferredRadius = Math.Max(spacingRadius, Math.Max(0, silhouetteRadius + halfOrb + offsetFromPet));
        if (count == 1 && preferredRadius == 0 && minimumRadius == 0)
            return [center - new Vector(halfOrb, halfOrb)];
        var best = Enumerable.Repeat(nearest - new Vector(halfOrb, halfOrb), count).ToArray();
        double bestCost = double.PositiveInfinity;

        // Include the exact requested radius, then explore circles intersecting the usable screen.
        for (int sample = -1; sample <= 96; sample++)
        {
            double radius = sample < 0 ? Compatibility.Clamp(preferredRadius, minimumRadius, maximumRadius)
                : minimumRadius + (maximumRadius - minimumRadius) * sample / 96;
            if (radius < .000001) continue;
            foreach (var arc in ScreenArcs(center, radius, allowed))
            {
                double span = count <= 1 ? 0 : Math.Min(Math.PI, arc.End - arc.Start);
                double step = count <= 1 ? 0 : span / (count - 1);
                double separation = count <= 1 ? orbSize + gap : 2 * radius * Math.Sin(step / 2);
                double crowding = Math.Max(0, orbSize + gap - separation);
                for (int turn = -1; turn <= 2; turn++)
                {
                    double above = -Math.PI / 2 + turn * 2 * Math.PI;
                    double middle = (arc.Start + arc.End) / 2;
                    double freedom = Math.Max(0, (arc.End - arc.Start - span) / 2);
                    double direction = middle + Compatibility.Clamp(above - middle, -freedom, freedom);
                    double cost = Math.Pow(radius - preferredRadius, 2) * 4
                        + Math.Pow(Math.PI - span, 2) * 200 + Math.Pow(direction - above, 2) * 10
                        + (crowding > .001 ? 1e9 + crowding * crowding * 1000 : 0);
                    if (cost >= bestCost) continue;
                    bestCost = cost;
                    for (int index = 0; index < count; index++)
                    {
                        double angle = direction - span / 2 + index * step;
                        best[index] = new Point(center.X + radius * Math.Cos(angle) - halfOrb,
                            center.Y + radius * Math.Sin(angle) - halfOrb);
                    }
                }
            }
            if (bestCost < .000001) break;
        }
        return best;
    }

    private static List<(double Start, double End)> ScreenArcs(Point center, double radius, Rect allowed)
    {
        double turn = 2 * Math.PI;
        var cuts = new List<double> { 0, turn };
        foreach (double edge in new[] { allowed.Left, allowed.Right })
        {
            double value = (edge - center.X) / radius;
            if (value < -1 || value > 1) continue;
            double angle = Math.Acos(value);
            cuts.Add(angle);
            cuts.Add(turn - angle);
        }
        foreach (double edge in new[] { allowed.Top, allowed.Bottom })
        {
            double value = (edge - center.Y) / radius;
            if (value < -1 || value > 1) continue;
            double angle = Math.Asin(value);
            cuts.Add((angle + turn) % turn);
            cuts.Add((Math.PI - angle + turn) % turn);
        }
        cuts.Sort();
        var arcs = new List<(double Start, double End)>();
        for (int index = 1; index < cuts.Count; index++)
        {
            double start = cuts[index - 1], end = cuts[index];
            if (end - start < .000001) continue;
            double middle = (start + end) / 2;
            if (!allowed.Contains(new Point(center.X + radius * Math.Cos(middle), center.Y + radius * Math.Sin(middle)))) continue;
            if (arcs.Count > 0 && Math.Abs(arcs[arcs.Count - 1].End - start) < .000001)
                arcs[arcs.Count - 1] = (arcs[arcs.Count - 1].Start, end);
            else arcs.Add((start, end));
        }
        if (arcs.Count > 1 && arcs[0].Start < .000001 && Math.Abs(arcs[arcs.Count - 1].End - turn) < .000001)
        {
            arcs[arcs.Count - 1] = (arcs[arcs.Count - 1].Start, arcs[0].End + turn);
            arcs.RemoveAt(0);
        }
        return arcs;
    }

    private static ControlTemplate OrbTemplate(double size)
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.Name = "Fill";
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(size / 2));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        border.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        border.SetResourceReference(Border.BackgroundProperty, "ThemeOrb");
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(content);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        {
            var trigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            trigger.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("ThemeOrbRimFocus"), "Fill"));
            template.Triggers.Add(trigger);
        }
        var focus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
        focus.Setters.Add(new Setter(UIElement.OpacityProperty, .82, "Fill"));
        template.Triggers.Add(focus);
        return template;
    }
}
