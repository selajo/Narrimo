using Android.Content;
using AndroidX.Media3.Common;
using AndroidX.Media3.Session;
using Bard.Core.Models;
using Bard.Core.Playback;
using IPlayer = Bard.Core.Playback.IPlayer;

namespace Bard.App.Playback;

/// <summary>
/// Steuert den <see cref="PlaybackService"/> über einen Media3-MediaController.
/// Alle Aufrufe müssen vom Main-Thread kommen (Vorgabe von Media3).
/// </summary>
public sealed class AndroidPlayer : IPlayer
{
    private const int StateBuffering = 2;
    private const int StateEnded = 4;

    private readonly Context _context = Android.App.Application.Context;
    private Task<MediaController>? _connecting;
    private MediaController? _controller;
    private IReadOnlyList<Track> _queue = [];

    public PlaybackState State { get; private set; } = PlaybackState.Idle;

    public Track? CurrentTrack =>
        _controller is { } c && c.CurrentMediaItemIndex >= 0 && c.CurrentMediaItemIndex < _queue.Count
            ? _queue[c.CurrentMediaItemIndex]
            : null;

    public TimeSpan Position => _controller is { } c ? TimeSpan.FromMilliseconds(c.CurrentPosition) : TimeSpan.Zero;

    // Media3 meldet eine unbekannte Länge als C.TIME_UNSET (negativ).
    public TimeSpan? Duration => _controller is { Duration: > 0 } c ? TimeSpan.FromMilliseconds(c.Duration) : null;

    public bool HasNext => _controller?.HasNextMediaItem ?? false;

    // Kopiert die Bytes aus Java – nur beim Titelwechsel abfragen, nicht ständig.
    public byte[]? Artwork => _controller?.MediaMetadata?.ArtworkData?.ToArray();

    public event EventHandler? StateChanged;

    public event EventHandler? TrackChanged;

    public async Task PlayAsync(IReadOnlyList<Track> queue, int startIndex = 0, TimeSpan? startAt = null)
    {
        var controller = await GetControllerAsync();

        _queue = queue;
        controller.SetMediaItems(queue.Select(ToMediaItem).ToList(), startIndex, (long)(startAt?.TotalMilliseconds ?? 0));
        controller.Prepare();
        controller.Play();
    }

    private static MediaItem ToMediaItem(Track track)
    {
        var metadata = new MediaMetadata.Builder()
            .SetTitle(track.Title)!
            .SetArtist(track.Artist)!
            .SetAlbumTitle(track.Album)!;
        if (track.CoverUri is not null)
        {
            metadata.SetArtworkUri(Android.Net.Uri.Parse(track.CoverUri.AbsoluteUri));
        }

        return new MediaItem.Builder()
            .SetMediaId(track.Id)!
            .SetUri(track.StreamUri.AbsoluteUri)!
            .SetMediaMetadata(metadata.Build())!
            .Build()!;
    }

    public async Task PauseAsync() => (await GetControllerAsync()).Pause();

    public async Task ResumeAsync() => (await GetControllerAsync()).Play();

    public async Task SeekAsync(TimeSpan position) => (await GetControllerAsync()).SeekTo((long)position.TotalMilliseconds);

    public async Task SeekAsync(int trackIndex, TimeSpan position) =>
        (await GetControllerAsync()).SeekTo(trackIndex, (long)position.TotalMilliseconds);

    public async Task NextAsync() => (await GetControllerAsync()).SeekToNext();

    public async Task PreviousAsync() => (await GetControllerAsync()).SeekToPrevious();

    public async Task StopAsync() => (await GetControllerAsync()).Stop();

    public async Task SetSpeedAsync(float speed) => (await GetControllerAsync()).SetPlaybackSpeed(speed);

    private Task<MediaController> GetControllerAsync() => _connecting ??= ConnectAsync();

    private async Task<MediaController> ConnectAsync()
    {
        var token = new SessionToken(_context, new ComponentName(_context, Java.Lang.Class.FromType(typeof(PlaybackService))));
        var future = new MediaController.Builder(_context, token).BuildAsync()!;
        var controller = (MediaController)(await future.AsTask(_context))!;
        controller.AddListener(new Listener(this));
        _controller = controller;
        return controller;
    }

    private void UpdateState()
    {
        if (_controller is not { } c)
        {
            return;
        }

        var state = c.PlaybackState switch
        {
            StateEnded => PlaybackState.Ended,
            _ when c.IsPlaying => PlaybackState.Playing,
            StateBuffering => PlaybackState.Buffering,
            _ when c.MediaItemCount == 0 => PlaybackState.Idle,
            _ => PlaybackState.Paused,
        };

        if (state != State)
        {
            State = state;
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed class Listener(AndroidPlayer owner) : Java.Lang.Object, IPlayerListener
    {
        void IPlayerListener.OnIsPlayingChanged(bool isPlaying) => owner.UpdateState();

        void IPlayerListener.OnPlaybackStateChanged(int playbackState) => owner.UpdateState();

        void IPlayerListener.OnMediaItemTransition(MediaItem? mediaItem, int reason) => owner.TrackChanged?.Invoke(owner, EventArgs.Empty);

        void IPlayerListener.OnMediaMetadataChanged(MediaMetadata? mediaMetadata) => owner.TrackChanged?.Invoke(owner, EventArgs.Empty);
    }
}
