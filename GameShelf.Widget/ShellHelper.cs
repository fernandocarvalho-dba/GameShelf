using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace GameShelf;

/// <summary>Shortcut parsing and high-resolution icon extraction.</summary>
public static class ShellHelper
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint PrivateExtractIcons(string file, int index, int cx, int cy,
        IntPtr[] icons, uint[]? ids, uint count, uint flags);

    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr h);

    /// <summary>Target and icon location of a .lnk file (either may be null).</summary>
    public static (string? Target, string? IconFile, int IconIndex) ReadLnk(string path)
    {
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type is null) return (null, null, 0);
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic link = shell.CreateShortcut(path);
            string? target = link.TargetPath;
            string? loc = link.IconLocation;
            string? iconFile = null;
            var index = 0;
            if (!string.IsNullOrWhiteSpace(loc))
            {
                var comma = loc.LastIndexOf(',');
                iconFile = Environment.ExpandEnvironmentVariables(comma >= 0 ? loc[..comma] : loc);
                if (comma >= 0) int.TryParse(loc[(comma + 1)..], out index);
            }
            return (string.IsNullOrWhiteSpace(target) ? null : target, iconFile, index);
        }
        catch
        {
            return (null, null, 0);
        }
    }

    /// <summary>URL and icon of an Internet Shortcut (.url) file.</summary>
    public static (string? Url, string? IconFile, int IconIndex) ReadUrl(string path)
    {
        try
        {
            string? url = null, icon = null;
            var index = 0;
            foreach (var line in File.ReadLines(path))
            {
                if (line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase)) url = line[4..].Trim();
                else if (line.StartsWith("IconFile=", StringComparison.OrdinalIgnoreCase)) icon = line[9..].Trim();
                else if (line.StartsWith("IconIndex=", StringComparison.OrdinalIgnoreCase)) int.TryParse(line[10..].Trim(), out index);
            }
            return (url, icon, index);
        }
        catch
        {
            return (null, null, 0);
        }
    }

    /// <summary>Executable a shortcut/file ultimately launches, when it is a local file.</summary>
    public static string? ResolveTarget(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".lnk" => ReadLnk(path).Target,
            ".exe" => path,
            _ => null
        };

    /// <summary>Steam app id from a steam://rungameid/N shortcut.</summary>
    public static string? SteamAppId(string path)
    {
        if (!path.EndsWith(".url", StringComparison.OrdinalIgnoreCase)) return null;
        var url = ReadUrl(path).Url;
        var m = url is null ? null : Regex.Match(url, @"steam://rungameid/(\d+)", RegexOptions.IgnoreCase);
        return m is { Success: true } ? m.Groups[1].Value : null;
    }

    /// <summary>Extracts the largest icon available for the file and saves it as PNG. Returns false on failure.</summary>
    public static bool SaveBestIcon(string path, string pngPath)
    {
        var candidates = new List<(string File, int Index)>();
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".lnk":
                var (target, iconFile, idx) = ReadLnk(path);
                if (!string.IsNullOrEmpty(iconFile)) candidates.Add((iconFile, idx));
                if (!string.IsNullOrEmpty(target)) candidates.Add((target, 0));
                break;
            case ".url":
                var (_, uIcon, uIdx) = ReadUrl(path);
                if (!string.IsNullOrEmpty(uIcon)) candidates.Add((Environment.ExpandEnvironmentVariables(uIcon), uIdx));
                break;
            default:
                candidates.Add((path, 0));
                break;
        }

        foreach (var (file, index) in candidates)
        {
            if (!File.Exists(file)) continue;
            var frame = file.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)
                ? LargestIcoFrame(file)
                : ExtractFrame(file, index);
            if (frame != null && WritePng(frame, pngPath)) return true;
        }

        // last resort: the shell's 32x32 icon
        try
        {
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (icon is null) return false;
            using var bmp = icon.ToBitmap();
            bmp.Save(pngPath, System.Drawing.Imaging.ImageFormat.Png);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static BitmapSource? LargestIcoFrame(string path)
    {
        try
        {
            var decoder = BitmapDecoder.Create(new Uri(path), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            return decoder.Frames.OrderByDescending(f => f.PixelWidth).FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    private static BitmapSource? ExtractFrame(string file, int index)
    {
        var handles = new IntPtr[1];
        try
        {
            var n = PrivateExtractIcons(file, index, 256, 256, handles, null, 1, 0);
            if (n == 0 || n == uint.MaxValue || handles[0] == IntPtr.Zero) return null;
            var src = Imaging.CreateBitmapSourceFromHIcon(handles[0], System.Windows.Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (handles[0] != IntPtr.Zero) DestroyIcon(handles[0]);
        }
    }

    private static bool WritePng(BitmapSource frame, string pngPath)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(pngPath)!);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(frame));
            using var fs = File.Create(pngPath);
            enc.Save(fs);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Largest pixel width among the image's frames (0 if unreadable).</summary>
    public static int MaxPixelWidth(string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return 0;
        try
        {
            var decoder = BitmapDecoder.Create(new Uri(path), BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile,
                BitmapCacheOption.None);
            return decoder.Frames.Max(f => f.PixelWidth);
        }
        catch
        {
            return 0;
        }
    }
}
