using System.Windows;
using System.Windows.Controls;
using Playnite.SDK;

namespace SteamSlideshow
{
    /// <summary>
    /// Fullscreen details button that opens the Steam video picker for the current
    /// game. Returned as a plain WPF Button so the theme's implicit Button style
    /// (focus highlight, controller navigation, A to activate) applies as-is - it
    /// looks and behaves like the native "Jogar"/"Opções" buttons next to it.
    /// </summary>
    internal static class TrailerButton
    {
        // Tag stamped on our button so the controller-A handler can recognize it
        // as the focused element (Fullscreen doesn't turn A into a Button.Click).
        public const string Marker = "SteamSlideshow_TrailerButton";

        public static Control Create(IPlayniteAPI api)
        {
            var button = new Button
            {
                Content = "▶  Vídeos",
                Tag = Marker,
                Margin = new Thickness(5, 2, 2, 2),
                BorderThickness = new Thickness(2),
                MinWidth = 220,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Focusable = true
            };

            // Mouse/desktop path still works via Click.
            button.Click += (s, e) => Activate(api);

            return button;
        }

        /// <summary>Opens the Steam video picker for the current game.</summary>
        public static void Activate(IPlayniteAPI api)
        {
            var game = SlideshowState.Instance.CurrentGame;
            if (game != null && !VideoFeature.IsBusy)
            {
                VideoFeature.ShowFor(api, game);
            }
        }
    }
}
