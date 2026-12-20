using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using FiveFury;
using CommonFury.Textures;
using FiveFury.Textures;
using HikariHopper.Textures;
using Avalonia.VisualTree;
using HikariHopper.Tests.Textures;
using HikariHopper.Views;
using HikariHopper.Views.Controls;

namespace HikariHopper.Tests;

/// <summary>Behaviour of the texture editor (once TextureDictionaryWindow.qml) and its parts.</summary>
public sealed class TextureWindowTests
{
    // The search and preview toolbars line up below the 30px title bar and 26px menu.
    private const double RailTop = 94, RowHeight = 62, ViewportLeft = 341, ViewportTop = RailTop;

    private static TextureWindowHarness Opened(params Texture[] textures)
    {
        var harness = new TextureWindowHarness();
        TextureSet set = TextureSet.Gta5(textures.Length > 0 ? textures : [TextureTestKit.Red("one"), TextureTestKit.Red("two"), TextureTestKit.Red("three")],
            GameTarget.Legacy);
        return harness.Open("test.ytd", TextureTestKit.Bytes(set), "");
    }

    private static Texture Solid(string name, int width, int height) => TextureTestKit.Bgra(name, width, height, [40, 80, 160, 255]);

    private static Point Row(int index) => new(150, RailTop + index * RowHeight + 20);

    [AvaloniaFact]
    public void TheEditorFillsItsWindowAsAModalAndNamesItsDocument()
    {
        TextureWindowHarness harness = Opened();
        TextureEditor editor = harness.Window;
        Assert.True(editor.IsOpen);
        // A modal over the blurred window, everything but a 24px margin.
        Assert.Same(harness.Host, TopLevel.GetTopLevel(editor));
        Assert.Equal(new Size(TextureWindowHarness.EditorWidth, TextureWindowHarness.EditorHeight), editor.Bounds.Size);
        Assert.Equal(ModalOverlay.BlurRadius, Assert.IsAssignableFrom<IBlurEffect>(harness.Backdrop.Effect).Radius, 1);
        // Its header names the document and its state, beside the icon the explorer gives the file.
        Assert.Equal("test.ytd", editor.Title);
        Assert.Equal(editor.Title, editor.TitleText.Text);
        Assert.Equal(("book-image", "asset"), editor.TitleGlyph.Resolved);
        Assert.True(harness.ViewModel.RenameSelected("renamed"));
        harness.Settle();
        Assert.Equal("test.ytd *", editor.Title);
        harness.ViewModel.SetSourceForTesting("model.ydr", "");
        Assert.Equal("model.ydr *", editor.Title);
        Assert.Equal(("box", "asset"), editor.TitleGlyph.Resolved);
    }

    [AvaloniaFact]
    public void TheCloseMarkAndEscapeCloseTheEditorThroughTheViewModel()
    {
        TextureWindowHarness harness = Opened();
        harness.Window.CloseMark.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        harness.Settle();
        Assert.False(harness.Window.IsOpen);
        Assert.False(harness.ViewModel.HasDocument);

        // Esc asks too, so a modified document still gets its question.
        harness.Open("again.ytd", TextureTestKit.Bytes(TextureSet.Gta5([TextureTestKit.Red("again")], GameTarget.Legacy)));
        Assert.True(harness.ViewModel.RenameSelected("renamed"));
        harness.Key(Key.Escape);
        harness.Settle();
        Assert.True(harness.Window.IsOpen);
        Assert.True(Assert.IsType<TextureUnsavedChangesDialog>(harness.Window.UnsavedDialog).IsOpen);
    }

    [AvaloniaFact]
    public void ClosingAnUnmodifiedDocumentHidesTheWindow()
    {
        TextureWindowHarness harness = Opened();
        harness.Key(Key.W, RawInputModifiers.Control);
        harness.Settle();
        Assert.False(harness.Window.IsOpen);
        Assert.True(harness.Window.CloseApproved);
        Assert.False(harness.ViewModel.HasDocument);
    }

    [AvaloniaFact]
    public void ClosingAModifiedDocumentAsksAndCancelKeepsIt()
    {
        TextureWindowHarness harness = Opened();
        Assert.True(harness.ViewModel.RenameSelected("renamed"));
        harness.Settle();
        harness.Window.Close();
        harness.Settle();
        TextureUnsavedChangesDialog dialog = Assert.IsType<TextureUnsavedChangesDialog>(harness.Window.UnsavedDialog);
        Assert.True(dialog.IsOpen);
        Assert.Equal(470, dialog.Bounds.Width);
        // In the sheets' card: their header and footer.
        Assert.Equal(Ui.Theme.SheetHeaderHeight + 126 + Ui.Theme.DialogFooterHeight, dialog.Bounds.Height);
        harness.Key(Key.Escape);
        harness.Settle();
        Assert.False(dialog.IsOpen);
        Assert.True(harness.Window.IsOpen);
        Assert.Null(harness.ViewModel.PendingChange);
    }

    [AvaloniaFact]
    public void DontSaveDiscardsAndHides()
    {
        TextureWindowHarness harness = Opened();
        Assert.True(harness.ViewModel.RenameSelected("renamed"));
        harness.Window.Close();
        harness.Settle();
        harness.Window.UnsavedDialog!.FindControl<ChromeToolButton>("DiscardButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        harness.Settle();
        Assert.False(harness.Window.IsOpen);
        Assert.False(harness.ViewModel.HasDocument);
    }

    [AvaloniaFact]
    public void ShortcutsOpenDialogsAndAreBlockedWhileOneIsOpen()
    {
        TextureWindowHarness harness = Opened();
        harness.Key(Key.F2);
        Assert.IsType<TextureRenameDialog>(harness.Window.ToolDialog);
        harness.Key(Key.Delete);
        Assert.IsType<TextureRenameDialog>(harness.Window.ToolDialog);
        harness.Key(Key.Escape);
        harness.Settle();
        Assert.Null(harness.Window.ToolDialog);
        harness.Key(Key.Delete);
        var remove = Assert.IsType<TextureRemoveDialog>(harness.Window.ToolDialog);
        harness.Settle();
        // Removing wears the error colour, as the explorer's Delete does; the other tools' apply is the green one.
        Assert.True(remove.ApplyButton!.Destructive);
        Assert.False(remove.ApplyButton.Primary);
        harness.Key(Key.Escape);
        harness.Settle();
        var rename = (TextureRenameDialog)harness.Window.OpenToolDialog(TextureTool.Rename);
        harness.Settle();
        Assert.True(rename.ApplyButton!.Primary);
        Assert.False(rename.ApplyButton.Destructive);
        // Its field is as tall as the dropdowns of the other tools.
        Assert.Equal(28, rename.NameField.Bounds.Height);
    }

    [AvaloniaFact]
    public void ShortcutsFollowTheirEnabledConditions()
    {
        TextureWindowHarness harness = Opened();
        harness.ViewModel.SelectAllTextures();
        harness.Settle();
        Assert.False(harness.Window.RunShortcut(Key.F2, KeyModifiers.None));
        Assert.True(harness.Window.RunShortcut(Key.Delete, KeyModifiers.None));
        harness.Window.ToolDialog!.Close();
        harness.Settle();
        Assert.False(harness.Window.RunShortcut(Key.Z, KeyModifiers.Control));
        Assert.False(harness.Window.RunShortcut(Key.V, KeyModifiers.Control));
        Assert.False(harness.Window.RunShortcut(Key.F, KeyModifiers.Shift));
        Assert.True(harness.Window.RunShortcut(Key.F, KeyModifiers.None));
        Assert.True(harness.Window.RunShortcut(Key.D1, KeyModifiers.None));
        Assert.False(harness.Viewport.FitMode);
    }

    [AvaloniaFact]
    public void RailClicksSelectWithControlAndShift()
    {
        TextureWindowHarness harness = Opened(Solid("a", 4, 4), Solid("b", 4, 4), Solid("c", 4, 4), Solid("d", 4, 4));
        harness.Click(Row(1).X, Row(1).Y);
        Assert.Equal([1], TextureTestKit.Selected(harness.ViewModel));
        harness.Click(Row(3).X, Row(3).Y, modifiers: RawInputModifiers.Control);
        Assert.Equal([1, 3], TextureTestKit.Selected(harness.ViewModel));
        harness.Click(Row(0).X, Row(0).Y, modifiers: RawInputModifiers.Shift);
        Assert.Equal([0, 1, 2, 3], TextureTestKit.Selected(harness.ViewModel).Order());
        Assert.True(harness.Window.Rail.SelectionList.IsKeyboardFocusWithin);
    }

    [AvaloniaFact]
    public void RailKeysMoveAndExtendTheSelection()
    {
        TextureWindowHarness harness = Opened(Solid("a", 4, 4), Solid("b", 4, 4), Solid("c", 4, 4), Solid("d", 4, 4));
        harness.Click(Row(0).X, Row(0).Y);
        harness.Key(Key.Down);
        Assert.Equal(1, harness.ViewModel.SelectedIndex);
        harness.Key(Key.Down, RawInputModifiers.Shift);
        Assert.Equal([1, 2], TextureTestKit.Selected(harness.ViewModel).Order());
        harness.Key(Key.End);
        Assert.Equal(3, harness.ViewModel.SelectedIndex);
        harness.Key(Key.Down);
        Assert.Equal(3, harness.ViewModel.SelectedIndex);
        harness.Key(Key.Home);
        Assert.Equal(0, harness.ViewModel.SelectedIndex);
        harness.Key(Key.A, RawInputModifiers.Control);
        Assert.Equal(4, harness.ViewModel.SelectedCount);
    }

    [AvaloniaFact]
    public void TextureFiltersUpdateLiveAndClearWithoutChangingSearchOrSort()
    {
        TextureWindowHarness harness = Opened(Solid("rock", 8, 8), Solid("rock_large", 32, 16), Solid("water", 8, 8));
        var model = harness.ViewModel;
        var rail = harness.Window.Rail;
        var status = harness.Window.StatusBar;
        TextureFiltersDialog OpenFilters()
        {
            var point = rail.FiltersButton.TranslatePoint(default, harness.Window)!.Value;
            harness.Click(point.X + 13, point.Y + 13);
            return Assert.IsType<TextureFiltersDialog>(harness.Window.ToolDialog);
        }

        model.TextureSearch = "rock";
        model.SortTextures(ViewModels.TextureSort.FileSize);
        harness.Settle();
        var dialog = OpenFilters();
        Assert.Equal("2 of 3 textures", dialog.MatchCount.Text);
        Assert.False(dialog.ClearFilters.IsEnabled);
        Assert.DoesNotContain(dialog.GetVisualDescendants().OfType<ChromeToolButton>(),
            b => b.IsEffectivelyVisible && b.Text is "Apply" or "Cancel");
        Assert.Equal(3, dialog.ResolutionCombo.ItemCount);
        dialog.ResolutionCombo.IsDropDownOpen = true;
        harness.Settle();
        Assert.Equal(["2", "1", "1"], dialog.ResolutionCombo.GetRealizedContainers().OfType<FlatComboBoxItem>().Select(row => row.Note));
        dialog.ResolutionCombo.IsDropDownOpen = false;
        dialog.ResolutionCombo.SelectedIndex = 1;
        Assert.Equal("1 of 3 textures", dialog.MatchCount.Text);
        Assert.Equal(1, rail.SelectionList.ItemCount);
        dialog.MipSwitch.Pick(1);
        harness.Key(Key.Escape);
        harness.Settle();
        Assert.Null(harness.Window.ToolDialog);
        Assert.Equal("rock", Assert.Single(model.VisibleTextures).Name);
        Assert.Equal("1 of 3 textures", status.ResultCount.Text);
        Assert.Equal(RailTop, rail.SelectionList.TranslatePoint(default, harness.Window)!.Value.Y);
        Assert.True(rail.FiltersButton.Sunken);
        Assert.True(status.SortStatus.IsVisible);
        dialog = OpenFilters();
        Assert.Equal(1, dialog.MipSwitch.SelectedIndex);
        Assert.Equal(1, dialog.ResolutionCombo.SelectedIndex);
        var clear = dialog.ClearFilters.TranslatePoint(default, harness.Window)!.Value;
        harness.Click(clear.X + 20, clear.Y + 12);
        Assert.True(dialog.IsOpen);
        Assert.False(dialog.ClearFilters.IsEnabled);
        Assert.Equal(0, dialog.MipSwitch.SelectedIndex);
        Assert.Equal(0, dialog.ResolutionCombo.SelectedIndex);
        Assert.Equal("2 of 3 textures", dialog.MatchCount.Text);
        var close = dialog.GetVisualDescendants().OfType<ChromeToolButton>().Single(b => b.Name == "PART_CloseMark");
        var mark = close.TranslatePoint(default, harness.Window)!.Value;
        harness.Click(mark.X + 13, mark.Y + 13);
        Assert.Null(harness.Window.ToolDialog);
        Assert.False(rail.FiltersButton.Sunken);
        Assert.Equal("rock", model.TextureSearch);
        Assert.Equal(["rock_large", "rock"], model.VisibleTextures.Select(t => t.Name));
        Assert.False(model.Modified);
    }

    [AvaloniaFact]
    public void ModifiedOnlyFiltersUnsavedRowsAndUpdatesOnSaveAndUndo()
    {
        var harness = Opened(Solid("rock", 8, 8), Solid("water", 8, 8));
        var model = harness.ViewModel;
        var rail = harness.Window.Rail;
        IEnumerable<Border> Dots() => rail.GetVisualDescendants().OfType<Border>()
            .Where(dot => dot.Classes.Contains("modified") && dot.IsEffectivelyVisible);
        Assert.Empty(Dots());
        Assert.True(model.RenameSelected("rock_detail"));
        harness.Settle();
        Assert.Equal(Ui.Theme.BrassOnSelection, Assert.Single(Dots()).Background);
        model.SelectTexture(1);
        harness.Settle();
        Assert.Equal(Ui.Theme.Brass, Assert.Single(Dots()).Background);

        var dialog = (TextureFiltersDialog)harness.Window.OpenToolDialog(TextureTool.Filters);
        dialog.ChangesSwitch.Pick(1);
        Assert.Equal("1 of 2 textures", dialog.MatchCount.Text);
        Assert.Equal("rock_detail", Assert.Single(model.VisibleTextures).Name);
        dialog.Close();
        model.TextureSearch = "missing";
        Assert.Empty(model.VisibleTextures);
        model.TextureSearch = "";
        model.SaveCompleted(model.Generation, "test.ytd", null);
        harness.Settle();
        Assert.Empty(Dots());
        Assert.Empty(model.VisibleTextures);
        Assert.Equal("No modified textures", rail.NoResultsTitle.Text);
        Assert.True(model.Undo());
        harness.Settle();
        Assert.Single(Dots());
        Assert.Single(model.VisibleTextures);
        dialog = (TextureFiltersDialog)harness.Window.OpenToolDialog(TextureTool.Filters);
        Assert.Equal(1, dialog.ChangesSwitch.SelectedIndex);
        dialog.ClearFilters.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(0, dialog.ChangesSwitch.SelectedIndex);
        Assert.Equal("2 of 2 textures", dialog.MatchCount.Text);
    }

    [AvaloniaFact]
    public void ClearingFiltersDuringAnAlphaScanKeepsTheNameSearch()
    {
        var harness = Opened(Solid("rock", 8, 8), Solid("water", 8, 8));
        var model = harness.ViewModel;
        model.TextureSearch = "rock";
        var dialog = (TextureFiltersDialog)harness.Window.OpenToolDialog(TextureTool.Filters);
        dialog.AlphaSwitch.Pick(2);
        Assert.True(model.ReadingAlpha);
        dialog.ClearFilters.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.False(model.ReadingAlpha);
        harness.Settle();
        Assert.Equal("rock", Assert.Single(model.VisibleTextures).Name);
        Assert.Equal("1 of 2 textures", dialog.MatchCount.Text);
        Assert.Equal(0, dialog.AlphaSwitch.SelectedIndex);
    }

    [AvaloniaFact]
    public void AlphaFiltersReadAllMipLevelsAndRespectTheSelectedFormat()
    {
        byte[] pixels = TextureTestKit.Repeat([1, 2, 3, 255], 8 * 8 + 4 * 4);
        pixels[^1] = 0;
        Texture lowerAlpha = new("lower", 8, 8, TextureFormat.B8G8R8A8Unorm, 2, pixels);
        Texture compressed = new("blocks", 8, 8, TextureFormat.BC1Unorm, 1, new byte[32]);
        var harness = Opened(lowerAlpha, Solid("solid", 8, 8), compressed);
        var model = harness.ViewModel;
        model.SelectTexture(model.TexturesModel.ToList().FindIndex(t => t.Name == "solid"));
        harness.Settle();
        var shown = model.PreviewImage;
        var dialog = (TextureFiltersDialog)harness.Window.OpenToolDialog(TextureTool.Filters);
        Assert.Equal(3, dialog.FormatCombo.ItemCount);
        dialog.AlphaSwitch.Pick(2);
        harness.Settle();
        Assert.Equal("1 of 3 textures", dialog.MatchCount.Text);
        dialog.MipSwitch.Pick(1);
        Assert.Equal("0 of 3 textures", dialog.MatchCount.Text);
        dialog.MipSwitch.Pick(2);
        dialog.Close();
        harness.Settle();
        Assert.Same(shown, model.PreviewImage);
        Assert.False(model.CanRemove);
        Assert.Equal("lower", Assert.Single(model.VisibleTextures).Name);
        dialog = (TextureFiltersDialog)harness.Window.OpenToolDialog(TextureTool.Filters);
        dialog.AlphaSwitch.Pick(1);
        dialog.MipSwitch.Pick(0);
        Assert.Equal("2 of 3 textures", dialog.MatchCount.Text);
        dialog.FormatCombo.SelectedIndex = dialog.FormatCombo.Items.Cast<FlatComboOption>().ToList()
            .FindIndex(option => Equals(option.Value, "BC1"));
        dialog.Close();
        harness.Settle();
        Assert.Equal("blocks", Assert.Single(model.VisibleTextures).Name);
        model.SelectAllTextures();
        Assert.Equal("blocks", model.SelectedName);
        Assert.True(model.RemoveSelected());
        harness.Settle();
        Assert.True(harness.Window.Rail.NoResults.IsVisible);
        Assert.True(model.Undo());
        harness.Settle();
        Assert.Equal("blocks", Assert.Single(model.VisibleTextures).Name);
    }

    [AvaloniaFact]
    public void SortMenuOrdersTheResultsAndRestoresDictionaryOrder()
    {
        var harness = Opened(Solid("rock_small", 4, 4), Solid("rock_big", 32, 16), Solid("water", 8, 8));
        var rail = harness.Window.Rail;
        var model = harness.ViewModel;
        string[] original = [.. model.TexturesModel.Select(t => t.Name)];

        void Choose(string label)
        {
            var origin = rail.SortButton.TranslatePoint(default, harness.Window)!.Value;
            harness.Click(origin.X + 12, origin.Y + 12);
            var menu = Assert.IsType<RetroMenu>(rail.SortMenu);
            var item = menu.Items.OfType<RetroMenuItem>().Single(i => i.Text == label);
            var point = item.TranslatePoint(default, harness.Window)!.Value;
            harness.Click(point.X + 30, point.Y + item.Bounds.Height / 2);
            harness.Settle();
            Assert.Null(rail.SortMenu);
        }

        harness.Key(Key.F, RawInputModifiers.Control);
        harness.Host.KeyTextInput("rock");
        Choose("File size");
        var status = harness.Window.StatusBar;
        Assert.Equal("2 of 3 textures", status.ResultCount.Text);
        Assert.True(rail.SortButton.Sunken);
        Assert.Equal("File size ↓ · Reset", status.SortLabel.Text);
        Assert.Equal("rock_big", model.VisibleTextures[0].Name);
        harness.Click(Row(0).X, Row(0).Y);
        Assert.Equal("rock_big", model.SelectedName);
        Choose("Ascending");
        Assert.Equal("File size ↑ · Reset", status.SortLabel.Text);
        Assert.Equal("rock_small", model.VisibleTextures[0].Name);
        Assert.Equal("rock_big", model.SelectedName);
        harness.Key(Key.Escape);
        Assert.Equal("water", model.VisibleTextures[1].Name);
        Assert.Equal("rock_small", model.VisibleTextures[0].Name);
        Choose("File size");
        Assert.Equal("rock_big", model.VisibleTextures[0].Name);
        Choose("Dictionary order");
        Assert.False(rail.SortButton.Sunken);
        Assert.False(status.SortStatus.IsVisible);
        Choose("Name");
        var reset = status.ResetSort.TranslatePoint(default, harness.Window)!.Value;
        harness.Click(reset.X + 12, reset.Y + 9);
        Assert.False(status.SortStatus.IsVisible);
        Assert.Equal(original, model.VisibleTextures.Select(t => t.Name));
        Assert.True(harness.Window.IsOpen);
    }

    [AvaloniaFact]
    public void SearchingKeepsThePreviewUntilAResultIsChosen()
    {
        TextureWindowHarness harness = Opened(Solid("ground", 16, 16), Solid("cliff_01", 16, 16), Solid("cliff_02", 16, 16));
        var model = harness.ViewModel;
        var rail = harness.Window.Rail;
        model.SelectTexture(model.TexturesModel.ToList().FindIndex(t => t.Name == "ground"));
        harness.Settle();
        var shown = model.PreviewImage;
        Assert.NotNull(shown);

        harness.Key(Key.F, RawInputModifiers.Control);
        Assert.True(rail.SearchField.IsKeyboardFocusWithin);
        harness.Host.KeyTextInput("CLiFf");
        harness.Settle();
        Assert.Equal("2 of 3 textures", harness.Window.StatusBar.ResultCount.Text);
        Assert.Equal(2, rail.SelectionList.ItemCount);
        Assert.Same(shown, model.PreviewImage);
        Assert.True(harness.Window.OutsideResults.IsVisible);
        Assert.False(model.CanRemove);
        Assert.Contains(rail.GetVisualDescendants().OfType<TextureName>(), name => name.Inlines!.Count > 1);
        harness.Key(Key.Down);
        Assert.Equal(model.VisibleTextures[0].Name, model.SelectedName);
        harness.Key(Key.Down);
        harness.Key(Key.Enter);
        Assert.True(rail.SelectionList.IsKeyboardFocusWithin);
        Assert.Equal(model.VisibleTextures[1].Name, model.SelectedName);
        Assert.False(harness.Window.OutsideResults.IsVisible);
        int selected = model.SelectedIndex;
        harness.Key(Key.Escape);
        Assert.True(harness.Window.IsOpen);
        Assert.Equal(3, rail.SelectionList.ItemCount);
        Assert.Equal(selected, model.SelectedIndex);
        harness.Key(Key.Escape);
        Assert.False(harness.Window.IsOpen);
    }

    [AvaloniaFact]
    public void SearchOwnsTextEditingKeysAndCanRecoverFromNoMatches()
    {
        TextureWindowHarness harness = Opened();
        var rail = harness.Window.Rail;
        harness.Key(Key.F, RawInputModifiers.Control);
        harness.Host.KeyTextInput("missing");
        harness.Key(Key.Enter);
        Assert.True(rail.NoResults.IsVisible);
        Assert.Empty(harness.ViewModel.VisibleTextures);
        Assert.False(harness.Window.RunShortcut(Key.F, KeyModifiers.None));
        Assert.False(harness.Window.RunShortcut(Key.D1, KeyModifiers.None));
        Assert.False(harness.Window.RunShortcut(Key.V, KeyModifiers.Control));
        harness.Key(Key.A, RawInputModifiers.Control);
        harness.Key(Key.Delete);
        Assert.Null(harness.Window.ToolDialog);
        Assert.Equal(3, rail.SelectionList.ItemCount);
        Assert.False(rail.NoResults.IsVisible);
        harness.Host.KeyTextInput("one");
        harness.Key(Key.Enter);
        Assert.Equal("one", harness.ViewModel.SelectedName);
        rail.ClearButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        harness.Settle();
        Assert.Equal(3, rail.SelectionList.ItemCount);
        Assert.False(rail.ClearButton.IsVisible);
        Assert.Equal("3 textures", harness.Window.StatusBar.ResultCount.Text);
    }

    [AvaloniaFact]
    public void FilteredSelectionAndUndoUseDocumentRows()
    {
        TextureWindowHarness harness = Opened([.. Enumerable.Range(0, 18).Select(i => Solid($"rock_{i:00}{(i % 2 == 0 ? "_n" : "")}", 16, 16))]);
        var model = harness.ViewModel;
        var rail = harness.Window.Rail;
        var matches = model.TexturesModel.Where(t => t.Name.EndsWith("_n", StringComparison.Ordinal)).ToArray();
        harness.Key(Key.F, RawInputModifiers.Control);
        harness.Host.KeyTextInput("_n");
        harness.Settle();
        harness.Click(Row(0).X, Row(0).Y);
        Assert.Equal(matches[0].Name, model.SelectedName);
        harness.Key(Key.End, RawInputModifiers.Shift);
        Assert.Equal(matches, model.TexturesModel.Where(t => t.TextureSelected));
        harness.Key(Key.Home);
        harness.Key(Key.A, RawInputModifiers.Control);
        Assert.Equal(matches, model.TexturesModel.Where(t => t.TextureSelected));
        Assert.True(model.RemoveSelected());
        harness.Settle();
        Assert.True(rail.NoResults.IsVisible);
        Assert.Equal(9, model.TextureCount);
        Assert.True(model.Undo());
        harness.Settle();
        Assert.Equal("9 of 18 textures", harness.Window.StatusBar.ResultCount.Text);
        harness.Click(Row(1).X, Row(1).Y);
        Assert.Equal(matches[1].Name, model.SelectedName);
        Assert.True(model.RenameSelected("other"));
        harness.Settle();
        Assert.Equal("8 of 18 textures", harness.Window.StatusBar.ResultCount.Text);
        Assert.True(model.SelectionOutsideResults);
        harness.Key(Key.Escape);
        Assert.Equal("other", model.SelectedName);
        Assert.Equal(18, rail.SelectionList.ItemCount);
    }

    [AvaloniaFact]
    public void ClearingSearchRevealsTheSelectionInALongList()
    {
        TextureWindowHarness harness = Opened([.. Enumerable.Range(0, 64).Select(i => Solid($"tile_{i:00}", 8, 8))]);
        var rail = harness.Window.Rail;
        string last = harness.ViewModel.TexturesModel[^1].Name;
        harness.Key(Key.F, RawInputModifiers.Control);
        harness.Host.KeyTextInput(last);
        harness.Key(Key.Enter);
        harness.Key(Key.Escape);
        harness.Settle();
        Assert.Equal(last, harness.ViewModel.SelectedName);
        Assert.NotNull(rail.SelectionList.ContainerFromIndex(63));
        harness.Key(Key.F, RawInputModifiers.Control);
        harness.Host.KeyTextInput("tile");
        harness.Settle();
        Assert.NotNull(rail.SelectionList.ContainerFromIndex(0));
        harness.Key(Key.Enter);
        harness.Settle();
        Assert.NotNull(rail.SelectionList.ContainerFromIndex(63));
    }

    [AvaloniaFact]
    public void RightClickingTheShownTextureKeepsItsPreview()
    {
        Texture mipped = new("mips", 64, 64, TextureFormat.B8G8R8A8Unorm, 3,
            TextureTestKit.Repeat([1, 2, 3, 255], 64 * 64 + 32 * 32 + 16 * 16));
        TextureWindowHarness harness = Opened(mipped, Solid("flat", 4, 4));
        harness.Settle();
        int row = harness.ViewModel.TexturesModel.ToList().FindIndex(item => item.Name == "mips");
        harness.ViewModel.SelectTexture(row);
        harness.Settle();
        harness.ViewModel.SetMipLevel(1);
        harness.Settle();
        Avalonia.Media.Imaging.Bitmap? shown = harness.ViewModel.PreviewImage;
        Assert.NotNull(shown);
        Assert.Equal(1, harness.ViewModel.MipLevel);

        // The press alone, then the release that opens the menu: neither may drop or redecode the preview.
        harness.MouseMove(Row(row));
        harness.MouseDown(Row(row), MouseButton.Right);
        Assert.Same(shown, harness.ViewModel.PreviewImage);
        Assert.False(harness.ViewModel.PreviewLoading);
        Assert.Equal(1, harness.ViewModel.MipLevel);
        harness.MouseUp(Row(row), MouseButton.Right);
        harness.Settle();
        Assert.True(harness.Window.Rail.ContextMenuPopup.IsOpen);
        Assert.Same(shown, harness.ViewModel.PreviewImage);
        Assert.Equal(1, harness.ViewModel.MipLevel);
        harness.Key(Key.Escape);
        harness.Settle();

        // An edit that replaces the texture in that row is a different texture: it reloads, back at the first mip.
        Assert.True(harness.ViewModel.ResizeSelected(64, 64, "point", 4, true));
        harness.Settle();
        Assert.NotSame(shown, harness.ViewModel.PreviewImage);
        Assert.NotNull(harness.ViewModel.PreviewImage);
        Assert.Equal(0, harness.ViewModel.MipLevel);
        // Right-clicking the replacement keeps it, as it does any texture on screen.
        Avalonia.Media.Imaging.Bitmap? replaced = harness.ViewModel.PreviewImage;
        harness.Click(Row(row).X, Row(row).Y, MouseButton.Right);
        harness.Settle();
        Assert.Same(replaced, harness.ViewModel.PreviewImage);
    }

    [AvaloniaFact]
    public void TheLastTextureStaysUpWhileTheNextDecodesThenTheMessageShows()
    {
        TextureWindowHarness harness = Opened(Solid("first", 64, 64), Solid("second", 32, 32));
        Avalonia.Media.Imaging.Bitmap? first = harness.Viewport.ImageFrame.Source;
        Assert.NotNull(first);
        using var release = new ManualResetEventSlim();
        Func<DictionaryTexture, string, int, RgbaImage> decode = harness.ViewModel.DecodeImage;
        harness.ViewModel.DecodeImage = (texture, mode, mip) =>
        {
            Assert.True(release.Wait(10_000));
            return decode(texture, mode, mip);
        };
        try
        {
            // At once: the last texture, its frame as it was, and no "Decoding texture…" flash.
            Rect frame = harness.Viewport.ImageFrame.Frame;
            harness.ViewModel.SelectTexture(1);
            TextureWindowHarness.Pump();
            Assert.True(harness.ViewModel.PreviewLoading);
            Assert.Same(first, harness.Viewport.ImageFrame.Source);
            Assert.Equal(frame, harness.Viewport.ImageFrame.Frame);
            Assert.False(harness.Viewport.MessageText.IsVisible);
            // A decode that takes longer shows the message.
            TestWait.Pump(350);
            Assert.True(harness.Viewport.MessageText.IsVisible);
            Assert.Equal("Decoding texture…", harness.Viewport.MessageText.Text);
            Assert.Null(harness.Viewport.ImageFrame.Source);
        }
        finally
        {
            release.Set();
        }
        harness.Settle();
        Assert.False(harness.ViewModel.PreviewLoading);
        Assert.Same(harness.ViewModel.PreviewImage, harness.Viewport.ImageFrame.Source);
        Assert.False(harness.Viewport.MessageText.IsVisible);
    }

    [AvaloniaFact]
    public void RightClickKeepsTheSelectionAndOpensTheContextMenu()
    {
        TextureWindowHarness harness = Opened(Solid("a", 4, 4), Solid("b", 4, 4), Solid("c", 4, 4));
        harness.ViewModel.SelectAllTextures();
        harness.Settle();
        harness.Click(Row(2).X, Row(2).Y, MouseButton.Right);
        Assert.Equal(3, harness.ViewModel.SelectedCount);
        Assert.Equal(2, harness.ViewModel.SelectedIndex);
        Assert.True(harness.Window.Rail.ContextMenuPopup.IsOpen);
        Assert.True(harness.Window.PopupOpen);
        // A menu blocks the window shortcuts, as a Qt Menu does.
        harness.Key(Key.Delete);
        Assert.Null(harness.Window.ToolDialog);
    }

    [AvaloniaFact]
    public void MenuKeyAndShiftF10OpenTheContextMenuOnTheCurrentRow()
    {
        TextureWindowHarness harness = Opened(Solid("a", 4, 4), Solid("b", 4, 4));
        harness.Click(Row(1).X, Row(1).Y);
        harness.Key(Key.Apps);
        Assert.True(harness.Window.Rail.ContextMenuPopup.IsOpen);
        harness.Window.Rail.ContextMenuPopup.Close();
        harness.Settle();
        harness.Window.Rail.SelectionList.Focus();
        harness.Key(Key.F10, RawInputModifiers.Shift);
        Assert.True(harness.Window.Rail.ContextMenuPopup.IsOpen);
    }

    [AvaloniaFact]
    public void FitScaleLeaves24PixelsOnEachSide()
    {
        TextureWindowHarness harness = Opened(Solid("wide", 256, 64));
        TextureViewport viewport = harness.Viewport;
        Assert.Equal(new Size(909, 588), viewport.Bounds.Size);
        double expected = Math.Min((909 - 48) / 256.0, (588 - 48) / 64.0);
        Assert.True(viewport.FitMode);
        Assert.Equal(expected, viewport.DisplayScale, 9);
        Assert.Equal($"{Math.Floor(expected * 100 + 0.5)}%", viewport.ZoomPercent);
        Rect frame = viewport.ImageFrameRect;
        Assert.Equal((909 - 256 * expected) / 2, frame.X, 9);
    }

    [AvaloniaFact]
    public void ZoomKeepsTheImagePointUnderTheFocusAndClamps()
    {
        TextureWindowHarness harness = Opened(Solid("square", 100, 100));
        TextureViewport viewport = harness.Viewport;
        viewport.ShowActualSize();
        Rect before = viewport.ImageFrameRect;
        var focus = new Point(500, 300);
        double imageX = (focus.X - before.X) / 1.0, imageY = (focus.Y - before.Y) / 1.0;
        viewport.ZoomAt(2, focus.X, focus.Y);
        Rect after = viewport.ImageFrameRect;
        Assert.Equal(2, viewport.DisplayScale, 9);
        Assert.Equal(focus.X, after.X + imageX * 2, 6);
        Assert.Equal(focus.Y, after.Y + imageY * 2, 6);
        viewport.ZoomBy(1000);
        Assert.Equal(16, viewport.DisplayScale);
        viewport.ZoomBy(0.00001);
        Assert.Equal(0.05, viewport.DisplayScale);
        Assert.Equal("5%", viewport.ZoomPercent);
        viewport.FitTexture();
        Assert.True(viewport.FitMode);
        Assert.Equal(0, viewport.PanX);
    }

    [AvaloniaFact]
    public void WheelZoomsBy125PerNotchAroundThePointer()
    {
        TextureWindowHarness harness = Opened(Solid("square", 100, 100));
        harness.Viewport.ShowActualSize();
        harness.MouseWheel(new Point(ViewportLeft + 300, ViewportTop + 200), new Vector(0, 1));
        harness.Settle();
        Assert.Equal(1.25, harness.Viewport.DisplayScale, 9);
        harness.MouseWheel(new Point(ViewportLeft + 300, ViewportTop + 200), new Vector(0, -2));
        harness.Settle();
        Assert.Equal(1.25 / 1.5625, harness.Viewport.DisplayScale, 9);
    }

    [AvaloniaFact]
    public void DraggingPansPastTheThresholdAndFocusesForArrowKeys()
    {
        TextureWindowHarness harness = Opened(Solid("square", 100, 100));
        TextureViewport viewport = harness.Viewport;
        viewport.ShowActualSize();
        var start = new Point(ViewportLeft + 400, ViewportTop + 300);
        TextureEditor window = harness.Window;
        harness.MouseMove(start);
        harness.MouseDown(start, MouseButton.Left);
        harness.MouseMove(start + new Point(8, 6), RawInputModifiers.LeftMouseButton);
        Assert.Equal(0, viewport.PanX);
        Assert.False(viewport.IsFocused);
        harness.MouseMove(start + new Point(30, 20), RawInputModifiers.LeftMouseButton);
        Assert.Equal(30, viewport.PanX);
        Assert.Equal(20, viewport.PanY);
        Assert.True(viewport.IsFocused);
        harness.MouseUp(start + new Point(30, 20), MouseButton.Left);
        harness.Key(Key.Left);
        harness.Key(Key.Up);
        Assert.Equal(30 - TextureViewport.KeyboardPanStep, viewport.PanX);
        Assert.Equal(20 - TextureViewport.KeyboardPanStep, viewport.PanY);
    }

    [AvaloniaFact]
    public void ANewCurrentTextureFitsAgain()
    {
        TextureWindowHarness harness = Opened(Solid("a", 64, 64), Solid("b", 32, 32));
        harness.Viewport.ZoomBy(2);
        Assert.False(harness.Viewport.FitMode);
        harness.ViewModel.SelectTexture(1);
        harness.Settle();
        Assert.True(harness.Viewport.FitMode);
    }

    [AvaloniaFact]
    public void ViewLockKeepsTheLatestZoomAndPanUntilTheNextUnlockedSwitch()
    {
        var harness = Opened(Solid("rock", 128, 128), Solid("rock_n", 128, 128));
        var viewport = harness.Viewport;
        var button = harness.Window.Preview.Toolbar.ViewLockButton;
        Assert.True(button.IsEffectivelyVisible);
        Assert.Equal("lock-open", button.IconKind);
        var point = button.TranslatePoint(new Point(14, 12), harness.Window)!.Value;
        viewport.ZoomTo(1.5);
        viewport.PanBy(40, -20);
        var frame = viewport.ImageFrameRect;
        harness.Click(point.X, point.Y);
        Assert.Equal("lock", button.IconKind);
        Assert.True(button.Sunken);
        Assert.Equal(Ui.Theme.Brass, button.Foreground);
        harness.Click(Row(1).X, Row(1).Y);
        harness.Settle();
        Assert.Equal(1, harness.ViewModel.SelectedIndex);
        Assert.Equal(frame, viewport.ImageFrameRect);

        viewport.ZoomBy(2);
        viewport.PanBy(-15, 10);
        Assert.Equal((65d, -30d), (viewport.PanX, viewport.PanY));
        frame = viewport.ImageFrameRect;
        harness.ViewModel.SelectTexture(0);
        harness.Settle();
        Assert.Equal("300%", viewport.ZoomPercent);
        Assert.Equal(frame, viewport.ImageFrameRect);
        harness.Click(point.X, point.Y);
        Assert.False(button.Sunken);
        Assert.Equal(frame, viewport.ImageFrameRect);
        harness.ViewModel.SelectTexture(1);
        harness.Settle();
        Assert.True(viewport.FitMode);
        Assert.Equal((0d, 0d), (viewport.PanX, viewport.PanY));
        Assert.False(harness.ViewModel.Modified);
    }

    [AvaloniaFact]
    public void ViewLockRespectsFitAndActualSizeAndResetsForANewDictionary()
    {
        var harness = Opened(Solid("a", 128, 64), Solid("b", 64, 64));
        var viewport = harness.Viewport;
        var button = harness.Window.Preview.Toolbar.ViewLockButton;
        button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        harness.Key(Key.D1);
        harness.ViewModel.SelectTexture(1);
        harness.Settle();
        Assert.Equal(1, viewport.DisplayScale);
        harness.Key(Key.F);
        harness.ViewModel.SelectTexture(0);
        harness.Settle();
        Assert.True(viewport.FitMode);
        Assert.Equal(viewport.FittedScale, viewport.DisplayScale);
        Assert.True(button.Sunken);

        viewport.ZoomTo(2);
        harness.Open("other.ytd", TextureTestKit.Bytes(TextureSet.Gta5([Solid("other", 32, 32)], GameTarget.Legacy)));
        Assert.False(button.Sunken);
        Assert.True(viewport.FitMode);
    }

    [AvaloniaFact]
    public void MipSliderStepsWithArrowKeys()
    {
        Texture mipped = new("mips", 64, 64, TextureFormat.B8G8R8A8Unorm, 3,
            TextureTestKit.Repeat([1, 2, 3, 255], 64 * 64 + 32 * 32 + 16 * 16));
        TextureWindowHarness harness = Opened(mipped);
        TextureMipSlider slider = harness.Window.Preview.MipBar.Slider;
        Assert.True(slider.IsEnabled);
        Assert.Equal(2, slider.Maximum);
        slider.Focus();
        harness.Key(Key.Right);
        harness.Settle();
        Assert.Equal(1, harness.ViewModel.MipLevel);
        Assert.Equal("MIP 1 / 2", harness.Window.Preview.MipBar.MipText.Text);
        Assert.Equal("32 × 32", harness.Window.Preview.MipBar.SizeText.Text);
    }

    [AvaloniaFact]
    public void ATextureWithOneMipSaysSoWithoutASlider()
    {
        TextureWindowHarness harness = Opened();
        Assert.Equal(1, harness.ViewModel.MipCount);
        Assert.Equal("1 MIP", harness.Window.Preview.MipBar.MipText.Text);
        Assert.False(harness.Window.Preview.MipBar.Slider.IsVisible);
        // In the list and in the dialogs' summary too: one mip, not "1 mips".
        Assert.Equal("1 MIP", harness.ViewModel.TexturesModel[0].MipLabel);
        Assert.Equal("1 mip", ViewModels.TextureItem.Mips(1));
        Assert.Equal("7 mips", ViewModels.TextureItem.Mips(7));
    }

    [AvaloniaFact]
    public void MipSliderJumpsToAPressOffTheHandle()
    {
        Texture mipped = new("mips", 64, 64, TextureFormat.B8G8R8A8Unorm, 3,
            TextureTestKit.Repeat([1, 2, 3, 255], 64 * 64 + 32 * 32 + 16 * 16));
        TextureWindowHarness harness = Opened(mipped);
        TextureMipSlider slider = harness.Window.Preview.MipBar.Slider;
        // Near the right end, 3px from the top edge: empty space, well away from the 3px track and the handle.
        Point right = slider.TranslatePoint(new Point(slider.Bounds.Width - 8, 3), harness.Window)!.Value;
        harness.MouseMove(right);
        harness.MouseDown(right, MouseButton.Left);
        harness.Settle();
        // The value moves on the press itself, not on release.
        Assert.Equal(2, harness.ViewModel.MipLevel);
        harness.MouseUp(right, MouseButton.Left);
        harness.Settle();
        Assert.Equal(2, harness.ViewModel.MipLevel);

        Point left = slider.TranslatePoint(new Point(8, slider.Bounds.Height - 3), harness.Window)!.Value;
        harness.Click(left.X, left.Y);
        harness.Settle();
        Assert.Equal(0, harness.ViewModel.MipLevel);
    }

    [AvaloniaFact]
    public void MovingBetweenMipsIsInstant()
    {
        Texture mipped = new("mips", 64, 64, TextureFormat.B8G8R8A8Unorm, 3,
            TextureTestKit.Repeat([1, 2, 3, 255], 64 * 64 + 32 * 32 + 16 * 16));
        TextureWindowHarness harness = Opened(mipped);
        // Once the first preview is up, the other mips are decoded in the background.
        harness.Settle();
        foreach (int level in new[] { 2, 1, 0, 2 })
        {
            harness.ViewModel.SetMipLevel(level);
            // No settling: the decoded mip is on screen in the same call, with nothing loading.
            Assert.False(harness.ViewModel.PreviewLoading);
            Assert.Equal(64 >> level, harness.ViewModel.PreviewImage!.PixelSize.Width);
        }
    }

    [AvaloniaFact]
    public void ToolDialogsAreCentredWithTheQmlSize()
    {
        TextureWindowHarness harness = Opened();
        TextureToolDialog dialog = harness.Window.OpenToolDialog(TextureTool.Format);
        harness.Settle();
        // As tall as what is in it: the header and footer around a body fitted to its content.
        Assert.InRange(dialog.BodyHeight, 150, 292);
        Assert.Equal(new Size(520, Ui.Theme.SheetHeaderHeight + dialog.BodyHeight + Ui.Theme.DialogFooterHeight), dialog.Bounds.Size);
        Assert.Equal(Math.Floor((1250 - 520) / 2.0 + 0.5), dialog.Bounds.X);
        Assert.Equal(Math.Floor((738 - dialog.Bounds.Height) / 2 + 0.5), dialog.Bounds.Y);
        Assert.Equal("CHANGE FORMAT", dialog.Heading);
        // Its header's close mark cancels it, as the sheets' does.
        ChromeToolButton close = Assert.IsType<ChromeToolButton>(dialog.GetVisualDescendants().OfType<Control>().Single(control => control.Name == "PART_CloseMark"));
        Assert.False(close.IsTabStop);
        close.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        harness.Settle();
        Assert.False(dialog.IsOpen);
    }

    [AvaloniaFact]
    public void RenameDialogValidatesAndRenames()
    {
        TextureWindowHarness harness = Opened();
        var dialog = (TextureRenameDialog)harness.Window.OpenToolDialog(TextureTool.Rename);
        harness.Settle();
        string name = harness.ViewModel.SelectedName;
        Assert.True(dialog.NameField.IsFocused);
        Assert.Equal(name, dialog.NameField.Text);
        Assert.Equal(name.Length, dialog.NameField.SelectionEnd - dialog.NameField.SelectionStart);
        // No header: the field holds the name. As it opens there is nothing wrong to say.
        Assert.Empty(dialog.GetVisualDescendants().OfType<TextureDialogSummary>());
        Assert.Equal("", dialog.ErrorShown);
        Assert.True(dialog.ApplyEnabled);
        double plain = dialog.BodyHeight;
        // An empty name waits without a complaint.
        dialog.NameField.Text = "   ";
        Assert.False(dialog.ApplyEnabled);
        Assert.Equal("", dialog.ErrorShown);
        Assert.False(dialog.NameField.Invalid);
        // Another texture's name is said so under the field as it is typed, whatever its case; the dialog grows by the line.
        string other = harness.ViewModel.TexturesModel.First(item => item.Name != name).Name;
        dialog.NameField.Text = other.ToUpperInvariant();
        Assert.False(dialog.ApplyEnabled);
        Assert.Equal($"This dictionary already has a {other}.", dialog.ErrorShown);
        Assert.True(dialog.NameField.Invalid);
        Assert.True(dialog.BodyHeight > plain);
        // Its own name in another case is fine.
        dialog.NameField.Text = name.ToUpperInvariant();
        Assert.True(dialog.ApplyEnabled);
        Assert.Equal(plain, dialog.BodyHeight);
        dialog.NameField.Text = "fresh";
        Assert.True(dialog.ApplyEnabled);
        Assert.Equal("", dialog.ErrorShown);
        dialog.Apply();
        harness.Settle();
        Assert.False(dialog.IsOpen);
        Assert.Equal("fresh", harness.ViewModel.SelectedName);
    }

    [AvaloniaFact]
    public void RemoveDialogNamesWhatGoesAndWhatIsLeft()
    {
        TextureWindowHarness harness = Opened(Solid("one", 64, 64), Solid("two", 32, 32), Solid("three", 16, 16));
        long all = harness.ViewModel.DictionaryDataSize;
        Assert.Equal((64 * 64 + 32 * 32 + 16 * 16) * 4, all);
        harness.ViewModel.SelectTexture(harness.ViewModel.TexturesModel.ToList().FindIndex(item => item.Name == "one"));
        harness.Settle();
        var dialog = (TextureRemoveDialog)harness.Window.OpenToolDialog(TextureTool.Remove);
        harness.Settle();
        // One texture: the heading asks, its name says which, and the dictionary is counted before and after.
        Assert.Equal("REMOVE TEXTURE", dialog.Heading);
        Assert.Equal("one", dialog.NamesText.Text);
        Assert.Empty(dialog.GetVisualDescendants().OfType<TextureDialogSummary>());
        Assert.Equal(("3 textures", "2 textures"), (dialog.Outcome.NowValue, dialog.Outcome.AfterValue));
        Assert.Equal((Core.Formatting.FormatSize(all), Core.Formatting.FormatSize(all - 64 * 64 * 4)), (dialog.Outcome.NowMemory, dialog.Outcome.AfterMemory));
        Assert.True(dialog.Outcome.Saves);
        Assert.True(dialog.ApplyButton!.Destructive);
        dialog.Close();
        harness.Settle();

        // All of them: named, and nothing left.
        harness.ViewModel.SelectAllTextures();
        harness.Settle();
        dialog = (TextureRemoveDialog)harness.Window.OpenToolDialog(TextureTool.Remove);
        harness.Settle();
        Assert.Equal("REMOVE 3 TEXTURES", dialog.Heading);
        Assert.Equal(["one", "three", "two"], dialog.NamesText.Text!.Split(" · ").Order());
        Assert.Equal(("3 textures", "0 textures"), (dialog.Outcome.NowValue, dialog.Outcome.AfterValue));
        Assert.Equal("0 B", dialog.Outcome.AfterMemory);
        Assert.Equal("1 texture", TextureRemoveDialog.Textures(1));
        // Many names are the first few and a count of the rest.
        Assert.Equal("a · b · c · +2 more", TextureOutcome.Names(["a", "b", "c", "d", "e"]));
        dialog.Apply();
        harness.Settle();
        Assert.Equal(0, harness.ViewModel.TextureCount);
    }

    [AvaloniaFact]
    public void TabCyclesInsideADialogFooterFirst()
    {
        TextureWindowHarness harness = Opened();
        var dialog = (TextureRenameDialog)harness.Window.OpenToolDialog(TextureTool.Rename);
        harness.Settle();
        harness.Key(Key.Tab);
        Assert.Equal("PART_CancelButton", (harness.Host.FocusManager!.GetFocusedElement() as Control)?.Name);
        harness.Key(Key.Tab);
        Assert.Equal("PART_ApplyButton", (harness.Host.FocusManager!.GetFocusedElement() as Control)?.Name);
        harness.Key(Key.Tab);
        Assert.True(dialog.NameField.IsFocused);

        // A dialog that focuses nothing itself still holds the focus, so Esc closes it.
        dialog.Close();
        harness.Settle();
        TextureToolDialog remove = harness.Window.OpenToolDialog(TextureTool.Remove);
        harness.Settle();
        Assert.True(remove.IsFocused);
        harness.Key(Key.Tab);
        Assert.Equal("PART_CancelButton", (harness.Host.FocusManager!.GetFocusedElement() as Control)?.Name);
        harness.Key(Key.Escape);
        harness.Settle();
        Assert.False(remove.IsOpen);

        // One that starts on its first choice keeps the same round: the footer, then back to it.
        var mipmaps = (TextureMipmapsDialog)harness.Window.OpenToolDialog(TextureTool.Mipmaps);
        harness.Settle();
        Assert.True(mipmaps.MipCombo.IsFocused);
        harness.Key(Key.Tab);
        Assert.Same(mipmaps.FilterCombo, harness.Host.FocusManager!.GetFocusedElement());
        harness.Key(Key.Tab);
        Assert.Equal("PART_CancelButton", (harness.Host.FocusManager!.GetFocusedElement() as Control)?.Name);
        harness.Key(Key.Escape);
        harness.Settle();
        Assert.False(mipmaps.IsOpen);
    }

    [AvaloniaFact]
    public void ResizeFieldsRejectWhatQtIntValidatorRejects()
    {
        Assert.Equal(QtIntValidator.State.Acceptable, QtIntValidator.Validate("512", 1, 32767));
        Assert.Equal(QtIntValidator.State.Intermediate, QtIntValidator.Validate("", 1, 32767));
        Assert.Equal(QtIntValidator.State.Intermediate, QtIntValidator.Validate("0", 1, 32767));
        Assert.Equal(QtIntValidator.State.Intermediate, QtIntValidator.Validate("99999", 1, 32767));
        Assert.Equal(QtIntValidator.State.Invalid, QtIntValidator.Validate("999999", 1, 32767));
        Assert.Equal(QtIntValidator.State.Invalid, QtIntValidator.Validate("-1", 1, 32767));
        Assert.Equal(QtIntValidator.State.Invalid, QtIntValidator.Validate("12a", 1, 32767));
        Assert.Equal(QtIntValidator.State.Acceptable, QtIntValidator.Validate("+12", 1, 32767));
    }

    [AvaloniaFact]
    public void CtrlZUndoesAResizeAtOnceEvenWhenWhatHadTheKeyboardIsGone()
    {
        TextureWindowHarness harness = Opened(Solid("wide", 256, 64));
        // The keyboard on something the dialog outlives (a menu's item, a row its work rebuilds): gone when it closes.
        var gone = new Avalonia.Controls.Button { Focusable = true };
        harness.Backdrop.Children.Add(gone);
        harness.Settle();
        gone.Focus();
        var dialog = (TextureResizeDialog)harness.Window.OpenToolDialog(TextureTool.Resize);
        harness.Settle();
        harness.Backdrop.Children.Remove(gone);
        dialog.WidthField.Text = "128";
        dialog.Apply();
        harness.WaitIdle();
        Assert.Equal(128, harness.ViewModel.SelectedWidth);

        // The keyboard is back in the editor, so Ctrl+Z undoes the resize without a click first.
        Assert.True(harness.Window.IsKeyboardFocusWithin, $"focused: {harness.Host.FocusManager?.GetFocusedElement()}");
        harness.Key(Key.Z, RawInputModifiers.Control);
        harness.Settle();
        Assert.Equal(256, harness.ViewModel.SelectedWidth);
    }

    [AvaloniaFact]
    public void CtrlZUndoesAResizeAppliedFromTheRightClickMenuWithNothingElseTouched()
    {
        TextureWindowHarness harness = Opened(Solid("wide", 256, 64));
        void ClickOn(Avalonia.Controls.Control control)
        {
            Point at = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), harness.Host)!.Value;
            harness.Host.MouseMove(at);
            harness.Host.MouseDown(at, MouseButton.Left);
            harness.Host.MouseUp(at, MouseButton.Left);
            TextureWindowHarness.Pump();
        }

        // Right-click the texture, Resize, To a size…, then Apply as it opens.
        harness.Click(Row(0).X, Row(0).Y, MouseButton.Right);
        harness.Settle();
        TextureContextMenu menu = harness.Window.Rail.ContextMenuPopup;
        Assert.True(menu.IsOpen);
        ClickOn(menu.ResizeMenu);
        harness.Settle();
        ClickOn(menu.ResizeItem);
        harness.Settle();
        var dialog = Assert.IsType<TextureResizeDialog>(harness.Window.ToolDialog);
        dialog.WidthField.Text = "128";
        ClickOn(dialog.ApplyButton!);
        harness.WaitIdle();
        Assert.Equal(128, harness.ViewModel.SelectedWidth);

        // Nothing else touched: Ctrl+Z undoes it.
        Assert.True(harness.Window.IsKeyboardFocusWithin, $"focused: {harness.Host.FocusManager?.GetFocusedElement()}");
        harness.Key(Key.Z, RawInputModifiers.Control);
        harness.Settle();
        Assert.Equal(256, harness.ViewModel.SelectedWidth);
    }

    [AvaloniaFact]
    public void ResizeDialogFollowsTheAspectAsYouTypeAndSaysWhatItWouldBe()
    {
        TextureWindowHarness harness = Opened(Solid("wide", 256, 64));
        var dialog = (TextureResizeDialog)harness.Window.OpenToolDialog(TextureTool.Resize);
        harness.Settle();
        Assert.Equal("RESIZE TEXTURE", dialog.Heading);
        Assert.True(dialog.WidthField.IsFocused);
        // The header has the name and the one thing this tool changes: the size now.
        Assert.Equal(("wide", "256 × 64"), (dialog.Summary.NameShown, dialog.Summary.FactShown));
        Assert.Equal((HikariHopper.Textures.ResizeUnit.Pixels, true, false), (dialog.Unit, dialog.Locked, dialog.Snap));
        Assert.True(dialog.LockButton.Sunken);
        // As it opens, it is what it is: nothing to apply.
        Assert.Equal(("256", "64"), (dialog.WidthField.Text, dialog.HeightField.Text));
        Assert.False(dialog.ApplyEnabled);
        Assert.Equal(("256 × 64", "256 × 64"), (dialog.Outcome.NowValue, dialog.Outcome.AfterValue));

        // The height follows the width while it is typed: no Enter, no click away.
        dialog.WidthField.Text = "128";
        Assert.Equal("32", dialog.HeightField.Text);
        Assert.True(dialog.ApplyEnabled);
        Assert.Equal((128, 32), (dialog.TargetWidth, dialog.TargetHeight));
        Assert.Equal(("256 × 64", "128 × 32"), (dialog.Outcome.NowValue, dialog.Outcome.AfterValue));
        // Each side says the memory it takes, the larger filling its bar, and a saving is drawn as one.
        long now = harness.ViewModel.SelectionFacts[0].DataSize;
        long after = HikariHopper.Textures.ResizePlan.EstimatedSize(128, 32, harness.ViewModel.SelectionFacts[0].Format, harness.ViewModel.EstimatedMipCount(128, 32, 4));
        Assert.True(after > 0 && after < now);
        Assert.Equal((Core.Formatting.FormatSize(now), Core.Formatting.FormatSize(after)), (dialog.Outcome.NowMemory, dialog.Outcome.AfterMemory));
        Assert.Equal(1, dialog.Outcome.Bars.Now);
        Assert.Equal((double)after / now, dialog.Outcome.Bars.After, 6);
        Assert.True(dialog.Outcome.Saves);
        Assert.Empty(dialog.Outcome.Warnings);
        // And the width follows the height.
        dialog.HeightField.Text = "16";
        Assert.Equal("64", dialog.WidthField.Text);

        // Typing a letter is refused, as the IntValidator refuses it; an empty field is no size, and leaves the other.
        dialog.WidthField.Text = "12x";
        Assert.Equal("64", dialog.WidthField.Text);
        dialog.WidthField.Text = "";
        Assert.Equal("16", dialog.HeightField.Text);
        Assert.False(dialog.ApplyEnabled);
        Assert.Equal("—", dialog.Outcome.AfterValue);
        Assert.Equal("", dialog.Outcome.AfterMemory);

        // Unlocked, each field is its own; locked again, the height takes what the width gives it.
        dialog.SetLocked(false);
        Assert.False(dialog.LockButton.Sunken);
        dialog.WidthField.Text = "200";
        Assert.Equal("16", dialog.HeightField.Text);
        Assert.Equal((200, 16), (dialog.TargetWidth, dialog.TargetHeight));
        dialog.LockButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.True(dialog.Locked);
        Assert.Equal("50", dialog.HeightField.Text);

        // Mipmaps are one dropdown: none, or the full chain down to a size.
        Assert.Equal((true, 4), (dialog.MipCombo.Generate, dialog.MipCombo.Minimum));
        dialog.MipCombo.SelectedIndex = 0;
        Assert.Equal((false, 1), (dialog.MipCombo.Generate, dialog.MipCombo.Minimum));
        Assert.Equal(Core.Formatting.FormatSize(HikariHopper.Textures.ResizePlan.EstimatedSize(200, 50, harness.ViewModel.SelectionFacts[0].Format, 1)),
            dialog.Outcome.AfterMemory);
    }

    [AvaloniaFact]
    public void ResizeDialogTakesPercentAndQuickSizes()
    {
        TextureWindowHarness harness = Opened(Solid("wide", 256, 64));
        var dialog = (TextureResizeDialog)harness.Window.OpenToolDialog(TextureTool.Resize);
        harness.Settle();
        // A quick size is a share of the original, in the unit showing.
        dialog.HalfButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(("128", "32"), (dialog.WidthField.Text, dialog.HeightField.Text));
        // In percent the fields hold the share, the size reached kept; the outcome says the pixels.
        dialog.UnitSwitch.Pick(1);
        Assert.Equal(HikariHopper.Textures.ResizeUnit.Percent, dialog.Unit);
        Assert.Equal(1, dialog.UnitSwitch.SelectedIndex);
        Assert.Equal(("50", "50"), (dialog.WidthField.Text, dialog.HeightField.Text));
        Assert.Equal("128 × 32", dialog.Outcome.AfterValue);
        // Locked, the other percentage is the same one.
        dialog.WidthField.Text = "25";
        Assert.Equal("25", dialog.HeightField.Text);
        Assert.Equal((64, 16), (dialog.TargetWidth, dialog.TargetHeight));
        dialog.DoubleButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(("200", "200"), (dialog.WidthField.Text, dialog.HeightField.Text));
        Assert.Equal("512 × 128", dialog.Outcome.AfterValue);
        // Larger than it is: said under the outcome, and the bar isn't a saving's.
        Assert.Equal(["Larger than the original: no detail is added."], dialog.Outcome.Warnings);
        Assert.False(dialog.Outcome.Saves);
        Assert.Equal(1, dialog.Outcome.Bars.After);
        // Back in pixels, the size reached.
        dialog.SetUnit(HikariHopper.Textures.ResizeUnit.Pixels);
        Assert.Equal(("512", "128"), (dialog.WidthField.Text, dialog.HeightField.Text));
        dialog.QuarterButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(("64", "16"), (dialog.WidthField.Text, dialog.HeightField.Text));

        // A size that isn't a power of two is said so, and the dialog grows by the line that says it.
        double fitted = dialog.BodyHeight;
        dialog.WidthField.Text = "250";
        Assert.Equal("63", dialog.HeightField.Text);
        Assert.Equal(["250 × 63 is not a power of two."], dialog.Outcome.Warnings);
        Assert.True(dialog.BodyHeight > fitted);
        // Power of two rounds what the fields give, which stay as typed.
        dialog.SnapButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.True(dialog.Snap);
        Assert.True(dialog.SnapButton.Raised);
        Assert.Equal("250", dialog.WidthField.Text);
        Assert.Equal("256 × 64", dialog.Outcome.AfterValue);
        Assert.Empty(dialog.Outcome.Warnings);
        Assert.Equal(fitted, dialog.BodyHeight);
        // Which is the size it has: nothing to apply.
        Assert.False(dialog.ApplyEnabled);
    }

    [AvaloniaFact]
    public void PowerOfTwoOpensResizeWithTheRoundingOn()
    {
        TextureWindowHarness harness = Opened(Solid("odd", 100, 60), Solid("even", 64, 64));
        int odd = harness.ViewModel.TexturesModel.ToList().FindIndex(item => item.Name == "odd");
        harness.ViewModel.SelectTexture(odd);
        harness.Settle();
        var dialog = (TextureResizeDialog)harness.Window.OpenToolDialog(TextureTool.PowerOfTwo);
        harness.Settle();
        // The same dialog, its Power of two pressed: the fields hold the size it has, the outcome the rounded one.
        Assert.Equal("RESIZE TEXTURE", dialog.Heading);
        Assert.True(dialog.Snap);
        Assert.True(dialog.SnapButton.Raised);
        Assert.True(dialog.WidthField.IsFocused, $"focused: {harness.Host.FocusManager?.GetFocusedElement()}");
        Assert.Equal(("100", "60"), (dialog.WidthField.Text, dialog.HeightField.Text));
        Assert.Equal(("100 × 60", "128 × 64"), (dialog.Outcome.NowValue, dialog.Outcome.AfterValue));
        Assert.True(dialog.ApplyEnabled);
        dialog.Apply();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (harness.ViewModel.OperationBusy && clock.ElapsedMilliseconds < 10_000)
            harness.Settle();
        harness.Settle();
        Assert.Equal((128, 64), (harness.ViewModel.SelectedWidth, harness.ViewModel.SelectedHeight));

        // Left at its size, a texture has no result to warn about, however odd it is; a size typed for it has.
        Assert.True(harness.ViewModel.ResizeSelected(100, 60, "mitchell", 4, true));
        clock.Restart();
        while (harness.ViewModel.OperationBusy && clock.ElapsedMilliseconds < 10_000)
            harness.Settle();
        harness.Settle();
        var plain = (TextureResizeDialog)harness.Window.OpenToolDialog(TextureTool.Resize);
        harness.Settle();
        Assert.Equal(("100 × 60", "100 × 60"), (plain.Outcome.NowValue, plain.Outcome.AfterValue));
        Assert.Empty(plain.Outcome.Warnings);
        plain.WidthField.Text = "90";
        Assert.Equal(["90 × 54 is not a power of two."], plain.Outcome.Warnings);
        plain.Close();
        harness.Settle();

        // A texture that already is a power of two has nothing to round.
        harness.ViewModel.SelectTexture(1 - odd);
        harness.Settle();
        dialog = (TextureResizeDialog)harness.Window.OpenToolDialog(TextureTool.PowerOfTwo);
        harness.Settle();
        Assert.False(dialog.ApplyEnabled);
    }

    [AvaloniaFact]
    public void ResizingSeveralTexturesScalesEachFromItsOwnSize()
    {
        TextureWindowHarness harness = Opened(Solid("wide", 256, 64), Solid("odd", 100, 60));
        harness.ViewModel.SelectAllTextures();
        harness.Settle();
        var dialog = (TextureResizeDialog)harness.Window.OpenToolDialog(TextureTool.Resize);
        harness.Settle();
        // Several open in percent, at what they are; the header counts them and gives their sizes.
        Assert.Equal("RESIZE 2 TEXTURES", dialog.Heading);
        Assert.Equal(("2 textures", "100 × 60 to 256 × 64"), (dialog.Summary.NameShown, dialog.Summary.FactShown));
        Assert.Equal(HikariHopper.Textures.ResizeUnit.Percent, dialog.Unit);
        Assert.Equal(("100", "100"), (dialog.WidthField.Text, dialog.HeightField.Text));
        Assert.False(dialog.ApplyEnabled);
        dialog.HalfButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(("50", "50"), (dialog.WidthField.Text, dialog.HeightField.Text));
        Assert.Equal(("100 × 60 to 256 × 64", "50 × 30 to 128 × 32"), (dialog.Outcome.NowValue, dialog.Outcome.AfterValue));
        Assert.Equal(["1 of 2 will not be a power of two."], dialog.Outcome.Warnings);
        Assert.True(dialog.ApplyEnabled);
        dialog.Apply();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (harness.ViewModel.OperationBusy && clock.ElapsedMilliseconds < 10_000)
            harness.Settle();
        harness.Settle();
        Assert.Equal([("odd", 50, 30), ("wide", 128, 32)],
            harness.ViewModel.SelectionFacts.Select(each => (each.Name, each.Width, each.Height)).OrderBy(each => each.Name));

        // In pixels a quick size goes back to percent, where each keeps its shape; typed pixels set them all to one size.
        dialog = (TextureResizeDialog)harness.Window.OpenToolDialog(TextureTool.Resize);
        harness.Settle();
        dialog.SetUnit(HikariHopper.Textures.ResizeUnit.Pixels);
        dialog.DoubleButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(HikariHopper.Textures.ResizeUnit.Percent, dialog.Unit);
        Assert.Equal(("200", "200"), (dialog.WidthField.Text, dialog.HeightField.Text));
        dialog.SetUnit(HikariHopper.Textures.ResizeUnit.Pixels);
        dialog.SetLocked(false);
        dialog.WidthField.Text = "64";
        dialog.HeightField.Text = "64";
        Assert.Equal("64 × 64", dialog.Outcome.AfterValue);
    }

    [AvaloniaFact]
    public void FormatDialogSaysWhatEachFormatCostsAndWhatTheChangeLoses()
    {
        // 256 × 64, uncompressed, half transparent.
        TextureWindowHarness harness = Opened(TextureTestKit.Bgra("wide", 256, 64, [40, 80, 160, 128]));
        var dialog = (TextureFormatDialog)harness.Window.OpenToolDialog(TextureTool.Format);
        harness.Settle();
        Assert.Equal("CHANGE FORMAT", dialog.Heading);
        // The header has the name and the format now; the dropdown opens on it.
        Assert.Equal(("wide", "ARGB 32-bit (A8R8G8B8)"), (dialog.Summary.NameShown, dialog.Summary.FactShown));
        Assert.Equal("A8R8G8B8", dialog.TargetName);
        Assert.True(dialog.FormatCombo.IsFocused, $"focused: {harness.Host.FocusManager?.GetFocusedElement()}");
        // Each format says what it costs and keeps, in the list and, for the one picked, in the box.
        var options = dialog.FormatCombo.Items.Cast<FlatComboOption>().ToDictionary(option => (string)option.Value!, option => option.Note);
        Assert.Equal("4 bpp · no alpha", options["BC1"]);
        Assert.Equal("8 bpp · sharp alpha", options["BC2"]);
        Assert.Equal("8 bpp · alpha", options["BC3"]);
        Assert.Equal("4 bpp · one channel", options["BC4"]);
        Assert.Equal("8 bpp · two channels", options["BC5"]);
        Assert.Equal("8 bpp · alpha", options["BC7"]);
        Assert.Equal("32 bpp · alpha", options["A8R8G8B8"]);
        Assert.Equal("32 bpp · alpha", dialog.FormatCombo.CurrentNote);
        // Open, every row shows its own.
        dialog.FormatCombo.IsDropDownOpen = true;
        harness.Settle();
        FlatComboBoxItem[] rows = [.. dialog.FormatCombo.GetRealizedContainers().OfType<FlatComboBoxItem>()];
        Assert.Equal(7, rows.Length);
        Assert.All(rows, row => Assert.True(row.NoteShown, row.Label));
        Assert.Equal("4 bpp · no alpha", rows.Single(row => row.Label == "DXT1 (BC1)").Note);
        dialog.FormatCombo.IsDropDownOpen = false;
        harness.Settle();
        // An uncompressed format has no quality to pick.
        Assert.False(dialog.QualitySwitch.IsVisible);
        double plain = dialog.BodyHeight;

        // To DXT5: an eighth of the bytes a pixel, the chain's third more, and a quality to pick.
        dialog.FormatCombo.SelectedIndex = dialog.FormatCombo.Items.Cast<FlatComboOption>().ToList().FindIndex(option => Equals(option.Value, "BC3"));
        Assert.True(dialog.QualitySwitch.IsVisible);
        Assert.True(dialog.BodyHeight > plain);
        Assert.Equal(0.7, dialog.Quality);
        dialog.QualitySwitch.Pick(2);
        Assert.Equal(1.0, dialog.Quality);
        Assert.Equal(("ARGB 32-bit (A8R8G8B8)", "DXT5 (BC3)"), (dialog.Outcome.NowValue, dialog.Outcome.AfterValue));
        long now = harness.ViewModel.SelectionFacts[0].DataSize;
        long after = HikariHopper.Textures.ResizePlan.EstimatedSize(256, 64, TextureFormat.BC3Unorm, harness.ViewModel.EstimatedMipCount(256, 64, 4));
        Assert.Equal((Core.Formatting.FormatSize(now), Core.Formatting.FormatSize(after)), (dialog.Outcome.NowMemory, dialog.Outcome.AfterMemory));
        Assert.True(dialog.Outcome.Saves);
        Assert.Empty(dialog.Outcome.Warnings);
        // Without mipmaps, the full size alone.
        dialog.MipCombo.SelectedIndex = 0;
        Assert.Equal(Core.Formatting.FormatSize(256 * 64), dialog.Outcome.AfterMemory);
        dialog.MipCombo.SelectedIndex = 3;

        // A format that loses what the texture has says so: DXT1 its alpha, the one and two channel formats its colour.
        void Pick(string name) => dialog.FormatCombo.SelectedIndex = dialog.FormatCombo.Items.Cast<FlatComboOption>().ToList().FindIndex(option => Equals(option.Value, name));
        Pick("BC1");
        Assert.Equal(["DXT1 (BC1) has no alpha here, and this texture uses it."], dialog.Outcome.Warnings);
        Pick("BC4");
        Assert.Equal(["ATI1 (BC4) keeps the red channel only."], dialog.Outcome.Warnings);
        Pick("BC5");
        Assert.Equal(["ATI2 (BC5) keeps red and green only, as a normal map needs."], dialog.Outcome.Warnings);

        // Applied, it is that format, with its chain.
        Pick("BC3");
        dialog.Apply();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (harness.ViewModel.OperationBusy && clock.ElapsedMilliseconds < 10_000)
            harness.Settle();
        harness.Settle();
        Assert.Equal("DXT5 (BC3)", harness.ViewModel.SelectedFormat);
        Assert.Equal(harness.ViewModel.EstimatedMipCount(256, 64, 4), harness.ViewModel.MipCount);
        Assert.Equal(after, harness.ViewModel.SelectionFacts[0].DataSize);

        // An opaque texture loses nothing to DXT1.
        TextureWindowHarness opaque = Opened(Solid("solid", 64, 64));
        var second = (TextureFormatDialog)opaque.Window.OpenToolDialog(TextureTool.Format);
        opaque.Settle();
        second.FormatCombo.SelectedIndex = second.FormatCombo.Items.Cast<FlatComboOption>().ToList().FindIndex(option => Equals(option.Value, "BC1"));
        Assert.Empty(second.Outcome.Warnings);
    }

    [AvaloniaFact]
    public void MipmapsDialogMakesTheChainOrDropsIt()
    {
        TextureWindowHarness harness = Opened(Solid("wide", 256, 64));
        string filter = TextureFilterCombo.Remembered;
        try
        {
            var dialog = (TextureMipmapsDialog)harness.Window.OpenToolDialog(TextureTool.Mipmaps);
            harness.Settle();
            Assert.Equal("MIPMAPS", dialog.Heading);
            Assert.Equal(("wide", "1 mip"), (dialog.Summary.NameShown, dialog.Summary.FactShown));
            Assert.True(dialog.MipCombo.IsFocused, $"focused: {harness.Host.FocusManager?.GetFocusedElement()}");
            int full = harness.ViewModel.EstimatedMipCount(256, 64, 4);
            Assert.Equal(("1 mip", $"{full} mips"), (dialog.Outcome.NowValue, dialog.Outcome.AfterValue));
            // It grows: the larger bar is the one after, and no saving is drawn.
            Assert.Equal(1, dialog.Outcome.Bars.After);
            Assert.True(dialog.Outcome.Bars.Now < 1);
            Assert.False(dialog.Outcome.Saves);
            // Further down is more levels.
            dialog.MipCombo.SelectedIndex = 1;
            Assert.Equal($"{harness.ViewModel.EstimatedMipCount(256, 64, 1)} mips", dialog.Outcome.AfterValue);
            dialog.MipCombo.SelectedIndex = 3;
            dialog.FilterCombo.SelectedIndex = 3;
            Assert.Equal("box", dialog.FilterCombo.CurrentValue);
            dialog.Apply();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (harness.ViewModel.OperationBusy && clock.ElapsedMilliseconds < 10_000)
                harness.Settle();
            harness.Settle();
            Assert.Equal(full, harness.ViewModel.MipCount);

            // The filter applied with is the one the next dialog opens on, and the one Change format uses.
            Assert.Equal("box", TextureFilterCombo.Remembered);
            var resize = (TextureResizeDialog)harness.Window.OpenToolDialog(TextureTool.Resize);
            harness.Settle();
            Assert.Equal("box", resize.FilterCombo.CurrentValue);
            resize.Close();
            harness.Settle();

            // None drops the chain: the full size alone is left.
            dialog = (TextureMipmapsDialog)harness.Window.OpenToolDialog(TextureTool.Mipmaps);
            harness.Settle();
            Assert.Equal($"{full} mips", dialog.Summary.FactShown);
            dialog.MipCombo.SelectedIndex = 0;
            Assert.Equal(($"{full} mips", "1 mip"), (dialog.Outcome.NowValue, dialog.Outcome.AfterValue));
            Assert.True(dialog.Outcome.Saves);
            dialog.Apply();
            clock.Restart();
            while (harness.ViewModel.OperationBusy && clock.ElapsedMilliseconds < 10_000)
                harness.Settle();
            harness.Settle();
            Assert.Equal(1, harness.ViewModel.MipCount);
            Assert.Equal((256, 64), (harness.ViewModel.SelectedWidth, harness.ViewModel.SelectedHeight));
        }
        finally
        {
            TextureFilterCombo.Remember(filter);
        }
        // Several chains are said by their range.
        Assert.Equal("1 to 9 mips", TextureMipmapsDialog.Chains([9, 1, 4]));
        Assert.Equal("7 mips", TextureMipmapsDialog.Chains([7, 7]));
    }

    [AvaloniaFact]
    public void PasteDialogValidatesTheNewName()
    {
        TextureWindowHarness harness = Opened();
        harness.ViewModel.SelectAllTextures();
        harness.Clipboard.SetImageAsync(TextureTestKit.Solid(8, 4, 1, 2, 3, 255)).Wait();
        harness.Key(Key.V, RawInputModifiers.Control);
        harness.Settle();
        TexturePasteDialog dialog = Assert.IsType<TexturePasteDialog>(harness.Window.PasteDialog);
        Assert.False(dialog.ReplaceMode);
        Assert.Equal("PASTE IMAGE", dialog.Heading);
        // The header says what is on the clipboard. With nothing to replace there is no choice to show: a name, focused.
        Assert.Equal("8 × 4", dialog.SizeText.Text);
        Assert.False(dialog.ModeSwitch.IsVisible);
        Assert.True(dialog.NameField.IsFocused);
        Assert.Equal("Name", dialog.NameLabel.Text);
        Assert.Equal("pasted_texture", dialog.NameField.Text);
        Assert.True(dialog.ApplyEnabled);
        double plain = dialog.BodyHeight;
        dialog.NameField.Text = "TWO";
        Assert.False(dialog.ApplyEnabled);
        Assert.Equal("A texture with this name already exists", dialog.ErrorShown);
        Assert.True(dialog.ErrorHost.IsVisible);
        Assert.True(dialog.NameField.Invalid);
        Assert.True(dialog.BodyHeight > plain);
        harness.Key(Key.Escape);
        harness.Settle();
        Assert.False(dialog.IsOpen);
        Assert.False(harness.ViewModel.PastePending);
    }

    [AvaloniaFact]
    public void PasteOverASingleSelectionOffersReplace()
    {
        TextureWindowHarness harness = Opened();
        harness.Clipboard.SetImageAsync(TextureTestKit.Solid(8, 4, 1, 2, 3, 255)).Wait();
        harness.ViewModel.RequestPasteImage().Wait();
        harness.Settle();
        TexturePasteDialog dialog = harness.Window.PasteDialog!;
        // Over one texture, replacing it is the choice the switch opens on: it names the texture, with no field.
        Assert.True(dialog.ReplaceMode);
        Assert.True(dialog.ModeSwitch.IsVisible);
        Assert.Equal(0, dialog.ModeSwitch.SelectedIndex);
        Assert.True(dialog.ModeSwitch.IsFocused);
        Assert.Equal("Replaces", dialog.NameLabel.Text);
        Assert.True(dialog.TargetText.IsVisible);
        Assert.Equal(harness.ViewModel.SelectedName, dialog.TargetText.Text);
        Assert.False(dialog.NameField.IsVisible);
        Assert.True(dialog.ApplyEnabled);
        // As a new texture, it asks for a name, starting from the usual one.
        dialog.ModeSwitch.Pick(1);
        Assert.False(dialog.ReplaceMode);
        Assert.Equal("Name", dialog.NameLabel.Text);
        Assert.True(dialog.NameField.IsVisible);
        Assert.False(dialog.TargetText.IsVisible);
        Assert.Equal("pasted_texture", dialog.NameField.Text);
        // And back, applied: the texture keeps its name and takes the image.
        string name = harness.ViewModel.SelectedName;
        dialog.ModeSwitch.Pick(0);
        Assert.True(dialog.ReplaceMode);
        dialog.Apply();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (harness.ViewModel.OperationBusy && clock.ElapsedMilliseconds < 10_000)
            harness.Settle();
        harness.Settle();
        Assert.Equal(name, harness.ViewModel.SelectedName);
        Assert.Equal((8, 4), (harness.ViewModel.SelectedWidth, harness.ViewModel.SelectedHeight));
    }

    [AvaloniaFact]
    public void DroppingImagesWithClashingNamesAsksFirst()
    {
        using var folder = new TempFolder();
        string clash = TextureTestKit.ImageFile(folder.File("two.png"));
        TextureWindowHarness harness = Opened();
        var point = new Point(ViewportLeft + 300, ViewportTop + 200);
        harness.DragEnter(point.X, point.Y, clash);
        Assert.True(harness.Window.DropArea.OverlayVisible);
        harness.Drop(point.X, point.Y, clash);
        harness.Settle();
        Assert.False(harness.Window.DropArea.OverlayVisible);
        TextureImportDialog dialog = Assert.IsType<TextureImportDialog>(harness.Window.ImportDialog);
        // One image, which replaces the texture of its name.
        Assert.Equal("IMPORT 1 IMAGE", dialog.Heading);
        Assert.Empty(dialog.NewNames);
        Assert.Equal(["two"], dialog.ReplacedNames);
        Assert.Empty(dialog.NotesShown);
        harness.Key(Key.Escape);
        harness.Settle();
        Assert.False(harness.ViewModel.ImportConfirmationPending);
        Assert.Null(harness.Window.ImportDialog);

        // Several: the new ones and the ones that replace a texture, by name, and a line for files that share a name.
        using var second = new TempFolder();
        string[] files =
        [
            TextureTestKit.ImageFile(folder.File("one.png")),
            TextureTestKit.ImageFile(second.File("ONE.png")),
            TextureTestKit.ImageFile(folder.File("decal.png")),
            TextureTestKit.ImageFile(folder.File("trim.png")),
            clash,
        ];
        Assert.True(harness.ViewModel.ImportDroppedImages(files));
        harness.Settle();
        dialog = Assert.IsType<TextureImportDialog>(harness.Window.ImportDialog);
        Assert.Equal("IMPORT 5 IMAGES", dialog.Heading);
        Assert.Equal(["decal", "trim"], dialog.NewNames);
        Assert.Equal(["one", "two"], dialog.ReplacedNames);
        Assert.Equal(["More than one file is named one: the last one wins."], dialog.NotesShown);
        Assert.True(dialog.ApplyEnabled);
        harness.Key(Key.Escape);
        harness.Settle();
        Assert.Null(harness.Window.ImportDialog);
    }

    [AvaloniaFact]
    public void ImagesThatArentOnDiskAreCopiedInAndImported()
    {
        using var folder = new TempFolder();
        byte[] png = File.ReadAllBytes(TextureTestKit.ImageFile(folder.File("source.png")));
        TextureWindowHarness harness = Opened();
        var point = new Point(ViewportLeft + 300, ViewportTop + 200);
        harness.DragEnter(point.X, point.Y, MemoryStorageFile.Create("from_browser.png", png));
        Assert.True(harness.Window.DropArea.OverlayVisible);
        harness.Drop(point.X, point.Y, MemoryStorageFile.Create("from_browser.png", png));
        harness.Settle();
        Assert.Contains("from_browser", harness.ViewModel.Dictionary!.Names);
        Assert.Equal((8, 4), (harness.ViewModel.SelectedWidth, harness.ViewModel.SelectedHeight));

        // Something that isn't an image is still refused.
        harness.DragEnter(point.X, point.Y, MemoryStorageFile.Create("notes.txt", [1, 2, 3]));
        Assert.False(harness.Window.DropArea.OverlayVisible);
    }

    [AvaloniaFact]
    public void TheFileMenuAndCtrlIImportImages()
    {
        using var folder = new TempFolder();
        TextureWindowHarness harness = Opened();
        var dialogs = (FakeDialogs)harness.ViewModel.Dialogs;
        RetroMenuItem import = harness.Window.MenuRow.FileMenu.Items.OfType<RetroMenuItem>().Single(item => item.Text == "Import images…");
        Assert.Equal("Ctrl+I", import.ShortcutText);
        Assert.True(import.IsEnabled);
        dialogs.OpenFiles.Add(TextureTestKit.ImageFile(folder.File("from_menu.png")));
        import.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        harness.Settle();
        Assert.Contains("from_menu", harness.ViewModel.Dictionary!.Names);

        dialogs.OpenFiles.Clear();
        dialogs.OpenFiles.Add(TextureTestKit.ImageFile(folder.File("from_keys.png")));
        harness.Key(Key.I, RawInputModifiers.Control);
        harness.Settle();
        Assert.Contains("from_keys", harness.ViewModel.Dictionary!.Names);
        Assert.Equal(["Import images", "Import images"], dialogs.Titles);
    }

    [AvaloniaFact]
    public void DropAreaRefusesNonImagesAndOpenDialogs()
    {
        using var folder = new TempFolder();
        File.WriteAllText(folder.File("notes.txt"), "x");
        TextureWindowHarness harness = Opened();
        harness.DragEnter(700, 300, folder.File("notes.txt"));
        Assert.False(harness.Window.DropArea.OverlayVisible);
        harness.Window.OpenToolDialog(TextureTool.Mipmaps);
        Assert.False(harness.Window.DropArea.DropEnabled);
    }

    [AvaloniaFact]
    public void ThePreviewToolbarGroupsItsControlsAndOffersZoomPresets()
    {
        TextureWindowHarness harness = Opened(Solid("square", 100, 100));
        TexturePreviewToolbar toolbar = harness.Window.Preview.Toolbar;
        TexturePreview preview = harness.Window.Preview;

        // The grid, zoom and view lock have their own wells alongside the three switches.
        Assert.Equal(3, toolbar.GetVisualDescendants().OfType<Border>().Count(border => border.Classes.Contains("well")));
        Assert.Equal(3, toolbar.GetVisualDescendants().OfType<SegmentedSwitch>().Count());

        // The channel: the raised segment under the one shown, each letter in its own colour, full strength
        // when it is shown; a click on another channel shows it.
        Assert.Equal(0, toolbar.ChannelSwitch.SelectedIndex);
        Assert.Equal(Ui.Theme.Text, toolbar.ChannelSwitch.InkOf(0));
        Assert.Equal(Avalonia.Media.Color.Parse("#B8E8837E"), Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(toolbar.ChannelSwitch.InkOf(1)).Color);
        double middle = toolbar.ChannelSwitch.Bounds.Height / 2;
        Point onRed = toolbar.ChannelSwitch.TranslatePoint(new Point(toolbar.ChannelSwitch.SideStart(1) + 8, middle), harness.Window)!.Value;
        harness.Click(onRed.X, onRed.Y);
        harness.Settle();
        Assert.Equal("r", harness.ViewModel.Channel);
        Assert.Equal(1, toolbar.ChannelSwitch.SelectedIndex);
        Assert.Equal(Avalonia.Media.Color.Parse("#E8837E"), Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(toolbar.ChannelSwitch.InkOf(1)).Color);
        harness.ViewModel.SetChannel("a");
        harness.Settle();
        Assert.Equal(4, toolbar.ChannelSwitch.SelectedIndex);

        // Smooth / Pixels: a click on Pixels moves the raised segment there; a click on the side in use
        // changes nothing.
        Assert.True(preview.FilteredPreview);
        Assert.True(toolbar.SmoothSelected);
        Assert.Equal(0, toolbar.FilterSwitch.SegmentOffset, 3);
        Point onSmooth = toolbar.FilterSwitch.TranslatePoint(new Point(8, middle), harness.Window)!.Value;
        Point onPixels = toolbar.FilterSwitch.TranslatePoint(new Point(toolbar.FilterSwitch.Bounds.Width - 8, middle), harness.Window)!.Value;
        harness.Click(onSmooth.X, onSmooth.Y);
        harness.Settle();
        Assert.True(preview.FilteredPreview);
        harness.Click(onPixels.X, onPixels.Y);
        harness.Settle();
        Assert.False(preview.FilteredPreview);
        Assert.False(toolbar.SmoothSelected);
        TestWait.Pump(250);
        Assert.Equal(toolbar.FilterSwitch.Sides[0].Width, toolbar.FilterSwitch.SegmentOffset, 3);
        toolbar.FilterSwitch.Focus();
        harness.Key(Key.Space);
        Assert.True(preview.FilteredPreview);
        harness.Key(Key.Right);
        Assert.False(preview.FilteredPreview);
        harness.Key(Key.Left);
        Assert.True(preview.FilteredPreview);

        // Fit / 1:1: on Fit while the texture fits, on 1:1 at actual size, and on neither at any other zoom.
        Assert.True(preview.FitMode);
        Assert.Equal(0, toolbar.FitSwitch.SelectedIndex);
        Point onActual = toolbar.FitSwitch.TranslatePoint(new Point(toolbar.FitSwitch.Bounds.Width - 8, middle), harness.Window)!.Value;
        harness.Click(onActual.X, onActual.Y);
        harness.Settle();
        Assert.False(preview.FitMode);
        Assert.Equal(1, preview.DisplayScale, 6);
        Assert.Equal(1, toolbar.FitSwitch.SelectedIndex);
        // A zoom that only rounds to 100% is not actual size.
        preview.Viewport.ZoomBy(0.997);
        harness.Settle();
        Assert.Equal("100%", toolbar.ZoomButton.Text);
        Assert.Equal(-1, toolbar.FitSwitch.SelectedIndex);
        preview.Viewport.ZoomBy(2);
        harness.Settle();
        Assert.Equal(-1, toolbar.FitSwitch.SelectedIndex);
        toolbar.FitSwitch.Focus();
        harness.Key(Key.Space);
        harness.Settle();
        Assert.True(preview.FitMode);

        // The zoom readout opens the presets, centred under it: zooms only, the current one checked, none
        // while the texture fits at some other zoom. Picking one zooms exactly there.
        toolbar.OpenZoomPresets();
        harness.Settle();
        RetroMenu menu = toolbar.PresetsMenu!;
        Assert.True(menu.IsOpen);
        RetroMenuItem[] items = [.. menu.Items.OfType<RetroMenuItem>()];
        Assert.Equal(["25%", "50%", "100%", "200%", "400%", "800%"], items.Select(item => item.Text));
        Assert.Empty(menu.Items.OfType<RetroMenuSeparator>());
        Assert.DoesNotContain(items, item => item.IsChecked);
        RetroMenuFrame frame = menu.GetVisualDescendants().OfType<RetroMenuFrame>().First();
        PixelPoint frameCentre = frame.PointToScreen(new Point(frame.Bounds.Width / 2, 0));
        PixelPoint readoutCentre = toolbar.ZoomButton.PointToScreen(new Point(toolbar.ZoomButton.Bounds.Width / 2, toolbar.ZoomButton.Bounds.Height));
        Assert.InRange(frameCentre.X - readoutCentre.X, -1, 1);
        Assert.InRange(frameCentre.Y - readoutCentre.Y, 0, 8);
        items[3].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        harness.Settle();
        Assert.Equal(2, preview.DisplayScale, 6);
        Assert.False(preview.FitMode);
        Assert.Equal("200%", toolbar.ZoomButton.Text);
        menu.Close();
        harness.Settle();
        toolbar.OpenZoomPresets();
        harness.Settle();
        Assert.True(items[3].IsChecked);
        Assert.Single(items, item => item.IsChecked);
        menu.Close();

        // At minimum window width with the rail fully expanded, both ends must still be reachable.
        harness.Host.Width = 940;
        harness.Window.SplitGrid.ColumnDefinitions[0].Width = new GridLength(440);
        harness.Settle();
        Assert.True(toolbar.ChannelSwitch.TranslatePoint(default, toolbar)!.Value.X >= 0);
        var padlock = toolbar.ViewLockButton;
        Assert.True(padlock.TranslatePoint(new Point(padlock.Bounds.Width, 0), toolbar)!.Value.X <= toolbar.Bounds.Width);
    }

    [AvaloniaFact]
    public void AMenusTitleClosesItAndTheKeysMoveThroughTheMenus()
    {
        TextureWindowHarness harness = Opened();
        var row = harness.Window.MenuRow;
        int opened = 0;
        row.FileMenu.Opened += (_, _) => opened++;
        // A click on the open menu's title closes it, rather than closing and opening it again.
        harness.Click(22, 42);
        Assert.True(row.FileMenu.IsOpen);
        harness.Click(22, 42);
        Assert.False(row.FileMenu.IsOpen);
        Assert.Equal(1, opened);
        // Opened with the pointer, Down lights its first item that can be used, Right opens Edit beside it, and Left
        // goes round from File to Edit too; Escape closes it.
        harness.Click(22, 42);
        harness.Key(Key.Down);
        harness.Settle();
        Assert.Single(row.FileMenu.Items.OfType<RetroMenuItem>(), item => item.Highlighted);
        harness.Key(Key.Right);
        harness.Settle();
        Assert.True(row.EditMenu.IsOpen);
        Assert.False(row.FileMenu.IsOpen);
        harness.Key(Key.Right);
        harness.Settle();
        Assert.True(row.FileMenu.IsOpen);
        harness.Key(Key.Left);
        harness.Settle();
        Assert.True(row.EditMenu.IsOpen);
        harness.Key(Key.Escape);
        harness.Settle();
        Assert.False(row.MenuOpen);
    }

    [AvaloniaFact]
    public void MenusOpenUnderTheirTitlesAndStayInsideTheWindow()
    {
        TextureWindowHarness harness = Opened();
        harness.Click(22, 42);
        Assert.True(harness.Window.MenuRow.FileMenu.IsOpen);
        Assert.True(harness.Window.MenuRow.FileButton.MenuOpen);
        // Pointing at the other title opens its menu instead, and back again.
        MenuBarButton edit = harness.Window.MenuRow.EditButton;
        harness.MouseMove(edit.TranslatePoint(new Point(edit.Bounds.Width / 2, edit.Bounds.Height / 2), harness.Window)!.Value);
        harness.Settle();
        Assert.True(harness.Window.MenuRow.EditMenu.IsOpen);
        Assert.False(harness.Window.MenuRow.FileMenu.IsOpen);
        Assert.True(edit.MenuOpen);
        Assert.False(harness.Window.MenuRow.FileButton.MenuOpen);
        MenuBarButton file = harness.Window.MenuRow.FileButton;
        harness.MouseMove(file.TranslatePoint(new Point(file.Bounds.Width / 2, file.Bounds.Height / 2), harness.Window)!.Value);
        harness.Settle();
        Assert.True(harness.Window.MenuRow.FileMenu.IsOpen);
        Assert.False(harness.Window.MenuRow.EditMenu.IsOpen);
        harness.Window.MenuRow.CloseMenus();
        Size size = RetroMenuPlacement.MenuSize(harness.Window.Rail.ContextMenuPopup);
        Assert.Equal(new Size(Ui.Theme.MenuWidth, 8 + 9 * Ui.Theme.MenuItemHeight + 2 * Ui.Theme.MenuSeparatorHeight), size);
    }

    [AvaloniaFact]
    public void TheTextureMenuGroupsItsActionsWithResizeAndFormatOpeningTheirOptions()
    {
        TextureWindowHarness harness = Opened(Solid("square", 100, 100));
        TextureContextMenu menu = harness.Window.Rail.ContextMenuPopup;
        string[] Labels(ItemsControl items) => [.. items.Items.Select(item => item is RetroMenuItem entry ? entry.Text : "—")];

        // The clipboard and replacing, then editing, then the texture's own actions; every row has an icon.
        Assert.Equal(["Copy image", "Paste…", "Replace from image…", "—", "Resize", "Recalculate mipmaps…", "Format", "—", "Extract DDS…", "Rename…", "Remove"],
            Labels(menu));
        Assert.All(menu.Items.OfType<RetroMenuItem>(), item => Assert.NotEqual("", item.IconName));
        Assert.Equal(["To a size…", "To power of 2…"], Labels(menu.ResizeMenu));
        Assert.Equal(["Change format…", "Optimize compression"], Labels(menu.FormatMenu));
        Assert.DoesNotContain(Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(menu).OfType<RetroMenuItem>(), item => item.Text.Contains("alpha", StringComparison.OrdinalIgnoreCase));

        // The options inside the submenus still open their dialogs.
        var asked = new List<string>();
        menu.ResizeRequested += (_, _) => asked.Add("resize");
        menu.PowerOfTwoRequested += (_, _) => asked.Add("pow2");
        menu.FormatRequested += (_, _) => asked.Add("format");
        foreach (RetroMenuItem item in new[] { menu.ResizeItem, menu.PowerOfTwoItem, menu.FormatItem })
            item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal(["resize", "pow2", "format"], asked);
    }

    [AvaloniaFact]
    public void QtCentringAndRasterRules()
    {
        // anchors.centerIn: an odd width takes the larger half.
        Assert.Equal(549, QtCenterPanel.Offset(1250, 151));
        Assert.Equal(550, QtCenterPanel.Offset(1250, 150));
        // An unantialiased edge at .5 starts on that pixel.
        Assert.Equal(new Rect(8, 8, 3, 3), QtRaster.SnapRect(8.5, 8.5, 3, 3));
        Assert.Equal(3, QtRaster.JsRound(2.5));
    }

    // Pumps the UI until the condition holds, or fails after a few seconds.
    private static void Until(Func<bool> condition, string what)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"Timed out waiting for {what}");
            TextureWindowHarness.Pump();
        }
    }

    [AvaloniaFact]
    public void ALongImportShowsItsProgressAndCancelAddsNothing()
    {
        using var folder = new TempFolder();
        string[] files = [TextureTestKit.ImageFile(folder.File("alpha.png")), TextureTestKit.ImageFile(folder.File("beta.png")),
            TextureTestKit.ImageFile(folder.File("gamma.png"))];
        TextureWindowHarness harness = Opened();
        TimeSpan delay = TextureEditor.WorkOverlayDelay;
        TextureEditor.WorkOverlayDelay = TimeSpan.Zero;
        // Each file waits to be let through, one at a time, so the import can be seen part way.
        harness.ViewModel.ImportWorkers = 1;
        using var gate = new SemaphoreSlim(0);
        harness.ViewModel.ReadImportImage = path =>
        {
            Assert.True(gate.Wait(TimeSpan.FromSeconds(10)));
            return TextureImport.ReadTextureImage(path);
        };
        try
        {
            string[] before = [.. harness.ViewModel.Dictionary!.Names];
            Assert.True(harness.ViewModel.ImportDroppedImages(files));
            LoadingOverlay overlay = harness.Window.WorkOverlay;
            Until(() => overlay.IsVisible, "the overlay");
            Assert.Equal("IMPORTING TEXTURES", overlay.Title);
            Assert.Equal("alpha.png", overlay.Detail);
            Assert.Equal("1/3", overlay.ProgressText);
            Assert.True(overlay.Bar.IsVisible);
            Assert.Equal(0, overlay.Fill.Width);
            Assert.True(overlay.CancelButton.IsVisible && overlay.CancelButton.IsEnabled);

            gate.Release();
            Until(() => overlay.ProgressText == "2/3", "the second file");
            Assert.Equal("beta.png", overlay.Detail);
            Assert.Equal((LoadingOverlay.BarWidth - 2) / 3, overlay.Fill.Width, 3);

            // Cancel stops it once the file in hand is read, and the dictionary is as it was.
            overlay.CancelButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.False(overlay.CancelButton.IsEnabled);
            gate.Release(3);
            Until(() => !overlay.IsVisible, "the overlay to go");
            harness.Settle();
            Assert.Equal(before, harness.ViewModel.Dictionary!.Names);
            Assert.Null(harness.ViewModel.Work);
            Assert.False(harness.ViewModel.OperationBusy);
            Assert.False(overlay.Train.Animating);
        }
        finally
        {
            TextureEditor.WorkOverlayDelay = delay;
        }
    }

    [AvaloniaFact]
    public void ACancelAcceptedAfterTheLastFileIsReadStillAddsNothing()
    {
        using var folder = new TempFolder();
        TextureWindowHarness harness = Opened();
        string[] before = [.. harness.ViewModel.Dictionary!.Names];
        Assert.True(harness.ViewModel.ImportDroppedImages([TextureTestKit.ImageFile(folder.File("late.png"))]));
        // The worker is done and its result posted, but the UI has not taken it yet when Cancel is clicked.
        Assert.True(harness.ViewModel.WaitForBackgroundWork(TimeSpan.FromSeconds(10)));
        Assert.True(harness.ViewModel.CancelWork());
        harness.Settle();
        Assert.Equal(before, harness.ViewModel.Dictionary!.Names);
        Assert.Null(harness.ViewModel.Work);
        Assert.False(harness.ViewModel.OperationBusy);
        Assert.False(harness.ViewModel.CanUndo);
    }

    [AvaloniaFact]
    public void AQuickImportNeverShowsTheOverlay()
    {
        using var folder = new TempFolder();
        TextureWindowHarness harness = Opened();
        bool shown = false;
        harness.Window.WorkOverlay.PropertyChanged += (_, e) =>
        {
            if (e.Property == Visual.IsVisibleProperty && harness.Window.WorkOverlay.IsVisible)
                shown = true;
        };
        Assert.True(harness.ViewModel.ImportDroppedImages([TextureTestKit.ImageFile(folder.File("quick.png"))]));
        harness.Settle();
        Assert.Contains("quick", harness.ViewModel.Dictionary!.Names);
        Assert.False(shown);
        Assert.False(harness.Window.WorkOverlay.IsVisible);
    }

    [AvaloniaFact]
    public void ATransformShowsItsProgressAndCancelChangesNothing()
    {
        TextureWindowHarness harness = Opened();
        TimeSpan delay = TextureEditor.WorkOverlayDelay;
        TextureEditor.WorkOverlayDelay = TimeSpan.Zero;
        using var gate = new SemaphoreSlim(0);
        try
        {
            DictionaryTexture[] before = [.. harness.ViewModel.Dictionary!.Textures];
            harness.ViewModel.SelectAllTextures();
            Assert.True(harness.ViewModel.StartTransform("Resizing", texture =>
            {
                Assert.True(gate.Wait(TimeSpan.FromSeconds(10)));
                return TextureTestKit.Read(TextureTestKit.Red(texture.Name));
            }));
            LoadingOverlay overlay = harness.Window.WorkOverlay;
            Until(() => overlay.IsVisible, "the overlay");
            Assert.Equal("RESIZING", overlay.Title);
            Assert.Equal(before[0].Name, overlay.Detail);
            Assert.Equal("1/3", overlay.ProgressText);
            gate.Release();
            Until(() => overlay.ProgressText == "2/3", "the second texture");
            Assert.Equal(before[1].Name, overlay.Detail);

            // Cancelled, the transform keeps none of what it made.
            overlay.CancelButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            gate.Release(3);
            Until(() => !overlay.IsVisible, "the overlay to go");
            harness.Settle();
            Assert.Equal(before, harness.ViewModel.Dictionary!.Textures);
            Assert.False(harness.ViewModel.Modified);
            Assert.Equal("Resizing cancelled: nothing was changed", harness.ViewModel.Status);
        }
        finally
        {
            TextureEditor.WorkOverlayDelay = delay;
        }
    }

    [AvaloniaFact]
    public void AnExtractShowsItsProgressAndCancelKeepsWhatItWrote()
    {
        using var folder = new TempFolder();
        TextureWindowHarness harness = Opened();
        TimeSpan delay = TextureEditor.WorkOverlayDelay;
        TextureEditor.WorkOverlayDelay = TimeSpan.Zero;
        using var gate = new SemaphoreSlim(0);
        var written = new List<string>();
        harness.ViewModel.Dialogs = new FakeDialogs { Folder = folder.Path };
        harness.ViewModel.ExportTexture = (texture, path) =>
        {
            Assert.True(gate.Wait(TimeSpan.FromSeconds(10)));
            lock (written)
                written.Add(texture.Name!);
        };
        try
        {
            _ = harness.ViewModel.ExtractAll();
            LoadingOverlay overlay = harness.Window.WorkOverlay;
            Until(() => overlay.IsVisible, "the overlay");
            Assert.Equal("EXTRACTING TEXTURES", overlay.Title);
            Assert.Equal("1/3", overlay.ProgressText);
            gate.Release();
            Until(() => overlay.ProgressText == "2/3", "the second texture");
            overlay.CancelButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            gate.Release(3);
            Until(() => !overlay.IsVisible, "the overlay to go");
            harness.Settle();
            // The texture in hand is finished; the rest aren't started, and what was written stays.
            Assert.Equal(2, written.Count);
            Assert.Equal("Extract cancelled: 2 of 3 textures were written", harness.ViewModel.Status);
        }
        finally
        {
            TextureEditor.WorkOverlayDelay = delay;
        }
    }

    [AvaloniaFact]
    public void ACancelAcceptedAfterTheLastTextureIsTransformedStillChangesNothing()
    {
        TextureWindowHarness harness = Opened();
        DictionaryTexture[] before = [.. harness.ViewModel.Dictionary!.Textures];
        harness.ViewModel.SelectAllTextures();
        Assert.True(harness.ViewModel.StartTransform("Resizing", texture => TextureTestKit.Read(TextureTestKit.Red(texture.Name))));
        // The worker is done and its result posted, but the UI has not taken it yet when Cancel is clicked.
        Assert.True(harness.ViewModel.WaitForBackgroundWork(TimeSpan.FromSeconds(10)));
        Assert.True(harness.ViewModel.CancelWork());
        harness.Settle();
        Assert.Equal(before, harness.ViewModel.Dictionary!.Textures);
        Assert.False(harness.ViewModel.Modified);
        Assert.Null(harness.ViewModel.Work);
        Assert.Equal("Resizing cancelled: nothing was changed", harness.ViewModel.Status);
    }

    [AvaloniaFact]
    public void AnExtractStopsWritingWhenTheDocumentCloses()
    {
        using var folder = new TempFolder();
        TextureWindowHarness harness = Opened();
        using var started = new SemaphoreSlim(0);
        using var gate = new SemaphoreSlim(0);
        int written = 0;
        harness.ViewModel.Dialogs = new FakeDialogs { Folder = folder.Path };
        harness.ViewModel.ExportTexture = (texture, path) =>
        {
            started.Release();
            Assert.True(gate.Wait(TimeSpan.FromSeconds(10)));
            Interlocked.Increment(ref written);
        };
        _ = harness.ViewModel.ExtractAll();
        Until(() => started.CurrentCount > 0, "the first texture");
        harness.ViewModel.CloseDocument();
        gate.Release(3);
        Assert.True(harness.ViewModel.WaitForBackgroundWork(TimeSpan.FromSeconds(10)));
        // The texture in hand finishes; none after it is written.
        Assert.Equal(1, written);
    }

    [AvaloniaFact]
    public void AnExtractThatFailsOddlyStillEndsAndSaysWhy()
    {
        using var folder = new TempFolder();
        TextureWindowHarness harness = Opened();
        harness.ViewModel.Dialogs = new FakeDialogs { Folder = folder.Path };
        harness.ViewModel.ExportTexture = (texture, path) => throw new OverflowException("too big");
        _ = harness.ViewModel.ExtractAll();
        harness.Settle();
        Assert.False(harness.ViewModel.OperationBusy);
        Assert.Null(harness.ViewModel.Work);
        Assert.Equal("Could not extract textures: too big", harness.ViewModel.Status);
    }

    [AvaloniaFact]
    public void AnExtractOfTexturesNamedAlikeButForCaseWritesNothing()
    {
        using var folder = new TempFolder();
        TextureWindowHarness harness = Opened();
        // A file can't carry these two (one lookup hash), but a dictionary in the editor can.
        harness.ViewModel.DictionaryLoaded(harness.ViewModel.Generation,
            TextureSet.Gta5([Solid("Foo", 4, 4), Solid("bar", 4, 4), Solid("foo", 4, 4)], GameTarget.Legacy));
        harness.ViewModel.Dialogs = new FakeDialogs { Folder = folder.Path };
        _ = harness.ViewModel.ExtractAll();
        harness.Settle();
        Assert.False(harness.ViewModel.OperationBusy);
        Assert.StartsWith("Could not extract textures: ", harness.ViewModel.Status);
        Assert.Contains("unique", harness.ViewModel.Status);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.Path));
    }

    [AvaloniaFact]
    public void APreviewThatLandsAfterAFailedExtractLeavesTheErrorOnShow()
    {
        using var folder = new TempFolder();
        TextureWindowHarness harness = Opened();
        harness.ViewModel.DictionaryLoaded(harness.ViewModel.Generation,
            TextureSet.Gta5([Solid("Foo", 4, 4), Solid("bar", 4, 4), Solid("foo", 4, 4)], GameTarget.Legacy));
        harness.Settle();
        // The thumbnails are made, so the only decode of bar now is its preview; it is held until the extract has failed.
        using var release = new ManualResetEventSlim();
        Func<DictionaryTexture, string, int, RgbaImage> decode = harness.ViewModel.DecodeImage;
        harness.ViewModel.DecodeImage = (texture, mode, mip) =>
        {
            if (texture.Name == "bar")
                Assert.True(release.Wait(TimeSpan.FromSeconds(10)));
            return decode(texture, mode, mip);
        };
        harness.ViewModel.SelectTexture(1);
        harness.ViewModel.Dialogs = new FakeDialogs { Folder = folder.Path };
        _ = harness.ViewModel.ExtractAll();
        Until(() => !harness.ViewModel.OperationBusy, "the extract to fail");
        Assert.StartsWith("Could not extract textures: ", harness.ViewModel.Status);
        release.Set();
        harness.Settle();
        Assert.Contains("/preview/1/", harness.ViewModel.PreviewUrl);
        Assert.StartsWith("Could not extract textures: ", harness.ViewModel.Status);
    }

    [AvaloniaFact]
    public void AnExtractOfSelectedTexturesWhoseFileNamesCollideWritesNothing()
    {
        // Lookup hashes fold only ASCII case, so these two differ there yet are one file name on Windows.
        using var folder = new TempFolder();
        TextureWindowHarness harness = Opened(Solid("Éclat", 4, 4), Solid("bar", 4, 4), Solid("éclat", 4, 4));
        harness.ViewModel.Dialogs = new FakeDialogs { Folder = folder.Path };
        harness.ViewModel.SelectAllTextures();
        _ = harness.ViewModel.ExtractSelected();
        harness.Settle();
        Assert.False(harness.ViewModel.OperationBusy);
        Assert.Equal("Could not extract textures: Texture filenames collide at 'éclat.dds'.", harness.ViewModel.Status);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.Path));
    }

    [AvaloniaFact]
    public void ASaveShowsTheTrainWithNothingToCountOrCancel()
    {
        using var folder = new TempFolder();
        TextureWindowHarness harness = Opened();
        TimeSpan delay = TextureEditor.WorkOverlayDelay;
        TextureEditor.WorkOverlayDelay = TimeSpan.Zero;
        using var gate = new SemaphoreSlim(0);
        harness.ViewModel.Dialogs = new FakeDialogs { SaveFile = folder.File("copy.ytd") };
        harness.ViewModel.WriteFile = (path, data) =>
        {
            Assert.True(gate.Wait(TimeSpan.FromSeconds(10)));
            File.WriteAllBytes(path, data);
        };
        try
        {
            _ = harness.ViewModel.SaveYtdAs();
            LoadingOverlay overlay = harness.Window.WorkOverlay;
            Until(() => overlay.IsVisible, "the overlay");
            Assert.Equal("SAVING", overlay.Title);
            Assert.Equal("copy.ytd", overlay.Detail);
            Assert.False(overlay.Bar.IsVisible);
            Assert.False(overlay.CancelButton.IsVisible);
            Assert.False(harness.ViewModel.CancelWork());
            gate.Release();
            Until(() => !overlay.IsVisible, "the overlay to go");
            harness.Settle();
            Assert.True(File.Exists(folder.File("copy.ytd")));
        }
        finally
        {
            TextureEditor.WorkOverlayDelay = delay;
        }
    }

    [AvaloniaFact]
    public void AnImportReadsSeveralImagesAtOnce()
    {
        using var folder = new TempFolder();
        string[] files = [TextureTestKit.ImageFile(folder.File("alpha.png")), TextureTestKit.ImageFile(folder.File("beta.png")),
            TextureTestKit.ImageFile(folder.File("gamma.png"))];
        TextureWindowHarness harness = Opened();
        // Each read waits until all three have started: it only finishes if they run side by side.
        harness.ViewModel.ImportWorkers = 3;
        using var together = new Barrier(3);
        harness.ViewModel.ReadImportImage = path =>
        {
            Assert.True(together.SignalAndWait(TimeSpan.FromSeconds(10)), "the images weren't read at the same time");
            return TextureImport.ReadTextureImage(path);
        };
        Assert.True(harness.ViewModel.ImportDroppedImages(files));
        harness.Settle();
        Assert.Equal(["alpha", "beta", "gamma", "one", "three", "two"], harness.ViewModel.Dictionary!.Names.Order());
    }

    [AvaloniaFact]
    public void When_images_read_side_by_side_fail_the_first_in_order_is_reported_and_nothing_is_added()
    {
        using var folder = new TempFolder();
        string[] files = [TextureTestKit.ImageFile(folder.File("alpha.png")), TextureTestKit.ImageFile(folder.File("beta.png")),
            TextureTestKit.ImageFile(folder.File("gamma.png"))];
        TextureWindowHarness harness = Opened();
        harness.ViewModel.ImportWorkers = 3;
        using var together = new Barrier(3);
        harness.ViewModel.ReadImportImage = path =>
        {
            together.SignalAndWait(TimeSpan.FromSeconds(10));
            // Gamma fails first in time; beta, before it in the files, is the one named.
            if (path.EndsWith("beta.png", StringComparison.Ordinal))
            {
                Thread.Sleep(50);
                throw new InvalidDataException("beta is broken");
            }
            if (path.EndsWith("gamma.png", StringComparison.Ordinal))
                throw new InvalidDataException("gamma is broken");
            return TextureImport.ReadTextureImage(path);
        };
        string[] before = [.. harness.ViewModel.Dictionary!.Names];
        Assert.True(harness.ViewModel.ImportDroppedImages(files));
        harness.Settle();
        Assert.Equal(before, harness.ViewModel.Dictionary!.Names);
        Assert.Equal("Import failed: beta.png: beta is broken", harness.ViewModel.Status);
        Assert.False(harness.ViewModel.OperationBusy);
    }
}
