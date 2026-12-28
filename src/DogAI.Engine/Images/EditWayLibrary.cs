using DogAI.Core.Images;

namespace DogAI.Engine.Images;

/// <summary>
/// Finds the files of a way to change pictures (M45 step 5: <see cref="EditWays"/>) in its model's own folder inside the
/// image models folder. Looking creates nothing; a VAE and a speed LoRA are told by their SHA-256, read once per size and
/// date, so call <see cref="Look"/> off the page's thread.
/// </summary>
public static class EditWayLibrary
{
    /// <summary>The way's files as they are now.</summary>
    /// <param name="arriving">The roles a download in the list is still bringing: such a file is Arriving, not Missing.</param>
    public static EditWayLook Look(string? imageRoot, EditWay way, IReadOnlyCollection<PictureFileRole>? arriving = null)
    {
        if (imageRoot is null) return new EditWayLook(way, null, []);
        var folder = Path.Combine(imageRoot, FolderOf(way));
        return new EditWayLook(way, imageRoot, [.. way.Files.Select(f => PictureKindLibrary.Find(folder, f, arriving?.Contains(f.Role) == true))]);
    }

    /// <summary>
    /// Copies the files another picture model on this PC already has (Qwen-Image-2512's text encoder and VAE for
    /// Qwen-Image-Edit), so 8.4 GB are not downloaded twice. Returns the roles copied.
    /// </summary>
    public static IReadOnlyList<PictureFileRole> CopyShared(string imageRoot, EditWay way) =>
        CheckpointFamilyLibrary.CopyPinned(imageRoot, FolderOf(way), way.Files);

    /// <summary>The missing files of <paramref name="look"/> that <see cref="CopyShared"/> would copy instead of a download.</summary>
    public static IReadOnlyList<PictureFileRole> Copyable(EditWayLook look) => look.Root is not { } root ? []
        : [.. look.Way.Files.Where(f => look.Files.Any(x => x.Role == f.Role && x.State == PictureKindFileState.Missing) &&
            CheckpointFamilyLibrary.Source(root, FolderOf(look.Way), f) is not null).Select(f => f.Role)];

    /// <summary>
    /// Deletes what the way brought of its own (<see cref="EditWords.OwnFiles"/>): a kind's whole set, or only a family's part
    /// for editing. Null, or why a file could not be deleted.
    /// </summary>
    public static string? Delete(string imageRoot, EditWay way) =>
        way.Model is { } kind ? PictureKindLibrary.DeleteSet(imageRoot, kind) : CheckpointFamilyLibrary.DeleteEditing(imageRoot, way.Family!);

    /// <summary>The folder inside the image models folder the way's files are in.</summary>
    public static string FolderOf(string imageRoot, EditWay way) => Path.Combine(imageRoot, FolderOf(way));

    private static string FolderOf(EditWay way) => way.Model?.Folder ?? way.Family!.Folder;
}
