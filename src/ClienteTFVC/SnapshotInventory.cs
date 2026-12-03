namespace ClienteTFVC;

// Converte os caminhos do servidor em caminhos relativos portáveis antes de qualquer acesso ao disco.
internal static class SnapshotInventory
{
    public static IReadOnlyDictionary<string, RemoteFile> Create(string scope, IReadOnlyList<TfvcSnapshotItem> items)
    {
        var root = scope.TrimEnd('/');
        if (!items.Any(item => item.IsFolder && string.Equals(item.Path?.TrimEnd('/'), root, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("O inventário não contém a pasta solicitada; a sincronização foi interrompida.");
        var files = new Dictionary<string, RemoteFile>(StringComparer.OrdinalIgnoreCase);
        var allPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item.Path)) throw new InvalidDataException("O servidor retornou um item sem caminho.");
            if (string.Equals(item.Path.TrimEnd('/'), root, StringComparison.OrdinalIgnoreCase)) continue;
            if (!item.Path.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("O servidor retornou um item fora da pasta mapeada.");
            if (item.IsSymLink) throw new InvalidDataException("O inventário contém um link simbólico TFVC, que ainda não é suportado.");
            var relative = item.Path[(root.Length + 1)..];
            foreach (var part in relative.Split('/'))
            {
                if (string.IsNullOrWhiteSpace(part) || part is "." or ".." || part.EndsWith('.') || part.EndsWith(' ') ||
                    part.IndexOfAny(['\\', ':', '*', '?', '"', '<', '>', '|']) >= 0 || part.Any(char.IsControl) || IsReservedWindowsName(part))
                    throw new InvalidDataException($"O caminho TFVC não é portável: {item.Path}");
            }
            if (!allPaths.Add(relative)) throw new InvalidDataException($"O inventário contém caminhos duplicados ou com diferença apenas de maiúsculas: {item.Path}");
            if (!item.IsFolder)
            {
                if (item.Version <= 0) throw new InvalidDataException($"O arquivo não possui uma versão válida: {item.Path}");
                files.Add(relative, new RemoteFile(item.Version));
            }
        }
        foreach (var path in allPaths)
        {
            var index = path.IndexOf('/');
            while (index >= 0)
            {
                if (files.ContainsKey(path[..index])) throw new InvalidDataException($"Um arquivo também aparece como diretório: {path[..index]}");
                index = path.IndexOf('/', index + 1);
            }
        }
        return files;
    }

    private static bool IsReservedWindowsName(string name)
    {
        var stem = name.Split('.')[0];
        return stem.Equals("CON", StringComparison.OrdinalIgnoreCase) || stem.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
               stem.Equals("AUX", StringComparison.OrdinalIgnoreCase) || stem.Equals("NUL", StringComparison.OrdinalIgnoreCase) ||
               (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) && stem[3] is >= '1' and <= '9');
    }
}
