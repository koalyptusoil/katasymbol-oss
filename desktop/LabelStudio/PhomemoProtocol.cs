using System.Buffers.Binary;

namespace LabelStudio;

public static class PhomemoProtocol
{
    public const int MaxLinesPerBlock = 255;

    // Status query opcodes from PrintMaster.apk (InsGet).
    public static readonly byte[] QueryBattery = [0x1f, 0x11, 0x08];
    public static readonly byte[] QueryPaper = [0x1f, 0x11, 0x11];
    public static readonly byte[] QueryCover = [0x1f, 0x11, 0x12];
    public static readonly byte[] QueryOverheat = [0x1f, 0x11, 0x13];

    public static byte[] PackLines(Raster image, int headDots)
    {
        var bytesPerLine = (headDots + 7) / 8;
        var verticalOffset = (headDots - image.Height) / 2;
        var lines = new byte[image.Width * bytesPerLine];
        for (var x = 0; x < image.Width; x++)
        {
            for (var y = 0; y < image.Height; y++)
            {
                if (image.Pixels[y * image.Width + x] != 0)
                    continue;
                var dot = y + verticalOffset;
                var line = image.Width - 1 - x;
                // ESC/POS GS v 0 raster packing is MSB-first, rotated 90 deg CCW (verified on Q30).
                lines[line * bytesPerLine + dot / 8] |= (byte)(0x80 >> (dot % 8));
            }
        }

        return lines;
    }

    public static List<byte[]> EncodeRasterBlocks(Raster image, PrinterProfile model)
    {
        ValidateImage(image, model);
        var bytesPerLine = (model.HeadDots + 7) / 8;
        var packed = PackLines(image, model.HeadDots);
        var blocks = new List<byte[]>((image.Width + MaxLinesPerBlock - 1) / MaxLinesPerBlock);
        for (var offset = 0; offset < image.Width; offset += MaxLinesPerBlock)
        {
            var count = Math.Min(MaxLinesPerBlock, image.Width - offset);
            var payloadLen = count * bytesPerLine;
            var block = new byte[8 + payloadLen];
            block[0] = 0x1d;
            block[1] = 0x76;
            block[2] = 0x30;
            block[3] = 0x00;
            BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(4), (ushort)bytesPerLine);
            BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(6), (ushort)count);
            Array.Copy(packed, offset * bytesPerLine, block, 8, payloadLen);
            blocks.Add(block);
        }

        return blocks;
    }

    public static byte[] BuildHeader(PrinterProfile model, int density, bool dieCut)
    {
        if (density < 1 || density > model.DensityMax)
            throw new InvalidDataException("Invalid print settings.");
        return model.Engine switch
        {
            "phomemo-m" => [0x1b, 0x4e, 0x0d, 0x05, 0x1b, 0x4e, 0x04, (byte)density, 0x1f, 0x11, (byte)(dieCut ? 0x0a : 0x0b)],
            "phomemo-d" => [0x1b, 0x40, 0x1f, 0x11, 0x02, (byte)density, 0x1f, 0x11, 0x37, (byte)Math.Clamp(0x50 + density * 0x10, 0x60, 0x96), 0x1f, 0x11, (byte)(dieCut ? 0x0a : 0x0b), 0x1f, 0x11, 0x24, 0x00],
            _ => throw new InvalidOperationException("Not a direct Phomemo printer profile.")
        };
    }

    public static byte[] BuildFooter(PrinterProfile model)
    {
        if (model.Engine == "phomemo-m")
            return [0x1f, 0xf0, 0x05, 0x00, 0x1f, 0xf0, 0x03, 0x00];
        if (model.Engine != "phomemo-d")
            throw new InvalidOperationException("Not a direct Phomemo printer profile.");

        var footer = new List<byte>(6);
        if (model.FeedLines > 0)
        {
            footer.Add(0x1b);
            footer.Add(0x64);
            footer.Add((byte)model.FeedLines);
        }

        if (model.CutCommand)
        {
            footer.Add(0x1f);
            footer.Add(0x11);
            footer.Add(0x3c);
        }

        if (footer.Count == 0)
        {
            footer.Add(0x1b);
            footer.Add(0x64);
            footer.Add(0x02);
        }

        return footer.ToArray();
    }

    public static List<byte[]> BuildJob(Raster image, PrinterProfile model, int density = 3, int copies = 1, bool dieCut = false, double gap = 3)
    {
        ValidateImage(image, model);
        if (density < 1 || density > model.DensityMax || copies < 1 || copies > 20 || !double.IsFinite(gap) || gap < 0 || gap > 6)
            throw new InvalidDataException("Invalid print settings.");

        var header = BuildHeader(model, density, dieCut);
        var blocks = EncodeRasterBlocks(image, model);
        var footer = BuildFooter(model);
        var copyLength = header.Length + blocks.Sum(b => b.Length) + footer.Length;
        var payload = new byte[copyLength];
        var pos = 0;
        header.CopyTo(payload, pos);
        pos += header.Length;
        foreach (var block in blocks)
        {
            block.CopyTo(payload, pos);
            pos += block.Length;
        }

        footer.CopyTo(payload, pos);

        var payloads = new List<byte[]>(copies);
        for (var i = 0; i < copies; i++)
            payloads.Add(i == 0 ? payload : payload.ToArray());
        return payloads;
    }

    public static PrinterStatus ParseStatus(ReadOnlySpan<byte> data)
    {
        var errors = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void AddError(string message)
        {
            if (seen.Add(message))
                errors.Add(message);
        }

        int? battery = null;
        for (var i = 0; i + 2 < data.Length; i++)
        {
            if (data[i] != 0x1a)
                continue;
            var type = data[i + 1];
            var value = data[i + 2];
            switch (type)
            {
                case 0x03:
                    if (value == 0xa9)
                        AddError("Printhead is too hot");
                    if (value is 0xa8 or 0xa9)
                        i += 2;
                    break;
                case 0x04:
                    battery = Math.Clamp((int)value, 0, 100);
                    if (value <= 10)
                        AddError("Battery is low");
                    i += 2;
                    break;
                case 0x05:
                    if (value == 0x99)
                        AddError("Printer cover is open");
                    if (value is 0x98 or 0x99)
                        i += 2;
                    break;
                case 0x06:
                    if (value == 0x88)
                        AddError("Label roll is empty");
                    if (value is 0x88 or 0x89)
                        i += 2;
                    break;
            }
        }

        var detail = battery is int b ? $"battery {b}%" : null;
        return new PrinterStatus(false, false, false, 0, errors.ToArray(), detail);
    }

    public static PrinterStatus QueryStatus(IRawTransport transport)
    {
        transport.Drain(40);
        var received = new List<byte>();
        foreach (var query in new[] { QueryCover, QueryPaper, QueryOverheat, QueryBattery })
        {
            transport.Write(query);
            var reply = transport.Read(400);
            if (reply.Length > 0)
                received.AddRange(reply);
        }

        return ParseStatus(received.ToArray());
    }

    public static void Print(IRawTransport transport, PrinterProfile model, Raster raster, int density, int copies, bool dieCut, double gap, Action<string> progress)
    {
        var payloads = BuildJob(raster, model, density, copies, dieCut, gap);
        progress("Checking printer…");
        var status = QueryStatus(transport);
        status.Check();

        for (var i = 0; i < payloads.Count; i++)
        {
            progress(payloads.Count > 1 ? $"Sending label {i + 1}/{payloads.Count}…" : "Sending label…");
            transport.Write(payloads[i]);
            var reply = transport.Read(350);
            if (reply.Length > 0)
                ParseStatus(reply).Check();
        }

        progress("Waiting for printer to finish…");
        var tail = transport.Read(500);
        if (tail.Length > 0)
            ParseStatus(tail).Check();
    }

    private static void ValidateImage(Raster image, PrinterProfile model)
    {
        if (!model.IsPhomemo)
            throw new InvalidOperationException("Not a direct Phomemo printer profile.");
        if (image.Height <= 0 || image.Height > model.HeadDots || image.Width < 16 || image.Width > 7200 || image.Pixels.Length != image.Width * image.Height || image.Pixels.Any(value => value is not (0 or 255)))
            throw new InvalidDataException("Raster does not fit this printer.");
    }
}
