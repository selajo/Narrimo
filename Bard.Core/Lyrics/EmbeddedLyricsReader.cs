using System.Buffers.Binary;
using System.Text;

namespace Bard.Core.Lyrics;

/// <summary>
/// Liest den in eine Audiodatei eingebetteten Songtext:
/// MP3 (ID3v2: USLT, SYLT, TXXX "LYRICS"), FLAC und Ogg Vorbis/Opus (Vorbis-Kommentar "LYRICS"/"UNSYNCEDLYRICS")
/// sowie M4A/MP4 ("©lyr"). Steht im Text LRC mit Zeitmarken, ist er synchronisiert.
/// Gibt es mehrere Texte, gewinnt ein synchronisierter.
/// </summary>
public static class EmbeddedLyricsReader
{
    // Großzügige Grenzen, damit eine kaputte Längenangabe nicht den ganzen Speicher anfordert.
    private const int MaxTagBytes = 64 * 1024 * 1024;
    private const int MaxOggPages = 256;

    private static readonly string[] VorbisLyricsKeys = ["LYRICS", "UNSYNCEDLYRICS", "UNSYNCED LYRICS", "SYNCEDLYRICS"];

    /// <summary>
    /// <paramref name="stream"/> muss lesbar sein; für M4A auch springbar (der Text kann am Dateiende stehen).
    /// Null, wenn die Datei keinen Songtext hat oder das Format unbekannt ist.
    /// </summary>
    public static SongLyrics? Read(Stream stream)
    {
        var candidates = new List<SongLyrics>();
        try
        {
            ReadInto(stream, candidates);
        }
        catch (EndOfStreamException)
        {
            // Abgeschnittene oder kaputte Datei: nehmen, was bis dahin gefunden wurde.
        }

        return candidates.FirstOrDefault(c => c.IsSynced) ?? candidates.FirstOrDefault();
    }

    private static void ReadInto(Stream stream, List<SongLyrics> candidates)
    {
        var head = new byte[12];
        var read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        if (read < 4)
        {
            return;
        }

        if (head.AsSpan(0, 3).SequenceEqual("ID3"u8) && read >= 10)
        {
            var tagSize = SyncSafe(head.AsSpan(6, 4));
            var footer = (head[5] & 0x10) != 0 ? 10 : 0;
            // Das Tag beginnt bei Byte 10; zwei Bytes davon stecken schon in head.
            var rest = new ConcatStream(head.AsSpan(10, read - 10).ToArray(), stream);
            if (!ReadId3(rest, head, tagSize, candidates))
            {
                return;
            }

            // FLAC-Dateien haben manchmal ein ID3-Tag davor.
            var flacHead = new byte[4];
            if (TrySkip(rest, footer)
                && rest.ReadAtLeast(flacHead, 4, throwOnEndOfStream: false) == 4
                && flacHead.AsSpan().SequenceEqual("fLaC"u8))
            {
                ReadFlac(rest, candidates);
            }
        }
        else if (head.AsSpan(0, 4).SequenceEqual("fLaC"u8))
        {
            // Die ersten 12 Bytes sind schon gelesen; die FLAC-Blöcke beginnen bei Byte 4.
            ReadFlac(new ConcatStream(head.AsSpan(4, read - 4).ToArray(), stream), candidates);
        }
        else if (head.AsSpan(0, 4).SequenceEqual("OggS"u8))
        {
            ReadOgg(new ConcatStream(head.AsSpan(0, read).ToArray(), stream), candidates);
        }
        else if (read >= 8 && head.AsSpan(4, 4).SequenceEqual("ftyp"u8) && stream.CanSeek)
        {
            ReadMp4(stream, candidates);
        }
    }

    // ---------- ID3v2 ----------

    /// <summary>
    /// False, wenn das Tag nicht gelesen werden konnte (dann steht der Stream nicht hinter dem Tag).
    /// </summary>
    private static bool ReadId3(Stream stream, byte[] header, int tagSize, List<SongLyrics> candidates)
    {
        var version = header[3];
        var flags = header[5];
        if (version is < 2 or > 4 || tagSize <= 0 || tagSize > MaxTagBytes)
        {
            return false;
        }

        var tag = new byte[tagSize];
        stream.ReadExactly(tag);
        var body = tag.AsSpan();

        // Bei v2.2/v2.3 gilt die "Unsynchronisation" für das ganze Tag, bei v2.4 je Frame.
        if (version < 4 && (flags & 0x80) != 0)
        {
            body = RemoveUnsynchronisation(body);
        }

        var position = 0;
        if (version >= 3 && (flags & 0x40) != 0 && body.Length >= 4)
        {
            // Erweiterter Header: v2.3 ohne die 4 Längen-Bytes, v2.4 mit.
            position = version == 3 ? 4 + BinaryPrimitives.ReadInt32BigEndian(body) : SyncSafe(body);
        }

        var idLength = version == 2 ? 3 : 4;
        var headerLength = version == 2 ? 6 : 10;
        while (position >= 0 && position + headerLength <= body.Length)
        {
            var frameHeader = body.Slice(position, headerLength);
            if (frameHeader[0] == 0)
            {
                break; // Auffüllbytes
            }

            var id = Encoding.ASCII.GetString(frameHeader[..idLength]);
            var size = version switch
            {
                2 => (frameHeader[3] << 16) | (frameHeader[4] << 8) | frameHeader[5],
                3 => BinaryPrimitives.ReadInt32BigEndian(frameHeader[4..8]),
                _ => SyncSafe(frameHeader[4..8]),
            };

            var start = position + headerLength;
            if (size <= 0 || start + size > body.Length)
            {
                break;
            }

            var frame = body.Slice(start, size);
            position = start + size;

            if (version >= 3 && !TryUnwrapFrame(version, frameHeader[8..10], ref frame))
            {
                continue;
            }

            switch (id)
            {
                case "USLT" or "ULT":
                    AddIfFound(candidates, SongLyrics.Parse(ReadUslt(frame)));
                    break;
                case "SYLT" or "SLT":
                    AddIfFound(candidates, ReadSylt(frame));
                    break;
                case "TXXX" or "TXX":
                    if (ReadTxxx(frame) is ({ } description, var value)
                        && VorbisLyricsKeys.Contains(description.Trim(), StringComparer.OrdinalIgnoreCase))
                    {
                        AddIfFound(candidates, SongLyrics.Parse(value));
                    }

                    break;
            }
        }

        return true;
    }

    /// <summary>
    /// Entfernt Zusatzdaten vor dem eigentlichen Inhalt. False bei komprimierten oder verschlüsselten Frames.
    /// </summary>
    private static bool TryUnwrapFrame(byte version, ReadOnlySpan<byte> flags, ref Span<byte> frame)
    {
        var format = flags[1];
        if (version == 3)
        {
            if ((format & 0xC0) != 0)
            {
                return false; // komprimiert oder verschlüsselt
            }

            return SkipFrameBytes(ref frame, (format & 0x20) != 0 ? 1 : 0);
        }

        if ((format & 0x0C) != 0)
        {
            return false;
        }

        var skip = ((format & 0x40) != 0 ? 1 : 0) + ((format & 0x01) != 0 ? 4 : 0);
        if (!SkipFrameBytes(ref frame, skip))
        {
            return false;
        }

        if ((format & 0x02) != 0)
        {
            frame = RemoveUnsynchronisation(frame);
        }

        return true;
    }

    private static bool SkipFrameBytes(ref Span<byte> frame, int count)
    {
        if (frame.Length < count)
        {
            return false;
        }

        frame = frame[count..];
        return true;
    }

    /// <summary>
    /// Kodierung (1) · Sprache (3) · Beschreibung (mit Ende-Zeichen) · Text.
    /// </summary>
    private static string? ReadUslt(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 4)
        {
            return null;
        }

        var encoding = frame[0];
        var rest = frame[4..];
        ReadTerminated(ref rest, encoding);
        return Decode(rest, encoding);
    }

    /// <summary>
    /// Kodierung (1) · Beschreibung (mit Ende-Zeichen) · Wert.
    /// </summary>
    private static (string? Description, string Value) ReadTxxx(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 1)
        {
            return (null, "");
        }

        var encoding = frame[0];
        var rest = frame[1..];
        var description = ReadTerminated(ref rest, encoding);
        return (description, Decode(rest, encoding));
    }

    /// <summary>
    /// Kodierung (1) · Sprache (3) · Zeitformat (1, 2 = Millisekunden) · Inhaltstyp (1) · Beschreibung,
    /// danach beliebig oft: Text (mit Ende-Zeichen) · Zeit (4 Bytes).
    /// </summary>
    private static SongLyrics? ReadSylt(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 6 || frame[4] != 2)
        {
            return null; // Zeit in MPEG-Frames statt Millisekunden kommt praktisch nicht vor.
        }

        var encoding = frame[0];
        var rest = frame[6..];
        ReadTerminated(ref rest, encoding);

        var lines = new List<LyricsLine>();
        while (rest.Length > 4)
        {
            var text = ReadTerminated(ref rest, encoding);
            if (rest.Length < 4)
            {
                break;
            }

            var milliseconds = BinaryPrimitives.ReadUInt32BigEndian(rest);
            rest = rest[4..];
            // Manche Programme beginnen jede Zeile mit einem Zeilenumbruch.
            lines.Add(new LyricsLine(TimeSpan.FromMilliseconds(milliseconds), text.Trim('\r', '\n', ' ')));
        }

        return lines.Count == 0 ? null : new SongLyrics(lines.OrderBy(l => l.Start).ToList());
    }

    /// <summary>
    /// Liest einen Text bis zum Ende-Zeichen (1 Null-Byte bzw. 2 bei UTF-16) und kürzt <paramref name="data"/> dahinter.
    /// </summary>
    private static string ReadTerminated(ref ReadOnlySpan<byte> data, byte encoding)
    {
        var wide = encoding is 1 or 2;
        var end = -1;
        if (wide)
        {
            for (var i = 0; i + 1 < data.Length; i += 2)
            {
                if (data[i] == 0 && data[i + 1] == 0)
                {
                    end = i;
                    break;
                }
            }
        }
        else
        {
            end = data.IndexOf((byte)0);
        }

        if (end < 0)
        {
            var all = Decode(data, encoding);
            data = [];
            return all;
        }

        var text = Decode(data[..end], encoding);
        data = data[(end + (wide ? 2 : 1))..];
        return text;
    }

    private static string Decode(ReadOnlySpan<byte> data, byte encoding)
    {
        var text = encoding switch
        {
            0 => Encoding.Latin1.GetString(data),
            1 when data.Length >= 2 && data[0] == 0xFE && data[1] == 0xFF => Encoding.BigEndianUnicode.GetString(data[2..]),
            1 when data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE => Encoding.Unicode.GetString(data[2..]),
            1 => Encoding.Unicode.GetString(data),
            2 => Encoding.BigEndianUnicode.GetString(data),
            _ => Encoding.UTF8.GetString(data),
        };
        return text.TrimStart('﻿').TrimEnd('\0');
    }

    private static Span<byte> RemoveUnsynchronisation(Span<byte> data)
    {
        // 0xFF 0x00 → 0xFF
        var copy = data.ToArray();
        var length = 0;
        for (var i = 0; i < copy.Length; i++)
        {
            copy[length++] = copy[i];
            if (copy[i] == 0xFF && i + 1 < copy.Length && copy[i + 1] == 0x00)
            {
                i++;
            }
        }

        return copy.AsSpan(0, length);
    }

    private static int SyncSafe(ReadOnlySpan<byte> bytes) =>
        ((bytes[0] & 0x7F) << 21) | ((bytes[1] & 0x7F) << 14) | ((bytes[2] & 0x7F) << 7) | (bytes[3] & 0x7F);

    // ---------- FLAC ----------

    /// <summary>
    /// Metadaten-Blöcke direkt nach "fLaC": Kopf (1 Byte: letzter Block? + Typ, 3 Bytes Länge) · Inhalt. Typ 4 = Vorbis-Kommentar.
    /// </summary>
    private static void ReadFlac(Stream stream, List<SongLyrics> candidates)
    {
        var header = new byte[4];
        while (stream.ReadAtLeast(header, 4, throwOnEndOfStream: false) == 4)
        {
            var isLast = (header[0] & 0x80) != 0;
            var type = header[0] & 0x7F;
            var length = (header[1] << 16) | (header[2] << 8) | header[3];

            if (type == 4)
            {
                var block = new byte[length];
                stream.ReadExactly(block);
                ReadVorbisComment(block, candidates);
                return;
            }

            if (isLast || !TrySkip(stream, length))
            {
                return;
            }
        }
    }

    /// <summary>
    /// Länge + Hersteller · Anzahl · je Eintrag Länge + "SCHLÜSSEL=Wert" (alle Zahlen Little Endian).
    /// </summary>
    private static void ReadVorbisComment(ReadOnlySpan<byte> data, List<SongLyrics> candidates)
    {
        if (data.Length < 8)
        {
            return;
        }

        var vendorLength = BinaryPrimitives.ReadUInt32LittleEndian(data);
        if (vendorLength > data.Length - 8)
        {
            return;
        }

        var rest = data[(4 + (int)vendorLength)..];
        var count = BinaryPrimitives.ReadUInt32LittleEndian(rest);
        rest = rest[4..];

        for (var i = 0; i < count && rest.Length >= 4; i++)
        {
            var length = BinaryPrimitives.ReadUInt32LittleEndian(rest);
            if (length > rest.Length - 4)
            {
                return;
            }

            var entry = Encoding.UTF8.GetString(rest.Slice(4, (int)length));
            rest = rest[(4 + (int)length)..];

            var separator = entry.IndexOf('=');
            if (separator > 0 && VorbisLyricsKeys.Contains(entry[..separator], StringComparer.OrdinalIgnoreCase))
            {
                AddIfFound(candidates, SongLyrics.Parse(entry[(separator + 1)..]));
            }
        }
    }

    // ---------- Ogg (Vorbis, Opus) ----------

    /// <summary>
    /// Das zweite Paket des ersten Datenstroms ist der Kommentar: "\x03vorbis…" bzw. "OpusTags…".
    /// Pakete können über mehrere Seiten gehen; ein Segment mit 255 Bytes heißt "geht weiter".
    /// </summary>
    private static void ReadOgg(Stream stream, List<SongLyrics> candidates)
    {
        var header = new byte[27];
        var packet = new MemoryStream();
        var packetIndex = 0;
        uint? serial = null;

        for (var page = 0; page < MaxOggPages; page++)
        {
            if (stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) < header.Length
                || !header.AsSpan(0, 4).SequenceEqual("OggS"u8))
            {
                return;
            }

            var pageSerial = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(14, 4));
            var segments = new byte[header[26]];
            stream.ReadExactly(segments);
            var data = new byte[segments.Sum(s => (int)s)];
            stream.ReadExactly(data);

            serial ??= pageSerial;
            if (pageSerial != serial)
            {
                continue; // anderer Datenstrom in derselben Datei
            }

            var offset = 0;
            foreach (var segment in segments)
            {
                packet.Write(data, offset, segment);
                offset += segment;
                if (packet.Length > MaxTagBytes)
                {
                    return;
                }

                if (segment == 255)
                {
                    continue;
                }

                if (packetIndex == 1)
                {
                    ReadOggComment(packet.ToArray(), candidates);
                    return;
                }

                packetIndex++;
                packet.SetLength(0);
            }
        }
    }

    private static void ReadOggComment(ReadOnlySpan<byte> packet, List<SongLyrics> candidates)
    {
        if (packet.Length > 7 && packet[0] == 3 && packet[1..7].SequenceEqual("vorbis"u8))
        {
            ReadVorbisComment(packet[7..], candidates);
        }
        else if (packet.Length > 8 && packet[..8].SequenceEqual("OpusTags"u8))
        {
            ReadVorbisComment(packet[8..], candidates);
        }
    }

    // ---------- MP4 / M4A ----------

    /// <summary>
    /// Pfad moov → udta → meta → ilst → "©lyr" → data. Jede Box: Länge (4) · Typ (4) · Inhalt.
    /// </summary>
    private static void ReadMp4(Stream stream, List<SongLyrics> candidates)
    {
        if (FindBox(stream, 0, stream.Length, "moov"u8) is not { } moov
            || FindBox(stream, moov.Start, moov.End, "udta"u8) is not { } udta
            || FindBox(stream, udta.Start, udta.End, "meta"u8) is not { } meta)
        {
            return;
        }

        // "meta" ist meist eine "volle" Box mit 4 Bytes Version/Flags vor den Kind-Boxen, bei QuickTime nicht.
        stream.Position = meta.Start;
        var versionAndFlags = new byte[4];
        stream.ReadExactly(versionAndFlags);
        var metaStart = BinaryPrimitives.ReadUInt32BigEndian(versionAndFlags) == 0 ? meta.Start + 4 : meta.Start;

        if (FindBox(stream, metaStart, meta.End, "ilst"u8) is not { } ilst
            || FindBox(stream, ilst.Start, ilst.End, [0xA9, (byte)'l', (byte)'y', (byte)'r']) is not { } lyr
            || FindBox(stream, lyr.Start, lyr.End, "data"u8) is not { } data)
        {
            return;
        }

        // data: Typ (4) · Sprache (4) · UTF-8-Text
        var length = data.End - data.Start - 8;
        if (length <= 0 || length > MaxTagBytes)
        {
            return;
        }

        stream.Position = data.Start + 8;
        var text = new byte[length];
        stream.ReadExactly(text);
        AddIfFound(candidates, SongLyrics.Parse(Encoding.UTF8.GetString(text)));
    }

    /// <summary>
    /// Sucht zwischen <paramref name="start"/> und <paramref name="end"/> eine Box und gibt den Bereich ihres Inhalts zurück.
    /// </summary>
    private static (long Start, long End)? FindBox(Stream stream, long start, long end, ReadOnlySpan<byte> type)
    {
        var header = new byte[16];
        var position = start;
        while (position + 8 <= end)
        {
            stream.Position = position;
            stream.ReadExactly(header.AsSpan(0, 8));
            long size = BinaryPrimitives.ReadUInt32BigEndian(header);
            var headerLength = 8;
            if (size == 1)
            {
                stream.ReadExactly(header.AsSpan(8, 8));
                size = (long)BinaryPrimitives.ReadUInt64BigEndian(header.AsSpan(8, 8));
                headerLength = 16;
            }
            else if (size == 0)
            {
                size = end - position; // reicht bis zum Ende
            }

            if (size < headerLength || position + size > end)
            {
                return null;
            }

            if (header.AsSpan(4, 4).SequenceEqual(type))
            {
                return (position + headerLength, position + size);
            }

            position += size;
        }

        return null;
    }

    // ---------- Hilfen ----------

    private static void AddIfFound(List<SongLyrics> candidates, SongLyrics? lyrics)
    {
        if (lyrics is not null)
        {
            candidates.Add(lyrics);
        }
    }

    private static bool TrySkip(Stream stream, long count)
    {
        if (count <= 0)
        {
            return true;
        }

        if (stream.CanSeek)
        {
            if (stream.Position + count > stream.Length)
            {
                return false;
            }

            stream.Position += count;
            return true;
        }

        var buffer = new byte[8192];
        while (count > 0)
        {
            var read = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, count));
            if (read == 0)
            {
                return false;
            }

            count -= read;
        }

        return true;
    }

    /// <summary>
    /// Liest erst die schon gelesenen Bytes, dann den Rest des Streams.
    /// </summary>
    private sealed class ConcatStream(byte[] prefix, Stream inner) : Stream
    {
        private int _prefixPosition;

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_prefixPosition < prefix.Length)
            {
                var n = Math.Min(count, prefix.Length - _prefixPosition);
                Array.Copy(prefix, _prefixPosition, buffer, offset, n);
                _prefixPosition += n;
                return n;
            }

            return inner.Read(buffer, offset, count);
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
