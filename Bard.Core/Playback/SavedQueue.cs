using System.Text.Json;
using System.Text.Json.Serialization;
using Bard.Core.Models;

namespace Bard.Core.Playback;

/// <summary>
/// Die Warteschlange, wie sie beim Beenden der App aussah – in Abspielreihenfolge (bei Zufallswiedergabe also
/// schon gemischt), damit nach dem Neustart dieselben Titel als Nächstes kommen.
/// <see cref="Audiobook"/> ist gesetzt, wenn gerade ein Hörbuch lief; dann wird dessen Fortschritt weiter mitgeschrieben.
/// </summary>
public sealed record SavedQueue(
    IReadOnlyList<Track> Tracks,
    int CurrentIndex,
    TimeSpan Position,
    RepeatMode RepeatMode,
    Audiobook? Audiobook = null);

public interface ISavedQueueStore
{
    Task<SavedQueue?> LoadAsync();

    Task SaveAsync(SavedQueue queue);
}

/// <summary>
/// Hält die Warteschlange als JSON-Datei. Absichtlich nicht in bard.db: Die wandert in die Android-Sicherung,
/// eine Warteschlange von gestern braucht dort niemand.
/// </summary>
public sealed class JsonSavedQueueStore(string path) : ISavedQueueStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        // Berechnete Eigenschaften wie Audiobook.Duration nicht mitschreiben.
        IgnoreReadOnlyProperties = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly SemaphoreSlim _lock = new(1, 1);

    public async Task<SavedQueue?> LoadAsync()
    {
        await _lock.WaitAsync();
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            await using var stream = File.OpenRead(path);
            var queue = await JsonSerializer.DeserializeAsync<SavedQueue>(stream, JsonOptions);
            return queue is { Tracks.Count: > 0 } && queue.CurrentIndex >= 0 && queue.CurrentIndex < queue.Tracks.Count
                ? queue
                : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException)
        {
            // Kaputte oder veraltete Datei: dann eben ohne Warteschlange starten.
            return null;
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task SaveAsync(SavedQueue queue)
    {
        await _lock.WaitAsync();
        try
        {
            // Erst daneben schreiben und dann ersetzen, damit ein Abbruch mittendrin nicht die alte Datei zerstört.
            var temp = path + ".tmp";
            await using (var stream = File.Create(temp))
            {
                await JsonSerializer.SerializeAsync(stream, queue, JsonOptions);
            }

            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            _lock.Release();
        }
    }
}
