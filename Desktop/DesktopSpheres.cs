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

    private Rect sphereAnchor;
    private Rect sphereWorkArea;

    public void SetFavorites(Favorite[] items)
    {
        if (items.SequenceEqual(favorites)) return;
        favorites = items;
        spherePage = 0;
        UpdateSpheres(rebuild: true);
    }

    internal void RefreshSiteIcons() => UpdateSpheres(rebuild: true);

    internal void SetSphereAppearance(double size, double spread, double offset, bool rows)
    {
        if (orbSize == size && sphereSpread == spread && sphereOffset == offset && straightRows == rows) return;
        if (orbSize != size) sphereTemplates.Clear();
        orbSize = size;
        sphereSpread = spread;
        sphereOffset = offset;
        straightRows = rows;
        if (spheresVisible) UpdateSpheres();
    }

    private void ResizeSphere(Window sphere, double diameter)
    {
        sphere.Width = sphere.Height = diameter;
        var button = (Button)sphere.Content;
        button.Width = button.Height = diameter;
        if (!sphereTemplates.TryGetValue(diameter, out var template))
            sphereTemplates[diameter] = template = OrbTemplate(diameter);
        button.Template = template;
        var icon = (Viewbox)button.Content;
        icon.Width = icon.Height = diameter * (((FrameworkElement)icon.Child).Width / DefaultOrbSize);
    }

    private void UpdateSpheres(bool rebuild = false, bool opening = false, int pageDelta = 0)
    {
        if (favorites.Length == 0)
        {
            spheresVisible = false;
            visibilityRevision++;
            foreach (var old in spheres) old.Close();
            spheres = [];
            StopWatchingWhenIdle();
            return;
        }
        // Keep the anchor fixed while paging, including during a pet animation.
        if (opening || !spheresVisible)
        {
            sphereWorkArea = WorkArea();
            sphereAnchor = SpherePetBounds();
            if (double.IsNaN(sphereAnchor.Left) || double.IsNaN(sphereAnchor.Top))
                sphereAnchor = new Rect(sphereWorkArea.TopLeft, sphereAnchor.Size);
        }
        Rect[] Layout(int take) => Arrange(sphereAnchor, sphereWorkArea, take, orbSize, sphereSpread, sphereOffset,
            straightRows: straightRows);
        Rect[] positions = Layout(favorites.Length);
        int size = positions.Length;
        if (size == 0) return;
        int pages = 1 + (favorites.Length - 1) / size;
        int page = (spherePage * spheresPerPage / size + pages + pageDelta) % pages;
        if (size != spheresPerPage || page != spherePage || rebuild)
        {
            spherePage = page;
            spheresPerPage = size;
            visibilityRevision++;
            RebuildSpheres(size, pages);
            opening = true;
        }
        if (spheres.Length < size) positions = Layout(spheres.Length);
        for (int i = 0; i < spheres.Length; i++)
        {
            Window sphere = spheres[i];
            ResizeSphere(sphere, positions[i].Width);
            sphere.Left = positions[i].Left;
            sphere.Top = positions[i].Top;
            if (!opening || !spheresVisible) continue;
            sphere.Topmost = pet.Topmost;
            if (!sphere.IsVisible)
            {
                sphere.Opacity = 0;
                sphere.Owner = pet;
                sphere.Show();
            }
            SetInteractive(sphere, true);
            Animate(sphere, true, i * Math.Min(24, 240 / spheres.Length));
        }
    }

    private void RebuildSpheres(int size, int pages)
    {
        foreach (var old in spheres) old.Close();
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
                if (pages <= 1 || args.Delta == 0) return;
                args.Handled = true;
                UpdateSpheres(pageDelta: args.Delta > 0 ? -1 : 1);
            };
            return FloatingWindow(toggle, orbSize, orbSize, activate: false);
        }).ToArray();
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
        if (quickChat is { IsPresented: true } || favorites.Length == 0) return false;
        if (spheresVisible) return true;
        spheresVisible = true;
        visibilityRevision++;
        UpdateSpheres(opening: true);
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
            Animate(sphere, false, index * Math.Min(12, 120 / spheres.Length), () =>
            {
                if (revision == visibilityRevision) sphere.Hide();
            });
        }
        StopWatchingWhenIdle();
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
