using Yua.Core.Exe;
using Yua.Core.Font;
using Yua.Core.Script;
using Yua.Core.Translation;

namespace Yua.Core;

public enum LogLevel { Info, Success, Warning, Error }

/// <summary>Receives progress messages from batch operations.</summary>
public delegate void LogSink(LogLevel level, string message);

/// <summary>Folder-level operations shared by the CLI and the GUI.</summary>
public static class Batch
{
    public const string RecipeFolder = ".recipes";
    public const string RecipeSuffix = ".recipe.json";

    public static string RecipePath(string sheetFolder, string name) =>
        Path.Combine(sheetFolder, RecipeFolder, name + RecipeSuffix);

    private static IEnumerable<string> FilesWith(string folder, string extension) =>
        Directory.EnumerateFiles(folder)
            .Where(f => f.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            .Where(f => !Path.GetFileName(f).Equals(NameGlossary.FileName, StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal);

    /// <summary>
    /// For every script: rebuild it from its tokens, then extract a sheet, put every original
    /// line back as its translation and repack. Both must give the original bytes.
    /// </summary>
    public static int SelfTest(string datFolder, LogSink log)
    {
        var files = ScriptLayout.Scan(datFolder).Select(x => x.Source).ToList();
        var temp = Directory.CreateTempSubdirectory("yua-selftest");
        int failed = 0;
        try
        {
            foreach (var f in files)
            {
                var (ok, detail) = DatFile.SelfTest(f);
                if (ok)
                {
                    string sheet = Path.Combine(temp.FullName, "sheet.txt");
                    string recipe = Path.Combine(temp.FullName, "recipe.json");
                    SheetConverter.Extract(f, sheet, recipe);
                    var entries = Sheet.Load(sheet).Entries;
                    var original = File.ReadAllBytes(f);
                    // Every line typed back as-is, once with the name tag and once without it.
                    var loaded = Recipe.Load(recipe);
                    var withNames = entries.ToDictionary(e => e.Id, e => e.Original);
                    var withoutNames = entries.ToDictionary(e => e.Id,
                        e => SheetConverter.Resolve(loaded.Entries[e.Id], e.Original).Body ?? "");
                    ok = SheetConverter.Repack(f, withNames, loaded).AsSpan().SequenceEqual(original)
                         && SheetConverter.Repack(f, withoutNames, loaded).AsSpan().SequenceEqual(original);
                    if (!ok) detail = "repacking the untouched sheet changed the script";
                }
                if (ok) log(LogLevel.Success, $"[OK]     {Path.GetFileName(f)}");
                else { failed++; log(LogLevel.Error, $"[FAILED] {Path.GetFileName(f)}: {detail}"); }
            }
        }
        finally
        {
            temp.Delete(true);
        }
        log(failed == 0 ? LogLevel.Success : LogLevel.Error,
            $"{files.Count - failed}/{files.Count} scripts rebuild byte-identical.");
        return failed;
    }

    public const string BackupFolder = "backup";

    /// <summary>
    /// Creates one sheet (+ recipe) per script. Existing sheets are backed up first and their
    /// translations are carried into the new sheets; lines that can't be placed are listed in
    /// <c>backup/&lt;date&gt;/UNMATCHED.txt</c>.
    /// </summary>
    public static int Extract(string datFolder, string sheetFolder, LogSink log, string? exePath = null)
    {
        Directory.CreateDirectory(Path.Combine(sheetFolder, RecipeFolder));
        var files = ScriptLayout.Scan(datFolder);
        if (files.Count == 0) log(LogLevel.Warning, $"No scripts (01DX_01.DAT and the like) found in {datFolder}.");
        var nameCounts = new Dictionary<string, int>();
        int failed = 0, lines = 0, carried = 0;
        var unmatched = new List<string>();
        string? backup = BackUp(sheetFolder);
        if (backup is not null) log(LogLevel.Info, $"Previous sheets backed up to {backup}");
        foreach (var script in files)
        {
            string name = script.Name, f = script.Source;
            try
            {
                string sheetPath = Path.Combine(sheetFolder, name + Sheet.Extension);
                // A sheet made from a flat copy is named after the file alone; if the disc has the
                // same name in two folders, both new sheets start from that one.
                string plain = Path.Combine(sheetFolder, Path.GetFileNameWithoutExtension(script.FileName) + Sheet.Extension);
                var old = File.Exists(sheetPath) ? Sheet.Load(sheetPath)
                        : File.Exists(plain) ? Sheet.Load(plain) : null;
                int n = SheetConverter.Extract(f, sheetPath, RecipePath(sheetFolder, name), nameCounts);
                lines += n;
                string kept = "";
                if (old is not null && old.Entries.Any(e => e.Translation.Length > 0))
                {
                    var result = SheetMigration.Carry(old, Sheet.Load(sheetPath));
                    carried += result.Carried;
                    kept = $", {result.Carried} translations kept";
                    if (result.Unmatched.Count > 0)
                    {
                        kept += $", {result.Unmatched.Count} NOT placed (see UNMATCHED.txt)";
                        unmatched.Add($"===== {name} =====");
                        foreach (var e in result.Unmatched)
                            unmatched.Add($"[{e.Id}] {e.Original}\n>> {e.Translation}\n");
                    }
                }
                log(kept.Contains("NOT") ? LogLevel.Warning : LogLevel.Success,
                    $"[OK]     {name}  ({n} lines{kept})");
            }
            catch (Exception ex)
            {
                failed++;
                log(LogLevel.Error, $"[FAILED] {name}: {ex.Message}");
            }
        }
        // Keep translations already typed in names.txt; refresh the counts.
        string namesPath = NameGlossary.PathIn(sheetFolder);
        var names = NameGlossary.Load(namesPath);
        names.SetCounts(nameCounts);
        // Translated "names" no line uses any more were really other text (captions an older
        // version took for names): move each translation to its line, so nothing is lost.
        foreach (var stale in names.Names.Where(n => n.Count == 0 && n.Translation.Length > 0).ToList())
        {
            foreach (var path in FilesWith(sheetFolder, Sheet.Extension))
            {
                var sheet = Sheet.Load(path);
                var target = sheet.Entries.FirstOrDefault(e => e.Original == stale.Original && e.Translation.Length == 0);
                if (target is null) continue;
                sheet.SetTranslation(target, stale.Translation);
                sheet.Save();
                log(LogLevel.Info, $"'{stale.Original}' isn't a name: its translation moved to {sheet.Name} {target.Id}.");
                names.Remove(stale);
                break;
            }
        }
        names.Save(namesPath);
        carried += ExtractExe(exePath ?? FindExe(datFolder), sheetFolder, unmatched, log);
        if (carried > 0) log(LogLevel.Success, $"{carried} existing translations carried into the new sheets.");
        if (unmatched.Count > 0 && backup is not null)
        {
            File.WriteAllLines(Path.Combine(backup, "UNMATCHED.txt"), unmatched);
            log(LogLevel.Warning, $"Some translations had no matching line; they are listed in {Path.Combine(backup, "UNMATCHED.txt")}");
        }
        log(failed == 0 ? LogLevel.Success : LogLevel.Error,
            $"{files.Count - failed}/{files.Count} scripts extracted, {lines} lines, {nameCounts.Count} speaker names ({NameGlossary.FileName}).");
        return failed;
    }

    /// <summary>Sheet with the texts embedded in the executable.</summary>
    public const string ExeSheetName = "SLPM_EXE";

    /// <summary>The game's executable inside <paramref name="folder"/> (any depth), if any.</summary>
    public static string? FindExe(string folder) =>
        Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "SLPM_867.8*", SearchOption.AllDirectories)
                       .FirstOrDefault(f => f.EndsWith(".82", StringComparison.OrdinalIgnoreCase)
                                            || f.EndsWith(".83", StringComparison.OrdinalIgnoreCase))
            : null;

    /// <summary>Extracts the executable's texts into <see cref="ExeSheetName"/>, keeping translations.</summary>
    private static int ExtractExe(string? exePath, string sheetFolder, List<string> unmatched, LogSink log)
    {
        if (exePath is null || !File.Exists(exePath))
        {
            log(LogLevel.Info, "Executable not found next to the scripts: its texts were not extracted " +
                               "(pick it in the Executable tab, or put SLPM_867.82 in the scripts folder).");
            return 0;
        }
        var exe = File.ReadAllBytes(exePath);
        string sheetPath = Path.Combine(sheetFolder, ExeSheetName + Sheet.Extension);
        string recipePath = RecipePath(sheetFolder, ExeSheetName);
        if (File.Exists(recipePath)) exe = ExeTexts.Restore(exe, Recipe.Load(recipePath)); // in case it was translated
        var old = File.Exists(sheetPath) ? Sheet.Load(sheetPath) : null;
        int n = ExeTexts.Extract(exe, Path.GetFileName(exePath), sheetPath, recipePath);
        int carried = 0;
        if (old is not null && old.Entries.Any(e => e.Translation.Length > 0))
        {
            var result = SheetMigration.Carry(old, Sheet.Load(sheetPath));
            carried = result.Carried;
            if (result.Unmatched.Count > 0)
            {
                unmatched.Add($"===== {ExeSheetName} =====");
                foreach (var e in result.Unmatched) unmatched.Add($"[{e.Id}] {e.Original}\n>> {e.Translation}\n");
            }
        }
        log(LogLevel.Success, $"[OK]     {ExeSheetName}  ({n} texts from {Path.GetFileName(exePath)})");
        return carried;
    }

    /// <summary>
    /// Builds the translated executable: original texts restored, VWF patch applied (or
    /// upgraded), then the translations of <see cref="ExeSheetName"/> written in.
    /// </summary>
    public static Patching.VwfPatch.Result PatchExe(byte[] exe, string? sheetFolder, LogSink log, out byte[] patched)
    {
        string? recipePath = sheetFolder is null ? null : RecipePath(sheetFolder, ExeSheetName);
        string? sheetPath = sheetFolder is null ? null : Path.Combine(sheetFolder, ExeSheetName + Sheet.Extension);
        var recipe = recipePath is not null && File.Exists(recipePath) ? Recipe.Load(recipePath) : null;
        if (recipe is not null) exe = ExeTexts.Restore(exe, recipe);
        var result = Patching.VwfPatch.Apply(exe, out patched);
        if (result == Patching.VwfPatch.Result.UnknownExecutable) return result;
        if (result == Patching.VwfPatch.Result.AlreadyPatched) patched = exe;
        if (recipe is not null && File.Exists(sheetPath))
        {
            var (bytes, n, moved) = ExeTexts.Apply(patched, recipe, Sheet.Load(sheetPath!).Translations());
            patched = bytes;
            log(LogLevel.Success, $"{n} executable texts written ({ExeSheetName})" +
                (moved > 0 ? $", {moved} of them moved to the end of the executable (it grew to {patched.Length:N0} bytes)." : "."));
        }
        return result;
    }

    /// <summary>
    /// The game loads scripts into fixed RAM buffers. Chapter scripts get 0x11800 bytes in the
    /// original executable and 0x30000 with the patch; event scripts (PMDX/PTM) get 0x4000.
    /// A bigger file overflows into other data (garbage graphics, undecoded text).
    /// </summary>
    private static void CheckSize(ScriptFile script, int size, LogSink log)
    {
        bool small = script.FileName.StartsWith("PMDX", StringComparison.OrdinalIgnoreCase)
                     || script.FileName.StartsWith("PTM", StringComparison.OrdinalIgnoreCase);
        int limit = small ? 0x4000 : Patching.VwfPatch.ScriptBufferSize;
        if (size > limit)
            throw new TranslationException(
                $"the repacked script is {size:N0} bytes, more than the game's buffer ({limit:N0} bytes). Shorten some lines.");
        if (!small && size > Patching.VwfPatch.OriginalScriptBufferSize)
            log(LogLevel.Info,
                $"{script.FileName}: {size:N0} bytes, bigger than the original executable can load " +
                $"({Patching.VwfPatch.OriginalScriptBufferSize:N0}); use the executable patched by this version.");
    }

    /// <summary>
    /// True when the sheet and its recipe come from the same extraction (same line ids). A sheet
    /// copied over from another version of the tool doesn't match until it is extracted again.
    /// </summary>
    public static bool Matches(Sheet sheet, Recipe recipe) =>
        sheet.Entries.Count == recipe.Entries.Count && sheet.Entries.All(e => recipe.Entries.ContainsKey(e.Id));

    public const string MismatchHelp =
        "this sheet and its recipe come from different versions of the tool. Run Extract again: " +
        "your translations are carried over and the recipe is rebuilt.";

    /// <summary>Copies sheets, recipes and names.txt to <c>backup/yyyyMMdd-HHmmss</c>; null if there's nothing.</summary>
    private static string? BackUp(string sheetFolder)
    {
        var sheets = Directory.EnumerateFiles(sheetFolder, "*" + Sheet.Extension).ToList();
        if (sheets.Count == 0) return null;
        string target = Path.Combine(sheetFolder, BackupFolder, DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(Path.Combine(target, RecipeFolder));
        foreach (var f in sheets) File.Copy(f, Path.Combine(target, Path.GetFileName(f)), overwrite: true);
        string recipes = Path.Combine(sheetFolder, RecipeFolder);
        if (Directory.Exists(recipes))
            foreach (var f in Directory.EnumerateFiles(recipes))
                File.Copy(f, Path.Combine(target, RecipeFolder, Path.GetFileName(f)), overwrite: true);
        return target;
    }

    /// <summary>Builds translated scripts from the originals plus sheets.</summary>
    public static int Repack(string datFolder, string sheetFolder, string outFolder, LogSink log)
    {
        Directory.CreateDirectory(outFolder);
        var sheets = FilesWith(sheetFolder, Sheet.Extension)
            .Where(f => !Path.GetFileNameWithoutExtension(f).Equals(ExeSheetName, StringComparison.OrdinalIgnoreCase)).ToList();
        var names = NameGlossary.Load(NameGlossary.PathIn(sheetFolder));
        var scripts = ScriptLayout.Scan(datFolder).ToDictionary(x => x.Name, StringComparer.OrdinalIgnoreCase);
        var unplaced = new List<string>();
        int failed = 0;
        foreach (var s in sheets)
        {
            string name = Path.GetFileNameWithoutExtension(s);
            if (name.Equals(ExeSheetName, StringComparison.OrdinalIgnoreCase)) continue; // goes into the executable
            try
            {
                if (!scripts.TryGetValue(name, out var script))
                    throw new FileNotFoundException($"original script not found in {datFolder}: {name}.DAT");
                string recipe = RecipePath(sheetFolder, name);
                if (!File.Exists(recipe)) throw new FileNotFoundException($"recipe not found: {recipe}");
                var sheet = Sheet.Load(s);
                var loaded = Recipe.Load(recipe);
                if (!Matches(sheet, loaded)) throw new TranslationException(MismatchHelp);
                var bytes = SheetConverter.Repack(script.Source, sheet.Translations(), loaded, names);
                CheckSize(script, bytes.Length, log);
                if (script.DiscFolder.Length == 0)
                {
                    // Not in the executable's path table (01DX, 01DX_03, 02DX_04, *ZX_*, PTM_*):
                    // the game never loads these leftovers, and their folder isn't known.
                    unplaced.Add(script.FileName);
                    continue;
                }
                string target = ScriptLayout.OutputPath(outFolder, script);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllBytes(target, bytes);
                log(LogLevel.Success, $"[OK]     {(script.DiscFolder.Length > 0 ? script.DiscFolder + "/" : "")}{script.FileName}");
            }
            catch (Exception ex)
            {
                failed++;
                log(LogLevel.Error, $"[FAILED] {name}: {ex.Message}");
            }
        }
        log(failed == 0 ? LogLevel.Success : LogLevel.Error,
            $"{sheets.Count - failed - unplaced.Count}/{sheets.Count} scripts repacked into {outFolder}, in the disc's folders.");
        if (unplaced.Count > 0)
            log(LogLevel.Info,
                $"Not written: {string.Join(", ", unplaced)} — the game never loads them (the executable doesn't " +
                "name them), so they don't need to go on the disc. Point the original-scripts folder at the " +
                "extracted disc's DATA folder to have them written into their folders anyway.");
        return failed;
    }

    /// <summary>Reports translated lines wider than the text box.</summary>
    public static int CheckWidths(string sheetFolder, JisFont font, LogSink log)
    {
        int over = 0;
        var sheets = FilesWith(sheetFolder, Sheet.Extension).ToList();
        foreach (var s in sheets)
        {
            var sheet = Sheet.Load(s);
            // Executable texts drawn in fixed cells are checked by character count instead.
            var recipe = File.Exists(RecipePath(sheetFolder, sheet.Name))
                ? Recipe.Load(RecipePath(sheetFolder, sheet.Name)) : null;
            foreach (var e in sheet.Entries.Where(e => e.Translation.Length > 0))
            {
                // Same rules as the repacker (markers, characters, choices), so check finds
                // everything repack would refuse.
                if (recipe is not null && SheetConverter.Validate(recipe.Entries.GetValueOrDefault(e.Id), e.Id, e.Translation) is string error)
                {
                    over++;
                    log(LogLevel.Error, $"{sheet.Name} {(error.StartsWith(e.Id) ? error : $"{e.Id}: {error}")}");
                    continue;
                }
                if (recipe?.Entries.GetValueOrDefault(e.Id) is { } re
                    && SheetConverter.Resolve(re, e.Translation).Name is { } plate
                    && font.MeasureName(plate) is var pw && pw > JisFont.NameWidth)
                {
                    over++;
                    log(LogLevel.Warning, $"{sheet.Name} {e.Id} name: {pw}/{JisFont.NameWidth} px (name plate; shorten it)");
                }
                if (recipe?.Entries.GetValueOrDefault(e.Id)?.Cells > 0) continue;
                var widths = font.MeasureText(e.Translation);
                int limit = e.IsCaption ? JisFont.CaptionWidth : JisFont.LineWidth;
                for (int i = 0; i < widths.Length; i++)
                {
                    if (widths[i] <= limit) continue;
                    over++;
                    log(LogLevel.Warning, $"{sheet.Name} {e.Id} line {i + 1}: {widths[i]}/{limit} px{(e.IsCaption ? " (caption banner)" : "")}");
                }
            }
        }
        foreach (var n in NameGlossary.Load(NameGlossary.PathIn(sheetFolder)).Names.Where(n => n.Translation.Length > 0))
        {
            try { Text.FullwidthMap.EncodeText(n.Translation); }
            catch (Exception ex)
            {
                over++;
                log(LogLevel.Error, $"{NameGlossary.FileName} {n.Original}: {ex.Message}");
                continue;
            }
            int w = font.MeasureName(n.Translation);
            if (w <= JisFont.NameWidth) continue;
            over++;
            log(LogLevel.Warning, $"{NameGlossary.FileName} {n.Original}: {w}/{JisFont.NameWidth} px (name plate; shorten it)");
        }
        log(over == 0 ? LogLevel.Success : LogLevel.Warning,
            over == 0 ? "Every line fits." : $"{over} line(s) with problems. Add %R before a word that overflows; fix the others as the message says.");
        return over;
    }
}
