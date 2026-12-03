using ClienteTFVC;
using Xunit;

namespace ClienteTFVC.Tests;

public sealed class SnapshotInventoryTests
{
    [Fact]
    public void ValidatesRootAndReturnsRelativeFileVersions()
    {
        var result = SnapshotInventory.Create("$/Project/Main", [new("$/Project/Main", true, 1, false), new("$/Project/Main/src/a.cs", false, 5, false)]);
        Assert.Equal(5, result["src/a.cs"].Version);
    }

    [Fact]
    public void RejectsIncompleteOrUnsafeInventories()
    {
        Assert.Throws<InvalidDataException>(() => SnapshotInventory.Create("$/Project", []));
        var root = new TfvcSnapshotItem("$/Project", true, 1, false);
        Assert.Throws<InvalidDataException>(() => SnapshotInventory.Create("$/Project", [root, new("$/Project/../other", false, 1, false)]));
        Assert.Throws<InvalidDataException>(() => SnapshotInventory.Create("$/Project", [root, new("$/Project/a", false, 1, false), new("$/Project/A", false, 1, false)]));
        Assert.Throws<InvalidDataException>(() => SnapshotInventory.Create("$/Project", [root, new("$/Other/a", false, 1, false)]));
        Assert.Throws<InvalidDataException>(() => SnapshotInventory.Create("$/Project", [root, new("$/Project/CON.txt", false, 1, false)]));
        Assert.Throws<InvalidDataException>(() => SnapshotInventory.Create("$/Project", [root, new("$/Project/a", false, 1, true)]));
    }
}
