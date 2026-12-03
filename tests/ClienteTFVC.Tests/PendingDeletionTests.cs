using System.Security.Cryptography;
using System.Text;
using ClienteTFVC;
using Xunit;

namespace ClienteTFVC.Tests;

public sealed class PendingDeletionTests
{
    [Fact]
    public async Task ConfirmedDeletionRemovesOnlyUnmodifiedTrackedFile()
    {
        var root = CreateRoot();
        try
        {
            var (mapping, store) = await Setup(root);
            await PendingDeletionService.DeleteConfirmedAsync(store, mapping, "a.txt", _ => Task.FromResult(true), CancellationToken.None);
            Assert.False(File.Exists(Path.Combine(mapping.LocalPath, "a.txt")));
            Assert.Empty(Directory.GetFiles(mapping.LocalPath));
            Assert.False((await store.LoadAsync(mapping))!.Files.ContainsKey("a.txt"));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task ChangedFileOrReappearingRemoteFileIsPreserved()
    {
        var root = CreateRoot();
        try
        {
            var (mapping, store) = await Setup(root);
            await Assert.ThrowsAsync<InvalidOperationException>(() => PendingDeletionService.DeleteConfirmedAsync(store, mapping, "a.txt", _ => Task.FromResult(false), CancellationToken.None));
            await File.WriteAllTextAsync(Path.Combine(mapping.LocalPath, "a.txt"), "local edit");
            await Assert.ThrowsAsync<IOException>(() => PendingDeletionService.DeleteConfirmedAsync(store, mapping, "a.txt", _ => Task.FromResult(true), CancellationToken.None));
            Assert.Equal("local edit", await File.ReadAllTextAsync(Path.Combine(mapping.LocalPath, "a.txt")));
            Assert.True((await store.LoadAsync(mapping))!.Files.ContainsKey("a.txt"));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task InterruptedDeletionRestoresBackupAndTracking()
    {
        var root = CreateRoot();
        try
        {
            var (mapping, store) = await Setup(root);
            var state = (await store.LoadAsync(mapping))!;
            var backup = ".clientetfvc-test.delete-backup";
            File.Move(Path.Combine(mapping.LocalPath, "a.txt"), Path.Combine(mapping.LocalPath, backup));
            state = state with { Deletion = new PendingDeletion("a.txt", backup, state.Files["a.txt"].Hash) };
            await store.SaveAsync(state);
            var recovered = await NewFilesDownloader.RecoverAsync(store, state);
            Assert.Equal("original", await File.ReadAllTextAsync(Path.Combine(mapping.LocalPath, "a.txt")));
            Assert.True(recovered.Files.ContainsKey("a.txt"));
            Assert.Null(recovered.Deletion);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task BatchQueriesServerOnceAndPreservesChangedOrRestoredFiles()
    {
        var root = CreateRoot();
        try
        {
            var (mapping, store) = await Setup(root);
            var state = (await store.LoadAsync(mapping))!;
            foreach (var name in new[] { "changed.txt", "restored.txt" })
            {
                await File.WriteAllTextAsync(Path.Combine(mapping.LocalPath, name), "original");
                state.Files[name] = state.Files["a.txt"];
            }
            await store.SaveAsync(state);
            await File.WriteAllTextAsync(Path.Combine(mapping.LocalPath, "changed.txt"), "edited");
            var queries = 0;
            var result = await PendingDeletionService.DeleteBatchConfirmedAsync(store, mapping,
                new[] { "a.txt", "changed.txt", "restored.txt" }, _ =>
                {
                    queries++;
                    return Task.FromResult<IReadOnlyDictionary<string, RemoteFile>>(new Dictionary<string, RemoteFile>(StringComparer.OrdinalIgnoreCase) { ["restored.txt"] = new(2) });
                }, CancellationToken.None);
            Assert.Equal(1, queries);
            Assert.Equal(new[] { "a.txt" }, result.Removed);
            Assert.Equal(2, result.Failures.Count);
            Assert.False(File.Exists(Path.Combine(mapping.LocalPath, "a.txt")));
            Assert.Equal("edited", await File.ReadAllTextAsync(Path.Combine(mapping.LocalPath, "changed.txt")));
            Assert.True(File.Exists(Path.Combine(mapping.LocalPath, "restored.txt")));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task BatchLeavesAllFilesWhenInventoryFails()
    {
        var root = CreateRoot();
        try
        {
            var (mapping, store) = await Setup(root);
            await Assert.ThrowsAsync<IOException>(() => PendingDeletionService.DeleteBatchConfirmedAsync(store, mapping,
                new[] { "a.txt" }, _ => throw new IOException("server unavailable"), CancellationToken.None));
            Assert.True(File.Exists(Path.Combine(mapping.LocalPath, "a.txt")));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task ConfirmedModifiedDeletionRequiresSameLocalContentAndRemoteAbsence()
    {
        var root = CreateRoot();
        try
        {
            var (mapping, store) = await Setup(root);
            var path = Path.Combine(mapping.LocalPath, "a.txt");
            await File.WriteAllTextAsync(path, "edited");
            var hash = await ConflictResolutionService.FingerprintAsync(mapping, "a.txt", CancellationToken.None);
            await Assert.ThrowsAsync<InvalidOperationException>(() => PendingDeletionService.DeleteConfirmedAsync(store, mapping, "a.txt", _ => Task.FromResult(false), CancellationToken.None, hash));
            await File.WriteAllTextAsync(path, "edited again");
            await Assert.ThrowsAsync<IOException>(() => PendingDeletionService.DeleteConfirmedAsync(store, mapping, "a.txt", _ => Task.FromResult(true), CancellationToken.None, hash));
            Assert.Equal("edited again", await File.ReadAllTextAsync(path));
            hash = await ConflictResolutionService.FingerprintAsync(mapping, "a.txt", CancellationToken.None);
            await PendingDeletionService.DeleteConfirmedAsync(store, mapping, "a.txt", _ => Task.FromResult(true), CancellationToken.None, hash);
            Assert.False(File.Exists(path));
        }
        finally { Directory.Delete(root, true); }
    }

    private static async Task<(WorkspaceMapping Mapping, SyncStateStore Store)> Setup(string root)
    {
        var local = Path.Combine(root, "local"); Directory.CreateDirectory(local);
        await File.WriteAllTextAsync(Path.Combine(local, "a.txt"), "original");
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("original")));
        var mapping = new WorkspaceMapping("https://example.test/c", "Project", "$/Project", local);
        var store = new SyncStateStore(Path.Combine(root, "state"));
        await store.SaveAsync(new SyncState(1, mapping, 1, new() { ["a.txt"] = new(hash, 1) }));
        return (mapping, store);
    }
    private static string CreateRoot()
    {
        var root = Path.Combine(OperatingSystem.IsMacOS() ? "/private/tmp" : Path.GetTempPath(), "clientetfvc-delete-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root); return root;
    }
}
