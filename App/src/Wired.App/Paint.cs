using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.UI.ViewManagement;
using Wired.ViewModels;

namespace Wired.Desktop;

/// <summary>
/// The colours of the servers as brushes. In a contrast theme there are none: the colours of the
/// user's theme are the only ones that are sure to be read.
/// </summary>
internal static class Paint
{
    private static readonly AccessibilitySettings Accessibility = new();
    public static bool IsHighContrast => Accessibility.HighContrast;

    private static Windows.UI.Color Color(Rgb rgb) => Windows.UI.Color.FromArgb(255, rgb.R, rgb.G, rgb.B);
    internal static SolidColorBrush Solid(Rgb rgb) => new(Color(rgb));
    internal static Windows.UI.Color Own(ServerPalette palette) => IsHighContrast ? System("SystemColorHighlightColorBrush").Color : Color(palette.Fill);
    internal static Windows.UI.Color OwnInk => IsHighContrast ? System("SystemColorHighlightTextColorBrush").Color : Colors.White;
    internal static Brush Portrait(string nick) => IsHighContrast ? System("SystemColorButtonFaceColorBrush") : Solid(NickColor.Fill(nick));
    internal static Brush PortraitInk() => IsHighContrast ? System("SystemColorButtonTextColorBrush") : new SolidColorBrush(Colors.White);
    /// <summary>What names the user is written like a link, and has no other mark: AccentTextFillColorPrimaryBrush, for the theme of the element.</summary>
    internal static Brush Mention(ElementTheme theme) => IsHighContrast ? System("SystemColorHotlightColorBrush") : new SolidColorBrush((Windows.UI.Color)Application.Current.Resources[theme == ElementTheme.Dark ? "SystemAccentColorLight3" : "SystemAccentColorDark2"]);
    /// <summary>That of SolidBackgroundFillColorBaseBrush.</summary>
    internal static Brush WindowGround(ElementTheme theme) => IsHighContrast ? System("SystemColorWindowColorBrush") : new SolidColorBrush(theme == ElementTheme.Dark ? Windows.UI.Color.FromArgb(255, 0x20, 0x20, 0x20) : Windows.UI.Color.FromArgb(255, 0xF3, 0xF3, 0xF3));
    private static SolidColorBrush System(string key) => (SolidColorBrush)Application.Current.Resources[key];

    public static Brush Lens(ServerPalette palette) => IsHighContrast ? System("SystemColorButtonFaceColorBrush") : new LinearGradientBrush
    {
        StartPoint = new(0, 0), EndPoint = new(0, 1),
        GradientStops = { new() { Color = Color(palette.LensTop), Offset = 0 }, new() { Color = Color(palette.LensBottom), Offset = 1 } },
    };

    /// <summary>On a lens or on a fill.</summary>
    public static Brush Ink(ServerPalette palette) => IsHighContrast ? System("SystemColorButtonTextColorBrush") : new SolidColorBrush(Colors.White);

    /// <summary>The soft colour behind the head of a server, lost in Mica before the messages.</summary>
    public static Brush Wash(ServerPalette palette, ElementTheme theme)
    {
        if (IsHighContrast) return new SolidColorBrush(Colors.Transparent);
        var color = Color(palette.Wash.For(theme == ElementTheme.Dark));
        return new LinearGradientBrush
        {
            StartPoint = new(0, 0), EndPoint = new(0, 1),
            GradientStops = { new() { Color = color with { A = 200 }, Offset = 0 }, new() { Color = color with { A = 0 }, Offset = 1 } },
        };
    }

    public static Brush Accent(ServerPalette palette, ElementTheme theme) =>
        IsHighContrast ? System("SystemColorHotlightColorBrush") : new SolidColorBrush(Color(palette.Accent.For(theme == ElementTheme.Dark)));

    // The state of a server, on its lens: connected, trying, or in trouble. One that is only off has no mark.

    public static Brush State(ServerState state) => (Brush)Application.Current.Resources[state switch
    {
        ServerState.Online => "SystemFillColorSuccessBrush",
        ServerState.Connecting or ServerState.Waiting => "SystemFillColorCautionBrush",
        _ => "SystemFillColorCriticalBrush",
    }];
    public static Visibility HasState(ServerState state) => HiddenIf(state == ServerState.Offline);

    public static double Opacity(bool isFaded) => isFaded ? 0.6 : 1;
    /// <summary>Someone the user does not want to see, in the list of those who are there.</summary>
    public static double Presence(bool isIdle, bool isHidden) => isHidden ? 0.5 : Opacity(isIdle);
    public static double Dimmed(bool isHidden) => isHidden ? 0.5 : 1;
    public static Visibility HiddenIf(bool value) => value ? Visibility.Collapsed : Visibility.Visible;
    public static bool Not(bool value) => !value;
    public static Visibility Both(bool first, bool second) => first && second ? Visibility.Visible : Visibility.Collapsed;
    /// <summary>The first words, for someone who has no server yet and can add one.</summary>
    /// <summary>There are servers, and each has its own window.</summary>
    public static Visibility AllApart(bool canConnect, bool hasServers, bool hasSelected) => Both(canConnect && hasServers, !hasSelected);
    public static Visibility Welcomes(bool canConnect, bool hasServers) => Both(canConnect, !hasServers);
    public static Visibility ShownIf(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public static Windows.UI.Text.FontWeight WeightIf(bool isTitle) => isTitle ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
    public static Visibility Shown(string? text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;

    // Banners: pictures drawn by strangers. Decoded small, and refused when they announce to be huge.

    private const uint LargestSide = 4_096;

    public static async Task<ServerPalette?> PaletteOf(byte[] banner)
    {
        try
        {
            using var stream = await StreamOf(banner);
            var decoder = await BitmapDecoder.CreateAsync(stream);
            if (decoder.PixelWidth is 0 or > LargestSide || decoder.PixelHeight is 0 or > LargestSide) return null;
            var small = new BitmapTransform { ScaledWidth = 64, ScaledHeight = 16, InterpolationMode = BitmapInterpolationMode.Fant };
            var data = (await decoder.GetPixelDataAsync(BitmapPixelFormat.Rgba8, BitmapAlphaMode.Straight, small, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.ColorManageToSRgb)).DetachPixelData();
            return ServerPalette.Of(Enumerable.Range(0, data.Length / 4).Select(at => at * 4)
                .Select(at => new Pixel(new(data[at] / 255.0, data[at + 1] / 255.0, data[at + 2] / 255.0), data[at + 3] / 255.0)));
        }
#pragma warning disable CA1031 // A picture that is not one gives any error of the system. The server keeps the colours of its name.
        catch (Exception) { return null; }
#pragma warning restore CA1031
    }

    public static async Task<BitmapImage?> Picture(byte[] data, int height = 32)
    {
        try
        {
            using var stream = await StreamOf(data);
            var decoder = await BitmapDecoder.CreateAsync(stream);
            if (decoder.PixelWidth is 0 or > LargestSide || decoder.PixelHeight is 0 or > LargestSide) return null;
            stream.Seek(0);
            var image = new BitmapImage { DecodePixelHeight = height, DecodePixelType = DecodePixelType.Logical };
            await image.SetSourceAsync(stream);
            return image;
        }
#pragma warning disable CA1031 // As above.
        catch (Exception) { return null; }
#pragma warning restore CA1031
    }

    /// <summary>
    /// The middle of a picture, small, for those who see the user. Drawn anew: neither the place nor
    /// the device it comes from is in it. Null when it is not a picture, or too heavy even so.
    /// </summary>
    public static async Task<byte[]?> PortraitFrom(string path, uint side = 96)
    {
        try
        {
            using var source = File.OpenRead(path).AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(source);
            var (width, height) = (decoder.OrientedPixelWidth, decoder.OrientedPixelHeight);
            if (width is 0 or > 20_000 || height is 0 or > 20_000) return null;
            var scale = (double)side / Math.Min(width, height);
            var (wide, high) = (Math.Max(side, (uint)Math.Round(width * scale)), Math.Max(side, (uint)Math.Round(height * scale)));
            var middle = new BitmapTransform
            {
                ScaledWidth = decoder.PixelWidth == width ? wide : high, ScaledHeight = decoder.PixelWidth == width ? high : wide, InterpolationMode = BitmapInterpolationMode.Fant,
                Bounds = new() { X = (wide - side) / 2, Y = (high - side) / 2, Width = side, Height = side },
            };
            using var small = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, middle, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);
            using var made = new InMemoryRandomAccessStream();
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, made);
            encoder.SetSoftwareBitmap(small);
            await encoder.FlushAsync();
            var data = new byte[made.Size];
            made.Seek(0);
            await made.ReadAsync(data.AsBuffer(), (uint)data.Length, InputStreamOptions.None);
            // Every server keeps it, and gives it to everyone.
            return data.Length <= 64 * 1024 ? data : side > 48 ? await PortraitFrom(path, side / 2) : null;
        }
#pragma warning disable CA1031 // As above.
        catch (Exception) { return null; }
#pragma warning restore CA1031
    }

    /// <summary>For the head of a server: 32 points high, twice that for fine screens. Drawn anew, as above.</summary>
    public static async Task<byte[]?> BannerFrom(string path)
    {
        try
        {
            using var source = File.OpenRead(path).AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(source);
            if (decoder.PixelWidth is 0 or > 20_000 || decoder.PixelHeight is 0 or > 20_000) return null;
            var scale = Math.Min(1, Math.Min(400.0 / decoder.PixelWidth, 64.0 / decoder.PixelHeight));
            var size = new BitmapTransform { ScaledWidth = Math.Max(1, (uint)(decoder.PixelWidth * scale)), ScaledHeight = Math.Max(1, (uint)(decoder.PixelHeight * scale)), InterpolationMode = BitmapInterpolationMode.Fant };
            using var small = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, size, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.ColorManageToSRgb);
            using var made = new InMemoryRandomAccessStream();
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, made);
            encoder.SetSoftwareBitmap(small);
            await encoder.FlushAsync();
            var data = new byte[made.Size];
            made.Seek(0);
            await made.ReadAsync(data.AsBuffer(), (uint)data.Length, InputStreamOptions.None);
            return data;
        }
#pragma warning disable CA1031 // As above.
        catch (Exception) { return null; }
#pragma warning restore CA1031
    }

    private static async Task<InMemoryRandomAccessStream> StreamOf(byte[] data)
    {
        var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(data.AsBuffer());
        stream.Seek(0);
        return stream;
    }
}
