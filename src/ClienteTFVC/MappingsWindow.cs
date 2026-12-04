using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace ClienteTFVC;

internal sealed class MappingsWindow : Window
{
    private readonly WorkspaceMappings store = new();
    private readonly DevOpsClient client;
    private readonly ProjectInfo currentProject;
    private readonly CancellationTokenSource closing = new();
    private Task? activeDownload;
    private bool closingAfterDownload;
    private readonly Button update = new() { Content = "Obter atualizações", IsEnabled = false };
    private readonly Button downloadNew = new() { Content = "Baixar arquivos novos", IsEnabled = false };
    private readonly Button preview = new() { Content = "Verificar alterações", IsEnabled = false };
    private readonly string collection;
    private readonly string project;
    private readonly string serverPath;
    private readonly TextBox local = new() { PlaceholderText = "Selecione uma pasta local" };
    private readonly ListBox list = new();
    private readonly TextBlock selectedPath = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.75 };
    private readonly Button newMapping = new() { Content = "Novo" };
    private readonly ProgressBar downloadProgress = new() { IsVisible = false, Height = 8, Minimum = 0, Maximum = 100 };
    private readonly TextBlock message = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button save = new() { Content = "Adicionar mapeamento" };
    private readonly Button remove = new() { Content = "Remover selecionado", IsEnabled = false };
    private List<WorkspaceMapping> mappings = [];
    private bool ready;

    public MappingsWindow(DevOpsClient client, ProjectInfo currentProject, string collection, string serverPath)
    {
        this.client = client; this.currentProject = currentProject; this.collection = collection; this.project = currentProject.Name; this.serverPath = serverPath;
        Title = "Mapeamentos locais"; Width = 780; Height = 560; MinWidth = 560; MinHeight = 400;
        var root = new Grid { Margin = new Thickness(24), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,*,Auto"), RowSpacing = 12 };
        Put(root, new TextBlock { Text = "Mapeamentos locais", FontSize = 24, FontWeight = FontWeight.SemiBold }, 0);
        ResetSelection();
        Put(root, selectedPath, 1);
        var input = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        var browse = new Button { Content = "Procurar…" };
        input.Children.Add(local); Grid.SetColumn(browse, 1); input.Children.Add(browse); Put(root, input, 2);
        var buttons = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
        buttons.Children.Add(save); buttons.Children.Add(newMapping); buttons.Children.Add(remove); buttons.Children.Add(preview); buttons.Children.Add(downloadNew); buttons.Children.Add(update); Put(root, buttons, 3);
        var feedback = new StackPanel { Spacing = 6 }; feedback.Children.Add(downloadProgress); feedback.Children.Add(message);
        Put(root, list, 4); Put(root, feedback, 5); Content = root;
        DialogAppearance.Apply(this, [list], [browse, save, newMapping, remove, preview, downloadNew, update]);
        browse.Click += async (_, _) =>
        {
            try
            {
                if (!StorageProvider.CanPickFolder) { message.Text = "A seleção de pastas não está disponível neste ambiente."; return; }
                var selected = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Selecione a pasta local", AllowMultiple = false });
                if (selected.Count > 0) local.Text = selected[0].TryGetLocalPath() ?? "";
            }
            catch (Exception ex) { message.Text = $"Não foi possível escolher a pasta: {ex.Message}"; }
        };
        list.SelectionChanged += (_, _) =>
        {
            remove.IsEnabled = ready && list.SelectedItem is WorkspaceMapping;
            preview.IsEnabled = downloadNew.IsEnabled = update.IsEnabled = ready && list.SelectedItem is WorkspaceMapping;
            if (list.SelectedItem is WorkspaceMapping selected)
            {
                local.Text = selected.LocalPath;
                selectedPath.Text = $"Editando: {selected.ServerPath}\nColeção: {selected.Collection}";
                save.Content = "Salvar alteração";
            }
        };
        newMapping.Click += (_, _) => { list.SelectedItem = null; local.Text = ""; ResetSelection(); };
        save.Click += async (_, _) => await AddMappingAsync();
        remove.Click += async (_, _) => await RemoveMappingAsync();
        preview.Click += async (_, _) => await PreviewAsync();
        async Task StartDownloadAsync(bool includeUpdates)
        {
            if (activeDownload is { IsCompleted: false }) return;
            activeDownload = DownloadNewAsync(includeUpdates);
            try { await activeDownload; } finally { activeDownload = null; }
        }
        downloadNew.Click += async (_, _) => await StartDownloadAsync(false);
        update.Click += async (_, _) => await StartDownloadAsync(true);
        Closing += async (_, e) =>
        {
            if (activeDownload is not { IsCompleted: false }) return;
            e.Cancel = true;
            if (closingAfterDownload) return;
            closingAfterDownload = true;
            closing.Cancel();
            message.Text = "Cancelando download e finalizando arquivos…";
            try { await activeDownload; } finally { Close(); }
        };
        Closed += (_, _) => closing.Cancel();
        save.IsEnabled = false;
        Opened += async (_, _) => await LoadAsync();
    }

    private void ResetSelection()
    {
        selectedPath.Text = $"Caminho selecionado: {serverPath}\nColeção: {collection}";
        save.Content = "Adicionar mapeamento";
    }
    private static void Put(Grid grid, Control control, int row) { Grid.SetRow(control, row); grid.Children.Add(control); }
    private void Refresh() { list.ItemsSource = null; list.ItemsSource = mappings; remove.IsEnabled = false; }
    private async Task LoadAsync()
    {
        try { mappings = await store.LoadAsync(); ready = true; save.IsEnabled = true; Refresh(); message.Text = "Mapeamentos ficam neste computador e não baixam arquivos automaticamente."; }
        catch (Exception ex) { message.Text = $"Não foi possível carregar os mapeamentos: {ex.Message}"; }
    }
    private async Task AddMappingAsync()
    {
        if (!ready) return;
        try
        {
            var selected = list.SelectedItem as WorkspaceMapping;
            var others = selected is null ? mappings : mappings.Where(x => x != selected).ToList();
            var mapping = WorkspaceMappings.Validate(selected?.Collection ?? collection, selected?.Project ?? project, selected?.ServerPath ?? serverPath, local.Text ?? "", others);
            var updated = others.Append(mapping).ToList();
            save.IsEnabled = false;
            await store.SaveAsync(updated); mappings = updated; Refresh(); local.Text = ""; ResetSelection();
            message.Text = "Mapeamento salvo. Nenhum arquivo foi baixado ou alterado.";
        }
        catch (Exception ex) { message.Text = $"Não foi possível salvar: {ex.Message}"; }
        finally { save.IsEnabled = ready; }
    }
    private async Task PreviewAsync()
    {
        if (!ready || list.SelectedItem is not WorkspaceMapping mapping) return;
        if (!string.Equals(mapping.Collection.TrimEnd('/'), collection.TrimEnd('/'), StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(mapping.Project, currentProject.Name, StringComparison.OrdinalIgnoreCase))
        {
            message.Text = "Conecte à coleção e selecione o projeto do mapeamento antes de verificar.";
            return;
        }
        save.IsEnabled = remove.IsEnabled = preview.IsEnabled = downloadNew.IsEnabled = update.IsEnabled = false;
        list.IsEnabled = newMapping.IsEnabled = false;
        try
        {
            message.Text = "Consultando versão e verificando arquivos locais…";
            var stateStore = new SyncStateStore();
            using var held = stateStore.AcquireLock(mapping);
            var state = await stateStore.LoadAsync(mapping, closing.Token);
            if (state?.Pending is not null || state?.Deletion is not null) throw new IOException("Há uma atualização interrompida; execute Obter atualizações para tentar recuperá-la.");
            var version = await client.GetLatestChangesetAsync(currentProject, closing.Token);
            var items = await client.GetSnapshotAsync(currentProject, mapping.ServerPath, version, closing.Token);
            var inventory = SnapshotInventory.Create(mapping.ServerPath, items);
            var plan = await SyncPreparation.CreatePlanAsync(mapping, state?.Files ?? new(), inventory, false, closing.Token);
            var downloads = plan.Count(x => x.Kind == SyncActionKind.Download);
            var deletes = plan.Count(x => x.Kind == SyncActionKind.Delete);
            var conflicts = plan.Where(x => x.Kind == SyncActionKind.Conflict).ToList();
            var detail = conflicts.Count == 0 ? "" : "\nConflitos: " + string.Join(", ", conflicts.Take(5).Select(x => x.Path)) + (conflicts.Count > 5 ? "…" : "");
            message.Text = $"Versão C{version}: {downloads} para baixar, {deletes} remoção(ões), {conflicts.Count} conflito(s). Nenhum arquivo foi alterado.{detail}";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { message.Text = $"Não foi possível verificar: {ex.Message}"; }
        finally { list.IsEnabled = newMapping.IsEnabled = true; save.IsEnabled = ready; remove.IsEnabled = preview.IsEnabled = downloadNew.IsEnabled = update.IsEnabled = list.SelectedItem is WorkspaceMapping; }
    }

    private async Task DownloadNewAsync(bool includeUpdates)
    {
        if (!ready || list.SelectedItem is not WorkspaceMapping mapping) return;
        if (!string.Equals(mapping.Collection.TrimEnd('/'), collection.TrimEnd('/'), StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(mapping.Project, currentProject.Name, StringComparison.OrdinalIgnoreCase))
        {
            message.Text = "Conecte à coleção e selecione o projeto do mapeamento antes de baixar.";
            return;
        }
        save.IsEnabled = remove.IsEnabled = preview.IsEnabled = downloadNew.IsEnabled = update.IsEnabled = false;
        list.IsEnabled = newMapping.IsEnabled = false;
        var progressActive = true;
        downloadProgress.IsVisible = true; downloadProgress.IsIndeterminate = true; downloadProgress.Value = 0;
        try
        {
            message.Text = "Consultando versão e inventário…";
            var version = await client.GetLatestChangesetAsync(currentProject, closing.Token);
            var items = await client.GetSnapshotAsync(currentProject, mapping.ServerPath, version, closing.Token);
            var inventory = SnapshotInventory.Create(mapping.ServerPath, items);
            var progress = new Progress<DownloadProgress>(value =>
            {
                if (!progressActive) return;
                downloadProgress.IsIndeterminate = false;
                downloadProgress.Value = value.Total == 0 ? 100 : 100.0 * value.Completed / value.Total;
                message.Text = value.CurrentPath is null
                    ? $"{value.Completed} de {value.Total} arquivo(s) concluído(s)."
                    : $"{value.Completed} de {value.Total} concluído(s) · Baixando {value.CurrentPath}";
            });
            var result = await new NewFilesDownloader(new SyncStateStore()).DownloadAsync(mapping, version, inventory,
                (path, output, token) => client.DownloadItemAsync(currentProject, path, version, output, token), progress, closing.Token, includeUpdates: includeUpdates);
            message.Text = $"C{result.Changeset}: {result.Downloaded} arquivo(s) obtido(s); {result.Skipped} alteração(ões) pendente(s). Alterações locais e exclusões pendentes foram preservadas.";
            if (result.Pending.Count > 0 && !closing.IsCancellationRequested) await new PendingChangesWindow(result, mapping, client, currentProject).ShowDialog(this);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { message.Text = $"Download interrompido: {ex.Message}. Arquivos já concluídos foram preservados; verifique antes de tentar novamente."; }
        finally { progressActive = false; downloadProgress.IsIndeterminate = false; downloadProgress.IsVisible = false; list.IsEnabled = newMapping.IsEnabled = true; save.IsEnabled = ready; remove.IsEnabled = preview.IsEnabled = downloadNew.IsEnabled = update.IsEnabled = list.SelectedItem is WorkspaceMapping; }
    }

    private async Task RemoveMappingAsync()
    {
        if (!ready || list.SelectedItem is not WorkspaceMapping selected) return;
        try
        {
            remove.IsEnabled = false; save.IsEnabled = false;
            var updated = mappings.Where(x => x != selected).ToList();
            await store.SaveAsync(updated); mappings = updated; Refresh(); local.Text = ""; ResetSelection();
            message.Text = "Mapeamento removido. Os arquivos locais não foram alterados.";
        }
        catch (Exception ex) { message.Text = $"Não foi possível remover: {ex.Message}"; }
        finally { save.IsEnabled = ready; remove.IsEnabled = list.SelectedItem is WorkspaceMapping; }
    }
}
