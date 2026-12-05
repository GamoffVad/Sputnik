using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static Sputnik.WorkspaceControls;

namespace Sputnik;

internal sealed class ManageScreen(IWorkspaceHost host) : WorkspaceScreen(host)
{
    public override void Show(string id) => ShowManage();


    private void ShowManage()
    {
        var page = PageFields("Управление", titleSize: 18);
        var status = Status(11);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        Grid Content(string title, string detail, string geometry, bool navigate = false)
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var glyph = new System.Windows.Shapes.Path { Data = Geometry.Parse(geometry), Width = 17, Height = 17,
                StrokeThickness = 1.5, Stretch = Stretch.Uniform, StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
            glyph.UseTheme(System.Windows.Shapes.Shape.StrokeProperty, "Accent");
            var tile = new Border { Child = glyph, Width = 30, Height = 30, CornerRadius = new CornerRadius(7),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            tile.UseTheme(Border.BackgroundProperty, "Hover");
            row.Children.Add(tile);
            var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var caption = Text(title, size: 13);
            caption.FontWeight = FontWeights.SemiBold;
            labels.Children.Add(caption);
            var description = Text(detail, "Muted", 11);
            description.Margin = new Thickness(0, 3, 0, 0);
            labels.Children.Add(description);
            Grid.SetColumn(labels, 1);
            row.Children.Add(labels);
            if (navigate)
            {
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
                var arrow = new System.Windows.Shapes.Path { Data = Geometry.Parse("M1 1L6 6 1 11"), Width = 5, Height = 10,
                    Stretch = Stretch.Uniform, StrokeThickness = 1.4, HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center, StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
                arrow.UseTheme(System.Windows.Shapes.Shape.StrokeProperty, "Muted");
                Grid.SetColumn(arrow, 2);
                row.Children.Add(arrow);
            }
            return row;
        }
        var start = new CheckBox { Content = Content("Автозапуск", "При входе в Windows", "M8 1V8 M4 3A6 6 0 1 0 12 3"),
            IsChecked = App.AutoStartEnabled(), Margin = new Thickness(0, 0, 0, 8) };
        start.SetResourceReference(FrameworkElement.StyleProperty, "SputnikSettingsToggle");
        AutomationProperties.SetName(start, "Запускать питомца при входе в Windows");
        start.Click += (_, _) =>
        {
            try { App.SetAutoStart(start.IsChecked == true); status.Text = ""; }
            catch (Exception error) { start.IsChecked = App.AutoStartEnabled(); status.Text = error.Message; }
        };
        page.Children.Add(start);
        void Navigation(string title, string detail, string geometry, Action open)
        {
            var button = Button(title, open);
            button.Content = Content(title, detail, geometry, true);
            button.MinHeight = 64;
            button.Padding = new Thickness(10);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Margin = new Thickness(0, 0, 0, 8);
            button.UseTheme(Control.BackgroundProperty, "Field");
            AutomationProperties.SetName(button, title);
            page.Children.Add(button);
        }
        Navigation("Горячие клавиши", "Быстрый доступ к функциям", "M1 3H15V13H1Z M4 6H4.1 M7 6H7.1 M10 6H10.1 M13 6H13.1 M4 9H4.1 M7 9H7.1 M10 9H10.1 M13 9H13.1 M5 11H11", ShowHotkeys);
        Navigation("Импорт и экспорт", "Заметки, настройки, напоминания", "M3 1H10L14 5V15H3Z M10 1V5H14 M5 10H11 M9 8L11 10 9 12", () => Host.Screen<DataFilesScreen>().Show(""));
        var hint = Text("Изменения сохраняются автоматически", "Muted", 11);
        hint.Margin = new Thickness(2, 2, 0, 0);
        page.Children.Add(hint);
        page.Children.Add(status);
    }

    private void ShowHotkeys()
    {
        var page = Editor("Горячие клавиши");
        var bindings = App.ReadHotkeys();
        foreach (var entry in DesktopControls.Sections)
        {
            var current = bindings[entry.Action];
            uint modifiers = current?["modifiers"]?.GetValue<uint>() ?? 0;
            uint key = current?["key"]?.GetValue<uint>() ?? 0;
            var capture = Input(entry.Title, HotkeyLabel(modifiers, key));
            capture.IsReadOnly = true;
            capture.ToolTip = "Нажмите нужное сочетание или Delete для сброса";
            capture.PreviewKeyDown += (_, e) =>
            {
                var pressed = e.Key == Key.System ? e.SystemKey : e.Key;
                if (pressed == Key.Escape || pressed == Key.Tab) return;
                e.Handled = true;
                if (pressed is Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
                    return;
                var mod = Keyboard.Modifiers;
                uint flags = (uint)mod;
                uint code = pressed is Key.Back or Key.Delete ? 0 : (uint)KeyInterop.VirtualKeyFromKey(pressed);
                try
                {
                    Desktop?.SetHotkey(entry.Action, code == 0 ? 0 : flags, code);
                    capture.Text = HotkeyLabel(flags, code);
                }
                catch (Exception error) { ShowError(error); }
            };
            Field(page, entry.Title, capture);
        }
    }

    private static string HotkeyLabel(uint modifiers, uint key)
    {
        if (key == 0) return "Не назначено";
        string[] names = ["Alt", "Ctrl", "Shift", "Win"];
        return string.Join(" + ", names.Where((_, position) => (modifiers & (1u << position)) != 0)
            .Append(KeyInterop.KeyFromVirtualKey((int)key).ToString()));
    }
}
