using System.Text.RegularExpressions;
using DogAI.Core.Images;
using DogAI.Core.Models;
using DogAI.Core.Settings;
using DogAI.Core.Text;
using DogAI.Engine.Images;

namespace DogAI.Tests;

/// <summary>
/// Krea 2 and Moss on the screens (M45 step 4), all behind <see cref="CheckpointFamilies.OnScreens"/>. What does not depend
/// on the switch is tested as it is; what does is tested for the switch as it stands, so these pass with it on too. The
/// screens are read as text (tests cannot reference the UI).
/// </summary>
public class FamilyScreenTests
{
    private sealed class MemoryDocuments : IDocumentStore
    {
        public readonly Dictionary<string, string> Docs = [];

        public Task<T?> LoadAsync<T>(string key, CancellationToken ct = default) where T : class =>
            Task.FromResult(Docs.TryGetValue(key, out var json) ? System.Text.Json.JsonSerializer.Deserialize<T>(json) : null);

        public Task SaveAsync<T>(string key, T value, CancellationToken ct = default) where T : class
        {
            Docs[key] = System.Text.Json.JsonSerializer.Serialize(value);
            return Task.CompletedTask;
        }
    }

    private const PictureKindFileState Ready = PictureKindFileState.Ready, Missing = PictureKindFileState.Missing, Arriving = PictureKindFileState.Arriving;

    private static string Ui => Path.Combine(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..")), "src", "DogAI.UI");
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([Ui, .. parts])).ReplaceLineEndings("\n");

    private static readonly CheckpointFamily Krea = CheckpointFamilies.Krea2, Moss = CheckpointFamilies.Moss;

    private static ImageFileVerdict Checkpoint(ImageFamily family) => new(ImageFileKind.Checkpoint, "", family);
    private static LoraFacts MadeFor(ImageFamily family) => new([], [], family, false);
    private static ImageFile Found(string name, ImageFileVerdict verdict) => new(ImageFolders.Checkpoints, name, @"C:\m\image\checkpoints\" + name, 13_000_000_000, verdict, null);

    private static FamilyLook Look(CheckpointFamily family, params PictureKindFileState[] states) => new(family, @"C:\m\image",
        [.. family.Shared.Select((f, i) => new PictureKindFileFound(f.Role, Path.Combine(@"C:\m\image", family.Folder, f.FileName), states[i], states[i] == Ready ? f.Bytes : 0, "note"))]);

    // ---- Which checkpoint ----

    [Fact]
    public async Task Pick_automatically_takes_sdxl_then_anima_and_a_family_that_fills_the_card_last()
    {
        ImageFile krea = Found("a-krea.safetensors", Checkpoint(ImageFamily.Krea2)), moss = Found("b-moss.safetensors", Checkpoint(ImageFamily.Moss)),
            anima = Found("c-anima.safetensors", TestCheckpoints.Anima), sdxl = Found("d-sdxl.safetensors", TestCheckpoints.Sdxl);
        var catalog = new ImageModelCatalog();
        string? Chosen(params ImageFile[] files) => new CheckpointChoices(files, [], null).Chosen(catalog);
        Assert.Equal(sdxl.RelativePath, Chosen(krea, moss, anima, sdxl));
        // An owner with Anima checkpoints alone keeps drawing with them when a Krea 2 file is dropped in.
        Assert.Equal(anima.RelativePath, Chosen(krea, moss, anima));
        Assert.Equal(krea.RelativePath, Chosen(krea, moss));
        Assert.Null(Chosen());
        // Until the owner picks one.
        await catalog.ChooseAsync(moss.RelativePath);
        Assert.Equal(moss.RelativePath, Chosen(krea, moss, anima, sdxl));
        // Images and the maker follow by the same rule.
        var choices = new CheckpointChoices([krea, sdxl], [], null);
        Assert.Equal(sdxl.RelativePath, new ImagesMemory().CheckpointAmong(choices.Paths, new ImageModelCatalog(), choices.KindOf));
        Assert.Equal(sdxl.RelativePath, new MakerCheckpoint().Among(choices.Paths, new ImageModelCatalog(), choices.KindOf));
    }

    [Fact]
    public void A_checkpoint_waits_for_its_own_familys_files_and_the_line_says_which()
    {
        ImageFile krea = Found("k.safetensors", Checkpoint(ImageFamily.Krea2)), moss = Found("m.safetensors", Checkpoint(ImageFamily.Moss));
        var choices = new CheckpointChoices([], [krea, moss], null, [Look(Krea, Missing, Ready), Look(Moss, Ready, Arriving, Ready)]);
        Assert.Equal("Krea 2 checkpoints need shared files that aren’t on this PC yet (its text encoder).", choices.MissingFor("k.safetensors"));
        Assert.True(choices.CanGet("k.safetensors"));
        Assert.Equal("Moss’s shared files are still being downloaded (its tokenizer).", choices.MissingFor("m.safetensors"));
        Assert.False(choices.CanGet("m.safetensors"));
        Assert.Null(choices.Find("k.safetensors"));
        Assert.Null(choices.Chosen(new ImageModelCatalog()));
    }

    [Fact]
    public void From_the_folder_a_family_is_looked_at_only_while_its_checkpoint_is_here_and_the_switch_is_on()
    {
        var root = Path.Combine(Path.GetTempPath(), "dogai-family-" + Guid.NewGuid().ToString("N"));
        ImageFile File(string name, ImageFileVerdict v) => new(ImageFolders.Checkpoints, name, Path.Combine(root, "checkpoints", name), 1, v, null);
        ImageFile krea = File("k.safetensors", Checkpoint(ImageFamily.Krea2)), sdxl = File("s.safetensors", TestCheckpoints.Sdxl);
        var choices = CheckpointChoices.Of(root, [krea, sdxl], null, _ => [PictureFileRole.TextEncoder]);
        Assert.Equal([sdxl], choices.Offered);
        if (CheckpointFamilies.OnScreens)
        {
            Assert.Equal([krea], choices.Waiting);
            var look = Assert.Single(choices.Families!);
            Assert.Equal((Krea, "arriving"), (look.Family, look.State));
        }
        else
        {
            Assert.Empty(choices.Waiting);
            Assert.Empty(choices.Families!);
        }
        Assert.False(Directory.Exists(root), "looking creates nothing");
        // No chat model fits beside a picture that takes the card for itself.
        Assert.Equal(Krea.LeastRoomBytes, choices.CardNeed(krea));
        Assert.Equal(BesidePictures.PictureNeed(1), choices.CardNeed(sdxl));
    }

    // ---- Images ----

    [Fact]
    public async Task Each_family_has_a_list_of_loras_in_use_of_its_own()
    {
        var documents = new MemoryDocuments();
        var memory = new ImagesMemory(documents);
        var sdxlCard = CheckpointSettings.ForFamily(ImageFamily.Illustrious);
        var cards = new (string Path, CheckpointSettings Card, PictureModelKind Kind)[]
        {
            ("s.safetensors", sdxlCard, PictureModelKind.Sdxl),
            ("a.safetensors", CheckpointSettings.ForAnima(AnimaVariant.Turbo), PictureModelKind.Anima),
            ("k.safetensors", CheckpointSettings.ForKrea2, PictureModelKind.Krea2),
            ("m.safetensors", CheckpointSettings.ForMoss("m"), PictureModelKind.Moss),
        };
        foreach (var (path, card, kind) in cards)
        {
            var controls = memory.For(path, card, PictureSize.Small, kind);
            Assert.Empty(controls.Loras);
            await memory.SaveAsync(path, card, controls with { Loras = [new LoraUse($"for\\{kind}.safetensors", 0.8)] }, PictureSize.Small, kind: kind);
        }
        var reread = new ImagesMemory(documents);
        await reread.LoadAsync();
        foreach (var (path, card, kind) in cards)
            Assert.Equal([new LoraUse($"for/{kind}.safetensors", 0.8)], reread.For(path, card, PictureSize.Small, kind).Loras);

        // Clearing one leaves the rest, and with none left the document has no such field again.
        await reread.SaveAsync("k.safetensors", CheckpointSettings.ForKrea2, reread.For("k.safetensors", CheckpointSettings.ForKrea2, PictureSize.Small, PictureModelKind.Krea2) with { Loras = [] }, PictureSize.Small, kind: PictureModelKind.Krea2);
        Assert.Empty(reread.For("k.safetensors", CheckpointSettings.ForKrea2, PictureSize.Small, PictureModelKind.Krea2).Loras);
        Assert.Single(reread.For("m.safetensors", CheckpointSettings.ForMoss("m"), PictureSize.Small, PictureModelKind.Moss).Loras);

        // A damaged list is cleaned by the one rule, and a family DOG.ai doesn't know is dropped.
        documents.Docs[ImagesMemory.Key] = """{"FamilyLoras":{"krea2":[{"Path":"C:\\x\\evil.safetensors","Strength":1},{"Path":"ok.safetensors","Strength":0.5}],"other":[{"Path":"x.safetensors","Strength":1}],"moss":null}}""";
        var cleaned = new ImagesMemory(documents);
        await cleaned.LoadAsync();
        Assert.Equal([new LoraUse("ok.safetensors", 0.5)], cleaned.For("k.safetensors", CheckpointSettings.ForKrea2, PictureSize.Small, PictureModelKind.Krea2).Loras);
        Assert.Empty(cleaned.For("m.safetensors", CheckpointSettings.ForMoss("m"), PictureSize.Small, PictureModelKind.Moss).Loras);
        Assert.Empty(cleaned.For("s.safetensors", sdxlCard, PictureSize.Small).Loras);
    }

    [Fact]
    public void What_is_typed_goes_out_as_typed_and_a_scale_the_family_refuses_stops_the_draw()
    {
        // The owner, 2026-12-27: no words are added to a Krea 2 or Moss prompt, here or anywhere.
        foreach (var family in CheckpointFamilies.All)
        {
            var card = CheckpointSettings.ForFamily(family.Family);
            var request = ImagesDraw.Request("a castle", "", ImagesControls.StartFor(card, PictureSize.Normal));
            Assert.Equal(("a castle", ""), (request.Prompt, request.NegativePrompt));
            Assert.Equal("a castle", ImagePrompt.Compose(card, "a castle", [], rating: PictureRating.General).Prompt);
        }
        var controls = ImagesControls.StartFor(CheckpointSettings.ForMoss("m"), PictureSize.Normal) with { HiresOn = true, Hires = PictureLevels.FineHires(30) with { Scale = 2 } };
        Assert.Equal(["Moss pictures can be made at most 1.5 times larger."], ImagesDraw.Problems("x", "", controls, PictureModelKind.Moss));
        Assert.Empty(ImagesDraw.Problems("x", "", controls, PictureModelKind.Krea2));
        Assert.Empty(ImagesDraw.Problems("x", "", controls));
        Assert.Empty(ImagesDraw.Problems("x", "", controls with { HiresOn = false }, PictureModelKind.Moss));
    }

    [Fact]
    public void The_size_said_for_a_larger_picture_is_exact_for_a_family_and_rounded_for_sdxl()
    {
        var request = new ImageRequest("x", Width: 832, Height: 1216, Seed: 7, Steps: 8);
        Assert.Equal((1248, 1824), PictureUpscale.Redraw(request, 1.5).SizeWith(PictureModelKind.Krea2));
        Assert.Equal((1280, 1856), PictureUpscale.Redraw(request, 1.5).SizeWith(PictureModelKind.Sdxl));
        Assert.Equal((1280, 1856), PictureUpscale.Redraw(request, 1.5).SizeWith(PictureModelKind.Anima));
        Assert.Equal((832, 1216), request.SizeWith(PictureModelKind.Moss));
        Assert.Equal("1248 × 1824 (×1.5)", Assert.Single(PictureUpscale.RedrawSizes(request, PictureModelKind.Moss)).Label);
        Assert.Equal("1280 × 1856 (×1.5)", PictureUpscale.RedrawSizes(request)[0].Label);
        // What is sent does not change: the tiles go by the engine's rounded size for every kind.
        Assert.False(PictureUpscale.Redraw(request, 1.5).DecodesInTiles);
    }

    [Fact]
    public void Create_goes_by_the_checkpoints_kind()
    {
        var page = Read("Pages", "ImagesMake.razor");
        Assert.DoesNotContain("LoraKinds.IsAnima", page);
        Assert.Contains("ImagesDraw.Problems(Session.Prompt, Session.Negative, _controls, Drawn)", page);
        Assert.Contains("private CheckpointFamily? Family => CheckpointFamilies.Of(Drawn);", page);
        // No clip skip and no VAE for a family that takes neither, and at most its own enlargement.
        Assert.Contains("@if (kind is null && Family is null)\n                {\n                <label class=\"field-block\"><span class=\"field-label\">Clip skip</span>", page);
        Assert.Contains("hidden=\"@(Drawn != PictureModelKind.Sdxl)\"", page);
        Assert.Contains("max=\"@Num(Family?.MaxHiresScale ?? 4)\"", page);
        // Untouched starting words go box by box, and only between a family that reads sentences and another.
        Assert.Contains("else if (!wasKind && _card is not null && before != Family)", page);
    }

    // ---- LoRAs ----

    [Fact]
    public void Loras_of_every_kind_are_told_apart_in_words()
    {
        Assert.Equal("This LoRA was made for Krea 2 checkpoints. A picture drawn with a Moss checkpoint leaves it out.", LoraKinds.LooksOther(MadeFor(ImageFamily.Krea2), PictureModelKind.Moss));
        Assert.Equal("This LoRA was made for SDXL checkpoints. A picture drawn with a Krea 2 checkpoint leaves it out.", LoraKinds.LooksOther(null, PictureModelKind.Krea2));
        Assert.Equal("This list has the LoRAs for Krea 2 checkpoints, the kind chosen in Settings › Pictures.", ScreenNames.Plain(LoraKinds.LooksListed(PictureModelKind.Krea2)));
        Assert.Equal("None of your LoRAs work with Moss checkpoints.", ImagesPanels.NoLorasFit(PictureModelKind.Moss));
        Assert.Equal("2 LoRAs were made for another kind of checkpoint, so they aren’t used with this one.", LoraKinds.LeftOutLine(2, null, null));
        // The "Made for …" mark invites trying a LoRA, so it is only ever between SDXL's own families.
        Assert.Null(LoraFamilyMark.For(MadeFor(ImageFamily.Pony), ImageFamily.Krea2));
        Assert.Null(LoraFamilyMark.For(MadeFor(ImageFamily.Moss), ImageFamily.Pony));
        Assert.NotNull(LoraFamilyMark.For(MadeFor(ImageFamily.Pony), ImageFamily.Illustrious));
    }

    // ---- The shared files' rows and the card ----

    [Fact]
    public void The_shared_files_row_says_what_is_fetched_and_what_is_copied()
    {
        var none = Look(Krea, Missing, Missing);
        Assert.Equal($"2 files · {Sizes.Gb(Krea.Shared.Sum(f => f.Bytes))} to download", FamilyWords.SizeLine(none, []));
        Assert.Equal("Download", FamilyWords.DownloadLabel(none, []));
        Assert.Equal($"{Sizes.Gb(Krea.TextEncoder.Bytes)} to download. DOG.ai copies the VAE from another picture model’s folder, where the same file already is.", FamilyWords.SizeLine(none, [PictureFileRole.Vae]));
        Assert.Equal("Copy the VAE", FamilyWords.DownloadLabel(Look(Krea, Ready, Missing), [PictureFileRole.Vae]));
        Assert.StartsWith("Nothing to download. DOG.ai copies the VAE", FamilyWords.SizeLine(Look(Krea, Ready, Missing), [PictureFileRole.Vae]));
        Assert.Equal("Download the missing file", FamilyWords.DownloadLabel(Look(Krea, Missing, Ready), []));
        Assert.Equal("Download the missing files", FamilyWords.DownloadLabel(Look(Moss, Missing, Missing, Ready), []));
        Assert.Equal("Ready. Both files are here and correct.", FamilyWords.StateLine(Look(Krea, Ready, Ready)));
        Assert.Equal("Ready. All three files are here and correct.", FamilyWords.StateLine(Look(Moss, Ready, Ready, Ready)));
        Assert.Equal("Not complete: text encoder and tokenizer are missing or not the right file.", FamilyWords.StateLine(Look(Moss, Missing, Missing, Ready)));
        Assert.Contains("isn’t the right file", FamilyWords.WrongLine(Look(Krea, PictureKindFileState.Wrong, Ready)));
        Assert.StartsWith("The three files every Moss checkpoint", FamilyWords.SharedBlurb(Moss));
    }

    [Fact]
    public void The_words_beside_the_families_hold_the_license_and_no_warning_about_what_they_draw()
    {
        Assert.Contains("free for personal use", FamilyWords.Licence(Krea));
        Assert.Null(FamilyWords.Licence(Moss)); // Apache 2.0 asks nothing
        Assert.Contains("FP8 is the better pick", FamilyWords.About(Krea));
        Assert.DoesNotContain("better pick", FamilyWords.About(Moss));
        Assert.Contains(Sizes.Gb(Krea.LeastRoomBytes), FamilyWords.Requires(Krea));
        Assert.Contains(Sizes.Gb(Krea.MemoryFor(26L << 30).LeastFreeRamBytes), FamilyWords.RequiresMore(Krea));
        foreach (var family in CheckpointFamilies.All)
        {
            string[] lines = [FamilyWords.About(family), FamilyWords.Requires(family), FamilyWords.CardFamily(family), FamilyWords.CardShared(family), FamilyWords.RatingSource(family), FamilyWords.Steps(family)];
            Assert.All(lines, l => Assert.True(l.Length <= 125, l));
            // The owner's decision, 2026-12-27.
            Assert.All([.. lines, FamilyWords.More(family), FamilyWords.GuidanceOne], l => Assert.DoesNotMatch("(?i)nud|adult|dressed|rating can", l));
        }
        var page = Read("Components", "Models", "PictureDownloads.razor");
        Assert.Contains("@foreach (var family in CheckpointFamilies.Shown)", page);
        Assert.Contains("<Warn id=\"@($\"{family.Id}-license\")\">@licence</Warn>", page);
        Assert.Contains("<FamilyShared Family=\"family\" OnChanged=\"ScanAsync\" />", page);
        Assert.Equal(CheckpointFamilies.OnScreens ? CheckpointFamilies.All : [], CheckpointFamilies.Shown);
        Assert.Equal(CheckpointFamilies.OnScreens ? "Portraits need an SDXL, Anima, Krea 2 or Moss checkpoint." : "Portraits need an SDXL or Anima checkpoint.", PictureKindDownloads.PortraitsNeed);
    }

    [Fact]
    public void Installed_lists_the_shared_files_and_deletes_them_safely()
    {
        var tab = Read("Components", "Models", "ImagesTab.razor");
        Assert.Contains("foreach (var shown in CheckpointFamilies.Shown)", tab);
        Assert.Contains("<FamilyShared @key=\"family.Id\" Family=\"family\" Here=\"true\"", tab);
        Assert.Contains("FamilyDownloadJobs.Arriving(Downloads.Jobs, f)", tab);

        var shared = Read("Components", "Models", "FamilyShared.razor");
        foreach (var id in new[] { "shared", "shared-download", "shared-installed", "shared-files", "shared-wrong", "shared-here", "here-state", "here-files", "here-delete", "here-delete-why", "here-folder", "delete-confirm", "delete-yes", "delete-no" })
            Assert.Contains($"id=\"@($\"{{Family.Id}}-{id}\")\"", shared);
        Assert.Contains("Card.IsBusy ? AnimaWords.DeleteWhileDrawing", shared);
        Assert.Contains("Job is not null ? FamilyWords.DeleteWhileDownloading(Family)", shared);
        Assert.True(shared.IndexOf("await Card.ReleaseAsync();", StringComparison.Ordinal) < shared.IndexOf("CheckpointFamilyLibrary.Delete(root, Family)", StringComparison.Ordinal));
        Assert.Contains("Card.Model?.Kind == Family.Kind", shared);
        // A copy needs no connection; a download does.
        Assert.Contains("!Gate.IsOnline && !_look.ToGet.All(_copyable.Contains)", shared);
    }

    [Fact]
    public void A_file_another_model_has_is_offered_as_a_copy_only_while_it_is_the_pinned_one()
    {
        // The real files are gigabytes: here only that nothing, and a file of another size, is never offered.
        var root = Path.Combine(Path.GetTempPath(), "dogai-copy-" + Guid.NewGuid().ToString("N"));
        try
        {
            var look = CheckpointFamilyLibrary.Look(root, Krea);
            Assert.Empty(CheckpointFamilyLibrary.Copyable(look));
            var other = Path.Combine(root, PictureKinds.QwenImage.Folder, PictureKinds.QwenImage.File(PictureFileRole.Vae).FileName);
            Directory.CreateDirectory(Path.GetDirectoryName(other)!);
            File.WriteAllBytes(other, new byte[64]);
            Assert.Empty(CheckpointFamilyLibrary.Copyable(CheckpointFamilyLibrary.Look(root, Krea)));
            Assert.Empty(CheckpointFamilyLibrary.Copyable(new FamilyLook(Krea, null, [])));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void The_card_says_a_familys_own_numbers_and_never_the_gray_blur_of_guidance_1()
    {
        var card = Read("Components", "Models", "CheckpointCard.razor");
        Assert.Contains("@if (Draft.Guidance <= 1 && Shared is not null)", card);
        Assert.Contains("id=\"card-guidance-family\">@FamilyWords.GuidanceOne</Hint>", card);
        Assert.True(card.IndexOf("Draft.Guidance <= 1 && Shared is not null", StringComparison.Ordinal) < card.IndexOf("@AnimaWords.GuidanceOne<", StringComparison.Ordinal));
        Assert.Contains("private bool OwnFiles => Kind != PictureModelKind.Sdxl;", card);
        Assert.Equal(3, Regex.Matches(card, "hidden=\"@OwnFiles\"").Count);
        Assert.Equal("More steps take longer. 8 is usual.", FamilyWords.Steps(Krea));
        Assert.Equal(8, CheckpointSettings.ForKrea2.Steps);
        // "beta" is Krea 2's own scheduler: offered with it, and not before, since it was never tried with another family.
        Assert.Equal(CheckpointFamilies.OnScreens, SamplerNames.Schedulers.Any(s => s.Id == CheckpointSettings.ForKrea2.Scheduler));
    }
}
