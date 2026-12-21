using HikariHopper.Core;

namespace HikariHopper.ViewModels;

// Keep the installation and any loose workspace with the full path through nested archives.
internal sealed record RecentFile(string Game, string Folder, string Edition, string Address)
{
    private const string SettingsKey = "recentFiles";
    private const int Limit = 10;

    internal string Name => Path.GetFileName(Address);

    internal string Parent
    {
        get
        {
            string parent = Path.GetDirectoryName(Address) ?? "";
            string root = Folder.Length > 0 ? Folder : Game;
            if (root.Length == 0)
                return parent;
            if (string.Equals(parent, root, StringComparison.OrdinalIgnoreCase))
                return Path.GetFileName(root);
            string prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
            return parent.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? parent[prefix.Length..] : parent;
        }
    }

    internal static IEnumerable<RecentFile> Read()
    {
        foreach (string value in AppSettings.GetStringList(SettingsKey).Take(Limit))
        {
            if (value.Split('\t') is not [var game, var folder, var edition, var address]
                || !Path.IsPathFullyQualified(address) || Path.GetFileName(address).Length == 0
                || game.Length > 0 && !Path.IsPathFullyQualified(game)
                || folder.Length > 0 && !Path.IsPathFullyQualified(folder))
                continue;
            yield return new RecentFile(game, folder, edition, address);
        }
    }

    internal void Remember()
    {
        if (Address.Any(char.IsControl))
            return;
        try
        {
            var previous = Read().Where(file => !string.Equals(file.Game, Game, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(file.Address, Address, StringComparison.OrdinalIgnoreCase));
            AppSettings.SetStringList(SettingsKey, previous.Prepend(this).Take(Limit)
                .Select(file => string.Join('\t', file.Game, file.Folder, file.Edition, file.Address)));
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            // A read-only settings key must not stop a viewer opening.
            Serilog.Log.Warning(error, "Could not update recent files");
        }
    }

    internal static void Clear() => AppSettings.Remove(SettingsKey);
}
