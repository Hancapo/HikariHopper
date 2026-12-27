using HikariHopper.Textures;

namespace HikariHopper.ViewModels;

// The textures a model in the 3D viewer carries: listed and edited beside it, each change its own as soon as it is made.
// The model is what undoes and saves them.
public sealed partial class TextureViewerViewModel
{
    // Told the textures as a change left them, and those it renamed, by the names they had.
    private Action<IReadOnlyList<DictionaryTexture>, IReadOnlyDictionary<string, string>>? modelChanged;
    private bool givingToModel;

    /// <summary>Whether the textures are only to look at and extract: a model's that can't take them back.</summary>
    public bool ReadOnly { get; private set; }

    /// <summary>
    /// Shows a model's own textures, none of them selected. <paramref name="changed"/> is told of each change to them;
    /// without it they can't be changed.
    /// </summary>
    internal void ShowModel(string name, TextureSet textures, Action<IReadOnlyList<DictionaryTexture>, IReadOnlyDictionary<string, string>>? changed)
    {
        ResetDocument();
        sourceName = name;
        dictionary = textures;
        modelChanged = changed;
        ReadOnly = changed is null;
        RememberSavedTextures(textures);
        SetTextures(textures.Textures);
        EmitStateChanged();
        EmitSelectionChanged();
        RequestMissingThumbnails();
    }

    /// <summary>The model's textures are these now: a change of them undone or done again there. What is selected stays, by name.</summary>
    internal void ShowModelAgain(IReadOnlyList<DictionaryTexture> textures)
    {
        if (dictionary is null)
            return;
        // One gone, or named otherwise, is found by its place.
        int Now(int row)
        {
            for (int at = 0; at < textures.Count; at++)
                if (string.Equals(textures[at].Name, TexturesModel[row].Name, StringComparison.OrdinalIgnoreCase))
                    return at;
            return Math.Min(row, textures.Count - 1);
        }
        int[] selection = [.. selectedRows.Select(Now).Where(row => row >= 0).Distinct()];
        int current = selectedIndex < 0 ? -1 : Now(selectedIndex);
        dictionary = dictionary.WithTextures(textures);
        Settle();
        pendingImageImport = null;
        pendingPaste = null;
        RebuildTextureView(selection, current);
    }

    /// <summary>The model is saved: none of its textures differ from its file's any more.</summary>
    internal void ModelSaved()
    {
        if (dictionary is null)
            return;
        RememberSavedTextures(dictionary);
        foreach (TextureItem item in TexturesModel)
            item.Modified = false;
    }

    /// <summary>Where the texture of a name is, or -1.</summary>
    internal int IndexOf(string name)
    {
        for (int row = 0; row < TexturesModel.Count; row++)
            if (string.Equals(TexturesModel[row].Name, name, StringComparison.OrdinalIgnoreCase))
                return row;
        return -1;
    }

    /// <summary>Selects nothing.</summary>
    internal void SelectNothing()
    {
        if (!OperationBusy && selectedRows.Count > 0)
            SetTextureSelection([], -1);
    }

    // A change made, and nothing under way: the model's at once, when what made it is done.
    private void GiveToModel()
    {
        if (modelChanged is null || !Modified || OperationBusy || givingToModel)
            return;
        givingToModel = true;
        Post(() =>
        {
            givingToModel = false;
            if (modelChanged is not { } changed || !Modified || OperationBusy || dictionary is not { } now)
                return;
            var renamed = new Dictionary<string, string>(textureRenames, StringComparer.OrdinalIgnoreCase);
            Settle();
            changed(now.Textures, renamed);
        });
    }

    // Nothing is left to give, or to undo here.
    private void Settle()
    {
        undoStack.Clear();
        textureRenames.Clear();
        revision = savedRevision = nextRevision = 0;
        EmitStateChanged();
    }
}
