namespace ClienteTFVC;

internal sealed record BranchEntry(BranchInfo Branch, bool HasLocalFiles)
{
    public override string ToString() => Branch.Path;
}

internal static class BranchDownloadStatus
{
    public static bool HasFiles(string branchPath, WorkspaceMapping mapping, SyncState? state)
    {
        if (state is null || !Directory.Exists(mapping.LocalPath)) return false;
        var branch = branchPath.TrimEnd('/');
        var root = mapping.ServerPath.TrimEnd('/');
        var rootContainsBranch = branch.Equals(root, StringComparison.OrdinalIgnoreCase) || branch.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase);
        var branchContainsRoot = root.StartsWith(branch + "/", StringComparison.OrdinalIgnoreCase);
        if (!rootContainsBranch && !branchContainsRoot) return false;
        var relative = rootContainsBranch && branch.Length > root.Length ? branch[(root.Length + 1)..] + "/" : "";
        foreach (var path in state.Files.Keys)
        {
            if (!path.StartsWith(relative, StringComparison.OrdinalIgnoreCase)) continue;
            try { if (File.Exists(SyncPreparation.GetSafePath(mapping.LocalPath, path))) return true; }
            catch (InvalidDataException) { }
        }
        return false;
    }
}
