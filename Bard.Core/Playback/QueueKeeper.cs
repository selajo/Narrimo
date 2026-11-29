using Bard.Core.Audiobooks;

namespace Bard.Core.Playback;

/// <summary>
/// Merkt sich die Warteschlange über einen Neustart der App hinweg: speichert sie nach jeder Änderung
/// (gesammelt, siehe <see cref="SaveDelay"/>) und lädt sie beim Start pausiert wieder.
/// </summary>
public sealed class QueueKeeper : IDisposable
{
    /// <summary>
    /// Beim Umsortieren oder Durchklicken kommen viele Änderungen kurz hintereinander; gespeichert wird erst, wenn Ruhe ist.
    /// </summary>
    public static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(1);

    private readonly IPlayer _player;
    private readonly ISavedQueueStore _store;
    private readonly AudiobookProgressTracker _audiobooks;
    private readonly TimeSpan _delay;
    private bool _restored;
    private bool _saveScheduled;

    public QueueKeeper(IPlayer player, ISavedQueueStore store, AudiobookProgressTracker audiobooks, TimeSpan? delay = null)
    {
        _player = player;
        _store = store;
        _audiobooks = audiobooks;
        _delay = delay ?? SaveDelay;
        _player.QueueChanged += OnChanged;
        _player.TrackChanged += OnChanged;
        _player.StateChanged += OnChanged;
    }

    /// <summary>
    /// Beim App-Start aufrufen. Lädt die gespeicherte Warteschlange, ohne abzuspielen – außer der Player hat schon
    /// etwas (die Wiedergabe lief im Hintergrund weiter). Erst danach wird gespeichert, sonst würde der noch leere
    /// Player die gespeicherte Warteschlange überschreiben.
    /// </summary>
    public async Task RestoreAsync()
    {
        try
        {
            if (await _store.LoadAsync() is { } saved
                && await _player.RestoreAsync(saved.Tracks, saved.CurrentIndex, saved.Position))
            {
                // Gespeichert ist schon die Abspielreihenfolge; Mischen würde sie wieder durcheinanderbringen.
                await _player.SetShuffleAsync(false);
                await _player.SetRepeatModeAsync(saved.RepeatMode);
                if (saved.Audiobook is { } book)
                {
                    _audiobooks.ResumeTracking(book);
                }
            }
        }
        catch (Exception ex)
        {
            // Nur ein Komfort – ohne gespeicherte Warteschlange geht es auch.
            System.Diagnostics.Debug.WriteLine($"Warteschlange konnte nicht geladen werden: {ex}");
        }
        finally
        {
            _restored = true;
        }
    }

    /// <summary>
    /// Der aktuelle Stand; null, wenn nichts geladen ist. Muss wie alle Player-Abfragen auf dem UI-Thread laufen.
    /// </summary>
    public SavedQueue? Snapshot()
    {
        var queue = _player.Queue;
        var current = _player.CurrentIndex;
        if (queue.Count == 0 || current < 0 || current >= queue.Count)
        {
            return null;
        }

        // Abspielreihenfolge: schon gespielte, der aktuelle, die kommenden. Was dabei fehlt (sollte nicht vorkommen),
        // hinten anhängen statt es zu verlieren.
        List<int> order = [.. _player.PreviousIndices, current, .. _player.UpcomingIndices];
        order = [.. order.Where(i => i >= 0 && i < queue.Count).Distinct()];
        order.AddRange(Enumerable.Range(0, queue.Count).Except(order));

        // Am Ende der Warteschlange: sonst wäre sie nach dem Laden gleich wieder zu Ende.
        var position = _player.State == PlaybackState.Ended ? TimeSpan.Zero : _player.Position;
        return new SavedQueue(
            [.. order.Select(i => queue[i])],
            order.IndexOf(current),
            position,
            _player.RepeatMode,
            _audiobooks.CurrentBook);
    }

    public async Task SaveNowAsync()
    {
        if (!_restored || Snapshot() is not { } snapshot)
        {
            return;
        }

        try
        {
            await _store.SaveAsync(snapshot);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Warteschlange konnte nicht gespeichert werden: {ex}");
        }
    }

    public void Dispose()
    {
        _player.QueueChanged -= OnChanged;
        _player.TrackChanged -= OnChanged;
        _player.StateChanged -= OnChanged;
    }

    // Läuft bewusst ohne ConfigureAwait(false) weiter, weil der Android-Player nur vom UI-Thread aus abgefragt werden darf.
    private async void OnChanged(object? sender, EventArgs e)
    {
        if (!_restored || _saveScheduled)
        {
            return;
        }

        _saveScheduled = true;
        try
        {
            await Task.Delay(_delay);
        }
        finally
        {
            _saveScheduled = false;
        }

        await SaveNowAsync();
    }
}
