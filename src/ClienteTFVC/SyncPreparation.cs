using System.Security.Cryptography;

namespace ClienteTFVC;

internal static class SyncPreparation
{
    public static async Task<IReadOnlyList<SyncAction>> CreatePlanAsync(
        WorkspaceMapping mapping, IReadOnlyDictionary<string, TrackedFile> previous,
        IReadOnlyDictionary<string, RemoteFile> remote, bool full, CancellationToken cancellationToken)
    {
        var root = Path.GetFullPath(mapping.LocalPath);
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException("A pasta mapeada não está disponível.");
        RejectLinks(root);
        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var relative in previous.Keys.Union(remote.Keys, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = GetSafePath(root, relative);
            RejectLinks(path);
            if (Directory.Exists(path)) throw new IOException($"Uma pasta local ocupa o caminho de arquivo: {relative}");
            if (File.Exists(path))
            {
                await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
                hashes[relative] = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken));
            }
        }
        return SyncPlanner.Plan(previous, remote, hashes, full);
    }

    internal static string GetSafePath(string root, string relative)
    {
        if (string.IsNullOrEmpty(relative) || relative.StartsWith('/') || relative.Split('/').Any(p => string.IsNullOrEmpty(p) || p is "." or ".." || p.Contains('\\') || p.Contains(':')))
            throw new InvalidDataException("O estado contém um caminho local inválido.");
        var fullRoot = Path.GetFullPath(root);
        var full = Path.GetFullPath(Path.Combine(fullRoot, relative.Replace('/', Path.DirectorySeparatorChar)));
        var prefix = Path.EndsInDirectorySeparator(fullRoot) ? fullRoot : fullRoot + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!full.StartsWith(prefix, comparison)) throw new InvalidDataException("Um caminho aponta para fora da pasta mapeada.");
        return full;
    }

    internal static void RejectLinks(string path)
    {
        var full = Path.GetFullPath(path);
        for (string? current = full; current is not null; current = Path.GetDirectoryName(current))
        {
            if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new IOException($"Links simbólicos não são suportados em caminhos de sincronização: {current}");
            var parent = Path.GetDirectoryName(current);
            if (parent == current) break;
        }
    }
}
