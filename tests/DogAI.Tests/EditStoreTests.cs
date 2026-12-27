using System.IO.Compression;
using System.Text;
using DogAI.Core;
using DogAI.Core.Images;
using DogAI.Core.Privacy;
using DogAI.Data;
using DogAI.Engine.Images;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace DogAI.Tests;

/// <summary>
/// Kept edits (M45 step 5a): the row with what it was made for, the pictures it was made from in a table of their own, both
/// gone together, and a database from before upgraded with every picture and lettering as it was.
/// </summary>
public sealed class EditStoreTests : IDisposable
{
    private const string Before = "20261222115514_StoryReading";
    private const string Marker = "Quollharbor";
    private static readonly byte[] SourceMark = Encoding.ASCII.GetBytes("\u0001EDIT-SOURCE-BYTES-NUMBAT\u0002");
    private readonly string _root = Path.Combine(Path.GetTempPath(), "dogai-editstore-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private (AppPaths Paths, byte[]? Key) Install(string name, string? password = null)
    {
        var paths = new AppPaths(Path.Combine(_root, name));
        paths.EnsureCreated();
        if (password is null) return (paths, null);
        var made = LockFile.Create(password, 1000);
        made.File.Write(paths.LockFile);
        return (paths, made.DatabaseKey);
    }

    private static ServiceProvider Open(AppPaths paths, byte[]? key)
    {
        var services = new ServiceCollection().AddSingleton(paths);
        if (key is not null) services.AddSingleton(new DatabaseKey(key));
        return services.AddDogData().BuildServiceProvider();
    }

    private static async Task Use(AppPaths paths, byte[]? key, Func<IServiceProvider, Task> work)
    {
        await using (var services = Open(paths, key))
        {
            await services.MigrateDogDatabaseAsync();
            await work(services);
            await services.GetRequiredService<DatabaseTidy>().SettledAsync();
        }
        SqliteConnection.ClearAllPools();
    }

    private static byte[] Source(int seed) => EditTests.Png(832, 1216, [(byte)seed, .. SourceMark, (byte)seed]);

    private static EditRequest Request(PictureModelKind way = PictureModelKind.QwenImageEdit, params byte[][] sources) =>
        new($"Put the {Marker} lamp on the table.", sources.Length == 0 ? [Source(1), Source(2)] : sources, EditTask.NewScene, way, 832, 1216, 77);

    private static EditRequest KreaRequest() => Request(PictureModelKind.Krea2, Source(1)) with { Checkpoint = @"own\k.safetensors", Lora = new LoraUse(@"own\edit.safetensors", 0.8) };

    private static Picture Edit(EditRequest request, int seed = 1) =>
        Picture.OfEdit(PictureOwners.Images, PictureOwners.ImagesOwner, request, new ImageResult([KeptPictureTests.Webp(832, 1216, seed: seed)], ImageFormat.Webp, 77));

    private static bool Holds(string folder, byte[] piece) => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any(f =>
    {
        try
        {
            using var stream = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            return bytes.AsSpan().IndexOf(piece) >= 0;
        }
        catch (FileNotFoundException) { return false; }
    });

    private static List<string> Strings(AppPaths paths, byte[]? key, string sql)
    {
        using var db = new SqliteConnection(DatabaseLock.ConnectionString(paths.DatabaseFile, key));
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = sql;
        var list = new List<string>();
        using var reader = command.ExecuteReader();
        while (reader.Read()) list.Add(reader.GetString(0));
        return list;
    }

    [Fact]
    public async Task An_edit_is_kept_with_its_pictures_and_is_made_again_by_the_same_request()
    {
        var (paths, _) = Install("a");
        await Use(paths, null, async s =>
        {
            var store = s.GetRequiredService<IPictureStore>();
            foreach (var request in new[] { Request(), Request(PictureModelKind.Flux2Klein4B, Source(3)), KreaRequest() })
            {
                var way = EditWays.Of(request.Way)!;
                var picture = Edit(request);
                Assert.Empty(picture.Problems());
                var id = (await store.AddAsync(picture)).Id;
                var back = (await store.GetAsync(id))!;
                Assert.Equal((EditTask.NewScene, way.Kind, 77L), (back.EditTask!.Value, back.Kind, back.Seed));
                Assert.Null(back.Sources); // read only when asked for
                var sources = await store.SourcesAsync(id);
                Assert.Equal(request.Sources, sources);
                // The very request, but for how a path's folder is written; and the model it was made with.
                var again = back.ToEdit(sources)!;
                Assert.Empty(again.Problems());
                Assert.Equal(request with { Sources = sources, Checkpoint = request.Checkpoint?.Replace('\\', '/'), Lora = request.Lora is { } l ? l with { Path = l.Path.Replace('\\', '/') } : null }, again);
                Assert.Equal(way.ModelFor(@"D:\m\image", request.Checkpoint?.Replace('\\', '/')), back.ModelIn(@"D:\m\image"));
                if (!way.ByScript) Assert.Equal(SdApi.EditBody(request, 77).ToJsonString(), SdApi.EditBody(again, back.Seed).ToJsonString());
                else Assert.Equal(EditScript.Body(back.ModelIn(@"D:\m\image"), request, 77).ToJsonString(), EditScript.Body(back.ModelIn(@"D:\m\image"), again, back.Seed).ToJsonString());
            }
            // The speed LoRA is part of the model, not one the owner used.
            var listed = await store.ListAsync(PictureOwners.Images, PictureOwners.ImagesOwner);
            Assert.All(listed, p => Assert.Equal(EditTask.NewScene, p.EditTask));
            Assert.Empty(listed.Single(p => p.Kind == PictureModelKind.QwenImageEdit).Loras);
            Assert.All((await store.PageAsync(PictureQuery.Images("lamp"))).Pictures, p => Assert.Equal(EditTask.NewScene, p.EditTask));
        });
        Assert.Equal(["0", "1"], Strings(paths, null, "SELECT CAST(Position AS TEXT) FROM PictureSources WHERE PictureId = 1 ORDER BY Position"));
        Assert.Equal(["832x1216"], Strings(paths, null, "SELECT DISTINCT Width || 'x' || Height FROM PictureSources"));
        Assert.Equal(["PictureId", "Position", "Width", "Height", "Bytes", "Image"], Strings(paths, null, "SELECT name FROM pragma_table_info('PictureSources') ORDER BY cid"));
    }

    [Fact]
    public async Task An_edit_without_its_pictures_and_a_drawn_picture_with_some_are_refused_whole()
    {
        var (paths, _) = Install("a");
        await Use(paths, null, async s =>
        {
            var store = s.GetRequiredService<IPictureStore>();
            foreach (var change in new Action<Picture>[] { p => p.Sources = null, p => p.Sources = [[1, 2, 3]], p => p.EditTask = null, p => p.Vae = null, p => p.TextEncoder = @"C:\x\y.gguf", p => p.Kind = PictureModelKind.Sdxl })
            {
                var picture = Edit(Request());
                change(picture);
                Assert.NotEmpty(picture.Problems());
                await Assert.ThrowsAnyAsync<Exception>(() => store.AddAsync(picture));
            }
            Assert.Empty(await store.ListAsync(PictureOwners.Images, PictureOwners.ImagesOwner));
        });
        Assert.Equal(["0"], Strings(paths, null, "SELECT CAST(COUNT(*) AS TEXT) FROM PictureSources"));
    }

    [Fact]
    public async Task A_removed_edit_takes_its_pictures_out_of_the_data_folder()
    {
        var (paths, _) = Install("a");
        await Use(paths, null, async s =>
        {
            var store = s.GetRequiredService<IPictureStore>();
            var id = (await store.AddAsync(Edit(Request()))).Id;
            await s.GetRequiredService<DatabaseTidy>().SettledAsync();
            Assert.True(Holds(paths.Root, SourceMark));
            await store.DeleteAsync(id);
            await s.GetRequiredService<DatabaseTidy>().SettledAsync();
            Assert.Empty(await store.SourcesAsync(id));
            Assert.False(Holds(paths.Root, SourceMark));
            Assert.False(Holds(paths.Root, Encoding.UTF8.GetBytes(Marker)));
        });
    }

    /// <summary>From today's last migration before this step, with a lettered SDXL picture, a removed one and a message's; plain and locked, and back.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_database_from_before_is_upgraded_with_its_pictures_and_lettering_as_they_were_and_can_go_back(bool locked)
    {
        var (paths, key) = Install("a", locked ? "pw" : null);
        byte[] ImageOf(long id) => KeptPictureTests.Webp(832, 1216, seed: (int)id);
        await using (var services = Open(paths, key))
        {
            await using var db = await services.GetRequiredService<IDbContextFactory<DogDbContext>>().CreateDbContextAsync();
            await db.GetService<IMigrator>().MigrateAsync(Before);
            for (var i = 1; i <= 3; i++)
                await db.Database.ExecuteSqlRawAsync(
                    "INSERT INTO Pictures (OwnerKind, OwnerId, ImageWidth, ImageHeight, ImageBytes, Checkpoint, Vae, Prediction, Prompt, NegativePrompt, " +
                    "Width, Height, Seed, Steps, Sampler, Scheduler, Guidance, ClipSkip, Loras, Hires, CreatedAt, Kind, TextEncoder, FlowShift, Preview, Image) VALUES " +
                    "('images', 0, 832, 1216, {0}, 'nova.safetensors', NULL, 0, {1}, 'lowres', 832, 1216, {2}, 28, 'euler', NULL, 5.5, 2, '[]', NULL, '2026-12-24 10:00:00', 'Sdxl', NULL, NULL, NULL, {3})",
                    ImageOf(i).Length, $"a lighthouse, {Marker}{i}", 4000 + i, ImageOf(i));
            await db.Database.ExecuteSqlRawAsync("INSERT INTO Letterings (PictureId, Width, Height, ChangedAt, Pieces) VALUES (1, 832, 1216, '2026-12-24 10:00:00', {0})",
                new Lettering(832, 1216, [LetteringPiece.Of(LetteringKind.Sound, new LetteringBox(0.6, 0.6, 0.3, 0.2), null, "KRUNCH!")]).PiecesJson());
            await db.Database.ExecuteSqlRawAsync("DELETE FROM Pictures WHERE Id = 3");
        }
        SqliteConnection.ClearAllPools();

        await Use(paths, key, async s =>
        {
            var store = s.GetRequiredService<IPictureStore>();
            foreach (var id in new long[] { 1, 2 })
            {
                var picture = (await store.GetAsync(id))!;
                Assert.Equal(ImageOf(id), picture.Image);
                Assert.Null(picture.EditTask);
                Assert.Null(picture.ToEdit([]));
                Assert.Equal(($"a lighthouse, {Marker}{id}", 4000 + id), (picture.Prompt, picture.Seed));
                Assert.Empty(await store.SourcesAsync(id));
            }
            var letterings = s.GetRequiredService<ILetteringStore>();
            Assert.Equal("KRUNCH!", Assert.Single((await letterings.GetAsync(1))!.Pieces).Words);
            Assert.Equal(4, (await store.AddAsync(Edit(KreaRequest()))).Id); // ids go on: the removed third is never given again
            await store.DeleteAsync(1);
            Assert.Null(await letterings.GetAsync(1)); // the lettering's trigger is back on the rebuilt table
        });
        Assert.Equal(["Letterings_picture_ad", "PictureSources_picture_ad"], Strings(paths, key, "SELECT name FROM sqlite_master WHERE type = 'trigger' AND tbl_name = 'Pictures' ORDER BY name"));
        Assert.Equal(["Pictures_character_ad", "Pictures_message_ad", "Pictures_persona_ad"], Strings(paths, key, "SELECT name FROM sqlite_master WHERE type = 'trigger' AND name LIKE 'Pictures!_%' ESCAPE '!' ORDER BY name"));
        Assert.Equal(["IX_Pictures_OwnerKind_OwnerId"], Strings(paths, key, "SELECT name FROM sqlite_master WHERE type = 'index' AND tbl_name = 'Pictures' AND sql IS NOT NULL"));
        Assert.Equal(["EditTask", "Preview", "Image"], Strings(paths, key, "SELECT name FROM pragma_table_info('Pictures') ORDER BY cid").TakeLast(3));
        Assert.False(Holds(paths.Root, Encoding.UTF8.GetBytes(Marker + "3")));
        Assert.Equal(!locked, Holds(paths.Root, SourceMark));

        await using (var services = Open(paths, key))
        {
            await using var db = await services.GetRequiredService<IDbContextFactory<DogDbContext>>().CreateDbContextAsync();
            await db.GetService<IMigrator>().MigrateAsync(Before);
        }
        SqliteConnection.ClearAllPools();
        Assert.Equal(["2", "4"], Strings(paths, key, "SELECT CAST(Id AS TEXT) FROM Pictures ORDER BY Id"));
        Assert.Equal(["FlowShift", "Preview", "Image"], Strings(paths, key, "SELECT name FROM pragma_table_info('Pictures') ORDER BY cid").TakeLast(3));
        Assert.Empty(Strings(paths, key, "SELECT name FROM sqlite_master WHERE name LIKE '%PictureSources%'"));
        Assert.Equal(["Letterings_picture_ad"], Strings(paths, key, "SELECT name FROM sqlite_master WHERE type = 'trigger' AND tbl_name = 'Pictures'"));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task A_backup_and_restore_bring_an_edit_and_its_pictures_back(bool backupLocked, bool hereLocked)
    {
        var (source, sourceKey) = Install("source", backupLocked ? "backup password" : null);
        await Use(source, sourceKey, s => s.GetRequiredService<IPictureStore>().AddAsync(Edit(Request())));
        Assert.Equal(!backupLocked, Holds(source.Root, SourceMark));
        var zip = Path.Combine(_root, "backup.zip");
        await DatabaseBackup.CreateAsync(source, zip, "1.0.0", key: sourceKey);
        var unpacked = Path.Combine(_root, "unpacked");
        ZipFile.ExtractToDirectory(zip, unpacked);
        Assert.Equal(!backupLocked, Holds(unpacked, SourceMark));

        var (here, hereKey) = Install("here", hereLocked ? "my password" : null);
        await Use(here, hereKey, _ => Task.CompletedTask);
        await DatabaseBackup.StageAsync(here, zip, key: hereKey, backupPassword: backupLocked ? "backup password" : null);
        Assert.NotNull(DatabaseBackup.ApplyPending(here));
        byte[]? key = null;
        if (backupLocked || hereLocked)
        {
            Assert.Equal(DataLockState.Locked, DataLock.Look(here, out var file));
            key = file!.OpenWithPassword(hereLocked ? "my password" : "backup password")!;
            DataLock.Settle(here, file, key);
        }
        DatabaseBackup.FinishRestore(here, key);
        await Use(here, key, async s =>
        {
            var store = s.GetRequiredService<IPictureStore>();
            Assert.Equal(Request().Sources, await store.SourcesAsync(1));
            await store.DeleteAsync(1);
            Assert.Empty(await store.SourcesAsync(1)); // the trigger came back with the restored database
        });
    }
}
