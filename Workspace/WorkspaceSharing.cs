using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using static Sputnik.WorkspaceControls;

namespace Sputnik;

internal sealed class SharingScreen(IWorkspaceHost host) : WorkspaceScreen(host)
{
    public override void Show(string id) => ShowSharing();


    private void ShowSharing()
    {
        var channels = new NoteSharing(DataDirectory).Load();
        var add = WorkspaceUi.IconButton("Добавить канал", "M8 2V14 M2 8H14", true);
        add.Click += (_, _) => EditShareChannel(null);
        var page = PageFields("Каналы отправки", add, 18);
        foreach (var channel in channels)
        {
            bool mail = channel.Template.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase);
            string host = Uri.TryCreate(channel.Template, UriKind.Absolute, out var uri) ? uri.Host.ToLowerInvariant() : "";
            bool telegram = host == "t.me", max = host is "max.ru" or "web.max.ru";
            string detail = mail ? "Почтовое приложение" : telegram ? "Выбор чата в Telegram" : max ? "Отправка в MAX" : host.Length > 0 ? host : "Свой канал";
            string geometry = mail ? "M1 3H15V13H1Z M1 4L8 9 15 4" : telegram ? "M1 7L15 1 10 15 7 9Z M7 9L15 1"
                : max ? "M2 2H14V11H7L2 15Z" : "M6 5L8 3A3 3 0 0 1 13 8L11 10 M10 11L8 13A3 3 0 0 1 3 8L5 6 M5 11L11 5";
            var glyph = new System.Windows.Shapes.Path { Data = Geometry.Parse(geometry), Width = 18, Height = 18,
                Stretch = Stretch.Uniform, StrokeThickness = 1.5, StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
            glyph.UseTheme(System.Windows.Shapes.Shape.StrokeProperty, "Accent");
            var tile = new Border { Child = glyph, Width = 32, Height = 32, CornerRadius = new CornerRadius(8),
                Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            tile.UseTheme(Border.BackgroundProperty, "Hover");
            var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var name = Text(channel.Name, size: 13);
            name.FontWeight = FontWeights.SemiBold;
            name.TextWrapping = TextWrapping.NoWrap;
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            labels.Children.Add(name);
            var description = Text(detail, "Muted", 11);
            description.TextWrapping = TextWrapping.NoWrap;
            description.TextTrimming = TextTrimming.CharacterEllipsis;
            description.Margin = new Thickness(0, 3, 0, 0);
            labels.Children.Add(description);
            var edit = new System.Windows.Shapes.Path { Data = Geometry.Parse("M10 2L14 6 M2 10L10 2 14 6 6 14H2Z"),
                Width = 15, Height = 15, Stretch = Stretch.Uniform, StrokeThickness = 1.4, Margin = new Thickness(12, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center, StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
            edit.UseTheme(System.Windows.Shapes.Shape.StrokeProperty, "Muted");
            var row = new DockPanel();
            DockPanel.SetDock(tile, Dock.Left); row.Children.Add(tile);
            DockPanel.SetDock(edit, Dock.Right); row.Children.Add(edit);
            row.Children.Add(labels);
            var button = Button("Изменить", () => EditShareChannel(channel));
            button.Content = row;
            button.MinHeight = 58;
            button.Padding = new Thickness(10);
            button.Margin = new Thickness(0, 0, 0, 6);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.UseTheme(Control.BackgroundProperty, "Field");
            AutomationProperties.SetName(button, "Изменить канал «" + channel.Name + "»");
            page.Children.Add(button);
        }
        if (channels.Length == 0) page.Children.Add(Text("Нет каналов. Добавьте первый кнопкой +.", "Muted", 13));
        var hint = Text("Отправляйте заметки через меню «Поделиться» в окне заметки.", "Muted", 11);
        hint.Margin = new Thickness(2, 5, 0, 0);
        page.Children.Add(hint);
    }

    private void EditShareChannel(NoteSharing.Channel? existing)
    {
        Host.BeginEditor();
        var root = Page(existing is null ? "Добавить канал" : "Изменить канал", Button("Назад", () => OpenSection("sharing")), 18);
        var footer = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        var page = new StackPanel();
        root.Children.Add(new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        var name = Input("Название", existing?.Name ?? "", 40);
        var template = Input("Ссылка для отправки", existing?.Template ?? "");
        name.Height = 34;
        template.Height = 62;
        template.TextWrapping = TextWrapping.Wrap;
        template.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Field(page, "Название", name);
        Field(page, "Ссылка для отправки", template);
        page.Children.Add(Text("{text} — текст заметки, {title} — тема письма. Ссылка должна содержать {text}.", "Muted", 11));
        var status = Status(11);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Assertive);
        name.TextChanged += (_, _) => status.Text = "";
        template.TextChanged += (_, _) => status.Text = "";
        footer.Children.Add(status);
        void SaveChannel(bool remove)
        {
            var sharing = new NoteSharing(DataDirectory);
            var latest = sharing.Load().ToList();
            int index = existing is null ? -1 : latest.IndexOf(existing);
            if (remove) { if (index >= 0) latest.RemoveAt(index); }
            else
            {
                var replacement = new NoteSharing.Channel(name.Text.Trim(), template.Text.Trim());
                if (index >= 0) latest[index] = replacement; else latest.Add(replacement);
            }
            sharing.Save(latest.ToArray());
            OpenSection("sharing");
        }
        var save = Button("Сохранить", () =>
        {
            try { SaveChannel(false); }
            catch (Exception error) { status.Text = error.Message; }
        }, true);
        save.Height = 34;
        save.IsDefault = true;
        var buttons = new Grid();
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        buttons.Children.Add(save);
        var secondary = existing is null ? Button("Отмена", () => OpenSection("sharing")) : Button("Удалить", () => SaveChannel(true));
        secondary.Height = 34;
        secondary.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(secondary, 1);
        buttons.Children.Add(secondary);
        footer.Children.Add(buttons);
    }
}
