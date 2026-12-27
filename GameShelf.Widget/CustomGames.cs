using System.IO;
using System.Text.Json;

namespace GameShelf;

/// <summary>Games added by dropping shortcuts/executables on the widget; stored apart from the Playnite export.</summary>
public static class CustomGames
{
    private static readonly string Dir = AppPaths.DataDir;
    private static readonly string FilePath = Path.Combine(Dir, "custom.json");
    private static readonly string IconDir = Path.Combine(Dir, "icons");
    private const int CurrentIconVersion = 2;

    public static List<GameEntry> Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var list = JsonSerializer.Deserialize<List<GameEntry>>(File.ReadAllText(FilePath)) ?? new();
                var upgraded = false;
                foreach (var g in list)
                {
                    g.Custom = true;
                    g.Installed = true;
                    if (g.IconVersion < CurrentIconVersion && g.Path != null && File.Exists(g.Path))
                    {
                        // icons saved by earlier versions were 32x32: extract them again at full size
                        g.Icon = SaveIcon(g.Path, g.Id) ?? g.Icon;
                        g.IconVersion = CurrentIconVersion;
                        upgraded = true;
                    }
                }
                if (upgraded) Save(list);
                return list;
            }
        }
        catch { }
        return new();
    }

    private static void Save(List<GameEntry> list)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    private static readonly string ShortcutDir = Path.Combine(Dir, "shortcuts");

    /// <summary>True for a .lnk/.url sitting directly on the user's or the public desktop.</summary>
    public static bool IsDesktopShortcut(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is not (".lnk" or ".url")) return false;
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))?.TrimEnd('\\');
        return new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory }
            .Select(f => Environment.GetFolderPath(f).TrimEnd('\\'))
            .Any(d => d.Length > 0 && string.Equals(d, dir, StringComparison.OrdinalIgnoreCase));
    }

    public static bool Contains(string path) =>
        Load().Any(g => string.Equals(g.Path, path, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Adds a dropped file; returns false if it is unsupported or already on the shelf.
    /// With <paramref name="moveShortcut"/> the shortcut is copied into the widget's own folder and the
    /// original is sent to the Recycle Bin, so the shelf entry keeps working after the desktop one is gone.
    /// </summary>
    public static bool Add(string path, bool moveShortcut = false)
    {
        if (!File.Exists(path)) return false;
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is not (".lnk" or ".exe" or ".url" or ".bat" or ".cmd")) return false;

        var list = Load();
        if (list.Any(g => string.Equals(g.Path, path, StringComparison.OrdinalIgnoreCase))) return false;

        var id = Guid.NewGuid().ToString();
        var name = Path.GetFileNameWithoutExtension(path);
        var original = path;
        if (moveShortcut)
        {
            Directory.CreateDirectory(ShortcutDir);
            var copy = Path.Combine(ShortcutDir, id + ext);
            File.Copy(path, copy);
            path = copy;
        }

        var entry = new GameEntry
        {
            Id = id,
            Name = name,
            Path = path,
            Custom = true,
            Installed = true,
            IconVersion = CurrentIconVersion,
            Icon = SaveIcon(path, id)
        };
        list.Add(entry);
        Save(list);

        if (moveShortcut)
        {
            try
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(original,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            }
            catch { /* shelf entry already works from the copy; leaving the desktop shortcut is harmless */ }
        }
        return true;
    }

    /// <summary>Applies a change to the stored copy of a custom game (never to the library-merged in-memory one).</summary>
    public static void Update(string id, Action<GameEntry> change)
    {
        var list = Load();
        var entry = list.FirstOrDefault(g => g.Id == id);
        if (entry is null) return;
        change(entry);
        Save(list);
    }

    public static void Remove(string id)
    {
        var list = Load();
        var gone = list.FirstOrDefault(g => g.Id == id);
        if (gone is null) return;
        list.Remove(gone);
        Save(list);
        try { if (gone.Icon != null) File.Delete(gone.Icon); } catch { }
        try { if (gone.Path != null && gone.Path.StartsWith(ShortcutDir, StringComparison.OrdinalIgnoreCase)) File.Delete(gone.Path); } catch { }
    }

    private static string? SaveIcon(string path, string id)
    {
        var target = Path.Combine(IconDir, id + ".png");
        return ShellHelper.SaveBestIcon(path, target) ? target : null;
    }
}
