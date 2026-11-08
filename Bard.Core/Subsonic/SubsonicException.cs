namespace Bard.Core.Subsonic;

public sealed class SubsonicException(int code, string message) : Exception(message)
{
    /// <summary>
    /// Fehlercode laut Subsonic-API, z. B. 40 = falscher Benutzer/Passwort.
    /// </summary>
    public int Code { get; } = code;
}
