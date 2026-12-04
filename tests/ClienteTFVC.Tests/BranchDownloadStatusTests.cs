using ClienteTFVC;
using Xunit;

namespace ClienteTFVC.Tests;

public sealed class BranchDownloadStatusTests
{
    [Fact]
    public void MarksOnlyBranchesWithExistingTrackedFilesInTheirScope()
    {
        var root = Path.Combine(Path.GetTempPath(), "tfvc-branch-status-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "Main"));
        try
        {
            var mapping = new WorkspaceMapping("https://example.test/c", "P", "$/P", root);
            var state = new SyncState(1, mapping, 0, new() { ["Main/a.txt"] = new("hash", 1), ["Other/missing.txt"] = new("hash", 1) });
            Assert.False(BranchDownloadStatus.HasFiles("$/P/Main", mapping, state));
            File.WriteAllText(Path.Combine(root, "Main", "a.txt"), "content");
            Assert.True(BranchDownloadStatus.HasFiles("$/P/Main", mapping, state));
            Assert.False(BranchDownloadStatus.HasFiles("$/P/Other", mapping, state));
            Assert.False(BranchDownloadStatus.HasFiles("$/P/Main2", mapping, state));
            Assert.False(BranchDownloadStatus.HasFiles("$/P/Main", mapping, null));
            var childMapping = new WorkspaceMapping(mapping.Collection, mapping.Project, "$/P/Main", Path.Combine(root, "Main"));
            var childState = new SyncState(1, childMapping, 0, new() { ["a.txt"] = new("hash", 1) });
            Assert.True(BranchDownloadStatus.HasFiles("$/P", childMapping, childState));
        }
        finally { Directory.Delete(root, true); }
    }
}
