using System.Net;
using System.Text;
using ClienteTFVC;
using Xunit;

namespace ClienteTFVC.Tests;

public sealed class SnapshotTests
{
    [Fact]
    public async Task UsesSingleReferenceVersionForListingAndBinaryDownload()
    {
        var handler = new Handler((request, index) =>
        {
            var query = request.RequestUri!.Query;
            if (index == 0) return Json("""{"value":[{"changesetId":42}]}""");
            Assert.Contains("versionDescriptor.version=42", query);
            Assert.Contains("versionDescriptor.versionType=changeset", query);
            if (index == 1)
            {
                Assert.Contains("recursionLevel=full", query);
                return Json("""{"value":[{"path":"$/Project/a.bin","version":39,"isFolder":false}]}""");
            }
            Assert.Contains("path=%24%2FProject%2Fa.bin", query);
            Assert.Equal("application/octet-stream", Assert.Single(request.Headers.Accept).MediaType);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([0, 255, 42]) };
        });
        using var client = new DevOpsClient(new HttpClient(handler) { BaseAddress = new Uri("https://localhost/c/") });
        var project = new ProjectInfo("p", "Project");
        var version = await client.GetLatestChangesetAsync(project, CancellationToken.None);
        var items = await client.GetSnapshotAsync(project, "$/Project", version, CancellationToken.None);
        using var output = new MemoryStream();
        await client.DownloadItemAsync(project, items[0].Path, version, output, CancellationToken.None);
        Assert.Equal(new byte[] { 0, 255, 42 }, output.ToArray());
        Assert.Equal(39, items[0].Version);
    }

    [Fact]
    public async Task RejectsMissingInventoryInsteadOfTreatingItAsEmpty()
    {
        using var client = new DevOpsClient(new HttpClient(new Handler((_, _) => Json("{}"))) { BaseAddress = new Uri("https://localhost/c/") });
        await Assert.ThrowsAsync<InvalidDataException>(() => client.GetSnapshotAsync(new ProjectInfo("p", "Project"), "$/Project", 1, CancellationToken.None));
    }

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    private sealed class Handler(Func<HttpRequestMessage, int, HttpResponseMessage> respond) : HttpMessageHandler
    {
        private int count;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(respond(request, count++));
    }
}
