using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using Playnite.SDK.Models;

namespace SteamSlideshow
{
    /// <summary>
    /// Single source of truth for "which game, which images, which one is current",
    /// shared by the background view and the thumbnail strip. Self-contained: images
    /// come from our own Steam cache, no third-party extension involved. No auto
    /// advance - navigation is manual only (RT/LT or clicking a thumbnail).
    /// </summary>
    internal sealed class SlideshowState
    {
        public static readonly SlideshowState Instance = new SlideshowState();

        private readonly List<string> _images = new List<string>();
        private SteamMediaFetcher _fetcher;
        private Guid _fetchToken;

        public Game CurrentGame { get; private set; }
        public IReadOnlyList<string> Images => _images;
        public int CurrentIndex { get; private set; } = -1;

        public event EventHandler Changed;

        private SlideshowState()
        {
        }

        public void Initialize(string cacheRoot)
        {
            if (_fetcher == null)
            {
                _fetcher = new SteamMediaFetcher(cacheRoot);
            }
        }

        public void SetGame(Game game)
        {
            if (game == null || (CurrentGame != null && game.Id == CurrentGame.Id))
            {
                return;
            }

            CurrentGame = game;
            _images.Clear();
            CurrentIndex = -1;
            RaiseChanged();

            // Emulated games (ROMs) keep their own local art - no Steam fetch.
            if (_fetcher == null || IsEmulated(game))
            {
                return;
            }

            // Fetch/download in the background; ignore the result if the user has
            // already moved on to another game by the time it finishes.
            var token = Guid.NewGuid();
            _fetchToken = token;
            var target = game;
            var dispatcher = Dispatcher.CurrentDispatcher;

            Task.Run(async () =>
            {
                var paths = await _fetcher.GetImagesAsync(target).ConfigureAwait(false);
                dispatcher.Invoke(() =>
                {
                    if (_fetchToken != token || CurrentGame == null || CurrentGame.Id != target.Id)
                    {
                        return;
                    }

                    _images.Clear();
                    _images.AddRange(paths);
                    // Stay on -1 (the game's own background) even after images load.
                    // The slideshow only starts once the user presses RT/LT.
                    CurrentIndex = -1;
                    RaiseChanged();
                });
            });
        }

        /// <summary>
        /// Filename of the current game's launch target: its play action Path (or
        /// the first ROM). Returns the last path segment only, e.g. "Game.iso" from
        /// "{InstallDir}\Game.iso". Empty when there is nothing to show.
        /// </summary>
        public static string GetLaunchFileName(Game game)
        {
            if (game == null)
            {
                return string.Empty;
            }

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
                return string.Empty;
            }

            var idx = path.LastIndexOfAny(new[] { '\\', '/' });
            return idx >= 0 ? path.Substring(idx + 1) : path;
        }

        /// <summary>True for emulated/ROM games (SNES, PS2...). The Steam features
        /// (slideshow, prefetch, price) skip these - they carry their own local art.</summary>
        public static bool IsEmulated(Game game) => game?.Roms != null && game.Roms.Count > 0;

        /// <summary>True if this game has already been fetched (skip in prefetch).</summary>
        public bool IsCached(Game game) => _fetcher?.HasCache(game) ?? true;

        /// <summary>Clears a game's cache so it will be refetched next time.</summary>
        public void InvalidateCache(Game game) => _fetcher?.InvalidateCache(game);

        /// <summary>One-time rename of GUID cache folders to AppID-based names.</summary>
        public void MigrateCache(Dictionary<Guid, int> gameIdToAppId) => _fetcher?.MigrateToAppIdKeys(gameIdToAppId);

        /// <summary>Fetches the game's Steam videos (blocking; call off the UI thread).</summary>
        public List<SteamVideo> GetVideos(Game game)
        {
            return _fetcher != null
                ? _fetcher.GetVideosAsync(game).GetAwaiter().GetResult()
                : new List<SteamVideo>();
        }

        /// <summary>Downloads a game's images without touching the current view.
        /// Used by the background prefetch pass.</summary>
        public async Task PrefetchAsync(Game game)
        {
            if (_fetcher != null)
            {
                await _fetcher.GetImagesAsync(game).ConfigureAwait(false);
            }
        }

        /// <summary>Fetches a game's images synchronously and returns how many were
        /// found. Used by the manual "Definir AppID" action. Call off the UI thread.</summary>
        public int DownloadNow(Game game)
        {
            if (_fetcher == null || game == null)
            {
                return 0;
            }

            return _fetcher.GetImagesAsync(game).GetAwaiter().GetResult().Count;
        }

        /// <summary>Reloads a game even if it is already the current one (so a freshly
        /// set AppID takes effect on screen without reselecting).</summary>
        public void ForceReload(Game game)
        {
            CurrentGame = null;
            SetGame(game);
        }

        private readonly HashSet<string> _priceInFlight = new HashSet<string>();

        /// <summary>Ensures a game's price is cached, fetching it in the background if
        /// missing (deduped per key). PriceStore raises Changed when it lands.</summary>
        public void EnsurePrice(Game game)
        {
            if (_fetcher == null || game == null)
            {
                return;
            }

            var key = PriceKeys.For(game);
            if (key == null || PriceStore.Instance.TryGet(key, out _))
            {
                return;
            }

            lock (_priceInFlight)
            {
                if (!_priceInFlight.Add(key))
                {
                    return;
                }
            }

            Task.Run(async () =>
            {
                try
                {
                    var info = await ResolvePriceAsync(game).ConfigureAwait(false);
                    PriceStore.Instance.Set(key, info, true);
                }
                catch
                {
                    // Non-fatal; will be retried next time it is viewed.
                }
                finally
                {
                    lock (_priceInFlight)
                    {
                        _priceInFlight.Remove(key);
                    }
                }
            });
        }

        /// <summary>Resolves a game's price: Steam first (if it has an AppID), then GOG
        /// by name. Returns null when the lookup couldn't be determined (network/rate
        /// limit) so the caller does NOT cache a false "no price" and retries later.</summary>
        public async Task<PriceInfo> ResolvePriceAsync(Game game)
        {
            var appId = SteamLinks.GetAppId(game);

            PriceInfo steam = null;
            if (appId != null)
            {
                steam = await _fetcher.GetPriceAsync(appId.Value).ConfigureAwait(false);
                if (steam != null && (steam.HasPrice || steam.IsFree))
                {
                    return steam;
                }
            }

            var gog = await GogPriceFetcher.SearchPriceAsync(game?.Name).ConfigureAwait(false);
            if (gog != null && (gog.HasPrice || gog.IsFree))
            {
                return gog;
            }

            // No price anywhere. Only cache a "no price" marker if a lookup actually
            // completed (determined); if every attempt failed, return null to retry.
            var steamDetermined = appId == null || steam != null;
            var gogDetermined = gog != null;
            if (!steamDetermined && !gogDetermined)
            {
                return null;
            }

            return new PriceInfo
            {
                Source = appId != null ? "Steam" : "GOG",
                Currency = "USD",
                HasPrice = false,
                FetchedUtc = DateTime.UtcNow
            };
        }

        /// <summary>Resolves a game's price synchronously (for the batch total). Call
        /// off the UI thread. Returns the cache key and the price.</summary>
        public KeyValuePair<string, PriceInfo> ResolvePriceBlocking(Game game)
        {
            var key = PriceKeys.For(game);
            var info = _fetcher != null ? ResolvePriceAsync(game).GetAwaiter().GetResult() : null;
            return new KeyValuePair<string, PriceInfo>(key, info);
        }

        public void Next() => Step(1);

        public void Previous() => Step(-1);

        public void SelectIndex(int index)
        {
            if (index < 0 || index >= _images.Count)
            {
                return;
            }

            CurrentIndex = index;
            RaiseChanged();
        }

        private void Step(int direction)
        {
            if (_images.Count == 0)
            {
                return;
            }

            if (CurrentIndex < 0)
            {
                // Starting the slideshow from the game's own background:
                // RT goes to the first image, LT to the last.
                CurrentIndex = direction > 0 ? 0 : _images.Count - 1;
            }
            else
            {
                CurrentIndex = ((CurrentIndex + direction) % _images.Count + _images.Count) % _images.Count;
            }

            RaiseChanged();
        }

        private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);
    }
}
