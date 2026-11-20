using System.Text.Json;
using System.Text.Json.Serialization;

namespace Bard.Core.Subsonic;

public sealed record SubsonicArtist(
    [property: JsonConverter(typeof(StringOrNumberConverter))] string Id,
    string Name,
    int AlbumCount,
    string? CoverArt);

/// <summary>
/// Ein Abschnitt im Künstler-Index des Servers, z. B. "A" mit allen Künstlern unter A
/// (der Server ignoriert dabei Artikel wie "The").
/// </summary>
public sealed record SubsonicArtistIndex(string Name, IReadOnlyList<SubsonicArtist> Artists);

public sealed record SubsonicAlbum(
    [property: JsonConverter(typeof(StringOrNumberConverter))] string Id,
    string Name,
    string? Artist,
    int? Year,
    int SongCount,
    int Duration,
    string? CoverArt);

public sealed record SubsonicSong(
    [property: JsonConverter(typeof(StringOrNumberConverter))] string Id,
    string Title,
    string? Artist,
    string? Album,
    int? Track,
    int? DiscNumber,
    int? Duration,
    string? CoverArt,
    string? Suffix = null,
    string? ContentType = null,
    long? Size = null,
    string? Genre = null,
    int? Year = null);

/// <summary>
/// Navidrome liefert IDs als Text, ältere Subsonic-Server teils als Zahl.
/// </summary>
internal sealed class StringOrNumberConverter : JsonConverter<string>
{
    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.Number
            ? reader.GetInt64().ToString()
            : reader.GetString() ?? "";

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value);
}

// Antwort-Hüllen der einzelnen Endpunkte (nur das, was wir brauchen).
internal sealed record ArtistsResponse(List<ArtistIndex>? Index);

internal sealed record ArtistIndex(string? Name, List<SubsonicArtist>? Artist);

internal sealed record ArtistResponse(List<SubsonicAlbum>? Album);

internal sealed record AlbumResponse(List<SubsonicSong>? Song);

internal sealed record OpenSubsonicExtension(string? Name);

// getLyrics (klassisch): nur Text.
internal sealed record LyricsResponse(string? Value);

// getLyricsBySongId (OpenSubsonic "songLyrics"): je Sprache/Variante ein Eintrag, Zeilen mit Start in ms.
internal sealed record LyricsListResponse(List<StructuredLyrics>? StructuredLyrics);

internal sealed record StructuredLyrics(bool Synced, long? Offset, List<StructuredLyricsLine>? Line);

internal sealed record StructuredLyricsLine(long? Start, string? Value);
