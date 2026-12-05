using System.ComponentModel;
using System.Windows;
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

    private MenuItem CommandItem(string header, RoutedUICommand command, string gesture)
    {
        var item = new MenuItem { Header = header, Command = command, CommandTarget = editor, InputGestureText = gesture };
        return item;
    }

    private Separator Divider()
    {
        return new Separator();
    }

    private void Populate(ContextMenu menu)
    {
        menu.Items.Clear();
        var selection = editor.Selection;
        bool hasSelection = !selection.IsEmpty;
        menu.Items.Add(CommandItem("Вырезать", ApplicationCommands.Cut, "Ctrl+X"));
        menu.Items.Add(CommandItem("Копировать", ApplicationCommands.Copy, "Ctrl+C"));
        menu.Items.Add(CommandItem("Вставить", ApplicationCommands.Paste, "Ctrl+V"));
        menu.Items.Add(CommandItem("Выделить всё", ApplicationCommands.SelectAll, "Ctrl+A"));
        menu.Items.Add(Divider());

        // Share: the selected text only, or the whole note when nothing is selected.
        var message = CurrentShareMessage();
        var share = new MenuItem
        {
            Header = hasSelection ? "Поделиться выделенным" : "Поделиться заметкой",
            IsEnabled = !string.IsNullOrWhiteSpace(message.Text),
        };
        foreach (var channel in channelSource?.Invoke() ?? [])
        {
            var target = channel;
            share.Items.Add(Item(channel.Name, () => ShareMessage(target, CurrentShareMessage())));
        }
        if (share.Items.Count > 0) share.Items.Add(Divider());
        share.Items.Add(Item("Настроить каналы…", () => openSharingSettings?.Invoke()));
        menu.Items.Add(share);

        // Text style acts on the selection, or on the next typed text at the caret.
        var style = new MenuItem { Header = "Стиль текста" };
        bool bold = selection.GetPropertyValue(TextElement.FontWeightProperty) is FontWeight weight && weight >= FontWeights.Bold;
        bool italic = selection.GetPropertyValue(TextElement.FontStyleProperty) is FontStyle fontStyle && fontStyle == FontStyles.Italic;
        var decorations = selection.GetPropertyValue(Inline.TextDecorationsProperty) as TextDecorationCollection;
        bool underline = decorations?.Any(d => d.Location == TextDecorationLocation.Underline) == true;
        bool strike = decorations?.Any(d => d.Location == TextDecorationLocation.Strikethrough) == true;
        style.Items.Add(Item("Полужирный", () => EditingCommands.ToggleBold.Execute(null, editor), "Ctrl+B", check: bold));
        style.Items.Add(Item("Курсив", () => EditingCommands.ToggleItalic.Execute(null, editor), "Ctrl+I", check: italic));
        style.Items.Add(Item("Подчёркнутый", () => EditingCommands.ToggleUnderline.Execute(null, editor), "Ctrl+U", check: underline));
        style.Items.Add(Item("Зачёркнутый", Strike, check: strike));
        style.Items.Add(Divider());
        style.Items.Add(Item("Маркированный список", () => EditingCommands.ToggleBullets.Execute(null, editor)));
        style.Items.Add(Item("Чек-лист", ToggleCheck));
        menu.Items.Add(style);
        menu.Items.Add(Item("Вставить изображение…", InsertImage));
        menu.Items.Add(Divider());

        var colors = new MenuItem { Header = "Цвет заметки" };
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
        }, check: rulingToggle?.IsChecked == true));
        if (remindAction is not null) menu.Items.Add(Item("Напомнить о заметке", remindAction));
    }
}
