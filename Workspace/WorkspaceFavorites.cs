using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static Sputnik.WorkspaceControls;

namespace Sputnik;

internal sealed class FavoritesScreen(IWorkspaceHost host) : WorkspaceScreen(host)
{
    public override void Show(string id) => ShowFavorites();


    private void ShowFavorites()
    {
        var add = WorkspaceUi.IconButton("Добавить сайт, программу или файл", "M8 2V14 M2 8H14", true);
        add.Click += (_, _) => EditFavorite(null);
        var page = PageFields("Сайты и программы", add, 18);
        var favorites = WorkspaceData()["favorites"] as JsonArray ?? new JsonArray();
        foreach (var item in favorites.OfType<JsonObject>())
        {
            string title = Value(item, "title"), target = Value(item, "target"), kind = Value(item, "kind");
            var favorite = DesktopControls.Favorite.FromSettings(item);
            var outline = new System.Windows.Shapes.Path
            {
                Data = FavoriteIcons.Get(favorite.Icon) ?? FavoriteIcons.Get(kind == "app" ? "cpu" : "globe"),
                Width = 22, Height = 22, Stretch = Stretch.Uniform, StrokeThickness = 1.6,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round
            };
            outline.UseTheme(System.Windows.Shapes.Shape.StrokeProperty, "Accent");
            var icon = new Viewbox { Child = DesktopControls.ReadFavoriteIconFromFolder(favorite, Favicons) ?? outline, Width = 20, Height = 20,
                Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            var caption = Text(title, size: 13.5);
            caption.FontWeight = FontWeights.SemiBold;
            caption.TextWrapping = TextWrapping.NoWrap;
            caption.TextTrimming = TextTrimming.CharacterEllipsis;
            string detail = target;
            if (kind == "site" && Uri.TryCreate(target, UriKind.Absolute, out var address))
                detail = address.Host + (address.AbsolutePath == "/" ? "" : address.AbsolutePath);
            else if (kind == "app") detail = Path.GetFileName(target);
            var addressLabel = Text(detail, "Muted", 12);
            addressLabel.TextWrapping = TextWrapping.NoWrap;
            addressLabel.TextTrimming = TextTrimming.CharacterEllipsis;
            var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            labels.Children.Add(caption);
            labels.Children.Add(addressLabel);
            var content = new DockPanel();
            DockPanel.SetDock(icon, Dock.Left);
            content.Children.Add(icon);
            content.Children.Add(labels);
            content.Margin = new Thickness(6, 3, 2, 3);
            content.ToolTip = target;
            var open = WorkspaceUi.IconButton($"Открыть «{title}»", WorkspaceUi.ExpandIcon);
            open.Click += (_, _) => { try { TargetLauncher.OpenTarget(kind, target); } catch (Exception error) { ShowError(error); } };
            open.Background = Brushes.Transparent;
            open.BorderThickness = new Thickness(0);
            HoverCard.Attach(open, $"Открыть «{title}»");
            open.VerticalAlignment = VerticalAlignment.Center;
            var edit = WorkspaceUi.IconButton($"Изменить «{title}»", "M10 2L14 6 M2 10L10 2 14 6 6 14H2Z");
            edit.Background = Brushes.Transparent;
            edit.BorderThickness = new Thickness(0);
            HoverCard.Attach(edit, $"Изменить «{title}»");
            edit.Margin = new Thickness(2, 0, 5, 0);
            edit.VerticalAlignment = VerticalAlignment.Center;
            edit.Click += (_, _) => EditFavorite(item);
            var row = new DockPanel();
            DockPanel.SetDock(edit, Dock.Right);
            row.Children.Add(edit);
            DockPanel.SetDock(open, Dock.Right);
            row.Children.Add(open);
            row.Children.Add(content);
            var remove = WorkspaceUi.IconButton($"Удалить «{title}»", "M3 4H13 M6 4V2H10V4 M4 4L5 14H11L12 4 M7 7V11 M9 7V11");
            remove.Background = Brushes.Transparent;
            remove.BorderThickness = new Thickness(0);
            remove.VerticalAlignment = VerticalAlignment.Center;
            HoverCard.Attach(remove, $"Удалить «{title}»");
            remove.Click += (_, _) => DeleteFavorite(Value(item, "id"));
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Insert(0, remove);
            var grip = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M2 3V4 M6 3V4 M2 7V8 M6 7V8 M2 11V12 M6 11V12"),
                Width = 8, Height = 14, StrokeThickness = 2, Stretch = Stretch.Uniform,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
            };
            grip.UseTheme(System.Windows.Shapes.Shape.StrokeProperty, "Muted");
            // The whole strip is the handle: a transparent border is hit-testable, a thin stroke alone is not.
            var gripZone = new Border
            {
                Child = grip, Width = 32, Background = Brushes.Transparent, CornerRadius = new CornerRadius(6),
                Margin = new Thickness(2, 2, 0, 2), Cursor = Cursors.SizeAll, ToolTip = "Перетащите, чтобы изменить порядок"
            };
            gripZone.MouseEnter += (_, _) => gripZone.SetResourceReference(Border.BackgroundProperty, "ThemeHover");
            gripZone.MouseLeave += (_, _) => gripZone.Background = Brushes.Transparent;
            DockPanel.SetDock(gripZone, Dock.Left);
            row.Children.Insert(3, gripZone);
            var surface = new Border { Child = row, CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 0, 0, 3), MinHeight = 40,
                BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent, AllowDrop = true };
            surface.UseTheme(Border.BackgroundProperty, "Field");
            AutomationProperties.SetName(surface, $"Источник «{title}»");
            EnableFavoriteDrag(surface, Value(item, "id"));
            page.Children.Add(surface);
        }
        if (favorites.Count == 0) EmptyHint(page, "link", "В избранном пока пусто", "Нажмите «+», чтобы добавить сайт, программу или файл.");
        if (!refreshingFavoriteSiteIcons) _ = RefreshMissingFavoriteSiteIcons();
    }

    internal void RefreshFavoriteList()
    {
        if (Host.CurrentSection == "favorites" && !Host.IsEditing && !draggingFavorite) ShowFavorites();
    }

    private const string FavoriteDragFormat = "Sputnik.FavoriteId";
    private bool draggingFavorite;
    private void EnableFavoriteDrag(Border card, string id)
    {
        Point? start = null;
        card.PreviewMouseLeftButtonDown += (_, e) =>
        {
            for (DependencyObject? source = e.OriginalSource as DependencyObject; source is not null && source != card;
                source = source is Visual ? VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source))
                if (source is System.Windows.Controls.Primitives.ButtonBase) { start = null; return; }
            start = e.GetPosition(card);
        };
        card.PreviewMouseLeftButtonUp += (_, _) => start = null;
        card.MouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed || start is not { } origin) return;
            Point position = e.GetPosition(card);
            if (Math.Abs(position.X - origin.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(position.Y - origin.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            start = null;
            draggingFavorite = true;
            card.Opacity = .55;
            try { DragDrop.DoDragDrop(card, new DataObject(FavoriteDragFormat, id), DragDropEffects.Move); }
            finally { card.Opacity = 1; draggingFavorite = false; RefreshFavoriteList(); }
        };
        void ResetMarker() { card.BorderBrush = Brushes.Transparent; card.BorderThickness = new Thickness(1); }
        card.DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetData(FavoriteDragFormat) is string moving && moving != id ? DragDropEffects.Move : DragDropEffects.None;
            if (e.Effects == DragDropEffects.Move)
            {
                bool after = e.GetPosition(card).Y >= card.ActualHeight / 2;
                card.UseTheme(Border.BorderBrushProperty, "Accent");
                card.BorderThickness = after ? new Thickness(0, 0, 0, 2) : new Thickness(0, 2, 0, 0);
            }
            else ResetMarker();
            e.Handled = true;
        };
        card.DragLeave += (_, _) => ResetMarker();
        card.Drop += (_, e) =>
        {
            bool after = e.GetPosition(card).Y >= card.ActualHeight / 2;
            ResetMarker();
            if (e.Data.GetData(FavoriteDragFormat) is string moving) MoveFavorite(moving, id, after);
            e.Handled = true;
        };
    }

    private void DeleteFavorite(string id)
    {
        UpdateWorkspace(state =>
        {
            var items = Items(state, "favorites");
            var item = items.FirstOrDefault(value => Value(value, "id") == id);
            if (item is not null) items.Remove(item);
        }, true);
        ShowFavorites();
    }

    private void MoveFavorite(string moving, string anchor, bool after)
    {
        if (moving == anchor) return;
        UpdateWorkspace(state =>
        {
            var items = Items(state, "favorites");
            var item = items.FirstOrDefault(value => Value(value, "id") == moving);
            var target = items.FirstOrDefault(value => Value(value, "id") == anchor);
            if (item is null || target is null) return;
            items.Remove(item);
            items.Insert(items.IndexOf(target) + (after ? 1 : 0), item);
        }, true);
        ShowFavorites();
    }

    private void EditFavorite(JsonObject? existing)
    {
        Host.BeginEditor();
        var root = Page(existing is null ? "Добавить в избранное" : "Изменить избранное",
            Button("Назад", () => OpenSection("favorites")), 18);
        var footer = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        var page = new StackPanel();
        root.Children.Add(new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        string group = "FavoriteKind" + Guid.NewGuid().ToString("N");
        RadioButton Kind(string label, string icon)
        {
            var choice = new RadioButton { GroupName = group, Padding = new Thickness(3, 3, 3, 3) };
            choice.SetResourceReference(FrameworkElement.StyleProperty, "SputnikSegment");
            AutomationProperties.SetName(choice, label);
            var glyph = new System.Windows.Shapes.Path { Data = FavoriteIcons.Get(icon), Width = 15, Height = 15,
                Stretch = Stretch.Uniform, StrokeThickness = 1.6, Margin = new Thickness(0, 0, 7, 0),
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
            glyph.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new System.Windows.Data.Binding(nameof(Control.Foreground)) { Source = choice });
            var content = new DockPanel();
            content.Children.Add(glyph);
            content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
            choice.Content = content;
            return choice;
        }
        var siteChoice = Kind("Сайт", "globe");
        var appChoice = Kind("Файл или программа", "cpu");
        bool application = Value(existing, "kind") == "app";
        siteChoice.IsChecked = !application;
        appChoice.IsChecked = application;
        var kinds = new Grid();
        kinds.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        kinds.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        kinds.Children.Add(siteChoice);
        Grid.SetColumn(appChoice, 1);
        kinds.Children.Add(appChoice);
        var switcher = new Border { Child = kinds, CornerRadius = new CornerRadius(9), Padding = new Thickness(3),
            MinHeight = 38, Margin = new Thickness(0, 0, 0, 8) };
        switcher.UseTheme(Border.BackgroundProperty, "Field");
        page.Children.Add(switcher);
        var title = Input("Название", Value(existing, "title"), 80);
        var target = Input("Адрес или путь", Value(existing, "target"));
        title.Height = target.Height = 34;
        Grid WithPlaceholder(TextBox input, string example, out TextBlock hint)
        {
            var placeholder = Text(example, "Muted", 12);
            placeholder.Margin = new Thickness(10, 0, 10, 0);
            placeholder.VerticalAlignment = VerticalAlignment.Center;
            placeholder.TextWrapping = TextWrapping.NoWrap;
            placeholder.TextTrimming = TextTrimming.CharacterEllipsis;
            placeholder.IsHitTestVisible = false;
            WorkspaceUi.SoftenPlaceholder(placeholder);
            void Update() => placeholder.Visibility = input.Text.Length == 0 && !input.IsKeyboardFocused ? Visibility.Visible : Visibility.Collapsed;
            input.TextChanged += (_, _) => Update();
            input.IsKeyboardFocusWithinChanged += (_, _) => Update();
            Update();
            var field = new Grid();
            field.Children.Add(input);
            field.Children.Add(placeholder);
            hint = placeholder;
            return field;
        }
        Field(page, "Название", WithPlaceholder(title, "Как назвать в избранном", out _));
        var targetInput = WithPlaceholder(target, "example.com", out var targetHint);
        var browse = WorkspaceUi.IconButton("Выбрать файл или ярлык", "M1 4V14H15V4H7L5 2H1Z");
        browse.Height = 30;
        browse.Width = 30;
        browse.Margin = new Thickness(6, 0, 0, 0);
        browse.Click += (_, _) =>
        {
            var picker = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Выберите программу, документ или ярлык",
                Filter = "Все файлы (*.*)|*.*|Программы и ярлыки (*.exe;*.lnk;*.url)|*.exe;*.lnk;*.url|Документы (*.docx;*.doc;*.pdf;*.xlsx;*.xls;*.pptx;*.ppt;*.txt;*.rtf)|*.docx;*.doc;*.pdf;*.xlsx;*.xls;*.pptx;*.ppt;*.txt;*.rtf",
                CheckFileExists = true,
                DereferenceLinks = false
            };
            if (picker.ShowDialog(Host.Owner) != true) return;
            string file = picker.FileName;
            target.Text = file;
            if (string.IsNullOrWhiteSpace(title.Text)) title.Text = Path.GetFileNameWithoutExtension(file);
        };
        var address = new DockPanel();
        DockPanel.SetDock(browse, Dock.Right);
        address.Children.Add(browse);
        address.Children.Add(targetInput);
        var addressField = Labeled("Адрес сайта", address);
        var addressLabel = (TextBlock)addressField.Children[0];
        AutomationProperties.SetLabeledBy(target, addressLabel);
        page.Children.Add(addressField);
        const string automaticLabel = "Значок сайта автоматически";
        var icons = new ComboBox { SelectedValuePath = "Tag", MaxDropDownHeight = 270, IsTextSearchEnabled = true, Height = 32 };
        AutomationProperties.SetName(icons, "Значок");
        var iconGrid = new FrameworkElementFactory(typeof(WrapPanel));
        icons.ItemsPanel = new ItemsPanelTemplate(iconGrid);
        var automaticItem = new ComboBoxItem { Content = "Автоматически", Tag = automaticLabel,
            Height = 32, Padding = new Thickness(8, 4, 8, 4) };
        icons.SizeChanged += (_, _) => automaticItem.Width = Math.Max(44, icons.ActualWidth - 24);
        icons.Items.Add(automaticItem);
        foreach (string name in FavoriteIcons.Names)
        {
            var glyph = new System.Windows.Shapes.Path { Data = FavoriteIcons.Get(name), Width = 20, Height = 20,
                Stretch = Stretch.Uniform, StrokeThickness = 1.7, StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
            glyph.UseTheme(System.Windows.Shapes.Shape.StrokeProperty, "Ink");
            var choice = new ComboBoxItem { Content = glyph, Tag = name, Width = 44, Height = 40,
                Padding = new Thickness(8), HorizontalContentAlignment = HorizontalAlignment.Center };
            choice.SetResourceReference(FrameworkElement.StyleProperty, "SputnikIconChoice");
            AutomationProperties.SetName(choice, name);
            TextSearch.SetText(choice, name);
            HoverCard.Attach(choice, name);
            icons.Items.Add(choice);
        }
        icons.SelectedValue = Value(existing, "iconSource") == "library" ? Value(existing, "icon") : automaticLabel;
        if (icons.SelectedIndex < 0) icons.SelectedIndex = 0;
        var monochrome = new CheckBox { Content = "Монохромный", FontSize = 12,
            IsChecked = existing?["monochrome"]?.GetValue<bool>() == true };
        AutomationProperties.SetName(monochrome, "Монохромный");
        var iconHeading = new DockPanel { Margin = new Thickness(0, 3, 0, 5) };
        DockPanel.SetDock(monochrome, Dock.Right);
        iconHeading.Children.Add(monochrome);
        var iconLabel = Text("Значок", "Muted", 12);
        iconLabel.FontWeight = FontWeights.SemiBold;
        iconLabel.VerticalAlignment = VerticalAlignment.Center;
        iconHeading.Children.Add(iconLabel);
        AutomationProperties.SetLabeledBy(icons, iconLabel);
        page.Children.Add(iconHeading);
        var preview = new Border { Width = 54, Height = 54, CornerRadius = new CornerRadius(10),
            Margin = new Thickness(0, 0, 10, 0), BorderThickness = new Thickness(1) };
        preview.UseTheme(Border.BackgroundProperty, "Field");
        preview.UseTheme(Border.BorderBrushProperty, "Line");
        AutomationProperties.SetName(preview, "Предпросмотр значка");
        var iconHint = Text("", "Muted", 11);
        iconHint.Margin = new Thickness(0, 4, 0, 0);
        var iconFields = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        iconFields.Children.Add(icons);
        iconFields.Children.Add(iconHint);
        var iconRow = new DockPanel();
        DockPanel.SetDock(preview, Dock.Left);
        iconRow.Children.Add(preview);
        iconRow.Children.Add(iconFields);
        page.Children.Add(iconRow);
        void UpdatePreview()
        {
            bool site = siteChoice.IsChecked == true;
            string selected = icons.SelectedValue as string ?? automaticLabel;
            bool automatic = selected == automaticLabel;
            var glyph = new System.Windows.Shapes.Path { Data = FavoriteIcons.Get(automatic ? site ? "globe" : "cpu" : selected),
                Width = 26, Height = 26, Stretch = Stretch.Uniform, StrokeThickness = 1.5,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
            glyph.UseTheme(System.Windows.Shapes.Shape.StrokeProperty, "Accent");
            var cached = automatic && (!site || target.Text.Trim() == Value(existing, "target"))
                ? DesktopControls.ReadFavoriteIconFromFolder(new DesktopControls.Favorite(site ? "site" : "app", "", target.Text.Trim(),
                    site ? "globe" : "cpu", Value(existing, "siteIcon"), monochrome.IsChecked == true)
                    { IconSource = site ? "site" : "app" }, Favicons) : null;
            preview.Child = cached ?? glyph;
            if (!automatic) iconHint.Text = "Значок из библиотеки";
            else if (site) iconHint.Text = "Загрузится с сайта после сохранения";
            else if (cached is not null) iconHint.Text = monochrome.IsChecked == true ? "Монохромный значок файла" : "Значок выбранного файла";
            else iconHint.Text = TargetLauncher.IsFileTarget(target.Text.Trim()) ? "Значок недоступен — используется стандартный" : "Выберите файл, программу или ярлык";
        }
        void UpdateKind()
        {
            bool site = siteChoice.IsChecked == true;
            browse.Visibility = site ? Visibility.Collapsed : Visibility.Visible;
            addressLabel.Text = site ? "Адрес сайта" : "Путь к файлу или программе";
            targetHint.Text = site ? "example.com" : @"C:\Документы\Отчёт.docx";
            automaticItem.Content = site ? "Автоматически" : "Значок файла";
            AutomationProperties.SetName(automaticItem, site ? "Значок сайта автоматически" : "Значок файла");
            UpdatePreview();
        }
        siteChoice.Checked += (_, _) => UpdateKind();
        appChoice.Checked += (_, _) => UpdateKind();
        icons.SelectionChanged += (_, _) => UpdatePreview();
        monochrome.Checked += (_, _) => UpdatePreview();
        monochrome.Unchecked += (_, _) => UpdatePreview();
        target.TextChanged += (_, _) => UpdatePreview();
        UpdateKind();
        var status = Status(11);
        Compatibility.SetLiveRegion(status, assertive: true);
        footer.Children.Add(status);
        title.TextChanged += (_, _) => status.Text = "";
        target.TextChanged += (_, _) => status.Text = "";
        siteChoice.Checked += (_, _) => status.Text = "";
        appChoice.Checked += (_, _) => status.Text = "";
        string id = Value(existing, "id", Guid.NewGuid().ToString());
        var save = Button("Сохранить", () =>
        {
            string label = title.Text.Trim(), value = target.Text.Trim();
            if (label.Length == 0 || value.Length == 0)
            {
                status.Text = "Укажите название и адрес.";
                (label.Length == 0 ? title : target).Focus();
                return;
            }
            bool site = siteChoice.IsChecked == true;
            if (site)
            {
                value = TargetLauncher.WebsiteAddress(value);
                if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || string.IsNullOrEmpty(uri.Host))
                {
                    status.Text = "Укажите адрес сайта, например example.com.";
                    target.Focus();
                    return;
                }
            }
            else if (!TargetLauncher.IsFileTarget(value))
            {
                status.Text = "Выберите существующий файл, программу или ярлык.";
                target.Focus();
                return;
            }
            string selected = icons.SelectedValue as string ?? automaticLabel;
            bool automatic = selected == automaticLabel;
            var favorite = new JsonObject
            {
                ["id"] = id, ["kind"] = site ? "site" : "app", ["title"] = label, ["target"] = value,
                ["icon"] = selected == automaticLabel ? site ? "globe" : "cpu" : selected,
                ["iconSource"] = automatic ? site ? "site" : "app" : "library", ["monochrome"] = monochrome.IsChecked == true
            };
            if (automatic && site && Value(existing, "target") == value && SiteIcons.IsCachedName(Value(existing, "siteIcon")))
                favorite["siteIcon"] = Value(existing, "siteIcon");
            UpdateWorkspace(state =>
            {
                var items = Items(state, "favorites");
                var previous = items.FirstOrDefault(item => Value(item, "id") == id);
                if (previous is null) items.Add(favorite); else items[items.IndexOf(previous)] = favorite;
            }, true);
            OpenSection("favorites");
        }, true);
        save.Height = 30;
        save.IsDefault = true;
        AutomationProperties.SetName(save, "Сохранить");
        var actions = new Grid();
        actions.ColumnDefinitions.Add(new ColumnDefinition());
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actions.Children.Add(save);
        var secondary = existing is null ? Button("Отмена", () => OpenSection("favorites")) : Button("Удалить", () =>
        {
            UpdateWorkspace(state => { var items = Items(state, "favorites"); items.Remove(items.FirstOrDefault(item => Value(item, "id") == id)); }, true);
            OpenSection("favorites");
        });
        secondary.Height = 30;
        secondary.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(secondary, 1);
        actions.Children.Add(secondary);
        footer.Children.Add(actions);
    }

    private bool refreshingFavoriteSiteIcons;
    private async Task RefreshMissingFavoriteSiteIcons()
    {
        refreshingFavoriteSiteIcons = true;
        try
        {
            var pending = (WorkspaceData()["favorites"] as JsonArray ?? new()).OfType<JsonObject>()
                .Where(item => SiteIcons.UsesAutomaticIcon(item) &&
                    (!SiteIcons.IsCachedName(Value(item, "siteIcon")) || !File.Exists(Path.Combine(Favicons, Value(item, "siteIcon")))))
                .Select(item => (Id: Value(item, "id"), Target: Value(item, "target"))).ToArray();
            foreach (var item in pending) await AddFavoriteSiteIcon(item.Id, item.Target);
        }
        finally { refreshingFavoriteSiteIcons = false; }
    }

    private async Task AddFavoriteSiteIcon(string id, string address)
    {
        try
        {
            if (!await new SiteIcons(Favicons).UpdateFavorite(DataDirectory, id, address)) return;
            Desktop?.RefreshPet();
            RefreshFavoriteList();
        }
        catch (Exception error) when (error is IOException or System.Net.Http.HttpRequestException or InvalidOperationException or JsonException)
        {
            App.WriteDiagnostic("favorite-icon", error.GetType().Name);
        }
    }
}
