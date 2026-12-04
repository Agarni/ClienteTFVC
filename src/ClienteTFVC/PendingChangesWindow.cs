using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace ClienteTFVC;

internal sealed class PendingChangesWindow : Window
{
    private readonly WorkspaceMapping mapping;
    private readonly DevOpsClient client;
    private readonly ProjectInfo project;
    private readonly ListBox list = new() { SelectionMode = SelectionMode.Multiple };
    private readonly TextBlock message = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button merge = new() { Content = "Mesclar alterações…", IsEnabled = false };
    private readonly Button replace = new() { Content = "Usar versão do servidor…", IsEnabled = false };
    private readonly Button removeConflict = new() { Content = "Excluir conflito local…", IsEnabled = false };
    private readonly Button remove = new() { Content = "Excluir selecionados…", IsEnabled = false };
    private readonly List<PendingItem> items;
    private IReadOnlyDictionary<string, TfvcRename> renames = new Dictionary<string, TfvcRename>();
    private bool deleting;

    public PendingChangesWindow(DownloadResult result, WorkspaceMapping mapping, DevOpsClient client, ProjectInfo project)
    {
        this.mapping = mapping; this.client = client; this.project = project;
        items = result.Pending.Select(x => new PendingItem(x)).ToList();
        Title = "Alterações pendentes";
        Width = 760; Height = 500; MinWidth = 500; MinHeight = 320;
        var layout = new Grid { Margin = new Thickness(24), RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto"), RowSpacing = 12 };
        Add(layout, new TextBlock { Text = "Alterações pendentes", FontSize = 22, FontWeight = FontWeight.SemiBold }, 0);
        Add(layout, new TextBlock { Text = $"C{result.Changeset}: {result.Downloaded} arquivo(s) obtido(s). Os itens abaixo foram preservados. Um item removido pode ter sido renomeado no servidor; confira antes de excluir.", TextWrapping = TextWrapping.Wrap }, 1);
        Refresh(); Add(layout, list, 2); Add(layout, message, 3);
        var buttons = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var close = new Button { Content = "Fechar" };
        var selectDeletions = new Button { Content = "Selecionar exclusões" };
        var findRenames = new Button { Content = "Identificar renomeações" };
        selectDeletions.Click += (_, _) => { list.SelectedItems?.Clear(); foreach (var item in items.Where(x => x.Action.Kind == SyncActionKind.Delete)) list.SelectedItems?.Add(item); };
        foreach (var button in new[] { findRenames, selectDeletions, merge, replace, removeConflict, remove, close }) { button.Margin = new Thickness(4); buttons.Children.Add(button); }
        Add(layout, buttons, 4);
        list.SelectionChanged += (_, _) => UpdateButtons();
        close.Click += (_, _) => Close();
        Closing += (_, e) => { if (deleting) e.Cancel = true; };
        remove.Click += async (_, _) =>
        {
            var selected = list.SelectedItems?.OfType<PendingItem>().Where(x => x.Action.Kind == SyncActionKind.Delete).ToList() ?? [];
            if (selected.Count == 0) return;
            var confirm = new ConfirmDeletionWindow(selected.Select(x => x.Action.Path).ToList());
            if (!await confirm.ShowDialog<bool>(this)) return;
            deleting = true;
            list.IsEnabled = merge.IsEnabled = remove.IsEnabled = replace.IsEnabled = removeConflict.IsEnabled = findRenames.IsEnabled = selectDeletions.IsEnabled = close.IsEnabled = false;
            var removed = new List<PendingItem>();
            var failures = new List<string>();
            try
            {
                message.Text = "Consultando o servidor para as exclusões selecionadas…";
                var batch = await PendingDeletionService.DeleteBatchConfirmedAsync(new SyncStateStore(), mapping,
                    selected.Select(x => x.Action.Path).ToList(), async token =>
                    {
                        var version = await client.GetLatestChangesetAsync(project, token);
                        var snapshot = await client.GetSnapshotAsync(project, mapping.ServerPath, version, token);
                        return SnapshotInventory.Create(mapping.ServerPath, snapshot);
                    }, CancellationToken.None);
                removed.AddRange(selected.Where(x => batch.Removed.Contains(x.Action.Path, StringComparer.Ordinal)));
                failures.AddRange(batch.Failures.Select(x => $"{x.Key}: {x.Value}"));
                foreach (var item in removed) items.Remove(item);
                Refresh();
                message.Text = $"{removed.Count} arquivo(s) removido(s)." + (failures.Count == 0 ? "" : $" {failures.Count} não removido(s):\n" + string.Join("\n", failures));
            }
            catch (Exception ex) { message.Text = $"Operação interrompida: {ex.Message}. Nenhuma exclusão foi iniciada."; }
            finally { deleting = false; list.IsEnabled = findRenames.IsEnabled = selectDeletions.IsEnabled = close.IsEnabled = true; UpdateButtons(); }
        };
        replace.Click += async (_, _) =>
        {
            if (list.SelectedItems?.Count != 1 || list.SelectedItem is not PendingItem { Action.Kind: SyncActionKind.Conflict } selected) return;
            try
            {
                string? hash;
                try { hash = await ConflictResolutionService.FingerprintAsync(mapping, selected.Action.Path, CancellationToken.None); }
                catch (FileNotFoundException) { hash = null; }
                catch (DirectoryNotFoundException) { hash = null; }
                var confirm = new ConfirmReplacementWindow(selected.Action.Path, hash is null);
                if (!await confirm.ShowDialog<bool>(this)) return;
                deleting = true;
                list.IsEnabled = merge.IsEnabled = remove.IsEnabled = replace.IsEnabled = removeConflict.IsEnabled = findRenames.IsEnabled = selectDeletions.IsEnabled = close.IsEnabled = false;
                message.Text = "Consultando a versão atual e verificando o arquivo local…";
                var version = await client.GetLatestChangesetAsync(project, CancellationToken.None);
                var snapshot = await client.GetSnapshotAsync(project, mapping.ServerPath, version, CancellationToken.None);
                var inventory = SnapshotInventory.Create(mapping.ServerPath, snapshot);
                if (!inventory.TryGetValue(selected.Action.Path, out var remote))
                    throw new InvalidOperationException("O arquivo não existe na versão atual do servidor.");
                Task Download(Stream output, CancellationToken token) => client.DownloadItemAsync(project, mapping.ServerPath.TrimEnd('/') + "/" + selected.Action.Path, version, output, token);
                if (hash is null)
                    await ConflictResolutionService.RestoreMissingAsync(new SyncStateStore(), mapping, selected.Action.Path, remote.Version, Download, CancellationToken.None);
                else
                    await ConflictResolutionService.ReplaceConfirmedAsync(new SyncStateStore(), mapping, selected.Action.Path, hash, remote.Version, Download, CancellationToken.None);
                items.Remove(selected); Refresh(); message.Text = "Arquivo substituído pela versão do servidor.";
            }
            catch (Exception ex) { message.Text = $"Operação interrompida: {ex.Message}"; }
            finally { deleting = false; list.IsEnabled = findRenames.IsEnabled = selectDeletions.IsEnabled = close.IsEnabled = true; UpdateButtons(); }
        };
        merge.Click += async (_, _) =>
        {
            if (list.SelectedItems?.Count != 1 || list.SelectedItem is not PendingItem { Action.Kind: SyncActionKind.Conflict } selected) return;
            deleting = true;
            list.IsEnabled = merge.IsEnabled = remove.IsEnabled = replace.IsEnabled = removeConflict.IsEnabled = findRenames.IsEnabled = selectDeletions.IsEnabled = close.IsEnabled = false;
            try
            {
                message.Text = "Preparando versões para mesclagem…";
                var version = await client.GetLatestChangesetAsync(project, CancellationToken.None);
                var snapshot = await client.GetSnapshotAsync(project, mapping.ServerPath, version, CancellationToken.None);
                var inventory = SnapshotInventory.Create(mapping.ServerPath, snapshot);
                if (!inventory.TryGetValue(selected.Action.Path, out var remote)) throw new InvalidOperationException("O arquivo não existe no servidor.");
                var serverPath = mapping.ServerPath.TrimEnd('/') + "/" + selected.Action.Path;
                var store = new SyncStateStore();
                var preview = await MergePreparation.CreateAsync(store, mapping, selected.Action.Path, remote.Version,
                    (revision, output, token) => client.DownloadItemAsync(project, serverPath, revision, output, token), CancellationToken.None);
                var resultText = await new MergePreviewWindow(selected.Action.Path, preview).ShowDialog<string?>(this);
                if (resultText is null) { message.Text = "Mesclagem cancelada; o arquivo local foi preservado."; return; }
                message.Text = "Verificando novamente o servidor e o arquivo local…";
                var latest = await client.GetLatestChangesetAsync(project, CancellationToken.None);
                var current = SnapshotInventory.Create(mapping.ServerPath, await client.GetSnapshotAsync(project, mapping.ServerPath, latest, CancellationToken.None));
                if (!current.TryGetValue(selected.Action.Path, out var latestFile) || latestFile.Version != preview.RemoteVersion)
                    throw new IOException("A versão do servidor mudou após a prévia; gere uma nova mesclagem.");
                var bytes = TextMerge.Encode(resultText, preview.LocalBom);
                await ConflictResolutionService.ReplaceConfirmedAsync(store, mapping, selected.Action.Path, preview.LocalHash, preview.RemoteVersion,
                    (output, token) => output.WriteAsync(bytes, token).AsTask(), CancellationToken.None, preview.RemoteHash, preview.Previous);
                items.Remove(selected); Refresh(); message.Text = "Mesclagem aplicada. As alterações mescladas permanecem locais.";
            }
            catch (Exception ex) { message.Text = $"Não foi possível mesclar: {ex.Message}"; }
            finally { deleting = false; list.IsEnabled = findRenames.IsEnabled = selectDeletions.IsEnabled = close.IsEnabled = true; UpdateButtons(); }
        };
        removeConflict.Click += async (_, _) =>
        {
            if (list.SelectedItems?.Count != 1 || list.SelectedItem is not PendingItem { Action.Kind: SyncActionKind.Conflict } selected) return;
            try
            {
                var hash = await ConflictResolutionService.FingerprintAsync(mapping, selected.Action.Path, CancellationToken.None);
                var confirm = new ConfirmDeletionWindow([selected.Action.Path], true);
                if (!await confirm.ShowDialog<bool>(this)) return;
                deleting = true;
                list.IsEnabled = merge.IsEnabled = remove.IsEnabled = replace.IsEnabled = removeConflict.IsEnabled = findRenames.IsEnabled = selectDeletions.IsEnabled = close.IsEnabled = false;
                message.Text = "Verificando o servidor e o arquivo local…";
                await PendingDeletionService.DeleteConfirmedAsync(new SyncStateStore(), mapping, selected.Action.Path, async token =>
                {
                    var version = await client.GetLatestChangesetAsync(project, token);
                    var snapshot = await client.GetSnapshotAsync(project, mapping.ServerPath, version, token);
                    return !SnapshotInventory.Create(mapping.ServerPath, snapshot).ContainsKey(selected.Action.Path);
                }, CancellationToken.None, hash);
                items.Remove(selected); Refresh(); message.Text = "Arquivo local removido.";
            }
            catch (Exception ex) { message.Text = $"Operação interrompida: {ex.Message}"; }
            finally { deleting = false; list.IsEnabled = findRenames.IsEnabled = selectDeletions.IsEnabled = close.IsEnabled = true; UpdateButtons(); }
        };
        findRenames.Click += async (_, _) =>
        {
            deleting = true;
            list.IsEnabled = findRenames.IsEnabled = selectDeletions.IsEnabled = merge.IsEnabled = remove.IsEnabled = removeConflict.IsEnabled = replace.IsEnabled = close.IsEnabled = false;
            try
            {
                var store = new SyncStateStore();
                SyncState? state;
                using (store.AcquireLock(mapping)) state = await store.LoadAsync(mapping);
                var tracked = items.Where(x => state?.Files.ContainsKey(x.Action.Path) == true).ToList();
                if (state is null || tracked.Count == 0) throw new InvalidOperationException("Não há arquivos rastreados pendentes para consultar.");
                var from = tracked.Min(x => state.Files[x.Action.Path].Version);
                message.Text = "Consultando histórico de renomeações…";
                var version = await client.GetLatestChangesetAsync(project, CancellationToken.None);
                var snapshot = await client.GetSnapshotAsync(project, mapping.ServerPath, version, CancellationToken.None);
                var inventory = SnapshotInventory.Create(mapping.ServerPath, snapshot);
                var history = await client.GetRenamesAsync(project, mapping.ServerPath, from, version, CancellationToken.None);
                renames = RenameReview.Find(mapping.ServerPath, tracked.Select(x => x.Action.Path), inventory, history);
                foreach (var item in items) item.Rename = renames.GetValueOrDefault(item.Action.Path);
                Refresh();
                message.Text = $"{renames.Count} relação(ões) de renomeação identificada(s) no histórico. Confira os caminhos antes de excluir arquivos.";
            }
            catch (Exception ex) { message.Text = $"Não foi possível consultar as renomeações: {ex.Message}. As pendências foram preservadas."; }
            finally { deleting = false; list.IsEnabled = findRenames.IsEnabled = selectDeletions.IsEnabled = close.IsEnabled = true; UpdateButtons(); }
        };
        Content = layout;
        DialogAppearance.Apply(this, [list], [findRenames, selectDeletions, merge, replace, removeConflict, remove, close]);
    }

    private void UpdateButtons()
    {
        var selected = list.SelectedItems?.OfType<PendingItem>().ToList() ?? [];
        remove.IsEnabled = selected.Any(x => x.Action.Kind == SyncActionKind.Delete);
        replace.IsEnabled = selected.Count == 1 && selected[0].Action.Kind == SyncActionKind.Conflict;
        removeConflict.IsEnabled = merge.IsEnabled = replace.IsEnabled;
    }

    private void Refresh() { list.ItemsSource = null; list.ItemsSource = items; }
    private sealed record PendingItem(SyncAction Action)
    {
        public TfvcRename? Rename { get; set; }
        public override string ToString() => Rename is not null ? $"Renomeação no histórico C{Rename.Changeset}: {Action.Path} → {Rename.Destination}" : Action.Kind switch
        {
            SyncActionKind.Delete => $"Removido no servidor — arquivo local preservado: {Action.Path}",
            SyncActionKind.Conflict => $"Conflito local — verifique o arquivo: {Action.Path}",
            _ => $"Atualização pendente — use Obter atualizações: {Action.Path}"
        };
    }
    private static void Add(Grid grid, Control control, int row) { Grid.SetRow(control, row); grid.Children.Add(control); }
}

internal sealed class ConfirmDeletionWindow : Window
{
    public ConfirmDeletionWindow(IReadOnlyList<string> paths, bool modified = false)
    {
        Title = "Confirmar exclusão"; Width = 600; Height = 400;
        var content = new StackPanel { Margin = new Thickness(24), Spacing = 16 };
        content.Children.Add(new TextBlock { Text = modified ? "Excluir o arquivo local modificado abaixo? Suas alterações serão perdidas. A exclusão só será realizada se ele continuar ausente no servidor." : $"Excluir {paths.Count} arquivo(s) local(is) abaixo? Eles serão removidos deste computador.", TextWrapping = TextWrapping.Wrap });
        var fileList = new ListBox { ItemsSource = paths, Height = 210 };
        content.Children.Add(fileList);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        var cancel = new Button { Content = "Cancelar" }; var confirm = new Button { Content = "Excluir selecionados" };
        cancel.Click += (_, _) => Close(false); confirm.Click += (_, _) => Close(true);
        buttons.Children.Add(cancel); buttons.Children.Add(confirm); content.Children.Add(buttons); Content = content;
        DialogAppearance.Apply(this, [fileList], [cancel, confirm]);
    }
}

internal sealed class ConfirmReplacementWindow : Window
{
    public ConfirmReplacementWindow(string path, bool missing = false)
    {
        Title = "Confirmar substituição"; Width = 560; Height = 240; CanResize = false;
        var content = new StackPanel { Margin = new Thickness(24), Spacing = 16 };
        content.Children.Add(new TextBlock { Text = missing ? $"Restaurar o arquivo local ausente usando a versão atual do servidor?\n\n{path}" : $"Substituir o arquivo local pela versão atual do servidor? As alterações locais neste arquivo serão perdidas:\n\n{path}", TextWrapping = TextWrapping.Wrap });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        var cancel = new Button { Content = "Cancelar" }; var confirm = new Button { Content = "Substituir arquivo" };
        cancel.Click += (_, _) => Close(false); confirm.Click += (_, _) => Close(true);
        buttons.Children.Add(cancel); buttons.Children.Add(confirm); content.Children.Add(buttons); Content = content;
        DialogAppearance.Apply(this, [], [cancel, confirm]);
    }
}
