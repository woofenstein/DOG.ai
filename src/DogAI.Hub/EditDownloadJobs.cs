using DogAI.Core.Images;
using DogAI.Core.Models;

namespace DogAI.Hub;

/// <summary>
/// The download of what a way to edit pictures brings of its own (M45 step 5b, <see cref="EditWords.OwnFiles"/>): a kind's
/// set through <see cref="PictureKindDownloadJobs"/>, a family's part for editing through <see cref="FamilyDownloadJobs"/>.
/// It only picks which of the two, so one row on screen serves both.
/// </summary>
public static class EditDownloadJobs
{
    /// <summary>The download in the list that has not finished (failed included), or null.</summary>
    public static DownloadJob? Unfinished(IEnumerable<DownloadJob> jobs, string? imageRoot, EditWay way) =>
        way.Model is { } kind ? PictureKindDownloadJobs.Unfinished(jobs, imageRoot, kind)
        : jobs.LastOrDefault(j => j.UseCase == way.Family!.ForEditing!.UseCase && j.Status != DownloadStatus.Done);

    /// <summary>The files a download is still bringing, a family's shared files included.</summary>
    public static IReadOnlyList<PictureFileRole> Arriving(IEnumerable<DownloadJob> jobs, string? imageRoot, EditWay way)
    {
        if (way.Model is { } kind) return PictureKindDownloadJobs.Arriving(jobs, imageRoot, kind);
        var all = jobs.ToList();
        var names = all.Where(j => j.UseCase == way.Family!.ForEditing!.UseCase && j.Status is not (DownloadStatus.Done or DownloadStatus.Failed))
            .SelectMany(j => j.Parts.Where(p => !p.Done).Select(p => p.FileName)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. FamilyDownloadJobs.Arriving(all, way.Family!), .. way.Family!.ForEditing!.Files.Where(f => names.Contains(f.FileName)).Select(f => f.Role)];
    }

    public static IReadOnlyList<string> ReposFor(EditWay way, IReadOnlyCollection<PictureFileRole> roles) =>
        [.. EditWords.OwnFiles(way).Where(f => roles.Contains(f.Role)).Select(f => f.Repo).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <exception cref="DownloadRefusedException">A file is not published as it was pinned.</exception>
    public static DownloadJob Build(string imageRoot, EditWay way, IReadOnlyCollection<PictureFileRole> roles, IReadOnlyDictionary<string, IReadOnlyList<RemoteFile>> listings) =>
        way.Model is { } kind ? PictureKindDownloadJobs.Build(imageRoot, kind, roles, listings) : FamilyDownloadJobs.BuildEditing(imageRoot, way.Family!, listings);

    /// <summary>True for a download of this way, finished or not: what is cleared from the list before it is fetched again.</summary>
    public static bool IsOf(DownloadJob job, EditWay way) =>
        way.Model is { } kind ? job.UseCase == PictureKindDownloads.UseCase && job.Title == PictureKindDownloadJobs.TitleOf(kind) : job.UseCase == way.Family!.ForEditing!.UseCase;
}
