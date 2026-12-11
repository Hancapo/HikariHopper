namespace HikariHopper.Core;

/// <summary>
/// A game's archive format, as its module gives it (<see cref="GameModule.Archives"/>): the four bytes every root
/// archive of it starts with, read as a little-endian number, and how one opens, with the keys it's given when they're
/// the format's own, else the ones it finds without a game (<see cref="ArchiveNode.OpenRoot"/> picks the format).
/// </summary>
public sealed record ArchiveFormat(uint Magic, Func<string, ArchiveKeys?, ArchiveNode> Open);
