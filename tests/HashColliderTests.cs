using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using CommonFury.Hashing;
using HikariHopper.Core.Search;
using HikariHopper.ViewModels;
using HikariHopper.Views;
using HikariHopper.Views.Controls;

namespace HikariHopper.Tests;

[Collection(ExplorerCollection.Name)]
public sealed class HashColliderTests : ExplorerTestBase
{
    [Theory]
    [InlineData("hash_B779A091", false, 0xB779A091UL)]
    [InlineData("B779A091", false, 0xB779A091UL)]
    [InlineData("-1216765807", false, 0xB779A091UL)]
    [InlineData("3078201489", false, 0xB779A091UL)]
    [InlineData("0xCBD8A7B341BD9B02", true, 0xCBD8A7B341BD9B02UL)]
    [InlineData("-1", true, ulong.MaxValue)]
    public void RecognisesNumericTargets(string text, bool wide, ulong expected)
    {
        Assert.True(HashSearch.TryTarget(text, wide, out ulong value));
        Assert.Equal(expected, value);
    }

    [Fact]
    public void KeepsLiteralNamesAndRejectsMalformedHashes()
    {
        Assert.False(HashSearch.TryTarget("adder", false, out _));
        Assert.False(HashSearch.TryTarget("\"123\"", false, out _));
        Assert.Throws<FormatException>(() => HashSearch.TryTarget("0xgg", false, out _));
        Assert.Throws<FormatException>(() => HashSearch.TryTarget("0x100000000", false, out _));
        Assert.Throws<FormatException>(() => HashSearch.TryTarget("-2147483649", false, out _));
        Assert.Equal($"0x{Jenkins.HashCaseSensitive(@"a\b"):X8}", HashSearch.HashName(@"A\B", false));
        Assert.Equal("0xA2E7C22A053364DD", HashSearch.HashName("CAFÉ", true));
    }

    [AvaloniaFact]
    public void ToolsReusesOneSheetInTheExplorerAndCopiesDirectly()
    {
        var owner = new MainWindow();
        var session = new ExplorerSession();
        session.Attach(owner);
        owner.Show();
        TestWait.Settle();
        try
        {
            var menus = owner.GetVisualDescendants().OfType<MenuRow>().Single();
            var command = menus.MenuFor(menus.ToolsButton).Items.OfType<RetroMenuItem>().Single();
            command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            TestWait.Settle();
            var first = Assert.Single(owner.GetVisualDescendants().OfType<HashColliderDialog>());
            Assert.True(first.IsOpen);
            Assert.Empty(owner.OwnedWindows);
            first.Entry.Text = "ADDER";
            Click(first.RunButton);
            Wait(first);
            Assert.Equal("0xB779A091", Assert.Single(Rows(first)).Value);
            var bounds = first.Bounds;
            var resultsArea = first.SearchPane.Bounds;
            Click(first.Gear);
            Assert.Equal("HASH COLLIDER", first.Heading);
            Assert.Equal(bounds, first.Bounds);
            Assert.Equal(resultsArea, first.SettingsPane.Bounds);
            Assert.True(first.Entry.IsEffectivelyVisible);
            Assert.Equal("ADDER", first.Entry.Text);
            Assert.Single(owner.GetVisualDescendants().OfType<ModalOverlay>());
            Click(first.Gear);
            Assert.True(first.SearchPane.IsVisible);
            Assert.Equal("0xB779A091", Assert.Single(Rows(first)).Value);
            var row = first.GetVisualDescendants().OfType<Button>().Single(b => b is ChromeToolButton { IconKind.Length: 0, DataContext: HashResult });
            Click(row);
            Assert.Equal("0xB779A091", Clipboard.Text);
            Assert.Empty(owner.OwnedWindows);
            Assert.False(first.SettingsPane.IsVisible);
            owner.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            TestWait.Settle();
            Assert.False(ModalOverlay.IsOpen(owner));
            command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            TestWait.Settle();
            var other = Assert.Single(owner.GetVisualDescendants().OfType<HashColliderDialog>());
            Assert.Same(first, other);
            Assert.Equal("0xB779A091", Assert.Single(Rows(other)).Value);
            other.Algorithm.SelectedIndex = 1;
            other.Entry.Text = "HELLO";
            Click(other.RunButton);
            Wait(other);
            Click(other.CopyAll);
            Assert.Equal("0xCBD8A7B341BD9B02", Clipboard.Text);
        }
        finally
        {
            owner.Close();
        }
    }

    [AvaloniaFact]
    public void SettingsApplyCancelAndResetWithoutOpeningAnotherWindow()
    {
        var owner = new MainWindow { Width = 990, Height = 620 };
        new ExplorerSession().Attach(owner);
        owner.Show();
        TestWait.Settle();
        var tool = new HashColliderDialog();
        tool.Open(owner, "");
        TestWait.Settle();
        try
        {
            Click(tool.Gear);
            Assert.True(tool.SettingsPane.IsVisible);
            Assert.True(ModalOverlay.IsOpen(owner));
            Assert.Equal(["Shader names", "Technical terms", "Vehicle textures", "Ambient audio", "Common words", "English",
                "Spanish", "Portuguese", "Italian", "Japanese"], Lists(tool).Select(x => x.Name));
            tool.DictionaryScroll.ScrollToEnd();
            TestWait.Pump(240);
            Capture(owner, "languages");
            string first = Write(Path.Combine(Work, "props.txt"), "example");
            string second = Write(Path.Combine(Work, "vehicles.txt"), "adder");
            Dialogs.OpenFiles.Enqueue([first, second]);
            Click(tool.Browse);
            Dialogs.OpenFiles.Enqueue([first]);
            Click(tool.Browse);
            Assert.Equal(2, Lists(tool).Count(list => list.Custom));
            var remove = tool.DictionaryList.GetVisualDescendants().OfType<ChromeToolButton>()
                .Single(b => b.DataContext is HashDictionary list && list.FilePath == first);
            Click(remove);
            Assert.Equal(second, Assert.Single(Lists(tool), list => list.Custom).FilePath);
            var english = tool.DictionaryList.GetVisualDescendants().OfType<SquareCheckBox>()
                .Single(b => b.DataContext is HashDictionary { Name: "English" });
            english.IsChecked = false;
            Assert.False(Lists(tool).Single(list => list.Name == "English").Enabled);
            tool.MaxResults.Text = "0";
            Click(tool.Apply);
            Assert.True(tool.MaxResults.Invalid);
            owner.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            TestWait.Settle();
            Assert.False(tool.SettingsPane.IsVisible);
            Click(tool.Gear);
            Assert.Equal("5", tool.MaxResults.Text);
            Assert.DoesNotContain(Lists(tool), list => list.Custom);
            Assert.All(Lists(tool), list => Assert.True(list.Enabled));
            tool.MaxBytes.Text = "12";
            Click(tool.Apply);
            Click(tool.Gear);
            Assert.Equal("12", tool.MaxBytes.Text);
            Click(tool.Defaults);
            Assert.Equal("64", tool.MaxBytes.Text);
            Click(tool.Cancel);
            Assert.Empty(owner.OwnedWindows);
        }
        finally
        {
            tool.Close();
            owner.Close();
        }
    }

    [AvaloniaFact]
    public void AppliedDictionariesSurviveRecreatingTheDialog()
    {
        var owner = new MainWindow();
        owner.Show();
        var tool = new HashColliderDialog();
        try
        {
            tool.Open(owner, "");
            Click(tool.Gear);
            string first = Write(Path.Combine(Work, "vehículos.txt"), "adder");
            string second = Write(Path.Combine(Work, "materials.txt"), "paint");
            Dialogs.OpenFiles.Enqueue([first, second]);
            Click(tool.Browse);
            foreach (var box in tool.DictionaryList.GetVisualDescendants().OfType<SquareCheckBox>())
                if (box.DataContext is HashDictionary { Name: "materials.txt" or "English" or "Japanese" })
                    box.IsChecked = false;
            Click(tool.Apply);
            Click(tool.Gear);
            Click(tool.Defaults);
            Click(tool.Cancel);
            tool.Close();

            File.Delete(first);
            tool = new HashColliderDialog();
            tool.Open(owner, "");
            Click(tool.Gear);
            var lists = Lists(tool);
            Assert.Equal([first, second], lists.Where(list => list.Custom).Select(list => list.FilePath));
            Assert.True(lists[0].Enabled);
            Assert.True(lists[0].Missing);
            Assert.False(lists[1].Enabled);
            Assert.False(lists.Single(list => list.Name == "English").Enabled);
            Assert.False(lists.Single(list => list.Name == "Japanese").Enabled);
            Assert.True(lists.Single(list => list.Name == "Spanish").Enabled);
            Write(first, "new_entry");
            Assert.Equal("new_entry", Assert.Single(lists[0].Words()));
            var remove = tool.DictionaryList.GetVisualDescendants().OfType<ChromeToolButton>()
                .Single(button => button.DataContext is HashDictionary list && list.FilePath == first);
            Click(remove);
            Click(tool.Apply);
            Assert.Equal(second, Assert.Single(HashDictionary.Load(), list => list.Custom).FilePath);
            Assert.True(File.Exists(first));
            Click(tool.Gear);
            Click(tool.Defaults);
            Click(tool.Apply);
            Assert.All(HashDictionary.Load(), list => Assert.True(list.Enabled && !list.Custom));
        }
        finally
        {
            tool.Close();
            owner.Close();
        }
    }

    [AvaloniaFact]
    public void DictionaryHitsAreNeverPaddedWithArbitraryStrings()
    {
        TestGpu.Device();
        var owner = new MainWindow { Width = 990, Height = 620 };
        new ExplorerSession().Attach(owner);
        owner.Show();
        TestWait.Settle();
        var tool = new HashColliderDialog();
        tool.Open(owner, "");
        TestWait.Settle();
        try
        {
            tool.Entry.Text = "0xB779A091";
            Click(tool.Gear);
            Assert.False(tool.Generate.IsChecked);
            Dialogs.OpenFiles.Enqueue([Write(Path.Combine(Work, "materials.txt"), "paint\nmetal\n")]);
            Click(tool.Browse);
            Dialogs.OpenFiles.Enqueue([Write(Path.Combine(Work, "vehicles.txt"), "adder\nADDER\nother\n")]);
            Click(tool.Browse);
            TestWait.Pump(240);
            Capture(owner, "settings");
            Click(tool.RunButton);
            Wait(tool);
            HashResult[] results = Rows(tool);
            Assert.Equal(new HashResult("adder", "vehicles.txt"), Assert.Single(results));
            TestWait.Pump(240);
            Capture(owner, "results");
            Click(tool.CopyAll);
            Assert.Equal(string.Join(Environment.NewLine, results.Select(x => x.Value)), Clipboard.Text);
            Assert.Equal("Copied", tool.CopyNote.Text);
            TestWait.Pump(1400);
            Assert.Empty(tool.CopyNote.Text!);
            tool.ValueHeader.Focus();
            owner.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
            TestWait.Settle();
            var sorted = results.Select(x => x.Value).Order(StringComparer.OrdinalIgnoreCase).ToArray();
            Assert.Equal(sorted, Rows(tool).Select(x => x.Value));
            Click(tool.CopyAll);
            Assert.Equal(string.Join(Environment.NewLine, sorted), Clipboard.Text);
            Assert.Empty(owner.OwnedWindows);
            Click(tool.Gear);
            Assert.Equal(2, Lists(tool).Count(list => list.Custom));
            var vehicles = tool.DictionaryList.GetVisualDescendants().OfType<SquareCheckBox>()
                .Single(b => b.DataContext is HashDictionary { Name: "vehicles.txt" });
            vehicles.IsChecked = false;
            tool.Generate.IsChecked = true;
            Click(tool.RunButton);
            Wait(tool);
            Assert.Equal(new HashResult("adder", "Vehicle textures"), Assert.Single(Rows(tool)));
            tool.Algorithm.SelectedIndex = 1;
            tool.Algorithm.SelectedIndex = 0;
            Click(tool.Gear);
            Assert.False(tool.Generate.IsChecked);
        }
        finally
        {
            tool.Close();
            owner.Close();
        }
    }

    [Fact]
    public async Task TriesRelatedAssetNamesOnlyWhenNoDictionaryMatches()
    {
        var token = TestContext.Current.CancellationToken;
        string names = Write(Path.Combine(Work, "parts.txt"), "wheel_02\nwood_diffuse\nwood_normal\nmetal_diffuse\n");
        var options = new HashOptions { Dictionaries = [HashSearch.FromFile(names)] };
        try
        {
            foreach (bool wide in new[] { false, true })
            {
                foreach (string name in new[] { "wheel_03", "metal_normal" })
                {
                    var hits = await HashSearch.Run(HashSearch.HashName(name, wide), wide, options, "", token).ToListAsync(token);
                    Assert.Equal(new HashResult(name, "Inferred"), Assert.Single(hits));
                }
                var unknown = HashSearch.HashName("unrelated_asset_name", wide);
                Assert.Empty(await HashSearch.Run(unknown, wide, options, "", token).ToListAsync(token));
            }
        }
        catch (PlatformNotSupportedException error)
        {
            Assert.Skip(error.Message);
        }
    }

    [AvaloniaFact]
    public void CombinesAmbientRuleNamesWithoutAnExplicitMask()
    {
        TestGpu.Device();
        var owner = new MainWindow { Width = 990, Height = 620 };
        new ExplorerSession().Attach(owner);
        owner.Show();
        TestWait.Settle();
        var tool = new HashColliderDialog();
        tool.Open(owner, "");
        try
        {
            foreach (var (target, expected) in new[]
            {
                ("EA54CCD7", "ar_birds_#song_sparrow"),
                ("hash_2FF7B24F", "ar_birds_#blackbird"),
                ("13FC6E08", "ar_birds_#crow"),
                ("07F7333D", "ar_birds_crow_post_gunshot"),
                ("680714E8", "ar_birds_crow_post_gunshot_single")
            })
            {
                Assert.DoesNotContain(expected, HashSearch.BuiltIns().SelectMany(list => list.Words()));
                tool.Entry.Text = target;
                Click(tool.RunButton);
                Wait(tool);
                Assert.Equal(new HashResult(expected, "Combined"), Rows(tool).First());
                if (target == "EA54CCD7")
                {
                    TestWait.Pump(240);
                    Capture(owner, "combined");
                }
            }
        }
        finally
        {
            tool.Close();
            owner.Close();
        }
    }

    [Fact]
    public async Task CombinesAcrossMasksUntilTheConfiguredLimit()
    {
        var token = TestContext.Current.CancellationToken;
        // Concatenation, hyphen and _# each have a different verified match for this target.
        var parts = new HashDictionary("Parts", () =>
            ["paleontologist", "g_projshear", "thresholds", "resound", "ambulance", "delmonico"]);
        var options = new HashOptions(MaxResults: 2, Collisions: true) { Dictionaries = [parts] };
        try
        {
            var hits = await HashSearch.Run("F810CDD3", false, options, "", token).ToListAsync(token);
            Assert.Equal(2, hits.Count);
            Assert.Equal(["paleontologistg_projshear", "thresholds-resound"], hits.Select(hit => hit.Value));
            Assert.All(hits, hit =>
            {
                Assert.Equal("Combined", hit.Source);
                Assert.Equal(0xF810CDD3u, Jenkins.Hash(hit.Value));
            });
        }
        catch (PlatformNotSupportedException error)
        {
            Assert.Skip(error.Message);
        }
    }

    [AvaloniaFact]
    public void LargeResultLimitReachesTheLastRowAndCopiesEveryDistinctMatch()
    {
        TestGpu.Device();
        var owner = new MainWindow { Width = 990, Height = 620 };
        new ExplorerSession().Attach(owner);
        owner.Show();
        TestWait.Settle();
        var tool = new HashColliderDialog();
        tool.Open(owner, "");
        try
        {
            tool.Entry.Text = "F810CDD3";
            Click(tool.Gear);
            tool.MaxResults.Text = "500";
            Click(tool.RunButton);
            Wait(tool);
            var rows = Rows(tool);
            Assert.Equal(500, rows.Length);
            Assert.Equal("hi_my_name_is", rows[0].Value);
            Assert.Equal(500, rows.Select(row => row.Value).Distinct().Count());
            Assert.All(rows, row =>
            {
                Assert.NotEqual("Collision", row.Source);
                Assert.Equal(0xF810CDD3u, Jenkins.HashCaseSensitive(row.Value));
            });
            Assert.Equal("500 results", tool.Count.Text);
            TestWait.Pump(240);
            Capture(owner, "many");
            tool.Results.ScrollIntoView(499);
            TestWait.Pump(240);
            Assert.NotNull(tool.Results.ContainerFromIndex(499));
            Click(tool.CopyAll);
            Assert.Equal(string.Join(Environment.NewLine, rows.Select(row => row.Value)), Clipboard.Text);

            tool.Entry.Text = "0xB779A091";
            Click(tool.RunButton);
            Wait(tool);
            var withKnownName = Rows(tool);
            Assert.Equal(500, withKnownName.Length);
            Assert.Equal(new HashResult("adder", "Vehicle textures"), withKnownName[0]);
            Assert.Equal(500, withKnownName.Select(hit => hit.Value).Distinct().Count());
            Assert.All(withKnownName, hit => Assert.Equal(0xB779A091u, Jenkins.HashCaseSensitive(hit.Value)));
        }
        finally
        {
            tool.Close();
            owner.Close();
        }
    }

    [AvaloniaFact]
    public void DisplaysDistinctAlternativesAndCopiesTheList()
    {
        TestGpu.Device();
        var owner = new MainWindow { Width = 990, Height = 620 };
        new ExplorerSession().Attach(owner);
        owner.Show();
        TestWait.Settle();
        var tool = new HashColliderDialog();
        tool.Open(owner, "");
        try
        {
            Assert.DoesNotContain("hi_my_name_is", HashSearch.BuiltIns().SelectMany(list => list.Words()));
            tool.Entry.Text = "F810CDD3";
            Click(tool.RunButton);
            Wait(tool);
            var rows = Rows(tool);
            Assert.Equal(5, rows.Length);
            Assert.Equal(new HashResult("hi_my_name_is", "Combined"), rows[0]);
            Assert.Equal(rows.Length, rows.Select(row => row.Value).Distinct().Count());
            Assert.All(rows, row => Assert.Equal(0xF810CDD3u, Jenkins.Hash(row.Value)));
            Assert.Equal("5 results", tool.Count.Text);
            TestWait.Pump(240);
            Capture(owner, "alternatives");
            Click(tool.CopyAll);
            Assert.Equal(string.Join(Environment.NewLine, rows.Select(row => row.Value)), Clipboard.Text);
            foreach (string phrase in new[] { "this_is_a_test", "what_is_your_name" })
            {
                tool.Entry.Text = HashSearch.HashName(phrase, false);
                Click(tool.RunButton);
                Wait(tool);
                Assert.Contains(new HashResult(phrase, "Combined"), Rows(tool));
            }
        }
        finally
        {
            tool.Close();
            owner.Close();
        }
    }

    [Fact]
    public async Task CombinesUnrelatedCustomNamesAndShortForms()
    {
        var token = TestContext.Current.CancellationToken;
        string names = Write(Path.Combine(Work, "parts.txt"), "EngineCover\npanel_paint\ntexture\nnormal\n");
        var options = new HashOptions { Dictionaries = [HashSearch.FromFile(names)] };
        try
        {
            foreach (bool wide in new[] { false, true })
            foreach (string name in new[] { "engine_panel", "panelpaint", "tex_norm", "tex_ine", "cover_#paint", "engine_paint_07" })
            {
                var hits = await HashSearch.Run(HashSearch.HashName(name, wide), wide, options, "", token).ToListAsync(token);
                Assert.Equal(new HashResult(name, "Combined"), Assert.Single(hits));
            }

            string sibling = Write(Path.Combine(Work, "rules.txt"), "ar_birds_song_sparrow_day");
            var onlySibling = new HashOptions { Dictionaries = [HashSearch.FromFile(sibling)] };
            var result = await HashSearch.Run("EA54CCD7", false, onlySibling, "", token).ToListAsync(token);
            Assert.Equal(new HashResult("ar_birds_#song_sparrow", "Combined"), Assert.Single(result));
        }
        catch (PlatformNotSupportedException error)
        {
            Assert.Skip(error.Message);
        }
    }

    [Fact]
    public void EnglishIncludesCommonWordsAndInflectionsOnItsOwn()
    {
        var lists = HashSearch.BuiltIns();
        var english = lists.Single(list => list.Name == "English").Words().ToHashSet(StringComparer.Ordinal);
        Assert.Subset(english, lists.Single(list => list.Name == "Common words").Words().ToHashSet(StringComparer.Ordinal));
        foreach (string word in new[] { "is", "has", "her", "his", "its", "ours", "it's", "does", "birds", "boxes",
            "cars", "houses", "running", "flies", "playing", "walked", "goes", "went" })
            Assert.Contains(word, english);
    }

    [Fact]
    public void BuiltInsReadCompressedResourcesAndKeepSelectionsIndependent()
    {
        var resources = typeof(HashSearch).Assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith("Hashing.", StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(resources);
        Assert.All(resources, name => Assert.EndsWith(".br", name));

        var first = HashSearch.BuiltIns();
        foreach (var list in first)
            list.Enabled = false;
        var second = HashSearch.BuiltIns();
        Assert.All(second, list => Assert.True(list.Enabled));
        foreach (var (left, right) in first.Zip(second))
        {
            var words = left.Words();
            Assert.NotEmpty(words);
            Assert.Same(words, right.Words());
        }
    }

    [Fact]
    public async Task CharacterModeCanReturnMoreThanFiveHundredDistinctNames()
    {
        var token = TestContext.Current.CancellationToken;
        var options = new HashOptions(9, 1200) { Mode = HashMode.Characters, MinBytes = 9 };
        try
        {
            var hits = await HashSearch.Run("55F187E9", false, options, "", token).ToListAsync(token);
            Assert.Equal(1200, hits.Select(hit => hit.Value).Distinct().Count());
            Assert.All(hits, hit =>
            {
                Assert.Equal(9, hit.Value.Length);
                Assert.Equal(0x55F187E9u, Jenkins.HashCaseSensitive(hit.Value));
            });
        }
        catch (PlatformNotSupportedException error)
        {
            Assert.Skip(error.Message);
        }
    }

    [AvaloniaFact]
    public void VehicleNameAndDirectedSearchInTheSameSheet()
    {
        TestGpu.Device();
        var owner = new MainWindow { Width = 990, Height = 620 };
        new ExplorerSession().Attach(owner);
        owner.Show();
        TestWait.Settle();
        var tool = new HashColliderDialog();
        tool.Open(owner, "");
        try
        {
            const string expected = "verus_lifeguard_spec";
            Assert.DoesNotContain(expected, HashSearch.BuiltIns().SelectMany(list => list.Words()));
            Assert.All(Lists(tool).Select(list => list.Icon).Concat(["puzzle", "sparkles", "shuffle", "hash", "database", "file-text"]),
                icon => Assert.NotNull(LucideIcons.Find(icon)));
            TestWait.Pump(240);
            Capture(owner, "empty");
            tool.Entry.Text = "0x55F187E9";
            Click(tool.RunButton);
            Wait(tool);
            Assert.Equal(expected, Rows(tool).First().Value);
            TestWait.Pump(240);
            Capture(owner, "vehicle");
            var middle = tool.ResultsScroll.TranslatePoint(new(200, 40), owner)!.Value;
            owner.MouseMove(middle, RawInputModifiers.None);
            TestWait.Pump(240);
            Capture(owner, "row-hover");
            owner.MouseMove(new(5, 300), RawInputModifiers.None);
            Click(tool.Gear);
            tool.Mode.SelectedIndex = (int)HashMode.Words;
            tool.MinWords.Text = tool.MaxWords.Text = "1";
            tool.MaxBytes.Text = "20";
            tool.Exact.IsChecked = true;
            tool.Prefixes.Text = "verus_";
            tool.Suffixes.Text = "_spec";
            tool.MaxResults.Text = "";
            Assert.True(tool.WordFields.IsVisible && tool.AffixFields.IsVisible && tool.ListsPanel.IsEnabled);
            Assert.False(tool.Generate.IsVisible || tool.CharacterFields.IsVisible);
            TestWait.Pump(240);
            Capture(owner, "word-options");
            // Apply keeps the settings and the results that were there; only Search runs them.
            string[] before = [.. Rows(tool).Select(row => row.Value)];
            Click(tool.Apply);
            Assert.False(tool.SettingsPane.IsVisible);
            Assert.True(tool.SearchTask.IsCompleted);
            Assert.Equal(before, Rows(tool).Select(row => row.Value));
            Click(tool.Gear);
            Assert.Equal("verus_", tool.Prefixes.Text);
            Click(tool.RunButton);
            Wait(tool);
            Assert.Equal(expected, Assert.Single(Rows(tool)).Value);
            Click(tool.GetVisualDescendants().OfType<ChromeToolButton>()
                .Single(b => b is { DataContext: HashResult, IconKind: "close" }));
            Assert.Empty(Rows(tool));
            Assert.False(tool.CopyAll.IsEnabled);
            Click(tool.Gear);
            tool.Mode.SelectedIndex = (int)HashMode.Characters;
            tool.Exact.IsChecked = false;
            tool.MinBytes.Text = "10";
            tool.MaxBytes.Text = "12";
            tool.MaxResults.Text = "9999999";
            tool.Prefixes.Text = tool.Suffixes.Text = "";
            Assert.True(tool.CharacterFields.IsVisible);
            Assert.False(tool.WordFields.IsVisible || tool.ListsPanel.IsEnabled);
            tool.MinBytes.Text = "13";
            Click(tool.RunButton);
            Assert.True(tool.SettingsPane.IsVisible && tool.MinBytes.Invalid);
            TestWait.Pump(240);
            Capture(owner, "invalid");
            tool.MinBytes.Text = "10";
            tool.Exclude.Text = tool.Alphabet.Text;
            Click(tool.Apply);
            Assert.True(tool.SettingsPane.IsVisible && tool.Exclude.Invalid);
            tool.Exclude.Text = "0123456789";
            TestWait.Pump(240);
            Assert.False(tool.MinBytes.Invalid);
            Assert.Empty(tool.SettingsNote.Text!);
            Capture(owner, "character-options");
            Click(tool.RunButton);
            Click(tool.Pause);
            var sameTask = tool.SearchTask;
            Assert.Equal("Resume", tool.Pause.Text);
            TestWait.Pump(200);
            Capture(owner, "paused");
            Assert.False(sameTask.IsCompleted);
            Click(tool.Pause);
            Assert.Same(sameTask, tool.SearchTask);
            Click(tool.Pause);
            Click(tool.RunButton);
            Wait(tool);
            Assert.Equal("Stopped", tool.Status.Text);
        }
        finally
        {
            tool.Close();
            owner.Close();
        }
    }

    [Fact]
    public void ListsReadHashesHoweverTheyAreWritten()
    {
        static ulong[] Read(string text, bool wide = false) => [.. HashList.Parse(text, wide).Hashes];
        Assert.Equal([0xB779A091, 0x55F187E9, 0xEA54CCD7], Read("0xB779A091\r\n55F187E9\n\nhash_EA54CCD7\n0xb779a091"));
        Assert.Equal([0xB779A091, 0x55F187E9, 0xB779A092], Read("B779A091, 0x55F187E9; 3078201490"));
        // Eight digits are one more bare hash among others, and a decimal number otherwise.
        Assert.Equal([0xB779A091, 0x13720608], Read("B779A091\n13720608"));
        Assert.Equal([0xB779A091, 13720608UL], Read("0xB779A091\n13720608"));
        Assert.Equal([0xB779A091, 0x55F187E9], Read("1) 0xB779A091 = adder\n2) 0x55F187E9 = ?"));
        Assert.Equal([0xB779A091, 0xCBD8A7B341BD9B02], Read("0xB779A091\nCBD8A7B341BD9B02"));
        Assert.Equal((1, 2), (HashList.Parse("names\n0xB779A091\nadder", false).Hashes.Count, HashList.Parse("names\n0xB779A091\nadder", false).Skipped));
        Assert.Empty(Read("hola mundo"));
    }

    [Fact]
    public async Task OneSearchNamesEveryHashUpToItsOwnLimit()
    {
        var token = TestContext.Current.CancellationToken;
        string[] names = ["adder", "ar_birds_#crow", "hi_my_name_is", "verus_lifeguard_spec"];
        try
        {
            foreach (bool wide in new[] { false, true })
            {
                var targets = names.Take(wide ? 2 : 4).ToDictionary(name => { HashSearch.TryTarget(HashSearch.HashName(name, wide), wide, out ulong hash); return hash; });
                var found = (await HashSearch.Find([.. targets.Keys, 1UL], wide, new(), "", token).ToListAsync(token)).ToLookup(hit => hit.Target, hit => hit.Name);
                foreach (var (target, name) in targets)
                {
                    Assert.Contains(name, found[target].Select(hit => hit.Value));
                    Assert.InRange(found[target].Count(), 1, HashOptions.DefaultResults);
                    Assert.All(found[target], hit => Assert.Equal(HashSearch.HashName(name, wide), HashSearch.HashName(hit.Value, wide)));
                }
                // A known name is enough for its own hash, and doesn't stop the search for the others.
                Assert.Equal("adder", Assert.Single(found[targets.Keys.First()]).Value);
            }
            var words = new HashOptions { Mode = HashMode.Words, MinWords = 2, MaxWords = 2, Dictionaries = [new("words", () => ["red", "blue", "door"])] };
            HashSearch.TryTarget(HashSearch.HashName("red_door", false), false, out ulong red);
            HashSearch.TryTarget(HashSearch.HashName("blue_door", false), false, out ulong blue);
            var pairs = await HashSearch.Find([red, blue], false, words, "", token).ToListAsync(token);
            Assert.Equal([(blue, "blue_door"), (red, "red_door")], pairs.Select(hit => (hit.Target, hit.Name.Value)).OrderBy(hit => hit.Value));
        }
        catch (PlatformNotSupportedException error)
        {
            Assert.Skip(error.Message);
        }
    }

    [AvaloniaFact]
    public void PastedHashesBecomeAListInTheSameTable()
    {
        TestGpu.Device();
        var owner = new MainWindow { Width = 990, Height = 620 };
        new ExplorerSession().Attach(owner);
        owner.Show();
        TestWait.Settle();
        var tool = new HashColliderDialog();
        tool.Open(owner, "");
        void Paste(string text)
        {
            Clipboard.SetTextAsync(text);
            tool.Entry.Paste();
            TestWait.Settle();
        }
        ChromeToolButton Button(object row, string name) => tool.Batch.GetVisualDescendants().OfType<ChromeToolButton>()
            .Single(b => b.DataContext == row && Avalonia.Automation.AutomationProperties.GetName(b)!.StartsWith(name));
        try
        {
            // One at a time: + starts the list, Enter goes on with it, and an empty field searches.
            Assert.True(tool.ListHint.IsVisible);
            Assert.False(tool.AddHash.IsEnabled);
            tool.Entry.Text = "not a hash";
            Assert.False(tool.AddHash.IsEnabled);
            tool.Entry.Text = "B779A091";
            TestWait.Pump(240);
            Capture(owner, "add-first");
            Click(tool.AddHash);
            Assert.Equal("1 hash", tool.Count.Text);
            void Enter()
            {
                tool.Entry.Focus();
                owner.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                TestWait.Settle();
            }
            tool.Entry.Text = "13FC6E08";
            Enter();
            Assert.Equal("2 hashes", tool.Count.Text);
            Assert.True(tool.SearchTask.IsCompleted);
            Assert.Empty(tool.Entry.Text!);
            Enter();
            Wait(tool);
            Assert.Equal(["adder", "ar_birds_#crow"], tool.Batch.Entries.Select(entry => entry.Name));
            Click(tool.ClearBatch);
            TestWait.Settle();

            // One hash is a search like any other.
            Paste("0xB779A091\n");
            Assert.Equal("0xB779A091", tool.Entry.Text);
            Assert.False(tool.Batch.IsVisible);
            // More make a list, after the one already there.
            tool.Entry.CaretIndex = tool.Entry.Text!.Length;
            Paste("0x55F187E9\nEA54CCD7\nnothing here\n13FC6E08\nhash_F810CDD3");
            Assert.True(tool.Batch.IsVisible);
            Assert.False(tool.Single.IsVisible);
            Assert.Empty(tool.Entry.Text!);
            Assert.Equal(["0xB779A091", "0x55F187E9", "0xEA54CCD7", "0x13FC6E08", "0xF810CDD3"], tool.Batch.Entries.Select(entry => entry.Hash));
            Assert.Equal("5 hashes", tool.Count.Text);
            Assert.Equal("1 line had no hash", tool.Status.Text);
            Assert.False(tool.CopyAll.IsEnabled);
            TestWait.Pump(240);
            Capture(owner, "list-pasted");
            Paste("0x55F187E9 0xCBD8A7B341BD9B02");
            Assert.Equal(6, tool.Batch.Entries.Count);

            Click(tool.RunButton);
            Wait(tool);
            var entries = tool.Batch.Entries;
            Assert.Equal(["adder", "verus_lifeguard_spec", "ar_birds_#song_sparrow", "ar_birds_#crow", "hi_my_name_is"], entries.Take(5).Select(entry => entry.Name));
            Assert.Equal("Needs Murmur64", entries[5].Note);
            Assert.Equal("5 of 6 found", tool.Count.Text);
            Assert.All(entries, entry => Assert.InRange(entry.Names.Count, 0, HashOptions.DefaultResults));
            var second = entries[1];
            Assert.True(second.HasMore);
            int rows = tool.Batch.Rows.ItemCount;
            Click(Button(second, "Other names"));
            TestWait.Settle();
            Assert.Equal(rows + second.Names.Count - 1, tool.Batch.Rows.ItemCount);
            TestWait.Pump(240);
            Capture(owner, "list-found");
            Click(Button(second, "Copy"));
            Assert.Equal("verus_lifeguard_spec", Clipboard.Text);
            Click(tool.CopyAll);
            Assert.Equal(string.Join(Environment.NewLine, entries.Take(5).Select(entry => $"{entry.Hash} = {entry.Name}")), Clipboard.Text);
            Assert.StartsWith("0xB779A091 = adder", Clipboard.Text);

            // Alternatives can be discarded, and a hash goes with the names open under it.
            var other = tool.Batch.Rows.Items.OfType<HashAlternative>().First();
            Click(Button(other, "Discard"));
            Assert.DoesNotContain(other.Result, second.Names);
            Click(Button(second, "Remove"));
            Assert.Equal(5, tool.Batch.Rows.ItemCount);
            tool.Algorithm.SelectedIndex = 1;
            Assert.Equal(5, tool.Batch.Entries.Count);
            Assert.DoesNotContain(tool.Batch.Entries, entry => entry.Found);
            Click(tool.ClearBatch);
            TestWait.Settle();
            Assert.True(tool.Single.IsVisible);
            Assert.Equal("0 results", tool.Count.Text);
            // Typed in a row, they are a list too.
            tool.Algorithm.SelectedIndex = 0;
            tool.Entry.Text = "B779A091 3B9F21C4";
            tool.Mode.SelectedIndex = 0;
            Click(tool.RunButton);
            Wait(tool);
            Assert.Equal("adder", tool.Batch.Entries[0].Name);
            Assert.Equal(2, tool.Batch.Entries.Count);
        }
        finally
        {
            tool.Close();
            owner.Close();
        }
    }

    [Fact]
    public async Task ExcludedCharactersStayOutOfEveryMode()
    {
        var token = TestContext.Current.CancellationToken;
        async Task<string[]> Find(string name, HashOptions options) =>
            [.. (await HashSearch.Run(HashSearch.HashName(name, false, options.CaseSensitive), false, options, "", token).ToListAsync(token)).Select(hit => hit.Value)];
        try
        {
            // Known, inferred and combined names. A name cut into parts still lends the parts that are allowed.
            var automatic = new HashOptions { Dictionaries = [new("names", () => ["wheel_02", "red2_door", "blue_lamp"])] };
            Assert.Equal(["wheel_02"], await Find("wheel_02", automatic));
            Assert.Empty(await Find("wheel_02", automatic with { Exclude = "2" }));
            Assert.Equal(["wheel_03"], await Find("wheel_03", automatic));
            Assert.Empty(await Find("wheel_03", automatic with { Exclude = "3" }));
            Assert.Contains("blue_door", await Find("blue_door", automatic with { Exclude = "0123456789#" }));
            Assert.Empty(await Find("blue_door", automatic with { Exclude = "_" }));
            // What is left out doesn't use up the limit.
            var many = await Find("hi_my_name_is", new HashOptions(MaxResults: 100) { Exclude = "#.-0123456789" });
            Assert.Equal(100, many.Length);
            Assert.DoesNotContain(many, name => name.AsSpan().IndexOfAny("#.-0123456789") >= 0);

            // Typed affixes and separators are kept.
            var words = new HashOptions
            {
                Mode = HashMode.Words, MinWords = 2, MaxWords = 2, Prefixes = "x_", Exclude = "_Z",
                Dictionaries = [new("words", () => ["red", "door", "zinc", "big_door"])]
            };
            Assert.Equal(["x_red_door"], await Find("x_red_door", words));
            Assert.Empty(await Find("x_red_zinc", words));
            Assert.Equal(["x_red_zinc"], await Find("x_red_zinc", words with { CaseSensitive = true }));
            Assert.Empty(await Find("x_red_big_door", words));

            var letters = new HashOptions { Mode = HashMode.Characters, Alphabet = "abc", MinBytes = 5, MaxBytes = 5 };
            Assert.Equal(["abcab"], await Find("abcab", letters));
            Assert.Empty(await Find("abcab", letters with { Exclude = "C" }));
        }
        catch (PlatformNotSupportedException error)
        {
            Assert.Skip(error.Message);
        }
    }

    [Fact]
    public async Task NoPrefixWaitsForAnotherToBeExhausted()
    {
        var token = TestContext.Current.CancellationToken;
        // Up to 64 characters, so a search that took the prefixes in turn would never leave the first.
        var letters = new HashOptions(MaxResults: int.MaxValue)
        {
            Mode = HashMode.Characters, Prefixes = "veh_, prop_", Suffixes = "_a, _b", Alphabet = "abc"
        };
        var words = letters with
        {
            Mode = HashMode.Words, Separators = "", MinWords = 1, MaxWords = 64,
            Dictionaries = [new("letters", () => ["a", "b", "c"])]
        };
        try
        {
            foreach (bool wide in new[] { false, true })
            foreach (var options in new[] { letters, words })
            {
                string hash = HashSearch.HashName("prop_cab_b", wide);
                var hit = await HashSearch.Run(hash, wide, options, "", token).FirstAsync(name => name.Value == "prop_cab_b", token);
                Assert.Equal(options.Mode == HashMode.Words ? "Combined" : "Collision", hit.Source);
            }
            Assert.Equal(64, HashSearchPlan.Queries([1UL], words with { MaxBytes = 70 }, false, token).Count());
        }
        catch (PlatformNotSupportedException error)
        {
            Assert.Skip(error.Message);
        }
    }

    [Fact]
    public async Task WordsAreTriedInEveryCaseAskedForAndAffixesCanBeLeftOut()
    {
        var token = TestContext.Current.CancellationToken;
        var options = new HashOptions(MaxResults: int.MaxValue)
        {
            Mode = HashMode.Words, CaseSensitive = true, Separators = "", MinWords = 1, MaxWords = 3, Prefixes = "f", Suffixes = "_s",
            PrefixOptional = true, SuffixOptional = true, Dictionaries = [new("words", () => ["handling", "subData"])],
            FirstWord = WordCases.Lower | WordCases.First | WordCases.Upper, NextWords = WordCases.First
        };
        string[] found = ["fhandling", "fHandling", "fHANDLING", "handling", "Handling_s", "fHandlingSubData", "subdataHandlingSubData_s"];
        // The first word isn't tried as written, nor the next ones in lower case.
        string[] missed = ["fsubData", "fHandlingsubData", "fhandlinghandling", "fHandlingHANDLING"];
        async Task<HashSet<string>> Find(bool wide, HashOptions settings)
        {
            ulong[] targets = [.. found.Concat(missed).Select(name => Convert.ToUInt64(HashSearch.HashName(name, wide, settings.CaseSensitive), 16))];
            return [.. (await HashSearch.Find(targets, wide, settings, "", token).ToListAsync(token)).Select(hit => hit.Name.Value)];
        }
        try
        {
            foreach (bool wide in new[] { false, true })
            {
                var names = await Find(wide, options);
                Assert.Superset(found.ToHashSet(), names);
                Assert.DoesNotContain(names, missed.Contains);
                names = await Find(wide, options with { FirstWord = WordCases.AsIs, NextWords = WordCases.AsIs });
                Assert.Superset(new HashSet<string> { "fsubData", "handling" }, names);
                Assert.DoesNotContain("fHandling", names);
                // Without matching case, the choice of cases changes nothing.
                Assert.Contains("fhandlingsubdata", await Find(wide, options with { CaseSensitive = false, FirstWord = WordCases.None }));
                Assert.DoesNotContain("handling", await Find(wide, options with { PrefixOptional = false }));
            }
            // What is excluded is judged as each word ends up written.
            Assert.DoesNotContain("fHandling", await Find(false, options with { Exclude = "H" }));
            Assert.Contains("fhandling", await Find(false, options with { Exclude = "H" }));
        }
        catch (PlatformNotSupportedException error)
        {
            Assert.Skip(error.Message);
        }
    }

    [AvaloniaFact]
    public void ChoosingAWordCaseMatchesCaseAndEachWordNeedsOne()
    {
        var owner = new Window { Width = 1100, Height = 720 };
        owner.Show();
        var tool = new HashColliderDialog();
        try
        {
            tool.Open(owner, "");
            Click(tool.Gear);
            tool.Mode.SelectedIndex = (int)HashMode.Characters;
            Assert.False(tool.CaseFields.IsVisible);
            Assert.True(tool.PrefixOptional.IsEffectivelyVisible);
            tool.Mode.SelectedIndex = (int)HashMode.Words;
            Assert.True(tool.CaseFields.IsVisible && tool.FirstWordAsIs.IsChecked == true && tool.NextWordsAsIs.IsChecked == true);
            tool.FirstWordUpper.IsChecked = true;
            Assert.True(tool.MatchCase.IsChecked);
            // Off, there is no case to choose, so what was chosen goes.
            tool.MatchCase.IsChecked = false;
            Assert.True(tool.FirstWordAsIs.IsChecked == true && tool.FirstWordUpper.IsChecked == false);
            Assert.False(tool.MatchCase.IsChecked);
            // On by itself, words are matched as written.
            tool.MatchCase.IsChecked = true;
            Assert.True(tool.FirstWordAsIs.IsChecked == true && tool.NextWordsAsIs.IsChecked == true);

            tool.NextWordsAsIs.IsChecked = false;
            Click(tool.Apply);
            Assert.True(tool.SettingsPane.IsVisible);
            Assert.Equal("Select at least one case for the next words.", tool.SettingsNote.Text);
            // One word has no next ones to choose a case for.
            tool.MaxWords.Text = "1";
            Click(tool.Apply);
            Assert.False(tool.SettingsPane.IsVisible);

            Click(tool.Gear);
            tool.MaxWords.Text = "2";
            tool.NextWordsFirst.IsChecked = tool.FirstWordUpper.IsChecked = tool.SuffixOptional.IsChecked = true;
            Assert.Empty(tool.SettingsNote.Text!);
            Click(tool.Apply);
            Click(tool.Gear);
            Assert.True(tool.FirstWordAsIs.IsChecked == true && tool.FirstWordUpper.IsChecked == true && tool.NextWordsFirst.IsChecked == true);
            Assert.False(tool.NextWordsAsIs.IsChecked == true || tool.FirstWordLower.IsChecked == true || tool.PrefixOptional.IsChecked == true);
            Assert.True(tool.SuffixOptional.IsChecked);
            // The last row stays clear of the buttons under it.
            TestWait.Pump(240);
            double bottom = tool.SuffixOptional.TranslatePoint(new(0, tool.SuffixOptional.Bounds.Height), owner)!.Value.Y;
            Assert.True(bottom <= tool.Defaults.TranslatePoint(default, owner)!.Value.Y, $"{bottom}");
            Assert.Equal(tool.OptionsScroll.Viewport.Height, tool.OptionsScroll.Extent.Height);
            // In the smallest window they scroll instead of running under the buttons.
            (owner.Width, owner.Height) = (940, 580);
            TestWait.Pump(240);
            Assert.True(tool.OptionsScroll.Extent.Height > tool.OptionsScroll.Viewport.Height);
            Click(tool.Defaults);
            Assert.False(tool.MatchCase.IsChecked == true || tool.SuffixOptional.IsChecked == true);
        }
        finally
        {
            tool.Close();
            owner.Close();
        }
    }

    [Fact]
    public async Task WordRangesUseEveryEnabledWordAndEverySeparatorPosition()
    {
        var token = TestContext.Current.CancellationToken;
        var words = new HashOptions(MaxResults: int.MaxValue)
        {
            Mode = HashMode.Words, Prefixes = "xx_,veh_", Suffixes = "_diff,_spec", Separators = "_,-",
            AlsoJoined = true, CaseSensitive = true, MinWords = 3, MaxWords = 3,
            Dictionaries = [new("a", () => ["My", "Vehicle"]), new("b", () => ["Part"])]
        };
        try
        {
            foreach (bool wide in new[] { false, true })
            foreach (string name in new[] { "veh_My-Vehicle_Part_spec", "veh_MyVehicle-Part_spec" })
            {
                var hash = HashSearch.HashName(name, wide, true);
                var hits = await HashSearch.Run(hash, wide, words, "", token).ToListAsync(token);
                Assert.Equal(name, Assert.Single(hits).Value);
                Assert.Empty(await HashSearch.Run(hash, wide, words with { CaseSensitive = false }, "", token).ToListAsync(token));
            }
            var alphabet = new HashOptions(MaxResults: 10)
            {
                Mode = HashMode.Words, Separators = "_,-", AlsoJoined = true, MinWords = 10, MaxWords = 10, MinBytes = 10, MaxBytes = 10,
                Dictionaries = [new("letters", () => ["a","b"])]
            };
            string target = HashSearch.HashName("abbbaabbba", false);
            Assert.Equal(string.Concat(Enumerable.Repeat("?w", 10)), Assert.Single(HashSearchPlan.Queries([1UL], alphabet, false, token)).Mask);
            Assert.Equal("abbbaabbba", Assert.Single(await HashSearch.Run(target, false, alphabet, "", token).ToListAsync(token)).Value);
            var chars = alphabet with { Mode = HashMode.Characters, Alphabet = "ab" };
            Assert.Equal("abbbaabbba", Assert.Single(await HashSearch.Run(target, false, chars, "", token).ToListAsync(token)).Value);
            var automatic = alphabet with { Mode = HashMode.Automatic };
            Assert.Equal("abbbaabbba", Assert.Single(await HashSearch.Run(target, false, automatic, "", token).ToListAsync(token)).Value);
            var longList = new HashOptions
            {
                Mode = HashMode.Words, MinWords = 2, MaxWords = 2, Prefixes = "verus_",
                Dictionaries = [new("large", () => Enumerable.Range(0, 70000).Select(i => $"item{i}").Append("lifeguard")), new("textures", () => ["spec"])]
            };
            var names = await HashSearch.Run("55F187E9", false, longList, "", token).ToListAsync(token);
            Assert.Contains(new HashResult("verus_lifeguard_spec", "Combined"), names);
        }
        catch (PlatformNotSupportedException error)
        {
            Assert.Skip(error.Message);
        }
    }

    [Fact]
    public void JapaneseContainsOnlyRomanizedWords()
    {
        var japanese = HashSearch.BuiltIns().Single(list => list.Name == "Japanese");
        var words = japanese.Words().ToArray();
        Assert.All(words, word => Assert.True(word.All(char.IsAsciiLetterLower), word));
        Assert.Equal(words.Length, words.Distinct().Count());
        foreach (var expected in new[] { "arigatou", "arigato", "tokyo", "toukyou", "konnichiwa", "nihon", "geemu" })
            Assert.Contains(expected, words);
    }

    [Fact]
    public async Task SearchesEnabledLanguagesWithUtf8AndCombinesAcrossLists()
    {
        var token = TestContext.Current.CancellationToken;
        var options = new HashOptions();
        try
        {
            foreach (var (name, source) in new[]
            {
                ("città", "Italian"), ("coração", "Portuguese"), ("año", "Spanish"), ("canción", "Spanish"),
                ("toukyou", "Japanese"), ("arigatou", "Japanese"), ("geemu", "Japanese")
            })
            foreach (bool wide in new[] { false, true })
            {
                var hits = await HashSearch.Run(HashSearch.HashName(name, wide), wide, options, "", token).ToListAsync(token);
                Assert.Contains(new HashResult(name, source), hits);
            }
            foreach (string name in new[] { "hola_mundo", "olá_mundo", "ciao_mondo", "toukyougeemu" })
            {
                var hits = await HashSearch.Run(HashSearch.HashName(name, false), false, options, "", token).ToListAsync(token);
                Assert.Contains(new HashResult(name, "Combined"), hits);
            }
        }
        catch (PlatformNotSupportedException error)
        {
            Assert.Skip(error.Message);
        }
    }

    [Fact]
    public async Task InstalledListsWorkWithNoGameOrCustomFile()
    {
        var token = TestContext.Current.CancellationToken;
        var options = new HashOptions();
        foreach (var (name, source, wide) in new[]
        {
            ("adder", "Vehicle textures", false),
            ("hello", "Common words", true),
            ("skel_l_forearm", "Technical terms", false),
            ("finitialdriveforce", "Technical terms", false),
            ("diffusesampler", "Shader names", false),
            ("water_riverwithfoam_highlod", "Shader names", true)
        })
        {
            string target = HashSearch.HashName(name, wide);
            try
            {
                var hits = await HashSearch.Run(target, wide, options, "", token).ToListAsync(token);
                Assert.Contains(new HashResult(name, source), hits);
            }
            catch (PlatformNotSupportedException error)
            {
                Assert.Skip(error.Message);
            }
        }
    }

    [Fact]
    public async Task ReadsAnExistingIndexWithoutOpeningTheGame()
    {
        SaveArchive(Path.Combine(Work, "example.rpf"), ("example.ydr", "test"));
        await SearchIndex.ForGame(Work, null).Refresh();
        SearchIndex.ForgetAll();
        Assert.Contains(SearchIndex.KnownGroups(Work).SelectMany(group => group.Files), f => f.Name == "example.ydr");
    }

    private static void Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        TestWait.Settle();
    }

    private static void Wait(HashColliderDialog tool)
    {
        TestWait.Until(() => tool.SearchTask.IsCompleted, "hash results", 15000);
        TestWait.Settle();
    }

    private static HashResult[] Rows(HashColliderDialog tool) => [.. tool.Results.Items.OfType<HashResult>()];

    private static HashDictionary[] Lists(HashColliderDialog tool) => [.. tool.DictionaryList.Items.OfType<HashDictionary>()];

    private static void Capture(Window tool, string name)
    {
        if (Environment.GetEnvironmentVariable("HH_HASH_SHOT") is { } path)
        {
            using var frame = tool.CaptureRenderedFrame();
            frame?.Save(Path.Combine(path, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }
    }
}
