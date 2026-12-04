using System.Globalization;

namespace ClienteTFVC;

internal static class TypeAheadSearch
{
    public static int Find(IReadOnlyList<string> names, string query, int startIndex)
    {
        if (names.Count == 0 || string.IsNullOrWhiteSpace(query)) return -1;
        var compare = CultureInfo.CurrentCulture.CompareInfo;
        for (var offset = 0; offset < names.Count; offset++)
        {
            var index = ((Math.Max(startIndex, 0) % names.Count) + offset) % names.Count;
            if (compare.IsPrefix(names[index], query, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace)) return index;
        }
        return -1;
    }
}
