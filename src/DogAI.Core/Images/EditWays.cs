using DogAI.Core.Text;

namespace DogAI.Core.Images;

/// <summary>
/// One way to change a picture (M45 step 5), as data: which model, how many pictures it takes, how it is asked, how it draws
/// and what it needs of the card. The three were chosen by the owner after a trial (docs/PLAN.md, "M45 › Step 2: results").
/// </summary>
/// <param name="Kind">The model: a picture model kind (<see cref="PictureKinds.Of"/>), or a checkpoint family with files for editing (<see cref="CheckpointFamily.ForEditing"/>).</param>
/// <param name="Id">Short name for the log, saved choices and element ids.</param>
/// <param name="MaxSources">1, or 2 for a model that can put the person of the second picture into the first.</param>
/// <param name="Sampling">How it draws, as the trial counted it.</param>
/// <param name="ByScript">
/// Asked through a script of DOG.ai's own (<c>EditScript</c> in DogAI.Engine) and not the engine's plain request: the plain
/// request makes a Krea 2 checkpoint redraw the whole picture.
/// </param>
/// <param name="LeastPlanBytes">The least the engine is told it may use of the card; with less free the edit is refused in words.</param>
/// <param name="HostBytes">The free memory it needs: the smaller of free RAM and what Windows can still commit.</param>
public sealed record EditWay(
    PictureModelKind Kind,
    string Id,
    string Name,
    int MaxSources,
    PictureKindSampling Sampling,
    bool ByScript,
    long LeastPlanBytes,
    long HostBytes)
{
    private const long Gb = 1L << 30;

    /// <summary>The picture model kind it is, or null for a checkpoint family.</summary>
    public PictureKind? Model => PictureKinds.Of(Kind);

    /// <summary>The checkpoint family it is, or null for a kind. Its checkpoint and its LoRA are the owner's.</summary>
    public CheckpointFamily? Family => CheckpointFamilies.Of(Kind);

    /// <summary>Every file it needs besides the owner's checkpoint and LoRA.</summary>
    public IReadOnlyList<PictureKindFile> Files => Model?.Files ?? [.. Family!.Shared, .. Family.ForEditing!.Files];

    /// <summary>
    /// What an edit needs of the card and of the PC's memory. It takes the card as Krea 2 does in Create, and <b>the engine
    /// is always told how much it may use</b>: what is free less 3 GB, and never more than 20 GB. Without a limit it fills
    /// the card and can take Windows down with it (2026-12-27). A limit changes nothing in the picture.
    /// </summary>
    /// <param name="checkpointBytes">The size of the owner's checkpoint: one larger than the card stays in system memory and needs more of it.</param>
    public PictureKindMemory MemoryFor(long checkpointBytes)
    {
        var host = Family is not null && checkpointBytes > CheckpointFamily.LargerThanCard ? Math.Max(HostBytes, 46 * Gb) : HostBytes;
        return new PictureKindMemory(FillsCard: true, PlanSwitch: "--max-vram", ReserveBytes: 3 * Gb, WholeCardFreeBytes: CheckpointFamily.WholeCard,
            LeastPlanBytes: LeastPlanBytes, LeastFreeRamBytes: host, PlanRamBytes: host, CountsCommit: true, AlwaysTold: true, MostPlanBytes: 20 * Gb);
    }

    /// <summary>
    /// The model the engine is started with. A Krea 2 one gets the vision part beside its family's files, so it is not the
    /// model Create draws with and the engine starts again between the two.
    /// </summary>
    /// <param name="checkpoint">The owner's checkpoint, or for a kind its model file; null for the table's.</param>
    /// <param name="textEncoder">A kept edit's own file; null for the table's.</param>
    /// <param name="vae">The same for its VAE.</param>
    public ImageModel ModelFor(string imageRoot, string? checkpoint, string? textEncoder = null, string? vae = null) => Model is { } kind
        ? PictureKinds.ModelFor(imageRoot, kind, checkpoint ?? kind.File(PictureFileRole.Model).FileName,
            textEncoder ?? kind.File(PictureFileRole.TextEncoder).FileName, vae ?? kind.File(PictureFileRole.Vae).FileName)
        : Family!.ModelFor(imageRoot, checkpoint ?? "", textEncoder, vae) with
        {
            VisionPath = Path.Combine(imageRoot, Family.Folder, Family.ForEditing!.Files.First(f => f.Role == PictureFileRole.Vision).FileName),
            UpscalerFolder = null,
        };

    /// <summary>
    /// The edit as a picture drawn from a prompt, without its sources: what the plain request is built from, what a kept
    /// edit's row says, and what its size and quality are judged by.
    /// </summary>
    public ImageRequest AsDrawn(EditRequest request) => new(request.Instruction, Sampling.Negative, request.Width, request.Height, request.Seed,
        Sampling.Steps, Sampling.Sampler, Sampling.Scheduler, Sampling.Guidance, Loras: LorasOf(request), Format: request.Format, Quality: request.Quality,
        FlowShift: Sampling.FlowShift);

    /// <summary>The LoRAs sent: the kind's own speed LoRA, or the owner's one editing LoRA.</summary>
    private IReadOnlyList<LoraUse>? LorasOf(EditRequest request) =>
        Model?.Files.FirstOrDefault(f => f.Role == PictureFileRole.SpeedLora) is { } speed ? [new LoraUse(speed.FileName)]
        : request.Lora is { } own ? [own] : null;

    /// <summary>What this way cannot do in the request, in plain words, or nothing.</summary>
    public IReadOnlyList<string> Problems(EditRequest request)
    {
        var problems = new List<string>();
        if (Family is null)
        {
            if (request.Checkpoint is not null) problems.Add($"{Name} doesn’t use a checkpoint.");
            if (request.Lora is not null) problems.Add($"{Name} doesn’t take LoRAs. Remove it first.");
            return problems;
        }
        if (!ImageRequest.IsSafeRelativePath(request.Checkpoint)) problems.Add($"Choose a {Name} checkpoint first.");
        if (request.Lora is null) problems.Add($"Changing a picture with {Name} requires a LoRA made for editing. Choose one first.");
        if (ByScript && request.Instruction.Contains("<image:", StringComparison.OrdinalIgnoreCase)) problems.Add("Take “<image:” out of the words. The picture engine reads it as a sign of its own.");
        return problems;
    }

    /// <summary>Why the picture engine found can't change pictures, or null. Only the pinned build was tried.</summary>
    public string? EngineProblem(string? engineTag) =>
        engineTag is null || engineTag == PictureEngine.Tag ? null
        : $"Changing a picture requires the picture engine {PictureEngine.Tag}. DOG.ai’s copy is {engineTag}. Press **Update** in {ScreenNames.Name(Models.ModelsPlaces.EnginesName)}.";
}

/// <summary>A way's files as found on this PC (the reading is <c>EditWayLibrary.Look</c> in DogAI.Engine). The owner's checkpoint and LoRA are not among them.</summary>
public sealed record EditWayLook(EditWay Way, string? Root, IReadOnlyList<PictureKindFileFound> Files)
{
    /// <summary>Every file there and right.</summary>
    public bool Ready => Files.Count == Way.Files.Count && Files.All(f => f.State == PictureKindFileState.Ready);

    public IReadOnlyList<PictureKindFileFound> NotReady => [.. Files.Where(f => f.State != PictureKindFileState.Ready)];
}

/// <summary>The ways to change a picture: Qwen-Image-Edit-2511 (fast), FLUX.2 klein 4B, and Krea 2 with an editing LoRA.</summary>
public static class EditWays
{
    private const long Gb = 1L << 30;

    /// <summary>Qwen-Image-Edit-2511 with its four-step LoRA: 20 of 20 edits right and 20 of 20 people kept, about 14 s once loaded.</summary>
    public static EditWay QwenImageEdit { get; } = new(PictureModelKind.QwenImageEdit, "qwen-image-edit", PictureKinds.QwenImageEdit.Name, MaxSources: 2,
        PictureKinds.QwenImageEdit.Sampling, ByScript: false, LeastPlanBytes: 7 * Gb, HostBytes: 44 * Gb);

    /// <summary>FLUX.2 klein 4B, the files and settings Create has: 18 of 20 edits, 17 of 20 people, about 4 s.</summary>
    public static EditWay Klein4B { get; } = new(PictureModelKind.Flux2Klein4B, "flux2-klein-4b", PictureKinds.Flux2Klein4B.Name, MaxSources: 2,
        PictureKinds.Flux2Klein4B.Sampling, ByScript: false, LeastPlanBytes: 4 * Gb, HostBytes: 19 * Gb);

    /// <summary>
    /// A Krea 2 checkpoint of the owner's with one of its editing LoRAs: 16 of 20 edits with General Edit, 11 to 13 of 20
    /// people. One picture only: it put a second picture's person into the first in none of four tries.
    /// </summary>
    public static EditWay Krea2 { get; } = new(PictureModelKind.Krea2, "krea2", CheckpointFamilies.Krea2.Name, MaxSources: 1,
        new PictureKindSampling(Steps: 8, Sampler: "euler", Scheduler: "simple", Guidance: 1.0, FlowShift: null, Negative: ""),
        ByScript: true, LeastPlanBytes: 9 * Gb, HostBytes: 32 * Gb);

    public static IReadOnlyList<EditWay> All { get; } = [QwenImageEdit, Klein4B, Krea2];

    public static EditWay? Of(PictureModelKind kind) => All.FirstOrDefault(w => w.Kind == kind);
}
