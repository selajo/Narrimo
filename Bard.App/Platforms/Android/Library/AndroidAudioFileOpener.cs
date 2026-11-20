using Bard.Core.Lyrics;
using Microsoft.Win32.SafeHandles;

namespace Bard.App.Library;

/// <summary>
/// Öffnet eine Datei aus dem MediaStore (content://…) als springbaren Stream – M4A hat die Tags oft am Dateiende.
/// </summary>
public sealed class AndroidAudioFileOpener : IAudioFileOpener
{
    public Stream? Open(Uri uri)
    {
        try
        {
            using var descriptor = Android.App.Application.Context.ContentResolver!
                .OpenFileDescriptor(Android.Net.Uri.Parse(uri.AbsoluteUri)!, "r");
            if (descriptor is null)
            {
                return null;
            }

            // Den Datei-Deskriptor an .NET übergeben; der FileStream schließt ihn danach selbst.
            return new FileStream(new SafeFileHandle(descriptor.DetachFd(), ownsHandle: true), FileAccess.Read);
        }
        catch (Java.IO.FileNotFoundException)
        {
            return null; // inzwischen gelöscht
        }
        catch (Java.Lang.SecurityException)
        {
            return null; // keine Leseberechtigung (mehr)
        }
    }
}
