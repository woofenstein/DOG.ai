using System.Text;
using System.Text.Json;
using DogAI.Core;
using DogAI.Core.Images;
using DogAI.Core.Models;
using DogAI.Data;
using DogAI.Engine.Images;
using DogAI.Hub;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace DogAI.Tests;

/// <summary>
/// Krea 2 and Moss checkpoints (M45 step 3): Core, storage and engine. Made-up headers shaped like the real files M45 step 1
/// read, the card each starts from, the shared files, the engine's start list and request, LoRAs by kind, the card, and kept
/// rows. Nothing here draws a picture. SDXL's, Anima's and the five kinds' pins are in their own tests, untouched.
/// </summary>
public sealed class CheckpointFamilyTests : IDisposable
{
    private const string Root = @"D:\m\image";
    private const long Gb = 1L << 30;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "dogai-family-" + Guid.NewGuid().ToString("N"));

    private static CheckpointFamily Krea => CheckpointFamilies.Krea2;
    private static CheckpointFamily Moss => CheckpointFamilies.Moss;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // ---- Made-up headers ----

    private static ImageFileVerdict Verdict(IEnumerable<(string Name, long[] Shape)> tensors, string type = "BF16", string name = "x.safetensors", params string[] otherTypes)
    {
        var header = tensors.ToDictionary(t => t.Name, t => (object)new { dtype = type, shape = t.Shape, data_offsets = new[] { 0, 0 } });
        for (var i = 0; i < otherTypes.Length; i++) header["note." + i] = new { dtype = otherTypes[i], shape = new long[] { 1 }, data_offsets = new[] { 0, 0 } };
        return ImageFileRecognizer.Classify(SafetensorsHeader.Parse(JsonSerializer.SerializeToUtf8Bytes(header)), name);
    }

    private static List<(string, long[])> KreaTensors(string prefix = "model.diffusion_model.", int blocks = 28) =>
    [
        (prefix + "txtfusion.projector.weight", [1, 12]), (prefix + "first.weight", [6144, 64]),
        .. Enumerable.Range(0, blocks).Select(i => ($"{prefix}blocks.{i}.attn.wq.weight", new long[] { 6144, 6144 })),
    ];

    private static List<(string, long[])> MossTensors(string prefix = "model.diffusion_model.", int layers = 42) =>
    [
        (prefix + "video_head_modulation.weight", [6144, 3072]), (prefix + "text_embedder.proj.weight", [3072, 4096]),
        (prefix + "text_embedder.blocks.0.qkv.weight", [9216, 3072]),
        .. Enumerable.Range(0, layers).Select(i => ($"{prefix}layers.{i}.proj.qkv.weight", new long[] { 9216, 3072 })),
    ];

    private static (string, long[])[] KreaLora(string end = "comfy") => end == "comfy"
        ? [("diffusion_model.blocks.0.attn.wq.lora_A.weight", [4, 6144]), ("diffusion_model.blocks.0.attn.wq.lora_B.weight", [6144, 4])]
        : [("lora_unet_blocks_0_attn_wq.lora_down.weight", [4, 6144]), ("lora_unet_blocks_0_attn_wq.lora_up.weight", [6144, 4])];

    private static readonly (string, long[])[] KreaLokr = [("diffusion_model.blocks.0.attn.wq.lokr_w1", [4, 4]), ("diffusion_model.blocks.0.attn.wq.lokr_w2", [1536, 1536])];
    private static readonly (string, long[])[] MossLora = [("diffusion_model.layers.0.proj.q.lora_A.weight", [16, 3072]), ("diffusion_model.layers.0.proj.q.lora_B.weight", [3072, 16])];
    private static readonly (string, long[])[] MossLokr = [("diffusion_model.layers.0.proj.qkv.lokr_w1", [4, 4]), ("diffusion_model.layers.0.proj.q.alpha", [])];
    private static readonly (string, long[])[] SdxlLora = [("lora_te2_text_model_encoder_layers_0_mlp_fc1.lora_down.weight", [8, 1280])];
    private static readonly (string, long[])[] AnimaLora =
        [("diffusion_model.blocks.0.cross_attn.k_proj.lora_A.weight", [8, 1024]), ("diffusion_model.blocks.0.cross_attn.k_proj.lora_B.weight", [2048, 8])];

    private static readonly ImageFileVerdict KreaCheckpoint = Verdict(KreaTensors()), MossCheckpoint = Verdict(MossTensors());

    // ---- Recognition ----

    [Fact]
    public void A_checkpoint_is_told_by_its_tensors_in_either_precision_and_never_by_its_name()
    {
        foreach (var prefix in new[] { "model.diffusion_model.", "diffusion_model.", "" })
        {
            var krea = Verdict(KreaTensors(prefix), name: "illustrious_pony.safetensors");
            Assert.Equal((ImageFileKind.Checkpoint, ImageFamily.Krea2), (krea.Kind, krea.Family!.Value));
            var moss = Verdict(MossTensors(prefix), name: "krea2.safetensors");
            Assert.Equal((ImageFileKind.Checkpoint, ImageFamily.Moss), (moss.Kind, moss.Family!.Value));
        }
        // FP8 with scales (their notes are U8, the scales F32) and FP8 in every tensor: both were drawn with.
        Assert.Contains("FP8", Verdict(KreaTensors(), "F8_E4M3", otherTypes: ["BF16", "F32", "U8"]).Note);
        Assert.Contains("FP8", Verdict([.. MossTensors(""), ("model_sampling.sigmas", [1000])], "F8_E4M3").Note);
        Assert.Contains("BF16", KreaCheckpoint.Note);
        // An all-in-one file is the same checkpoint: its own text encoder and VAE are not read.
        var whole = Verdict([.. KreaTensors(), ("text_encoders.qwen3vl_4b.model.embed_tokens.weight", [151936, 2560]), ("vae.conv1.weight", [32, 32, 1, 1, 1])]);
        Assert.Equal(ImageFileKind.Checkpoint, whole.Kind);

        // A name alone makes nothing of a file.
        Assert.Equal(ImageFileKind.Unusable, Verdict([("model.diffusion_model.blocks.0.x", [1])], name: "krea2_moss.safetensors").Kind);
    }

    [Fact]
    public void A_size_or_a_precision_never_tried_is_listed_with_its_reason()
    {
        Assert.Equal((ImageFileKind.Unusable, "A Krea 2 model of a size DOG.ai doesn’t know. DOG.ai hasn’t drawn with this kind yet."), (Verdict(KreaTensors(blocks: 12)).Kind, Verdict(KreaTensors(blocks: 12)).Note));
        Assert.Contains("of a size", Verdict(MossTensors(layers: 20)).Note);
        var int8 = Verdict(MossTensors(), "I8");
        Assert.Equal(ImageFileKind.Unusable, int8.Kind);
        Assert.Contains("Look for the FP8 or BF16 version", int8.Note);
    }

    [Fact]
    public void A_lora_is_told_by_the_parts_it_changes_and_others_stay_what_they_were()
    {
        foreach (var lora in new[] { KreaLora(), KreaLora("kohya"), KreaLokr })
            Assert.Equal((ImageFileKind.Lora, ImageFamily.Krea2), (Verdict(lora).Kind, Verdict(lora).Lora!.MadeFor!.Value));
        foreach (var lora in new[] { MossLora, MossLokr })
            Assert.Equal((ImageFileKind.Lora, ImageFamily.Moss), (Verdict(lora).Kind, Verdict(lora).Lora!.MadeFor!.Value));
        Assert.True(Verdict(KreaLokr).Lora!.LyCoris);
        Assert.False(Verdict(MossLora).Lora!.LyCoris);

        Assert.Null(Verdict(SdxlLora).Lora!.MadeFor);
        Assert.Equal(ImageFamily.Anima, Verdict(AnimaLora).Lora!.MadeFor);
        // The same module name at another width is another model's.
        Assert.NotEqual(ImageFamily.Krea2, Verdict([("diffusion_model.blocks.0.attn.wq.lora_A.weight", [4, 1280])]).Family);
        // LoHa was never tried.
        Assert.Equal(ImageFileKind.Unusable, Verdict([("diffusion_model.blocks.0.attn.wq.hada_w1_a", [6144, 4])]).Kind);
    }

    [Fact]
    public void Until_the_memory_lines_are_measured_the_files_are_recognised_but_not_offered()
    {
        Assert.False(CheckpointFamilies.OnScreens, "The screens are ready (M45 step 4). Turn this on only once the memory lines are measured in the app.");
        static ImageFile File(string folder, ImageFileVerdict v) => new(folder, "f.safetensors", Root + @"\" + folder + @"\f.safetensors", 1, v, null);
        Assert.False(File(ImageFolders.Checkpoints, KreaCheckpoint).Usable);
        Assert.False(File(ImageFolders.Checkpoints, MossCheckpoint).Usable);
        Assert.False(File(ImageFolders.Loras, Verdict(KreaLora())).Usable);
        Assert.True(File(ImageFolders.Loras, Verdict(SdxlLora)).Usable);
        Assert.True(File(ImageFolders.Loras, Verdict(AnimaLora)).Usable);
        Assert.Equal("A Krea 2 checkpoint, BF16. DOG.ai can’t draw with Krea 2 checkpoints yet.", KreaCheckpoint.Note);
        Assert.Equal("A Moss LoRA. DOG.ai can’t draw with Moss LoRAs yet.", Verdict(MossLora).Note);
        // So no list of checkpoints holds one.
        Assert.Empty(CheckpointChoices.Of(Root, [File(ImageFolders.Checkpoints, KreaCheckpoint)]).Offered);
    }

    // ---- Cards ----

    [Fact]
    public async Task Each_family_starts_from_its_own_card_and_never_from_a_card_of_another_kind()
    {
        var catalog = new ImageModelCatalog();
        var krea = catalog.CheckpointFor("k.safetensors", KreaCheckpoint);
        Assert.Equal((ImageFamily.Krea2, PromptStyle.Sentences, "euler", "beta", 8, 1.0, (int?)null), (krea.Family, krea.Style, krea.Sampler, krea.Scheduler, krea.Steps, krea.Guidance, krea.ClipSkip));
        var slow = catalog.CheckpointFor("some_base.safetensors", MossCheckpoint);
        var quick = catalog.CheckpointFor("own/someFlexV2.safetensors", MossCheckpoint);
        Assert.Equal((30, 3.0, "simple"), (slow.Steps, slow.Guidance, slow.Scheduler));
        Assert.Equal((15, 1.0, "simple"), (quick.Steps, quick.Guidance, quick.Scheduler));
        Assert.Equal(30, catalog.CheckpointFor("reflexion.safetensors", MossCheckpoint).Steps); // whole words only
        Assert.All(new[] { krea, slow, quick }, c => Assert.Empty(c.Problems()));

        // A card saved while another kind of file had this name is not used; its own is.
        await catalog.SaveCheckpointAsync("k.safetensors", CheckpointSettings.ForFamily(ImageFamily.Illustrious));
        Assert.Equal(krea, catalog.CheckpointFor("k.safetensors", KreaCheckpoint));
        await catalog.SaveCheckpointAsync("k.safetensors", krea with { Steps = 7 });
        Assert.Equal(7, catalog.CheckpointFor("k.safetensors", KreaCheckpoint).Steps);
        Assert.Equal(slow, catalog.CheckpointFor("k.safetensors", MossCheckpoint));

        // The header says what a file is: no card offers these families as a choice.
        Assert.Equal([ImageFamily.Krea2], FamilyNames.Offered(ImageFamily.Krea2));
        Assert.Equal([ImageFamily.Moss], FamilyNames.Offered(ImageFamily.Moss));
        Assert.Equal([ImageFamily.Sdxl, ImageFamily.Illustrious, ImageFamily.NoobAI, ImageFamily.Pony], FamilyNames.Offered(ImageFamily.Pony));
        // Saved by name: new values go last.
        Assert.Equal([ImageFamily.Anima, ImageFamily.Krea2, ImageFamily.Moss], Enum.GetValues<ImageFamily>()[^3..]);
        Assert.Equal([PictureModelKind.Anima, PictureModelKind.Krea2, PictureModelKind.Moss], Enum.GetValues<PictureModelKind>()[^3..]);
        Assert.All(CheckpointFamilies.All, f => Assert.Null(PictureKinds.Of(f.Kind)));
    }

    [Fact]
    public void General_is_held_by_negative_words_only_where_they_do_something()
    {
        var krea = CheckpointSettings.ForKrea2;
        var moss = CheckpointSettings.ForMoss("base");
        Assert.Equal(("", PictureRatings.GeneralNegative), PictureRatings.Apply(moss, PictureRating.General));
        Assert.Equal(("", ""), PictureRatings.Apply(moss, PictureRating.Sensitive));
        // At guidance 1 they are ignored: none are sent, and the maker says that only the plan holds the rating.
        Assert.Equal(("", ""), PictureRatings.Apply(krea, PictureRating.General));
        Assert.True(PictureRatings.SaysGuidanceOne(krea, PictureRating.General));
        Assert.True(PictureRatings.SaysGuidanceOne(CheckpointSettings.ForMoss("flex"), PictureRating.General));
        // Nobody else's words change.
        Assert.DoesNotContain("nudity", PictureRatings.Apply(CheckpointSettings.ForFamily(ImageFamily.Sdxl), PictureRating.General).Negative);
        Assert.DoesNotContain("nudity", PictureRatings.Apply(CheckpointSettings.ForAnima(AnimaVariant.Base), PictureRating.General).Negative);
    }

    // ---- The engine ----

    [Fact]
    public void The_start_lists_are_pinned()
    {
        var krea = Krea.ModelFor(Root, "own/k.safetensors");
        Assert.Equal(krea, ImageFolders.ModelFor(Root, "own/k.safetensors", KreaCheckpoint, CheckpointSettings.ForFamily(ImageFamily.Pony) with { Vae = "v.safetensors" }));
        Assert.Equal(
        [
            "--listen-ip", "127.0.0.1", "--listen-port", "41234", "--serve-html-path", "b.html", "--completed-ttl-seconds", "60", "--disable-image-metadata",
            "--diffusion-model", @"D:\m\image\checkpoints\own\k.safetensors",
            "--llm", @"D:\m\image\krea2\Qwen3VL-4B-Instruct-Q8_0.gguf",
            "--vae", @"D:\m\image\krea2\qwen_image_vae.safetensors",
            "--lora-model-dir", @"D:\m\image\loras", "--lora-apply-mode", "forward",
            "--hires-upscalers-dir", @"D:\m\image\upscalers",
        ], ImageServer.Arguments(krea, 41234, "b.html", plan: 12.4));
        Assert.Equal(
        [
            "--listen-ip", "127.0.0.1", "--listen-port", "41234", "--serve-html-path", "b.html", "--completed-ttl-seconds", "60", "--disable-image-metadata",
            "--diffusion-model", @"D:\m\image\checkpoints\m.safetensors",
            "--llm", @"D:\m\image\moss\Qwen3.5-9B-Q8_0.gguf",
            "--tokenizer", @"D:\m\image\moss\qwen3.5-tokenizer.json",
            "--vae", @"D:\m\image\moss\flux2-vae.safetensors",
            "--lora-model-dir", @"D:\m\image\loras", "--lora-apply-mode", "forward",
        ], ImageServer.Arguments(Moss.ModelFor(Root, "m.safetensors") with { UpscalerFolder = null }, 41234, "b.html"));
    }

    [Fact]
    public void A_request_is_the_body_an_sdxl_request_is_with_the_cards_numbers()
    {
        var request = ImagePrompt.Compose(CheckpointSettings.ForKrea2, "a lighthouse at dusk", [("own/ink.safetensors", new LoraSettings("", 0.8))], seed: 7, rating: PictureRating.General)
            .At(PictureQuality.Standard, PictureShape.Wide, PictureSize.Normal).ForKeeping();
        Assert.Equal(
            "{\"prompt\":\"a lighthouse at dusk\",\"negative_prompt\":\"\",\"width\":1216,\"height\":832,\"seed\":7,\"batch_count\":1," +
            "\"sample_params\":{\"sample_method\":\"euler\",\"sample_steps\":8,\"guidance\":{\"txt_cfg\":1},\"scheduler\":\"beta\"}," +
            "\"output_format\":\"webp\",\"embed_image_metadata\":false,\"lora\":[{\"path\":\"own/ink.safetensors\",\"multiplier\":0.8}]," +
            "\"preview\":\"none\",\"preview_interval\":3,\"output_compression\":90}",
            SdApi.Body(request, 7).ToJsonString());
        Assert.Empty(Krea.Problems(request));

        // Moss stops at ×1.5: ×2 came out red and soft. Upscale offers no more, and says why without naming pixels.
        var moss = ImagePrompt.Compose(CheckpointSettings.ForMoss("base"), "x", seed: 7).At(PictureQuality.Fine, PictureShape.Wide, PictureSize.Normal);
        Assert.Empty(Moss.Problems(moss));
        Assert.Contains("at most 1.5 times larger", Assert.Single(Moss.Problems(PictureUpscale.Redraw(moss, 2))));
        Assert.Empty(Krea.Problems(PictureUpscale.Redraw(moss, 2)));
        var plain = moss with { Hires = null };
        Assert.Equal([1.5], PictureUpscale.RedrawSizes(plain, PictureModelKind.Moss).Select(s => s.Scale));
        Assert.Equal(PictureUpscale.RedrawSizes(plain).Select(s => s.Scale), PictureUpscale.RedrawSizes(plain, PictureModelKind.Krea2).Select(s => s.Scale));
        Assert.Empty(PictureUpscale.RedrawSizes(moss, PictureModelKind.Moss));
        Assert.Contains("as large as a redraw goes", PictureUpscale.NoRedrawSize(moss, PictureModelKind.Moss));
        Assert.Contains("clip skip", Assert.Single(Krea.Problems(request with { ClipSkip = 2 })));
    }

    private void Write(string relative, IEnumerable<(string, long[])> tensors) =>
        VideoModelsTests.WriteSafetensors(Path.Combine(_root, "image", relative.Replace('/', Path.DirectorySeparatorChar)), tensors);

    [Fact]
    public async Task The_engine_is_never_started_the_wrong_way_for_a_file_or_without_a_shared_file()
    {
        var image = Path.Combine(_root, "image");
        Write("checkpoints/k.safetensors", KreaTensors());
        Write("checkpoints/m.safetensors", MossTensors());
        Directory.CreateDirectory(Path.Combine(image, "loras"));
        var paths = new AppPaths(_root);
        using var http = new DogAI.Engine.LoopbackHttp();
        using var server = new ImageServer(http, new SdServerLocator(paths), paths);
        async Task<string> Refused(ImageModel model) => (await Assert.ThrowsAsync<ImageEngineException>(() => server.LoadAsync(model))).Message;

        Assert.Equal("This file is a Krea 2 checkpoint, not an SDXL one. Pick the checkpoint again.", await Refused(ImageFolders.ModelFor(image, "k.safetensors", null, ImagePrediction.Auto)));
        Assert.Equal("This file is a Moss checkpoint, not a Krea 2 one. Pick the checkpoint again.", await Refused(Krea.ModelFor(image, "m.safetensors")));
        Assert.Equal("Krea 2 checkpoints need two shared files, and the text encoder (Qwen3VL-4B-Instruct-Q8_0.gguf) isn’t on this PC yet.", await Refused(Krea.ModelFor(image, "k.safetensors")));
        VideoModelsTests.WriteGguf(Path.Combine(image, "moss", "Qwen3.5-9B-Q8_0.gguf"), ("general.architecture", "qwen35"));
        Assert.Equal("Moss checkpoints need three shared files, and the tokenizer (qwen3.5-tokenizer.json) isn’t on this PC yet.", await Refused(Moss.ModelFor(image, "m.safetensors")));
        Assert.False(server.IsRunning);

        // An engine from before the pin knows neither the models nor the switch.
        Assert.Null(Krea.EngineProblem(null));
        Assert.Null(Krea.EngineProblem(PictureEngine.Tag));
        Assert.Contains("Krea 2 requires the picture engine " + PictureEngine.Tag, Krea.EngineProblem("master-1127-79dc7ca"));
    }

    // ---- LoRAs by kind ----

    [Fact]
    public void A_lora_goes_only_with_its_own_kind_of_checkpoint()
    {
        var kinds = new (PictureModelKind Kind, LoraFacts Lora)[]
        {
            (PictureModelKind.Sdxl, Verdict(SdxlLora).Lora!), (PictureModelKind.Anima, Verdict(AnimaLora).Lora!),
            (PictureModelKind.Krea2, Verdict(KreaLora()).Lora!), (PictureModelKind.Moss, Verdict(MossLora).Lora!),
        };
        foreach (var (made, lora) in kinds)
            foreach (var (kind, _) in kinds)
                Assert.Equal(made == kind, LoraKinds.Fits(lora, kind));
        Assert.True(LoraKinds.Fits(kinds[2].Lora, KreaCheckpoint));
        Assert.False(LoraKinds.Fits(kinds[3].Lora, KreaCheckpoint));
        Assert.False(LoraKinds.Fits(null, MossCheckpoint)); // one that says nothing is no Moss LoRA
        Assert.Null(LoraFamilyMark.For(kinds[2].Lora, ImageFamily.Pony));
        Assert.Equal("Ink was made for Krea 2 checkpoints, so it isn’t used with this one.", LoraKinds.LeftOutLine(1, "Ink", kinds[2].Lora));

        // The last net before the engine, whatever a screen did.
        var image = Path.Combine(_root, "image");
        Write("loras/ink.safetensors", SdxlLora);
        Write("loras/mine.safetensors", KreaLora());
        Assert.Null(ImageServer.LoraKindProblem(Krea.ModelFor(image, "k"), [new LoraUse("mine.safetensors")]));
        Assert.Equal("The LoRA \"ink\" wasn’t made for Krea 2 checkpoints, so it can’t be drawn with this checkpoint.", ImageServer.LoraKindProblem(Krea.ModelFor(image, "k"), [new LoraUse("ink.safetensors")]));
        Assert.Equal("The LoRA \"mine\" was made for Krea 2 checkpoints, so it can’t be drawn with this checkpoint.", ImageServer.LoraKindProblem(Moss.ModelFor(image, "m"), [new LoraUse("mine.safetensors")]));
    }

    // ---- The card ----

    private static (CardCoordinator Coordinator, FakeChatModel Chat, FakeImageEngine Images, FakeCard Card) Rig(long checkpoint)
    {
        var chat = new FakeChatModel().Loaded();
        var images = new FakeImageEngine();
        var card = new FakeCard(chat, images) { ChatBytes = 8 * Gb, PictureBytes = 20 * Gb, FreeRam = 50 * Gb, FreeCommit = 55 * Gb };
        return (new CardCoordinator(images, chat, card, _ => checkpoint) { PollInterval = TimeSpan.FromMilliseconds(5) }, chat, images, card);
    }

    private static readonly ImageRequest Lighthouse = new("a lighthouse", Width: 1216, Height: 832, Steps: 3);

    [Fact]
    public async Task A_picture_takes_the_whole_card_and_no_smaller_size_is_tried_to_keep_the_chat_model()
    {
        var (coordinator, chat, images, _) = Rig(13 * Gb);
        var model = Krea.ModelFor(Root, "k.safetensors");
        await coordinator.LoadAsync(model);
        Assert.Null(await coordinator.FitsBesideChatAsync(model, Lighthouse));
        await coordinator.DrawAsync(Lighthouse);
        Assert.True(chat.IsResting);
        Assert.Equal([(double?)null], images.Plans);
        Assert.True(coordinator.HoldsDoorForKind); // guests stay off while the idle engine still holds the card
        // The next one keeps the running engine, though little is left to commit while it holds the model.
        await coordinator.DrawAsync(Lighthouse);
        Assert.Equal(2, images.Plans.Count);
    }

    [Fact]
    public async Task Too_little_of_the_card_or_of_memory_is_refused_in_words_before_the_engine_is_asked()
    {
        var (crowded, chat, images, card) = Rig(13 * Gb);
        await crowded.LoadAsync(Moss.ModelFor(Root, "m.safetensors"));
        card.Other = 3 * Gb;
        var refused = await Assert.ThrowsAsync<ImageEngineException>(() => crowded.DrawAsync(Lighthouse));
        Assert.Contains("Moss needs about 22", refused.Message);
        Assert.True(chat.IsLoaded);
        Assert.Empty(images.Plans);

        // What counts is what Windows can still commit, and a file larger than the card needs far more of it.
        Assert.Equal((24 * Gb, 46 * Gb), (Krea.MemoryFor(18_638_101_510).LeastFreeRamBytes, Krea.MemoryFor(25_640_200_688).LeastFreeRamBytes));
        var (large, _, drawn, memory) = Rig(25_640_200_688);
        await large.LoadAsync(Krea.ModelFor(Root, "k.safetensors"));
        memory.FreeCommit = 40 * Gb;
        refused = await Assert.ThrowsAsync<ImageEngineException>(() => large.DrawAsync(Lighthouse));
        Assert.Contains("Krea 2 needs about 46", refused.Message);
        Assert.Empty(drawn.Plans);
        memory.FreeCommit = 50 * Gb;
        await large.DrawAsync(Lighthouse);
        Assert.Single(drawn.Plans);
    }

    [Fact]
    public async Task What_a_family_does_not_take_is_refused_before_the_chat_model_is_moved()
    {
        var (coordinator, chat, images, _) = Rig(10 * Gb);
        await coordinator.LoadAsync(Moss.ModelFor(Root, "m.safetensors"));
        await Assert.ThrowsAsync<ImageEngineException>(() => coordinator.DrawAsync(Lighthouse with { Hires = new HiresFix(2, 2, 0.3) }));
        Assert.True(chat.IsLoaded);
        Assert.Empty(images.Plans);
    }

    // ---- The shared files ----

    [Fact]
    public void The_shared_files_are_pinned_found_in_their_own_folder_and_taken_from_another_models()
    {
        Assert.Equal([("Qwen3VL-4B-Instruct-Q8_0.gguf", 4_280_406_144L), ("qwen_image_vae.safetensors", 253_806_246L)], Krea.Shared.Select(f => (f.FileName, f.Bytes)));
        Assert.Equal([("Qwen3.5-9B-Q8_0.gguf", 9_527_502_048L), ("qwen3.5-tokenizer.json", 19_989_325L), ("flux2-vae.safetensors", 336_211_292L)], Moss.Shared.Select(f => (f.FileName, f.Bytes)));
        Assert.All(CheckpointFamilies.All.SelectMany(f => f.Shared), f => Assert.Equal(64, f.Sha256.Length));
        var folders = CheckpointFamilies.All.Select(f => f.Folder).Concat(PictureKinds.All.Select(k => k.Folder)).Append(AnimaFiles.Folder).Concat(ImageFolders.All).ToList();
        Assert.Equal(folders.Count, folders.Distinct(StringComparer.OrdinalIgnoreCase).Count());

        var image = Path.Combine(_root, "image");
        var none = CheckpointFamilyLibrary.Look(image, Moss);
        Assert.Equal("none", none.State);
        Assert.False(Directory.Exists(Path.Combine(image, "moss"))); // looking creates nothing
        Assert.Equal("Moss checkpoints need shared files that aren’t on this PC yet (its text encoder, its tokenizer and its VAE).", CheckpointFamilies.Missing(none));
        Assert.Equal("arriving", CheckpointFamilyLibrary.Look(image, Moss, [PictureFileRole.Tokenizer]).State);

        // The encoder by its header; the tokenizer and the VAE only as the pinned files.
        VideoModelsTests.WriteGguf(Path.Combine(image, "moss", "Qwen3.5-9B-Q8_0.gguf"), ("general.architecture", "qwen35"), ("qwen35.embedding_length", 4096u));
        File.WriteAllText(Path.Combine(image, "moss", "qwen3.5-tokenizer.json"), "{}");
        var look = CheckpointFamilyLibrary.Look(image, Moss);
        Assert.Equal("incomplete", look.State);
        Assert.Equal([PictureKindFileState.Ready, PictureKindFileState.Wrong, PictureKindFileState.Missing], look.Files.Select(f => f.State));
        Assert.Equal([PictureFileRole.Vae], look.ToGet);

        // A file under the right name in another model's folder is not taken on trust.
        Write("flux2-klein-4b/flux2-vae.safetensors", [("decoder.conv_in.weight", [512, 32, 3, 3])]);
        Assert.Empty(CheckpointFamilyLibrary.CopyShared(image, Moss));
        Assert.False(File.Exists(Path.Combine(image, "moss", "flux2-vae.safetensors")));

        File.WriteAllText(Path.Combine(image, "moss", "notes.txt"), "mine");
        Assert.Null(CheckpointFamilyLibrary.Delete(image, Moss));
        Assert.Equal(["notes.txt"], Directory.GetFiles(Path.Combine(image, "moss")).Select(Path.GetFileName));
        Assert.True(File.Exists(Path.Combine(image, "flux2-klein-4b", "flux2-vae.safetensors")));
    }

    [Fact]
    public void The_download_is_one_job_with_every_pin_and_never_a_chat_model()
    {
        IReadOnlyDictionary<string, IReadOnlyList<RemoteFile>> Listings(long more = 0) =>
            Moss.Shared.GroupBy(f => f.Repo).ToDictionary(g => g.Key, g => (IReadOnlyList<RemoteFile>)[.. g.Select(f => new RemoteFile(f.RepoPath, f.Bytes + more, f.Sha256))]);
        PictureFileRole[] all = [PictureFileRole.TextEncoder, PictureFileRole.Tokenizer, PictureFileRole.Vae];
        var job = FamilyDownloadJobs.Build(Root, Moss, all, Listings());
        Assert.Equal(("moss-files", @"D:\m\image\moss", "Moss: shared files"), (job.UseCase, job.Folder, job.Title));
        Assert.Equal(Moss.Shared.Select(f => (f.FileName, (string?)f.Sha256)), job.Parts.Select(p => (p.FileName, p.Sha256)));
        Assert.Equal(["OpenMOSS-Team/MOSS-Image-Base"], FamilyDownloadJobs.ReposFor(Moss, [PictureFileRole.Tokenizer]));
        Assert.Contains("has changed on Hugging Face", Assert.Throws<DownloadRefusedException>(() => FamilyDownloadJobs.Build(Root, Moss, all, Listings(1))).Message);
        job.Status = DownloadStatus.Running;
        Assert.Equal(all, FamilyDownloadJobs.Arriving([job], Moss));
        Assert.Empty(FamilyDownloadJobs.Arriving([job], Krea));
        job.Status = DownloadStatus.Failed;
        Assert.Empty(FamilyDownloadJobs.Arriving([job], Moss));
        Assert.Same(job, FamilyDownloadJobs.Unfinished([job], Moss));

        var app = File.ReadAllText(Path.Combine(TestPaths.Repo, "src", "DogAI.App", "App.xaml.cs"));
        Assert.Contains("CheckpointFamilies.All.Any(f => f.UseCase == job.UseCase)) { }", app);
    }

    // ---- Kept pictures ----

    [Fact]
    public async Task A_picture_is_kept_as_its_kind_and_draws_again_with_the_same_request_and_model()
    {
        var paths = new AppPaths(Path.Combine(_root, "data"));
        paths.EnsureCreated();
        await using var services = new ServiceCollection().AddSingleton(paths).AddDogData().BuildServiceProvider();
        await services.MigrateDogDatabaseAsync();
        var store = services.GetRequiredService<IPictureStore>();
        foreach (var (family, verdict, card) in new[] { (Krea, KreaCheckpoint, CheckpointSettings.ForKrea2), (Moss, MossCheckpoint, CheckpointSettings.ForMoss("flex")) })
        {
            var request = ImagePrompt.Compose(card, "a lighthouse", [("own/ink.safetensors", new LoraSettings("", 0.7))], seed: 9)
                .At(PictureQuality.Fine, PictureShape.Tall, PictureSize.Small).ForKeeping();
            var result = new ImageResult([KeptPictureTests.Webp(960, 1440, seed: 4)], ImageFormat.Webp, 9);
            var picture = Picture.Of(PictureOwners.Images, PictureOwners.ImagesOwner, "own\\c.safetensors", verdict, card, request, result);
            Assert.Empty(picture.Problems());
            var back = (await store.GetAsync((await store.AddAsync(picture)).Id))!;
            Assert.Equal((family.Kind, "own/c.safetensors", family.TextEncoder.FileName, family.Vae.FileName), (back.Kind, back.Checkpoint, back.TextEncoder, back.Vae));
            Assert.Equal(SdApi.Body(request, 9).ToJsonString(), SdApi.Body(back.ToRequest(), back.Seed).ToJsonString());
            Assert.Equal(family.ModelFor(Root, "own/c.safetensors"), back.ModelIn(Root));
            Assert.Equal(back.ModelIn(Root), UpscaleSource.Of(back)!.ModelIn(Root));

            // A try in Images and one in the picture maker are kept as the same row, and a kept one comes back as its kind.
            var tried = new ImagesTry(1, "own/c.safetensors", null, ImagePrediction.Auto, request, result.Images[0], 960, 1440, TimeSpan.Zero, Kind: family.Kind).ToKeep();
            Assert.Equal((back.Kind, back.TextEncoder, back.Vae), (tried.Kind, tried.TextEncoder, tried.Vae));
            var engine = new FakeImageEngine();
            var tries = new PictureTries(engine);
            var adopted = tries.Adopt(back, card);
            Assert.Equal(family.Kind, adopted.Model);
            Assert.Equal((family.Kind, family.TextEncoder.FileName), (adopted.ToKeep("x", 1).Kind, adopted.ToKeep("x", 1).TextEncoder));
            var again = await tries.DrawAsync(Root, "own/c.safetensors", verdict, card, adopted.Base, PictureQuality.Standard, PictureShape.Wide, PictureSize.Small, null, TagNotes.None);
            Assert.Equal((family.Kind, family.ModelFor(Root, "own/c.safetensors")), (again.Model, engine.Model));

            picture.TextEncoder = null;
            Assert.Contains($"The text encoder must be named by its path inside {family.Name}’s folder.", picture.Problems());
        }
    }
}
