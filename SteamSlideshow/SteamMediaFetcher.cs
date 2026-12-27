using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace SteamSlideshow
{
    /// <summary>
    /// Resolves a game's Steam AppID (from its store link, or a name search),
    /// asks Steam's public appdetails API for screenshots + fanart, and downloads
    /// them into a per-game cache folder. On-demand only, one game at a time.
    /// </summary>
    internal sealed class SteamMediaFetcher
    {
        private static readonly ILogger Logger = LogManager.GetLogger();

        private static readonly HttpClient Http = CreateClient();

        // Only one actual download runs at a time (on-demand + background prefetch
        // share this), which also keeps the network load gentle.
        private static readonly SemaphoreSlim FetchLock = new SemaphoreSlim(1, 1);

        private readonly string _cacheRoot;

        public SteamMediaFetcher(string cacheRoot)
        {
            _cacheRoot = cacheRoot;
            Directory.CreateDirectory(_cacheRoot);
        }

        // Cache folder name: the Steam AppID (from the store link) when available -
        // stable across library rebuilds and shared between duplicate entries -
        // otherwise the game's Playnite GUID as a fallback.
        private static string CacheKey(Game game)
        {
            var appId = SteamLinks.GetAppId(game);
            return appId != null ? "app_" + appId.Value : game.Id.ToString();
        }

        /// <summary>Deletes a game's cached images/marker so it will be refetched
        /// (used after a Steam link is added to a previously unmatched game).
        /// Clears both possible keys (old GUID folder and the AppID folder).</summary>
        public void InvalidateCache(Game game)
        {
            if (game == null)
            {
                return;
            }

            foreach (var key in new[] { game.Id.ToString(), CacheKey(game) }.Distinct())
            {
                try
                {
                    var dir = Path.Combine(_cacheRoot, key);
                    if (Directory.Exists(dir))
                    {
                        Directory.Delete(dir, true);
                    }
                }
                catch
                {
                    // Non-fatal: worst case the stale cache remains.
                }
            }
        }

        /// <summary>True once this game has already been fetched (even if it found
        /// no images), so it can be skipped.</summary>
        public bool HasCache(Game game)
        {
            if (game == null)
            {
                return true;
            }

            return File.Exists(Path.Combine(_cacheRoot, CacheKey(game), ".done"));
        }

        /// <summary>
        /// One-time migration: renames existing GUID-named cache folders to their
        /// "app_&lt;AppID&gt;" name (keeping the already-downloaded images), so the
        /// cache survives library rebuilds. Guarded by a marker so it runs once.
        /// </summary>
        public void MigrateToAppIdKeys(Dictionary<Guid, int> gameIdToAppId)
        {
            var marker = Path.Combine(_cacheRoot, ".migrated_appid");
            if (File.Exists(marker))
            {
                return;
            }

            try
            {
                foreach (var pair in gameIdToAppId)
                {
                    try
                    {
                        var src = Path.Combine(_cacheRoot, pair.Key.ToString());
                        if (!Directory.Exists(src))
                        {
                            continue;
                        }

                        var dst = Path.Combine(_cacheRoot, "app_" + pair.Value);
                        if (Directory.Exists(dst))
                        {
                            // A folder for this AppID already exists (duplicate entry):
                            // the source is redundant.
                            Directory.Delete(src, true);
                        }
                        else
                        {
                            Directory.Move(src, dst);
                        }
                    }
                    catch
                    {
                        // Skip this one; migration is best-effort.
                    }
                }

                File.WriteAllText(marker, DateTime.UtcNow.ToString("o"));
            }
            catch
            {
                // Non-fatal.
            }
        }

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
            client.DefaultRequestHeaders.TryAddWithoutValidation(
                "User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36");
            return client;
        }

        /// <summary>
        /// Returns local file paths of the game's images, downloading them the first
        /// time and reading from cache afterwards. Safe to call from a worker thread.
        /// </summary>
        public async Task<List<string>> GetImagesAsync(Game game)
        {
            var result = new List<string>();
            if (game == null)
            {
                return result;
            }

            var dir = Path.Combine(_cacheRoot, CacheKey(game));
            var doneMarker = Path.Combine(dir, ".done");

            // Already fetched before (even if it found nothing): use the cache.
            if (File.Exists(doneMarker))
            {
                return ReadCachedImages(dir);
            }

            // Serialize the actual network work so on-demand and background prefetch
            // never download at the same time (and never double-download a game).
            await FetchLock.WaitAsync().ConfigureAwait(false);
            try
            {
                // Another caller may have completed it while we waited.
                if (File.Exists(doneMarker))
                {
                    return ReadCachedImages(dir);
                }

                Directory.CreateDirectory(dir);

                var appId = ResolveAppId(game);
                if (appId == null)
                {
                    appId = await SearchAppIdByNameAsync(game.Name).ConfigureAwait(false);
                }

                if (appId != null)
                {
                    var urls = await GetImageUrlsAsync(appId.Value).ConfigureAwait(false);
                    var index = 0;
                    foreach (var url in urls)
                    {
                        var dest = Path.Combine(dir, $"{index:D4}.jpg");
                        if (await DownloadAsync(url, dest).ConfigureAwait(false))
                        {
                            result.Add(dest);
                            index++;
                        }
                    }
                }

                // Mark as fetched so we never hit the network for this game again.
                File.WriteAllText(doneMarker, DateTime.UtcNow.ToString("o"));
            }
            catch (Exception ex)
            {
                Logger.Error(ex, $"[SteamSlideshow] Failed fetching images for {game.Name}");
            }
            finally
            {
                FetchLock.Release();
            }

            return result;
        }

        private static List<string> ReadCachedImages(string dir)
        {
            try
            {
                return Directory.GetFiles(dir, "*.jpg").OrderBy(f => f).ToList();
            }
            catch
            {
                return new List<string>();
            }
        }

        private static int? ResolveAppId(Game game) => SteamLinks.GetAppId(game);

        // Trailing edition/version noise that Steam's name search chokes on.
        private static readonly Regex EditionNoise = new Regex(
            @"\b(gold|deluxe|definitive|complete|ultimate|standard|enhanced|special|premium|legendary|anniversary|remastered|remaster|goty|game of the year|director'?s cut|collection|bundle|edition)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>Best-guess Steam AppID for a game name. Tries the name as-is, then
        /// progressively cleaned variants (trademark symbols and edition suffixes
        /// removed), since Steam's search returns nothing for e.g. "Far Cry 5 - Gold
        /// Edition" but matches "Far Cry 5". Exposed for the link-resolver action.</summary>
        public static async Task<int?> SearchAppIdByNameAsync(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            foreach (var query in BuildQueryCandidates(name))
            {
                var id = await SearchOnceAsync(query).ConfigureAwait(false);
                if (id != null)
                {
                    return id;
                }
            }

            return null;
        }

        private static IEnumerable<string> BuildQueryCandidates(string name)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string Add(string s)
            {
                s = s?.Trim();
                return string.IsNullOrEmpty(s) ? null : s;
            }

            // 1) original
            var original = Add(name);
            if (original != null && seen.Add(original))
            {
                yield return original;
            }

            // Strip trademark/registered/copyright symbols.
            var noTm = Add(name.Replace("®", "").Replace("™", "").Replace("©", ""));
            noTm = noTm == null ? null : Regex.Replace(noTm, @"\s{2,}", " ").Trim();
            if (noTm != null && seen.Add(noTm))
            {
                yield return noTm;
            }

            var baseName = noTm ?? original ?? name;

            // 2) drop everything after a dash separator ("Far Cry 5 - Gold Edition").
            var dashIdx = baseName.IndexOfAny(new[] { '-', '–', '—', ':' });
            if (dashIdx > 0)
            {
                var beforeDash = Add(baseName.Substring(0, dashIdx));
                if (beforeDash != null && seen.Add(beforeDash))
                {
                    yield return beforeDash;
                }
            }

            // 3) remove trailing edition keywords wherever they appear.
            var noEdition = Add(EditionNoise.Replace(baseName, ""));
            noEdition = noEdition == null ? null : Regex.Replace(noEdition, @"[\s\-–—:]+$", "").Trim();
            noEdition = noEdition == null ? null : Regex.Replace(noEdition, @"\s{2,}", " ").Trim();
            if (noEdition != null && seen.Add(noEdition))
            {
                yield return noEdition;
            }
        }

        private static async Task<int?> SearchOnceAsync(string query)
        {
            try
            {
                var url = "https://steamcommunity.com/actions/SearchApps/" + Uri.EscapeDataString(query);
                var json = await Http.GetStringAsync(url).ConfigureAwait(false);
                var arr = JArray.Parse(json);

                // Only accept a result whose Steam name actually matches the query.
                // Steam's search returns a best-effort list even when nothing fits
                // (e.g. "Lineage II" -> "Darkness Within 2: The Dark Lineage"), so
                // taking the first hit blindly downloads the wrong game's art.
                foreach (var item in arr)
                {
                    var name = (string)item["name"];
                    if (int.TryParse((string)item["appid"], out var id) && TitleMatch.Matches(query, name))
                    {
                        return id;
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"[SteamSlideshow] Name search failed for '{query}': {ex.Message}");
            }

            return null;
        }

        /// <summary>
        /// Fetches the game's Steam trailer/gameplay videos (name + direct max-quality
        /// MP4 URL). Streamed on demand, never cached. The MP4 URL is the undocumented
        /// direct file (the API itself only exposes DASH/HLS manifests).
        /// </summary>
        public async Task<List<SteamVideo>> GetVideosAsync(Game game)
        {
            var result = new List<SteamVideo>();
            if (game == null)
            {
                return result;
            }

            try
            {
                var appId = ResolveAppId(game) ?? await SearchAppIdByNameAsync(game.Name).ConfigureAwait(false);
                if (appId == null)
                {
                    return result;
                }

                var url = $"https://store.steampowered.com/api/appdetails?appids={appId}&l=english";
                var json = await Http.GetStringAsync(url).ConfigureAwait(false);
                var root = JObject.Parse(json);
                var entry = root[appId.ToString()];
                if (entry != null && (bool?)entry["success"] == true)
                {
                    var movies = entry["data"]?["movies"] as JArray;
                    if (movies != null)
                    {
                        foreach (var m in movies)
                        {
                            var id = (long?)m["id"];
                            var name = (string)m["name"];
                            if (id != null)
                            {
                                result.Add(new SteamVideo(
                                    string.IsNullOrEmpty(name) ? $"Vídeo {id}" : name,
                                    $"https://cdn.akamai.steamstatic.com/steam/apps/{id}/movie_max.mp4"));
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"[SteamSlideshow] Video fetch failed for {game.Name}: {ex.Message}");
            }

            return result;
        }

        /// <summary>Fetches a single game's Steam price (USD). Returns a PriceInfo even
        /// when there is no price (free/delisted), so it can be cached and not retried.</summary>
        public async Task<PriceInfo> GetPriceAsync(int appId)
        {
            var info = new PriceInfo
            {
                AppId = appId,
                Source = "Steam",
                Currency = "USD",
                FetchedUtc = DateTime.UtcNow,
                HasPrice = false
            };

            try
            {
                var url = $"https://store.steampowered.com/api/appdetails?appids={appId}&cc=us&l=english&filters=price_overview,basic";
                var json = await Http.GetStringAsync(url).ConfigureAwait(false);
                var root = JObject.Parse(json);
                var entry = root[appId.ToString()];
                if (entry != null && (bool?)entry["success"] == true)
                {
                    info = ParsePrice(appId, entry["data"]);
                }
                // success:false (delisted/invalid appid) keeps the determined
                // "no price" info so the caller can try GOG.
            }
            catch (Exception ex)
            {
                // Network error / HTTP 429 rate limit: undetermined - return null so
                // the caller retries later instead of caching a false "no price".
                Logger.Warn($"[SteamSlideshow] Price fetch failed for {appId}: {ex.Message}");
                return null;
            }

            return info;
        }

        private static PriceInfo ParsePrice(int appId, JToken data)
        {
            var info = new PriceInfo
            {
                AppId = appId,
                Source = "Steam",
                Currency = "USD",
                FetchedUtc = DateTime.UtcNow,
                HasPrice = false,
                IsFree = (bool?)data?["is_free"] ?? false
            };

            var po = data?["price_overview"];
            if (po != null)
            {
                var initial = (long?)po["initial"];
                var final = (long?)po["final"];
                if (initial != null && final != null)
                {
                    info.InitialCents = initial.Value;
                    info.FinalCents = final.Value;
                    info.DiscountPercent = (int?)po["discount_percent"] ?? 0;
                    var currency = (string)po["currency"];
                    if (!string.IsNullOrEmpty(currency))
                    {
                        info.Currency = currency;
                    }

                    info.HasPrice = true;
                }
            }

            return info;
        }

        private static async Task<List<string>> GetImageUrlsAsync(int appId)
        {
            var urls = new List<string>();

            try
            {
                // cc=us so the captured price is in USD regardless of the caller's region.
                var url = $"https://store.steampowered.com/api/appdetails?appids={appId}&l=english&cc=us";
                var json = await Http.GetStringAsync(url).ConfigureAwait(false);
                var root = JObject.Parse(json);
                var entry = root[appId.ToString()];
                if (entry != null && (bool?)entry["success"] == true)
                {
                    var data = entry["data"];

                    // Capture the price from the same response (no extra request).
                    PriceStore.Instance.Set("app_" + appId, ParsePrice(appId, data), false);

                    var shots = data?["screenshots"] as JArray;
                    if (shots != null)
                    {
                        foreach (var s in shots)
                        {
                            var full = (string)s["path_full"];
                            if (!string.IsNullOrEmpty(full))
                            {
                                urls.Add(full);
                            }
                        }
                    }

                    var bg = (string)data?["background_raw"];
                    if (!string.IsNullOrEmpty(bg))
                    {
                        urls.Add(bg);
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"[SteamSlideshow] appdetails failed for {appId}: {ex.Message}");
            }

            if (urls.Count > 0)
            {
                // Steam library hero (fanart banner). May not exist for every app;
                // the download simply fails and is skipped in that case.
                urls.Add($"https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/{appId}/library_hero.jpg");
            }
            else
            {
                // The store API returned nothing (e.g. a delisted game like Lineage II):
                // fall back to community-uploaded screenshots from the app's hub.
                urls.AddRange(await GetCommunityScreenshotsAsync(appId).ConfigureAwait(false));
            }

            return urls;
        }

        /// <summary>
        /// Fallback source: scrapes the app's Steam Community screenshots hub for
        /// user-uploaded shots. Used only when the store API has no images (delisted
        /// games). Returns full-resolution image URLs.
        /// </summary>
        private static async Task<List<string>> GetCommunityScreenshotsAsync(int appId)
        {
            var urls = new List<string>();

            try
            {
                var page = $"https://steamcommunity.com/app/{appId}/screenshots/?p=1&browsefilter=toprated";
                var html = await Http.GetStringAsync(page).ConfigureAwait(false);

                // User screenshots are hosted at images.steamusercontent.com/ugc/<id>/<hash>/
                // (with size params in the page); the base URL gives the original.
                var matches = Regex.Matches(
                    html,
                    @"https://images\.steamusercontent\.com/ugc/\d+/[0-9A-F]+/",
                    RegexOptions.IgnoreCase);

                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (Match m in matches)
                {
                    if (seen.Add(m.Value))
                    {
                        urls.Add(m.Value);
                        if (urls.Count >= 15)
                        {
                            break;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"[SteamSlideshow] Community screenshots failed for {appId}: {ex.Message}");
            }

            return urls;
        }

        private static async Task<bool> DownloadAsync(string url, string dest)
        {
            try
            {
                using (var resp = await Http.GetAsync(url).ConfigureAwait(false))
                {
                    if (!resp.IsSuccessStatusCode)
                    {
                        return false;
                    }

                    var bytes = await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    if (bytes == null || bytes.Length < 1024)
                    {
                        return false;
                    }

                    File.WriteAllBytes(dest, bytes);
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }
    }
}
