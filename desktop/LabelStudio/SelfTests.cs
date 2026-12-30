using System.Buffers.Binary;
using System.Text.Json;
using SkiaSharp;

namespace LabelStudio;

// Exercises the shipped binary without a printer or desktop session.
public static class SelfTests
{
    public static int Run()
    {
        int passed = 0;
        void Test(string name, Action action)
        {
            action();
            passed++;
            Console.WriteLine("PASS " + name);
        }

        static void Check(bool b, string message = "Assertion failed")
        {
            if (!b)
                throw new Exception(message);
        }

        static byte[] Decode(byte[] encoded)
        {
            var decoder = new SevenZip.Compression.LZMA.Decoder();
            decoder.SetDecoderProperties(encoded[..5]);
            using var src = new MemoryStream(encoded[13..]);
            using var dst = new MemoryStream();
            decoder.Code(src, dst, encoded.Length - 13, BitConverter.ToInt64(encoded, 5), null!);
            return dst.ToArray();
        }

        try
        {
            Test("Android command frames", () =>
            {
                Check(Convert.ToHexString(Protocol.Command(0x11)).ToLowerInvariant() == "7e5a0c001001aa110100000100000000");
                Check(Convert.ToHexString(Protocol.Command(0x5c, 512, 1)).ToLowerInvariant() == "7e5a0c001001aa5c0400000100020100");
            });
            Test("E10 golden header and LSB raster", () =>
            {
                var pixels = Enumerable.Repeat((byte)255, 240 * 96).ToArray();
                pixels[8] = pixels[9 * 240 + 8] = 0;
                var (buffers, backfeed) = Protocol.RasterBuffers(new(240, 96, pixels), Catalog.Get("e10"));
                var b = buffers[0];
                Check(Convert.ToHexString(b[..14]).ToLowerInvariant() == "28010e1ce9000c00010001000700");
                Check(b[26] == 1 && b[27] == 2 && backfeed == 41 && b.Length == 4000);
            });
            Test("All direct profiles preserve every ink dot and checksum", () =>
            {
                foreach (var model in Catalog.Models.Where(m => !m.RequiresSystemDriver && !m.IsPhomemo))
                {
                    var w = 700;
                    var h = model.HeadDots;
                    var pixels = Enumerable.Repeat((byte)255, w * h).ToArray();
                    for (int x = 8; x < 680; x++)
                    {
                        pixels[(x % h) * w + x] = 0;
                        pixels[(h - 2) * w + x] = 0;
                    }

                    var (buffers, _) = Protocol.RasterBuffers(new(w, h, pixels), model);
                    var reconstructed = Enumerable.Repeat((byte)255, w * h).ToArray();
                    var column = model.Engine is "e10" or "e16" ? buffers[0][12] : 0;
                    foreach (var b in buffers)
                    {
                        int width = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(4)), bpc = b[6], sum = b.Skip(2).Take(12).Sum(v => v);
                        for (int k = 1; k <= (14 + width * bpc) / 256; k++)
                            sum += b[k * 256 - 1];
                        Check(BinaryPrimitives.ReadUInt16LittleEndian(b) == (sum & 0xffff), model.Id + " checksum");
                        for (int x = 0; x < width; x++)
                            for (int y = 0; y < h; y++)
                                if ((b[14 + x * bpc + y / 8] & (1 << (y % 8))) != 0)
                                    reconstructed[y * w + column + x] = 0;
                        column += width;
                    }

                    Check(pixels.SequenceEqual(reconstructed), model.Id + " raster");
                    Check((buffers[0][2] & 2) != 0 && (buffers[^1][2] & 12) == 12);
                    var streams = Protocol.CompressBlocks(buffers, model.Engine == "modern");
                    Check(streams.SelectMany(Decode).SequenceEqual(buffers.SelectMany(v => v)), model.Id + " compression");
                    if (model.Engine == "modern")
                        Check(streams.All(s => s.Length <= 4096));
                }
            });
            Test("LZMA firmware settings and no end marker", () =>
            {
                var input = Enumerable.Range(0, 4096).Select(i => (byte)i).ToArray();
                var encoded = Protocol.Compress(input);
                Check(encoded.Take(5).SequenceEqual(new byte[] { 0x5d, 0, 0x20, 0, 0 }));
                Check(Decode(encoded).SequenceEqual(input));
            });
            Test("Compression matches the original Java APK encoder byte for byte", () =>
            {
                var input = System.Text.Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("Linux labels", 300)));
                Check(Convert.ToHexString(Protocol.Compress(input)).ToLowerInvariant() == "5d00200000100e00000000000000261a49c78955b30471ef33f2790fcfd11eab22a58d3da40fd244eb71a395a7cea49f316fc000");
            });
            if (OperatingSystem.IsLinux())
                Test("Native BlueZ variant and event-context interop", () =>
                {
                    var variant = Gio.g_variant_parse(IntPtr.Zero, "(@ay [0x7e, 0x5a], {'type': <'command'>})", IntPtr.Zero, IntPtr.Zero, out var error);
                    Gio.Check(error);
                    Gio.g_variant_ref_sink(variant);
                    try
                    {
                        Check(Gio.Print(variant).Contains("0x7e"));
                    }
                    finally
                    {
                        Gio.g_variant_unref(variant);
                    }

                    var context = Gio.g_main_context_new();
                    try
                    {
                        Check(!Gio.g_main_context_iteration(context, false));
                    }
                    finally
                    {
                        Gio.g_main_context_unref(context);
                    }
                });
            Test("Packet indexes, checksums, zero padding", () =>
            {
                var input = Enumerable.Range(0, 1280).Select(i => (byte)i).ToArray();
                var frames = Protocol.DataFrames(input);
                Check(frames.Count == 3);
                for (int i = 0; i < frames.Count; i++)
                {
                    var f = frames[i];
                    Check(f.Length == 512 && f[10] == i && f[11] == 3);
                    Check(BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(8)) == (f.Skip(10).Sum(v => v) & 0xffff));
                }

                var data = frames.SelectMany(f => f.Skip(12)).ToArray();
                Check(data.Take(input.Length).SequenceEqual(input));
                Check(data.Skip(input.Length).All(v => v == 0));
            });
            Test("Fragmented frames, noise and resynchronization", () =>
            {
                var reader = new FrameReader();
                byte[] ack = [0x7e, 0x5a, 4, 0, 0x10, 3, 0x55, 0xbb];
                reader.Feed([1, 2, 0x7e]);
                Check(reader.Pop() == null);
                reader.Feed(ack.Skip(1).Take(2).ToArray());
                Check(reader.Pop() == null);
                reader.Feed(ack.Skip(3).Concat(ack).ToArray());
                Check(reader.Pop()!.SequenceEqual(ack));
                Check(reader.Pop()!.SequenceEqual(ack));
                reader.Feed(new byte[] { 0x7e, 0x5a, 0xff, 0xff }.Concat(ack).ToArray());
                Check(reader.Pop()!.SequenceEqual(ack));
            });
            Test("Copies mark only final job end", () =>
            {
                var raster = Rasterizer.Render(new());
                var (buffers, _) = Protocol.RasterBuffers(raster, Catalog.Get("e10"), copies: 3);
                Check(buffers.Count(b => (b[2] & 2) != 0) == 3 && buffers.Count(b => (b[2] & 4) != 0) == 3 && buffers.Count(b => (b[2] & 8) != 0) == 1);
            });
            Test("Multilingual text, exact dimensions and monochrome output", () =>
            {
                foreach (var text in new[]
                {
                    "Made on Linux",
                    "مرحبا بالعالم",
                    "नमस्ते",
                    "Tea ☕"
                }

                )
                {
                    var doc = new LabelDocument();
                    doc.Objects[0].Text = text;
                    var raster = Rasterizer.Render(doc);
                    Check(raster.Width == 320 && raster.Height == 96);
                    Check(raster.Pixels.Any(v => v == 0) && raster.Pixels.Any(v => v == 255));
                    Check(raster.Pixels.All(v => v is 0 or 255));
                    using var png = SKBitmap.Decode(raster.Png());
                    Check(png.Width == 320 && png.Height == 96);
                    for (int y = 0; y < 96; y++)
                        for (int x = 0; x < 320; x++)
                            Check(png.GetPixel(x, y).Red == raster.Pixels[y * 320 + x]);
                }

                var hi = new LabelDocument
                {
                    ModelId = "t50_plus_",
                    HeightMm = 24
                };
                Check(Rasterizer.Render(hi).Width == 480 && Rasterizer.Render(hi).Height == 288);
            });
            Test("Automatic length follows shared text metrics without resizing the font", () =>
            {
                var doc = new LabelDocument
                {
                    AutoLength = true
                };
                var o = doc.Objects[0];
                o.Text = "iii";
                o.Align = "left";
                var narrow = Rasterizer.Render(doc);
                var first = doc.LengthMm;
                o.Text = "WWW";
                var wide = Rasterizer.Render(doc);
                Check(doc.LengthMm > first && wide.Width > narrow.Width && o.FontMm == 4);
                Check(doc.LengthMm - o.X - o.Width >= 2 && doc.LengthMm - o.X - o.Width < 2 + 1 / doc.Profile.DotsPerMm);
                using (var geometry = new TextGeometry(o, doc.Profile.DotsPerMm))
                    Check(geometry.Caret(0).Y == geometry.Caret(3).Y, "Auto text must not wrap");
                var reference = doc.Clone();
                reference.AutoLength = false;
                reference.LengthMm = 150;
                reference.Objects[0].Width = 146;
                Check(wide.Pixels.Count(p => p == 0) == Rasterizer.Render(reference).Pixels.Count(p => p == 0), "Auto fit preserves every ink dot");
                o.FontMm = 6;
                doc.ApplyAutoLength();
                Check(doc.LengthMm > wide.Width / doc.Profile.DotsPerMm);
                o.Text = "";
                doc.ApplyAutoLength();
                Check(doc.LengthMm == 10);
                doc.AutoLength = false;
                o.Text = new string('W', 100);
                doc.ApplyAutoLength();
                Check(doc.LengthMm == 10, "Fixed size remains fixed");
            });
            Test("Automatic multiline, Unicode, frames, fixed layers and length limit", () =>
            {
                var doc = new LabelDocument
                {
                    AutoLength = true
                };
                var o = doc.Objects[0];
                o.FontMm = 2;
                o.Text = "Tea ☕ مرحبا";
                doc.ApplyAutoLength();
                var longest = doc.LengthMm;
                o.Text += "\nHi";
                doc.ApplyAutoLength();
                Check(doc.LengthMm == longest, "Longest explicit line sets length");
                doc.Objects.Insert(0, new()
                {
                    Kind = "border",
                    X = .5,
                    Y = .5,
                    Width = doc.LengthMm - 1,
                    Height = 11
                });
                o.Text = "Tea";
                doc.ApplyAutoLength();
                Check(doc.LengthMm < longest && doc.Objects[0].Width == doc.LengthMm - 1, "Frame follows shrinking tape");
                o.Text = "A much longer title";
                doc.ApplyAutoLength();
                Check(doc.Objects[0].Width == doc.LengthMm - 1, "Frame follows growing tape");
                var fixedLayer = new LabelObject
                {
                    Kind = "image",
                    X = 2,
                    Y = 1,
                    Width = 50,
                    Height = 10,
                    Locked = true
                };
                doc.LengthMm = Math.Max(52, doc.LengthMm);
                doc.Objects.Add(fixedLayer);
                o.Text = "Hi";
                doc.ApplyAutoLength();
                Check(doc.LengthMm >= 52 && fixedLayer.Width == 50 && fixedLayer.X == 2, "Fixed artwork preserved");
                o.Text = new string('W', 2000);
                Check(doc.ApplyAutoLength() && doc.LengthMm == 300);
                doc.Validate();
                Check(Rasterizer.Render(doc).Width == 2400);
                o.Text = "Tea";
                doc.ApplyAutoLength();
                Check(doc.LengthMm < 300);
                var serialized = doc.Serialize();
                Check(doc.Serialize() == serialized, "Layout is idempotent");
                var temp = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".labelstudio");
                try
                {
                    doc.Save(temp);
                    var loaded = LabelDocument.Load(temp);
                    Check(loaded.AutoLength && loaded.Serialize() == serialized);
                }
                finally
                {
                    File.Delete(temp);
                }

                Check(!new LabelDocument().AutoLength, "Existing documents keep fixed length");
            });
            Test("Smoother display never changes printer dots", () =>
            {
                var raster = Rasterizer.Render(new());
                var before = raster.Pixels.ToArray();
                using var preview = SKBitmap.Decode(raster.PreviewPng());
                Check(preview.Pixels.Any(p => p.Red > 0 && p.Red < 255));
                Check(raster.Pixels.SequenceEqual(before));
                var doc = new LabelDocument();
                var first = Protocol.RasterBuffers(raster, doc.Profile).Buffers;
                var second = Protocol.RasterBuffers(Rasterizer.Render(doc), doc.Profile).Buffers;
                Check(first.SelectMany(v => v).SequenceEqual(second.SelectMany(v => v)));
            });
            Test("Portable layered design roundtrip", () =>
            {
                var temp = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".labelstudio");
                try
                {
                    var doc = new LabelDocument();
                    doc.Objects.Add(new()
                    {
                        Kind = "border",
                        X = .5,
                        Y = .5,
                        Width = 39,
                        Height = 11
                    });
                    doc.Save(temp);
                    var loaded = LabelDocument.Load(temp);
                    Check(doc.Serialize() == loaded.Serialize());
                    Check(Rasterizer.Render(doc).Pixels.SequenceEqual(Rasterizer.Render(loaded).Pixels));
                }
                finally
                {
                    File.Delete(temp);
                }
            });
            Test("Layer metadata, hidden ink, and old document defaults", () =>
            {
                var doc = new LabelDocument();
                var printed = Rasterizer.Render(doc).Pixels.ToArray();
                doc.Objects[0].Name = "Title";
                doc.Objects[0].Locked = true;
                Check(printed.SequenceEqual(Rasterizer.Render(doc).Pixels));
                doc.Objects[0].Visible = false;
                Check(Rasterizer.Render(doc).Pixels.All(p => p == 255));
                var loaded = JsonSerializer.Deserialize<LabelDocument>(doc.Serialize(), Catalog.Json)!;
                Check(loaded.Objects[0].Name == "Title" && loaded.Objects[0].Locked && !loaded.Objects[0].Visible);
                var old = System.Text.Json.Nodes.JsonNode.Parse(new LabelDocument().Serialize())!;
                old.AsObject().Remove("auto_length");
                var item = old["objects"]![0]!.AsObject();
                item.Remove("name");
                item.Remove("locked");
                item.Remove("visible");
                var legacy = JsonSerializer.Deserialize<LabelDocument>(old.ToJsonString(), Catalog.Json)!;
                Check(!legacy.AutoLength && legacy.Objects[0].Visible && !legacy.Objects[0].Locked && legacy.Objects[0].Name == "");
                Check(printed.SequenceEqual(Rasterizer.Render(legacy).Pixels));
            });
            Test("Text caret positions retain Unicode boundaries", () =>
            {
                var item = new LabelObject
                {
                    Text = "A☕😀B",
                    Align = "left"
                };
                using var geometry = new TextGeometry(item, 8);
                foreach (int index in new[]
                {
                    0,
                    1,
                    2,
                    4,
                    5
                }

                )
                {
                    var caret = geometry.Caret(index);
                    Check(geometry.Hit(new Avalonia.Point(caret.X + .01, caret.Y + caret.Height / 2)) == index, "Caret roundtrip " + index);
                }

                Check(geometry.Selection(0, item.Text.Length).Any());
            });
            Test("Reject out-of-bounds and nonfinite objects", () =>
            {
                foreach (var x in new[]
                {
                    -1d,
                    double.NaN,
                    double.PositiveInfinity,
                    39d
                }

                )
                {
                    var doc = new LabelDocument();
                    doc.Objects[0].X = x;
                    bool rejected = false;
                    try
                    {
                        doc.Validate();
                    }
                    catch (InvalidDataException)
                    {
                        rejected = true;
                    }

                    Check(rejected);
                }
            });
            Test("Raster centering on a taller printhead", () =>
            {
                var p = Enumerable.Repeat((byte)255, 80 * 32).ToArray();
                p[8] = 0;
                var (b, _) = Protocol.RasterBuffers(new(80, 32, p), Catalog.Get("e10"));
                var x = 8 - b[0][12];
                Check((b[0][14 + x * 12 + 4] & 1) == 1);
            });
            Test("Session setup and failure cleanup without replay", () =>
            {
                var raster = Rasterizer.Render(new());
                var model = Catalog.Get("e10");
                using var success = new FakeWire();
                Protocol.Print(success, model, raster, 3, 1, false, 3, _ =>
                {
                });
                Check(success.Calls.SequenceEqual(new[] { 0xc9, 0x13, 0xba, 256 }));
                using var failure = new FakeWire
                {
                    Fail = true
                };
                bool threw = false;
                try
                {
                    Protocol.Print(failure, model, raster, 3, 1, false, 3, _ =>
                    {
                    });
                }
                catch (IOException)
                {
                    threw = true;
                }

                Check(threw && failure.Calls.Count(c => c == 256) == 1 && failure.Calls.Count(c => c == 0x14) == 1);
                using var busy = new FakeWire
                {
                    Busy = true
                };
                try
                {
                    Protocol.Print(busy, model, raster, 3, 1, false, 3, _ =>
                    {
                    });
                }
                catch (IOException)
                {
                }

                Check(busy.Calls.Count == 0);
            });
            Test("Physical PDF dimensions", () =>
            {
                var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".pdf");
                try
                {
                    Rasterizer.Pdf(Rasterizer.Render(new()), 40, 12, file);
                    var content = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(file));
                    var match = System.Text.RegularExpressions.Regex.Match(content, @"/MediaBox\s*\[\s*0\s+0\s+([0-9.]+)\s+([0-9.]+)\s*\]");
                    Check(content.StartsWith("%PDF") && match.Success, content[..Math.Min(content.Length, 2000)]);
                    Check(!content.Contains("/DCTDecode"), "Printer raster must not use lossy JPEG encoding");
                    Check(content.Contains("/Width 320") && content.Contains("/Height 96"), "PDF must embed the original printer raster");
                    Check(Math.Abs(double.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) - 12 * 72 / 25.4) < .01, "PDF width: " + match.Groups[1].Value);
                    Check(Math.Abs(double.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) - 40 * 72 / 25.4) < .01);
                }
                finally
                {
                    File.Delete(file);
                }
            });
            Test("Empty selections, surrogate boundaries and clipped text", () =>
            {
                var item = new LabelObject
                {
                    Text = "A😀B",
                    Align = "left"
                };
                using var geometry = new TextGeometry(item, 8);
                Check(!geometry.Selection(1, 1).Any(), "A collapsed selection has no rectangles");
                Check(!geometry.Selection(2, 2).Any(), "A collapsed surrogate selection is empty");
                Check(geometry.Caret(2) == geometry.Caret(1), "Carets never split a surrogate pair");
                Check(geometry.Selection(4, 0).SequenceEqual(geometry.Selection(0, 4)), "Reversed selections use the same bounds");
                var doc = new LabelDocument();
                doc.Objects[0].Text = new string('W', 100);
                doc.Objects[0].Width = 8;
                doc.Objects[0].Height = 4;
                var raster = Rasterizer.Render(doc);
                Check(raster.Pixels.Any(value => value == 0), "Clipped text retains visible ink");
                for (var y = 0; y < raster.Height; y++)
                    for (var x = 0; x < raster.Width; x++)
                        if (x < 16 || x >= 80 || y < 16 || y >= 48)
                            Check(raster.Pixels[y * raster.Width + x] == 255, "Text must stay inside its box: " + x + "," + y);
            });
            Test("Legacy label import remains portable artwork", () =>
            {
                var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".e10label");
                try
                {
                    File.WriteAllText(file, """
                        {"format":"e10-label","version":1,"label":{"text":"Old label","font":"Sans","bold":true,"font_size":30,"length_mm":40,"height_mm":12}}
                        """);
                    var imported = LabelDocument.Load(file);
                    Check(imported.Objects.Count == 1 && imported.Objects[0].Kind == "image");
                    Check(Rasterizer.Render(imported).Pixels.Any(value => value == 0));
                    Check(imported.Serialize().Contains("label-studio"));
                }
                finally
                {
                    File.Delete(file);
                }
            });
            Test("System targets preserve queue names and legacy settings", () =>
            {
                Check(SystemPrinting.IsTarget("system:Office printer", "auto"));
                Check(SystemPrinting.IsTarget("cups:old_queue", "auto"));
                Check(SystemPrinting.IsTarget("Office printer", "cups"));
                Check(!SystemPrinting.IsTarget("AA:BB:CC:DD:EE:FF", "auto"));
                Check(SystemPrinting.QueueName("system:Office printer") == "Office printer");
                Check(SystemPrinting.QueueName("cups:old_queue") == "old_queue");
                Check(SystemPrinting.QueueName("system:name-with-cups:inside") == "name-with-cups:inside");
                if (!OperatingSystem.IsLinux())
                {
                    var rejected = false;
                    try
                    {
                        using var wire = Printers.Connect(Catalog.Get("e10"), "classic", "AA:BB:CC:DD:EE:FF", 1);
                    }
                    catch (PlatformNotSupportedException)
                    {
                        rejected = true;
                    }

                    Check(rejected, "Unsupported direct connections fail before loading native libraries");
                }
            });
            Test("Longest printer prefix wins", () =>
            {
                Check(Catalog.Identify("T0081E2309097700")?.Id == "e10");
                Check(Catalog.Identify("T0117A2410211517")?.Id == "t50m_pro");
                Check(Catalog.Identify("Unknown") == null);
            });
            Test("Code 128 and Code 39 encoders", () =>
            {
                var c128Num = BarcodeEncoder.Encode("code128", "123456");
                Check(!c128Num.Is2D && c128Num.Height == 1 && c128Num.QuietZone == 10);
                // Start C + 3 digit pairs + checksum + stop = 5 * 11 + 13 = 68 modules.
                Check(c128Num.Width == 68, $"Expected Code C width 68, got {c128Num.Width}");

                var c128Mix = BarcodeEncoder.Encode("code128", "AB1234CD\t");
                Check(c128Mix.Width > 68 && c128Mix.DisplayText == "AB1234CD\t");
                Check(!BarcodeEncoder.TryEncode("code128", "café", out _, out _));

                var c39 = BarcodeEncoder.Encode("code39", "ABC-123");
                Check(!c39.Is2D && c39.Width == 116 && c39.QuietZone == 10);
                Check(!BarcodeEncoder.TryEncode("code39", "abc", out _, out _));
                Check(!BarcodeEncoder.TryEncode("code39", "A*B", out _, out _));
            });
            Test("EAN-13, EAN-8, and UPC-A encoders and check digits", () =>
            {
                var ean13 = BarcodeEncoder.Encode("ean13", "590123412345");
                Check(ean13.Width == 95 && ean13.DisplayText == "5901234123457");
                Check(ean13.Modules[0] && !ean13.Modules[1] && ean13.Modules[2]);
                Check(!ean13.Modules[45] && ean13.Modules[46] && !ean13.Modules[47] && ean13.Modules[48] && !ean13.Modules[49]);
                Check(BarcodeEncoder.Encode("ean13", "5901234123457").Modules.SequenceEqual(ean13.Modules));
                Check(!BarcodeEncoder.TryEncode("ean13", "5901234123458", out _, out _));

                var ean8 = BarcodeEncoder.Encode("ean8", "9638507");
                Check(ean8.Width == 67 && ean8.DisplayText == "96385074");
                Check(!BarcodeEncoder.TryEncode("ean8", "96385075", out _, out _));

                var upca = BarcodeEncoder.Encode("upca", "03600029145");
                Check(upca.Width == 95 && upca.DisplayText == "036000291452");
                Check(!BarcodeEncoder.TryEncode("upca", "036000291453", out _, out _));
            });
            Test("QR Code Level M structure, BCH, and Reed-Solomon", () =>
            {
                string[] samples = ["01234567", "HELLO", "https://example.com/café", new string('A', 200)];
                foreach (var sample in samples)
                {
                    var qr = BarcodeEncoder.Encode("qr", sample);
                    int size = qr.Width;
                    Check(qr.Is2D && qr.Height == size && (size - 17) % 4 == 0 && qr.QuietZone == 4);
                    // Top-left 7x7 finder outer ring and center 3x3.
                    for (int i = 0; i < 7; i++)
                    {
                        Check(qr.Modules[i] && qr.Modules[6 * size + i]);
                        Check(qr.Modules[i * size] && qr.Modules[i * size + 6]);
                    }
                    Check(qr.Modules[2 * size + 2] && qr.Modules[3 * size + 3] && qr.Modules[4 * size + 4]);
                    // Timing row 6 and col 6.
                    for (int i = 8; i < size - 8; i++)
                        Check(qr.Modules[6 * size + i] == (i % 2 == 0) && qr.Modules[i * size + 6] == (i % 2 == 0));
                    // Dark module.
                    int ver = (size - 17) / 4;
                    Check(qr.Modules[(4 * ver + 9) * size + 8]);

                    foreach (var (data, ec) in QrCodeEncoder.EncodeBlocksForTest(sample))
                        Check(QrCodeEncoder.EvaluateSyndrome(data, ec).All(b => b == 0), $"QR RS syndrome non-zero for {sample.Length} chars");
                }

                var helloBlocks = QrCodeEncoder.EncodeBlocksForTest("HELLO");
                Check(helloBlocks[0].Data[..6].SequenceEqual(new byte[] { 0x20, 0x2B, 0x0B, 0x78, 0xCC, 0x00 }), "QR alphanumeric packing matches ISO/IEC 18004");
            });
            Test("Data Matrix ECC200 structure, placement, and Reed-Solomon", () =>
            {
                foreach (var spec in DataMatrixEncoder.SquareSymbols)
                {
                    var grid = new bool[spec.MatrixRows, spec.MatrixCols];
                    var stream = new byte[spec.DataCodewords + spec.ErrorCodewords];
                    int placed = DataMatrixEncoder.PlaceCodewords(grid, spec.MatrixRows, spec.MatrixCols, stream);
                    Check(placed == stream.Length, $"Data Matrix {spec.SymbolSize}x{spec.SymbolSize} placed {placed} of {stream.Length}");
                }

                var ab = DataMatrixEncoder.EncodeCodewordsForTest("AB");
                Check(ab.Spec.SymbolSize == 10 && ab.Data.SequenceEqual(new byte[] { 66, 67, 129 }));
                var abEc = ab.Stream[ab.Spec.DataCodewords..];
                Check(DataMatrixEncoder.EvaluateSyndrome(ab.Data, abEc).All(b => b == 0), "Data Matrix 10x10 RS syndrome zero");

                string[] payloads = ["AB", "123456", "ITEM-001", new string('X', 60), new string('M', 190)];
                foreach (var payload in payloads)
                {
                    var dm = BarcodeEncoder.Encode("datamatrix", payload);
                    int size = dm.Width;
                    Check(dm.Is2D && dm.Height == size && dm.QuietZone == 2);
                    // Outer L-finder solid left & bottom edges.
                    for (int i = 0; i < size; i++)
                    {
                        Check(dm.Modules[i * size], "Data Matrix left solid border");
                        Check(dm.Modules[(size - 1) * size + i], "Data Matrix bottom solid border");
                    }

                    var (spec, data, stream) = DataMatrixEncoder.EncodeCodewordsForTest(payload);
                    int blocks = spec.Blocks;
                    int dpb = spec.DataCodewords / blocks;
                    int epb = spec.ErrorCodewords / blocks;
                    for (int b = 0; b < blocks; b++)
                    {
                        var dBlock = Enumerable.Range(0, dpb).Select(i => data[i * blocks + b]).ToArray();
                        var eBlock = Enumerable.Range(0, epb).Select(i => stream[spec.DataCodewords + i * blocks + b]).ToArray();
                        Check(DataMatrixEncoder.EvaluateSyndrome(dBlock, eBlock).All(s => s == 0), $"Data Matrix {spec.SymbolSize} block {b} RS syndrome zero");
                    }
                }
            });
            Test("Barcode rasterization, scannability warnings, and draft roundtrip", () =>
            {
                var doc = new LabelDocument
                {
                    LengthMm = 45,
                    HeightMm = 12,
                    Objects =
                    [
                        new() { Kind = "barcode", Symbology = "qr", X = 1, Y = 1, Width = 10, Height = 10, Text = "https://example.com" },
                        new() { Kind = "barcode", Symbology = "code128", X = 13, Y = 1, Width = 30, Height = 10, Text = "ITEM-001" }
                    ]
                };
                Check(Rasterizer.ValidateBarcodes(doc).Count == 0);
                var raster = Rasterizer.Render(doc);
                Check(raster.Pixels.All(p => p is 0 or 255));
                Check(raster.Pixels.Any(p => p == 0));

                // Too-small QR warns without breaking draft saving.
                var small = doc.Clone();
                small.Objects[0].Width = 3;
                small.Objects[0].Height = 3;
                Check(Rasterizer.ValidateBarcodes(small).Count == 1);

                // Invalid EAN-13 warns but saves/loads cleanly as draft.
                var badEan = new LabelDocument
                {
                    Objects = [new() { Kind = "barcode", Symbology = "ean13", X = 2, Y = 1, Width = 36, Height = 10, Text = "123" }]
                };
                Check(Rasterizer.ValidateBarcodes(badEan).Count == 1);
                var tmp = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".labelstudio");
                try
                {
                    badEan.Save(tmp);
                    var reloaded = LabelDocument.Load(tmp);
                    Check(reloaded.Objects[0].Symbology == "ean13" && reloaded.Objects[0].Text == "123");
                    Check(Rasterizer.Render(reloaded).Pixels.All(p => p == 255));
                }
                finally
                {
                    File.Delete(tmp);
                }

                // Legacy v2 document without symbology field still loads cleanly.
                var legacyJson = """{"format":"label-studio","version":2,"model_id":"e10","length_mm":40,"height_mm":12,"density":3,"gap_mm":3,"objects":[{"kind":"text","x":2,"y":2,"width":36,"height":8,"text":"Hi","font":"Sans","font_mm":4,"align":"center"}]}""";
                var parsedOld = JsonSerializer.Deserialize<LabelDocument>(legacyJson, Catalog.Json)!;
                parsedOld.Validate();
            });
            Test("Templates store, silent height scaling, and user templates", () =>
            {
                var e10 = Catalog.Get("e10");
                var t50 = Catalog.Get("t50m_pro");
                foreach (var tpl in TemplateStore.BuiltInTemplates())
                {
                    var adapted = TemplateStore.ApplyToPrinter(tpl.Document, e10);
                    adapted.Validate();
                    Check(adapted.ModelId == "e10" && adapted.HeightMm <= e10.MaxHeightMm);
                    var r = Rasterizer.Render(adapted);
                    Check(r.Width > 0 && r.Height > 0);
                    TemplateStore.ApplyToPrinter(tpl.Document, t50).Validate();
                }

                var shipping = TemplateStore.BuiltInTemplates().First(t => t.Id == "shipping-address");
                var scaled = TemplateStore.ApplyToPrinter(shipping.Document, e10);
                Check(scaled.HeightMm == 12 && scaled.Objects.All(o => o.Y + o.Height <= 12.001));
                var qrObj = scaled.Objects.First(o => o.Kind == "barcode");
                Check(Math.Abs(qrObj.Width - qrObj.Height) < 0.01, "Square QR keeps 1:1 aspect when scaled");

                var dir = Path.Combine(Path.GetTempPath(), "ls-tpl-" + Guid.NewGuid().ToString("N"));
                try
                {
                    var savedPath = TemplateStore.SaveUserTemplate("Test Tag", scaled, dir);
                    var all = TemplateStore.LoadAll(dir);
                    Check(all.Any(t => !t.BuiltIn && t.Name == "Test Tag"));

                    var traversalBlocked = false;
                    try
                    {
                        TemplateStore.DeleteUserTemplate(Path.Combine(dir, "..", "outside.labelstudio"), dir);
                    }
                    catch (InvalidDataException)
                    {
                        traversalBlocked = true;
                    }
                    Check(traversalBlocked, "Path traversal outside templates dir is rejected");

                    TemplateStore.DeleteUserTemplate(savedPath, dir);
                    Check(!File.Exists(savedPath));
                }
                finally
                {
                    if (Directory.Exists(dir))
                        Directory.Delete(dir, true);
                }
            });
            Test("Batch CSV parsing, counter expansion, validation, PNG export, and safe printing", () =>
            {
                var csv = "\uFEFFname,code\r\n\"Alice, Jr.\",590123412345\r\n\"Bob \"\"B\"\"\",590123412346\r\nBad,123\r\n";
                var (headers, rows) = BatchCsv.Parse(csv);
                Check(headers.SequenceEqual(["name", "code"]) && rows.Count == 3);
                Check(rows[0].Values["name"] == "Alice, Jr." && rows[1].Values["name"] == "Bob \"B\"" && rows[0].Values["row"] == "1");

                var (_, tsvRows) = BatchCsv.Parse("sku\tlabel\nA1\tOne\nA2\tTwo\n");
                Check(tsvRows.Count == 2 && tsvRows[1].Values["label"] == "Two");

                var tpl = new LabelDocument
                {
                    ModelId = "e10",
                    LengthMm = 40,
                    HeightMm = 12,
                    Objects =
                    [
                        new() { Kind = "text", X = 1, Y = 0.75, Width = 38, Height = 4.5, Text = "LOT {{n:0000}}", Font = "Sans Bold", FontMm = 3.25 },
                        new() { Kind = "barcode", Symbology = "code128", X = 1, Y = 5.5, Width = 38, Height = 5.75, Text = "LOT-{{n:0000}}" }
                    ]
                };
                var counterRecords = BatchEngine.BuildCounterRecords(new(1, 2, 3, 4));
                var valid = BatchEngine.ValidateAll(tpl, counterRecords);
                Check(valid.IsValid && valid.Documents.Count == 3);
                Check(valid.Documents[2].Objects[0].Text == "LOT 0005" && valid.Documents[2].Objects[1].Text == "LOT-0005");

                // Unknown placeholder check + bad EAN row check.
                var csvTpl = new LabelDocument
                {
                    LengthMm = 45,
                    HeightMm = 12,
                    Objects =
                    [
                        new() { Kind = "text", X = 1, Y = 1, Width = 14, Height = 10, Text = "{{name}}", FontMm = 3.5 },
                        new() { Kind = "barcode", Symbology = "ean13", X = 16, Y = 1, Width = 28, Height = 10, Text = "{{code}}" }
                    ]
                };
                var csvValidation = BatchEngine.ValidateAll(csvTpl, rows);
                Check(!csvValidation.IsValid && csvValidation.Errors.Count == 1 && csvValidation.Errors[0].RowNumber == 3);

                var outDir = Path.Combine(Path.GetTempPath(), "ls-batch-" + Guid.NewGuid().ToString("N"));
                try
                {
                    var rasters = valid.Documents.Select(Rasterizer.Render).ToList();
                    var pngs = BatchEngine.ExportPngs(rasters, outDir);
                    Check(pngs.Count == 3 && pngs.All(p => File.Exists(p) && new FileInfo(p).Length > 0));
                }
                finally
                {
                    if (Directory.Exists(outDir))
                        Directory.Delete(outDir, true);
                }

                // Batch print: sequential success, mid-batch cancel, and stop-on-error without replay.
                var jobs = valid.Documents.Select(d => (d, Rasterizer.Render(d))).ToList();
                var wireOk = new FakeWire();
                var msgOk = BatchEngine.PrintBatchCore(jobs, "AA:BB:CC:DD:EE:FF", "classic", 1, 1, _ => { }, CancellationToken.None, (_, _, _, _) => wireOk);
                Check(msgOk == "Printed 3 of 3 labels." && wireOk.Calls.Count(c => c == 0x13) == 3 && wireOk.Calls.Count(c => c == 256) == 3);

                using var cts = new CancellationTokenSource();
                var wireCancel = new FakeWire();
                int uploads = 0;
                var cancelResult = BatchEngine.PrintBatchCore(jobs, "AA:BB:CC:DD:EE:FF", "classic", 1, 1, m =>
                {
                    if (m.StartsWith("Label 1 ") && m.Contains("Sending label"))
                        cts.Cancel();
                    uploads++;
                }, cts.Token, (_, _, _, _) => wireCancel);
                Check(cancelResult == "Cancelled after printing 1 of 3 labels." && wireCancel.Calls.Count(c => c == 256) == 1);

                var wireFail = new FailOnSecondWire();
                BatchPrintException? batchEx = null;
                try
                {
                    BatchEngine.PrintBatchCore(jobs, "AA:BB:CC:DD:EE:FF", "classic", 1, 1, _ => { }, CancellationToken.None, (_, _, _, _) => wireFail);
                }
                catch (BatchPrintException ex)
                {
                    batchEx = ex;
                }
                Check(batchEx != null && batchEx.Completed == 1 && batchEx.Total == 3 && wireFail.Calls.Last() == 0x14);
            });
            Test("Two-sided cable tag geometry, mirroring, auto-length, persistence, and batch", () =>
            {
                var doc = new LabelDocument
                {
                    LengthMm = 63,
                    HeightMm = 12,
                    CableFlag = true,
                    CableDiameterMm = 6,
                    CableFlagMirror = true,
                    Objects =
                    [
                        new() { Kind = "barcode", Symbology = "qr", X = 1, Y = 1, Width = 10, Height = 10, Text = "ETH-01" },
                        new() { Kind = "text", X = 12, Y = 2, Width = 9, Height = 8, Text = "A1", Font = "Sans Bold", FontMm = 4, Align = "center" }
                    ]
                };
                Check(Math.Abs(doc.CableWrapMm - Math.PI * 6) < 0.0001);
                Check(doc.FlagLengthMm > 21.5 && doc.BackFlagStartMm > doc.FlagLengthMm + 18);

                var raster = Rasterizer.Render(doc);
                int d = (int)doc.Profile.DotsPerMm;
                int flagDots = (int)Math.Floor(doc.FlagLengthMm * d);
                int backOffsetDots = raster.Width - flagDots;
                int centerX = raster.Width / 2;
                int lineW = Math.Max(1, (int)Math.Round(0.25 * d));
                int lineX0 = centerX - lineW / 2;
                bool leftHasInk = false;
                bool centerHasInk = false;
                for (int y = 0; y < raster.Height; y++)
                {
                    for (int x = flagDots; x < backOffsetDots; x++)
                    {
                        byte px = raster.Pixels[y * raster.Width + x];
                        if (x >= lineX0 && x < lineX0 + lineW)
                        {
                            if (px == 0)
                                centerHasInk = true;
                        }
                        else
                        {
                            Check(px == 255, $"Cable wrap band outside center line must be blank at ({x},{y})");
                        }
                    }
                    for (int x = 0; x < flagDots; x++)
                    {
                        byte left = raster.Pixels[y * raster.Width + x];
                        byte right = raster.Pixels[y * raster.Width + backOffsetDots + x];
                        if (left == 0)
                            leftHasInk = true;
                        Check(left == right, $"Mirrored back flag differs from front at ({x},{y}): {left} vs {right}");
                    }
                }
                Check(leftHasInk, "Cable flag front renders visible ink");
                Check(centerHasInk, "Cable center aim line renders dashed ink at wrap midpoint");

                doc.CableFlagCenterLine = false;
                var noLineRaster = Rasterizer.Render(doc);
                for (int y = 0; y < noLineRaster.Height; y++)
                    for (int x = flagDots; x < backOffsetDots; x++)
                        Check(noLineRaster.Pixels[y * noLineRaster.Width + x] == 255, $"Wrap band must be completely blank when center line is off at ({x},{y})");
                doc.CableFlagCenterLine = true;

                // AutoLength expands both flag tabs symmetrically while preserving wrap circumference.
                var autoFlag = new LabelDocument
                {
                    LengthMm = 50,
                    HeightMm = 12,
                    AutoLength = true,
                    CableFlag = true,
                    CableDiameterMm = 6,
                    CableFlagMirror = true,
                    Objects = [new() { Kind = "text", X = 1, Y = 1, Width = 10, Height = 10, Text = "SERVER-RACK-04-PORT-12", Font = "Sans Bold", FontMm = 4 }]
                };
                autoFlag.ApplyAutoLength();
                Check(autoFlag.FlagLengthMm > 20 && Math.Abs(autoFlag.LengthMm - (2 * autoFlag.FlagLengthMm + autoFlag.CableWrapMm)) < 0.01);

                // Roundtrip persistence + legacy default check.
                var tmp = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".labelstudio");
                try
                {
                    doc.CableFlagCenterLine = false;
                    doc.Save(tmp);
                    var loaded = LabelDocument.Load(tmp);
                    Check(loaded.CableFlag && loaded.CableDiameterMm == 6 && loaded.CableFlagMirror && !loaded.CableFlagCenterLine);
                }
                finally
                {
                    File.Delete(tmp);
                }

                // Batch expansion on cable-flag template.
                var cableTpl = TemplateStore.BuiltInTemplates().First(t => t.Id == "cable-flag");
                var batch = BatchEngine.ValidateAll(cableTpl.Document, BatchEngine.BuildCounterRecords(new(1, 1, 2, 2)));
                Check(batch.IsValid && batch.Documents.Count == 2 && batch.Documents[1].Objects[1].Text == "ETH-02");
            });
            Test("Catalog integrity and Phomemo identification", () =>
            {
                string[] validEngines = ["e10", "e16", "g7", "g15", "modern", "t50-old", "phomemo-d", "phomemo-m", "cups"];
                var ids = new HashSet<string>(StringComparer.Ordinal);
                foreach (var m in Catalog.Models)
                {
                    Check(!string.IsNullOrWhiteSpace(m.Id) && ids.Add(m.Id), "Duplicate or empty model ID: " + m.Id);
                    Check(validEngines.Contains(m.Engine), "Invalid engine: " + m.Id + " -> " + m.Engine);
                    Check(m.HeadDots > 0 && m.DotsPerMm > 0 && m.DensityMax >= 1, "Invalid profile metrics: " + m.Id);
                }

                (string Input, string ExpectedId)[] cases =
                [
                    ("Q018A12345", "phomemo_d30"),
                    ("Q036B999", "phomemo_d30s"),
                    ("Q049X1", "phomemo_d30pro"),
                    ("Q082001", "phomemo_q30"),
                    ("Q037123", "phomemo_p12"),
                    ("Q113999", "phomemo_p12pro"),
                    ("M0021234", "phomemo_m110"),
                    ("Q0025678", "phomemo_m110"),
                    ("Q0090001", "phomemo_m120"),
                    ("Q0541111", "phomemo_m220"),
                    ("Q2189999", "phomemo_m221"),
                    ("Phomemo M110", "phomemo_m110"),
                    ("Phomemo D30", "phomemo_d30"),
                    ("Phomemo P50", "phomemo_p50"),
                    ("D30S", "phomemo_d30s"),
                    ("T0081E2309097700", "e10"),
                ];
                foreach (var (input, expectedId) in cases)
                    Check(Catalog.Identify(input)?.Id == expectedId, $"Identify({input}) expected {expectedId}, got {Catalog.Identify(input)?.Id ?? "null"}");
            });
            Test("All Phomemo direct profiles preserve every ink dot, MSB order, centering, and 255-line chunking", () =>
            {
                foreach (var model in Catalog.Models.Where(m => m.IsPhomemo))
                {
                    var w = 600;
                    var h = model.HeadDots;
                    var pixels = Enumerable.Repeat((byte)255, w * h).ToArray();
                    for (var x = 0; x < w; x++)
                    {
                        pixels[(x % h) * w + x] = 0;
                        pixels[(h - 1 - (x % 3)) * w + x] = 0;
                    }

                    var blocks = PhomemoProtocol.EncodeRasterBlocks(new(w, h, pixels), model);
                    Check(blocks.Count == 3, $"{model.Id} expected 3 blocks, got {blocks.Count}");
                    var bpl = (h + 7) / 8;
                    var reconstructed = Enumerable.Repeat((byte)255, w * h).ToArray();
                    var lineOffset = 0;
                    foreach (var block in blocks)
                    {
                        Check(block[0] == 0x1d && block[1] == 0x76 && block[2] == 0x30 && block[3] == 0x00, model.Id + " GS v 0 header");
                        int blockBpl = BinaryPrimitives.ReadUInt16LittleEndian(block.AsSpan(4));
                        int blockLines = BinaryPrimitives.ReadUInt16LittleEndian(block.AsSpan(6));
                        Check(blockBpl == bpl && blockLines is > 0 and <= 255, model.Id + " block dimensions");
                        Check(block.Length == 8 + blockBpl * blockLines, model.Id + " block length");
                        for (var lx = 0; lx < blockLines; lx++)
                        {
                            var x = w - 1 - (lineOffset + lx);
                            for (var y = 0; y < h; y++)
                                if ((block[8 + lx * blockBpl + y / 8] & (0x80 >> (y % 8))) != 0)
                                    reconstructed[y * w + x] = 0;
                        }
                        lineOffset += blockLines;
                    }

                    Check(lineOffset == w, model.Id + " total lines");
                    Check(pixels.SequenceEqual(reconstructed), model.Id + " MSB raster roundtrip");
                }

                // Vertical centering & 90 deg CCW rotation: 32-dot tall label on 96-dot head
                // places (x=0, y=0) at last scanline (w-1)*12+4 and (x=15, y=0) at scanline 0 byte 4, MSB 0x80.
                var shortPixels = Enumerable.Repeat((byte)255, 16 * 32).ToArray();
                shortPixels[0] = 0;
                shortPixels[15] = 0;
                var packed = PhomemoProtocol.PackLines(new(16, 32, shortPixels), 96);
                Check(packed[4] == 0x80 && packed.Take(4).All(v => v == 0), "Phomemo right edge maps to first scanline MSB");
                Check(packed[15 * 12 + 4] == 0x80 && packed.Skip(15 * 12).Take(4).All(v => v == 0), "Phomemo left edge maps to last scanline MSB");
            });
            Test("Phomemo M-series and D-series golden headers and footers", () =>
            {
                static string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();
                Check(Hex(PhomemoProtocol.BuildHeader(Catalog.Get("phomemo_m110"), 5, true)) == "1b4e0d051b4e04051f110a");
                Check(Hex(PhomemoProtocol.BuildFooter(Catalog.Get("phomemo_m110"))) == "1ff005001ff00300");
                Check(Hex(PhomemoProtocol.BuildHeader(Catalog.Get("phomemo_m220"), 8, false)) == "1b4e0d051b4e04081f110b");
                Check(Hex(PhomemoProtocol.BuildFooter(Catalog.Get("phomemo_m220"))) == "1ff005001ff00300");
                Check(Hex(PhomemoProtocol.BuildHeader(Catalog.Get("phomemo_d30"), 4, true)) == "1b401f1102041f1137901f110a1f112400");
                Check(Hex(PhomemoProtocol.BuildFooter(Catalog.Get("phomemo_d30"))) == "1b6417");
                Check(Hex(PhomemoProtocol.BuildFooter(Catalog.Get("phomemo_p12"))) == "1b6402");
                Check(Hex(PhomemoProtocol.BuildFooter(Catalog.Get("phomemo_p3200"))) == "1b640c1f113c");
                Check(Hex(PhomemoProtocol.BuildFooter(Catalog.Get("phomemo_p780bt"))) == "1f113c");
            });
            Test("Phomemo status reply parsing", () =>
            {
                var ready = PhomemoProtocol.ParseStatus([0x1a, 0x05, 0x98, 0x1a, 0x06, 0x89, 0x1a, 0x03, 0xa8, 0x1a, 0x04, 85]);
                Check(ready.Errors.Length == 0 && ready.ToString() == "Printer ready (battery 85%).", "Ready status: " + ready);

                var bad = PhomemoProtocol.ParseStatus([0x00, 0xff, 0x1a, 0x05, 0x99, 0x02, 0x1a, 0x06, 0x88, 0x1a, 0x03, 0xa9, 0x1a, 0x04, 0x05]);
                Check(bad.Errors.Length == 4, "Expected 4 errors, got " + string.Join(", ", bad.Errors));
                Check(bad.Errors.Contains("Printer cover is open"));
                Check(bad.Errors.Contains("Label roll is empty"));
                Check(bad.Errors.Contains("Printhead is too hot"));
                Check(bad.Errors.Contains("Battery is low"));
            });
            Test("Phomemo print session, error rejection, multi-copy, and batch printing", () =>
            {
                var model = Catalog.Get("phomemo_d30");
                var doc = new LabelDocument { ModelId = model.Id, LengthMm = 40, HeightMm = 12 };
                var raster = Rasterizer.Render(doc);

                using (var okTransport = new FakeRawTransport([0x1a, 0x05, 0x98, 0x1a, 0x06, 0x89, 0x1a, 0x03, 0xa8, 0x1a, 0x04, 90]))
                using (var okWire = new PhomemoWire(okTransport))
                {
                    Protocol.Print(okWire, model, raster, 3, 2, false, 3, _ => { });
                    Check(okTransport.Writes.Count == 6, "Expected 4 status queries + 2 copy payloads, got " + okTransport.Writes.Count);
                    Check(okTransport.Writes[0].SequenceEqual(PhomemoProtocol.QueryCover));
                    Check(okTransport.Writes[1].SequenceEqual(PhomemoProtocol.QueryPaper));
                    Check(okTransport.Writes[2].SequenceEqual(PhomemoProtocol.QueryOverheat));
                    Check(okTransport.Writes[3].SequenceEqual(PhomemoProtocol.QueryBattery));
                    Check(okTransport.Writes[4].StartsWith(PhomemoProtocol.BuildHeader(model, 3, false)));
                    Check(okTransport.Writes[5].StartsWith(PhomemoProtocol.BuildHeader(model, 3, false)));
                }

                using (var coverOpen = new FakeRawTransport([0x1a, 0x05, 0x99]))
                using (var coverWire = new PhomemoWire(coverOpen))
                {
                    bool threw = false;
                    try { Protocol.Print(coverWire, model, raster, 3, 1, false, 3, _ => { }); }
                    catch (IOException) { threw = true; }
                    Check(threw && coverOpen.Writes.Count == 4, "Pre-print cover open must stop before writing raster data");
                }

                using (var midError = new FakeRawTransport([0x1a, 0x05, 0x98], postJobReply: [0x1a, 0x06, 0x88]))
                using (var midWire = new PhomemoWire(midError))
                {
                    bool threw = false;
                    try { Protocol.Print(midWire, model, raster, 3, 3, false, 3, _ => { }); }
                    catch (IOException) { threw = true; }
                    Check(threw && midError.Writes.Count == 5, "Mid-job paper out must abort after first copy without sending copies 2-3");
                }

                var jobs = Enumerable.Range(0, 3).Select(_ => (doc, raster)).ToList();
                using (var batchTransport = new FakeRawTransport([0x1a, 0x05, 0x98]))
                using (var batchWire = new PhomemoWire(batchTransport))
                {
                    var result = BatchEngine.PrintBatchCore(jobs, "AA:BB:CC:DD:EE:FF", "classic", 1, 1, _ => { }, CancellationToken.None, (_, _, _, _) => batchWire);
                    Check(result == "Printed 3 of 3 labels." && batchTransport.Writes.Count(w => w.Length > 10) == 3);
                }
            });
            Console.WriteLine($"{passed} checks passed; {Catalog.Models.Count(m => m.Engine != "cups")} direct profiles verified. No hardware jobs sent.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    sealed class FakeWire : IWire
    {
        public List<int> Calls { get; } = [];

        public bool Fail, Busy, Printing;
        public byte[] Send(byte code, int param = 0, int count = 0)
        {
            Calls.Add(code);
            if (code == 0x13)
                Printing = true;
            if (code == 0x14)
                Printing = false;
            return [];
        }

        public PrinterStatus Status() => new(false, Busy, Printing, 0, []);
        public void Upload(byte[] stream, int speed, bool modern)
        {
            Calls.Add(256);
            if (Fail)
                throw new IOException("Lost connection");
            Printing = false;
        }

        public void Dispose()
        {
        }
    }

    sealed class FakeRawTransport(byte[] statusReply, byte[]? postJobReply = null) : IRawTransport
    {
        public List<byte[]> Writes { get; } = [];
        byte[]? pendingReply;
        bool jobSent;

        public void Write(byte[] data)
        {
            Writes.Add(data);
            if (data.Length > 10 && !jobSent)
            {
                jobSent = true;
                pendingReply = postJobReply;
            }
            else if (data.SequenceEqual(PhomemoProtocol.QueryCover))
            {
                pendingReply = statusReply;
            }
        }

        public byte[] Read(int timeoutMs)
        {
            var reply = pendingReply;
            pendingReply = null;
            return reply ?? [];
        }

        public void Drain(int timeoutMs = 40) => pendingReply = null;
        public void Dispose() { }
    }

    sealed class FailOnSecondWire : IWire
    {
        public List<int> Calls { get; } = [];
        public bool Printing;
        int uploadCount;

        public byte[] Send(byte code, int param = 0, int count = 0)
        {
            Calls.Add(code);
            if (code == 0x13)
                Printing = true;
            if (code == 0x14)
                Printing = false;
            return [];
        }

        public PrinterStatus Status() => new(false, false, Printing, 0, []);

        public void Upload(byte[] stream, int speed, bool modern)
        {
            Calls.Add(256);
            uploadCount++;
            if (uploadCount == 2)
                throw new IOException("Dropped on second label");
            Printing = false;
        }

        public void Dispose()
        {
        }
    }
}
