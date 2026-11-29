using Bard.Core.Models;
using Bard.Core.Playback;

namespace Bard.Core.Audiobooks;

/// <summary>
/// Speichert während ein Hörbuch läuft regelmäßig die Position – und sofort bei Pause/Ende,
/// damit beim nächsten Öffnen genau dort weitergehört werden kann.
/// </summary>
public sealed class AudiobookProgressTracker : IDisposable
{
    private readonly IPlayer _player;
    private readonly IAudiobookProgressStore _store;
    private readonly TimeSpan _interval;
    private Audiobook? _book;
    private CancellationTokenSource? _loop;

    public AudiobookProgressTracker(IPlayer player, IAudiobookProgressStore store, TimeSpan? interval = null)
    {
        _player = player;
        _store = store;
        _interval = interval ?? TimeSpan.FromSeconds(10);
        _player.StateChanged += OnStateChanged;
        _player.TrackChanged += OnTrackChanged;
    }

    public Audiobook? CurrentBook => _book;

    /// <summary>
    /// Startet das Hörbuch im zuletzt gehörten Kapitel an der gespeicherten Stelle (oder am Anfang).
    /// </summary>
    public async Task PlayAsync(Audiobook book)
    {
        if (book.Tracks.Count == 0)
        {
            return;
        }

        await StopTrackingAsync();

        var saved = await _store.GetAsync(book.Id);
        var index = saved is null ? -1 : book.IndexOfTrack(saved.TrackId);

        // Ein gemischtes oder endlos wiederholtes Hörbuch ergibt keinen Sinn.
        await _player.SetShuffleAsync(false);
        await _player.SetRepeatModeAsync(RepeatMode.Off);

        _book = book;
        if (index >= 0)
        {
            await _player.PlayAsync(book.Tracks, index, saved!.Position);
        }
        else
        {
            await _player.PlayAsync(book.Tracks);
        }

        StartLoop();
    }

    /// <summary>
    /// Das Hörbuch ist schon geladen (z. B. nach einem App-Neustart wiederhergestellt): nur wieder mitschreiben.
    /// </summary>
    public void ResumeTracking(Audiobook book)
    {
        _book = book;
        StartLoop();
    }

    public Task SaveNowAsync()
    {
        if (_book is not { } book || _player.CurrentTrack is not { } track || book.IndexOfTrack(track.Id) < 0)
        {
            return Task.CompletedTask;
        }

        return _store.SaveAsync(book.Id, track.Id, _player.Position);
    }

    /// <summary>
    /// Vor dem Abspielen von etwas anderem aufrufen: speichert die Stelle und hört auf mitzuschreiben.
    /// </summary>
    public async Task StopTrackingAsync()
    {
        await SaveNowAsync();
        _loop?.Cancel();
        _book = null;
    }

    public void Dispose()
    {
        _player.StateChanged -= OnStateChanged;
        _player.TrackChanged -= OnTrackChanged;
        _loop?.Cancel();
    }

    private void StartLoop()
    {
        _loop?.Cancel();
        _loop = new CancellationTokenSource();
        _ = SaveLoopAsync(_loop.Token);
    }

    // Läuft bewusst ohne ConfigureAwait(false) auf dem Aufrufer-Kontext (UI-Thread),
    // weil der Android-Player nur vom Main-Thread aus abgefragt werden darf.
    private async Task SaveLoopAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(_interval);
        try
        {
            while (await timer.WaitForNextTickAsync(token))
            {
                if (_player.State == PlaybackState.Playing)
                {
                    await SaveNowAsync();
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    // Beim Kapitelwechsel wird nicht gespeichert (die Position kann da noch vom alten Kapitel sein);
    // das übernimmt der nächste Timer-Tick. Hier nur aufhören, wenn etwas ganz anderes läuft – ein dazwischen
    // eingereihter Titel zählt nicht, danach geht das Hörbuch weiter (SaveNowAsync speichert so lange nichts).
    private void OnTrackChanged(object? sender, EventArgs e)
    {
        if (_book is { } book && _player.CurrentTrack is { } track && book.IndexOfTrack(track.Id) < 0
            && !_player.Queue.Any(t => book.IndexOfTrack(t.Id) >= 0))
        {
            _loop?.Cancel();
            _book = null;
        }
    }

    private async void OnStateChanged(object? sender, EventArgs e)
    {
        if (_player.State is not (PlaybackState.Paused or PlaybackState.Ended))
        {
            return;
        }

        try
        {
            await SaveNowAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Hörbuch-Fortschritt konnte nicht gespeichert werden: {ex}");
        }
    }
}
