using System.Net;
using System.Text;
using ClienteTFVC;
using Xunit;

namespace ClienteTFVC.Tests;

public sealed class SyncIntegrationTests
{
    [Fact]
    public async Task SnapshotDownloadAndIncrementalGetPreserveLocalEdits()
    {
        var root = Path.Combine(OperatingSystem.IsMacOS() ? "/private/tmp" : Path.GetTempPath(), "tfvc-integration-" + Guid.NewGuid().ToString("N"));
        var local = Path.Combine(root, "local");
        Directory.CreateDirectory(local);
        try
        {
            var handler = new Server();
            using var client = new DevOpsClient(new HttpClient(handler) { BaseAddress = new Uri("https://localhost/c/") });
            var project = new ProjectInfo("p", "Project");
            var mapping = new WorkspaceMapping("https://localhost/c", "Project", "$/Project", local);
            var store = new SyncStateStore(Path.Combine(root, "state"));
            async Task<DownloadResult> Get()
            {
                var version = await client.GetLatestChangesetAsync(project, CancellationToken.None);
                var snapshot = await client.GetSnapshotAsync(project, mapping.ServerPath, version, CancellationToken.None);
                var inventory = SnapshotInventory.Create(mapping.ServerPath, snapshot);
                return await new NewFilesDownloader(store).DownloadAsync(mapping, version, inventory,
                    (path, stream, token) => client.DownloadItemAsync(project, path, version, stream, token), null, CancellationToken.None, includeUpdates: true);
            }
            var first = await Get();
            Assert.Equal(2, first.Downloaded);
            Assert.Equal(new byte[] { 0, 255, 1 }, await File.ReadAllBytesAsync(Path.Combine(local, "data.bin")));
            await File.WriteAllTextAsync(Path.Combine(local, "local.txt"), "minha alteração");
            handler.Version = 2;
            var second = await Get();
            Assert.Equal(1, second.Downloaded);
            Assert.Equal(new SyncAction("local.txt", SyncActionKind.Conflict), Assert.Single(second.Pending));
            Assert.Equal(new byte[] { 0, 255, 2 }, await File.ReadAllBytesAsync(Path.Combine(local, "data.bin")));
            Assert.Equal("minha alteração", await File.ReadAllTextAsync(Path.Combine(local, "local.txt")));
            var downloads = handler.Downloads;
            var third = await Get();
            Assert.Equal(0, third.Downloaded);
            Assert.Equal(downloads, handler.Downloads);
            Assert.Equal(1, (await store.LoadAsync(mapping))!.CompletedChangeset);
        }
        finally { Directory.Delete(root, true); }
    }

    private sealed class Server : HttpMessageHandler
    {
        public int Version { get; set; } = 1;
        public int Downloads { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var query = request.RequestUri!.Query;
            HttpResponseMessage response;
            if (request.RequestUri.AbsolutePath.EndsWith("/changesets", StringComparison.Ordinal))
                response = Json($$"""{"value":[{"changesetId":{{Version}}}]}""");
            else if (query.Contains("recursionLevel=full", StringComparison.Ordinal))
                response = Json($$"""{"value":[{"path":"$/Project","isFolder":true},{"path":"$/Project/data.bin","version":{{Version}}},{"path":"$/Project/local.txt","version":{{Version}}}]}""");
            else
            {
                Downloads++;
                Assert.Contains($"versionDescriptor.version={Version}", query);
                response = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = query.Contains("data.bin", StringComparison.Ordinal)
                        ? new ByteArrayContent([0, 255, (byte)Version])
                        : new ByteArrayContent(Encoding.UTF8.GetBytes($"servidor {Version}"))
                };
            }
            return Task.FromResult(response);
        }
        private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }
}
