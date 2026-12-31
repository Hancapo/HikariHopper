using Avalonia.Headless.XUnit;
using HikariHopper.Core;
using HikariHopper.Games.Gta5;
using HikariHopper.Games.Rdr2;

namespace HikariHopper.Tests;

public sealed class ChangelogTests
{
    [Fact]
    public void ReadsVersionsGroupsAndPlainEntries()
    {
        const string markdown = """
            # Changelog

            Intro text.

            ## [Unreleased]

            ### Added

            ### Fixed

            ## [0.0.2] - 2026-11-02

            ### Changed

            - Text uses `Avalonia`'s own rendering. ([#13](https://github.com/x/y/pull/13))
            - Releases are [native](https://example.com) builds
              and need no runtime. ([#14](https://github.com/x/y/pull/14), [#15](https://github.com/x/y/pull/15))

            ### Removed

            ## [0.0.1] - 2026-11-01

            ### Added

            - First release.

            [0.0.2]: https://github.com/x/y/compare/v0.0.1...v0.0.2
            """;
        IReadOnlyList<ChangelogRelease> releases = Changelog.Parse(markdown);

        // Unreleased with nothing in it, and empty groups, are left out.
        Assert.Equal(["0.0.2", "0.0.1"], releases.Select(release => release.Version));
        Assert.Equal("2026-11-02", releases[0].Date);
        ChangelogGroup changed = Assert.Single(releases[0].Groups);
        Assert.Equal("Changed", changed.Name);
        // No PR links, links as their text, code as text, a wrapped entry joined.
        Assert.Equal(["Text uses Avalonia's own rendering.", "Releases are native builds and need no runtime."], changed.Entries);
        Assert.Equal(["First release."], Assert.Single(releases[1].Groups).Entries);
    }

    [Fact]
    public void A_groups_changes_to_each_game_are_read_under_its_heading()
    {
        const string markdown = """
            ## [0.4.0] - 2026-12-02

            ### Added

            - Something for the whole app. ([#1](https://github.com/x/y/pull/1))

            #### GTA V

            - The world can be shown at any DLC level,
              picked by update name. ([#2](https://github.com/x/y/pull/2))

            #### Red Dead Redemption 2

            - Its world has clouds. ([#3](https://github.com/x/y/pull/3))

            ### Fixed

            #### GTA V

            ### Removed

            #### GTA V

            - The old sky.
            """;
        ChangelogRelease release = Assert.Single(Changelog.Parse(markdown));
        // A group with a game's changes and none of its own is kept; one whose game has none goes.
        Assert.Equal(["Added", "Removed"], release.Groups.Select(group => group.Name));
        ChangelogGroup added = release.Groups[0];
        Assert.Equal(["Something for the whole app."], added.Entries);
        Assert.Equal(["GTA V", "Red Dead Redemption 2"], added.Games.Select(game => game.Name));
        Assert.Equal(["The world can be shown at any DLC level, picked by update name."], added.Games[0].Entries);
        Assert.Equal(["Its world has clouds."], added.Games[1].Entries);
        Assert.Empty(release.Groups[1].Entries);
        Assert.Equal(["The old sky."], Assert.Single(release.Groups[1].Games).Entries);
    }

    [AvaloniaFact]
    public void The_changelog_shows_each_games_changes_under_its_name_and_mark_a_step_in()
    {
        var dialog = new Views.ChangelogDialog(Changelog.Parse("""
            ## [0.4.0] - 2026-12-02

            ### Added

            - For the whole app.

            #### GTA V

            - For GTA V.

            #### Red Dead Redemption 2

            - For RDR2.
            """));
        Avalonia.Controls.Control[] all = [.. Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(dialog).OfType<Avalonia.Controls.Control>()];
        Assert.Equal([Gta5Game.Enhanced, Rdr2Game.Edition],
            all.OfType<Views.Controls.EditionMark>().Select(mark => mark.Edition));
        Assert.Contains(all.OfType<Avalonia.Controls.TextBlock>(), text => text.Text == "Red Dead Redemption 2");
        // Each entry's row: the whole app's at the group's edge, a game's a step in.
        double Indent(string entry) => ((Avalonia.Controls.Grid)all.OfType<Avalonia.Controls.TextBlock>().Single(text => text.Text == entry).Parent!).Margin.Left;
        Assert.Equal(0, Indent("For the whole app."));
        Assert.True(Indent("For GTA V.") > 0);
        Assert.Equal(Indent("For GTA V."), Indent("For RDR2."));
    }

    [Fact]
    public void OnlyADevBuildShowsTheUnreleasedChanges()
    {
        IReadOnlyList<ChangelogRelease> all = Changelog.Parse(
            "# Changelog\n\n## [Unreleased]\n\n### Added\n\n- Something new.\n\n## [0.0.3] - 2026-11-03\n\n### Fixed\n\n- Something old.\n");
        Assert.Equal(["Unreleased", "0.0.3"], all.Select(entry => entry.Version));
        Assert.Equal(["0.0.3"], Views.ChangelogDialog.ForBuild(all, release: true).Select(entry => entry.Version));
        Assert.Equal(["Unreleased", "0.0.3"], Views.ChangelogDialog.ForBuild(all, release: false).Select(entry => entry.Version));
        // The test build isn't a release build, so it would show them.
        Assert.False(Infrastructure.BuildInfo.IsRelease);
    }

    [Theory]
    [InlineData("0.5.1+f8159a25ee874d92e7fb719545ebdceee7a7a0c2", true, "0.5.1")]
    [InlineData("0.5.1", true, "0.5.1")]
    [InlineData("0.5.1+f8159a25ee874d92e7fb719545ebdceee7a7a0c2", false, "dev f8159a25")]
    [InlineData("0.5.1", false, "dev")]
    public void ADevBuildShowsItsCommitInsteadOfTheLastReleasesNumber(string informational, bool release, string shown) =>
        Assert.Equal(shown, Infrastructure.BuildInfo.Describe(informational, release));

    // Avalonia's asset loader needs the app platform, which a plain [Fact] only has if another test started it.
    [AvaloniaFact]
    public void TheAppCarriesTheRepositorysOwnChangelog()
    {
        // The file built into the app is the repo's CHANGELOG.md, read the same way.
        string file = Path.Combine(RepositoryRoot(), "CHANGELOG.md");
        IReadOnlyList<ChangelogRelease> expected = Changelog.Parse(File.ReadAllText(file));
        IReadOnlyList<ChangelogRelease> built = Views.ChangelogDialog.Load();
        Assert.NotEmpty(built);
        Assert.Equal(expected.Select(release => release.Version), built.Select(release => release.Version));
        Assert.Contains(built, release => release.Version == "0.0.1");
        Assert.DoesNotContain(built.SelectMany(release => release.Groups).SelectMany(group => group.Entries), entry => entry.Contains("](http"));
    }

    /// <summary>The repository this test file is in: the tests run from a build folder elsewhere.</summary>
    private static string RepositoryRoot([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetDirectoryName(Path.GetDirectoryName(here))!;
}
