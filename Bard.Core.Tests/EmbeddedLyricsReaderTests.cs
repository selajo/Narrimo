using System.Buffers.Binary;
using System.Text;
using Bard.Core.Lyrics;

namespace Bard.Core.Tests;

/// <summary>
/// Baut für jedes Format eine minimale Datei mit Tag und ein paar Audio-Bytes dahinter.
/// </summary>
public class EmbeddedLyricsReaderTests
{
    private static readonly byte[] FakeAudio = [0xFF, 0xFB, 0x90, 0x00, 1, 2, 3, 4];

    [Fact]
    public void Id3v23_Uslt_Latin1()
    {
        var file = Id3(3, Frame3("TIT2", [0, .. "Song"u8]), Frame3("USLT", Uslt(0, "Grüße\nzweite Zeile")));

        var lyrics = Read(file);

        Assert.False(lyrics!.IsSynced);
        Assert.Equal(["Grüße", "zweite Zeile"], lyrics.Lines.Select(l => l.Text));
    }

    [Fact]
    public void Id3v23_Uslt_Utf16WithBom()
    {
        var file = Id3(3, Frame3("USLT", Uslt(1, "[00:01.00]Ünïcode")));

        var lyrics = Read(file)!;

        Assert.True(lyrics.IsSynced);
        Assert.Equal("Ünïcode", Assert.Single(lyrics.Lines).Text);
    }

    [Fact]
    public void Id3v24_PrefersSyltOverPlainUslt()
    {
        var sylt = new List<byte> { 3, (byte)'e', (byte)'n', (byte)'g', 2, 1, 0 };
        foreach (var (text, ms) in new[] { ("\nErste", 1000u), ("\nZweite", 2500u) })
        {
            sylt.AddRange(Encoding.UTF8.GetBytes(text));
            sylt.Add(0);
            var time = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(time, ms);
            sylt.AddRange(time);
        }

        var file = Id3(4, Frame4("USLT", Uslt(3, "Erste\nZweite")), Frame4("SYLT", [.. sylt]));

        var lyrics = Read(file)!;

        Assert.True(lyrics.IsSynced);
        Assert.Equal(["Erste", "Zweite"], lyrics.Lines.Select(l => l.Text));
        Assert.Equal(TimeSpan.FromMilliseconds(2500), lyrics.Lines[1].Start);
    }

    [Fact]
    public void Id3v24_TxxxLyrics()
    {
        var file = Id3(4, Frame4("TXXX", [3, .. "LYRICS"u8, 0, .. "Text aus TXXX"u8]));

        Assert.Equal("Text aus TXXX", Assert.Single(Read(file)!.Lines).Text);
    }

    [Fact]
    public void Flac_VorbisComment()
    {
        var file = Flac(VorbisComment("TITLE=Song", "LYRICS=[00:03.00]Zeile"));

        var lyrics = Read(file)!;

        Assert.True(lyrics.IsSynced);
        Assert.Equal(TimeSpan.FromSeconds(3), Assert.Single(lyrics.Lines).Start);
    }

    [Fact]
    public void Flac_WithId3InFront()
    {
        var file = Id3(3, Frame3("TIT2", [0, .. "Song"u8])).SkipLast(FakeAudio.Length)
            .Concat(Flac(VorbisComment("UNSYNCEDLYRICS=Hinter ID3"))).ToArray();

        Assert.Equal("Hinter ID3", Assert.Single(Read(file)!.Lines).Text);
    }

    [Fact]
    public void Ogg_Vorbis_CommentSpanningPages()
    {
        // Ein Text länger als eine Seite, damit das Kommentar-Paket über zwei Seiten geht.
        var longLine = new string('x', 70_000);
        byte[] comment = [3, .. "vorbis"u8, .. VorbisComment($"LYRICS={longLine}"), 1];
        var file = Ogg([1, .. "vorbis"u8, 0, 0, 0, 0], comment);

        Assert.Equal(longLine, Assert.Single(Read(file)!.Lines).Text);
    }

    [Fact]
    public void Ogg_Opus()
    {
        var file = Ogg([.. "OpusHead"u8, 1, 2], [.. "OpusTags"u8, .. VorbisComment("lyrics=Opus-Text")]);

        Assert.Equal("Opus-Text", Assert.Single(Read(file)!.Lines).Text);
    }

    [Fact]
    public void Mp4_LyrAtom_AfterMediaData()
    {
        var data = Box("data", [0, 0, 0, 1, 0, 0, 0, 0, .. "[00:00.50]M4A-Zeile"u8]);
        var ilst = Box("ilst", Box("©nam", Box("data", [0, 0, 0, 1, 0, 0, 0, 0, .. "Titel"u8])), Box("©lyr", data));
        var meta = Box("meta", [0, 0, 0, 0, .. Box("hdlr", new byte[25]), .. ilst]);
        var file = Concat(Box("ftyp", "M4A \0\0\0\0"u8.ToArray()), Box("mdat", FakeAudio), Box("moov", Box("mvhd", new byte[100]), Box("udta", meta)));

        var lyrics = Read(file)!;

        Assert.True(lyrics.IsSynced);
        Assert.Equal("M4A-Zeile", Assert.Single(lyrics.Lines).Text);
    }

    [Fact]
    public void ReturnsNull_WithoutLyricsOrUnknownFormat()
    {
        Assert.Null(Read(Id3(3, Frame3("TIT2", [0, .. "Song"u8]))));
        Assert.Null(Read(FakeAudio));
        Assert.Null(Read([]));
    }

    [Fact]
    public void ToleratesTruncatedTag()
    {
        var file = Id3(3, Frame3("USLT", Uslt(0, "abc")));

        Assert.Null(Read(file[..15]));
    }

    [Fact]
    public void WorksWithoutSeeking()
    {
        var file = Flac(VorbisComment("LYRICS=Ohne Springen"));

        using var stream = new ForwardOnlyStream(file);

        Assert.Equal("Ohne Springen", Assert.Single(EmbeddedLyricsReader.Read(stream)!.Lines).Text);
    }

    private static SongLyrics? Read(byte[] file) => EmbeddedLyricsReader.Read(new MemoryStream(file));

    private static byte[] Uslt(byte encoding, string text)
    {
        var bytes = new List<byte> { encoding, (byte)'d', (byte)'e', (byte)'u' };
        switch (encoding)
        {
            case 0:
                bytes.Add(0);
                bytes.AddRange(Encoding.Latin1.GetBytes(text));
                break;
            case 1:
                bytes.AddRange([0xFF, 0xFE, 0, 0]); // leere Beschreibung mit BOM
                bytes.AddRange([0xFF, 0xFE, .. Encoding.Unicode.GetBytes(text)]);
                break;
            default:
                bytes.Add(0);
                bytes.AddRange(Encoding.UTF8.GetBytes(text));
                break;
        }

        return [.. bytes];
    }

    private static byte[] Frame3(string id, byte[] content)
    {
        var header = new byte[10];
        Encoding.ASCII.GetBytes(id).CopyTo(header, 0);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), content.Length);
        return [.. header, .. content];
    }

    private static byte[] Frame4(string id, byte[] content)
    {
        var header = new byte[10];
        Encoding.ASCII.GetBytes(id).CopyTo(header, 0);
        SyncSafe(content.Length).CopyTo(header, 4);
        return [.. header, .. content];
    }

    private static byte[] Id3(byte version, params byte[][] frames)
    {
        var body = Concat([.. frames, new byte[16]]); // mit Auffüllbytes
        return [.. "ID3"u8, version, 0, 0, .. SyncSafe(body.Length), .. body, .. FakeAudio];
    }

    private static byte[] SyncSafe(int value) =>
        [(byte)((value >> 21) & 0x7F), (byte)((value >> 14) & 0x7F), (byte)((value >> 7) & 0x7F), (byte)(value & 0x7F)];

    private static byte[] VorbisComment(params string[] entries)
    {
        var bytes = new List<byte>();
        void AddString(string s)
        {
            var data = Encoding.UTF8.GetBytes(s);
            bytes.AddRange(BitConverter.GetBytes((uint)data.Length));
            bytes.AddRange(data);
        }

        AddString("test vendor");
        bytes.AddRange(BitConverter.GetBytes((uint)entries.Length));
        foreach (var entry in entries)
        {
            AddString(entry);
        }

        return [.. bytes];
    }

    private static byte[] Flac(byte[] vorbisComment)
    {
        var streamInfo = new byte[34];
        return
        [
            .. "fLaC"u8,
            0, 0, 0, 34, .. streamInfo,
            0x84, (byte)(vorbisComment.Length >> 16), (byte)(vorbisComment.Length >> 8), (byte)vorbisComment.Length, .. vorbisComment,
            .. FakeAudio,
        ];
    }

    /// <summary>
    /// Verpackt Pakete in Ogg-Seiten mit höchstens 255 Segmenten (CRC wird beim Lesen nicht geprüft).
    /// </summary>
    private static byte[] Ogg(params byte[][] packets)
    {
        var lacing = new List<(byte Size, byte[] Data)>();
        foreach (var packet in packets)
        {
            var offset = 0;
            while (true)
            {
                var size = Math.Min(255, packet.Length - offset);
                lacing.Add(((byte)size, packet[offset..(offset + size)]));
                offset += size;
                if (size < 255)
                {
                    break;
                }
            }
        }

        var file = new List<byte>();
        for (var i = 0; i < lacing.Count; i += 255)
        {
            var page = lacing.Skip(i).Take(255).ToList();
            var header = new byte[27];
            "OggS"u8.CopyTo(header);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(14), 1234);
            header[26] = (byte)page.Count;
            file.AddRange(header);
            file.AddRange(page.Select(s => s.Size));
            file.AddRange(page.SelectMany(s => s.Data));
        }

        return [.. file];
    }

    private static byte[] Box(string type, params byte[][] children)
    {
        var content = Concat(children);
        var header = new byte[8];
        BinaryPrimitives.WriteInt32BigEndian(header, content.Length + 8);
        Encoding.Latin1.GetBytes(type).CopyTo(header, 4);
        return [.. header, .. content];
    }

    private static byte[] Concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

    private sealed class ForwardOnlyStream(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
        public override long Seek(long offset, SeekOrigin loc) => throw new NotSupportedException();
        public override long Position { get => base.Position; set => throw new NotSupportedException(); }
    }
}
