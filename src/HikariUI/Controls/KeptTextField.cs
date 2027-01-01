using Avalonia.Input;

namespace HikariHopper.Views.Controls;

/// <summary>
/// A text of something's: Enter or leaving the field keeps what's typed, Escape has it back as it was. What
/// <see cref="Check"/> finds something wrong with isn't kept.
/// </summary>
internal sealed class KeptTextField : FlatTextField
{
    private string value = "";

    protected override Type StyleKeyOverride => typeof(FlatTextField);

    /// <summary>Another text was typed.</summary>
    public event Action<string>? Edited;

    /// <summary>What's wrong with a text, as it's said; null for nothing.</summary>
    public Func<string, string?>? Check { get; init; }

    /// <summary>What's wrong with what's typed; null for nothing.</summary>
    public string? Problem { get; private set; }

    /// <summary>What's wrong is another.</summary>
    public event Action<string?>? ProblemChanged;

    /// <summary>The text kept.</summary>
    public string Value
    {
        get => value;
        set
        {
            bool typing = Typing;
            this.value = value;
            if (!typing)
                Text = value;
        }
    }

    /// <summary>Whether something's typed in it that isn't kept yet.</summary>
    public bool Typing => (Text ?? "") != value;

    /// <summary>Keeps what's typed, if nothing's wrong with it.</summary>
    public void Finish()
    {
        if (!Typing)
            return;
        string typed = (Text ?? "").Trim();
        bool wrong = Problem is not null;
        PutBack();
        if (!wrong && typed != value)
            Edited?.Invoke(typed);
    }

    /// <summary>Leaves what's typed.</summary>
    public void PutBack() => Text = value;

    protected override void OnPropertyChanged(Avalonia.AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != TextProperty)
            return;
        // A long one is seen from its start.
        if (!IsKeyboardFocusWithin)
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (!IsKeyboardFocusWithin)
                    CaretIndex = 0;
            }, Avalonia.Threading.DispatcherPriority.Background);
        string? problem = Typing ? Check?.Invoke((Text ?? "").Trim()) : null;
        Invalid = problem is not null;
        if (problem == Problem)
            return;
        Problem = problem;
        ProblemChanged?.Invoke(problem);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
            PutBack();
        else if (e.Key == Key.Enter)
            Finish();
        base.OnKeyDown(e);
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        Finish();
        CaretIndex = 0;
    }
}
