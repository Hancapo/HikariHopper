using System.Globalization;
using Avalonia.Input;

namespace HikariHopper.Views.Controls;

/// <summary>
/// A whole number too long for a slider or to be dragged: a hash, or flags. Typed or pasted, as it is or in hexadecimal after
/// 0x; Enter or leaving the field keeps it, Escape has it back as it was, and so does anything that isn't a number.
/// </summary>
internal sealed class WholeNumberField : FlatTextField
{
    private uint? value;
    private string shown = "";

    public WholeNumberField() => PlaceholderText = "–";

    protected override Type StyleKeyOverride => typeof(FlatTextField);

    /// <summary>Another number was typed.</summary>
    public event Action<uint>? Edited;

    /// <summary>The number; none when what it's for has more than one, or one that isn't known.</summary>
    public uint? Value
    {
        get => value;
        set
        {
            this.value = value;
            if (!Typing)
                PutBack();
        }
    }

    /// <summary>Whether something's typed in it that isn't kept yet.</summary>
    public bool Typing => (Text ?? "") != shown;

    /// <summary>Keeps what's typed, if it's a number.</summary>
    public void Finish()
    {
        if (!Typing)
            return;
        string typed = (Text ?? "").Trim();
        PutBack();
        bool hexadecimal = typed.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        if (uint.TryParse(hexadecimal ? typed[2..] : typed, hexadecimal ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture, out uint number) && number != value)
            Edited?.Invoke(number);
    }

    /// <summary>Leaves what's typed.</summary>
    public void PutBack() => Text = shown = value?.ToString(CultureInfo.InvariantCulture) ?? "";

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
    }
}
