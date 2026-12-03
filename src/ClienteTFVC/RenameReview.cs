namespace ClienteTFVC;

internal static class RenameReview
{
    public static IReadOnlyDictionary<string, TfvcRename> Find(string root, IEnumerable<string> pending,
        IReadOnlyDictionary<string, RemoteFile> inventory, IEnumerable<TfvcRename> history)
    {
        var prefix = root.TrimEnd('/') + "/";
        var pendingPaths = pending.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var candidates = new Dictionary<string, List<TfvcRename>>(StringComparer.OrdinalIgnoreCase);
        foreach (var rename in history)
        {
            if (!rename.Source.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !rename.Destination.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            var source = rename.Source[prefix.Length..];
            var destination = rename.Destination[prefix.Length..];
            if (!pendingPaths.Contains(source) || inventory.ContainsKey(source) || !inventory.ContainsKey(destination)) continue;
            if (!candidates.TryGetValue(source, out var list)) candidates[source] = list = [];
            list.Add(rename);
        }
        // Relações ambíguas, incluindo renomeações repetidas do mesmo caminho, não são apresentadas como correspondência.
        return candidates.Where(x => x.Value.Count == 1).ToDictionary(x => x.Key, x => x.Value[0], StringComparer.OrdinalIgnoreCase);
    }
}
