using System.Security.Cryptography;

namespace ClienteTFVC;

internal sealed record DownloadProgress(int Completed, int Total, string? CurrentPath);

internal sealed record DownloadResult(int Downloaded, int Skipped, int Changeset, IReadOnlyList<SyncAction> Pending);

internal sealed class NewFilesDownloader(SyncStateStore store)
{
    public async Task<DownloadResult> DownloadAsync(WorkspaceMapping mapping, int changeset,
        IReadOnlyDictionary<string, RemoteFile> inventory,
        Func<string, Stream, CancellationToken, Task> download,
        IProgress<DownloadProgress>? progress, CancellationToken cancellationToken, string? scope = null, bool includeUpdates = false)
    {
        if (changeset <= 0) throw new ArgumentOutOfRangeException(nameof(changeset));
        using var held = store.AcquireLock(mapping);
        var state = await store.LoadAsync(mapping, cancellationToken)
            ?? new SyncState(1, mapping, 0, new Dictionary<string, TrackedFile>(StringComparer.Ordinal));
        state = await RecoverAsync(store, state);
        var root = mapping.ServerPath.TrimEnd('/');
        scope = (scope ?? root).TrimEnd('/');
        if (!scope.Equals(root, StringComparison.OrdinalIgnoreCase) && !scope.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("O caminho selecionado está fora do mapeamento.");
        var relativeScope = scope.Length == root.Length ? "" : scope[(root.Length + 1)..];
        bool WithinScope(string path) => relativeScope.Length == 0 || path.StartsWith(relativeScope + "/", StringComparison.OrdinalIgnoreCase);
        if (inventory.Keys.Any(path => !WithinScope(path))) throw new InvalidDataException("O inventário contém itens fora do caminho selecionado.");
        var previous = state.Files.Where(entry => WithinScope(entry.Key)).ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
        var actions = await SyncPreparation.CreatePlanAsync(mapping, previous, inventory, false, cancellationToken);
        var eligible = actions.Where(action => action.Kind == SyncActionKind.Download && (includeUpdates || !state.Files.ContainsKey(action.Path))).ToList();
        var eligiblePaths = eligible.Select(action => action.Path).ToHashSet(StringComparer.Ordinal);
        var pending = actions.Where(action => !eligiblePaths.Contains(action.Path)).ToList();
        var skipped = pending.Count;
        var completed = 0;
        progress?.Report(new DownloadProgress(0, eligible.Count, null));
        foreach (var action in eligible)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var destination = SyncPreparation.GetSafePath(mapping.LocalPath, action.Path);
            var parent = Path.GetDirectoryName(destination) ?? throw new InvalidDataException("Destino sem pasta pai.");
            SyncPreparation.RejectLinks(parent);
            Directory.CreateDirectory(parent);
            SyncPreparation.RejectLinks(parent);
            var temporary = Path.Combine(parent, $".clientetfvc-{Guid.NewGuid():N}.tmp");
            try
            {
                progress?.Report(new DownloadProgress(completed, eligible.Count, action.Path));
                string hash;
                await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    await download(mapping.ServerPath.TrimEnd('/') + "/" + action.Path, stream, cancellationToken);
                    await stream.FlushAsync(cancellationToken);
                    stream.Position = 0;
                    hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken));
                }
                cancellationToken.ThrowIfCancellationRequested();
                SyncPreparation.RejectLinks(parent);
                if (!state.Files.TryGetValue(action.Path, out var old))
                {
                    // Nunca substituir um arquivo que possa ter aparecido após a análise inicial.
                    File.Move(temporary, destination, false);
                    state.Files[action.Path] = new TrackedFile(hash, inventory[action.Path].Version);
                    await store.SaveAsync(state, CancellationToken.None);
                }
                else
                {
                    var backupName = $".clientetfvc-{Guid.NewGuid():N}.bak";
                    var backup = Path.Combine(parent, backupName);
                    state = state with { Pending = new PendingUpdate(action.Path, Path.GetFileName(temporary), backupName, old.Hash, hash, inventory[action.Path].Version) };
                    await store.SaveAsync(state, CancellationToken.None);
                    SyncPreparation.RejectLinks(destination);
                    File.Move(destination, backup, false);
                    if (!string.Equals(await HashFileAsync(backup), old.Hash, StringComparison.Ordinal))
                    {
                        if (!File.Exists(destination)) File.Move(backup, destination, false);
                        throw new IOException($"O arquivo local foi alterado durante a operação: {action.Path}");
                    }
                    File.Move(temporary, destination, false);
                    state.Files[action.Path] = new TrackedFile(hash, inventory[action.Path].Version);
                    state = state with { Pending = null };
                    await store.SaveAsync(state, CancellationToken.None);
                    File.Delete(backup);
                }
                completed++;
                progress?.Report(new DownloadProgress(completed, eligible.Count, null));
            }
            finally { if (state.Pending is null && File.Exists(temporary)) File.Delete(temporary); }
        }
        if (skipped == 0 && relativeScope.Length == 0)
        {
            state = state with { CompletedChangeset = changeset };
            await store.SaveAsync(state, CancellationToken.None);
        }
        return new DownloadResult(completed, skipped, changeset, pending);
    }
    private static async Task<string> HashFileAsync(string path)
    {
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexString(await SHA256.HashDataAsync(input));
    }

    internal static async Task<SyncState> RecoverAsync(SyncStateStore store, SyncState state)
    {
        state = await PendingDeletionService.RecoverAsync(store, state);
        var pending = state.Pending;
        if (pending is null) return state;
        if (Path.GetFileName(pending.BackupName) != pending.BackupName || Path.GetFileName(pending.TemporaryName) != pending.TemporaryName ||
            !pending.BackupName.StartsWith(".clientetfvc-", StringComparison.Ordinal) || !pending.BackupName.EndsWith(".bak", StringComparison.Ordinal) ||
            !pending.TemporaryName.StartsWith(".clientetfvc-", StringComparison.Ordinal) || !pending.TemporaryName.EndsWith(".tmp", StringComparison.Ordinal))
            throw new InvalidDataException("Registro de recuperação inválido.");
        var destination = SyncPreparation.GetSafePath(state.Mapping.LocalPath, pending.Path);
        var parent = Path.GetDirectoryName(destination)!;
        var backup = Path.Combine(parent, pending.BackupName);
        var temporary = Path.Combine(parent, pending.TemporaryName);
        SyncPreparation.RejectLinks(destination);
        SyncPreparation.RejectLinks(backup);
        SyncPreparation.RejectLinks(temporary);
        if (File.Exists(backup))
        {
            if (!string.Equals(await HashFileAsync(backup), pending.OldHash, StringComparison.Ordinal))
                throw new IOException("O arquivo de recuperação foi alterado. A recuperação automática foi interrompida.");
            if (!File.Exists(destination)) File.Move(backup, destination, false);
            else if (string.Equals(await HashFileAsync(destination), pending.NewHash, StringComparison.Ordinal))
                state.Files[pending.Path] = new TrackedFile(pending.TrackedHash ?? pending.NewHash, pending.NewVersion);
            else throw new IOException("O arquivo local mudou após a interrupção. A recuperação automática foi interrompida.");
        }
        else if (!File.Exists(destination) || !string.Equals(await HashFileAsync(destination), pending.OldHash, StringComparison.Ordinal))
            throw new IOException("Não foi possível recuperar a atualização interrompida; os arquivos foram preservados.");
        state = state with { Pending = null };
        await store.SaveAsync(state, CancellationToken.None);
        if (File.Exists(temporary)) File.Delete(temporary);
        if (File.Exists(backup)) File.Delete(backup);
        return state;
    }

}
