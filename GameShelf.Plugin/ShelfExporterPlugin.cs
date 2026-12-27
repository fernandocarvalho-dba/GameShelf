using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;

namespace GameShelf.Plugin
{
    /// <summary>
    /// Exports the Playnite library to %LOCALAPPDATA%\GameShelf\library.json so the
    /// standalone GameShelf widget can display it without touching Playnite's database.
    /// </summary>
    public class ShelfExporterPlugin : GenericPlugin
    {
        private static readonly string ExportDir =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameShelf");

        private readonly object timerLock = new object();
        private Timer debounce;

        public override Guid Id { get; } = Guid.Parse("5b0f7c1e-8d2a-4c53-9a41-3e6f1d7a2b90");

        public ShelfExporterPlugin(IPlayniteAPI api) : base(api)
        {
            Properties = new GenericPluginProperties { HasSettings = false };
        }

        public override void OnApplicationStarted(OnApplicationStartedEventArgs args)
        {
            PlayniteApi.Database.Games.ItemCollectionChanged += (s, e) => ScheduleExport();
            PlayniteApi.Database.Games.ItemUpdated += (s, e) => ScheduleExport();
            ScheduleExport();
        }

        public override void OnGameStopped(OnGameStoppedEventArgs args) => ScheduleExport();
        public override void OnGameInstalled(OnGameInstalledEventArgs args) => ScheduleExport();
        public override void OnGameUninstalled(OnGameUninstalledEventArgs args) => ScheduleExport();

        public override void OnApplicationStopped(OnApplicationStoppedEventArgs args) => ExportNow();

        private void ScheduleExport()
        {
            lock (timerLock)
            {
                if (debounce == null)
                {
                    debounce = new Timer(_ => ExportNow(), null, 2000, Timeout.Infinite);
                }
                else
                {
                    debounce.Change(2000, Timeout.Infinite);
                }
            }
        }

        private void ExportNow()
        {
            try
            {
                var db = PlayniteApi.Database;
                var games = db.Games
                    .Where(g => !g.Hidden)
                    .Select(g => new Dictionary<string, object>
                    {
                        ["id"] = g.Id.ToString(),
                        ["name"] = g.Name,
                        ["installed"] = g.IsInstalled,
                        ["gameId"] = g.GameId,
                        ["pluginId"] = g.PluginId.ToString(),
                        ["installDirectory"] = g.InstallDirectory,
                        ["executables"] = Executables(g),
                        ["icon"] = Resolve(db, g.Icon),
                        ["cover"] = Resolve(db, g.CoverImage),
                        ["background"] = Resolve(db, g.BackgroundImage),
                        ["platforms"] = Names(g.Platforms),
                        ["genres"] = Names(g.Genres),
                        ["developers"] = Names(g.Developers),
                        ["publishers"] = Names(g.Publishers),
                        ["source"] = g.Source?.Name,
                        ["releaseYear"] = g.ReleaseDate?.Year,
                        ["playtime"] = g.Playtime,
                        ["playCount"] = g.PlayCount,
                        ["lastActivity"] = g.LastActivity?.ToString("o"),
                        ["added"] = g.Added?.ToString("o"),
                        ["userScore"] = g.UserScore,
                        ["criticScore"] = g.CriticScore,
                        ["communityScore"] = g.CommunityScore,
                        ["favorite"] = g.Favorite,
                        ["description"] = PlainText(g.Description)
                    })
                    .ToList();

                var json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }
                    .Serialize(new Dictionary<string, object>
                    {
                        ["exportedAt"] = DateTime.UtcNow.ToString("o"),
                        ["games"] = games
                    });

                Directory.CreateDirectory(ExportDir);
                WriteAtomic(Path.Combine(ExportDir, "library.json"), json);

                // portable widget: <Playnite>\GameShelf\data exists -> keep that copy up to date too
                var portable = Path.Combine(PlayniteApi.Paths.ApplicationPath, "GameShelf", "data");
                if (Directory.Exists(portable))
                {
                    WriteAtomic(Path.Combine(portable, "library.json"), json);
                }
            }
            catch (Exception ex)
            {
                LogManager.GetLogger().Error(ex, "GameShelf export failed");
            }
        }

        private static void WriteAtomic(string file, string json)
        {
            var tmp = file + ".tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            if (File.Exists(file))
            {
                File.Delete(file);
            }
            File.Move(tmp, file);
        }

        /// <summary>Full paths of the game's "file" actions, used by the widget to match dropped shortcuts.</summary>
        private List<string> Executables(Game g)
        {
            var result = new List<string>();
            if (g.GameActions == null)
            {
                return result;
            }
            foreach (var action in g.GameActions)
            {
                if (action.Type != GameActionType.File || string.IsNullOrEmpty(action.Path))
                {
                    continue;
                }
                try
                {
                    var path = PlayniteApi.ExpandGameVariables(g, action.Path);
                    if (!string.IsNullOrEmpty(path))
                    {
                        result.Add(path);
                    }
                }
                catch
                {
                    // unresolvable variable: skip this action
                }
            }
            return result;
        }

        private static string Resolve(IGameDatabaseAPI db, string relative)
        {
            if (string.IsNullOrEmpty(relative))
            {
                return null;
            }
            var full = db.GetFullFilePath(relative);
            return File.Exists(full) ? full : null;
        }

        private static List<string> Names<T>(IEnumerable<T> items) where T : DatabaseObject
            => items?.Select(i => i.Name).ToList() ?? new List<string>();

        private static string PlainText(string html)
        {
            if (string.IsNullOrWhiteSpace(html))
            {
                return null;
            }
            var text = Regex.Replace(html, @"<\s*br\s*/?>|</p>", "\n", RegexOptions.IgnoreCase);
            text = Regex.Replace(text, "<[^>]+>", string.Empty);
            return System.Net.WebUtility.HtmlDecode(text).Trim();
        }
    }
}
