using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace LabelStudio;

public sealed record BatchCounterConfig(long Start = 1, long Step = 1, int Count = 10, int PadWidth = 3);

public sealed record BatchRecord(int Index, IReadOnlyDictionary<string, string> Values, long? CounterValue);

public sealed record BatchRowError(int RowNumber, string Message);

public sealed record BatchValidationResult(IReadOnlyList<LabelDocument> Documents, IReadOnlyList<BatchRowError> Errors)
{
    public bool IsValid => Errors.Count == 0 && Documents.Count > 0;
}

public sealed class BatchPrintException(int completed, int total, string message, Exception inner)
    : IOException(message, inner)
{
    public int Completed { get; } = completed;
    public int Total { get; } = total;
}

public static class BatchCsv
{
    public const int MaxRows = 5000;

    public static (IReadOnlyList<string> Headers, IReadOnlyList<BatchRecord> Records) Parse(string content, bool preferTab = false)
    {
        if (content.Length > 0 && content[0] == '\uFEFF')
            content = content[1..];

        char delimiter = preferTab ? '\t' : DetectDelimiter(content);
        var rows = ParseRows(content, delimiter);
        if (rows.Count == 0)
            throw new InvalidDataException("CSV/TSV file is empty.");

        var rawHeaders = rows[0];
        if (rawHeaders.Count == 0 || rawHeaders.All(string.IsNullOrWhiteSpace))
            throw new InvalidDataException("CSV/TSV header row is empty.");

        var headers = new List<string>(rawHeaders.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var h in rawHeaders)
        {
            var name = h.Trim();
            if (name.Length == 0)
                throw new InvalidDataException("CSV/TSV header columns cannot be blank.");
            if (!seen.Add(name))
                throw new InvalidDataException($"Duplicate CSV/TSV column name: \"{name}\".");
            headers.Add(name);
        }

        if (rows.Count < 2)
            throw new InvalidDataException("CSV/TSV file must include at least one data row.");
        if (rows.Count - 1 > MaxRows)
            throw new InvalidDataException($"CSV/TSV file has too many rows (maximum {MaxRows}).");

        bool hasRowColumn = seen.Contains("row");
        var records = new List<BatchRecord>(rows.Count - 1);
        for (int r = 1; r < rows.Count; r++)
        {
            var cells = rows[r];
            if (cells.Count > headers.Count)
                throw new InvalidDataException($"Row {r} has more columns ({cells.Count}) than the header ({headers.Count}).");

            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int c = 0; c < headers.Count; c++)
                dict[headers[c]] = c < cells.Count ? cells[c] : "";
            if (!hasRowColumn)
                dict["row"] = r.ToString(CultureInfo.InvariantCulture);

            records.Add(new BatchRecord(r - 1, dict, null));
        }

        return (headers, records);
    }

    private static char DetectDelimiter(string content)
    {
        bool inQuotes = false;
        int commas = 0;
        int tabs = 0;
        for (int i = 0; i < content.Length; i++)
        {
            char ch = content[i];
            if (ch == '"')
            {
                if (inQuotes && i + 1 < content.Length && content[i + 1] == '"')
                {
                    i++;
                    continue;
                }

                inQuotes = !inQuotes;
            }
            else if (!inQuotes)
            {
                if (ch is '\r' or '\n')
                    break;
                if (ch == ',')
                    commas++;
                else if (ch == '\t')
                    tabs++;
            }
        }

        return tabs > commas ? '\t' : ',';
    }

    private static List<List<string>> ParseRows(string content, char delimiter)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        bool inQuotes = false;
        bool fieldHasContent = false;

        void EndField()
        {
            row.Add(field.ToString());
            field.Clear();
            fieldHasContent = false;
        }

        void EndRow()
        {
            EndField();
            if (row.Count > 1 || row[0].Length > 0)
                rows.Add(row);
            row = [];
        }

        for (int i = 0; i < content.Length; i++)
        {
            char ch = content[i];
            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < content.Length && content[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    field.Append(ch);
                }

                continue;
            }

            if (ch == '"' && !fieldHasContent && field.Length == 0)
            {
                inQuotes = true;
                fieldHasContent = true;
            }
            else if (ch == delimiter)
            {
                EndField();
            }
            else if (ch == '\r')
            {
                if (i + 1 < content.Length && content[i + 1] == '\n')
                    i++;
                EndRow();
            }
            else if (ch == '\n')
            {
                EndRow();
            }
            else
            {
                field.Append(ch);
                fieldHasContent = true;
            }
        }

        if (inQuotes)
            throw new InvalidDataException("CSV/TSV file contains an unterminated quoted field.");

        if (field.Length > 0 || row.Count > 0)
            EndRow();

        return rows;
    }
}

public static partial class BatchEngine
{
    [GeneratedRegex(@"\{\{([^{}:]+?)(?::([^{}]+))?\}\}", RegexOptions.Compiled)]
    private static partial Regex PlaceholderRegex();

    public static bool ContainsPlaceholders(string? text) => !string.IsNullOrEmpty(text) && PlaceholderRegex().IsMatch(text);

    public static IReadOnlyList<string> FindPlaceholders(LabelDocument doc)
    {
        var fields = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var o in doc.Objects)
        {
            if (!o.Visible || o.Kind is not ("text" or "barcode"))
                continue;
            foreach (Match m in PlaceholderRegex().Matches(o.Text))
            {
                var key = m.Groups[1].Value.Trim();
                if (seen.Add(key))
                    fields.Add(key);
            }
        }

        return fields;
    }

    public static IReadOnlyList<BatchRecord> BuildCounterRecords(BatchCounterConfig config)
    {
        if (config.Count is < 1 or > BatchCsv.MaxRows)
            throw new InvalidDataException($"Count must be between 1 and {BatchCsv.MaxRows}.");
        if (config.Step < 1)
            throw new InvalidDataException("Step must be at least 1.");
        if (config.PadWidth is < 0 or > 12)
            throw new InvalidDataException("Zero-padding must be between 0 and 12.");

        var records = new List<BatchRecord>(config.Count);
        string fmt = config.PadWidth > 0 ? "D" + config.PadWidth : "";
        for (int i = 0; i < config.Count; i++)
        {
            long num = checked(config.Start + i * config.Step);
            string formatted = config.PadWidth > 0
                ? num.ToString(fmt, CultureInfo.InvariantCulture)
                : num.ToString(CultureInfo.InvariantCulture);

            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["n"] = formatted,
                ["row"] = (i + 1).ToString(CultureInfo.InvariantCulture)
            };
            records.Add(new BatchRecord(i, values, num));
        }

        return records;
    }

    public static string ExpandString(string input, BatchRecord record, out List<string> unknownFields)
    {
        var missing = new List<string>();
        var seenMissing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var result = PlaceholderRegex().Replace(input, match =>
        {
            string key = match.Groups[1].Value.Trim();
            string? format = match.Groups[2].Success ? match.Groups[2].Value.Trim() : null;

            if (key.Equals("n", StringComparison.OrdinalIgnoreCase) && record.CounterValue is long counter && !string.IsNullOrEmpty(format))
            {
                try
                {
                    return counter.ToString(format, CultureInfo.InvariantCulture);
                }
                catch (FormatException)
                {
                    return counter.ToString(CultureInfo.InvariantCulture);
                }
            }

            if (record.Values.TryGetValue(key, out var val))
                return val;

            if (seenMissing.Add(key))
                missing.Add(key);
            return match.Value;
        });

        unknownFields = missing;
        return result;
    }

    public static LabelDocument ExpandDocument(LabelDocument template, BatchRecord record, out List<string> unknownFields)
    {
        var clone = template.Clone();
        var missing = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var o in clone.Objects)
        {
            if (o.Kind is not ("text" or "barcode"))
                continue;
            o.Text = ExpandString(o.Text, record, out var objMissing);
            if (o.Visible)
            {
                foreach (var field in objMissing)
                {
                    if (seen.Add(field))
                        missing.Add(field);
                }
            }
        }

        clone.ApplyAutoLength();
        clone.Validate();
        unknownFields = missing;
        return clone;
    }

    public static BatchValidationResult ValidateAll(LabelDocument template, IReadOnlyList<BatchRecord> records)
    {
        var docs = new List<LabelDocument>(records.Count);
        var errors = new List<BatchRowError>();

        for (int i = 0; i < records.Count; i++)
        {
            int rowNum = i + 1;
            try
            {
                var doc = ExpandDocument(template, records[i], out var unknown);
                if (unknown.Count > 0)
                {
                    errors.Add(new BatchRowError(rowNum, $"Unknown placeholder(s): {string.Join(", ", unknown.Select(f => "{{" + f + "}}"))}"));
                    continue;
                }

                var issues = Rasterizer.ValidateBarcodes(doc);
                if (issues.Count > 0)
                {
                    errors.Add(new BatchRowError(rowNum, issues[0].Message));
                    continue;
                }

                docs.Add(doc);
            }
            catch (Exception ex) when (ex is InvalidDataException or OverflowException)
            {
                errors.Add(new BatchRowError(rowNum, ex.Message));
            }
        }

        return new BatchValidationResult(docs, errors);
    }

    public static IReadOnlyList<string> ExportPngs(IReadOnlyList<Raster> rasters, string directory, string prefix = "label")
    {
        if (rasters.Count == 0)
            throw new InvalidDataException("Nothing to export.");
        Directory.CreateDirectory(directory);
        int digits = Math.Max(3, rasters.Count.ToString(CultureInfo.InvariantCulture).Length);
        string fmt = "D" + digits;
        var paths = new List<string>(rasters.Count);
        for (int i = 0; i < rasters.Count; i++)
        {
            string file = Path.Combine(directory, $"{prefix}-{(i + 1).ToString(fmt, CultureInfo.InvariantCulture)}.png");
            File.WriteAllBytes(file, rasters[i].Png());
            paths.Add(file);
        }

        return paths;
    }

    public static string PrintBatch(
        IReadOnlyList<(LabelDocument Doc, Raster Raster)> jobs,
        string address,
        string transport,
        int channel,
        int copies,
        Action<string> progress,
        CancellationToken ct)
        => PrintBatchCore(jobs, address, transport, channel, copies, progress, ct, Printers.Connect);

    internal static string PrintBatchCore(
        IReadOnlyList<(LabelDocument Doc, Raster Raster)> jobs,
        string address,
        string transport,
        int channel,
        int copies,
        Action<string> progress,
        CancellationToken ct,
        Func<PrinterProfile, string, string, int, IWire> connect)
    {
        if (jobs.Count == 0)
            throw new InvalidDataException("No labels to print.");
        if (string.IsNullOrWhiteSpace(address))
            throw new InvalidDataException("Choose a printer first.");

        int completed = 0;
        try
        {
            if (SystemPrinting.IsTarget(address, transport))
            {
                for (int i = 0; i < jobs.Count; i++)
                {
                    if (ct.IsCancellationRequested)
                        return $"Cancelled after printing {completed} of {jobs.Count} labels.";
                    progress($"Printing label {i + 1} of {jobs.Count}…");
                    SystemPrinting.Print(address, jobs[i].Raster, jobs[i].Doc, copies);
                    completed++;
                }
            }
            else
            {
                using var wire = connect(jobs[0].Doc.Profile, transport, address, channel);
                for (int i = 0; i < jobs.Count; i++)
                {
                    if (ct.IsCancellationRequested)
                        return $"Cancelled after printing {completed} of {jobs.Count} labels.";
                    int idx = i;
                    Protocol.Print(
                        wire,
                        jobs[i].Doc.Profile,
                        jobs[i].Raster,
                        jobs[i].Doc.Density,
                        copies,
                        jobs[i].Doc.DieCut,
                        jobs[i].Doc.GapMm,
                        msg => progress($"Label {idx + 1} of {jobs.Count}: {msg}"));
                    completed++;
                }
            }

            return $"Printed {completed} of {jobs.Count} labels.";
        }
        catch (OperationCanceledException)
        {
            return $"Cancelled after printing {completed} of {jobs.Count} labels.";
        }
        catch (Exception ex)
        {
            throw new BatchPrintException(completed, jobs.Count, $"Printed {completed} of {jobs.Count} labels before error: {ex.Message}", ex);
        }
    }
}
