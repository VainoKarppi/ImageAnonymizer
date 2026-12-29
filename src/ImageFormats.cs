using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using SkiaSharp;

static class ImageFormats
{
    public const int MaxPixels = 24_000_000;

    public static bool LooksLikeTiff(ReadOnlySpan<byte> header) =>
        header.Length >= 4
        && ((header[0] == 'I' && header[1] == 'I' && header[2] == 42 && header[3] == 0)
            || (header[0] == 'M' && header[1] == 'M' && header[2] == 0 && header[3] == 42));

    public static bool LooksLikePdf(ReadOnlySpan<byte> header) =>
        header.Length >= 5 && header[..5].SequenceEqual("%PDF-"u8);

    public static byte[] ReadAll(Stream stream)
    {
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }
}

static class TiffDecoder
{
    public static SKBitmap Decode(byte[] data)
    {
        if (data.Length < 8) throw new InvalidDataException("Invalid TIFF");
        bool little = data[0] == 'I';
        if (!ImageFormats.LooksLikeTiff(data)) throw new InvalidDataException("Invalid TIFF");

        var reader = new TiffReader(data, little);
        var entries = ReadIfd(reader, (int)reader.U32(4));
        int width = (int)Single(reader, entries, 256, 0);
        int height = (int)Single(reader, entries, 257, 0);
        if (width <= 0 || height <= 0 || (long)width * height > ImageFormats.MaxPixels)
        {
            throw new InvalidDataException("Unsupported image or exceeds 24 megapixels");
        }

        int compression = (int)Single(reader, entries, 259, 1);
        int photometric = (int)Single(reader, entries, 262, 1);
        int samples = Math.Max(1, (int)Single(reader, entries, 277, 1));
        int rowsPerStrip = Math.Max(1, (int)Single(reader, entries, 278, height));
        int predictor = (int)Single(reader, entries, 317, 1);
        int orientation = (int)Single(reader, entries, 274, 1);
        var bits = Values(reader, entries, 258);
        int bitsPerSample = bits.Count > 0 ? (int)bits[0] : 1;
        var colorMap = Values(reader, entries, 320);

        if (compression is 6 or 7)
        {
            // Common JPEG-compressed TIFFs (often a single strip).
            var jpegOffsets = Values(reader, entries, 273);
            var jpegCounts = Values(reader, entries, 279);
            if (jpegOffsets.Count == 1 && jpegCounts.Count == 1)
            {
                var jpeg = Slice(data, jpegOffsets[0], jpegCounts[0]);
                var decoded = SKBitmap.Decode(jpeg);
                if (decoded is null) throw new InvalidDataException("Invalid JPEG in TIFF");
                if ((long)decoded.Width * decoded.Height > ImageFormats.MaxPixels)
                {
                    decoded.Dispose();
                    throw new InvalidDataException("Unsupported image or exceeds 24 megapixels");
                }
                return Orient(decoded, orientation);
            }
            throw new InvalidDataException("Unsupported TIFF compression");
        }

        if (bitsPerSample is not (1 or 8 or 16))
        {
            throw new InvalidDataException("Unsupported TIFF bit depth");
        }

        int bytesPerSample = Math.Max(1, bitsPerSample / 8);
        byte[] rgba = new byte[width * height * 4];
        var stripOffsets = Values(reader, entries, 273);
        var stripCounts = Values(reader, entries, 279);
        var tileOffsets = Values(reader, entries, 324);
        var tileCounts = Values(reader, entries, 325);

        if (tileOffsets.Count > 0 && tileCounts.Count > 0 && tileOffsets.Count == tileCounts.Count)
        {
            int tileWidth = Math.Max(1, (int)Single(reader, entries, 322, width));
            int tileLength = Math.Max(1, (int)Single(reader, entries, 323, height));
            int across = (width + tileWidth - 1) / tileWidth;
            for (int i = 0; i < tileOffsets.Count; i++)
            {
                int bx = (i % across) * tileWidth;
                int by = (i / across) * tileLength;
                if (bx >= width || by >= height) continue;
                int blockWidth = Math.Min(tileWidth, width - bx);
                int blockHeight = Math.Min(tileLength, height - by);
                var block = Slice(data, tileOffsets[i], tileCounts[i]);
                var raw = Decompress(block, compression, ExpectedBytes(blockWidth, blockHeight, samples, bitsPerSample), blockWidth, samples, bitsPerSample, predictor, little);
                WriteBlock(raw, width, rgba, bx, by, blockWidth, blockHeight, tileWidth, samples, bitsPerSample, photometric, colorMap, little);
            }
        }
        else
        {
            if (stripOffsets.Count == 0 || stripOffsets.Count != stripCounts.Count)
            {
                throw new InvalidDataException("Invalid TIFF strips");
            }

            for (int i = 0; i < stripOffsets.Count; i++)
            {
                int by = i * rowsPerStrip;
                if (by >= height) break;
                int blockHeight = Math.Min(rowsPerStrip, height - by);
                var block = Slice(data, stripOffsets[i], stripCounts[i]);
                var raw = Decompress(block, compression, ExpectedBytes(width, blockHeight, samples, bitsPerSample), width, samples, bitsPerSample, predictor, little);
                WriteBlock(raw, width, rgba, 0, by, width, blockHeight, width, samples, bitsPerSample, photometric, colorMap, little);
            }
        }

        var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        var target = bitmap.GetPixels();
        if (target == IntPtr.Zero)
        {
            bitmap.Dispose();
            throw new InvalidDataException("Invalid image pixels");
        }
        Marshal.Copy(rgba, 0, target, rgba.Length);
        return Orient(bitmap, orientation);
    }

    sealed record IfdEntry(ushort Type, uint Count, int ValueOffset);

    static Dictionary<int, IfdEntry> ReadIfd(TiffReader reader, int offset)
    {
        if (offset < 0 || offset + 2 > reader.Length) throw new InvalidDataException("Invalid TIFF");
        int count = reader.U16(offset);
        var entries = new Dictionary<int, IfdEntry>(count);
        for (int i = 0; i < count; i++)
        {
            int entry = offset + 2 + i * 12;
            if (entry + 12 > reader.Length) throw new InvalidDataException("Invalid TIFF");
            int tag = reader.U16(entry);
            entries[tag] = new IfdEntry(reader.U16(entry + 2), reader.U32(entry + 4), entry + 8);
        }
        return entries;
    }

    static List<uint> Values(TiffReader reader, Dictionary<int, IfdEntry> entries, int tag) =>
        !entries.TryGetValue(tag, out var entry) ? [] : ReadValues(reader, entry);

    static double Single(TiffReader reader, Dictionary<int, IfdEntry> entries, int tag, double fallback)
    {
        if (!entries.TryGetValue(tag, out var entry)) return fallback;
        var values = ReadValues(reader, entry);
        return values.Count > 0 ? values[0] : fallback;
    }

    static List<uint> ReadValues(TiffReader reader, IfdEntry entry)
    {
        int size = entry.Type switch
        {
            1 or 2 or 6 or 7 => 1,
            3 or 8 => 2,
            4 or 9 or 11 => 4,
            _ => 4
        };
        long total = (long)size * entry.Count;
        if (entry.Count == 0) return [];
        if (entry.Count > 16_000_000 / size) throw new InvalidDataException("Invalid TIFF");
        int offset = total <= 4 ? entry.ValueOffset : checked((int)reader.U32(entry.ValueOffset));
        var values = new List<uint>((int)Math.Min(entry.Count, 4096));
        for (int i = 0; i < entry.Count; i++)
        {
            int position = offset + i * size;
            if (position + size > reader.Length) throw new InvalidDataException("Invalid TIFF");
            values.Add(entry.Type switch
            {
                3 or 8 => reader.U16(position),
                _ => reader.U32(position)
            });
        }
        return values;
    }

    static byte[] Slice(byte[] data, uint offset, uint count)
    {
        if ((long)offset + count > data.Length) throw new InvalidDataException("Invalid TIFF data");
        var result = new byte[count];
        Buffer.BlockCopy(data, (int)offset, result, 0, (int)count);
        return result;
    }

    static int ExpectedBytes(int width, int height, int samples, int bits)
    {
        long row = ((long)width * samples * bits + 7) / 8;
        return checked((int)(row * height));
    }

    static byte[] Decompress(byte[] block, int compression, int expected, int width, int samples, int bits, int predictor, bool little)
    {
        byte[] raw = compression switch
        {
            1 => block,
            5 => DecompressLzw(block, expected),
            8 or 32946 => DecompressZlib(block),
            32773 => DecompressPackBits(block, expected),
            _ => throw new InvalidDataException("Unsupported TIFF compression")
        };
        if (raw.Length < expected) throw new InvalidDataException("Truncated TIFF data");
        if (raw.Length > expected) Array.Resize(ref raw, expected);
        if (predictor == 2)
        {
            int rowBytes = ((int)(((long)width * samples * bits + 7) / 8));
            ApplyHorizontalPredictor(raw, rowBytes, samples, bits, little);
        }
        return raw;
    }

    static void ApplyHorizontalPredictor(byte[] raw, int rowBytes, int samples, int bits, bool little)
    {
        if (bits == 8)
        {
            for (int row = 0; row < raw.Length; row += rowBytes)
            {
                for (int i = samples; i < rowBytes; i++)
                {
                    raw[row + i] = unchecked((byte)(raw[row + i] + raw[row + i - samples]));
                }
            }
            return;
        }

        if (bits == 16)
        {
            for (int row = 0; row < raw.Length; row += rowBytes)
            {
                for (int i = samples; i < rowBytes / 2; i++)
                {
                    int previous = row + (i - samples) * 2;
                    int current = row + i * 2;
                    ushort a = little
                        ? BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(previous))
                        : BinaryPrimitives.ReadUInt16BigEndian(raw.AsSpan(previous));
                    ushort b = little
                        ? BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(current))
                        : BinaryPrimitives.ReadUInt16BigEndian(raw.AsSpan(current));
                    ushort value = unchecked((ushort)(a + b));
                    if (little) BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(current), value);
                    else BinaryPrimitives.WriteUInt16BigEndian(raw.AsSpan(current), value);
                }
            }
        }
    }

    static byte[] DecompressPackBits(byte[] input, int expected)
    {
        var output = new List<byte>(expected);
        for (int i = 0; i < input.Length && output.Count < expected;)
        {
            int n = (sbyte)input[i++];
            if (n >= 0)
            {
                int count = Math.Min(n + 1, input.Length - i);
                for (int j = 0; j < count && output.Count < expected; j++) output.Add(input[i + j]);
                i += count;
            }
            else if (n != -128 && i < input.Length)
            {
                int count = Math.Min(1 - n, expected - output.Count);
                for (int j = 0; j < count; j++) output.Add(input[i]);
                i++;
            }
        }
        return output.ToArray();
    }

    static byte[] DecompressZlib(byte[] input)
    {
        try
        {
            using var source = new MemoryStream(input);
            using var zlib = new ZLibStream(source, CompressionMode.Decompress);
            using var output = new MemoryStream();
            zlib.CopyTo(output);
            return output.ToArray();
        }
        catch (InvalidDataException)
        {
            using var source = new MemoryStream(input);
            using var deflate = new DeflateStream(source, CompressionMode.Decompress);
            using var output = new MemoryStream();
            deflate.CopyTo(output);
            return output.ToArray();
        }
    }

    static byte[] DecompressLzw(byte[] input, int expected)
    {
        var output = new List<byte>(expected);
        int[] prefix = new int[4096];
        byte[] suffix = new byte[4096];
        byte[] stack = new byte[4096];
        for (int i = 0; i < 256; i++) suffix[i] = (byte)i;
        int next = 258;
        int bits = 9;
        int bitOffset = 0;
        int previous = -1;

        int ReadCode()
        {
            int code = 0;
            for (int i = 0; i < bits; i++)
            {
                int byteIndex = bitOffset >> 3;
                if (byteIndex >= input.Length) return 257;
                int bit = (input[byteIndex] >> (7 - (bitOffset & 7))) & 1;
                code = (code << 1) | bit;
                bitOffset++;
            }
            return code;
        }

        byte DecodeCode(int code, bool emit)
        {
            int depth = 0;
            int current = code;
            while (current >= 256)
            {
                if (depth >= stack.Length || current >= next) throw new InvalidDataException("Invalid TIFF LZW data");
                stack[depth++] = suffix[current];
                current = prefix[current];
            }
            stack[depth++] = suffix[current];
            byte first = stack[depth - 1];
            if (emit)
            {
                for (int i = depth - 1; i >= 0; i--)
                {
                    if (output.Count >= expected) break;
                    output.Add(stack[i]);
                }
            }
            return first;
        }

        while (output.Count < expected)
        {
            int code = ReadCode();
            if (code == 257) break;
            if (code == 256)
            {
                next = 258;
                bits = 9;
                previous = -1;
                continue;
            }
            if (previous < 0)
            {
                DecodeCode(code, true);
                previous = code;
                continue;
            }
            if (code == next)
            {
                byte first = DecodeCode(previous, true);
                if (output.Count < expected) output.Add(first);
                if (next < 4096)
                {
                    prefix[next] = previous;
                    suffix[next] = first;
                    next++;
                }
            }
            else
            {
                byte first = DecodeCode(code, true);
                if (next < 4096)
                {
                    prefix[next] = previous;
                    suffix[next] = first;
                    next++;
                }
            }
            previous = code;
            // TIFF LZW increases the code width one code early.
            if (next == (1 << bits) - 1 && bits < 12) bits++;
        }
        return output.ToArray();
    }

    static void WriteBlock(
        byte[] raw,
        int imageWidth,
        byte[] rgba,
        int blockX,
        int blockY,
        int blockWidth,
        int blockHeight,
        int sourceWidth,
        int samples,
        int bits,
        int photometric,
        List<uint> colorMap,
        bool little)
    {
        int bytesPerSample = Math.Max(1, bits / 8);
        int sourceRowBytes = (int)(((long)sourceWidth * samples * bits + 7) / 8);
        bool hasAlpha = samples >= 4 || (samples == 2 && photometric is 0 or 1);
        var palette = BuildPalette(colorMap, bits);

        for (int y = 0; y < blockHeight; y++)
        {
            int rowStart = y * sourceRowBytes;
            for (int x = 0; x < blockWidth; x++)
            {
                int r, g, b, a = 255;
                if (bits == 1)
                {
                    int bitIndex = x * samples;
                    int value = (raw[rowStart + (bitIndex >> 3)] >> (7 - (bitIndex & 7))) & 1;
                    r = g = b = photometric == 0 ? 255 - value * 255 : value * 255;
                }
                else
                {
                    int sampleOffset = rowStart + x * samples * bytesPerSample;
                    int S(int index) => bits == 16
                        ? (little ? raw[sampleOffset + index * 2 + 1] : raw[sampleOffset + index * 2])
                        : raw[sampleOffset + index];
                    if (samples == 1)
                    {
                        if (photometric == 3 && palette is not null && S(0) < palette.Length / 3)
                        {
                            int index = S(0);
                            r = palette[index * 3];
                            g = palette[index * 3 + 1];
                            b = palette[index * 3 + 2];
                        }
                        else
                        {
                            int gray = S(0);
                            r = g = b = photometric == 0 ? 255 - gray : gray;
                        }
                    }
                    else if (photometric == 5 && samples >= 4)
                    {
                        int c = S(0), m = S(1), yy = S(2), k = S(3);
                        r = (255 - c) * (255 - k) / 255;
                        g = (255 - m) * (255 - k) / 255;
                        b = (255 - yy) * (255 - k) / 255;
                    }
                    else if (samples == 2 && photometric is 0 or 1)
                    {
                        int gray = S(0);
                        r = g = b = photometric == 0 ? 255 - gray : gray;
                        a = S(1);
                    }
                    else if (samples == 4 && photometric != 5)
                    {
                        r = S(0); g = S(1); b = S(2); a = S(3);
                    }
                    else if (samples >= 3)
                    {
                        r = S(0); g = S(1); b = S(2);
                    }
                    else
                    {
                        int gray = S(0);
                        r = g = b = gray;
                    }
                }

                if (hasAlpha && a < 255)
                {
                    r = r * a / 255;
                    g = g * a / 255;
                    b = b * a / 255;
                }

                int destination = ((blockY + y) * imageWidth + blockX + x) * 4;
                rgba[destination] = (byte)r;
                rgba[destination + 1] = (byte)g;
                rgba[destination + 2] = (byte)b;
                rgba[destination + 3] = (byte)a;
            }
        }
    }

    static byte[]? BuildPalette(List<uint> colorMap, int bits)
    {
        if (colorMap.Count == 0) return null;
        int entries = Math.Min(colorMap.Count / 3, 1 << Math.Min(bits, 8));
        var palette = new byte[entries * 3];
        for (int i = 0; i < entries * 3; i++) palette[i] = (byte)(colorMap[i] >> 8);
        return palette;
    }

    static SKBitmap Orient(SKBitmap bitmap, int orientation)
    {
        var origin = orientation switch
        {
            2 => SKEncodedOrigin.TopRight,
            3 => SKEncodedOrigin.BottomRight,
            4 => SKEncodedOrigin.BottomLeft,
            5 => SKEncodedOrigin.LeftTop,
            6 => SKEncodedOrigin.RightTop,
            7 => SKEncodedOrigin.RightBottom,
            8 => SKEncodedOrigin.LeftBottom,
            _ => SKEncodedOrigin.TopLeft
        };
        if (origin == SKEncodedOrigin.TopLeft) return bitmap;
        try
        {
            return ImageOps.ApplyOrientation(bitmap, origin, opaque: bitmap.AlphaType == SKAlphaType.Opaque);
        }
        finally
        {
            bitmap.Dispose();
        }
    }
}

sealed class TiffReader
{
    private readonly byte[] data;
    private readonly bool little;

    public TiffReader(byte[] data, bool little)
    {
        this.data = data;
        this.little = little;
    }

    public int Length => data.Length;

    public ushort U16(int offset)
    {
        if (offset < 0 || offset + 2 > data.Length) throw new InvalidDataException("Invalid TIFF");
        return little
            ? BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset))
            : BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset));
    }

    public uint U32(int offset)
    {
        if (offset < 0 || offset + 4 > data.Length) throw new InvalidDataException("Invalid TIFF");
        return little
            ? BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset))
            : BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset));
    }
}

static class PdfImageDecoder
{
    sealed record PdfImage(int Width, int Height, int Bits, int Components, string Filter, byte[] Data, int Predictor, int Columns, bool ReadOnly);

    public static SKBitmap Decode(byte[] data)
    {
        var candidates = FindImages(data);
        if (candidates.Count == 0)
        {
            throw new InvalidDataException("Unsupported PDF: no embedded images");
        }

        candidates.Sort((a, b) => ((long)b.Width * b.Height).CompareTo((long)a.Width * a.Height));
        Exception? last = null;
        foreach (var candidate in candidates)
        {
            if ((long)candidate.Width * candidate.Height > ImageFormats.MaxPixels) continue;
            try
            {
                return DecodeImage(candidate);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                last = exception;
            }
        }
        throw new InvalidDataException("Unsupported PDF embedded image", last);
    }

    static List<PdfImage> FindImages(byte[] data)
    {
        var results = new List<PdfImage>();
        var ascii = new string(Encoding.Latin1.GetChars(data));
        int search = 0;
        while (true)
        {
            int streamStart = IndexOfAscii(data, search, "stream");
            if (streamStart < 0) break;
            search = streamStart + 6;
            int dictionaryStart = ascii.LastIndexOf("<<", streamStart, StringComparison.Ordinal);
            if (dictionaryStart < 0) continue;
            int objectStart = ascii.LastIndexOf(" obj", dictionaryStart, StringComparison.Ordinal);
            if (objectStart < 0) continue;
            string dictionary = ascii.Substring(objectStart, streamStart - objectStart);
            if (!dictionary.Contains("/Subtype", StringComparison.Ordinal) || !dictionary.Contains("/Image", StringComparison.Ordinal))
            {
                continue;
            }

            int width = IntegerTag(dictionary, "Width");
            int height = IntegerTag(dictionary, "Height");
            if (width <= 0 || height <= 0) continue;
            int bits = IntegerTag(dictionary, "BitsPerComponent", 8);
            int components = ColorComponents(dictionary);
            if (components <= 0) continue;
            string filter = FilterName(dictionary);
            int predictor = IntegerTag(dictionary, "Predictor", 1);
            int columns = IntegerTag(dictionary, "Columns", width);

            int contentStart = streamStart + 6;
            if (contentStart < data.Length && data[contentStart] == '\r') contentStart++;
            if (contentStart < data.Length && data[contentStart] == '\n') contentStart++;
            int length = IntegerTag(dictionary, "Length", -1);
            int contentEnd;
            if (length >= 0 && contentStart + length <= data.Length)
            {
                contentEnd = contentStart + length;
            }
            else
            {
                contentEnd = IndexOfAscii(data, contentStart, "endstream");
                if (contentEnd < 0) contentEnd = data.Length;
                while (contentEnd > contentStart && (data[contentEnd - 1] == '\n' || data[contentEnd - 1] == '\r')) contentEnd--;
            }
            if (contentEnd <= contentStart) continue;
            var content = new byte[contentEnd - contentStart];
            Buffer.BlockCopy(data, contentStart, content, 0, content.Length);
            results.Add(new PdfImage(width, height, bits, components, filter, content, predictor, columns, dictionary.Contains("/ImageMask", StringComparison.Ordinal)));
        }
        return results;
    }

    static SKBitmap DecodeImage(PdfImage image)
    {
        byte[] bytes;
        if (image.Filter.Contains("DCTDecode", StringComparison.Ordinal) || image.Filter.Contains("DCT", StringComparison.Ordinal))
        {
            var decoded = SKBitmap.Decode(image.Data);
            if (decoded is null) throw new InvalidDataException("Invalid JPEG in PDF");
            if (decoded.Width != image.Width || decoded.Height != image.Height)
            {
                // Keep the decoded pixels as-is; dimensions in the PDF can be approximate.
            }
            return decoded;
        }

        bytes = image.Data;
        if (image.Filter.Contains("ASCIIHexDecode", StringComparison.Ordinal))
        {
            bytes = DecodeAsciiHex(bytes);
        }
        if (image.Filter.Contains("FlateDecode", StringComparison.Ordinal) || image.Filter.Contains("Fl", StringComparison.Ordinal))
        {
            using var source = new MemoryStream(bytes);
            using var zlib = new ZLibStream(source, CompressionMode.Decompress);
            using var output = new MemoryStream();
            zlib.CopyTo(output);
            bytes = output.ToArray();
        }
        else if (!image.Filter.Contains("DCT", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Unsupported PDF image filter");
        }

        int components = image.Components;
        int bits = image.Bits;
        if (bits != 8) throw new InvalidDataException("Unsupported PDF image bit depth");
        int rowBytes = checked(image.Width * components);
        if (image.Predictor >= 10)
        {
            bytes = UndoPngPredictor(bytes, image.Height, rowBytes, components);
        }
        else if (image.Predictor == 2)
        {
            bytes = UndoHorizontalPredictor(bytes, image.Height, rowBytes, components);
        }
        if (bytes.Length < rowBytes * image.Height)
        {
            throw new InvalidDataException("Truncated PDF image data");
        }

        var bitmap = new SKBitmap(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Opaque);
        var rgba = new byte[image.Width * image.Height * 4];
        for (int y = 0; y < image.Height; y++)
        {
            int sourceRow = y * rowBytes;
            for (int x = 0; x < image.Width; x++)
            {
                int source = sourceRow + x * components;
                int destination = (y * image.Width + x) * 4;
                switch (components)
                {
                    case 1:
                        rgba[destination] = rgba[destination + 1] = rgba[destination + 2] = bytes[source];
                        break;
                    case 3:
                        rgba[destination] = bytes[source];
                        rgba[destination + 1] = bytes[source + 1];
                        rgba[destination + 2] = bytes[source + 2];
                        break;
                    case 4:
                        int c = bytes[source], m = bytes[source + 1], yy = bytes[source + 2], k = bytes[source + 3];
                        rgba[destination] = (byte)((255 - c) * (255 - k) / 255);
                        rgba[destination + 1] = (byte)((255 - m) * (255 - k) / 255);
                        rgba[destination + 2] = (byte)((255 - yy) * (255 - k) / 255);
                        break;
                    default:
                        throw new InvalidDataException("Unsupported PDF colorspace");
                }
                rgba[destination + 3] = 255;
            }
        }
        var target = bitmap.GetPixels();
        Marshal.Copy(rgba, 0, target, rgba.Length);
        return bitmap;
    }

    static byte[] UndoPngPredictor(byte[] input, int height, int rowBytes, int bytesPerPixel)
    {
        var output = new byte[height * rowBytes];
        int inputRow = 0;
        for (int y = 0; y < height; y++)
        {
            if (inputRow >= input.Length) throw new InvalidDataException("Truncated PDF image data");
            int filter = input[inputRow++];
            int dst = y * rowBytes;
            int available = Math.Min(rowBytes, input.Length - inputRow);
            if (available < rowBytes) throw new InvalidDataException("Truncated PDF image data");
            for (int x = 0; x < rowBytes; x++)
            {
                int raw = input[inputRow + x];
                int left = x >= bytesPerPixel ? output[dst + x - bytesPerPixel] : 0;
                int up = y > 0 ? output[dst - rowBytes + x] : 0;
                int upLeft = y > 0 && x >= bytesPerPixel ? output[dst - rowBytes + x - bytesPerPixel] : 0;
                int value = filter switch
                {
                    0 => raw,
                    1 => raw + left,
                    2 => raw + up,
                    3 => raw + ((left + up) >> 1),
                    4 => raw + Paeth(left, up, upLeft),
                    _ => throw new InvalidDataException("Unsupported PDF PNG predictor")
                };
                output[dst + x] = unchecked((byte)value);
            }
            inputRow += rowBytes;
        }
        return output;
    }

    static byte[] UndoHorizontalPredictor(byte[] input, int height, int rowBytes, int bytesPerPixel)
    {
        var output = (byte[])input.Clone();
        for (int y = 0; y < height; y++)
        {
            int row = y * rowBytes;
            for (int x = bytesPerPixel; x < rowBytes; x++)
            {
                output[row + x] = unchecked((byte)(output[row + x] + output[row + x - bytesPerPixel]));
            }
        }
        return output;
    }

    static int Paeth(int left, int up, int upLeft)
    {
        int p = left + up - upLeft;
        int pa = Math.Abs(p - left);
        int pb = Math.Abs(p - up);
        int pc = Math.Abs(p - upLeft);
        return pa <= pb && pa <= pc ? left : pb <= pc ? up : upLeft;
    }

    static byte[] DecodeAsciiHex(byte[] input)
    {
        var output = new List<byte>(input.Length / 2);
        int high = -1;
        foreach (byte value in input)
        {
            if (value == (byte)'>') break;
            int digit = value switch
            {
                >= 0x30 and <= 0x39 => value - 0x30,
                >= 0x61 and <= 0x66 => value - 0x61 + 10,
                >= 0x41 and <= 0x46 => value - 0x41 + 10,
                _ => -1
            };
            if (digit < 0) continue;
            if (high < 0) high = digit;
            else
            {
                output.Add((byte)((high << 4) | digit));
                high = -1;
            }
        }
        return output.ToArray();
    }

    static int ColorComponents(string dictionary)
    {
        if (dictionary.Contains("/DeviceRGB", StringComparison.Ordinal)) return 3;
        if (dictionary.Contains("/DeviceCMYK", StringComparison.Ordinal)) return 4;
        if (dictionary.Contains("/DeviceGray", StringComparison.Ordinal)) return 1;
        var n = System.Text.RegularExpressions.Regex.Match(dictionary, @"/N\s+(\d+)");
        if (n.Success && int.TryParse(n.Groups[1].Value, out var count) && count is 1 or 3 or 4) return count;
        if (dictionary.Contains("/Indexed", StringComparison.Ordinal)) return 1;
        return 3;
    }

    static string FilterName(string dictionary)
    {
        var match = System.Text.RegularExpressions.Regex.Match(dictionary, @"/Filter\s*(\[[^\]]*\]|/[A-Za-z0-9]+)");
        return match.Success ? match.Groups[1].Value : "";
    }

    static int IntegerTag(string dictionary, string name, int fallback = -1)
    {
        var match = System.Text.RegularExpressions.Regex.Match(dictionary, "/" + name + @"\s+(\d+)");
        return match.Success && int.TryParse(match.Groups[1].Value, out var value) ? value : fallback;
    }

    static int IndexOfAscii(byte[] data, int start, string value)
    {
        var needle = Encoding.ASCII.GetBytes(value);
        for (int i = Math.Max(0, start); i <= data.Length - needle.Length; i++)
        {
            bool match = true;
            for (int j = 0; j < needle.Length; j++)
            {
                if (data[i + j] != needle[j])
                {
                    match = false;
                    break;
                }
            }
            if (match) return i;
        }
        return -1;
    }
}
