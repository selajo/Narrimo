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
            MediaStore.Audio.Media.InterfaceConsts.Track,
            MediaStore.Audio.Media.InterfaceConsts.Year,
            MediaStore.Audio.Media.InterfaceConsts.Size,
        ];

        // Albumkünstler und Genre liefert der MediaStore erst ab Android 11.
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            projection = [.. projection, MediaStore.Audio.Media.InterfaceConsts.AlbumArtist, MediaStore.Audio.Media.InterfaceConsts.Genre];
        }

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
        var trackColumn = cursor.GetColumnIndexOrThrow(MediaStore.Audio.Media.InterfaceConsts.Track);
        var yearColumn = cursor.GetColumnIndexOrThrow(MediaStore.Audio.Media.InterfaceConsts.Year);
        var sizeColumn = cursor.GetColumnIndexOrThrow(MediaStore.Audio.Media.InterfaceConsts.Size);
        var albumArtistColumn = OperatingSystem.IsAndroidVersionAtLeast(30)
            ? cursor.GetColumnIndex(MediaStore.Audio.Media.InterfaceConsts.AlbumArtist)
            : -1;
        var genreColumn = OperatingSystem.IsAndroidVersionAtLeast(30)
            ? cursor.GetColumnIndex(MediaStore.Audio.Media.InterfaceConsts.Genre)
            : -1;

        while (cursor.MoveToNext())
        {
            cancellationToken.ThrowIfCancellationRequested();

            var contentUri = ContentUris.WithAppendedId(MediaStore.Audio.Media.ExternalContentUri!, cursor.GetLong(idColumn));
            var folder = cursor.GetString(folderColumn) ?? "";
            var fileName = cursor.GetString(fileNameColumn) ?? "";

            // Android speichert CD und Titelnummer zusammen: 2005 heißt CD 2, Titel 5.
            var trackValue = cursor.IsNull(trackColumn) ? 0 : cursor.GetInt(trackColumn);

            // Die ID kommt aus dem Dateipfad statt aus der MediaStore-ID, damit gespeicherter
            // Hörbuch-Fortschritt auch nach einem Neu-Scan des Geräts noch passt.
            var track = new Track(
                Id: $"local:{folder}{fileName}",
                Title: cursor.GetString(titleColumn) ?? fileName,
                Artist: Tag(cursor.GetString(artistColumn)),
                Album: Tag(cursor.GetString(albumColumn)),
                Duration: TimeSpan.FromMilliseconds(cursor.GetLong(durationColumn)),
                StreamUri: new Uri(contentUri.ToString()!),
                Source: TrackSource.Local,
                Folder: folder,
                AlbumArtist: albumArtistColumn >= 0 ? Tag(cursor.GetString(albumArtistColumn)) : null,
                TrackNumber: trackValue % 1000 > 0 ? trackValue % 1000 : null,
                DiscNumber: trackValue >= 1000 ? trackValue / 1000 : null,
                Genre: genreColumn >= 0 ? Tag(cursor.GetString(genreColumn)) : null,
                Year: !cursor.IsNull(yearColumn) && cursor.GetInt(yearColumn) is > 0 and var year ? year : null,
                SizeBytes: cursor.IsNull(sizeColumn) ? null : cursor.GetLong(sizeColumn),
                FileName: fileName);
            files.Add(new AudiobookFile(folder, fileName, track));
        }

        return files;
    }

    /// <summary>
    /// Ältere Android-Versionen tragen bei fehlendem Tag "&lt;unknown&gt;" ein.
    /// </summary>
    private static string? Tag(string? value) => string.IsNullOrWhiteSpace(value) || value == "<unknown>" ? null : value;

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
