namespace ClienteTFVC;

// Planeja operações; a aplicação no disco deve validar os arquivos novamente antes de cada escrita.
internal static class SyncPlanner
{
    public static IReadOnlyList<SyncAction> Plan(
        IReadOnlyDictionary<string, TrackedFile> previous,
        IReadOnlyDictionary<string, RemoteFile> remote,
        IReadOnlyDictionary<string, string> localHashes,
        bool full)
    {
        var actions = new List<SyncAction>();
        foreach (var path in previous.Keys.Union(remote.Keys, StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal))
        {
            previous.TryGetValue(path, out var oldFile);
            remote.TryGetValue(path, out var newFile);
            var exists = localHashes.TryGetValue(path, out var hash);
            if (newFile is null)
            {
                if (!exists) continue;
                actions.Add(new SyncAction(path, oldFile is not null && hash == oldFile.Hash ? SyncActionKind.Delete : SyncActionKind.Conflict));
            }
            else if (oldFile is null)
            {
                actions.Add(new SyncAction(path, exists ? SyncActionKind.Conflict : SyncActionKind.Download));
            }
            else if (!exists)
            {
                actions.Add(new SyncAction(path, SyncActionKind.Conflict));
            }
            else if (hash != oldFile.Hash)
            {
                if (full || oldFile.Version != newFile.Version) actions.Add(new SyncAction(path, SyncActionKind.Conflict));
            }
            else if (full || oldFile.Version != newFile.Version)
            {
                actions.Add(new SyncAction(path, SyncActionKind.Download));
            }
        }
        return actions;
    }
}

internal sealed record TrackedFile(string Hash, int Version);
internal sealed record RemoteFile(int Version);
internal sealed record SyncAction(string Path, SyncActionKind Kind);
internal enum SyncActionKind { Download, Delete, Conflict }
