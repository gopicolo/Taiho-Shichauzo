using System.Text.RegularExpressions;

namespace Yua.Core.Script;

/// <summary>One script file: the name its sheet uses, where it is, and where it goes on the disc.</summary>
/// <param name="Name">Sheet/recipe name (the file name without extension, made unique if needed).</param>
/// <param name="Source">Full path of the original file.</param>
/// <param name="DiscFolder">Folder relative to the output root, with '/' separators ("" = root).</param>
/// <param name="FileName">File name on the disc, e.g. <c>01DX_01.DAT</c>.</param>
public sealed record ScriptFile(string Name, string Source, string DiscFolder, string FileName);

/// <summary>
/// Finds the game's script files and works out where each one belongs on the disc, so a repack
/// can recreate the disc's folders instead of dropping every file in one place.
/// </summary>
/// <remarks>
/// <para>Point the input at the extracted disc (its root or its <c>DATA</c> folder): every
/// script is found in its subfolder and the output mirrors that layout exactly.</para>
/// <para>For a flat folder of scripts, the location comes from the path table in the game's
/// executable (<see cref="KnownFolders"/>). Scripts the executable doesn't name are left at the
/// output root and reported, since their folder can't be known without the disc.</para>
/// </remarks>
public static class ScriptLayout
{
    /// <summary>File names of the game's scripts (fonts, animations and the like are skipped).</summary>
    private static readonly Regex ScriptName = new(
        @"^(\d\d[A-Z]X(_\w+)?|END\w*|PMDX_\d_\d|PTM_\w+)\.DAT$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Folder of each script on the disc, from the path table in SLPM_867.82.</summary>
    private static readonly Dictionary<string, string> KnownFolders = Build(
        ("DATA/EDATA", "01DX_01 01DX_02 02DX_01 02DX_02 02DX_03 03DX_01 03DX_02 03DX_03 " +
                       "04DX_01A 04DX_01B 04DX_02A 04DX_02B 04DX_03A 04DX_03B 05DX_01"),
        ("DATA/EDATA2", "06DX_01 06DX_02 07DX_01 07DX_02A 07DX_02B 08DX_01 08DX_02 08DX_03A " +
                        "08DX_03B 08DX_03C 09DX_01 09DX_02 09DX_03A 09DX_03C 10DX_01 10DX_02 " +
                        "10DX_03 END_DX END2"));

    private static Dictionary<string, string> Build(params (string Folder, string Names)[] groups)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (folder, names) in groups)
            foreach (var n in names.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                map[n] = folder;
        return map;
    }

    public static bool IsScriptName(string fileName) => ScriptName.IsMatch(fileName);

    /// <summary>
    /// Event scripts PMDX_a_b are event a × 6 + b; FUN_80025d18 reads events 0–23 from
    /// <c>DATA/PEVENT</c> and the rest from <c>DATA/PEVENT2</c>.
    /// </summary>
    private static string EventFolder(string stem)
    {
        var m = Regex.Match(stem, @"^PMDX_(\d)_(\d)$", RegexOptions.IgnoreCase);
        if (!m.Success) return "";
        int ev = int.Parse(m.Groups[1].Value) * 6 + int.Parse(m.Groups[2].Value);
        return ev < 24 ? "DATA/PEVENT" : "DATA/PEVENT2";
    }

    /// <summary>
    /// Every script under <paramref name="folder"/> and its subfolders (fonts, animations and
    /// other data files are skipped by name).
    /// </summary>
    public static List<ScriptFile> Scan(string folder)
    {
        var found = new List<(string Path, string Relative)>();
        foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            if (!path.EndsWith(".DAT", StringComparison.OrdinalIgnoreCase)) continue;
            string relative = Path.GetRelativePath(folder, Path.GetDirectoryName(path)!)
                                  .Replace('\\', '/');
            if (relative == ".") relative = "";
            if (!IsScriptName(Path.GetFileName(path))) continue;
            if (relative.Split('/').Any(p => p.StartsWith('.'))) continue; // backups, recipes
            found.Add((path, relative));
        }

        // Names must be unique for sheets: a name found in two folders gets its folder as prefix.
        var duplicate = found.GroupBy(f => Path.GetFileNameWithoutExtension(f.Path), StringComparer.OrdinalIgnoreCase)
                             .Where(g => g.Count() > 1).Select(g => g.Key)
                             .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var scripts = new List<ScriptFile>();
        foreach (var (path, relative) in found)
        {
            string stem = Path.GetFileNameWithoutExtension(path);
            string name = duplicate.Contains(stem) && relative.Length > 0
                ? relative.Replace('/', '_') + "_" + stem
                : stem;
            string disc = relative.Length > 0 ? relative : KnownFolders.GetValueOrDefault(stem, EventFolder(stem));
            scripts.Add(new ScriptFile(name, path, disc, Path.GetFileName(path)));
        }
        return scripts.OrderBy(s => s.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>Where a repacked script is written under <paramref name="outputRoot"/>.</summary>
    public static string OutputPath(string outputRoot, ScriptFile script) =>
        Path.Combine(new[] { outputRoot }.Concat(script.DiscFolder.Split('/', StringSplitOptions.RemoveEmptyEntries))
                                         .Append(script.FileName).ToArray());
}
