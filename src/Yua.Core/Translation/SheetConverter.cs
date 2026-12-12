using System.Text;
using Yua.Core.Script;

namespace Yua.Core.Translation;

/// <summary>Converts between script files and translation sheets.</summary>
public static class SheetConverter
{
    /// <summary>
    /// Writes a sheet and its recipe for one script, and counts the speaker names into
    /// <paramref name="nameCounts"/>. Scenes without text are skipped and leftover bytes that
    /// merely decode as text are left out.
    /// </summary>
    public static int Extract(string datPath, string sheetPath, string recipePath, Dictionary<string, int>? nameCounts = null)
    {
        var dat = DatFile.Load(datPath);
        var output = new List<string>(Sheet.Header);
        var recipe = new Recipe { SourceDat = Path.GetFileName(datPath) };
        int lineNo = 0;

        for (int si = 0; si < dat.Scenes.Count; si++)
        {
            var tokens = dat.Scenes[si];
            if (!tokens.Any(t => t.IsText)) continue;
            var (lines, prefixes) = LineGrouper.Group(tokens);
            if (lines.Count == 0) continue;
            bool headerPending = true;

            TokenRef Ref(int ti) =>
                new(si, ti, prefixes.TryGetValue(ti, out var p) ? Convert.ToHexString(p).ToLowerInvariant() : null);

            foreach (var line in lines)
            {
                if (line.Text is null || line.Hidden) continue;
                if (headerPending)
                {
                    output.Add($"\n----- Scene {si} -----");
                    headerPending = false;
                }
                string lid = $"L{++lineNo:D4}";
                recipe.Entries[lid] = new RecipeEntry
                {
                    Kind = line.Kind,
                    NameRef = line.NameRef is int nr ? Ref(nr) : null,
                    NameText = line.NameText,
                    OptionCount = line.OptionCount,
                    Segments = line.Segments.Select(seg => seg.Select(Ref).ToList()).ToList(),
                    ImportantGaps = line.ImportantGaps,
                };
                if (line.NameText is not null && nameCounts is not null)
                    nameCounts[line.NameText] = nameCounts.GetValueOrDefault(line.NameText) + 1;
                output.Add($"[{lid}] {Tag(line.Kind)}{line.Text}");
                output.Add(">> ");
            }
        }

        File.WriteAllText(sheetPath, string.Join("\n", output) + "\n", new UTF8Encoding(false));
        recipe.Save(recipePath);
        return lineNo;
    }

    /// <summary>
    /// Rebuilds a script from the ORIGINAL file plus translations. Control bytes always come
    /// from the original; only text tokens are replaced. Every name plate is translated from
    /// <paramref name="names"/>, even on lines that aren't translated yet.
    /// </summary>
    /// <exception cref="TranslationException">A line can't be applied (bad marker, character...).</exception>
    public static byte[] Repack(string originalDatPath, IReadOnlyDictionary<string, string> translations,
                                Recipe recipe, NameGlossary? names = null)
    {
        var dat = DatFile.Load(originalDatPath);

        void SetText(TokenRef r, string text)
        {
            var tok = dat.Scenes[r.Scene][r.Token];
            if (!tok.IsText)
                throw new TranslationException($"Recipe points at a non-text token [{r.Scene}:{r.Token}]; recipe and script don't match.");
            var prefix = r.PrefixHex is null ? [] : Convert.FromHexString(r.PrefixHex);
            tok.Bytes = [.. prefix, .. Markers.EncodeWithBreaks(text)];
        }

        foreach (var (lid, entry) in recipe.Entries)
        {
            translations.TryGetValue(lid, out var text);
            var (name, body) = Resolve(entry, text);
            if (entry.NameRef is { } nameRef)
            {
                string? translatedName = name ?? (entry.NameText is { } original ? names?.Translate(original) : null);
                if (translatedName is not null) SetText(nameRef, translatedName);
            }
            if (string.IsNullOrEmpty(body)) continue;

            CheckChoice(entry, lid, body);
            var split = Markers.TrySplitAtGaps(body, entry.ImportantGaps);
            if (split is null)
            {
                // Markers were added, removed or changed: write the whole line into the first
                // text token with the markers inline, and empty every other token of the line
                // (its texts, breaks and the original pause/color tokens between them).
                var first = entry.Segments[0][0];
                var last = entry.Segments[^1][^1];
                var lineScene = dat.Scenes[first.Scene];
                if (last.Scene != first.Scene)
                    throw new TranslationException($"{lid}: line spans two scenes; recipe and script don't match.");
                var tok0 = lineScene[first.Token];
                if (!tok0.IsText)
                    throw new TranslationException($"Recipe points at a non-text token [{first.Scene}:{first.Token}]; recipe and script don't match.");
                var prefix0 = first.PrefixHex is null ? [] : Convert.FromHexString(first.PrefixHex);
                tok0.Bytes = [.. prefix0, .. Markers.EncodeInline(body, lid)];
                foreach (var segment in entry.Segments)
                    foreach (var r in segment)
                        if (r != first) SetText(r, "");
                for (int t = first.Token + 1; t < last.Token; t++)
                {
                    if (lineScene[t].IsText) continue;
                    if (Markers.ParseEmbedded(lineScene[t].Bytes) is null)
                        throw new TranslationException($"{lid}: unexpected control bytes inside a line; recipe and script don't match.");
                    lineScene[t].Bytes = [];
                }
                continue;
            }
            var (pieces, gaps) = split.Value;
            if (pieces.Count != entry.Segments.Count)
                throw new TranslationException($"{lid}: internal mismatch ({pieces.Count} pieces for {entry.Segments.Count} segments).");
            for (int k = 0; k < pieces.Count; k++)
            {
                var segment = entry.Segments[k];
                SetText(segment[0], pieces[k]);
                foreach (var extra in segment.Skip(1)) SetText(extra, "");
                // Tokens of one segment are only separated by bare line breaks. The
                // translation carries its own %R, so the original breaks are dropped;
                // otherwise every original break would be duplicated.
                var scene = dat.Scenes[segment[0].Scene];
                for (int t = segment[0].Token + 1; t < segment[^1].Token; t++)
                {
                    if (scene[t].IsText) continue;
                    if (Markers.ParseEmbedded(scene[t].Bytes)?.All(m => m == "%R") != true)
                        throw new TranslationException($"{lid}: unexpected control bytes inside a line; recipe and script don't match.");
                    scene[t].Bytes = [];
                }
                // The control between two segments holds the original markers; rebuild it
                // as typed so the line breaks around them can move.
                if (k < gaps.Count)
                {
                    int gapToken = segment[^1].Token + 1;
                    if (scene[gapToken].IsText || Markers.ParseEmbedded(scene[gapToken].Bytes) is null
                        || gapToken + 1 != entry.Segments[k + 1][0].Token)
                        throw new TranslationException($"{lid}: unexpected bytes between markers; recipe and script don't match.");
                    scene[gapToken].Bytes = Markers.EncodeGroup(gaps[k]);
                }
            }
        }
        foreach (var lid in translations.Keys.Where(k => !recipe.Entries.ContainsKey(k)))
            throw new TranslationException($"Line {lid} isn't in the recipe. Were sheets from different scripts mixed up?");
        return DatFile.Xor(dat.Build());
    }

    /// <summary>
    /// Splits a translation into an optional per-line name override (<c>【Name】</c> at the
    /// start, only for lines with a speaker) and the text itself.
    /// </summary>
    public static (string? Name, string? Body) Resolve(RecipeEntry entry, string? text)
    {
        if (string.IsNullOrEmpty(text)) return (null, null);
        if (entry.NameRef is null) return (null, text);
        // Some header texts are themselves bracketed (location titles like 【綿糸町】).
        if (entry.NameText is { } original && text.StartsWith($"\u3010{original}\u3011", StringComparison.Ordinal))
            return (original, text[(original.Length + 2)..]);
        return Markers.TrySplitName(text, out var name, out var body) ? (name, body) : (null, text);
    }

    private static string Tag(LineKind kind) => kind switch
    {
        LineKind.Choice => Sheet.ChoiceTag,
        LineKind.Caption => Sheet.CaptionTag,
        _ => "",
    };

    private static void CheckChoice(RecipeEntry entry, string lineId, string body)
    {
        if (entry.Kind == LineKind.Caption)
        {
            if (body.Contains("%R"))
                throw new TranslationException($"{lineId}: a caption banner has a single line; remove the %R.");
            return;
        }
        if (entry.Kind != LineKind.Choice) return;
        int options = body.Split("%R").Length;
        if (options != entry.OptionCount)
            throw new TranslationException(
                $"{lineId}: this menu has {entry.OptionCount} options, one per line (separated by %R); found {options}.");
    }

    /// <summary>
    /// Checks one translation without building anything. Returns the error, or null if the
    /// line would repack cleanly.
    /// </summary>
    public static string? Validate(RecipeEntry? entry, string lineId, string text)
    {
        if (text.Length == 0) return null;
        if (entry is null) return $"{lineId} isn't in the recipe; extract the script again.";
        try
        {
            if (entry.ExeAddress is not null) return Exe.ExeTexts.Check(entry, lineId, text);
            var (name, body) = Resolve(entry, text);
            if (name is not null) Text.FullwidthMap.EncodeText(name);
            body ??= "";
            CheckChoice(entry, lineId, body);
            Markers.EncodeInline(body, lineId);
            return null;
        }
        catch (TranslationException ex)
        {
            return ex.Message;
        }
    }
}
