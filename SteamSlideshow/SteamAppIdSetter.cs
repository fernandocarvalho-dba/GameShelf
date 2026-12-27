using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.RegularExpressions;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace SteamSlideshow
{
    /// <summary>
    /// Manual AppID assignment for the selected game: the user pastes an AppID or a
    /// Steam URL (store or community), and we save it as a Steam link and refetch
    /// images. This is the reliable path for games the name search can't find -
    /// e.g. delisted titles like Lineage II (steamcommunity.com/app/373700).
    /// </summary>
    internal static class SteamAppIdSetter
    {
        public const string Caption = "Definir AppID Steam";

        private static readonly ILogger Logger = LogManager.GetLogger();
        private static readonly Regex AppIdInUrl =
            new Regex(@"steam(?:community|powered)\.com/app/(\d+)", RegexOptions.IgnoreCase);
        private static readonly Regex BareNumber = new Regex(@"^\d{1,8}$");

        public static void SetForSelected(IPlayniteAPI api)
        {
            try
            {
                var game = api.MainView?.SelectedGames?.FirstOrDefault();
                if (game == null)
                {
                    api.Dialogs.ShowMessage("Selecione um jogo na biblioteca primeiro.", Caption);
                    return;
                }

                var current = SteamLinks.GetAppId(game);
                var prompt = $"Jogo: {game.Name}\n\n" +
                             (current != null ? $"AppID atual: {current}\n\n" : string.Empty) +
                             "Cole o AppID (número) ou a URL da Steam (loja ou comunidade):";

                var input = api.Dialogs.SelectString(prompt, Caption, current?.ToString() ?? string.Empty);
                if (input == null || !input.Result || string.IsNullOrWhiteSpace(input.SelectedString))
                {
                    return;
                }

                if (!TryParseAppId(input.SelectedString.Trim(), out var appId))
                {
                    api.Dialogs.ShowErrorMessage(
                        "Não reconheci um AppID nem uma URL da Steam válida.\n\n" +
                        "Exemplos: 373700  ou  https://steamcommunity.com/app/373700",
                        Caption);
                    return;
                }

                SaveLink(api, game, appId);
                SlideshowState.Instance.InvalidateCache(game);

                var count = 0;
                api.Dialogs.ActivateGlobalProgress(a =>
                {
                    a.Text = $"Baixando imagens de {game.Name}...";
                    count = SlideshowState.Instance.DownloadNow(game);
                }, new GlobalProgressOptions(Caption, false) { IsIndeterminate = true });

                // Refresh the on-screen slideshow if this game is the current one.
                SlideshowState.Instance.ForceReload(game);

                api.Dialogs.ShowMessage(
                    count > 0
                        ? $"AppID {appId} salvo em \"{game.Name}\".\n{count} imagem(ns) baixada(s)."
                        : $"AppID {appId} salvo em \"{game.Name}\", mas nenhuma imagem foi encontrada " +
                          "(nem na loja nem na comunidade).",
                    Caption);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "[SteamSlideshow] SetForSelected failed.");
                api.Dialogs.ShowErrorMessage(ex.Message, Caption);
            }
        }

        private static bool TryParseAppId(string text, out int appId)
        {
            var m = AppIdInUrl.Match(text);
            if (m.Success && int.TryParse(m.Groups[1].Value, out appId))
            {
                return true;
            }

            if (BareNumber.IsMatch(text) && int.TryParse(text, out appId))
            {
                return true;
            }

            appId = 0;
            return false;
        }

        private static void SaveLink(IPlayniteAPI api, Game game, int appId)
        {
            if (game.Links == null)
            {
                game.Links = new ObservableCollection<Link>();
            }

            // Drop any existing Steam app link so we don't leave a stale AppID behind.
            foreach (var stale in game.Links.Where(l => l?.Url != null && AppIdInUrl.IsMatch(l.Url)).ToList())
            {
                game.Links.Remove(stale);
            }

            game.Links.Add(new Link("Steam", $"https://steamcommunity.com/app/{appId}"));
            api.Database.Games.Update(game);
        }
    }
}
