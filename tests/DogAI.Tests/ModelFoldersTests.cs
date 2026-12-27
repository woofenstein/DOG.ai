using System.Diagnostics;
using DogAI.Core;
using DogAI.Core.Library;
using DogAI.Core.Models;
using DogAI.Core.Net;
using DogAI.Core.Settings;
using DogAI.Data;
using DogAI.Engine;
using DogAI.Engine.Images;
using DogAI.Engine.Video;
using DogAI.Hub;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace DogAI.Tests;

/// <summary>Text models in <c>text\chat</c> and <c>text\search</c>, saved paths that follow them, and no empty folders left (owner, 2026-12-24).</summary>
public sealed class ModelFoldersTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dogai-folders-" + Guid.NewGuid().ToString("N"));
    private string Models => Path.Combine(_dir, "Models");

    public ModelFoldersTests() => Directory.CreateDirectory(Models);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        // Links first: a recursive delete must never reach through one.
        foreach (var link in new DirectoryInfo(_dir).EnumerateDirectories("*", SearchOption.TopDirectoryOnly).Concat(new DirectoryInfo(Models).EnumerateDirectories())
                     .Where(d => d.Attributes.HasFlag(FileAttributes.ReparsePoint)).ToList()) link.Delete();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private string At(params string[] parts) => Path.Combine([Models, .. parts]);

    private string Chat(params string[] parts)
    {
        var path = At(parts);
        VideoModelsTests.WriteGguf(path, ("general.architecture", "llama"), ("general.name", "Made Up"), ("llama.embedding_length", 4096u));
        return path;
    }

    private string Projector(params string[] parts)
    {
        var path = At(parts);
        VideoModelsTests.WriteGguf(path, ("general.architecture", "clip"), ("general.type", "mmproj"), ("clip.has_vision_encoder", true), ("clip.vision.projection_dim", 4096u));
        return path;
    }

    private string Touch(params string[] parts)
    {
        var path = At(parts);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [1]);
        return path;
    }

    private void Link(string name, string target)
    {
        using var run = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{At(name)}\" \"{target}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!;
        run.WaitForExit();
        Assert.True(Directory.Exists(At(name)));
    }

    [Fact]
    public void Downloads_go_to_a_folder_per_model_under_chat_or_search()
    {
        Assert.Equal(At("text", "chat", "gemma-GGUF"), TextModels.ForRepo(Models, "someone/gemma-GGUF", search: false));
        Assert.Equal(At("text", "search", "bge-m3-GGUF"), TextModels.ForRepo(Models, "someone/bge-m3-GGUF", search: true));
        Assert.Equal(At("text", "search", "Qwen3-Embedding-0.6B-GGUF"), TextModels.ForRepo(Models, "Qwen/Qwen3-Embedding-0.6B-GGUF", search: false));
    }

    [Fact]
    public void The_first_start_moves_text_models_and_removes_the_empty_folders()
    {
        Chat("Qwen3.5-9B", "a-Q8_0.gguf");
        Projector("Qwen3.5-9B", "mmproj-F16.gguf");
        Chat("Qwen3-Embedding-0.6B-Q8_0.gguf");
        Touch("Paused-GGUF", "b-Q4_K_M.gguf.part");
        Touch("Paused-GGUF", "b-Q4_K_M.gguf.part.segments");
        Directory.CreateDirectory(At("Gone-GGUF"));
        Directory.CreateDirectory(At("Gone-too", "inside"));
        Directory.CreateDirectory(At("image", "vae"));
        Directory.CreateDirectory(At("image", "qwen-image-2.1"));
        Touch("voice", "ggml-tiny.bin");

        Assert.Equal(new TextModelFolders.Result(3, 0, 3), TextModelFolders.Tidy(Models, []));

        Assert.True(File.Exists(At("text", "chat", "Qwen3.5-9B", "a-Q8_0.gguf")));
        Assert.True(File.Exists(At("text", "chat", "Qwen3.5-9B", "mmproj-F16.gguf")));
        Assert.True(File.Exists(At("text", "chat", "Paused-GGUF", "b-Q4_K_M.gguf.part.segments")));
        Assert.True(File.Exists(At("text", "search", "Qwen3-Embedding-0.6B-Q8_0.gguf")));
        Assert.Equal(["image", "text", "voice"], Directory.GetFileSystemEntries(Models).Select(Path.GetFileName).Order());
        Assert.Equal(["vae"], Directory.GetDirectories(At("image")).Select(Path.GetFileName));
        Assert.Equal(2, ModelLibrary.Scan(Models).Count);

        // Once only: a model dropped at the top later stays where the owner put it.
        Chat("Mine", "c.gguf");
        Assert.Null(TextModelFolders.Tidy(Models, []));
        Assert.True(File.Exists(At("Mine", "c.gguf")));
    }

    [Fact]
    public void A_loose_model_moves_with_all_its_parts_and_its_projector()
    {
        Chat("big-00001-of-00002.gguf");
        Touch("big-00002-of-00002.gguf");
        Projector("mmproj-big.gguf");
        Assert.NotNull(TextModelFolders.Tidy(Models, []));
        Assert.Equal(["big-00001-of-00002.gguf", "big-00002-of-00002.gguf", "mmproj-big.gguf"],
            Directory.GetFiles(At("text", "chat")).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void What_is_not_dogais_to_move_stays()
    {
        var elsewhere = Path.Combine(_dir, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        File.WriteAllBytes(Path.Combine(elsewhere, "linked.gguf"), [1]);
        Link("Linked", elsewhere);
        Chat("Extra", "e.gguf");
        Chat("Holds-extra", "h.gguf");
        Directory.CreateDirectory(At("Empty-extra"));
        Chat("LMStudio", "author", "repo", "deep.gguf");
        Touch("Notes", "readme.txt");
        File.SetAttributes(Touch("Hidden", "desktop.ini"), FileAttributes.Hidden | FileAttributes.System);
        Directory.CreateDirectory(At(".cache"));

        var result = TextModelFolders.Tidy(Models, [At("Extra"), At("Holds-extra", "sub"), At("Empty-extra")]);

        Assert.Equal(new TextModelFolders.Result(0, 0, 0), result);
        Assert.Equal([".cache", "Empty-extra", "Extra", "Hidden", "Holds-extra", "Linked", "LMStudio", "Notes", "text"],
            Directory.GetDirectories(Models).Select(Path.GetFileName).Order(StringComparer.OrdinalIgnoreCase));
        Assert.True(File.Exists(Path.Combine(elsewhere, "linked.gguf")));
    }

    [Fact]
    public void A_model_another_program_holds_stays_and_still_counts()
    {
        var path = Chat("Held", "h.gguf");
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Equal(new TextModelFolders.Result(0, 1, 0), TextModelFolders.Tidy(Models, []));
        Assert.Equal(path, Assert.Single(ModelLibrary.Scan(Models)).Path);
        Assert.Null(TextModelFolders.Moved(Models, path));
    }

    [Fact]
    public void A_models_folder_that_is_not_there_is_left_alone()
    {
        var gone = Path.Combine(_dir, "unplugged");
        Assert.Null(TextModelFolders.Tidy(gone, []));
        Assert.Null(TextModelFolders.Tidy(null, []));
        Assert.False(Directory.Exists(gone));
    }

    [Fact]
    public async Task Every_saved_path_follows_the_files()
    {
        var a = Chat("Qwen3.5-9B", "a.gguf");
        var longer = Chat("Qwen3.5-9B-Longer", "l.gguf");
        var search = Chat("My-Embedding.gguf");
        Touch("Paused", "p.gguf.part");
        var outside = Path.Combine(_dir, "other", "o.gguf");
        var gone = At("Deleted", "d.gguf");

        var services = new ServiceCollection();
        services.AddSingleton(new AppPaths(Path.Combine(_dir, "data")));
        services.AddDogData();
        await using var provider = services.BuildServiceProvider();
        Directory.CreateDirectory(Path.Combine(_dir, "data"));
        await provider.MigrateDogDatabaseAsync();
        var store = provider.GetRequiredService<ISettingsStore>();
        var documents = provider.GetRequiredService<IDocumentStore>();
        var records = provider.GetRequiredService<IModelRecordStore>();
        // The case of a saved path can differ from the folder's own.
        await store.SaveAsync(new AppSettings
        {
            ModelsDirectory = Models,
            LastModelPath = a.ToUpperInvariant(),
            DefaultModels = new Dictionary<string, string> { ["general"] = a, ["story"] = longer, ["embedding"] = search, ["characters"] = outside },
        });
        await documents.SaveAsync("downloads", new List<DownloadJob>
        {
            new() { Repo = "x/Paused", Title = "p", Folder = At("Paused"), Status = DownloadStatus.Paused, Parts = [new DownloadPart { Url = "https://huggingface.co/p", FileName = "p.gguf", Size = 1 }] },
            new() { Repo = "x/m", Title = "m", Folder = At("Qwen3.5-9B"), ForModel = a, Parts = [new DownloadPart { Url = "https://huggingface.co/m", FileName = "m.gguf", Size = 1 }] },
        });
        await documents.SaveAsync("assistants", new List<Assistant> { new() { Name = "Écrivain", ModelPath = longer } });
        await records.SaveAsync(new ModelRecord { Path = a, Repo = "x/a", BenchTokensPerSecond = 42 });
        await records.SaveAsync(new ModelRecord { Path = gone, Repo = "x/gone" });

        TextModelFolders.Tidy(Models, []);
        Assert.Equal(9, await TextModelFolders.FollowAsync(store, documents, records));

        var settings = await store.LoadAsync();
        var newA = At("text", "chat", "Qwen3.5-9B", "a.gguf");
        Assert.Equal(newA, settings.LastModelPath, ignoreCase: true);
        Assert.Equal(newA, settings.DefaultModels["general"]);
        Assert.Equal(At("text", "chat", "Qwen3.5-9B-Longer", "l.gguf"), settings.DefaultModels["story"]);
        Assert.Equal(At("text", "search", "My-Embedding.gguf"), settings.DefaultModels["embedding"]);
        Assert.Equal(outside, settings.DefaultModels["characters"]);
        var jobs = (await documents.LoadAsync<List<DownloadJob>>("downloads"))!;
        Assert.Equal([At("text", "chat", "Paused"), At("text", "chat", "Qwen3.5-9B")], jobs.Select(j => j.Folder));
        Assert.Equal(newA, jobs[1].ForModel);
        var assistant = Assert.Single((await documents.LoadAsync<List<Assistant>>("assistants"))!);
        Assert.Equal(("Écrivain", settings.DefaultModels["story"]), (assistant.Name, assistant.ModelPath));
        var record = await records.FindAsync(newA);
        Assert.Equal(("x/a", 42.0), (record!.Repo, record.BenchTokensPerSecond));
        Assert.Null(await records.FindAsync(a));
        Assert.NotNull(await records.FindAsync(gone));

        Assert.Equal(0, await TextModelFolders.FollowAsync(store, documents, records));
    }

    [Fact]
    public void Deleting_a_model_takes_its_empty_folder_and_nothing_else()
    {
        var settings = new AppSettings { ModelsDirectory = Models, ExtraModelFolders = [At("Extra"), Path.Combine(_dir, "other")] };
        void Delete(string path)
        {
            File.Delete(path);
            TextModels.CleanAfterDelete(settings, path);
        }

        Delete(Chat("text", "chat", "One", "m.gguf"));
        Assert.False(Directory.Exists(At("text", "chat", "One")));
        Assert.True(Directory.Exists(At("text", "chat")));

        var second = Chat("text", "chat", "Two", "b.gguf");
        Delete(Chat("text", "chat", "Two", "a.gguf"));
        Assert.True(File.Exists(second));

        Touch("text", "chat", "Three", "half.gguf.part");
        Delete(Chat("text", "chat", "Three", "m.gguf"));
        Assert.True(File.Exists(At("text", "chat", "Three", "half.gguf.part")));

        Delete(Chat("Old-place", "m.gguf"));
        Assert.False(Directory.Exists(At("Old-place")));

        Delete(Chat("Extra", "sub", "m.gguf"));
        Assert.True(Directory.Exists(At("Extra", "sub")));
        var other = Path.Combine(_dir, "other", "sub", "m.gguf");
        Directory.CreateDirectory(Path.GetDirectoryName(other)!);
        TextModels.CleanAfterDelete(settings, other);
        Assert.True(Directory.Exists(Path.GetDirectoryName(other)));
        Assert.True(Directory.Exists(Models));
    }

    [Fact]
    public void Deleting_the_last_file_of_an_image_or_video_subfolder_takes_the_subfolder()
    {
        Assert.Null(ImageLibrary.DeleteFile(At("image"), Touch("image", "loras", "Styles", "s.safetensors")));
        Assert.Null(VideoLibrary.DeleteOther(At("video"), Touch("video", "vae", "Old", "v.safetensors")));
        Assert.Null(VideoLoraLibrary.Delete(At("video"), "Pairs/" + Path.GetFileName(Touch("video", "loras", "Pairs", "p.safetensors"))));
        Assert.Null(LtxCheckpointLibrary.Delete(At("video"), "Big/" + Path.GetFileName(Touch("video", "checkpoints", "Big", "c.safetensors"))));
        foreach (var kept in new[] { At("image", "loras"), At("video", "vae"), At("video", "loras"), At("video", "checkpoints") })
            Assert.Empty(Directory.GetFileSystemEntries(kept));
    }

    [Fact]
    public void A_link_is_never_removed_as_an_empty_folder()
    {
        var target = Path.Combine(_dir, "target");
        Directory.CreateDirectory(target);
        Link("Linked", target);
        Assert.False(EmptyFolders.Remove(At("Linked")));
        Assert.False(EmptyFolders.RemoveTree(At("Linked")));
        Assert.True(Directory.Exists(At("Linked")));
    }

    [Theory]
    [InlineData(false, "text", "chat", "Model-GGUF")]
    [InlineData(false, "image", "qwen-image")]
    [InlineData(false, "voice", "pack")]
    [InlineData(true, "image", "checkpoints")]
    [InlineData(true, "image", "loras")]
    [InlineData(true, "video")]
    [InlineData(true, "voice")]
    public async Task Taking_an_unfinished_download_off_the_list_removes_only_a_folder_of_its_own(bool stays, params string[] folder)
    {
        var gate = new OnlineGate();
        using var manager = new DownloadManager(new HttpClient(new GatedHttpHandler(gate, new NetworkAudit(), new FileServer())), new MemoryDocumentStore(), new OnlineSession(gate), new HfToken(), _ => null);
        var job = await manager.EnqueueAsync(new DownloadJob
        {
            Repo = "x/y", Title = "y", Folder = At(folder),
            Parts = [new DownloadPart { Url = "https://huggingface.co/x/y/resolve/main/f.bin", FileName = "f.bin", Size = 10 }],
        });
        await manager.IdleAsync();
        Touch([.. folder, "f.bin.part"]);

        await manager.RemoveAsync(job.Id);

        Assert.Equal(stays, Directory.Exists(At(folder)));
    }
}
