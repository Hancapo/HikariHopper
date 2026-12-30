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
            Assert.True(first.Entry.IsReadOnly);
            Assert.Equal("ADDER", first.Entry.Text);
            Assert.Single(owner.GetVisualDescendants().OfType<ModalOverlay>());
            Click(first.Gear);
            Assert.True(first.SearchPane.IsVisible);
            Assert.False(first.Entry.IsReadOnly);
            Assert.Equal("0xB779A091", Assert.Single(Rows(first)).Value);
            var row = first.GetVisualDescendants().OfType<Button>().Single(b => b.DataContext is HashResult);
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
            Assert.Equal(["Shader names", "Technical terms", "Ambient audio", "Common words", "English",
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
            tool.MaxResults.Text = "501";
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
            Click(tool.Apply);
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
            Click(tool.Apply);
            Wait(tool);
            Assert.Equal(new HashResult("adder", "English"), Assert.Single(Rows(tool)));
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
            Click(tool.Apply);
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
            Assert.Equal(new HashResult("adder", "English"), withKnownName[0]);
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
            ("adder", "English", false),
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
