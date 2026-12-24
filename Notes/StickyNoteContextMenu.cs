using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Sputnik;

// Right-click menu of the note editor: clipboard, sharing (selection or whole note), text style, note colour.
internal sealed partial class StickyNoteWindow
{
    private Func<NoteSharing.Channel[]>? channelSource;
    private Action? openSharingSettings, remindAction;
    private Action<string?>? setNoteColor;
    private Func<string?>? currentNoteColor;
    private CheckBox? rulingToggle;

    // The selected fragment when there is one, otherwise the whole note.
    private NoteShareMessage CurrentShareMessage() =>
        new(editor.Document, editor.Selection.IsEmpty ? null : editor.Selection);

    private void ShareMessage(NoteSharing.Channel channel, NoteShareMessage message)
    {
        try { NoteSharing.Open(channel, message); }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception or UriFormatException)
        { MessageBox.Show(this, error.Message, "Поделиться заметкой"); }
    }

    private void AttachContextMenu()
    {
        var menu = new ContextMenu();
        menu.SetResourceReference(StyleProperty, "SputnikContextMenu");
        editor.ContextMenu = menu;
        editor.ContextMenuOpening += (_, _) => Populate(menu);
    }

    private MenuItem Item(string header, Action? click, string? gesture = null, bool enabled = true, bool? check = null,
        FrameworkElement? icon = null)
    {
        var item = new MenuItem { Header = header, IsEnabled = enabled, InputGestureText = gesture ?? "", Icon = icon };
        if (check == true) item.IsChecked = true;
        if (click is not null) item.Click += (_, _) => { editor.Focus(); click(); };
        return item;
    }

    // 16x16 line icon for a menu row; it takes the colour of the muted text, or the accent when highlighted.
    private static Shape MenuGlyph(string data, bool accent = false)
    {
        var icon = new Path
        {
            Data = Geometry.Parse(data), Width = 14, Height = 14, Stretch = Stretch.Uniform, StrokeThickness = 1.5,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            VerticalAlignment = VerticalAlignment.Center
        };
        icon.SetResourceReference(Shape.StrokeProperty, accent ? "ThemeAccent" : "ThemeMuted");
        return icon;
    }

    private static TextBlock Letter(string letter, FontWeight? weight = null, FontStyle? style = null, TextDecorationCollection? decoration = null)
    {
        var mark = new TextBlock { Text = letter, FontSize = 13, FontWeight = weight ?? FontWeights.SemiBold, FontStyle = style ?? FontStyles.Normal,
            TextDecorations = decoration, Width = 14, TextAlignment = TextAlignment.Center };
        mark.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");
        return mark;
    }

    // Clipboard row: four icon buttons side by side instead of four text rows.
    private UIElement ClipboardRow(ContextMenu menu)
    {
        var row = new UniformGrid { Columns = 4, Margin = new Thickness(1, 1, 1, 2) };
        foreach (var (command, tip, icon) in new[]
        {
            (ApplicationCommands.Cut, "Вырезать (Ctrl+X)", "M5 2L10 11 M11 2L6 11 M4.5 14A2 2 0 1 0 4.5 10 2 2 0 0 0 4.5 14 M11.5 14A2 2 0 1 0 11.5 10 2 2 0 0 0 11.5 14"),
            (ApplicationCommands.Copy, "Копировать (Ctrl+C)", "M5 5H13V14H5Z M3 11V2H10"),
            (ApplicationCommands.Paste, "Вставить (Ctrl+V)", "M4 3H12V14H4Z M6 3V1.5H10V3 M6.5 7H9.5 M6.5 10H9.5"),
            (ApplicationCommands.SelectAll, "Выделить всё (Ctrl+A)", "M2 5V2H5 M11 2H14V5 M14 11V14H11 M5 14H2V11 M5 5H11V11H5Z"),
        })
        {
            var button = new Button { Content = MenuGlyph(icon), Command = command, CommandTarget = editor, ToolTip = tip, Height = 30, Margin = new Thickness(1, 0, 1, 0),
                Padding = new Thickness(0), BorderThickness = new Thickness(0) };
            button.SetResourceReference(Control.BackgroundProperty, "ThemeField");
            AutomationProperties.SetName(button, tip);
            button.Click += (_, _) => Dispatcher.BeginInvoke(() => menu.IsOpen = false);
            row.Children.Add(button);
        }
        return row;
    }

    private static string ChannelIcon(NoteSharing.Channel channel) =>
        channel.Template.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ? "M2 4H14V12H2Z M2 4L8 9L14 4"
        : channel.Template.Contains("t.me", StringComparison.OrdinalIgnoreCase) ? "M14.5 1.5L7 9 M14.5 1.5L10 14.5L7 9L1.5 6Z"
        : "M2 3H14V11H7L4 14V11H2Z";

    private Separator Divider()
    {
        return new Separator();
    }

    private void Populate(ContextMenu menu)
    {
        menu.Items.Clear();
        var selection = editor.Selection;
        bool hasSelection = !selection.IsEmpty;
        var clipboardHost = new MenuItem { Header = ClipboardRow(menu), Focusable = false };
        clipboardHost.SetResourceReference(StyleProperty, "SputnikMenuRowHost");
        menu.Items.Add(clipboardHost);
        menu.Items.Add(Divider());
        menu.Items.Add(TableMenuItem());

        // Share: the selected text only, or the whole note when nothing is selected.
        var message = CurrentShareMessage();
        var share = new MenuItem
        {
            Header = hasSelection ? "Поделиться выделенным" : "Поделиться заметкой",
            IsEnabled = !string.IsNullOrWhiteSpace(message.Text),
            Icon = MenuGlyph("M12 5A2 2 0 1 0 12 1A2 2 0 0 0 12 5 M4 10A2 2 0 1 0 4 6A2 2 0 0 0 4 10 M12 15A2 2 0 1 0 12 11A2 2 0 0 0 12 15 M5.8 9L10.2 12 M10.2 4L5.8 7", hasSelection),
        };
        foreach (var channel in channelSource?.Invoke() ?? [])
        {
            var target = channel;
            share.Items.Add(Item(channel.Name, () => ShareMessage(target, CurrentShareMessage()), icon: MenuGlyph(ChannelIcon(channel))));
        }
        if (share.Items.Count > 0) share.Items.Add(Divider());
        share.Items.Add(Item("Настроить каналы…", () => openSharingSettings?.Invoke(), icon: MenuGlyph("M2 4H14 M2 12H14 M5 1V7 M11 9V15")));
        menu.Items.Add(share);

        // Text style acts on the selection, or on the next typed text at the caret.
        var style = new MenuItem { Header = "Стиль текста", Icon = MenuGlyph("M3 4V2H13V4 M8 2V14 M6 14H10") };
        bool bold = selection.GetPropertyValue(TextElement.FontWeightProperty) is FontWeight weight && weight >= FontWeights.Bold;
        bool italic = selection.GetPropertyValue(TextElement.FontStyleProperty) is FontStyle fontStyle && fontStyle == FontStyles.Italic;
        var decorations = selection.GetPropertyValue(Inline.TextDecorationsProperty) as TextDecorationCollection;
        bool underline = decorations?.Any(d => d.Location == TextDecorationLocation.Underline) == true;
        bool strike = decorations?.Any(d => d.Location == TextDecorationLocation.Strikethrough) == true;
        style.Items.Add(Item("Полужирный", () => EditingCommands.ToggleBold.Execute(null, editor), "Ctrl+B", check: bold, icon: Letter("B", FontWeights.Bold)));
        style.Items.Add(Item("Курсив", () => EditingCommands.ToggleItalic.Execute(null, editor), "Ctrl+I", check: italic, icon: Letter("I", style: FontStyles.Italic)));
        style.Items.Add(Item("Подчёркнутый", () => EditingCommands.ToggleUnderline.Execute(null, editor), "Ctrl+U", check: underline, icon: Letter("U", decoration: TextDecorations.Underline)));
        style.Items.Add(Item("Зачёркнутый", Strike, check: strike, icon: Letter("S", decoration: TextDecorations.Strikethrough)));
        style.Items.Add(Divider());
        style.Items.Add(Item("Маркированный список", () => EditingCommands.ToggleBullets.Execute(null, editor), icon: MenuGlyph("M6 4H14 M6 8H14 M6 12H14 M2.5 4H3 M2.5 8H3 M2.5 12H3")));
        style.Items.Add(Item("Чек-лист", ToggleCheck, icon: MenuGlyph("M2 3H6V7H2Z M3 5L4 6L6 3.5 M9 5H14 M2 10H6V14H2Z M9 12H14")));
        menu.Items.Add(style);
        menu.Items.Add(Item("Вставить изображение…", InsertImage, icon: MenuGlyph("M2 3H14V13H2Z M2 11L6 7L10 11 M9 9L11 7L14 10")));
        menu.Items.Add(Divider());

        var colors = new MenuItem { Header = "Цвет заметки", Icon = MenuGlyph("M8 2A6 6 0 1 0 8 14C9.5 14 9.5 12.5 8.5 11.5S9 10 10.5 10H12A2 2 0 0 0 14 8A6 6 0 0 0 8 2Z") };
        void AddColor(string? id, string name, string? accent)
        {
            var dot = new Ellipse { Width = 12, Height = 12, StrokeThickness = 1 };
            dot.SetResourceReference(Shape.StrokeProperty, "ThemeEdge");
            if (accent is null) dot.SetResourceReference(Shape.FillProperty, "ThemeAccent");
            else dot.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(accent));
            if (currentNoteColor?.Invoke() == id)
            {
                // The icon column is taken by the colour dot, so the current colour gets a thick ring instead of a tick.
                dot.StrokeThickness = 2.5;
                dot.SetResourceReference(Shape.StrokeProperty, "ThemeInk");
            }
            colors.Items.Add(Item(name, () => setNoteColor?.Invoke(id), icon: dot));
        }
        AddColor(null, "По теме питомца", null);
        foreach (var preset in Colors) AddColor(preset.Id, preset.Name, preset.Theme.Accent);
        menu.Items.Add(colors);
        menu.Items.Add(Item("Тетрадные линии", () =>
        {
            if (rulingToggle is null) return;
            rulingToggle.IsChecked = rulingToggle.IsChecked != true;
            rulingToggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }, gesture: rulingToggle?.IsChecked == true ? "вкл" : "выкл", icon: MenuGlyph("M2 4H14 M2 8H14 M2 12H14", rulingToggle?.IsChecked == true)));
        if (remindAction is not null) menu.Items.Add(Item("Напомнить о заметке", remindAction, icon: MenuGlyph("M3 11L4.5 9V6A3.5 3.5 0 0 1 11.5 6V9L13 11Z M6.5 13A1.5 1.5 0 0 0 9.5 13")));
    }
}
