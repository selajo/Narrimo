using Bard.Core.History;
using Bard.Core.Models;
using Bard.Core.Subsonic;
using SQLite;

namespace Bard.Core.Playlists;

/// <summary>
/// Eine vom Nutzer angelegte Playlist. Die Titel stehen in <see cref="PlaylistEntry"/>.
/// </summary>
public sealed class Playlist
{
    [PrimaryKey, AutoIncrement]
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public DateTime CreatedAtUtc { get; set; }

    public DateTime UpdatedAtUtc { get; set; }

    /// <summary>
    /// Album-Mosaik (Voreinstellung) oder aus dem Namen berechnetes Titelbild.
    /// </summary>
    public PlaylistCoverStyle CoverStyle { get; set; }

    /// <summary>
    /// Variante des Titelbilds; "Neu würfeln" zählt sie weiter.
    /// </summary>
    public int CoverVariant { get; set; }
}

/// <summary>
/// Ein Titel in einer Playlist. Titel, Künstler usw. werden mitgespeichert, damit die Playlist auch ohne
/// Server oder nach dem Löschen der Datei noch zeigt, was drin war. Zum Abspielen wird der Titel über
/// <see cref="TrackId"/> neu aufgelöst (lokale Bibliothek, Download oder Subsonic-Stream).
/// </summary>
public sealed class PlaylistEntry
{
    [PrimaryKey, AutoIncrement]
    public int Id { get; set; }

    [Indexed]
    public int PlaylistId { get; set; }

    /// <summary>
    /// Reihenfolge in der Playlist, beginnend bei 0.
    /// </summary>
    public int Position { get; set; }

    /// <summary>
    /// "local:&lt;Ordner&gt;&lt;Datei&gt;" oder "subsonic:&lt;Song-ID&gt;", wie <see cref="Track.Id"/>.
    /// </summary>
    public string TrackId { get; set; } = "";

    public string Title { get; set; } = "";

    public string? Artist { get; set; }

    public string? Album { get; set; }

    public long? DurationMs { get; set; }

    public string? Genre { get; set; }

    /// <summary>
    /// Erscheinungsjahr laut Tags.
    /// </summary>
    public int? Year { get; set; }

    /// <summary>
    /// <see cref="TrackSource.Local"/> oder <see cref="TrackSource.Subsonic"/> (auch, wenn der Titel heruntergeladen ist).
    /// </summary>
    public TrackSource Source { get; set; }

    /// <summary>
    /// Cover-ID auf dem Subsonic-Server (die Cover-Adresse selbst enthält Zugangsdaten und wird nicht gespeichert).
    /// </summary>
    public string? CoverArtId { get; set; }

    [Ignore]
    public TimeSpan? Duration => DurationMs is { } ms ? TimeSpan.FromMilliseconds(ms) : null;

    /// <summary>
    /// Bei lokalen Titeln der Pfad relativ zum Speicher, z. B. "Music/Bard/Spiritbox/Tsunami Sea/01 Fata Morgana.flac".
    /// </summary>
    [Ignore]
    public string? LocalPath => TrackId.StartsWith(LocalPrefix, StringComparison.Ordinal) ? TrackId[LocalPrefix.Length..] : null;

    /// <summary>
    /// Bei Subsonic-Titeln die Song-ID auf dem Server.
    /// </summary>
    [Ignore]
    public string? SubsonicSongId => TrackId.StartsWith(SubsonicPrefix, StringComparison.Ordinal) ? TrackId[SubsonicPrefix.Length..] : null;

    public const string LocalPrefix = "local:";
    public const string SubsonicPrefix = "subsonic:";

    /// <summary>
    /// Merkt sich einen Titel für die Playlist. Heruntergeladene Subsonic-Titel zählen als Subsonic-Titel,
    /// damit sie auch nach dem Löschen des Downloads noch (gestreamt) abspielbar sind.
    /// </summary>
    public static PlaylistEntry FromTrack(Track track) => new()
    {
        TrackId = track.Id,
        Title = track.Title,
        Artist = track.Artist,
        Album = track.Album,
        DurationMs = track.Duration is { } duration ? (long)duration.TotalMilliseconds : null,
        Genre = track.Genre,
        Year = track.Year,
        Source = track.Source == TrackSource.Downloaded || track.Id.StartsWith(SubsonicPrefix, StringComparison.Ordinal)
            ? TrackSource.Subsonic
            : track.Source,
        CoverArtId = track.CoverUri is { } cover ? SubsonicClient.CoverArtIdFrom(cover) : null,
    };

    /// <summary>
    /// Merkt sich einen Titel aus dem Wiedergabeverlauf, z. B. für die Top-Titel des Jahresrückblicks.
    /// Die Dauer kennt der Verlauf nicht; sie lässt sich nach dem Auflösen nachtragen.
    /// </summary>
    public static PlaylistEntry FromPlay(PlayRecord play) => new()
    {
        TrackId = play.TrackId,
        Title = play.Title,
        Artist = play.Artist,
        Album = play.Album,
        Genre = play.Genre,
        Year = play.Year,
        Source = play.Source == TrackSource.Downloaded || play.TrackId.StartsWith(SubsonicPrefix, StringComparison.Ordinal)
            ? TrackSource.Subsonic
            : play.Source,
        CoverArtId = play.CoverArtId,
    };
}

/// <summary>
/// Eine Playlist mit Anzahl und Gesamtdauer ihrer Titel, z. B. für die Übersicht.
/// </summary>
public sealed record PlaylistSummary(Playlist Playlist, int TrackCount, TimeSpan Duration);
