using DogAI.Core.Images;
using DogAI.Core.Models;
using DogAI.Core.Search;
using DogAI.Core.Settings;

namespace DogAI.Tests;

/// <summary>M45 step 5b: the Edit tab's session (memory only), what it sends, what it remembers, and the places that lead to it. Nothing here draws.</summary>
public class EditTabTests
{
    /// <summary>Blazor compares keys across every sibling, whatever component they are on: two of the same took Installed › Pictures down (M45 step 5b).</summary>
    [Fact]
    public void Two_lists_on_installed_pictures_never_share_a_key()
    {
        var page = Src("DogAI.UI", "Components", "Models", "ImagesTab.razor");
        Assert.Contains("<FamilyShared @key=\"family.Id\"", page);
        Assert.Contains("<EditFiles @key=\"@($\"edit-{way.Id}\")\"", page);
        Assert.Empty(CheckpointFamilies.All.Select(f => f.Id).Intersect(EditWays.All.Select(w => $"edit-{w.Id}")));
    }

    private static string Src(params string[] parts) => File.ReadAllText(Path.Combine([TestPaths.Repo, "src", .. parts])).Replace("\r\n", "\n");
    private static readonly byte[] Wide = KeptPictureTests.Webp(1216, 832), Tall = KeptPictureTests.Webp(832, 1216, seed: 2);

    private static EditSession With(byte[] picture, string words = "Make it winter.")
    {
        var session = new EditSession();
        Assert.True(session.Hold(EditSource.Of(picture, EditWords.FromSaved).Source!));
        session.Type(words);
        return session;
    }

    [Fact]
    public void The_words_are_sent_as_typed_and_the_pictures_in_the_order_shown()
    {
        var session = With(Wide, "  Make it \"winter\". ");
        session.HoldSecond(EditSource.Of(Tall, EditWords.FromFile).Source);
        foreach (var way in new[] { EditWays.QwenImageEdit, EditWays.Klein4B })
        {
            var change = session.Request(way, EditTask.Change, PictureShape.Tall, 7, "own/k.safetensors", new LoraUse("own/edit.safetensors"));
            Assert.Equal("  Make it \"winter\". ", change.Instruction);
            Assert.Equal([Wide, Tall], change.Sources);
            Assert.Equal((1216, 832), (change.Width, change.Height));
            Assert.Null(change.Checkpoint);
            Assert.Null(change.Lora);
            Assert.Empty(change.Problems());
            // A new scene takes the person alone, at the shape chosen.
            var scene = session.Request(way, EditTask.NewScene, PictureShape.Tall, -1, null, null);
            Assert.Equal([Wide], scene.Sources);
            Assert.Equal((832, 1216), (scene.Width, scene.Height));
        }
        var krea = session.Request(EditWays.Krea2, EditTask.Change, PictureShape.Tall, 7, "own/k.safetensors", new LoraUse("own/edit.safetensors", 0.9));
        Assert.Equal([Wide], krea.Sources);
        Assert.Equal("own/k.safetensors", krea.Checkpoint);
        Assert.Equal(0.9, krea.Lora!.Strength);
        Assert.Empty(krea.Problems());
    }

    [Fact]
    public async Task An_edit_goes_through_the_engine_and_each_one_in_a_row_is_counted()
    {
        var session = With(Wide);
        var engine = new FakeEditEngine();
        var model = EditWays.Klein4B.ModelFor(@"C:\models\image", null);
        for (var n = 1; n <= 3; n++)
        {
            Assert.Null(EditWords.Worn(session.Source));
            var made = await session.MakeAsync(engine, model, session.Request(EditWays.Klein4B, EditTask.Change, PictureShape.Tall, -1, null, null));
            Assert.Same(made, session.Selected);
            Assert.Equal((n, n), (made.Number, made.Edits));
            Assert.Equal(FakeEditEngine.Seed, made.Request.Seed);
            Assert.True(session.Again(made));
            Assert.Null(session.Selected); // After waits for the next edit
            Assert.Same(made.Image, session.Source!.Image);
        }
        Assert.Contains("3 times", EditWords.Worn(session.Source));
        Assert.Equal([model], engine.Loaded);
        Assert.Equal(3, session.Tries.Count);
        // What is saved is the edit whole: the picture it was made from and the seed the engine used.
        var row = session.Tries[0].ToKeep();
        Assert.Empty(row.Problems());
        Assert.Equal(EditTask.Change, row.EditTask);
        Assert.Equal([Wide], row.Sources!);
        session.Kept(session.Tries[0], 12);
        Assert.Equal(12, session.Tries[0].KeptId);
        session.Unkept(12);
        Assert.Null(session.Tries[0].KeptId);
    }

    [Fact]
    public async Task While_an_edit_is_made_its_picture_stays_and_cancel_ends_it()
    {
        var session = With(Wide);
        var engine = new FakeEditEngine { Hold = new TaskCompletionSource() };
        var request = session.Request(EditWays.Klein4B, EditTask.Change, PictureShape.Tall, -1, null, null);
        var making = session.MakeAsync(engine, EditWays.Klein4B.ModelFor(@"C:\m", null), request);
        Assert.True(session.IsEditing);
        Assert.False(session.Hold(EditSource.Of(Tall, "x").Source!));
        Assert.False(session.HoldSecond(null));
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.MakeAsync(engine, EditWays.Klein4B.ModelFor(@"C:\m", null), request));
        session.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => making);
        Assert.False(session.IsEditing);
        Assert.Empty(session.Tries);
        Assert.Same(Wide, session.Source!.Image);
    }

    [Fact]
    public async Task A_saved_edit_comes_back_with_everything_and_sends_the_same_request_with_its_own_seed()
    {
        var request = new EditRequest("Show this man on a ridge.", [Tall], EditTask.NewScene, PictureModelKind.Krea2, 1216, 832, 7100, "own/k.safetensors", new LoraUse("own/identity.safetensors", 0.8));
        var row = Picture.OfEdit(PictureOwners.Images, PictureOwners.ImagesOwner, request, new ImageResult([Wide], ImageFormat.Webp, 7100));
        var like = EditLike.Of(row, [Tall])!;
        var session = new EditSession();
        Assert.True(session.PutBack(like));
        Assert.Equal(7100, session.Offered);
        Assert.Equal(PictureShape.Wide, like.Shape);
        var again = session.Request(like.Way, like.Task, like.Shape!.Value, session.Offered!.Value, like.Checkpoint, like.Lora);
        Assert.Equal(request with { Sources = again.Sources }, again);
        Assert.Equal(request.Sources, again.Sources);
        // Another picture chosen: its seed is no longer offered.
        session.Hold(EditSource.Of(Wide, "x").Source!);
        Assert.Null(session.Offered);
        Assert.Null(EditLike.Of(row, []));
        await Task.CompletedTask;
    }

    [Fact]
    public void An_edit_is_never_upscaled_or_drawn_from_its_words()
    {
        var krea = new EditRequest("Make it winter.", [Wide], EditTask.Change, PictureModelKind.Krea2, 1216, 832, 7, "own/k.safetensors", new LoraUse("own/edit.safetensors"));
        var row = Picture.OfEdit(PictureOwners.Images, PictureOwners.ImagesOwner, krea, new ImageResult([Wide], ImageFormat.Webp, 7));
        Assert.Null(UpscaleSource.Of(row));
        Assert.NotNull(UpscaleSource.KindProblemOf(row));
        var meta = ImagesPanels.KeptMeta(row, new DateTime(2026, 12, 28, 9, 0, 0));
        Assert.Contains("edited with Krea 2 (k)", meta);
        Assert.DoesNotContain("guidance", meta);
        // Saved pictures sends an edit to the Edit tab before anything reads it as a prompt.
        var page = Src("DogAI.UI", "Pages", "ImagesMake.razor");
        var like = page[page.IndexOf("Task<string?> LikeFromKeptAsync", StringComparison.Ordinal)..];
        Assert.True(like.IndexOf("if (picture.EditTask is not null) return await LikeEditAsync(picture);", StringComparison.Ordinal) is > 0 and var first && first < like.IndexOf("PutBackAsync(picture)", StringComparison.Ordinal));
    }

    [Fact]
    public void Saved_pictures_waits_for_the_pages_first_look_before_it_calls_a_model_gone()
    {
        // The tab shows while the page still reads which models are here: a press before that said a model's files, or a
        // checkpoint, weren't on this PC anymore (seen in the app right after a start, M45 step 6).
        var page = Src("DogAI.UI", "Pages", "ImagesMake.razor").ReplaceLineEndings("\n");
        foreach (var method in new[] { "LikeFromKeptAsync", "WriteFromKeptAsync" })
            Assert.Contains($"Task<string?> {method}(Picture picture)\n    {{\n        await _loading;\n", page);
    }

    [Fact]
    public async Task The_choices_are_remembered_and_nothing_typed_or_chosen_as_a_picture_is()
    {
        var store = new MemoryDocumentStore();
        var memory = new ImagesMemory(store);
        await memory.LoadAsync();
        Assert.Equal(EditChoices.None, memory.Edit);
        var chosen = new EditChoices("krea2", EditTask.NewScene, PictureShape.Wide, "own/k.safetensors").With(EditTask.NewScene, new LoraUse("own/id.safetensors", 0.8)).With(EditTask.Change, new LoraUse("own/edit.safetensors"));
        await memory.SaveEditAsync(chosen);
        var again = new ImagesMemory(store);
        await again.LoadAsync();
        Assert.Equal(chosen, again.Edit);
        Assert.Equal(0.8, again.Edit.LoraFor(EditTask.NewScene)!.Strength);
        // Damaged choices are left out one by one.
        Assert.Equal(new EditChoices(), EditChoices.Clean(new EditChoices("gone", (EditTask)9, (PictureShape)9, @"C:\x.safetensors", new LoraUse(@"..\x.safetensors"))));
        Assert.DoesNotContain(typeof(EditChoices).GetProperties(), p => p.PropertyType == typeof(byte[]) || p.Name is "Instruction" or "Words");
        // The session has nothing to write with.
        Assert.Empty(typeof(EditSession).GetConstructors().Single().GetParameters());
    }

    [Fact]
    public void Edit_is_a_tab_of_the_images_page_and_beside_animate_wherever_that_is()
    {
        Assert.Equal(["Create", "Edit", "Saved pictures"], ImagesPanels.Tabs.Select(t => t.Title));
        Assert.Contains(QuickJump.Find([], "edit picture"), t => t.Route == ImagesPanels.EditAddress);
        Assert.Contains("@page \"/images/edit\"", Src("DogAI.UI", "Pages", "ImagesMake.razor"));
        foreach (var (path, id) in new[]
        {
            ("Pages/ImagesMake.razor", "images-edit"), ("Components/Images/KeptPictures.razor", "kept-edit"), ("Components/Images/MessagePictures.razor", "picture-edit"),
            ("Pages/CharacterEditor.razor", "portrait-edit"), ("Pages/Personas.razor", "portrait-edit"),
        }) Assert.Contains($"<EditButton Id=\"{id}\"", Src(["DogAI.UI", .. path.Split('/')]));
        // Leaving Images ends an edit, as it ends a picture being generated.
        Assert.Contains("Edits.Cancel();", Src("DogAI.UI", "Pages", "ImagesMake.razor"));
    }

    [Fact]
    public void The_screen_says_what_the_owner_decided_and_adds_nothing_to_the_words()
    {
        var tab = Src("DogAI.UI", "Components", "Images", "EditTab.razor");
        Assert.Contains("@EditWords.KreaStyle", tab);
        Assert.Contains("“An anime illustration”", EditWords.KreaStyle);
        foreach (var line in (string[])[ EditWords.KreaStyle, EditWords.SecondAbout, EditWords.TaskAbout(EditTask.NewScene), EditWords.TaskAbout(EditTask.Change), .. EditWays.All.Select(EditWords.About) ])
            Assert.True(line.Length <= 105, line);
        // No warning about what Krea 2 may draw and no license line for it (the owner, 2026-12-27).
        foreach (var text in new[] { EditWords.About(EditWays.Krea2), EditWords.AboutMore(EditWays.Krea2), EditWords.DownloadBlurb(EditWays.Krea2) })
            foreach (var word in new[] { "nud", "explicit", "license", "rating" }) Assert.DoesNotContain(word, text, StringComparison.OrdinalIgnoreCase);
        Assert.False(EditWords.TakesSecond(EditWays.Krea2, EditTask.Change));
    }

    [Fact]
    public void A_download_says_what_it_brings_and_what_an_edit_requires()
    {
        var qwen = EditWays.QwenImageEdit;
        PictureFileRole[] all = [.. qwen.Files.Select(f => f.Role)], shared = [PictureFileRole.TextEncoder, PictureFileRole.Vae];
        Assert.StartsWith("5 files", EditWords.SizeLine(qwen, all, []));
        Assert.Contains("DOG.ai copies the text encoder and VAE", EditWords.SizeLine(qwen, all, shared));
        Assert.Equal("Copy the files", EditWords.DownloadLabel(qwen, shared, shared));
        Assert.Equal("Download", EditWords.DownloadLabel(qwen, all, shared));
        Assert.Equal([PictureFileRole.Vision], EditWords.OwnFiles(EditWays.Krea2).Select(f => f.Role));
        const long gb = 1L << 30;
        Assert.True(EditWords.Offered(qwen, 24 * gb));
        Assert.False(EditWords.Offered(qwen, 8 * gb));
        Assert.Contains("44.0 GB of free memory", EditWords.FitText(qwen, 24 * gb));
        Assert.NotNull(EditWords.RamWarning(qwen, 32 * gb));
        Assert.Null(EditWords.RamWarning(qwen, 64 * gb));
    }

    /// <summary>A picture engine that only edits: it answers with a picture of the size asked, after <see cref="Hold"/> when set.</summary>
    private sealed class FakeEditEngine : IImageEngine
    {
        public const long Seed = 4242;
        public List<ImageModel> Loaded { get; } = [];
        public TaskCompletionSource? Hold { get; init; }
        public ImageModel? Model { get; private set; }
        public bool IsBusy => false;
        public bool IsRunning => Model is not null;
        public string? Error => null;
        public event Action? Changed;

        public Task LoadAsync(ImageModel model, CancellationToken ct = default)
        {
            Loaded.Add(model);
            Model = model;
            Changed?.Invoke();
            return Task.CompletedTask;
        }

        public Task UnloadAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task ReleaseAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task<ImageResult> DrawAsync(ImageRequest request, IProgress<ImageProgress>? progress = null, CancellationToken ct = default) => throw new InvalidOperationException("The Edit tab never draws from a prompt.");

        public async Task<ImageResult> EditAsync(EditRequest request, IProgress<ImageProgress>? progress = null, CancellationToken ct = default)
        {
            if (Hold is not null) await Hold.Task.WaitAsync(ct);
            return new ImageResult([KeptPictureTests.Webp(request.Width, request.Height, seed: Loaded.Count + 5)], ImageFormat.Webp, Seed);
        }
    }
}
