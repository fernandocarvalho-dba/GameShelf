using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.SDK.Plugins;

namespace SteamSlideshow
{
    public class SteamSlideshowPlugin : GenericPlugin
    {
        private static readonly ILogger Logger = LogManager.GetLogger();
        private static readonly TimeSpan DelayBetweenGames = TimeSpan.FromSeconds(2.5);

        private CancellationTokenSource _prefetchCts;

        public override Guid Id { get; } = new Guid("973c4098-563e-4b96-a43b-356ffa3922da");

        public SteamSlideshowPlugin(IPlayniteAPI api) : base(api)
        {
            Properties = new GenericPluginProperties { HasSettings = false };

            SlideshowState.Instance.Initialize(Path.Combine(GetPluginUserDataPath(), "cache"));
            PriceStore.Instance.Initialize(Path.Combine(GetPluginUserDataPath(), "prices.json"));
            CurrencyService.Initialize(Path.Combine(GetPluginUserDataPath(), "currency.json"));

            AddCustomElementSupport(new AddCustomElementSupportArgs
            {
                SourceName = "SteamSlideshow",
                ElementList = new List<string> { "SlideshowBackground", "SlideshowThumbnails", "IsoName", "ScreenshotPanel", "TrailerButton", "Price" }
            });
        }

        public override IEnumerable<SidebarItem> GetSidebarItems()
        {
            yield return new SidebarItem
            {
                Type = SiderbarItemType.Button,
                Title = "Jogos sem AppID Steam (loja/comunidade)",
                Icon = MakeIcon("🚫"),
                Activated = () => SteamMatchAnalyzer.ShowNoMatch(PlayniteApi)
            };

            yield return new SidebarItem
            {
                Type = SiderbarItemType.Button,
                Title = SteamAppIdSetter.Caption + " (jogo selecionado)",
                Icon = MakeIcon("🆔"),
                Activated = () => SteamAppIdSetter.SetForSelected(PlayniteApi)
            };

            yield return new SidebarItem
            {
                Type = SiderbarItemType.Button,
                Title = ScreenshotRefetcher.Caption + " (jogo selecionado)",
                Icon = MakeIcon("🖼️"),
                Activated = () => ScreenshotRefetcher.RefetchSelected(PlayniteApi)
            };

            yield return new SidebarItem
            {
                Type = SiderbarItemType.Button,
                Title = SteamMatchAnalyzer.TagDuplicate,
                Icon = MakeIcon("🔁"),
                Activated = () => SteamMatchAnalyzer.ShowDuplicates(PlayniteApi)
            };

            yield return new SidebarItem
            {
                Type = SiderbarItemType.Button,
                Title = "Buscar URLs Steam faltantes",
                Icon = MakeIcon("🔗"),
                Activated = () => SteamLinkResolver.ResolveMissingLinks(PlayniteApi)
            };

            yield return new SidebarItem
            {
                Type = SiderbarItemType.Button,
                Title = "Corrigir tamanho (usar ISO)",
                Icon = MakeIcon("💽"),
                Activated = () => InstallSizeFixer.FixAll(PlayniteApi)
            };

            yield return new SidebarItem
            {
                Type = SiderbarItemType.Button,
                Title = PriceTotals.Caption,
                Icon = MakeIcon("💰"),
                Activated = () => PriceTotals.ShowTotal(PlayniteApi)
            };

            yield return new SidebarItem
            {
                Type = SiderbarItemType.Button,
                Title = PriceManualSetter.Caption + " (jogo selecionado)",
                Icon = MakeIcon("💲"),
                Activated = () => PriceManualSetter.SetForSelected(PlayniteApi)
            };

            yield return new SidebarItem
            {
                Type = SiderbarItemType.Button,
                Title = RetroImporter.Caption,
                Icon = MakeIcon("🕹️"),
                Activated = () => RetroImporter.Run(PlayniteApi, GetPluginUserDataPath())
            };
        }

        private static TextBlock MakeIcon(string glyph)
        {
            return new TextBlock
            {
                Text = glyph,
                FontSize = 20,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = System.Windows.VerticalAlignment.Center
            };
        }

        public override void OnApplicationStarted(OnApplicationStartedEventArgs args)
        {
            StartBackgroundPrefetch();
        }

        public override void OnApplicationStopped(OnApplicationStoppedEventArgs args)
        {
            _prefetchCts?.Cancel();
            PriceStore.Instance.Flush();
        }

        public override void Dispose()
        {
            _prefetchCts?.Cancel();
            PriceStore.Instance.Flush();
            base.Dispose();
        }

        /// <summary>
        /// Gently walks the whole library in the background, downloading images for
        /// games that don't have them yet - one game, then a 5 second pause, then the
        /// next. Games already cached are skipped instantly (no pause, no network).
        /// </summary>
        private void StartBackgroundPrefetch()
        {
            _prefetchCts = new CancellationTokenSource();
            var token = _prefetchCts.Token;

            Task.Run(async () =>
            {
                try
                {
                    var games = PlayniteApi.Database.Games.ToList();

                    // One-time: rename existing GUID cache folders to AppID-based
                    // names so already-downloaded images are reused (not re-fetched).
                    var appIdMap = new Dictionary<Guid, int>();
                    foreach (var game in games)
                    {
                        var appId = SteamLinks.GetAppId(game);
                        if (appId != null)
                        {
                            appIdMap[game.Id] = appId.Value;
                        }
                    }
                    SlideshowState.Instance.MigrateCache(appIdMap);

                    var sinceFlush = 0;
                    foreach (var game in games)
                    {
                        if (token.IsCancellationRequested)
                        {
                            PriceStore.Instance.Flush();
                            return;
                        }

                        if (SlideshowState.IsEmulated(game) || SlideshowState.Instance.IsCached(game))
                        {
                            continue;
                        }

                        try
                        {
                            await SlideshowState.Instance.PrefetchAsync(game).ConfigureAwait(false);
                        }
                        catch (Exception ex)
                        {
                            Logger.Warn($"[SteamSlideshow] Prefetch failed for {game?.Name}: {ex.Message}");
                        }

                        // Persist captured prices periodically so they survive a crash/close.
                        if (++sinceFlush >= 20)
                        {
                            PriceStore.Instance.Flush();
                            sinceFlush = 0;
                        }

                        try
                        {
                            await Task.Delay(DelayBetweenGames, token).ConfigureAwait(false);
                        }
                        catch (TaskCanceledException)
                        {
                            return;
                        }
                    }

                    PriceStore.Instance.Flush();
                    Logger.Info("[SteamSlideshow] Background prefetch pass finished.");
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, "[SteamSlideshow] Background prefetch loop error.");
                }
            });
        }

        public override Control GetGameViewControl(GetGameViewControlArgs args)
        {
            switch (args.Name)
            {
                case "SlideshowBackground":
                    return new SlideshowBackgroundControl();
                case "SlideshowThumbnails":
                    return new SlideshowThumbnailsControl();
                case "IsoName":
                    return new IsoNameControl();
                case "ScreenshotPanel":
                    return new ScreenshotPanelControl(PlayniteApi);
                case "TrailerButton":
                    return TrailerButton.Create(PlayniteApi);
                case "Price":
                    return new PriceControl();
                default:
                    return base.GetGameViewControl(args);
            }
        }

        public override void OnControllerButtonStateChanged(OnControllerButtonStateChangedArgs args)
        {
            if (args.State != ControllerInputState.Pressed)
            {
                return;
            }

            switch (args.Button)
            {
                case ControllerInput.TriggerRight:
                    SlideshowState.Instance.Next();
                    break;
                case ControllerInput.TriggerLeft:
                    SlideshowState.Instance.Previous();
                    break;
                case ControllerInput.A:
                    // Fullscreen doesn't translate A into a WPF Button.Click, so when
                    // our "Vídeos" button is the focused element, activate it here.
                    if (System.Windows.Input.Keyboard.FocusedElement is System.Windows.FrameworkElement focused
                        && (focused.Tag as string) == TrailerButton.Marker)
                    {
                        TrailerButton.Activate(PlayniteApi);
                    }
                    break;
                case ControllerInput.RightStick:
                    // R3: view the current screenshot fullscreen (details UI hidden).
                    if (!VideoFeature.IsPlaying && !FullscreenImageViewer.IsOpen)
                    {
                        FullscreenImageViewer.ShowCurrent(PlayniteApi);
                    }
                    break;
                case ControllerInput.B:
                    if (VideoFeature.IsPlaying)
                    {
                        VideoFeature.CloseCurrent();
                    }
                    else if (FullscreenImageViewer.IsOpen)
                    {
                        FullscreenImageViewer.Close();
                    }
                    break;
            }
        }

        public override void OnGameSelected(OnGameSelectedEventArgs args)
        {
            var game = args.NewValue?.FirstOrDefault();
            if (game != null)
            {
                SlideshowState.Instance.SetGame(game);
            }
        }
    }
}
