using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Yua.Studio.Services;
using Yua.Studio.ViewModels;

namespace Yua.Studio.Views;

public partial class MainWindow : Window, IDialogs
{
    public MainWindow()
    {
        InitializeComponent();
        TranslationBox.AddHandler(KeyDownEvent, OnTranslationKeyDown, RoutingStrategies.Tunnel);
        KeyDown += OnWindowKeyDown;
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainViewModel vm) vm.Dialogs = this;
        };
        Closing += (_, _) => (DataContext as MainViewModel)?.SaveAll();
        LineList.SelectionChanged += (_, _) =>
        {
            if (LineList.SelectedItem is not null) LineList.ScrollIntoView(LineList.SelectedItem);
        };
    }

    private MainViewModel? Vm => DataContext as MainViewModel;

    private void OnTranslationKeyDown(object? sender, KeyEventArgs e)
    {
        if (Vm is null) return;
        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        switch (e.Key)
        {
            case Key.Enter when ctrl:
                Vm.NextPendingCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Enter:
                // A typed line break is the game's %R marker.
                int caret = TranslationBox.CaretIndex;
                string text = TranslationBox.Text ?? "";
                TranslationBox.Text = text.Insert(caret, "%R");
                TranslationBox.CaretIndex = caret + 2;
                e.Handled = true;
                break;
            case Key.Up when ctrl:
                Vm.MoveCommand.Execute("-1");
                e.Handled = true;
                break;
            case Key.Down when ctrl:
                Vm.MoveCommand.Execute("1");
                e.Handled = true;
                break;
        }
        if (e.Handled) FocusTranslation();
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.S && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            Vm?.Save();
            e.Handled = true;
        }
    }

    private void FocusTranslation()
    {
        TranslationBox.Focus();
        TranslationBox.CaretIndex = TranslationBox.Text?.Length ?? 0;
    }

    // ------------------------------------------------------------------ IDialogs

    public async Task<string?> PickFolderAsync()
    {
        var result = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { AllowMultiple = false });
        return result.Count > 0 ? result[0].TryGetLocalPath() : null;
    }

    public async Task<string?> PickFileAsync()
    {
        var result = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = false });
        return result.Count > 0 ? result[0].TryGetLocalPath() : null;
    }

    public Task AlertAsync(string message) => ShowDialog(message, confirm: false);

    public Task<bool> ConfirmAsync(string message) => ShowDialog(message, confirm: true);

    private async Task<bool> ShowDialog(string message, bool confirm)
    {
        var loc = Loc.Instance;
        bool result = false;
        var dialog = new Window
        {
            Title = "YUA Studio",
            Width = 480,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background,
        };
        var yes = new Button { Content = confirm ? loc["Yes"] : loc["Ok"], Classes = { "accent" }, MinWidth = 90 };
        var no = new Button { Content = loc["No"], MinWidth = 90, IsVisible = confirm };
        yes.Click += (_, _) => { result = true; dialog.Close(); };
        no.Click += (_, _) => dialog.Close();
        dialog.Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(22),
            Spacing = 18,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { no, yes },
                },
            },
        };
        await dialog.ShowDialog(this);
        return result;
    }
}
