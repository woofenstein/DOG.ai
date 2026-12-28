using System.Buffers.Binary;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using DogAI.Core;
using DogAI.Core.Images;
using DogAI.Core.Models;
using DogAI.Engine;
using DogAI.Engine.Images;
using DogAI.Hub;

namespace DogAI.Tests;

/// <summary>
/// Changing a picture (M45 step 5a): the request, what the engine is sent and started with, the files, the card, and which
/// LoRAs are offered where. Nothing here draws a picture; <see cref="EditSmokeTests"/> does when asked to.
/// </summary>
public sealed class EditTests : IDisposable
{
    private const string Root = @"D:\m\image";
    private const long Gb = 1L << 30;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "dogai-edit-" + Guid.NewGuid().ToString("N"));
    private string Image => Path.Combine(_root, "image");

    public void Dispose()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // ---- Made-up pictures ----

    /// <summary>A PNG that is whole as far as its structure goes, which is all DOG.ai reads of one.</summary>
    internal static byte[] Png(int width, int height, byte[]? pixels = null, int bits = 8, params (string Type, byte[] Body)[] more)
    {
        var head = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(head, width);
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), height);
        (head[8], head[9]) = ((byte)bits, 2);
        var file = new List<byte> { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        foreach (var (type, body) in new[] { ("IHDR", head) }.Concat(more).Append(("IDAT", pixels ?? [1, 2, 3])).Append(("IEND", [])))
        {
            byte[] typed = [.. Encoding.ASCII.GetBytes(type), .. body];
            var number = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(number, body.Length);
            file.AddRange(number);
            file.AddRange(typed);
            BinaryPrimitives.WriteUInt32BigEndian(number, Crc(typed));
            file.AddRange(number);
        }
        return [.. file];
    }

    private static uint Crc(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var i = 0; i < 8; i++) crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
        }
        return ~crc;
    }

    private static readonly byte[] Small = Png(64, 64, [7, 7]);

    private static EditRequest Klein(params byte[][] sources) => new("Make the door \"blue\".", sources.Length == 0 ? [Small] : sources, EditTask.Change, PictureModelKind.Flux2Klein4B, 1216, 832, 7);
    private static EditRequest Qwen => Klein() with { Way = PictureModelKind.QwenImageEdit };
    private static EditRequest Krea => Klein() with { Way = PictureModelKind.Krea2, Checkpoint = "own/k.safetensors", Lora = new LoraUse("own/edit.safetensors", 0.9) };

    // ---- The picture and the request ----

    [Fact]
    public void Only_a_whole_picture_with_nothing_in_the_file_but_the_picture_is_taken()
    {
        Assert.Null(EditPicture.Problem(Small));
        Assert.Equal((64, 64), EditPicture.SizeOf(Small));
        Assert.Null(EditPicture.Problem(TestJpegs.Make(300, 200)));
        Assert.Null(EditPicture.Problem(KeptPictureTests.Webp(832, 1216)));

        // A color profile is taken out; what describes the picture is never cleaned quietly, it is refused.
        var profile = Png(64, 64, [7, 7], 8, ("iCCP", [1, 2, 3]));
        Assert.NotNull(EditPicture.Problem(profile));
        Assert.Equal(Small, EditPicture.Plain(profile));
        Assert.Null(EditPicture.Problem(EditPicture.Plain(TestJpegs.Make(300, 200, extra: TestJpegs.Profile()))));
        foreach (var part in new[] { "tEXt", "iTXt", "zTXt", "eXIf", "tIME", "caBX" })
        {
            var described = Png(64, 64, null, 8, (part, Encoding.ASCII.GetBytes("where and when")));
            Assert.Equal("The picture carries extra information besides the picture.", EditPicture.Problem(EditPicture.Plain(described)));
        }
        Assert.NotNull(EditPicture.Problem(EditPicture.Plain(TestJpegs.Make(300, 200, extra: TestJpegs.Exif()))));

        // Not a whole PNG: cut short, something after the end, a wrong checksum, another depth.
        var broken = (byte[])Small.Clone();
        broken[45] ^= 1;
        foreach (var bad in new[] { Small[..^1], [.. Small, 0], broken, Png(64, 64, bits: 16), [], Encoding.ASCII.GetBytes("<svg/>") })
            Assert.Equal("The picture isn’t a PNG, JPEG or WebP image DOG.ai can use.", EditPicture.Problem(bad));
        Assert.Contains("4,096", EditPicture.Problem(Png(5000, 3000)));
        Assert.Contains("too long and narrow", EditPicture.Problem(Png(1000, 300)));
        Assert.Contains("too large", EditPicture.Problem(Png(64, 64, new byte[EditPicture.MaxBytes])));
    }

    [Theory]
    [InlineData(1216, 832, 1216, 832)] // the sizes the trial edited at come out as they are
    [InlineData(832, 1216, 832, 1216)]
    [InlineData(1024, 1024, 1008, 1008)]
    [InlineData(960, 640, 960, 640)]
    [InlineData(768, 768, 768, 768)]
    [InlineData(4000, 3000, 1168, 864)]
    [InlineData(300, 200, 944, 624)]
    [InlineData(3000, 1000, 1744, 576)]
    public void A_changed_picture_keeps_its_shape_at_a_size_the_trial_edited_at(int width, int height, int outWidth, int outHeight)
    {
        var (w, h) = EditSize.For(width, height);
        Assert.Equal((outWidth, outHeight), (w, h));
        Assert.True(w % EditSize.Step == 0 && h % EditSize.Step == 0);
        Assert.InRange((double)w / h / ((double)width / height), 0.97, 1.03);
        Assert.InRange((long)w * h, (long)(EditSize.LeastPixels * 0.97), (long)(EditSize.MostPixels * 1.03));
        Assert.Empty(Klein(Png(width, height)) with { Width = w, Height = h } is { } r ? r.Problems() : []);
    }

    [Fact]
    public void A_request_is_checked_whole_before_anything_moves()
    {
        foreach (var good in new[] { Klein(), Klein(Small, Small), Qwen, Krea }) Assert.Empty(good.Problems());
        Assert.Contains("Say what to change first.", (Klein() with { Instruction = " " }).Problems());
        Assert.Contains("Choose a picture first.", (Klein() with { Sources = [] }).Problems());
        Assert.Contains("FLUX.2 klein 4B takes at most 2 pictures.", Klein(Small, Small, Small).Problems());
        Assert.Contains("Krea 2 takes one picture.", (Krea with { Sources = [Small, Small] }).Problems());
        Assert.Contains("Choose a Krea 2 checkpoint first.", (Krea with { Checkpoint = null }).Problems());
        Assert.NotEmpty((Krea with { Checkpoint = @"C:\Users\x\k.safetensors" }).Problems());
        Assert.Contains((Krea with { Lora = null }).Problems(), p => p.Contains("requires a LoRA made for editing"));
        Assert.NotEmpty((Krea with { Lora = new LoraUse(@"..\x.safetensors") }).Problems());
        Assert.Contains((Krea with { Instruction = "<image:subject> twice" }).Problems(), p => p.Contains("“<image:”"));
        Assert.Contains("FLUX.2 klein 4B doesn’t take LoRAs. Remove it first.", (Klein() with { Lora = new LoraUse("a.safetensors") }).Problems());
        // Every other model is no way to change a picture, and Qwen-Image-Edit never draws one.
        foreach (var kind in Enum.GetValues<PictureModelKind>().Except(EditWays.All.Select(w => w.Kind)))
            Assert.Equal(["DOG.ai can’t change pictures with this model."], (Klein() with { Way = kind }).Problems());
        Assert.Contains("only changes pictures", Assert.Single(PictureKinds.QwenImageEdit.Problems(PictureKinds.QwenImageEdit.Request("x", PictureShape.Tall))));
        Assert.DoesNotContain(PictureKinds.QwenImageEdit, PictureKinds.All);
        Assert.Null(PictureKinds.ById("qwen-image-edit")); // a saved choice can't name it
    }

    // ---- What the engine is sent ----

    [Fact]
    public void The_plain_requests_are_pinned_whole()
    {
        var picture = Convert.ToBase64String(Small);
        string Body(int steps, string shift, string lora, string pictures) =>
            "{\"prompt\":\"Make the door \\u0022blue\\u0022.\",\"negative_prompt\":\"\",\"width\":1216,\"height\":832,\"seed\":7,\"batch_count\":1," +
            $"\"sample_params\":{{\"sample_method\":\"euler\",\"sample_steps\":{steps},\"guidance\":{{\"txt_cfg\":1}}{shift}}}," +
            $"\"output_format\":\"webp\",\"embed_image_metadata\":false,\"lora\":[{lora}],\"preview\":\"none\",\"preview_interval\":3,\"output_compression\":90,\"ref_images\":[{pictures}]}}";
        string Sent(EditRequest r) => SdApi.EditBody(r, 7).ToJsonString().Replace("\\u002B", "+");
        Assert.Equal(Body(4, "", "", $"\"{picture}\",\"{picture}\""), Sent(Klein(Small, Small)));
        Assert.Equal(Body(4, ",\"flow_shift\":3", "{\"path\":\"Qwen-Image-Edit-2511-Lightning-4steps-V1.0-bf16.safetensors\",\"multiplier\":1}", $"\"{picture}\""), Sent(Qwen));
    }

    [Fact]
    public void Krea_2s_script_is_the_trials_with_the_words_and_the_picture_beside_it()
    {
        var model = EditWays.Krea2.ModelFor(Root, "own/k.safetensors");
        var body = EditScript.Body(model, Krea, 7);
        var source = (string)body["source"]!;
        Assert.Equal(File.ReadAllText(Path.Combine(TestPaths.Repo, "tests", "DogAI.Tests", "Pictures", "krea2-edit.dgl")).ReplaceLineEndings("\n"), source);
        Assert.DoesNotContain("blue", source);
        Assert.Contains("metadata = \"\"", source);
        Assert.Contains("force_ref_timestep_zero = false", source);
        Assert.Equal(["source", "inputs"], body.Select(p => p.Key));
        Assert.Equal(Convert.ToBase64String(Small), (string?)body["inputs"]!["ref0"]!["value"]);
        Assert.Equal("<image:subject>Make the door \"blue\".", (string?)body["inputs"]!["words"]!["value"]);

        Assert.Contains("format = \"png\", metadata", EditScript.Source(model, Krea with { Format = ImageFormat.Png, Quality = null }, 7));
        // A path that could end its string is refused, and named nowhere.
        var quoted = Assert.Throws<ImageEngineException>(() => EditScript.Source(model with { VaePath = "D:\\a\"b.safetensors" }, Krea, 7));
        Assert.DoesNotContain("a\"b", quoted.Message);
    }

    [Fact]
    public void The_start_lists_are_pinned_and_nothing_is_shown_or_downloaded()
    {
        string[] common = ["--listen-ip", "127.0.0.1", "--listen-port", "41234", "--serve-html-path", "b.html", "--completed-ttl-seconds", "60", "--disable-image-metadata"];
        Assert.Equal(
        [
            .. common, "--diffusion-model", @"D:\m\image\qwen-image-edit\qwen-image-edit-2511-Q6_K.gguf",
            "--llm", @"D:\m\image\qwen-image-edit\Qwen2.5-VL-7B-Instruct.Q8_0.gguf", "--llm_vision", @"D:\m\image\qwen-image-edit\Qwen2.5-VL-7B-Instruct.mmproj-f16.gguf",
            "--vae", @"D:\m\image\qwen-image-edit\qwen_image_vae.safetensors", "--model-args", "qwen_image_zero_cond_t=true",
            "--lora-model-dir", @"D:\m\image\qwen-image-edit", "--lora-apply-mode", "forward", "--max-vram", "19.8",
        ], ImageServer.Arguments(EditWays.QwenImageEdit.ModelFor(Root, null), 41234, "b.html", plan: 19.8));
        Assert.Equal(
        [
            .. common, "--diffusion-model", @"D:\m\image\checkpoints\own\k.safetensors",
            "--llm", @"D:\m\image\krea2\Qwen3VL-4B-Instruct-Q8_0.gguf", "--vae", @"D:\m\image\krea2\qwen_image_vae.safetensors",
            "--llm_vision", @"D:\m\image\krea2\mmproj-Qwen3VL-4B-Instruct-F16.gguf", "--no-media-view",
            "--lora-model-dir", @"D:\m\image\loras", "--lora-apply-mode", "forward", "--max-vram", "9.0",
        ], ImageServer.Arguments(EditWays.Krea2.ModelFor(Root, "own/k.safetensors"), 41234, "b.html", plan: 9));
        // klein is the very model Create draws with, so its running engine is kept between the two.
        Assert.Equal(PictureKinds.ModelFor(Root, PictureKinds.Flux2Klein4B), EditWays.Klein4B.ModelFor(Root, null));
        Assert.NotEqual(CheckpointFamilies.Krea2.ModelFor(Root, "own/k.safetensors"), EditWays.Krea2.ModelFor(Root, "own/k.safetensors"));
    }

    /// <summary>
    /// The owner's rule: Create, stories, chats, portraits and the test picture never send an input picture. They all draw
    /// from an <see cref="ImageRequest"/>, which has no place for one, and their bodies are pinned in their own tests; the
    /// two builders here are the only code that writes a picture into a picture request.
    /// </summary>
    [Fact]
    public void Nothing_that_draws_from_a_prompt_can_send_a_picture()
    {
        Assert.DoesNotContain(typeof(ImageRequest).GetProperties(BindingFlags.Public | BindingFlags.Instance),
            p => p.PropertyType == typeof(byte[]) || typeof(IEnumerable<byte[]>).IsAssignableFrom(p.PropertyType));
        foreach (var request in PictureKinds.All.Select(k => k.Request("a lighthouse", PictureShape.Wide, 7)).Append(new ImageRequest("a lighthouse", Hires: new HiresFix(1.5, 10, 0.3), Loras: [new LoraUse("a.safetensors")])))
        {
            var body = SdApi.Body(request, 7).ToJsonString();
            foreach (var name in new[] { "ref_images", "init_image", "mask", "control_image", "data:" }) Assert.DoesNotContain(name, body);
        }
        var src = Path.Combine(TestPaths.Repo, "src");
        var files = Directory.EnumerateFiles(src, "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".cs") || f.EndsWith(".razor")) && !f.Contains(@"\obj\") && !f.Contains(@"\bin\")).ToDictionary(f => f, File.ReadAllText);
        string[] Naming(string pattern) => [.. files.Where(f => Regex.IsMatch(f.Value, pattern)).Select(f => Path.GetFileName(f.Key)).Order()];
        Assert.Equal(["SdApi.cs"], Naming("\\[\"ref_images\"\\]"));
        Assert.Single(Regex.Matches(files.Single(f => f.Key.EndsWith("SdApi.cs")).Value, "\\[\"ref_images\"\\]"));
        Assert.Equal(["EditScript.cs"], Naming("\\[\"ref0\"\\]"));
        Assert.Equal(["SdApi.cs"], Naming("EditScript\\.Body|[^.]EditBody\\(request, seed\\)"));
        // One screen asks for an edit, the Edit tab (step 5b), and it asks through its session, the one caller of the engine's edit.
        Assert.Equal(["EditTab.razor"], files.Where(f => f.Key.EndsWith(".razor") && (f.Value.Contains("EditRequest") || f.Value.Contains("EditAsync(Card") || f.Value.Contains("Session.MakeAsync(Card, model, request)") && f.Value.Contains("EditSession Session"))).Select(f => Path.GetFileName(f.Key)));
        Assert.Equal(["EditSession.cs"], Naming("engine\\.EditAsync\\("));
    }

    [Fact]
    public void The_engines_stages_read_as_an_edit_from_start_to_end()
    {
        string[] Told(int steps, params (string Stage, int? Step)[] said)
        {
            var stages = new SdApi.EditStages();
            return [.. said.Select(s => stages.Told(new ImageProgress(s.Stage, s.Step, s.Step is null ? null : steps))).Select(p => p.Step is { } n ? $"{p.Stage} {n}" : p.Stage)];
        }
        // As the three ways reported them (runs of this step).
        Assert.Equal(["preparing", "preparing", "sampling 1", "sampling 1", "sampling 3", "decoding", "decoding"],
            Told(4, ("waiting", null), ("loading", null), ("sampling", 1), ("loading", null), ("sampling", 3), ("vae_decode", null), ("encoding", null)));
        Assert.Equal(["preparing", "preparing", "sampling 7", "decoding"], Told(8, ("executing", null), ("preparing", null), ("sampling", 7), ("loading", null)));
        Assert.DoesNotContain(@"C:\Users", SdApi.EditError(@"file model read denied: C:\Users\x\my lora.safetensors") ?? "");
    }

    // ---- The files ----

    [Fact]
    public void An_edit_model_and_a_drawing_model_are_told_apart_by_the_one_tensor()
    {
        PictureKindFile drawing = PictureKinds.QwenImage.File(PictureFileRole.Model), editing = PictureKinds.QwenImageEdit.File(PictureFileRole.Model);
        string? Judge(PictureKindFile file, bool marked) => PictureKinds.GgufProblem(file, "qwen_image", null, name => marked && name == "__index_timestep_zero__" ? [1] : null);
        Assert.Null(Judge(drawing, false));
        Assert.Null(Judge(editing, true));
        Assert.Contains("it’s one that changes pictures", Judge(drawing, true));
        Assert.NotNull(Judge(editing, false));

        // A vision part belongs to the text encoder of its own width.
        var vision = CheckpointFamilies.Krea2.ForEditing!.Files.Single();
        Assert.Null(PictureKinds.GgufProblem(vision, "clip", null, projectionDim: 2560));
        Assert.Contains("another text encoder", PictureKinds.GgufProblem(vision, "clip", null, projectionDim: 3584));
        Assert.Null(PictureKinds.GgufProblem(PictureKinds.QwenImageEdit.File(PictureFileRole.Vision), "clip", null, projectionDim: 3584));
    }

    [Fact]
    public void The_files_are_pinned_found_in_the_models_folder_and_krea_2_draws_without_its_own()
    {
        Assert.All(EditWays.All.SelectMany(w => w.Files), f => Assert.Equal((64, true), (f.Sha256.Length, f.Bytes > 0)));
        Assert.Equal(["krea2-editing"], CheckpointFamilies.All.Select(f => f.ForEditing?.UseCase).OfType<string>());

        var look = EditWayLibrary.Look(Image, EditWays.Krea2);
        Assert.False(look.Ready);
        Assert.Equal([PictureFileRole.TextEncoder, PictureFileRole.Vae, PictureFileRole.Vision], look.NotReady.Select(f => f.Role));
        Assert.False(Directory.Exists(Image)); // looking creates nothing
        Assert.Equal(PictureKindFileState.Arriving, EditWayLibrary.Look(Image, EditWays.Krea2, [PictureFileRole.Vision]).Files.Single(f => f.Role == PictureFileRole.Vision).State);

        VideoModelsTests.WriteGguf(Path.Combine(Image, "krea2", "mmproj-Qwen3VL-4B-Instruct-F16.gguf"), ("general.architecture", "clip"), ("clip.vision.projection_dim", 2560u));
        Assert.Equal(PictureKindFileState.Ready, EditWayLibrary.Look(Image, EditWays.Krea2).Files.Single(f => f.Role == PictureFileRole.Vision).State);
        // Its checkpoints' own files are as before: the vision part is none of them, and goes without them.
        Assert.DoesNotContain(CheckpointFamilyLibrary.Look(Image, CheckpointFamilies.Krea2).Files, f => f.Role == PictureFileRole.Vision);
        File.WriteAllText(Path.Combine(Image, "krea2", "notes.txt"), "mine");
        Assert.Null(CheckpointFamilyLibrary.DeleteEditing(Image, CheckpointFamilies.Krea2));
        Assert.Equal(["notes.txt"], Directory.GetFiles(Path.Combine(Image, "krea2")).Select(Path.GetFileName));

        // A file under the right name in another model's folder is not taken on trust.
        VideoModelsTests.WriteGguf(Path.Combine(Image, "qwen-image", "Qwen2.5-VL-7B-Instruct.Q8_0.gguf"), ("general.architecture", "qwen2vl"), ("qwen2vl.embedding_length", 3584u));
        Assert.Empty(EditWayLibrary.Copyable(EditWayLibrary.Look(Image, EditWays.QwenImageEdit)));
        Assert.Empty(EditWayLibrary.CopyShared(Image, EditWays.QwenImageEdit));
    }

    [Fact]
    public void Each_download_is_a_job_of_its_own_with_every_pin()
    {
        var krea = CheckpointFamilies.Krea2;
        IReadOnlyDictionary<string, IReadOnlyList<RemoteFile>> Listings(IEnumerable<PictureKindFile> files, long more = 0) =>
            files.GroupBy(f => f.Repo).ToDictionary(g => g.Key, g => (IReadOnlyList<RemoteFile>)[.. g.Select(f => new RemoteFile(f.RepoPath, f.Bytes + more, f.Sha256))]);
        var job = FamilyDownloadJobs.BuildEditing(Root, krea, Listings(krea.ForEditing!.Files));
        Assert.Equal(("krea2-editing", @"D:\m\image\krea2", "Krea 2: for editing"), (job.UseCase, job.Folder, job.Title));
        Assert.Equal(krea.ForEditing.Files.Select(f => (f.FileName, (string?)f.Sha256)), job.Parts.Select(p => (p.FileName, p.Sha256)));
        Assert.Throws<DownloadRefusedException>(() => FamilyDownloadJobs.BuildEditing(Root, krea, Listings(krea.ForEditing.Files, 1)));
        Assert.Throws<DownloadRefusedException>(() => FamilyDownloadJobs.BuildEditing(Root, CheckpointFamilies.Moss, Listings([])));
        // It is never taken for the shared files a checkpoint draws with, nor for a chat model.
        job.Status = DownloadStatus.Running;
        Assert.Empty(FamilyDownloadJobs.Arriving([job], krea));
        Assert.Null(FamilyDownloadJobs.Unfinished([job], krea));
        Assert.Contains("f.ForEditing?.UseCase == job.UseCase)) { }", File.ReadAllText(Path.Combine(TestPaths.Repo, "src", "DogAI.App", "App.xaml.cs")));

        var qwen = PictureKinds.QwenImageEdit;
        Assert.Equal(qwen.Files.Select(f => (f.FileName, (string?)f.Sha256)),
            PictureKindDownloadJobs.PartsFor(qwen.Files, qwen.Name, Listings(qwen.Files)).Select(p => (p.FileName, p.Sha256)));
    }

    // ---- The card ----

    private static (CardCoordinator Coordinator, FakeChatModel Chat, FakeImageEngine Images, FakeCard Card) Rig(long checkpoint = 13 * Gb)
    {
        var chat = new FakeChatModel().Loaded();
        var images = new FakeImageEngine();
        var card = new FakeCard(chat, images) { ChatBytes = 8 * Gb, PictureBytes = 20 * Gb, FreeRam = 50 * Gb, FreeCommit = 55 * Gb };
        return (new CardCoordinator(images, chat, card, _ => checkpoint) { PollInterval = TimeSpan.FromMilliseconds(5) }, chat, images, card);
    }

    [Fact]
    public async Task An_edit_sets_the_chat_model_aside_and_always_tells_the_engine_what_it_may_use()
    {
        foreach (var request in new[] { Klein(), Qwen, Krea })
        {
            var (coordinator, chat, images, card) = Rig();
            var way = EditWays.Of(request.Way)!;
            card.Other = Gb / 2; // 23.5 GB free: never told more than 20
            await coordinator.LoadAsync(way.ModelFor(Root, request.Checkpoint));
            var result = await coordinator.EditAsync(request);
            Assert.Equal(7, result.Seed);
            Assert.True(chat.IsResting);
            Assert.Equal([(double?)20], images.Plans);
            Assert.Same(request, Assert.Single(images.Edits));
            Assert.True(coordinator.HoldsDoorForKind);
        }
    }

    [Fact]
    public async Task Too_little_room_a_wrong_request_or_another_model_is_refused_before_anything_moves()
    {
        foreach (var request in new[] { Klein(), Qwen, Krea })
        {
            var way = EditWays.Of(request.Way)!;
            var (coordinator, chat, images, card) = Rig();
            await coordinator.LoadAsync(way.ModelFor(Root, request.Checkpoint));
            card.Other = 24 * Gb - way.LeastPlanBytes - 2 * Gb; // a gigabyte short of the least plan and the reserve
            var refused = await Assert.ThrowsAsync<ImageEngineException>(() => coordinator.EditAsync(request));
            Assert.StartsWith(way.Name + " needs about", refused.Message);
            Assert.True(chat.IsLoaded);

            card.Other = Gb;
            await Assert.ThrowsAsync<ImageEngineException>(() => coordinator.EditAsync(request with { Instruction = "" }));
            Assert.True(chat.IsLoaded);
            card.FreeCommit = way.HostBytes - Gb;
            refused = await Assert.ThrowsAsync<ImageEngineException>(() => coordinator.EditAsync(request));
            Assert.Contains("free memory (RAM)", refused.Message);

            await coordinator.LoadAsync(ImageFolders.ModelFor(Root, "sdxl.safetensors", null, ImagePrediction.Auto));
            await Assert.ThrowsAsync<ImageEngineException>(() => coordinator.EditAsync(request));
            Assert.Empty(images.Edits);
        }
        // A checkpoint larger than the card stays in system memory, as in Create.
        Assert.Equal(46 * Gb, EditWays.Krea2.MemoryFor(25_640_200_688).LeastFreeRamBytes);
        Assert.Equal(EditWays.Krea2.HostBytes, EditWays.Krea2.MemoryFor(18_638_101_510).LeastFreeRamBytes);
        Assert.Contains("Press **Update**", EditWays.Klein4B.EngineProblem("master-1127-79dc7ca"));
        Assert.Null(EditWays.Klein4B.EngineProblem(PictureEngine.Tag));
    }

    [Fact]
    public async Task The_engine_itself_refuses_a_model_that_is_not_the_ways()
    {
        var paths = new AppPaths(_root);
        using var http = new LoopbackHttp();
        using var server = new ImageServer(http, new SdServerLocator(paths), paths);
        await Assert.ThrowsAsync<ImageEngineException>(() => server.EditPlannedAsync(Klein() with { Sources = [] }, 12));
        Assert.Contains("No picture model", (await Assert.ThrowsAsync<ImageEngineException>(() => server.EditPlannedAsync(Klein(), 12))).Message);
        Assert.False(server.IsRunning);
    }

    // ---- LoRAs ----

    private static LoraFile Lora(string path, ImageFamily? made = ImageFamily.Krea2) => new(path, new LoraFacts([], [], made, false));

    [Fact]
    public async Task A_lora_made_for_editing_is_offered_for_its_task_and_nowhere_else()
    {
        var catalog = new ImageModelCatalog();
        LoraFile ink = Lora("ink.safetensors"), general = Lora("own/krea_general-Edit_v2.safetensors"), identity = Lora("k2 Identity-Edit.safetensors"),
            named = Lora("x1.safetensors"), edition = Lora("edition_two.safetensors"), sdxl = Lora("photo_edit.safetensors", null), moss = Lora("moss-edit.safetensors", ImageFamily.Moss);
        LoraFile[] all = [ink, general, identity, named, edition, sdxl, moss];
        // Whole words of the name, and only for a family that changes pictures.
        Assert.Equal([ink, named, edition, sdxl, moss], LoraUses.Offered(all, catalog));
        Assert.Equal([general], LoraUses.Offered(all, catalog, EditTask.Change));
        Assert.Equal([identity], LoraUses.Offered(all, catalog, EditTask.NewScene));

        // The owner's own name counts too, and the owner's word is above every guess.
        await catalog.SetLoraNameAsync("x1.safetensors", "My edit helper");
        Assert.Equal([general, named], LoraUses.Offered(all, catalog, EditTask.Change));
        await catalog.SetLoraUsedForAsync("x1.safetensors", LoraUseFor.Drawing);
        await catalog.SetLoraUsedForAsync("own/krea_general-Edit_v2.safetensors", LoraUseFor.PersonInANewScene);
        Assert.Equal([ink, named, edition, sdxl, moss], LoraUses.Offered(all, catalog));
        Assert.Equal([general, identity], LoraUses.Offered(all, catalog, EditTask.NewScene));
        await catalog.SetLoraUsedForAsync("own/krea_general-Edit_v2.safetensors", null);
        Assert.Equal([general], LoraUses.Offered(all, catalog, EditTask.Change));
        // No word of the owner's makes an SDXL LoRA an editing one.
        await catalog.SetLoraUsedForAsync("photo_edit.safetensors", LoraUseFor.ChangingAPicture);
        Assert.Contains(sdxl, LoraUses.Offered(all, catalog));
        await Assert.ThrowsAsync<InvalidOperationException>(() => catalog.SetLoraUsedForAsync("x1.safetensors", (LoraUseFor)9));
        await Assert.ThrowsAnyAsync<Exception>(() => catalog.SetLoraUsedForAsync(@"..\x.safetensors", LoraUseFor.Drawing));
    }

    [Fact]
    public async Task Marking_a_lora_is_kept_and_changes_no_request_and_no_card()
    {
        var store = new MemoryDocumentStore();
        var catalog = new ImageModelCatalog(store);
        await catalog.LoadAsync();
        var facts = Lora("ink.safetensors").Facts!;
        string Body() => SdApi.Body(ImagePrompt.Compose(CheckpointSettings.ForKrea2, "a lighthouse", [("ink.safetensors", catalog.LoraToDraw("ink.safetensors", facts))], seed: 7), 7).ToJsonString();
        var before = Body();
        await catalog.SetLoraUsedForAsync("ink.safetensors", LoraUseFor.ChangingAPicture);
        Assert.Equal(before, Body());
        Assert.False(catalog.IsLoraChanged("ink.safetensors"));

        var again = new ImageModelCatalog(store);
        await again.LoadAsync();
        Assert.Equal(LoraUseFor.ChangingAPicture, again.UsedForOf("ink.safetensors", facts));
        // The one finder every place that draws uses leaves such LoRAs out.
        Assert.Contains("LoraUses.Offered(fitting, Catalog, Editing)", File.ReadAllText(Path.Combine(TestPaths.Repo, "src", "DogAI.UI", "Components", "Images", "LoraFinderBox.razor")));
    }
}
