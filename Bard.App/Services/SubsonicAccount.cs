using Bard.Core.Subsonic;

namespace Bard.App.Services;

/// <summary>
/// Hält die Zugangsdaten zum Subsonic-Server (Passwort in SecureStorage) und den passenden Client.
/// </summary>
public sealed class SubsonicAccount(HttpClient http)
{
	private const string ServerUrlKey = "ServerUrl";
	private const string UsernameKey = "Username";
	private const string PasswordKey = "Password";

	private SubsonicClient? _client;

	/// <summary>
	/// Null, solange kein Server eingerichtet ist.
	/// </summary>
	public async Task<SubsonicClient?> GetClientAsync()
	{
		if (_client is null && await LoadCredentialsAsync() is { } credentials)
		{
			_client = new SubsonicClient(http, credentials);
		}

		return _client;
	}

	public async Task<SubsonicCredentials?> LoadCredentialsAsync()
	{
		var serverUrl = Preferences.Get(ServerUrlKey, "");
		var username = Preferences.Get(UsernameKey, "");
		var password = await SecureStorage.GetAsync(PasswordKey) ?? "";

		return Uri.TryCreate(serverUrl, UriKind.Absolute, out var uri) && username != ""
			? new SubsonicCredentials(uri, username, password)
			: null;
	}

	/// <summary>
	/// Prüft die Zugangsdaten per Ping und speichert sie nur, wenn der Server sie akzeptiert.
	/// </summary>
	public async Task ConnectAsync(SubsonicCredentials credentials)
	{
		var client = new SubsonicClient(http, credentials);
		await client.PingAsync();

		Preferences.Set(ServerUrlKey, credentials.ServerUrl.ToString());
		Preferences.Set(UsernameKey, credentials.Username);
		await SecureStorage.SetAsync(PasswordKey, credentials.Password);
		_client = client;
	}
}
