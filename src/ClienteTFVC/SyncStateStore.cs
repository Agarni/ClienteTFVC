using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ClienteTFVC;

internal sealed record PendingUpdate(string Path, string TemporaryName, string BackupName, string OldHash, string NewHash, int NewVersion, string? TrackedHash = null);
internal sealed record PendingDeletion(string Path, string BackupName, string OldHash);
internal sealed record SyncState(int SchemaVersion, WorkspaceMapping Mapping, int CompletedChangeset, Dictionary<string, TrackedFile> Files, PendingUpdate? Pending = null, PendingDeletion? Deletion = null);

internal sealed class SyncStateStore
{
    private readonly string directory;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public SyncStateStore(string? directory = null) => this.directory = directory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClienteTFVC", "sincronizacoes");

    private string Key(WorkspaceMapping mapping)
    {
        var identity = string.Join('\n', mapping.Collection.TrimEnd('/').ToUpperInvariant(), mapping.Project.ToUpperInvariant(), mapping.ServerPath.TrimEnd('/').ToUpperInvariant(), Path.GetFullPath(mapping.LocalPath));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
    }

    public IDisposable AcquireLock(WorkspaceMapping mapping)
    {
        Directory.CreateDirectory(directory);
        try { return new FileStream(Path.Combine(directory, Key(mapping) + ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException ex) { throw new IOException("Este mapeamento já está sendo sincronizado ou seu estado está indisponível.", ex); }
    }

    public async Task<SyncState?> LoadAsync(WorkspaceMapping mapping, CancellationToken cancellationToken = default)
    {
        var path = Path.Combine(directory, Key(mapping) + ".json");
        if (!File.Exists(path)) return null;
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous);
        var state = await JsonSerializer.DeserializeAsync<SyncState>(stream, JsonOptions, cancellationToken) ?? throw new InvalidDataException("Estado de sincronização vazio.");
        if (state.SchemaVersion != 1 || state.Mapping != mapping || state.CompletedChangeset < 0 || state.Files is null)
            throw new InvalidDataException("O estado de sincronização é incompatível com o mapeamento.");
        return state;
    }

    public async Task SaveAsync(SyncState state, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(directory);
        var destination = Path.Combine(directory, Key(state.Mapping) + ".json");
        var temporary = Path.Combine(directory, $".{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(stream, state, JsonOptions, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, destination, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
