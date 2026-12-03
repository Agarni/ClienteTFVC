namespace ClienteTFVC;

internal sealed record LocalOnlyFolder(string ServerPath, string LocalPath, WorkspaceMapping Mapping)
{
    public override string ToString() => $"Somente no computador  ·  {Path.GetFileName(LocalPath)}";
}

internal static class LocalFolderComparison
{
    public static IReadOnlyList<LocalOnlyFolder> Find(string collection, string project, string serverPath,
        IReadOnlyList<TfvcItem> remoteItems, IEnumerable<WorkspaceMapping> mappings, CancellationToken cancellationToken)
    {
        var scope = serverPath.TrimEnd('/');
        var remoteNames = remoteItems.Select(x => x.Path.TrimEnd('/').Split('/').Last()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = new Dictionary<string, LocalOnlyFolder>(StringComparer.OrdinalIgnoreCase);
        foreach (var mapping in mappings)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!string.Equals(collection.TrimEnd('/'), mapping.Collection.TrimEnd('/'), StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(project, mapping.Project, StringComparison.OrdinalIgnoreCase)) continue;
            var root = mapping.ServerPath.TrimEnd('/');
            if (scope.Equals(root, StringComparison.OrdinalIgnoreCase) || scope.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase))
            {
                var relative = scope.Length == root.Length ? "" : scope[(root.Length + 1)..];
                var local = relative.Length == 0 ? Path.GetFullPath(mapping.LocalPath) : SyncPreparation.GetSafePath(mapping.LocalPath, relative);
                SyncPreparation.RejectLinks(local);
                if (!Directory.Exists(local)) continue;
                foreach (var directory in Directory.EnumerateDirectories(local))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var info = new DirectoryInfo(directory);
                    if ((info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    if (!remoteNames.Contains(info.Name)) result[info.Name] = new LocalOnlyFolder(scope + "/" + info.Name, info.FullName, mapping);
                }
            }
            else if (root.StartsWith(scope + "/", StringComparison.OrdinalIgnoreCase))
            {
                var rest = root[(scope.Length + 1)..];
                if (rest.Contains('/') || remoteNames.Contains(rest) || !Directory.Exists(mapping.LocalPath)) continue;
                SyncPreparation.RejectLinks(mapping.LocalPath);
                result[rest] = new LocalOnlyFolder(root, Path.GetFullPath(mapping.LocalPath), mapping);
            }
        }
        return result.Values.OrderBy(x => x.ServerPath, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}
