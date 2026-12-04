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
    private readonly Button connect = new() { Content = "Conectar" };
    private readonly Expander connectionExpander = new() { Header = "Conexão com o servidor", IsExpanded = true, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Top, HorizontalContentAlignment = HorizontalAlignment.Stretch };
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
    private bool refreshingBranches;

    public MainWindow()
    {
        Title = "Cliente TFVC";
        Width = 1280; Height = 820; MinWidth = 800; MinHeight = 560;
        var ink = Brush("#1B2B42");
        var muted = Brush("#687991");
        var line = Brush("#E2E9F2");
        var root = new DockPanel { Background = Brush("#F2F5FA") };

        var header = new Border { Background = Brush("#14243B"), Padding = new Avalonia.Thickness(28, 19) };
        var headerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 14 };
        var mark = new Border { Width = 42, Height = 42, CornerRadius = new Avalonia.CornerRadius(12), Background = Brush("#3478E5"),
            Child = new TextBlock { Text = "T", Foreground = Brushes.White, FontSize = 21, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        var heading = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        heading.Children.Add(new TextBlock { Text = "Cliente TFVC", FontSize = 19, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White });
        heading.Children.Add(new TextBlock { Text = "Azure DevOps  /  Controle de versão", FontSize = 12, Foreground = Brush("#AFC0D8") });
        var themeIcon = new Avalonia.Controls.Shapes.Path { Width = 18, Height = 18, Stretch = Stretch.Uniform, Fill = Brushes.White };
        var themeButton = new Button { Content = themeIcon, VerticalAlignment = VerticalAlignment.Center,
            Background = Brush("#304967"), Padding = new Avalonia.Thickness(10), CornerRadius = new Avalonia.CornerRadius(10) };
        Add(headerGrid, mark, 0, 0); Add(headerGrid, heading, 0, 1); Add(headerGrid, themeButton, 0, 2);
        header.Child = headerGrid; DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);

        var connectionFields = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnDefinitions = new ColumnDefinitions("2*,*"), RowSpacing = 8, ColumnSpacing = 8, Margin = new Avalonia.Thickness(0, 8, 0, 0) };
        url.HorizontalAlignment = HorizontalAlignment.Stretch;
        authentication.HorizontalAlignment = HorizontalAlignment.Stretch;
        authentication.Padding = new Avalonia.Thickness(12, 8);
        authentication.MinHeight = 40;
        authentication.CornerRadius = new Avalonia.CornerRadius(8);
        Avalonia.Automation.AutomationProperties.SetName(authentication, "Método de autenticação");
        Add(connectionFields, url, 0, 0);
        Add(connectionFields, authentication, 0, 1);
        var credentials = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,Auto"), ColumnSpacing = 8 };
        Add(credentials, token, 0, 0, 2); Add(credentials, username, 0, 0); Add(credentials, password, 0, 1); Add(credentials, connect, 0, 2);
        connect.Background = Brush("#2869D8"); connect.Foreground = Brushes.White; connect.Padding = new Avalonia.Thickness(20, 8);
        Add(connectionFields, credentials, 1, 0, 2);
        connectionExpander.Content = connectionFields;
        mappingOverview.Foreground = muted; mappingOverview.FontSize = 12;
        var mappingsPanel = new Expander { Header = "Mapeamentos locais", IsExpanded = false, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Top, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = new ScrollViewer { MaxHeight = 100, Margin = new Avalonia.Thickness(0, 8, 0, 0), Content = mappingOverview } };
        var toolsGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("3*,2*"), ColumnSpacing = 12 };
        Add(toolsGrid, connectionExpander, 0, 0); Add(toolsGrid, mappingsPanel, 0, 1);
        var toolsCard = Card(toolsGrid, new Avalonia.Thickness(24, 14, 24, 0));
        toolsCard.Padding = new Avalonia.Thickness(12);
        DockPanel.SetDock(toolsCard, Dock.Top); root.Children.Add(toolsCard);

        var statusContent = new StackPanel { Spacing = 6 };
        status.Foreground = muted; status.FontSize = 12;
        statusContent.Children.Add(downloadProgress); statusContent.Children.Add(status);
        var statusBar = new Border { Background = Brushes.White, Padding = new Avalonia.Thickness(28, 12), BorderThickness = new Avalonia.Thickness(0, 1, 0, 0), BorderBrush = line, Child = statusContent };
        DockPanel.SetDock(statusBar, Dock.Bottom); root.Children.Add(statusBar);

        var layout = new Grid { Margin = new Avalonia.Thickness(24, 14, 24, 20), ColumnDefinitions = new ColumnDefinitions("2*,6,3*,6,4*"), ColumnSpacing = 4 };
        var projectPanel = new DockPanel { MinWidth = 100 };
        var branchPanel = new DockPanel { MinWidth = 120 };
        branches.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<BranchEntry>((entry, _) =>
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
            var mark = new TextBlock { Text = "✓", Foreground = Brush("#24A05A"), FontWeight = FontWeight.Bold,
                Width = 16, IsVisible = entry?.HasLocalFiles == true, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(mark, "Há arquivos obtidos nesta branch");
            var label = new TextBlock { Text = entry?.Branch.Path ?? "", VerticalAlignment = VerticalAlignment.Center };
            Add(row, mark, 0, 0); Add(row, label, 0, 1);
            Avalonia.Automation.AutomationProperties.SetName(row, entry is { HasLocalFiles: true }
                ? $"{entry.Branch.Path}, há arquivos obtidos nesta branch" : entry?.Branch.Path ?? "");
            return row;
        });
        var projectLabel = SectionTitle("Projetos", ink);
        var branchLabel = SectionTitle("Branches", ink);
        DockPanel.SetDock(projectLabel, Dock.Top); DockPanel.SetDock(branchLabel, Dock.Top);
        projectPanel.Children.Add(projectLabel); projectPanel.Children.Add(projects);
        branchPanel.Children.Add(branchLabel); branchPanel.Children.Add(branches);
        var itemPanel = new DockPanel { MinWidth = 180 };
        var itemHeader = new StackPanel { Spacing = 9, Margin = new Avalonia.Thickness(0, 0, 0, 14) };
        var explorerLabel = SectionTitle("Explorador TFVC", ink, false);
        itemHeader.Children.Add(explorerLabel);
        currentPath.Foreground = muted; currentPath.FontSize = 12;
        itemHeader.Children.Add(currentPath);
        var actions = new WrapPanel(); actions.Children.Add(up); map.Margin = new Avalonia.Thickness(8, 0, 0, 0); actions.Children.Add(map); itemHeader.Children.Add(actions);
        DockPanel.SetDock(itemHeader, Dock.Top); itemPanel.Children.Add(itemHeader);
        var localPanelContent = new StackPanel { Spacing = 5 };
        localPanelContent.Children.Add(localOnlyLabel); localPanelContent.Children.Add(localOnlyStatus); localPanelContent.Children.Add(localOnly);
        var localPanel = new Border { Background = Brush("#FFF8E9"), BorderBrush = Brush("#F5E5BE"), BorderThickness = new Avalonia.Thickness(1), CornerRadius = new Avalonia.CornerRadius(10), Padding = new Avalonia.Thickness(12), Margin = new Avalonia.Thickness(0, 12, 0, 0), Child = localPanelContent };
        DockPanel.SetDock(localPanel, Dock.Bottom); itemPanel.Children.Add(localPanel); itemPanel.Children.Add(items);
        var projectCard = Card(projectPanel, default);
        var branchCard = Card(branchPanel, default);
        var itemCard = Card(itemPanel, default);
        Add(layout, projectCard, 0, 0); Add(layout, new GridSplitter { ResizeDirection = GridResizeDirection.Columns, Width = 5, Background = Brushes.Transparent }, 0, 1);
        Add(layout, branchCard, 0, 2); Add(layout, new GridSplitter { ResizeDirection = GridResizeDirection.Columns, Width = 5, Background = Brushes.Transparent }, 0, 3); Add(layout, itemCard, 0, 4);
        root.Children.Add(layout); Content = root;

        void ApplyTheme(bool dark)
        {
            if (Avalonia.Application.Current is { } app)
                app.RequestedThemeVariant = dark ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;
            var background = Brush(dark ? "#101B2A" : "#DCE5F0");
            var surface = Brush(dark ? "#1C2A3D" : "#FFFFFF");
            var border = Brush(dark ? "#40536D" : "#B7C7D9");
            var foreground = Brush(dark ? "#ECF2FA" : "#172B43");
            var secondary = Brush(dark ? "#B4C5D9" : "#49637E");
            root.Background = background;
            authentication.Background = Brush(dark ? "#263951" : "#F3F7FC");
            authentication.Foreground = foreground;
            authentication.BorderBrush = border;
            authentication.BorderThickness = new Avalonia.Thickness(1);
            foreach (var card in new[] { toolsCard, projectCard, branchCard, itemCard, statusBar })
            { card.Background = surface; card.BorderBrush = border; }
            foreach (var label in new[] { projectLabel, branchLabel, explorerLabel }) label.Foreground = foreground;
            foreach (var label in new[] { status, currentPath, mappingOverview }) label.Foreground = secondary;
            foreach (var list in new[] { projects, branches, items, localOnly })
            { list.Background = Brush(dark ? "#132033" : "#EEF3F9"); list.Foreground = foreground; }
            localPanel.Background = Brush(dark ? "#3D3220" : "#FFF4DA");
            localPanel.BorderBrush = Brush(dark ? "#806839" : "#E7C983");
            localOnlyLabel.Foreground = Brush(dark ? "#FFD88A" : "#704400");
            localOnlyStatus.Foreground = Brush(dark ? "#F4E5C5" : "#59401F");
            themeIcon.Data = Geometry.Parse(dark
                ? "M12 2a1 1 0 0 1 1 1v1a1 1 0 0 1-2 0V3a1 1 0 0 1 1-1M12 19a1 1 0 0 1 1 1v1a1 1 0 0 1-2 0v-1a1 1 0 0 1 1-1M4.22 4.22a1 1 0 0 1 1.42 0l.7.7a1 1 0 0 1-1.42 1.42l-.7-.7a1 1 0 0 1 0-1.42M17.66 17.66a1 1 0 0 1 1.42 0l.7.7a1 1 0 0 1-1.42 1.42l-.7-.7a1 1 0 0 1 0-1.42M2 12a1 1 0 0 1 1-1h1a1 1 0 0 1 0 2H3a1 1 0 0 1-1-1M19 12a1 1 0 0 1 1-1h1a1 1 0 0 1 0 2h-1a1 1 0 0 1-1-1M4.22 19.78a1 1 0 0 1 0-1.42l.7-.7a1 1 0 0 1 1.42 1.42l-.7.7a1 1 0 0 1-1.42 0M17.66 6.34a1 1 0 0 1 0-1.42l.7-.7a1 1 0 0 1 1.42 1.42l-.7.7a1 1 0 0 1-1.42 0M12 7a5 5 0 1 1 0 10 5 5 0 0 1 0-10"
                : "M20.9 13.2A8.5 8.5 0 0 1 10.8 3.1a1 1 0 0 0-1.2-1.2A10.5 10.5 0 1 0 22.1 14.4a1 1 0 0 0-1.2-1.2Z");
            var themeAction = dark ? "Ativar tema claro" : "Ativar tema escuro";
            ToolTip.SetTip(themeButton, themeAction);
            Avalonia.Automation.AutomationProperties.SetName(themeButton, themeAction);
        }
        var appearance = new AppearanceSettings();
        var darkTheme = false;
        try { darkTheme = appearance.LoadDarkTheme(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
        { status.Text = "Não foi possível ler o tema salvo; o tema claro foi aplicado."; }
        ApplyTheme(darkTheme);
        themeButton.Click += (_, _) =>
        {
            darkTheme = !darkTheme;
            ApplyTheme(darkTheme);
            try { appearance.SaveDarkTheme(darkTheme); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { status.Text = "Não foi possível salvar o tema; a escolha vale apenas para esta sessão."; }
        };
        map.Click += async (_, _) =>
        {
            if (connectedCollection is not null && projects.SelectedItem is ProjectInfo project && folder is not null)
            {
                await new MappingsWindow(client!, project, connectedCollection, folder).ShowDialog(this);
                await RefreshMappingsAsync();
                if (folder is not null) await LoadItemsAsync(folder);
            }
        };
        ConfigureTypeAhead(projects, item => (item as ProjectInfo)?.Name);
        ConfigureTypeAhead(branches, item => (item as BranchEntry)?.Branch.Path.Split('/').LastOrDefault());
        ConfigureTypeAhead(items, item => (item as TfvcItem)?.Path.Split('/').LastOrDefault());
        ConfigureContextMenu(branches, () => (branches.SelectedItem as BranchEntry)?.Branch.Path);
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
        branches.SelectionChanged += async (_, _) => { if (!refreshingBranches && branches.SelectedItem is BranchEntry branch) await LoadItemsAsync(branch.Branch.Path); };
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

    private static SolidColorBrush Brush(string color) => new(Color.Parse(color));

    private static Border Card(Control content, Avalonia.Thickness margin) => new()
    {
        Background = Brushes.White, BorderBrush = Brush("#E2E9F2"), BorderThickness = new Avalonia.Thickness(1),
        CornerRadius = new Avalonia.CornerRadius(12), Padding = new Avalonia.Thickness(16), Margin = margin, Child = content
    };

    private static TextBlock SectionTitle(string text, IBrush foreground, bool withMargin = true) => new()
    {
        Text = text, Foreground = foreground, FontSize = 15, FontWeight = FontWeight.SemiBold,
        Margin = withMargin ? new Avalonia.Thickness(0, 0, 0, 14) : default
    };

    private static void ConfigureTypeAhead(ListBox list, Func<object, string?> getName)
    {
        var query = "";
        var lastInput = DateTime.MinValue;
        list.TextInput += (_, e) =>
        {
            if (string.IsNullOrEmpty(e.Text) || e.Text.Any(char.IsControl)) return;
            if ((DateTime.UtcNow - lastInput).TotalSeconds > 1.5) query = "";
            lastInput = DateTime.UtcNow;
            var typed = e.Text;
            var repeated = query.Length == 1 && typed.Length == 1 && string.Equals(query, typed, StringComparison.CurrentCultureIgnoreCase);
            query = repeated ? typed : query + typed;
            var values = list.Items.Cast<object>().ToList();
            var names = values.Select(value => getName(value) ?? "").ToList();
            var start = repeated ? list.SelectedIndex + 1 : Math.Max(0, list.SelectedIndex);
            var match = TypeAheadSearch.Find(names, query, start);
            if (match >= 0) { list.SelectedIndex = match; list.ScrollIntoView(match); }
            e.Handled = true;
        };
        list.LostFocus += (_, _) => query = "";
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
            await RefreshBranchIndicatorsAsync();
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
            await RefreshBranchIndicatorsAsync();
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
            connectionExpander.Header = "Conexão com o servidor · Conectado";
            connectionExpander.IsExpanded = false;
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
        catch (Exception ex) { connectionExpander.Header = "Conexão com o servidor"; connectionExpander.IsExpanded = true; status.Text = $"Não foi possível conectar: {ex.Message}"; client?.Dispose(); client = null; }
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

    private async Task RefreshBranchIndicatorsAsync(CancellationToken cancellationToken = default)
    {
        if (connectedCollection is null || projects.SelectedItem is not ProjectInfo project) return;
        var collection = connectedCollection;
        var entries = branches.Items.OfType<BranchEntry>().ToList();
        if (entries.Count == 0) return;
        var selection = (branches.SelectedItem as BranchEntry)?.Branch.Path;
        try
        {
            var mappings = (await new WorkspaceMappings().LoadAsync()).Where(x =>
                x.Collection.TrimEnd('/').Equals(collection.TrimEnd('/'), StringComparison.OrdinalIgnoreCase) &&
                x.Project.Equals(project.Name, StringComparison.OrdinalIgnoreCase)).ToList();
            var store = new SyncStateStore();
            var states = new List<(WorkspaceMapping Mapping, SyncState? State)>();
            foreach (var mapping in mappings) states.Add((mapping, await store.LoadAsync(mapping, cancellationToken)));
            var updated = entries.Select(entry => new BranchEntry(entry.Branch,
                states.Any(pair => BranchDownloadStatus.HasFiles(entry.Branch.Path, pair.Mapping, pair.State)))).ToList();
            if (cancellationToken.IsCancellationRequested || !ReferenceEquals(projects.SelectedItem, project) || connectedCollection != collection) return;
            refreshingBranches = true;
            try
            {
                branches.ItemsSource = updated;
                branches.SelectedItem = updated.FirstOrDefault(x => x.Branch.Path == selection);
            }
            finally { refreshingBranches = false; }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { status.Text = $"Não foi possível verificar os arquivos locais das branches: {ex.Message}"; }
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
            branches.ItemsSource = list.Select(x => new BranchEntry(x, false)).ToList();
            await RefreshBranchIndicatorsAsync(request.Token);
            if (request.IsCancellationRequested) return;
            status.Text = $"{list.Count} branch(es) TFVC em {project.Name}.";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!request.IsCancellationRequested) status.Text = $"Não foi possível listar branches: {ex.Message}"; }
        finally { if (ReferenceEquals(branchRequest, request)) branchRequest = null; }
    }
}
