using Android;
using Android.Content;
using Android.Provider;
using Bard.Core.Audiobooks;
using Bard.Core.Library;
using Bard.Core.Models;

namespace Bard.App.Library;

/// <summary>
/// Liest Musik und Hörbücher auf dem Gerät aus dem Android-MediaStore.
/// Ein Cover wird bewusst nicht gesetzt: Media3 liest das in der Datei eingebettete Cover selbst aus.
/// Die alte albumart-URI liefert auf neueren Android-Versionen kein Bild mehr; für Listen gibt es
/// stattdessen <see cref="GetCoverThumbnailAsync"/>.
/// </summary>
public sealed class AndroidLocalLibrary : ILocalLibrary
{
    public async Task<bool> RequestAccessAsync()
    {
        var status = await MainThread.InvokeOnMainThreadAsync(Permissions.RequestAsync<ReadAudioPermission>);
        return status == PermissionStatus.Granted;
    }

    public Task<IReadOnlyList<Track>> GetTracksAsync(CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<Track>>(
            () => Query($"{MediaStore.Audio.Media.InterfaceConsts.IsMusic} != 0", $"{MediaStore.Audio.Media.InterfaceConsts.Title} COLLATE NOCASE ASC", cancellationToken)
                .Select(f => f.Track)
                .ToList(),
            cancellationToken);

    /// <summary>
    /// Android markiert Dateien im Ordner "Audiobooks/" (und mit passenden Tags) selbst als Hörbuch.
    /// </summary>
    public Task<IReadOnlyList<Audiobook>> GetAudiobooksAsync(CancellationToken cancellationToken = default) =>
        Task.Run(
            () => AudiobookGrouper.Group(Query($"{MediaStore.Audio.Media.InterfaceConsts.IsAudiobook} != 0", null, cancellationToken)),
            cancellationToken);

    /// <summary>
    /// Android erzeugt das Vorschaubild aus dem eingebetteten Cover und speichert es selbst zwischen.
    /// </summary>
    public Task<byte[]?> GetCoverThumbnailAsync(Track track, int size, CancellationToken cancellationToken = default) =>
        Task.Run<byte[]?>(
            () =>
            {
                try
                {
                    using var bitmap = Android.App.Application.Context.ContentResolver!.LoadThumbnail(
                        Android.Net.Uri.Parse(track.StreamUri.ToString())!, new Android.Util.Size(size, size), null);
                    using var stream = new MemoryStream();
                    bitmap.Compress(Android.Graphics.Bitmap.CompressFormat.Jpeg!, 85, stream);
                    return stream.ToArray();
                }
                catch (Java.IO.IOException)
                {
                    // Kein eingebettetes Cover.
                    return null;
                }
            },
            cancellationToken);

    private static List<AudiobookFile> Query(string selection, string? sortOrder, CancellationToken cancellationToken)
    {
        string[] projection =
        [
            MediaStore.Audio.Media.InterfaceConsts.Id,
            MediaStore.Audio.Media.InterfaceConsts.RelativePath,
            MediaStore.Audio.Media.InterfaceConsts.DisplayName,
            MediaStore.Audio.Media.InterfaceConsts.Title,
            MediaStore.Audio.Media.InterfaceConsts.Artist,
            MediaStore.Audio.Media.InterfaceConsts.Album,
            MediaStore.Audio.Media.InterfaceConsts.Duration,
        ];

        var files = new List<AudiobookFile>();
        using var cursor = Android.App.Application.Context.ContentResolver!.Query(
            MediaStore.Audio.Media.ExternalContentUri!, projection, selection, null, sortOrder);

        if (cursor is null)
        {
            return files;
        }

        var idColumn = cursor.GetColumnIndexOrThrow(MediaStore.Audio.Media.InterfaceConsts.Id);
        var folderColumn = cursor.GetColumnIndexOrThrow(MediaStore.Audio.Media.InterfaceConsts.RelativePath);
        var fileNameColumn = cursor.GetColumnIndexOrThrow(MediaStore.Audio.Media.InterfaceConsts.DisplayName);
        var titleColumn = cursor.GetColumnIndexOrThrow(MediaStore.Audio.Media.InterfaceConsts.Title);
        var artistColumn = cursor.GetColumnIndexOrThrow(MediaStore.Audio.Media.InterfaceConsts.Artist);
        var albumColumn = cursor.GetColumnIndexOrThrow(MediaStore.Audio.Media.InterfaceConsts.Album);
        var durationColumn = cursor.GetColumnIndexOrThrow(MediaStore.Audio.Media.InterfaceConsts.Duration);

        while (cursor.MoveToNext())
        {
            cancellationToken.ThrowIfCancellationRequested();

            var contentUri = ContentUris.WithAppendedId(MediaStore.Audio.Media.ExternalContentUri!, cursor.GetLong(idColumn));
            var folder = cursor.GetString(folderColumn) ?? "";
            var fileName = cursor.GetString(fileNameColumn) ?? "";

            // Die ID kommt aus dem Dateipfad statt aus der MediaStore-ID, damit gespeicherter
            // Hörbuch-Fortschritt auch nach einem Neu-Scan des Geräts noch passt.
            var track = new Track(
                Id: $"local:{folder}{fileName}",
                Title: cursor.GetString(titleColumn) ?? fileName,
                Artist: cursor.GetString(artistColumn),
                Album: cursor.GetString(albumColumn),
                Duration: TimeSpan.FromMilliseconds(cursor.GetLong(durationColumn)),
                StreamUri: new Uri(contentUri.ToString()!),
                Source: TrackSource.Local,
                Folder: folder);
            files.Add(new AudiobookFile(folder, fileName, track));
        }

        return files;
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
