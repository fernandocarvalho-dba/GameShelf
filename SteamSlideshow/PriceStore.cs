using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Playnite.SDK;

namespace SteamSlideshow
{
    /// <summary>
    /// On-disk cache of Steam prices (appId -&gt; PriceInfo), stored as one JSON file.
    /// Populated as a side effect of the image/appdetails fetch and by explicit
    /// lookups. Full (initial) prices are stable, so cached values stay valid for a
    /// long time; the "Valor da coleção" action can refetch missing ones on demand.
    /// </summary>
    internal sealed class PriceStore
    {
        public static readonly PriceStore Instance = new PriceStore();

        private static readonly ILogger Logger = LogManager.GetLogger();

        private readonly object _lock = new object();
        private readonly Dictionary<string, PriceInfo> _prices = new Dictionary<string, PriceInfo>();
        private string _path;

        public event EventHandler Changed;

        private PriceStore()
        {
        }

        public void Initialize(string path)
        {
            _path = path;
            try
            {
                if (File.Exists(path))
                {
                    var data = JsonConvert.DeserializeObject<Dictionary<string, PriceInfo>>(File.ReadAllText(path));
                    if (data != null)
                    {
                        lock (_lock)
                        {
                            foreach (var kv in data)
                            {
                                // Migrate old numeric (Steam AppID) keys to "app_<id>".
                                var key = kv.Key.All(char.IsDigit) ? "app_" + kv.Key : kv.Key;

                                // Backfill Source on entries cached before it existed.
                                if (kv.Value != null && string.IsNullOrEmpty(kv.Value.Source))
                                {
                                    kv.Value.Source = key.StartsWith("app_") ? "Steam" : "GOG";
                                }

                                _prices[key] = kv.Value;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"[SteamSlideshow] Price cache load failed: {ex.Message}");
            }
        }

        public bool TryGet(string key, out PriceInfo info)
        {
            if (key == null)
            {
                info = null;
                return false;
            }

            lock (_lock)
            {
                return _prices.TryGetValue(key, out info);
            }
        }

        public void Set(string key, PriceInfo info, bool save)
        {
            if (key == null || info == null)
            {
                return;
            }

            lock (_lock)
            {
                _prices[key] = info;
            }

            if (save)
            {
                Flush();
            }

            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void Flush()
        {
            try
            {
                if (_path == null)
                {
                    return;
                }

                Dictionary<string, PriceInfo> copy;
                lock (_lock)
                {
                    copy = new Dictionary<string, PriceInfo>(_prices);
                }

                File.WriteAllText(_path, JsonConvert.SerializeObject(copy));
            }
            catch (Exception ex)
            {
                Logger.Warn($"[SteamSlideshow] Price cache save failed: {ex.Message}");
            }
        }
    }
}
