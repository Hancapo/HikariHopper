namespace HikariHopper.Core;

/// <summary>
/// The keys a game's archives are opened with, whatever the format: what <see cref="ArchiveNode"/> takes and passes on
/// to the archives nested in it. Each game has its own kind, beside its archive format (src/Games/&lt;Game&gt;/Files).
/// </summary>
public abstract record ArchiveKeys;
