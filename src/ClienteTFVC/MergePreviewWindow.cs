using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace ClienteTFVC;

internal sealed class MergePreviewWindow : Window
{
    public MergePreviewWindow(string path, MergePreview preview)
    {
        Title = "Revisar mesclagem"; Width = 1000; Height = 720; MinWidth = 600; MinHeight = 450;
        var grid = new Grid { Margin = new Thickness(20), RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), RowSpacing = 10 };
        Put(grid, new TextBlock { Text = $"Mesclar alterações · {path}", FontSize = 20, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap }, 0);
        Put(grid, new TextBlock { Text = preview.Result.HasConflicts ? "Há conflitos: edite o resultado e remova os marcadores antes de aplicar." : "Revise o resultado antes de aplicar. As alterações mescladas permanecem locais.", TextWrapping = TextWrapping.Wrap }, 1);
        var result = Editor(preview.Result.Text, false);
        var tabs = new TabControl { ItemsSource = new[] {
            new TabItem { Header = "Resultado", Content = result },
            new TabItem { Header = "Local", Content = Editor(preview.LocalText, true) },
            new TabItem { Header = "Servidor", Content = Editor(preview.RemoteText, true) },
            new TabItem { Header = "Base", Content = Editor(preview.BaseText, true) }
        } };
        Put(grid, tabs, 2);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        var cancel = new Button { Content = "Cancelar" }; var apply = new Button { Content = "Aplicar resultado" };
        var error = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        cancel.Click += (_, _) => Close(null);
        apply.Click += (_, _) =>
        {
            var text = result.Text ?? "";
            if (text.Contains("<<<<<<< LOCAL", StringComparison.Ordinal) || text.Contains(">>>>>>> SERVIDOR", StringComparison.Ordinal))
            { error.Text = "Resolva os conflitos e remova os marcadores."; return; }
            Close(text);
        };
        actions.Children.Add(error); actions.Children.Add(cancel); actions.Children.Add(apply); Put(grid, actions, 3);
        Content = grid; DialogAppearance.Apply(this, [], [cancel, apply]);
    }
    private static TextBox Editor(string text, bool readOnly) => new() { Text = text, IsReadOnly = readOnly, AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.NoWrap, FontFamily = FontFamily.Parse("monospace"), VerticalAlignment = VerticalAlignment.Stretch };
    private static void Put(Grid grid, Control control, int row) { Grid.SetRow(control, row); grid.Children.Add(control); }
}
