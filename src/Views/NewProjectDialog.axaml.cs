using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Hikari;
using HikariHopper.Core;
using HikariHopper.Infrastructure;

namespace HikariHopper.Views;

/// <summary>Asks what a new project's folder is called and where it goes. It makes nothing: who asked does.</summary>
public partial class NewProjectDialog : UserControl, IModalContent
{
    private readonly TaskCompletionSource<string?> done = new();
    private ModalOverlay? overlay;

    /// <summary>An empty one, for the XAML loader and previews.</summary>
    public NewProjectDialog() : this("")
    {
    }

    internal NewProjectDialog(string place)
    {
        InitializeComponent();
        PlaceField.Text = place;
        NameField.PlaceholderText = "my_mod";
        // As it's typed: TextChanged comes later, and Enter could be before it.
        foreach (TextBox field in new TextBox[] { NameField, PlaceField })
            field.PropertyChanged += (_, e) =>
            {
                if (e.Property == TextBox.TextProperty)
                    Refresh();
            };
        BrowseButton.Click += (_, _) => _ = Browse();
        CancelButton.Click += (_, _) => Close();
        CloseMark.Click += (_, _) => Close();
        CreateButton.Click += (_, _) => Create();
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || !CreateButton.IsEnabled || e.Source is Hikari.ChromeToolButton)
                return;
            e.Handled = true;
            Create();
        };
        Refresh();
    }

    public bool IsOpen => overlay?.IsShown == true;

    /// <summary>What's said to be wrong; empty for nothing.</summary>
    internal string Wrong => WrongText.IsVisible ? WrongText.Text ?? "" : "";

    /// <summary>Shows it over the window <paramref name="anchor"/> is in; the folder to make, or null.</summary>
    internal static Task<string?> Ask(Control anchor, string place)
    {
        if (TopLevel.GetTopLevel(anchor) is not { } top || ModalOverlay.IsOpen(top))
            return Task.FromResult<string?>(null);
        var dialog = new NewProjectDialog(place);
        dialog.overlay = ModalOverlay.Show(anchor, dialog);
        if (dialog.overlay is null)
            return Task.FromResult<string?>(null);
        dialog.overlay.Closed += (_, _) =>
        {
            dialog.overlay = null;
            dialog.done.TrySetResult(null);
        };
        Dispatcher.UIThread.Post(() => dialog.NameField.Focus(NavigationMethod.Pointer), DispatcherPriority.Loaded);
        return dialog.done.Task;
    }

    void IModalContent.RequestClose() => Close();

    private void Close() => overlay?.Close();

    private void Create()
    {
        done.TrySetResult(Path.Combine(PlaceField.Text!.Trim(), NameField.Text!.Trim()));
        Close();
    }

    private async Task Browse()
    {
        if (await AppServices.Dialogs.PickFolderAsync("Where the project goes", PlaceField.Text) is { Length: > 0 } folder)
            PlaceField.Text = folder;
    }

    private void Refresh()
    {
        string name = NameField.Text?.Trim() ?? "", place = PlaceField.Text?.Trim() ?? "";
        string? wrong = ProblemWith(name, place);
        WrongText.Text = wrong;
        WrongText.IsVisible = wrong is not null;
        CreateButton.IsEnabled = wrong is null && name.Length > 0 && place.Length > 0;
    }

    /// <summary>What keeps a project from being made of a name in a folder, as it's said; null for nothing, or nothing typed yet.</summary>
    internal static string? ProblemWith(string name, string place)
    {
        if (name.Length > 0)
        {
            try
            {
                EntryNames.NormalizeEntryName(name);
            }
            catch (ArgumentException error)
            {
                return error.Message;
            }
        }
        if (place.Length > 0 && (!Path.IsPathFullyQualified(place) || !Directory.Exists(place)))
            return "There's no such folder to put it in";
        return name.Length > 0 && place.Length > 0 && Path.Exists(Path.Combine(place, name)) ? $"There's already a {name} there" : null;
    }
}
