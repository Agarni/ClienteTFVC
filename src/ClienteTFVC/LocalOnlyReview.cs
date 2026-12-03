using System.Security.Cryptography;

namespace ClienteTFVC;

internal sealed record LocalReviewEntry(string Path, string Status)
{
    public override string ToString() => $"{Status}  ·  {Path}";
}

internal static class LocalOnlyReview
{
    public static async Task<IReadOnlyList<LocalReviewEntry>> InspectAsync(LocalOnlyFolder folder, SyncStateStore store, CancellationToken cancellationToken)
    {
        var mapping = folder.Mapping;
        SyncPreparation.RejectLinks(folder.LocalPath);
        if (!Directory.Exists(folder.LocalPath)) throw new DirectoryNotFoundException("A pasta local não está mais disponível.");
        var remoteRoot = mapping.ServerPath.TrimEnd('/');
        var relativeFolder = folder.ServerPath.Equals(remoteRoot, StringComparison.OrdinalIgnoreCase) ? "" : folder.ServerPath[(remoteRoot.Length + 1)..] + "/";
        var expected = relativeFolder.Length == 0 ? Path.GetFullPath(mapping.LocalPath) : SyncPreparation.GetSafePath(mapping.LocalPath, relativeFolder.TrimEnd('/'));
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!string.Equals(Path.TrimEndingDirectorySeparator(expected), Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder.LocalPath)), comparison))
            throw new InvalidDataException("A pasta não corresponde ao mapeamento.");
        var state = await store.LoadAsync(mapping, cancellationToken);
        var entries = new List<LocalReviewEntry>();
        var directories = new Stack<string>(); directories.Push(folder.LocalPath);
        while (directories.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var directory = directories.Pop();
            SyncPreparation.RejectLinks(directory);
            foreach (var item in Directory.EnumerateFileSystemEntries(directory))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var attributes = File.GetAttributes(item);
                var relative = Path.GetRelativePath(mapping.LocalPath, item).Replace(Path.DirectorySeparatorChar, '/');
                if ((attributes & FileAttributes.ReparsePoint) != 0) { entries.Add(new(relative, "Link simbólico — não inspecionado")); continue; }
                if ((attributes & FileAttributes.Directory) != 0) { directories.Push(item); continue; }
                if (state?.Files.TryGetValue(relative, out var tracked) == true)
                {
                    await using var input = new FileStream(item, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
                    var hash = Convert.ToHexString(await SHA256.HashDataAsync(input, cancellationToken));
                    entries.Add(new(relative, hash == tracked.Hash ? "Rastreado, sem alteração" : "Rastreado, modificado localmente"));
                }
                else entries.Add(new(relative, "Não rastreado"));
                if (entries.Count >= 2000) { entries.Add(new("", "Limite de 2.000 itens; lista parcial")); return entries; }
            }
        }
        return entries.OrderBy(x => x.Path, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}
