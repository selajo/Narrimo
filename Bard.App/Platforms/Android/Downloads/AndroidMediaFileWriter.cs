using Android.Content;
using Android.Provider;
using Bard.Core.Downloads;
using Bard.App.Resources.Strings;
using Microsoft.Win32.SafeHandles;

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

    /// <summary>
    /// Über einen Dateideskriptor, weil nur der suchbar ist. Solange der Stream offen ist, steht die Datei auf
    /// IS_PENDING; erst beim Schließen liest Android sie neu ein – sonst erwischt es sie mitten im Schreiben
    /// und speichert z. B. keine Dauer.
    /// IS_PENDING wird vor dem Öffnen gesetzt: Android benennt die Datei dabei um (".pending-…"), und ein
    /// vorher geöffneter Deskriptor fände sie danach nicht mehr (FileNotFoundException beim ersten Lesen).
    /// Das geht nur bei eigenen Dateien; fremde (andere Apps, frühere Installation) dürfte die App im
    /// Zustand "pending" gar nicht öffnen. Die liest Android nach dem Schließen ohne diesen Schutz neu ein.
    /// </summary>
    public Stream OpenReadWrite(Uri uri)
    {
        var androidUri = Android.Net.Uri.Parse(uri.AbsoluteUri)!;
        var pending = IsOwnFile(androidUri) && TrySetPending(androidUri, true);
        Android.OS.ParcelFileDescriptor descriptor;
        try
        {
            descriptor = Resolver.OpenFileDescriptor(androidUri, "rw")
                ?? throw new IOException(string.Format(AppResources.FileOpenFailed, uri));
        }
        catch (Java.Lang.SecurityException ex)
        {
            // Datei aus einer früheren Installation: erst nach RequestWriteAccessAsync änderbar.
            Release();
            throw new UnauthorizedAccessException(ex.Message, ex);
        }
        catch
        {
            Release();
            throw;
        }

        void Release()
        {
            if (pending)
            {
                TrySetPending(androidUri, false);
            }
        }

        return new PendingFileStream(
            new SafeFileHandle(descriptor.DetachFd(), ownsHandle: true),
            () =>
            {
                if (pending)
                {
                    TrySetPending(androidUri, false);
                }
            });
    }

    public Stream OpenRead(Uri uri)
    {
        var descriptor = Resolver.OpenFileDescriptor(Android.Net.Uri.Parse(uri.AbsoluteUri)!, "r")
            ?? throw new IOException(string.Format(AppResources.FileOpenFailed, uri));
        return new FileStream(new SafeFileHandle(descriptor.DetachFd(), ownsHandle: true), FileAccess.Read);
    }

    public Task<bool> RequestWriteAccessAsync(IReadOnlyList<Uri> uris) =>
        SystemWriteRequest.ConfirmAsync([.. uris.Select(u => Android.Net.Uri.Parse(u.AbsoluteUri)!)]);

    /// <summary>
    /// True, wenn diese Installation der App die Datei angelegt hat.
    /// </summary>
    private static bool IsOwnFile(Android.Net.Uri uri)
    {
        try
        {
            using var cursor = Resolver.Query(uri, [MediaStore.IMediaColumns.OwnerPackageName], null, null, null);
            return cursor?.MoveToFirst() == true
                && cursor.GetString(0) == Android.App.Application.Context.PackageName;
        }
        catch (Java.Lang.Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// IS_PENDING darf nicht jede App setzen (z. B. bei fremden Dateien trotz Schreib-Erlaubnis);
    /// dann liest Android die Datei eben ohne diesen Schutz neu ein.
    /// </summary>
    private static bool TrySetPending(Android.Net.Uri uri, bool pending)
    {
        try
        {
            var values = new ContentValues();
            values.Put(MediaStore.Audio.Media.InterfaceConsts.IsPending, pending ? 1 : 0);
            return Resolver.Update(uri, values, null, null) > 0;
        }
        catch (Java.Lang.Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Gibt die Datei nach dem Schließen wieder frei.
    /// </summary>
    private sealed class PendingFileStream(SafeFileHandle handle, Action release) : FileStream(handle, FileAccess.ReadWrite)
    {
        private bool _released;

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!_released)
            {
                _released = true;
                release();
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
