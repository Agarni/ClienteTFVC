using ClienteTFVC;
using Xunit;

namespace ClienteTFVC.Tests;

public sealed class LocalFolderComparisonTests
{
    [Fact]
    public void MatchesAllRemoteItemsAndOnlyReportsUnmatchedLocalFolders()
    {
        var root = CreateRoot();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "only-local"));
            Directory.CreateDirectory(Path.Combine(root, "server-folder"));
            Directory.CreateDirectory(Path.Combine(root, "same-name-as-file"));
            var mapping = new WorkspaceMapping("https://example.test/c", "Project", "$/Project", root);
            var remote = new[] { new TfvcItem("$/Project/server-folder", true), new TfvcItem("$/Project/same-name-as-file", false) };
            var result = LocalFolderComparison.Find(mapping.Collection, mapping.Project, mapping.ServerPath, remote, [mapping], CancellationToken.None);
            var folder = Assert.Single(result);
            Assert.Equal("$/Project/only-local", folder.ServerPath);
            Assert.Equal(Path.Combine(root, "only-local"), folder.LocalPath);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void FindsMappedBranchMissingFromAccessibleParentButIgnoresOtherCollections()
    {
        var root = CreateRoot();
        try
        {
            var mapping = new WorkspaceMapping("https://example.test/c", "Project", "$/Project/OldBranch", root);
            Assert.Single(LocalFolderComparison.Find(mapping.Collection, mapping.Project, "$/Project", [], [mapping], CancellationToken.None));
            Assert.Empty(LocalFolderComparison.Find("https://other.test/c", mapping.Project, "$/Project", [], [mapping], CancellationToken.None));
            Assert.Empty(LocalFolderComparison.Find(mapping.Collection, mapping.Project, "$/Project", [new TfvcItem("$/Project/OldBranch", true)], [mapping], CancellationToken.None));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void CancelledComparisonDoesNotReturnResults()
    {
        using var cts = new CancellationTokenSource(); cts.Cancel();
        var mapping = new WorkspaceMapping("https://example.test/c", "Project", "$/Project", Path.GetTempPath());
        Assert.Throws<OperationCanceledException>(() => LocalFolderComparison.Find(mapping.Collection, mapping.Project, mapping.ServerPath, [], [mapping], cts.Token));
    }
    [Fact]
    public async Task ReviewDistinguishesTrackedUnchangedModifiedAndUntracked()
    {
        var root = CreateRoot();
        try
        {
            var local = Path.Combine(root, "local"); Directory.CreateDirectory(local);
            var branch = Path.Combine(local, "old"); Directory.CreateDirectory(branch);
            await File.WriteAllTextAsync(Path.Combine(branch, "unchanged.txt"), "original");
            await File.WriteAllTextAsync(Path.Combine(branch, "modified.txt"), "edited");
            await File.WriteAllTextAsync(Path.Combine(branch, "local.txt"), "local");
            var mapping = new WorkspaceMapping("https://example.test/c", "Project", "$/Project", local);
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("original")));
            var store = new SyncStateStore(Path.Combine(root, "state"));
            await store.SaveAsync(new SyncState(1, mapping, 3, new() { ["old/unchanged.txt"] = new(hash, 1), ["old/modified.txt"] = new(hash, 1) }));
            var result = await LocalOnlyReview.InspectAsync(new LocalOnlyFolder("$/Project/old", branch, mapping), store, CancellationToken.None);
            Assert.Equal("Rastreado, sem alteração", result.Single(x => x.Path.EndsWith("unchanged.txt")).Status);
            Assert.Equal("Rastreado, modificado localmente", result.Single(x => x.Path.EndsWith("modified.txt")).Status);
            Assert.Equal("Não rastreado", result.Single(x => x.Path.EndsWith("local.txt")).Status);
            Assert.Equal("edited", await File.ReadAllTextAsync(Path.Combine(branch, "modified.txt")));
        }
        finally { Directory.Delete(root, true); }
    }

    private static string CreateRoot()
    {
        var root = Path.Combine(OperatingSystem.IsMacOS() ? "/private/tmp" : Path.GetTempPath(), "clientetfvc-local-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root); return root;
    }
}
