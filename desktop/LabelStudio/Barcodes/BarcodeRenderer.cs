using SkiaSharp;

namespace LabelStudio;

public readonly record struct BarcodeIssue(int ObjectIndex, LabelObject Object, string Message);

public readonly record struct BarcodeLayoutInfo(BarcodeMatrix Matrix, int ModuleDots, int BarHeightDots, int HriHeightDots, string Summary);

public static class BarcodeRenderer
{
    public static bool TryLayout(LabelObject o, double dotsPerMm, out BarcodeLayoutInfo info, out string? error)
    {
        info = default;
        if (!BarcodeEncoder.TryEncode(o.Symbology, o.Text, out var matrix, out var encError))
        {
            error = BatchEngine.ContainsPlaceholders(o.Text)
                ? encError + " (contains batch placeholder — use Batch… to expand)"
                : encError;
            return false;
        }

        int boxW = (int)Math.Floor(o.Width * dotsPerMm);
        int boxH = (int)Math.Floor(o.Height * dotsPerMm);

        if (matrix.Is2D)
        {
            int totalW = matrix.Width + 2 * matrix.QuietZone;
            int totalH = matrix.Height + 2 * matrix.QuietZone;
            int moduleDots = Math.Min(boxW / totalW, boxH / totalH);
            if (moduleDots < 1)
            {
                error = "Code box is too small to fit 1 printer dot per module. Enlarge the box or shorten the value.";
                return false;
            }

            info = new BarcodeLayoutInfo(
                matrix,
                moduleDots,
                matrix.Height * moduleDots,
                0,
                $"{matrix.Width}×{matrix.Height} · {moduleDots} dot(s)/module · quiet zone included");
            error = null;
            return true;
        }
        else
        {
            int totalW = matrix.Width + 2 * matrix.QuietZone;
            int moduleDots = boxW / totalW;
            if (moduleDots < 1)
            {
                error = "Barcode box is too narrow to fit 1 printer dot per bar. Widen the box or shorten the value.";
                return false;
            }

            if (boxH < 12)
            {
                error = "Barcode box is too short to scan. Increase the height.";
                return false;
            }

            int hriH = 0;
            int barH = boxH;
            if (boxH >= 24)
            {
                hriH = Math.Clamp((int)Math.Round(boxH * 0.28), 10, 22);
                barH = boxH - hriH - 2;
            }

            string summary = !string.Equals(o.Text.Trim(), matrix.DisplayText, StringComparison.Ordinal)
                ? $"Encoded: {matrix.DisplayText} (check digit added) · {moduleDots} dot(s)/module"
                : $"{moduleDots} dot(s)/module · quiet zone included";
            info = new BarcodeLayoutInfo(matrix, moduleDots, barH, hriH, summary);
            error = null;
            return true;
        }
    }

    public static List<BarcodeIssue> ValidateDocument(LabelDocument doc)
    {
        var issues = new List<BarcodeIssue>();
        double dotsPerMm = doc.Profile.DotsPerMm;
        for (int i = 0; i < doc.Objects.Count; i++)
        {
            var o = doc.Objects[i];
            if (!o.Visible || o.Kind != "barcode")
                continue;
            if (!TryLayout(o, dotsPerMm, out _, out var error))
                issues.Add(new BarcodeIssue(i, o, error ?? "Invalid barcode."));
        }

        return issues;
    }

    public static void Draw(SKCanvas canvas, LabelObject o, double dotsPerMm, SKRect bounds)
    {
        if (!TryLayout(o, dotsPerMm, out var info, out _))
            return;

        using var bg = new SKPaint
        {
            Color = SKColors.White,
            Style = SKPaintStyle.Fill,
            IsAntialias = false
        };
        canvas.DrawRect(bounds, bg);

        using var ink = new SKPaint
        {
            Color = SKColors.Black,
            Style = SKPaintStyle.Fill,
            IsAntialias = false
        };

        var matrix = info.Matrix;
        int m = info.ModuleDots;
        int boxX = (int)Math.Round(bounds.Left);
        int boxY = (int)Math.Round(bounds.Top);
        int boxW = Math.Max(1, (int)Math.Floor(bounds.Width));
        int boxH = Math.Max(1, (int)Math.Floor(bounds.Height));

        int codeW = matrix.Width * m;
        int x0 = boxX + (boxW - codeW) / 2;

        if (matrix.Is2D)
        {
            int codeH = matrix.Height * m;
            int y0 = boxY + (boxH - codeH) / 2;
            for (int y = 0; y < matrix.Height; y++)
            {
                int rowBase = y * matrix.Width;
                int x = 0;
                while (x < matrix.Width)
                {
                    if (!matrix.Modules[rowBase + x])
                    {
                        x++;
                        continue;
                    }

                    int run = 1;
                    while (x + run < matrix.Width && matrix.Modules[rowBase + x + run])
                        run++;
                    canvas.DrawRect(SKRect.Create(x0 + x * m, y0 + y * m, run * m, m), ink);
                    x += run;
                }
            }
        }
        else
        {
            int totalH = info.HriHeightDots > 0 ? info.BarHeightDots + 2 + info.HriHeightDots : info.BarHeightDots;
            int y0 = boxY + (boxH - totalH) / 2;
            int x = 0;
            while (x < matrix.Width)
            {
                if (!matrix.Modules[x])
                {
                    x++;
                    continue;
                }

                int run = 1;
                while (x + run < matrix.Width && matrix.Modules[x + run])
                    run++;
                canvas.DrawRect(SKRect.Create(x0 + x * m, y0, run * m, info.BarHeightDots), ink);
                x += run;
            }

            if (info.HriHeightDots > 0)
            {
                var hriRect = SKRect.Create(boxX, y0 + info.BarHeightDots + 2, boxW, info.HriHeightDots);
                TextGeometry.Draw(canvas, matrix.DisplayText, "Sans", Math.Max(6, info.HriHeightDots * 0.85), "center", hriRect);
            }
        }
    }
}
