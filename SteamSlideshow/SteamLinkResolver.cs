using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace SteamSlideshow
{
    /// <summary>
    /// For every game without a Steam store link, searches Steam by name (best
    /// guess), saves the resulting store URL as a link, and tags the game for
    /// review (since a best-guess match can be wrong).
    /// </summary>
    internal static class SteamLinkResolver
    {
        public const string TagReview = "Steam: link automático (revisar)";

        private static readonly ILogger Logger = LogManager.GetLogger();

        public static void ResolveMissingLinks(IPlayniteAPI api)
        {
            var targets = api.Database.Games
                .Where(g => !string.IsNullOrWhiteSpace(g?.Name) && SteamLinks.GetAppId(g) == null)
                .ToList();

            if (targets.Count == 0)
            {
                api.Dialogs.ShowMessage("Nenhum jogo sem link da Steam.", TagReview);
                return;
            }

            var added = 0;
            var reviewTagId = SteamMatchAnalyzer.EnsureTag(api, TagReview);

            var progress = api.Dialogs.ActivateGlobalProgress(args =>
            {
                args.ProgressMaxValue = targets.Count;

                using (api.Database.BufferedUpdate())
                {
                    foreach (var game in targets)
                    {
                        if (args.CancelToken.IsCancellationRequested)
                        {
                            break;
                        }

                        args.CurrentProgressValue++;
                        args.Text = $"Buscando na Steam: {game.Name}";

                        try
                        {
                            var appId = SteamMediaFetcher.SearchAppIdByNameAsync(game.Name).GetAwaiter().GetResult();
                            if (appId != null)
                            {
                                if (game.Links == null)
                                {
                                    game.Links = new ObservableCollection<Link>();
                                }

                                game.Links.Add(new Link("Steam", $"https://store.steampowered.com/app/{appId}/"));

                                if (game.TagIds == null)
                                {
                                    game.TagIds = new List<Guid>();
                                }

                                if (!game.TagIds.Contains(reviewTagId))
                                {
                                    game.TagIds.Add(reviewTagId);
                                }

                                api.Database.Games.Update(game);

                                // The game had a stale "no images" cache; clear it so
                                // the slideshow refetches now that it has a Steam link.
                                SlideshowState.Instance.InvalidateCache(game);
                                added++;
                            }
                        }
                        catch (Exception ex)
                        {
                            Logger.Warn($"[SteamSlideshow] Resolve link failed for '{game.Name}': {ex.Message}");
                        }

                        // Gentle throttle on the Steam search endpoint.
                        Thread.Sleep(200);
                    }
                }
            }, new GlobalProgressOptions("Buscando URLs da Steam...", true) { IsIndeterminate = false });

            api.Dialogs.ShowMessage(
                $"{added} link(s) da Steam adicionado(s) de {targets.Count} jogo(s) sem correspondência.\n\n" +
                $"Os jogos afetados receberam a tag \"{TagReview}\" para você revisar.",
                TagReview);
        }
    }
}
