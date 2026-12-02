namespace Bard.App.Services;

/// <summary>
/// Geht an die Bibliothek, wenn Downloads dazugekommen oder gelöscht worden sind (DownloadManager.FilesChanged),
/// damit sie die Titel neu aus dem MediaStore lädt. Über den WeakReferenceMessenger, damit der Singleton
/// DownloadManager keine (transienten) ViewModels festhält.
/// </summary>
public sealed record LocalFilesChanged;
