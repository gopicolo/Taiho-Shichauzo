using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Yua.Core.Translation;

/// <summary>Points at one text token: scene index, token index and an optional hidden prefix.</summary>
public readonly record struct TokenRef(int Scene, int Token, string? PrefixHex);

public sealed class RecipeEntry
{
    public LineKind Kind { get; init; }
    public TokenRef? NameRef { get; init; }
    /// <summary>Original speaker name, looked up in the <see cref="NameGlossary"/>.</summary>
    public string? NameText { get; init; }
    /// <summary>Choices only: number of options, which must stay the same.</summary>
    public int OptionCount { get; init; }
    public required List<List<TokenRef>> Segments { get; init; }
    public required List<string> ImportantGaps { get; init; }

    // Texts inside the executable (see Exe.ExeTexts); null for script lines.
    /// <summary>RAM address of an executable text.</summary>
    public uint? ExeAddress { get; init; }
    /// <summary>Bytes available in place for an executable text.</summary>
    public int? ByteBudget { get; init; }
    /// <summary>The executable text ends with <c>E</c>.</summary>
    public bool Terminated { get; init; }
    /// <summary>Original bytes of the executable text, to restore untranslated lines.</summary>
    public string? OriginalHex { get; init; }
    /// <summary>File offsets of the pointer-table words that point at the executable text.</summary>
    public List<int> Pointers { get; init; } = [];
    /// <summary>Fixed 16 px cells per line (mail/item/save screens); 0 for proportional boxes.</summary>
    public int Cells { get; init; }
    /// <summary>Fixed-length text: translations are padded with spaces to this many characters.</summary>
    public int PadTo { get; init; }
}

/// <summary>
/// Companion file of a sheet (<c>.recipes/NAME.recipe.json</c>) recording which tokens each
/// <c>[Lxxxx]</c> line came from.
/// </summary>
public sealed class Recipe
{
    public string SourceDat { get; init; } = "";
    public Dictionary<string, RecipeEntry> Entries { get; } = new();

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static Recipe Load(string path)
    {
        var root = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        var recipe = new Recipe { SourceDat = root["source_dat"]?.GetValue<string>() ?? "" };
        foreach (var (lid, node) in root["entries"]!.AsObject())
        {
            var o = node!.AsObject();
            recipe.Entries[lid] = new RecipeEntry
            {
                Kind = o["kind"]!.GetValue<string>() switch
                {
                    "dialogue" => LineKind.Dialogue,
                    "choice" => LineKind.Choice,
                    "caption" => LineKind.Caption,
                    _ => LineKind.Single,
                },
                NameRef = o["name_ref"] is JsonArray nr ? ReadRef(nr) : null,
                NameText = o["name"]?.GetValue<string>(),
                OptionCount = o["options"]?.GetValue<int>() ?? 0,
                Segments = o["segments"]!.AsArray()
                    .Select(seg => seg!.AsArray().Select(r => ReadRef(r!.AsArray())).ToList()).ToList(),
                ImportantGaps = o["important_gaps"]!.AsArray().Select(g => g!.GetValue<string>()).ToList(),
                ExeAddress = o["exe_address"] is JsonNode ea ? Convert.ToUInt32(ea.GetValue<string>(), 16) : null,
                ByteBudget = o["budget"]?.GetValue<int>(),
                Terminated = o["terminated"]?.GetValue<bool>() ?? false,
                OriginalHex = o["original"]?.GetValue<string>(),
                Pointers = o["pointers"] is JsonArray pa ? pa.Select(x => Convert.ToInt32(x!.GetValue<string>(), 16)).ToList() : [],
                Cells = o["cells"]?.GetValue<int>() ?? 0,
                PadTo = o["pad_to"]?.GetValue<int>() ?? 0,
            };
        }
        return recipe;
    }

    private static TokenRef ReadRef(JsonArray a) =>
        new(a[0]!.GetValue<int>(), a[1]!.GetValue<int>(), a[2]?.GetValue<string>());

    public void Save(string path)
    {
        var entries = new JsonObject();
        foreach (var (lid, e) in Entries)
        {
            var o = new JsonObject { ["kind"] = e.Kind.ToString().ToLowerInvariant() };
            if (e.NameRef is { } nr)
            {
                o["name_ref"] = WriteRef(nr);
                o["name"] = e.NameText;
            }
            if (e.Kind is LineKind.Choice or LineKind.Caption) o["options"] = e.OptionCount;
            o["segments"] = new JsonArray(e.Segments
                .Select(seg => (JsonNode)new JsonArray(seg.Select(r => (JsonNode)WriteRef(r)).ToArray())).ToArray());
            o["important_gaps"] = new JsonArray(e.ImportantGaps.Select(g => (JsonNode)JsonValue.Create(g)!).ToArray());
            if (e.ExeAddress is uint ea)
            {
                o["exe_address"] = ea.ToString("X8");
                o["budget"] = e.ByteBudget;
                o["terminated"] = e.Terminated;
                o["original"] = e.OriginalHex;
                o["pointers"] = new JsonArray(e.Pointers.Select(p => (JsonNode)JsonValue.Create(p.ToString("X"))!).ToArray());
                if (e.Cells > 0) o["cells"] = e.Cells;
                if (e.PadTo > 0) o["pad_to"] = e.PadTo;
            }
            entries[lid] = o;
        }
        var root = new JsonObject { ["source_dat"] = SourceDat, ["entries"] = entries };
        File.WriteAllText(path, root.ToJsonString(WriteOptions));
    }

    private static JsonArray WriteRef(TokenRef r) =>
        new(JsonValue.Create(r.Scene), JsonValue.Create(r.Token), r.PrefixHex is null ? null : JsonValue.Create(r.PrefixHex));
}
