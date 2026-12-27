using DogAI.Core.Images;
using DogAI.Core.Models;

namespace DogAI.Hub;

/// <summary>
/// The download of a checkpoint family's shared files (M45: Krea 2, Moss): one job holding those not on this PC yet, into
/// the family's own folder, each with its pinned SHA-256 and compared with what its repository publishes before anything is
/// fetched (<see cref="PictureKindDownloadJobs.PartsFor"/>). Files another model on this PC already has are left out by the
/// caller, who copied them.
/// </summary>
public static class FamilyDownloadJobs
{
    /// <summary>The job's title in the downloads list.</summary>
    public static string TitleOf(CheckpointFamily family) => family.Name + ": shared files";

    /// <summary>The job for <paramref name="roles"/>, in the table's order. Throws <see cref="DownloadRefusedException"/> in words for the owner.</summary>
    public static DownloadJob Build(string imageRoot, CheckpointFamily family, IReadOnlyCollection<PictureFileRole> roles, IReadOnlyDictionary<string, IReadOnlyList<RemoteFile>> listings)
    {
        var wanted = family.Shared.Where(f => roles.Contains(f.Role)).ToList();
        if (wanted.Count == 0) throw new DownloadRefusedException($"{family.Name}’s shared files are already on this PC.");
        return new DownloadJob
        {
            Repo = wanted[0].Repo,
            Title = TitleOf(family),
            UseCase = family.UseCase,
            Folder = Path.Combine(imageRoot, family.Folder),
            Parts = PictureKindDownloadJobs.PartsFor(wanted, $"{family.Name}’s shared files", listings),
        };
    }

    /// <summary>The title of the download a family needs to change pictures (M45 step 5).</summary>
    public static string EditingTitleOf(CheckpointFamily family) => family.Name + ": for editing";

    /// <summary>
    /// The job for the files a family needs only to change a picture (<see cref="CheckpointFamily.ForEditing"/>): a download of
    /// its own with a use case of its own, so it is never taken for the shared files a checkpoint draws with.
    /// </summary>
    public static DownloadJob BuildEditing(string imageRoot, CheckpointFamily family, IReadOnlyDictionary<string, IReadOnlyList<RemoteFile>> listings)
    {
        var editing = family.ForEditing ?? throw new DownloadRefusedException($"{family.Name} isn’t used to change pictures.");
        return new DownloadJob
        {
            Repo = editing.Files[0].Repo,
            Title = EditingTitleOf(family),
            UseCase = editing.UseCase,
            Folder = Path.Combine(imageRoot, family.Folder),
            Parts = PictureKindDownloadJobs.PartsFor(editing.Files, $"the part for editing with {family.Name}", listings),
        };
    }

    /// <summary>The repositories whose file lists <see cref="Build"/> needs for these files.</summary>
    public static IReadOnlyList<string> ReposFor(CheckpointFamily family, IEnumerable<PictureFileRole> roles)
    {
        var wanted = roles.ToHashSet();
        return [.. family.Shared.Where(f => wanted.Contains(f.Role)).Select(f => f.Repo).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The family's download in the list that has not finished (queued, running, paused or failed), or null.</summary>
    public static DownloadJob? Unfinished(IEnumerable<DownloadJob> jobs, CheckpointFamily family) =>
        jobs.LastOrDefault(j => j.UseCase == family.UseCase && j.Status != DownloadStatus.Done);

    /// <summary>The files a download is still bringing. A failed one brings nothing until it is tried again.</summary>
    public static IReadOnlyList<PictureFileRole> Arriving(IEnumerable<DownloadJob> jobs, CheckpointFamily family)
    {
        var names = jobs.Where(j => j.UseCase == family.UseCase && j.Status is not (DownloadStatus.Done or DownloadStatus.Failed))
            .SelectMany(j => j.Parts.Where(p => !p.Done).Select(p => p.FileName))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. family.Shared.Where(f => names.Contains(f.FileName)).Select(f => f.Role)];
    }
}
