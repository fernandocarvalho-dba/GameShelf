using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Playnite.SDK;

namespace SteamSlideshow
{
    /// <summary>
    /// Fullscreen-mode lightbox: shows the current slideshow screenshot full-screen
    /// with the details UI hidden behind it. Opened with the right-stick click (R3);
    /// RT/LT still navigate (they drive SlideshowState, which this view mirrors); B
    /// or Esc closes. Borderless Normal-state window to avoid the exclusive-fullscreen
    /// flicker.
    /// </summary>
    internal static class FullscreenImageViewer
    {
        private static Window _window;
        private static Image _image;
        private static TextBlock _counter;

        public static bool IsOpen => _window != null;

        public static void ShowCurrent(IPlayniteAPI api)
        {
            var state = SlideshowState.Instance;
            if (IsOpen || state.Images == null || state.Images.Count == 0)
            {
                return;
            }

            // If the slideshow hasn't started yet (showing the game's own background),
            // begin at the first screenshot.
            if (state.CurrentIndex < 0)
            {
                state.SelectIndex(0);
            }

            _image = new Image
            {
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            _counter = new TextBlock
            {
                Foreground = Brushes.White,
                FontSize = 15,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 18),
                Opacity = 0.8
            };

            var grid = new Grid { Background = Brushes.Black };
            grid.Children.Add(_image);
            grid.Children.Add(_counter);

            var window = new Window
            {
                Content = grid,
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = 0,
                Top = 0,
                Width = SystemParameters.PrimaryScreenWidth,
                Height = SystemParameters.PrimaryScreenHeight,
                Background = Brushes.Black,
                ShowInTaskbar = false,
                Topmost = true
            };

            try { window.Owner = api.Dialogs.GetCurrentAppWindow(); } catch { }

            window.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape || e.Key == Key.Back)
                {
                    window.Close();
                }
                else if (e.Key == Key.Right)
                {
                    state.Next();
                }
                else if (e.Key == Key.Left)
                {
                    state.Previous();
                }
            };

            grid.MouseLeftButtonDown += (s, e) => window.Close();

            state.Changed += OnStateChanged;
            window.Closed += (s, e) =>
            {
                state.Changed -= OnStateChanged;
                _window = null;
                _image = null;
                _counter = null;
            };

            _window = window;
            Render();
            window.ShowDialog();
        }

        public static void Close()
        {
            var win = _window;
            win?.Dispatcher.Invoke(() =>
            {
                try { win.Close(); } catch { }
            });
        }

        private static void OnStateChanged(object sender, EventArgs e)
        {
            _window?.Dispatcher.Invoke(Render);
        }

        private static void Render()
        {
            var images = SlideshowState.Instance.Images;
            if (_image == null || images == null || images.Count == 0)
            {
                return;
            }

            var idx = SlideshowState.Instance.CurrentIndex;
            if (idx < 0)
            {
                idx = 0;
            }

            if (idx < images.Count)
            {
                _image.Source = LoadFull(images[idx]);
                _counter.Text = $"{idx + 1} / {images.Count}";
            }
        }

        private static BitmapImage LoadFull(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !Uri.TryCreate(path, UriKind.Absolute, out var uri))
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
    }
}
