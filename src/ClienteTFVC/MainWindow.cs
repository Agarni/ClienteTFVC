using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace ClienteTFVC;

public sealed class MainWindow : Window
{
    private readonly TextBox url = new() { PlaceholderText = "https://servidor/tfs/colecao" };
    private readonly ComboBox authentication = new() { ItemsSource = new[] { "PAT", "Domínio e senha" }, SelectedIndex = 0 };
    private readonly TextBox username = new() { PlaceholderText = "DOMÍNIO\\usuário", IsVisible = false };
    private readonly TextBox token = new() { PlaceholderText = "Token de acesso pessoal (PAT)", PasswordChar = '●' };
    private readonly TextBox password = new() { PlaceholderText = "Senha", PasswordChar = '●', IsVisible = false };
    private readonly Button connect = new() { Content = "Conectar e listar projetos" };
    private readonly ListBox projects = new();
    private readonly ListBox branches = new();
    private readonly ListBox items = new();
    private readonly ListBox localOnly = new() { MaxHeight = 130 };
    private readonly TextBlock localOnlyLabel = new() { Text = "Somente no computador", FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(Color.Parse("#825300")) };
    private readonly TextBlock localOnlyStatus = new() { Text = "Selecione uma pasta para comparar.", TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.Parse("#4A3A20")) };
    private readonly TextBlock currentPath = new() { Text = "Selecione um projeto", TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock mappingOverview = new() { Text = "Carregando mapeamentos…", TextWrapping = TextWrapping.Wrap };
    private readonly CancellationTokenSource shutdown = new();
    private Task? activeDownload;
    private bool closingAfterDownload;
    private readonly Button map = new() { Content = "Mapear pasta…", IsEnabled = false };
    private string? connectedCollection;
    private ConnectionSettings? connectedSettings;
    private readonly SemaphoreSlim connectionSaveLock = new(1, 1);
    private readonly Button up = new() { Content = "↑ Pasta anterior", IsEnabled = false };
    private string? folder;
    private CancellationTokenSource? itemRequest;
    private readonly ProgressBar downloadProgress = new() { IsVisible = false, Height = 8, Minimum = 0, Maximum = 100 };
    private readonly TextBlock status = new() { Text = "Informe a URL da coleção e um PAT com permissão de leitura.", TextWrapping = TextWrapping.Wrap };
    private DevOpsClient? client;
    private CancellationTokenSource? branchRequest;

    public MainWindow()
    {
        Title = "Cliente TFVC";
        Width = 1200; Height = 760; MinWidth = 760; MinHeight = 500;
        var root = new DockPanel();
        var header = new Border { Background = new SolidColorBrush(Color.Parse("#17263D")), Padding = new Avalonia.Thickness(24, 18) };
        var heading = new StackPanel { Spacing = 3 };
        heading.Children.Add(new TextBlock { Text = "CLIENTE TFVC", FontSize = 12, FontWeight = FontWeight.Bold, Foreground = new SolidColorBrush(Color.Parse("#83B8FF")) });
        heading.Children.Add(new TextBlock { Text = "Seu espaço de trabalho", FontSize = 23, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White });
        header.Child = heading; DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);
        var connectionFields = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto"), ColumnDefinitions = new ColumnDefinitions("*,*"), RowSpacing = 8, ColumnSpacing = 8, Margin = new Avalonia.Thickness(0, 8) };
        Add(connectionFields, url, 0, 0, 2);
        Add(connectionFields, authentication, 1, 0, 2);
        var credentials = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,Auto"), ColumnSpacing = 8 };
        Add(credentials, token, 0, 0, 2); Add(credentials, username, 0, 0); Add(credentials, password, 0, 1); Add(credentials, connect, 0, 2);
        Add(connectionFields, credentials, 2, 0, 2);
        var connectionExpander = new Expander { Header = "Conexão com o servidor", IsExpanded = true, Content = connectionFields, Margin = new Avalonia.Thickness(24, 12, 24, 0) };
        DockPanel.SetDock(connectionExpander, Dock.Top); root.Children.Add(connectionExpander);
        var statusContent = new StackPanel { Spacing = 6 };
        statusContent.Children.Add(downloadProgress); statusContent.Children.Add(status);
        var statusBar = new Border { Padding = new Avalonia.Thickness(24, 10), BorderThickness = new Avalonia.Thickness(0, 1, 0, 0), BorderBrush = new SolidColorBrush(Color.Parse("#557D94B0")), Child = statusContent };
        DockPanel.SetDock(statusBar, Dock.Bottom); root.Children.Add(statusBar);
        var mappingsPanel = new Expander { Header = "Mapeamentos locais", IsExpanded = true, Margin = new Avalonia.Thickness(24, 8, 24, 0),
            Content = new ScrollViewer { MaxHeight = 100, Content = mappingOverview } };
        DockPanel.SetDock(mappingsPanel, Dock.Top); root.Children.Add(mappingsPanel);
        var layout = new Grid { Margin = new Avalonia.Thickness(24, 16, 24, 20), ColumnDefinitions = new ColumnDefinitions("2*,5,3*,5,4*"), ColumnSpacing = 4 };
        var projectPanel = new DockPanel { MinWidth = 100 };
        var branchPanel = new DockPanel { MinWidth = 120 };
        var projectLabel = new TextBlock { Text = "PROJETOS", FontSize = 12, FontWeight = FontWeight.Bold, Margin = new Avalonia.Thickness(0, 0, 0, 10) };
        var branchLabel = new TextBlock { Text = "BRANCHES", FontSize = 12, FontWeight = FontWeight.Bold, Margin = new Avalonia.Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(projectLabel, Dock.Top); DockPanel.SetDock(branchLabel, Dock.Top);
        projectPanel.Children.Add(projectLabel); projectPanel.Children.Add(projects);
        branchPanel.Children.Add(branchLabel); branchPanel.Children.Add(branches);
        var itemPanel = new DockPanel { MinWidth = 180 };
        var itemHeader = new StackPanel { Spacing = 8, Margin = new Avalonia.Thickness(0, 0, 0, 10) };
        itemHeader.Children.Add(new TextBlock { Text = "EXPLORADOR TFVC", FontSize = 12, FontWeight = FontWeight.Bold });
        itemHeader.Children.Add(currentPath);
        var actions = new WrapPanel(); actions.Children.Add(up); map.Margin = new Avalonia.Thickness(8, 0, 0, 0); actions.Children.Add(map); itemHeader.Children.Add(actions);
        DockPanel.SetDock(itemHeader, Dock.Top); itemPanel.Children.Add(itemHeader);
        var localPanelContent = new StackPanel { Spacing = 5 };
        localPanelContent.Children.Add(localOnlyLabel); localPanelContent.Children.Add(localOnlyStatus); localPanelContent.Children.Add(localOnly);
        var localPanel = new Border { Background = new SolidColorBrush(Color.Parse("#FFF3D2")), Padding = new Avalonia.Thickness(10), Margin = new Avalonia.Thickness(0, 10, 0, 0), Child = localPanelContent };
        DockPanel.SetDock(localPanel, Dock.Bottom); itemPanel.Children.Add(localPanel); itemPanel.Children.Add(items);
        Add(layout, projectPanel, 0, 0); Add(layout, new GridSplitter { ResizeDirection = GridResizeDirection.Columns, Width = 5 }, 0, 1);
        Add(layout, branchPanel, 0, 2); Add(layout, new GridSplitter { ResizeDirection = GridResizeDirection.Columns, Width = 5 }, 0, 3); Add(layout, itemPanel, 0, 4);
        root.Children.Add(layout); Content = root;
        map.Click += async (_, _) =>
        {
            if (connectedCollection is not null && projects.SelectedItem is ProjectInfo project && folder is not null)
            {
                await new MappingsWindow(client!, project, connectedCollection, folder).ShowDialog(this);
                await RefreshMappingsAsync();
                if (folder is not null) await LoadItemsAsync(folder);
            }
        };
        ConfigureContextMenu(branches, () => (branches.SelectedItem as BranchInfo)?.Path);
        ConfigureContextMenu(items, () => (items.SelectedItem as TfvcItem) is { IsFolder: true } item ? item.Path : null);
        ConfigureLocalContextMenu();
        authentication.SelectionChanged += (_, _) =>
        {
            var domain = authentication.SelectedIndex == 1;
            token.IsVisible = !domain;
            username.IsVisible = password.IsVisible = domain;
        };
        connect.Click += async (_, _) => await ConnectAsync();
        projects.SelectionChanged += async (_, _) =>
        {
            itemRequest?.Cancel(); items.ItemsSource = null; localOnly.ItemsSource = null; localOnlyStatus.Text = "Selecione uma pasta para comparar."; folder = null; up.IsEnabled = false; map.IsEnabled = false;
            if (projects.SelectedItem is ProjectInfo project)
            {
                _ = LoadItemsAsync("$/" + project.Name);
                if (connectedSettings is not null)
                {
                    connectedSettings = connectedSettings with { LastProjectId = project.Id };
                    _ = SaveConnectionSettingsAsync();
                }
            }
            else currentPath.Text = "Selecione um projeto";
            await LoadBranchesAsync();
        };
        branches.SelectionChanged += async (_, _) => { if (branches.SelectedItem is BranchInfo branch) await LoadItemsAsync(branch.Path); };
        items.DoubleTapped += async (_, _) => { if (items.SelectedItem is TfvcItem { IsFolder: true } item) await LoadItemsAsync(item.Path); };
        up.Click += async (_, _) =>
        {
            if (folder is null || projects.SelectedItem is not ProjectInfo project) return;
            var root = "$/" + project.Name;
            if (folder.Length <= root.Length) return;
            var index = folder.LastIndexOf('/');
            if (index >= root.Length) await LoadItemsAsync(folder[..index]);
        };
        Opened += async (_, _) => { await RefreshMappingsAsync(); await LoadSettingsAsync(); };
        Closing += async (_, e) =>
        {
            if (activeDownload is not { IsCompleted: false }) return;
            e.Cancel = true;
            if (closingAfterDownload) return;
            closingAfterDownload = true;
            shutdown.Cancel();
            status.Text = "Cancelando download e finalizando arquivos…";
            try { await activeDownload; } finally { Close(); }
        };
        Closed += (_, _) => { shutdown.Cancel(); branchRequest?.Cancel(); itemRequest?.Cancel(); client?.Dispose(); };
    }

    private void ConfigureContextMenu(ListBox list, Func<string?> selectedPath)
    {
        var download = new MenuItem { Header = "Baixar arquivos novos nesta pasta" };
        var update = new MenuItem { Header = "Obter atualizações nesta pasta" };
        var manage = new MenuItem { Header = "Mapear ou gerenciar mapeamentos…" };
        var menu = new ContextMenu { ItemsSource = new object[] { download, update, new Separator(), manage } };
        list.ContextMenu = menu;
        list.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(list).Properties.IsRightButtonPressed) return;
            var container = (e.Source as Avalonia.Visual)?.FindAncestorOfType<ListBoxItem>(true);
            list.SelectedItem = container?.Content;
        }, RoutingStrategies.Tunnel);
        menu.Opening += (_, _) => { download.IsEnabled = update.IsEnabled = selectedPath() is not null; manage.IsEnabled = selectedPath() is not null; };
        async Task StartAsync(bool includeUpdates)
        {
            var path = selectedPath();
            if (path is null || activeDownload is { IsCompleted: false }) return;
            activeDownload = DownloadPathAsync(path, includeUpdates);
            try { await activeDownload; } finally { activeDownload = null; }
        }
        download.Click += async (_, _) => await StartAsync(false);
        update.Click += async (_, _) => await StartAsync(true);
        manage.Click += async (_, _) =>
        {
            var path = selectedPath();
            if (path is null || connectedCollection is null || client is null || projects.SelectedItem is not ProjectInfo project) return;
            await new MappingsWindow(client, project, connectedCollection, path).ShowDialog(this);
            await RefreshMappingsAsync();
            if (folder is not null) await LoadItemsAsync(folder);
        };
    }

    private void ConfigureLocalContextMenu()
    {
        var open = new MenuItem { Header = "Abrir pasta no computador" };
        var details = new MenuItem { Header = "Ver detalhes e revisar" };
        var menu = new ContextMenu { ItemsSource = new object[] { open, details } };
        localOnly.ContextMenu = menu;
        localOnly.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(localOnly).Properties.IsRightButtonPressed) return;
            var container = (e.Source as Avalonia.Visual)?.FindAncestorOfType<ListBoxItem>(true);
            localOnly.SelectedItem = container?.Content;
        }, RoutingStrategies.Tunnel);
        menu.Opening += (_, _) => open.IsEnabled = details.IsEnabled = localOnly.SelectedItem is LocalOnlyFolder;
        open.Click += (_, _) =>
        {
            if (localOnly.SelectedItem is not LocalOnlyFolder selected) return;
            try { Process.Start(new ProcessStartInfo(selected.LocalPath) { UseShellExecute = true }); }
            catch (Exception ex) { localOnlyStatus.Text = $"Não foi possível abrir a pasta: {ex.Message}"; }
        };
        details.Click += async (_, _) =>
        {
            if (localOnly.SelectedItem is LocalOnlyFolder selected)
                await new LocalOnlyDetailsWindow(selected).ShowDialog(this);
        };
    }

    private async Task RefreshMappingsAsync()
    {
        try
        {
            var mappings = await new WorkspaceMappings().LoadAsync();
            mappingOverview.Text = mappings.Count == 0 ? "Nenhum mapeamento configurado." :
                string.Join("\n", mappings.Select(x => $"{x.Collection}  ·  {x.ServerPath}  →  {x.LocalPath}"));
        }
        catch (Exception ex) { mappingOverview.Text = $"Não foi possível carregar os mapeamentos: {ex.Message}"; }
    }

    private async Task DownloadPathAsync(string path, bool includeUpdates)
    {
        if (client is null || connectedCollection is null || projects.SelectedItem is not ProjectInfo project) return;
        var activeClient = client;
        connect.IsEnabled = projects.IsEnabled = branches.IsEnabled = items.IsEnabled = map.IsEnabled = false;
        var progressActive = true;
        downloadProgress.IsVisible = true; downloadProgress.IsIndeterminate = true; downloadProgress.Value = 0;
        try
        {
            var mappings = await new WorkspaceMappings().LoadAsync();
            var mapping = mappings.FirstOrDefault(x =>
                string.Equals(x.Collection.TrimEnd('/'), connectedCollection.TrimEnd('/'), StringComparison.OrdinalIgnoreCase) &&
                string.Equals(x.Project, project.Name, StringComparison.OrdinalIgnoreCase) &&
                (string.Equals(path.TrimEnd('/'), x.ServerPath.TrimEnd('/'), StringComparison.OrdinalIgnoreCase) ||
                 path.StartsWith(x.ServerPath.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase)));
            if (mapping is null) { status.Text = "Nenhum mapeamento cobre esta pasta. Use o menu para mapeá-la primeiro."; return; }
            status.Text = $"Consultando {path}…";
            var version = await activeClient.GetLatestChangesetAsync(project, shutdown.Token);
            var itemsAtVersion = await activeClient.GetSnapshotAsync(project, path, version, shutdown.Token);
            var selected = SnapshotInventory.Create(path, itemsAtVersion);
            var root = mapping.ServerPath.TrimEnd('/');
            var prefix = path.TrimEnd('/').Length == root.Length ? "" : path.TrimEnd('/')[(root.Length + 1)..] + "/";
            var inventory = selected.ToDictionary(x => prefix + x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase);
            var progress = new Progress<DownloadProgress>(value =>
            {
                if (!progressActive) return;
                downloadProgress.IsIndeterminate = false;
                downloadProgress.Value = value.Total == 0 ? 100 : 100.0 * value.Completed / value.Total;
                status.Text = value.CurrentPath is null
                    ? $"{value.Completed} de {value.Total} arquivo(s) concluído(s)."
                    : $"{value.Completed} de {value.Total} concluído(s) · Baixando {value.CurrentPath}";
            });
            var result = await new NewFilesDownloader(new SyncStateStore()).DownloadAsync(mapping, version, inventory,
                (serverPath, output, token) => activeClient.DownloadItemAsync(project, serverPath, version, output, token), progress, shutdown.Token, path, includeUpdates);
            status.Text = $"C{version}: {result.Downloaded} arquivo(s) obtido(s) para {mapping.LocalPath}; {result.Skipped} alteração(ões) pendente(s).";
            if (result.Pending.Count > 0 && !shutdown.IsCancellationRequested) await new PendingChangesWindow(result, mapping, activeClient, project).ShowDialog(this);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { status.Text = $"Download interrompido: {ex.Message}. Arquivos existentes foram preservados."; }
        finally { progressActive = false; downloadProgress.IsIndeterminate = false; downloadProgress.IsVisible = false; connect.IsEnabled = projects.IsEnabled = branches.IsEnabled = items.IsEnabled = true; map.IsEnabled = folder is not null; }
    }

    private static void Add(Grid grid, Control control, int row, int column, int span = 1)
    {
        Grid.SetRow(control, row); Grid.SetColumn(control, column); Grid.SetColumnSpan(control, span); grid.Children.Add(control);
    }

    private async Task LoadSettingsAsync()
    {
        connect.IsEnabled = false;
        try
        {
            var saved = await ConnectionStore.LoadAsync();
            if (saved is null || shutdown.IsCancellationRequested) return;
            url.Text = saved.Url;
            authentication.SelectedIndex = saved.Authentication == 1 ? 1 : 0;
            username.Text = saved.Username;
            if (authentication.SelectedIndex == 1) password.Text = saved.Secret;
            else token.Text = saved.Secret;
            status.Text = "Conectando com os dados salvos…";
            await ConnectAsync(saved.LastProjectId);
        }
        catch (Exception ex) { status.Text = $"Não foi possível recuperar os dados de conexão: {ex.Message}"; }
        finally { connect.IsEnabled = true; }
    }

    private async Task SaveConnectionSettingsAsync()
    {
        await connectionSaveLock.WaitAsync();
        try
        {
            if (connectedSettings is not null) await ConnectionStore.SaveAsync(connectedSettings);
        }
        catch (Exception ex) { if (!shutdown.IsCancellationRequested) status.Text = $"Não foi possível salvar os dados de conexão: {ex.Message}"; }
        finally { connectionSaveLock.Release(); }
    }

    private async Task ConnectAsync(string? projectToRestore = null)
    {
        var domain = authentication.SelectedIndex == 1;
        if (!Uri.TryCreate(url.Text?.Trim(), UriKind.Absolute, out var uri) ||
            (domain ? string.IsNullOrWhiteSpace(username.Text) || string.IsNullOrEmpty(password.Text) : string.IsNullOrWhiteSpace(token.Text)))
        { status.Text = "Informe a URL e as credenciais selecionadas."; return; }
        var enteredUsername = username.Text?.Trim() ?? "";
        var enteredSecret = domain ? password.Text! : token.Text!;
        connect.IsEnabled = false;
        var previousSettings = connectedSettings;
        branchRequest?.Cancel(); itemRequest?.Cancel(); connectedCollection = null; connectedSettings = null; map.IsEnabled = false; projects.ItemsSource = null; branches.ItemsSource = null;
        client?.Dispose(); client = null;
        try
        {
            client = domain
                ? new DevOpsClient(uri, null, enteredUsername, enteredSecret)
                : new DevOpsClient(uri, enteredSecret);
            status.Text = "Consultando projetos...";
            var list = await client.GetProjectsAsync(shutdown.Token);
            connectedCollection = uri.AbsoluteUri.TrimEnd('/');
            projectToRestore ??= previousSettings is not null && string.Equals(previousSettings.Url.TrimEnd('/'), connectedCollection, StringComparison.OrdinalIgnoreCase)
                ? previousSettings.LastProjectId : null;
            connectedSettings = new ConnectionSettings(uri.AbsoluteUri, domain ? 1 : 0, enteredUsername, enteredSecret, projectToRestore);
            projects.ItemsSource = list;
            status.Text = $"{list.Count} projeto(s) acessível(is). Selecione um projeto.";
            var lastProject = ProjectSelection.Find(list, projectToRestore);
            if (lastProject is not null) projects.SelectedItem = lastProject;
            else if (!string.IsNullOrEmpty(projectToRestore)) status.Text = $"{list.Count} projeto(s) acessível(is). O último projeto não está disponível; selecione outro.";
            await SaveConnectionSettingsAsync();
        }
        catch (OperationCanceledException) when (shutdown.IsCancellationRequested) { client?.Dispose(); client = null; }
        catch (Exception ex) { status.Text = $"Não foi possível conectar: {ex.Message}"; client?.Dispose(); client = null; }
        finally { connect.IsEnabled = true; }
    }

    private async Task LoadItemsAsync(string path)
    {
        itemRequest?.Cancel();
        if (client is null || projects.SelectedItem is not ProjectInfo project) return;
        using var request = new CancellationTokenSource();
        map.IsEnabled = false;
        localOnly.ItemsSource = null;
        localOnlyStatus.Text = "Consultando o servidor…";
        itemRequest = request;
        try
        {
            currentPath.Text = $"Carregando {path}...";
            var result = await client.GetItemsAsync(project, path, request.Token);
            if (request.IsCancellationRequested) return;
            folder = path; currentPath.Text = path; items.ItemsSource = result; map.IsEnabled = true;
            up.IsEnabled = path.Length > ("$/" + project.Name).Length;
            try
            {
                var mappings = await new WorkspaceMappings().LoadAsync();
                var collection = connectedCollection ?? "";
                var comparison = await Task.Run(() => LocalFolderComparison.Find(collection, project.Name, path, result, mappings, request.Token), request.Token);
                if (request.IsCancellationRequested) return;
                localOnly.ItemsSource = comparison;
                localOnlyStatus.Text = comparison.Count == 0 ? "Nenhuma pasta somente local encontrada nos mapeamentos aplicáveis." : $"{comparison.Count} pasta(s) sem correspondência no servidor. Use o menu de contexto para revisar.";
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { if (!request.IsCancellationRequested) localOnlyStatus.Text = $"Não foi possível comparar as pastas locais: {ex.Message}"; }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!request.IsCancellationRequested) { currentPath.Text = $"Erro ao abrir {path}: {ex.Message}"; localOnlyStatus.Text = "Comparação indisponível: não foi possível consultar o servidor."; } }
        finally { if (ReferenceEquals(itemRequest, request)) itemRequest = null; }
    }

    private async Task LoadBranchesAsync()
    {
        branchRequest?.Cancel();
        branches.ItemsSource = null;
        if (client is null || projects.SelectedItem is not ProjectInfo project) return;
        using var request = new CancellationTokenSource();
        branchRequest = request;
        try
        {
            status.Text = $"Consultando branches de {project.Name}...";
            var list = await client.GetBranchesAsync(project, request.Token);
            if (request.IsCancellationRequested) return;
            branches.ItemsSource = list;
            status.Text = $"{list.Count} branch(es) TFVC em {project.Name}.";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!request.IsCancellationRequested) status.Text = $"Não foi possível listar branches: {ex.Message}"; }
        finally { if (ReferenceEquals(branchRequest, request)) branchRequest = null; }
    }
}
