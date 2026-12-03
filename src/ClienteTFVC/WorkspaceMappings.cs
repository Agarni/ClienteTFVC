using System.Text.Json;

namespace ClienteTFVC;

internal sealed record WorkspaceMapping(string Collection, string Project, string ServerPath, string LocalPath)
{
    public override string ToString() => $"{Collection}  ·  {ServerPath}  →  {LocalPath}";
}

internal sealed class WorkspaceMappings
{
    private readonly string filePath;
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public WorkspaceMappings(string? filePath = null)
    {
        this.filePath = filePath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClienteTFVC", "mapeamentos.json");
    }

    public async Task<List<WorkspaceMapping>> LoadAsync()
    {
        if (!File.Exists(filePath)) return [];
        await using var stream = File.OpenRead(filePath);
        return await JsonSerializer.DeserializeAsync<List<WorkspaceMapping>>(stream, Options) ?? throw new InvalidDataException("Arquivo de mapeamentos inválido.");
    }

    public async Task SaveAsync(IReadOnlyList<WorkspaceMapping> mappings)
    {
        var directory = Path.GetDirectoryName(filePath) ?? throw new InvalidOperationException("Caminho de configuração inválido.");
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, $".{Path.GetFileName(filePath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await JsonSerializer.SerializeAsync(stream, mappings, Options);
            File.Move(temp, filePath, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public static WorkspaceMapping Validate(string collection, string project, string serverPath, string localPath, IEnumerable<WorkspaceMapping> others)
    {
        if (!Uri.TryCreate(collection, UriKind.Absolute, out var uri) || (uri.Scheme != "https" && uri.Scheme != "http") || !string.IsNullOrEmpty(uri.UserInfo))
            throw new ArgumentException("A coleção informada é inválida.");
        var normalizedCollection = uri.AbsoluteUri.TrimEnd('/');
        var remote = serverPath.Trim().TrimEnd('/');
        var root = "$/" + project;
        if (string.IsNullOrWhiteSpace(project) || !(remote.Equals(root, StringComparison.OrdinalIgnoreCase) || remote.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase)) || remote.Split('/').Any(x => x is "." or ".." or ""))
            throw new ArgumentException("Selecione um caminho TFVC válido dentro do projeto.");
        if (string.IsNullOrWhiteSpace(localPath) || !Path.IsPathFullyQualified(localPath)) throw new ArgumentException("Selecione uma pasta local absoluta.");
        var local = Path.TrimEndingDirectorySeparator(Path.GetFullPath(localPath));
        if (!Directory.Exists(local)) throw new ArgumentException("A pasta local precisa existir.");
        var localComparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        foreach (var other in others)
        {
            if (Overlaps(local, other.LocalPath, Path.DirectorySeparatorChar, localComparison))
                throw new ArgumentException("A pasta local se sobrepõe a outro mapeamento.");
            if (string.Equals(normalizedCollection, other.Collection.TrimEnd('/'), StringComparison.OrdinalIgnoreCase) &&
                Overlaps(remote, other.ServerPath, '/', StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("O caminho TFVC se sobrepõe a outro mapeamento desta coleção.");
        }
        return new WorkspaceMapping(normalizedCollection, project, remote, local);
    }

    private static bool Overlaps(string a, string b, char separator, StringComparison comparison)
    {
        a = a.TrimEnd(separator); b = b.TrimEnd(separator);
        return a.Equals(b, comparison) || a.StartsWith(b + separator, comparison) || b.StartsWith(a + separator, comparison);
    }
}
