using Avalonia.Controls;
using Avalonia.Media;

namespace Hikari;

/// <summary>What heads a section: its name, given in capitals, small and faint. It goes over what it names, never beside a field.</summary>
public sealed class SectionHeading : TextBlock
{
    public SectionHeading()
    {
        Foreground = Hikari.Theme.TextFaint;
        FontFamily = Hikari.Theme.MonoFont;
        FontSize = Hikari.Theme.CapsFontSize;
        FontWeight = FontWeight.Bold;
        LetterSpacing = 1.2;
    }

    protected override Type StyleKeyOverride => typeof(TextBlock);
}
