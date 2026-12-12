using System.Text;

namespace Yua.Core.Translation;

/// <summary>
/// Speaker names, translated once for the whole game (<c>names.txt</c> in the sheet folder):
/// <code>
///   亮介 = Ryousuke
///   夏実 = Natsumi
/// </code>
/// On repack every name plate uses this table, so sheets only contain what each character
/// says. A blank translation keeps the original name.
/// </summary>
public sealed class NameGlossary
{
    public const string FileName = "names.txt";

    public sealed class Name
    {
        public required string Original { get; init; }
        public string Translation { get; set; } = "";
        /// <summary>How many lines this name appears on (filled by extraction).</summary>
        public int Count { get; set; }
    }

    private readonly List<Name> _names = [];
    private readonly Dictionary<string, Name> _byOriginal = new();

    public IReadOnlyList<Name> Names => _names;
    public bool IsDirty { get; private set; }

    public static string PathIn(string sheetFolder) => System.IO.Path.Combine(sheetFolder, FileName);

    public static NameGlossary Load(string path)
    {
        var glossary = new NameGlossary();
        if (!File.Exists(path)) return glossary;
        foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
        {
            if (raw.StartsWith('#') || !raw.Contains('=')) continue;
            int eq = raw.IndexOf('=');
            string original = raw[..eq].Trim(' ', '\t');
            string rest = raw[(eq + 1)..];
            int count = 0;
            int hash = rest.LastIndexOf("  #", StringComparison.Ordinal);
            if (hash >= 0)
            {
                int.TryParse(new string(rest[(hash + 3)..].Where(char.IsDigit).ToArray()), out count);
                rest = rest[..hash];
            }
            if (original.Length == 0) continue;
            glossary.Add(original, count).Translation = rest.Trim(' ', '\t');
        }
        glossary.IsDirty = false;
        return glossary;
    }

    public Name Add(string original, int count = 0)
    {
        if (_byOriginal.TryGetValue(original, out var existing)) return existing;
        var name = new Name { Original = original, Count = count };
        _names.Add(name);
        _byOriginal[original] = name;
        IsDirty = true;
        return name;
    }

    /// <summary>Translated name, or null when it hasn't been translated yet.</summary>
    public string? Translate(string original) =>
        _byOriginal.TryGetValue(original, out var n) && n.Translation.Length > 0 ? n.Translation : null;

    public void SetTranslation(Name name, string translation)
    {
        translation = translation.Trim(' ', '\t');
        if (translation == name.Translation) return;
        name.Translation = translation;
        IsDirty = true;
    }

    /// <summary>Replaces counts with fresh ones and orders by frequency (most used first).</summary>
    public void SetCounts(IReadOnlyDictionary<string, int> counts)
    {
        foreach (var (original, count) in counts) Add(original).Count = count;
        foreach (var n in _names.Where(n => !counts.ContainsKey(n.Original))) n.Count = 0;
        // Entries no script uses any more (e.g. text an older version took for a name) are
        // dropped, unless they were translated: those are kept so no typed work is lost.
        foreach (var stale in _names.Where(n => n.Count == 0 && n.Translation.Length == 0).ToList())
        {
            _names.Remove(stale);
            _byOriginal.Remove(stale.Original);
        }
        _names.Sort((a, b) => b.Count != a.Count ? b.Count.CompareTo(a.Count) : string.CompareOrdinal(a.Original, b.Original));
        IsDirty = true;
    }

    /// <summary>Takes an entry out of the glossary (e.g. text that turned out not to be a name).</summary>
    public void Remove(Name name)
    {
        if (_names.Remove(name)) _byOriginal.Remove(name.Original);
        IsDirty = true;
    }

    public void Save(string path)
    {
        var sb = new StringBuilder();
        sb.Append("# YUA Studio speaker names. Type each translation after '=' once:\n");
        sb.Append("# every name plate in the game uses it. Blank = keep the original.\n");
        sb.Append("# The number after # is how many lines use the name (informative).\n\n");
        foreach (var n in _names)
            sb.Append($"{n.Original} = {n.Translation}{(n.Count > 0 ? $"  # {n.Count}" : "")}\n");
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
        IsDirty = false;
    }
}
