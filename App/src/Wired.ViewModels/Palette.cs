// The colours of a server, drawn from its banner and made to be read on the grounds of Windows 11: the
// banner gives the hue, never the legibility.

namespace Wired.ViewModels;

/// <summary>A colour of the screen (sRGB, from 0 to 1), with what tells whether it can be read.</summary>
public readonly record struct Rgb(double Red, double Green, double Blue)
{
    public static readonly Rgb White = new(1, 1, 1);
    public static readonly Rgb Black = new(0, 0, 0);

    /// <summary>The relative luminance of WCAG.</summary>
    public double Luminance => 0.2126 * Linear(Red) + 0.7152 * Linear(Green) + 0.0722 * Linear(Blue);

    /// <summary>The contrast of WCAG, from 1 to 21.</summary>
    public double Contrast(Rgb other)
    {
        var (first, second) = (Luminance, other.Luminance);
        return (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
    }

    public byte R => Byte(Red);
    public byte G => Byte(Green);
    public byte B => Byte(Blue);

    private static byte Byte(double value) => (byte)Math.Round(Math.Clamp(value, 0, 1) * 255);
    internal static double Linear(double value) => value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    internal static double Encoded(double value) => value <= 0.0031308 ? value * 12.92 : 1.055 * Math.Pow(value, 1 / 2.4) - 0.055;
}

/// <summary>The same colours as the eye sees them (OKLCH): from 0 to 1, from 0 to about 0.3, in degrees.</summary>
public readonly record struct Shade
{
    public double Lightness { get; init; }
    public double Chroma { get; init; }
    public double Hue { get; init; }

    public Shade(double lightness, double chroma, double hue) => (Lightness, Chroma, Hue) = (lightness, chroma, Normalized(hue));

    public Shade(Rgb rgb)
    {
        var (r, g, b) = (Rgb.Linear(rgb.Red), Rgb.Linear(rgb.Green), Rgb.Linear(rgb.Blue));
        var l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
        var m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
        var s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
        var a = 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s;
        var bb = 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s;
        (Lightness, Chroma) = (0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s, Math.Sqrt(a * a + bb * bb));
        Hue = Normalized(Math.Atan2(bb, a) * 180 / Math.PI);
    }

    /// <summary>The nearest colour a screen can show: out of reach, it loses its strength rather than its hue.</summary>
    public Rgb Rgb
    {
        get
        {
            var (angle, strength) = (Hue * Math.PI / 180, Chroma);
            for (var i = 0; i < 24; i++, strength *= 0.88)
                if (Convert(Lightness, strength * Math.Cos(angle), strength * Math.Sin(angle), isStrict: true) is { } found) return found;
            return Convert(Lightness, 0, 0, isStrict: false) ?? Rgb.Black;
        }
    }

    private static Rgb? Convert(double lightness, double a, double b, bool isStrict)
    {
        var l = Math.Pow(lightness + 0.3963377774 * a + 0.2158037573 * b, 3);
        var m = Math.Pow(lightness - 0.1055613458 * a - 0.0638541728 * b, 3);
        var s = Math.Pow(lightness - 0.0894841775 * a - 1.2914855480 * b, 3);
        ReadOnlySpan<double> values = [4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s, -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s,
                                       -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s];
        foreach (var value in values) if (isStrict && value is < -0.0005 or > 1.0005) return null;
        return new(Rgb.Encoded(Math.Clamp(values[0], 0, 1)), Rgb.Encoded(Math.Clamp(values[1], 0, 1)), Rgb.Encoded(Math.Clamp(values[2], 0, 1)));
    }

    public static double Normalized(double hue) => (hue % 360 + 360) % 360;

    /// <summary>How far apart two hues are, from 0 to 180.</summary>
    public static double Distance(double first, double second)
    {
        var gap = Math.Abs(Normalized(first) - Normalized(second));
        return Math.Min(gap, 360 - gap);
    }

    /// <summary>This colour, darkened or lightened until it reads on every one of the grounds.</summary>
    public Rgb Readable(IReadOnlyList<Rgb> grounds, double contrast, bool isDarker)
    {
        for (var lightness = Lightness; lightness is > 0 and < 1; lightness += isDarker ? -0.005 : 0.005)
        {
            var rgb = (this with { Lightness = lightness }).Rgb;
            if (grounds.All(ground => rgb.Contrast(ground) >= contrast)) return rgb;
        }
        return isDarker ? Rgb.Black : Rgb.White;
    }
}

public readonly record struct Pixel(Rgb Color, double Coverage);

/// <summary>A colour in the light theme and in the dark one. The contrast themes use none of these.</summary>
public readonly record struct Themed(Rgb Light, Rgb Dark)
{
    public Rgb For(bool isDark) => isDark ? Dark : Light;
}

public sealed record ServerPalette
{
    private const double Text = 4.5;

    /// <summary>What Mica, the layers and the cards of Windows 11 look like at their lightest and darkest.</summary>
    private static readonly Rgb[] LightGrounds = [Rgb.White, new(0.953, 0.953, 0.953), new(0.918, 0.918, 0.918)];
    private static readonly Rgb[] DarkGrounds = [new(0.125, 0.125, 0.125), new(0.153, 0.153, 0.153), new(0.196, 0.196, 0.196)];

    /// <summary>For links, symbols and selected titles.</summary>
    public Themed Accent { get; }
    /// <summary>Under white text: badges, buttons, one's own messages.</summary>
    public Rgb Fill { get; }
    /// <summary>The soft colour behind the top of a server.</summary>
    public Themed Wash { get; }
    /// <summary>The lens of the server, under white letters.</summary>
    public Rgb LensTop { get; }
    public Rgb LensBottom { get; }

    public ServerPalette(Shade primary, Shade secondary)
    {
        Wash = new(new Shade(0.945, Math.Min(primary.Chroma, 0.036), primary.Hue).Rgb, new Shade(0.27, Math.Min(primary.Chroma, 0.055), primary.Hue).Rgb);
        var (hue, chroma) = (HueWithoutMeaning(primary.Hue), Math.Min(primary.Chroma, 0.17));
        Accent = new(new Shade(0.60, chroma, hue).Readable([.. LightGrounds, Wash.Light], Text, isDarker: true),
                     new Shade(0.72, Math.Min(chroma, 0.13), hue).Readable([.. DarkGrounds, Wash.Dark], Text, isDarker: false));
        Fill = new Shade(0.58, chroma, hue).Readable([Rgb.White], Text + 0.2, isDarker: true);
        LensTop = new Shade(0.52, Math.Min(secondary.Chroma, 0.13), secondary.Hue).Readable([Rgb.White], Text + 0.6, isDarker: true);
        LensBottom = new Shade(0.36, Math.Min(primary.Chroma, 0.12), primary.Hue).Readable([Rgb.White], Text + 0.6, isDarker: true);
    }

    /// <summary>The colours of a server without a banner: always the same for the same name.</summary>
    public static ServerPalette Of(string name)
    {
        ReadOnlySpan<double> hues = [255, 285, 315, 345, 200, 225, 175];
#pragma warning disable CA1308 // The same letters as the other clients.
        var hue = hues[(int)(StableHash(name.Trim().ToLowerInvariant()) % (ulong)hues.Length)];
#pragma warning restore CA1308
        return new(new Shade(0.5, 0.11, hue), new Shade(0.6, 0.09, hue + 38));
    }

    /// <summary>The colours of a banner, from its points: 64 by 16 are enough.</summary>
    public static ServerPalette Of(IEnumerable<Pixel> pixels)
    {
        // The hues are counted in 24 parts of the wheel, a vivid point weighing more than a dull one.
        const int parts = 24;
        var weights = new double[parts];
        var members = Enumerable.Range(0, parts).Select(_ => new List<(Shade Shade, double Weight)>()).ToArray();
        double total = 0, coverage = 0;
        foreach (var pixel in pixels.Where(pixel => pixel.Coverage > 0.3))
        {
            var shade = new Shade(pixel.Color);
            var weight = shade.Chroma * pixel.Coverage;
            total += weight;
            coverage += pixel.Coverage;
            var part = Math.Min((int)(shade.Hue / 360 * parts), parts - 1);
            weights[part] += weight;
            members[part].Add((shade, weight));
        }
        // Black, white and grey: a quiet slate, rather than a hue the banner does not have.
        if (coverage <= 0 || total / coverage <= 0.02) return new(new Shade(0.5, 0.025, 255), new Shade(0.6, 0.02, 255));

        Shade Mean(int part)
        {
            var near = new[] { part - 1, part, part + 1 }.SelectMany(index => members[(index + parts) % parts]).ToList();
            var sum = Math.Max(near.Sum(member => member.Weight), double.Epsilon);
            var x = near.Sum(member => Math.Cos(member.Shade.Hue * Math.PI / 180) * member.Weight);
            var y = near.Sum(member => Math.Sin(member.Shade.Hue * Math.PI / 180) * member.Weight);
            return new(near.Sum(member => member.Shade.Lightness * member.Weight) / sum, near.Sum(member => member.Shade.Chroma * member.Weight) / sum,
                       Math.Atan2(y, x) * 180 / Math.PI);
        }

        var strongest = Array.IndexOf(weights, weights.Max());
        var first = Mean(strongest);
        var others = Enumerable.Range(0, parts)
            .Where(part => Shade.Distance((part + 0.5) * 360 / parts, first.Hue) >= 38 && weights[part] >= weights[strongest] * 0.12).ToList();
        return new(first, others.Count > 0 ? Mean(others.MaxBy(part => weights[part])) : new Shade(first.Lightness, first.Chroma * 0.85, first.Hue + 22));
    }

    /// <summary>
    /// Red, orange and green say that something is wrong, waiting or well. A banner of these colours
    /// lends the nearest one that says nothing.
    /// </summary>
    public static double HueWithoutMeaning(double hue) => Shade.Normalized(hue) switch
    {
        >= 8 and < 45 => 2,
        >= 45 and < 86 => 86,
        >= 128 and < 149 => 124,
        >= 149 and < 172 => 172,
        var other => other,
    };

    /// <summary>A number drawn from a text, the same at every start and in every client.</summary>
    public static ulong StableHash(string text)
    {
        var hash = 14_695_981_039_346_656_037;
        foreach (var value in System.Text.Encoding.UTF8.GetBytes(text)) hash = unchecked((hash ^ value) * 1_099_511_628_211);
        return hash;
    }
}

/// <summary>The colour of a nick: always the same for the same nick, and always readable. As in the other clients.</summary>
public static class NickColor
{
    private static readonly double[] Hues = [255, 300, 345, 200, 275, 322, 225, 180, 2];
    private static readonly Rgb[] Light = [Rgb.White, new(0.918, 0.918, 0.918), new(0.88, 0.88, 0.88)];
    private static readonly Rgb[] Dark = [new(0.125, 0.125, 0.125), new(0.196, 0.196, 0.196), new(0.24, 0.24, 0.24)];
    private static readonly Themed[] Texts = [.. Hues.Select(hue => new Themed(new Shade(0.56, 0.15, hue).Readable(Light, 4.5, isDarker: true), new Shade(0.76, 0.12, hue).Readable(Dark, 4.5, isDarker: false)))];
    private static readonly Rgb[] Fills = [.. Hues.Select(hue => new Shade(0.56, 0.13, hue).Readable([Rgb.White], 4.5, isDarker: true))];

#pragma warning disable CA1308 // The same letters as the other clients.
    private static int Index(string nick) => (int)(ServerPalette.StableHash(nick.ToLowerInvariant()) % (ulong)Hues.Length);
#pragma warning restore CA1308
    public static Themed Of(string nick) => Texts[Index(nick)];
    /// <summary>Under a white initial.</summary>
    public static Rgb Fill(string nick) => Fills[Index(nick)];
}

/// <summary>The colours an account can have, those of the other clients: black (that of the text), red, orange, green, blue, purple.</summary>
public static class AccountColor
{
    public const uint Count = 6;
    private static readonly Rgb[] Light = [Rgb.White, new(0.953, 0.953, 0.953), new(0.918, 0.918, 0.918)];
    private static readonly Rgb[] Dark = [new(0.125, 0.125, 0.125), new(0.196, 0.196, 0.196), new(0.24, 0.24, 0.24)];
    private static readonly Themed[] Colors = [.. new[] { 27.0, 58, 145, 256, 305 }.Select(hue => new Themed(new Shade(0.6, 0.2, hue).Readable(Light, 4.5, isDarker: true), new Shade(0.74, 0.15, hue).Readable(Dark, 4.5, isDarker: false)))];
    /// <summary>Null for the colour of the text, and for one this program does not know.</summary>
    public static Themed? Of(uint color) => color is >= 1 and < Count ? Colors[color - 1] : null;
}
