using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;

namespace GameShelf;

public partial class SearchWindow : Window
{
    private static readonly string CoverDir = Path.Combine(AppPaths.DataDir, "covers");

    public class Result
    {
        public string Title { get; set; } = "";
        public string Subtitle { get; set; } = "";
        public object? Image { get; set; }
        public GameEntry? Library { get; set; }
        public int SteamId { get; set; }
    }

    private readonly GameEntry entry;
    private readonly List<GameEntry> library;
    private readonly ObservableCollection<Result> results = new();
    private int searchVersion;

    public SearchWindow(GameEntry entry, List<GameEntry> library)
    {
        InitializeComponent();
        this.entry = entry;
        this.library = library;
        ResultsList.ItemsSource = results;
        ResultsList.SelectionChanged += (_, _) => ApplyBtn.IsEnabled = ResultsList.SelectedItem != null;
        QueryBox.Text = entry.Name;
        Loaded += async (_, _) => { QueryBox.Focus(); QueryBox.SelectAll(); await SearchAsync(); };
    }

    private async void Search_Click(object sender, RoutedEventArgs e) => await SearchAsync();

    private async void QueryBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; await SearchAsync(); }
    }

    private async Task SearchAsync()
    {
        var term = QueryBox.Text.Trim();
        var version = ++searchVersion;
        results.Clear();
        if (term.Length == 0) { StatusTxt.Text = ""; return; }

        foreach (var g in SearchLibrary(term)) results.Add(g);
        StatusTxt.Text = $"{results.Count} na biblioteca do Playnite. Buscando na Steam…";

        try
        {
            // Steam's search is strict: if the full name finds nothing, retry with fewer trailing words
            // ("Divinity Original Sin Enhanced Edition" -> "Divinity Original Sin Enhanced" -> ...)
            var words = Regex.Replace(term, @"[^\p{L}\p{N}]+", " ").Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
            var hits = new List<SteamClient.Hit>();
            for (var n = words.Count; n >= Math.Min(2, words.Count) && hits.Count == 0; n--)
            {
                hits = await SteamClient.SearchAsync(string.Join(' ', words.Take(n)));
                if (version != searchVersion) return; // a newer search replaced this one
            }
            foreach (var h in hits)
                results.Add(new Result { Title = h.Name, Subtitle = $"Steam • app {h.Id}", Image = h.TinyImage, SteamId = h.Id });
            StatusTxt.Text = $"{results.Count} resultado(s): biblioteca do Playnite e Steam.";
        }
        catch (Exception ex)
        {
            if (version != searchVersion) return;
            StatusTxt.Text = $"{results.Count} na biblioteca do Playnite. Steam indisponível: {ex.Message}";
        }
    }

    private IEnumerable<Result> SearchLibrary(string term)
    {
        var tokens = term.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Normalize).Where(t => t.Length > 0).ToList();
        var whole = Normalize(term);
        if (tokens.Count == 0) return Enumerable.Empty<Result>();

        // best matches first; names that miss some words still show up (at least half of them), ranked lower
        var minHits = Math.Max(1, (tokens.Count + 1) / 2);
        return library
            .Select(g => (Game: g, Name: Normalize(g.Name)))
            .Select(x => (x.Game, x.Name, Hits: tokens.Count(t => x.Name.Contains(t))))
            .Where(x => x.Hits >= minHits)
            .OrderByDescending(x => x.Hits)
            .ThenBy(x => x.Name == whole ? 0 : x.Name.StartsWith(whole) ? 1 : 2)
            .ThenBy(x => x.Name.Length)
            .Take(40)
            .Select(x => new Result
            {
                Title = x.Game.Name,
                Subtitle = "Playnite" + (x.Game.Platforms.Count > 0 ? " • " + string.Join(", ", x.Game.Platforms) : "")
                           + (x.Game.ReleaseYear is { } y ? " • " + y : ""),
                Image = x.Game.Cover ?? x.Game.Icon,
                Library = x.Game
            });
    }

    private async void Apply_Click(object sender, RoutedEventArgs e) => await ApplyAsync();
    private async void Results_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ResultsList.SelectedItem != null) await ApplyAsync();
    }

    private async Task ApplyAsync()
    {
        if (ResultsList.SelectedItem is not Result r) return;
        IsEnabled = false;
        try
        {
            if (r.Library != null)
            {
                var libId = r.Library.Id;
                CustomGames.Update(entry.Id, c =>
                {
                    ClearMetadata(c, deleteCover: true);
                    c.ManualLibraryId = libId;
                });
            }
            else
            {
                StatusTxt.Text = "Baixando dados da Steam…";
                var info = await SteamClient.GetInfoAsync(r.SteamId)
                           ?? throw new InvalidOperationException("a Steam não retornou dados para este jogo");
                var cover = await SteamClient.DownloadCoverAsync(r.SteamId, Path.Combine(CoverDir, entry.Id + ".jpg"));
                CustomGames.Update(entry.Id, c =>
                {
                    ClearMetadata(c, deleteCover: false); // the freshly downloaded cover has the same file name
                    c.MetaSource = "steam";
                    c.SteamAppId = r.SteamId;
                    c.Name = info.Name;
                    c.Description = info.Description;
                    c.Genres = info.Genres;
                    c.Developers = info.Developers;
                    c.Publishers = info.Publishers;
                    c.ReleaseYear = info.Year;
                    c.Platforms = new() { "PC (Windows)" };
                    c.Source = "Steam";
                    c.Cover = cover;
                });
            }
            DialogResult = true;
        }
        catch (Exception ex)
        {
            IsEnabled = true;
            MessageBox.Show(this, "Não foi possível aplicar: " + ex.Message, "Game Shelf");
        }
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        CustomGames.Update(entry.Id, c =>
        {
            ClearMetadata(c, deleteCover: true);
            if (!string.IsNullOrEmpty(c.Path)) c.Name = Path.GetFileNameWithoutExtension(c.Path);
        });
        DialogResult = true;
    }

    private static void ClearMetadata(GameEntry c, bool deleteCover)
    {
        c.ManualLibraryId = null;
        c.MetaSource = null;
        c.SteamAppId = null;
        c.Cover = null;
        c.Description = null;
        c.Genres = new();
        c.Developers = new();
        c.Publishers = new();
        c.Platforms = new();
        c.ReleaseYear = null;
        c.Source = null;
        if (!deleteCover) return;
        try
        {
            var old = Path.Combine(CoverDir, c.Id + ".jpg");
            if (File.Exists(old)) File.Delete(old);
        }
        catch { }
    }

    private static string Normalize(string s)
    {
        var sb = new StringBuilder();
        foreach (var ch in s)
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
        return sb.ToString();
    }
}
