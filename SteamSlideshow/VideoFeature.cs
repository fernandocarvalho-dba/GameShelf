using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace SteamSlideshow
{
    /// <summary>
    /// Hold-Y flow: fetch the current game's Steam videos, show a fullscreen-safe
    /// numbered picker, download the chosen trailer to a temp cache, then play the
    /// LOCAL file in our own window over Playnite. Local H.264 plays via Windows
    /// Media Foundation (MediaElement); the CEF web view can't do H.264, and
    /// streaming (vs local file) is what crashed MediaElement earlier.
    /// </summary>
    internal static class VideoFeature
    {
        private const int MaxOptions = 8;

        private static readonly ILogger Logger = LogManager.GetLogger();
        private static readonly string CacheDir =
            Path.Combine(Path.GetTempPath(), "SteamSlideshowVideos");

        private static Window _playerWindow;
        private static volatile bool _busy;
        private static DateTime _suppressUntil = DateTime.MinValue;

        public static bool IsPlaying => _playerWindow != null;

        /// <summary>
        /// True while the picker/playback flow is running, and for a short moment
        /// after it closes. The controller-A that dismisses the picker also reaches
        /// our handler with focus back on the button; this window swallows it so the
        /// picker doesn't instantly reopen in a loop.
        /// </summary>
        public static bool IsBusy => _busy || DateTime.UtcNow < _suppressUntil;

        public static void ShowFor(IPlayniteAPI api, Game game)
        {
            if (game == null || IsBusy)
            {
                return;
            }

            _busy = true;
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    List<SteamVideo> videos;
                    try
                    {
                        videos = SlideshowState.Instance.GetVideos(game);
                    }
                    catch (Exception ex)
                    {
                        Logger.Error(ex, "[SteamSlideshow] Video fetch crashed.");
                        return;
                    }

                    Application.Current?.Dispatcher.Invoke(() => PickAndPlay(api, game, videos));
                }
                finally
                {
                    _busy = false;
                    // Ignore the trailing A press (the one that closed the picker).
                    _suppressUntil = DateTime.UtcNow.AddMilliseconds(600);
                }
            });
        }

        private static void PickAndPlay(IPlayniteAPI api, Game game, List<SteamVideo> videos)
        {
            if (videos == null || videos.Count == 0)
            {
                api.Dialogs.ShowMessage("Nenhum vídeo encontrado para este jogo.", game.Name);
                return;
            }

            SteamVideo choice;
            if (videos.Count == 1)
            {
                choice = videos[0];
            }
            else
            {
                var shown = videos.Take(MaxOptions).ToList();
                var body = new StringBuilder("Escolha um vídeo:\n\n");
                for (var i = 0; i < shown.Count; i++)
                {
                    body.AppendLine($"{i + 1} - {shown[i].Name}");
                }

                var options = new List<MessageBoxOption>();
                for (var i = 0; i < shown.Count; i++)
                {
                    options.Add(new MessageBoxOption((i + 1).ToString(), i == 0, false));
                }
                var cancel = new MessageBoxOption("Cancelar", false, true);
                options.Add(cancel);

                var chosen = api.Dialogs.ShowMessage(body.ToString(), game.Name, MessageBoxImage.None, options);
                var index = chosen == null ? -1 : options.IndexOf(chosen);
                if (index < 0 || index >= shown.Count)
                {
                    return;
                }

                choice = shown[index];
            }

            var localFile = EnsureDownloaded(api, choice);
            if (!string.IsNullOrEmpty(localFile))
            {
                PlayLocal(api, localFile, choice.Name);
            }
        }

        private static string EnsureDownloaded(IPlayniteAPI api, SteamVideo video)
        {
            try
            {
                Directory.CreateDirectory(CacheDir);
                var path = Path.Combine(CacheDir, Hash(video.Url) + ".mp4");

                if (File.Exists(path) && new FileInfo(path).Length > 100000)
                {
                    return path;
                }

                Exception error = null;
                api.Dialogs.ActivateGlobalProgress(_ =>
                {
                    try
                    {
                        using (var client = new WebClient())
                        {
                            client.Headers.Add("User-Agent",
                                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/120.0 Safari/537.36");
                            client.DownloadFile(video.Url, path);
                        }
                    }
                    catch (Exception ex)
                    {
                        error = ex;
                    }
                }, new GlobalProgressOptions("Baixando vídeo...", false) { IsIndeterminate = true });

                if (error != null)
                {
                    Logger.Error(error, $"[SteamSlideshow] Video download failed: {video.Url}");
                    api.Dialogs.ShowErrorMessage("Não foi possível baixar o vídeo.", video.Name);
                    return null;
                }

                return path;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "[SteamSlideshow] EnsureDownloaded failed.");
                return null;
            }
        }

        /// <summary>Closes the open video window, if any (e.g. on controller B).</summary>
        public static void CloseCurrent()
        {
            var win = _playerWindow;
            win?.Dispatcher.Invoke(() =>
            {
                try { win.Close(); } catch { }
            });
        }

        private static void PlayLocal(IPlayniteAPI api, string filePath, string title)
        {
            try
            {
                var media = new MediaElement
                {
                    LoadedBehavior = MediaState.Manual,
                    // Close (not Manual) so unloading the element also tears down the
                    // media pipeline - otherwise audio keeps playing after close.
                    UnloadedBehavior = MediaState.Close,
                    Stretch = Stretch.Uniform,
                    Volume = 1.0
                };

                var grid = new Grid { Background = Brushes.Black };
                grid.Children.Add(media);

                var window = new Window
                {
                    Title = title,
                    WindowStyle = WindowStyle.None,
                    WindowState = WindowState.Maximized,
                    ResizeMode = ResizeMode.NoResize,
                    Background = Brushes.Black,
                    ShowInTaskbar = false,
                    Topmost = true,
                    Content = grid
                };

                try { window.Owner = api.Dialogs.GetCurrentAppWindow(); } catch { }

                void Close()
                {
                    // Mute instantly, then tear down the pipeline so audio stops
                    // immediately instead of lingering after the window closes.
                    try
                    {
                        media.Volume = 0;
                        media.Stop();
                        media.Source = null;
                        media.Close();
                    }
                    catch { }
                    try { window.Close(); } catch { }
                }

                media.MediaEnded += (s, e) => Close();
                media.MediaFailed += (s, e) =>
                {
                    Logger.Warn($"[SteamSlideshow] Local playback failed: {e.ErrorException?.Message}");
                    Close();
                    api.Dialogs.ShowErrorMessage("Não foi possível reproduzir o vídeo.", title);
                };
                window.KeyDown += (s, e) =>
                {
                    if (e.Key == Key.Escape || e.Key == Key.Back || e.Key == Key.Enter || e.Key == Key.Space)
                    {
                        Close();
                    }
                };
                grid.MouseLeftButtonDown += (s, e) => Close();
                window.Loaded += (s, e) =>
                {
                    media.Source = new Uri(filePath);
                    media.Play();
                };

                _playerWindow = window;
                window.ShowDialog();
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "[SteamSlideshow] Failed to open video window.");
            }
            finally
            {
                _playerWindow = null;
            }
        }

        private static string Hash(string s)
        {
            using (var md5 = MD5.Create())
            {
                var bytes = md5.ComputeHash(Encoding.UTF8.GetBytes(s));
                return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
            }
        }
    }
}
