using System.Text;
using System.Text.RegularExpressions;
using Hikari;

namespace HikariHopper.Gallery;

/// <summary>The gallery in words, to read without opening it: what each control is for, its forms, and where the app uses it.</summary>
internal static class ControlIndex
{
    // The places named for each: enough to see how it's done.
    private const int Places = 4;

    /// <param name="find">Part of a name, or of what it's for; "" for all of them.</param>
    public static string Of(string find)
    {
        var text = new StringBuilder();
        (string Path, string[] Lines)[] views = [.. Views()];
        foreach (GalleryPage page in GalleryPage.All)
        {
            Specimen[] found = [.. page.Build().Where(specimen => specimen.Shows.Count > 0 && (specimen.Matches(find) || specimen.Said.Contains(find, StringComparison.OrdinalIgnoreCase)))];
            if (found.Length == 0)
                continue;
            text.AppendLine($"# {page.Name}").AppendLine();
            foreach (Specimen specimen in found)
            {
                text.AppendLine($"{string.Join(", ", specimen.Shows.Select(type => type.Name))}: {specimen.Said}");
                foreach (SettingsRow form in specimen.Forms)
                    text.AppendLine($"  {form.Title}{(form.Detail.Length > 0 ? $": {form.Detail}" : "")}");
                string[] used = [.. Uses(specimen.Shows[0].Name, views)];
                if (used.Length > 0)
                    text.AppendLine($"  Used in {string.Join(", ", used)}");
                text.AppendLine();
            }
        }
        return text.Length > 0 ? text.ToString().TrimEnd() : $"No control is called or described as “{find}”.";
    }

    // The files that use it most, at the line they first do.
    private static IEnumerable<string> Uses(string name, (string Path, string[] Lines)[] views)
    {
        var word = new Regex($@"(?<![\w.""]){name}\b(?!"")|h:{name}\b");
        return views.Select(view => (view.Path, At: Enumerable.Range(0, view.Lines.Length).Where(at => !view.Lines[at].TrimStart().StartsWith("//") && word.IsMatch(view.Lines[at])).ToArray()))
            .Where(use => use.At.Length > 0).OrderByDescending(use => use.At.Length).ThenBy(use => use.Path, StringComparer.Ordinal).Take(Places).Select(use => $"{use.Path}:{use.At[0] + 1}");
    }

    private static IEnumerable<(string, string[])> Views()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "AGENTS.md")))
            root = Path.GetDirectoryName(root);
        return root is null ? [] : Directory.EnumerateFiles(Path.Combine(root, "src", "Views"), "*.*", SearchOption.AllDirectories)
            .Where(file => Path.GetExtension(file) is ".cs" or ".axaml").Select(file => (Path.GetRelativePath(root, file).Replace('\\', '/'), File.ReadAllLines(file)));
    }
}
