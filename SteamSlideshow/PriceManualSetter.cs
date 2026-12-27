using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Playnite.SDK;

namespace SteamSlideshow
{
    /// <summary>
    /// Manual price entry (USD) for the selected game - the reliable fallback for
    /// games neither Steam nor GOG has a price for. A manual price is cached like any
    /// other and won't be overwritten by the auto lookups.
    /// </summary>
    internal static class PriceManualSetter
    {
        public const string Caption = "Definir preço manual";

        private static readonly ILogger Logger = LogManager.GetLogger();

        public static void SetForSelected(IPlayniteAPI api)
        {
            try
            {
                var game = api.MainView?.SelectedGames?.FirstOrDefault();
                if (game == null)
                {
                    api.Dialogs.ShowMessage("Selecione um jogo na biblioteca primeiro.", Caption);
                    return;
                }

                var key = PriceKeys.For(game);
                var currentText = string.Empty;
                if (PriceStore.Instance.TryGet(key, out var current) && current != null && current.HasPrice)
                {
                    currentText = (current.InitialCents / 100.0).ToString("0.00", CultureInfo.InvariantCulture);
                }

                var input = api.Dialogs.SelectString(
                    $"Jogo: {game.Name}\n\nPreço em USD (ex: 39.99). Deixe vazio para limpar:",
                    Caption, currentText);
                if (input == null || !input.Result)
                {
                    return;
                }

                var text = (input.SelectedString ?? string.Empty).Trim();
                if (text.Length == 0)
                {
                    // Clear: cache a no-price marker so it shows "Sem preço" and isn't re-fetched.
                    PriceStore.Instance.Set(key, new PriceInfo
                    {
                        Source = "Manual",
                        Currency = "USD",
                        HasPrice = false,
                        FetchedUtc = DateTime.UtcNow
                    }, true);
                    SlideshowState.Instance.ForceReload(game);
                    api.Dialogs.ShowMessage($"Preço de \"{game.Name}\" limpo.", Caption);
                    return;
                }

                if (!TryParseCents(text, out var cents))
                {
                    api.Dialogs.ShowErrorMessage("Valor inválido. Use algo como 39.99", Caption);
                    return;
                }

                PriceStore.Instance.Set(key, new PriceInfo
                {
                    Source = "Manual",
                    Currency = "USD",
                    HasPrice = true,
                    InitialCents = cents,
                    FinalCents = cents,
                    FetchedUtc = DateTime.UtcNow
                }, true);

                SlideshowState.Instance.ForceReload(game);
                api.Dialogs.ShowMessage(
                    $"Preço de \"{game.Name}\" definido: {PriceInfo.Format(cents, "USD")}.", Caption);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "[SteamSlideshow] Manual price failed.");
                api.Dialogs.ShowErrorMessage(ex.Message, Caption);
            }
        }

        private static bool TryParseCents(string text, out long cents)
        {
            cents = 0;

            // Accept "$39.99", "39,99", "39.99".
            var cleaned = Regex.Replace(text, @"[^0-9.,]", "").Replace(",", ".");
            if (cleaned.Length == 0)
            {
                return false;
            }

            if (decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) && value >= 0)
            {
                cents = (long)Math.Round(value * 100m);
                return true;
            }

            return false;
        }
    }
}
