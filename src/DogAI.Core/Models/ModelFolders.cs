using DogAI.Core.Images;
using DogAI.Core.Settings;
using DogAI.Core.Video;

namespace DogAI.Core.Models;

/// <summary>
/// Where text models live inside the models folder: <c>text\chat</c> and <c>text\search</c>, each model in a folder named
/// after its repository, beside <c>image</c>, <c>video</c> and <c>voice</c>.
/// </summary>
public static class TextModels
{
    public const string Name = "text";
    public const string Chat = "chat";
    public const string Search = "search";
    public const string Voice = "voice";

    /// <summary>The folders at the top of the models folder that hold one kind of model each.</summary>
    public static IReadOnlyList<string> Kinds { get; } = [Name, ImageFolders.Name, VideoFolders.Name, Voice];

    public static string Root(string modelsDirectory) => Path.Combine(modelsDirectory, Name);

    public static string Folder(string modelsDirectory, bool search) => Path.Combine(modelsDirectory, Name, search ? Search : Chat);

    /// <summary>The folder a download from this repository goes to. The header is not known for every download, so the name counts too.</summary>
    public static string ForRepo(string modelsDirectory, string repo, bool search)
    {
        var name = repo.Split('/')[^1];
        var safe = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        return Path.Combine(Folder(modelsDirectory, search || NamedForSearch(name)), safe);
    }

    public static bool NamedForSearch(string name) => name.Contains("embed", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// After a text model was deleted: its folder goes when nothing is left in it. Only inside the models folder, and
    /// never in a folder the owner added.
    /// </summary>
    public static void CleanAfterDelete(AppSettings settings, string modelPath)
    {
        if (settings.ModelsDirectory is not { Length: > 0 } models || Path.GetDirectoryName(modelPath) is not { Length: > 0 } folder) return;
        if (settings.ExtraModelFolders.Any(extra => EmptyFolders.IsWithin(extra, models) && EmptyFolders.IsWithin(folder, extra))) return;
        EmptyFolders.RemoveUp(folder, models);
    }
}

/// <summary>
/// Removes folders a deleted model or a canceled download left empty. A folder is only ever deleted without its
/// contents (Windows refuses one that holds anything), never a link, and never one of the standard folders.
/// </summary>
public static class EmptyFolders
{
    private static readonly HashSet<string> Standard = new(
        [.. TextModels.Kinds, TextModels.Chat, TextModels.Search, .. ImageFolders.All, .. VideoFolders.All, VideoFolders.Loras, VideoFolders.Checkpoints],
        StringComparer.OrdinalIgnoreCase);

    /// <summary>Deletes this one folder if it is empty. Says whether it went.</summary>
    public static bool Remove(string folder)
    {
        try
        {
            var info = new DirectoryInfo(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)));
            if (!info.Exists || info.Parent is null || Standard.Contains(info.Name)) return false;
            // Deleting a link takes the link away even when the folder it points to is full.
            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
            if (info.EnumerateFileSystemInfos("*", Everything).Any()) return false;
            info.Delete();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            return false;
        }
    }

    /// <summary>Deletes the folder if it is empty, then the one above it, and so on. <paramref name="root"/> itself always stays.</summary>
    public static void RemoveUp(string folder, string root)
    {
        for (var at = folder; at is not null && IsWithin(at, root) && !Same(at, root); at = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(at)))
            if (!Remove(at)) return;
    }

    /// <summary>
    /// Deletes a folder that holds no file at any depth, with the empty folders in it. A folder that cannot be read, or
    /// that has a link in it, counts as holding something, and then nothing in it is touched.
    /// </summary>
    public static bool RemoveTree(string folder)
    {
        try
        {
            var info = new DirectoryInfo(folder);
            if (!info.Exists || info.Attributes.HasFlag(FileAttributes.ReparsePoint) || Holds(info)) return false;
            foreach (var inside in info.EnumerateDirectories("*", Everything)) DeleteEmpty(inside);
            return Remove(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }

        static bool Holds(DirectoryInfo at) => at.EnumerateFileSystemInfos("*", Everything)
            .Any(x => x is not DirectoryInfo d || d.Attributes.HasFlag(FileAttributes.ReparsePoint) || Holds(d));

        static void DeleteEmpty(DirectoryInfo at)
        {
            foreach (var inside in at.EnumerateDirectories("*", Everything)) DeleteEmpty(inside);
            at.Delete();
        }
    }

    /// <summary>Hidden and system files count, and a folder that cannot be read throws instead of looking empty.</summary>
    private static readonly EnumerationOptions Everything = new() { AttributesToSkip = 0, IgnoreInaccessible = false };

    /// <summary>True when a folder is the other one or lies in it.</summary>
    public static bool IsWithin(string folder, string root)
    {
        try { return End(folder).StartsWith(End(root), StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    private static bool Same(string a, string b) => string.Equals(End(a), End(b), StringComparison.OrdinalIgnoreCase);

    private static string End(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
}
