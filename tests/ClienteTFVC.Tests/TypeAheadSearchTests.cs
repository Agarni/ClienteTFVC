using ClienteTFVC;
using Xunit;

namespace ClienteTFVC.Tests;

public sealed class TypeAheadSearchTests
{
    [Fact]
    public void FindsPrefixIgnoringCaseAndAccentsAndWrapsAround()
    {
        var names = new[] { "Árvore", "Backup", "Relatórios", "Arquivo" };
        Assert.Equal(0, TypeAheadSearch.Find(names, "arv", 0));
        Assert.Equal(3, TypeAheadSearch.Find(names, "AR", 1));
        Assert.Equal(0, TypeAheadSearch.Find(names, "ar", 4));
        Assert.Equal(-1, TypeAheadSearch.Find(names, "xyz", 0));
        Assert.Equal(-1, TypeAheadSearch.Find([], "a", 0));
    }
}
