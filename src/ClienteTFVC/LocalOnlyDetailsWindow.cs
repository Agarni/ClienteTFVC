using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace ClienteTFVC;

internal sealed class LocalOnlyDetailsWindow : Window
{
    private readonly CancellationTokenSource closing = new();
    public LocalOnlyDetailsWindow(LocalOnlyFolder folder)
    {
        Title = "Pasta somente no computador"; Width = 760; Height = 530; MinWidth = 480; MinHeight = 320;
        var grid = new Grid { Margin = new Thickness(24), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,Auto"), RowSpacing = 12 };
        Put(grid, new TextBlock { Text = "Revisar pasta somente local", FontSize = 22, FontWeight = FontWeight.SemiBold }, 0);
        Put(grid, new TextBlock { Text = $"Pasta local: {folder.LocalPath}\nCaminho esperado no servidor: {folder.ServerPath}", TextWrapping = TextWrapping.Wrap }, 1);
        var info = new TextBlock { Text = "Verificando arquivos locais…", TextWrapping = TextWrapping.Wrap }; Put(grid, info, 2);
        var files = new ListBox(); Put(grid, files, 3);
        var close = new Button { Content = "Fechar", HorizontalAlignment = HorizontalAlignment.Right }; close.Click += (_, _) => Close(); Put(grid, close, 4);
        Content = grid;
        DialogAppearance.Apply(this, [files], [close]);
        Opened += async (_, _) =>
        {
            try
            {
                var results = await LocalOnlyReview.InspectAsync(folder, new SyncStateStore(), closing.Token);
                files.ItemsSource = results;
                info.Text = results.Count == 0 ? "Nenhum arquivo encontrado. Nenhum arquivo foi alterado." : "Revise os arquivos antes de decidir o que fazer. Nenhum arquivo foi alterado.";
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { info.Text = $"Não foi possível completar a revisão: {ex.Message}"; }
        };
        Closed += (_, _) => closing.Cancel();
    }
    private static void Put(Grid grid, Control control, int row) { Grid.SetRow(control, row); grid.Children.Add(control); }
}
