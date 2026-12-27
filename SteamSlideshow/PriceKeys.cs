using Playnite.SDK.Models;

namespace SteamSlideshow
{
    /// <summary>
    /// Stable cache key for a game's price. Steam games key on the AppID (shared by
    /// duplicate entries, survives rebuilds); everything else keys on the Playnite
    /// GUID (GOG/manual prices are per game).
    /// </summary>
    internal static class PriceKeys
    {
        public static string For(Game game)
        {
            if (game == null)
            {
                return null;
            }

            var appId = SteamLinks.GetAppId(game);
            return appId != null ? "app_" + appId.Value : "game_" + game.Id;
        }
    }
}
