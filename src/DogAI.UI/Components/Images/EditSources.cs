using DogAI.Core.Chat;
using DogAI.Core.Images;
using Microsoft.JSInterop;

namespace DogAI.UI.Components.Images;

/// <summary>
/// Makes any picture DOG.ai holds into one the Edit tab takes (M45 step 5b): as it is when it is fine as it is (what DOG.ai
/// drew), else made by the page into a JPEG with nothing in it but the picture, as a chat picture is.
/// </summary>
internal static class EditSources
{
    public const string Module = "./_content/DogAI.UI/js/attach.js";

    public static async Task<(EditSource? Source, string? Problem)> OfAsync(IJSObjectReference attach, byte[]? bytes, string from, int edits = 0)
    {
        if (bytes is null || bytes.Length == 0) return (null, EditWords.Gone);
        if (EditSource.Of(bytes, from, edits).Source is { } asItIs) return (asItIs, null);
        var made = await attach.InvokeAsync<byte[]?>("bytesToJpeg", bytes, EditPicture.MadeSide, EditPicture.MadeQuality, ComposerPictures.MaxFileBytes);
        return EditSource.Of(made, from, edits);
    }
}
