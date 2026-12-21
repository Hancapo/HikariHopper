using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using HikariHopper.Core;
using HikariHopper.ViewModels;
using HikariHopper.Views.Controls;
using T = HikariHopper.Ui.Theme;

namespace HikariHopper.Views;

public partial class MenuRow
{
    private const double RecentMenuWidth = 386;
    private const double DetailSize = 11;
    private readonly RetroMenuItem openRecent;

    private void RefreshRecentFiles()
    {
        openRecent.Items.Clear();
        foreach (RecentFile file in RecentFile.Read())
        {
            var item = new RetroMenuItem { Text = file.Name, Height = 42, RowContent = FileRow(file) };
            ThemedToolTip.Set(item, file.Address);
            item.Triggered += (_, _) => Tabs?.OpenRecentFile(file);
            openRecent.Items.Add(item);
        }
        if (openRecent.Items.Count == 0)
        {
            openRecent.Items.Add(new RetroMenuItem { Text = "No recent files", IsEnabled = false });
            return;
        }
        openRecent.Items.Add(new RetroMenuSeparator());
        var clear = new RetroMenuItem { Text = "Clear history", IconName = "trash-2" };
        clear.Triggered += (_, _) =>
        {
            try { RecentFile.Clear(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                Bridge?.ShowStatus($"Could not clear recent files: {error.Message}");
            }
        };
        openRecent.Items.Add(clear);
    }

    private static DockPanel FileRow(RecentFile file)
    {
        var glyph = new FileGlyph
        {
            FileKind = RpfProvider.FileKind(file.Name), Width = 16, Height = 16, Margin = new Thickness(0, 0, 8, 0),
        };
        var name = new TextBlock
        {
            Text = file.Name, FontFamily = T.MonoFont, FontSize = T.FontSize, Foreground = T.Text,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var detail = new TextBlock
        {
            Text = FileDetail(file), FontFamily = T.UiFont, FontSize = DetailSize, Foreground = T.TextDim,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        return new DockPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children = { glyph, new StackPanel { Spacing = 2, Children = { name, detail } } },
        };
    }

    // Keep the archive and the innermost folders when the whole path won't fit.
    private static string FileDetail(RecentFile file)
    {
        string prefix = GameCatalog.Edition(file.Edition) is { } edition ? edition.ShortName + "  ·  " : "";
        string parent = file.Parent;
        var typeface = new Typeface(T.UiFont);
        bool Fits(string path) => QtElide.Measure(prefix + path, typeface, DetailSize) <= RecentMenuWidth - 2 * T.MenuPadding - 42;
        if (Fits(parent))
            return prefix + parent;
        string[] parts = parent.Split('\\');
        int archive = Array.FindLastIndex(parts, ArchiveFormat.IsArchive);
        string head = archive >= 0 && archive < parts.Length - 1 ? parts[archive] + @"\" : "";
        for (int i = Math.Max(1, archive + 1); i < parts.Length; i++)
        {
            string path = head + (i == archive + 1 ? "" : @"…\") + string.Join('\\', parts, i, parts.Length - i);
            if (Fits(path))
                return prefix + path;
        }
        return prefix + @"…\" + parts[^1];
    }
}
