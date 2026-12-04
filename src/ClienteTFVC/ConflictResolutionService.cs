using System.Security.Cryptography;

namespace ClienteTFVC;

internal static class ConflictResolutionService
{
    internal static async Task<string> FingerprintAsync(WorkspaceMapping mapping, string relativePath, CancellationToken token)
    {
        var path = SyncPreparation.GetSafePath(mapping.LocalPath, relativePath);
        SyncPreparation.RejectLinks(path);
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, token));
    }

    public static async Task RestoreMissingAsync(SyncStateStore store, WorkspaceMapping mapping, string relativePath,
        int remoteVersion, Func<Stream, CancellationToken, Task> download, CancellationToken token)
    {
        if (remoteVersion <= 0) throw new ArgumentOutOfRangeException(nameof(remoteVersion));
        using var held = store.AcquireLock(mapping);
        var state = await store.LoadAsync(mapping, token) ?? throw new InvalidOperationException("O mapeamento não possui estado de sincronização.");
        state = await NewFilesDownloader.RecoverAsync(store, state);
        if (!state.Files.ContainsKey(relativePath)) throw new InvalidOperationException("O arquivo não está registrado neste mapeamento.");
        var destination = SyncPreparation.GetSafePath(mapping.LocalPath, relativePath);
        SyncPreparation.RejectLinks(destination);
        if (File.Exists(destination) || Directory.Exists(destination)) throw new IOException("O caminho local já está ocupado; nenhuma substituição foi realizada.");
        var parent = Path.GetDirectoryName(destination)!;
        SyncPreparation.RejectLinks(parent);
        Directory.CreateDirectory(parent);
        SyncPreparation.RejectLinks(parent);
        var temporary = Path.Combine(parent, $".clientetfvc-{Guid.NewGuid():N}.tmp");
        try
        {
            string hash;
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.Asynchronous))
            {
                await download(output, token);
                await output.FlushAsync(token);
                output.Position = 0;
                hash = Convert.ToHexString(await SHA256.HashDataAsync(output, token));
            }
            token.ThrowIfCancellationRequested();
            SyncPreparation.RejectLinks(parent);
            File.Move(temporary, destination, false);
            state.Files[relativePath] = new TrackedFile(hash, remoteVersion);
            await store.SaveAsync(state, CancellationToken.None);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public static async Task ReplaceConfirmedAsync(SyncStateStore store, WorkspaceMapping mapping, string relativePath,
        string confirmedHash, int remoteVersion, Func<Stream, CancellationToken, Task> download, CancellationToken token, string? trackedHash = null, TrackedFile? expectedPrevious = null)
    {
        if (remoteVersion <= 0) throw new ArgumentOutOfRangeException(nameof(remoteVersion));
        using var held = store.AcquireLock(mapping);
        var state = await store.LoadAsync(mapping, token) ?? new SyncState(1, mapping, 0, new(StringComparer.Ordinal));
        state = await NewFilesDownloader.RecoverAsync(store, state);
        if (expectedPrevious is not null && (!state.Files.TryGetValue(relativePath, out var actualPrevious) || actualPrevious != expectedPrevious))
            throw new IOException("O estado de sincronização mudou após a prévia; gere a prévia novamente.");
        var destination = SyncPreparation.GetSafePath(mapping.LocalPath, relativePath);
        SyncPreparation.RejectLinks(destination);
        if (!string.Equals(await FingerprintAsync(mapping, relativePath, token), confirmedHash, StringComparison.Ordinal))
            throw new IOException("O arquivo local mudou após a confirmação; nenhuma substituição foi realizada.");
        var parent = Path.GetDirectoryName(destination)!;
        var temporary = Path.Combine(parent, $".clientetfvc-{Guid.NewGuid():N}.tmp");
        var backup = Path.Combine(parent, $".clientetfvc-{Guid.NewGuid():N}.bak");
        try
        {
            string newHash;
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.Asynchronous))
            {
                await download(output, token);
                await output.FlushAsync(token);
                output.Position = 0;
                newHash = Convert.ToHexString(await SHA256.HashDataAsync(output, token));
            }
            token.ThrowIfCancellationRequested();
            if (!string.Equals(await FingerprintAsync(mapping, relativePath, token), confirmedHash, StringComparison.Ordinal))
                throw new IOException("O arquivo local mudou durante o download; nenhuma substituição foi realizada.");
            state = state with { Pending = new PendingUpdate(relativePath, Path.GetFileName(temporary), Path.GetFileName(backup), confirmedHash, newHash, remoteVersion, trackedHash) };
            await store.SaveAsync(state, CancellationToken.None);
            SyncPreparation.RejectLinks(destination);
            File.Move(destination, backup, false);
            await using (var input = new FileStream(backup, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var actual = Convert.ToHexString(await SHA256.HashDataAsync(input));
                if (!string.Equals(actual, confirmedHash, StringComparison.Ordinal))
                {
                    input.Close();
                    File.Move(backup, destination, false);
                    state = state with { Pending = null };
                    await store.SaveAsync(state, CancellationToken.None);
                    throw new IOException("O arquivo local mudou durante a substituição; ele foi preservado.");
                }
            }
            File.Move(temporary, destination, false);
            state.Files[relativePath] = new TrackedFile(trackedHash ?? newHash, remoteVersion);
            state = state with { Pending = null };
            await store.SaveAsync(state, CancellationToken.None);
            File.Delete(backup);
        }
        finally { if (state.Pending is null && File.Exists(temporary)) File.Delete(temporary); }
    }
}
