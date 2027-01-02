using Avalonia.Controls;
using Avalonia.Media;

namespace Hikari;

/// <summary>What heads a section: its name, given in capitals, small and dim. It goes over what it names, never beside a field.</summary>
public sealed class SectionHeading : TextBlock
{
    public SectionHeading()
    {
        Foreground = Hikari.Theme.TextDim;
        FontFamily = Hikari.Theme.UiFont;
        FontSize = Hikari.Theme.SmallFontSize;
        FontWeight = FontWeight.Bold;
        LetterSpacing = .8;
    }

    protected override Type StyleKeyOverride => typeof(TextBlock);
}
