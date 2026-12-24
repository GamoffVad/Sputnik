using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static Sputnik.WorkspaceControls;

namespace Sputnik;

internal sealed class MotionsScreen(IWorkspaceHost host) : WorkspaceScreen(host)
{
    private Action? motionRefresh;

    public override void Show(string id) => ShowMotions();

    public override void Hide() => motionRefresh = null;

    internal void RefreshPlaybackControls() => motionRefresh?.Invoke();

    internal void SaveShufflePreference(bool enabled) => UpdateWorkspace(current => current["shuffleMotions"] = enabled);


    private void ShowMotions()
    {
        var page = PageFields("Движения");
        var (pet, clips) = Desktop?.MotionSettings() ?? ("", []);
        PopulateMotions(page, pet, clips);
    }

    private void PopulateMotions(StackPanel page, string pet, (string Name, bool Enabled)[] clips)
    {
        if (clips.Length == 0)
        {
            page.Children.Add(Text("У питомца пока нет движений.", "Muted"));
            return;
        }
        bool interactive = WorkspaceSettings.Load(WorkspaceData()).Interaction;
        var details = new StackPanel();
        var caption = Text("Взаимодействие");
        caption.FontWeight = FontWeights.SemiBold;
        details.Children.Add(caption);
        const string hint = "Одно движение в ответ на мышь или клавиатуру. Пауза 10 секунд.";
        var description = Text(hint, "Muted", 12);
        description.Margin = new Thickness(0, 2, 0, 0);
        details.Children.Add(description);
        var interaction = new CheckBox { Content = details, IsChecked = interactive, Margin = new Thickness(0, 0, 0, 8) };
        interaction.SetResourceReference(FrameworkElement.StyleProperty, "SputnikSettingsToggle");
        AutomationProperties.SetName(interaction, "Взаимодействие");
        AutomationProperties.SetHelpText(interaction, hint);
        interaction.ToolTip = "Все питомцы реагируют на действия в любом окне. Выключите для непрерывного воспроизведения.";
        interaction.Click += (_, _) =>
        {
            try
            {
                bool enabled = interaction.IsChecked == true;
                UpdateWorkspace(state => state[WorkspaceSettings.Keys.Interaction] = enabled, true);
                interactive = enabled;
            }
            catch (Exception error)
            {
                interaction.IsChecked = interactive;
                ShowError(error);
            }
            RefreshPlaybackControls();
        };
        page.Children.Add(interaction);
        var transport = MotionButton("Пауза", "M7 4 V16 M13 4 V16", () => Desktop?.SetPlayback("toggle-pause", 0), true);
        transport.Width = transport.Height = 36;
        transport.Margin = new Thickness(0, 0, 8, 0);
        var shuffle = new CheckBox { Content = Text("Случайный порядок", size: 13), MinHeight = 36, VerticalAlignment = VerticalAlignment.Center };
        shuffle.SetResourceReference(FrameworkElement.StyleProperty, "SputnikSettingsToggle");
        shuffle.ToolTip = "Выключено — движения воспроизводятся по порядку";
        AutomationProperties.SetName(shuffle, "Случайный порядок");
        shuffle.Click += (_, _) =>
        {
            try { Desktop?.SetPlayback("shuffle", 0); }
            catch (Exception error) { ShowError(error); }
            RefreshPlaybackControls();
        };
        var toolbar = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(transport, Dock.Left); toolbar.Children.Add(transport); toolbar.Children.Add(shuffle);
        page.Children.Add(toolbar);
        var enabled = new HashSet<string>(clips.Where(clip => clip.Enabled).Select(clip => clip.Name), StringComparer.Ordinal);
        void UpdateActions()
        {
            shuffle.IsEnabled = transport.IsEnabled = enabled.Count != 0;
            var state = Desktop?.PlaybackState ?? (Paused: false, Shuffle: WorkspaceData()["shuffleMotions"]?.GetValue<bool>() != false);
            shuffle.IsChecked = state.Shuffle;
            string label = state.Paused ? "Продолжить" : "Пауза";
            AutomationProperties.SetName(transport, label); transport.ToolTip = label;
            ((System.Windows.Shapes.Path)transport.Content).Data = System.Windows.Media.Geometry.Parse(state.Paused ? "M6 3 L16 10 6 17 Z" : "M7 4 V16 M13 4 V16");
        }
        motionRefresh = UpdateActions;
        UpdateActions();

        for (int i = 0; i < clips.Length; i++)
        {
            var (name, isEnabled) = clips[i];
            int index = i;
            var play = Button("", () => Desktop?.SetPlayback("clip", index));
            play.SetResourceReference(FrameworkElement.StyleProperty, "SputnikIconButton");
            var icon = new System.Windows.Shapes.Path
            {
                Width = 8, Height = 10, Stretch = System.Windows.Media.Stretch.Fill,
                Data = System.Windows.Media.Geometry.Parse("M 0,0 L 8,5 0,10 Z")
            };
            icon.UseTheme(System.Windows.Shapes.Shape.FillProperty, "Ink");
            play.Content = icon;
            play.IsEnabled = isEnabled;
            play.ToolTip = "Воспроизвести";
            AutomationProperties.SetName(play, $"Воспроизвести «{name}»");
            var toggle = new CheckBox { Content = Text(name, size: 13), IsChecked = isEnabled, MinHeight = 32 };
            AutomationProperties.SetName(toggle, name);
            toggle.Click += (_, _) =>
            {
                try
                {
                    bool on = toggle.IsChecked == true;
                    var disabled = clips.Select(clip => clip.Name)
                        .Where(clip => clip == name ? !on : !enabled.Contains(clip));
                    SaveDisabledMotions(pet, disabled);
                    if (on) enabled.Add(name); else enabled.Remove(name);
                    play.IsEnabled = on;
                    UpdateActions();
                }
                catch (Exception error)
                {
                    toggle.IsChecked = enabled.Contains(name);
                    ShowError(error);
                }
            };
            var row = new DockPanel();
            DockPanel.SetDock(play, Dock.Right);
            row.Children.Add(play);
            row.Children.Add(toggle);
            var surface = new Border { Child = row, Padding = new Thickness(5, 2, 4, 2), Margin = new Thickness(0, 0, 0, 4),
                CornerRadius = new CornerRadius(7) };
            surface.UseTheme(Border.BackgroundProperty, "Field");
            page.Children.Add(surface);
        }
    }

    private Button MotionButton(string label, string geometry, Action action, bool primary = false)
    {
        var button = Button(label, action, primary);
        button.Width = button.Height = 28;
        button.Padding = new Thickness(0);
        button.ToolTip = label;
        AutomationProperties.SetName(button, label);
        var icon = new System.Windows.Shapes.Path
        {
            Width = 20, Height = 20,
            Data = System.Windows.Media.Geometry.Parse(geometry),
            StrokeThickness = 2,
            StrokeStartLineCap = System.Windows.Media.PenLineCap.Round,
            StrokeEndLineCap = System.Windows.Media.PenLineCap.Round,
            StrokeLineJoin = System.Windows.Media.PenLineJoin.Round
        };
        icon.SetBinding(System.Windows.Shapes.Shape.StrokeProperty,
            new System.Windows.Data.Binding(nameof(Control.Foreground)) { Source = button });
        button.Content = icon;
        return button;
    }

    private void SaveDisabledMotions(string pet, IEnumerable<string> disabled) => UpdateWorkspace(workspace =>
    {
        var preferences = workspace["disabledMotions"] as JsonObject ?? new JsonObject();
        var list = disabled.Select(name => (JsonNode?)JsonValue.Create(name)).ToArray();
        if (list.Length == 0) preferences.Remove(pet);
        else preferences[pet] = new JsonArray(list);
        if (preferences.Count == 0) workspace.Remove("disabledMotions");
        else if (workspace["disabledMotions"] is not JsonObject) workspace["disabledMotions"] = preferences;
    }, true);
}
