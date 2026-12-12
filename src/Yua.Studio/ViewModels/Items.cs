using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Yua.Core;
using Yua.Core.Font;
using Yua.Core.Translation;
using Yua.Studio.Services;

namespace Yua.Studio.ViewModels;

public enum LineStatus { Pending, Ok, Warning, Error }

public sealed record LogLine(LogLevel Level, string Text)
{
    public IBrush Brush => Level switch
    {
        LogLevel.Success => Palette.Ok,
        LogLevel.Warning => Palette.Warn,
        LogLevel.Error => Palette.Error,
        _ => Palette.Text,
    };
}

public static class Palette
{
    public static readonly IBrush Text = new SolidColorBrush(Color.Parse("#E7E8EE"));
    public static readonly IBrush Muted = new SolidColorBrush(Color.Parse("#9097AB"));
    public static readonly IBrush Ok = new SolidColorBrush(Color.Parse("#5CC98A"));
    public static readonly IBrush Warn = new SolidColorBrush(Color.Parse("#E8B84A"));
    public static readonly IBrush Error = new SolidColorBrush(Color.Parse("#EF6B6B"));

    public static IBrush For(LineStatus s) => s switch
    {
        LineStatus.Ok => Ok,
        LineStatus.Warning => Warn,
        LineStatus.Error => Error,
        _ => Muted,
    };
}

/// <summary>A message shown under the preview (width bar, error...).</summary>
public sealed record InfoLine(string Text, IBrush Brush);

/// <summary>One translatable line in the editor list.</summary>
public sealed partial class LineItem(SheetEntry entry) : ObservableObject
{
    public SheetEntry Entry { get; } = entry;
    public string Id => Entry.Id;
    /// <summary>Original as shown in the list; choice menus are marked with ☰, captions with ▭.</summary>
    public string Original { get; } = (entry.IsChoice ? "☰ " : entry.IsCaption ? "▭ " : "")
                                      + Yua.Core.Text.FullwidthMap.ToPlain(entry.Original);

    [ObservableProperty] private string _translation = entry.Translation;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Glyph), nameof(Brush))]
    private LineStatus _status;

    public List<string> Messages { get; set; } = [];

    public string Glyph => Status switch
    {
        LineStatus.Ok => "✓",
        LineStatus.Warning => "⚠",
        LineStatus.Error => "✗",
        _ => "•",
    };

    public IBrush Brush => Palette.For(Status);

    /// <summary>Validates <paramref name="text"/> with the same rules as the repacker.</summary>
    public static (LineStatus Status, List<string> Messages) Evaluate(
        SheetEntry entry, RecipeEntry? recipe, JisFont? font, string text)
    {
        if (text.Length == 0) return (LineStatus.Pending, []);
        var error = SheetConverter.Validate(recipe, entry.Id, text);
        if (error is not null) return (LineStatus.Error, [error]);

        var warnings = new List<string>();
        var loc = Loc.Instance;
        bool exeText = recipe?.ExeAddress is not null;
        if (font is not null && recipe?.Cells is not > 0)
        {
            var widths = font.MeasureText(text);
            int limit = entry.IsCaption ? JisFont.CaptionWidth : JisFont.LineWidth;
            for (int i = 0; i < widths.Length; i++)
                if (widths[i] > limit)
                    warnings.Add(loc.Format("LineWidth", i + 1, widths[i], limit));
            if (recipe is not null && SheetConverter.Resolve(recipe, text).Name is { } plate
                && font.MeasureName(plate) is var pw && pw > JisFont.NameWidth)
                warnings.Add(loc.Format("NameWidth", pw, JisFont.NameWidth));
        }
        Markers.TrySplitName(text, out _, out var body);
        int lines = Markers.VisualLines(body).Length;
        if (!exeText && lines > Rendering.BoxRenderer.VisibleLines)
            warnings.Add(loc.Format("TooManyLines", lines, Rendering.BoxRenderer.VisibleLines));
        return warnings.Count > 0 ? (LineStatus.Warning, warnings) : (LineStatus.Ok, []);
    }

    public void Revalidate(RecipeEntry? recipe, JisFont? font)
    {
        (Status, Messages) = Evaluate(Entry, recipe, font, Entry.Translation);
        Translation = Entry.Translation;
    }
}

/// <summary>One sheet in the file list, with its progress.</summary>
public sealed partial class SheetItem : ObservableObject
{
    public SheetItem(Sheet sheet, string recipePath)
    {
        Sheet = sheet;
        RecipePath = recipePath;
        Lines = sheet.Entries.Select(e => new LineItem(e)).ToList();
    }

    public Sheet Sheet { get; }
    public string RecipePath { get; }
    public string Name => Sheet.Name;
    public List<LineItem> Lines { get; }
    public bool BackedUp { get; set; }

    private Recipe? _recipe;
    public Recipe Recipe => _recipe ??= File.Exists(RecipePath) ? Recipe.Load(RecipePath) : new Recipe();

    public RecipeEntry? RecipeFor(LineItem line) => Recipe.Entries.GetValueOrDefault(line.Id);

    [ObservableProperty] private string _progress = "";
    [ObservableProperty] private IBrush _progressBrush = Palette.Muted;

    public int Done => Lines.Count(l => l.Entry.Translation.Length > 0);
    public int Problems => Lines.Count(l => l.Status is LineStatus.Warning or LineStatus.Error);

    public void Revalidate(JisFont? font)
    {
        foreach (var l in Lines) l.Revalidate(RecipeFor(l), font);
        RefreshProgress();
    }

    public void RefreshProgress()
    {
        int total = Lines.Count, done = Done;
        Progress = $"{(total == 0 ? 0 : 100 * done / total)}%  {done}/{total}";
        ProgressBrush = Problems > 0 ? Palette.Warn : done == total && total > 0 ? Palette.Ok : Palette.Muted;
    }
}

/// <summary>One speaker name in the Names tab.</summary>
public sealed partial class NameItem(NameGlossary.Name name, MainViewModel owner) : ObservableObject
{
    public NameGlossary.Name Name { get; } = name;
    public string Original => Name.Original;
    public int Count => Name.Count;

    public string Translation
    {
        get => Name.Translation;
        set
        {
            if (value == Name.Translation) return;
            owner.OnNameEdited(this, value);
            OnPropertyChanged();
        }
    }

    [ObservableProperty] private string _width = "";
    [ObservableProperty] private IBrush _widthBrush = Palette.Muted;

    public void Refresh(JisFont? font)
    {
        if (font is null || Name.Translation.Length == 0)
        {
            Width = "";
            return;
        }
        int w = font.MeasureName(Name.Translation);
        Width = $"{w}/{JisFont.NameWidth} px";
        WidthBrush = w > JisFont.NameWidth ? Palette.Warn : Palette.Ok;
    }
}
