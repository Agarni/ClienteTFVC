using System.Text;
using System.Text.RegularExpressions;

namespace ClienteTFVC;

internal sealed record TextMergeResult(string Text, bool HasConflicts);

internal static class TextMerge
{
    private sealed record Edit(int Start, int End, string[] Replacement);
    private static readonly UTF8Encoding Utf8 = new(false, true);

    public static (string Text, bool Bom) Decode(byte[] data)
    {
        var bom = data.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF });
        var text = Utf8.GetString(data, bom ? 3 : 0, data.Length - (bom ? 3 : 0));
        if (text.Any(c => c == '\0' || (char.IsControl(c) && c is not ('\r' or '\n' or '\t'))))
            throw new InvalidDataException("O arquivo não é texto UTF-8 suportado.");
        return (text, bom);
    }

    public static byte[] Encode(string text, bool bom)
    {
        var bytes = Utf8.GetBytes(text);
        return bom ? new byte[] { 0xEF, 0xBB, 0xBF }.Concat(bytes).ToArray() : bytes;
    }

    public static TextMergeResult Merge(string original, string local, string remote)
    {
        if (local == original) return new(remote, false);
        if (remote == original || local == remote) return new(local, false);
        var source = Lines(original); var a = Lines(local); var b = Lines(remote);
        var left = Diff(source, a); var right = Diff(source, b);
        foreach (var x in left)
            foreach (var y in right)
                if (Overlap(x, y) && !(x.Start == y.Start && x.End == y.End && x.Replacement.SequenceEqual(y.Replacement)))
                {
                    var newline = local.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
                    return new($"<<<<<<< LOCAL{newline}{EnsureEnd(local, newline)}======={newline}{EnsureEnd(remote, newline)}>>>>>>> SERVIDOR{newline}", true);
                }
        var changes = left.Concat(right).DistinctBy(x => (x.Start, x.End, string.Concat(x.Replacement))).OrderBy(x => x.Start).ThenBy(x => x.End).ToList();
        var output = new StringBuilder(); var position = 0;
        foreach (var change in changes)
        {
            for (; position < change.Start; position++) output.Append(source[position]);
            foreach (var line in change.Replacement) output.Append(line);
            position = change.End;
        }
        for (; position < source.Length; position++) output.Append(source[position]);
        return new(output.ToString(), false);
    }
    private static string EnsureEnd(string text, string newline) => text.Length == 0 || text.EndsWith('\n') ? text : text + newline;
    private static string[] Lines(string text) => Regex.Matches(text, @"[^\n]*\n|[^\n]+$").Select(x => x.Value).ToArray();
    private static bool Overlap(Edit a, Edit b) => a.Start == b.Start || (a.Start < b.End && b.Start < a.End) ||
        (a.Start == a.End && a.Start > b.Start && a.Start < b.End) || (b.Start == b.End && b.Start > a.Start && b.Start < a.End);
    private static List<Edit> Diff(string[] original, string[] changed)
    {
        if ((long)(original.Length + 1) * (changed.Length + 1) > 2_000_000) throw new InvalidDataException("Arquivo grande demais para mesclagem interativa.");
        var lcs = new int[original.Length + 1, changed.Length + 1];
        for (var i = original.Length - 1; i >= 0; i--)
            for (var j = changed.Length - 1; j >= 0; j--)
                lcs[i, j] = original[i] == changed[j] ? 1 + lcs[i + 1, j + 1] : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
        var result = new List<Edit>(); int x = 0, y = 0;
        while (x < original.Length || y < changed.Length)
        {
            if (x < original.Length && y < changed.Length && original[x] == changed[y]) { x++; y++; continue; }
            var start = x; var replacement = new List<string>();
            while (x < original.Length || y < changed.Length)
            {
                if (x < original.Length && y < changed.Length && original[x] == changed[y]) break;
                if (y < changed.Length && (x == original.Length || lcs[x, y + 1] > lcs[x + 1, y])) replacement.Add(changed[y++]);
                else x++;
            }
            result.Add(new Edit(start, x, replacement.ToArray()));
        }
        return result;
    }
}
