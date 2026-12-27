using System.IO;

namespace GameShelf;

public static class AppPaths
{
    /// <summary>
    /// Where the widget keeps its data (library export, custom games, icons, covers, settings).
    /// Portable mode: a "data" folder next to the exe wins; otherwise %LOCALAPPDATA%\GameShelf.
    /// </summary>
    public static string DataDir { get; } = Resolve();

    private static string Resolve()
    {
        try
        {
            var exeDir = Path.GetDirectoryName(Environment.ProcessPath);
            if (exeDir != null)
            {
                var portable = Path.Combine(exeDir, "data");
                if (Directory.Exists(portable)) return portable;
            }
        }
        catch { }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameShelf");
    }
}
