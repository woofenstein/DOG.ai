using DogAI.Core.Images;

namespace DogAI.Engine.Images;

/// <summary>
/// What this PC can edit pictures with now (M45 step 5b): each way with its files, the checkpoints of the owner's a family's
/// way can use, and the LoRA files. The one place that says whether a way is ready: the Edit tab, every Edit… button and
/// "Create another like this" ask it.
/// </summary>
/// <param name="Looks">Every way of <see cref="EditWays.All"/>, in its order.</param>
/// <param name="Checkpoints">The usable checkpoints of a family that can edit (Krea 2).</param>
/// <param name="Loras">Every usable LoRA file; <see cref="LoraUses.Offered"/> picks the ones for a task.</param>
public sealed record EditTools(IReadOnlyList<EditWayLook> Looks, IReadOnlyList<ImageFile> Checkpoints, IReadOnlyList<LoraFile> Loras)
{
    public static EditTools None { get; } = new([], [], []);

    /// <summary>Reads headers, and once per file a checksum: call it off the page's thread.</summary>
    public static EditTools Read(string? imageRoot, Func<EditWay, IReadOnlyCollection<PictureFileRole>>? arriving = null)
    {
        var files = ImageLibrary.Scan(imageRoot).Where(f => f.Usable).ToList();
        return new EditTools([.. EditWays.All.Select(w => EditWayLibrary.Look(imageRoot, w, arriving?.Invoke(w)))],
            [.. files.Where(f => f.Kind == ImageFileKind.Checkpoint && EditWays.Of(LoraKinds.KindOf(f.Verdict))?.Family is not null)],
            [.. files.Where(f => f.Kind == ImageFileKind.Lora).Select(f => new LoraFile(ImageModelCatalog.Normalise(f.RelativePath), f.Verdict.Lora))]);
    }

    /// <summary>The checkpoints a way can use; none for a model of its own.</summary>
    public IReadOnlyList<ImageFile> CheckpointsFor(EditWay way) => way.Family is null ? [] : [.. Checkpoints.Where(c => LoraKinds.KindOf(c.Verdict) == way.Kind)];

    public bool Ready(EditWay way) => Looks.FirstOrDefault(l => l.Way == way) is { Ready: true } && (way.Family is null || CheckpointsFor(way).Count > 0);

    public bool Any => EditWays.All.Any(Ready);

    /// <summary>What a way still needs, in words, or null when it is ready.</summary>
    public string? Missing(EditWay way) => Looks.FirstOrDefault(l => l.Way == way) is { } look ? EditWords.Missing(look, CheckpointsFor(way).Count) : null;

    public ImageFile? Checkpoint(EditWay way, string? path) => path is null ? null
        : CheckpointsFor(way).FirstOrDefault(c => string.Equals(ImageModelCatalog.Normalise(c.RelativePath), ImageModelCatalog.Normalise(path), StringComparison.OrdinalIgnoreCase));
}
