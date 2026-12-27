using System;
using System.Globalization;

namespace SteamSlideshow
{
    /// <summary>A game's Steam price snapshot (in the store's cents), cached to disk.</summary>
    internal class PriceInfo
    {
        public int AppId { get; set; }
        public bool HasPrice { get; set; }       // false = free, delisted, or not for sale
        public bool IsFree { get; set; }
        public long InitialCents { get; set; }    // full price (no discount)
        public long FinalCents { get; set; }      // current price (after discount)
        public int DiscountPercent { get; set; }
        public string Currency { get; set; }
        public string Source { get; set; }        // "Steam", "GOG" or "Manual"
        public DateTime FetchedUtc { get; set; }

        // "." for thousands, "," for decimals (e.g. R$ 35.807,32).
        private static readonly NumberFormatInfo NumberFmt = new NumberFormatInfo
        {
            NumberGroupSeparator = ".",
            NumberDecimalSeparator = ",",
            NumberGroupSizes = new[] { 3 }
        };

        public static string Format(long cents, string currency)
        {
            return Symbol(currency) + (cents / 100.0).ToString("#,##0.00", NumberFmt);
        }

        /// <summary>Formats a USD amount converted to the target currency at the given
        /// USD-&gt;currency rate (display only; stored values remain USD).</summary>
        public static string FormatConverted(long usdCents, string currency, double rate)
        {
            var converted = (long)System.Math.Round(usdCents * rate);
            return Format(converted, currency);
        }

        public static string Symbol(string currency)
        {
            switch ((currency ?? string.Empty).ToUpperInvariant())
            {
                case "USD": return "$";
                case "BRL": return "R$ ";
                case "EUR": return "€";
                case "GBP": return "£";
                case "JPY": return "¥";
                case "CAD": return "CA$";
                case "AUD": return "A$";
                default: return string.IsNullOrEmpty(currency) ? "$" : currency + " ";
            }
        }
    }
}
