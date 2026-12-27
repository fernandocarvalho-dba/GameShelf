using System;
using System.Linq;
using Playnite.SDK;

namespace SteamSlideshow
{
    /// <summary>
    /// Clears the selected game's image cache and downloads again right away. Useful
    /// when a game was cached before a fetch improvement (e.g. delisted games that now
    /// pull community screenshots) or the images look wrong/incomplete.
    /// </summary>
    internal static class ScreenshotRefetcher
    {
        public const string Caption = "Rebaixar screenshots";

        private static readonly ILogger Logger = LogManager.GetLogger();

        public static void RefetchSelected(IPlayniteAPI api)
        {
            try
            {
                var game = api.MainView?.SelectedGames?.FirstOrDefault();
                if (game == null)
                {
                    api.Dialogs.ShowMessage("Selecione um jogo na biblioteca primeiro.", Caption);
                    return;
                }

                SlideshowState.Instance.InvalidateCache(game);

                var count = 0;
                api.Dialogs.ActivateGlobalProgress(a =>
                {
                    a.Text = $"Rebaixando screenshots de {game.Name}...";
                    count = SlideshowState.Instance.DownloadNow(game);
                }, new GlobalProgressOptions(Caption, false) { IsIndeterminate = true });

                SlideshowState.Instance.ForceReload(game);

                api.Dialogs.ShowMessage(
                    count > 0
                        ? $"{count} imagem(ns) baixada(s) para \"{game.Name}\"."
                        : $"Nenhuma imagem encontrada para \"{game.Name}\" (nem na loja nem na comunidade).",
                    Caption);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "[SteamSlideshow] RefetchSelected failed.");
                api.Dialogs.ShowErrorMessage(ex.Message, Caption);
            }
        }
    }
}
