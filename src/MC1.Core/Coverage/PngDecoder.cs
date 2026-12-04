using System.Buffers.Binary;
using System.IO.Compression;

namespace MC1.Core.Coverage;

/// <summary>
/// Minimal PNG decoder for terrain tiles: 8-bit greyscale, RGB, RGBA or palette, not interlaced. Pure .NET, so no
/// platform colour management can change the heights encoded in the pixels.
/// </summary>
public static class PngDecoder
{
    private static ReadOnlySpan<byte> Signature => [137, 80, 78, 71, 13, 10, 26, 10];

    /// <summary>Decodes a PNG into RGBA pixels, row by row.</summary>
    /// <exception cref="InvalidDataException">The data is not a PNG this decoder supports.</exception>
    public static (int Width, int Height, byte[] Rgba) DecodeRgba(byte[] png)
    {
        if (png.Length < 8 || !png.AsSpan(0, 8).SequenceEqual(Signature))
            throw new InvalidDataException("Not a PNG file");

        int width = 0, height = 0, bitDepth = 0, colorType = -1, interlace = 0;
        byte[]? palette = null;
        using var idat = new MemoryStream();
        var pos = 8;
        while (pos + 8 <= png.Length)
        {
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(pos));
            var type = System.Text.Encoding.ASCII.GetString(png, pos + 4, 4);
            var dataStart = pos + 8;
            if (length < 0 || dataStart + length > png.Length) throw new InvalidDataException("Truncated PNG chunk");
            var data = png.AsSpan(dataStart, length);
            switch (type)
            {
                case "IHDR":
                    width = (int)BinaryPrimitives.ReadUInt32BigEndian(data);
                    height = (int)BinaryPrimitives.ReadUInt32BigEndian(data[4..]);
                    bitDepth = data[8];
                    colorType = data[9];
                    interlace = data[12];
                    break;
                case "PLTE":
                    palette = data.ToArray();
                    break;
                case "IDAT":
                    idat.Write(data);
                    break;
                case "IEND":
                    pos = png.Length;
                    continue;
            }
            pos = dataStart + length + 4; // skip CRC
        }

        if (width <= 0 || height <= 0) throw new InvalidDataException("PNG has no image header");
        if (bitDepth != 8) throw new InvalidDataException($"Unsupported PNG bit depth {bitDepth}");
        if (interlace != 0) throw new InvalidDataException("Interlaced PNG is not supported");
        var channels = colorType switch
        {
            0 => 1,
            2 => 3,
            3 => 1,
            4 => 2,
            6 => 4,
            _ => throw new InvalidDataException($"Unsupported PNG colour type {colorType}"),
        };
        if (colorType == 3 && palette is null) throw new InvalidDataException("Palette PNG without palette");

        var stride = width * channels;
        var raw = new byte[height * (stride + 1)];
        idat.Position = 0;
        using (var z = new ZLibStream(idat, CompressionMode.Decompress))
        {
            var read = 0;
            while (read < raw.Length)
            {
                var n = z.Read(raw, read, raw.Length - read);
                if (n == 0) throw new InvalidDataException("PNG image data is truncated");
                read += n;
            }
        }

        var pixels = Unfilter(raw, height, stride, channels);
        var rgba = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            var s = i * channels;
            var d = i * 4;
            switch (colorType)
            {
                case 0:
                    rgba[d] = rgba[d + 1] = rgba[d + 2] = pixels[s];
                    rgba[d + 3] = 255;
                    break;
                case 2:
                    rgba[d] = pixels[s];
                    rgba[d + 1] = pixels[s + 1];
                    rgba[d + 2] = pixels[s + 2];
                    rgba[d + 3] = 255;
                    break;
                case 3:
                    var p = pixels[s] * 3;
                    if (p + 2 >= palette!.Length) throw new InvalidDataException("PNG palette index out of range");
                    rgba[d] = palette[p];
                    rgba[d + 1] = palette[p + 1];
                    rgba[d + 2] = palette[p + 2];
                    rgba[d + 3] = 255;
                    break;
                case 4:
                    rgba[d] = rgba[d + 1] = rgba[d + 2] = pixels[s];
                    rgba[d + 3] = pixels[s + 1];
                    break;
                case 6:
                    rgba[d] = pixels[s];
                    rgba[d + 1] = pixels[s + 1];
                    rgba[d + 2] = pixels[s + 2];
                    rgba[d + 3] = pixels[s + 3];
                    break;
            }
        }
        return (width, height, rgba);
    }

    private static byte[] Unfilter(byte[] raw, int height, int stride, int bpp)
    {
        var output = new byte[height * stride];
        for (var y = 0; y < height; y++)
        {
            var filter = raw[y * (stride + 1)];
            var src = y * (stride + 1) + 1;
            var dst = y * stride;
            var prev = dst - stride;
            for (var x = 0; x < stride; x++)
            {
                int a = x >= bpp ? output[dst + x - bpp] : 0;
                int b = y > 0 ? output[prev + x] : 0;
                int c = x >= bpp && y > 0 ? output[prev + x - bpp] : 0;
                int value = raw[src + x];
                output[dst + x] = filter switch
                {
                    0 => (byte)value,
                    1 => (byte)(value + a),
                    2 => (byte)(value + b),
                    3 => (byte)(value + (a + b) / 2),
                    4 => (byte)(value + Paeth(a, b, c)),
                    _ => throw new InvalidDataException($"Unknown PNG filter {filter}"),
                };
            }
        }
        return output;
    }

    private static int Paeth(int a, int b, int c)
    {
        var p = a + b - c;
        var pa = Math.Abs(p - a);
        var pb = Math.Abs(p - b);
        var pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc) return a;
        return pb <= pc ? b : c;
    }
}
