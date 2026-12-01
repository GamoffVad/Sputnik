using System.IO;
using System.Globalization;
using System.Windows.Data;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace Sputnik;

internal sealed class StickyNoteWindow : Window
{
    internal const string PetPortraitMaskKey = "NotePetPortraitMask";
    internal const double MinimumWidth = 280, MinimumHeight = 166;
    private const string PinIcon = "M7 3H15L13 6V10L16 13H6L9 10V6Z M11 13V18";
    private readonly RichTextBox editor = new();
    internal NotePaperMargin PaperMargin { get; } = new();
    private readonly TextBlock placeholder;
    private double noteFontSize = 13;
    private NoteTextGrid? textGrid;
    private readonly DispatcherTimer autosave = new() { Interval = TimeSpan.FromMilliseconds(280) };
    private readonly Action<StickyNoteContent.BlockData[]> save;
    private bool dirty, deleted;
    private Action? requestDeletion;
    internal void RequestDeletion() => requestDeletion?.Invoke();

    private static readonly (string Id, string Name, PetTheme Theme)[] Colors =
    [
        ("yellow", "Жёлтый", new("#F6CC67", "#FFF2C5", "#FFE6A3")),
        ("pink", "Розовый", new("#F19ABD", "#FDE1EB", "#F9CDE0")),
        ("green", "Зелёный", new("#A9CF85", "#E9F3D7", "#DBEBC1")),
        ("blue", "Голубой", new("#8DC9EB", "#E1F2FE", "#CEE8FA")),
        ("purple", "Сиреневый", new("#C7A8EC", "#F0E6FD", "#E6D7FC")),
    ];

    internal static string NextColor(string? previous)
    {
        int index = Array.FindIndex(Colors, preset => preset.Id == previous);
        return Colors[(index + 1) % Colors.Length].Id;
    }

    public StickyNoteWindow(StickyNoteContent.BlockData[] content, Action create, Action<StickyNoteContent.BlockData[]> save, Action delete,
        string? color, Action<string?> saveColor, bool pinned, Action<bool> savePin, Func<NoteSharing.Channel[]> channels, Action sharingSettings, Action? remind = null,
        bool ruled = true, Action<bool>? saveRuled = null, Action? arrange = null, double fontSize = 13, Action<double>? saveFontSize = null, IEnumerable<Window>? peers = null)
    {
        this.save = save;
        Title = "Заметка Спутника";
        Width = 312;
        Height = 272;
        MinWidth = MinimumWidth;
        MinHeight = MinimumHeight;
        WindowStyle = WindowStyle.None;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = pinned;
        this.UseTheme(FontFamilyProperty, "Font");
        var layout = new DockPanel();
        var frame = new Border { Child = layout, BorderThickness = new Thickness(1) };
        frame.UseTheme(Border.BackgroundProperty, "Surface");
        frame.UseTheme(Border.BorderBrushProperty, "Edge");
        Content = frame;
        void ApplyColor()
        {
            Resources.Clear();
            if (Colors.FirstOrDefault(preset => preset.Id == color).Theme is { } theme)
                ThemePalette.Fill(Resources, theme);
            else WindowMaterial.Refresh();
        }
        ApplyColor();
        RoundedWindow.Apply(this, frame, useWindowMaterial: false);
        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var headerFrame = new Border { Child = header, Height = 30, Padding = new Thickness(6, 0, 6, 0),
            BorderThickness = new Thickness(0, 0, 0, 1) };
        headerFrame.UseTheme(Border.BackgroundProperty, "Field");
        headerFrame.UseTheme(Border.BorderBrushProperty, "Edge");
        DockPanel.SetDock(headerFrame, Dock.Top);
        layout.Children.Add(headerFrame);
        header.MouseLeftButtonDown += (_, e) => { if (!e.Handled) DragMove(); };
        var add = Button(Glyph("M8 3V13 M3 8H13", "Ink"), "Новая заметка", create, 26, header: true);
        add.Margin = new Thickness(0, 0, 6, 0);
        header.Children.Add(add);
        var headerActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(headerActions, 2);
        header.Children.Add(headerActions);
        var close = Button(Glyph("M4 4L12 12 M12 4L4 12"), "Скрыть заметку", Close, 26, header: true);
        Action requestDelete = () => { };
        var remove = Button(Glyph("M3 5H17 M7 5V3H13V5 M5 5L6 17H14L15 5 M8 8V14 M12 8V14"),
            "Удалить заметку", () => requestDelete(), 26, header: true);
        remove.ToolTip = "Удалить заметку навсегда";
        var more = Button(Glyph("M3 7.3A.7 .7 0 1 0 3 8.7A.7 .7 0 1 0 3 7.3 M8 7.3A.7 .7 0 1 0 8 8.7A.7 .7 0 1 0 8 7.3 M13 7.3A.7 .7 0 1 0 13 8.7A.7 .7 0 1 0 13 7.3"), "Действия с заметкой", () => { }, 26, header: true);
        var share = Button(Glyph("M6 10L13 5 M6 11L13 16 M5 8A2 2 0 1 0 5 12A2 2 0 1 0 5 8 M15 2A2 2 0 1 0 15 6A2 2 0 1 0 15 2 M15 14A2 2 0 1 0 15 18A2 2 0 1 0 15 14"), "Поделиться заметкой", () => { }, 26, header: true);
        var pin = Button(Glyph(PinIcon), "Закрепить поверх окон", () => { }, 26, header: true);
        var pinBadge = new Border { Child = pin, CornerRadius = new CornerRadius(6) };
        headerActions.Children.Add(pinBadge);
        headerActions.Children.Add(share);
        headerActions.Children.Add(more);
        var separator = new Border { Width = 1, Height = 12, Margin = new Thickness(3, 0, 3, 0) };
        separator.UseTheme(Border.BackgroundProperty, "Line");
        headerActions.Children.Add(separator);
        headerActions.Children.Add(remove);
        headerActions.Children.Add(close);
        void UpdatePin()
        {
            if (Topmost) pinBadge.UseTheme(Border.BackgroundProperty, "Accent");
            else pinBadge.Background = Brushes.Transparent;
            pin.Content = Glyph(PinIcon, Topmost ? "AccentInk" : "Ink");
            ((FrameworkElement)pin.Content).Width = ((FrameworkElement)pin.Content).Height = 12;
            string action = Topmost ? "Снять закрепление" : "Закрепить поверх окон";
            pin.ToolTip = action;
            AutomationProperties.SetName(pin, action);
        }
        pin.Click += (_, _) =>
        {
            Topmost = !Topmost;
            UpdatePin();
            Activate();
            savePin(Topmost);
        };
        UpdatePin();
        var heading = new TextBlock { Text = "Заметка", FontSize = 11.5, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap, Margin = new Thickness(0, 0, 8, 0), ToolTip = "Перетащите для выравнивания. Alt — свободное перемещение" };
        heading.UseTheme(TextBlock.ForegroundProperty, "Ink");
        Grid.SetColumn(heading, 1);
        header.Children.Add(heading);

        var menuPanel = new StackPanel();
        var menuFrame = new Border { Child = menuPanel, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(3) };
        menuFrame.UseTheme(Border.BackgroundProperty, "Surface");
        menuFrame.UseTheme(Border.BorderBrushProperty, "Edge");
        var menu = new Popup
        {
            PlacementTarget = more, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true,
            Child = menuFrame,
        };
        DockPanel.SetDock(menu, Dock.Top);
        layout.Children.Add(menu);
        more.Click += (_, _) => { menu.IsOpen = !menu.IsOpen; if (menu.IsOpen) ((Panel)menuPanel.Children[0]).Children[0].Focus(); };
        var colorRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 1, 2, 2) };
        var colorButtons = new List<(Button Button, string? Id)>();
        void AddColor(string? id, string label, string? accent)
        {
            var circle = new Border { Width = 15, Height = 15, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1) };
            circle.UseTheme(Border.BorderBrushProperty, "Edge");
            if (accent is null) circle.UseTheme(Border.BackgroundProperty, "Accent");
            else circle.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(accent));
            var mark = new TextBlock { Text = "✓", FontSize = 9.5, Foreground = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center };
            circle.Child = mark;
            var choice = Button(circle, label, () => { color = id; ApplyColor(); saveColor(id); menu.IsOpen = false; }, 23);
            choice.Height = 24;
            colorButtons.Add((choice, id));
            colorRow.Children.Add(choice);
        }
        AddColor(null, "По теме питомца", null);
        foreach (var preset in Colors) AddColor(preset.Id, preset.Name, preset.Theme.Accent);
        menu.Opened += (_, _) =>
        {
            foreach (var option in colorButtons)
                ((Border)option.Button.Content).Child.Visibility = color == option.Id ? Visibility.Visible : Visibility.Hidden;
        };
        menuPanel.Children.Add(colorRow);
        var ruling = new CheckBox { Content = "Тетрадные линии", IsChecked = ruled,
            Margin = new Thickness(6, 4, 6, 5), FontSize = 12.5, ToolTip = "Показывать линии, как в тетради" };
        AutomationProperties.SetName(ruling, "Тетрадные линии");
        menuPanel.Children.Add(ruling);
        var actions = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
        if (arrange is not null) actions.Children.Add(Button("Упорядочить заметки", "Упорядочить заметки", () => { menu.IsOpen = false; arrange(); }, 168));
        if (remind is not null) actions.Children.Add(Button("Напомнить", "Напомнить о заметке", () => { menu.IsOpen = false; remind(); }, 168));
        actions.Children.Add(Button("Удалить заметку", "Удалить заметку", () => requestDelete(), 168));
        menuPanel.Children.Add(actions);
        var sharePanel = new StackPanel();
        var shareFrame = new Border { Child = sharePanel, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(3) };
        shareFrame.UseTheme(Border.BackgroundProperty, "Surface");
        shareFrame.UseTheme(Border.BorderBrushProperty, "Edge");
        var shareMenu = new Popup { PlacementTarget = share, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, Child = shareFrame };
        DockPanel.SetDock(shareMenu, Dock.Top);
        layout.Children.Add(shareMenu);
        var deletePanel = new StackPanel { Width = 214 };
        var deleteTitle = new TextBlock { Text = "Удалить заметку навсегда?", FontSize = 12.5,
            FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        deleteTitle.UseTheme(TextBlock.ForegroundProperty, "Ink");
        deletePanel.Children.Add(deleteTitle);
        var deleteHint = new TextBlock { Text = "Текст и изображения будут удалены.", FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 6) };
        deleteHint.UseTheme(TextBlock.ForegroundProperty, "Muted");
        deletePanel.Children.Add(deleteHint);
        var deleteError = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        deleteError.UseTheme(TextBlock.ForegroundProperty, "Ink");
        AutomationProperties.SetLiveSetting(deleteError, AutomationLiveSetting.Assertive);
        deletePanel.Children.Add(deleteError);
        var deleteFrame = new Border { Child = deletePanel, CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1), Padding = new Thickness(8) };
        deleteFrame.UseTheme(Border.BackgroundProperty, "Surface");
        deleteFrame.UseTheme(Border.BorderBrushProperty, "Edge");
        var deleteMenu = new Popup { PlacementTarget = remove, Placement = PlacementMode.Bottom,
            StaysOpen = false, AllowsTransparency = true, Child = deleteFrame };
        DockPanel.SetDock(deleteMenu, Dock.Top);
        layout.Children.Add(deleteMenu);
        var deleteActions = new StackPanel { Orientation = Orientation.Horizontal };
        var cancelDelete = Button("Отмена", "Отмена", () => { deleteMenu.IsOpen = false; editor.Focus(); }, 76);
        deleteActions.Children.Add(cancelDelete);
        var confirmDelete = Button("Удалить навсегда", "Удалить навсегда", () =>
        {
            if (deleted) return;
            try { delete(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                deleteError.Text = "Не удалось удалить заметку. " + error.Message;
                deleteError.Visibility = Visibility.Visible;
                return;
            }
            deleted = true;
            dirty = false;
            autosave.Stop();
            deleteMenu.IsOpen = false;
            Close();
        }, 132);
        confirmDelete.Margin = new Thickness(6, 0, 0, 0);
        confirmDelete.FontWeight = FontWeights.SemiBold;
        deleteActions.Children.Add(confirmDelete);
        deletePanel.Children.Add(deleteActions);
        requestDelete = () =>
        {
            menu.IsOpen = shareMenu.IsOpen = false;
            deleteError.Text = "";
            deleteError.Visibility = Visibility.Collapsed;
            deleteMenu.IsOpen = true;
            cancelDelete.Focus();
        };
        requestDeletion = requestDelete;
        deletePanel.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            deleteMenu.IsOpen = false;
            remove.Focus();
            e.Handled = true;
        };
        share.Click += (_, _) =>
        {
            if (shareMenu.IsOpen) { shareMenu.IsOpen = false; return; }
            menu.IsOpen = false;
            deleteMenu.IsOpen = false;
            var configured = channels();
            var message = new NoteShareMessage(editor.Document);
            int page = 0;
            void DrawChannels()
            {
                sharePanel.Children.Clear();
                if (message.HasFormatting && configured.Length > 0)
                {
                    var hint = new TextBlock { Text = "Выберите канал, затем вставьте текст с оформлением в сообщение (Ctrl+V).",
                        Width = 146, Margin = new Thickness(4, 2, 4, 5), TextWrapping = TextWrapping.Wrap, FontSize = 11 };
                    hint.UseTheme(TextBlock.ForegroundProperty, "Muted");
                    sharePanel.Children.Add(hint);
                }
                foreach (var channel in configured.Skip(page * 4).Take(4))
                {
                    string label = channel.Template.StartsWith("https://web.max.ru/:share?", StringComparison.Ordinal)
                        ? channel.Name + " (в браузере)" : channel.Name;
                    sharePanel.Children.Add(Button(label, label, () =>
                    {
                        shareMenu.IsOpen = false;
                        try { NoteSharing.Open(channel, message); }
                        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception or UriFormatException)
                        { MessageBox.Show(this, error.Message, "Поделиться заметкой"); }
                    }, 150));
                }
                if (configured.Length > 4)
                {
                    var next = Button("Следующие каналы", "Следующие каналы", () =>
                    {
                        page = (page + 1) % ((configured.Length + 3) / 4);
                        DrawChannels();
                    }, 150);
                    sharePanel.Children.Add(next);
                }
                sharePanel.Children.Add(Button("Настроить каналы", "Настроить каналы", () =>
                {
                    shareMenu.IsOpen = false;
                    sharingSettings();
                }, 150));
            }
            DrawChannels();
            shareMenu.IsOpen = true;
            sharePanel.Children.OfType<Button>().First().Focus();
        };
        sharePanel.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { shareMenu.IsOpen = false; share.Focus(); e.Handled = true; } };
        menuPanel.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { menu.IsOpen = false; more.Focus(); e.Handled = true; } };

        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 1, 4, 1) };
        var footerLayout = new DockPanel();
        var grip = new Thumb { Width = 21, Height = 21, VerticalAlignment = VerticalAlignment.Bottom, Cursor = Cursors.SizeNWSE, ToolTip = "Изменить размер", Focusable = true };
        AutomationProperties.SetName(grip, "Изменить размер заметки");
        var gripShape = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));
        gripShape.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M3 15L15 3 M8 15L15 8"));
        gripShape.SetValue(Shape.StrokeThicknessProperty, 1.2);
        gripShape.SetResourceReference(Shape.StrokeProperty, "ThemeMuted");
        grip.Template = new ControlTemplate(typeof(Thumb)) { VisualTree = gripShape };
        void Resize(double dx, double dy)
        {
            Width = Compatibility.Clamp(Width + dx, MinWidth, Math.Max(MinWidth, SystemParameters.VirtualScreenWidth));
            Height = Compatibility.Clamp(Height + dy, MinHeight, Math.Max(MinHeight, SystemParameters.VirtualScreenHeight));
        }
        NoteSnapping.Attach(this, peers ?? [], grip);
        grip.KeyDown += (_, e) =>
        {
            var delta = e.Key switch { Key.Left => (-10, 0), Key.Right => (10, 0), Key.Up => (0, -10), Key.Down => (0, 10), _ => (0, 0) };
            if (delta == (0, 0)) return;
            Resize(delta.Item1, delta.Item2);
            e.Handled = true;
        };
        DockPanel.SetDock(grip, Dock.Right);
        footerLayout.Children.Add(grip);
        footerLayout.Children.Add(toolbar);
        var footer = new Border { Child = footerLayout, BorderThickness = new Thickness(0, 1, 0, 0) };
        footer.UseTheme(Border.BorderBrushProperty, "Edge");
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);
        editor.Padding = new Thickness(7, 14, 14, 10);
        editor.Background = Brushes.Transparent;
        editor.BorderThickness = new Thickness(0);
        fontSize = Compatibility.Clamp(fontSize, 10, 32);
        editor.FontSize = fontSize;
        editor.IsDocumentEnabled = true;
        editor.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
        editor.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        editor.UseTheme(Control.ForegroundProperty, "Ink");
        editor.UseTheme(TextBoxBase.CaretBrushProperty, "Accent");
        AutomationProperties.SetName(editor, "Текст заметки");
        editor.Document.PagePadding = new Thickness(0);
        editor.Document.Blocks.Clear();
        StickyNoteContent.Write(editor.Document.Blocks, content, Check);
        if (editor.Document.Blocks.Count == 0) editor.Document.Blocks.Add(new Paragraph());
        var body = new Grid();
        var watermark = new Rectangle
        {
            Width = 112, Height = 112, Margin = new Thickness(10),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Opacity = .18, IsHitTestVisible = false, Focusable = false,
        };
        watermark.UseTheme(Shape.FillProperty, "Accent");
        watermark.SetResourceReference(UIElement.OpacityMaskProperty, PetPortraitMaskKey);
        RenderOptions.SetBitmapScalingMode(watermark, BitmapScalingMode.HighQuality);
        body.Children.Add(watermark);
        var paper = new NoteRuling(editor) { IsHitTestVisible = false, Visibility = ruled ? Visibility.Visible : Visibility.Collapsed };
        paper.UseTheme(NoteRuling.InkProperty, "Ink");
        body.Children.Add(paper);
        body.Children.Add(editor);
        placeholder = new TextBlock { Text = "Напишите заметку…", FontSize = 13,
            Margin = new Thickness(editor.Padding.Left, 12, 0, 0), IsHitTestVisible = false, Opacity = 0.35 };
        placeholder.UseTheme(TextBlock.ForegroundProperty, "Muted");
        body.Children.Add(placeholder);
        var sheet = new DockPanel();
        DockPanel.SetDock(PaperMargin, Dock.Left);
        sheet.Children.Add(PaperMargin);
        sheet.Children.Add(body);
        layout.Children.Add(sheet);
        textGrid = new NoteTextGrid(editor);
        bool? appliedRuling = null;
        void SetRuling(bool enabled)
        {
            ruled = enabled;
            double step = enabled ? NoteRuling.LineSpacing : 0;
            if (appliedRuling == enabled && paper.Step == step) return;
            appliedRuling = enabled;
            paper.Step = step;
            paper.InvalidateVisual();
            paper.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
            // WPF seals styles once used; create a fresh paragraph style.
            var paragraphStyle = new Style(typeof(Paragraph));
            paragraphStyle.Setters.Add(new Setter(Paragraph.MarginProperty, enabled ? new Thickness(0) : new Thickness(0, 0, 0, 3)));
            if (enabled)
            {
                paragraphStyle.Setters.Add(new Setter(Block.LineHeightProperty, step));
                paragraphStyle.Setters.Add(new Setter(Block.LineStackingStrategyProperty, LineStackingStrategy.BlockLineHeight));
                var runStyle = new Style(typeof(Run));
                runStyle.Setters.Add(new Setter(Inline.BaselineAlignmentProperty, BaselineAlignment.Baseline));
                editor.Resources[typeof(Run)] = runStyle;
            }
            else editor.Resources.Remove(typeof(Run));
            editor.Resources[typeof(Paragraph)] = paragraphStyle;
            var inlineStyle = new Style(typeof(InlineUIContainer));
            inlineStyle.Setters.Add(new Setter(Inline.BaselineAlignmentProperty,
                enabled ? BaselineAlignment.TextTop : BaselineAlignment.Center));
            editor.Resources[typeof(InlineUIContainer)] = inlineStyle;
            if (enabled)
            {
                var imageStyle = new Style(typeof(Image));
                var margin = new MultiBinding { Converter = new RuledImageMargin(step) };
                margin.Bindings.Add(new Binding(nameof(Height)) { RelativeSource = RelativeSource.Self });
                margin.Bindings.Add(new Binding(nameof(ActualHeight)) { RelativeSource = RelativeSource.Self });
                imageStyle.Setters.Add(new Setter(MarginProperty, margin));
                editor.Resources[typeof(Image)] = imageStyle;
            }
            else editor.Resources.Remove(typeof(Image));
            textGrid.SetEnabled(enabled);
        }
        editor.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) =>
        {
            paper.ScrollOffset = e.VerticalOffset;
            paper.InvalidateVisual();
        }));
        ruling.Click += (_, _) =>
        {
            bool enabled = ruling.IsChecked == true;
            try { saveRuled?.Invoke(enabled); }
            catch { ruling.IsChecked = !enabled; throw; }
            SetRuling(enabled);
            editor.Focus();
        };

        AddTool("B", "Полужирный (Ctrl+B)", () => EditingCommands.ToggleBold.Execute(null, editor), FontWeights.Bold);
        AddTool("I", "Курсив (Ctrl+I)", () => EditingCommands.ToggleItalic.Execute(null, editor), italic: true);
        AddTool("U̲", "Подчёркивание (Ctrl+U)", () => EditingCommands.ToggleUnderline.Execute(null, editor));
        AddTool("a̶b̶", "Зачёркивание", Strike);
        AddTool(Glyph("M3 5H4 M3 10H4 M3 15H4 M7 5H18 M7 10H18 M7 15H18"), "Маркированный список", () => EditingCommands.ToggleBullets.Execute(null, editor));
        AddTool(Glyph("M3 3H17V17H3Z M6 10L9 13 14 7"), "Чек-лист", ToggleCheck);
        AddTool(Glyph("M2 3H18V17H2Z M3 14L8 9 12 13 15 10 18 13 M13 6H14"), "Вставить изображение", InsertImage);

        var sizeButton = Button(Glyph("M2 17L6 6L10 17 M3.6 13H8.4 M12 17L15 10L18 17 M13.2 15H16.8"), "Размер шрифта", () => { }, 30);
        var sizeSlider = new Slider { Minimum = 11, Maximum = 28, Value = fontSize, Width = 140, TickFrequency = 1,
            IsSnapToTickEnabled = true, Margin = new Thickness(6, 4, 6, 4), ToolTip = "Размер шрифта" };
        AutomationProperties.SetName(sizeSlider, "Размер шрифта");
        var sizeLabel = new TextBlock { Width = 24, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
        sizeLabel.UseTheme(TextBlock.ForegroundProperty, "Muted");
        var sizePanel = new StackPanel { Orientation = Orientation.Horizontal };
        sizePanel.Children.Add(sizeSlider);
        sizePanel.Children.Add(sizeLabel);
        var sizeFrame = new Border { Child = sizePanel, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(6, 4, 8, 4) };
        sizeFrame.UseTheme(Border.BackgroundProperty, "Surface");
        sizeFrame.UseTheme(Border.BorderBrushProperty, "Edge");
        var sizeMenu = new Popup { PlacementTarget = sizeButton, Placement = PlacementMode.Top, StaysOpen = false, AllowsTransparency = true, Child = sizeFrame };
        DockPanel.SetDock(sizeMenu, Dock.Top);
        layout.Children.Add(sizeMenu);
        double savedSize = fontSize;
        void ApplySize(double size, bool wholeNote = false)
        {
            fontSize = noteFontSize = size;
            editor.FontSize = size;
            if (wholeNote)
            {
                // Clear only size overrides; retain bold, lists, links and other formatting.
                for (TextPointer? point = editor.Document.ContentStart; point is not null;
                    point = point.GetNextContextPosition(LogicalDirection.Forward))
                    if (point.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.ElementStart &&
                        point.GetAdjacentElement(LogicalDirection.Forward) is TextElement element)
                        element.ClearValue(TextElement.FontSizeProperty);
            }
            editor.Document.FontSize = size;
            ScaleBlocks();
            placeholder.FontSize = size;
            placeholder.Margin = new Thickness(editor.Padding.Left,
                editor.Padding.Top + NoteTextGrid.Baseline - size * editor.FontFamily.Baseline, 0, 0);
            sizeLabel.Text = size.ToString("0");
            SetRuling(ruled);
            textGrid.Refresh();
        }
        ApplySize(fontSize);
        bool syncing = false;
        // With a selection the slider resizes only that text (also inside table cells); without one it resizes the whole note.
        sizeSlider.ValueChanged += (_, e) =>
        {
            if (syncing) return;
            if (editor.Selection.IsEmpty) { ApplySize(e.NewValue, wholeNote: true); Changed(); return; }
            editor.Selection.ApplyPropertyValue(TextElement.FontSizeProperty, e.NewValue);
            sizeLabel.Text = e.NewValue.ToString("0");
            Changed();
        };
        sizeButton.Click += (_, _) =>
        {
            if (!sizeMenu.IsOpen)
            {
                syncing = true;
                double shown = !editor.Selection.IsEmpty && editor.Selection.GetPropertyValue(TextElement.FontSizeProperty) is double current
                    ? current : noteFontSize;
                sizeSlider.Value = Compatibility.Clamp(Math.Round(shown), 11, 28);
                sizeLabel.Text = sizeSlider.Value.ToString("0");
                syncing = false;
            }
            sizeMenu.IsOpen = !sizeMenu.IsOpen;
        };
        sizeMenu.Closed += (_, _) =>
        {
            editor.Focus();
            if (fontSize == savedSize) return;
            savedSize = fontSize;
            saveFontSize?.Invoke(fontSize);
        };
        sizePanel.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { sizeMenu.IsOpen = false; e.Handled = true; } };
        toolbar.Children.Add(sizeButton);

        void AddTool(object symbol, string name, Action command, FontWeight? weight = null, bool italic = false)
        {
            var tool = Button(symbol, name, () => { editor.Focus(); command(); }, 30);
            tool.FontWeight = weight ?? FontWeights.Medium;
            tool.FontStyle = italic ? FontStyles.Italic : FontStyles.Normal;
            toolbar.Children.Add(tool);
        }

        RefreshPlaceholder();
        editor.TextChanged += (_, _) => { Changed(); textGrid.Schedule(); };
        editor.PreviewKeyDown += EditorKey;
        DataObject.AddPastingHandler(editor, OnPaste);
        editor.SelectionChanged += (_, _) => UpdateImageHandles();
        editor.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is not Image image) return;
            Inline? container = image.Parent switch
            {
                BlockUIContainer { Parent: Floater floater } => floater,
                InlineUIContainer inline => inline,
                _ => null,
            };
            if (container is null) return;
            editor.Selection.Select(container.ElementStart, container.ElementEnd);
            editor.Focus();
            e.Handled = true;
        };
        autosave.Tick += (_, _) => Flush();
        Loaded += (_, _) => editor.Focus();
        Closing += (_, _) => { menu.IsOpen = shareMenu.IsOpen = deleteMenu.IsOpen = sizeMenu.IsOpen = false; Flush(); };
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == FontFamilyProperty) textGrid?.Schedule();
    }

    private readonly List<(AdornerLayer Layer, ImageResizeAdorner Adorner)> imageHandles = [];

    private void UpdateImageHandles()
    {
        foreach (var (layer, adorner) in imageHandles) layer.Remove(adorner);
        imageHandles.Clear();
        foreach (var image in ImagesInSelection().Take(4))
        {
            if (AdornerLayer.GetAdornerLayer(image) is not { } layer) continue;
            var adorner = new ImageResizeAdorner(image, Changed, () => editor.ActualWidth - editor.Padding.Left - editor.Padding.Right - 2);
            layer.Add(adorner);
            imageHandles.Add((layer, adorner));
        }
    }

    private IEnumerable<Image> ImagesInSelection()
    {
        var selection = editor.Selection;
        if (selection.IsEmpty) yield break;
        for (TextPointer? point = selection.Start; point is not null && point.CompareTo(selection.End) < 0;
            point = point.GetNextContextPosition(LogicalDirection.Forward))
        {
            if (point.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.EmbeddedElement &&
                point.GetAdjacentElement(LogicalDirection.Forward) is Image image)
                yield return image;
        }
    }

    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff"];

    // A copied picture (screenshot, "copy image" in a browser) or a copied image file.
    private static BitmapSource? ClipboardImage(IDataObject data)
    {
        try
        {
            if (data.GetDataPresent("PNG") && data.GetData("PNG") is Stream png)
                return BitmapFrame.Create(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            if (data.GetDataPresent(DataFormats.Bitmap) && data.GetData(DataFormats.Bitmap) is BitmapSource bitmap) return bitmap;
            if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files &&
                ImageExtensions.Contains(System.IO.Path.GetExtension(files[0]), StringComparer.OrdinalIgnoreCase))
            {
                using var stream = File.OpenRead(files[0]);
                return BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            }
        }
        catch (Exception error) when (error is System.Runtime.InteropServices.ExternalException or IOException or NotSupportedException
            or FileFormatException or ArgumentException or UnauthorizedAccessException) { }
        return null;
    }

    private void TryInsertImage(BitmapSource source)
    {
        try
        {
            editor.Selection.Text = "";
            var inserted = StickyNoteContent.ImageInline(StickyNoteContent.ToPng(source), editor.CaretPosition);
            editor.CaretPosition = inserted.ElementEnd.GetInsertionPosition(LogicalDirection.Forward);
        }
        catch (Exception error) when (error is IOException or NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException)
        {
            MessageBox.Show(this, "Изображение не удалось вставить.", "Спутник");
        }
    }

    private static string? ReadClipboardText(IDataObject data, string format)
    {
        try { return data.GetData(format) as string; }
        catch (System.Runtime.InteropServices.ExternalException) { return null; }
    }

    private void OnPaste(object sender, DataObjectPastingEventArgs e)
    {
        var data = e.DataObject;
        string? text = ReadClipboardText(data, DataFormats.UnicodeText) ?? ReadClipboardText(data, DataFormats.Text);
        if (string.IsNullOrWhiteSpace(text) && ClipboardImage(data) is { } picture)
        {
            e.CancelCommand();
            TryInsertImage(picture);
            return;
        }

        if (editor.CaretPosition.Paragraph?.Parent is not TableCell &&
            StickyNotePaste.Detect(text, ReadClipboardText(data, DataFormats.Html)) is { } pasted)
        {
            e.CancelCommand();
            InsertPastedBlocks(pasted);
            return;
        }

        // WPF can fail to reload composite fonts in clipboard XAML. Its RTF export can also
        // turn the font's name into visible text, so use the Unicode copy for those fragments.
        if (e.FormatToApply != DataFormats.Xaml && e.FormatToApply != DataFormats.XamlPackage) return;
        bool compositeFont = text is { Length: > 0 } &&
            ReadClipboardText(data, DataFormats.Xaml)?.Contains("<FontFamily.FamilyMaps>", StringComparison.Ordinal) == true;
        if (!compositeFont && ReadClipboardText(data, DataFormats.Rtf) is { Length: > 0 } rtf)
            e.DataObject = new DataObject(DataFormats.Rtf, rtf);
        else if (text is { Length: > 0 })
            e.DataObject = new DataObject(DataFormats.UnicodeText, text);
        else e.CancelCommand();
    }

    private void InsertPastedBlocks(StickyNoteContent.BlockData[] pasted)
    {
        var scratch = new FlowDocument();
        StickyNoteContent.Write(scratch.Blocks, pasted, Check);
        var created = scratch.Blocks.ToList();
        scratch.Blocks.Clear();
        editor.BeginChange();
        try
        {
            editor.Selection.Text = "";
            var current = editor.CaretPosition.Paragraph;
            if (current is null)
            {
                foreach (var block in created) editor.Document.Blocks.Add(block);
                editor.Document.Blocks.Add(new Paragraph());
            }
            else if (current.Inlines.Count == 0)
            {
                foreach (var block in created) current.SiblingBlocks.InsertBefore(current, block);
            }
            else
            {
                Block after = current;
                foreach (var block in created) { current.SiblingBlocks.InsertAfter(after, block); after = block; }
                if (after.NextBlock is not Paragraph) current.SiblingBlocks.InsertAfter(after, new Paragraph());
            }
            if (created[^1].NextBlock is Paragraph next) editor.CaretPosition = next.ContentStart;
        }
        finally { editor.EndChange(); }
        ScaleBlocks();
    }

    // Tables and code are set a little smaller than body text, but follow the note's font size.
    private void ScaleBlocks()
    {
        void Visit(BlockCollection blocks)
        {
            foreach (var block in blocks)
            {
                switch (block)
                {
                    case Table table: table.FontSize = noteFontSize * .9; break;
                    case Paragraph paragraph when StickyNoteContent.IsMono(NoteTextGrid.OriginalFontFamily(paragraph)):
                        paragraph.FontSize = noteFontSize * .87; break;
                    case List list: foreach (var item in list.ListItems) Visit(item.Blocks); break;
                    case Section section: Visit(section.Blocks); break;
                }
            }
        }
        Visit(editor.Document.Blocks);
    }

    private void EditorKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && editor.Selection.IsEmpty &&
            editor.CaretPosition.Paragraph is { Inlines.FirstInline: InlineUIContainer { Child: CheckBox } first } paragraph)
        {
            e.Handled = true;
            if (string.IsNullOrWhiteSpace(new TextRange(first.ElementEnd, paragraph.ContentEnd).Text))
            {
                paragraph.Inlines.Remove(first);
                return;
            }
            var start = first.ElementEnd.GetInsertionPosition(LogicalDirection.Forward);
            var split = editor.CaretPosition.CompareTo(start) < 0 ? start : editor.CaretPosition;
            var next = split.InsertParagraphBreak();
            if (next.Paragraph is { } target)
            {
                var marker = InsertCheck(target);
                editor.CaretPosition = marker.ElementEnd.GetInsertionPosition(LogicalDirection.Forward);
            }
        }
    }

    private void ToggleCheck()
    {
        if (editor.Selection.Start.Paragraph is not { } start) return;
        var paragraphs = new List<Paragraph> { start };
        if (!editor.Selection.IsEmpty)
        {
            for (TextPointer? point = start.ElementEnd; point is not null && point.CompareTo(editor.Selection.End) < 0;
                point = point.GetNextContextPosition(LogicalDirection.Forward))
            {
                if (point.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.ElementStart &&
                    point.GetAdjacentElement(LogicalDirection.Forward) is Paragraph paragraph)
                    paragraphs.Add(paragraph);
            }
        }
        if (paragraphs.All(paragraph => paragraph.Inlines.FirstInline is InlineUIContainer { Child: CheckBox }))
        {
            foreach (var paragraph in paragraphs) paragraph.Inlines.Remove(paragraph.Inlines.FirstInline!);
            return;
        }
        foreach (var paragraph in paragraphs)
        {
            if (paragraph.Inlines.FirstInline is InlineUIContainer { Child: CheckBox }) continue;
            var marker = InsertCheck(paragraph);
            if (editor.Selection.IsEmpty) editor.CaretPosition = marker.ElementEnd.GetInsertionPosition(LogicalDirection.Forward);
        }
    }

    private InlineUIContainer InsertCheck(Paragraph paragraph)
    {
        var marker = new InlineUIContainer(Check(false), paragraph.ContentStart) { BaselineAlignment = BaselineAlignment.TextBottom };
        return marker;
    }

    private CheckBox Check(bool value)
    {
        var check = new CheckBox { IsChecked = value, Width = 17, Height = 17, MinHeight = 0, Margin = new Thickness(0, 0, 7, 0), Cursor = Cursors.Hand };
        AutomationProperties.SetName(check, "Отметить пункт");
        var box = new FrameworkElementFactory(typeof(Border), "Box");
        box.SetResourceReference(Border.BackgroundProperty, "ThemeSurface");
        box.SetResourceReference(Border.BorderBrushProperty, "ThemeAccent");
        box.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        box.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        // A font glyph carries asymmetric ascent/descent whitespace. A vector
        // tick stays centred in the box regardless of the selected note font.
        var mark = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path), "Mark");
        mark.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M0 4L3 7L9 0"));
        mark.SetResourceReference(Shape.StrokeProperty, "ThemeAccentInk");
        mark.SetValue(WidthProperty, 9d);
        mark.SetValue(HeightProperty, 7d);
        mark.SetValue(Shape.StretchProperty, Stretch.Fill);
        mark.SetValue(Shape.StrokeThicknessProperty, 1.45d);
        mark.SetValue(Shape.StrokeStartLineCapProperty, PenLineCap.Round);
        mark.SetValue(Shape.StrokeEndLineCapProperty, PenLineCap.Round);
        mark.SetValue(Shape.StrokeLineJoinProperty, PenLineJoin.Round);
        mark.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        mark.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        mark.SetValue(VisibilityProperty, Visibility.Hidden);
        box.AppendChild(mark);
        var template = new ControlTemplate(typeof(CheckBox)) { VisualTree = box };
        var state = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
        state.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("ThemeAccent"), "Box"));
        state.Setters.Add(new Setter(VisibilityProperty, Visibility.Visible, "Mark"));
        template.Triggers.Add(state);
        var focus = new Trigger { Property = IsKeyboardFocusedProperty, Value = true };
        focus.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(2), "Box"));
        template.Triggers.Add(focus);
        check.Template = template;
        check.Checked += (_, _) => Changed();
        check.Unchecked += (_, _) => Changed();
        return check;
    }

    private void Strike()
    {
        var selection = editor.Selection;
        var current = selection.GetPropertyValue(Inline.TextDecorationsProperty) as TextDecorationCollection;
        var next = new TextDecorationCollection(current?.Where(d => d.Location != TextDecorationLocation.Strikethrough) ?? []);
        if (current?.Any(d => d.Location == TextDecorationLocation.Strikethrough) != true) next.Add(TextDecorations.Strikethrough);
        selection.ApplyPropertyValue(Inline.TextDecorationsProperty, next);
    }

    private void InsertImage()
    {
        var picker = new OpenFileDialog { Filter = "Изображения|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff" };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            using var stream = File.OpenRead(picker.FileName);
            var image = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            TryInsertImage(image);
        }
        catch (Exception error) when (error is IOException or NotSupportedException or FileFormatException or ArgumentException)
        {
            MessageBox.Show(this, "Изображение не удалось открыть.", "Спутник");
        }
    }

    private void Changed()
    {
        dirty = true;
        RefreshPlaceholder();
        autosave.Stop();
        autosave.Start();
    }

    private void RefreshPlaceholder() => placeholder.Visibility =
        editor.Document.Blocks.FirstBlock is Paragraph { Inlines.Count: 0 } && editor.Document.Blocks.Count == 1
            ? Visibility.Visible : Visibility.Collapsed;

    internal void Flush()
    {
        autosave.Stop();
        if (!dirty || deleted) return;
        save(StickyNoteContent.Read(editor.Document.Blocks));
        dirty = false;
    }

    private static FrameworkElement Glyph(string data, string role = "Ink")
    {
        var path = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(data), StrokeThickness = 1, Stretch = Stretch.Uniform,
            Width = 17, Height = 17, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
        };
        path.UseTheme(Shape.StrokeProperty, role);
        return path;
    }

    private static Button Button(object symbol, string title, Action click, double width = 43, bool header = false)
    {
        if (header && symbol is System.Windows.Shapes.Path icon) icon.Width = icon.Height = 12;
        var button = new Button { Content = symbol, Width = width, Height = header ? 25 : width >= 80 ? 26 : 27, Padding = new Thickness(0),
            FontSize = symbol is string { Length: 1 } ? 16 : 12.5, Cursor = Cursors.Hand, ToolTip = title };
        AutomationProperties.SetName(button, title);
        button.UseTheme(Control.ForegroundProperty, "Ink");
        var fill = new FrameworkElementFactory(typeof(Border), "Fill");
        fill.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        fill.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        fill.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        fill.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        fill.AppendChild(presenter);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = fill };
        foreach (var property in new[] { IsMouseOverProperty, IsKeyboardFocusedProperty })
        {
            var highlight = new Trigger { Property = property, Value = true };
            highlight.Setters.Add(new Setter(Border.BackgroundProperty,
                new DynamicResourceExtension("ThemeHover"), "Fill"));
            template.Triggers.Add(highlight);
        }
        var focused = new Trigger { Property = IsKeyboardFocusedProperty, Value = true };
        focused.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("ThemeAccent"), "Fill"));
        template.Triggers.Add(focused);
        var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(OpacityProperty, .65, "Fill"));
        template.Triggers.Add(pressed);
        button.Template = template;
        button.Click += (_, _) => click();
        return button;
    }
}

internal sealed class NotePaperMargin : Control
{
    internal NotePaperMargin()
    {
        Width = 14;
        IsHitTestVisible = Focusable = false;
        this.UseTheme(BackgroundProperty, "Surface");
        this.UseTheme(BorderBrushProperty, "Accent");
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == BackgroundProperty || e.Property == BorderBrushProperty)
            InvalidateVisual();
    }
    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        const double outerRadius = 3.5;
        var edge = (BorderBrush ?? Brushes.Transparent).CloneCurrentValue();
        edge.Opacity *= .4;
        var outline = new Pen(edge, .75);
        double radius = outerRadius - outline.Thickness / 2;
        for (double y = 20; y + outerRadius + 10 <= ActualHeight; y += 48)
            drawing.DrawEllipse(Background, outline, new Point(ActualWidth / 2, y), radius, radius);
        drawing.PushOpacity(.55);
        drawing.DrawRectangle(BorderBrush, null, new Rect(ActualWidth - .5, 0, .5, ActualHeight));
        drawing.Pop();
    }
}

// A decoration beneath the editor: it never enters note content or exports.
internal sealed class NoteRuling(RichTextBox editor) : FrameworkElement
{
    internal const double LineSpacing = 21;
    internal static readonly DependencyProperty InkProperty = DependencyProperty.Register(
        nameof(Ink), typeof(Brush), typeof(NoteRuling), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush Ink { get => (Brush)GetValue(InkProperty); set => SetValue(InkProperty, value); }
    internal double ScrollOffset { get; set; }
    internal double Step { get; set; } = LineSpacing;

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        if (ActualWidth <= 28 || Step <= 0) return;
        var pen = new Pen(Ink, .5);
        drawing.PushOpacity(.15);
        double first = editor.Padding.Top - ScrollOffset;
        if (first < 0) first -= Math.Floor(first / Step) * Step;
        for (double y = first; y < ActualHeight; y += Step)
            drawing.DrawLine(pen, new Point(editor.Padding.Left, y), new Point(ActualWidth - editor.Padding.Right, y));
        drawing.Pop();
    }
}

internal sealed class RuledImageMargin(double step) : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        double height = values[0] is double requested && !double.IsNaN(requested)
            ? requested : values[1] is double actual ? actual : 0;
        double rows = Math.Ceiling(Math.Round(height, 6) / step);
        return new Thickness(0, 0, 0, Math.Max(0, rows * step - height));
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
