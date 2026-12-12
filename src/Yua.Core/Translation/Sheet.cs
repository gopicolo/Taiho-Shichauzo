using System.Text;
using System.Text.RegularExpressions;

namespace Yua.Core.Translation;

/// <summary>One translatable line: <c>[L0001] original</c> followed by <c>&gt;&gt; translation</c>.</summary>
public sealed class SheetEntry
{
    public required string Id { get; init; }
    public required string Original { get; init; }
    public string Translation { get; set; } = "";
    public int? Scene { get; init; }
    /// <summary>A choice menu: one option per line, separated by %R.</summary>
    public bool IsChoice { get; init; }
    /// <summary>A caption banner at the top of the screen: one short line, no %R.</summary>
    public bool IsCaption { get; init; }
    /// <summary>Index of the <c>&gt;&gt;</c> row in the file.</summary>
    internal int Row { get; init; }
}

/// <summary>
/// A translation sheet (<c>NAME.txt</c>), plain UTF-8 that can also be edited in any text
/// editor. Everything that isn't a translation row is preserved verbatim when saving.
/// </summary>
public sealed partial class Sheet
{
    public const string Extension = ".txt";

    /// <summary>Marks choice menus in the original column.</summary>
    public const string ChoiceTag = "<choice> ";

    /// <summary>Marks caption banners in the original column.</summary>
    public const string CaptionTag = "<caption> ";

    [GeneratedRegex(@"^\[(\w+)\](.*)$")]
    private static partial Regex LineRegex();

    [GeneratedRegex(@"^-----\s*Scene\s+(\d+)\s*-----")]
    private static partial Regex SceneRegex();

    /// <summary>Only ASCII blanks are trimmed; an ideographic space (U+3000) can be real text.</summary>
    private static readonly char[] AsciiBlanks = [' ', '\t'];

    private readonly List<string> _rows;

    public string Path { get; }
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);
    public IReadOnlyList<SheetEntry> Entries { get; }
    public bool IsDirty { get; private set; }

    private Sheet(string path, List<string> rows, List<SheetEntry> entries)
    {
        Path = path;
        _rows = rows;
        Entries = entries;
    }

    public static Sheet Load(string path) => Parse(path, File.ReadAllText(path, Encoding.UTF8));

    public static Sheet Parse(string path, string content)
    {
        var rows = content.Split('\n').ToList();
        var entries = new List<SheetEntry>();
        int? scene = null;
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i].TrimEnd('\r');
            var s = SceneRegex().Match(row);
            if (s.Success) scene = int.Parse(s.Groups[1].Value);
            var m = LineRegex().Match(row);
            if (m.Success && i + 1 < rows.Count && rows[i + 1].StartsWith(">>"))
            {
                string original = m.Groups[2].Value.Trim(AsciiBlanks);
                bool choice = original.StartsWith(ChoiceTag, StringComparison.Ordinal);
                if (choice) original = original[ChoiceTag.Length..];
                bool caption = original.StartsWith(CaptionTag, StringComparison.Ordinal);
                if (caption) original = original[CaptionTag.Length..];
                var cells = System.Text.RegularExpressions.Regex.Match(original, @"^<cells (\d+)> ");
                if (cells.Success) original = original[cells.Length..];
                entries.Add(new SheetEntry
                {
                    Id = m.Groups[1].Value,
                    Original = original,
                    IsChoice = choice,
                    IsCaption = caption,
                    Translation = rows[i + 1].TrimEnd('\r')[2..].Trim(AsciiBlanks),
                    Scene = scene,
                    Row = i + 1,
                });
                i++;
            }
        }
        return new Sheet(path, rows, entries);
    }

    /// <summary>Updates a translation. Line breaks typed by the user become <c>%R</c>.</summary>
    public void SetTranslation(SheetEntry entry, string text)
    {
        text = text.Replace("\r", "").Replace("\n", "%R").Trim(AsciiBlanks);
        if (text == entry.Translation) return;
        entry.Translation = text;
        _rows[entry.Row] = ">> " + text;
        IsDirty = true;
    }

    /// <summary>Atomic save (write to temp file, then replace).</summary>
    public void Save()
    {
        if (!IsDirty) return;
        var tmp = Path + ".tmp";
        File.WriteAllText(tmp, string.Join("\n", _rows), new UTF8Encoding(false));
        File.Move(tmp, Path, overwrite: true);
        IsDirty = false;
    }

    /// <summary>Line id → translation for every line that has one.</summary>
    public Dictionary<string, string> Translations() =>
        Entries.Where(e => e.Translation.Length > 0).ToDictionary(e => e.Id, e => e.Translation);

    public static readonly string[] Header =
    [
        "# YUA Studio translation sheet. Type the translation after '>>'.",
        "# A blank '>>' keeps the original text.",
        "# Don't edit the [Lxxxx] tags or the original lines.",
        "# 【Name】 in the original is the speaker. Names are translated once in",
        "# names.txt; type only what is said. (Start with 【Other】 to override.)",
        "# %R is a line break: add or remove as many as you need.",
        "# <choice> lines are menus: one option per line, same number of %R.",
        "# <caption> lines are banners at the top of the screen: one short line.",
        "# %W(n) %S(n) %U(n) %V(..) are pauses, colors and cues: keep, move,",
        "# change or delete them as you like (they don't affect the story).",
    ];
}
