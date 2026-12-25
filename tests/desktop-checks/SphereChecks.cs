#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Sputnik;

static partial class Checks
{
    internal static void CheckSpheres(string output, string data, string id)
    {
        ThemePalette.Apply(new PetTheme("#96D8FF", "#293548", "#161C28"));
        string path = Path.Combine(data, "workspace.json");
        File.WriteAllText(path, "{\"favorites\":[{\"id\":\"fixture\"}],\"sphereScale\":160,\"sphereSpread\":90}");
        var panel = new MainWindow { Width = 378, Height = 440 };
        typeof(MainWindow).GetField("data", Flags)!.SetValue(panel, data);
        Outside(panel);
        try
        {
            panel.Show();
            RadioButton Choice(string title) => Find<RadioButton>(panel).Single(b => AutomationProperties.GetName(b) == title);
            void Open() { panel.OpenSection("theme"); Layout(panel); }
            Open();
            Check(Choice("Дуги").IsChecked == true, "Existing workspaces must default to arcs");
            Capture(panel, Path.Combine(output, "appearance-arcs"));
            foreach (bool rows in new[] { true, false, true })
            {
                string name = rows ? "Ряды" : "Дуги";
                var option = Choice(name);
                option.IsChecked = true;
                Layout(panel);
                var state = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
                Check(WorkspaceSettings.Load(state).StraightSphereRows == rows, "Unsaved sphere arrangement");
                Check(state["favorites"]![0]!["id"]!.ToString() == "fixture" && state["sphereScale"]!.GetValue<double>() == 160,
                    "Changing layout damaged a favorite or the existing scale");
                Open();
                Check(Choice(name).IsChecked == true, "Failed to restore layout");
            }
            panel.Width = 300;
            panel.Height = 320;
            Choice("Ряды").BringIntoView();
            Layout(panel);
            Capture(panel, Path.Combine(output, "appearance-rows-small"));
            foreach (var choice in new[] { Choice("Дуги"), Choice("Ряды") })
            {
                Rect bounds = choice.TransformToAncestor(panel).TransformBounds(new Rect(choice.RenderSize));
                Check(bounds.Left >= 0 && bounds.Right <= panel.ActualWidth && bounds.Width > 35,
                    "Layout toggle is clipped: " + bounds);
            }
            var reset = Find<Button>(panel).First(x => AutomationProperties.GetName(x) == "Сбросить");
            reset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout(panel);
            Check(Choice("Дуги").IsChecked == true && JsonNode.Parse(File.ReadAllText(path))!["straightSphereRows"] is null,
                "Reset did not restore arcs");
        }
        finally { panel.Close(); }
        Console.WriteLine("PASS compact sphere switch, default, save, reopen, favorite retention and reset");

        // Off-screen controls exercise real templates and the wheel handler without
        // ever showing shortcuts on the user's desktop or launching a target.
        var pet = new DesktopPetWindow(_ => { }, () => { });
        try
        {
            Field<DispatcherTimer>(pet, "timer").Stop();
            Call(pet, "SelectFromStore", id, new JsonObject());
            Check(pet.MotionSettings().Pet == id, "Test pet is missing: " + id);
            pet.ApplyPetAppearance(110, true);
            var work = SystemParameters.WorkArea;
            pet.Width = pet.Height = Field<double>(pet, "preferredSize");
            pet.Left = work.Right - pet.Width - 24;
            pet.Top = work.Bottom - pet.Height - 18;
            var controls = Field<DesktopControls>(pet, "controls");
            var icons = new[] { "mail", "folder", "globe", "play", "calendar-days", "table", "code-xml", "settings", "send", "git-branch" };
            DesktopControls.Favorite[] Favorites(int count) => Enumerable.Range(1, count).Select(i =>
                new DesktopControls.Favorite("site", "Favorite " + i, "https://example.test", icons[(i - 1) % icons.Length])).ToArray();
            Window[] Buttons() => Field<Window[]>(controls, "spheres");
            string Title(Window sphere) => AutomationProperties.GetName((Button)sphere.Content);
            void Scroll(int delta)
            {
                var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, delta) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
                ((Button)Buttons()[0].Content).RaiseEvent(wheel);
                Check(wheel.Handled, "Mouse wheel did not change page");
            }
            var comparison = new DrawingVisual();
            using (var context = comparison.RenderOpen())
            foreach (bool rows in new[] { false, true })
            {
                string mode = rows ? "rows" : "arcs";
                controls.SetSphereAppearance(83.2, .9, 10, rows);
                controls.SetFavorites(Favorites(10));
                var buttons = Buttons();
                Check(buttons.Length == 10 && buttons.Last().Width < buttons.First().Width, "Ten large favorites did not fit");
                foreach (Window sphere in buttons)
                {
                    var button = (Button)sphere.Content;
                    var icon = (Viewbox)button.Content;
                    Check(sphere.Width == button.Width && sphere.Height == button.Height &&
                        Math.Abs(icon.Width / button.Width - 21d / 52) < .001, "Icon or hit area lost row scale");
                }
                RenderSpheres(context, rows, work, pet, buttons);
                controls.SetFavorites(Favorites(137));
                int pageSize = Buttons().Length;
                Check(pageSize > 0 && pageSize < 137, "Unexpected test capacity");
                int n = 0;
                do
                {
                    foreach (var sphere in Buttons())
                        Check(Title(sphere) == "Favorite " + ++n, "A favorite was skipped or duplicated");
                    Scroll(-120);
                } while (n < 137);
                Check(Title(Buttons()[0]) == "Favorite 1", "Forward wrap failed");
                Scroll(120);
                Check(Title(Buttons().Last()) == "Favorite 137", "Backward wrap failed");
                int firstVisible = Field<int>(controls, "spherePage") * pageSize + 1;
                controls.SetSphereAppearance(52, .6, 10, rows);
                controls.RefreshSiteIcons();
                Check(Buttons().Any(b => Title(b) == "Favorite " + firstVisible), "Resizing lost the current favorite");
                Console.WriteLine($"PASS {mode}: 10 shown, {pageSize} on full page, 137 reached by wheel, both wraps and resize");
            }
            var image = new RenderTargetBitmap(1680, 840, 144, 144, PixelFormats.Pbgra32);
            image.Render(comparison);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var file = File.Create(Path.Combine(output, "sphere-layouts.png"))) encoder.Save(file);
            controls.SetFavorites([]);
            Check(Buttons().Length == 0 && !controls.ShowSpheres(), "Empty favorites still intercept clicks");
        }
        finally { pet.Close(); }
    }

    private static void RenderSpheres(DrawingContext dc, bool rows, Rect work, DesktopPetWindow pet, Window[] buttons)
    {
        const int edge = 560;
        dc.PushTransform(new TranslateTransform(rows ? edge : 0, 0));
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, edge, edge)));
        dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(218, 234, 255), Color.FromRgb(106, 157, 213), 40),
            null, new Rect(0, 0, edge, edge));
        if (rows) dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 1, edge));
        var title = new TextBlock { Text = rows ? "Ряды" : "Дуги", FontFamily = new FontFamily("Segoe UI"),
            FontSize = 19, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromRgb(32, 54, 82)) };
        title.Measure(new Size(140, 50));
        title.Arrange(new Rect(title.DesiredSize));
        dc.DrawRectangle(new VisualBrush(title), null, new Rect(new Point(26, 23), title.DesiredSize));
        dc.PushTransform(new TranslateTransform(edge - work.Right, edge - work.Bottom));
        dc.DrawImage(((Image)pet.Content).Source, new Rect(pet.Left, pet.Top, pet.Width, pet.Height));
        foreach (var window in buttons)
        {
            var button = (Button)window.Content;
            var size = new Size(window.Width, window.Height);
            button.Measure(size);
            button.Arrange(new Rect(size));
            button.UpdateLayout();
            dc.DrawRectangle(new VisualBrush(button), null, new Rect(new Point(window.Left, window.Top), size));
        }
        dc.Pop();
        dc.Pop();
        dc.Pop();
    }
}
