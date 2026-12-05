using System.Windows;
using System.Windows.Controls;

namespace Sputnik;

// Browses folders on the sync server, with a field to create a new one.
internal sealed class ServerFolderDialog : Window
{
    private readonly SftpSettings settings;
    private readonly TextBlock location = new() { FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock status = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly ListBox list = new() { MinHeight = 200 };
    private readonly TextBox newName = new() { MaxLength = 100 };
    private string current = "";

    internal string SelectedPath => current;

    internal ServerFolderDialog(Window owner, SftpSettings settings, string start)
    {
        this.settings = settings;
        Owner = owner;
        Title = "Папка на сервере";
        Width = 380; Height = 480;
        MinWidth = 320; MinHeight = 380;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        this.UseTheme(BackgroundProperty, "Surface");
        this.UseTheme(FontFamilyProperty, "Font");
        this.UseTheme(ForegroundProperty, "Ink");
        status.UseTheme(TextBlock.ForegroundProperty, "Muted");

        var root = new DockPanel { Margin = new Thickness(12) };
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var up = new Button { Content = "↑ Вверх", Margin = new Thickness(8, 0, 0, 0) };
        up.Click += async (_, _) => await Go(ServerFoldersParent(current));
        DockPanel.SetDock(up, Dock.Right);
        top.Children.Add(up);
        top.Children.Add(location);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        var bottom = new StackPanel();
        var create = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var add = new Button { Content = "Создать папку", Margin = new Thickness(8, 0, 0, 0) };
        add.Click += async (_, _) => await CreateFolder();
        DockPanel.SetDock(add, Dock.Right);
        create.Children.Add(add);
        create.Children.Add(newName);
        bottom.Children.Add(create);
        bottom.Children.Add(status);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        var choose = new Button { Content = "Выбрать эту папку", Margin = new Thickness(0, 0, 6, 0) };
        choose.SetResourceReference(StyleProperty, "SputnikPrimaryButton");
        choose.Click += (_, _) => { if (current.Length > 0) DialogResult = true; };
        var cancel = new Button { Content = "Отмена", IsCancel = true };
        buttons.Children.Add(choose);
        buttons.Children.Add(cancel);
        bottom.Children.Add(buttons);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        list.MouseDoubleClick += async (_, _) => { if (list.SelectedItem is string name) await Go(current.TrimEnd('/') + "/" + name); };
        root.Children.Add(list);
        Content = root;
        Loaded += async (_, _) => await Go(start);
    }

    private static string ServerFoldersParent(string path) => path.Length == 0 ? "/" : SftpFolders.Parent(path);

    private async Task Go(string path)
    {
        try
        {
            status.Text = "Загрузка…";
            var (resolved, folders) = await Task.Run(() => SftpFolders.List(settings, path));
            current = resolved;
            location.Text = resolved;
            list.Items.Clear();
            foreach (string name in folders) list.Items.Add(name);
            status.Text = folders.Length == 0 ? "Здесь нет вложенных папок. Можно выбрать эту или создать новую." : "Дважды щёлкните по папке, чтобы войти в неё.";
        }
        catch (Exception error) { status.Text = error.Message; }
    }

    private async Task CreateFolder()
    {
        try
        {
            string name = newName.Text, parent = current;
            string created = await Task.Run(() => SftpFolders.Create(settings, parent, name));
            newName.Text = "";
            await Go(created);
            status.Text = "Папка создана и открыта. Нажмите «Выбрать эту папку».";
        }
        catch (Exception error) { status.Text = error.Message; }
    }
}
