using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Pinpoint.Core;

/// <summary>An image as straight (not premultiplied) RGBA bytes, top row first.</summary>
public sealed class PixelImage
{
    public int Width { get; }
    public int Height { get; }
    public byte[] Rgba { get; }

    public PixelImage(int width, int height, byte[]? rgba = null)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), "Image must be at least 1×1.");
        long n = (long)width * height * 4;
        if (n > Array.MaxLength) throw new ArgumentOutOfRangeException(nameof(width), "Image is too large.");
        Rgba = rgba ?? new byte[n];
        if (Rgba.Length != n) throw new ArgumentException("Pixel buffer size doesn't match the image size.", nameof(rgba));
        Width = width;
        Height = height;
    }

    public SizeD Size => new(Width, Height);

    public static PixelImage Solid(int width, int height, byte r, byte g, byte b, byte a = 255)
    {
        var img = new PixelImage(width, height);
        var px = img.Rgba;
        for (int i = 0; i < px.Length; i += 4) { px[i] = r; px[i + 1] = g; px[i + 2] = b; px[i + 3] = a; }
        return img;
    }

    public void FillRect(RectD rect, byte r, byte g, byte b, byte a = 255)
    {
        var c = rect.Integral.Intersect(new RectD(0, 0, Width, Height));
        if (c.IsEmpty) return;
        for (int y = (int)c.Y; y < (int)c.MaxY; y++)
            for (int x = (int)c.X; x < (int)c.MaxX; x++)
            {
                int i = (y * Width + x) * 4;
                Rgba[i] = r; Rgba[i + 1] = g; Rgba[i + 2] = b; Rgba[i + 3] = a;
            }
    }

    public (byte R, byte G, byte B, byte A) GetPixel(int x, int y)
    {
        int i = (y * Width + x) * 4;
        return (Rgba[i], Rgba[i + 1], Rgba[i + 2], Rgba[i + 3]);
    }

    public PixelImage Clone() => new(Width, Height, (byte[])Rgba.Clone());

    /// <summary>The part of the image inside <paramref name="rect"/> (rounded out to whole pixels), or null if none.</summary>
    public PixelImage? Crop(RectD rect)
    {
        var r = rect.Integral.Intersect(new RectD(0, 0, Width, Height));
        if (r.IsEmpty) return null;
        int x0 = (int)r.X, y0 = (int)r.Y, w = (int)r.Width, h = (int)r.Height;
        var outImg = new PixelImage(w, h);
        for (int y = 0; y < h; y++)
            Array.Copy(Rgba, ((y0 + y) * Width + x0) * 4, outImg.Rgba, y * w * 4, w * 4);
        return outImg;
    }

    /// <summary>Luminance per pixel, 0-255.</summary>
    public byte[] Luma()
    {
        var l = new byte[Width * Height];
        for (int i = 0; i < l.Length; i++)
            l[i] = (byte)((Rgba[i * 4] * 77 + Rgba[i * 4 + 1] * 150 + Rgba[i * 4 + 2] * 29) >> 8);
        return l;
    }

    /// <summary>Box-filtered resize (good for downscaling; upscaling uses nearest neighbour).</summary>
    public PixelImage Resized(int width, int height)
    {
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        if (width == Width && height == Height) return Clone();
        var o = new PixelImage(width, height);
        double sx = (double)Width / width, sy = (double)Height / height;
        for (int y = 0; y < height; y++)
        {
            int y0 = Math.Min(Height - 1, (int)(y * sy)), y1 = Math.Max(y0 + 1, Math.Min(Height, (int)((y + 1) * sy)));
            for (int x = 0; x < width; x++)
            {
                int x0 = Math.Min(Width - 1, (int)(x * sx)), x1 = Math.Max(x0 + 1, Math.Min(Width, (int)((x + 1) * sx)));
                long r = 0, g = 0, b = 0, a = 0;
                for (int yy = y0; yy < y1; yy++)
                {
                    int row = yy * Width;
                    for (int xx = x0; xx < x1; xx++)
                    {
                        int i = (row + xx) * 4;
                        int alpha = Rgba[i + 3];
                        r += Rgba[i] * alpha; g += Rgba[i + 1] * alpha; b += Rgba[i + 2] * alpha; a += alpha;
                    }
                }
                int count = (y1 - y0) * (x1 - x0), j = (y * width + x) * 4;
                if (a > 0)
                {
                    o.Rgba[j] = (byte)(r / a); o.Rgba[j + 1] = (byte)(g / a); o.Rgba[j + 2] = (byte)(b / a);
                }
                o.Rgba[j + 3] = (byte)(a / count);
            }
        }
        return o;
    }

    /// <summary>Downscales so the long edge is at most <paramref name="maxDimension"/>. Returns the image and the scale applied (≤ 1).</summary>
    public (PixelImage Image, double Scale) Downscaled(int maxDimension)
    {
        int longEdge = Math.Max(Width, Height);
        if (longEdge <= maxDimension) return (this, 1);
        double s = (double)maxDimension / longEdge;
        return (Resized(Math.Max(1, (int)(Width * s)), Math.Max(1, (int)(Height * s))), s);
    }

    /// <summary>A fully pixelated copy; blur annotations reveal it through a clip.</summary>
    public PixelImage Pixelated()
    {
        int block = (int)Math.Max(10, Math.Max(Width, Height) / 110.0);
        var o = new PixelImage(Width, Height);
        for (int by = 0; by < Height; by += block)
            for (int bx = 0; bx < Width; bx += block)
            {
                int x1 = Math.Min(Width, bx + block), y1 = Math.Min(Height, by + block);
                long r = 0, g = 0, b = 0, a = 0, n = 0;
                for (int y = by; y < y1; y++)
                    for (int x = bx; x < x1; x++)
                    {
                        int i = (y * Width + x) * 4;
                        r += Rgba[i]; g += Rgba[i + 1]; b += Rgba[i + 2]; a += Rgba[i + 3]; n++;
                    }
                byte cr = (byte)(r / n), cg = (byte)(g / n), cb = (byte)(b / n), ca = (byte)(a / n);
                for (int y = by; y < y1; y++)
                    for (int x = bx; x < x1; x++)
                    {
                        int i = (y * Width + x) * 4;
                        o.Rgba[i] = cr; o.Rgba[i + 1] = cg; o.Rgba[i + 2] = cb; o.Rgba[i + 3] = ca;
                    }
            }
        return o;
    }
}

/// <summary>Encodes and decodes images. The app swaps in a Windows Imaging Component codec that reads every format.</summary>
public interface IImageCodec
{
    byte[] EncodePng(PixelImage image);
    PixelImage? Decode(byte[] data);
}

/// <summary>Dependency-free PNG codec: writes 8-bit RGBA, reads non-interlaced 8/16-bit grey, RGB, palette and alpha PNGs.</summary>
public sealed class PngCodec : IImageCodec
{
    private static readonly byte[] Signature = [137, 80, 78, 71, 13, 10, 26, 10];

    public byte[] EncodePng(PixelImage image)
    {
        using var ms = new MemoryStream();
        ms.Write(Signature);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, image.Width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), image.Height);
        ihdr[8] = 8; ihdr[9] = 6;
        WriteChunk(ms, "IHDR", ihdr);

        int stride = image.Width * 4;
        var px = image.Rgba;
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Optimal, leaveOpen: true))
        {
            var line = new byte[stride + 1];
            var best = new byte[stride + 1];
            for (int y = 0; y < image.Height; y++)
            {
                int row = y * stride, prev = row - stride;
                long bestScore = long.MaxValue;
                // Try None, Sub and Up; keep whichever gives the smallest sum of absolute values.
                for (byte f = 0; f <= 2; f++)
                {
                    if (f == 2 && y == 0) continue;
                    line[0] = f;
                    long score = 0;
                    for (int i = 0; i < stride; i++)
                    {
                        int left = i >= 4 ? px[row + i - 4] : 0, up = y > 0 ? px[prev + i] : 0;
                        byte v = f switch { 1 => (byte)(px[row + i] - left), 2 => (byte)(px[row + i] - up), _ => px[row + i] };
                        line[i + 1] = v;
                        score += v < 128 ? v : 256 - v;
                    }
                    if (score < bestScore) { bestScore = score; Buffer.BlockCopy(line, 0, best, 0, line.Length); }
                }
                z.Write(best);
            }
        }
        WriteChunk(ms, "IDAT", raw.ToArray());
        WriteChunk(ms, "IEND", []);
        return ms.ToArray();
    }

    private static void WriteChunk(Stream s, string type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        s.Write(len);
        var t = Encoding.ASCII.GetBytes(type);
        s.Write(t);
        s.Write(data);
        uint crc = Crc32.Update(Crc32.Update(0xFFFFFFFFu, t), data) ^ 0xFFFFFFFFu;
        BinaryPrimitives.WriteUInt32BigEndian(len, crc);
        s.Write(len);
    }

    private const long MaxPixels = 250_000_000;

    public PixelImage? Decode(byte[] data)
    {
        // Malformed files must come back as "not an image", never crash the caller.
        try { return DecodeUnchecked(data); }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException or OverflowException or OutOfMemoryException) { return null; }
    }

    private static PixelImage? DecodeUnchecked(byte[] data)
    {
        if (data.Length < 8 || !data.AsSpan(0, 8).SequenceEqual(Signature)) return null;
        int pos = 8, width = 0, height = 0, depth = 0, color = 0;
        byte[]? palette = null, trns = null;
        using var idat = new MemoryStream();
        while (pos + 8 <= data.Length)
        {
            int len = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(pos));
            if (len < 0 || pos + 12 + (long)len > data.Length) return null;
            string type = Encoding.ASCII.GetString(data, pos + 4, 4);
            var body = data.AsSpan(pos + 8, len);
            switch (type)
            {
                case "IHDR":
                    if (len != 13) return null;
                    width = BinaryPrimitives.ReadInt32BigEndian(body);
                    height = BinaryPrimitives.ReadInt32BigEndian(body[4..]);
                    depth = body[8]; color = body[9];
                    if (body[12] != 0) return null;   // interlaced: left to the platform codec
                    break;
                case "PLTE": palette = body.ToArray(); break;
                case "tRNS": trns = body.ToArray(); break;
                case "IDAT": idat.Write(body); break;
            }
            pos += 12 + len;
            if (type == "IEND") break;
        }
        int channels = color switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => 0 };
        if (width <= 0 || height <= 0 || channels == 0 || (depth != 8 && depth != 16) || (color == 3 && (depth != 8 || palette is null)))
            return null;
        if ((long)width * height > MaxPixels) return null;
        int bpp = channels * depth / 8, stride = width * bpp;
        byte[] raw;
        try
        {
            idat.Position = 0;
            using var z = new ZLibStream(idat, CompressionMode.Decompress);
            raw = new byte[(long)(stride + 1) * height];
            int read = 0;
            while (read < raw.Length) { int n = z.Read(raw, read, raw.Length - read); if (n == 0) return null; read += n; }
        }
        catch (InvalidDataException) { return null; }

        var cur = new byte[stride];
        var prev = new byte[stride];
        var img = new PixelImage(width, height);
        var o = img.Rgba;
        for (int y = 0; y < height; y++)
        {
            int f = raw[y * (stride + 1)];
            Buffer.BlockCopy(raw, y * (stride + 1) + 1, cur, 0, stride);
            for (int i = 0; i < stride; i++)
            {
                int a = i >= bpp ? cur[i - bpp] : 0, b = prev[i], c = i >= bpp ? prev[i - bpp] : 0;
                cur[i] = f switch
                {
                    1 => (byte)(cur[i] + a),
                    2 => (byte)(cur[i] + b),
                    3 => (byte)(cur[i] + ((a + b) >> 1)),
                    4 => (byte)(cur[i] + Paeth(a, b, c)),
                    _ => cur[i],
                };
            }
            for (int x = 0; x < width; x++)
            {
                int s = x * bpp, d = (y * width + x) * 4, step = depth / 8;
                byte Ch(int k) => cur[s + k * step];
                switch (color)
                {
                    case 0: o[d] = o[d + 1] = o[d + 2] = Ch(0); o[d + 3] = 255; break;
                    case 2: o[d] = Ch(0); o[d + 1] = Ch(1); o[d + 2] = Ch(2); o[d + 3] = 255; break;
                    case 4: o[d] = o[d + 1] = o[d + 2] = Ch(0); o[d + 3] = Ch(1); break;
                    case 6: o[d] = Ch(0); o[d + 1] = Ch(1); o[d + 2] = Ch(2); o[d + 3] = Ch(3); break;
                    case 3:
                        int idx = cur[s];
                        if (idx * 3 + 2 >= palette!.Length) return null;
                        o[d] = palette[idx * 3]; o[d + 1] = palette[idx * 3 + 1]; o[d + 2] = palette[idx * 3 + 2];
                        o[d + 3] = trns is not null && idx < trns.Length ? trns[idx] : (byte)255;
                        break;
                }
            }
            (cur, prev) = (prev, cur);
        }
        return img;
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }
}

internal static class Crc32
{
    private static readonly uint[] Table = Enumerable.Range(0, 256).Select(n =>
    {
        uint c = (uint)n;
        for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    public static uint Update(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (var b in data) crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
    }
}

public sealed record ModelImage(byte[] Data, double Scale, SizeD Size);

public static class ImageFiles
{
    public static IImageCodec Codec { get; set; } = new PngCodec();

    public static PixelImage? Load(string path)
    {
        try { return Codec.Decode(File.ReadAllBytes(path)); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    public static byte[] EncodePng(PixelImage image) => Codec.EncodePng(image);

    public static void Write(PixelImage image, string path) => AtomicFile.WriteAllBytes(path, EncodePng(image));

    /// <summary>PNG bytes suitable for a vision model, plus the scale from original pixels to sent pixels.</summary>
    public static ModelImage ForModel(PixelImage image, int maxDimension = 1568)
    {
        var (img, s) = image.Downscaled(maxDimension);
        return new ModelImage(EncodePng(img), s, img.Size);
    }
}

public static class AtomicFile
{
    /// <summary>Writes to a temporary file in the same folder, then swaps it in, so a crash never leaves half a file.</summary>
    public static void WriteAllBytes(string path, byte[] data)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(dir, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(tmp, data);
            File.Move(tmp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    public static void WriteAllText(string path, string text) => WriteAllBytes(path, new UTF8Encoding(false).GetBytes(text));
}
