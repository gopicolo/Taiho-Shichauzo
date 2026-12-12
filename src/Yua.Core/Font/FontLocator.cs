namespace Yua.Core.Font;

/// <summary>
/// Finds the game's font folder (the one with <c>JIS_A.DAT</c>, usually <c>DATA\FONT</c> on the
/// disc) near folders the user already picked, so it rarely has to be chosen by hand.
/// </summary>
public static class FontLocator
{
    private const string Marker = "JIS_A.DAT";

    /// <summary>Searches each start folder, its parents (2 levels) and their subfolders (3 levels).</summary>
    public static string? Find(params string?[] startFolders)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var start in startFolders)
        {
            if (string.IsNullOrWhiteSpace(start)) continue;
            var dir = Directory.Exists(start) ? new DirectoryInfo(start) : new FileInfo(start).Directory;
            for (int up = 0; dir is not null && up <= 2; up++, dir = dir.Parent)
            {
                if (!seen.Add(dir.FullName)) continue;
                var hit = Search(dir, 3);
                if (hit is not null) return hit;
            }
        }
        return null;
    }

    private static string? Search(DirectoryInfo dir, int depth)
    {
        try
        {
            if (dir.EnumerateFiles().Any(f => f.Name.Equals(Marker, StringComparison.OrdinalIgnoreCase)))
                return dir.FullName;
            if (depth == 0) return null;
            // Folders named like FONT first: that's where the game keeps them.
            foreach (var sub in dir.EnumerateDirectories()
                         .OrderBy(d => d.Name.Contains("FONT", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                         .Take(64))
            {
                var hit = Search(sub, depth - 1);
                if (hit is not null) return hit;
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            // Unreadable folders are simply skipped.
        }
        return null;
    }
}
