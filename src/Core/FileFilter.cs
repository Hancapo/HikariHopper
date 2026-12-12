namespace HikariHopper.Core;

/// <summary>A named file-type filter, e.g. <c>("Images", ["*.png", "*.jpg"])</c>.</summary>
public sealed record FileFilter(string Name, IReadOnlyList<string> Patterns);
