using ClienteTFVC;
using Xunit;

namespace ClienteTFVC.Tests;

public sealed class SyncPlannerTests
{
    [Fact]
    public void ChangedLocalFilesAreConflictsWhenRemoteChangesOrDisappears()
    {
        var previous = new Dictionary<string, TrackedFile> { ["changed"] = new("original", 1), ["deleted"] = new("original", 1) };
        var remote = new Dictionary<string, RemoteFile> { ["changed"] = new(2) };
        var local = new Dictionary<string, string> { ["changed"] = "edited", ["deleted"] = "edited" };
        Assert.All(SyncPlanner.Plan(previous, remote, local, false), action => Assert.Equal(SyncActionKind.Conflict, action.Kind));
    }

    [Fact]
    public void UntrackedFilesAreNeverOverwrittenAndUnchangedFilesAreSkipped()
    {
        var previous = new Dictionary<string, TrackedFile> { ["tracked"] = new("same", 3) };
        var remote = new Dictionary<string, RemoteFile> { ["tracked"] = new(3), ["untracked"] = new(1) };
        var local = new Dictionary<string, string> { ["tracked"] = "same", ["untracked"] = "local" };
        var action = Assert.Single(SyncPlanner.Plan(previous, remote, local, false));
        Assert.Equal(new SyncAction("untracked", SyncActionKind.Conflict), action);
    }

    [Fact]
    public void CleanDeletedAndMissingFilesArePlannedCorrectly()
    {
        var previous = new Dictionary<string, TrackedFile> { ["deleted"] = new("same", 1), ["missing"] = new("same", 1) };
        var remote = new Dictionary<string, RemoteFile> { ["missing"] = new(1) };
        var local = new Dictionary<string, string> { ["deleted"] = "same" };
        Assert.Equal(new[] { new SyncAction("deleted", SyncActionKind.Delete), new SyncAction("missing", SyncActionKind.Conflict) }, SyncPlanner.Plan(previous, remote, local, false));
    }
}
