using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using HikariHopper.Core;

namespace HikariHopper.Views;

/// <summary>
/// One installation in Settings: the edition's mark and <see cref="Title"/> with whether
/// <see cref="ExpectedExecutable"/> is in its folder, over the folder (<see cref="GamePath"/>), which has its line
/// to itself. The folder button (Choose folder…,
/// or Change folder… once one is set) raises <see cref="BrowseRequested"/>; the clear mark commits an empty folder
/// through <see cref="PathCommitted"/>.
/// </summary>
public partial class GamePathRow : UserControl
{
    public static readonly StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<GamePathRow, string>(nameof(Title), "");

    public static readonly StyledProperty<string> EditionProperty =
        AvaloniaProperty.Register<GamePathRow, string>(nameof(Edition), "");

    public static readonly StyledProperty<string> GamePathProperty =
        AvaloniaProperty.Register<GamePathRow, string>(nameof(GamePath), "");

    public static readonly StyledProperty<string> ExpectedExecutableProperty =
        AvaloniaProperty.Register<GamePathRow, string>(nameof(ExpectedExecutable), "");

    public static readonly StyledProperty<bool> PathValidProperty =
        AvaloniaProperty.Register<GamePathRow, bool>(nameof(PathValid));

    public static readonly StyledProperty<string> ProblemProperty =
        AvaloniaProperty.Register<GamePathRow, string>(nameof(Problem), "");

    private readonly Run titleRun = new();
    private readonly Run gap = new("   ");

    public GamePathRow()
    {
        InitializeComponent();
        // The check sits after the name, on its baseline, smaller and in the same font.
        StatusText.FontFamily = Hikari.Theme.UiFont;
        StatusText.FontSize = Hikari.Theme.SmallFontSize + 1;
        StatusText.FontWeight = Avalonia.Media.FontWeight.Normal;
        TitleText.Inlines!.Add(titleRun);
        TitleText.Inlines.Add(gap);
        TitleText.Inlines.Add(StatusText);
        BrowseButton.Click += (_, _) => BrowseRequested?.Invoke(this, EventArgs.Empty);
        ClearButton.Click += (_, _) => PathCommitted?.Invoke(this, "");
        Refresh();
    }

    public event EventHandler<string>? PathCommitted;

    public event EventHandler? BrowseRequested;

    /// <summary>The edition's name, "Enhanced" or "Legacy".</summary>
    public string Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>The edition's settings id, which tints its mark.</summary>
    public string Edition
    {
        get => GetValue(EditionProperty);
        set => SetValue(EditionProperty, value);
    }

    public string GamePath
    {
        get => GetValue(GamePathProperty);
        set => SetValue(GamePathProperty, value);
    }

    public string ExpectedExecutable
    {
        get => GetValue(ExpectedExecutableProperty);
        set => SetValue(ExpectedExecutableProperty, value);
    }

    public bool PathValid
    {
        get => GetValue(PathValidProperty);
        set => SetValue(PathValidProperty, value);
    }

    /// <summary>
    /// What stops the game in the folder opening although its executable is there (an RDR2 build the shipped keys
    /// don't open), said in place of the check; "" when nothing does.
    /// </summary>
    public string Problem
    {
        get => GetValue(ProblemProperty);
        set => SetValue(ProblemProperty, value);
    }

    /// <summary>Whether the executable is in the folder, after the edition's name.</summary>
    internal Run StatusText { get; } = new();

    /// <summary>What the folder button does, as its tooltip says.</summary>
    public string BrowseLabel => GamePath.Length > 0 ? "Change folder…" : "Choose folder…";

    /// <summary>What the row says about the folder: "Not set" in place of it, or the check after the name.</summary>
    public string StatusMessage => GamePath.Length == 0
        ? "Not set"
        : !PathValid ? $"{ExpectedExecutable} isn't in this folder"
        : Problem.Length > 0 ? $"! {Problem}"
        : $"✓ {ExpectedExecutable} found";

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TitleProperty || change.Property == EditionProperty || change.Property == GamePathProperty
            || change.Property == ExpectedExecutableProperty || change.Property == PathValidProperty
            || change.Property == ProblemProperty)
            Refresh();
    }

    private void Refresh()
    {
        if (DetailText is null)
            return;
        bool set = GamePath.Length > 0;
        Mark.Edition = Edition;
        titleRun.Text = Title;
        gap.Text = set ? "   " : "";
        StatusText.Text = set ? StatusMessage : "";
        StatusText.Foreground = !set ? Hikari.Theme.TextFaint : PathValid && Problem.Length == 0 ? Hikari.Theme.Ok : Hikari.Theme.Warning;
        DetailText.Text = set ? GamePath : StatusMessage;
        DetailText.Foreground = set ? Hikari.Theme.TextRow : Hikari.Theme.TextFaint;
        ToolTip.SetTip(BrowseButton, BrowseLabel);
        ClearButton.IsEnabled = set;
        ToolTip.SetTip(DetailText, set ? GamePath : null);
        AutomationProperties.SetName(BrowseButton, set ? $"Change the {Title} folder" : $"Choose the {Title} folder");
        ToolTip.SetTip(ClearButton, "Clear");
        AutomationProperties.SetName(ClearButton, $"Clear the {Title} folder");
    }
}
