using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Yua.Core;
using Yua.Core.Font;
using Yua.Core.Patching;
using Yua.Core.Translation;
using Yua.Studio.Rendering;
using Yua.Studio.Services;

namespace Yua.Studio.ViewModels;

/// <summary>Dialogs the view model needs from the window.</summary>
public interface IDialogs
{
    Task<bool> ConfirmAsync(string message);
    Task AlertAsync(string message);
    Task<string?> PickFolderAsync();
    Task<string?> PickFileAsync();
}

public enum LineFilter { All, Pending, Done, Problems }

public sealed partial class MainViewModel : ObservableObject
{
    private readonly Settings _settings = Settings.Load();
    private readonly string _sessionStamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
    private JisFont? _font;
    private bool _loadingLine;

    public IDialogs? Dialogs { get; set; }
    public Loc L => Loc.Instance;

    public MainViewModel()
    {
        if (_settings.Language.Length > 0) Loc.Instance.Language = _settings.Language;
        _datFolder = _settings.DatFolder;
        _sheetFolder = _settings.SheetFolder;
        _outFolder = _settings.OutFolder;
        _fontFolder = _settings.FontFolder;
        _exePath = _settings.ExePath;
        _exeOutFolder = _settings.ExeOutFolder;
        _language = Loc.Instance.Language;
        if (!Directory.Exists(_fontFolder)) DetectFonts();
        LoadFonts(_settings.FontName);
        ReloadSheets();
    }

    // ------------------------------------------------------------------ folders

    [ObservableProperty] private string _datFolder;
    [ObservableProperty] private string _sheetFolder;
    [ObservableProperty] private string _outFolder;
    [ObservableProperty] private string _fontFolder;
    [ObservableProperty] private string _exePath;
    [ObservableProperty] private string _exeOutFolder;
    [ObservableProperty] private string _language;

    public string[] LanguageNames { get; } = ["English", "Português"];

    public int LanguageIndex
    {
        get => Math.Max(0, Array.IndexOf(Loc.Languages, Language));
        set => Language = Loc.Languages[Math.Clamp(value, 0, Loc.Languages.Length - 1)];
    }

    partial void OnDatFolderChanged(string value) { SaveSettings(); DetectFontsIfMissing(); }
    partial void OnOutFolderChanged(string value) => SaveSettings();
    partial void OnExePathChanged(string value) { SaveSettings(); DetectFontsIfMissing(); }
    partial void OnExeOutFolderChanged(string value) => SaveSettings();
    partial void OnSheetFolderChanged(string value) { SaveSettings(); ReloadSheets(); DetectFontsIfMissing(); }
    partial void OnFontFolderChanged(string value) { SaveSettings(); LoadFonts(SelectedFont); }

    partial void OnLanguageChanged(string value)
    {
        Loc.Instance.Language = value;
        OnPropertyChanged(nameof(LanguageIndex));
        SaveSettings();
        int filter = FilterIndex;
        OnPropertyChanged(nameof(FilterNames));
        FilterIndex = filter;
        foreach (var s in Sheets) s.Revalidate(_font);
        RefreshEditorInfo();
        UpdateTotals();
    }

    [RelayCommand]
    private async Task Browse(string target)
    {
        if (Dialogs is null) return;
        string? path = target == nameof(ExePath) ? await Dialogs.PickFileAsync() : await Dialogs.PickFolderAsync();
        if (path is null) return;
        switch (target)
        {
            case nameof(DatFolder): DatFolder = path; break;
            case nameof(SheetFolder): SheetFolder = path; break;
            case nameof(OutFolder): OutFolder = path; break;
            case nameof(FontFolder): FontFolder = path; break;
            case nameof(ExePath): ExePath = path; break;
            case nameof(ExeOutFolder): ExeOutFolder = path; break;
        }
    }

    private void SaveSettings()
    {
        _settings.DatFolder = DatFolder;
        _settings.SheetFolder = SheetFolder;
        _settings.OutFolder = OutFolder;
        _settings.FontFolder = FontFolder;
        _settings.FontName = SelectedFont ?? "";
        _settings.ExePath = ExePath;
        _settings.ExeOutFolder = ExeOutFolder;
        _settings.Language = Language;
        _settings.LastSheet = SelectedSheet?.Name ?? _settings.LastSheet;
        _settings.LastLine = SelectedLine?.Id ?? _settings.LastLine;
        _settings.Save();
    }

    // ------------------------------------------------------------------ fonts

    [ObservableProperty] private string _fontNote = "";

    /// <summary>Looks for the game's FONT folder near the other folders the user picked.</summary>
    private void DetectFonts()
    {
        var found = FontLocator.Find(DatFolder, ExePath, SheetFolder, OutFolder);
        if (found is null) return;
        FontFolder = found;   // also reloads the font list
        FontNote = L["FontDetected"];
    }

    private void DetectFontsIfMissing()
    {
        if (!Directory.Exists(FontFolder)) DetectFonts();
    }

    public ObservableCollection<string> Fonts { get; } = [];
    [ObservableProperty] private string? _selectedFont;

    private void LoadFonts(string? preferred)
    {
        Fonts.Clear();
        if (Directory.Exists(FontFolder))
        {
            foreach (var f in Directory.EnumerateFiles(FontFolder, "*.DAT")
                         .Select(Path.GetFileName)
                         .Where(n => n!.StartsWith("JIS_", StringComparison.OrdinalIgnoreCase))
                         .OrderBy(n => n))
                Fonts.Add(f!);
        }
        SelectedFont = preferred is not null && Fonts.Contains(preferred) ? preferred : Fonts.FirstOrDefault();
    }

    partial void OnSelectedFontChanged(string? value)
    {
        _font = value is null ? null : JisFont.Load(Path.Combine(FontFolder, value));
        SaveSettings();
        foreach (var n in Names) n.Refresh(_font);
        foreach (var s in Sheets) s.Revalidate(_font);
        UpdateTotals();
        RefreshEditorInfo();
    }

    // ------------------------------------------------------------------ batch jobs

    public ObservableCollection<LogLine> Log { get; } = [];
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExtractCommand), nameof(RepackCommand), nameof(CheckWidthsCommand), nameof(SelfTestCommand))]
    private bool _isBusy;

    private bool CanRun() => !IsBusy;

    private async Task<bool> Require(params (string Path, string Label)[] folders)
    {
        foreach (var (path, label) in folders)
        {
            if (Directory.Exists(path)) continue;
            if (Dialogs is not null) await Dialogs.AlertAsync(L.Format("MissingFolder", L[label]));
            return false;
        }
        return true;
    }

    private async Task RunJob(Action<LogSink> job)
    {
        SaveAll();
        IsBusy = true;
        Log.Clear();
        void Sink(LogLevel level, string text) =>
            Dispatcher.UIThread.Post(() => Log.Add(new LogLine(level, text)));
        try
        {
            await Task.Run(() => job(Sink));
        }
        catch (Exception ex)
        {
            Log.Add(new LogLine(LogLevel.Error, ex.Message));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task Extract()
    {
        if (!await Require((DatFolder, "DatFolder"))) return;
        if (SheetFolder.Length == 0) { await Require((SheetFolder, "SheetFolder")); return; }
        Directory.CreateDirectory(SheetFolder);
        var existing = Directory.EnumerateFiles(SheetFolder, "*" + Sheet.Extension)
            .Where(p => !Path.GetFileName(p).Equals(NameGlossary.FileName, StringComparison.OrdinalIgnoreCase)).ToList();
        if (existing.Count > 0)
        {
            // Batch.Extract backs everything up and carries the typed translations over.
            if (Dialogs is null || !await Dialogs.ConfirmAsync(L.Format("ConfirmExtract", existing.Count))) return;
        }
        string? exe = File.Exists(ExePath) ? ExePath : null;
        await RunJob(log => Batch.Extract(DatFolder, SheetFolder, log, exe));
        ReloadSheets();
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task Repack()
    {
        if (!await Require((DatFolder, "DatFolder"), (SheetFolder, "SheetFolder"))) return;
        if (OutFolder.Length == 0) { await Require((OutFolder, "OutFolder")); return; }
        CommitCurrent();
        var errors = Sheets.SelectMany(s => s.Lines.Where(l => l.Status == LineStatus.Error)
                                                   .Select(l => $"{s.Name} {l.Id}: {l.Messages.FirstOrDefault()}")).ToList();
        if (errors.Count > 0 && Dialogs is not null &&
            !await Dialogs.ConfirmAsync(L.Format("ConfirmRepack", errors.Count, string.Join("\n", errors.Take(8)))))
            return;
        await RunJob(log => Batch.Repack(DatFolder, SheetFolder, OutFolder, log));
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task CheckWidths()
    {
        if (!await Require((SheetFolder, "SheetFolder"), (FontFolder, "FontFolder"))) return;
        var font = _font;
        if (font is null) { await Require(("", "FontFolder")); return; }
        await RunJob(log => Batch.CheckWidths(SheetFolder, font, log));
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task SelfTest()
    {
        if (!await Require((DatFolder, "DatFolder"))) return;
        await RunJob(log => Batch.SelfTest(DatFolder, log));
    }

    // ------------------------------------------------------------------ executable

    [ObservableProperty] private string _exeStatus = "";
    [ObservableProperty] private Avalonia.Media.IBrush _exeStatusBrush = Palette.Muted;

    [RelayCommand]
    private async Task ApplyVwf()
    {
        if (!File.Exists(ExePath)) { await Require((ExePath, "ExePath")); return; }
        string outFolder = ExeOutFolder.Length > 0 ? ExeOutFolder : OutFolder;
        if (outFolder.Length == 0) { await Require((outFolder, "ExeOut")); return; }
        string target = Path.Combine(outFolder, Path.GetFileName(ExePath));
        if (Path.GetFullPath(target) == Path.GetFullPath(ExePath))
        {
            SetExeStatus(L["ExeSameFolder"], Palette.Error);
            return;
        }
        try
        {
            var exe = await File.ReadAllBytesAsync(ExePath);
            string? sheets = Directory.Exists(SheetFolder) ? SheetFolder : null;
            var result = Batch.PatchExe(exe, sheets, (level, text) => Log.Add(new LogLine(level, text)), out var patched);
            if (result == VwfPatch.Result.UnknownExecutable) { SetExeStatus(L["ExeUnknown"], Palette.Error); return; }
            Directory.CreateDirectory(outFolder);
            await File.WriteAllBytesAsync(target, patched);
            SetExeStatus(L.Format(result == VwfPatch.Result.Upgraded ? "ExeUpgraded" : "ExeApplied", target), Palette.Ok);
        }
        catch (Exception ex)
        {
            SetExeStatus(ex.Message, Palette.Error);
        }
    }

    private void SetExeStatus(string text, Avalonia.Media.IBrush brush)
    {
        ExeStatus = text;
        ExeStatusBrush = brush;
    }

    // ------------------------------------------------------------------ sheets

    public ObservableCollection<SheetItem> Sheets { get; } = [];
    [ObservableProperty] private SheetItem? _selectedSheet;
    [ObservableProperty] private string _totals = "";
    [ObservableProperty] private Avalonia.Media.IBrush _totalsBrush = Palette.Muted;

    // ------------------------------------------------------------------ names

    private NameGlossary _glossary = new();
    public ObservableCollection<NameItem> Names { get; } = [];
    public ObservableCollection<NameItem> FilteredNames { get; } = [];
    [ObservableProperty] private string _nameSearch = "";
    [ObservableProperty] private string _namesSummary = "";

    partial void OnNameSearchChanged(string value) => ApplyNameFilter();

    private void LoadNames()
    {
        Names.Clear();
        _glossary = Directory.Exists(SheetFolder) ? NameGlossary.Load(NameGlossary.PathIn(SheetFolder)) : new NameGlossary();
        foreach (var n in _glossary.Names) Names.Add(new NameItem(n, this));
        foreach (var n in Names) n.Refresh(_font);
        ApplyNameFilter();
        UpdateNamesSummary();
    }

    private void ApplyNameFilter()
    {
        FilteredNames.Clear();
        string q = NameSearch.Trim();
        foreach (var n in Names)
            if (q.Length == 0 || n.Original.Contains(q, StringComparison.OrdinalIgnoreCase)
                || n.Translation.Contains(q, StringComparison.OrdinalIgnoreCase))
                FilteredNames.Add(n);
    }

    private void UpdateNamesSummary()
    {
        int done = Names.Count(n => n.Translation.Length > 0);
        NamesSummary = L.Format("NamesSummary", done, Names.Count, Names.Where(n => n.Translation.Length > 0).Sum(n => n.Count));
    }

    /// <summary>Called by a <see cref="NameItem"/> when its translation is edited.</summary>
    internal void OnNameEdited(NameItem item, string translation)
    {
        _glossary.SetTranslation(item.Name, translation);
        item.Refresh(_font);
        try
        {
            if (Directory.Exists(SheetFolder)) _glossary.Save(NameGlossary.PathIn(SheetFolder));
        }
        catch (IOException ex)
        {
            Log.Add(new LogLine(LogLevel.Error, L.Format("SaveFailed", NameGlossary.FileName, ex.Message)));
        }
        UpdateNamesSummary();
        RefreshEditorInfo();
    }

    // ------------------------------------------------------------------ sheets

    private void ReloadSheets()
    {
        LoadNames();
        Sheets.Clear();
        var mismatched = new List<string>();
        SelectedSheet = null;
        if (Directory.Exists(SheetFolder))
        {
            foreach (var path in Directory.EnumerateFiles(SheetFolder, "*" + Sheet.Extension)
                         .Where(p => !Path.GetFileName(p).Equals(NameGlossary.FileName, StringComparison.OrdinalIgnoreCase))
                         .OrderBy(p => p, StringComparer.Ordinal))
            {
                try
                {
                    var sheet = Sheet.Load(path);
                    string recipePath = Batch.RecipePath(SheetFolder, sheet.Name);
                    if (File.Exists(recipePath) && !Batch.Matches(sheet, Recipe.Load(recipePath)))
                        mismatched.Add(sheet.Name);
                    var item = new SheetItem(sheet, recipePath);
                    item.Revalidate(_font);
                    Sheets.Add(item);
                }
                catch (Exception ex)
                {
                    Log.Add(new LogLine(LogLevel.Error, $"{Path.GetFileName(path)}: {ex.Message}"));
                }
            }
        }
        if (mismatched.Count > 0)
            Log.Add(new LogLine(LogLevel.Warning, L.Format("SheetMismatch", string.Join(", ", mismatched))));
        UpdateTotals();
        SelectedSheet = Sheets.FirstOrDefault(s => s.Name == _settings.LastSheet) ?? Sheets.FirstOrDefault();
    }

    private void UpdateTotals()
    {
        int total = Sheets.Sum(s => s.Lines.Count);
        int done = Sheets.Sum(s => s.Done);
        int problems = Sheets.Sum(s => s.Problems);
        if (total == 0)
        {
            Totals = L["NoSheets"];
            TotalsBrush = Palette.Muted;
            return;
        }
        Totals = L.Format("Totals", done, total, 100.0 * done / total) + (problems > 0 ? L.Format("TotalsProblems", problems) : "");
        TotalsBrush = problems > 0 ? Palette.Warn : Palette.Muted;
    }

    partial void OnSelectedSheetChanging(SheetItem? value)
    {
        CommitCurrent();
        SaveSheet(SelectedSheet);
    }

    partial void OnSelectedSheetChanged(SheetItem? value)
    {
        ApplyFilter();
        var target = value?.Lines.FirstOrDefault(l => l.Id == _settings.LastLine && value.Name == _settings.LastSheet)
                     ?? FilteredLines.FirstOrDefault(l => l.Entry.Translation.Length == 0)
                     ?? FilteredLines.FirstOrDefault();
        SelectedLine = target;
        SaveSettings();
    }

    // ------------------------------------------------------------------ lines

    public ObservableCollection<LineItem> FilteredLines { get; } = [];
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private int _filterIndex;
    public string[] FilterNames => [L["FilterAll"], L["FilterPending"], L["FilterDone"], L["FilterProblems"]];

    partial void OnSearchTextChanged(string value) => ApplyFilter();
    partial void OnFilterIndexChanged(int value) => ApplyFilter();

    private void ApplyFilter()
    {
        var keep = SelectedLine;
        FilteredLines.Clear();
        if (SelectedSheet is null) return;
        string q = SearchText.Trim();
        foreach (var l in SelectedSheet.Lines)
        {
            bool match = (LineFilter)FilterIndex switch
            {
                LineFilter.Pending => l.Entry.Translation.Length == 0,
                LineFilter.Done => l.Entry.Translation.Length > 0,
                LineFilter.Problems => l.Status is LineStatus.Warning or LineStatus.Error,
                _ => true,
            };
            if (match && q.Length > 0)
                match = l.Original.Contains(q, StringComparison.OrdinalIgnoreCase)
                        || l.Entry.Translation.Contains(q, StringComparison.OrdinalIgnoreCase);
            if (match) FilteredLines.Add(l);
        }
        if (keep is not null && FilteredLines.Contains(keep)) SelectedLine = keep;
    }

    // ------------------------------------------------------------------ editor

    [ObservableProperty] private LineItem? _selectedLine;
    [ObservableProperty] private string _editorTitle = "—";
    [ObservableProperty] private string _originalText = "";
    [ObservableProperty] private string _translationText = "";
    [ObservableProperty] private string _speakerText = "";
    [ObservableProperty] private bool _hasSpeaker;
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private Avalonia.Media.IBrush _statusBrush = Palette.Muted;
    [ObservableProperty] private WriteableBitmap? _preview;
    public ObservableCollection<InfoLine> Info { get; } = [];

    partial void OnSelectedLineChanging(LineItem? value) => CommitCurrent();

    partial void OnSelectedLineChanged(LineItem? value)
    {
        _loadingLine = true;
        if (value is null || SelectedSheet is null)
        {
            EditorTitle = "—";
            OriginalText = TranslationText = "";
        }
        else
        {
            EditorTitle = $"{SelectedSheet.Name} · {value.Id}" + (value.Entry.Scene is int sc ? $" · {L["Scene"]} {sc}" : "");
            OriginalText = Yua.Core.Text.FullwidthMap.ToPlain(value.Entry.Original);
            TranslationText = value.Entry.Translation;
        }
        _loadingLine = false;
        RefreshEditorInfo();
        SaveSettings();
    }

    partial void OnTranslationTextChanged(string value)
    {
        if (!_loadingLine) RefreshEditorInfo();
    }

    /// <summary>Normalized editor text (typed line breaks become %R).</summary>
    private string EditorValue => TranslationText.Replace("\r", "").Replace("\n", "%R").Trim(' ', '\t');

    private void RefreshEditorInfo()
    {
        Info.Clear();
        var recipeEntry = SelectedLine is null ? null : SelectedSheet?.RecipeFor(SelectedLine);
        string text = SelectedLine is null ? "" : EditorValue;

        // Name plate: per-line override, else the glossary, else the original name.
        string? plate = null;
        HasSpeaker = recipeEntry?.NameText is not null;
        if (recipeEntry?.NameText is { } original)
        {
            var translatedName = _glossary.Translate(original);
            SpeakerText = translatedName is null
                ? L.Format("SpeakerUntranslated", original)
                : L.Format("Speaker", original, translatedName);
            plate = translatedName ?? original;
        }
        var (overrideName, body) = recipeEntry is null ? (null, text) : SheetConverter.Resolve(recipeEntry, text);
        bool isChoice = recipeEntry?.Kind == LineKind.Choice;
        bool isCaption = recipeEntry?.Kind == LineKind.Caption;
        Preview = isCaption
            ? BoxRenderer.RenderCaption(_font, body ?? "")
            : BoxRenderer.Render(_font, overrideName ?? plate, body ?? "", isChoice ? L["ChoicePlate"] : null,
                                 recipeEntry?.Cells ?? 0);
        if (SelectedLine is null || SelectedSheet is null) return;
        var (status, messages) = LineItem.Evaluate(SelectedLine.Entry, SelectedSheet.RecipeFor(SelectedLine), _font, text);
        (StatusText, StatusBrush) = status switch
        {
            LineStatus.Ok => ("✓ " + L["StatusOk"], Palette.Ok),
            LineStatus.Warning => ("⚠ " + L["StatusWarn"], Palette.Warn),
            LineStatus.Error => ("✗ " + L["StatusError"], Palette.Error),
            _ => ("• " + L["StatusPending"], Palette.Muted),
        };

        if (isChoice)
            Info.Add(new InfoLine(L.Format("ChoiceHint", recipeEntry!.OptionCount), Palette.Muted));
        if (isCaption)
            Info.Add(new InfoLine(L.Format("CaptionHint", JisFont.CaptionWidth), Palette.Muted));
        if (recipeEntry?.ByteBudget is int budget)
        {
            int used;
            try { used = text.Length == 0 ? 0 : Yua.Core.Exe.ExeTexts.Encode(recipeEntry, text, SelectedLine.Id).Length; }
            catch (TranslationException) { used = -1; }
            if (used >= 0)
                Info.Add(new InfoLine(L.Format(recipeEntry.Pointers.Count > 0 ? "ExeBytesMovable" : "ExeBytes", used, budget),
                                      used > budget && recipeEntry.Pointers.Count == 0 ? Palette.Warn : Palette.Muted));
            if (recipeEntry.Cells > 0)
                Info.Add(new InfoLine(L.Format("ExeCells", recipeEntry.Cells), Palette.Muted));
        }
        if (text.Length == 0)
        {
            Info.Add(new InfoLine(L["PendingHint"], Palette.Muted));
            return;
        }
        if (_font is null)
        {
            Info.Add(new InfoLine(L["NoFont"], Palette.Muted));
        }
        else
        {
            var widths = _font.MeasureText(text);
            int limit = isCaption ? JisFont.CaptionWidth : JisFont.LineWidth;
            for (int i = 0; i < widths.Length; i++)
            {
                int filled = Math.Min(20, (int)Math.Round(widths[i] * 20.0 / limit));
                string bar = new string('█', filled) + new string('░', 20 - filled);
                Info.Add(new InfoLine($"{L.Format("LineWidth", i + 1, widths[i], limit)}   {bar}",
                                      widths[i] > limit ? Palette.Warn : Palette.Ok));
            }
        }
        foreach (var m in messages)
            Info.Add(new InfoLine((status == LineStatus.Error ? "✗ " : "⚠ ") + m, Palette.For(status)));
    }

    /// <summary>Writes the editor text into the sheet (memory only) and revalidates the line.</summary>
    public void CommitCurrent()
    {
        if (SelectedLine is null || SelectedSheet is null) return;
        string text = EditorValue;
        if (text == SelectedLine.Entry.Translation) return;
        SelectedSheet.Sheet.SetTranslation(SelectedLine.Entry, text);
        SelectedLine.Revalidate(SelectedSheet.RecipeFor(SelectedLine), _font);
        SelectedSheet.RefreshProgress();
        UpdateTotals();
    }

    private void SaveSheet(SheetItem? item)
    {
        if (item is null || !item.Sheet.IsDirty) return;
        try
        {
            if (!item.BackedUp)
            {
                var dir = Path.Combine(SheetFolder, ".backup", _sessionStamp);
                Directory.CreateDirectory(dir);
                var copy = Path.Combine(dir, Path.GetFileName(item.Sheet.Path));
                if (!File.Exists(copy)) File.Copy(item.Sheet.Path, copy);
                item.BackedUp = true;
            }
            item.Sheet.Save();
        }
        catch (Exception ex)
        {
            Log.Add(new LogLine(LogLevel.Error, L.Format("SaveFailed", item.Name, ex.Message)));
        }
    }

    [RelayCommand]
    public void Save()
    {
        CommitCurrent();
        SaveSheet(SelectedSheet);
    }

    public void SaveAll()
    {
        CommitCurrent();
        foreach (var s in Sheets) SaveSheet(s);
        SaveSettings();
    }

    [RelayCommand]
    private void Move(string delta)
    {
        if (SelectedLine is null || FilteredLines.Count == 0) return;
        Save();
        int i = FilteredLines.IndexOf(SelectedLine) + int.Parse(delta);
        SelectedLine = FilteredLines[Math.Clamp(i, 0, FilteredLines.Count - 1)];
    }

    [RelayCommand]
    private async Task NextPending()
    {
        if (SelectedSheet is null) return;
        Save();
        var lines = SelectedSheet.Lines;
        int start = SelectedLine is null ? 0 : lines.IndexOf(SelectedLine) + 1;
        var next = lines.Skip(start).Concat(lines.Take(start)).FirstOrDefault(l => l.Entry.Translation.Length == 0);
        if (next is null)
        {
            if (Dialogs is not null) await Dialogs.AlertAsync(L.Format("AllDone", SelectedSheet.Name));
            return;
        }
        if (!FilteredLines.Contains(next))
        {
            SearchText = "";
            FilterIndex = 0;
        }
        SelectedLine = next;
    }

    [RelayCommand]
    private void CopyOriginal()
    {
        if (SelectedLine is null || SelectedSheet is null) return;
        var entry = SelectedSheet.RecipeFor(SelectedLine);
        // Names come from the glossary, so only the spoken text is copied.
        TranslationText = entry is null ? SelectedLine.Original : SheetConverter.Resolve(entry, SelectedLine.Entry.Original).Body ?? "";
    }

    [RelayCommand]
    private void ClearTranslation() => TranslationText = "";
}
