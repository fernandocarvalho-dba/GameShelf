using System;
using System.Windows;
using System.Windows.Controls;
using Playnite.SDK.Models;

namespace SteamSlideshow
{
    /// <summary>
    /// Shows the current game's Steam price (USD). Used in both the Desktop details
    /// panel and the Fullscreen details view. Reads from the price cache and triggers
    /// an on-demand fetch when the price isn't cached yet.
    /// </summary>
    public partial class PriceControl : UserControl
    {
        public PriceControl()
        {
            InitializeComponent();

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            DataContextChanged += OnDataContextChanged;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            SlideshowState.Instance.Changed += OnChanged;
            PriceStore.Instance.Changed += OnChanged;
            SlideshowState.Instance.SetGame(DataContext as Game);
            Render();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            SlideshowState.Instance.Changed -= OnChanged;
            PriceStore.Instance.Changed -= OnChanged;
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            SlideshowState.Instance.SetGame(e.NewValue as Game);
        }

        private void OnChanged(object sender, EventArgs e)
        {
            Dispatcher.Invoke(Render);
        }

        private void Render()
        {
            var game = SlideshowState.Instance.CurrentGame;
            if (SlideshowState.IsEmulated(game))
            {
                PriceText.Text = string.Empty;
                return;
            }

            var key = PriceKeys.For(game);
            if (key == null)
            {
                PriceText.Text = "—";
                return;
            }

            if (PriceStore.Instance.TryGet(key, out var info))
            {
                PriceText.Text = Describe(info);
            }
            else
            {
                PriceText.Text = "…";
                SlideshowState.Instance.EnsurePrice(game);
            }
        }

        private static string Describe(PriceInfo info)
        {
            var src = string.IsNullOrEmpty(info.Source) ? "" : $" ({info.Source})";

            if (info.IsFree)
            {
                return "Grátis" + src;
            }

            if (info.HasPrice)
            {
                var text = PriceInfo.Format(info.FinalCents, info.Currency);
                if (info.DiscountPercent > 0)
                {
                    text += $" -{info.DiscountPercent}% (cheio {PriceInfo.Format(info.InitialCents, info.Currency)})";
                }

                return text + src;
            }

            return "Sem preço";
        }
    }
}
