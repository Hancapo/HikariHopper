using CommonFury.Textures;
using System.Buffers.Binary;
using FiveFury;
using FiveFury.Resources;
using FiveFury.Rpf;
using FiveFury.Textures;
using FiveFury.Ytd;
using HikariHopper.Core;
using HikariHopper.Textures;
using HikariHopper.ViewModels;
using static HikariHopper.Tests.Textures.TextureTestKit;

namespace HikariHopper.Tests.Textures;

/// <summary>Ports of test_empty_ytd.py and test_ytd_page_saving.py on FiveFury.NET's native writer.</summary>
public sealed class YtdSavingTests
{
    private const ulong SystemBase = 0x50000000;

    private static ulong U64(ReadOnlySpan<byte> data, ulong address) =>
        BinaryPrimitives.ReadUInt64LittleEndian(data[(int)(address - SystemBase)..]);

    /// <summary>Every allocation (pointer array, descriptors, names, payloads, pages info) lies within one page.</summary>
    private static Ytd AssertPageSafe(byte[] data)
    {
        ResourceFile resource = ResourceFile.Read(data);
        ResourceHeader header = resource.Header;
        ReadOnlySpan<byte> system = resource.SystemData;
        Ytd parsed = Ytd.Read(data);
        int count = BinaryPrimitives.ReadUInt16LittleEndian(system[0x38..]);
        ulong array = U64(system, SystemBase + 0x30);
        Assert.True(header.TryResolveChunk(array, 8 * count, out _));
        Dictionary<string, Texture> byName = parsed.Textures.ToDictionary(texture => texture.Name!);
        for (int index = 0; index < count; index++)
        {
            ulong descriptor = U64(system, array + 8 * (ulong)index);
            Assert.True(header.TryResolveChunk(descriptor, header.Version == 13 ? 0x90 : 0x80, out _));
            ulong namePointer = U64(system, descriptor + 0x28);
            int nameOffset = (int)(namePointer - SystemBase);
            int nameEnd = system[nameOffset..].IndexOf((byte)0);
            string name = System.Text.Encoding.UTF8.GetString(system.Slice(nameOffset, nameEnd));
            Assert.True(header.TryResolveChunk(namePointer, nameEnd + 1, out _), name);
            ulong dataPointer = U64(system, descriptor + (header.Version == 13 ? 0x70UL : 0x38UL));
            Assert.True(header.TryResolveChunk(dataPointer, byName[name].Data.Length, out _), name);
        }
        ulong info = U64(system, SystemBase + 8);
        int systemPages = system[(int)(info - SystemBase) + 8], graphicsPages = system[(int)(info - SystemBase) + 9];
        Assert.Equal(header.SystemFlags.TotalPageCount, systemPages);
        Assert.Equal(header.GraphicsFlags.TotalPageCount, graphicsPages);
        Assert.True(header.TryResolveChunk(info, 16 + 8 * (systemPages + graphicsPages), out _));
        return parsed;
    }

    public static TheoryData<GameTarget> Targets => [GameTarget.Legacy, GameTarget.Enhanced];

    // Three independent 1 MiB allocations expose page crossings in a flat writer.
    private static TextureSet LargeDictionary(GameTarget target) =>
        TextureSet.Gta5(Enumerable.Range(0, 3).Select(index => Bgra($"texture_{index}", 512, 512, [(byte)index, 0, 0, 255])), target);

    [AvaloniaTheory]
    [MemberData(nameof(Targets))]
    public void LooseSaveKeepsEveryAllocationInsideAPage(GameTarget target)
    {
        TextureSet dictionary = LargeDictionary(target);
        Ytd result = AssertPageSafe(YtdSaving.Serialize(dictionary));
        Assert.Equal(target, result.Target);
        Assert.Equal(dictionary.Textures.ToDictionary(texture => texture.Name!, texture => Convert.ToHexString(texture.Data)),
            result.Textures.ToDictionary(texture => texture.Name!, texture => Convert.ToHexString(texture.Data)));
    }

    [AvaloniaTheory]
    // Each edition's empty dictionary, saved as a loose file and inside an RPF.
    [InlineData(GameTarget.Legacy, 1, false)]
    [InlineData(GameTarget.Enhanced, 3, true)]
    public void RemoveEveryTextureSaveReopenAndUndo(GameTarget target, int count, bool inArchive)
    {
        using var folder = new TempFolder();
        TextureSet original = Dictionary(target, [.. Enumerable.Range(0, count).Select(index => $"tex_{index}")]);
        byte[] bytes = YtdSaving.Serialize(original);
        string path = folder.File("empty.ytd"), archivePath = folder.File("test.rpf");
        Action<byte[]>? saver = null;
        Action? prepare = null;
        string source = path, root = "";
        if (inArchive)
        {
            var archive = new RpfArchive("test.rpf");
            Rpf7Writer.AddStandalone(archive, "empty.ytd", bytes);
            archive.Save(archivePath);
            var entry = new ArchiveEntryTarget(archivePath, "empty.ytd", null, ArchiveNode.OpenRoot(archivePath, null));
            (saver, prepare, source, root) = (entry.Save, entry.Prepare, archivePath + "::empty.ytd", archivePath);
        }
        else
            File.WriteAllBytes(path, bytes);
        TextureViewerViewModel viewer = Viewer();
        viewer.OpenDictionary("empty.ytd", source, bytes, saver, prepare, root);
        Settle(viewer);
        DictionaryTexture[] loaded = [.. viewer.Dictionary!.Textures];
        viewer.SelectAllTextures();
        Assert.True(viewer.CanRemoveSelection);
        Assert.True(viewer.RemoveSelected());
        Settle(viewer);
        Assert.Equal((0, 0, -1), (viewer.TextureCount, viewer.SelectedCount, viewer.SelectedIndex));
        Assert.Equal("", viewer.PreviewUrl);
        Assert.False(viewer.PreviewLoading);
        Assert.Equal("Texture dictionary is empty", viewer.Status);
        Assert.True(viewer.Modified);
        Assert.True(viewer.HasDocument);
        Assert.False(viewer.CanRemoveSelection);
        Assert.True(viewer.SaveYtd());
        Settle(viewer);
        Assert.False(viewer.Modified, viewer.Status);
        byte[] data = inArchive ? ReadArchived(archivePath, "empty.ytd") : File.ReadAllBytes(path);
        TextureSet saved = YtdSaving.Read(data);
        Assert.Empty(saved.Textures);
        Assert.Equal(target, saved.Target);
        Assert.True(viewer.Undo());
        Settle(viewer);
        Assert.Equal(loaded, viewer.Dictionary!.Textures);
        Assert.True(viewer.Modified);
        Assert.Equal(count, viewer.SelectedCount);
        Assert.Equal(target, viewer.Dictionary.Target);

        // Reopen the actual saved empty file.
        if (inArchive)
        {
            var entry = new ArchiveEntryTarget(archivePath, "empty.ytd", null, ArchiveNode.OpenRoot(archivePath, null));
            (saver, prepare) = (entry.Save, entry.Prepare);
        }
        int prompts = 0;
        viewer.UnsavedChangesRequested += (_, _) => prompts++;
        viewer.OpenDictionary("empty.ytd", source, data, saver, prepare, root);
        Assert.Equal(1, prompts);
        _ = viewer.ResolvePendingChanges("discard");
        Settle(viewer);
        Assert.Equal("", viewer.Error);
        Assert.True(viewer.HasDocument);
        Assert.Equal(0, viewer.TextureCount);
        Assert.True(viewer.SaveYtd());
        Settle(viewer);
        Assert.False(viewer.Saving);
        Assert.False(viewer.OperationBusy);
    }

    private static byte[] ReadArchived(string archivePath, string name)
    {
        Rpf7ArchiveNode node = Rpf7ArchiveNode.OpenRoot(archivePath, null);
        try
        { return ((RpfResourceFileEntry)node.Archive.Find(name)!).ReadStandalone(); }
        finally
        { node.Close(); }
    }

    [AvaloniaFact]
    public async Task SaveAsKeepsAnotherExtensionAndNeverReplacesAFileThatWasntPicked()
    {
        using var folder = new TempFolder();
        string beside = folder.File("textures.ytd");
        File.WriteAllBytes(beside, [1, 2, 3]);
        var dialogs = new FakeDialogs { SaveFile = folder.File("textures.backup") };
        TextureViewerViewModel viewer = Opened("empty.ytd", EmptyYtd(GameTarget.Legacy), dialogs: dialogs);

        // Typed with another extension: the dictionary's is added after it, and the one beside it is left alone.
        Assert.True(await viewer.SaveYtdAs());
        Settle(viewer);
        Assert.Equal(folder.File("textures.backup.ytd"), viewer.SourcePath);
        Assert.True(File.Exists(folder.File("textures.backup.ytd")));
        Assert.Equal([(byte)1, 2, 3], File.ReadAllBytes(beside));

        // Typed without one, a file of the name it gets is there, which the dialog didn't ask about replacing.
        dialogs.SaveFile = folder.File("textures");
        Assert.False(await viewer.SaveYtdAs());
        Settle(viewer);
        Assert.Equal([(byte)1, 2, 3], File.ReadAllBytes(beside));
        Assert.Contains("already there", viewer.Status);
    }

    [AvaloniaTheory]
    [InlineData(GameTarget.Legacy)]
    [InlineData(GameTarget.Enhanced)]
    public async Task SaveEmptyYtdAsPreservesTarget(GameTarget target)
    {
        using var folder = new TempFolder();
        var dialogs = new FakeDialogs { SaveFile = folder.File("exported") };
        TextureViewerViewModel viewer = Opened("empty.ytd", EmptyYtd(target), dialogs: dialogs);
        Assert.True(viewer.HasDocument);
        Assert.False(viewer.CanSaveSource);
        Assert.True(viewer.CanSaveAs);
        Assert.True(await viewer.SaveYtdAs());
        Settle(viewer);
        string destination = folder.File("exported.ytd");
        Assert.True(viewer.CanSaveSource);
        Assert.Equal(destination, viewer.SourcePath);
        Assert.Equal("exported.ytd", viewer.SourceName);
        Assert.Equal(["Save texture dictionary"], dialogs.Titles);
        TextureSet saved = YtdSaving.Read(File.ReadAllBytes(destination));
        Assert.Equal(target, saved.Target);
        Assert.Empty(saved.Textures);
    }

    [AvaloniaTheory]
    [InlineData(GameTarget.Legacy)]
    [InlineData(GameTarget.Enhanced)]
    public void UndoLastRemovalPreservesAnImportedUnnamedTexture(GameTarget target)
    {
        ResourceFile resource = ResourceFile.Read(YtdSaving.Serialize(Dictionary(target, "named")));
        byte[] system = resource.SystemData.ToArray();
        ulong array = U64(system, SystemBase + 0x30);
        ulong descriptor = U64(system, array);
        ulong name = U64(system, descriptor + 0x28);
        system[(int)(name - SystemBase)] = 0;
        byte[] unnamed = ResourceFile.Create(resource.Header.Version, system, resource.GraphicsData,
            resource.Header.SystemFlags, resource.Header.GraphicsFlags).Write();
        TextureViewerViewModel viewer = Opened("unnamed.ytd", unnamed);
        Assert.Equal("", viewer.Error);
        Assert.Equal(1, viewer.TextureCount);
        DictionaryTexture original = viewer.Dictionary!.Textures[0];
        Assert.Equal("", original.Name);
        Assert.True(viewer.RemoveSelected());
        Assert.Equal(0, viewer.TextureCount);
        Assert.True(viewer.Undo());
        Settle(viewer);
        Assert.Equal([original], viewer.Dictionary!.Textures);
        Assert.False(viewer.Modified);
        Assert.ThrowsAny<Exception>(() => YtdSaving.Serialize(viewer.Dictionary)); // Undo is not an export-validation bypass.
    }

    [AvaloniaFact]
    public void InvalidSaveNeverTouchesTheDestinationOrTheSaver()
    {
        using var folder = new TempFolder();
        string path = folder.File("existing.ytd");
        byte[] original = YtdSaving.Serialize(Dictionary("keep"));
        File.WriteAllBytes(path, original);
        var calls = new List<byte[]>();
        TextureViewerViewModel loose = Viewer();
        loose.OpenDictionary("existing.ytd", path, original);
        Settle(loose);
        loose.DictionaryLoaded(loose.Generation, Dictionary("duplicate", "DUPLICATE"));
        Assert.True(loose.SaveYtd());
        Settle(loose);
        Assert.StartsWith("Could not save existing.ytd: ", loose.Status);
        Assert.Equal(original, File.ReadAllBytes(path));

        var saveResults = new List<bool>();
        var writes = new List<SourceWriteResult>();
        TextureViewerViewModel archived = Viewer();
        archived.SaveFinished += (_, success) => saveResults.Add(success);
        archived.SourceWriteFinished += (_, result) => writes.Add(result);
        archived.OpenDictionary("existing.ytd", "root.rpf::existing.ytd", original, calls.Add, null, "root.rpf");
        Settle(archived);
        archived.DictionaryLoaded(archived.Generation, Dictionary("duplicate", "DUPLICATE"));
        Assert.True(archived.SaveYtd());
        Settle(archived);
        Assert.Empty(calls);
        Assert.Equal([false], saveResults);
        Assert.Equal([new SourceWriteResult("root.rpf", false)], writes);
    }
}
