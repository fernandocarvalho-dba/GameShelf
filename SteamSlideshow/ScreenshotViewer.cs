using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Playnite.SDK;

namespace SteamSlideshow
{
    /// <summary>
    /// Desktop lightbox: shows a screenshot full-size on a dark overlay with
    /// prev/next navigation (arrows or Left/Right keys) and click/Esc to close.
    /// </summary>
    internal static class ScreenshotViewer
    {
        public static void Show(IPlayniteAPI api, IReadOnlyList<string> paths, int startIndex)
        {
            if (paths == null || paths.Count == 0)
            {
                return;
            }

            var index = Math.Max(0, Math.Min(startIndex, paths.Count - 1));

            var image = new Image
            {
                Stretch = Stretch.Uniform,
                Margin = new Thickness(70, 40, 70, 60),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            var counter = new TextBlock
            {
                Foreground = Brushes.White,
                FontSize = 15,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 18),
                Opacity = 0.85
            };

            var prev = MakeNavButton("‹", HorizontalAlignment.Left);
            var next = MakeNavButton("›", HorizontalAlignment.Right);
            var close = new Button
            {
                Content = "✕",
                FontSize = 20,
                Width = 44,
                Height = 44,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 16, 20, 0),
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromArgb(80, 0, 0, 0)),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand
            };

            var grid = new Grid { Background = new SolidColorBrush(Color.FromArgb(240, 0, 0, 0)) };
            grid.Children.Add(image);
            grid.Children.Add(prev);
            grid.Children.Add(next);
            grid.Children.Add(close);
            grid.Children.Add(counter);

            // Borderless window sized to the screen in the NORMAL state (not
            // Maximized) - the None+Maximized combo triggers exclusive fullscreen,
            // which flickers with a display mode switch on open/close.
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

            void Load()
            {
                image.Source = LoadFull(paths[index]);
                counter.Text = $"{index + 1} / {paths.Count}";
            }

            void Prev() { index = (index - 1 + paths.Count) % paths.Count; Load(); }
            void Next() { index = (index + 1) % paths.Count; Load(); }

            prev.Click += (s, e) => Prev();
            next.Click += (s, e) => Next();
            close.Click += (s, e) => window.Close();

            // Clicking the empty dark area (not a button/image) closes.
            grid.MouseLeftButtonDown += (s, e) =>
            {
                if (e.OriginalSource == grid)
                {
                    window.Close();
                }
            };

            window.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    window.Close();
                }
                else if (e.Key == Key.Left)
                {
                    Prev();
                }
                else if (e.Key == Key.Right)
                {
                    Next();
                }
            };

            if (paths.Count < 2)
            {
                prev.Visibility = Visibility.Collapsed;
                next.Visibility = Visibility.Collapsed;
            }

            Load();
            window.ShowDialog();
        }

        private static Button MakeNavButton(string glyph, HorizontalAlignment side)
        {
            return new Button
            {
                Content = glyph,
                FontSize = 40,
                Width = 60,
                Height = 100,
                HorizontalAlignment = side,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 10, 0),
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromArgb(70, 0, 0, 0)),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand
            };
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
