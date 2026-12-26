using System.Buffers.Binary;
using System.Text;
using Wired.Bridge;
using Wired.ViewModels;

namespace Wired.Tests;

/// <summary>Small files made by hand, each with a place in all the corners where one is known to hide.</summary>
internal sealed class PlaceTests
{
    private const string Place = "48.8584,2.2945";

    private static byte[] Text(string text) => Encoding.Latin1.GetBytes(text);
    private static byte[] Long(int value) { var bytes = new byte[4]; BinaryPrimitives.WriteInt32BigEndian(bytes, value); return bytes; }
    private static byte[] Box(string kind, params byte[][] content) { byte[] inside = [.. content.SelectMany(part => part)]; return [.. Long(inside.Length + 8), .. Text(kind), .. inside]; }

    private static bool Tells(byte[] file) => file.AsSpan().IndexOf(Text(Place)) >= 0;

    /// <summary>Clean, of the same length, with the image where it was, and nothing more to take away.</summary>
    private static byte[] Cleaned(byte[] file, string name, string image = "IMAGE")
    {
        Check.That(Tells(file), "the file made for the test tells nothing");
        var (clean, outcome) = PlaceInFile.Remove(file, name);
        Check.That(outcome == PlaceOutcome.Removed && !Tells(clean!), $"{name}: {outcome}");
        Check.That(clean!.Length == file.Length && clean.AsSpan().IndexOf(Text(image)) == file.AsSpan().IndexOf(Text(image)), name);
        Check.Same(PlaceOutcome.Nothing, PlaceInFile.Remove(clean, name).Outcome);
        return clean;
    }

    private static void Doubtful(byte[] file, string name) => Check.Same((null, PlaceOutcome.MayRemain), PlaceInFile.Remove(file, name));

    private static byte[] Tiff(bool isLittle, ushort extra = 0)
    {
        byte[] Short(int value) => isLittle ? [(byte)value, (byte)(value >> 8)] : [(byte)(value >> 8), (byte)value];
        byte[] Number(int value) { var bytes = Long(value); if (isLittle) Array.Reverse(bytes); return bytes; }
        byte[] Entry(int tag, int type, int count, int value) => [.. Short(tag), .. Short(type), .. Number(count), .. Number(value)];
        // The table at 8; what it points to after it.
        var entries = extra == 0 ? 4 : 5;
        var after = 8 + 2 + entries * 12 + 4;
        var (gps, xmp) = (after + 5, after + 5 + 18 + Place.Length);
        return
        [
            .. isLittle ? "II"u8 : "MM"u8, .. Short(42), .. Number(8), .. Short(entries),
            .. Entry(0x0111, 4, 1, after), .. Entry(700, 1, Place.Length, xmp), .. Entry(0x8825, 4, 1, gps), .. extra == 0 ? [] : Entry(extra, 7, 8, 8), .. Entry(0x0112, 4, 1, 6), .. Number(0),
            .. "IMAGE"u8, .. Short(1), .. Entry(2, 2, Place.Length, gps + 18), .. Number(0), .. Text(Place), .. Text(Place),
        ];
    }

    public void ATiffFile()
    {
        foreach (var isLittle in new[] { true, false })
        {
            var clean = Cleaned(Tiff(isLittle), "scan.tiff");
            // Two entries are left: where the image is, and its way up.
            Check.Same(isLittle ? 2 : 0, (int)clean[8]);
            Doubtful(Tiff(isLittle, extra: 0x927C), "scan.tif");
            Doubtful(Tiff(isLittle), "photo.nef");
        }
        // Tables that lead to each other without end.
        var endless = Tiff(true);
        BinaryPrimitives.WriteInt32LittleEndian(endless.AsSpan(8 + 2 + 48), 8);
        Doubtful(endless, "x.tif");
    }

    private static byte[] Heic(string kind = "mime", int method = 0, params byte[][] more)
    {
        var exif = Text("\0\0\0\u0006Exif\0\0MM\0*GPS" + Place);
        byte[] Item(int id, string type) => Box("infe", [2, 0, 0, 0, 0, (byte)id, 0, 0], Text(type), [0]);
        byte[] Extent(int id, int from, int length) => [0, (byte)id, 0, (byte)(id == 3 ? method : 0), 0, 0, 0, 1, .. Long(from), .. Long(length)];
        byte[] Made(int data) => [.. Box("ftyp", Text("heic\0\0\0\0mif1")), .. Box("meta", [0, 0, 0, 0], Box("hdlr", [0, 0, 0, 0, 0, 0, 0, 0], Text("pict"), new byte[13]),
            Box("iinf", [0, 0, 0, 0, 0, 3], Item(1, "hvc1"), Item(2, "Exif"), Item(3, kind)),
            Box("iloc", [1, 0, 0, 0, 0x44, 0, 0, 3], Extent(1, data, 5), Extent(2, data + 5, exif.Length), Extent(3, data + 5 + exif.Length, Place.Length)))];
        var start = Made(0).Length + 8;
        return [.. Made(start), .. Box("mdat", "IMAGE"u8.ToArray(), exif, Text(Place)), .. more.SelectMany(part => part)];
    }

    public void AHeicPhoto()
    {
        var clean = Cleaned(Heic(), "IMG_1.HEIC");
        Check.That(clean.AsSpan().IndexOf("Exif\0\0MM\0*"u8) > 0, "still an Exif block, that says nothing");
        // By its content, whatever the name.
        Cleaned(Heic(), "photo");
        Doubtful(Heic("cfg!"), "a.heic");
        Doubtful(Heic(method: 2), "a.heic");
        // What some telephones add behind.
        Doubtful(Heic(more: Box("mpvd", Text(Place))), "a.heic");
        Doubtful([.. Heic(), .. Text("SEFT" + Place)], "a.heic");
        Doubtful(Text("not an image at all " + Place), "a.heic");
    }

    private static byte[] Track(string handler, int from, int length) => Box("trak", Box("tkhd", new byte[8]), Box("mdia",
        Box("hdlr", new byte[8], Text(handler), new byte[13]), Box("minf", Box("stbl", Box("stsc", [0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 2, 0, 0, 0, 1]),
            Box("stsz", new byte[4], Long(0), Long(2), Long(length - 2), Long(2)), Box("stco", [0, 0, 0, 0, 0, 0, 0, 1], Long(from))))));

    private static byte[] Film(string handler = "meta", params byte[][] inMovie)
    {
        byte[] Movie(int data) => Box("moov", [Box("mvhd", new byte[8]), Track("vide", data, 5), Track(handler, data + 5, Place.Length), .. inMovie]);
        var before = Box("ftyp", Text("qt  \0\0\0\0qt  "));
        var start = before.Length + Movie(0).Length + 8;
        return [.. before, .. Movie(start), .. Box("mdat", "IMAGE"u8.ToArray(), Text(Place)), .. Box("free", Text("old"))];
    }

    public void AFilm()
    {
        var notes = Box("udta", Box("\u00A9xyz", Text(Place)));
        // Along the film, and in the notes of the film.
        Cleaned(Film(), "a.mov");
        Cleaned(Film(inMovie: [notes, Box("meta", Text("com.apple.quicktime.location.ISO6709" + Place)), Box("uuid", Text(Place))]), "a.mp4");
        // In subtitles, which are what one wanted to say as well: the user decides.
        Doubtful(Film("text"), "drone.mp4");
        Doubtful(Film(inMovie: Box("gps ", Text(Place))), "dashcam.mp4");
        Doubtful([.. Film(), .. Box("moof", Box("traf", notes))], "a.mp4");
        Doubtful(Film()[..60], "a.mov");
        foreach (var name in new[] { "a.mkv", "a.avi", "a.MTS", "a.dng", "a.cr3", "a.jxl" }) Doubtful(Text("anything"), name);
        Doubtful([0x1A, 0x45, 0xDF, 0xA3, 1, 2], "without a name of its own");
    }

    public void SongsKeepTheirTitles()
    {
        byte[] Song(string note) => [.. Box("ftyp", Text("M4A \0\0\0\0M4A ")), .. Box("moov", Box("mvhd", new byte[8]), Track("soun", 0, 5), Box("udta", Text(note)))];
        Check.Same((null, PlaceOutcome.Nothing), PlaceInFile.Remove(Song("La Bohème"), "a.m4a"));
        Check.Same(PlaceOutcome.Removed, PlaceInFile.Remove(Song("loci" + Place), "memo.m4a").Outcome);
        foreach (var name in new[] { "a.mp3", "a.pdf", "a.txt", "a.zip" }) Check.Same((null, PlaceOutcome.Nothing), PlaceInFile.Remove(Text("GPS " + Place), name));
    }

    /// <summary>Only what draws the picture is kept: a mark that is not known could tell anything.</summary>
    public void AJpegWithMarksOfAllKinds()
    {
        static byte[] Part(byte mark, params byte[] content) => [0xFF, mark, (byte)(content.Length + 2 >> 8), (byte)(content.Length + 2), .. content];
        byte[] start = [0xFF, 0xD8], end = [0xFF, 0xD9], picture = [.. Part(0xDA, 1, 1, 0, 0, 63, 0), .. "IMAGE"u8, 0xFF, 0x00, 1, 0xFF, 0xD0, 2];
        byte[] jfif = Part(0xE0, [.. "JFIF\0"u8, 1, 2, 0, 0, 1, 0, 1, 0, 0]), adobe = Part(0xEE, [.. "Adobe"u8, 0, 100, 0, 0, 0, 0, 1]), colours = Part(0xE2, [.. "ICC_PROFILE\0"u8, 1, 1, 9, 9]);
        byte[] tables = [.. Part(0xDB, 1, 2, 3), .. Part(0xC0, 8, 0, 1, 0, 1, 1), .. Part(0xC4, 1, 2), .. Part(0xDD, 0, 4)];
        byte[] plain = [.. start, .. jfif, .. colours, .. adobe, .. tables, .. picture, .. end];
        Check.Same((null, PlaceOutcome.Nothing), PlaceInFile.Remove(plain, "a.jpg"));
        // The notes of the maker, of a program, comments, those kept for later, and one's own: whatever the number.
        foreach (var mark in Enumerable.Range(0xE0, 16).Concat(Enumerable.Range(0xF0, 14)).Concat([0xFE, 0x02, 0x4F, 0xBF, 0xC8]).Select(mark => (byte)mark))
        {
            var (clean, outcome) = PlaceInFile.Remove([.. start, .. jfif, .. colours, .. adobe, .. Part(mark, Text(Place)), .. tables, .. picture, .. end], "a.jpg");
            Check.That(outcome == PlaceOutcome.Removed && clean.AsSpan().SequenceEqual(plain), $"{mark:X}: {outcome}");
        }
        // The names of the harmless ones do not let anything else through.
        foreach (var (mark, content) in new (byte, byte[])[] { (0xE0, [.. "JFXX\0"u8, 0x10, .. Text(Place)]), (0xE0, [.. "JFIF"u8, .. Text(Place)]), (0xE2, [.. "ICC_PROFILES"u8, .. Text(Place)]), (0xE2, [.. "MPF\0"u8, .. Text(Place)]), (0xEE, [.. "Adobe"u8, 1]) })
            Check.That(PlaceInFile.Remove([.. start, .. jfif, .. colours, .. adobe, .. Part(mark, content), .. tables, .. picture, .. end], "a.jpg").Clean.AsSpan().SequenceEqual(plain), $"{mark:X}");
        // A small copy, made before the picture was cut, in the first of them; and something behind the word of Adobe.
        Check.That(PlaceInFile.Remove([.. start, .. Part(0xE0, [.. "JFIF\0"u8, 1, 2, 0, 0, 1, 0, 1, 1, 1, .. Text(Place)]), .. colours, .. Part(0xEE, [.. "Adobe"u8, 0, 100, 0, 0, 0, 0, 1, .. Text(Place)]), .. tables, .. picture, .. end, .. Text(Place)], "a.jpg").Clean.AsSpan().SequenceEqual(plain));
        // Marks without a length, where none should be, and lengths that do not hold.
        foreach (var odd in new byte[][] { [0xFF, 0x01], [0xFF, 0xD0], [0xFF, 0xD8], [0xFF, 0xE1, 0, 1], [0xFF, 0xE1, 0, 0], [0xFF, 0xE1, 0xFF, 0xFF] }) Doubtful([.. start, .. jfif, .. odd, .. Text(Place), .. tables, .. picture, .. end], "a.jpg");
        var random = new Random(3);
        for (var turn = 0; turn < 15_000; turn++)
        {
            byte[] broken = turn % 3 == 0 ? plain[..random.Next(1, plain.Length)] : [.. plain];
            for (var count = 0; count < 3; count++) broken[random.Next(broken.Length)] = (byte)random.Next(256);
            _ = PlaceInFile.Remove(broken, "a.jpg");
        }
    }

    public void AGifWithNotes()
    {
        byte[] start = [.. "GIF89a"u8, 1, 0, 1, 0, 0x80, 0, 0, 1, 1, 1, 2, 2, 2], image = [0x21, 0xF9, 4, 0, 0, 0, 0, 0, 0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2, 0x44, 1, 0];
        byte[] loop = [0x21, 0xFF, 11, .. "NETSCAPE2.0"u8, 3, 1, 0, 0, 0], comment = [0x21, 0xFE, (byte)Place.Length, .. Text(Place), 0], xmp = [0x21, 0xFF, 11, .. "XMP DataXMP"u8, (byte)Place.Length, .. Text(Place), 0];
        byte[] plain = [.. start, .. loop, .. image, 0x3B];
        Check.Same((null, PlaceOutcome.Nothing), PlaceInFile.Remove(plain, "a.gif"));
        Check.That(PlaceInFile.Remove([.. start, .. comment, .. loop, .. xmp, .. image, 0x3B, .. Text(Place)], "a.gif").Clean.AsSpan().SequenceEqual(plain));
        Doubtful([.. start, .. image], "a.gif");
    }

    public void NothingEndsTheProgram()
    {
        var random = new Random(7);
        foreach (var (whole, name) in new[] { (Tiff(true), "a.tif"), (Tiff(false), "a.tif"), (Heic(), "a.heic"), (Film(), "a.mov"), (Film("text"), "a.mov") })
        {
            for (var turn = 0; turn < 15_000; turn++)
            {
                byte[] broken = turn % 3 == 0 ? whole[..random.Next(1, whole.Length)] : [.. whole];
                for (var count = 0; count < 3; count++) broken[random.Next(broken.Length)] = turn % 2 == 0 ? (byte)random.Next(256) : (byte)0xFF;
                _ = PlaceInFile.Remove(broken, name);
            }
        }
    }

    public void NothingLeavesBeforeTheAnswer()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        var folder = Directory.CreateTempSubdirectory("wired-tests-");
        try
        {
            string Make(string name, byte[] content) { var path = Path.Combine(folder.FullName, name); File.WriteAllBytes(path, content); return path; }
            stage.Thread.IsSlow = true;
            chat.Draft = "regarde";
            chat.Attach([Make("a.heic", Heic()), Make("b.mkv", Text("film"))]);
            Check.That(chat.Files.IsReading && !chat.Send.CanExecute(null), "the message waits for the files");
            stage.Thread.Run();
            Check.That(chat.Files.All.Single().Name == "a.heic" && chat.Files.Question!.Text == "Place_One(b.mkv)");
            Check.That(!Tells(File.ReadAllBytes(chat.Files.All[0].Path)) && Tells(File.ReadAllBytes(Path.Combine(folder.FullName, "a.heic"))), "the photo of the user stays as it is");
            chat.Send.Execute(null);
            Check.Same(0, stage.Count<ChatSayCommand>());
            chat.Files.Refuse();
            Check.That(chat.Files.All.Count == 1 && chat.Send.CanExecute(null));
            // Accepted, it goes as it is, and says so until it is sent.
            chat.Attach([Path.Combine(folder.FullName, "b.mkv")]);
            stage.Thread.Run();
            chat.Files.Accept();
            Check.That(chat.Files.All[1] is { HasWarning: true } && chat.Files.All[1].Path == Path.Combine(folder.FullName, "b.mkv"));
            chat.Send.Execute(null);
            Check.Same(2, stage.Sent<ChatSayCommand>().Files!.Count);
            var copy = stage.Sent<ChatSayCommand>().Files![0];
            stage.Answer();
            Check.That(!File.Exists(copy) && File.Exists(Path.Combine(folder.FullName, "a.heic")), "the copy goes with the message");
            // Given up while it was read, it does not come back in another message.
            chat.Attach([Path.Combine(folder.FullName, "a.heic")]);
            chat.Files.Clear();
            stage.Thread.Run();
            Check.That(!chat.Files.HasAny && chat.Files.IsSettled);
        }
        finally { folder.Delete(recursive: true); }
    }

    /// <summary>"clean from to": photos and films of real devices, to be opened afterwards with other programs.</summary>
    public static void CleanFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var path in Directory.GetFiles(from))
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var file = File.ReadAllBytes(path);
            var (clean, outcome) = PlaceInFile.Remove(file, path);
            Console.WriteLine($"{Path.GetFileName(path)}: {outcome}, {file.Length} -> {clean?.Length} bytes, {watch.ElapsedMilliseconds} ms");
            if (clean is not null) File.WriteAllBytes(Path.Combine(to, Path.GetFileName(path)), clean);
        }
    }
}

internal sealed class NoticeTests
{
    private static (Stage Stage, ChatModel Chat, List<Notice> Raised, List<string> Withdrawn) Away()
    {
        var stage = new Stage();
        var (chat, raised, withdrawn) = (stage.Online(), new List<Notice>(), new List<string>());
        stage.Model.Notices.Raised += raised.Add;
        stage.Model.Notices.Withdrawn += withdrawn.Add;
        stage.Model.IsActive = false;
        return (stage, chat, raised, withdrawn);
    }

    private static ConversationMessageEvent Private(string text, int number, bool own = false) => new("c", $"m{number}", "Bob", text, own, 1_766_000_000_000 + number, false, false, true, []);

    public void OnlyWhatIsForTheUserAndTogether()
    {
        var (stage, chat, raised, withdrawn) = Away();
        using var _ = stage;
        stage.Tell(Stage.Said("bonjour à tous"));
        stage.Tell(Stage.Said("the menu"));
        stage.Thread.Advance(2);
        Check.Same(0, raised.Count);
        var nick = stage.Server.Saved.Nick;
        stage.Tell(Stage.Said($"dis, {nick.ToUpperInvariant()}: tu viens ?"));
        stage.Thread.Advance(2);
        Check.That(raised.Single() is { IsQuiet: false, HasSound: true, Title: "Notice_Mentioned(Bob)" } first && first.Place.StartsWith("Main · ", StringComparison.Ordinal));
        // Five in a second make one, which counts; soon after, it is changed without coming up again.
        for (var number = 0; number < 5; number++) stage.Tell(Private($"message {number}", number));
        stage.Thread.Advance(2);
        Check.That(raised.Count == 2 && raised[1].Text == "message 4\nNotice_Many(5)" && !raised[1].IsQuiet);
        stage.Tell(Private("encore", 6));
        stage.Thread.Advance(2);
        Check.That(raised.Count == 3 && raised[2].IsQuiet && raised[2].Key == raised[1].Key);
        stage.Thread.Advance(70);
        stage.Tell(Private("plus tard", 7));
        stage.Tell(Private("ma réponse, d'ailleurs", 8, own: true));
        stage.Thread.Advance(2);
        Check.That(raised.Count == 4 && !raised[3].IsQuiet && raised[3].Text.StartsWith("plus tard", StringComparison.Ordinal));
        // A click brings it on screen; read, it goes from the screen of Windows.
        stage.Model.Open(raised[3].Key);
        Check.That(stage.Server.Section == Section.Messages && stage.Server.Messages.Selected?.Id == "c" && withdrawn.Count == 0);
        stage.Model.IsActive = true;
        Check.Same(raised[3].Key, withdrawn.Single());
        stage.Tell(Private("devant toi", 9));
        stage.Server.Section = Section.Files;
        stage.Tell(Private("la fenêtre est là", 10));
        stage.Thread.Advance(2);
        Check.Same(4, raised.Count);
        stage.Model.Open("nonsense");
        stage.Model.Open($"{Guid.NewGuid():N}/chat/1");
        stage.Model.Open(raised[0].Target);
        Check.That(stage.Server.Section == Section.Chat && stage.Server.SelectedChat == chat);
    }

    public void TheTextIsHiddenWhenTheSettingSaysSo()
    {
        var (stage, _, raised, withdrawn) = Away();
        using var _ = stage;
        stage.Tell(Private("secret", 1));
        stage.Thread.Advance(2);
        Check.Same("secret", raised.Single().Text);
        stage.Model.Preferences = stage.Model.Preferences with { ShowsText = false, HasSound = true };
        Check.That(withdrawn.Count == 1 && stage.Store.Preferences is { ShowsText: false, Notifies: true }, "the one on screen goes at once");
        stage.Tell(Private("un autre secret", 2));
        stage.Thread.Advance(2);
        Check.That(raised[1] is { Text: "Notice_One", HasSound: true } && !raised[1].Title.Contains("secret", StringComparison.Ordinal));
        stage.Tell(Private("encore un secret", 3));
        // Turned off while it was on its way.
        stage.Model.Preferences = stage.Model.Preferences with { Notifies = false };
        stage.Thread.Advance(2);
        stage.Tell(Private("x", 4));
        stage.Thread.Advance(2);
        Check.Same(2, raised.Count);
    }

    public void WatchedWordsAreWords()
    {
        foreach (var text in new[] { "Rose", "rose !", "@Rose: oui", "la,rose", "roses puis Rose" }) Check.That(new WatchedWord("Rose").IsIn(text), text);
        foreach (var text in new[] { "roses", "arrose", "", "ro se" }) Check.That(!new WatchedWord("Rose").IsIn(text), text);
        Check.That(!new WatchedWord("a").IsIn("a b"), "one letter is in every sentence");
    }

    public void TheChoicesAreKept()
    {
        var folder = Directory.CreateTempSubdirectory("wired-tests-");
        try
        {
            var path = Path.Combine(folder.FullName, "Wired", "preferences.json");
            Check.Same(new Preferences(), new PreferenceFile(path).LoadPreferences());
            Check.That(new PreferenceFile(path).SavePreferences(new() { ShowsText = false, HasSound = true }));
            var kept = new PreferenceFile(path).LoadPreferences();
            Check.That(kept is { ShowsText: false, HasSound: true, Picture: null, KeepsChats: false, Trackers.Count: 0 });
            Check.That(new PreferenceFile(path).SavePreferences(kept with { Directories = [new(Guid.Empty, "A", "a", 4871, "zoe")], WatchedWords = [new("a", WatchColor.Red)], Smileys = [new(":x", "y")], Picture = [1, 2], ThreadOrder = ThreadOrder.Subject }));
            Check.That(new PreferenceFile(path).LoadPreferences() is { Directories: [{ Name: "A", Login: "zoe" }], WatchedWords: [{ Color: WatchColor.Red }], Smileys: [{ Emoji: "y" }], Picture.Length: 2, ThreadOrder: ThreadOrder.Subject });
            File.WriteAllText(path, "{ dam");
            Check.That(!new PreferenceFile(path).LoadPreferences().ShowsText, "in doubt, the text stays hidden");
        }
        finally { folder.Delete(recursive: true); }
    }
}
