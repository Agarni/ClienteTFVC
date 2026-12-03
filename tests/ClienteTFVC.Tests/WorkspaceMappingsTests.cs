using ClienteTFVC;
using Xunit;

namespace ClienteTFVC.Tests;

public sealed class WorkspaceMappingsTests
{
    [Fact]
    public async Task SavesAndLoadsMappingsWithoutCredentials()
    {
        var root = Path.Combine(Path.GetTempPath(), "clientetfvc-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var file = Path.Combine(root, "settings", "mappings.json");
            var store = new WorkspaceMappings(file);
            var mapping = WorkspaceMappings.Validate("https://example.test/tfs/collection/", "Project", "$/Project/Branch", root, []);
            await store.SaveAsync([mapping]);
            Assert.Equal(mapping, Assert.Single(await store.LoadAsync()));
            Assert.Equal("https://example.test/tfs/collection", mapping.Collection);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void RejectsOverlappingPathsAndPathsOutsideProject()
    {
        var root = Path.Combine(Path.GetTempPath(), "clientetfvc-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "child"));
        var separate = root + "-separate";
        Directory.CreateDirectory(separate);
        try
        {
            var existing = WorkspaceMappings.Validate("https://example.test/c", "Project", "$/Project/Main", root, []);
            Assert.Throws<ArgumentException>(() => WorkspaceMappings.Validate("https://example.test/c", "Project", "$/Project/Other", Path.Combine(root, "child"), [existing]));
            Assert.Throws<ArgumentException>(() => WorkspaceMappings.Validate("https://example.test/c", "Project", "$/Project/Main/Sub", separate, [existing]));
            Assert.Throws<ArgumentException>(() => WorkspaceMappings.Validate("https://example.test/c", "Project", "$/Other", root, []));
            Assert.Throws<ArgumentException>(() => WorkspaceMappings.Validate("https://example.test/c", "Project", "$/Project/../Other", root, []));
        }
        finally { Directory.Delete(root, true); Directory.Delete(separate, true); }
    }
}
