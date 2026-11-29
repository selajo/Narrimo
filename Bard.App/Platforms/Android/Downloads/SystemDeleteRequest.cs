using Android.App;
using Android.Content;
using Android.Provider;
using Bard.App.Resources.Strings;

namespace Bard.App.Downloads;

/// <summary>
/// Lässt Android das Löschen einer fremden Datei bestätigen (Systemdialog "Narrimo erlauben, … zu löschen?").
/// Nötig für Dateien, die nicht von dieser Installation der App angelegt wurden.
/// </summary>
internal static class SystemDeleteRequest
{
    private const int RequestCode = 4711;

    private static TaskCompletionSource<bool>? _pending;

    /// <summary>
    /// True, wenn die Nutzerin/der Nutzer zugestimmt hat. Ab Android 11 löscht das System die Datei
    /// dann selbst; unter Android 10 muss der Aufrufer danach erneut löschen.
    /// </summary>
    public static async Task<bool> ConfirmAsync(Android.Net.Uri uri, Java.Lang.SecurityException error)
    {
        var activity = Platform.CurrentActivity ?? throw new InvalidOperationException("Keine Activity für den Löschdialog.");

        IntentSender sender;
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            sender = MediaStore.CreateDeleteRequest(activity.ContentResolver!, [uri]).IntentSender;
        }
        else if (error is RecoverableSecurityException recoverable)
        {
            sender = recoverable.UserAction.ActionIntent.IntentSender;
        }
        else
        {
            throw new IOException(AppResources.DeleteNotAllowedByAndroid, error);
        }

        _pending?.TrySetResult(false);
        _pending = new TaskCompletionSource<bool>();
        await MainThread.InvokeOnMainThreadAsync(() =>
            activity.StartIntentSenderForResult(sender, RequestCode, null, 0, 0, 0));
        return await _pending.Task;
    }

    /// <summary>
    /// Von <see cref="MainActivity.OnActivityResult"/> aufgerufen.
    /// </summary>
    public static bool HandleResult(int requestCode, Result resultCode)
    {
        if (requestCode != RequestCode)
        {
            return false;
        }

        _pending?.TrySetResult(resultCode == Result.Ok);
        _pending = null;
        return true;
    }
}
