using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static Sputnik.WorkspaceControls;

namespace Sputnik;

internal sealed class AppearanceScreen(IWorkspaceHost host) : WorkspaceScreen(host)
{
    public override void Show(string id) => ShowAppearance();


    private void ShowAppearance()
    {
        var state = WorkspaceData();
        WindowMaterial.Configure(state);
        var root = Page("Внешний вид");
        var page = new StackPanel();
        var footer = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        var mode = new ComboBox { ItemsSource = new[] { "Палитра питомца", "Своя палитра", "Графит" } };
        mode.SelectedIndex = Value(state, "appearanceMode") == "custom" ? 1 : state["themed"]?.GetValue<bool>() == false ? 2 : 0;
        Field(page, "Цветовая схема", mode);
        var colors = new StackPanel();
        var custom = state["customTheme"];
        var background = Input("Фон", Value(custom, "background", "#181C20"), 7);
        var surface = Input("Поверхности", Value(custom, "surface", "#23292F"), 7);
        var accent = Input("Акцент", Value(custom, "accent", "#A5E4F6"), 7);
        Row(colors, Labeled("Фон", background), Labeled("Поверхности", surface), Labeled("Акцент", accent));
        page.Children.Add(colors);
        void ShowColors() => colors.Visibility = mode.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        mode.SelectionChanged += (_, _) => ShowColors();
        ShowColors();
        var fonts = new ComboBox { ItemsSource = ThemePalette.InstalledFonts, IsTextSearchEnabled = true,
            SelectedItem = Value(state, "font", ThemePalette.DefaultFont) };
        var noteColors = new ComboBox
        {
            ItemsSource = new[] { "По теме питомца", "Автоцвет" },
            SelectedIndex = Value(state, "noteColorMode") == "auto" ? 1 : 0,
            ToolTip = "По теме питомца — как сейчас. Автоцвет — каждая новая заметка получает следующий цвет палитры."
        };
        AutomationProperties.SetName(noteColors, "Цвет новых заметок");
        Row(page, Labeled("Шрифт", fonts), Labeled("Цвет новых заметок", noteColors));
        (string Key, string Label, double Min, double Max, double Initial, string Unit)[] sizes =
        [
            ("sphereScale", "Размер сфер", 60, 160, 100, "%"),
            ("sphereSpread", "Между сферами", 0, 100, 100, "%"), ("sphereOffset", "Отступ от питомца", DesktopControls.MinimumSphereOffset, DesktopControls.MaximumSphereOffset, DesktopControls.DefaultSphereOffset, " пкс"),
        ];
        var sliders = new Dictionary<string, Slider>();
        var sizeFields = new List<FrameworkElement>();
        bool previewing = false;
        Action flushAppearance = () => { };
        var topmost = new CheckBox { Content = "Поверх всех окон", IsChecked = DesktopPetWindow.IsTopmostOn(state),
            ToolTip = "Питомец и его сферы остаются поверх приложений и панели задач Windows" };
        AutomationProperties.SetName(topmost, "Поверх всех окон");
        topmost.Click += (_, _) =>
        {
            previewing = true;
            Desktop?.PreviewPetTopmost(topmost.IsChecked == true);
        };
        page.Children.Add(topmost);
        var glass = new CheckBox { Content = "Матовое стекло", IsChecked = state["windowGlass"]?.GetValue<bool>() == true,
            VerticalAlignment = VerticalAlignment.Center, ToolTip = "Полупрозрачный фон с размытием окон позади" };
        AutomationProperties.SetName(glass, "Матовое стекло");
        var transparency = new Slider { Minimum = 0, Maximum = 70, TickFrequency = 5, IsSnapToTickEnabled = true,
            Value = state["windowTransparency"]?.GetValue<double>() ?? 25 };
        AutomationProperties.SetName(transparency, "Прозрачность окон");
        var transparencyLabel = Text("", "Muted", 12);
        var materialField = new StackPanel();
        materialField.Children.Add(transparencyLabel);
        materialField.Children.Add(transparency);
        void MaterialChanged()
        {
            transparencyLabel.Text = $"Прозрачность · {transparency.Value:0}%";
            transparency.IsEnabled = glass.IsChecked == true;
            if (!page.IsVisible) return;
            previewing = true;
            WindowMaterial.Preview(transparency.Value, glass.IsChecked == true);
        }
        MaterialChanged();
        glass.Checked += (_, _) => MaterialChanged();
        glass.Unchecked += (_, _) => MaterialChanged();
        transparency.ValueChanged += (_, _) => MaterialChanged();
        Row(page, glass, materialField);
        void PreviewSpheres()
        {
            if (!page.IsVisible) return;
            previewing = true;
            Desktop?.PreviewSphereSizes(sliders["sphereScale"].Value, sliders["sphereSpread"].Value, sliders["sphereOffset"].Value);
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
            {
                // Show after the outside-click hook has handled the slider click.
                if (page.IsVisible) Desktop?.PreviewFavoriteSpheres();
            }));
        }
        void RestoreSizes()
        {
            flushAppearance();
            if (!previewing) return;
            previewing = false;
            Desktop?.RefreshPet();
            WindowMaterial.Configure(WorkspaceData());
        }
        page.IsVisibleChanged += (_, _) => { if (!page.IsVisible) RestoreSizes(); };
        page.Unloaded += (_, _) => RestoreSizes();
        foreach (var entry in sizes)
        {
            var slider = new Slider
            {
                Minimum = entry.Min, Maximum = entry.Max, TickFrequency = 5, IsSnapToTickEnabled = true,
                Value = state[entry.Key]?.GetValue<double>() ?? entry.Initial,
            };
            var label = Text("", "Muted", 12);
            void ShowSize()
            {
                string caption = entry.Key == "sphereOffset" ? "Отступ" : entry.Label;
                label.Text = $"{caption} · {slider.Value:0}{entry.Unit}";
                Host.InvalidateFrame();
            }
            ShowSize();
            slider.ValueChanged += (_, _) => { ShowSize(); PreviewSpheres(); };
            AutomationProperties.SetName(slider, entry.Label);
            if (entry.Key == "sphereOffset")
                label.ToolTip = slider.ToolTip = "Отступ от питомца. Отрицательные значения приближают сферы к его центру";
            sliders.Add(entry.Key, slider);
            var field = new StackPanel { Margin = new Thickness(0, 1, 0, 6) };
            field.Children.Add(label);
            field.Children.Add(slider);
            sizeFields.Add(field);
        }
        Row(page, sizeFields.Take(2).ToArray());
        var choices = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        var layout = new Border { Child = choices, Padding = new Thickness(2), CornerRadius = new CornerRadius(8) };
        layout.UseTheme(Border.BackgroundProperty, "Field");
        bool straight = WorkspaceSettings.Load(state).StraightSphereRows;
        RadioButton LayoutChoice(string caption, bool selected, string hint)
        {
            var choice = new RadioButton
            {
                GroupName = "sphereLayout", Content = caption, IsChecked = selected,
                Padding = new Thickness(2, 3, 2, 3), ToolTip = hint
            };
            choice.SetResourceReference(FrameworkElement.StyleProperty, "SputnikSegment");
            AutomationProperties.SetName(choice, caption);
            choices.Children.Add(choice);
            return choice;
        }
        var arcs = LayoutChoice("Дуги", !straight, "Сферы огибают питомца со свободной стороны");
        var rows = LayoutChoice("Ряды", straight, "Прямые ряды со смещением на полшага");
        Row(page, Labeled("Расположение сфер", layout), sizeFields[2]);
        var status = Status();
        Button IconAction(string label, string geometry, Action action, bool primary = false)
        {
            var button = WorkspaceUi.IconButton(label, geometry, primary);
            button.Click += (_, _) =>
            {
                try { action(); }
                catch (Exception error) { status.Text = error.Message; }
            };
            return button;
        }
        Compatibility.SetLiveRegion(status);
        var autosave = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        bool pending = false;
        void PersistAppearance()
        {
            autosave.Stop();
            if (!pending) return;
            bool validColors = mode.SelectedIndex != 1 || new[] { background.Text, surface.Text, accent.Text }.All(color =>
                color.Length == 7 && color[0] == '#' && color.Skip(1).All(Uri.IsHexDigit));
            try
            {
                UpdateWorkspace(workspace =>
                {
                    // While a hex colour is being typed, retain the last valid
                    // palette and still save all other independent preferences.
                    if (validColors)
                    {
                        workspace["appearanceMode"] = mode.SelectedIndex switch { 1 => "custom", 2 => "default", _ => "pet" };
                        workspace["themed"] = mode.SelectedIndex == 0;
                        if (mode.SelectedIndex == 1)
                            workspace["customTheme"] = new JsonObject { ["background"] = background.Text, ["surface"] = surface.Text, ["accent"] = accent.Text };
                    }
                    workspace["font"] = fonts.SelectedItem as string ?? ThemePalette.DefaultFont;
                    workspace["noteColorMode"] = noteColors.SelectedIndex == 1 ? "auto" : "pet";
                    workspace[WorkspaceSettings.Keys.StraightSphereRows] = rows.IsChecked == true;
                    workspace["petTopmost"] = topmost.IsChecked == true;
                    workspace["windowGlass"] = glass.IsChecked == true;
                    workspace["windowTransparency"] = transparency.Value;
                    foreach (var pair in sliders) workspace[pair.Key] = pair.Value.Value;
                }, true);
                WindowMaterial.Configure(WorkspaceData());
                pending = false;
                previewing = false;
                status.Text = validColors ? "" : "Укажите цвета в формате #RRGGBB. Последняя палитра сохранена.";
            }
            catch (Exception error) { status.Text = "Не удалось сохранить настройки. " + error.Message; }
        }
        flushAppearance = PersistAppearance;
        autosave.Tick += (_, _) => PersistAppearance();
        void ScheduleSave(bool immediately = false)
        {
            pending = true;
            autosave.Stop();
            if (immediately) PersistAppearance(); else autosave.Start();
        }
        foreach (var select in new[] { mode, fonts, noteColors })
            select.SelectionChanged += (_, _) => ScheduleSave(true);
        foreach (var choice in new[] { arcs, rows })
            choice.Checked += (_, _) => { ScheduleSave(true); PreviewSpheres(); };
        foreach (var check in new[] { topmost, glass })
        {
            check.Checked += (_, _) => ScheduleSave(true);
            check.Unchecked += (_, _) => ScheduleSave(true);
        }
        foreach (var slider in sliders.Values.Append(transparency))
            slider.ValueChanged += (_, _) => ScheduleSave();
        foreach (var input in new[] { background, surface, accent })
            input.TextChanged += (_, _) => ScheduleSave();
        var reset = IconAction("Сбросить", "M2 2V6H6 M2 6A6 6 0 1 1 2 11", () =>
        {
            autosave.Stop();
            pending = false;
            UpdateWorkspace(workspace =>
            {
                foreach (string key in sizes.Select(entry => entry.Key).Concat(new[] { WorkspaceSettings.Keys.StraightSphereRows, "font", "customTheme", "appearanceMode", "petTopmost", "noteColorMode", "windowGlass", "windowTransparency" })) workspace.Remove(key);
                workspace["themed"] = true;
            }, true);
            previewing = false;
            OpenSection("theme");
        });
        var transfer = IconAction("Импорт и экспорт", "M3 1H10L14 5V15H3Z M10 1V5H14 M5 10H11 M8 7V13", () => Host.Screen<DataFilesScreen>().Show(""));
        footer.Children.Add(Actions(WorkspaceUi.WithCaption(reset, "Сбросить"), WorkspaceUi.WithCaption(transfer, "Импорт и экспорт")));
        footer.Children.Add(Text("Изменения сохраняются автоматически", "Muted", 11));
        footer.Children.Add(status);
    }
}
