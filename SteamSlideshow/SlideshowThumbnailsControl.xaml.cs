using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Playnite.SDK.Models;

namespace SteamSlideshow
{
    public partial class SlideshowThumbnailsControl : UserControl
    {
        private const int MaxThumbnails = 6;

        private readonly ObservableCollection<ThumbnailItem> _items = new ObservableCollection<ThumbnailItem>();

        // All thumbnails for the current game, index-aligned to SlideshowState.Images.
        private readonly List<BitmapImage> _allThumbs = new List<BitmapImage>();
        private string _signature;
        private int _windowStart;
        private int _itemsWindowStart = -1;

        public SlideshowThumbnailsControl()
        {
            InitializeComponent();

            ThumbnailList.ItemsSource = _items;

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            DataContextChanged += OnDataContextChanged;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            SlideshowState.Instance.Changed += OnStateChanged;
            SlideshowState.Instance.SetGame(DataContext as Game);
            Render();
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
            Dispatcher.Invoke(Render);
        }

        private void Thumbnail_Click(object sender, RoutedEventArgs e)
        {
            if (((FrameworkElement)sender).Tag is int index)
            {
                SlideshowState.Instance.SelectIndex(index);
            }
        }

        private void Render()
        {
            var state = SlideshowState.Instance;

            // Reload all thumbnails only when the image set actually changed.
            var signature = (state.CurrentGame?.Id.ToString() ?? "") + "|" + state.Images.Count;
            if (signature != _signature)
            {
                LoadAllThumbnails(state);
                _signature = signature;
                _windowStart = 0;
                _itemsWindowStart = -1;
            }

            if (_allThumbs.Count == 0)
            {
                Root.Visibility = Visibility.Collapsed;
                if (_items.Count > 0)
                {
                    _items.Clear();
                }
                _itemsWindowStart = -1;
                return;
            }

            Root.Visibility = Visibility.Visible;

            // Slide the visible window so the current image is always in view.
            var current = Math.Max(0, state.CurrentIndex);
            if (current < _windowStart)
            {
                _windowStart = current;
            }
            else if (current >= _windowStart + MaxThumbnails)
            {
                _windowStart = current - MaxThumbnails + 1;
            }

            var maxStart = Math.Max(0, _allThumbs.Count - MaxThumbnails);
            if (_windowStart > maxStart)
            {
                _windowStart = maxStart;
            }
            if (_windowStart < 0)
            {
                _windowStart = 0;
            }

            if (_windowStart != _itemsWindowStart)
            {
                PopulateWindow();
                _itemsWindowStart = _windowStart;
            }

            foreach (var item in _items)
            {
                item.IsCurrent = item.Index == state.CurrentIndex;
            }
        }

        private void PopulateWindow()
        {
            _items.Clear();
            var end = Math.Min(_windowStart + MaxThumbnails, _allThumbs.Count);
            for (var i = _windowStart; i < end; i++)
            {
                // Skip failed thumbnails but keep the absolute index so clicks and
                // the current-highlight stay aligned with the background image list.
                if (_allThumbs[i] != null)
                {
                    _items.Add(new ThumbnailItem(i, _allThumbs[i]));
                }
            }
        }

        private void LoadAllThumbnails(SlideshowState state)
        {
            // Kept 1:1 with state.Images (null entry = failed load) so indices match.
            _allThumbs.Clear();
            foreach (var path in state.Images)
            {
                _allThumbs.Add(TryLoadThumbnail(path));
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
                bitmap.DecodePixelWidth = 200;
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
