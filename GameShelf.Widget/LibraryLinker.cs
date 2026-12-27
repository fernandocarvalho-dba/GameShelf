using System.IO;
using System.Text;

namespace GameShelf;

/// <summary>Matches games added by drag &amp; drop with the Playnite library and copies the library's data onto them.</summary>
public static class LibraryLinker
{
    private const string SteamPluginId = "cb91dfc9-b977-43bf-8e70-55f46e410fab";

    /// <summary>Returns the shelf: library games (minus those that were linked) plus the custom ones.</summary>
    public static List<GameEntry> Merge(List<GameEntry> library, List<GameEntry> custom)
    {
        var remaining = new List<GameEntry>(library);
        foreach (var c in custom)
        {
            if (c.MetaSource == "steam") continue; // data already fetched from Steam by the user's choice

            // a manual pick wins; if that game is gone from the library, fall back to automatic matching
            var match = c.ManualLibraryId != null ? library.FirstOrDefault(g => g.Id == c.ManualLibraryId) : null;
            match ??= FindMatch(c, remaining);
            if (match is null) continue;
            Apply(c, match);
            remaining.Remove(match); // one icon per game: the shortcut entry replaces the library one
        }
        remaining.AddRange(custom);
        return remaining;
    }

    private static GameEntry? FindMatch(GameEntry c, List<GameEntry> library)
    {
        if (string.IsNullOrEmpty(c.Path) || library.Count == 0) return null;

        // 1. Steam shortcut: same store app id
        var appId = ShellHelper.SteamAppId(c.Path);
        if (appId != null)
        {
            var steam = library.FirstOrDefault(g => g.GameId == appId &&
                (string.Equals(g.PluginId, SteamPluginId, StringComparison.OrdinalIgnoreCase) || g.Source == "Steam"));
            if (steam != null) return steam;
        }

        // 2. Executable inside the game's install directory (or equal to one of its play actions)
        var target = ShellHelper.ResolveTarget(c.Path);
        if (!string.IsNullOrEmpty(target))
        {
            var byExe = library.FirstOrDefault(g => g.Executables.Any(e => SamePath(e, target)));
            if (byExe != null) return byExe;

            // a directory shared by several games (e.g. a folder full of ISOs) says nothing about which one it is
            var byDir = library
                .Where(g => IsUsableDir(g.InstallDirectory) && IsInside(target, g.InstallDirectory!))
                .GroupBy(g => g.InstallDirectory!, StringComparer.OrdinalIgnoreCase)
                .Where(grp => grp.Count() == 1)
                .OrderByDescending(grp => grp.Key.Length)
                .Select(grp => grp.First())
                .FirstOrDefault();
            if (byDir != null) return byDir;

            // 3. Games installed from an image/installer named after the game: the install folder
            //    (e.g. C:\Games\Quake - Enhanced\...) matches the file name in the library (Quake - Enhanced.iso)
            var byFolder = MatchByFolderOrFileName(target, c.Name, library);
            if (byFolder != null) return byFolder;
        }

        // 4. Same name
        var key = Normalize(c.Name);
        if (key.Length == 0) return null;
        var byName = library.Where(g => Normalize(g.Name) == key).ToList();
        return byName.Count == 1 ? byName[0] : byName.FirstOrDefault(g => g.Installed);
    }

    private static GameEntry? MatchByFolderOrFileName(string target, string shortcutName, List<GameEntry> library)
    {
        // names to look for, closest to the executable first: its folders (up to the drive root), then the shortcut name
        var names = new List<string>();
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(target));
            while (!string.IsNullOrEmpty(dir) && Path.GetFileName(dir).Length > 0)
            {
                names.Add(Normalize(Path.GetFileName(dir)));
                dir = Path.GetDirectoryName(dir);
            }
        }
        catch { }
        names.Add(Normalize(shortcutName));

        foreach (var name in names.Where(n => n.Length > 0))
        {
            var hits = library
                .Where(g => g.Executables.Any(e => Normalize(Path.GetFileNameWithoutExtension(e)) == name))
                .ToList();
            if (hits.Count > 0) return hits.FirstOrDefault(g => g.Installed) ?? hits[0];
        }
        return null;
    }

    private static void Apply(GameEntry c, GameEntry lib)
    {
        c.Linked = true;
        c.Name = lib.Name;
        c.Cover = lib.Cover;
        c.Background = lib.Background;
        c.Platforms = lib.Platforms;
        c.Genres = lib.Genres;
        c.Developers = lib.Developers;
        c.Publishers = lib.Publishers;
        c.Source = lib.Source;
        c.ReleaseYear = lib.ReleaseYear;
        c.Playtime = lib.Playtime;
        c.PlayCount = lib.PlayCount;
        c.LastActivity = lib.LastActivity;
        c.UserScore = lib.UserScore;
        c.CriticScore = lib.CriticScore;
        c.CommunityScore = lib.CommunityScore;
        c.Favorite = lib.Favorite;
        c.Description = lib.Description;
        c.GameId = lib.GameId;
        c.PluginId = lib.PluginId;

        // keep whichever icon has the higher resolution
        if (ShellHelper.MaxPixelWidth(lib.Icon) > ShellHelper.MaxPixelWidth(c.Icon)) c.Icon = lib.Icon;
    }

    private static bool SamePath(string a, string b)
    {
        try { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    private static bool IsUsableDir(string? dir) =>
        !string.IsNullOrWhiteSpace(dir) && Path.GetPathRoot(dir)!.TrimEnd('\\').Length < dir.TrimEnd('\\').Length;

    private static bool IsInside(string file, string dir)
    {
        try
        {
            var d = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
            return Path.GetFullPath(file).StartsWith(d, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static string Normalize(string name)
    {
        var sb = new StringBuilder();
        foreach (var ch in name)
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
        return sb.ToString();
    }
}
