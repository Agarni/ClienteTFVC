using ClienteTFVC;
using Xunit;

namespace ClienteTFVC.Tests;

public sealed class RenameReviewTests
{
    [Fact]
    public void OnlyShowsUnambiguousRenamesWithAbsentSourceAndExistingDestination()
    {
        var inventory = new Dictionary<string, RemoteFile>(StringComparer.OrdinalIgnoreCase) { ["new.txt"] = new(2), ["other.txt"] = new(2), ["present.txt"] = new(2) };
        var history = new[] {
            new TfvcRename("$/P/old.txt", "$/P/new.txt", 2),
            new TfvcRename("$/P/ambiguous.txt", "$/P/new.txt", 2),
            new TfvcRename("$/P/ambiguous.txt", "$/P/other.txt", 3),
            new TfvcRename("$/P/present.txt", "$/P/new.txt", 2),
            new TfvcRename("$/P/missing.txt", "$/P/absent.txt", 2),
            new TfvcRename("$/Other/outside.txt", "$/P/new.txt", 2)
        };
        var result = RenameReview.Find("$/P", new[] { "old.txt", "ambiguous.txt", "present.txt", "missing.txt", "outside.txt" }, inventory, history);
        Assert.Single(result);
        Assert.Equal("$/P/new.txt", result["old.txt"].Destination);
    }
}
