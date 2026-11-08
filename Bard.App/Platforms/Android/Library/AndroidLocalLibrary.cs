using Android;
using Android.Content;
using Android.Provider;
using Bard.Core.Library;
using Bard.Core.Models;

namespace Bard.App.Library;

/// <summary>
/// Liest die Musik auf dem Gerät aus dem Android-MediaStore.
/// Ein Cover wird bewusst nicht gesetzt: Media3 liest das in der Datei eingebettete Cover selbst aus.
/// Die alte albumart-URI liefert auf neueren Android-Versionen kein Bild mehr.
/// </summary>
public sealed class AndroidLocalLibrary : ILocalLibrary
{
    public async Task<bool> RequestAccessAsync()
    {
        var status = await MainThread.InvokeOnMainThreadAsync(Permissions.RequestAsync<ReadAudioPermission>);
        return status == PermissionStatus.Granted;
    }

    public Task<IReadOnlyList<Track>> GetTracksAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() => QueryTracks(cancellationToken), cancellationToken);

    private static IReadOnlyList<Track> QueryTracks(CancellationToken cancellationToken)
    {
        string[] projection =
        [
            MediaStore.Audio.Media.InterfaceConsts.Id,
            MediaStore.Audio.Media.InterfaceConsts.Title,
            MediaStore.Audio.Media.InterfaceConsts.Artist,
            MediaStore.Audio.Media.InterfaceConsts.Album,
            MediaStore.Audio.Media.InterfaceConsts.Duration,
        ];

        var tracks = new List<Track>();
        using var cursor = Android.App.Application.Context.ContentResolver!.Query(
            MediaStore.Audio.Media.ExternalContentUri!,
            projection,
            $"{MediaStore.Audio.Media.InterfaceConsts.IsMusic} != 0",
            null,
            $"{MediaStore.Audio.Media.InterfaceConsts.Title} COLLATE NOCASE ASC");

        if (cursor is null)
        {
            return tracks;
        }

        var idColumn = cursor.GetColumnIndexOrThrow(MediaStore.Audio.Media.InterfaceConsts.Id);
        var titleColumn = cursor.GetColumnIndexOrThrow(MediaStore.Audio.Media.InterfaceConsts.Title);
        var artistColumn = cursor.GetColumnIndexOrThrow(MediaStore.Audio.Media.InterfaceConsts.Artist);
        var albumColumn = cursor.GetColumnIndexOrThrow(MediaStore.Audio.Media.InterfaceConsts.Album);
        var durationColumn = cursor.GetColumnIndexOrThrow(MediaStore.Audio.Media.InterfaceConsts.Duration);

        while (cursor.MoveToNext())
        {
            cancellationToken.ThrowIfCancellationRequested();

            var id = cursor.GetLong(idColumn);
            var contentUri = ContentUris.WithAppendedId(MediaStore.Audio.Media.ExternalContentUri!, id);

            tracks.Add(new Track(
                Id: $"local:{id}",
                Title: cursor.GetString(titleColumn) ?? "Unbekannt",
                Artist: cursor.GetString(artistColumn),
                Album: cursor.GetString(albumColumn),
                Duration: TimeSpan.FromMilliseconds(cursor.GetLong(durationColumn)),
                StreamUri: new Uri(contentUri.ToString()!),
                Source: TrackSource.Local));
        }

        return tracks;
    }

    /// <summary>
    /// Ab Android 13 READ_MEDIA_AUDIO, davor READ_EXTERNAL_STORAGE.
    /// </summary>
    private sealed class ReadAudioPermission : Permissions.BasePlatformPermission
    {
        public override (string androidPermission, bool isRuntime)[] RequiredPermissions =>
            OperatingSystem.IsAndroidVersionAtLeast(33)
                ? [(Manifest.Permission.ReadMediaAudio, true)]
                : [(Manifest.Permission.ReadExternalStorage, true)];
    }
}
