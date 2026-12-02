using Android.App;
using Android.Content;
using Android.Provider;
using Bard.Core.Library;
using Bard.App.Resources.Strings;

namespace Bard.App.Library;

/// <summary>
/// Liest Cover-Bilder über das Storage Access Framework: Man gibt einmal einen Ordner frei
/// (Systemdialog), Android merkt sich die Freigabe auch über Neustarts hinweg.
/// </summary>
public sealed class AndroidFolderCovers : IFolderCovers
{
    private const int RequestCode = 4713;
    private const string TreeUriKey = "CoverFolderUri";
    private const string ExternalStorageAuthority = "com.android.externalstorage.documents";

    /// <summary>
    /// Dateinamen, die nach einem absichtlich abgelegten Cover klingen, werden bevorzugt.
    /// </summary>
    private static readonly string[] PreferredNames = ["cover", "folder", "front"];

    private static TaskCompletionSource<Android.Net.Uri?>? _pending;

    public string? GrantedFolderName
    {
        get
        {
            if (GetTreeUri() is not { } treeUri)
            {
                return null;
            }

            var (_, path) = SplitDocumentId(DocumentsContract.GetTreeDocumentId(treeUri)!);
            return path == "" ? AppResources.InternalStorage : path;
        }
    }

    public async Task<bool> PickFolderAsync()
    {
        var activity = Platform.CurrentActivity ?? throw new InvalidOperationException("Keine Activity für die Ordnerauswahl.");

        // Der Dialog startet direkt im Ordner "Audiobooks", falls es ihn gibt.
        var intent = new Intent(Intent.ActionOpenDocumentTree);
        intent.PutExtra(DocumentsContract.ExtraInitialUri, DocumentsContract.BuildDocumentUri(ExternalStorageAuthority, "primary:Audiobooks"));

        _pending?.TrySetResult(null);
        _pending = new TaskCompletionSource<Android.Net.Uri?>();
        await MainThread.InvokeOnMainThreadAsync(() => activity.StartActivityForResult(intent, RequestCode));
        if (await _pending.Task is not { } treeUri)
        {
            return false;
        }

        var resolver = activity.ContentResolver!;
        if (GetTreeUri() is { } oldUri && oldUri.ToString() != treeUri.ToString())
        {
            resolver.ReleasePersistableUriPermission(oldUri, ActivityFlags.GrantReadUriPermission);
        }

        resolver.TakePersistableUriPermission(treeUri, ActivityFlags.GrantReadUriPermission);
        Preferences.Set(TreeUriKey, treeUri.ToString());
        return true;
    }

    public Task<byte[]?> GetCoverThumbnailAsync(string folder, int size, CancellationToken cancellationToken = default) =>
        Task.Run<byte[]?>(
            () =>
            {
                if (GetTreeUri() is not { } treeUri
                    || FindImage(treeUri, folder.Trim('/')) is not { } imageUri)
                {
                    return null;
                }

                try
                {
                    using var bitmap = Android.App.Application.Context.ContentResolver!.LoadThumbnail(
                        imageUri, new Android.Util.Size(size, size), null);
                    using var stream = new MemoryStream();
                    bitmap.Compress(Android.Graphics.Bitmap.CompressFormat.Jpeg!, 85, stream);
                    return stream.ToArray();
                }
                catch (Java.Lang.Exception)
                {
                    // Bild nicht lesbar.
                    return null;
                }
            },
            cancellationToken);

    /// <summary>
    /// Von <see cref="MainActivity.OnActivityResult"/> aufgerufen.
    /// </summary>
    public static bool HandleResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode != RequestCode)
        {
            return false;
        }

        _pending?.TrySetResult(resultCode == Result.Ok ? data?.Data : null);
        _pending = null;
        return true;
    }

    /// <summary>
    /// Die gespeicherte Freigabe, sofern Android sie noch kennt (man kann sie in den Systemeinstellungen entziehen).
    /// </summary>
    private static Android.Net.Uri? GetTreeUri()
    {
        var stored = Preferences.Get(TreeUriKey, "");
        if (stored == "")
        {
            return null;
        }

        var granted = Android.App.Application.Context.ContentResolver!.PersistedUriPermissions
            .Any(p => p.IsReadPermission && p.Uri?.ToString() == stored);
        return granted ? Android.Net.Uri.Parse(stored) : null;
    }

    private static Android.Net.Uri? FindImage(Android.Net.Uri treeUri, string folder)
    {
        // Dokument-IDs sehen aus wie "primary:Audiobooks/Eragon 2"; der Ordner muss unterhalb der Freigabe liegen.
        var (volume, grantedPath) = SplitDocumentId(DocumentsContract.GetTreeDocumentId(treeUri)!);
        if (grantedPath != "" && folder != grantedPath && !folder.StartsWith(grantedPath + "/", StringComparison.Ordinal))
        {
            return null;
        }

        var childrenUri = DocumentsContract.BuildChildDocumentsUriUsingTree(treeUri, $"{volume}:{folder}")!;
        string[] projection =
        [
            DocumentsContract.Document.ColumnDocumentId,
            DocumentsContract.Document.ColumnDisplayName,
            DocumentsContract.Document.ColumnMimeType,
        ];

        var images = new List<(string Id, string Name)>();
        try
        {
            using var cursor = Android.App.Application.Context.ContentResolver!.Query(childrenUri, projection, null, null, null);
            while (cursor?.MoveToNext() == true)
            {
                if (cursor.GetString(2)?.StartsWith("image/", StringComparison.Ordinal) == true)
                {
                    images.Add((cursor.GetString(0)!, cursor.GetString(1) ?? ""));
                }
            }
        }
        catch (Java.Lang.Exception)
        {
            // Ordner gibt es nicht (mehr) oder er liegt auf einem anderen Speicher.
            return null;
        }

        var best = images
            .OrderByDescending(i => PreferredNames.Any(n => i.Name.Contains(n, StringComparison.OrdinalIgnoreCase)))
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .Select(i => i.Id)
            .FirstOrDefault();
        return best is null ? null : DocumentsContract.BuildDocumentUriUsingTree(treeUri, best);
    }

    private static (string Volume, string Path) SplitDocumentId(string documentId)
    {
        var colon = documentId.IndexOf(':');
        return colon < 0 ? (documentId, "") : (documentId[..colon], documentId[(colon + 1)..].Trim('/'));
    }
}
