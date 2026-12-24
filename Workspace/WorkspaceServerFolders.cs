using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Sputnik;

// Browse the selected sync server. Opening and selecting a folder are separate
// actions so the path displayed above the list always matches the result.
internal sealed partial class ServerFolderDialog : Window
{
    private readonly SftpSettings settings;
    private string current = "";
    private bool busy;

    internal string SelectedPath => current;

    internal ServerFolderDialog(Window owner, SftpSettings settings, string start)
    {
        this.settings = settings;
        Owner = owner;
        InitializeComponent();
        RoundedWindow.Apply(this, Frame);
        RefreshActions();
        Loaded += async (_, _) => await Go(start);
        PreviewKeyDown += async (_, e) =>
        {
            if (e.Key != Key.System || e.SystemKey != Key.Up || !Up.IsEnabled) return;
            e.Handled = true;
            await Go(SftpFolders.Parent(current));
        };
    }

    private void MoveWindow(object sender, MouseButtonEventArgs e)
    {
        if (!e.Handled && e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void Cancel(object sender, RoutedEventArgs e) => DialogResult = false;
    private void Accept(object sender, RoutedEventArgs e)
    {
        if (Choose.IsEnabled) DialogResult = true;
    }

    private void Resize(double dx, double dy)
    {
        Width = Compatibility.Clamp(Width + dx, MinWidth, Math.Max(MinWidth, SystemParameters.VirtualScreenWidth));
        Height = Compatibility.Clamp(Height + dy, MinHeight, Math.Max(MinHeight, SystemParameters.VirtualScreenHeight));
    }

    private void ResizeDelta(object sender, DragDeltaEventArgs e) => Resize(e.HorizontalChange, e.VerticalChange);
    private void ResizeKey(object sender, KeyEventArgs e)
    {
        var delta = e.Key switch { Key.Left => (-10, 0), Key.Right => (10, 0), Key.Up => (0, -10), Key.Down => (0, 10), _ => (0, 0) };
        if (delta == (0, 0)) return;
        Resize(delta.Item1, delta.Item2);
        e.Handled = true;
    }

    private async void ParentFolder(object sender, RoutedEventArgs e) => await Go(SftpFolders.Parent(current));

    private async void OpenFolder(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(Folders, source) is ListBoxItem { Content: string name })
            await Go(current.TrimEnd('/') + "/" + name);
    }

    private async void FolderKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Folders.SelectedItem is string name)
        {
            e.Handled = true;
            await Go(current.TrimEnd('/') + "/" + name);
        }
        else if (e.Key == Key.Back && Up.IsEnabled)
        {
            e.Handled = true;
            await Go(SftpFolders.Parent(current));
        }
    }

    private void NameChanged(object sender, TextChangedEventArgs e) => RefreshActions();
    private async void NameKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await Create();
    }

    private void RefreshActions()
    {
        bool ready = !busy && current.Length > 0;
        Up.IsEnabled = ready && current != "/";
        Folders.IsEnabled = Choose.IsEnabled = NewName.IsEnabled = ready;
        Add.IsEnabled = ready && !string.IsNullOrWhiteSpace(NewName.Text);
    }

    private void Display(string resolved, string[] folders)
    {
        Location.Text = current = resolved;
        Folders.ItemsSource = folders;
        Status.Text = folders.Length == 0 ? "Здесь нет вложенных папок." : "Двойной щелчок или Enter открывает папку.";
        RefreshActions();
    }

    private async Task Go(string path, bool create = false)
    {
        if (busy) return;
        bool returnFocus = Folders.IsKeyboardFocusWithin;
        busy = true;
        RefreshActions();
        try
        {
            if (create)
            {
                Status.Text = "Создание папки…";
                string parent = current, name = NewName.Text;
                path = await Task.Run(() => SftpFolders.Create(settings, parent, name));
                NewName.Text = "";
            }
            Status.Text = "Загрузка…";
            var (resolved, folders) = await Task.Run(() => SftpFolders.List(settings, path));
            Display(resolved, folders);
            if (create) Status.Text = "Папка создана и открыта.";
        }
        catch (Exception error) { Status.Text = error.Message; }
        finally
        {
            busy = false;
            RefreshActions();
            if (returnFocus && IsVisible)
            {
                if (Folders.Items.Count > 0)
                {
                    if (Folders.SelectedIndex < 0) Folders.SelectedIndex = 0;
                    Folders.ScrollIntoView(Folders.SelectedItem);
                    Folders.UpdateLayout();
                    (Folders.ItemContainerGenerator.ContainerFromIndex(Folders.SelectedIndex) as ListBoxItem)?.Focus();
                }
                else Choose.Focus();
            }
        }
    }

    private async Task Create()
    {
        if (Add.IsEnabled) await Go(current, true);
    }
    private async void CreateFolder(object sender, RoutedEventArgs e) => await Create();
}
