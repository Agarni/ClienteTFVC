using ClienteTFVC;
using Xunit;

namespace ClienteTFVC.Tests;

public sealed class AppearanceSettingsTests
{
    [Fact]
    public void ThemePersistsBetweenInstancesAndDefaultsToLight()
    {
        var root = Path.Combine(Path.GetTempPath(), "tfvc-appearance-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(root, "aparencia.json");
        try
        {
            var settings = new AppearanceSettings(path);
            Assert.False(settings.LoadDarkTheme());
            settings.SaveDarkTheme(true);
            Assert.True(new AppearanceSettings(path).LoadDarkTheme());
            settings.SaveDarkTheme(false);
            Assert.False(new AppearanceSettings(path).LoadDarkTheme());
            Assert.Single(Directory.GetFiles(root));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void UnknownThemeIsReported()
    {
        var root = Path.Combine(Path.GetTempPath(), "tfvc-appearance-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "aparencia.json");
            File.WriteAllText(path, "{\"Theme\":\"desconhecido\"}");
            Assert.Throws<InvalidDataException>(() => new AppearanceSettings(path).LoadDarkTheme());
        }
        finally { Directory.Delete(root, true); }
    }
}
