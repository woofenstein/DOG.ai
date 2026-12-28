using System.Globalization;
using System.Runtime.CompilerServices;
using DogAI.Core.Models;
using DogAI.Core.Text;

namespace DogAI.Core.Images;

/// <summary>
/// A picture the Edit tab holds (M45 step 5b): the very bytes that are sent, checked by <see cref="EditPicture"/>, where it
/// came from in words, and how often it was edited already (the wear shows from the third edit on). Memory only.
/// </summary>
public sealed record EditSource(byte[] Image, string From, int Width, int Height, int Edits = 0)
{
    /// <summary>A picture to edit, or why these bytes can't be one.</summary>
    public static (EditSource? Source, string? Problem) Of(byte[]? picture, string from, int edits = 0)
    {
        if (picture is null || picture.Length == 0) return (null, EditWords.NotAPicture);
        var plain = EditPicture.Plain(picture);
        if (EditPicture.Problem(plain) is { } problem) return (null, problem);
        var (width, height) = EditPicture.SizeOf(plain)!.Value;
        return (new EditSource(plain, from, width, height, edits), null);
    }

    /// <summary>The picture as a data: address, made once.</summary>
    public string Src => EditWords.Src(Image);
}

/// <summary>One edited picture on the Edit tab, in memory only, with the request that made it (the seed the engine used, the very pictures).</summary>
/// <param name="Edits">How many edits in a row led to it: one more than the picture it was made from.</param>
/// <param name="KeptId">The row it was saved as, once saved.</param>
public sealed record EditTry(int Number, EditRequest Request, byte[] Image, int ImageWidth, int ImageHeight, TimeSpan Took, int Edits, long? KeptId = null)
{
    public string Src => EditWords.Src(Image);

    /// <summary>The row to save: the edit with the pictures it was made from. Add a preview first.</summary>
    public Picture ToKeep() =>
        Picture.OfEdit(PictureOwners.Images, PictureOwners.ImagesOwner, Request, new ImageResult([Image], ImageFormat.Webp, Request.Seed));
}

/// <summary>A saved edit put back on the Edit tab ("Create another like this"): everything it was made with but its seed, which is offered.</summary>
public sealed record EditLike(string Instruction, EditTask Task, EditWay Way, string? Checkpoint, LoraUse? Lora, PictureShape? Shape, EditSource First, EditSource? Second, long Seed)
{
    /// <summary>From a saved edit and its pictures (<see cref="IPictureStore.SourcesAsync"/>); null for a drawn picture, or when a picture it came from is gone.</summary>
    public static EditLike? Of(Picture picture, IReadOnlyList<byte[]> sources)
    {
        if (picture.EditTask is not { } task || EditWays.Of(picture.Kind) is not { } way || picture.ToEdit(sources) is not { } edit) return null;
        if (sources.Count == 0 || EditSource.Of(sources[0], EditWords.FromSavedEdit).Source is not { } first) return null;
        var second = sources.Count > 1 ? EditSource.Of(sources[1], EditWords.FromSavedEdit).Source : null;
        if (sources.Count > 1 && second is null) return null;
        var shape = task == EditTask.NewScene ? Enum.GetValues<PictureShape>().Cast<PictureShape?>().FirstOrDefault(s => EditSize.ForScene(s!.Value) == (picture.Width, picture.Height)) : null;
        return new EditLike(edit.Instruction, task, way, edit.Checkpoint, edit.Lora, shape, first, second, picture.Seed);
    }
}

/// <summary>
/// The Edit tab while DOG.ai is open (M45 step 5b): the picture to edit, a second one, the words, the edited pictures and an
/// edit in progress. Memory only, as <see cref="ImagesSession"/> is: a picture, or a word, reaches the disk only inside a
/// saved edit (<see cref="EditTry.ToKeep"/>, then <see cref="IPictureStore.AddAsync"/>).
/// </summary>
public sealed class EditSession
{
    /// <summary>The most edited pictures held at once. The oldest goes first, never the one shown.</summary>
    public const int Max = 16;

    // As in ImagesSession: changed only under _gate, and readers get a list that never changes afterwards.
    private readonly object _gate = new();
    private readonly List<EditTry> _tries = [];
    private volatile IReadOnlyList<EditTry> _shown = [];
    private volatile EditTry? _selected;
    private CancellationTokenSource? _cts;
    private int _number, _run;

    /// <summary>Raised on every change. May come from a background thread.</summary>
    public event Action? Changed;

    /// <summary>What is typed. Sent as it is, never saved by itself.</summary>
    public string Instruction { get; private set; } = "";

    /// <summary>The picture to edit (Before), or null.</summary>
    public EditSource? Source { get; private set; }

    /// <summary>The second picture, whose person goes into the first; null for none.</summary>
    public EditSource? Second { get; private set; }

    /// <summary>The seed of the saved edit put back, until another picture is chosen or made: what <b>Same seed</b> takes meanwhile.</summary>
    public long? Offered { get; private set; }

    /// <summary>True after a picture was put on the tab and until an edit of it is made or picked: After then shows nothing.</summary>
    private bool _fresh;

    public IReadOnlyList<EditTry> Tries => _shown;

    /// <summary>The edited picture shown as After: the one picked, else the newest; null while a newly chosen picture waits for its first edit.</summary>
    public EditTry? Selected
    {
        get
        {
            if (_fresh) return null;
            var (all, picked) = (_shown, _selected);
            return picked is not null && all.Contains(picked) ? picked : all.LastOrDefault();
        }
    }

    public bool IsEditing => _cts is not null;

    /// <summary>The engine's last report, or null before the first.</summary>
    public ImageProgress? Progress { get; private set; }

    public void Type(string instruction)
    {
        if (Instruction == (instruction ?? "")) return;
        Instruction = instruction ?? "";
        Changed?.Invoke();
    }

    /// <summary>Puts a picture on the tab as the one to edit. False while an edit is being made: its picture stays.</summary>
    public bool Hold(EditSource source)
    {
        if (IsEditing) return false;
        Source = source;
        Offered = null;
        _fresh = true;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Puts a second picture on the tab, or (null) takes it away.</summary>
    public bool HoldSecond(EditSource? second)
    {
        if (IsEditing) return false;
        Second = second;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Puts a saved edit's pictures and words back.</summary>
    public bool PutBack(EditLike like)
    {
        if (IsEditing) return false;
        (Source, Second, Instruction, _fresh) = (like.First, like.Second, like.Instruction, true);
        Offered = like.Seed >= 0 ? like.Seed : null;
        Changed?.Invoke();
        return true;
    }

    /// <summary>"Edit this one again": the edited picture becomes the one to edit.</summary>
    public bool Again(EditTry made) =>
        EditSource.Of(made.Image, EditWords.FromEdit(made.Number), made.Edits).Source is { } source && Hold(source);

    public void Select(EditTry shown)
    {
        _selected = shown;
        Offered = null;
        _fresh = false;
        Changed?.Invoke();
    }

    /// <summary>
    /// The request for what is on the tab. The first picture is always the first one sent and the second the second, so
    /// "the second picture" in the owner's words means the one the screen calls so; the second goes only with a way and a
    /// task that take one (<see cref="EditWords.TakesSecond"/>).
    /// </summary>
    public EditRequest Request(EditWay way, EditTask task, PictureShape shape, long seed, string? checkpoint, LoraUse? lora)
    {
        IReadOnlyList<byte[]> sources = Source is not { } first ? [] : Second is { } second && EditWords.TakesSecond(way, task) ? [first.Image, second.Image] : [first.Image];
        var (width, height) = task == EditTask.NewScene ? EditSize.ForScene(shape) : Source is { } s ? EditSize.For(s.Width, s.Height) : (0, 0);
        return new EditRequest(Instruction, sources, task, way.Kind, width, height, seed, way.Family is null ? null : checkpoint, way.Family is null ? null : lora);
    }

    public void Cancel() => _cts?.Cancel();

    /// <summary>Makes the edit through the engine (the graphics-card coordinator in the app) and puts it on the strip.</summary>
    /// <exception cref="InvalidOperationException">Another edit is in progress, or the request has a problem.</exception>
    public async Task<EditTry> MakeAsync(IImageEngine engine, ImageModel model, EditRequest request, CancellationToken ct = default)
    {
        if (request.Problems() is { Count: > 0 } problems) throw new InvalidOperationException(string.Join(" ", problems));
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (Interlocked.CompareExchange(ref _cts, cts, null) is not null)
        {
            cts.Dispose();
            throw new InvalidOperationException("A picture is already being edited.");
        }
        var run = ++_run;
        var edits = (Source?.Edits ?? 0) + 1;
        try
        {
            Progress = null;
            Changed?.Invoke();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            if (engine.Model != model) await engine.LoadAsync(model, cts.Token).ConfigureAwait(false);
            var reporter = new Reporter(p =>
            {
                if (run != _run || _cts is null) return;
                Progress = p;
                Changed?.Invoke();
            });
            var result = await engine.EditAsync(request, reporter, cts.Token).ConfigureAwait(false);
            var image = result.Images[0];
            var size = WebpInfo.Read(image);
            var made = new EditTry(Interlocked.Increment(ref _number), request with { Seed = result.Seed }, image, size?.Width ?? 0, size?.Height ?? 0, clock.Elapsed, edits);
            lock (_gate)
            {
                _tries.Add(made);
                while (_tries.Count > Max) _tries.RemoveAt(0);
                _selected = made;
                Offered = null;
                _fresh = false;
                _shown = [.. _tries];
            }
            return made;
        }
        finally
        {
            Interlocked.CompareExchange(ref _cts, null, cts);
            cts.Dispose();
            Progress = null;
            Changed?.Invoke();
        }
    }

    /// <summary>Marks an edited picture as saved.</summary>
    public void Kept(EditTry kept, long id) => Change(t => t.Number == kept.Number, t => t with { KeptId = id });

    /// <summary>A saved picture was removed: an edit saved as that row can be saved again.</summary>
    public void Unkept(long id) => Change(t => t.KeptId == id, t => t with { KeptId = null });

    private void Change(Func<EditTry, bool> which, Func<EditTry, EditTry> to)
    {
        lock (_gate)
        {
            for (var i = 0; i < _tries.Count; i++)
            {
                if (!which(_tries[i])) continue;
                var was = _tries[i];
                _tries[i] = to(was);
                if (ReferenceEquals(_selected, was)) _selected = _tries[i];
            }
            _shown = [.. _tries];
        }
        Changed?.Invoke();
    }

    private sealed class Reporter(Action<ImageProgress> report) : IProgress<ImageProgress>
    {
        public void Report(ImageProgress value) => report(value);
    }
}

/// <summary>
/// What the Edit tab remembers between runs (a part of <see cref="ImagesMemory"/>'s document): the choices of its side
/// panel, never a word typed or a picture. The LoRA is remembered per task, since one LoRA is made for one of them.
/// </summary>
public sealed record EditChoices(string? Way = null, EditTask Task = EditTask.Change, PictureShape Shape = PictureShape.Tall, string? Checkpoint = null,
    LoraUse? ChangeLora = null, LoraUse? SceneLora = null)
{
    public static EditChoices None { get; } = new();

    public LoraUse? LoraFor(EditTask task) => task == EditTask.NewScene ? SceneLora : ChangeLora;

    public EditChoices With(EditTask task, LoraUse? lora) => task == EditTask.NewScene ? this with { SceneLora = lora } : this with { ChangeLora = lora };

    /// <summary>As read from a document: anything that could not have been saved is left out.</summary>
    public static EditChoices Clean(EditChoices? read)
    {
        if (read is null) return None;
        static LoraUse? Use(LoraUse? l) => l is not null && ImageRequest.IsSafeRelativePath(l.Path) && l.Strength is >= -5 and <= 5 ? l with { Path = ImageModelCatalog.Normalise(l.Path) } : null;
        return new EditChoices(EditWays.All.FirstOrDefault(w => w.Id == read.Way)?.Id,
            Enum.IsDefined(read.Task) ? read.Task : EditTask.Change, Enum.IsDefined(read.Shape) ? read.Shape : PictureShape.Tall,
            ImageRequest.IsSafeRelativePath(read.Checkpoint) ? ImageModelCatalog.Normalise(read.Checkpoint!) : null, Use(read.ChangeLora), Use(read.SceneLora));
    }
}

/// <summary>The Edit tab's fold ids and words. DOG.ai adds none of them to what is sent (the owner, 2026-12-27).</summary>
public static class EditWords
{
    public const string TaskFold = "edit-task", ModelFold = "edit-model", LoraFold = "edit-lora", SecondFold = "edit-second", ShapeFold = "edit-shape", SeedFold = "edit-seed";

    /// <summary>The side panel's groups in order, all open at the start.</summary>
    public static readonly IReadOnlyList<(string Id, string Title)> Folds =
        [(TaskFold, "What to do"), (ModelFold, "Model"), (LoraFold, "LoRA"), (SecondFold, "Second picture"), (ShapeFold, "Shape"), (SeedFold, "Seed")];

    public static string Title(string fold) => Folds.First(f => f.Id == fold).Title;

    public static string TaskName(EditTask task) => task == EditTask.NewScene ? "Put this person in a new scene" : "Change this picture";

    /// <summary>The same for the pill of a closed group.</summary>
    public static string TaskShort(EditTask task) => task == EditTask.NewScene ? "New scene" : "Change";

    public static string TaskAbout(EditTask task) => task == EditTask.NewScene
        ? "DOG.ai takes only the person from the picture. You describe everything else."
        : "Everything you don’t name stays as it is.";

    public static string Placeholder(EditTask task) => task == EditTask.NewScene
        ? "The new scene, e.g. Show this man hiking on a mountain ridge, wearing an orange jacket"
        : "What to change, e.g. Make it winter, with snow on the roofs";

    /// <summary>
    /// Whether a second picture goes along. Tried only as "put the person of the second picture into the first" (4 of 4 and
    /// 3 of 4), which is a change of the first picture, and never with Krea 2 (0 of 4).
    /// </summary>
    public static bool TakesSecond(EditWay way, EditTask task) => way.MaxSources > 1 && task == EditTask.Change;

    public const string SecondAbout = "Someone to put into your picture. Call them “the woman from the second picture”.";

    public const string SceneFromPicture = "To use a picture as the scene, choose it as the picture to edit and pick **Change this picture**. Then add the person under **Second picture**.";

    /// <summary>On the screen only: the words are the owner's own (the owner, 2026-12-27).</summary>
    public const string KreaStyle = "Start with the picture’s style, like “An anime illustration”, or a drawn person may turn into a photo.";

    public const string KreaClothes = "Clothes and things the person holds may come along. Say what they wear in the new scene to change that.";

    /// <summary>After how many edits in a row the wear is said.</summary>
    public const int WornAfter = 3;

    public static string? Worn(EditSource? source) => source is { Edits: >= WornAfter } s
        ? $"This picture has been edited {s.Edits} times in a row. Colors get harder with each edit." : null;

    public const string FromFile = "From a file", FromCreate = "From Create", FromSaved = "A saved picture", FromSavedEdit = "From the saved edit",
        FromPortrait = "A portrait", FromStory = "A story picture", FromChat = "A chat picture";

    public static string FromEdit(int number) => $"Edit {number}";

    public static string BeforeMeta(EditSource s) => $"{s.From} · {s.Width} × {s.Height}";

    public static string Meta(EditTry t, string? checkpoint) =>
        $"Edit {t.Number} · {t.ImageWidth} × {t.ImageHeight} · seed {t.Request.Seed.ToString(CultureInfo.InvariantCulture)} · {ModelName(t.Request.Way, checkpoint)} · {ImagesPanels.Seconds(t.Took)}" +
        (t.KeptId is null ? "" : " · saved");

    /// <summary>"FLUX.2 klein 4B", or for a checkpoint "Krea 2 (its name)".</summary>
    public static string ModelName(PictureModelKind way, string? checkpoint) =>
        EditWays.Of(way) is not { } w ? "" : w.Family is null || checkpoint is null ? w.Name : $"{w.Name} ({ImagesPanels.CheckpointName(checkpoint)})";

    /// <summary>What an edit in progress says.</summary>
    public static string Doing(ImageProgress? p, EditWay way) => p?.Stage switch
    {
        null => "Starting…",
        "preparing" => $"Reading the picture and your words (the first edit also loads {way.Name}, up to a minute)…",
        "sampling" => $"Editing, step {p.Step} of {p.TotalSteps}…",
        _ => "Finishing the picture…",
    };

    public static string About(EditWay way) => way.Kind switch
    {
        PictureModelKind.QwenImageEdit => "The most accurate, about 15 seconds an edit.",
        PictureModelKind.Flux2Klein4B => "The fastest, about 5 seconds an edit. It needs the least memory.",
        _ => "Uses your own Krea 2 checkpoint with a LoRA made for editing.",
    };

    public static string AboutMore(EditWay way) => (way.Kind switch
    {
        PictureModelKind.QwenImageEdit => "In DOG.ai’s trial 20 of 20 changes were right, and 20 of 20 people stayed the same in a new scene.",
        PictureModelKind.Flux2Klein4B => "In DOG.ai’s trial 18 of 20 changes were right, and 17 of 20 people stayed the same in a new scene.",
        _ => "In DOG.ai’s trial 16 of 20 changes were right, and 11 to 13 of 20 people stayed the same in a new scene.",
    }) + " DOG.ai sets the chat model aside for each edit.";

    /// <summary>What a way still needs before it can edit, or null when it can. The place to get it is linked beside it.</summary>
    /// <param name="checkpoints">How many checkpoints of its family are here (Krea 2).</param>
    public static string? Missing(EditWayLook look, int checkpoints)
    {
        if (look.Files.Any(f => f.State == PictureKindFileState.Arriving)) return $"{look.Way.Name} is still downloading.";
        if (look.Way.Family is { } family && checkpoints == 0) return $"{family.Name} requires a checkpoint of your own, and there’s none on this PC.";
        if (look.Ready) return null;
        var missing = look.Way.Files.Where(f => look.NotReady.Any(o => o.Role == f.Role)).ToList();
        return look.Files.All(f => f.State == PictureKindFileState.Missing) ? $"{look.Way.Name} isn’t on this PC."
            : $"{look.Way.Name} isn’t complete. {(missing.Count == 1 ? "This file is" : "These files are")} missing or wrong: {Names(missing)}.";
    }

    public const string NoneHere = "No model that can edit pictures is ready on this PC.";

    /// <summary>In place of a LoRA finder with nothing in it.</summary>
    public static string NoLora(EditTask task) => $"None of your Krea 2 LoRAs is set to {(task == EditTask.NewScene ? "put a person in a new scene" : "change a picture")}.";

    public static string NoLoraMore => $"Open a LoRA’s **Settings** in {ScreenNames.Name(ModelsPlaces.LorasName)} and pick what it’s for under **Used for**.";

    public const string NotAPicture = "That isn’t a picture DOG.ai can open.";
    public const string Gone = "That picture isn’t there anymore.";
    public const string Busy = "A picture is being edited. Wait for it, or cancel it on the **Edit** tab.";
    public const string CreateBusy = "A picture is being generated on the **Create** tab. Wait for it, or cancel it there.";

    /// <summary>After a saved edit was put back.</summary>
    public static string PutBack(EditLike like) =>
        $"The saved edit’s picture, words and settings are back, with a new seed. For the same picture, press **Same seed** under **Seed** first (seed {like.Seed.ToString(CultureInfo.InvariantCulture)}).";

    /// <summary>Why a saved edit can't be put back when its model, checkpoint or LoRA is gone.</summary>
    public static string LikeModelGone(EditWay way) => $"This picture was edited with {way.Name}, which isn’t ready on this PC. Get it in {ScreenNames.Name(ModelsPlaces.GetPicturesName)}.";
    public static string LikeCheckpointGone(string? checkpoint) => $"This picture’s checkpoint ({ScreenNames.Value(ImagesPanels.CheckpointName(checkpoint))}) isn’t in the checkpoints folder anymore.";
    public static string LikeLoraGone(string name) => $"This picture’s LoRA ({ScreenNames.Value(name)}) isn’t in the LoRA folder anymore.";

    // ---- Used for, in a LoRA's Settings ----

    public static string UseName(LoraUseFor use) => use switch
    {
        LoraUseFor.ChangingAPicture => "Changing a picture",
        LoraUseFor.PersonInANewScene => "Putting a person in a new scene",
        _ => "Generating pictures",
    };

    /// <summary>Beside a LoRA's facts in the list; null for one to draw with, which is what a LoRA is anyway.</summary>
    public static string? UseFact(LoraUseFor use) => use switch
    {
        LoraUseFor.ChangingAPicture => "for changing a picture",
        LoraUseFor.PersonInANewScene => "for a person in a new scene",
        _ => null,
    };

    // ---- The downloads ----

    /// <summary>The files a way brings of its own: for a family only the part for editing, since the shared ones have their own row.</summary>
    public static IReadOnlyList<PictureKindFile> OwnFiles(EditWay way) => way.Family?.ForEditing?.Files ?? way.Files;

    public static string DownloadTitle(EditWay way) => way.Family is { } family ? $"{family.Name} for editing" : way.Name;

    public static string DownloadBlurb(EditWay way) => way.Family is { } family
        ? $"The part that lets {family.Name} see the picture you edit. Editing also needs a LoRA made for it."
        : "Changes a picture, or puts its person in a new scene.";

    private static long Least(EditWay way) => way.LeastPlanBytes + (3L << 30);

    /// <summary>Whether this PC's card can hold the way at all, judged as every picture model's offer is.</summary>
    public static bool Offered(EditWay way, long? cardBytes) =>
        cardBytes is { } total && total - Video.VideoMemory.WindowsHolds + Video.VideoMemory.CardSizeSlack >= Least(way);

    /// <summary>What an edit requires, beside its download. More memory than the PC has in all is said by <see cref="RamWarning"/>.</summary>
    public static string FitText(EditWay way, long? cardBytes)
    {
        var least = $"{(Least(way) + Video.VideoMemory.WindowsHolds) >> 30} GB";
        return cardBytes is not { } total ? $"Requires an NVIDIA graphics card with {least} or more. No graphics card was found on this PC."
            : !Offered(way, total) ? $"Requires a graphics card with {least} or more. This one has {Sizes.Gb(total)}."
            : $"Each edit requires {Sizes.Gb(Least(way))} of free graphics memory and {Sizes.Gb(way.HostBytes)} of free memory (RAM).";
    }

    public static string? RamWarning(EditWay way, long ramBytes) => ramBytes <= 0 || ramBytes >= way.HostBytes ? null
        : $"This PC has {Sizes.Gb(ramBytes)} of memory (RAM), less than an edit with {way.Name} requires.";

    /// <summary>What a download would fetch; files another picture model already has are copied.</summary>
    public static string SizeLine(EditWay way, IReadOnlyCollection<PictureFileRole> toGet, IReadOnlyCollection<PictureFileRole> copyable)
    {
        var own = OwnFiles(way);
        var get = own.Where(f => toGet.Contains(f.Role)).ToList();
        if (get.Count == 0) return $"{Files(own.Count)} · {Sizes.Gb(own.Sum(f => f.Bytes))}";
        var fetch = get.Where(f => !copyable.Contains(f.Role)).ToList();
        var line = fetch.Count == 0 ? "Nothing to download." : $"{Files(fetch.Count)} · {Sizes.Gb(fetch.Sum(f => f.Bytes))} to download";
        return fetch.Count == get.Count ? line : $"{line.TrimEnd('.')}. DOG.ai copies the {Names(get.Where(f => copyable.Contains(f.Role)))} from another picture model’s folder.";

        static string Files(int count) => count == 1 ? "1 file" : $"{count} files";
    }

    public static string DownloadLabel(EditWay way, IReadOnlyCollection<PictureFileRole> toGet, IReadOnlyCollection<PictureFileRole> copyable) =>
        toGet.Count > 0 && toGet.All(copyable.Contains) ? "Copy the files"
        : toGet.Count == OwnFiles(way).Count || toGet.Count == 0 ? "Download" : toGet.Count == 1 ? "Download the missing file" : "Download the missing files";

    public static string StateLine(EditWay way, IReadOnlyList<PictureKindFileFound> own) =>
        own.All(f => f.State == PictureKindFileState.Ready) ? own.Count == 1 ? "Ready. The file is here and correct." : $"Ready. All {(own.Count == 5 ? "five" : own.Count)} files are here and correct."
        : own.Any(f => f.State == PictureKindFileState.Arriving) ? "Downloading. Progress is in the downloads button above."
        : $"Not complete: {Names(way.Files.Where(f => own.Any(o => o.Role == f.Role && o.State != PictureKindFileState.Ready)))} {(own.Count(f => f.State != PictureKindFileState.Ready) == 1 ? "is" : "are")} missing or not the right file.";

    public static string DeleteAbout(EditWay way) => way.Family is { } family
        ? $"{family.Name} can’t edit pictures until it’s here again. Your checkpoints go on generating pictures, and LoRAs and saved pictures stay."
        : "Saved pictures stay. You can download the files again later.";

    public const string DeleteWhileDrawing = "A picture is being made. Delete when it has finished.";
    public static string DeleteWhileDownloading(EditWay way) => $"{DownloadTitle(way)} is in the download list. Cancel it there (the downloads button above) to delete.";

    /// <summary>A file's state on Installed › Pictures, in the words the other sets there use.</summary>
    public static string HereWord(PictureKindFileState state) => state switch
    {
        PictureKindFileState.Ready => "Installed",
        PictureKindFileState.Arriving => "Downloading",
        PictureKindFileState.Wrong => "Not the right file",
        _ => "Missing",
    };

    private static string Names(IEnumerable<PictureKindFile> files) => Video.VideoDownloads.Join(files.Select(f => PictureKindDownloads.TitleOf(f.Role) is "VAE" ? "VAE" : PictureKindDownloads.TitleOf(f.Role) is "Speed LoRA" ? "speed LoRA" : PictureKindDownloads.TitleOf(f.Role).ToLowerInvariant()));

    private static readonly ConditionalWeakTable<byte[], string> Addresses = new();

    /// <summary>A picture's data: address by what its bytes are, made once per picture.</summary>
    public static string Src(byte[] image) => Addresses.GetValue(image, static i =>
        $"data:image/{(PngInfo.Read(i) is not null ? "png" : JpegInfo.Read(i) is not null ? "jpeg" : "webp")};base64,{Convert.ToBase64String(i)}");
}
