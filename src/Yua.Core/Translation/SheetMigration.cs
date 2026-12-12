namespace Yua.Core.Translation;

/// <summary>
/// Carries translations from an old sheet into a freshly extracted one, so improving the
/// extractor never throws typed work away. Lines are matched by their original text (without
/// the speaker tag, which a newer extractor may add or drop), in order.
/// </summary>
public static class SheetMigration
{
    /// <summary>How far ahead of the last match an identical original is looked for first.</summary>
    private const int Window = 80;

    public sealed record Result(int Carried, List<SheetEntry> Unmatched);

    /// <summary>
    /// Copies every translation of <paramref name="old"/> into <paramref name="fresh"/> (which is
    /// saved if anything changed). Returns old translated lines that found no home.
    /// </summary>
    public static Result Carry(Sheet old, Sheet fresh)
    {
        var source = old.Entries.Where(e => e.Translation.Length > 0).ToList();
        var used = new bool[source.Count];
        int carried = 0, cursor = 0;

        foreach (var entry in fresh.Entries)
        {
            string key = Key(entry.Original);
            int found = -1;
            for (int k = cursor; k < Math.Min(source.Count, cursor + Window) && found < 0; k++)
                if (!used[k] && Key(source[k].Original) == key) found = k;
            for (int k = 0; k < source.Count && found < 0; k++)
                if (!used[k] && Key(source[k].Original) == key) found = k;
            if (found < 0) continue;
            used[found] = true;
            cursor = found + 1;
            fresh.SetTranslation(entry, source[found].Translation);
            carried++;
        }
        fresh.Save();
        return new Result(carried, source.Where((_, k) => !used[k]).ToList());
    }

    /// <summary>Original text without a leading <c>【Name】</c>.</summary>
    internal static string Key(string original)
    {
        if (original.StartsWith('【'))
        {
            int close = original.IndexOf('】');
            if (close > 0) return original[(close + 1)..];
        }
        return original;
    }
}
