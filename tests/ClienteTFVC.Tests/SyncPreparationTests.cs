using System.Security.Cryptography;
using System.Text;
using ClienteTFVC;
using Xunit;

namespace ClienteTFVC.Tests;

public sealed class SyncPreparationTests
{
    [Fact]
    public async Task LocalEditsAndUntrackedFilesBecomeConflicts()
    {
        var root = Path.Combine(OperatingSystem.IsMacOS() ? "/private/tmp" : Path.GetTempPath(), "clientetfvc-prepare-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "edited.txt"), "changed");
            await File.WriteAllTextAsync(Path.Combine(root, "untracked.txt"), "mine");
            var original = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("original")));
            var previous = new Dictionary<string, TrackedFile> { ["edited.txt"] = new(original, 1) };
            var remote = new Dictionary<string, RemoteFile> { ["edited.txt"] = new(2), ["untracked.txt"] = new(1), ["new.txt"] = new(1) };
            var actions = await SyncPreparation.CreatePlanAsync(new("https://example.test/c", "Project", "$/Project", root), previous, remote, false, CancellationToken.None);
            Assert.Equal(SyncActionKind.Conflict, actions.Single(x => x.Path == "edited.txt").Kind);
            Assert.Equal(SyncActionKind.Conflict, actions.Single(x => x.Path == "untracked.txt").Kind);
            Assert.Equal(SyncActionKind.Download, actions.Single(x => x.Path == "new.txt").Kind);
            Assert.Equal("changed", await File.ReadAllTextAsync(Path.Combine(root, "edited.txt")));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void RejectsPathsOutsideTheMapping()
    {
        Assert.Throws<InvalidDataException>(() => SyncPreparation.GetSafePath(Path.GetTempPath(), "../outside"));
        Assert.Throws<InvalidDataException>(() => SyncPreparation.GetSafePath(Path.GetTempPath(), "/absolute"));
        Assert.Throws<InvalidDataException>(() => SyncPreparation.GetSafePath(Path.GetTempPath(), "dir\\file"));
    }
}
