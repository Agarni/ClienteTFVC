using ClienteTFVC;
using Xunit;

namespace ClienteTFVC.Tests;

public sealed class SyncStateStoreTests
{
    [Fact]
    public async Task StateRoundTripsAndLockPreventsConcurrentAccess()
    {
        var root = Path.Combine(Path.GetTempPath(), "clientetfvc-state-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SyncStateStore(root);
            var mapping = new WorkspaceMapping("https://example.test/c", "Project", "$/Project", Path.GetTempPath());
            using var held = store.AcquireLock(mapping);
            Assert.Throws<IOException>(() => store.AcquireLock(mapping));
            Assert.Null(await store.LoadAsync(mapping));
            var state = new SyncState(1, mapping, 5, new Dictionary<string, TrackedFile> { ["a.txt"] = new("HASH", 4) });
            await store.SaveAsync(state);
            var loaded = await store.LoadAsync(mapping);
            Assert.NotNull(loaded);
            Assert.Equal(5, loaded.CompletedChangeset);
            Assert.Equal(new TrackedFile("HASH", 4), loaded.Files["a.txt"]);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public async Task CancelledSaveDoesNotReplacePreviousState()
    {
        var root = Path.Combine(Path.GetTempPath(), "clientetfvc-state-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SyncStateStore(root);
            var mapping = new WorkspaceMapping("https://example.test/c", "Project", "$/Project", Path.GetTempPath());
            var state = new SyncState(1, mapping, 5, new());
            await store.SaveAsync(state);
            using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SaveAsync(state with { CompletedChangeset = 6 }, cancellation.Token));
            Assert.Equal(5, (await store.LoadAsync(mapping))!.CompletedChangeset);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
