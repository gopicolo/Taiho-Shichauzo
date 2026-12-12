using System.Text;
using Yua.Core.Script;
using Yua.Core.Text;

namespace Yua.Core.Translation;

public enum LineKind { Single, Dialogue, Choice, Caption }

/// <summary>One entry of a translation sheet, built from one or more text tokens.</summary>
public sealed class SheetLine
{
    public LineKind Kind { get; init; }
    public string? Text { get; init; }
    /// <summary>Token index of the speaker name, for dialogue lines that have one.</summary>
    public int? NameRef { get; init; }
    /// <summary>Original speaker name (key in the name glossary).</summary>
    public string? NameText { get; init; }
    /// <summary>For choices: how many options (one per on-screen line). Captions have 1.</summary>
    public int OptionCount { get; init; }
    /// <summary>Token indexes grouped into segments; segments are separated by <see cref="ImportantGaps"/>.</summary>
    public required List<List<int>> Segments { get; init; }
    public required List<string> ImportantGaps { get; init; }
    /// <summary>Leftover control data that only happens to decode as text; never shown.</summary>
    public bool Hidden { get; init; }
}

/// <summary>
/// Turns a scene's tokens into sheet lines: joins text separated only by inline markers,
/// attaches speaker names to their lines, recognizes choice menus and hides stray bytes that
/// decode as text but aren't.
/// </summary>
/// <remarks>
/// Names and choice options use the game's secondary text box: a header block
/// <c>A T [U n] text E D</c> right before the main text <c>T S n text E</c>. With one line it is
/// the speaker's name plate; with lines separated by <c>R</c> and a <c>B</c>/<c>I</c> opcode after
/// the main text, it is the list of options of a choice menu. When the main text ends with
/// <c>P 00 5A..5F</c> instead, the game shows the header alone as a caption banner at the top
/// of the screen (technically a menu with one option). A name plate may come right before
/// such a caption: <c>A T name E D … A T caption E D … T S n text E P 00 5x</c>.
/// </remarks>
public static class LineGrouper
{
    private const char OpenQuote = '「';   // 「
    private const string DialoguePunctuation = "「」『』（）！？、。‥･〜～!?.,";

    /// <summary>Speaker labels seen at least 3 times as real names and never as leftovers.</summary>
    private static readonly HashSet<string> KnownNames =
    [
        "　", "おばさん", "ちはる", "シェリル", "一同", "中嶋", "事務員", "住人",
        "作業員", "刑事", "占い師", "受付署員", "四課員１", "四課員２", "四課子分",
        "四課親分", "夏実", "女の子", "女の子１", "女性", "女性署員", "店員", "徳野",
        "本屋店主", "水泳男１", "水泳男２", "犯人", "男", "男の子", "男の子１",
        "男の子２", "男の子３", "男性署員", "男性職員", "男１", "男２", "男３",
        "痴漢男", "美幸", "葵", "課長", "警備員", "通行人", "通行人１", "通行人２",
        "通行人３", "通行人４", "運転手", "青年", "頼子", "亮介",
    ];

    private sealed class Block
    {
        public required List<string?> Parts; // text, marker, text, marker, ..., text
        public required List<int> Refs;
        public bool StartsDialogue;
        public required List<List<int>> Segments;
        public required List<string> Gaps;
        public bool HasNull => Parts.Any(p => p is null);
        public string Joined => string.Concat(Parts.Where(p => p is not null));
    }

    public static (List<SheetLine> Lines, Dictionary<int, byte[]> HiddenPrefixes) Group(List<Token> tokens)
    {
        var blocks = new List<Block>();
        var hiddenPrefixes = new Dictionary<int, byte[]>();
        var parts = new List<string?>();
        var refs = new List<int>();
        bool pendingDialogueStart = false, blockStartsDialogue = false;
        int i = 0, n = tokens.Count;

        while (i < n)
        {
            var tok = tokens[i];
            if (!tok.IsText)
            {
                if (IsDialogueStart(tok.Bytes)) pendingDialogueStart = true;
                i++;
                continue;
            }
            if (parts.Count == 0)
            {
                blockStartsDialogue = pendingDialogueStart;
                pendingDialogueStart = false;
            }
            string? s = ShiftJis.TryDecode(tok.Bytes);
            if (s is not null && TrySplitHiddenPrefix(s, tok.Bytes, out var prefix, out var visible))
            {
                hiddenPrefixes[i] = prefix;
                s = visible;
            }
            parts.Add(s);
            refs.Add(i);
            i++;
            if (i < n && !tokens[i].IsText)
            {
                var markers = Markers.ParseEmbedded(tokens[i].Bytes);
                if (markers is not null && i + 1 < n && tokens[i + 1].IsText)
                {
                    parts.Add(string.Concat(markers));
                    i++;
                    continue;
                }
            }
            blocks.Add(MakeBlock(parts, refs, blockStartsDialogue));
            parts = [];
            refs = [];
        }
        if (parts.Count > 0) blocks.Add(MakeBlock(parts, refs, false));

        return (MergeNames(blocks, tokens), hiddenPrefixes);
    }

    private static Block MakeBlock(List<string?> parts, List<int> refs, bool startsDialogue)
    {
        var segments = new List<List<int>> { new() { refs[0] } };
        var gaps = new List<string>();
        for (int p = 1, r = 1; p < parts.Count; p += 2, r++)
        {
            string marker = parts[p]!;
            if (Markers.IsBareBreakGroup(marker)) segments[^1].Add(refs[r]);
            else { gaps.Add(marker); segments.Add([refs[r]]); }
        }
        return new Block { Parts = parts, Refs = refs, StartsDialogue = startsDialogue, Segments = segments, Gaps = gaps };
    }

    /// <summary>
    /// Second pass: a short plain block followed by a quoted line becomes <c>【Name】「...」</c>.
    /// </summary>
    private static List<SheetLine> MergeNames(List<Block> blocks, List<Token> tokens)
    {
        var lines = new List<SheetLine>();
        int j = 0;
        while (j < blocks.Count)
        {
            var block = blocks[j];
            string joined = block.Joined;
            bool hasNull = block.HasNull;
            string? next = j + 1 < blocks.Count && !blocks[j + 1].HasNull ? blocks[j + 1].Joined : null;

            if (!hasNull && IsHeader(block, tokens))
            {
                // A caption shown on its own: A T text E D P 00 5A..5F (no question after it).
                if (IsCaptionOnItsOwn(block, tokens))
                {
                    lines.Add(new SheetLine
                    {
                        Kind = LineKind.Caption,
                        Text = joined,
                        OptionCount = 1,
                        Segments = block.Segments,
                        ImportantGaps = block.Gaps,
                    });
                    j++;
                    continue;
                }

                // Name plate, then a caption banner, then the line the name belongs to.
                if (block.Parts.Count == 1 && j + 2 < blocks.Count
                    && !blocks[j + 1].HasNull && !blocks[j + 2].HasNull
                    && IsHeader(blocks[j + 1], tokens) && blocks[j + 1].Parts.Count == 1
                    && IsDialogueStart(tokens[blocks[j + 1].Refs[^1] + 1].Bytes)
                    && IsFollowedByMenu(blocks[j + 2], tokens, singleOption: true))
                {
                    var cap = blocks[j + 1];
                    var said = blocks[j + 2];
                    lines.Add(new SheetLine
                    {
                        Kind = LineKind.Caption,
                        Text = cap.Joined,
                        OptionCount = 1,
                        Segments = cap.Segments,
                        ImportantGaps = cap.Gaps,
                    });
                    lines.Add(new SheetLine
                    {
                        Kind = LineKind.Dialogue,
                        Text = $"\u3010{joined}\u3011{said.Joined}",
                        NameRef = block.Refs[0],
                        NameText = joined,
                        Segments = said.Segments,
                        ImportantGaps = said.Gaps,
                    });
                    j += 3;
                    continue;
                }

                bool onlyBreaks = block.Parts.Where((_, k) => k % 2 == 1).All(m => Markers.IsBareBreakGroup(m!));
                bool opensDialogue = IsDialogueStart(tokens[block.Refs[^1] + 1].Bytes);
                bool singleOptionMenu = block.Parts.Count == 1 && j + 1 < blocks.Count
                                        && IsFollowedByMenu(blocks[j + 1], tokens, singleOption: true);
                if (block.Parts.Count == 1 && next is not null && opensDialogue && !singleOptionMenu)
                {
                    var nb = blocks[j + 1];
                    lines.Add(new SheetLine
                    {
                        Kind = LineKind.Dialogue,
                        Text = $"\u3010{joined}\u3011{next}",
                        NameRef = block.Refs[0],
                        NameText = joined,
                        Segments = nb.Segments,
                        ImportantGaps = nb.Gaps,
                    });
                    j += 2;
                    continue;
                }
                if ((singleOptionMenu || (block.Parts.Count > 1 && onlyBreaks && j + 1 < blocks.Count
                                          && IsFollowedByMenu(blocks[j + 1], tokens, singleOption: false))))
                {
                    lines.Add(new SheetLine
                    {
                        Kind = singleOptionMenu ? LineKind.Caption : LineKind.Choice,
                        Text = joined,
                        OptionCount = singleOptionMenu ? 1 : joined.Split("%R").Length,
                        Segments = block.Segments,
                        ImportantGaps = block.Gaps,
                    });
                    j++;
                    continue;
                }
            }

            if (!hasNull && next is not null && next.Length > 0 && next[0] == OpenQuote
                && LooksLikeRealText(next) && joined.Length is >= 2 and <= 6
                && !joined.Contains(OpenQuote) && !joined.Contains('%'))
            {
                var nb = blocks[j + 1];
                lines.Add(new SheetLine
                {
                    Kind = LineKind.Dialogue,
                    Text = $"【{joined}】{next}",
                    NameRef = block.Refs[0],
                    Segments = nb.Segments,
                    ImportantGaps = nb.Gaps,
                });
                j += 2;
                continue;
            }

            bool singleKanaByte = block.Refs.Count == 1
                && tokens[block.Refs[0]].Bytes.Length == 1
                && ShiftJis.IsHalfWidthKana(tokens[block.Refs[0]].Bytes[0]);
            if (block.Refs.Count > 1 || (block.StartsDialogue && !hasNull && LooksLikeRealText(joined) && !singleKanaByte))
            {
                lines.Add(new SheetLine
                {
                    Kind = LineKind.Dialogue,
                    Text = hasNull ? null : joined,
                    Segments = block.Segments,
                    ImportantGaps = block.Gaps,
                });
            }
            else
            {
                int first = block.Refs[0];
                bool single = block.Refs.Count == 1;
                bool leftover = !hasNull && (
                    singleKanaByte
                    || (single && IsPreNamePosition(tokens, first))
                    || (single && !LooksLikeRealText(joined) && IsUnclear(joined, IsNamePosition(tokens, first))));
                lines.Add(new SheetLine
                {
                    Kind = LineKind.Single,
                    Text = hasNull ? null : joined,
                    Segments = block.Segments,
                    ImportantGaps = block.Gaps,
                    Hidden = leftover,
                });
            }
            j++;
        }
        return lines;
    }

    /// <summary>
    /// Secondary-box text: preceded by <c>A T</c> (optionally <c>U n</c>, the color) and closed
    /// by <c>E D</c>, which shows it without waiting for a button press.
    /// </summary>
    private static bool IsHeader(Block block, List<Token> tokens)
    {
        int first = block.Refs[0], last = block.Refs[^1];
        if (first == 0 || tokens[first - 1].IsText || last + 1 >= tokens.Count || tokens[last + 1].IsText) return false;
        var before = tokens[first - 1].Bytes;
        var after = tokens[last + 1].Bytes;
        bool opens = before.AsSpan().EndsWith("AT"u8)
                     || (before.Length >= 4 && before.AsSpan(before.Length - 4, 3).SequenceEqual("ATU"u8));
        return opens && after.AsSpan().StartsWith("ED"u8);
    }

    /// <summary>
    /// The main text right after the options ends with a menu: <c>E B</c> (2–4 options),
    /// <c>E I</c>, or <c>E P 00 5A..5F</c> (a menu with a single option).
    /// </summary>
    private static bool IsFollowedByMenu(Block prompt, List<Token> tokens, bool singleOption)
    {
        int last = prompt.Refs[^1];
        if (last + 1 >= tokens.Count || tokens[last + 1].IsText) return false;
        var a = tokens[last + 1].Bytes;
        if (a.Length < 2 || a[0] != (byte)'E') return false;
        // Sprite (K, 3 bytes) and sound (M, 1 byte) commands may come between E and the menu.
        int i = 1;
        while (i < a.Length)
        {
            if (a[i] == (byte)'K' && i + 4 <= a.Length) i += 4;
            else if (a[i] == (byte)'M' && i + 2 <= a.Length) i += 2;
            else break;
        }
        if (i >= a.Length) return false;
        bool singleMenu = i + 3 <= a.Length && a[i] == (byte)'P' && a[i + 1] == 0 && a[i + 2] is >= 0x5A and <= 0x5F;
        return singleOption ? singleMenu : singleMenu || a[i] is (byte)'B' or (byte)'I';
    }

    /// <summary>
    /// A header shown at once as a caption banner: <c>A T text E D P 00 5A..5F</c>.
    /// </summary>
    private static bool IsCaptionOnItsOwn(Block block, List<Token> tokens)
    {
        int last = block.Refs[^1];
        var a = tokens[last + 1].Bytes;
        return a.Length >= 5 && a[0] == (byte)'E' && a[1] == (byte)'D' && a[2] == (byte)'P'
               && a[3] == 0 && a[4] is >= 0x5A and <= 0x5F;
    }

    /// <summary>Control containing the bytes 'T','S' starts a dialogue block.</summary>
    private static bool IsDialogueStart(byte[] b)
    {
        for (int k = 0; k + 1 < b.Length; k++)
            if (b[k] == 0x54 && b[k + 1] == 0x53) return true;
        return false;
    }

    private static bool LooksLikeRealText(string s) =>
        s.Length >= 3 || s.Any(c => DialoguePunctuation.Contains(c));

    /// <summary>Text right before a control ending in "ATU\0" that is followed by more text: leftover data.</summary>
    private static bool IsPreNamePosition(List<Token> tokens, int r)
    {
        if (r + 1 >= tokens.Count || tokens[r + 1].IsText) return false;
        if (!tokens[r + 1].Bytes.AsSpan().EndsWith(new byte[] { 0x41, 0x54, 0x55, 0x00 })) return false;
        return r + 2 < tokens.Count && tokens[r + 2].IsText;
    }

    /// <summary>Text right before a dialogue start: where a speaker name sits.</summary>
    private static bool IsNamePosition(List<Token> tokens, int r) =>
        r + 1 < tokens.Count && !tokens[r + 1].IsText && IsDialogueStart(tokens[r + 1].Bytes);

    private static bool IsUnclear(string text, bool startsDialogue) =>
        !KnownNames.Contains(text) && !startsDialogue;

    /// <summary>A stray half-width kana byte glued before 「 is kept but not shown.</summary>
    private static bool TrySplitHiddenPrefix(string decoded, byte[] raw, out byte[] prefix, out string visible)
    {
        if (raw.Length >= 1 && ShiftJis.IsHalfWidthKana(raw[0]) && decoded.Length >= 2 && decoded[1] == OpenQuote)
        {
            prefix = [raw[0]];
            visible = decoded[1..];
            return true;
        }
        prefix = [];
        visible = decoded;
        return false;
    }
}
