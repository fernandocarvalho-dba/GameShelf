using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace SteamSlideshow
{
    /// <summary>
    /// Desktop details-panel element: a wrap of screenshot thumbnails (from our
    /// Steam cache) shown after the description; clicking one opens the lightbox.
    /// </summary>
    public partial class ScreenshotPanelControl : UserControl
    {
        private readonly IPlayniteAPI _api;
        private readonly ObservableCollection<ThumbnailItem> _items = new ObservableCollection<ThumbnailItem>();
        private string _signature;

        public ScreenshotPanelControl(IPlayniteAPI api)
        {
            InitializeComponent();

            _api = api;
            List.ItemsSource = _items;

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            DataContextChanged += OnDataContextChanged;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            SlideshowState.Instance.Changed += OnStateChanged;
            TrySetGame(DataContext);
            Render();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            SlideshowState.Instance.Changed -= OnStateChanged;
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            TrySetGame(e.NewValue);
        }

        // The desktop details DataContext is a view-model/entry wrapping the Game,
        // not a Game directly. Pull the Game out (directly or via a "Game" property).
        private void TrySetGame(object dataContext)
        {
            var game = dataContext as Game;
            if (game == null && dataContext != null)
            {
                var prop = dataContext.GetType().GetProperty("Game",
                    BindingFlags.Public | BindingFlags.Instance);
                game = prop?.GetValue(dataContext) as Game;
            }

            if (game != null)
            {
                SlideshowState.Instance.SetGame(game);
            }
        }

        private void OnStateChanged(object sender, EventArgs e)
        {
            Dispatcher.Invoke(Render);
        }

        private void Thumb_Click(object sender, RoutedEventArgs e)
        {
            if (((FrameworkElement)sender).Tag is int index)
            {
                ScreenshotViewer.Show(_api, SlideshowState.Instance.Images.ToList(), index);
            }
        }

        private void Render()
        {
            var state = SlideshowState.Instance;
            var signature = (state.CurrentGame?.Id.ToString() ?? "") + "|" + state.Images.Count;
            if (signature != _signature)
            {
                Rebuild(state);
                _signature = signature;
            }

            Root.Visibility = _items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Rebuild(SlideshowState state)
        {
            _items.Clear();
            for (var i = 0; i < state.Images.Count; i++)
            {
                var bitmap = TryLoadThumbnail(state.Images[i]);
                if (bitmap != null)
                {
                    _items.Add(new ThumbnailItem(i, bitmap));
                }
            }
        }

        private static BitmapImage TryLoadThumbnail(string path)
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
                bitmap.DecodePixelWidth = 260;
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
    }
}
