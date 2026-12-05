using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Sputnik;

// Password field with an eye button that reveals the typed text.
internal sealed class SecretBox : Grid
{
    private const string Eye = "M1 8 Q8 1.5 15 8 Q8 14.5 1 8 Z M8 6 A2 2 0 1 0 8.01 6";
    private const string EyeOff = "M1 8 Q8 1.5 15 8 Q8 14.5 1 8 Z M8 6 A2 2 0 1 0 8.01 6 M2.5 13.5 L13.5 2.5";
    private readonly PasswordBox hidden;
    private readonly TextBox shown;

    internal SecretBox(string label, string value, int max)
    {
        hidden = new PasswordBox { MaxLength = max, Password = value };
        shown = new TextBox { MaxLength = max, Text = value, Visibility = Visibility.Collapsed };
        AutomationProperties.SetName(hidden, label);
        AutomationProperties.SetName(shown, label);
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var toggle = WorkspaceUi.IconButton("Показать или скрыть", Eye);
        toggle.Margin = new Thickness(6, 0, 0, 0);
        toggle.Click += (_, _) =>
        {
            bool reveal = shown.Visibility != Visibility.Visible;
            if (reveal) shown.Text = hidden.Password; else hidden.Password = shown.Text;
            shown.Visibility = reveal ? Visibility.Visible : Visibility.Collapsed;
            hidden.Visibility = reveal ? Visibility.Collapsed : Visibility.Visible;
            if (toggle.Content is Path icon) icon.Data = Geometry.Parse(reveal ? EyeOff : Eye);
            (reveal ? (Control)shown : hidden).Focus();
        };
        SetColumn(toggle, 1);
        Children.Add(hidden);
        Children.Add(shown);
        Children.Add(toggle);
    }

    internal string Password
    {
        get => shown.Visibility == Visibility.Visible ? shown.Text : hidden.Password;
        set { hidden.Password = value; shown.Text = value; }
    }

    internal event RoutedEventHandler? LostFocusSecret
    {
        add { hidden.LostFocus += value; shown.LostFocus += value; }
        remove { hidden.LostFocus -= value; shown.LostFocus -= value; }
    }
}
