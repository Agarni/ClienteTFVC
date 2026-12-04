using System.Security.Cryptography;
using System.Text;
using ClienteTFVC;
using Xunit;

namespace ClienteTFVC.Tests;

public sealed class TextMergeTests
{
    [Fact]
    public void MergesSeparateChangesAndMarksOverlappingChanges()
    {
        var merged = TextMerge.Merge("a\nb\nc\n", "local\nb\nc\n", "a\nb\nremoto\n");
        Assert.False(merged.HasConflicts);
        Assert.Equal("local\nb\nremoto\n", merged.Text);
        var conflict = TextMerge.Merge("a\nb\n", "a\nlocal\n", "a\nremoto\n");
        Assert.True(conflict.HasConflicts);
        Assert.Contains("<<<<<<< LOCAL", conflict.Text);
        Assert.Contains("remoto", conflict.Text);
        Assert.Equal("x\n", TextMerge.Merge("a\n", "x\n", "x\n").Text);
        Assert.Throws<DecoderFallbackException>(() => TextMerge.Decode([0xff]));
        Assert.Throws<InvalidDataException>(() => TextMerge.Decode([0, 1]));
    }

    [Fact]
    public async Task PreviewChecksBaseAndAppliedMergeRemainsLocalModification()
    {
        var root = Path.Combine(OperatingSystem.IsMacOS() ? "/private/tmp" : Path.GetTempPath(), "tfvc-merge-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var mapping = new WorkspaceMapping("https://example.test/c", "P", "$/P", root);
            var store = new SyncStateStore(Path.Combine(root, "state"));
            var original = "a\nb\nc\n"; var local = "local\nb\nc\n"; var remote = "a\nb\nremote\n";
            var previous = new TrackedFile(Hash(original), 1);
            await store.SaveAsync(new SyncState(1, mapping, 1, new() { ["a.txt"] = previous }));
            await File.WriteAllTextAsync(Path.Combine(root, "a.txt"), local);
            Task Download(int version, Stream stream, CancellationToken token) => stream.WriteAsync(Encoding.UTF8.GetBytes(version == 1 ? original : remote), token).AsTask();
            var preview = await MergePreparation.CreateAsync(store, mapping, "a.txt", 2, Download, CancellationToken.None);
            Assert.Equal("local\nb\nremote\n", preview.Result.Text);
            var bytes = TextMerge.Encode(preview.Result.Text, preview.LocalBom);
            await ConflictResolutionService.ReplaceConfirmedAsync(store, mapping, "a.txt", preview.LocalHash, 2,
                (stream, token) => stream.WriteAsync(bytes, token).AsTask(), CancellationToken.None, preview.RemoteHash, preview.Previous);
            var saved = (await store.LoadAsync(mapping))!;
            Assert.Equal(Hash(remote), saved.Files["a.txt"].Hash);
            var actions = await SyncPreparation.CreatePlanAsync(mapping, saved.Files, new Dictionary<string, RemoteFile> { ["a.txt"] = new(3) }, false, CancellationToken.None);
            Assert.Equal(SyncActionKind.Conflict, Assert.Single(actions).Kind);
            await Assert.ThrowsAsync<InvalidDataException>(() => MergePreparation.CreateAsync(store, mapping, "a.txt", 3,
                (_, stream, token) => stream.WriteAsync(Encoding.UTF8.GetBytes("wrong base"), token).AsTask(), CancellationToken.None));
            Assert.Equal("local\nb\nremote\n", await File.ReadAllTextAsync(Path.Combine(root, "a.txt")));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task ChangedLocalFileOrStateAfterPreviewPreventsApplication()
    {
        var root = Path.Combine(OperatingSystem.IsMacOS() ? "/private/tmp" : Path.GetTempPath(), "tfvc-merge-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var mapping = new WorkspaceMapping("https://example.test/c", "P", "$/P", root);
            var store = new SyncStateStore(Path.Combine(root, "state"));
            var old = new TrackedFile(Hash("base"), 1);
            await store.SaveAsync(new SyncState(1, mapping, 1, new() { ["a"] = old }));
            var path = Path.Combine(root, "a");
            await File.WriteAllTextAsync(path, "local");
            var confirmed = Hash("local");
            await File.WriteAllTextAsync(path, "new local");
            await Assert.ThrowsAsync<IOException>(() => ConflictResolutionService.ReplaceConfirmedAsync(store, mapping, "a", confirmed, 2,
                (stream, token) => stream.WriteAsync(Encoding.UTF8.GetBytes("merged"), token).AsTask(), CancellationToken.None, Hash("remote"), old));
            Assert.Equal("new local", await File.ReadAllTextAsync(path));
            var state = (await store.LoadAsync(mapping))!;
            state.Files["a"] = new TrackedFile(Hash("other"), 2);
            await store.SaveAsync(state);
            await Assert.ThrowsAsync<IOException>(() => ConflictResolutionService.ReplaceConfirmedAsync(store, mapping, "a", Hash("new local"), 2,
                (stream, token) => stream.WriteAsync(Encoding.UTF8.GetBytes("merged"), token).AsTask(), CancellationToken.None, Hash("remote"), old));
            Assert.Equal("new local", await File.ReadAllTextAsync(path));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task RecoveryKeepsServerBaselineForMergedContent()
    {
        var root = Path.Combine(OperatingSystem.IsMacOS() ? "/private/tmp" : Path.GetTempPath(), "tfvc-merge-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var mapping = new WorkspaceMapping("https://example.test/c", "P", "$/P", root);
            var store = new SyncStateStore(Path.Combine(root, "state"));
            await File.WriteAllTextAsync(Path.Combine(root, "a.txt"), "merged");
            await File.WriteAllTextAsync(Path.Combine(root, ".clientetfvc-test.bak"), "old");
            var state = new SyncState(1, mapping, 1, new() { ["a.txt"] = new(Hash("old"), 1) },
                new PendingUpdate("a.txt", ".clientetfvc-test.tmp", ".clientetfvc-test.bak", Hash("old"), Hash("merged"), 2, Hash("remote")));
            await store.SaveAsync(state);
            var recovered = await NewFilesDownloader.RecoverAsync(store, state);
            Assert.Equal(Hash("remote"), recovered.Files["a.txt"].Hash);
            Assert.Equal("merged", await File.ReadAllTextAsync(Path.Combine(root, "a.txt")));
        }
        finally { Directory.Delete(root, true); }
    }
    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
