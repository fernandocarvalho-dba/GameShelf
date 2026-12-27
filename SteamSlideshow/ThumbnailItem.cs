using System.ComponentModel;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SteamSlideshow
{
    internal sealed class ThumbnailItem : INotifyPropertyChanged
    {
        private static readonly Brush CurrentBrush = CreateFrozenBrush(Colors.White);

        public int Index { get; }
        public BitmapImage Thumbnail { get; }

        private bool _isCurrent;
        public bool IsCurrent
        {
            get => _isCurrent;
            set
            {
                if (_isCurrent == value)
                {
                    return;
                }

                _isCurrent = value;
                OnPropertyChanged(nameof(IsCurrent));
                OnPropertyChanged(nameof(BorderBrush));
            }
        }

        public Brush BorderBrush => IsCurrent ? CurrentBrush : Brushes.Transparent;

        public ThumbnailItem(int index, BitmapImage thumbnail)
        {
            Index = index;
            Thumbnail = thumbnail;
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        private static Brush CreateFrozenBrush(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }
    }
}
