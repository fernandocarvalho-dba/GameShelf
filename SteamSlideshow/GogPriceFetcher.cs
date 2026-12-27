using System;
using System.Globalization;
using System.Net.Http;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Playnite.SDK;

namespace SteamSlideshow
{
    /// <summary>
    /// Fallback price source for games not sold on Steam. Searches GOG's public
    /// catalog by name (validated with <see cref="TitleMatch"/>) and returns the
    /// full/current price in USD. Many classic/DRM-free PC titles missing from Steam
    /// live on GOG; obscure or delisted games simply won't match (no price).
    /// </summary>
    internal static class GogPriceFetcher
    {
        private static readonly ILogger Logger = LogManager.GetLogger();
        private static readonly HttpClient Http = CreateClient();

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            client.DefaultRequestHeaders.TryAddWithoutValidation(
                "User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36");
            return client;
        }

        /// <summary>Returns a PriceInfo (with or without a price), or null when the
        /// request itself failed (network/rate limit) so the caller can retry later
        /// instead of caching a false "no price".</summary>
        public static async Task<PriceInfo> SearchPriceAsync(string gameName)
        {
            var info = new PriceInfo
            {
                Source = "GOG",
                Currency = "USD",
                FetchedUtc = DateTime.UtcNow,
                HasPrice = false
            };

            if (string.IsNullOrWhiteSpace(gameName))
            {
                return info;
            }

            try
            {
                var url = "https://catalog.gog.com/v1/catalog?limit=10&query=like:" +
                          Uri.EscapeDataString(gameName) +
                          "&order=desc:score&productType=in:game,pack&countryCode=US&currencyCode=USD&locale=en-US";

                var json = await Http.GetStringAsync(url).ConfigureAwait(false);
                var products = JObject.Parse(json)["products"] as JArray;
                if (products == null)
                {
                    return info;
                }

                foreach (var p in products)
                {
                    var title = (string)p["title"];
                    if (string.IsNullOrEmpty(title) || !TitleMatch.MatchesLoose(gameName, title))
                    {
                        continue;
                    }

                    var price = p["price"];
                    if (price == null || price.Type == JTokenType.Null)
                    {
                        // Matched but not purchasable (e.g. "coming soon"): keep looking.
                        continue;
                    }

                    // Amounts are decimal strings like "19.99".
                    var baseCents = ToCents((string)price["baseMoney"]?["amount"]);
                    var finalCents = ToCents((string)price["finalMoney"]?["amount"]);
                    if (baseCents == null)
                    {
                        continue;
                    }

                    info.InitialCents = baseCents.Value;
                    info.FinalCents = finalCents ?? baseCents.Value;
                    if (info.InitialCents > 0)
                    {
                        info.DiscountPercent = (int)Math.Round(
                            100.0 * (info.InitialCents - info.FinalCents) / info.InitialCents);
                    }

                    info.HasPrice = info.InitialCents > 0; // treat free-to-claim as "no price value"
                    info.IsFree = info.InitialCents == 0;
                    return info;
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"[SteamSlideshow] GOG price search failed for '{gameName}': {ex.Message}");
                return null; // request failed -> undetermined, let the caller retry later
            }

            return info; // searched OK but no matching product -> determined "no GOG price"
        }

        private static long? ToCents(string amount)
        {
            if (string.IsNullOrEmpty(amount))
            {
                return null;
            }

            if (decimal.TryParse(amount, NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
            {
                return (long)Math.Round(value * 100m);
            }

            return null;
        }
    }
}
