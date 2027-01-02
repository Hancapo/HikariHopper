using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Metadata;
using Avalonia.VisualTree;

namespace Hikari;

/// <summary>
/// A sheet that is answered: as wide as every other (<see cref="Hikari.Theme.DialogWidth"/>), as tall as what it holds,
/// its buttons at the right of its footer, the one that does what it's for last. The close mark and Escape cancel it.
/// </summary>
/// <remarks>
/// What is typed or chosen in it has no label where the field says what it is, by its content, its placeholder or its
/// icon; its automation name always says it. What is wrong with a field goes under it, in <see cref="Hikari.Theme.Error"/>.
/// One that only asks is a <see cref="QuestionSheet"/>.
/// </remarks>
public class DialogSheet : ModalSheet
{
    /// <summary>A button's size: a longer name has a width of its own.</summary>
    public const double ButtonWidth = 88, ButtonHeight = 28;

    private readonly StackPanel buttons = new() { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly Fitted body = new();

    public DialogSheet()
    {
        FitsContent = true;
        BodyMargin = new Thickness(16);
        WindowShare = new Size(1, 1);
        MinSize = new Size(Hikari.Theme.DialogWidth, 0);
        MaxSize = new Size(Hikari.Theme.DialogWidth, double.PositiveInfinity);
        buttons.Children.CollectionChanged += (_, e) =>
        {
            foreach (ChromeToolButton button in (e.NewItems ?? Array.Empty<object>()).OfType<ChromeToolButton>())
            {
                if (double.IsNaN(button.Width))
                    button.Width = ButtonWidth;
                if (double.IsNaN(button.Height))
                    button.Height = ButtonHeight;
            }
        };
        Footer = buttons;
        Content = body;
    }

    /// <summary>What it holds.</summary>
    [Content]
    public Control? Body
    {
        get => body.Child;
        set => body.Child = value;
    }

    /// <summary>Its buttons, from the left: what leaves things as they are first, what it's for last.</summary>
    public Avalonia.Controls.Controls Buttons => buttons.Children;

    /// <summary>Adds a button that does this.</summary>
    protected ChromeToolButton Add(ChromeToolButton button, Action click)
    {
        button.Click += (_, _) => click();
        Buttons.Add(button);
        return button;
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        e.NameScope.Find<SheetFrame>("PART_Frame")?.CloseLabel = "Cancel";
    }

    // The sheet's height is measured by what shows it, and only when that is laid out: what comes and goes in the body (an
    // error under its field) has it laid out again.
    private sealed class Fitted : Decorator
    {
        private double tall = double.NaN;

        protected override Size MeasureOverride(Size availableSize)
        {
            if (Child is null)
                return default;
            Child.Measure(availableSize.WithHeight(double.PositiveInfinity));
            double now = Child.DesiredSize.Height;
            if (!double.IsNaN(tall) && now != tall)
                this.FindAncestorOfType<ModalOverlay>()?.InvalidateMeasure();
            tall = now;
            return Child.DesiredSize;
        }
    }
}
