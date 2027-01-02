using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace Hikari;

/// <summary>
/// What every sheet is drawn on: a header with its heading and a close mark, its content, and a footer, on a rounded
/// card with a soft shadow. It only draws: <see cref="ModalSheet"/> is what shows one, and others that are shown in
/// their own way have their content in one.
/// </summary>
public class SheetFrame : ContentControl
{
    public static readonly StyledProperty<string> HeadingProperty =
        AvaloniaProperty.Register<SheetFrame, string>(nameof(Heading), "");

    public static readonly StyledProperty<Control?> FooterProperty =
        AvaloniaProperty.Register<SheetFrame, Control?>(nameof(Footer));

    /// <summary>What the close mark does, for a screen reader: "Close", or "Cancel" on one that asks something.</summary>
    public static readonly StyledProperty<string> CloseLabelProperty =
        AvaloniaProperty.Register<SheetFrame, string>(nameof(CloseLabel), "Close");

    public string Heading
    {
        get => GetValue(HeadingProperty);
        set => SetValue(HeadingProperty, value);
    }

    public Control? Footer
    {
        get => GetValue(FooterProperty);
        set => SetValue(FooterProperty, value);
    }

    public string CloseLabel
    {
        get => GetValue(CloseLabelProperty);
        set => SetValue(CloseLabelProperty, value);
    }

    /// <summary>The close mark was clicked.</summary>
    public event Action? CloseRequested;

    /// <summary>The close mark; none before the frame is drawn.</summary>
    internal ChromeToolButton? CloseMark { get; private set; }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != FooterProperty)
            return;
        // A child of its own, as its content is: a template with a footer in it reaches what's there through this.
        if (change.GetOldValue<Control?>() is { } old)
            LogicalChildren.Remove(old);
        if (change.GetNewValue<Control?>() is { } now)
            LogicalChildren.Add(now);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        CloseMark = e.NameScope.Find<ChromeToolButton>("PART_CloseMark");
        CloseMark?.Click += (_, _) => CloseRequested?.Invoke();
    }
}
