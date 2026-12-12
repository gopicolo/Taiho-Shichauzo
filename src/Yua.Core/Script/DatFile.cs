using Yua.Core.Text;

namespace Yua.Core.Script;

public enum TokenKind { Text, Control }

/// <summary>A run of bytes inside a scene: either Shift-JIS text or control/opcode bytes.</summary>
public sealed class Token(TokenKind kind, byte[] bytes)
{
    public TokenKind Kind { get; } = kind;
    public byte[] Bytes { get; set; } = bytes;
    public bool IsText => Kind == TokenKind.Text;
}

/// <summary>
/// A script file (<c>*.DAT</c>). On disc every byte is XORed with 0xFF. Decoded layout:
/// <code>
///   u8   sceneCount
///   u32  sceneOffset[sceneCount]   (little endian, relative to the end of this header)
///   ...  scene bodies
/// </code>
/// Scenes are tokenized purely by Shift-JIS byte ranges, which is what makes the
/// extract/rebuild round trip byte-exact for all 95 scripts of the game.
/// </summary>
public sealed class DatFile
{
    /// <summary>Tokens of every scene, in table order.</summary>
    public List<List<Token>> Scenes { get; } = [];

    /// <summary>
    /// For each scene: the original relative offset of an unused trailing slot (kept as-is),
    /// or null when the offset is recomputed on rebuild.
    /// </summary>
    public List<long?> PreservedOffsets { get; } = [];

    public static byte[] Xor(ReadOnlySpan<byte> data)
    {
        var output = new byte[data.Length];
        for (int i = 0; i < data.Length; i++) output[i] = (byte)(data[i] ^ 0xFF);
        return output;
    }

    public static DatFile Load(string path) => Parse(Xor(File.ReadAllBytes(path)));

    public void Save(string path) => File.WriteAllBytes(path, Xor(Build()));

    public static DatFile Parse(byte[] decoded)
    {
        var file = new DatFile();
        var (offsets, headerSize) = ReadOffsets(decoded);
        var (bounds, kinds) = SceneBounds(offsets, decoded.Length);
        for (int i = 0; i < bounds.Count; i++)
        {
            var (start, end) = bounds[i];
            long clampedEnd = Math.Min(end, decoded.Length);
            var body = start < clampedEnd
                ? decoded.AsSpan((int)start, (int)(clampedEnd - start))
                : ReadOnlySpan<byte>.Empty;
            file.Scenes.Add(Tokenize(body));
            file.PreservedOffsets.Add(kinds[i] == SceneKind.Trailing ? offsets[i] - headerSize : null);
        }
        return file;
    }

    private static (List<long> Offsets, int HeaderSize) ReadOffsets(byte[] decoded)
    {
        int count = decoded[0];
        int headerSize = 1 + count * 4;
        var offsets = new List<long>(count);
        for (int i = 0; i < count; i++)
            offsets.Add(BitConverter.ToUInt32(decoded, 1 + i * 4) + (long)headerSize);
        return (offsets, headerSize);
    }

    private enum SceneKind { Normal, Duplicate, Trailing }

    /// <summary>
    /// Works out where each scene ends. Two quirks of the game's tables:
    /// <list type="bullet">
    /// <item>An entry equal to the next one is an empty "duplicate" scene; its offset must
    /// follow the next scene when lengths change.</item>
    /// <item>A scene ends at the next strictly greater offset. If none exists, only the
    /// largest offset runs to end of file; any other is an unused placeholder.</item>
    /// </list>
    /// </summary>
    private static (List<(long Start, long End)>, List<SceneKind>) SceneBounds(List<long> offsets, int fileLength)
    {
        var bounds = new List<(long, long)>();
        var kinds = new List<SceneKind>();
        long maxOffset = offsets.Count > 0 ? offsets.Max() : 0;
        bool maxAssigned = false;
        for (int i = 0; i < offsets.Count; i++)
        {
            long start = offsets[i];
            if (i + 1 < offsets.Count && offsets[i + 1] == start)
            {
                bounds.Add((start, start));
                kinds.Add(SceneKind.Duplicate);
                continue;
            }
            long? end = null;
            for (int j = i + 1; j < offsets.Count; j++)
            {
                if (offsets[j] > start) { end = offsets[j]; break; }
            }
            if (end is null)
            {
                if (start == maxOffset && !maxAssigned)
                {
                    end = fileLength;
                    maxAssigned = true;
                    kinds.Add(SceneKind.Normal);
                }
                else
                {
                    end = start;
                    kinds.Add(SceneKind.Trailing);
                }
            }
            else
            {
                kinds.Add(SceneKind.Normal);
            }
            bounds.Add((start, end.Value));
        }
        return (bounds, kinds);
    }

    /// <summary>
    /// Number of argument bytes after each opcode, as read by the script interpreter
    /// (<c>FUN_8003864c</c>) and the text renderer (<c>FUN_80036a4c</c>). Arguments can hold
    /// any value, including ones that look like Shift-JIS, so they are always control.
    /// </summary>
    private static readonly int[] ArgumentBytes = BuildArgumentTable();

    private static int[] BuildArgumentTable()
    {
        var table = new int[256];
        foreach (var (op, n) in new[]
                 {
                     ('C', 3), ('F', 3), ('G', 3), ('H', 3), ('I', 9), ('J', 1), ('K', 3), ('M', 1),
                     ('N', 1), ('O', 2), ('P', 2), ('Q', 2), ('S', 1), ('U', 1), ('V', 6), ('W', 2),
                 })
            table[op] = n;
        return table;
    }

    /// <summary>
    /// Splits scene bytes into text/control runs: a lead byte plus the following byte is one
    /// text character, 0xA1-0xDF is one half-width kana, anything else is control, and an
    /// opcode's argument bytes are control whatever their value.
    /// </summary>
    public static List<Token> Tokenize(ReadOnlySpan<byte> scene)
    {
        var tokens = new List<Token>();
        TokenKind? current = null;
        int runStart = 0, i = 0;
        while (i < scene.Length)
        {
            byte b = scene[i];
            int step;
            TokenKind kind;
            if (ShiftJis.IsLeadByte(b) && i + 1 < scene.Length) { step = 2; kind = TokenKind.Text; }
            else if (ShiftJis.IsHalfWidthKana(b)) { step = 1; kind = TokenKind.Text; }
            else { step = 1 + Math.Min(ArgumentBytes[b], scene.Length - i - 1); kind = TokenKind.Control; }

            if (kind != current)
            {
                if (current is not null && i > runStart)
                    tokens.Add(new Token(current.Value, scene[runStart..i].ToArray()));
                current = kind;
                runStart = i;
            }
            i += step;
        }
        if (current is not null && i > runStart)
            tokens.Add(new Token(current.Value, scene[runStart..i].ToArray()));
        return tokens;
    }

    /// <summary>Rebuilds the decoded file (header + scenes) from the current tokens.</summary>
    public byte[] Build()
    {
        var blobs = Scenes.Select(s => s.SelectMany(t => t.Bytes).ToArray()).ToList();
        if (blobs.Count > 255)
            throw new InvalidOperationException("More than 255 scenes don't fit in the 1-byte header.");

        var offsets = new long?[blobs.Count];
        long running = 0;
        for (int i = 0; i < blobs.Count; i++)
        {
            long? stored = PreservedOffsets[i];
            if (blobs[i].Length == 0 && stored is not null) offsets[i] = stored;
            else if (blobs[i].Length == 0) offsets[i] = null; // duplicate: resolved below
            else offsets[i] = running;
            running += blobs[i].Length;
        }
        // Walk backwards so chains of duplicates all point at the next real scene.
        for (int i = blobs.Count - 2; i >= 0; i--)
            offsets[i] ??= offsets[i + 1];
        if (blobs.Count > 0) offsets[^1] ??= running;

        using var ms = new MemoryStream();
        ms.WriteByte((byte)blobs.Count);
        foreach (var off in offsets)
            ms.Write(BitConverter.GetBytes((uint)(off!.Value & 0xFFFFFFFF)));
        foreach (var blob in blobs) ms.Write(blob);
        return ms.ToArray();
    }

    /// <summary>Extract + rebuild without edits and compare against the original bytes.</summary>
    public static (bool Ok, string Detail) SelfTest(string path)
    {
        var original = Xor(File.ReadAllBytes(path));
        var rebuilt = Parse(original).Build();
        if (original.AsSpan().SequenceEqual(rebuilt)) return (true, "byte-identical");
        int n = Math.Min(original.Length, rebuilt.Length);
        int pos = 0;
        while (pos < n && original[pos] == rebuilt[pos]) pos++;
        return (false, $"diverged at byte {pos} (original {original.Length} bytes, rebuilt {rebuilt.Length})");
    }
}
