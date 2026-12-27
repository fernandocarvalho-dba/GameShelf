namespace SteamSlideshow
{
    internal sealed class SteamVideo
    {
        public string Name { get; }
        public string Url { get; }

        public SteamVideo(string name, string url)
        {
            Name = name;
            Url = url;
        }
    }
}
