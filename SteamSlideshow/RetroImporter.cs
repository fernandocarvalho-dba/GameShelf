using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace SteamSlideshow
{
    /// <summary>
    /// Imports a RetroBat/EmulationStation system into Playnite from its gamelist.xml:
    /// metadata + local media (referenced in place) + ROM + a play action that runs
    /// RetroBat's emulatorLauncher (which resolves core/bezel per system). Re-runnable
    /// (dedups by CRC within the system's Source).
    /// </summary>
    internal static class RetroImporter
    {
        public const string Caption = "Importar sistema (RetroBat)";

        // Set by LocateRetroBat() from the folder the user picked once (remembered in the plugin data).
        private static string RetrobatLauncher;
        private static string RetrobatWorkDir;

        private const string EmulatorName = "RetroBat";
        private const string SourceName = "RetroBat";

        private static readonly ILogger Logger = LogManager.GetLogger();

        // RetroBat system id -> friendly Playnite platform name.
        private static readonly Dictionary<string, string> PlatformNames =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "snes", "Super Nintendo Entertainment System" },
                { "nes", "Nintendo Entertainment System" },
                { "n64", "Nintendo 64" },
                { "gba", "Game Boy Advance" },
                { "gbc", "Game Boy Color" },
                { "megadrive", "Sega Genesis" },
                { "psx", "Sony PlayStation" },
                { "ps2", "Sony PlayStation 2" },
                { "gamecube", "Nintendo GameCube" },
                { "dreamcast", "Sega Dreamcast" }
            };

        public static void Run(IPlayniteAPI api, string dataPath)
        {
            try
            {
                if (!LocateRetroBat(api, Path.Combine(dataPath, "retrobat.txt")))
                {
                    return;
                }

                var folderInput = api.Dialogs.SelectString(
                    "Pasta de ROMs do sistema (contém o gamelist.xml):", Caption, string.Empty);
                if (folderInput == null || !folderInput.Result || string.IsNullOrWhiteSpace(folderInput.SelectedString))
                {
                    return;
                }

                var romsFolder = folderInput.SelectedString.Trim().TrimEnd('\\');
                var gamelist = Path.Combine(romsFolder, "gamelist.xml");
                if (!File.Exists(gamelist))
                {
                    api.Dialogs.ShowErrorMessage($"gamelist.xml não encontrado em:\n{romsFolder}", Caption);
                    return;
                }

                var regionInput = api.Dialogs.SelectString(
                    "Filtro de região (parte do caminho, ex: PT-BR). Vazio = todos:", Caption, "PT-BR");
                if (regionInput == null || !regionInput.Result)
                {
                    return;
                }
                var regionFilter = (regionInput.SelectedString ?? string.Empty).Trim();

                var systemId = Path.GetFileName(romsFolder).ToLowerInvariant();
                var platformName = PlatformNames.TryGetValue(systemId, out var pn) ? pn : systemId;

                Import(api, romsFolder, gamelist, systemId, platformName, regionFilter);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "[SteamSlideshow] RetroImporter.Run failed.");
                api.Dialogs.ShowErrorMessage(ex.Message, Caption);
            }
        }

        /// <summary>Finds emulatorLauncher.exe, asking for the RetroBat folder the first time.</summary>
        private static bool LocateRetroBat(IPlayniteAPI api, string settingsFile)
        {
            var root = File.Exists(settingsFile) ? File.ReadAllText(settingsFile).Trim() : null;
            if (string.IsNullOrEmpty(root) || !File.Exists(LauncherIn(root)))
            {
                api.Dialogs.ShowMessage("Selecione a pasta onde o RetroBat está instalado.", Caption);
                root = api.Dialogs.SelectFolder();
                if (string.IsNullOrEmpty(root))
                {
                    return false;
                }
                if (!File.Exists(LauncherIn(root)))
                {
                    api.Dialogs.ShowErrorMessage($"Não encontrei o launcher do RetroBat em:\n{LauncherIn(root)}", Caption);
                    return false;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(settingsFile));
                File.WriteAllText(settingsFile, root);
            }

            RetrobatWorkDir = Path.Combine(root, "emulationstation");
            RetrobatLauncher = LauncherIn(root);
            return true;
        }

        private static string LauncherIn(string root) => Path.Combine(root, "emulationstation", "emulatorLauncher.exe");

        private static void Import(IPlayniteAPI api, string romsFolder, string gamelistPath,
            string systemId, string platformName, string regionFilter)
        {
            var doc = XDocument.Load(gamelistPath);
            var entries = doc.Root?.Elements("game").ToList() ?? new List<XElement>();

            var platformId = EnsureItem(api.Database.Platforms, platformName);
            var sourceId = EnsureItem(api.Database.Sources, SourceName);
            var profileId = EnsureEmulatorProfile(api, systemId, platformId);
            var emulatorId = api.Database.Emulators.First(e => e.Name == EmulatorName).Id;

            // Dedup: CRCs already imported for this source.
            var existingCrc = new HashSet<string>(
                api.Database.Games.Where(g => g.SourceId == sourceId && !string.IsNullOrEmpty(g.GameId))
                                  .Select(g => g.GameId), StringComparer.OrdinalIgnoreCase);

            var added = 0;
            var skipped = 0;
            var noRom = 0;

            api.Dialogs.ActivateGlobalProgress(args =>
            {
                args.ProgressMaxValue = entries.Count;

                using (api.Database.BufferedUpdate())
                {
                    foreach (var e in entries)
                    {
                        if (args.CancelToken.IsCancellationRequested)
                        {
                            break;
                        }

                        args.CurrentProgressValue++;

                        var relPath = e.Element("path")?.Value;
                        if (string.IsNullOrEmpty(relPath))
                        {
                            continue;
                        }

                        if (!string.IsNullOrEmpty(regionFilter) &&
                            relPath.IndexOf(regionFilter, StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            continue;
                        }

                        var romPath = Resolve(romsFolder, relPath);
                        if (romPath == null || !File.Exists(romPath))
                        {
                            noRom++;
                            continue;
                        }

                        var crc = e.Element("crc32")?.Value?.Trim();
                        if (!string.IsNullOrEmpty(crc) && !existingCrc.Add(crc))
                        {
                            skipped++;
                            continue;
                        }

                        var name = e.Element("name")?.Value?.Trim();
                        if (string.IsNullOrEmpty(name))
                        {
                            name = Path.GetFileNameWithoutExtension(romPath);
                        }

                        args.Text = $"Importando: {name}";

                        var game = BuildGame(api, e, name, romPath, romsFolder, crc,
                            platformId, sourceId, emulatorId, profileId, regionFilter);
                        api.Database.Games.Add(game);
                        added++;
                    }
                }
            }, new GlobalProgressOptions($"Importando {systemId}...", true) { IsIndeterminate = false });

            api.Dialogs.ShowMessage(
                $"Importação de \"{systemId}\" concluída.\n\n" +
                $"Adicionados: {added}\n" +
                $"Já existiam (pulados): {skipped}\n" +
                $"Sem ROM no disco (ignorados): {noRom}\n" +
                $"Plataforma: {platformName}\n" +
                $"Emulador: {EmulatorName} (perfil {systemId})",
                Caption);
        }

        private static Game BuildGame(IPlayniteAPI api, XElement e, string name, string romPath,
            string romsFolder, string crc, Guid platformId, Guid sourceId, Guid emulatorId,
            string profileId, string regionFilter)
        {
            var game = new Game(name)
            {
                GameId = crc,
                Description = e.Element("desc")?.Value?.Trim(),
                IsInstalled = true,
                InstallDirectory = Path.GetDirectoryName(romPath),
                PlatformIds = new List<Guid> { platformId },
                SourceId = sourceId,
                Roms = new ObservableCollection<GameRom>
                {
                    new GameRom { Name = Path.GetFileName(romPath), Path = romPath }
                }
            };

            game.GameActions = new ObservableCollection<GameAction>
            {
                new GameAction
                {
                    Name = "Jogar",
                    Type = GameActionType.Emulator,
                    EmulatorId = emulatorId,
                    EmulatorProfileId = profileId,
                    IsPlayAction = true
                }
            };

            // Companies / genres.
            var devs = SplitList(e.Element("developer")?.Value);
            if (devs.Count > 0) game.DeveloperIds = devs.Select(d => EnsureItem(api.Database.Companies, d)).ToList();
            var pubs = SplitList(e.Element("publisher")?.Value);
            if (pubs.Count > 0) game.PublisherIds = pubs.Select(p => EnsureItem(api.Database.Companies, p)).ToList();
            var genres = SplitList(e.Element("genre")?.Value);
            if (genres.Count > 0) game.GenreIds = genres.Select(g => EnsureItem(api.Database.Genres, g)).ToList();

            // Category = region label (grouping within the system).
            var region = RegionLabel(e.Element("path")?.Value, regionFilter);
            if (!string.IsNullOrEmpty(region))
            {
                game.CategoryIds = new List<Guid> { EnsureItem(api.Database.Categories, region) };
            }

            // Release date, rating, play stats.
            var rd = ParseEsDate(e.Element("releasedate")?.Value);
            if (rd != null) game.ReleaseDate = rd;

            if (double.TryParse(e.Element("rating")?.Value,
                    System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture, out var rating) && rating > 0)
            {
                game.CommunityScore = (int)Math.Round(rating * 100);
            }

            if (ulong.TryParse(e.Element("playcount")?.Value, out var pc)) game.PlayCount = pc;
            var last = ParseEsDateTime(e.Element("lastplayed")?.Value);
            if (last != null) game.LastActivity = last;

            // Media referenced in place (no copy into the Playnite library).
            game.CoverImage = ResolveExisting(romsFolder, e.Element("thumbnail")?.Value);
            game.Icon = ResolveExisting(romsFolder, e.Element("marquee")?.Value);
            game.BackgroundImage = ResolveExisting(romsFolder, e.Element("image")?.Value);

            // Local video captured as a link (playback wired separately).
            var video = ResolveExisting(romsFolder, e.Element("video")?.Value);
            if (video != null)
            {
                game.Links = new ObservableCollection<Link> { new Link("Vídeo (local)", video) };
            }

            return game;
        }

        private static string EnsureEmulatorProfile(IPlayniteAPI api, string systemId, Guid platformId)
        {
            var emu = api.Database.Emulators.FirstOrDefault(x => x.Name == EmulatorName);
            if (emu == null)
            {
                emu = new Emulator(EmulatorName) { CustomProfiles = new ObservableCollection<CustomEmulatorProfile>() };
                api.Database.Emulators.Add(emu);
            }
            if (emu.CustomProfiles == null)
            {
                emu.CustomProfiles = new ObservableCollection<CustomEmulatorProfile>();
            }

            var profileName = "RetroBat " + systemId;
            var prof = emu.CustomProfiles.FirstOrDefault(p => p.Name == profileName);
            if (prof == null)
            {
                prof = new CustomEmulatorProfile
                {
                    Id = Guid.NewGuid().ToString(),
                    Name = profileName,
                    Executable = RetrobatLauncher,
                    Arguments = $"-system {systemId} -rom \"{{ImagePath}}\"",
                    WorkingDirectory = RetrobatWorkDir,
                    Platforms = new List<Guid> { platformId },
                    ImageExtensions = new List<string> { "zip", "7z", "smc", "sfc", "iso", "chd" }
                };
                emu.CustomProfiles.Add(prof);
                api.Database.Emulators.Update(emu);
            }

            return prof.Id;
        }

        private static Guid EnsureItem<T>(IItemCollection<T> collection, string name) where T : DatabaseObject
        {
            name = name?.Trim();
            if (string.IsNullOrEmpty(name))
            {
                return Guid.Empty;
            }

            var existing = collection.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            return existing?.Id ?? collection.Add(name).Id;
        }

        private static List<string> SplitList(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return new List<string>();
            }

            return value.Split(new[] { ',', '/', ';' }, StringSplitOptions.RemoveEmptyEntries)
                        .Select(s => s.Trim())
                        .Where(s => s.Length > 0)
                        .Distinct()
                        .ToList();
        }

        private static string RegionLabel(string relPath, string regionFilter)
        {
            var p = (relPath ?? string.Empty).Replace('\\', '/');
            var parts = p.Split('/').Where(x => x.Length > 0 && x != ".").ToList();
            if (parts.Count > 1)
            {
                return parts[0].Trim('#', ' ').Trim();
            }
            return "USA";
        }

        private static ReleaseDate? ParseEsDate(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length < 8)
            {
                return null;
            }

            if (int.TryParse(value.Substring(0, 4), out var y) && y > 1900 &&
                int.TryParse(value.Substring(4, 2), out var m) &&
                int.TryParse(value.Substring(6, 2), out var d))
            {
                try
                {
                    if (m >= 1 && m <= 12 && d >= 1 && d <= 31)
                    {
                        return new ReleaseDate(y, m, d);
                    }
                    return new ReleaseDate(y);
                }
                catch
                {
                    return null;
                }
            }

            return null;
        }

        private static DateTime? ParseEsDateTime(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length < 8)
            {
                return null;
            }

            if (int.TryParse(value.Substring(0, 4), out var y) && y > 1900 &&
                int.TryParse(value.Substring(4, 2), out var m) &&
                int.TryParse(value.Substring(6, 2), out var d))
            {
                try
                {
                    return new DateTime(y, Math.Min(Math.Max(m, 1), 12), Math.Min(Math.Max(d, 1), 28));
                }
                catch
                {
                    return null;
                }
            }

            return null;
        }

        private static string Resolve(string root, string relPath)
        {
            if (string.IsNullOrEmpty(relPath))
            {
                return null;
            }

            var p = relPath.Replace('/', '\\');
            if (p.StartsWith(".\\")) p = p.Substring(2);
            p = p.TrimStart('\\');
            return Path.GetFullPath(Path.Combine(root, p));
        }

        private static string ResolveExisting(string root, string relPath)
        {
            var full = Resolve(root, relPath);
            return full != null && File.Exists(full) ? full : null;
        }
    }
}
