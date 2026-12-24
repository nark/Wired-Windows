using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Wired.Desktop;

/// <summary>The pictures of people and of messages, read once each and small: a chat shows the same few hundreds of times.</summary>
internal static class Pictured
{
    // Kept as long as the data is: when the server goes, so do the pictures.
    private static readonly ConditionalWeakTable<byte[], Task<BitmapImage?>> Known = [], KnownLarge = [];

    public static Task<BitmapImage?> Of(byte[] data) => Known.GetValue(data, static data => Paint.Picture(data, 64));
    public static Task<BitmapImage?> Large(byte[] data) => KnownLarge.GetValue(data, static data => Paint.Picture(data, 260));
}
