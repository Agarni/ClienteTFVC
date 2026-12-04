using System.Security.Cryptography;

namespace ClienteTFVC;

internal sealed record MergePreview(TrackedFile Previous, string LocalHash, string RemoteHash, int RemoteVersion,
    string BaseText, string LocalText, string RemoteText, TextMergeResult Result, bool LocalBom);

internal static class MergePreparation
{
    private const int Limit = 1024 * 1024;
    public static async Task<MergePreview> CreateAsync(SyncStateStore store, WorkspaceMapping mapping, string path,
        int remoteVersion, Func<int, Stream, CancellationToken, Task> download, CancellationToken token)
    {
        SyncState? state;
        using (store.AcquireLock(mapping))
        {
            state = await store.LoadAsync(mapping, token);
            if (state?.Pending is not null || state?.Deletion is not null) throw new IOException("Há uma operação interrompida; execute a recuperação antes de mesclar.");
        }
        if (state is null || !state.Files.TryGetValue(path, out var tracked)) throw new InvalidOperationException("Não há versão base registrada para este arquivo.");
        var localPath = SyncPreparation.GetSafePath(mapping.LocalPath, path);
        SyncPreparation.RejectLinks(localPath);
        if (new FileInfo(localPath).Length > Limit) throw new InvalidDataException("Arquivo local excede o limite de 1 MB.");
        var local = await File.ReadAllBytesAsync(localPath, token);
        if (local.Length > Limit) throw new InvalidDataException("Arquivo local excede o limite de 1 MB.");
        byte[] original; byte[] remote;
        using (var output = new LimitedStream()) { await download(tracked.Version, output, token); original = output.ToArray(); }
        if (!string.Equals(Hash(original), tracked.Hash, StringComparison.Ordinal)) throw new InvalidDataException("A versão base obtida não corresponde ao arquivo registrado; a mesclagem foi interrompida.");
        using (var output = new LimitedStream()) { await download(remoteVersion, output, token); remote = output.ToArray(); }
        var baseText = TextMerge.Decode(original); var localText = TextMerge.Decode(local); var remoteText = TextMerge.Decode(remote);
        return new MergePreview(tracked, Hash(local), Hash(remote), remoteVersion, baseText.Text, localText.Text, remoteText.Text,
            TextMerge.Merge(baseText.Text, localText.Text, remoteText.Text), localText.Bom);
    }
    private static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
    private sealed class LimitedStream : MemoryStream
    {
        private void Check(int count) { if (Position + count > Limit) throw new InvalidDataException("Arquivo do servidor excede o limite de 1 MB."); }
        public override void Write(byte[] buffer, int offset, int count) { Check(count); base.Write(buffer, offset, count); }
        public override void Write(ReadOnlySpan<byte> buffer) { Check(buffer.Length); base.Write(buffer); }
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken token) { Check(count); return base.WriteAsync(buffer, offset, count, token); }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token = default) { Check(buffer.Length); return base.WriteAsync(buffer, token); }
    }
}
