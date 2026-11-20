namespace Bard.Core.Tests;

/// <summary>
/// Testklassen mit SQLite-Datenbank laufen nacheinander: <c>SQLiteAsyncConnection.ResetPool()</c> im Aufräumen
/// schließt alle offenen Verbindungen – auch die einer gerade parallel laufenden anderen Testklasse.
/// </summary>
[CollectionDefinition(Name)]
public sealed class SqliteCollection
{
    public const string Name = "SQLite";
}
