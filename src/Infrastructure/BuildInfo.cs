using System.Reflection;

namespace HikariHopper.Infrastructure;

/// <summary>Which kind of build this is.</summary>
internal static class BuildInfo
{
    /// <summary>
    /// True only for the builds tools/release.ps1 makes for a GitHub release, which it marks with the
    /// <c>HikariHopperRelease</c> assembly metadata. Every other build (debug runs, local publishes) is a dev build.
    /// </summary>
    public static bool IsRelease { get; } = typeof(BuildInfo).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Any(attribute => attribute.Key == "HikariHopperRelease" && string.Equals(attribute.Value, "true", StringComparison.OrdinalIgnoreCase));

    /// <summary>What the app calls itself: "0.0.2" in a release, "dev 1a2b3c4d" (the commit it was built from) in a dev build.</summary>
    public static string Version { get; } = Describe(
        typeof(BuildInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "", IsRelease);

    /// <summary>
    /// How to show a build whose informational version is <paramref name="informational"/>, "0.0.2+commit" as the SDK writes it.
    /// The number is the last release's until the next one, so a dev build shows its commit instead; just "dev" when built outside git.
    /// </summary>
    internal static string Describe(string informational, bool release)
    {
        string[] parts = informational.Split('+', 2);
        if (release)
            return parts[0];
        return parts.Length == 2 && parts[1].Length > 0 ? $"dev {parts[1][..Math.Min(8, parts[1].Length)]}" : "dev";
    }
}
