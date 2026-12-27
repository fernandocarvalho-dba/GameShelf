using System.IO;

namespace GameShelf;

/// <summary>
/// Playnite icons are often tiny. For installed games whose icon is small, pull a bigger one from the game's
/// executable and cache it as PNG (icons\lib_{id}.png); a ".none" marker avoids retrying when nothing better exists.
/// </summary>
public static class IconUpgrader
{
    private const int GoodEnough = 128;

    private static readonly string Dir = Path.Combine(AppPaths.DataDir, "icons");

    private static string CachePath(GameEntry g) => Path.Combine(Dir, $"lib_{g.Id}.png");
    private static string MarkerPath(GameEntry g) => Path.Combine(Dir, $"lib_{g.Id}.none");

    /// <summary>Swaps in cached high-resolution icons. Cheap: safe to call on every reload.</summary>
    public static void ApplyCached(IEnumerable<GameEntry> games)
    {
        foreach (var g in games)
        {
            var cache = CachePath(g);
            if (!File.Exists(cache)) continue;
            if (ShellHelper.MaxPixelWidth(cache) > ShellHelper.MaxPixelWidth(g.Icon)) g.Icon = cache;
        }
    }

    /// <summary>Extracts missing icons (slow on first run, so call off the UI thread). True if anything new was cached.</summary>
    public static bool ExtractMissing(IEnumerable<GameEntry> games)
    {
        var any = false;
        foreach (var g in games)
        {
            if (!g.Installed) continue;
            var cache = CachePath(g);
            if (File.Exists(cache) || File.Exists(MarkerPath(g))) continue;
            if (ShellHelper.MaxPixelWidth(g.Icon) >= GoodEnough) continue;

            var exe = g.Executables.FirstOrDefault(e => e.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(e));
            if (exe is null) continue; // nothing to extract from (yet); try again on a later reload

            Directory.CreateDirectory(Dir);
            if (ShellHelper.SaveBestIcon(exe, cache) && ShellHelper.MaxPixelWidth(cache) > ShellHelper.MaxPixelWidth(g.Icon))
            {
                any = true;
            }
            else
            {
                try { File.Delete(cache); File.WriteAllText(MarkerPath(g), ""); } catch { }
            }
        }
        return any;
    }
}
