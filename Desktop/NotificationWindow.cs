using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Sputnik;

// Notifications keep their content-sized dimensions when placed beside the pet.
internal sealed class NotificationWindow : Window
{
    internal NotificationWindow(string heading, string message, string? detail, Action<string> act,
        Action? open = null, string openLabel = "Открыть заметку", DateTime? dueTime = null)
    {
        Title = heading + " Спутника";
        Width = 328;
        MaxHeight = 320;
        ShowInTaskbar = false;
        ShowActivated = false;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        UseLayoutRounding = true;
        this.UseTheme(FontFamilyProperty, "Font");
        this.UseTheme(ForegroundProperty, "Ink");

        var body = new StackPanel { Margin = new Thickness(13, 9, 13, 12) };
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
        var close = WorkspaceUi.IconButton("Закрыть уведомление (Esc)", "M4 4 L12 12 M12 4 L4 12");
        close.Width = close.Height = 28;
        close.Padding = new Thickness(0);
        close.Background = Brushes.Transparent;
        close.Margin = new Thickness(8, 0, 0, 0);
        close.UseTheme(ForegroundProperty, "Muted");
        if (close.Content is FrameworkElement closeIcon) closeIcon.Width = closeIcon.Height = 12;
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        var bell = new Path
        {
            Data = Geometry.Parse("M3 11 L4.5 9 V6 A3.5 3.5 0 0 1 11.5 6 V9 L13 11 Z M6.5 13 A1.5 1.5 0 0 0 9.5 13"),
            Width = 16, Height = 16, Stretch = Stretch.Uniform, StrokeThickness = 1.5,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round, Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        bell.UseTheme(Shape.StrokeProperty, "Accent");
        if (SystemParameters.ClientAreaAnimation)
        {
            // The bell gently rings (swings) while the notice is open.
            var swing = new RotateTransform();
            bell.RenderTransformOrigin = new Point(.5, .1);
            bell.RenderTransform = swing;
            var ring = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
            foreach (var (ms, value) in new[] { (0, 0d), (120, 16d), (280, -14d), (440, 10d), (600, -6d), (760, 0d), (2200, 0d) })
                ring.KeyFrames.Add(new LinearDoubleKeyFrame(value, TimeSpan.FromMilliseconds(ms)));
            swing.BeginAnimation(RotateTransform.AngleProperty, ring);
        }
        DockPanel.SetDock(bell, Dock.Left);
        header.Children.Add(bell);
        var label = new TextBlock { Text = heading, FontSize = 12, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        label.UseTheme(TextBlock.ForegroundProperty, "Muted");
        header.Children.Add(label);
        body.Children.Add(header);

        var content = new StackPanel();
        var text = new TextBlock { Text = message, FontSize = 18, FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap, LineHeight = 25 };
        text.UseTheme(TextBlock.ForegroundProperty, "Ink");
        content.Children.Add(text);
        if (!string.IsNullOrWhiteSpace(detail))
        {
            var subtitle = new TextBlock { Text = detail, FontSize = 12, TextWrapping = TextWrapping.Wrap,
                MaxHeight = 52, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 7, 0, 0) };
            subtitle.UseTheme(TextBlock.ForegroundProperty, "Muted");
            content.Children.Add(subtitle);
            if (dueTime is { } due)
            {
                void Refresh()
                {
                    int late = (int)(DateTime.Now - due).TotalMinutes;
                    subtitle.Text = late < 1 ? detail : detail + " · просрочено на " + (late < 60 ? late + " мин" : late / 60 + " ч " + late % 60 + " мин");
                }
                var tick = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
                tick.Tick += (_, _) => { Refresh(); FitContent(); };
                Closed += (_, _) => tick.Stop();
                tick.Start();
            }
        }

        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12,
            MaxHeight = 50, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 10, 0, 0) };
        error.UseTheme(TextBlock.ForegroundProperty, "Ink");
        content.Children.Add(error);
        void Run(Action action, bool finish)
        {
            try { action(); if (finish) Close(); }
            catch (Exception failure)
            {
                error.Text = failure.Message;
                error.Visibility = Visibility.Visible;
                FitContent();
            }
        }
        if (open is not null)
        {
            var link = new Button { Content = openLabel, Background = Brushes.Transparent,
                HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(0, 5, 4, 5),
                Margin = new Thickness(0, 6, 0, 0) };
            link.UseTheme(ForegroundProperty, "Accent");
            link.Click += (_, _) => Run(open, false);
            content.Children.Add(link);
        }
        body.Children.Add(new ScrollViewer { Content = content, MaxHeight = 210,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false });
        var actions = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        actions.ColumnDefinitions.Add(new ColumnDefinition());
        actions.ColumnDefinitions.Add(new ColumnDefinition());
        var done = new Button { Content = "Готово", Height = 30, Margin = new Thickness(0, 0, 5, 0) };
        done.SetResourceReference(StyleProperty, "SputnikPrimaryButton");
        AutomationProperties.SetName(done, "Готово");
        done.Click += (_, _) => Run(() => act("done"), true);
        actions.Children.Add(done);
        var later = new Button { Content = "Отложить  ▾", Height = 30, Margin = new Thickness(5, 0, 0, 0) };
        AutomationProperties.SetName(later, "Отложить");
        var menu = new ContextMenu { PlacementTarget = later, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
        menu.SetResourceReference(StyleProperty, "SputnikContextMenu");
        foreach (var (caption, command) in new[] { ("На 5 минут", "snooze:5"), ("На 10 минут", "snooze:10"), ("На 30 минут", "snooze:30"),
            ("На 1 час", "snooze:60"), ("Завтра в это время", "snooze:1440") })
        {
            var item = new MenuItem { Header = caption };
            item.Click += (_, _) => Run(() => act(command), true);
            menu.Items.Add(item);
        }
        later.Tag = menu;
        later.Click += (_, _) => menu.IsOpen = true;
        Grid.SetColumn(later, 1);
        actions.Children.Add(later);
        body.Children.Add(actions);
        var stripe = new Border { Height = 4 };
        stripe.UseTheme(Border.BackgroundProperty, "Accent");
        var layout = new DockPanel();
        DockPanel.SetDock(stripe, Dock.Top);
        layout.Children.Add(stripe);
        layout.Children.Add(body);
        var frame = new Border { Child = layout, BorderThickness = new Thickness(1) };
        frame.UseTheme(Border.BackgroundProperty, "Surface");
        frame.UseTheme(Border.BorderBrushProperty, "Line");
        Content = frame;
        RoundedWindow.Apply(this, frame);
        close.Click += (_, _) => Run(() => act("dismiss"), true);
        PreviewKeyDown += (_, args) =>
        {
            if (args.Key != Key.Escape) return;
            args.Handled = true;
            Run(() => act("dismiss"), true);
        };
        FitContent();
        Loaded += (_, _) => WorkspaceUi.Reveal(frame);
    }

    // "snooze" (old) = 10 minutes; "snooze:N" = N minutes.
    internal static int SnoozeMinutes(string command) =>
        command.StartsWith("snooze:", StringComparison.Ordinal) && int.TryParse(command[7..], out int minutes) && minutes is >= 1 and <= 10080 ? minutes : 10;

    private void FitContent()
    {
        var frame = (FrameworkElement)Content;
        frame.Measure(new Size(Width, double.PositiveInfinity));
        Height = Math.Min(MaxHeight, frame.DesiredSize.Height);
    }
}
