using TagLib;

namespace Bard.Core.Downloads;

/// <summary>
/// Ein Bild mit seinem Format, z. B. ein Album-Cover vom Server.
/// </summary>
public sealed record CoverImage(byte[] Data, string MimeType)
{
    /// <summary>
    /// "image/jpeg" oder "image/png" anhand der ersten Bytes, sonst null. Nur diese beiden Formate
    /// zeigen Player als eingebettetes Cover an (z. B. Media3 bei M4A).
    /// </summary>
    public static string? EmbeddableMimeType(ReadOnlySpan<byte> data) => data switch
    {
        [0xFF, 0xD8, 0xFF, ..] => "image/jpeg",
        [0x89, (byte)'P', (byte)'N', (byte)'G', ..] => "image/png",
        _ => null,
    };
}

/// <summary>
/// Wandelt ein Bild in JPEG um. Manche Server (z. B. Navidrome) schicken verkleinerte Cover als WebP,
/// das Player in eingebetteten Covern nicht anzeigen.
/// </summary>
public interface IImageConverter
{
    /// <returns>null, wenn sich das Bild nicht lesen lässt.</returns>
    byte[]? ToJpeg(byte[] image);

    /// <summary>
    /// Macht aus einem selbst gewählten Bild (z. B. einem Handyfoto) ein Cover zum Einbetten: höchstens
    /// <paramref name="maxSize"/> Pixel Kantenlänge, aufrecht gedreht, als JPEG oder PNG.
    /// Ohne eigene Umsetzung wird nur umgewandelt, nicht verkleinert.
    /// </summary>
    /// <returns>null, wenn sich das Bild nicht lesen lässt.</returns>
    CoverImage? ToCover(byte[] image, int maxSize) =>
        CoverImage.EmbeddableMimeType(image) is { } mimeType ? new CoverImage(image, mimeType)
        : ToJpeg(image) is { } jpeg ? new CoverImage(jpeg, "image/jpeg")
        : null;
}

/// <summary>
/// Bettet ein Cover in eine Audiodatei ein (MP3, M4A, FLAC, OGG …). Nur dann zeigen es die Bibliothek,
/// die Player-Benachrichtigung und andere Apps an – ein Bild neben der Datei lesen sie nicht.
/// Das Format wird am Inhalt erkannt, weil Server teils eine falsche Endung melden (z. B. "flac" für eine M4A-Datei).
/// </summary>
public static class CoverEmbedder
{
    /// <summary>
    /// True, wenn ein Cover als JPEG oder PNG eingebettet ist. Andere Formate zählen nicht, weil Player sie nicht anzeigen.
    /// </summary>
    public static bool HasCover(Stream audio)
    {
        using var file = Open(audio);
        return HasEmbeddableCover(file);
    }

    /// <summary>
    /// Schreibt das Cover (JPEG oder PNG) in <paramref name="audio"/> (muss les-, schreib- und suchbar sein)
    /// und ersetzt dabei Bilder in Formaten, die Player nicht anzeigen.
    /// </summary>
    /// <param name="replace">Auch ein vorhandenes Cover ersetzen, z. B. wenn man selbst ein anderes ausgesucht hat.</param>
    /// <returns>False, wenn die Datei schon ein Cover hat (und <paramref name="replace"/> nicht gesetzt ist).</returns>
    /// <exception cref="UnsupportedFormatException">Format nicht unterstützt.</exception>
    /// <exception cref="CorruptFileException">Datei lässt sich nicht lesen.</exception>
    public static bool Embed(Stream audio, CoverImage cover, bool replace = false)
    {
        using var file = Open(audio);
        if (!replace && HasEmbeddableCover(file))
        {
            return false;
        }

        file.Tag.Pictures =
        [
            new Picture(new ByteVector(cover.Data)) { Type = PictureType.FrontCover, MimeType = cover.MimeType },
        ];
        file.Save();
        return true;
    }

    private static bool HasEmbeddableCover(TagLib.File file) =>
        file.Tag.Pictures.Any(p => CoverImage.EmbeddableMimeType(p.Data.Data) is not null);

    private static TagLib.File Open(Stream audio) =>
        TagLib.File.Create(new StreamAbstraction("audio", audio), DetectMimeType(audio), ReadStyle.None);

    /// <summary>
    /// Erkennt das Format an den ersten Bytes, in der Schreibweise von TagLib ("taglib/&lt;endung&gt;").
    /// </summary>
    private static string DetectMimeType(Stream audio)
    {
        var header = ReadAt(audio, 0);

        // Ein ID3-Tag kann vor MP3 und FLAC stehen. Entscheidend ist, was danach kommt: Würde TagLib eine
        // andere Datei (z. B. M4A mit vorangestelltem Tag) als MP3 behandeln, wäre sie danach unlesbar.
        if (header is [(byte)'I', (byte)'D', (byte)'3', _, _, _, var s1, var s2, var s3, var s4, ..])
        {
            var tagSize = 10 + ((s1 & 0x7F) << 21 | (s2 & 0x7F) << 14 | (s3 & 0x7F) << 7 | (s4 & 0x7F));
            return ReadAt(audio, tagSize) switch
            {
                [(byte)'f', (byte)'L', (byte)'a', (byte)'C', ..] => "taglib/flac",
                [0xFF, var second, ..] when (second & 0xE0) == 0xE0 => "taglib/mp3",
                _ => throw new UnsupportedFormatException("Unbekanntes Audioformat hinter ID3-Tag."),
            };
        }

        return header switch
        {
            [_, _, _, _, (byte)'f', (byte)'t', (byte)'y', (byte)'p', ..] => "taglib/m4a",
            [(byte)'f', (byte)'L', (byte)'a', (byte)'C', ..] => "taglib/flac",
            [(byte)'O', (byte)'g', (byte)'g', (byte)'S', ..] => "taglib/ogg",
            [(byte)'R', (byte)'I', (byte)'F', (byte)'F', ..] => "taglib/wav",
            [0xFF, var second, ..] when (second & 0xE0) == 0xE0 => "taglib/mp3",
            _ => throw new UnsupportedFormatException("Unbekanntes Audioformat."),
        };
    }

    /// <summary>
    /// Liest 12 Bytes ab <paramref name="offset"/> und setzt den Stream danach auf den Anfang zurück.
    /// </summary>
    private static byte[] ReadAt(Stream audio, long offset)
    {
        var bytes = new byte[12];
        audio.Position = offset;
        var read = audio.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        audio.Position = 0;
        return bytes[..read];
    }

    /// <summary>
    /// Lässt TagLib auf einem Stream arbeiten; schließen muss ihn der Aufrufer.
    /// </summary>
    private sealed class StreamAbstraction(string name, Stream stream) : TagLib.File.IFileAbstraction
    {
        public string Name => name;

        public Stream ReadStream => stream;

        public Stream WriteStream => stream;

        public void CloseStream(Stream stream)
        {
        }
    }
}
