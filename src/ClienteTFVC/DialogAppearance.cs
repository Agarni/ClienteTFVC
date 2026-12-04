using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace ClienteTFVC;

internal static class DialogAppearance
{
    public static void Apply(Window window, IEnumerable<ListBox> lists, IEnumerable<Button> buttons)
    {
        var dark = Application.Current?.RequestedThemeVariant == ThemeVariant.Dark;
        window.Background = ColorBrush(dark ? "#101B2A" : "#DCE5F0");
        foreach (var list in lists)
        {
            list.Background = ColorBrush(dark ? "#1C2A3D" : "#F8FAFD");
            list.Foreground = ColorBrush(dark ? "#ECF2FA" : "#172B43");
            list.BorderBrush = ColorBrush(dark ? "#40536D" : "#B7C7D9");
            list.BorderThickness = new Thickness(1);
        }
        foreach (var button in buttons)
        {
            button.CornerRadius = new CornerRadius(8);
            button.Padding = new Thickness(12, 8);
        }
    }

    private static SolidColorBrush ColorBrush(string value) => new(Color.Parse(value));
}
