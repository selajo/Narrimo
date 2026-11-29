using Android.App;
using Android.Provider;

namespace Bard.App.Downloads;

/// <summary>
/// Lässt Android bestätigen, dass die App fremde Dateien ändern darf (Systemdialog "Narrimo erlauben, … zu ändern?") –
/// einmal für alle Dateien zusammen. Nötig für Dateien, die nicht von dieser Installation der App angelegt wurden.
/// </summary>
internal static class SystemWriteRequest
{
    private const int RequestCode = 4712;

    private static TaskCompletionSource<bool>? _pending;

    /// <summary>
    /// True, wenn die Nutzerin/der Nutzer zugestimmt hat. Android 10 kennt nur Einzelabfragen je Datei;
    /// dort wird nicht gefragt und die Dateien bleiben, wie sie sind.
    /// </summary>
    public static async Task<bool> ConfirmAsync(IList<Android.Net.Uri> uris)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(30) || uris.Count == 0)
        {
            return false;
        }

        var activity = Platform.CurrentActivity ?? throw new InvalidOperationException("Keine Activity für den Schreibdialog.");
        var sender = MediaStore.CreateWriteRequest(activity.ContentResolver!, uris).IntentSender;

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
