using Android.Content;
using Android.Provider;
using Bard.Core.Downloads;

namespace Bard.App.Downloads;

/// <summary>
/// Schreibt Dateien über den MediaStore in den gemeinsamen Speicher. Ab Android 10 braucht
/// das keine Berechtigung, und die Dateien tauchen sofort in der lokalen Bibliothek auf.
/// </summary>
public sealed class AndroidMediaFileWriter : IMediaFileWriter
{
    private static ContentResolver Resolver => Android.App.Application.Context.ContentResolver!;

    public async Task<Uri> SaveAsync(Stream content, string folder, string fileName, string mimeType, CancellationToken cancellationToken = default)
    {
        var values = new ContentValues();
        values.Put(MediaStore.Audio.Media.InterfaceConsts.DisplayName, fileName);
        values.Put(MediaStore.Audio.Media.InterfaceConsts.MimeType, mimeType);
        values.Put(MediaStore.Audio.Media.InterfaceConsts.RelativePath, folder);
        // Solange IS_PENDING gesetzt ist, sehen andere Apps die halb geschriebene Datei nicht.
        values.Put(MediaStore.Audio.Media.InterfaceConsts.IsPending, 1);

        var collection = MediaStore.Audio.Media.GetContentUri(MediaStore.VolumeExternalPrimary)!;
        var uri = Resolver.Insert(collection, values)
            ?? throw new IOException($"Datei {folder}{fileName} konnte nicht angelegt werden.");

        try
        {
            await using (var output = Resolver.OpenOutputStream(uri)
                ?? throw new IOException($"Datei {folder}{fileName} konnte nicht geöffnet werden."))
            {
                await content.CopyToAsync(output, cancellationToken);
            }

            var done = new ContentValues();
            done.Put(MediaStore.Audio.Media.InterfaceConsts.IsPending, 0);
            Resolver.Update(uri, done, null, null);
            return new Uri(uri.ToString()!);
        }
        catch
        {
            Resolver.Delete(uri, null, null);
            throw;
        }
    }

    public bool Exists(Uri uri)
    {
        using var cursor = Resolver.Query(
            Android.Net.Uri.Parse(uri.AbsoluteUri)!,
            [MediaStore.Audio.Media.InterfaceConsts.Id],
            null,
            null,
            null);
        return cursor?.Count > 0;
    }
}
