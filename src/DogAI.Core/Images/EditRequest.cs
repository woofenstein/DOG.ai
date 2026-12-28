namespace DogAI.Core.Images;

/// <summary>What a picture is changed into (M45 step 5). Saved by name in a kept edit's row: keep the names, new ones go last.</summary>
public enum EditTask
{
    /// <summary>The picture stays as it is except for what the instruction names.</summary>
    Change,

    /// <summary>The person in the picture is shown somewhere else; only the person is taken from it.</summary>
    NewScene,
}

/// <summary>
/// One edit: a picture (or two) and what to do with it, in the owner's words. It stands beside <see cref="ImageRequest"/>
/// and is no field of it: nothing that draws from a prompt (Create, stories, chats, portraits, the test picture) has a
/// place for a picture, so none of them can ever send one.
/// </summary>
/// <param name="Instruction">What the owner typed. DOG.ai adds no words to it.</param>
/// <param name="Sources">The picture to change or whose person to take; a second one, for a way that takes two (<see cref="EditWay.MaxSources"/>), is that person and the first the scene.</param>
/// <param name="Way">The model: an entry of <see cref="EditWays"/>.</param>
/// <param name="Seed">Same seed, words, pictures and settings give the same picture. Below zero: DOG.ai picks one.</param>
/// <param name="Checkpoint">For Krea 2: the owner's checkpoint, as its path inside the checkpoints folder. Null for the others.</param>
/// <param name="Lora">For Krea 2: the one editing LoRA it is done with. Null for the others.</param>
public sealed record EditRequest(
    string Instruction,
    IReadOnlyList<byte[]> Sources,
    EditTask Task,
    PictureModelKind Way,
    int Width,
    int Height,
    long Seed = -1,
    string? Checkpoint = null,
    LoraUse? Lora = null,
    ImageFormat Format = ImageFormat.Webp,
    int? Quality = PictureFormat.Quality)
{
    /// <summary>What is wrong with the request in plain words, or nothing. Checked before anything is moved or sent.</summary>
    public IReadOnlyList<string> Problems()
    {
        if (EditWays.Of(Way) is not { } way) return ["DOG.ai can’t change pictures with this model."];
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(Instruction)) problems.Add("Say what to change first.");
        if (!Enum.IsDefined(Task)) problems.Add("DOG.ai doesn’t know what to do with this picture.");
        if (Sources.Count == 0) problems.Add("Choose a picture first.");
        else if (Sources.Count > way.MaxSources) problems.Add(way.MaxSources == 1 ? $"{way.Name} takes one picture." : $"{way.Name} takes at most {way.MaxSources} pictures.");
        foreach (var source in Sources)
            if (EditPicture.Problem(source) is { } wrong) problems.Add(wrong);
        problems.AddRange(way.Problems(this));
        // The rest (the size, the quality) is judged as for any picture.
        if (!string.IsNullOrWhiteSpace(Instruction)) problems.AddRange(way.AsDrawn(this).Problems());
        return problems;
    }
}

/// <summary>
/// The rules for a picture that is changed (M45 step 5). The page makes it, as it makes a chat picture: Core opens no foreign
/// file, it only checks that these bytes are a whole picture with nothing in the file but the picture. The very bytes that
/// pass are sent and kept, so a kept edit is made again byte for byte.
/// </summary>
public static class EditPicture
{
    /// <summary>The longest side, in pixels. The engine brings every picture to about a megapixel itself.</summary>
    public const int MaxSide = 4096;

    /// <summary>The most bytes one may have: more than a PNG of a detailed picture at the size of a result has (2 to 3 MB) many times over.</summary>
    public const int MaxBytes = 24 * 1024 * 1024;

    /// <summary>A picture longer than this many times its width was never tried, and one side of its result would be too short to draw.</summary>
    public const double MaxLong = 3;

    /// <summary>
    /// How the page makes a file from outside, or a picture this can't take as it is, into one it can (as a chat picture): a
    /// JPEG of at most this side at this quality. An edit is about a megapixel, so more would only make a saved edit larger.
    /// </summary>
    public const int MadeSide = 2048, MadeQuality = 95;

    /// <summary>The picture without the color profile a browser's encoder adds; anything else unchanged, for <see cref="Problem"/> to judge.</summary>
    public static byte[] Plain(byte[] picture) =>
        PngInfo.WithoutProfile(picture) ?? JpegInfo.WithoutProfile(picture) ?? PicturePreview.Plain(picture);

    /// <summary>What stops these bytes from being a picture to change, in plain words, or null.</summary>
    public static string? Problem(byte[]? picture)
    {
        if (picture is null || Read(picture) is not { } info) return "The picture isn’t a PNG, JPEG or WebP image DOG.ai can use.";
        if (picture.Length > MaxBytes) return "The picture is too large.";
        if (info.Width > MaxSide || info.Height > MaxSide) return $"A picture is at most {MaxSide:N0} pixels on its longest side.";
        if (Math.Max(info.Width, info.Height) > MaxLong * Math.Min(info.Width, info.Height)) return "The picture is too long and narrow to change.";
        // Where a camera writes the place and the date, and where a program could have written anything.
        if (info.Extras) return "The picture carries extra information besides the picture.";
        return null;
    }

    /// <summary>A picture's size in pixels, or null when it is none.</summary>
    public static (int Width, int Height)? SizeOf(byte[] picture) => Read(picture) is { } info ? (info.Width, info.Height) : null;

    private static (int Width, int Height, bool Extras)? Read(byte[] data) =>
        PngInfo.Read(data) is { } png ? (png.Width, png.Height, png.HasProfile || png.HasExtras)
        : JpegInfo.Read(data) is { } jpeg ? (jpeg.Width, jpeg.Height, jpeg.HasProfile || jpeg.HasExtras)
        : WebpInfo.Read(data) is { } webp ? (webp.Width, webp.Height, webp.HasMetadata || WebpInfo.PictureOnly(data, described: false) != data)
        : null;
}

/// <summary>How large a result is.</summary>
public static class EditSize
{
    /// <summary>The largest and the smallest result, in pixels: the sizes the trial edited at (1216 × 832 down to 768 × 768 and 960 × 640).</summary>
    public const int MostPixels = 1216 * 832, LeastPixels = 768 * 768;

    /// <summary>Every side of a result is a multiple of this.</summary>
    public const int Step = 16;

    /// <summary>
    /// The size a changed picture comes out at: its own shape, never cut, at its own size while that is one the trial
    /// edited at, else brought to the nearest such size. Both sides are multiples of <see cref="Step"/>, so the shape can
    /// be off by a few pixels.
    /// </summary>
    public static (int Width, int Height) For(int width, int height)
    {
        if (width <= 0 || height <= 0) return (0, 0);
        double pixels = (double)width * height;
        var scale = Math.Sqrt(pixels > MostPixels ? MostPixels / pixels : pixels < LeastPixels ? LeastPixels / pixels : 1);
        return (Side(width * scale), Side(height * scale));

        static int Side(double side) => Math.Max(ImageRequest.MinSide, (int)Math.Round(side / Step) * Step);
    }

    /// <summary>The size of a new scene: the Normal size of a shape, as Create draws it.</summary>
    public static (int Width, int Height) ForScene(PictureShape shape) => PictureLevels.Size(shape, PictureSize.Normal);
}
