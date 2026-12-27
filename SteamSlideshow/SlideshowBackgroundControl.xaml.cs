using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Playnite.SDK.Models;

namespace SteamSlideshow
{
    public partial class SlideshowBackgroundControl : UserControl
    {
        private static readonly TimeSpan FadeDuration = TimeSpan.FromMilliseconds(600);

        private bool _frontIsA = true;

        public SlideshowBackgroundControl()
        {
            InitializeComponent();

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            DataContextChanged += OnDataContextChanged;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            SlideshowState.Instance.Changed += OnStateChanged;
            SlideshowState.Instance.SetGame(DataContext as Game);
            Render(animate: false);
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            SlideshowState.Instance.Changed -= OnStateChanged;
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            SlideshowState.Instance.SetGame(e.NewValue as Game);
        }

        private void OnStateChanged(object sender, EventArgs e)
        {
            Dispatcher.Invoke(() => Render(animate: true));
        }

        private void Render(bool animate)
        {
            var state = SlideshowState.Instance;

            if (state.CurrentIndex >= 0 && state.CurrentIndex < state.Images.Count)
            {
                var bitmap = TryLoadImage(state.Images[state.CurrentIndex]);
                if (bitmap != null)
                {
                    SetImage(bitmap, animate);
                    return;
                }
            }

            // Nothing to show yet - go transparent so Playnite's own per-game
            // background (behind this control) shows through.
            SetImage(null, animate);
        }

        private static BitmapImage TryLoadImage(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            try
            {
                if (!Uri.TryCreate(path, UriKind.Absolute, out var uri))
                {
                    return null;
                }

                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = uri;
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.EndInit();

                if (bitmap.CanFreeze)
                {
                    bitmap.Freeze();
                }

                return bitmap;
            }
            catch
            {
                return null;
            }
        }

        private void SetImage(BitmapImage bitmap, bool animate)
        {
            var incoming = _frontIsA ? ImageB : ImageA;
            var outgoing = _frontIsA ? ImageA : ImageB;

            incoming.Source = bitmap;

            var targetOpacity = bitmap != null ? 1 : 0;
            var duration = animate ? FadeDuration : TimeSpan.Zero;

            // Always animate (even zero-length): once a property has been animated,
            // a later direct assignment is ignored while the old animation holds.
            incoming.BeginAnimation(OpacityProperty, new DoubleAnimation(targetOpacity, duration));
            outgoing.BeginAnimation(OpacityProperty, new DoubleAnimation(0, duration));

            _frontIsA = !_frontIsA;
        }
    }
}
