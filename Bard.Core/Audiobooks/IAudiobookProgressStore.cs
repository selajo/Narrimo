namespace Bard.Core.Audiobooks;

public interface IAudiobookProgressStore
{
    Task<AudiobookProgress?> GetAsync(string bookId);

    Task SaveAsync(string bookId, string trackId, TimeSpan position);

    /// <summary>
    /// Zuletzt gehörte Hörbücher zuerst – für eine "Weiterhören"-Liste.
    /// </summary>
    Task<IReadOnlyList<AudiobookProgress>> GetRecentAsync(int limit = 10);
}
