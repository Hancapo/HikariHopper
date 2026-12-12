namespace HikariHopper.Core;

/// <summary>A file of the game, as the explorer has it: its path from the game folder, RPFs as folders, and its size.</summary>
internal sealed record WorldFile(string Path, long Size)
{
    /// <summary>Its name, without its folders.</summary>
    public string Name => Path[(Path.LastIndexOf('/') + 1)..];

    /// <summary>Its name without its extension.</summary>
    public string Title => System.IO.Path.GetFileNameWithoutExtension(Name);
}
