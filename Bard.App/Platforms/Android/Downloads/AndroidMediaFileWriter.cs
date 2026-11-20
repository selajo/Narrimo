using Android.Content;
using Android.Provider;
using Bard.Core.Downloads;
using Bard.App.Resources.Strings;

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
            ?? throw new IOException(string.Format(AppResources.FileCreateFailed, folder + fileName));

        try
        {
            await using (var output = Resolver.OpenOutputStream(uri)
                ?? throw new IOException(string.Format(AppResources.FileOpenFailed, folder + fileName)))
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

    /// <summary>
    /// Eigene Dateien löscht die App direkt. Bei fremden Dateien (andere Apps, frühere Installation)
    /// fragt Android per Systemdialog nach; lehnt man ab, wirft das eine OperationCanceledException.
    /// </summary>
    public async Task DeleteAsync(Uri uri)
    {
        var androidUri = Android.Net.Uri.Parse(uri.AbsoluteUri)!;
        try
        {
            Resolver.Delete(androidUri, null, null);
        }
        catch (Java.Lang.SecurityException ex)
        {
            if (!await SystemDeleteRequest.ConfirmAsync(androidUri, ex))
            {
                throw new OperationCanceledException("Löschen wurde nicht erlaubt.");
            }

            // Ab Android 11 hat das System schon gelöscht; unter Android 10 ist es jetzt erlaubt.
            if (!OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                Resolver.Delete(androidUri, null, null);
            }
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
