using Avalonia.Controls;
using Avalonia.Layout;
using Hikari;
using HikariHopper.Core;

namespace HikariHopper.Views;

/// <summary>
/// Asks which game a folder opens with, when there's no game to go by: the games set up, the first chosen. Open, Enter or
/// a double click opens with the one chosen. It closes itself once answered.
/// </summary>
public sealed class GameChoiceDialog : QuestionSheet
{
    private readonly IReadOnlyList<(GameEditionInfo Edition, string Root)> games;

    /// <param name="folders">The folders it opens, by name.</param>
    /// <param name="games">The games to choose from, with their folders.</param>
    public GameChoiceDialog(IReadOnlyList<string> folders, IReadOnlyList<(GameEditionInfo Edition, string Root)> games)
    {
        this.games = games;
        Heading = "GAME TO USE";
        Words.Icon = "gamepad-2";
        Words.Question = folders.Count == 1 ? $"“{folders[0]}” doesn't say which game it is for." : $"{folders.Count} folders don't say which game they are for.";
        Words.About = Games = new ChoiceWell([.. games.Select(game => (game.Edition.FullName, (Control?)new EditionMark { Edition = game.Edition.Id, Width = 15, Height = 15, VerticalAlignment = VerticalAlignment.Center }))]);
        Games.Accepted += Answer;
        Add(new ChromeToolButton { Text = "Cancel", Raised = true }, Close);
        Add(new ChromeToolButton { Text = "Open", Primary = true }, Answer);
    }

    /// <summary>Raised with the game's folder once a game is chosen, before it closes.</summary>
    public event EventHandler<string>? Chosen;

    /// <summary>The games, one of them chosen.</summary>
    internal ChoiceWell Games { get; }

    protected override void OnPresented() => Games.Focus();

    /// <summary>Opens with the chosen game, and closes.</summary>
    public void Answer()
    {
        if (Games.Chosen < games.Count)
            Chosen?.Invoke(this, games[Games.Chosen].Root);
        Close();
    }
}
