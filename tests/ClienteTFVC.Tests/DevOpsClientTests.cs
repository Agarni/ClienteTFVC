using System.Net;
using System.Text;
using ClienteTFVC;
using Xunit;

namespace ClienteTFVC.Tests;

public sealed class DevOpsClientTests
{
    [Fact]
    public async Task ProjectsFollowContinuationTokensAndSortResults()
    {
        var handler = new FakeHandler((request, index) =>
        {
            if (index == 0)
            {
                var response = Json("""{"value":[{"id":"1","name":"Zulu"}]}""");
                response.Headers.Add("x-ms-continuationtoken", "abc/123");
                return response;
            }
            Assert.Contains("continuationToken=abc%2F123", request.RequestUri!.Query);
            return Json("""{"value":[{"id":"2","name":"Alpha"}]}""");
        });
        using var client = CreateClient(handler);
        var projects = await client.GetProjectsAsync(CancellationToken.None);
        Assert.Equal(new[] { "Alpha", "Zulu" }, projects.Select(x => x.Name));
        Assert.Equal(2, handler.Count);
    }

    [Fact]
    public async Task ItemsEncodeScopeAndOmitParent()
    {
        var handler = new FakeHandler((request, _) =>
        {
            Assert.Contains("scopePath=%24%2FMy%20Project", request.RequestUri!.Query);
            return Json("""{"value":[{"path":"$/My Project","isFolder":true},{"path":"$/My Project/file.txt","isFolder":false},{"path":"$/My Project/folder","isFolder":true}]}""");
        });
        using var client = CreateClient(handler);
        var items = await client.GetItemsAsync(new ProjectInfo("project", "My Project"), "$/My Project", CancellationToken.None);
        Assert.Equal(new[] { "$/My Project/folder", "$/My Project/file.txt" }, items.Select(x => x.Path));
    }

    [Fact]
    public async Task ServerErrorsAreNotReportedAsEmptyProjects()
    {
        using var client = CreateClient(new FakeHandler((_, _) => new HttpResponseMessage(HttpStatusCode.Unauthorized)));
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetProjectsAsync(CancellationToken.None));
        Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
    }

    [Fact]
    public async Task MissingParentIsRejectedInsteadOfTreatingServerAsEmpty()
    {
        using var client = CreateClient(new FakeHandler((_, _) => Json("""{"value":[]}""")));
        await Assert.ThrowsAsync<InvalidDataException>(() => client.GetItemsAsync(new ProjectInfo("p", "Project"), "$/Project", CancellationToken.None));
    }

    [Fact]
    public async Task RenameHistoryUsesExplicitRenameSourcesOnly()
    {
        using var client = CreateClient(new FakeHandler((request, index) => index switch
        {
            0 => Json("""{"value":[{"changesetId":2}]}"""),
            _ => Json("""{"value":[{"item":{"path":"$/Project/new.txt"},"mergeSources":[{"serverItem":"$/Project/old.txt","isRename":true},{"serverItem":"$/Project/branch.txt","isRename":false}]}]}""")
        }));
        var result = await client.GetRenamesAsync(new ProjectInfo("p", "Project"), "$/Project", 1, 3, CancellationToken.None);
        Assert.Equal(new[] { new TfvcRename("$/Project/old.txt", "$/Project/new.txt", 2) }, result);
    }

    [Fact]
    public async Task RenameHistoryRejectsMissingPages()
    {
        using var client = CreateClient(new FakeHandler((_, _) => Json("""{}""")));
        await Assert.ThrowsAsync<InvalidDataException>(() => client.GetRenamesAsync(new ProjectInfo("p", "Project"), "$/Project", 1, 3, CancellationToken.None));
    }

    private static DevOpsClient CreateClient(FakeHandler handler) => new(new HttpClient(handler) { BaseAddress = new Uri("https://localhost/collection/") });
    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    private sealed class FakeHandler(Func<HttpRequestMessage, int, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int Count { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(respond(request, Count++));
    }
}
