using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Sputnik;

internal sealed partial class DesktopControls
{
    private static readonly (string Title, string Action, string Icon, string Hint)[] Entries =
    [
        ("Быстрый чат", "quick", "quick", "3 клика"),
        ("Открыть чат", "chat", "chat", ""),
        ("Заметки", "notes", "note", "Ctrl + 2 клика"),
        ("Сайты и программы", "favorites", "link", ""),
        ("Напоминания", "reminders", "bell", ""),
        ("Инструменты", "tools", "grid", ""),
        ("Настройки", "settings", "settings", "›"),
        ("Скрыть в трей", "tray", "tray", ""),
        ("Закрыть питомца", "exit", "close", ""),
    ];

    internal static IEnumerable<(string Title, string Action)> Sections =>
        Entries.Where(entry => entry.Action != "exit").Select(entry => (entry.Title, entry.Action)).Concat(new[] {
            ("Движения", "motion"), ("Питомцы", "pets"), ("Внешний вид", "theme"), ("Модель и API", "model"), ("Управление", "manage"),
            ("Каналы отправки", "sharing"), ("Инструкция", "guide"), ("Все заметки", "note-list"), ("Памятные даты", "dates"), ("Календарь", "calendar"), ("Не беспокоить", "notifications"),
            ("Быстрые команды", "commands"), ("Фокус", "focus"), ("Профили", "profiles"), ("Синхронизация", "sync"), ("Модули", "modules") });

    public void ShowMenu(string name, NoteMode notesMode = NoteMode.Hidden)
    {
        CloseMenu();
        menu = CreateMenu(name, notesMode);
        PositionPanel(menu, "context");
        menu.Show();
        WatchOutside();
    }

    private Window CreateMenu(string name, NoteMode notesMode)
    {
        var stack = new StackPanel();
        KeyboardNavigation.SetDirectionalNavigation(stack, KeyboardNavigationMode.Cycle);
        stack.Children.Add(AppVersion.MenuLabel());
        menuTitle = new TextBlock { Text = name, FontSize = 14, FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(9, 0, 9, 5) };
        menuTitle.SetBinding(FrameworkElement.ToolTipProperty, new System.Windows.Data.Binding("Text") { Source = menuTitle });
        menuTitle.UseTheme(TextBlock.ForegroundProperty, "Accent");
        stack.Children.Add(menuTitle);

        for (int index = 0; index < Entries.Length; index++)
        {
            if (index is 6 or 7)
            {
                var divider = new Border { Height = 1, Margin = new Thickness(9, 3, 9, 3) };
                divider.UseTheme(Border.BackgroundProperty, "Line");
                stack.Children.Add(divider);
            }
            var (label, action, icon, hint) = Entries[index];
            var row = new Grid { Margin = new Thickness(9, 0, 9, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(23) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var mark = Glyph(icon);
            mark.HorizontalAlignment = HorizontalAlignment.Left;
            mark.Width = mark.Height = 15;
            row.Children.Add(mark);
            var caption = new TextBlock { Text = label, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            caption.UseTheme(TextBlock.ForegroundProperty, "Ink");
            Grid.SetColumn(caption, 1);
            row.Children.Add(caption);
            var status = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            Grid.SetColumn(status, 2);
            row.Children.Add(status);
            var shortcut = new TextBlock { Text = hint, FontSize = action == "settings" ? 16 : 11, VerticalAlignment = VerticalAlignment.Center };
            shortcut.UseTheme(TextBlock.ForegroundProperty, "Muted");
            status.Children.Add(shortcut);
            var button = new Button
            {
                Height = 25, MinHeight = 25, Content = row, Template = RowTemplate(), Cursor = Cursors.Hand,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
            };
            AutomationProperties.SetName(button, label);
            menuItems[action] = button;
            if (action == "notes")
            {
                notesAction = shortcut;
                shortcut.UseTheme(TextBlock.ForegroundProperty, "Accent");
                SetNotesMode(notesMode);
            }
            button.Click += (_, _) =>
            {
                if (action == "exit")
                {
                    CloseMenu();
                    exit();
                }
                else open(action);
            };
            stack.Children.Add(button);
        }

        stack.Width = 200;
        // Size the window to the menu itself instead of a per-row estimate, so no empty space is left below the last item.
        stack.Measure(new Size(stack.Width, double.PositiveInfinity));
        contextSize = new Size(stack.Width + 10, Math.Ceiling(stack.DesiredSize.Height) + 10);
        var content = new Grid();
        content.Children.Add(new Viewbox { Child = stack, StretchDirection = StretchDirection.DownOnly,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(4) });
        var dismiss = WorkspaceUi.CloseButton("Закрыть меню");
        dismiss.HorizontalAlignment = HorizontalAlignment.Right;
        dismiss.VerticalAlignment = VerticalAlignment.Top;
        dismiss.Margin = new Thickness(0, 3, 3, 0);
        dismiss.Click += (_, _) => CloseMenu();
        content.Children.Add(dismiss);
        var frame = new Border { Child = content, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10) };
        frame.UseTheme(Border.BackgroundProperty, "Surface");
        frame.UseTheme(Border.BorderBrushProperty, "Edge");
        var window = FloatingWindow(frame, contextSize.Width, contextSize.Height, activate: true);
        window.MinWidth = 180;
        window.MinHeight = 180;
        window.UseTheme(Window.FontFamilyProperty, "Font");
        window.PreviewKeyDown += (_, args) => { if (args.Key == Key.Escape) CloseMenu(); };
        return window;
    }

    internal void CloseMenu()
    {
        var openMenu = menu;
        menu = null;
        menuItems.Clear();
        menuTitle = null;
        notesAction = null;
        openMenu?.Close();
        StopWatchingWhenIdle();
    }

    public void SetNotesMode(NoteMode mode)
    {
        if (notesAction is null || !menuItems.TryGetValue("notes", out var button)) return;
        var (label, action) = mode switch
        {
            NoteMode.Visible => ("Поверх окон", "Показать открытые заметки поверх всех окон"),
            NoteMode.AboveWindows => ("Скрыть", "Скрыть заметки"),
            _ => ("Показать", "Показать заметки")
        };
        notesAction.Text = label;
        button.ToolTip = action + "\nCtrl + двойной щелчок по питомцу";
        AutomationProperties.SetHelpText(button, action);
    }

    public void SetPetName(string name)
    {
        if (menuTitle is not null) menuTitle.Text = name;
    }

    public void WatchQuickChat(QuickChatWindow window)
    {
        window.Owner = pet;
        window.PresentationChanged += () =>
        {
            quickChat = window.IsPresented ? window : null;
            if (quickChat is not null)
            {
                // A triple-click can leave the first click's favorites visible.
                // Remove them immediately, including any in-flight fade, before
                // they can cover the active text field or intercept its clicks.
                spheresVisible = false;
                visibilityRevision++;
                foreach (var sphere in spheres)
                {
                    SetInteractive(sphere, false);
                    sphere.BeginAnimation(UIElement.OpacityProperty, null);
                    sphere.Hide();
                }
                CloseMenu();
                WatchOutside();
            }
            else StopWatchingWhenIdle();
        };
    }

    public void PositionPanel(Window window, string section)
    {
        Rect area = WorkArea();
        // Settings tabs sit under the one menu entry and are a little taller for the tab strip.
        string anchor = SettingsTabs.Contains(section) || section == "settings" ? "settings" : section;
        if (section == "settings") section = SettingsTabs.Last;
        var size = section switch
        {
            "context" => (contextSize.Width, contextSize.Height),
            "tools" => (392d, 368d),
            "calendar" or "dates" or "commands" or "modules" => (384d, 308d),
            "note-list" or "profiles" or "focus" => (392d, 352d),
            "notifications" => (392d, 404d),
            "sync" => (424d, 374d),
            "motion" => (384d, Math.Min(384d, 196d + 40d * Math.Max(1, (pet as DesktopPetWindow)?.AnimationCount ?? 0))),
            "manage" => (364d, 288d),
            "theme" => (378d, 402d),
            "pets" => (388d, 426d),
            "favorites" => (428d, 370d),
            "model" => (382d, 338d),
            "reminders" => (376d, 242d),
            "sharing" => (404d, 324d),
            "guide" => (408d, 400d),
            "chat" => ChatScreen.SavedSize(new WorkspaceStore(App.DataDirectory)) is { } chat ? (chat.Width, chat.Height) : (360d, 350d),
            _ => (420d, 394d),
        };
        if (section == "sticky" || window is NotificationWindow)
        {
            window.Width = Math.Max(window.MinWidth, Math.Min(window.Width, area.Width));
            window.Height = Math.Max(window.MinHeight, Math.Min(window.Height, area.Height));
        }
        else
        {
            var saved = section is "chat" or "context" ? null : PanelSize.Load(new WorkspaceStore(App.DataDirectory), section);
            if (saved is { } own) size = (own.Width, own.Height);
            double tabs = anchor == "settings" && saved is null ? 38 : 0;
            window.Width = Math.Max(window.MinWidth, Math.Min(size.Item1, area.Width));
            window.Height = Math.Max(window.MinHeight, Math.Min(size.Item2 + tabs, area.Height));
        }
        if (TryPositionAtMenu(window, section == "sticky" ? "notes" : anchor, area)) return;
        if (section == "context")
        {
            // Ignore transparent viewport padding; do not follow individual animation ticks.
            Rect sprite = SpherePetBounds();
            double above = sprite.Top - Gap - window.Height;
            double below = sprite.Bottom + Gap;
            window.Left = Compatibility.Clamp(sprite.Left + (sprite.Width - window.Width) / 2, area.Left, area.Right - window.Width);
            window.Top = above < area.Top && below + window.Height <= area.Bottom
                ? below : Compatibility.Clamp(above, area.Top, area.Bottom - window.Height);
            return;
        }
        var visible = PetBounds();
        double right = visible.Right + Gap;
        double left = visible.Left - window.Width - Gap;
        window.Left = Compatibility.Clamp(right + window.Width <= area.Right ? right : left, area.Left, area.Right - window.Width);
        window.Top = Compatibility.Clamp(visible.Top + visible.Height / 2 - window.Height / 2, area.Top, area.Bottom - window.Height);
        KeepMenuClear(window, area);
    }

    public void FollowPet()
    {
        if (menu is { IsVisible: true }) PositionPanel(menu, "context");
    }

    public void PositionBubble(Window window)
    {
        Rect area = WorkArea();
        if (TryPositionAtMenu(window, "quick", area)) return;
        Rect sprite = PetBounds();
        window.Left = Compatibility.Clamp(sprite.Left + (sprite.Width - window.Width) / 2, area.Left, Math.Max(area.Left, area.Right - window.Width));
        double above = sprite.Top - window.Height - Gap;
        double below = sprite.Bottom + Gap;
        window.Top = above >= area.Top || below + window.Height > area.Bottom
            ? Math.Max(area.Top, above) : below;
        KeepMenuClear(window, area);
    }

    private bool TryPositionAtMenu(Window window, string section, Rect area)
    {
        if (menu is not { IsVisible: true } || menu == window ||
            !menuItems.TryGetValue(section, out var item) || !item.IsVisible) return false;
        menu.UpdateLayout();
        Rect local = item.TransformToAncestor(menu).TransformBounds(new Rect(item.RenderSize));
        var row = new Rect(menu.Left + local.Left, menu.Top + local.Top, local.Width, local.Height);
        Rect placed = PlaceBesideMenu(new Rect(menu.Left, menu.Top, menu.ActualWidth, menu.ActualHeight), row,
            new Size(window.Width, window.Height), area, new Size(window.MinWidth, window.MinHeight));
        window.Width = placed.Width;
        window.Height = placed.Height;
        window.Left = placed.Left;
        window.Top = placed.Top;
        return true;
    }

    internal static Rect PlaceBesideMenu(Rect menu, Rect item, Size desired, Rect area, Size minimum)
    {
        double rightSpace = Math.Max(0, area.Right - menu.Right - Gap);
        double leftSpace = Math.Max(0, menu.Left - area.Left - Gap);
        bool right = rightSpace >= desired.Width || (leftSpace < desired.Width && rightSpace >= leftSpace);
        double space = right ? rightSpace : leftSpace;
        double width = Math.Min(desired.Width, space >= minimum.Width ? space : area.Width);
        double height = Math.Min(desired.Height, area.Height);
        double x = right ? menu.Right + Gap : menu.Left - Gap - width;
        return new Rect(Compatibility.Clamp(x, area.Left, Math.Max(area.Left, area.Right - width)),
            Compatibility.Clamp(item.Top, area.Top, Math.Max(area.Top, area.Bottom - height)), width, height);
    }

    private void KeepMenuClear(Window window, Rect area)
    {
        if (menu is not { IsVisible: true } || menu == window) return;
        Rect blocked = new(menu.Left, menu.Top, menu.Width, menu.Height);
        blocked.Inflate(Gap, Gap);
        Rect panel = new(window.Left, window.Top, window.Width, window.Height);
        if (!panel.IntersectsWith(blocked)) return;

        Point[] slots =
        [
            new(blocked.Left - panel.Width, panel.Top), new(blocked.Right, panel.Top),
            new(panel.Left, blocked.Top - panel.Height), new(panel.Left, blocked.Bottom),
        ];
        Point? best = slots.Where(p => area.Contains(new Rect(p, panel.Size)))
            .OrderBy(p => new Rect(p, panel.Size).IntersectsWith(PetBounds()))
            .ThenBy(p => (p - panel.TopLeft).LengthSquared)
            .Select(p => (Point?)p).FirstOrDefault();
        if (best is { } position)
        {
            window.Left = position.X;
            window.Top = position.Y;
        }
    }

    private static ControlTemplate RowTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.Name = "Fill";
        border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetBinding(FrameworkElement.HorizontalAlignmentProperty,
            new System.Windows.Data.Binding(nameof(Control.HorizontalContentAlignment)) { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        content.SetBinding(FrameworkElement.VerticalAlignmentProperty,
            new System.Windows.Data.Binding(nameof(Control.VerticalContentAlignment)) { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.AppendChild(content);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        foreach (DependencyProperty property in new[] { UIElement.IsMouseOverProperty, UIElement.IsKeyboardFocusedProperty })
        {
            var trigger = new Trigger { Property = property, Value = true };
            trigger.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("ThemeHover"), "Fill"));
            template.Triggers.Add(trigger);
        }
        return template;
    }
}
