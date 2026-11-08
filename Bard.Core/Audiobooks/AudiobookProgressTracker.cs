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
    private string? _bookId;
    private CancellationTokenSource? _loop;

    public AudiobookProgressTracker(IPlayer player, IAudiobookProgressStore store, TimeSpan? interval = null)
    {
        _player = player;
        _store = store;
        _interval = interval ?? TimeSpan.FromSeconds(10);
        _player.StateChanged += OnStateChanged;
    }

    /// <summary>
    /// Startet das Hörbuch an der zuletzt gespeicherten Stelle (falls vorhanden).
    /// </summary>
    public async Task PlayAsync(string bookId, Track track)
    {
        var saved = await _store.GetAsync(bookId);
        var startAt = saved?.TrackId == track.Id ? saved.Position : (TimeSpan?)null;

        _bookId = bookId;
        await _player.PlayAsync(track, startAt);
        StartLoop();
    }

    public Task SaveNowAsync()
    {
        if (_bookId is null || _player.CurrentTrack is not { } track)
        {
            return Task.CompletedTask;
        }

        return _store.SaveAsync(_bookId, track.Id, _player.Position);
    }

    /// <summary>
    /// Aufrufen, wenn wieder normale Musik läuft.
    /// </summary>
    public async Task StopTrackingAsync()
    {
        await SaveNowAsync();
        _loop?.Cancel();
        _bookId = null;
    }

    public void Dispose()
    {
        _player.StateChanged -= OnStateChanged;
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
