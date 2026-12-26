using System.Buffers.Binary;
using System.Text;

namespace Wired.ViewModels;

public enum PlaceOutcome
{
    /// <summary>Neither a photo nor a film, or one that tells nothing.</summary>
    Nothing,
    Removed,
    /// <summary>It tells the place, or could: it was not possible to be sure. The user decides.</summary>
    MayRemain,
}

/// <summary>
/// A photo or a film tells where and when it was taken, and with what. What is joined to a message goes
/// without it. The image and the sound are never encoded again: what tells is
/// left out, or, in the formats full of addresses (HEIC, TIFF, films), written over where it stands.
/// Only what is known to be harmless is kept: before anything else, the answer is "may remain".
/// </summary>
public static partial class PlaceInFile
{
    private sealed class NotSureException : Exception;

    /// <summary>The new content, null when nothing changes; and what became of the place.</summary>
    public static (byte[]? Clean, PlaceOutcome Outcome) Remove(byte[] file, string name)
    {
        try
        {
            var ending = Path.GetExtension(name).ToUpperInvariant();
            if (Cleaner(file, ending) is not { } clean) return (null, Unknown.Contains(ending) || Known.Contains(ending) || IsUnknown(file) ? PlaceOutcome.MayRemain : PlaceOutcome.Nothing);
            var result = clean(file);
            return result is null || result.AsSpan().SequenceEqual(file) ? (null, PlaceOutcome.Nothing) : (result, PlaceOutcome.Removed);
        }
        // Damaged, or made to be: sizes that do not hold.
        catch (Exception error) when (error is NotSureException or ArgumentException or OverflowException or IndexOutOfRangeException) { return (null, PlaceOutcome.MayRemain); }
    }

    // Photos and films by their names, for a content that is not what they say.
    private static readonly HashSet<string> Known = [".JPG", ".JPEG", ".JPE", ".JFIF", ".PNG", ".APNG", ".WEBP", ".GIF", ".HEIC", ".HEIF", ".HIF", ".AVIF", ".TIF", ".TIFF", ".MP4", ".M4V", ".MOV", ".QT", ".3GP", ".3G2"];

    /// <summary>They can tell the place, and are not read here. The raw photos of cameras are, some of them, TIFF files with secrets of their own.</summary>
    private static readonly HashSet<string> Unknown =
    [
        ".DNG", ".CR2", ".CR3", ".CRW", ".NEF", ".NRW", ".ARW", ".SRF", ".SR2", ".RAF", ".RW2", ".ORF", ".PEF", ".SRW", ".X3F", ".RWL", ".IIQ", ".3FR", ".ERF", ".KDC", ".DCR", ".MOS", ".RAW", ".INSP",
        ".JXL", ".JP2", ".J2K", ".JPX", ".PSD", ".PSB", ".MPO", ".MKV", ".WEBM", ".AVI", ".WMV", ".ASF", ".MPG", ".MPEG", ".TS", ".MTS", ".M2TS", ".VOB", ".MOD", ".FLV", ".INSV", ".360", ".LRV",
    ];

    private static bool IsUnknown(ReadOnlySpan<byte> file) =>
        file.StartsWith((ReadOnlySpan<byte>)[0x1A, 0x45, 0xDF, 0xA3]) || file.StartsWith((ReadOnlySpan<byte>)[0x30, 0x26, 0xB2, 0x75]) || file.StartsWith((ReadOnlySpan<byte>)[0xFF, 0x0A]) || file.StartsWith("8BPS"u8)
        || file.StartsWith((ReadOnlySpan<byte>)[0, 0, 0, 12, (byte)'J']) || file.StartsWith("FUJIFILMCCD-RAW"u8) || file.Length > 12 && file.StartsWith("RIFF"u8) && file[8..12].SequenceEqual("AVI "u8);

    private static Func<byte[], byte[]?>? Cleaner(ReadOnlySpan<byte> file, string ending)
    {
        if (Unknown.Contains(ending)) return null;
        if (file.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])) return bytes => Jpeg(bytes);
        if (file.StartsWith((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10])) return bytes => Png(bytes);
        if (file.Length > 12 && file.StartsWith("RIFF"u8) && file[8..12].SequenceEqual("WEBP"u8)) return bytes => WebP(bytes);
        if (file.StartsWith("GIF87a"u8) || file.StartsWith("GIF89a"u8)) return bytes => Gif(bytes);
        if (file.StartsWith("II*\0"u8) || file.StartsWith("MM\0*"u8)) return Tiff;
        if (file.Length > 12 && Encoding.ASCII.GetString(file[4..8]) is "ftyp" or "moov" or "mdat" or "wide" or "free" or "skip" or "pnot") return Boxed;
        return null;
    }

    private static byte[]? Jpeg(ReadOnlySpan<byte> file)
    {
        var kept = new List<byte>(file.Length) { 0xFF, 0xD8 };
        var (at, isChanged, hasPicture) = (2, false, false);
        while (at + 2 <= file.Length)
        {
            if (file[at] != 0xFF) throw new NotSureException();
            var marker = file[at + 1];
            if (marker == 0xFF) { at++; continue; }
            if (marker == 0xD9)
            {
                // Phones add a second picture after the end of the first, with notes of its own: it stays behind.
                kept.AddRange(file.Slice(at, 2));
                return isChanged || at + 2 < file.Length ? [.. kept] : null;
            }
            // Without a length, outside of the picture: neither what follows nor where it ends is known.
            if (marker is 0x00 or 0x01 or >= 0xD0 and <= 0xD8 or 0xDE or 0xDF) throw new NotSureException();
            var size = BinaryPrimitives.ReadUInt16BigEndian(file[(at + 2)..]) + 2;
            if (size < 4) throw new NotSureException();
            var segment = file.Slice(at, size);
            // Exif and XMP, the notes of the maker, IPTC, comments, and whatever is not known: only what draws the picture stays.
            var harmless = Harmless(marker, segment);
            isChanged |= harmless.Length != size;
            kept.AddRange(harmless);
            if (marker == 0xE1 && Orientation(segment[4..]) is > 1 and <= 8 and var orientation) kept.AddRange([0xFF, 0xE1, 0, 34, .. "Exif\0\0"u8, .. OrientationAlone((byte)orientation)]);
            at += size;
            if (marker != 0xDA) continue;
            hasPicture = true;
            // The picture itself: it lasts until a mark that is neither a plain 0xFF nor a restart.
            var end = at;
            while (end + 1 < file.Length && (file[end] != 0xFF || file[end + 1] is 0 or 0xFF or >= 0xD0 and <= 0xD7)) end++;
            if (end + 1 >= file.Length) end = file.Length;
            kept.AddRange(file[at..end]);
            at = end;
        }
        // Without an end. When the picture was there, only its last lines are missing.
        if (!hasPicture) throw new NotSureException();
        if (!isChanged) return null;
        kept.AddRange(file[at..]);
        return [.. kept];
    }

    /// <summary>What is kept of a segment: all of it, a part, or nothing. A mark that is not known tells something, for all one knows.</summary>
    private static ReadOnlySpan<byte> Harmless(byte marker, ReadOnlySpan<byte> segment)
    {
        var content = segment[4..];
        return marker switch
        {
            // The size and the way it is written, the tables, how often it restarts, its height, and the picture.
            >= 0xC0 and <= 0xCF and not 0xC8 or 0xDA or 0xDB or 0xDC or 0xDD => segment,
            // How dense the points are. A small copy of the picture may follow, made before it was cut: without it, or not at all.
            0xE0 when content.Length >= 14 && content.StartsWith("JFIF\0"u8) => content.Length == 14 && content[12] == 0 && content[13] == 0 ? segment : (byte[])[0xFF, 0xE0, 0, 16, .. content[..12], 0, 0],
            0xE2 when content.StartsWith("ICC_PROFILE\0"u8) => segment,
            // Which colours the numbers stand for.
            0xEE when content.Length == 12 && content.StartsWith("Adobe"u8) => segment,
            0xEE when content.Length > 12 && content.StartsWith("Adobe"u8) => (byte[])[0xFF, 0xEE, 0, 14, .. content[..12]],
            _ => [],
        };
    }

    /// <summary>Which side of the picture is up, from the Exif block.</summary>
    private static int Orientation(ReadOnlySpan<byte> block)
    {
        var tiff = block.StartsWith("Exif\0\0"u8) ? block[6..] : block;
        if (tiff.Length < 8 || !tiff.StartsWith("II*\0"u8) && !tiff.StartsWith("MM\0*"u8)) return 0;
        var isLittle = tiff[0] == 'I';
        int Short(ReadOnlySpan<byte> from) => isLittle ? BinaryPrimitives.ReadUInt16LittleEndian(from) : BinaryPrimitives.ReadUInt16BigEndian(from);
        var directory = isLittle ? BinaryPrimitives.ReadUInt32LittleEndian(tiff[4..]) : BinaryPrimitives.ReadUInt32BigEndian(tiff[4..]);
        if (directory > tiff.Length - 2) return 0;
        var count = Short(tiff[(int)directory..]);
        for (var index = 0; index < count; index++)
        {
            var at = (int)directory + 2 + index * 12;
            if (at + 12 > tiff.Length) return 0;
            if (Short(tiff[at..]) == 0x0112) return Short(tiff[(at + 8)..]);
        }
        return 0;
    }

    private static byte[] OrientationAlone(byte orientation) => [(byte)'M', (byte)'M', 0, 42, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, orientation, 0, 0, 0, 0, 0, 0];

    /// <summary>The sum that ends each part of a PNG file.</summary>
    private static uint Sum(ReadOnlySpan<byte> content)
    {
        var sum = uint.MaxValue;
        foreach (var value in content)
        {
            sum ^= value;
            for (var bit = 0; bit < 8; bit++) sum = (sum & 1) != 0 ? sum >> 1 ^ 0xEDB88320 : sum >> 1;
        }
        return ~sum;
    }

    private static byte[]? Png(ReadOnlySpan<byte> file)
    {
        var kept = new List<byte>(file.Length);
        kept.AddRange(file[..8]);
        var (at, isChanged) = (8, false);
        while (at + 12 <= file.Length)
        {
            var size = checked((int)BinaryPrimitives.ReadUInt32BigEndian(file[at..])) + 12;
            var name = Encoding.ASCII.GetString(file.Slice(at + 4, 4));
            // Those of the image itself. The others tell something, or are not known.
            if (!(char.IsUpper(name[0]) || name is "tRNS" or "cHRM" or "gAMA" or "iCCP" or "sBIT" or "sRGB" or "cICP" or "mDCV" or "cLLI" or "bKGD" or "hIST" or "pHYs" or "sPLT" or "acTL" or "fcTL" or "fdAT"))
            {
                isChanged = true;
                if (name == "eXIf" && Orientation(file.Slice(at + 8, size - 12)) is > 1 and <= 8 and var orientation)
                {
                    byte[] part = [.. "eXIf"u8, .. OrientationAlone((byte)orientation)];
                    var sum = new byte[4];
                    BinaryPrimitives.WriteUInt32BigEndian(sum, Sum(part));
                    kept.AddRange([0, 0, 0, 26, .. part, .. sum]);
                }
            }
            else kept.AddRange(file.Slice(at, size));
            at += size;
            if (name != "IEND") continue;
            return isChanged || at < file.Length ? [.. kept] : null;
        }
        throw new NotSureException();
    }

    private static byte[]? WebP(ReadOnlySpan<byte> file)
    {
        var kept = new List<byte>(file.Length);
        kept.AddRange(file[..12]);
        var (at, isChanged, hasOrientation) = (12, false, false);
        while (at + 8 <= file.Length)
        {
            var length = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(file[(at + 4)..]));
            var size = Math.Min(8 + length + length % 2, file.Length - at);
            var chunk = file.Slice(at, size);
            if (Encoding.ASCII.GetString(chunk[..4]) is not ("VP8X" or "VP8 " or "VP8L" or "ALPH" or "ANIM" or "ANMF" or "ICCP"))
            {
                isChanged = true;
                if (chunk.StartsWith("EXIF"u8) && Orientation(chunk[8..]) is > 1 and <= 8 and var orientation)
                {
                    kept.AddRange([.. "EXIF"u8, 26, 0, 0, 0, .. OrientationAlone((byte)orientation)]);
                    hasOrientation = true;
                }
            }
            else kept.AddRange(chunk);
            at += size;
        }
        // What follows the end is not read by anyone, and could be anything.
        if (at < file.Length) isChanged = true;
        if (!isChanged) return null;
        var result = kept.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(4), (uint)(result.Length - 8));
        // The header says which blocks follow: no Exif (8), no XMP (4).
        if (result.Length > 20 && result.AsSpan(12).StartsWith("VP8X"u8)) result[20] &= (byte)(hasOrientation ? 0xFB : 0xF3);
        return result;
    }

    private static byte[]? Gif(ReadOnlySpan<byte> file)
    {
        static int Table(byte flags) => (flags & 0x80) == 0 ? 0 : 3 << ((flags & 7) + 1);
        // Small blocks, each with its length, until an empty one.
        static int Blocks(ReadOnlySpan<byte> file, int at) { while (file[at] != 0) at += file[at] + 1; return at + 1; }
        var at = 13 + Table(file[10]);
        var kept = new List<byte>(file.Length);
        kept.AddRange(file[..at]);
        while (true)
        {
            var start = at;
            switch (file[at])
            {
                case 0x3B:
                    kept.Add(0x3B);
                    return kept.Count == file.Length ? null : [.. kept];
                case 0x2C:
                    at = Blocks(file, at + 10 + Table(file[at + 9]) + 1);
                    kept.AddRange(file[start..at]);
                    break;
                case 0x21:
                    var kind = file[at + 1];
                    at = Blocks(file, at + 2);
                    // How long an image lasts, a text drawn on it, and how many times it turns. Not the comments, nor the notes of the programs.
                    if (kind is 0xF9 or 0x01 || kind == 0xFF && file[(start + 3)..].StartsWith("NETSCAPE2.0"u8)) kept.AddRange(file[start..at]);
                    break;
                default: throw new NotSureException();
            }
        }
    }
}
