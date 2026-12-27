using DogAI.Core.Images;

namespace DogAI.UI;

/// <summary>What a picture is doing, in words, for every screen that draws one (the picture maker, the test picture in Models).</summary>
public static class PictureWords
{
    /// <summary>The line shown while a picture waits, makes room or is drawn.</summary>
    public static string Of(ImageProgress p) => p.Stage switch
    {
        CardCoordinator.Waiting => "Waiting for the graphics card (a reply or another picture is using it)…",
        CardCoordinator.MakingRoom => "Setting the chat model aside to make room…",
        "sampling" when p.Pass > 1 => $"Refining the enlarged picture, step {p.Step} of {p.TotalSteps}…",
        "sampling" => $"Drawing, step {p.Step} of {p.TotalSteps}…",
        CardCoordinator.Enlarging => "Enlarging the picture with the upscaler file (about ten seconds)…",
        "upscaling" or "vae_encode" => "Enlarging the picture…",
        "conditioning" or "preparing" => "Reading the prompt (the first picture also loads the checkpoint, a few seconds)…",
        _ => "Finishing the picture…",
    };

    /// <summary>
    /// The same for a model that takes long to load: a picture model kind (M33 step 4: 73 s for Qwen-Image-2512's first
    /// picture in the app) or a Krea 2 or Moss checkpoint (M45 step 1: 30 to 63 s), with their text encoders; not a few
    /// seconds as another checkpoint does.
    /// </summary>
    /// <param name="model">What draws: a kind, or the kind of the checkpoint; null when it isn't known.</param>
    public static string Of(ImageProgress p, PictureModelKind? model) =>
        model is { } drawn && (PictureKinds.Of(drawn)?.Name ?? CheckpointFamilies.Of(drawn)?.Name) is { } name && p.Stage is "conditioning" or "preparing"
            ? $"Reading the prompt (the first picture also loads {name}, up to a minute or two)…"
            : Of(p);
}
