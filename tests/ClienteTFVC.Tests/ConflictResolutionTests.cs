using System.Text;
using ClienteTFVC;
using Xunit;

namespace ClienteTFVC.Tests;

public sealed class ConflictResolutionTests
{
    [Fact]
    public async Task ConfirmedReplacementTracksServerContent()
    {
        var root = Path.Combine((OperatingSystem.IsMacOS() ? "/private/tmp" : Path.GetTempPath()), "tfvc-conflict-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var mapping = new WorkspaceMapping("https://example.test/c", "Project", "$/Project", root);
            var store = new SyncStateStore(Path.Combine(root, "state"));
            await File.WriteAllTextAsync(Path.Combine(root, "a.txt"), "local");
            var hash = await ConflictResolutionService.FingerprintAsync(mapping, "a.txt", CancellationToken.None);
            await ConflictResolutionService.ReplaceConfirmedAsync(store, mapping, "a.txt", hash, 3,
                (stream, token) => stream.WriteAsync(Encoding.UTF8.GetBytes("remote"), token).AsTask(), CancellationToken.None);
            Assert.Equal("remote", await File.ReadAllTextAsync(Path.Combine(root, "a.txt")));
            Assert.Equal(3, (await store.LoadAsync(mapping))!.Files["a.txt"].Version);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task LocalEditDuringDownloadIsPreserved()
    {
        var root = Path.Combine((OperatingSystem.IsMacOS() ? "/private/tmp" : Path.GetTempPath()), "tfvc-conflict-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var mapping = new WorkspaceMapping("https://example.test/c", "Project", "$/Project", root);
            var store = new SyncStateStore(Path.Combine(root, "state"));
            var path = Path.Combine(root, "a.txt");
            await File.WriteAllTextAsync(path, "local");
            var hash = await ConflictResolutionService.FingerprintAsync(mapping, "a.txt", CancellationToken.None);
            await Assert.ThrowsAsync<IOException>(() => ConflictResolutionService.ReplaceConfirmedAsync(store, mapping, "a.txt", hash, 3,
                async (stream, token) => { await stream.WriteAsync(Encoding.UTF8.GetBytes("remote"), token); await File.WriteAllTextAsync(path, "new edit", token); }, CancellationToken.None));
            Assert.Equal("new edit", await File.ReadAllTextAsync(path));
            Assert.Null(await store.LoadAsync(mapping));
        }
        finally { Directory.Delete(root, true); }
    }
    [Fact]
    public async Task RestoresMissingTrackedFileAndPreservesFileCreatedDuringDownload()
    {
        var root = Path.Combine(OperatingSystem.IsMacOS() ? "/private/tmp" : Path.GetTempPath(), "tfvc-restore-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var mapping = new WorkspaceMapping("https://example.test/c", "Project", "$/Project", root);
            var store = new SyncStateStore(Path.Combine(root, "state"));
            await store.SaveAsync(new SyncState(1, mapping, 1, new() { ["a.txt"] = new("old", 1), ["b.txt"] = new("old", 1) }));
            await ConflictResolutionService.RestoreMissingAsync(store, mapping, "a.txt", 2,
                (stream, token) => stream.WriteAsync(Encoding.UTF8.GetBytes("server"), token).AsTask(), CancellationToken.None);
            Assert.Equal("server", await File.ReadAllTextAsync(Path.Combine(root, "a.txt")));
            Assert.Equal(2, (await store.LoadAsync(mapping))!.Files["a.txt"].Version);
            var other = Path.Combine(root, "b.txt");
            await Assert.ThrowsAsync<IOException>(() => ConflictResolutionService.RestoreMissingAsync(store, mapping, "b.txt", 2,
                async (stream, token) => { await stream.WriteAsync(Encoding.UTF8.GetBytes("server"), token); await File.WriteAllTextAsync(other, "local", token); }, CancellationToken.None));
            Assert.Equal("local", await File.ReadAllTextAsync(other));
            Assert.Equal(1, (await store.LoadAsync(mapping))!.Files["b.txt"].Version);
        }
        finally { Directory.Delete(root, true); }
    }
}
