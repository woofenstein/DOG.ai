using System.Buffers.Binary;

namespace DogAI.Core.Images;

/// <summary>What a PNG file's own structure says about it (M45 step 5: a picture to change).</summary>
/// <param name="HasProfile">True when the file carries a color profile (some browsers and programs add one).</param>
/// <param name="HasExtras">True when it carries anything besides the picture and how its colors are meant: text, EXIF, a time, or a part DOG.ai does not know.</param>
public readonly record struct PngInfo(int Width, int Height, bool HasProfile, bool HasExtras)
{
    private static ReadOnlySpan<byte> Signature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>
    /// Reads a PNG's structure, or returns null when the bytes are not a whole PNG of the kind a page or the picture engine
    /// writes: 8 bits a color, gray, color or color with transparency, not interlaced, every part's checksum right, from the
    /// signature to the end part with nothing after it. Nothing is unpacked.
    /// </summary>
    public static PngInfo? Read(ReadOnlySpan<byte> data) => Walk(data, null);

    /// <summary>The same picture without its color profile; the file itself when it has none; null when the bytes are not a PNG.</summary>
    public static byte[]? WithoutProfile(byte[] png)
    {
        if (Read(png) is not { } info) return null;
        if (!info.HasProfile) return png;
        var plain = new List<byte>(png.Length);
        return Walk(png, plain) is null ? null : [.. plain];
    }

    private static PngInfo? Walk(ReadOnlySpan<byte> data, List<byte>? copy)
    {
        if (data.Length < 8 || !data[..8].SequenceEqual(Signature)) return null;
        copy?.AddRange(data[..8]);
        var at = 8;
        int width = 0, height = 0;
        bool picture = false, profile = false, extras = false;
        while (true)
        {
            if (at + 12 > data.Length) return null;
            var length = BinaryPrimitives.ReadUInt32BigEndian(data[at..]);
            if (length > (uint)(data.Length - at - 12)) return null;
            var end = at + 12 + (int)length;
            var typed = data.Slice(at + 4, 4 + (int)length);
            if (Characters.PngText.Checksum(typed) != BinaryPrimitives.ReadUInt32BigEndian(data[(end - 4)..])) return null;
            var name = typed[..4];
            var body = typed[4..];
            var keep = true;
            if (at == 8 != name.SequenceEqual("IHDR"u8)) return null; // the header is first, and there is one
            if (name.SequenceEqual("IHDR"u8))
            {
                if (body.Length != 13) return null;
                var (w, h) = (BinaryPrimitives.ReadUInt32BigEndian(body), BinaryPrimitives.ReadUInt32BigEndian(body[4..]));
                if (w is 0 or > int.MaxValue || h is 0 or > int.MaxValue) return null;
                if (body[8] != 8 || body[9] is not (0 or 2 or 6) || body[10] != 0 || body[11] != 0 || body[12] != 0) return null;
                (width, height) = ((int)w, (int)h);
            }
            else if (name.SequenceEqual("IDAT"u8)) picture = true;
            else if (name.SequenceEqual("IEND"u8))
            {
                if (body.Length != 0 || !picture || end != data.Length) return null;
                copy?.AddRange(data[at..end]);
                return new PngInfo(width, height, profile, extras);
            }
            else if (name.SequenceEqual("iCCP"u8))
            {
                profile = true;
                keep = false;
            }
            // How the numbers are meant as colors, and how large the picture is on paper: fixed-size numbers.
            else if (!name.SequenceEqual("sRGB"u8) && !name.SequenceEqual("gAMA"u8) && !name.SequenceEqual("cHRM"u8) &&
                     !name.SequenceEqual("sBIT"u8) && !name.SequenceEqual("pHYs"u8)) extras = true;
            else if (body.Length > 32) extras = true;
            if (keep) copy?.AddRange(data[at..end]);
            at = end;
        }
    }
}
