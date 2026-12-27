using DogAI.Core.Images;

namespace DogAI.Engine.Images;

/// <summary>
/// Finds the shared files of a checkpoint family (M45: Krea 2, Moss) at the top of its own folder inside the image models
/// folder. A text encoder is told by its header; a VAE and the tokenizer only as the pinned file (the SHA-256 is read once
/// per size and date: call <see cref="Look"/> off the page's thread). Files are opened read only; looking creates nothing.
/// </summary>
public static class CheckpointFamilyLibrary
{
    /// <summary>The shared files' folder inside the image models folder.</summary>
    public static string FolderOf(string imageRoot, CheckpointFamily family) => Path.Combine(imageRoot, family.Folder);

    /// <param name="arriving">The roles a download in the list is still bringing: such a file is Arriving, not Missing.</param>
    public static FamilyLook Look(string? imageRoot, CheckpointFamily family, IReadOnlyCollection<PictureFileRole>? arriving = null)
    {
        if (imageRoot is null) return new FamilyLook(family, null, []);
        var folder = FolderOf(imageRoot, family);
        return new FamilyLook(family, imageRoot, [.. family.Shared.Select(f => PictureKindLibrary.Find(folder, f, arriving?.Contains(f.Role) == true))]);
    }

    /// <summary>Creates the folder (before a download or a copy, or Open folder).</summary>
    public static void Ensure(string imageRoot, CheckpointFamily family) => Directory.CreateDirectory(FolderOf(imageRoot, family));

    /// <summary>
    /// Copies the shared files another picture model on this PC already has, byte for byte the pinned ones (Qwen-Image's or
    /// Anima's VAE for Krea 2, a FLUX.2 klein's for Moss), so they are not downloaded again. Each copy is written beside its
    /// place, moved in one step, then read back. A file already in the family's folder is left alone, right or wrong.
    /// Returns the roles copied.
    /// </summary>
    public static IReadOnlyList<PictureFileRole> CopyShared(string imageRoot, CheckpointFamily family) => CopyPinned(imageRoot, family.Folder, family.Shared);

    /// <summary>The same for any folder of pinned files (M45 step 5: Qwen-Image-Edit's text encoder and VAE are Qwen-Image-2512's).</summary>
    internal static IReadOnlyList<PictureFileRole> CopyPinned(string imageRoot, string folder, IReadOnlyList<PictureKindFile> files)
    {
        var copied = new List<PictureFileRole>();
        foreach (var file in files)
        {
            var target = Path.Combine(imageRoot, folder, file.FileName);
            if (File.Exists(target) || Source(imageRoot, folder, file) is not { } source) continue;
            var part = target + ".copy";
            try
            {
                Directory.CreateDirectory(Path.Combine(imageRoot, folder));
                File.Copy(source, part, overwrite: true);
                File.Move(part, target);
                if (PictureKindLibrary.Recognise(new FileInfo(target), file).State == PictureKindFileState.Ready) copied.Add(file.Role);
                else File.Delete(target);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                try { File.Delete(part); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
            }
        }
        return copied;
    }

    /// <summary>The missing files of <paramref name="look"/> that <see cref="CopyShared"/> would copy instead of a download.</summary>
    public static IReadOnlyList<PictureFileRole> Copyable(FamilyLook look) => look.Root is not { } root ? []
        : [.. look.Family.Shared.Where(f => look.ToGet.Contains(f.Role) && Source(root, look.Family.Folder, f) is not null).Select(f => f.Role)];

    /// <summary>The same pinned file in another model's folder, or null.</summary>
    internal static string? Source(string imageRoot, string own, PictureKindFile file)
    {
        var holders = PictureKinds.Known.SelectMany(k => k.Files.Select(f => (k.Folder, File: f)))
            .Concat(AnimaFiles.Shared.Select(f => (AnimaFiles.Folder, File: f)))
            .Concat(CheckpointFamilies.All.SelectMany(o => o.Shared.Select(f => (o.Folder, File: f))))
            .Where(h => h.Folder != own);
        foreach (var (folder, held) in holders)
        {
            if (held.Sha256 != file.Sha256) continue;
            var info = new FileInfo(Path.Combine(imageRoot, folder, held.FileName));
            if (info.Exists && info.Length == file.Bytes && PictureKindLibrary.Recognise(info, held).State == PictureKindFileState.Ready) return info.FullName;
        }
        return null;
    }

    /// <summary>
    /// Deletes the shared files: only their own names and what an unfinished download or copy left beside them. The folder
    /// goes only when it is empty afterwards. Null, or why a file could not be deleted.
    /// </summary>
    public static string? Delete(string imageRoot, CheckpointFamily family) => Delete(imageRoot, family, family.Shared);

    /// <summary>The same for the files a family needs only to change a picture (M45 step 5): its checkpoints go on drawing.</summary>
    public static string? DeleteEditing(string imageRoot, CheckpointFamily family) => Delete(imageRoot, family, family.ForEditing?.Files ?? []);

    private static string? Delete(string imageRoot, CheckpointFamily family, IReadOnlyList<PictureKindFile> files)
    {
        var folder = FolderOf(imageRoot, family);
        foreach (var path in files.SelectMany(f => new[] { "", ".part", ".part.segments", ".copy" }.Select(end => Path.Combine(folder, f.FileName + end))))
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return $"Couldn’t delete {Path.GetFileName(path)}: {e.Message}";
            }
        }
        try
        {
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // An empty folder left behind is harmless.
        }
        return null;
    }
}
