using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Playnite.SDK;

namespace SteamSlideshow
{
    /// <summary>
    /// Converts the USD-based prices to a display currency using the latest exchange
    /// rate (open.er-api.com, no key). Rates are cached to disk and refreshed at most
    /// once a day; the chosen currency is remembered. Stored prices stay in USD - this
    /// only affects display.
    /// </summary>
    internal static class CurrencyService
    {
        public static readonly string[] Currencies = { "USD", "BRL", "EUR", "GBP", "JPY", "CAD", "AUD" };

        private static readonly ILogger Logger = LogManager.GetLogger();
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        private static readonly object Lock = new object();

        private static string _path;
        private static string _selected = "USD";
        private static Dictionary<string, double> _rates;
        private static DateTime _fetchedUtc = DateTime.MinValue;

        public static void Initialize(string path)
        {
            _path = path;
            try
            {
                if (File.Exists(path))
                {
                    var root = JObject.Parse(File.ReadAllText(path));
                    _selected = (string)root["selected"] ?? "USD";
                    _fetchedUtc = (DateTime?)root["fetchedUtc"] ?? DateTime.MinValue;
                    _rates = root["rates"]?.ToObject<Dictionary<string, double>>();
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"[SteamSlideshow] Currency cache load failed: {ex.Message}");
            }
        }

        public static string SelectedCurrency
        {
            get { return _selected; }
            set
            {
                _selected = string.IsNullOrEmpty(value) ? "USD" : value;
                Save();
            }
        }

        /// <summary>USD -&gt; currency multiplier. 1.0 for USD or when unavailable.</summary>
        public static double GetRate(string currency)
        {
            if (string.IsNullOrEmpty(currency) || currency == "USD")
            {
                return 1.0;
            }

            EnsureFresh();

            lock (Lock)
            {
                return _rates != null && _rates.TryGetValue(currency, out var r) && r > 0 ? r : 1.0;
            }
        }

        private static void EnsureFresh()
        {
            lock (Lock)
            {
                if (_rates != null && (DateTime.UtcNow - _fetchedUtc) < TimeSpan.FromHours(24))
                {
                    return;
                }
            }

            try
            {
                var json = Http.GetStringAsync("https://open.er-api.com/v6/latest/USD").GetAwaiter().GetResult();
                var root = JObject.Parse(json);
                if ((string)root["result"] == "success")
                {
                    var rates = root["rates"]?.ToObject<Dictionary<string, double>>();
                    if (rates != null && rates.Count > 0)
                    {
                        lock (Lock)
                        {
                            _rates = rates;
                            _fetchedUtc = DateTime.UtcNow;
                        }
                        Save();
                    }
                }
            }
            catch (Exception ex)
            {
                // Keep whatever (possibly stale) rates we already have.
                Logger.Warn($"[SteamSlideshow] Exchange rate fetch failed: {ex.Message}");
            }
        }

        private static void Save()
        {
            try
            {
                if (_path == null)
                {
                    return;
                }

                Dictionary<string, double> rates;
                DateTime fetched;
                lock (Lock)
                {
                    rates = _rates;
                    fetched = _fetchedUtc;
                }

                var root = new JObject
                {
                    ["selected"] = _selected,
                    ["fetchedUtc"] = fetched,
                    ["rates"] = rates != null ? JToken.FromObject(rates) : null
                };
                File.WriteAllText(_path, root.ToString(Formatting.None));
            }
            catch (Exception ex)
            {
                Logger.Warn($"[SteamSlideshow] Currency cache save failed: {ex.Message}");
            }
        }
    }
}
