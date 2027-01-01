using Avalonia.Threading;
using Hikari;
using HikariHopper.ViewModels;

namespace HikariHopper.Views;

/// <summary>
/// Shows a view model's running long task on a loading overlay: what it is, the item in hand, the share done and the
/// count when it has them, and Cancel when it can stop. It appears only once the task has run for
/// <see cref="Delay"/>, so a quick one doesn't flash it, and goes when the task ends.
/// </summary>
internal sealed class TextureWork
{
    internal static TimeSpan Delay { get; set; } = TimeSpan.FromMilliseconds(400);

    private readonly LoadingOverlay overlay;
    private readonly TextureViewerViewModel viewModel;
    private readonly DispatcherTimer reveal = new() { Interval = Delay };

    public TextureWork(LoadingOverlay overlay, TextureViewerViewModel viewModel)
    {
        this.overlay = overlay;
        this.viewModel = viewModel;
        reveal.Tick += (_, _) =>
        {
            reveal.Stop();
            Refresh(now: true);
        };
        overlay.CancelRequested += (_, _) => viewModel.CancelWork();
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TextureViewerViewModel.Work))
                Refresh(now: false);
        };
    }

    private void Refresh(bool now)
    {
        WorkProgress? work = viewModel.Work;
        if (work is null)
        {
            reveal.Stop();
            overlay.IsVisible = false;
            overlay.IsRunning = false;
            overlay.CanCancel = false;
            return;
        }
        overlay.Title = work.Title;
        overlay.Detail = work.Current;
        overlay.Progress = work.Fraction;
        overlay.ProgressText = work.Count;
        if (overlay.IsVisible)
            return;
        if (now || Delay <= TimeSpan.Zero)
        {
            overlay.CanCancel = work.Cancellable;
            overlay.IsVisible = true;
            overlay.IsRunning = true;
        }
        else if (!reveal.IsEnabled)
        {
            reveal.Interval = Delay;
            reveal.Start();
        }
    }
}
