using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace SteamSlideshow
{
    /// <summary>
    /// Sums the collection's value (full/initial price) from the price cache, offering
    /// to fetch any prices still missing. Prices come from Steam (by AppID) with a GOG
    /// fallback by name, plus any manual prices. Reports a per-source breakdown.
    /// </summary>
    internal static class PriceTotals
    {
        public const string Caption = "Valor da coleção";

        private static readonly ILogger Logger = LogManager.GetLogger();

        public static void ShowTotal(IPlayniteAPI api)
        {
            try
            {
                var games = api.Database.Games.Where(g => !SlideshowState.IsEmulated(g)).ToList();

                var missing = games
                    .Where(g => !PriceStore.Instance.TryGet(PriceKeys.For(g), out _))
                    .ToList();

                if (missing.Count > 0)
                {
                    var ask = api.Dialogs.ShowMessage(
                        $"{missing.Count} jogo(s) ainda sem preço no cache.\n\n" +
                        "Buscar os preços faltantes agora (Steam + GOG)? " +
                        "Pode levar alguns minutos; dá pra cancelar.",
                        Caption, System.Windows.MessageBoxButton.YesNo);

                    if (ask == System.Windows.MessageBoxResult.Yes)
                    {
                        FetchMissing(api, missing);
                    }
                }

                ShowDashboard(api);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "[SteamSlideshow] ShowTotal failed.");
                api.Dialogs.ShowErrorMessage(ex.Message, Caption);
            }
        }

        private static void ShowDashboard(IPlayniteAPI api)
        {
            var window = new System.Windows.Window
            {
                Title = Caption,
                Width = 960,
                Height = 700,
                Content = new ValueStatsControl(api),
                WindowStartupLocation = System.Windows.WindowStartupLocation.CenterOwner,
                Background = System.Windows.Media.Brushes.Black
            };

            try { window.Owner = api.Dialogs.GetCurrentAppWindow(); } catch { }

            window.KeyDown += (s, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Escape)
                {
                    window.Close();
                }
            };

            window.ShowDialog();
        }

        private static void FetchMissing(IPlayniteAPI api, List<Game> missing)
        {
            api.Dialogs.ActivateGlobalProgress(args =>
            {
                args.ProgressMaxValue = missing.Count;

                foreach (var game in missing)
                {
                    if (args.CancelToken.IsCancellationRequested)
                    {
                        break;
                    }

                    args.CurrentProgressValue++;
                    args.Text = $"Buscando preços... {args.CurrentProgressValue}/{missing.Count}";

                    try
                    {
                        var pair = SlideshowState.Instance.ResolvePriceBlocking(game);
                        if (pair.Key != null && pair.Value != null)
                        {
                            PriceStore.Instance.Set(pair.Key, pair.Value, false);
                        }
                    }
                    catch (Exception ex)
                    {
                        Logger.Warn($"[SteamSlideshow] Price fetch failed for '{game?.Name}': {ex.Message}");
                    }

                    // Throttle to stay under Steam's appdetails rate limit (~200 / 5 min).
                    Thread.Sleep(1500);
                }

                PriceStore.Instance.Flush();
            }, new GlobalProgressOptions("Buscando preços faltantes...", true) { IsIndeterminate = false });
        }
    }
}
