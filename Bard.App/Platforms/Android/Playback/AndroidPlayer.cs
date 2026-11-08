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

    public PlaybackState State { get; private set; } = PlaybackState.Idle;

    public Track? CurrentTrack { get; private set; }

    public TimeSpan Position => _controller is { } c ? TimeSpan.FromMilliseconds(c.CurrentPosition) : TimeSpan.Zero;

    public event EventHandler? StateChanged;

    public async Task PlayAsync(Track track, TimeSpan? startAt = null)
    {
        var controller = await GetControllerAsync();

        var metadata = new MediaMetadata.Builder()
            .SetTitle(track.Title)!
            .SetArtist(track.Artist)!
            .SetAlbumTitle(track.Album)!;
        if (track.CoverUri is not null)
        {
            metadata.SetArtworkUri(Android.Net.Uri.Parse(track.CoverUri.AbsoluteUri));
        }

        var item = new MediaItem.Builder()
            .SetMediaId(track.Id)!
            .SetUri(track.StreamUri.AbsoluteUri)!
            .SetMediaMetadata(metadata.Build())!
            .Build();

        CurrentTrack = track;
        controller.SetMediaItem(item, (long)(startAt?.TotalMilliseconds ?? 0));
        controller.Prepare();
        controller.Play();
    }

    public async Task PauseAsync() => (await GetControllerAsync()).Pause();

    public async Task ResumeAsync() => (await GetControllerAsync()).Play();

    public async Task SeekAsync(TimeSpan position) => (await GetControllerAsync()).SeekTo((long)position.TotalMilliseconds);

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
        public void OnIsPlayingChanged(bool isPlaying) => owner.UpdateState();

        public void OnPlaybackStateChanged(int playbackState) => owner.UpdateState();
    }
}
