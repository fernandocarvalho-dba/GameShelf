using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GameShelf;

public class GameEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Installed { get; set; }
    public string? Icon { get; set; }
    public string? Cover { get; set; }
    public string? Background { get; set; }
    public List<string> Platforms { get; set; } = new();
    public List<string> Genres { get; set; } = new();
    public List<string> Developers { get; set; } = new();
    public List<string> Publishers { get; set; } = new();
    public string? Source { get; set; }
    public int? ReleaseYear { get; set; }
    public ulong Playtime { get; set; }
    public ulong PlayCount { get; set; }
    public DateTime? LastActivity { get; set; }
    public int? UserScore { get; set; }
    public int? CriticScore { get; set; }
    public int? CommunityScore { get; set; }
    public bool Favorite { get; set; }
    public string? Description { get; set; }

    /// <summary>Set for games added by drag &amp; drop: file launched directly instead of through Playnite.</summary>
    public string? Path { get; set; }
    public bool Custom { get; set; }

    // Matching data exported by the Playnite plugin
    public string? GameId { get; set; }
    public string? PluginId { get; set; }
    public string? InstallDirectory { get; set; }
    public List<string> Executables { get; set; } = new();

    // Manual choices made in the search window (custom games only)
    /// <summary>Id of the Playnite game picked by hand; overrides automatic matching.</summary>
    public string? ManualLibraryId { get; set; }
    /// <summary>"steam" when the data below was fetched from Steam and must not be overwritten by matching.</summary>
    public string? MetaSource { get; set; }
    public int? SteamAppId { get; set; }

    /// <summary>Bumped when the stored icon is regenerated at a higher resolution.</summary>
    public int IconVersion { get; set; }

    /// <summary>True when a dropped shortcut was matched to a game in the Playnite library.</summary>
    [JsonIgnore] public bool Linked { get; set; }

    [JsonIgnore] public ImageSource? IconImage => Load(Icon ?? Cover, 256);
    [JsonIgnore] public ImageSource? CoverImage => Load(Cover ?? Icon, 480);

    [JsonIgnore]
    public string PlaytimeText
    {
        get
        {
            if (Playtime == 0) return "Nunca jogado";
            var t = TimeSpan.FromSeconds(Playtime);
            return t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes} min" : $"{t.Minutes} min";
        }
    }

    [JsonIgnore]
    public string LastPlayedText => LastActivity is { } d ? d.ToLocalTime().ToString("dd/MM/yyyy") : "—";

    [JsonIgnore] public string PlatformText => string.Join(", ", Platforms);
    [JsonIgnore] public string GenreText => string.Join(", ", Genres);
    [JsonIgnore] public string DeveloperText => string.Join(", ", Developers);

    [JsonIgnore]
    public string ScoreText
    {
        get
        {
            var s = UserScore ?? CommunityScore ?? CriticScore;
            return s is null ? "—" : $"{s}/100";
        }
    }

    private static readonly Dictionary<string, ImageSource?> Cache = new();

    private static ImageSource? Load(string? path, int decodeWidth)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
        var key = path + "|" + decodeWidth;
        if (Cache.TryGetValue(key, out var cached)) return cached;
        try
        {
            if (System.IO.Path.GetExtension(path).Equals(".ico", StringComparison.OrdinalIgnoreCase)
                && ShellHelper.LargestIcoFrame(path) is { } frame)
            {
                // a plain BitmapImage would take the first (often smallest) frame of the .ico
                BitmapSource src = frame;
                if (frame.PixelWidth > decodeWidth)
                {
                    var s = (double)decodeWidth / frame.PixelWidth;
                    src = new TransformedBitmap(frame, new ScaleTransform(s, s));
                }
                if (src.CanFreeze) src.Freeze();
                return Cache[key] = src;
            }

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad; // don't lock the file
            bmp.DecodePixelWidth = decodeWidth;
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            bmp.Freeze();
            return Cache[key] = bmp;
        }
        catch
        {
            return Cache[key] = null;
        }
    }

    public static void ClearCache() => Cache.Clear();
}

public class LibraryFile
{
    public List<GameEntry> Games { get; set; } = new();

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString
    };

    public static string Path { get; } = System.IO.Path.Combine(AppPaths.DataDir, "library.json");

    public static LibraryFile? TryLoad()
    {
        try
        {
            if (!File.Exists(Path)) return null;
            using var fs = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return JsonSerializer.Deserialize<LibraryFile>(fs, Options);
        }
        catch
        {
            return null;
        }
    }
}
