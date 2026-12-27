using System;
using System.IO;
using System.Linq;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace SteamSlideshow
{
    /// <summary>
    /// Sets each game's InstallSize to the size of its actual ISO/ROM file,
    /// instead of Playnite's default (which measures the whole install folder -
    /// giving the same huge number to every game that shares a folder).
    /// </summary>
    internal static class InstallSizeFixer
    {
        private static readonly ILogger Logger = LogManager.GetLogger();

        public static void FixAll(IPlayniteAPI api)
        {
            var fixedCount = 0;
            var notFound = 0;

            api.Dialogs.ActivateGlobalProgress(args =>
            {
                var games = api.Database.Games.ToList();
                args.ProgressMaxValue = games.Count;

                using (api.Database.BufferedUpdate())
                {
                    foreach (var game in games)
                    {
                        if (args.CancelToken.IsCancellationRequested)
                        {
                            break;
                        }

                        args.CurrentProgressValue++;

                        try
                        {
                            var path = ResolveFilePath(api, game);
                            if (!string.IsNullOrEmpty(path) && File.Exists(path))
                            {
                                var size = (ulong)new FileInfo(path).Length;
                                if (game.InstallSize != size)
                                {
                                    game.InstallSize = size;
                                    api.Database.Games.Update(game);
                                    fixedCount++;
                                }
                            }
                            else
                            {
                                // No ISO/ROM found: clear the (wrong, folder-based)
                                // value so the column shows empty instead.
                                if (game.InstallSize != null)
                                {
                                    game.InstallSize = null;
                                    api.Database.Games.Update(game);
                                }
                                notFound++;
                            }
                        }
                        catch (Exception ex)
                        {
                            Logger.Warn($"[SteamSlideshow] Install size fix failed for {game?.Name}: {ex.Message}");
                            notFound++;
                        }
                    }
                }
            }, new GlobalProgressOptions("Corrigindo tamanhos da instalação...", true) { IsIndeterminate = false });

            api.Dialogs.ShowMessage(
                $"{fixedCount} jogo(s) atualizado(s) com o tamanho do ISO.\n" +
                $"{notFound} jogo(s) sem arquivo encontrado (tamanho deixado em branco).",
                "Corrigir tamanho da instalação");
        }

        private static string ResolveFilePath(IPlayniteAPI api, Game game)
        {
            string path = null;

            if (game.GameActions != null)
            {
                var action = game.GameActions.FirstOrDefault(a => a != null && a.IsPlayAction && !string.IsNullOrEmpty(a.Path))
                             ?? game.GameActions.FirstOrDefault(a => a != null && !string.IsNullOrEmpty(a.Path));
                path = action?.Path;
            }

            if (string.IsNullOrEmpty(path) && game.Roms != null)
            {
                path = game.Roms.FirstOrDefault(r => r != null && !string.IsNullOrEmpty(r.Path))?.Path;
            }

            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            try
            {
                // Expands {InstallDir} and other variables to an absolute path.
                return api.ExpandGameVariables(game, path);
            }
            catch
            {
                return path;
            }
        }
    }
}
