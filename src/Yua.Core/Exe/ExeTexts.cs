using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using Yua.Core.Text;
using Yua.Core.Translation;

namespace Yua.Core.Exe;

/// <summary>How the game draws an executable text, which decides its limits.</summary>
public enum ExeRenderer
{
    /// <summary>Dialogue/help box renderers (patched for VWF): 320 px per line.</summary>
    Box,
    /// <summary>Mail, save and item screens: every character in a fixed 16 px cell.</summary>
    Cells,
}

/// <summary>A piece of text stored in the executable (menus, help boxes, e-mails, place names).</summary>
/// <param name="Address">RAM address of the first byte.</param>
/// <param name="Length">Bytes used by the original, without the terminating zero.</param>
/// <param name="Budget">Bytes available in place (original + zero padding, minus a terminator).</param>
/// <param name="Text">Decoded text with <c>%R</c> / <c>%U(n)</c> markers.</param>
/// <param name="Terminated">The text ends with the renderer's <c>E</c>.</param>
/// <param name="Pointers">File offsets of the pointer-table words that point at the text.</param>
public sealed record ExeString(uint Address, int Length, int Budget, string Text, bool Terminated, List<int> Pointers);

/// <summary>
/// Finds, extracts and writes back the Japanese texts embedded in SLPM_867.82 / .83.
/// </summary>
/// <remarks>
/// <para>These texts use the script markup with two differences: the color code is <c>U</c>
/// plus an ASCII digit (<c>U4</c>), and line feeds / tabs (0x0A, 0x09) left over from the source
/// code are ignored by the game (they are dropped).</para>
/// <para>Every text is reached through a pointer table. A translation that fits the original
/// bytes is written in place; a longer one goes to a pool appended to the executable and the
/// table entries are pointed at it. The pool is loaded with the executable (at the end of the
/// image, which the game clears at boot as BSS), so a small start-up stub copies it to free RAM
/// at <see cref="PoolAddress"/> before jumping to the game's entry point.</para>
/// <para>Texts drawn in fixed 16 px cells (mail, item and save screens) are not proportional:
/// a line can't have more characters than the original's.</para>
/// </remarks>
public static class ExeTexts
{
    public const int Header = 0x800;
    public const uint Base = 0x80010000;
    public const uint OriginalEntry = 0x80051FAC;
    public const int OriginalImageSize = 0xA6000;
    public const int OriginalFileSize = Header + OriginalImageSize;

    /// <summary>Where the relocated texts live at run time (free RAM above the script buffer).</summary>
    public const uint PoolAddress = 0x801D8000;
    /// <summary>Room for relocated texts (up to 0x801F0000, below the stack).</summary>
    public const int PoolCapacity = 0x18000;

    /// <summary>The program code (jump tables point into it, so it must be skipped).</summary>
    private const uint CodeStart = 0x80017800, CodeEnd = 0x80074000;

    /// <summary>Address ranges of texts drawn in fixed 16 px cells.</summary>
    private static readonly (uint From, uint To, int MaxCells)[] CellRanges =
    [
        (0x80010800, 0x80012680, 20), // e-mails and the mail list
        (0x80012680, 0x80012A00, 0),  // disc swap / error messages (fixed length)
        (0x80015400, 0x80015900, 0),  // item names (fixed length)
        (0x80015E00, 0x80016900, 0),  // save / memory card screens (fixed length)
        (0x800B5000, 0x800B5100, 0),  // mail menu labels and digits
    ];

    /// <summary>Every text in the executable, in address order.</summary>
    public static List<ExeString> Find(byte[] exe)
    {
        // Pointer words anywhere in the image: text is only taken if something points at it.
        var pointers = new Dictionary<uint, List<int>>();
        for (int o = Header; o + 4 <= Math.Min(exe.Length, OriginalFileSize); o += 4)
        {
            uint v = BinaryPrimitives.ReadUInt32LittleEndian(exe.AsSpan(o));
            if (v is >= Base and < Base + OriginalImageSize)
                (pointers.TryGetValue(v, out var list) ? list : pointers[v] = []).Add(o);
        }

        var found = new List<ExeString>();
        int i = Header, end0 = Math.Min(exe.Length, OriginalFileSize);
        while (i < end0)
        {
            if (exe[i] == 0) { i++; continue; }
            int start = i;
            while (i < end0 && exe[i] != 0) i++;
            int end = i;
            int zeros = 0;
            while (i + zeros < end0 && exe[i + zeros] == 0) zeros++;

            // Text right after a pointer table has no zero before it: try each aligned start.
            for (int s = start; s < end; s++)
            {
                if ((s - Header) % 4 != 0) continue;
                if (s != start && exe[s - 1] != 0x80) continue;
                uint address = Base + (uint)(s - Header);
                if (address is >= CodeStart and < CodeEnd) continue; // instructions, not text
                if (!pointers.TryGetValue(address, out var refs)) continue;
                if (TryParse(exe.AsSpan(s, end - s), out var text, out bool terminated))
                {
                    found.Add(new ExeString(address, end - s, end - s + zeros - 1, text, terminated, refs));
                    break;
                }
            }
        }
        return found;
    }

    /// <summary>Decodes a run of bytes if it is text (at least one Japanese/full-width character).</summary>
    private static bool TryParse(ReadOnlySpan<byte> b, out string text, out bool terminated)
    {
        var sb = new StringBuilder();
        terminated = false;
        text = "";
        int chars = 0;
        for (int i = 0; i < b.Length;)
        {
            byte c = b[i];
            if (ShiftJis.IsLeadByte(c) && i + 1 < b.Length)
            {
                var s = ShiftJis.TryDecode(b.Slice(i, 2));
                if (s is null) return false;
                sb.Append(s);
                chars++;
                i += 2;
            }
            else if (c == (byte)'R') { sb.Append("%R"); i++; }
            else if (c == (byte)'U' && i + 1 < b.Length && b[i + 1] is >= (byte)'0' and <= (byte)'9')
            {
                sb.Append($"%U({b[i + 1] - '0'})");
                i += 2;
            }
            else if (c == (byte)'E' && i == b.Length - 1) { terminated = true; i++; }
            else if (c is 0x0A or 0x09) i++;
            else return false;
        }
        if (chars == 0) return false;
        // Full-width spaces stay as they are: the sheet trims ASCII blanks, and leading and
        // trailing spaces are part of the layout (and of the byte count).
        text = string.Join('　', sb.ToString().Split('　').Select(FullwidthMap.ToPlain));
        return true;
    }

    /// <summary>Recipe line id of a text: <c>X</c> plus its address.</summary>
    public static string IdOf(uint address) => $"X{address:X8}";

    /// <summary>Characters per line of a text (markers removed).</summary>
    private static int[] LineLengths(string text) =>
        Markers.VisualLines(text).Select(l => l.Length).ToArray();

    /// <summary>Writes the sheet and recipe for every text of the executable.</summary>
    public static int Extract(byte[] exe, string exeName, string sheetPath, string recipePath)
    {
        var output = new List<string>(Sheet.Header)
        {
            "# Texts inside the executable. <cells N> lines are drawn in fixed 16 px cells: at most",
            "# N characters per line (no proportional font there). The others are normal text boxes.",
        };
        var recipe = new Recipe { SourceDat = exeName };
        foreach (var s in Find(exe))
        {
            string id = IdOf(s.Address);
            int offset = (int)(s.Address - Base) + Header;
            var range = CellRanges.FirstOrDefault(r => s.Address >= r.From && s.Address < r.To);
            bool cells = range.To != 0;
            int longest = LineLengths(s.Text).Max();
            int cellLimit = !cells ? 0 : Math.Max(range.MaxCells, longest);
            recipe.Entries[id] = new RecipeEntry
            {
                Kind = LineKind.Single,
                Segments = [],
                ImportantGaps = Gaps(s.Text),
                ExeAddress = s.Address,
                ByteBudget = s.Budget,
                Terminated = s.Terminated,
                OriginalHex = Convert.ToHexString(exe, offset, s.Length),
                Pointers = s.Pointers,
                Cells = cellLimit,
                PadTo = cells && range.MaxCells == 0 && LineLengths(s.Text).Length == 1 ? longest : 0,
            };
            output.Add($"[{id}] {(cells ? $"<cells {cellLimit}> " : "")}{s.Text}");
            output.Add(">> ");
        }
        File.WriteAllText(sheetPath, string.Join("\n", output) + "\n", new UTF8Encoding(false));
        recipe.Save(recipePath);
        return recipe.Entries.Count;
    }

    /// <summary>The color markers of a text, which a translation must keep in order.</summary>
    private static List<string> Gaps(string text) =>
        Regex.Matches(text, @"(%U\(\d\))+").Select(m => m.Value).ToList();

    /// <summary>Encodes a translation the way the executable stores it.</summary>
    /// <exception cref="TranslationException">Markers changed or a character can't be written.</exception>
    public static byte[] Encode(RecipeEntry entry, string text, string lineId)
    {
        if (entry.PadTo > 0 && text.Length < entry.PadTo) text = text.PadRight(entry.PadTo, '　');
        var output = new List<byte>();
        var (fragments, gaps) = Markers.SplitAtGaps(text, entry.ImportantGaps, lineId);
        for (int i = 0; i < fragments.Count; i++)
        {
            output.AddRange(Markers.EncodeWithBreaks(fragments[i]));
            if (i < gaps.Count)
                foreach (Match m in Regex.Matches(gaps[i], @"%R|%U\((\d)\)"))
                {
                    if (m.Value == "%R") output.Add((byte)'R');
                    else { output.Add((byte)'U'); output.Add((byte)('0' + int.Parse(m.Groups[1].Value))); }
                }
        }
        if (entry.Terminated) output.Add((byte)'E');
        return output.ToArray();
    }

    /// <summary>Checks that a translation can be written; null when it can.</summary>
    public static string? Check(RecipeEntry entry, string lineId, string text)
    {
        int size = Encode(entry, text, lineId).Length;
        if (entry.Cells > 0)
        {
            var lengths = LineLengths(text);
            for (int i = 0; i < lengths.Length; i++)
                if (lengths[i] > entry.Cells)
                    return $"{lineId} line {i + 1}: {lengths[i]} characters; this screen draws fixed 16 px cells and fits {entry.Cells}.";
        }
        if (size > entry.ByteBudget && entry.Pointers.Count == 0)
            return $"{lineId}: {size} bytes, only {entry.ByteBudget} fit in this spot of the executable.";
        return null;
    }

    /// <summary>
    /// Brings an executable produced by <see cref="Apply"/> back to its original state: the pool
    /// and start-up stub removed, pointer tables and original texts restored.
    /// </summary>
    public static byte[] Restore(byte[] exe, Recipe recipe)
    {
        var copy = exe.Length > OriginalFileSize ? exe[..OriginalFileSize] : (byte[])exe.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(0x10), OriginalEntry);
        BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(0x1C), OriginalImageSize);
        foreach (var e in recipe.Entries.Values)
        {
            if (e.ExeAddress is not uint a || e.OriginalHex is not { } hex || e.ByteBudget is not int budget) continue;
            Write(copy, a, Convert.FromHexString(hex), budget);
            foreach (int p in e.Pointers) BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(p), a);
        }
        return copy;
    }

    /// <summary>
    /// Writes the translations into a restored executable. Returns the new executable (bigger
    /// when some texts had to be relocated) and how many texts were written / relocated.
    /// </summary>
    public static (byte[] Exe, int Written, int Relocated) Apply(byte[] exe, Recipe recipe, IReadOnlyDictionary<string, string> translations)
    {
        exe = Restore(exe, recipe);
        var pool = new List<byte>();
        int written = 0, relocated = 0;
        foreach (var (id, text) in translations)
        {
            if (text.Length == 0 || !recipe.Entries.TryGetValue(id, out var e) || e.ExeAddress is not uint a) continue;
            var error = Check(e, id, text);
            if (error is not null) throw new TranslationException(error);
            var bytes = Encode(e, text, id);
            if (bytes.Length <= e.ByteBudget)
            {
                Write(exe, a, bytes, e.ByteBudget!.Value);
            }
            else
            {
                uint target = PoolAddress + (uint)pool.Count;
                pool.AddRange(bytes);
                do pool.Add(0); while (pool.Count % 4 != 0);
                foreach (int p in e.Pointers) BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(p), target);
                relocated++;
            }
            written++;
        }
        if (pool.Count > PoolCapacity)
            throw new TranslationException($"Relocated executable texts take {pool.Count:N0} bytes; there is room for {PoolCapacity:N0}.");
        return (pool.Count == 0 ? exe : Grow(exe, pool.ToArray()), written, relocated);
    }

    /// <summary>Appends the pool and a stub that copies it to <see cref="PoolAddress"/> at boot.</summary>
    private static byte[] Grow(byte[] exe, byte[] pool)
    {
        uint source = Base + OriginalImageSize;            // loaded right after the image
        uint stub = source + (uint)pool.Length;
        uint end = stub;
        uint[] code =
        [
            Lui(8, source >> 16), Ori(8, 8, source & 0xFFFF),
            Lui(9, PoolAddress >> 16), Ori(9, 9, PoolAddress & 0xFFFF),
            Lui(10, end >> 16), Ori(10, 10, end & 0xFFFF),
            0x8D0B0000,                                     // loop: lw    t3, 0(t0)
            0x25080004,                                     //       addiu t0, t0, 4
            0xAD2B0000,                                     //       sw    t3, 0(t1)
            0x010A082B,                                     //       sltu  at, t0, t2
            0x1420FFFB,                                     //       bnez  at, loop
            0x25290004,                                     //       addiu t1, t1, 4 (delay slot)
            0x08000000 | ((OriginalEntry & 0x0FFFFFFF) >> 2), // j the game's entry point
            0,
        ];
        int image = OriginalImageSize + pool.Length + code.Length * 4;
        image = (image + 0x7FF) & ~0x7FF;                  // the BIOS loads whole sectors
        var grown = new byte[Header + image];
        exe.AsSpan(0, OriginalFileSize).CopyTo(grown);
        pool.CopyTo(grown, OriginalFileSize);
        for (int k = 0; k < code.Length; k++)
            BinaryPrimitives.WriteUInt32LittleEndian(grown.AsSpan(OriginalFileSize + pool.Length + k * 4), code[k]);
        BinaryPrimitives.WriteUInt32LittleEndian(grown.AsSpan(0x10), stub);
        BinaryPrimitives.WriteUInt32LittleEndian(grown.AsSpan(0x1C), (uint)image);
        return grown;
    }

    private static uint Lui(int rt, uint imm) => 0x3C000000u | (uint)rt << 16 | (imm & 0xFFFF);
    private static uint Ori(int rt, int rs, uint imm) => 0x34000000u | (uint)rs << 21 | (uint)rt << 16 | (imm & 0xFFFF);

    private static void Write(byte[] exe, uint address, byte[] bytes, int budget)
    {
        int offset = (int)(address - Base) + Header;
        Array.Clear(exe, offset, budget + 1);
        bytes.CopyTo(exe, offset);
    }
}
