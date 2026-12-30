using System.Text.Json;

namespace LabelStudio;

public sealed record LabelTemplate(
    string Id,
    string Name,
    string Category,
    string Description,
    bool BuiltIn,
    string? FilePath,
    LabelDocument Document);

public static class TemplateStore
{
    public static IReadOnlyList<LabelTemplate> BuiltInTemplates() =>
    [
        new(
            "cable-tag",
            "Cable tag",
            "Built-in",
            "12 × 40 mm · bordered patch-cable label",
            true,
            null,
            new LabelDocument
            {
                LengthMm = 40,
                HeightMm = 12,
                Objects =
                [
                    new() { Kind = "border", X = 0.5, Y = 0.5, Width = 39, Height = 11, StrokeMm = 0.25 },
                    new() { Kind = "text", X = 2, Y = 1.25, Width = 36, Height = 5.5, Text = "ETH-01", Font = "Sans Bold", FontMm = 4.5, Align = "center" },
                    new() { Kind = "text", X = 2, Y = 6.75, Width = 36, Height = 4, Text = "PATCH A", Font = "Sans", FontMm = 2.75, Align = "center" }
                ]
            }),
        new(
            "cable-flag",
            "Two-sided cable flag",
            "Built-in",
            "12 × 63 mm · front/back flag tabs wrapping a Ø 6 mm cable",
            true,
            null,
            new LabelDocument
            {
                LengthMm = 63,
                HeightMm = 12,
                CableFlag = true,
                CableDiameterMm = 6,
                CableFlagMirror = true,
                Objects =
                [
                    new() { Kind = "border", X = 0.5, Y = 0.5, Width = 21, Height = 11, StrokeMm = 0.25 },
                    new() { Kind = "text", X = 1.5, Y = 1.25, Width = 19, Height = 5.5, Text = "ETH-{{n:00}}", Font = "Sans Bold", FontMm = 4, Align = "center" },
                    new() { Kind = "text", X = 1.5, Y = 6.75, Width = 19, Height = 4, Text = "PATCH A", Font = "Sans", FontMm = 2.5, Align = "center" }
                ]
            }),
        new(
            "asset-qr",
            "Asset / QR tag",
            "Built-in",
            "12 × 45 mm · QR code + serial placeholder {{n:000}}",
            true,
            null,
            new LabelDocument
            {
                LengthMm = 45,
                HeightMm = 12,
                Objects =
                [
                    new() { Kind = "barcode", Symbology = "qr", X = 1, Y = 0.75, Width = 10.5, Height = 10.5, Text = "https://assets.example/A-{{n:000}}" },
                    new() { Kind = "text", X = 13, Y = 1.5, Width = 30, Height = 5, Text = "ASSET #{{n:000}}", Font = "Sans Bold", FontMm = 3.5, Align = "left" },
                    new() { Kind = "text", X = 13, Y = 6.75, Width = 30, Height = 3.75, Text = "IT DEPT", Font = "Sans", FontMm = 2.75, Align = "left" }
                ]
            }),
        new(
            "barcode-tag",
            "Barcode tag",
            "Built-in",
            "15 × 45 mm · Code 128 barcode + item title",
            true,
            null,
            new LabelDocument
            {
                ModelId = "t50m_pro",
                LengthMm = 45,
                HeightMm = 15,
                Objects =
                [
                    new() { Kind = "text", X = 2, Y = 1, Width = 41, Height = 4.5, Text = "ITEM {{n:000}}", Font = "Sans Bold", FontMm = 3.25, Align = "center" },
                    new() { Kind = "barcode", Symbology = "code128", X = 2, Y = 6, Width = 41, Height = 8, Text = "ITEM-{{n:000}}" }
                ]
            }),
        new(
            "bin-jar",
            "Bin / jar label",
            "Built-in",
            "12 × 50 mm · clean two-line storage label",
            true,
            null,
            new LabelDocument
            {
                LengthMm = 50,
                HeightMm = 12,
                Objects =
                [
                    new() { Kind = "border", X = 0.5, Y = 0.5, Width = 49, Height = 11, StrokeMm = 0.25 },
                    new() { Kind = "text", X = 2.5, Y = 1.25, Width = 45, Height = 5.5, Text = "Green Tea", Font = "Sans Bold", FontMm = 4.25, Align = "center" },
                    new() { Kind = "text", X = 2.5, Y = 6.75, Width = 45, Height = 4, Text = "Batch 01", Font = "Sans", FontMm = 2.75, Align = "center" }
                ]
            }),
        new(
            "shipping-address",
            "Shipping / address",
            "Built-in",
            "30 × 50 mm · die-cut recipient + QR tracking",
            true,
            null,
            new LabelDocument
            {
                ModelId = "t50m_pro",
                LengthMm = 50,
                HeightMm = 30,
                DieCut = true,
                Objects =
                [
                    new() { Kind = "border", X = 0.75, Y = 0.75, Width = 48.5, Height = 28.5, StrokeMm = 0.35 },
                    new() { Kind = "text", X = 2.5, Y = 2.25, Width = 30, Height = 7, Text = "TO: {{name}}", Font = "Sans Bold", FontMm = 4, Align = "left" },
                    new() { Kind = "text", X = 2.5, Y = 10, Width = 30, Height = 17, Text = "{{address}}", Font = "Sans", FontMm = 3, Align = "left" },
                    new() { Kind = "barcode", Symbology = "qr", X = 34, Y = 8, Width = 13.5, Height = 13.5, Text = "{{tracking}}" }
                ]
            }),
        new(
            "datamatrix-micro",
            "Data Matrix tag",
            "Built-in",
            "12 × 30 mm · compact ECC200 serial tag",
            true,
            null,
            new LabelDocument
            {
                LengthMm = 30,
                HeightMm = 12,
                Objects =
                [
                    new() { Kind = "barcode", Symbology = "datamatrix", X = 1, Y = 1, Width = 10, Height = 10, Text = "SN-{{n:0000}}" },
                    new() { Kind = "text", X = 12.5, Y = 2.5, Width = 16.5, Height = 7, Text = "SN-{{n:0000}}", Font = "Sans Bold", FontMm = 3, Align = "left" }
                ]
            })
    ];

    public static List<LabelTemplate> LoadAll(string? userDirectory = null)
    {
        var list = new List<LabelTemplate>();
        var dir = Path.GetFullPath(userDirectory ?? AppPaths.TemplatesDirectory);
        if (Directory.Exists(dir))
        {
            foreach (var file in Directory.GetFiles(dir, "*.labelstudio").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var doc = LabelDocument.Load(file);
                    var name = Path.GetFileNameWithoutExtension(file);
                    list.Add(new(
                        "user:" + name,
                        name,
                        "My templates",
                        $"{doc.HeightMm:0.#} × {doc.LengthMm:0.#} mm · saved template",
                        false,
                        file,
                        doc));
                }
                catch
                {
                    // Skip unreadable or invalid user templates cleanly.
                }
            }
        }

        list.AddRange(BuiltInTemplates());
        return list;
    }

    public static string SaveUserTemplate(string name, LabelDocument document, string? userDirectory = null)
    {
        var trimmed = SanitizeFileName(name);
        if (trimmed.Length == 0)
            throw new InvalidDataException("Enter a template name.");

        var dir = Path.GetFullPath(userDirectory ?? AppPaths.TemplatesDirectory);
        Directory.CreateDirectory(dir);
        var fullPath = Path.GetFullPath(Path.Combine(dir, trimmed + ".labelstudio"));
        EnsureInsideDirectory(fullPath, dir);

        var copy = document.Clone();
        copy.Save(fullPath);
        return fullPath;
    }

    public static void DeleteUserTemplate(string filePath, string? userDirectory = null)
    {
        var dir = Path.GetFullPath(userDirectory ?? AppPaths.TemplatesDirectory);
        var fullPath = Path.GetFullPath(filePath);
        EnsureInsideDirectory(fullPath, dir);
        if (!fullPath.EndsWith(".labelstudio", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Invalid template path.");
        if (File.Exists(fullPath))
            File.Delete(fullPath);
    }

    public static LabelDocument ApplyToPrinter(LabelDocument templateDoc, PrinterProfile activeProfile)
    {
        var clone = JsonSerializer.Deserialize<LabelDocument>(JsonSerializer.Serialize(templateDoc, Catalog.Json), Catalog.Json)!;
        clone.ModelId = activeProfile.Id;
        clone.Density = Math.Clamp(clone.Density, 1, activeProfile.DensityMax);

        if (clone.HeightMm > activeProfile.MaxHeightMm)
        {
            double sy = activeProfile.MaxHeightMm / clone.HeightMm;
            clone.HeightMm = activeProfile.MaxHeightMm;
            foreach (var o in clone.Objects)
            {
                double origW = o.Width;
                double origH = o.Height;
                o.Y *= sy;
                o.Height = Math.Max(0.25, origH * sy);
                if (o.Kind == "text")
                    o.FontMm = Math.Clamp(Math.Round(o.FontMm * sy * 4) / 4, 0.25, 100);
                else if (o.Kind == "barcode" && BarcodeSymbologies.Get(o.Symbology).Is2D && Math.Abs(origW - origH) < 0.5)
                    o.Width = Math.Min(o.Width, o.Height);

                o.Width = Math.Clamp(o.Width, 0.25, clone.EditableLengthMm);
                o.Height = Math.Clamp(o.Height, 0.25, clone.HeightMm);
                o.X = Math.Clamp(o.X, 0, clone.EditableLengthMm - o.Width);
                o.Y = Math.Clamp(o.Y, 0, clone.HeightMm - o.Height);
            }
        }

        clone.ApplyAutoLength();
        clone.Validate();
        return clone;
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Trim().Select(ch => invalid.Contains(ch) || ch is '/' or '\\' ? '-' : ch).ToArray()).Trim('.', ' ');
        return cleaned;
    }

    private static void EnsureInsideDirectory(string fullPath, string rootDir)
    {
        var prefix = rootDir.EndsWith(Path.DirectorySeparatorChar) ? rootDir : rootDir + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(prefix, StringComparison.Ordinal))
            throw new InvalidDataException("Template path must remain inside the templates directory.");
    }
}
