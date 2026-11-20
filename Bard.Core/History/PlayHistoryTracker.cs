using Bard.Core.Models;
using Bard.Core.Playback;
using Bard.Core.Subsonic;

namespace Bard.Core.History;

/// <summary>
/// Schreibt für den Jahresrückblick mit, was gehört wird. Gemessen wird die tatsächliche Hörzeit (nur während
/// der Player spielt). Als Wiedergabe zählt ein Titel ab <see cref="MinimumListen"/> – bei sehr kurzen Titeln
/// ab der Hälfte. Wird vorher zu einem anderen Titel gewechselt, wird er als übersprungen gespeichert.
/// Gespeichert wird bei Pause, Ende und Titelwechsel; die Hörzeit eines Titels wird dabei fortgeschrieben.
/// </summary>
public sealed class PlayHistoryTracker : IDisposable
{
    public static readonly TimeSpan MinimumListen = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Kürzer angespielte Titel gelten nicht als übersprungen – z. B. beim schnellen Durchklicken der Warteschlange.
    /// </summary>
    public static readonly TimeSpan MinimumSkip = TimeSpan.FromSeconds(1);

    private readonly IPlayer _player;
    private readonly IPlayHistoryStore _store;
    private readonly Func<Track, bool> _isExcluded;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _saving = new(1, 1);
    private Session? _session;

    /// <param name="isExcluded">Titel, die nicht zählen sollen – z. B. Hörbuch-Kapitel.</param>
    public PlayHistoryTracker(IPlayer player, IPlayHistoryStore store, Func<Track, bool>? isExcluded = null, TimeProvider? time = null)
    {
        _player = player;
        _store = store;
        _isExcluded = isExcluded ?? (_ => false);
        _time = time ?? TimeProvider.System;
        _player.StateChanged += OnStateChanged;
        _player.TrackChanged += OnTrackChanged;
    }

    public static bool Counts(TimeSpan listened, TimeSpan? duration) =>
        listened >= (duration is { } d && d < 2 * MinimumListen ? d / 2 : MinimumListen);

    public void Dispose()
    {
        _player.StateChanged -= OnStateChanged;
        _player.TrackChanged -= OnTrackChanged;
    }

    // TrackChanged kommt auch, wenn sich nur Infos des Titels ändern (z. B. das Cover) – dann läuft die Messung weiter.
    private async void OnTrackChanged(object? sender, EventArgs e)
    {
        var track = _player.CurrentTrack;
        if (track?.Id == _session?.Track.Id)
        {
            return;
        }

        var finished = _session;
        _session = track is null || _isExcluded(track) ? null : new Session(track, _time.GetUtcNow().UtcDateTime);
        if (_session is not null && _player.State == PlaybackState.Playing)
        {
            _session.RunningSince = _time.GetTimestamp();
        }

        if (finished is not null)
        {
            finished.Pause(_time);
            await SaveAsync(finished, trackChanged: true);
        }
    }

    private async void OnStateChanged(object? sender, EventArgs e)
    {
        if (_session is not { } session)
        {
            return;
        }

        if (_player.State == PlaybackState.Playing)
        {
            session.RunningSince ??= _time.GetTimestamp();
            return;
        }

        session.Pause(_time);
        await SaveAsync(session, trackChanged: false);
    }

    /// <param name="trackChanged">
    /// True, wenn ein anderer Titel dran ist. Wurde der alte nur kurz angespielt, gilt er dann als übersprungen;
    /// bei einer Pause kann es dagegen noch weitergehen.
    /// </param>
    private async Task SaveAsync(Session session, bool trackChanged)
    {
        var listened = session.Listened;
        if (Counts(listened, session.Track.Duration))
        {
            session.Record.Skipped = false;
        }
        else if (trackChanged && listened >= MinimumSkip)
        {
            session.Record.Skipped = true;
        }
        else
        {
            return;
        }

        // Hintereinander speichern, damit eine Wiedergabe nicht doppelt eingefügt wird.
        await _saving.WaitAsync();
        try
        {
            session.Record.ListenedMs = (long)listened.TotalMilliseconds;
            await _store.SaveAsync(session.Record);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Wiedergabe konnte nicht gespeichert werden: {ex}");
        }
        finally
        {
            _saving.Release();
        }
    }

    private sealed class Session(Track track, DateTime startedAtUtc)
    {
        public Track Track { get; } = track;

        public PlayRecord Record { get; } = new()
        {
            TrackId = track.Id,
            Title = track.Title,
            Artist = track.Artist,
            Album = track.Album,
            AlbumArtist = track.AlbumArtist,
            Genre = track.Genre,
            Year = track.Year,
            Source = track.Source,
            StreamUri = track.StreamUri.ToString(),
            CoverArtId = track.CoverUri is { } cover ? SubsonicClient.CoverArtIdFrom(cover) : null,
            PlayedAtUtc = startedAtUtc,
        };

        public TimeSpan Listened { get; private set; }

        /// <summary>
        /// Zeitstempel, seit dem der Player diesen Titel ununterbrochen spielt; null, solange er steht.
        /// </summary>
        public long? RunningSince { get; set; }

        public void Pause(TimeProvider time)
        {
            if (RunningSince is { } since)
            {
                Listened += time.GetElapsedTime(since);
                RunningSince = null;
            }
        }
    }
}
