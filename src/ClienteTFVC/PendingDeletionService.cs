using System.Security.Cryptography;

namespace ClienteTFVC;

internal sealed record DeletionBatchResult(IReadOnlyList<string> Removed, IReadOnlyDictionary<string, string> Failures);

internal static class PendingDeletionService
{
    public static async Task<DeletionBatchResult> DeleteBatchConfirmedAsync(SyncStateStore store, WorkspaceMapping mapping,
        IReadOnlyList<string> paths, Func<CancellationToken, Task<IReadOnlyDictionary<string, RemoteFile>>> getInventory,
        CancellationToken cancellationToken)
    {
        var inventory = await getInventory(cancellationToken);
        var removed = new List<string>();
        var failures = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in paths.Distinct(StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await DeleteConfirmedAsync(store, mapping, path, _ => Task.FromResult(!inventory.ContainsKey(path)), cancellationToken);
                removed.Add(path);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception ex) { failures[path] = ex.Message; }
        }
        return new DeletionBatchResult(removed, failures);
    }

    public static async Task DeleteConfirmedAsync(SyncStateStore store, WorkspaceMapping mapping, string relativePath,
        Func<CancellationToken, Task<bool>> stillAbsentOnServer, CancellationToken cancellationToken, string? confirmedLocalHash = null)
    {
        using var held = store.AcquireLock(mapping);
        var state = await store.LoadAsync(mapping, cancellationToken) ?? throw new InvalidOperationException("O mapeamento não possui estado de sincronização.");
        state = await NewFilesDownloader.RecoverAsync(store, state);
        if (!state.Files.TryGetValue(relativePath, out var tracked)) throw new InvalidOperationException("O arquivo não está registrado neste mapeamento.");
        if (!await stillAbsentOnServer(cancellationToken)) throw new InvalidOperationException("O arquivo voltou a existir no servidor. Atualize a lista e tente novamente.");
        var expectedHash = confirmedLocalHash ?? tracked.Hash;
        var destination = SyncPreparation.GetSafePath(mapping.LocalPath, relativePath);
        SyncPreparation.RejectLinks(destination);
        if (!File.Exists(destination)) throw new IOException("O arquivo local não existe mais; nenhuma exclusão foi realizada.");
        if (!string.Equals(await HashAsync(destination), expectedHash, StringComparison.Ordinal))
            throw new IOException("O arquivo local foi alterado; nenhuma exclusão foi realizada.");
        cancellationToken.ThrowIfCancellationRequested();
        var backupName = $".clientetfvc-{Guid.NewGuid():N}.delete-backup";
        var backup = Path.Combine(Path.GetDirectoryName(destination)!, backupName);
        state = state with { Deletion = new PendingDeletion(relativePath, backupName, expectedHash) };
        await store.SaveAsync(state, CancellationToken.None);
        SyncPreparation.RejectLinks(destination);
        File.Move(destination, backup, false);
        if (!string.Equals(await HashAsync(backup), expectedHash, StringComparison.Ordinal))
        {
            if (!File.Exists(destination)) File.Move(backup, destination, false);
            throw new IOException("O arquivo local foi alterado durante a operação; a exclusão foi interrompida.");
        }
        state.Files.Remove(relativePath);
        state = state with { Deletion = null };
        await store.SaveAsync(state, CancellationToken.None);
        File.Delete(backup);
    }

    internal static async Task<SyncState> RecoverAsync(SyncStateStore store, SyncState state)
    {
        var pending = state.Deletion;
        if (pending is null) return state;
        if (Path.GetFileName(pending.BackupName) != pending.BackupName || !pending.BackupName.StartsWith(".clientetfvc-", StringComparison.Ordinal) || !pending.BackupName.EndsWith(".delete-backup", StringComparison.Ordinal))
            throw new InvalidDataException("Registro de recuperação de exclusão inválido.");
        var destination = SyncPreparation.GetSafePath(state.Mapping.LocalPath, pending.Path);
        var backup = Path.Combine(Path.GetDirectoryName(destination)!, pending.BackupName);
        SyncPreparation.RejectLinks(destination); SyncPreparation.RejectLinks(backup);
        if (File.Exists(backup))
        {
            if (File.Exists(destination) || !string.Equals(await HashAsync(backup), pending.OldHash, StringComparison.Ordinal))
                throw new IOException("Não foi possível restaurar o arquivo de uma exclusão interrompida; os dados foram preservados.");
            File.Move(backup, destination, false);
        }
        else if (!File.Exists(destination) || !string.Equals(await HashAsync(destination), pending.OldHash, StringComparison.Ordinal))
            throw new IOException("Não foi possível verificar o arquivo de uma exclusão interrompida; os dados foram preservados.");
        state = state with { Deletion = null };
        await store.SaveAsync(state, CancellationToken.None);
        return state;
    }

    private static async Task<string> HashAsync(string path)
    {
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexString(await SHA256.HashDataAsync(input));
    }
}
