using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GameShelf;

/// <summary>Minimal client for Steam's public store endpoints (no API key needed).</summary>
public static class SteamClient
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("GameShelf/1.0");
        return c;
    }

    public record Hit(int Id, string Name, string? TinyImage);

    public class Info
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string? Description { get; set; }
        public List<string> Genres { get; set; } = new();
        public List<string> Developers { get; set; } = new();
        public List<string> Publishers { get; set; } = new();
        public int? Year { get; set; }
    }

    public static async Task<List<Hit>> SearchAsync(string term)
    {
        var url = "https://store.steampowered.com/api/storesearch/?l=portuguese&cc=br&term=" + Uri.EscapeDataString(term);
        using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
        var hits = new List<Hit>();
        if (doc.RootElement.TryGetProperty("items", out var items))
        {
            foreach (var it in items.EnumerateArray())
            {
                if (!it.TryGetProperty("id", out var id) || !it.TryGetProperty("name", out var name)) continue;
                var tiny = it.TryGetProperty("tiny_image", out var t) ? t.GetString() : null;
                hits.Add(new Hit(id.GetInt32(), name.GetString() ?? "", tiny));
            }
        }
        return hits;
    }

    public static async Task<Info?> GetInfoAsync(int appId)
    {
        var url = $"https://store.steampowered.com/api/appdetails?l=portuguese&cc=br&appids={appId}";
        using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
        if (!doc.RootElement.TryGetProperty(appId.ToString(), out var app)
            || !app.TryGetProperty("success", out var ok) || !ok.GetBoolean()
            || !app.TryGetProperty("data", out var data))
            return null;

        var info = new Info { Id = appId, Name = Str(data, "name") ?? "" };
        var desc = Str(data, "short_description");
        info.Description = desc is null ? null : WebUtility.HtmlDecode(desc).Trim();
        info.Developers = StrList(data, "developers");
        info.Publishers = StrList(data, "publishers");
        if (data.TryGetProperty("genres", out var genres))
            info.Genres = genres.EnumerateArray().Select(g => Str(g, "description")).Where(s => s != null).Select(s => s!).ToList();
        if (data.TryGetProperty("release_date", out var rd) && Str(rd, "date") is { } date
            && Regex.Match(date, @"\d{4}") is { Success: true } m)
            info.Year = int.Parse(m.Value);
        return info;
    }

    /// <summary>Downloads the portrait capsule (falls back to the header banner). Returns the saved path or null.</summary>
    public static async Task<string?> DownloadCoverAsync(int appId, string path)
    {
        foreach (var file in new[] { "library_600x900.jpg", "header.jpg" })
        {
            try
            {
                var bytes = await Http.GetByteArrayAsync($"https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/{file}");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await File.WriteAllBytesAsync(path, bytes);
                return path;
            }
            catch (HttpRequestException) { /* try the next image */ }
        }
        return null;
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static List<string> StrList(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList()
            : new();
}
