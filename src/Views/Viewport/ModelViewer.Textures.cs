using HikariHopper.Rendering;
using HikariHopper.Textures;
using HikariHopper.ViewModels;

namespace HikariHopper.Views;

// The textures the drawable carries: listed in the details, where a change of them is one of the drawable's own, drawn
// at once, undone among its others and saved with it; and any of them shown large in the place of the 3D view.
public partial class ModelViewer
{
    // The drawable's own textures as changed (null while they're the file's), which are put into what is read from the
    // file; those renamed since the file was read, by the names it gives them, and since the save under way began.
    private IReadOnlyList<DictionaryTexture>? modelTextures;
    private Dictionary<string, string>? renames, renamedSinceWritten;

    // Which change of them is shown, and which was last saved: the drawable has unsaved changes while those differ. Each
    // is numbered, so one undone and another made aren't taken for the same.
    private int textureRevision, savedTextureRevision, textureChanges;

    private readonly record struct TextureState(IReadOnlyList<DictionaryTexture> Textures, int Revision);

    private TextureState TexturesNow => new(modelTextures ?? surfaces?.EmbeddedTextures?.Textures ?? [], textureRevision);

    /// <summary>The drawable's own textures, as listed in the details.</summary>
    internal TextureViewerViewModel Textures => Details.TextureModel;

    /// <summary>Done once the drawable is drawn with its textures as they are now.</summary>
    internal Task TexturesShown { get; private set; } = Task.CompletedTask;

    private void SetUpTextures()
    {
        Stage = new TextureStage(Textures);
        Stage.CloseRequested += () => ShowTexture(false);
        TexturesPanel panel = Details.Textures;
        panel.UsesOf = UsesOf;
        panel.PickChanged += () =>
        {
            if (Textures.SelectedIndex < 0)
                ShowTexture(false);
            if (tab == DetailsTab.Textures)
                ShowPicked();
        };
        panel.LargeRequested += () => ShowTexture(!TextureLarge);
        panel.UseRequested += use =>
        {
            ShowTexture(false);
            Details.Show(DetailsTab.Parts);
            Parts.Reveal(node => node.Kind == PartKind.Geometry && node.Parts.Any(use.Parts.Contains));
        };
        Textures.Reported += message =>
        {
            if (contentShown && !closed)
                Say(message);
        };
    }

    // The drawable was read for the first time: its textures are listed, to change where they can go back into it.
    private void ListTextures(DrawableScene scene)
    {
        if (scene.EmbeddedTextures is { } textures)
            Textures.ShowModel(file.Name, textures, ModelFormat.Of(file.Name, data).TakesTexturesBack
                ? (changed, renamed) => TakeTextures(changed, renamed) : null);
    }

    /// <summary>
    /// Gives the drawable these textures as its own, in place of those it has: drawn with them, a change to undo and to
    /// save. <paramref name="renamed"/> are those renamed, by the names they had, which its materials follow.
    /// </summary>
    internal void TakeTextures(IReadOnlyList<DictionaryTexture> textures, IReadOnlyDictionary<string, string>? renamed = null)
    {
        if (closed || surfaces is null)
            return;
        TextureState before = TexturesNow, after = new(textures, ++textureChanges);
        IReadOnlyDictionary<string, string>? back = Reversed(renamed);
        shaderEdits.Record(() => PutBack(before, back), () => PutBack(after, renamed));
        Put(after, renamed);
    }

    // As they were before or after a change, undone or done again: just the textures, so what was done to the drawable
    // since stays.
    private bool PutBack(TextureState state, IReadOnlyDictionary<string, string>? renamed)
    {
        Put(state, renamed);
        Textures.ShowModelAgain(state.Textures);
        return true;
    }

    private void Put(TextureState state, IReadOnlyDictionary<string, string>? renamed)
    {
        (modelTextures, textureRevision) = (state.Textures, state.Revision);
        renames = Renamed(renames, renamed);
        renamedSinceWritten = Renamed(renamedSinceWritten, renamed);
        ShowModified();
        TexturesShown = ReadAgain();
    }

    // Renames the other way, from the new names to the old; of two given the same name, the last.
    private static Dictionary<string, string>? Reversed(IReadOnlyDictionary<string, string>? renamed)
    {
        if (renamed is null)
            return null;
        var back = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach ((string was, string now) in renamed)
            back[now] = was;
        return back;
    }

    // Renames made since, over those before: one renamed again goes from its first name to its last.
    private static Dictionary<string, string>? Renamed(Dictionary<string, string>? before, IReadOnlyDictionary<string, string>? since)
    {
        if (since is null || since.Count == 0)
            return before;
        var renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach ((string first, string was) in before ?? [])
            renamed[first] = since.GetValueOrDefault(was, was);
        foreach ((string was, string now) in since)
            if (!(before ?? []).ContainsValue(was) && !renamed.ContainsKey(was))
                renamed[was] = now;
        return renamed;
    }

    // Whether a read of the drawable with its textures waits for a geometry's entry of its own to be saved or undone.
    private bool readWaiting;

    // The read that waited, once nothing holds it back.
    private void ReadWaiting()
    {
        if (readWaiting && !closed && !shaderEdits.HasUnsavedSplits)
            TexturesShown = ReadAgain();
    }

    // The drawable read again from its file with its textures as they are now, and shown as it was.
    private async Task ReadAgain()
    {
        int read = ++generation;
        // A geometry given an entry of its own isn't in the file until it's saved, so it isn't read again until then;
        // the drawable shown has the textures as they were, and isn't saved over them. It is read once that's saved or
        // undone (ReadWaiting).
        readWaiting = shaderEdits.HasUnsavedSplits;
        if (readWaiting)
            return;
        ModelContent? again;
        string? failure;
        IReadOnlyList<NearbyDictionary> game;
        do
        {
            byte[] current = data;
            IReadOnlyList<DictionaryTexture>? edited = modelTextures;
            Dictionary<string, string>? renamed = renames;
            game = gameDictionaries;
            (again, failure) = await Task.Run(() => Read(file, current, game, edited, renamed));
            // Nor when one was given while it was read, or the textures were changed again meanwhile: that read shows them.
            if (closed || read != generation)
                return;
            if (shaderEdits.HasUnsavedSplits)
            {
                readWaiting = true;
                return;
            }
        }
        // The game's dictionaries came meanwhile, and may be shown already: it is read again with them.
        while (!ReferenceEquals(game, gameDictionaries));
        if (again?.Surfaces is { } after)
        {
            ShowAgain(after);
            ShowStats(after);
        }
        else if (started && failure is not null)
            StatusText.Text = failure;
    }

    /// <summary>What the drawable's shown level is drawn with a texture for, by its name: each shader and role once.</summary>
    private IReadOnlyList<TextureUse> UsesOf(string name)
    {
        if (surfaces is not { TexturesNamed: { } named } scene || visibility is null)
            return [];
        return [.. scene.Parts.Select((part, index) => (part, index)).Where(each => each.part.Lod == visibility.Lod)
            .GroupBy(each => each.part.Material)
            .SelectMany(group => named(group.Key).Where(texture => string.Equals(texture.Name, name, StringComparison.OrdinalIgnoreCase))
                .Select(texture => (scene.Materials[group.Key].Shader, texture.Role, Parts: group.Select(each => each.index))))
            .GroupBy(use => (use.Shader, use.Role))
            .Select(use => new TextureUse(use.Key.Shader, use.Key.Role, [.. use.SelectMany(each => each.Parts).Distinct()]))];
    }

    // The parts drawn with the textures picked: outlined while their tab is open.
    private IEnumerable<int> PartsOfTextures() => Details.Textures.Picked.SelectMany(UsesOf).SelectMany(use => use.Parts).Distinct();

    // A click on the model picks the texture that colours the part, or the first of its own that the part has.
    private bool PickTextureAt(System.Numerics.Vector3 from, System.Numerics.Vector3 direction)
    {
        int found = -1;
        if (visibility?.PartAt(from, direction, VertexNow) is int part && surfaces is { TexturesNamed: { } named } scene)
            found = named(scene.Parts[part].Material).OrderBy(texture => texture.Role.StartsWith("Diffuse", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .Select(texture => Textures.IndexOf(texture.Name)).FirstOrDefault(row => row >= 0, -1);
        if (found >= 0)
            Textures.SelectTexture(found);
        else
            Textures.SelectNothing();
        return found >= 0;
    }

    /// <summary>The picked texture shown large, which goes in the 3D view's place while <see cref="TextureLarge"/>.</summary>
    internal TextureStage Stage { get; private set; } = null!;

    /// <summary>Whether the texture picked is shown large, in place of the model.</summary>
    internal bool TextureLarge { get; private set; }

    /// <summary>The texture took the 3D view's place, or gave it back.</summary>
    internal event Action? TextureLargeChanged;

    /// <summary>Shows the picked texture large in place of the model, or the model again.</summary>
    internal void ShowTexture(bool large)
    {
        if (large == TextureLarge || large && !Textures.HasSelection)
            return;
        TextureLarge = large;
        Details.Textures.Large = large;
        TextureLargeChanged?.Invoke();
        if (large)
            Stage.Focus();
    }

    /// <summary>Opens the details at the drawable's own textures; false when it has none and can't be given any.</summary>
    internal bool OpenTextures()
    {
        if (!Details.Has(DetailsTab.Textures))
            return false;
        SetPartsShown(true);
        Details.Show(DetailsTab.Textures);
        return true;
    }
}
