using System.Text.RegularExpressions;
using Playnite.SDK.Models;

namespace SteamSlideshow
{
    /// <summary>Extracts a game's Steam AppID from its store or community link.</summary>
    internal static class SteamLinks
    {
        // Matches both store.steampowered.com/app/<id> and steamcommunity.com/app/<id>.
        // The community link is what lets delisted games (no store page) still resolve
        // an AppID - e.g. Lineage II at steamcommunity.com/app/373700.
        private static readonly Regex LinkAppId =
            new Regex(@"steam(?:community|powered)\.com/app/(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static int? GetAppId(Game game)
        {
            if (game?.Links == null)
            {
                return null;
            }

            foreach (var link in game.Links)
            {
                if (string.IsNullOrEmpty(link?.Url))
                {
                    continue;
                }

                var m = LinkAppId.Match(link.Url);
                if (m.Success && int.TryParse(m.Groups[1].Value, out var id))
                {
                    return id;
                }
            }

            return null;
        }
    }
}
