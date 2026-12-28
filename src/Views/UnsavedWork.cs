using Avalonia.Controls;
using HikariHopper.Core;
using HikariHopper.ViewModels;

namespace HikariHopper.Views;

/// <summary>
/// A file open with changes not saved: its name, where it is open ("Texture editor · tab 2"), the tab that has it,
/// how its own editor saves it, and how that editor is brought forward to show why it couldn't.
/// </summary>
public sealed record UnsavedFile(string Name, string Where, ExplorerViewModel? Tab, Func<Task<bool>> Save, Action BringForward)
{
    /// <summary>Lets go of it unsaved, for one that would outlive the tab; null for one that goes with it.</summary>
    public Action? Discard { get; init; }
}

/// <summary>
/// What the session has unsaved, everywhere or in one tab: the text viewers' edits, the 3D viewers' shader values and textures, and
/// each tab's texture document; and the maps made in a game's world, which are all its tabs' and go with the last. It knows which saves are being written, waits for them, and saves the files as their
/// own editors do.
/// </summary>
internal sealed class UnsavedWork
{
    private static readonly TimeSpan IdleCheck = TimeSpan.FromMilliseconds(25);

    private readonly ExplorerSession session;

    public UnsavedWork(ExplorerSession session) => this.session = session;

    /// <summary>The files unsaved: in <paramref name="tab"/> and the viewers it opened, or, without one, anywhere.</summary>
    public IReadOnlyList<UnsavedFile> Files(ExplorerViewModel? tab = null)
    {
        var files = new List<UnsavedFile>();
        foreach ((TextViewer text, ExplorerViewModel owner) in session.TextViewers)
        {
            if (!text.IsModified || !Of(owner, tab))
                continue;
            files.Add(new UnsavedFile(text.DocumentName, Where("Text editor", owner), owner, text.SaveBeforeClosing,
                () => BringForward(owner, text)));
        }
        foreach ((ModelViewer model, ExplorerViewModel owner) in session.ModelViewers)
        {
            if (!Of(owner, tab) || !model.HasUnsavedChanges)
                continue;
            files.Add(new UnsavedFile(model.DocumentName, Where("3D viewer", owner), owner, model.SaveBeforeClosing, () => BringForward(owner, model)));
        }
        foreach (ExplorerViewModel each in session.Tabs.Tabs)
        {
            if (!Of(each, tab))
                continue;
            if (each.TextureViewer is { HasDocument: true, Modified: true } textures)
                files.Add(new UnsavedFile(textures.SourceName, Where("Texture editor", each), each, textures.SaveDocument,
                    () => BringForward(each, session.TextureEditors.GetValueOrDefault(each))));
        }
        foreach (MapEdits maps in MapEdits.All)
        {
            ExplorerViewModel[] owners = [.. session.Tabs.Tabs.Where(each => each.Maps == maps)];
            if (tab is not null && (owners.Length != 1 || owners[0] != tab))
                continue;
            ExplorerViewModel? owner = owners.FirstOrDefault();
            string extension = maps.Edition.Game.Module.MapFormat(maps.Edition)?.Extension ?? "";
            foreach (EditedMap map in maps.Maps.Where(map => map.Changed))
                files.Add(new UnsavedFile(map.Name + extension, Where("World", owner), owner, () => MapSaving.Save(maps, map), () =>
                {
                    BringForward(owner, null);
                    owner?.ShowWorld();
                })
                {
                    Discard = () => maps.Close(map),
                });
        }
        return files;
    }

    /// <summary>
    /// Whether a save is being written (or a texture operation runs) in <paramref name="tab"/>, or anywhere; or an
    /// explorer write (an import, a delete, an RPF rewritten), running or queued, in any tab: a tab's write can touch
    /// the files another shows, and a tab doesn't close while one runs.
    /// </summary>
    public bool Busy(ExplorerViewModel? tab = null) =>
        session.TextViewers.Any(open => open.Viewer.IsSaving && Of(open.Tab, tab))
        || session.ModelViewers.Any(open => (open.Viewer.IsSaving || open.Viewer.Textures.OperationBusy) && Of(open.Tab, tab))
        || session.Tabs.Tabs.Any(each => Of(each, tab) && each.TextureViewer.OperationBusy
            || each.LocalEntryOperationBusy);

    /// <summary>Done once nothing is being saved, there or anywhere: at once when nothing is.</summary>
    public async Task WhenIdle(ExplorerViewModel? tab = null)
    {
        while (Busy(tab))
            await Task.Delay(IdleCheck);
    }

    /// <summary>Saves the files one after another, as their own editors do; the first that isn't saved, or null.</summary>
    public static async Task<UnsavedFile?> SaveAll(IReadOnlyList<UnsavedFile> files)
    {
        foreach (UnsavedFile file in files)
        {
            if (!await file.Save())
                return file;
        }
        return null;
    }

    // A file in no tab of its own (a viewer opened without one) goes with every close.
    private static bool Of(ExplorerViewModel? owner, ExplorerViewModel? tab) => tab is null || owner == tab;

    private string Where(string editor, ExplorerViewModel? owner)
    {
        int index = owner is null ? -1 : session.Tabs.Tabs.IndexOf(owner);
        return session.Tabs.Tabs.Count > 1 && index >= 0 ? $"{editor} · tab {index + 1}" : editor;
    }

    private void BringForward(ExplorerViewModel? owner, Control? editor)
    {
        if (owner is not null && session.Tabs.Tabs.IndexOf(owner) is var index and >= 0)
            session.Tabs.ActivateTab(index);
        if (editor is TextureEditor { IsOpen: false } textures)
            textures.Present();
        if (editor is not null)
            ModalOverlay.BringToFront(editor);
    }
}
