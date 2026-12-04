using System.Text.Json;

namespace ClienteTFVC;

internal sealed class AppearanceSettings(string? filePath = null)
{
    private readonly string path = filePath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClienteTFVC", "aparencia.json");

    public bool LoadDarkTheme()
    {
        if (!File.Exists(path)) return false;
        using var stream = File.OpenRead(path);
        var settings = JsonSerializer.Deserialize<AppearanceData>(stream) ?? throw new InvalidDataException("Preferências de aparência inválidas.");
        return settings.Theme switch
        {
            "claro" => false,
            "escuro" => true,
            _ => throw new InvalidDataException("Tema salvo desconhecido.")
        };
    }

    public void SaveDarkTheme(bool dark)
    {
        var directory = Path.GetDirectoryName(path) ?? throw new InvalidOperationException("Caminho de configuração inválido.");
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, $".aparencia-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                JsonSerializer.Serialize(stream, new AppearanceData(dark ? "escuro" : "claro"));
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private sealed record AppearanceData(string Theme);
}
