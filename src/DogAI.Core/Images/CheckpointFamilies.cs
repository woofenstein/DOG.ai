namespace DogAI.Core.Images;

/// <summary>
/// A checkpoint family that is no SDXL one and fills the card (M45: Krea 2 and Moss). Its checkpoints are diffusion models
/// alone, dropped into the checkpoints folder like an SDXL checkpoint, in FP8 or BF16, and drawn with files every checkpoint
/// of the family shares, kept in a folder of their own. To the request it is an SDXL checkpoint (the same body, hires fix
/// and LoRA list included); what differs is how the engine is started, what files it needs, and that a picture takes the
/// card as a video does. A family is one entry of <see cref="CheckpointFamilies"/>, never a code path of its own.
/// Anima (M35) is older and stays its own code (<see cref="AnimaFiles"/>): it shares the card with a chat model.
/// </summary>
/// <param name="Kind">What a kept picture's row and the engine's model say. It has no entry in <see cref="PictureKinds"/>, as Anima has none.</param>
/// <param name="Family">What its checkpoints' cards say, and what its LoRAs were made for.</param>
/// <param name="Id">Short name for the log and element ids.</param>
/// <param name="Name">The family's name as the owner sees it.</param>
/// <param name="Folder">The folder of the shared files inside the image models folder.</param>
/// <param name="UseCase">The use case of the shared files' download in the downloads list.</param>
/// <param name="Shared">The shared files, in the order the engine is given them, each with its switch.</param>
/// <param name="MaxHiresScale">The most a hires fix may enlarge; more is refused in words.</param>
/// <param name="ForEditing">What changing a picture needs besides (M45 step 5), or null for a family that isn't used for it. Never part of <paramref name="Shared"/>: a checkpoint draws in Create without it.</param>
public sealed record CheckpointFamily(
    PictureModelKind Kind,
    ImageFamily Family,
    string Id,
    string Name,
    string Folder,
    string UseCase,
    IReadOnlyList<PictureKindFile> Shared,
    double MaxHiresScale,
    CheckpointFamilyEditing? ForEditing = null)
{
    private const long Gb = 1L << 30;

    /// <summary>
    /// A checkpoint above this many bytes does not fit the card beside its text encoder, so the engine keeps it in system
    /// memory and brings it over piece by piece (Krea 2 in BF16: 25.6 GB).
    /// </summary>
    public const long LargerThanCard = 20 * Gb;

    /// <summary>The shared file of a role, or null when the family has none.</summary>
    public PictureKindFile? File(PictureFileRole role) => Shared.FirstOrDefault(f => f.Role == role);

    public PictureKindFile TextEncoder => File(PictureFileRole.TextEncoder)!;
    public PictureKindFile Vae => File(PictureFileRole.Vae)!;

    /// <summary>
    /// What a picture needs of the card and of the PC's memory, by the checkpoint's size. Memory is what Windows can still
    /// commit or free RAM, whichever is smaller (<see cref="PictureKindMemory.CountsCommit"/>): what a program puts on the
    /// card is charged to it. Measured in the app (M45 step 4) with a picture at Normal, then one with a LoRA made 1.5 times
    /// larger: a checkpoint that fits the card took up to 29 GB of it, the BF16 Krea 2 file up to 45 GB.
    /// <b>The engine is always told how much of the card it may use</b> (<c>--max-vram</c>: what is free less 3 GB). It
    /// can't see what other programs hold, and left to itself it filled the card to 23.9 GB even with nothing else on it.
    /// At every limit tried, 9 GB and up, the pictures are the same byte for byte and take at most a third longer.
    /// </summary>
    public PictureKindMemory MemoryFor(long checkpointBytes)
    {
        var host = checkpointBytes > LargerThanCard ? 46 * Gb : 30 * Gb;
        return new PictureKindMemory(FillsCard: true, PlanSwitch: "--max-vram", ReserveBytes: 3 * Gb, WholeCardFreeBytes: WholeCard,
            LeastPlanBytes: 9 * Gb, LeastFreeRamBytes: host, PlanRamBytes: host, CountsCommit: true, AlwaysTold: true);
    }

    /// <summary>With this much of the card free a picture takes what it likes. No chat model fits beside that, so one is always set aside.</summary>
    public const long WholeCard = 21 * Gb;

    /// <summary>The least the card must have free once DOG.ai made way, for any checkpoint of the family.</summary>
    public long LeastRoomBytes => MemoryFor(0).LeastRoomBytes;

    /// <summary>What a checkpoint of this family cannot draw in the request, in plain words, or nothing.</summary>
    public IReadOnlyList<string> Problems(ImageRequest request)
    {
        var problems = new List<string>();
        if (request.ClipSkip is not null) problems.Add($"{Name} checkpoints don’t take clip skip.");
        if (request.FlowShift is not null) problems.Add($"{Name} checkpoints don’t take a flow shift.");
        if (request.Hires is { } hires && hires.Scale > MaxHiresScale)
            problems.Add($"{Name} pictures can be made at most {MaxHiresScale.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)} times larger.");
        return problems;
    }

    /// <summary>
    /// The model for a checkpoint (its path inside the checkpoints folder) with the shared files. The one builder: the
    /// engine keeps a running program only for an equal model.
    /// </summary>
    /// <param name="textEncoder">A kept picture's own, as its path inside <see cref="Folder"/>; null for the pinned one.</param>
    /// <param name="vae">The same for its VAE.</param>
    public ImageModel ModelFor(string imageRoot, string checkpoint, string? textEncoder = null, string? vae = null)
    {
        string In(string relative) => Path.Combine(imageRoot, Folder, relative.Replace('/', Path.DirectorySeparatorChar));
        return new ImageModel(
            Path.Combine(imageRoot, ImageFolders.Checkpoints, checkpoint.Replace('/', Path.DirectorySeparatorChar)),
            Path.Combine(imageRoot, ImageFolders.Loras),
            In(vae ?? Vae.FileName),
            ImagePrediction.Auto,
            Path.Combine(imageRoot, ImageFolders.Upscalers),
            Kind,
            In(textEncoder ?? TextEncoder.FileName),
            File(PictureFileRole.Tokenizer) is { } tokenizer ? In(tokenizer.FileName) : null);
    }

    /// <summary>The path a model gives for a shared file.</summary>
    public static string? PathOf(ImageModel model, PictureFileRole role) => role switch
    {
        PictureFileRole.TextEncoder => model.TextEncoderPath,
        PictureFileRole.Tokenizer => model.TokenizerPath,
        PictureFileRole.Vae => model.VaePath,
        PictureFileRole.Vision => model.VisionPath,
        _ => model.CheckpointPath,
    };

    /// <summary>What a shared file is called in a sentence.</summary>
    public static string RoleName(PictureFileRole role) => role switch
    {
        PictureFileRole.TextEncoder => "text encoder",
        PictureFileRole.Tokenizer => "tokenizer",
        PictureFileRole.Vision => "vision part",
        _ => "VAE",
    };

    /// <summary>Why a picture can't be drawn while a shared file is not on this PC.</summary>
    public string MissingFile(PictureKindFile file) =>
        $"{Name} checkpoints need {(Shared.Count == 2 ? "two" : "three")} shared files, and the {RoleName(file.Role)} ({file.FileName}) isn’t on this PC yet.";

    /// <summary>
    /// Why the picture engine found can't draw this family, or null: an older build than the pin (an install from before
    /// M38 step 2, until <b>Update</b> is pressed) doesn't know the model or the LoRA switch it is started with.
    /// </summary>
    public string? EngineProblem(string? engineTag) =>
        engineTag is null || engineTag == PictureEngine.Tag ? null
        : $"{Name} requires the picture engine {PictureEngine.Tag}. DOG.ai’s copy is {engineTag}, which can’t draw with it. Press **Update** in " +
          Text.ScreenNames.Name(Models.ModelsPlaces.EnginesName) + ".";
}

/// <summary>
/// The files a checkpoint family needs only to change a picture (M45 step 5), in the family's own folder, as a download of
/// their own: while they are missing its checkpoints draw as always.
/// </summary>
public sealed record CheckpointFamilyEditing(string UseCase, IReadOnlyList<PictureKindFile> Files);

/// <summary>
/// Krea 2 and Moss (M45). Files and settings come from M45 step 1's trial on the pinned engine, the card and memory lines
/// from step 4's runs in the app beside another program (docs/PLAN.md). Without a told limit
/// the engine fills the card as if it were alone: beside a program that left it 15 GB, Moss stalled the PC and then
/// <b>took the graphics driver down with Windows</b> (2026-12-27). So a limit is always told
/// (<see cref="CheckpointFamily.MemoryFor"/>); never take it away.
/// </summary>
public static class CheckpointFamilies
{
    private const long Gb = 1L << 30;

    /// <summary>
    /// The one switch all of the families' screens are behind: on since the memory lines were measured in the app (M45 step
    /// 4). Off, the files are recognised, every list of checkpoints and LoRAs leaves them out and Other files says why.
    /// </summary>
    public static bool OnScreens => true;

    /// <summary>The families the screens show: all of them, or none while <see cref="OnScreens"/> is false.</summary>
    public static IReadOnlyList<CheckpointFamily> Shown => OnScreens ? All : [];

    /// <summary>
    /// Krea 2: the Qwen3-VL 4B text encoder and Qwen-Image's VAE (Comfy-Org's Krea 2 repository ships that same file). An
    /// all-in-one checkpoint is drawn with the shared files too: the engine cannot read the text encoder inside it.
    /// </summary>
    public static CheckpointFamily Krea2 { get; } = new(
        PictureModelKind.Krea2, ImageFamily.Krea2, "krea2", "Krea 2", "krea2", "krea2-files",
        [
            new(PictureFileRole.TextEncoder, "Qwen3VL-4B-Instruct-Q8_0.gguf", 4_280_406_144,
                "054721f478bc5fa6beffb7f38eae575d45298f88cbb8d2f83ef675a727863eb1",
                "Qwen/Qwen3-VL-4B-Instruct-GGUF", "Qwen3VL-4B-Instruct-Q8_0.gguf", "Apache 2.0",
                "--llm", [".gguf"], new PictureFileSign(Architecture: "qwen3vl", EmbeddingLength: 2560)),
            PictureKinds.QwenImage.File(PictureFileRole.Vae),
        ],
        MaxHiresScale: 4,
        ForEditing: new("krea2-editing",
        [
            new(PictureFileRole.Vision, "mmproj-Qwen3VL-4B-Instruct-F16.gguf", 836_180_256,
                "256f3a43bd4205ffef48d6b92715e1e70b5b0e9aef06522584967513a9985331",
                "Qwen/Qwen3-VL-4B-Instruct-GGUF", "mmproj-Qwen3VL-4B-Instruct-F16.gguf", "Apache 2.0",
                "--llm_vision", [".gguf"], new PictureFileSign(Architecture: "clip", ProjectionDim: 2560)),
        ]));

    /// <summary>
    /// Moss: the Qwen3.5 9B text encoder with its tokenizer (the engine has another one built in) and FLUX.2's VAE. A hires
    /// fix of ×2 turns skin red to orange (seen in the trial and again in the app with both checkpoints), so ×1.5 is the most.
    /// </summary>
    public static CheckpointFamily Moss { get; } = new(
        PictureModelKind.Moss, ImageFamily.Moss, "moss", "Moss", "moss", "moss-files",
        [
            new(PictureFileRole.TextEncoder, "Qwen3.5-9B-Q8_0.gguf", 9_527_502_048,
                "809626574d0cb43d4becfa56169980da2bb448f2299270f7be443cb89d0a6ae4",
                "unsloth/Qwen3.5-9B-GGUF", "Qwen3.5-9B-Q8_0.gguf", "Apache 2.0",
                "--llm", [".gguf"], new PictureFileSign(Architecture: "qwen35", EmbeddingLength: 4096)),
            new(PictureFileRole.Tokenizer, "qwen3.5-tokenizer.json", 19_989_325,
                "06b9509352d2af50381ab2247e083b80d32d5c0aba91c272ca9ff729b6a0e523",
                "OpenMOSS-Team/MOSS-Image-Base", "tokenizer/tokenizer.json", "Apache 2.0",
                "--tokenizer", [".json"], new PictureFileSign(PinnedOnly: true)),
            PictureKinds.Flux2Klein4B.File(PictureFileRole.Vae),
        ],
        MaxHiresScale: 1.5);

    public static IReadOnlyList<CheckpointFamily> All { get; } = [Krea2, Moss];

    /// <summary>
    /// Start switches after the folders': LoRAs are applied while drawing. Merged into the weights at the start (the
    /// engine's default) an FP8 checkpoint lost up to two thirds of a LoRA's effect, and every LoRA tried left its changed
    /// weights in system memory (free commit fell from 35 to 1.1 GB after three). Without a LoRA the picture is the same
    /// byte for byte.
    /// </summary>
    public static IReadOnlyList<string> Switches { get; } = ["--lora-apply-mode", "forward"];

    public static CheckpointFamily? Of(PictureModelKind kind) => All.FirstOrDefault(f => f.Kind == kind);

    public static CheckpointFamily? Of(ImageFamily? family) => All.FirstOrDefault(f => f.Family == family);

    /// <summary>The family of a recognised checkpoint or LoRA, by its header; null for SDXL's, Anima's and anything else.</summary>
    public static CheckpointFamily? Of(ImageFileVerdict verdict) =>
        verdict.Kind is ImageFileKind.Checkpoint or ImageFileKind.Lora ? Of(verdict.Family) : null;

    /// <summary>True for a recognised checkpoint or LoRA no screen offers yet (<see cref="OnScreens"/>).</summary>
    public static bool HeldBack(ImageFileVerdict verdict) => !OnScreens && Of(verdict) is not null;

    // ---- Recognition: by the file's own tensors, never by its name, its metadata or its card ----

    private static readonly string[] Prefixes = ["model.diffusion_model.", "diffusion_model.", ""];

    /// <summary>The tensor types drawn with in the trial: BF16, and FP8 with or without scales (whose notes are U8 and F32).</summary>
    private static readonly HashSet<string> TriedTypes = new(StringComparer.OrdinalIgnoreCase) { "BF16", "F16", "F32", "F8_E4M3", "U8" };

    private sealed record Sign(CheckpointFamily Family, string Tensor, long[] Shape, string Other, long[] OtherShape, string Block, int Blocks);

    private static readonly Sign[] Signs =
    [
        new(Krea2, "txtfusion.projector.weight", [1, 12], "first.weight", [6144, 64], "blocks.", 28),
        new(Moss, "video_head_modulation.weight", [6144, 3072], "text_embedder.proj.weight", [3072, 4096], "layers.", 42),
    ];

    /// <summary>
    /// What a checkpoint of one of the families is, or null for any other file: one DOG.ai draws with, or one it lists with
    /// why not (another size, a precision never tried).
    /// </summary>
    public static ImageFileVerdict? Checkpoint(SafetensorsHeader header)
    {
        bool Has(string name, long[] shape) => header.Tensors.TryGetValue(name, out var found) && found.SequenceEqual(shape);
        foreach (var sign in Signs)
        {
            if (Prefixes.FirstOrDefault(p => Has(p + sign.Tensor, sign.Shape) && Has(p + sign.Other, sign.OtherShape)) is not { } prefix) continue;
            var name = sign.Family.Name;
            var start = prefix + sign.Block;
            var blocks = header.Tensors.Keys.Where(k => k.StartsWith(start, StringComparison.Ordinal))
                .Select(k => k[start.Length..].Split('.')[0]).Distinct(StringComparer.Ordinal).Count();
            if (blocks != sign.Blocks)
                return new ImageFileVerdict(ImageFileKind.Unusable, $"A {name} model of a size DOG.ai doesn’t know. DOG.ai hasn’t drawn with this kind yet.");
            if (header.Types is { } types && types.Any(t => !TriedTypes.Contains(t)))
                return new ImageFileVerdict(ImageFileKind.Unusable, $"A repacked {name} checkpoint (INT8 or the like). DOG.ai hasn’t drawn with this kind yet. Look for the FP8 or BF16 version.");
            var precision = header.Types?.Contains("F8_E4M3") == true ? ", FP8" : header.Types?.Contains("BF16") == true ? ", BF16" : "";
            return new ImageFileVerdict(ImageFileKind.Checkpoint,
                OnScreens ? $"{name} checkpoint{precision}" : $"A {name} checkpoint{precision}. DOG.ai can’t draw with {name} checkpoints yet.",
                sign.Family.Family);
        }
        return null;
    }

    // Krea 2 calls its attention wq, wk, wv and wo; Moss keeps everything of a layer under "proj". No other family does.
    private static readonly string[] KreaModules = ["attn.wq", "attn.wk", "attn.wv", "attn.wo"];
    private static readonly string[] MossModules = ["proj.qkv", "proj.q", "proj.k", "proj.v", "proj.o", "proj.ffn_down", "proj.ffn_up_gate"];
    private static readonly string[] LoraEnds =
        [".lora_A.weight", ".lora_down.weight", ".lokr_w1", ".lokr_w1_a", ".hada_w1_a"];

    /// <summary>
    /// The family a LoRA was made for, by the parts of the model its tensors name, or null. Both key forms are taken:
    /// ComfyUI's (<c>diffusion_model.blocks.N.attn.wq.lora_A.weight</c>) and kohya's (<c>lora_unet_blocks_N_attn_wq.lora_down.weight</c>).
    /// An ordinary LoRA's width must be the model's too; a LoKr's factors have no width of their own.
    /// </summary>
    public static CheckpointFamily? LoraFamily(SafetensorsHeader header)
    {
        foreach (var (key, shape) in header.Tensors)
        {
            if (LoraEnds.FirstOrDefault(e => key.EndsWith(e, StringComparison.Ordinal)) is not { } end) continue;
            var module = key[..^end.Length];
            var ordinary = end.StartsWith(".lora_", StringComparison.Ordinal);
            if (In(module, "blocks", KreaModules) && (!ordinary || shape is [_, 6144])) return Krea2;
            if (In(module, "layers", MossModules) && (!ordinary || shape is [_, 3072 or 8192])) return Moss;
        }
        return null;

        static bool In(string module, string block, string[] names) =>
            names.Any(n => Ends(module, n)) && (module.Contains(block + ".", StringComparison.Ordinal) || module.Contains(block + "_", StringComparison.Ordinal));

        static bool Ends(string module, string name) =>
            module.EndsWith("." + name, StringComparison.Ordinal) || module.EndsWith("_" + name.Replace('.', '_'), StringComparison.Ordinal);
    }

    /// <summary>What a LoRA of a family is. LoKr was drawn with in the trial and is taken; LoHa was not.</summary>
    public static ImageFileVerdict Lora(CheckpointFamily family, SafetensorsHeader header)
    {
        if (header.Tensors.Keys.Any(k => k.Contains(".hada_", StringComparison.Ordinal)))
            return new ImageFileVerdict(ImageFileKind.Unusable, $"A {family.Name} LyCORIS of the LoHa kind. DOG.ai hasn’t drawn with this kind yet.");
        var lokr = header.Tensors.Keys.Any(k => k.Contains(".lokr_", StringComparison.Ordinal));
        var facts = new LoraFacts(ImageFileRecognizer.Triggers(header.Metadata), ImageFileRecognizer.CommonTags(header.Metadata), family.Family, lokr);
        return new ImageFileVerdict(ImageFileKind.Lora,
            OnScreens ? $"{family.Name} {(lokr ? "LyCORIS" : "LoRA")}" : $"A {family.Name} LoRA. DOG.ai can’t draw with {family.Name} LoRAs yet.",
            family.Family, Lora: facts);
    }

    // ---- What is on this PC ----

    /// <summary>What to tell the owner while a family's shared files are not all here, or null when they are.</summary>
    public static string? Missing(FamilyLook look)
    {
        if (look.Ready) return null;
        var names = look.NotReady.Select(f => "its " + CheckpointFamily.RoleName(f.Role)).ToList();
        var list = names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];
        return look.State == "arriving"
            ? $"{look.Family.Name}’s shared files are still being downloaded ({list})."
            : $"{look.Family.Name} checkpoints need shared files that aren’t on this PC yet ({list}).";
    }
}

/// <summary>A family's shared files as found on this PC (the reading is <c>CheckpointFamilyLibrary.Look</c> in DogAI.Engine).</summary>
public sealed record FamilyLook(CheckpointFamily Family, string? Root, IReadOnlyList<PictureKindFileFound> Files)
{
    /// <summary>Every file there and right: the family's checkpoints can draw.</summary>
    public bool Ready => Files.Count == Family.Shared.Count && Files.All(f => f.State == PictureKindFileState.Ready);

    public IReadOnlyList<PictureKindFileFound> NotReady => [.. Files.Where(f => f.State != PictureKindFileState.Ready)];

    /// <summary>The files there that are not the right ones: deleted first, never downloaded over.</summary>
    public IReadOnlyList<PictureKindFileFound> Wrong => [.. Files.Where(f => f.State == PictureKindFileState.Wrong)];

    /// <summary>The files a download, or a copy from another model's folder, would bring.</summary>
    public IReadOnlyList<PictureFileRole> ToGet => [.. Files.Where(f => f.State == PictureKindFileState.Missing).Select(f => f.Role)];

    /// <summary>"ready", "arriving" (a download brings a file), "incomplete" (some there, or a wrong one) or "none".</summary>
    public string State =>
        Ready ? "ready"
        : Files.Any(f => f.State == PictureKindFileState.Arriving) ? "arriving"
        : Files.Any(f => f.State is PictureKindFileState.Ready or PictureKindFileState.Wrong) ? "incomplete"
        : "none";
}
