using System;
using System.Collections.Generic;
using System.Linq;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace SteamSlideshow
{
    /// <summary>
    /// Computes, on demand and offline (from Steam store links), which games have
    /// no Steam match or a duplicated Steam match, tags them, and filters the
    /// library to show only that set.
    /// </summary>
    internal static class SteamMatchAnalyzer
    {
        public const string TagNoMatch = "Steam: sem correspondência";
        public const string TagDuplicate = "Steam: correspondência duplicada";

        private static readonly ILogger Logger = LogManager.GetLogger();

        public static void ShowNoMatch(IPlayniteAPI api)
        {
            Run(api, TagNoMatch, ComputeNoMatch);
        }

        public static void ShowDuplicates(IPlayniteAPI api)
        {
            Run(api, TagDuplicate, ComputeDuplicates);
        }

        private static void Run(IPlayniteAPI api, string tagName, Func<IPlayniteAPI, HashSet<Guid>> compute)
        {
            try
            {
                var desired = compute(api);
                var tagId = SyncTag(api, tagName, desired);

                api.MainView.SwitchToLibraryView();
                api.MainView.ApplyFilterPreset(new FilterPreset
                {
                    Name = tagName,
                    Settings = new FilterPresetSettings
                    {
                        Tag = new IdItemFilterItemProperties(tagId)
                    }
                });

                api.Dialogs.ShowMessage($"{desired.Count} jogo(s) marcado(s) e filtrado(s).", tagName);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, $"[SteamSlideshow] Failed to run '{tagName}'");
                api.Dialogs.ShowErrorMessage(ex.Message, tagName);
            }
        }

        private static HashSet<Guid> ComputeNoMatch(IPlayniteAPI api)
        {
            var result = new HashSet<Guid>();
            foreach (var game in api.Database.Games)
            {
                if (SteamLinks.GetAppId(game) == null)
                {
                    result.Add(game.Id);
                }
            }

            return result;
        }

        private static HashSet<Guid> ComputeDuplicates(IPlayniteAPI api)
        {
            // Group games by their Steam AppID; any AppID shared by 2+ games marks
            // all of those games as duplicates.
            var byAppId = new Dictionary<int, List<Guid>>();
            foreach (var game in api.Database.Games)
            {
                var appId = SteamLinks.GetAppId(game);
                if (appId == null)
                {
                    continue;
                }

                if (!byAppId.TryGetValue(appId.Value, out var list))
                {
                    list = new List<Guid>();
                    byAppId[appId.Value] = list;
                }

                list.Add(game.Id);
            }

            var result = new HashSet<Guid>();
            foreach (var pair in byAppId)
            {
                if (pair.Value.Count >= 2)
                {
                    foreach (var id in pair.Value)
                    {
                        result.Add(id);
                    }
                }
            }

            return result;
        }

        /// <summary>Finds a tag by name or creates it, returning its Id.</summary>
        public static Guid EnsureTag(IPlayniteAPI api, string tagName)
        {
            var tag = api.Database.Tags.FirstOrDefault(t => string.Equals(t.Name, tagName, StringComparison.OrdinalIgnoreCase))
                      ?? api.Database.Tags.Add(tagName);
            return tag.Id;
        }

        private static Guid SyncTag(IPlayniteAPI api, string tagName, HashSet<Guid> desired)
        {
            var tagId = EnsureTag(api, tagName);

            using (api.Database.BufferedUpdate())
            {
                foreach (var game in api.Database.Games)
                {
                    var hasTag = game.TagIds != null && game.TagIds.Contains(tagId);
                    var shouldHave = desired.Contains(game.Id);

                    if (shouldHave && !hasTag)
                    {
                        if (game.TagIds == null)
                        {
                            game.TagIds = new List<Guid>();
                        }

                        game.TagIds.Add(tagId);
                        api.Database.Games.Update(game);
                    }
                    else if (!shouldHave && hasTag)
                    {
                        game.TagIds.Remove(tagId);
                        api.Database.Games.Update(game);
                    }
                }
            }

            return tagId;
        }
    }
}
