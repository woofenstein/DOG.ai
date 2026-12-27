using DogAI.Core.Models;
using DogAI.Core.Text;
using DogAI.Core.Video;

namespace DogAI.Core.Images;

/// <summary>
/// What the screens say about the checkpoint families that fill the card (M45 step 4: Krea 2, Moss): their part of
/// Get models › Pictures, their shared files' row there and on Installed › Pictures, and the lines on a checkpoint's card.
/// Every figure comes from the family's entry (<see cref="CheckpointFamilies"/>), so none is written twice. Written by
/// <c>docs/wording.md</c>; a control's name is set apart with <see cref="ScreenNames"/>. By the owner's decision
/// (2026-12-27) nothing here warns about what these models may draw, and DOG.ai adds no words to a prompt for them.
/// </summary>
public static class FamilyWords
{
    // ---- Get models › Pictures ----

    public static string Heading(CheckpointFamily family) => $"{family.Name} checkpoints";

    /// <summary>The section's one line. Krea 2: FP8 and BF16 drew nearly the same picture (M45 step 1), so the smaller file is the pick.</summary>
    public static string About(CheckpointFamily family) => family.Kind == PictureModelKind.Krea2
        ? "They read plain sentences. FP8 and BF16 files both work, and FP8 is the better pick."
        : "They read plain sentences. FP8 and BF16 files both work.";

    /// <summary>Behind that line's ⓘ.</summary>
    public static string More(CheckpointFamily family) =>
        (family.Kind == PictureModelKind.Krea2 ? "An FP8 file draws nearly the same picture as the BF16 one, faster and with much less memory. " : "") +
        $"DOG.ai has no {family.Name} checkpoint to download. Put a .safetensors file in the checkpoints folder, then look in {ScreenNames.Name(ModelsPlaces.PicturesName)}. " +
        $"{family.Name} LoRAs work only with {family.Name} checkpoints.";

    /// <summary>What a picture takes, in a visible line: these checkpoints never share the card with a chat model.</summary>
    public static string Requires(CheckpointFamily family) =>
        $"Requires {Sizes.Gb(family.LeastRoomBytes)} of free graphics memory. DOG.ai sets the chat model aside for each picture.";

    /// <summary>Behind that line's ⓘ: the PC's memory, which a large checkpoint needs more of.</summary>
    public static string RequiresMore(CheckpointFamily family)
    {
        var usual = family.MemoryFor(0).LeastFreeRamBytes;
        var large = family.MemoryFor(CheckpointFamily.LargerThanCard + 1).LeastFreeRamBytes;
        return $"A picture also requires {Sizes.Gb(usual)} of free memory (RAM), or {Sizes.Gb(large)} with a checkpoint larger than {Sizes.Gb(CheckpointFamily.LargerThanCard)}.";
    }

    /// <summary>
    /// The license in a visible line, or null for one that asks nothing (Moss: Apache 2.0). Krea 2's was read whole in M45
    /// step 1 (the Krea 2 Community License, sections 2.3 and 5.3).
    /// </summary>
    public static string? Licence(CheckpointFamily family) => family.Kind == PictureModelKind.Krea2
        ? "Krea 2’s license is free for personal use, and for commercial use under $1 million a year. The pictures you make are yours."
        : null;

    // ---- The shared files ----

    public static string SharedTitle(CheckpointFamily family) => $"{family.Name}: shared files";

    public static string SharedBlurb(CheckpointFamily family) =>
        $"The {Count(family.Shared.Count)} files every {family.Name} checkpoint draws with. You need them once, whichever checkpoints you use.";

    /// <summary>A shared file's role in a few words.</summary>
    public static string AboutOf(CheckpointFamily family, PictureFileRole role)
    {
        var krea = family.Kind == PictureModelKind.Krea2;
        return role switch
        {
            PictureFileRole.TextEncoder => $"Reads the prompt ({(krea ? "Qwen3-VL 4B" : "Qwen3.5 9B")}).",
            PictureFileRole.Tokenizer => "Splits the prompt into pieces the text encoder knows.",
            _ => $"Turns the drawing into a picture (the {(krea ? "Qwen-Image" : "FLUX.2")} VAE).",
        };
    }

    /// <summary>What a download would fetch, in a line; files another picture model already has are copied (<paramref name="copyable"/>).</summary>
    public static string SizeLine(FamilyLook look, IReadOnlyCollection<PictureFileRole> copyable)
    {
        var shared = look.Family.Shared;
        var get = look.ToGet;
        if (get.Count == 0) return $"{shared.Count} files · {Sizes.Gb(shared.Sum(f => f.Bytes))}";
        var fetch = shared.Where(f => get.Contains(f.Role) && !copyable.Contains(f.Role)).ToList();
        var copied = get.Where(copyable.Contains).ToList();
        var size = Sizes.Gb(fetch.Sum(f => f.Bytes));
        return copied.Count == 0
            ? $"{(fetch.Count == 1 ? "1 file" : $"{fetch.Count} files")} · {size} to download"
            : $"{(fetch.Count == 0 ? "Nothing to download." : $"{size} to download.")} DOG.ai copies the {Names(copied)} from another picture model’s folder, where the same {(copied.Count == 1 ? "file already is" : "files already are")}.";
    }

    /// <summary>The Download button's words.</summary>
    public static string DownloadLabel(FamilyLook look, IReadOnlyCollection<PictureFileRole> copyable)
    {
        var get = look.ToGet;
        if (get.Count > 0 && get.All(copyable.Contains)) return $"Copy the {Names(get)}";
        return get.Count == look.Family.Shared.Count ? "Download" : get.Count == 1 ? "Download the missing file" : "Download the missing files";
    }

    /// <summary>The line under the shared files' name on Installed › Pictures.</summary>
    public static string StateLine(FamilyLook look) => look.State switch
    {
        "ready" => $"Ready. {(look.Files.Count == 2 ? "Both" : $"All {Count(look.Files.Count)}")} files are here and correct.",
        "arriving" => "Downloading. Progress is in the downloads button above.",
        "incomplete" => $"Not complete: {VideoDownloads.Join(look.NotReady.Select(f => CheckpointFamily.RoleName(f.Role)))} {(look.NotReady.Count == 1 ? "is" : "are")} missing or not the right file.",
        _ => "Not on this PC.",
    };

    /// <summary>Said when a file in the family's folder is not the right one: it is deleted first, never downloaded over.</summary>
    public static string WrongLine(FamilyLook look) => look.Wrong.Count == 1
        ? $"{ScreenNames.Value(Path.GetFileName(look.Wrong[0].FullPath))} is in the {look.Family.Folder} folder but isn’t the right file. {look.Wrong[0].Note}"
        : $"{look.Wrong.Count} files in the {look.Family.Folder} folder aren’t the right files.";

    /// <summary>What deleting the shared files means, for the dialog.</summary>
    public static string DeleteAbout(CheckpointFamily family, int checkpoints) =>
        "They don’t go to the Recycle Bin. " +
        (checkpoints == 0 ? "" : checkpoints == 1 ? $"Your {family.Name} checkpoint can’t draw until they’re here again. " : $"Your {checkpoints} {family.Name} checkpoints can’t draw until they’re here again. ") +
        "Checkpoints, LoRAs and saved pictures stay. You can download the files again later.";

    public static string DeleteWhileDownloading(CheckpointFamily family) =>
        $"{family.Name}’s shared files are still downloading. Cancel that download first, in the downloads button above.";

    /// <summary>After everything missing was copied and nothing was left to download.</summary>
    public static string Copied(CheckpointFamily family, IReadOnlyCollection<PictureFileRole> roles) =>
        $"Copied the {Names(roles)}. {family.Name}’s shared files are ready.";

    // ---- A checkpoint's card ----

    public static string CardFamily(CheckpointFamily family) =>
        $"DOG.ai tells a {family.Name} checkpoint by the file itself, so its family can’t be changed.";

    /// <summary>What the card says in place of the fields the family has no use for.</summary>
    public static string CardShared(CheckpointFamily family) =>
        $"{family.Name} has its own text encoder and VAE, so there’s no VAE, clip skip or prediction to set.";

    public static string RatingSource(CheckpointFamily family) => $"DOG.ai knows no rating words for {family.Name}.";

    /// <summary>The usual steps (M45 step 1): Krea 2 looked good from 5 to 14, Moss was drawn at 15 and 30.</summary>
    public static string Steps(CheckpointFamily family) =>
        $"More steps take longer. {(family.Kind == PictureModelKind.Krea2 ? "8 is" : "15 to 30 is")} usual.";

    /// <summary>Under Guidance at 1 or less: a normal setting for these families, unlike for SDXL and Anima.</summary>
    public const string GuidanceOne = "At guidance 1 the negative prompt does nothing.";

    private static string Names(IEnumerable<PictureFileRole> roles) => VideoDownloads.Join(roles.Select(CheckpointFamily.RoleName));

    private static string Count(int files) => files == 2 ? "two" : "three";
}
