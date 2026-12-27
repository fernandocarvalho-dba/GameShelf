using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Playnite.SDK;

namespace SteamSlideshow
{
    /// <summary>
    /// Value dashboard shown by the "Valor da coleção" button: stat cards plus a
    /// scrollable list of games by price. Values are stored in USD and converted to
    /// the currency chosen in the combo box (remembered between sessions).
    /// </summary>
    public partial class ValueStatsControl : UserControl
    {
        public class Row
        {
            public string Name { get; set; }
            public string Price { get; set; }
            public string Source { get; set; }
            public long UsdCents { get; set; }
        }

        private class Entry
        {
            public string Name;
            public long Cents;
            public string Source;
        }

        // Aggregates in USD (base); Render() converts them for display.
        private long _totalUsd;
        private int _priced, _free, _noPrice, _totalGames;
        private long _topUsd;
        private string _topName;
        private readonly Dictionary<string, int> _bySourceCount = new Dictionary<string, int>();
        private readonly Dictionary<string, long> _bySourceSumUsd = new Dictionary<string, long>();
        private List<Entry> _rows = new List<Entry>();
        private string _currentCurrency = "USD";

        public ValueStatsControl(IPlayniteAPI api)
        {
            InitializeComponent();
            Compute(api);

            // Sort selector (set up before the currency box, whose selection triggers a render).
            SortBox.ItemsSource = new[] { "Maior preço", "Nome (A-Z)" };
            SortBox.SelectedIndex = 0;
            SortBox.SelectionChanged += (s, e) => RenderList();

            CurrencyBox.ItemsSource = CurrencyService.Currencies;
            CurrencyBox.SelectedItem = CurrencyService.Currencies.Contains(CurrencyService.SelectedCurrency)
                ? CurrencyService.SelectedCurrency
                : "USD";
            CurrencyBox.SelectionChanged += OnCurrencyChanged;

            Render(CurrencyBox.SelectedItem as string ?? "USD");
        }

        private void OnCurrencyChanged(object sender, SelectionChangedEventArgs e)
        {
            var currency = CurrencyBox.SelectedItem as string ?? "USD";
            CurrencyService.SelectedCurrency = currency;
            Render(currency);
        }

        private void Compute(IPlayniteAPI api)
        {
            // Only PC/Steam games; emulated (ROM) collections are excluded.
            var games = api.Database.Games.Where(g => !SlideshowState.IsEmulated(g)).ToList();
            _totalGames = games.Count;

            foreach (var game in games)
            {
                if (PriceStore.Instance.TryGet(PriceKeys.For(game), out var info) && info != null)
                {
                    if (info.IsFree)
                    {
                        _free++;
                    }
                    else if (info.HasPrice)
                    {
                        _totalUsd += info.InitialCents;
                        var src = string.IsNullOrEmpty(info.Source) ? "?" : info.Source;
                        _bySourceCount[src] = _bySourceCount.TryGetValue(src, out var c) ? c + 1 : 1;
                        _bySourceSumUsd[src] = _bySourceSumUsd.TryGetValue(src, out var s) ? s + info.InitialCents : info.InitialCents;
                        _rows.Add(new Entry { Name = game.Name, Cents = info.InitialCents, Source = src });
                    }
                    else
                    {
                        _noPrice++;
                    }
                }
                else
                {
                    _noPrice++;
                }
            }

            _priced = _rows.Count;
            _rows = _rows.OrderByDescending(r => r.Cents).ToList();
            var top = _rows.FirstOrDefault();
            _topUsd = top?.Cents ?? 0;
            _topName = top?.Name;
        }

        private void Render(string currency)
        {
            _currentCurrency = currency;
            var rate = CurrencyService.GetRate(currency);

            TxtTotal.Text = PriceInfo.FormatConverted(_totalUsd, currency, rate);
            TxtAvg.Text = PriceInfo.FormatConverted(_priced > 0 ? _totalUsd / _priced : 0, currency, rate);
            TxtPriced.Text = _priced.ToString();
            TxtMax.Text = _priced > 0 ? PriceInfo.FormatConverted(_topUsd, currency, rate) : "—";
            TxtMaxName.Text = _topName ?? "";

            SummaryPanel.Children.Clear();
            AddHeader("Resumo");
            AddRow("Jogos grátis", _free.ToString());
            AddRow("Jogos sem informação de valor", _noPrice.ToString());
            AddRow("Total de jogos", _totalGames.ToString());
            AddSpacer();
            AddHeader("Por fonte");
            foreach (var src in _bySourceCount.OrderByDescending(kv => kv.Value))
            {
                AddRow(src.Key, $"{src.Value}   ({PriceInfo.FormatConverted(_bySourceSumUsd[src.Key], currency, rate)})");
            }

            RenderList();
        }

        private void RenderList()
        {
            var rate = CurrencyService.GetRate(_currentCurrency);

            var ordered = SortBox.SelectedIndex == 1
                ? _rows.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
                : _rows.OrderByDescending(r => r.Cents);

            List.ItemsSource = ordered.Select(r => new Row
            {
                Name = r.Name,
                Price = PriceInfo.FormatConverted(r.Cents, _currentCurrency, rate),
                Source = r.Source,
                UsdCents = r.Cents
            }).ToList();
        }

        private void AddRow(string label, string value)
        {
            var grid = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var l = new TextBlock
            {
                Text = label,
                Foreground = (Brush)Resources["Muted"],
                FontSize = 13,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            var v = new TextBlock
            {
                Text = value,
                Foreground = (Brush)Resources["TextBrush"],
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(10, 0, 0, 0)
            };
            Grid.SetColumn(v, 1);

            grid.Children.Add(l);
            grid.Children.Add(v);
            SummaryPanel.Children.Add(grid);
        }

        private void AddHeader(string text)
        {
            SummaryPanel.Children.Add(new TextBlock
            {
                Text = text,
                Foreground = (Brush)Resources["TextBrush"],
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 6)
            });
        }

        private void AddSpacer()
        {
            SummaryPanel.Children.Add(new Border { Height = 12 });
        }
    }
}
