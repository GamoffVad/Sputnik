using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static Sputnik.WorkspaceControls;

namespace Sputnik;

public partial class MainWindow
{
    private bool editing;


    private void UpdateWorkspace(Action<JsonObject> update, bool refreshPet = false)
    {
        Files.UpdateWorkspace(update);
        if (refreshPet) Desktop?.RefreshPet();
    }

    private Button Button(string label, Action action, bool primary = false)
    {
        var button = label == "Назад" ? WorkspaceUi.IconButton(label, "M10 2L4 8L10 14") : new Button { Content = label };
        if (primary) button.SetResourceReference(StyleProperty, "SputnikPrimaryButton");
        button.Click += (_, _) =>
        {
            try { action(); }
            catch (Exception error) { ShowError(error); }
        };
        return button;
    }

    private Button AsyncButton(string label, Func<Task> action, bool primary = false)
    {
        var button = Button(label, () => { }, primary);
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            try { await action(); }
            catch (Exception error) { ShowError(error); }
            finally { button.IsEnabled = true; }
        };
        return button;
    }

    // Icon-only variant of AsyncButton: disabled while the action runs.
    private Button AsyncIconButton(string label, string geometry, Func<Task> action, bool primary = false)
    {
        var button = WorkspaceUi.IconButton(label, geometry, primary);
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            try { await action(); }
            catch (Exception error) { ShowError(error); }
            finally { button.IsEnabled = true; }
        };
        return button;
    }

    private DockPanel Page(string title, UIElement? action = null, double titleSize = 22)
    {
        var root = new DockPanel { Margin = new Thickness(12, 6, 12, 10) };
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        if (action is not null)
        {
            if (action is FrameworkElement element)
            {
                element.VerticalAlignment = VerticalAlignment.Center;
                element.Margin = new Thickness(8, 0, 0, 0);
            }
            DockPanel.SetDock(action, Dock.Right);
            header.Children.Add(action);
        }
        var heading = Text(title, "Ink", Math.Min(18, titleSize));
        heading.VerticalAlignment = VerticalAlignment.Center;
        heading.FontWeight = FontWeights.SemiBold;
        AutomationProperties.SetName(heading, title);
        header.Children.Add(heading);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        // Each page paints the full content area so layered windows cannot retain
        // pixels from the previous page between otherwise transparent controls.
        var surface = new Border { Child = root, ClipToBounds = true };
        surface.UseTheme(Border.BackgroundProperty, "PageSurface");
        PanelHost.Content = null;
        PanelHost.Content = surface;
        Frame.InvalidateVisual();
        return root;
    }

    private StackPanel PageFields(string title, UIElement? action = null, double titleSize = 22)
    {
        var fields = new StackPanel();
        Page(title, action, titleSize).Children.Add(new ScrollViewer
        {
            Content = fields, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        });
        return fields;
    }

    private StackPanel Editor(string title)
    {
        editing = true;
        return PageFields(title, Button("Назад", () => OpenSection(section)));
    }

    private bool CloseEditor()
    {
        if (!editing) return false;
        OpenSection(section);
        return true;
    }

    private void ShowError(Exception error) => MessageBox.Show(this, error.Message, "Спутник", MessageBoxButton.OK, MessageBoxImage.Warning);

    private void OpenNativeSection(string value)
    {
        editing = false;
        screens.Open(value);
        UpdateSettingsTabs(value);
    }
}
