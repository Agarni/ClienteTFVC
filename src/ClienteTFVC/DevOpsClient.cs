using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace ClienteTFVC;

internal sealed class DevOpsClient : IDisposable
{
    private readonly HttpClient client;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public DevOpsClient(Uri collection, string? token, string? username = null, string? password = null)
    {
        if (collection.Scheme != Uri.UriSchemeHttps && !(collection.Scheme == Uri.UriSchemeHttp && collection.IsLoopback))
            throw new ArgumentException("Use HTTPS para proteger as credenciais.");
        if (!string.IsNullOrEmpty(collection.Query) || !string.IsNullOrEmpty(collection.Fragment) || !string.IsNullOrEmpty(collection.UserInfo))
            throw new ArgumentException("Informe a URL da coleção sem credenciais, parâmetros ou fragmentos.");
        var baseUri = new Uri(collection.AbsoluteUri.TrimEnd('/') + "/");
        var handler = new HttpClientHandler { AllowAutoRedirect = false };
        if (username is not null)
        {
            var separator = username.IndexOf('\\');
            if (separator <= 0 || separator == username.Length - 1 || username.IndexOf('\\', separator + 1) >= 0)
                throw new ArgumentException("Informe o usuário no formato DOMÍNIO\\usuário.");
            var credentials = new NetworkCredential(username[(separator + 1)..], password, username[..separator]);
            var cache = new CredentialCache();
            cache.Add(baseUri, "Negotiate", credentials);
            cache.Add(baseUri, "NTLM", credentials);
            handler.Credentials = cache;
        }
        client = new HttpClient(handler) { BaseAddress = baseUri, Timeout = TimeSpan.FromSeconds(60) };
        if (token is not null)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(":" + token)));
    }

    internal DevOpsClient(HttpClient client) => this.client = client;

    public async Task<IReadOnlyList<ProjectInfo>> GetProjectsAsync(CancellationToken cancellationToken)
    {
        var projects = new List<ProjectInfo>();
        string? continuation = null;
        do
        {
            var path = "_apis/projects?api-version=7.0&$top=100";
            if (continuation is not null) path += "&continuationToken=" + Uri.EscapeDataString(continuation);
            using var response = await client.GetAsync(path, cancellationToken);
            response.EnsureSuccessStatusCode();
            var page = await response.Content.ReadFromJsonAsync<ApiList<ProjectInfo>>(JsonOptions, cancellationToken);
            projects.AddRange(page?.Value ?? []);
            continuation = response.Headers.TryGetValues("x-ms-continuationtoken", out var values) ? values.FirstOrDefault() : null;
        } while (!string.IsNullOrEmpty(continuation));
        return projects.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public async Task<IReadOnlyList<BranchInfo>> GetBranchesAsync(ProjectInfo project, CancellationToken cancellationToken)
    {
        var path = $"{Uri.EscapeDataString(project.Id)}/_apis/tfvc/branches?includeChildren=true&api-version=7.0";
        using var response = await client.GetAsync(path, cancellationToken);
        response.EnsureSuccessStatusCode();
        var page = await response.Content.ReadFromJsonAsync<ApiList<BranchInfo>>(JsonOptions, cancellationToken);
        var result = new List<BranchInfo>();
        void Add(IEnumerable<BranchInfo> branches)
        {
            foreach (var branch in branches) { result.Add(branch); Add(branch.Children ?? []); }
        }
        Add(page?.Value ?? []);
        return result.OrderBy(x => x.Path, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public async Task<IReadOnlyList<TfvcItem>> GetItemsAsync(ProjectInfo project, string scope, CancellationToken cancellationToken)
    {
        var path = $"{Uri.EscapeDataString(project.Id)}/_apis/tfvc/items?scopePath={Uri.EscapeDataString(scope)}&recursionLevel=oneLevel&api-version=7.0";
        using var response = await client.GetAsync(path, cancellationToken);
        response.EnsureSuccessStatusCode();
        var page = await response.Content.ReadFromJsonAsync<ApiList<TfvcItem>>(JsonOptions, cancellationToken)
            ?? throw new InvalidDataException("A resposta de itens está vazia.");
        if (page.Value is null || !page.Value.Any(x => x.IsFolder && string.Equals(x.Path?.TrimEnd('/'), scope.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Não foi possível confirmar a pasta solicitada na resposta do servidor.");
        var prefix = scope.TrimEnd('/') + "/";
        if (page.Value.Any(x => string.IsNullOrWhiteSpace(x.Path) ||
            (!string.Equals(x.Path.TrimEnd('/'), scope.TrimEnd('/'), StringComparison.OrdinalIgnoreCase) &&
             (!x.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || x.Path[prefix.Length..].TrimEnd('/').Contains('/')))))
            throw new InvalidDataException("O servidor retornou itens fora da pasta consultada.");
        return page.Value.Where(x => !string.Equals(x.Path.TrimEnd('/'), scope.TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.IsFolder).ThenBy(x => x.Path, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public async Task<int> GetLatestChangesetAsync(ProjectInfo project, CancellationToken cancellationToken)
    {
        var path = $"{Uri.EscapeDataString(project.Id)}/_apis/tfvc/changesets?$top=1&api-version=7.0";
        using var response = await client.GetAsync(path, cancellationToken);
        response.EnsureSuccessStatusCode();
        var page = await response.Content.ReadFromJsonAsync<ApiList<ChangesetInfo>>(JsonOptions, cancellationToken)
            ?? throw new InvalidDataException("Resposta de changesets vazia.");
        var changeset = page.Value?.FirstOrDefault()?.ChangesetId ?? 0;
        if (changeset <= 0) throw new InvalidDataException("Nenhum changeset disponível para estabelecer uma versão de referência.");
        return changeset;
    }

    public async Task<IReadOnlyList<TfvcSnapshotItem>> GetSnapshotAsync(ProjectInfo project, string scope, int changeset, CancellationToken cancellationToken)
    {
        if (changeset <= 0) throw new ArgumentOutOfRangeException(nameof(changeset));
        var path = $"{Uri.EscapeDataString(project.Id)}/_apis/tfvc/items?scopePath={Uri.EscapeDataString(scope)}&recursionLevel=full&versionDescriptor.versionType=changeset&versionDescriptor.version={changeset}&api-version=7.0";
        using var response = await client.GetAsync(path, cancellationToken);
        response.EnsureSuccessStatusCode();
        var page = await response.Content.ReadFromJsonAsync<ApiList<TfvcSnapshotItem>>(JsonOptions, cancellationToken)
            ?? throw new InvalidDataException("Resposta de itens vazia.");
        if (page.Value is null) throw new InvalidDataException("A resposta não contém a lista de itens.");
        return page.Value;
    }

    public async Task<IReadOnlyList<TfvcRename>> GetRenamesAsync(ProjectInfo project, string scope, int fromVersion, int toVersion, CancellationToken token)
    {
        if (fromVersion <= 0 || toVersion < fromVersion) throw new ArgumentOutOfRangeException(nameof(fromVersion));
        const int pageSize = 100;
        const int maxChangesets = 200;
        var ids = new List<int>();
        for (var skip = 0; ; skip += pageSize)
        {
            var path = $"{Uri.EscapeDataString(project.Id)}/_apis/tfvc/changesets?searchCriteria.itemPath={Uri.EscapeDataString(scope)}&searchCriteria.fromId={fromVersion}&searchCriteria.toId={toVersion}&$top={pageSize}&$skip={skip}&api-version=7.0";
            using var response = await client.GetAsync(path, token);
            response.EnsureSuccessStatusCode();
            if (response.Headers.TryGetValues("x-ms-continuationtoken", out var continuation) && continuation.Any(x => !string.IsNullOrEmpty(x)))
                throw new InvalidDataException("O servidor exige paginação de histórico ainda não suportada.");
            var page = await response.Content.ReadFromJsonAsync<ApiList<ChangesetInfo>>(JsonOptions, token);
            if (page?.Value is null || page.Value.Any(x => x.ChangesetId < fromVersion || x.ChangesetId > toVersion)) throw new InvalidDataException("Histórico de changesets incompleto.");
            ids.AddRange(page.Value.Select(x => x.ChangesetId));
            if (ids.Count > maxChangesets) throw new InvalidDataException("O histórico é muito extenso para identificar renomeações nesta consulta.");
            if (page.Value.Count < pageSize) break;
        }
        if (ids.Distinct().Count() != ids.Count) throw new InvalidDataException("A paginação do histórico retornou changesets duplicados.");
        var result = new List<TfvcRename>();
        foreach (var id in ids.Order())
        {
            for (var skip = 0; ; skip += pageSize)
            {
                if (skip >= 10000) throw new InvalidDataException("Um changeset possui alterações demais para identificar renomeações.");
                var path = $"_apis/tfvc/changesets/{id}/changes?$top={pageSize}&$skip={skip}&api-version=7.0";
                using var response = await client.GetAsync(path, token);
                response.EnsureSuccessStatusCode();
                if (response.Headers.TryGetValues("x-ms-continuationtoken", out var continuation) && continuation.Any(x => !string.IsNullOrEmpty(x)))
                    throw new InvalidDataException("O servidor exige paginação de alterações ainda não suportada.");
                var page = await response.Content.ReadFromJsonAsync<ApiList<TfvcHistoryChange>>(JsonOptions, token);
                if (page?.Value is null) throw new InvalidDataException("Histórico de alterações incompleto.");
                foreach (var change in page.Value)
                {
                    if (change.Item?.Path is null || change.MergeSources is null) continue;
                    foreach (var source in change.MergeSources.Where(x => x.IsRename && !string.IsNullOrWhiteSpace(x.ServerItem)))
                        result.Add(new TfvcRename(source.ServerItem!, change.Item.Path, id));
                }
                if (page.Value.Count < pageSize) break;
            }
        }
        return result;
    }

    public async Task DownloadItemAsync(ProjectInfo project, string serverPath, int changeset, Stream destination, CancellationToken cancellationToken)
    {
        if (changeset <= 0) throw new ArgumentOutOfRangeException(nameof(changeset));
        var path = $"{Uri.EscapeDataString(project.Id)}/_apis/tfvc/items?path={Uri.EscapeDataString(serverPath)}&download=true&versionDescriptor.versionType=changeset&versionDescriptor.version={changeset}&api-version=7.0";
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        await response.Content.CopyToAsync(destination, cancellationToken);
    }

    public void Dispose() => client.Dispose();
    private sealed record ApiList<T>(List<T>? Value);
    private sealed record ChangesetInfo(int ChangesetId);
    private sealed record TfvcHistoryChange(TfvcHistoryItem? Item, List<TfvcMergeSource>? MergeSources);
    private sealed record TfvcHistoryItem(string? Path);
    private sealed record TfvcMergeSource(bool IsRename, string? ServerItem);
}

internal sealed record ProjectInfo(string Id, string Name)
{
    public override string ToString() => Name;
}

internal sealed record BranchInfo(string Path, List<BranchInfo>? Children)
{
    public override string ToString() => Path;
}

internal sealed record TfvcItem(string Path, bool IsFolder)
{
    public override string ToString() => $"{(IsFolder ? "📁" : "📄")}  {Path.Split('/').Last()}";
}

internal sealed record TfvcSnapshotItem(string Path, bool IsFolder, int Version, bool IsSymLink);

internal sealed record TfvcRename(string Source, string Destination, int Changeset);
