using System.Text;
using ClienteTFVC;
using Xunit;

namespace ClienteTFVC.Tests;

public sealed class NewFilesDownloaderTests
{
    [Fact]
    public async Task DownloadsNewFilesAndPreservesExistingUntrackedFile()
    {
        var root = CreateRoot();
        try
        {
            var local = Path.Combine(root, "local"); Directory.CreateDirectory(local);
            await File.WriteAllTextAsync(Path.Combine(local, "mine.txt"), "local");
            var mapping = new WorkspaceMapping("https://example.test/c", "Project", "$/Project", local);
            var store = new SyncStateStore(Path.Combine(root, "state"));
            var inventory = new Dictionary<string, RemoteFile> { ["dir/new.txt"] = new(4), ["mine.txt"] = new(4) };
            var result = await new NewFilesDownloader(store).DownloadAsync(mapping, 5, inventory,
                async (_, stream, ct) => await stream.WriteAsync(Encoding.UTF8.GetBytes("remote"), ct), null, CancellationToken.None);
            Assert.Equal(1, result.Downloaded); Assert.Equal(1, result.Skipped);
            Assert.Equal(new SyncAction("mine.txt", SyncActionKind.Conflict), Assert.Single(result.Pending));
            Assert.Equal("local", await File.ReadAllTextAsync(Path.Combine(local, "mine.txt")));
            Assert.Equal("remote", await File.ReadAllTextAsync(Path.Combine(local, "dir", "new.txt")));
            var state = await store.LoadAsync(mapping);
            Assert.Equal(0, state!.CompletedChangeset);
            Assert.Equal(4, state.Files["dir/new.txt"].Version);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task InterruptedDownloadLeavesNoPartialDestinationOrTemporaryFile()
    {
        var root = CreateRoot();
        try
        {
            var local = Path.Combine(root, "local"); Directory.CreateDirectory(local);
            var mapping = new WorkspaceMapping("https://example.test/c", "Project", "$/Project", local);
            var store = new SyncStateStore(Path.Combine(root, "state"));
            await Assert.ThrowsAsync<IOException>(() => new NewFilesDownloader(store).DownloadAsync(mapping, 5,
                new Dictionary<string, RemoteFile> { ["new.txt"] = new(4) },
                async (_, stream, ct) => { await stream.WriteAsync(new byte[] { 1 }, ct); throw new IOException("failure"); }, null, CancellationToken.None));
            Assert.Empty(Directory.GetFiles(local));
            Assert.Null(await store.LoadAsync(mapping));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task ScopedDownloadKeepsOtherTrackedFilesAndDoesNotAdvanceMappingVersion()
    {
        var root = CreateRoot();
        try
        {
            var local = Path.Combine(root, "local"); Directory.CreateDirectory(local);
            var mapping = new WorkspaceMapping("https://example.test/c", "Project", "$/Project", local);
            var store = new SyncStateStore(Path.Combine(root, "state"));
            await store.SaveAsync(new SyncState(1, mapping, 3, new() { ["other/file.txt"] = new("old", 3) }));
            var result = await new NewFilesDownloader(store).DownloadAsync(mapping, 5,
                new Dictionary<string, RemoteFile> { ["branch/new.txt"] = new(4) },
                async (_, stream, ct) => await stream.WriteAsync(new byte[] { 42 }, ct), null, CancellationToken.None, "$/Project/branch");
            Assert.Equal(1, result.Downloaded); Assert.Equal(0, result.Skipped);
            var state = (await store.LoadAsync(mapping))!;
            Assert.Equal(3, state.CompletedChangeset);
            Assert.True(state.Files.ContainsKey("other/file.txt"));
            Assert.True(state.Files.ContainsKey("branch/new.txt"));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task ReportsProgressAfterEachFileIsRecorded()
    {
        var root = CreateRoot();
        try
        {
            var local = Path.Combine(root, "local"); Directory.CreateDirectory(local);
            var mapping = new WorkspaceMapping("https://example.test/c", "Project", "$/Project", local);
            var reports = new List<DownloadProgress>();
            var progress = new CaptureProgress(reports);
            await new NewFilesDownloader(new SyncStateStore(Path.Combine(root, "state"))).DownloadAsync(mapping, 5,
                new Dictionary<string, RemoteFile> { ["a.txt"] = new(4), ["b.txt"] = new(4) },
                async (_, stream, ct) => await stream.WriteAsync(new byte[] { 42 }, ct), progress, CancellationToken.None);
            Assert.Equal(new DownloadProgress(0, 2, null), reports[0]);
            Assert.Contains(reports, value => value is { Completed: 0, Total: 2, CurrentPath: "a.txt" });
            Assert.Contains(reports, value => value is { Completed: 1, Total: 2, CurrentPath: "b.txt" });
            Assert.Equal(new DownloadProgress(2, 2, null), reports[^1]);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task IncrementalUpdatesOnlyUnmodifiedTrackedFiles()
    {
        var root = CreateRoot();
        try
        {
            var local = Path.Combine(root, "local"); Directory.CreateDirectory(local);
            await File.WriteAllTextAsync(Path.Combine(local, "clean.txt"), "original");
            await File.WriteAllTextAsync(Path.Combine(local, "edited.txt"), "local edit");
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("original")));
            var mapping = new WorkspaceMapping("https://example.test/c", "Project", "$/Project", local);
            var store = new SyncStateStore(Path.Combine(root, "state"));
            await store.SaveAsync(new SyncState(1, mapping, 1, new() { ["clean.txt"] = new(hash, 1), ["edited.txt"] = new(hash, 1) }));
            var result = await new NewFilesDownloader(store).DownloadAsync(mapping, 2,
                new Dictionary<string, RemoteFile> { ["clean.txt"] = new(2), ["edited.txt"] = new(2) },
                async (_, stream, ct) => await stream.WriteAsync(Encoding.UTF8.GetBytes("new version"), ct), null, CancellationToken.None, includeUpdates: true);
            Assert.Equal(1, result.Downloaded); Assert.Equal(1, result.Skipped);
            Assert.Equal(new SyncAction("edited.txt", SyncActionKind.Conflict), Assert.Single(result.Pending));
            Assert.Equal("new version", await File.ReadAllTextAsync(Path.Combine(local, "clean.txt")));
            Assert.Equal("local edit", await File.ReadAllTextAsync(Path.Combine(local, "edited.txt")));
            var state = (await store.LoadAsync(mapping))!;
            Assert.Equal(2, state.Files["clean.txt"].Version);
            Assert.Equal(1, state.CompletedChangeset);
            Assert.Null(state.Pending);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task RecoversOldFileAfterInterruptionBeforeReplacement()
    {
        var root = CreateRoot();
        try
        {
            var local = Path.Combine(root, "local"); Directory.CreateDirectory(local);
            var backup = ".clientetfvc-test.bak"; var temp = ".clientetfvc-test.tmp";
            await File.WriteAllTextAsync(Path.Combine(local, backup), "old");
            await File.WriteAllTextAsync(Path.Combine(local, temp), "new");
            var oldHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("old")));
            var newHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("new")));
            var mapping = new WorkspaceMapping("https://example.test/c", "Project", "$/Project", local);
            var store = new SyncStateStore(Path.Combine(root, "state"));
            var state = new SyncState(1, mapping, 1, new() { ["file.txt"] = new(oldHash, 1) }, new("file.txt", temp, backup, oldHash, newHash, 2));
            await store.SaveAsync(state);
            var recovered = await NewFilesDownloader.RecoverAsync(store, state);
            Assert.Equal("old", await File.ReadAllTextAsync(Path.Combine(local, "file.txt")));
            Assert.Null(recovered.Pending);
            Assert.False(File.Exists(Path.Combine(local, temp)));
            Assert.Equal(1, recovered.Files["file.txt"].Version);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task RecoveryKeepsBackupWhenUserChangedFileAfterInterruption()
    {
        var root = CreateRoot();
        try
        {
            var local = Path.Combine(root, "local"); Directory.CreateDirectory(local);
            var backup = ".clientetfvc-test.bak"; var temp = ".clientetfvc-test.tmp";
            await File.WriteAllTextAsync(Path.Combine(local, backup), "old");
            await File.WriteAllTextAsync(Path.Combine(local, "file.txt"), "user edit");
            var oldHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("old")));
            var mapping = new WorkspaceMapping("https://example.test/c", "Project", "$/Project", local);
            var store = new SyncStateStore(Path.Combine(root, "state"));
            var state = new SyncState(1, mapping, 1, new() { ["file.txt"] = new(oldHash, 1) }, new("file.txt", temp, backup, oldHash, "new hash", 2));
            await Assert.ThrowsAsync<IOException>(() => NewFilesDownloader.RecoverAsync(store, state));
            Assert.Equal("user edit", await File.ReadAllTextAsync(Path.Combine(local, "file.txt")));
            Assert.Equal("old", await File.ReadAllTextAsync(Path.Combine(local, backup)));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task RecoveryFinishesRecordedReplacementAndRemovesBackup()
    {
        var root = CreateRoot();
        try
        {
            var local = Path.Combine(root, "local"); Directory.CreateDirectory(local);
            var backup = ".clientetfvc-test.bak"; var temp = ".clientetfvc-test.tmp";
            await File.WriteAllTextAsync(Path.Combine(local, backup), "old");
            await File.WriteAllTextAsync(Path.Combine(local, "file.txt"), "new");
            var oldHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("old")));
            var newHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("new")));
            var mapping = new WorkspaceMapping("https://example.test/c", "Project", "$/Project", local);
            var store = new SyncStateStore(Path.Combine(root, "state"));
            var state = new SyncState(1, mapping, 1, new() { ["file.txt"] = new(oldHash, 1) }, new("file.txt", temp, backup, oldHash, newHash, 2));
            await store.SaveAsync(state);
            var recovered = await NewFilesDownloader.RecoverAsync(store, state);
            Assert.Equal("new", await File.ReadAllTextAsync(Path.Combine(local, "file.txt")));
            Assert.Equal(2, recovered.Files["file.txt"].Version);
            Assert.False(File.Exists(Path.Combine(local, backup)));
            Assert.Null((await store.LoadAsync(mapping))!.Pending);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task IncrementalKeepsRemotelyDeletedFilesPending()
    {
        var root = CreateRoot();
        try
        {
            var local = Path.Combine(root, "local"); Directory.CreateDirectory(local);
            await File.WriteAllTextAsync(Path.Combine(local, "deleted.txt"), "old");
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("old")));
            var mapping = new WorkspaceMapping("https://example.test/c", "Project", "$/Project", local);
            var store = new SyncStateStore(Path.Combine(root, "state"));
            await store.SaveAsync(new SyncState(1, mapping, 1, new() { ["deleted.txt"] = new(hash, 1) }));
            var result = await new NewFilesDownloader(store).DownloadAsync(mapping, 2, new Dictionary<string, RemoteFile>(),
                (_, _, _) => throw new Exception("Unexpected download"), null, CancellationToken.None, includeUpdates: true);
            Assert.Equal(1, result.Skipped);
            Assert.Equal(new SyncAction("deleted.txt", SyncActionKind.Delete), Assert.Single(result.Pending));
            Assert.True(File.Exists(Path.Combine(local, "deleted.txt")));
            Assert.Equal(1, (await store.LoadAsync(mapping))!.CompletedChangeset);
        }
        finally { Directory.Delete(root, true); }
    }

    private sealed class CaptureProgress(List<DownloadProgress> reports) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value) => reports.Add(value);
    }

    private static string CreateRoot()
    {
        var path = Path.Combine(OperatingSystem.IsMacOS() ? "/private/tmp" : Path.GetTempPath(), "clientetfvc-download-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path); return path;
    }
}
