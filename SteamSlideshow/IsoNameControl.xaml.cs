using System;
using System.Windows;
using System.Windows.Controls;
using Playnite.SDK.Models;

namespace SteamSlideshow
{
    public partial class IsoNameControl : UserControl
    {
        public IsoNameControl()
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

        private void Render()
        {
            IsoText.Text = SlideshowState.GetLaunchFileName(SlideshowState.Instance.CurrentGame);
        }
    }
}
