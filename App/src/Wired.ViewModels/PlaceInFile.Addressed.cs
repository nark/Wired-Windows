using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;

namespace Wired.ViewModels;

/// <summary>The formats full of addresses: nothing moves in them. What tells the place is written over.</summary>
public static partial class PlaceInFile
{
    // TIFF: tables of numbered values, each with its own place in the file.

    private sealed class TiffFile(byte[] file)
    {
        private readonly bool isLittle = file[0] == 'I';
        private readonly HashSet<int> seen = [];
        private static readonly int[] Sizes = [0, 1, 1, 2, 4, 8, 1, 1, 2, 4, 8, 4, 8, 4];

        private int Short(int at) => isLittle ? BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(at)) : BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(at));
        private int Long(int at) => checked((int)(isLittle ? BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(at)) : BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(at))));
        private void SetShort(int at, int value) { if (isLittle) BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(at), (ushort)value); else BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(at), (ushort)value); }

        /// <summary>Where the value of an entry is, and how long.</summary>
        private (int At, int Length) Value(int entry)
        {
            var type = Short(entry + 2);
            if (type is 0 or > 13) throw new NotSureException();
            var length = checked(Sizes[type] * Long(entry + 4));
            var at = length <= 4 ? entry + 8 : Long(entry + 8);
            if (at < 8) throw new NotSureException();
            _ = file.AsSpan(at, length);
            return (at, length);
        }

        private void Wipe(int entry) { var (at, length) = Value(entry); file.AsSpan(at, length).Clear(); }

        private void WipeTable(int table)
        {
            if (table < 8 || !seen.Add(table)) throw new NotSureException();
            var count = Short(table);
            for (var index = 0; index < count; index++) Wipe(table + 2 + index * 12);
            file.AsSpan(table, 2 + count * 12 + 4).Clear();
        }

        public void Clean()
        {
            for (var table = Long(4); table != 0;) table = Clean(table);
        }

        /// <summary>The next one, or 0.</summary>
        private int Clean(int table)
        {
            if (table < 8 || !seen.Add(table)) throw new NotSureException();
            var count = Short(table);
            var end = table + 2 + count * 12;
            var next = Long(end);
            var kept = new List<byte>();
            for (var index = 0; index < count; index++)
            {
                var entry = table + 2 + index * 12;
                switch (Short(entry))
                {
                    case 0x8825: WipeTable(Long(entry + 8)); continue;
                    // XMP, IPTC, what Photoshop adds.
                    case 700 or 33723 or 34377: Wipe(entry); continue;
                    // The notes of the maker, and those only a maker reads.
                    case 0x927C or 0xC634: throw new NotSureException();
                    case 0x8769: Clean(Long(entry + 8)); break;
                    case 0x014A:
                        var (at, length) = Value(entry);
                        for (var child = 0; child < length; child += 4) for (var inner = Long(at + child); inner != 0;) inner = Clean(inner);
                        break;
                }
                kept.AddRange(file.AsSpan(entry, 12));
            }
            var tail = file.AsSpan(end, 4).ToArray();
            file.AsSpan(table, 2 + count * 12 + 4).Clear();
            SetShort(table, kept.Count / 12);
            kept.AddRange(tail);
            kept.ToArray().CopyTo(file, table + 2);
            return next;
        }
    }

    private static byte[]? Tiff(byte[] file)
    {
        var copy = file.ToArray();
        new TiffFile(copy).Clean();
        return copy;
    }

    // MP4, QuickTime, HEIC, AVIF: boxes in boxes. A box that must go becomes "free", of the same length: every address stays right.

    private readonly record struct Box(string Kind, int Start, int Inside, int End);

    private static byte[]? Boxed(byte[] file)
    {
        var copy = file.ToArray();
        new BoxedFile(copy).Clean();
        return copy;
    }

    private sealed partial class BoxedFile(byte[] file)
    {
        /// <summary>In all that is not music, the notes go whether they tell a place or not. Titles and artists are what a song is known by.</summary>
        private bool isSound;
        private List<Box> top = [];

        private uint Long(int at) => BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(at));
        private int Number(ref int at, int size)
        {
            ulong value = size switch { 0 => 0UL, 2 => BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(at)), 4 => Long(at), 8 => BinaryPrimitives.ReadUInt64BigEndian(file.AsSpan(at)), _ => throw new NotSureException() };
            at += size;
            return checked((int)value);
        }

        private List<Box> Boxes(int from, int to)
        {
            var found = new List<Box>();
            for (var at = from; at < to;)
            {
                // Some programs end a list with zeros.
                if (to - at < 8) { if (file.AsSpan(at, to - at).ContainsAnyExcept((byte)0)) throw new NotSureException(); break; }
                var (size, inside) = ((long)Long(at), at + 8);
                if (size == 1) (size, inside) = (checked((long)BinaryPrimitives.ReadUInt64BigEndian(file.AsSpan(at + 8))), at + 16);
                else if (size == 0) size = to - at;
                if (size < inside - at || size > to - at) throw new NotSureException();
                found.Add(new(Encoding.Latin1.GetString(file, at + 4, 4), at, inside, at + (int)size));
                at += (int)size;
            }
            return found;
        }

        private Box Only(Box parent, string kind) => Boxes(parent.Inside, parent.End).Find(box => box.Kind == kind) is { Kind: not null } box ? box : throw new NotSureException();

        private void Blank(Box box) => file.AsSpan(box.Inside, box.End - box.Inside).Clear();

        private void Drop(Box box)
        {
            if (isSound && !Tells(file.AsSpan(box.Inside, box.End - box.Inside))) return;
            "free"u8.CopyTo(file.AsSpan(box.Start + 4));
            Blank(box);
        }

        private static bool Tells(ReadOnlySpan<byte> notes)
        {
            foreach (var word in new byte[][] { [0xA9, (byte)'x', (byte)'y', (byte)'z'], [.. "loci"u8], [.. "ISO6709"u8], [.. "GPS"u8], [.. "gps"u8], [.. "atitude"u8], [.. "ocation"u8] }) if (notes.IndexOf(word) >= 0) return true;
            return false;
        }

        public void Clean()
        {
            top = Boxes(0, file.Length);
            if (top[0].Kind == "ftyp" && file.AsSpan(top[0].Inside).StartsWith("crx "u8)) throw new NotSureException();
            var movie = top.Where(box => box.Kind == "moov").ToList();
            var tracks = movie.SelectMany(box => Boxes(box.Inside, box.End)).Where(box => box.Kind == "trak").ToList();
            isSound = tracks.Count > 0 && tracks.TrueForAll(track => Handler(track) == "soun");
            foreach (var box in top)
            {
                switch (box.Kind)
                {
                    case "ftyp" or "styp" or "mdat" or "mfra" or "sidx": break;
                    case "moov" or "moof": Clean(box, 0); break;
                    case "meta" when Boxes(box.Inside + 4, box.End) is [{ Kind: "hdlr" } handler, ..] && file.AsSpan(handler.Inside + 8).StartsWith("pict"u8): Still(box); break;
                    case "free" or "skip" or "wide": Blank(box); break;
                    case "uuid" or "udta" or "meta": Drop(box); break;
                    default: throw new NotSureException();
                }
            }
        }

        private static readonly HashSet<string> Containers = ["moov", "trak", "mdia", "minf", "stbl", "moof", "traf"];
        /// <summary>At the two levels where the makers of cameras put boxes of their own, only the known ones are trusted.</summary>
        private static readonly HashSet<string> Trusted = ["mvhd", "trak", "mvex", "iods", "tkhd", "edts", "mdia", "tref", "tapt", "load", "clip", "matt", "txas"];

        private void Clean(Box parent, int depth)
        {
            if (depth > 8) throw new NotSureException();
            foreach (var box in Boxes(parent.Inside, parent.End))
            {
                switch (box.Kind)
                {
                    case "udta" or "meta" or "uuid": Drop(box); break;
                    case "free" or "skip" or "wide": Blank(box); break;
                    case "trak" when !Keeps(box): break;
                    case var kind when parent.Kind is "moov" or "trak" && !Trusted.Contains(kind): throw new NotSureException();
                    case var kind when Containers.Contains(kind): Clean(box, depth + 1); break;
                }
            }
        }

        private string Handler(Box track) => Encoding.Latin1.GetString(file, Only(Only(track, "mdia"), "hdlr").Inside + 8, 4);

        /// <summary>Some devices write the place all along the film, in a track of its own, or as subtitles.</summary>
        private bool Keeps(Box track)
        {
            switch (Handler(track))
            {
                case "vide" or "soun" or "auxv" or "tmcd" or "clcp": return true;
                case "text" or "sbtl" or "subt" or "subp":
                    foreach (var (at, length) in Samples(track)) if (Tells(file.AsSpan(at, length)) || Coordinates().IsMatch(Encoding.Latin1.GetString(file, at, length))) throw new NotSureException();
                    return true;
            }
            // By fragments, the samples are not where the track says.
            if (top.Exists(box => box.Kind == "moof")) throw new NotSureException();
            foreach (var (at, length) in Samples(track)) Write(at, length, []);
            "free"u8.CopyTo(file.AsSpan(track.Start + 4));
            Blank(track);
            return false;
        }

        [GeneratedRegex(@"\d{1,3}\.\d{4,}")] private static partial Regex Coordinates();

        private List<(int At, int Length)> Samples(Box track)
        {
            var table = Only(Only(Only(track, "mdia"), "minf"), "stbl");
            var tables = Boxes(table.Inside, table.End);
            Box Table(string kind) => tables.Find(box => box.Kind == kind) is { Kind: not null } found ? found : throw new NotSureException();
            var sizes = Table("stsz").Inside + 4;
            var (size, count) = (Long(sizes), Long(sizes + 4));
            var runs = Table("stsc").Inside + 4;
            var isLong = tables.Exists(box => box.Kind == "co64");
            var chunks = Table(isLong ? "co64" : "stco").Inside + 4;
            var result = new List<(int, int)>();
            var (sample, run) = (0u, 0u);
            for (var chunk = 0u; chunk < Long(chunks) && sample < count; chunk++)
            {
                if (run + 1 < Long(runs) && Long(checked((int)(runs + 4 + (run + 1) * 12))) == chunk + 1) run++;
                var many = Math.Min(Long(checked((int)(runs + 8 + run * 12))), count - sample);
                if (many == 0) throw new NotSureException();
                var length = 0L;
                if (size != 0) length = checked((long)size * many); else for (var index = 0u; index < many; index++) length += Long(checked((int)(sizes + 8 + (sample + index) * 4)));
                sample += many;
                var at = checked((int)(chunks + 4 + chunk * (isLong ? 8 : 4)));
                result.Add((checked((int)(isLong ? BinaryPrimitives.ReadUInt64BigEndian(file.AsSpan(at)) : Long(at))), checked((int)length)));
            }
            if (sample != count) throw new NotSureException();
            return result;
        }

        /// <summary>Over what was there, and only where samples and items are.</summary>
        private void Write(int at, int length, ReadOnlySpan<byte> content, byte filling = 0)
        {
            if (length == 0) return;
            if (!top.Exists(box => box.Kind is "mdat" or "meta" && at >= box.Inside && at + length <= box.End)) throw new NotSureException();
            var place = file.AsSpan(at, length);
            place.Fill(filling);
            if (content.Length <= length) content.CopyTo(place);
        }

        // HEIC and AVIF: a list of things, the image and what is said of it, and where each is.

        private void Still(Box meta)
        {
            var (kinds, places, inner) = (new List<(int Id, string Kind)>(), new Dictionary<int, List<(int, int)>>(), Boxes(meta.Inside + 4, meta.End));
            var data = inner.Find(box => box.Kind == "idat");
            foreach (var box in inner)
            {
                switch (box.Kind)
                {
                    case "hdlr" or "dinf" or "pitm" or "iref" or "iprp" or "idat" or "grpl": break;
                    case "free" or "skip": Blank(box); break;
                    case "uuid" or "udta": Drop(box); break;
                    case "iinf": kinds = Items(box); break;
                    case "iloc": places = Places(box, data); break;
                    default: throw new NotSureException();
                }
            }
            foreach (var (id, kind) in kinds)
            {
                if (kind is "hvc1" or "hev1" or "av01" or "avc1" or "vvc1" or "grid" or "iden" or "iovl" or "tmap") continue;
                if (kind is not ("Exif" or "mime")) throw new NotSureException();
                if (!places.TryGetValue(id, out var extents)) throw new NotSureException();
                var isFirst = true;
                foreach (var (at, length) in extents)
                {
                    // "The whole file", or a mistake.
                    if (length == 0) throw new NotSureException();
                    // An Exif block that says nothing; for XMP, a sheet without a word. The way up is not in there, for these formats.
                    if (kind == "Exif") Write(at, length, isFirst ? [0, 0, 0, 6, .. "Exif\0\0MM\0*"u8, 0, 0, 0, 8] : []);
                    else Write(at, length, isFirst ? "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"/></x:xmpmeta>"u8 : [], (byte)' ');
                    isFirst = false;
                }
            }
        }

        private List<(int, string)> Items(Box box)
        {
            var at = box.Inside + 4;
            _ = Number(ref at, file[box.Inside] == 0 ? 2 : 4);
            var found = new List<(int, string)>();
            foreach (var item in Boxes(at, box.End))
            {
                if (item.Kind != "infe" || file[item.Inside] is not (2 or 3)) throw new NotSureException();
                var inside = item.Inside + 4;
                var id = Number(ref inside, file[item.Inside] == 2 ? 2 : 4);
                found.Add((id, Encoding.Latin1.GetString(file, inside + 2, 4)));
            }
            return found;
        }

        private Dictionary<int, List<(int, int)>> Places(Box box, Box data)
        {
            var (at, version) = (box.Inside + 4, file[box.Inside]);
            if (version > 2) throw new NotSureException();
            var (offsetSize, lengthSize, baseSize, indexSize) = (file[at] >> 4, file[at] & 15, file[at + 1] >> 4, version == 0 ? 0 : file[at + 1] & 15);
            at += 2;
            var found = new Dictionary<int, List<(int, int)>>();
            for (var left = Number(ref at, version < 2 ? 2 : 4); left > 0; left--)
            {
                var id = Number(ref at, version < 2 ? 2 : 4);
                var method = version == 0 ? 0 : Number(ref at, 2) & 15;
                var isElsewhere = Number(ref at, 2) != 0;
                var start = Number(ref at, baseSize);
                var extents = found[id] = [];
                for (var count = Number(ref at, 2); count > 0; count--)
                {
                    _ = Number(ref at, indexSize);
                    var (offset, length) = (Number(ref at, offsetSize), Number(ref at, lengthSize));
                    extents.Add((checked(start + offset + (method == 1 ? data.Inside : 0)), length));
                }
                // Refused only if it is one of those to write over: an image may be anywhere.
                if (isElsewhere || method > 1 || method == 1 && data.Kind is null) found.Remove(id);
            }
            return found;
        }
    }
}
