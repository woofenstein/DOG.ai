using DogAI.Core.Images;
using DogAI.Core.Models;

namespace DogAI.Engine.Images;

/// <summary>
/// The checkpoints a place may draw with (M35 step 3): every usable checkpoint in the checkpoints folder, SDXL's and every
/// other family's alike, except that an Anima, Krea 2 or Moss checkpoint is offered only while its family's shared files
/// are on this PC (<see cref="AnimaLibrary.Look"/>, <see cref="CheckpointFamilyLibrary.Look"/>). Every list of checkpoints
/// on screen is built from this, so "not offered while the shared files are missing" and "Pick automatically stays on SDXL
/// checkpoints" hold everywhere by one rule. What a checkpoint is comes from its file's header
/// (<see cref="ImageFile.Verdict"/>), never from its settings card.
/// </summary>
/// <param name="Offered">The checkpoints to list, in the folder's order.</param>
/// <param name="Waiting">Checkpoints that are here but cannot draw yet: their family's shared files are missing.</param>
/// <param name="Anima">The look at Anima's shared files; null when no Anima checkpoint is here (nothing was read for it).</param>
/// <param name="Families">The same for each other family a checkpoint of which is here (M45).</param>
public sealed record CheckpointChoices(IReadOnlyList<ImageFile> Offered, IReadOnlyList<ImageFile> Waiting, AnimaLook? Anima, IReadOnlyList<FamilyLook>? Families = null)
{
    public static CheckpointChoices None { get; } = new([], [], null);

    /// <summary>
    /// From a scan of the image models folder. With a checkpoint among them that has shared files it looks at those, which
    /// reads a VAE's checksum once per size and date: call it off the page's thread.
    /// </summary>
    /// <param name="arriving">Anima's shared files a download in the list is still bringing (<c>AnimaDownloadJobs.Arriving</c>).</param>
    /// <param name="familyArriving">The same for another family (<c>FamilyDownloadJobs.Arriving</c>).</param>
    public static CheckpointChoices Of(string? imageRoot, IReadOnlyList<ImageFile> scanned, IReadOnlyCollection<PictureFileRole>? arriving = null,
        Func<CheckpointFamily, IReadOnlyCollection<PictureFileRole>>? familyArriving = null)
    {
        var all = scanned.Where(f => f.Usable && f.Kind == ImageFileKind.Checkpoint).ToList();
        var kinds = all.Select(f => LoraKinds.KindOf(f.Verdict)).ToHashSet();
        var anima = kinds.Contains(PictureModelKind.Anima) ? AnimaLibrary.Look(imageRoot, arriving) : null;
        IReadOnlyList<FamilyLook> families = [.. CheckpointFamilies.All.Where(f => kinds.Contains(f.Kind)).Select(f => CheckpointFamilyLibrary.Look(imageRoot, f, familyArriving?.Invoke(f)))];
        var waiting = families.Where(l => !l.Ready).Select(l => l.Family.Kind).ToHashSet();
        if (anima is { Ready: false }) waiting.Add(PictureModelKind.Anima);
        return new([.. all.Where(f => !waiting.Contains(LoraKinds.KindOf(f.Verdict)))], [.. all.Where(f => waiting.Contains(LoraKinds.KindOf(f.Verdict)))], anima, families);
    }

    /// <summary>Scans the folder and reads the choices in one go (off the page's thread).</summary>
    public static (IReadOnlyList<ImageFile> Files, CheckpointChoices Choices) Read(string? imageRoot)
    {
        var files = ImageLibrary.Scan(imageRoot);
        return (files, Of(imageRoot, files));
    }

    private IReadOnlyList<string>? _paths;

    /// <summary>The offered checkpoints as their paths inside the checkpoints folder.</summary>
    public IReadOnlyList<string> Paths => _paths ??= [.. Offered.Select(f => f.RelativePath)];

    /// <summary>The offered checkpoint with this path, or null (one that is waiting or gone is not found).</summary>
    public ImageFile? Find(string? checkpoint) => Among(Offered, checkpoint);

    private static ImageFile? Among(IReadOnlyList<ImageFile> files, string? checkpoint) => checkpoint is null ? null
        : files.FirstOrDefault(f => string.Equals(ImageModelCatalog.Normalise(f.RelativePath), ImageModelCatalog.Normalise(checkpoint), StringComparison.OrdinalIgnoreCase));

    /// <summary>What an offered checkpoint is, by its file's header; SDXL for one that is not offered.</summary>
    public PictureModelKind KindOf(string checkpoint) => Find(checkpoint) is { } file ? LoraKinds.KindOf(file.Verdict) : PictureModelKind.Sdxl;

    /// <summary>
    /// What Settings › Pictures draws with among those offered: the checkpoint chosen there, else the first SDXL
    /// checkpoint, else the first of another family (<see cref="ImageModelCatalog.ChosenAmong"/>).
    /// </summary>
    public string? Chosen(ImageModelCatalog catalog) => catalog.ChosenAmong(Paths, KindOf);

    /// <summary>
    /// Which shared files a waiting checkpoint is waiting for, in a sentence, or null for one that is not waiting. The one
    /// place every screen asks.
    /// </summary>
    public string? MissingFor(string? checkpoint) => Among(Waiting, checkpoint) is not { } file ? null
        : LoraKinds.KindOf(file.Verdict) is var kind && kind == PictureModelKind.Anima ? (Anima is { } look ? AnimaFiles.Missing(look) : null)
        : LookOf(kind) is { } family ? CheckpointFamilies.Missing(family) : null;

    /// <summary>True when that sentence should point to Get models › Pictures: nothing is bringing the files yet.</summary>
    public bool CanGet(string? checkpoint) => Among(Waiting, checkpoint) is { } file &&
        (LoraKinds.KindOf(file.Verdict) is var kind && kind == PictureModelKind.Anima ? Anima?.State : LookOf(kind)?.State) is not (null or "arriving");

    private FamilyLook? LookOf(PictureModelKind kind) => Families?.FirstOrDefault(l => l.Family.Kind == kind);

    /// <summary>
    /// What a checkpoint takes of the card for the memory count: its own size, or for an Anima checkpoint its three
    /// files together (<see cref="AnimaFiles.ModelBytes"/>, with the shared files as they are on this PC).
    /// </summary>
    public long ModelBytes(ImageFile checkpoint)
    {
        if (!LoraKinds.IsAnima(checkpoint.Verdict)) return checkpoint.SizeBytes;
        long Size(PictureFileRole role) => Anima?.Files.FirstOrDefault(f => f.Role == role)?.Size ?? 0;
        return AnimaFiles.ModelBytes(checkpoint.SizeBytes, Size(PictureFileRole.TextEncoder), Size(PictureFileRole.Vae));
    }

    /// <summary>
    /// What a Standard picture needs of the card with a checkpoint, for "Fits beside pictures". A Krea 2 or Moss checkpoint
    /// takes the card for itself (M45), so no chat model fits beside its pictures.
    /// </summary>
    public long CardNeed(ImageFile checkpoint) =>
        CheckpointFamilies.Of(LoraKinds.KindOf(checkpoint.Verdict)) is not null ? CheckpointFamily.WholeCard : BesidePictures.PictureNeed(ModelBytes(checkpoint));
}
