using System.IO;
using System.Text.Json;

namespace GameShelf;

public class Settings
{
    public double Left { get; set; } = double.NaN;
    public double Top { get; set; } = double.NaN;
    public double Width { get; set; } = 760;
    public double Height { get; set; } = 460;
    public bool AlwaysOnTop { get; set; }
    public bool Locked { get; set; }
    public bool InstalledOnly { get; set; } = true;
    public string ViewMode { get; set; } = "collection"; // collection | shortcuts
    public string SortBy { get; set; } = "name"; // name | recent | playtime

    private static readonly string FilePath = Path.Combine(AppPaths.DataDir, "settings.json");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
        }
        catch { }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}
