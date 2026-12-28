using Avalonia.Input;
using Avalonia.Media.Imaging;
using CommonFury.Textures;
using FiveFury;
using FiveFury.Textures;
using FiveFury.Ytd;
using HikariHopper.Textures;
using HikariHopper.ViewModels;
using static HikariHopper.Tests.Textures.TextureTestKit;

namespace HikariHopper.Tests.Textures;

/// <summary>Ports of test_texture_viewer.py, test_texture_multiselection.py, test_texture_duplicates.py and
/// test_power_of_two_resize.py (view-model side).</summary>
public sealed class TextureViewerTests
{
    private static TextureViewerViewModel FiveTextures()
    {
        (int, int)[] sizes = [(30, 50), (16, 32), (100, 70), (8, 16), (16, 64)];
        return Loaded(TextureSet.Gta5(sizes.Select((size, index) =>
            Bgra($"texture_{index}", size.Item1, size.Item2, [0, 0, 255, 128])), GameTarget.Legacy));
    }

    [AvaloniaFact]
    public void ResolutionFilterFollowsEditsAndClearsOnClose()
    {
        var viewer = Loaded(Dictionary("paint", "trim"));
        viewer.ApplyFilters(new TextureFilters(null, new TextureSize(2, 2), null, null));
        Assert.Equal(2, viewer.VisibleTextures.Count);
        Assert.True(viewer.ResizeSelected(8, 8, "point", 4, true));
        Settle(viewer);
        Assert.Equal("trim", Assert.Single(viewer.VisibleTextures).Name);
        Assert.True(viewer.SelectionOutsideResults);
        Assert.False(viewer.CanEditSelection);
        Assert.True(viewer.Undo());
        Settle(viewer);
        Assert.Equal(2, viewer.VisibleTextures.Count);
        Assert.False(viewer.SelectionOutsideResults);
        viewer.CloseDocument();
        Assert.False(viewer.Filtering);
    }

    [AvaloniaFact]
    public void TextureSortingUsesPixelCountAndEncodedSizeWithoutReorderingTheDocument()
    {
        Texture compressed = new("Zinc", 16, 16, TextureFormat.BC1Unorm, 1, new byte[128]);
        Texture wide = Bgra("amber", 16, 4, [1, 2, 3, 255]);
        Texture tall = Bgra("Blue", 4, 16, [1, 2, 3, 255]);
        var dictionary = TextureSet.Gta5([compressed, wide, tall], GameTarget.Legacy);
        var viewer = Loaded(dictionary);
        var preview = viewer.PreviewImage;
        string[] Visible() => [.. viewer.VisibleTextures.Select(item => item.Name)];

        viewer.SortTextures(TextureSort.Name);
        Assert.Equal(["amber", "Blue", "Zinc"], Visible());
        viewer.SortTextures(TextureSort.Name, descending: true);
        Assert.Equal(["Zinc", "Blue", "amber"], Visible());
        viewer.SortTextures(TextureSort.Resolution);
        Assert.Equal(["Zinc", "amber", "Blue"], Visible());
        viewer.SortTextures(TextureSort.Resolution, descending: false);
        Assert.Equal(["amber", "Blue", "Zinc"], Visible());
        viewer.SortTextures(TextureSort.Format);
        Assert.Equal(["amber", "Blue", "Zinc"], Visible());
        viewer.SortTextures(TextureSort.FileSize);
        Assert.Equal(["amber", "Blue", "Zinc"], Visible());
        Assert.Same(preview, viewer.PreviewImage);
        Assert.Equal("Zinc", viewer.SelectedName);
        Assert.Equal(2, viewer.CurrentResult);
        Assert.Equal(["Zinc", "amber", "Blue"], Names(viewer));
        Assert.Same(dictionary, viewer.Dictionary);
        Assert.False(viewer.Modified);
        Assert.False(viewer.CanUndo);
        viewer.SortTextures(TextureSort.Dictionary);
        Assert.Same(viewer.TexturesModel, viewer.VisibleTextures);
    }

    [AvaloniaFact]
    public void Removing_filtered_textures_in_dictionary_order_skips_hidden_rows()
    {
        var viewer = Loaded(Dictionary("map_b", "plain", "map_a", "trim", "map_c"));
        viewer.TextureSearch = "map";
        viewer.SelectResult(0);
        Assert.True(viewer.RemoveSelected());
        Settle(viewer);
        Assert.Equal("map_a", viewer.SelectedName);
        viewer.SelectResult(1);
        Assert.True(viewer.RemoveSelected());
        Settle(viewer);
        Assert.Equal("map_a", viewer.SelectedName);
        Assert.True(viewer.RemoveSelected());
        Settle(viewer);
        Assert.Empty(viewer.VisibleTextures);
        Assert.False(viewer.HasSelection);
        Assert.Equal(["plain", "trim"], Names(viewer));
        Assert.True(viewer.Undo());
        Settle(viewer);
        Assert.Equal("map_a", viewer.SelectedName);
    }

    [AvaloniaFact]
    public void RangeSelectionAndEditsFollowTheSortedSearchResults()
    {
        var viewer = Loaded(Dictionary("map_b", "plain", "map_d", "map_a", "map_c"));
        viewer.TextureSearch = "map";
        viewer.SortTextures(TextureSort.Name);
        viewer.SelectResult(0);
        viewer.SelectResult(1, KeyModifiers.Shift);
        Assert.Equal([0, 3], viewer.SelectedRows);
        viewer.SelectAllTextures();
        Assert.Equal([0, 2, 3, 4], viewer.SelectedRows);
        viewer.SelectResult(2, KeyModifiers.Shift);
        Assert.Equal([0, 3, 4], viewer.SelectedRows);
        viewer.SelectResult(0, KeyModifiers.Control);
        Assert.Equal("map_b", viewer.SelectedName);
        viewer.SelectResult(2);
        Assert.True(viewer.RenameSelected("map_0"));
        Assert.Equal(0, viewer.CurrentResult);
        Assert.Equal(["map_b", "plain", "map_d", "map_a", "map_0"], Names(viewer));
        Assert.True(viewer.Undo());
        Settle(viewer);
        Assert.Equal("map_c", viewer.SelectedName);
        Assert.Equal(2, viewer.CurrentResult);
        Assert.True(viewer.RemoveSelected());
        Settle(viewer);
        Assert.Equal("map_d", viewer.SelectedName);
        Assert.True(viewer.RemoveSelected());
        Settle(viewer);
        Assert.Equal("map_b", viewer.SelectedName);
        viewer.TextureSearch = "";
        Assert.Equal("plain", viewer.VisibleTextures[^1].Name);
        Assert.Equal(TextureSort.Name, viewer.SortBy);
    }

    [AvaloniaFact]
    public void TextureItemExposesViewerMetadata()
    {
        DictionaryTexture texture = Read(Red("paint"));
        var item = new TextureItem(texture, YtdSource.Legacy.Usage(texture));
        Assert.Equal("paint", item.Name);
        Assert.Equal("2 × 2", item.Dimensions);
        Assert.Equal("ARGB 32-bit", item.FormatName);
        Assert.Equal("DEFAULT", item.Usage);
        Assert.Equal(1, item.MipCount);
        Assert.Equal(16, item.DataSize);
        Assert.Equal("16 B", item.DataSizeLabel);
        Assert.Equal("", item.ThumbnailUrl);
        Assert.Null(item.Thumbnail);
    }

    [AvaloniaFact]
    public void LoadingPublishesPreviewAndThumbnailBitmaps()
    {
        TextureViewerViewModel viewer = Opened("textures.ytd", Bytes(Dictionary("paint", "detail")));
        Assert.True(viewer.HasDocument);
        Assert.Equal("Previewing detail · mip 0", viewer.Status); // Rows follow the file's hash order.
        Assert.StartsWith("image://textureviewer/", viewer.PreviewUrl);
        Bitmap preview = Assert.IsAssignableFrom<Bitmap>(viewer.PreviewImage);
        Assert.Equal(new Avalonia.PixelSize(2, 2), preview.PixelSize);
        Assert.All(viewer.TexturesModel, item =>
        {
            Assert.EndsWith(item == viewer.TexturesModel[0] ? "/thumbnail/0" : "/thumbnail/1", item.ThumbnailUrl);
            Assert.Equal(new Avalonia.PixelSize(96, 96), item.Thumbnail!.PixelSize);
        });
        Assert.Equal([255, 0, 0, 255], FirstPixel(preview)); // Red, as RGBA.
        viewer.SetChannel("G");
        Settle(viewer);
        Assert.Equal("g", viewer.Channel);
        Assert.Contains("/preview/0/g/0/", viewer.PreviewUrl);
        viewer.SetChannel("rgb");
        Assert.Equal("g", viewer.Channel);
    }

    [AvaloniaFact]
    public void SwitchingChannelsShowsTheViewAtOnceWithoutDecodingAgain()
    {
        TextureViewerViewModel viewer = Opened("textures.ytd", Bytes(Dictionary("paint", "detail")));
        Settle(viewer); // The other channels of the mip on screen are made in the background.
        int decodes = 0;
        viewer.DecodeImage = (texture, mode, mip) =>
        {
            Interlocked.Increment(ref decodes);
            return TextureOperations.DecodeImage(texture, mode, mip);
        };
        foreach (string channel in new[] { "r", "g", "b", "a", "rgba" })
        {
            viewer.SetChannel(channel);
            Assert.False(viewer.PreviewLoading);
            Assert.Contains($"/preview/0/{channel}/0/", viewer.PreviewUrl);
        }
        viewer.SetChannel("g");
        Assert.Equal([0, 0, 0, 255], FirstPixel(Assert.IsAssignableFrom<Bitmap>(viewer.PreviewImage))); // Red has no green.
        viewer.SetChannel("r");
        Assert.Equal([255, 255, 255, 255], FirstPixel(Assert.IsAssignableFrom<Bitmap>(viewer.PreviewImage)));
        Settle(viewer);
        Assert.Equal(0, decodes); // Every view came from the RGBA decoded once.
    }

    /// <summary>A BGRA texture of one colour with its full mip chain.</summary>
    private static Texture Mipped(string name, int width, int height)
    {
        int mips = 1, pixels = width * height;
        for (int w = width, h = height; w > 1 || h > 1; mips++)
        {
            w = Math.Max(1, w / 2);
            h = Math.Max(1, h / 2);
            pixels += w * h;
        }
        return new Texture(name, width, height, TextureFormat.B8G8R8A8Unorm, mips, Repeat([0, 0, 255, 255], pixels));
    }

    [Fact]
    public void A_thumbnail_is_made_from_the_smallest_mip_that_covers_it()
    {
        // 96 across: 2048 halves to 128 four times; 256×128 (a 96×48 thumbnail) once; one without mips is its only one.
        Assert.Equal(4, TextureBitmaps.ThumbnailMip(2048, 2048, 12));
        Assert.Equal(1, TextureBitmaps.ThumbnailMip(256, 128, 9));
        Assert.Equal(0, TextureBitmaps.ThumbnailMip(100, 70, 1));
        Assert.Equal(0, TextureBitmaps.ThumbnailMip(4, 4, 3));
        Assert.Equal((96, 48), TextureBitmaps.ThumbnailDimensions(256, 128));
        Assert.Equal((24, 96), TextureBitmaps.ThumbnailDimensions(16, 64));
    }

    [AvaloniaFact]
    public void Thumbnails_decode_a_small_mip_rather_than_the_whole_texture()
    {
        TextureViewerViewModel viewer = Viewer();
        var decoded = new List<(string Name, int Mip)>();
        viewer.DecodeImage = (texture, mode, mip) =>
        {
            lock (decoded)
                decoded.Add((texture.Name, mip));
            return TextureOperations.DecodeImage(texture, mode, mip);
        };
        viewer.OpenDictionary("textures.ytd", "", Bytes(TextureSet.Gta5([Mipped("big", 512, 512), Mipped("wide", 256, 128)], GameTarget.Legacy)));
        Settle(viewer);
        Assert.Contains(("big", 2), decoded);
        Assert.Contains(("wide", 1), decoded);
        Assert.DoesNotContain(("wide", 0), decoded); // The first is the one previewed, at its full size.
        Assert.Equal(new Avalonia.PixelSize(96, 96), viewer.TexturesModel[0].Thumbnail!.PixelSize);
        Assert.Equal(new Avalonia.PixelSize(96, 48), viewer.TexturesModel[1].Thumbnail!.PixelSize);
    }

    [AvaloniaFact]
    public void A_preview_bitmap_holds_the_textures_RGBA_as_it_is()
    {
        // Copied, not worked out per pixel: unpremultiplied RGBA, the alpha kept apart.
        using var bitmap = TextureBitmaps.Create(new RgbaImage(2, 1, [10, 20, 30, 64, 200, 100, 50, 255]));
        Assert.Equal(Avalonia.Platform.PixelFormat.Rgba8888, bitmap.Format);
        Assert.Equal(Avalonia.Platform.AlphaFormat.Unpremul, bitmap.AlphaFormat);
        Assert.Equal([10, 20, 30, 64], FirstPixel(bitmap));
    }

    [AvaloniaFact]
    public void RenamingKeepsTheThumbnailAndThePreviewBeingDecoded()
    {
        TextureViewerViewModel viewer = Opened("textures.ytd", Bytes(Dictionary("paint", "detail")));
        viewer.SelectTexture(1);
        Assert.True(viewer.PreviewLoading);
        TextureItem before = viewer.TexturesModel[viewer.SelectedIndex];
        Bitmap thumbnail = Assert.IsAssignableFrom<Bitmap>(before.Thumbnail);
        string url = before.ThumbnailUrl;
        Assert.NotEqual("", url);

        // Only the name changes, so the row keeps its picture, at once and after things settle.
        Assert.True(viewer.RenameSelected("renamed"));
        TextureItem after = viewer.TexturesModel[viewer.SelectedIndex];
        Assert.Equal("renamed", after.Name);
        Assert.Same(thumbnail, after.Thumbnail);
        Assert.Equal(url, after.ThumbnailUrl);
        Settle(viewer);
        Assert.False(viewer.PreviewLoading);
        Assert.True(viewer.HasPreview);
        Assert.Same(thumbnail, viewer.TexturesModel[viewer.SelectedIndex].Thumbnail);
    }

    [AvaloniaFact]
    public void UndoingARenameWhileThumbnailsAreMadeStillMakesThem()
    {
        TextureViewerViewModel viewer = Viewer();
        using var decoding = new ManualResetEventSlim();
        viewer.DecodeImage = (texture, mode, mip) =>
        {
            Assert.True(decoding.Wait(TimeSpan.FromSeconds(10)));
            return TextureOperations.DecodeImage(texture, mode, mip);
        };
        viewer.OpenDictionary("textures.ytd", "", Bytes(Dictionary("a", "b", "c", "d", "e", "f", "g", "h", "i", "j", "k", "l", "m", "n", "o", "p", "q", "r", "s", "t")));
        TestWait.Until(() => viewer.TexturesModel.Count > 0, "the dictionary");
        Assert.True(viewer.RenameSelected("renamed"));
        Assert.True(viewer.Undo());
        decoding.Set();
        Settle(viewer);
        Assert.Equal([], viewer.TexturesModel.Where(item => item.Thumbnail is null).Select(item => item.Name));
    }

    [AvaloniaFact]
    public void UndoesRenameAndRemoveOperations()
    {
        TextureViewerViewModel viewer = Loaded(TextureSet.Gta5([Red("paint"), Red("detail")], GameTarget.Legacy));
        Assert.True(viewer.RenameSelected("body"));
        Assert.Equal("body", viewer.SelectedName);
        Assert.Equal("Renamed paint to body", viewer.Status);
        Assert.True(viewer.Modified);
        Assert.True(viewer.CanUndo);
        Assert.Equal("Rename texture", viewer.UndoLabel);
        Assert.False(viewer.RenameSelected("DETAIL"));
        Assert.Equal("A texture named DETAIL already exists", viewer.Status);
        Assert.False(viewer.RenameSelected("  "));
        Assert.Equal("Texture name cannot be empty", viewer.Status);
        Assert.True(viewer.RemoveSelected());
        Assert.Equal(1, viewer.TextureCount);
        Assert.Equal("detail", viewer.SelectedName);
        Assert.Equal("Remove texture", viewer.UndoLabel);

        List<string> statuses = StatusHistory(viewer);
        Assert.True(viewer.Undo());
        Assert.Contains("Undid remove texture", statuses);
        Assert.Equal("Decoding body · mip 0…", viewer.Status); // The restored selection's preview follows.
        Assert.Equal(2, viewer.TextureCount);
        Assert.Equal("body", viewer.SelectedName);
        Assert.True(viewer.Modified);

        Assert.True(viewer.Undo());
        Assert.Equal("paint", viewer.SelectedName);
        Assert.False(viewer.Modified);
        Assert.False(viewer.CanUndo);
        viewer.Shutdown();
    }

    [AvaloniaFact]
    public void UndoAfterSaveCreatesPendingChangesAgain()
    {
        TextureViewerViewModel viewer = Loaded(TextureSet.Gta5([Red("paint")], GameTarget.Legacy));
        Assert.True(viewer.RenameSelected("body"));
        Assert.True(viewer.TexturesModel[0].Modified);
        viewer.SaveCompleted(viewer.Generation, "textures.ytd", null);
        Assert.False(viewer.Modified);
        Assert.False(viewer.TexturesModel[0].Modified);
        Assert.Equal("Saved textures.ytd", viewer.Status);
        Assert.True(viewer.Undo());
        Assert.Equal("paint", viewer.SelectedName);
        Assert.True(viewer.Modified);
        Assert.True(viewer.TexturesModel[0].Modified);
        Assert.True(viewer.RenameSelected("body"));
        Assert.False(viewer.TexturesModel[0].Modified);
    }

    [AvaloniaFact]
    public void ModifiedRowsFollowTheirTexturesAcrossRemovalAndUndo()
    {
        var viewer = Loaded(Dictionary("paint", "trim", "glass"));
        viewer.SelectTexture(1);
        Assert.True(viewer.ResizeSelected(8, 8, "point", 4, true));
        Settle(viewer);
        viewer.SelectTexture(0);
        Assert.True(viewer.RemoveSelected());
        Assert.Equal("trim", Assert.Single(viewer.TexturesModel, item => item.Modified).Name);
        viewer.SaveCompleted(viewer.Generation, "textures.ytd", null);
        Assert.True(viewer.Undo());
        Assert.Equal("paint", Assert.Single(viewer.TexturesModel, item => item.Modified).Name);
        Assert.True(viewer.Undo());
        Assert.Equal(["paint", "trim"], viewer.TexturesModel.Where(item => item.Modified).Select(item => item.Name));
    }

    [AvaloniaFact]
    public void SavingIsDistinctFromPendingChanges()
    {
        TextureViewerViewModel viewer = Loaded(TextureSet.Gta5([Red("paint")], GameTarget.Legacy));
        Assert.True(viewer.RenameSelected("body"));
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var finished = new List<bool>();
        viewer.SaveFinished += (_, success) => finished.Add(success);
        Assert.True(viewer.StartSave("textures.ytd", () => { started.Set(); release.Wait(5000); }));
        Assert.True(started.Wait(5000));
        Assert.True(viewer.Saving);
        Assert.True(viewer.Modified);
        Assert.Equal("Saving textures.ytd…", viewer.Status);
        release.Set();
        Settle(viewer);
        Assert.False(viewer.Saving);
        Assert.False(viewer.Modified);
        Assert.Equal([true], finished);
    }

    [AvaloniaFact]
    public void ControlShiftAndContextSelection()
    {
        TextureViewerViewModel viewer = FiveTextures();
        viewer.SelectTexture(1);
        viewer.SelectTexture(3, KeyModifiers.Control);
        Assert.Equal([1, 3], Selected(viewer));
        viewer.SelectContextTexture(1);
        Assert.Equal([1, 3], Selected(viewer));
        Assert.Equal(1, viewer.SelectedIndex);
        viewer.SelectTexture(4, KeyModifiers.Shift);
        Assert.Equal([3, 4], Selected(viewer));
        viewer.SelectTexture(1, KeyModifiers.Control | KeyModifiers.Shift);
        Assert.Equal([1, 2, 3, 4], Selected(viewer));
        viewer.SelectContextTexture(0);
        Assert.Equal([0], Selected(viewer));
        viewer.SelectTexture(0, KeyModifiers.Control);
        Assert.Equal(0, viewer.SelectedCount);
        Assert.Equal(-1, viewer.SelectedIndex);
        Assert.Equal("", viewer.PreviewUrl);
        Assert.Null(viewer.PreviewImage);
        Assert.False(viewer.RemoveSelected());
        viewer.SelectAllTextures();
        Assert.Equal([0, 1, 2, 3, 4], Selected(viewer));
        Assert.True(viewer.CanRemoveSelection);
        Assert.True(viewer.RemoveSelected());
        Assert.Equal(0, viewer.TextureCount);
        Assert.True(viewer.HasDocument);
    }

    [AvaloniaTheory]
    [InlineData("resize")]
    [InlineData("power")]
    [InlineData("mips")]
    [InlineData("format")]
    public void BatchOperationsAndSingleUndo(string operation)
    {
        TextureViewerViewModel viewer = FiveTextures();
        DictionaryTexture[] originals = [.. viewer.Dictionary!.Textures];
        viewer.SelectTexture(0);
        viewer.SelectTexture(2, KeyModifiers.Control);
        List<string> statuses = StatusHistory(viewer);
        Assert.True(operation switch
        {
            "resize" => viewer.ResizeSelected(32, 64, "mitchell", 1, true),
            "power" => viewer.ResizeSelectionToPowerOfTwo("nearest", "mitchell", 1, true),
            "mips" => viewer.RecalculateSelectedMipmaps("mitchell", 1),
            _ => viewer.ChangeSelectedFormat("BC1", 0.7, "mitchell", 1),
        });
        Settle(viewer);
        Assert.True(viewer.Modified, viewer.Status);
        Assert.Contains("Finished " + operation switch
        {
            "resize" or "power" => "resizing",
            "mips" => "recalculating mipmaps for",
            _ => "changing format for",
        } + " 2 textures", statuses);
        Assert.Single(viewer.UndoStack);
        Assert.Equal([0, 2], Selected(viewer));
        foreach (int row in new[] { 1, 3, 4 })
            Assert.Same(originals[row], viewer.Dictionary!.Textures[row]);
        foreach (int row in new[] { 0, 2 })
        {
            DictionaryTexture result = viewer.Dictionary!.Textures[row];
            Assert.Equal(originals[row].Name, result.Name);
            switch (operation)
            {
                case "resize":
                    Assert.Equal((32, 64), (result.Width, result.Height));
                    break;
                case "power":
                    Assert.Equal(row == 0 ? (32, 64) : (128, 64), (result.Width, result.Height));
                    break;
                case "mips":
                    Assert.Equal(TextureDimensions.MipCountForDimensions(result.Width, result.Height, 1), result.MipCount);
                    break;
                default:
                    Assert.Equal(TextureFormat.BC1Unorm, result.Format);
                    break;
            }
        }
        Assert.Equal(5, Ytd.Read(YtdSaving.Serialize(viewer.Dictionary!)).Textures.Count);
        Assert.True(viewer.Undo());
        Settle(viewer);
        Assert.Equal([0, 2], Selected(viewer));
        Assert.False(viewer.Modified);
        Assert.Equal(originals, viewer.Dictionary!.Textures);
    }

    [AvaloniaFact]
    public void PowerOfTwoSkipsValidTextures()
    {
        TextureViewerViewModel viewer = FiveTextures();
        viewer.SelectTexture(0);
        viewer.SelectTexture(1, KeyModifiers.Control);
        DictionaryTexture unchanged = viewer.Dictionary!.Textures[1];
        Assert.True(viewer.ResizeSelectionToPowerOfTwo("down", "mitchell", 1, true));
        Settle(viewer);
        Assert.Same(unchanged, viewer.Dictionary!.Textures[1]);
        Assert.Equal((16, 32), (viewer.Dictionary.Textures[0].Width, viewer.Dictionary.Textures[0].Height));
    }

    [AvaloniaFact]
    public void FailedBatchDoesNotCommitPartialResults()
    {
        TextureViewerViewModel viewer = FiveTextures();
        DictionaryTexture[] originals = [.. viewer.Dictionary!.Textures];
        viewer.SelectTexture(0);
        viewer.SelectTexture(2, KeyModifiers.Control);
        Settle(viewer);
        Assert.True(viewer.StartTransform("Resizing", texture => texture.Name == "texture_2"
            ? throw new ArgumentException("simulated conversion failure")
            : TextureOperations.Resize(texture, 16, 16, ImageFilter.Mitchell, 1, false)));
        Settle(viewer);
        Assert.False(viewer.Modified);
        Assert.False(viewer.CanUndo);
        Assert.Equal("Resizing failed: texture_2: simulated conversion failure", viewer.Status);
        Assert.Equal(originals, viewer.Dictionary!.Textures);
    }

    [AvaloniaFact]
    public void SelectionIsStableDuringBatch()
    {
        TextureViewerViewModel viewer = FiveTextures();
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        viewer.SelectTexture(1);
        viewer.SelectTexture(3, KeyModifiers.Control);
        Assert.True(viewer.StartTransform("Resizing", texture =>
        {
            started.Set();
            Assert.True(release.Wait(5000));
            return TextureOperations.Resize(texture, 4, 4, ImageFilter.Mitchell, 1, false);
        }));
        Assert.True(started.Wait(5000));
        try
        {
            Assert.Equal("Resizing 2 textures…", viewer.Status);
            viewer.SelectTexture(0);
            viewer.SelectAllTextures();
            Assert.Equal([1, 3], Selected(viewer));
            Assert.False(viewer.RemoveSelected());
            Assert.False(viewer.CanEditSelection);
        }
        finally
        {
            release.Set();
        }
        Settle(viewer);
        Assert.Equal([1, 3], Selected(viewer));
    }

    [AvaloniaFact]
    public async Task RemoveSelectionAndRestoreInOneUndo()
    {
        TextureViewerViewModel viewer = FiveTextures();
        viewer.SelectTexture(1);
        viewer.SelectTexture(3, KeyModifiers.Control);
        Assert.False(viewer.RenameSelected("same_name"));
        Assert.False(await viewer.ReplaceSelectedFromImage());
        Assert.False(viewer.CanEditSingle);
        Assert.True(viewer.RemoveSelected());
        Assert.Equal("Removed 2 textures", viewer.Status);
        Settle(viewer);
        Assert.Equal(["texture_0", "texture_2", "texture_4"], Names(viewer));
        Assert.Single(viewer.UndoStack);
        Assert.Equal("Remove textures", viewer.UndoLabel);
        Assert.True(viewer.Undo());
        Settle(viewer);
        Assert.Equal(Enumerable.Range(0, 5).Select(index => $"texture_{index}"), Names(viewer));
        Assert.Equal([1, 3], Selected(viewer));
        Assert.False(viewer.Modified);
    }

    [AvaloniaFact]
    public async Task ExtractsOnlySelectedTextures()
    {
        using var folder = new TempFolder();
        var dialogs = new FakeDialogs { Folder = folder.Path };
        TextureViewerViewModel viewer = FiveTextures();
        viewer.Dialogs = dialogs;
        viewer.SelectTexture(1);
        viewer.SelectTexture(3, KeyModifiers.Control);
        await viewer.ExtractSelected();
        // Several are written on the work pool, one at a time.
        Settle(viewer);
        Assert.Null(viewer.Work);
        Assert.Equal(["texture_1.dds", "texture_3.dds"],
            Directory.GetFiles(folder.Path, "*.dds").Select(Path.GetFileName).Order());
        Assert.Equal("Extracted 2 textures", viewer.Status);
        Assert.Equal(["Extract selected textures"], dialogs.Titles);
        Assert.False(viewer.Modified);

        viewer.SelectTexture(0);
        dialogs.SaveFile = folder.File("single.png");
        await viewer.ExtractSelected();
        Assert.True(File.Exists(folder.File("single.dds")));
        Assert.Equal("Extracted texture_0", viewer.Status);
        Assert.Equal(30, Texture.FromSurface(DdsCodec.Read(folder.File("single.dds")), "x").Width);

        // A file of that name wasn't the one picked, so nobody was asked about it.
        File.WriteAllText(folder.File("other.dds"), "mine");
        dialogs.SaveFile = folder.File("other.png");
        await viewer.ExtractSelected();
        Assert.Equal("mine", File.ReadAllText(folder.File("other.dds")));
        Assert.StartsWith("Could not extract other.dds: a file of that name is already there", viewer.Status);

        dialogs.Folder = folder.File("all");
        await viewer.ExtractAll();
        Settle(viewer);
        Assert.Equal("Extracted 5 textures", viewer.Status);
    }

    [AvaloniaTheory]
    [InlineData(GameTarget.Legacy)]
    [InlineData(GameTarget.Enhanced)]
    public void RemoveDuplicatesKeepsFirstAndUndoRestoresOriginal(GameTarget target)
    {
        TextureSet dictionary = Dictionary(target, "Paint", "detail", "paint", "Paint", "unique");
        TextureViewerViewModel viewer = Loaded(dictionary);
        viewer.SelectTexture(2);
        viewer.SelectTexture(4, KeyModifiers.Control);
        Assert.Equal(2, viewer.DuplicateTextureCount);
        Assert.True(viewer.CanRemoveDuplicates);
        Assert.True(viewer.RemoveDuplicatesByName());
        Assert.Equal("Removed 2 duplicate textures", viewer.Status);
        Settle(viewer);
        Assert.Equal(["Paint", "detail", "unique"], Names(viewer));
        Assert.Equal([dictionary.Textures[0], dictionary.Textures[1], dictionary.Textures[4]], viewer.Dictionary!.Textures);
        Assert.Equal([0, 2], viewer.SelectedRows);
        Assert.Equal("unique", viewer.SelectedName);
        Assert.Equal(0, viewer.DuplicateTextureCount);
        Assert.Single(viewer.UndoStack);
        Assert.True(viewer.Modified);
        Ytd saved = Ytd.Read(YtdSaving.Serialize(viewer.Dictionary));
        Assert.Equal(target, saved.Target);
        Assert.Equal(["Paint", "detail", "unique"], saved.Textures.Select(texture => texture.Name).Order(StringComparer.Ordinal));
        Assert.True(viewer.Undo());
        Settle(viewer);
        Assert.Equal(dictionary.Textures, viewer.Dictionary!.Textures);
        Assert.Equal([2, 4], viewer.SelectedRows);
        Assert.Equal(2, viewer.DuplicateTextureCount);
        Assert.False(viewer.Modified);
        Assert.ThrowsAny<Exception>(() => YtdSaving.Serialize(viewer.Dictionary));
        Assert.True(viewer.RemoveDuplicatesByName());
    }

    [AvaloniaFact]
    public void NoDuplicatesIsNoop()
    {
        TextureViewerViewModel viewer = Viewer();
        Assert.Equal(0, viewer.DuplicateTextureCount);
        Assert.False(viewer.RemoveDuplicatesByName());
        viewer.DictionaryLoaded(viewer.Generation, Dictionary("one", "two"));
        Settle(viewer);
        Assert.False(viewer.RemoveDuplicatesByName());
        Assert.False(viewer.Modified);
        Assert.False(viewer.CanUndo);
    }

    [AvaloniaFact]
    public void DuplicateCleanupIgnoresSelectionButRespectsBusyState()
    {
        TextureViewerViewModel viewer = Loaded(Dictionary("same", "SAME", "other"));
        viewer.SelectTexture(0, KeyModifiers.Control);
        Assert.Equal(0, viewer.SelectedCount);
        viewer.SetExternalWriteBusy(true);
        Assert.False(viewer.CanRemoveDuplicates);
        Assert.False(viewer.RemoveDuplicatesByName());
        Assert.Equal(3, viewer.TextureCount);
        viewer.SetExternalWriteBusy(false);
        Assert.True(viewer.RemoveDuplicatesByName());
        Assert.Equal("Removed 1 duplicate texture", viewer.Status);
        Settle(viewer);
        Assert.Equal(2, viewer.TextureCount);
        Assert.Equal(0, viewer.SelectedCount);
        Assert.Equal(-1, viewer.SelectedIndex);
        Assert.True(viewer.Undo());
        Settle(viewer);
        Assert.Equal(0, viewer.SelectedCount);
    }

    [AvaloniaTheory]
    [InlineData(GameTarget.Legacy)]
    [InlineData(GameTarget.Enhanced)]
    public void ResizeToPowerOfTwoRoundTripAndUndo(GameTarget target)
    {
        Texture source = Bgra("paint", 30, 50, [0, 0, 255, 128]);
        TextureViewerViewModel viewer = Opened("paint.ytd", Bytes(TextureSet.Gta5([source], target)));
        DictionaryTexture original = viewer.Dictionary!.Textures[0];
        Assert.True(viewer.SelectedNeedsPowerOfTwo);
        Assert.True(viewer.CanResizeToPowerOfTwo);
        Assert.Equal(new TextureSize(32, 64), viewer.PowerOfTwoSize("nearest"));
        Assert.Null(viewer.PowerOfTwoSize("sideways"));
        Assert.True(viewer.ResizeSelected(32, 64, "mitchell", 1, true));
        Settle(viewer);
        Assert.Equal((32, 64), (viewer.SelectedWidth, viewer.SelectedHeight));
        Assert.False(viewer.SelectedNeedsPowerOfTwo);
        Assert.Equal(7, viewer.MipCount);
        Assert.True(viewer.Modified);
        Assert.True(viewer.CanUndo);
        Texture saved = Ytd.Read(YtdSaving.Serialize(viewer.Dictionary!)).Textures[0];
        Assert.Equal((32, 64), (saved.Width, saved.Height));
        Assert.Equal((original.Format, YtdSource.ToTexture(original).Usage, original.Name), (saved.Format, saved.Usage, saved.Name));
        Assert.True(viewer.Undo());
        Settle(viewer);
        Assert.Equal((30, 50), (viewer.SelectedWidth, viewer.SelectedHeight));
        Assert.Equal(original.Data.ToArray(), viewer.Dictionary!.Textures[0].Data.ToArray());
        Assert.False(viewer.Modified);
    }

    [AvaloniaFact]
    public void PowerOfTwoValidationRespectsTheEditionLimit()
    {
        TextureViewerViewModel viewer = Loaded(TextureSet.Gta5([Bgra("wide", 0x7FFF, 1, [0, 0, 0, 255])], GameTarget.Legacy));
        Assert.Equal(0x7FFF, viewer.MaximumDimension);
        Assert.False(viewer.ValidPowerOfTwoSelection("up"));
        Assert.True(viewer.ValidPowerOfTwoSelection("down"));
        Assert.False(viewer.ResizeSelectionToPowerOfTwo("up", "mitchell", 1, true));
        Assert.Equal("A rounded dimension exceeds the limit; choose Round down", viewer.Status);
        Assert.False(viewer.ResizeSelected(0x8000, 4, "mitchell", 1, true));
        Assert.Equal("Texture dimensions cannot exceed 32767", viewer.Status);
        Assert.False(viewer.ResizeSelected(0, 4, "mitchell", 1, true));
        Assert.Equal("Texture dimensions must be positive", viewer.Status);
        Assert.False(viewer.ChangeSelectedFormat("BC6H", 1, "mitchell", 1));
        Assert.Equal("Unsupported texture format: BC6H", viewer.Status);
        Assert.Equal(0xFFFF, Loaded(Dictionary(GameTarget.Enhanced, "a")).MaximumDimension);
    }

    [AvaloniaFact]
    public void EstimatesAndFormatOptionsMatchThePythonSlots()
    {
        TextureViewerViewModel viewer = Viewer();
        Assert.Equal(7, viewer.EstimatedMipCount(256, 512, 4));
        Assert.Equal("4 × 8", viewer.EstimatedSmallestMipDimensions(256, 512, 4));
        Assert.Equal("—", viewer.EstimatedSmallestMipDimensions(0, 512, 4));
        Assert.Equal(["DXT1 (BC1)", "DXT3 (BC2)", "DXT5 (BC3)", "ATI1 (BC4)", "ATI2 (BC5)", "BPTC RGBA (BC7)", "ARGB 32-bit (A8R8G8B8)"],
            viewer.FormatOptions.Select(option => option.Label));
        Assert.Equal(TextureFormatNames.Editable, viewer.FormatOptions.Select(option => option.Value));
        Assert.Equal("No texture dictionary loaded", viewer.Status);
    }

    [AvaloniaFact]
    public async Task ReplaceFromImageKeepsSizeFormatAndMips()
    {
        using var folder = new TempFolder();
        Texture source = Texture.Encode(Solid(16, 8, 0, 0, 255, 255),
            new TextureEncodingOptions { Format = TextureFormat.BC1Unorm, MinimumMipDimension = 4 }, "paint");
        source.Usage = TextureUsage.Diffuse;
        var dialogs = new FakeDialogs();
        dialogs.OpenFiles.Add(ImageFile(folder.File("replacement.png"), 5, 3, alpha: 255));
        TextureViewerViewModel viewer = Loaded(TextureSet.Gta5([source, Red("other")], GameTarget.Legacy), dialogs: dialogs);
        Assert.True(await viewer.ReplaceSelectedFromImage());
        Settle(viewer);
        DictionaryTexture result = viewer.Dictionary!.Textures[0];
        Assert.Equal(("paint", 16, 8, TextureFormat.BC1Unorm, source.MipCount, TextureUsage.Diffuse),
            (result.Name, result.Width, result.Height, result.Format, result.MipCount, YtdSource.ToTexture(result).Usage));
        byte[] pixel = Decoded(result).Pixels[..4].ToArray();
        Assert.True(pixel[0] > 190 && pixel[1] < 100 && pixel[2] < 100 && pixel[3] == 255, string.Join(",", pixel));
        Assert.Equal("Replace texture", viewer.UndoLabel);
        Assert.Equal(["Replace texture from image"], dialogs.Titles);
    }

    [AvaloniaFact]
    public void ReplacingWithADdsThatOnlySaysItsSrgbKeepsItsPixels()
    {
        using var folder = new TempFolder();
        var random = new Random(3);
        byte[] noise = new byte[32 * 32 * 4];
        random.NextBytes(noise);
        TextureSurface painted = TextureCodec.Encode(new RgbaImage(32, 32, noise), new TextureEncodingOptions { Format = TextureFormat.BC7UnormSrgb });
        File.WriteAllBytes(folder.File("painted.dds"), DdsCodec.Write(painted));
        DictionaryTexture source = TextureSet.Gta5([Texture.Encode(Solid(32, 32, 9, 9, 9, 255), new TextureEncodingOptions { Format = TextureFormat.BC7Unorm }, "paint")],
            GameTarget.Legacy).Textures[0];

        DictionaryTexture replaced = TextureOperations.ReplaceFromImage(source, folder.File("painted.dds"), 32, 32, generateMipmaps: true, mipStopSize: 4);

        Assert.Equal(("paint", TextureFormat.BC7Unorm, painted.MipCount), (replaced.Name, replaced.Format, replaced.MipCount));
        Assert.True(replaced.Surface.Data.Span.SequenceEqual(painted.Data.Span));
    }

    [AvaloniaFact]
    public void ANameAFileCantHoldIsRefused()
    {
        TextureViewerViewModel viewer = Loaded(Dictionary("paint", "trim"));
        // A NUL cannot be represented in resource C strings: nothing changes.
        Assert.False(viewer.RenameSelected("broken\0name"));
        Assert.False(viewer.Modified);
        Assert.Equal("paint", viewer.TexturesModel[0].Name);
    }

    [AvaloniaFact]
    public void SingleRemoveKeepsCompactUndoHistory()
    {
        TextureSet dictionary = Dictionary("paint", "trim");
        TextureViewerViewModel viewer = Loaded(dictionary);
        viewer.UndoDataLimit = dictionary.Textures.Sum(texture => (long)texture.Data.Length);
        Assert.True(viewer.RemoveSelected());
        Assert.True(viewer.RenameSelected("renamed"));
        Assert.True(viewer.Undo());
        Assert.True(viewer.Undo(), "Removal retained unchanged texture data and exhausted the undo budget");
        Assert.Equal(dictionary.Textures, viewer.Dictionary!.Textures);
    }

    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void RemoveDeletesTheSelectionAndUndoRestoresIt(bool allSelected, bool duplicateNeighbor)
    {
        TextureSet dictionary = duplicateNeighbor ? Dictionary("paint", "trim", "trim") : Dictionary("paint", "trim");
        TextureViewerViewModel viewer = Loaded(dictionary);
        if (allSelected)
            viewer.SelectAllTextures();
        int expected = viewer.TextureCount - viewer.SelectedCount;
        Assert.True(viewer.CanRemove);
        Assert.True(viewer.RemoveSelected());
        Assert.Equal(expected, viewer.TextureCount);
        Assert.True(viewer.Modified);
        Assert.True(viewer.Undo());
        Assert.Equal(dictionary.Textures, viewer.Dictionary!.Textures);
        Assert.False(viewer.Modified);
    }

    internal static byte[] FirstPixel(Bitmap bitmap)
    {
        nint buffer = System.Runtime.InteropServices.Marshal.AllocHGlobal(4);
        try
        {
            bitmap.CopyPixels(new Avalonia.PixelRect(0, 0, 1, 1), buffer, 4, 4);
            var pixel = new byte[4];
            System.Runtime.InteropServices.Marshal.Copy(buffer, pixel, 0, 4);
            return pixel;
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.FreeHGlobal(buffer);
        }
    }
}
