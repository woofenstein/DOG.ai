using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using DogAI.Core;
using DogAI.Core.Images;
using DogAI.Engine;
using DogAI.Engine.Images;
using Xunit.Abstractions;

namespace DogAI.Tests;

/// <summary>
/// Changes a real picture with the real engine, one way a run (M45 step 5a). It needs <c>DOGAI_SD_SERVER</c>,
/// <c>DOGAI_TEST_EDIT_WAY</c> (qwen-image-edit, flux2-klein-4b or krea2), <c>DOGAI_TEST_EDIT_DIR</c> (an image models folder
/// with the way's files) and <c>DOGAI_TEST_EDIT_PICTURE</c> (a PNG, JPEG or plain WebP); for Krea 2 also
/// <c>DOGAI_TEST_EDIT_CHECKPOINT</c> and <c>DOGAI_TEST_EDIT_LORA</c> (paths inside their folders). It draws: about a minute,
/// alone, and only while the owner allows pictures to be made. The engine is always told what of the card it may use.
/// </summary>
public class EditSmokeTests(ITestOutputHelper output)
{
    private const string Marker = "quokkalanternmarker";
    private static string? Set(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : null;

    [Fact]
    public async Task A_picture_is_changed_the_same_way_again_across_a_restart_and_the_log_says_nothing_of_it()
    {
        if (Set(SdServerLocator.OverrideVariable) is null || EditWays.All.FirstOrDefault(w => w.Id == Set("DOGAI_TEST_EDIT_WAY")) is not { } way
            || Set("DOGAI_TEST_EDIT_DIR") is not { } images || Set("DOGAI_TEST_EDIT_PICTURE") is not { } file) return;
        var look = EditWayLibrary.Look(images, way);
        Assert.True(look.Ready, string.Join(", ", look.NotReady.Select(f => f.Role)));

        var root = Path.Combine(Path.GetTempPath(), "dogai-editsmoke-" + Guid.NewGuid().ToString("N"));
        var logged = new List<string>();
        try
        {
            var paths = new AppPaths(root);
            paths.EnsureCreated();
            using var http = new LoopbackHttp();
            using var server = new ImageServer(http, new SdServerLocator(paths), paths);
            server.Logged += line => { lock (logged) logged.Add(line); };
            var gpu = await new HardwareProbe().MainGpuAsync();
            Assert.NotNull(gpu);
            var memory = way.MemoryFor(0);
            Assert.True(memory.RoomEnough(gpu.FreeBytes), "Too little of the card is free.");
            var plan = memory.PlanFor(gpu.FreeBytes)!.Value;

            var picture = EditPicture.Plain(File.ReadAllBytes(file));
            Assert.Null(EditPicture.Problem(picture));
            var (width, height) = EditSize.For(EditPicture.SizeOf(picture)!.Value.Width, EditPicture.SizeOf(picture)!.Value.Height);
            var checkpoint = Set("DOGAI_TEST_EDIT_CHECKPOINT");
            var request = new EditRequest($"Make it evening, with a small {Marker} lamp in a window.", [picture], EditTask.Change, way.Kind, width, height, 4242, checkpoint,
                Set("DOGAI_TEST_EDIT_LORA") is { } lora ? new LoraUse(lora) : null);
            Assert.Empty(request.Problems());

            await server.LoadAsync(way.ModelFor(images, checkpoint));
            var stages = new Collect<ImageProgress>();
            var clock = Stopwatch.StartNew();
            var first = await server.EditPlannedAsync(request, plan, stages);
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{way.Name}, plan {plan}: {clock.Elapsed.TotalSeconds:0.0} s, {Convert.ToHexStringLower(SHA256.HashData(first.Images[0]))[..16]}; {string.Join(",", stages.Items.Select(p => p.Stage).Distinct())}"));
            Assert.Null(EditPicture.Problem(first.Images[0]));
            Assert.Equal((width, height), EditPicture.SizeOf(first.Images[0]));
            Assert.All(stages.Items, p => Assert.Contains(p.Stage, new[] { "preparing", "sampling", "decoding" }));

            await server.StopAsync();
            clock.Restart();
            var again = await server.EditPlannedAsync(request, Math.Max(memory.LeastPlanBytes / (double)(1L << 30), Math.Floor(plan * 6) / 10));
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"a fresh program, plan {server.RunningPlan}: {clock.Elapsed.TotalSeconds:0.0} s"));
            Assert.Equal(first.Images[0], again.Images[0]);
            await server.StopAsync();

            lock (logged)
            {
                Assert.NotEmpty(logged);
                Assert.DoesNotContain(logged, l => l.Contains(Marker, StringComparison.OrdinalIgnoreCase) || l.Contains("evening", StringComparison.OrdinalIgnoreCase));
                if (request.Lora is { } used) Assert.DoesNotContain(logged, l => l.Contains(Path.GetFileNameWithoutExtension(used.Path) + ".safetensors", StringComparison.OrdinalIgnoreCase));
            }
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }
}
