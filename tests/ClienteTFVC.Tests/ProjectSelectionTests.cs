using System.Text.Json;
using ClienteTFVC;
using Xunit;

namespace ClienteTFVC.Tests;

public sealed class ProjectSelectionTests
{
    [Fact]
    public void RestoresProjectByIdAndIgnoresMissingProjects()
    {
        var projects = new[] { new ProjectInfo("A-1", "Novo nome"), new ProjectInfo("B-2", "Outro") };
        Assert.Equal(projects[0], ProjectSelection.Find(projects, "a-1"));
        Assert.Null(ProjectSelection.Find(projects, "deleted"));
        Assert.Null(ProjectSelection.Find(projects, null));
    }

    [Fact]
    public void PreviousConnectionFormatRemainsReadable()
    {
        const string json = """{"Url":"https://example.test/c","Authentication":0,"Username":"","Secret":"token"}""";
        var settings = JsonSerializer.Deserialize<ConnectionSettings>(json);
        Assert.NotNull(settings);
        Assert.Null(settings.LastProjectId);
        var updated = settings with { LastProjectId = "project-id" };
        Assert.Equal("project-id", JsonSerializer.Deserialize<ConnectionSettings>(JsonSerializer.Serialize(updated))!.LastProjectId);
    }
}
