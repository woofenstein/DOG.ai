using System.Text.Json.Nodes;
using DogAI.Core.Images;
using DogAI.Core.Models;
using DogAI.Core.Settings;

namespace DogAI.Engine;

/// <summary>
/// Puts the text models of an earlier DOG.ai, which lay at the top of the models folder, into <c>text\chat</c> and
/// <c>text\search</c> (once), and makes the saved paths follow (at every start).
/// </summary>
public static class TextModelFolders
{
    /// <param name="Moved">Model folders and loose models that were moved.</param>
    /// <param name="Stayed">Those that could not be; they work where they are.</param>
    /// <param name="Removed">Empty folders that went.</param>
    public sealed record Result(int Moved, int Stayed, int Removed);

    /// <summary>
    /// Moves what is at the top of the models folder and removes the empty folders there. Does nothing once the
    /// <c>text</c> folder exists. Everything is renamed on its own drive, never copied. Null when there was nothing to do.
    /// </summary>
    public static Result? Tidy(string? models, IReadOnlyList<string> extraFolders)
    {
        if (string.IsNullOrWhiteSpace(models) || !Directory.Exists(models) || Directory.Exists(TextModels.Root(models))) return null;
        int moved = 0, stayed = 0, removed = 0;

        foreach (var folder in Directory.GetDirectories(models))
        {
            if (!IsOurs(folder, extraFolders)) continue;
            if (EmptyFolders.RemoveTree(folder)) { removed++; continue; }
            if (KindOf(folder) is not { } search) continue;
            if (Move([(folder, Path.Combine(TextModels.Folder(models, search), Path.GetFileName(folder)))])) moved++;
            else stayed++;
        }

        // Loose models, each with all its parts. A projector goes along once every model it belongs to has moved.
        var loose = ModelLibrary.Scan(models)
            .Where(m => string.Equals(Path.GetDirectoryName(m.Path), Path.TrimEndingDirectorySeparator(models), StringComparison.OrdinalIgnoreCase))
            .Select(m => (Model: m, Search: IsSearch(m.Path), Projectors: ModelProjector.Belonging(m.Path).Select(p => p.Path).ToList()))
            .ToList();
        var left = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (model, search, projectors) in loose)
        {
            var folder = TextModels.Folder(models, search);
            if (Move([.. model.Parts.Select(p => (p, Path.Combine(folder, Path.GetFileName(p))))])) moved++;
            else
            {
                stayed++;
                left.UnionWith(projectors);
            }
        }
        foreach (var projector in loose.SelectMany(l => l.Projectors).Distinct(StringComparer.OrdinalIgnoreCase).Where(p => !left.Contains(p)))
            Move([(projector, Path.Combine(TextModels.Folder(models, search: false), Path.GetFileName(projector)))]);

        var images = Path.Combine(models, ImageFolders.Name);
        foreach (var kind in PictureKinds.Known.Select(k => k.Folder).Append(AnimaFiles.Folder).Concat(CheckpointFamilies.All.Select(f => f.Folder)))
            if (EmptyFolders.Remove(Path.Combine(images, kind))) removed++;

        Directory.CreateDirectory(TextModels.Folder(models, search: false));
        Directory.CreateDirectory(TextModels.Folder(models, search: true));
        return new Result(moved, stayed, removed);
    }

    /// <summary>
    /// Where a saved path under the models folder is now: null while it is still right, or when nothing is in the new
    /// place either. Worked out from the disk, so a start that was cut short and a backup from before are put right too.
    /// </summary>
    public static string? Moved(string? models, string? saved)
    {
        if (string.IsNullOrWhiteSpace(models) || string.IsNullOrWhiteSpace(saved)) return null;
        try
        {
            if (!EmptyFolders.IsWithin(saved, models)) return null;
            var inside = Path.GetRelativePath(models, saved);
            if (inside == "." || TextModels.Kinds.Contains(inside.Split(Path.DirectorySeparatorChar)[0], StringComparer.OrdinalIgnoreCase)) return null;
            if (Path.Exists(saved)) return null;
            return new[] { false, true }.Select(search => Path.Combine(TextModels.Folder(models, search), inside)).FirstOrDefault(Path.Exists);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>
    /// Rewrites every saved path whose model has moved: the default models and the last one, assistants' models, the
    /// download list and the model records. Before the download list is read. Returns how many changed.
    /// </summary>
    public static async Task<int> FollowAsync(ISettingsStore settingsStore, IDocumentStore documents, IModelRecordStore records)
    {
        var settings = await settingsStore.LoadAsync().ConfigureAwait(false);
        if (settings.ModelsDirectory is not { Length: > 0 } models || !Directory.Exists(models)) return 0;
        var changed = 0;

        string Now(string path)
        {
            if (Moved(models, path) is not { } now) return path;
            changed++;
            return now;
        }

        var followed = settings with
        {
            DefaultModels = settings.DefaultModels.ToDictionary(kv => kv.Key, kv => Now(kv.Value)),
            LastModelPath = settings.LastModelPath is { } last ? Now(last) : null,
        };
        if (changed > 0) await settingsStore.SaveAsync(followed).ConfigureAwait(false);

        foreach (var (key, fields) in Documents)
        {
            if (await documents.LoadAsync<JsonArray>(key).ConfigureAwait(false) is not { } list) continue;
            var before = changed;
            foreach (var item in list.OfType<JsonObject>())
                foreach (var field in fields)
                    if (item[field] is JsonValue value && value.TryGetValue<string>(out var path) && Now(path) is var now && now != path)
                        item[field] = now;
            if (changed > before) await documents.SaveAsync(key, list).ConfigureAwait(false);
        }

        foreach (var record in await records.AllAsync().ConfigureAwait(false))
        {
            var old = record.Path;
            if (Moved(models, old) is not { } now) continue;
            changed++;
            if (await records.FindAsync(now).ConfigureAwait(false) is null)
            {
                record.Path = now;
                await records.SaveAsync(record).ConfigureAwait(false);
            }
            await records.DeleteAsync(old).ConfigureAwait(false);
        }
        return changed;
    }

    /// <summary>The saved lists that name models by full path, and the fields that do.</summary>
    private static readonly (string Key, string[] Fields)[] Documents = [("downloads", ["Folder", "ForModel"]), ("assistants", ["ModelPath"])];

    private static bool IsOurs(string folder, IReadOnlyList<string> extraFolders)
    {
        var name = Path.GetFileName(folder);
        if (name.StartsWith('.') || TextModels.Kinds.Contains(name, StringComparer.OrdinalIgnoreCase)) return false;
        if (new DirectoryInfo(folder).Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
        return !extraFolders.Any(extra => EmptyFolders.IsWithin(extra, folder));
    }

    /// <summary>
    /// True for a folder of search models, false for one of chat models, null for a folder that is not moved: no text model
    /// (or unfinished download of one) directly in it, or model files deeper down.
    /// </summary>
    private static bool? KindOf(string folder)
    {
        try
        {
            var all = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false };
            var deep = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false, RecurseSubdirectories = true };
            if (Directory.EnumerateDirectories(folder, "*", all).Any(d => Directory.EnumerateFiles(d, "*.gguf", deep).Any())) return null;
            var models = Directory.EnumerateFiles(folder, "*", all)
                .Where(f => f.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".gguf.part", StringComparison.OrdinalIgnoreCase))
                .Where(f => !Quantization.IsAddOn(ModelName(f)))
                .ToList();
            return models.Count == 0 ? null : models.All(IsSearch);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string ModelName(string path)
    {
        var name = Path.GetFileName(path);
        return name[..name.LastIndexOf(".gguf", StringComparison.OrdinalIgnoreCase)];
    }

    private static bool IsSearch(string path) =>
        (path.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) ? GgufReader.TryRead(path)?.IsEmbedding(path) : null)
        ?? TextModels.NamedForSearch(Path.GetFileName(path));

    /// <summary>Renames all of them or none: nothing is written over, and what was moved goes back when one is refused.</summary>
    private static bool Move(IReadOnlyList<(string From, string To)> items)
    {
        if (items.Any(i => Path.Exists(i.To))) return false;
        var done = new List<(string From, string To)>();
        try
        {
            foreach (var item in items)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(item.To)!);
                Rename(item.From, item.To);
                done.Add(item);
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            foreach (var (from, to) in done)
            {
                try { Rename(to, from); }
                catch (Exception back) when (back is IOException or UnauthorizedAccessException) { }
            }
            return false;
        }
    }

    private static void Rename(string from, string to)
    {
        if (Directory.Exists(from)) Directory.Move(from, to);
        else File.Move(from, to);
    }
}
