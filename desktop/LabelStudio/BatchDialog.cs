using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace LabelStudio;

public sealed class BatchDialog : Window
{
    private readonly LabelDocument template;
    private readonly string targetAddress;
    private readonly string transport;
    private readonly int channel;
    private readonly Action<string> reportStatus;

    private readonly RadioButton counterRadio = new() { Name = "SourceCounter", Content = "Counter", IsChecked = true, GroupName = "BatchSource" };
    private readonly RadioButton csvRadio = new() { Name = "SourceCsv", Content = "CSV / TSV file", GroupName = "BatchSource" };
    private readonly NumericUpDown startNum = Number(-999999, 999999, 1, 1);
    private readonly NumericUpDown stepNum = Number(1, 10000, 1, 1);
    private readonly NumericUpDown countNum = Number(1, BatchCsv.MaxRows, 10, 1);
    private readonly NumericUpDown padNum = Number(0, 12, 3, 1);
    private readonly NumericUpDown copiesNum = Number(1, 20, 1, 1);

    private readonly StackPanel counterSection = new() { Spacing = 8 };
    private readonly StackPanel csvSection = new() { Spacing = 8, IsVisible = false };
    private readonly TextBlock csvSummary = new() { Text = "No CSV/TSV file loaded.", FontSize = 12, Foreground = Brush(UiTheme.Subtle), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock validationSummary = new() { Name = "BatchValidationSummary", FontSize = 12, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock recordCounter = new() { Name = "BatchRecordCounter", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Foreground = Brush(UiTheme.Ink) };
    private readonly TextBlock previewMeta = new() { Name = "BatchPreviewMeta", FontSize = 12, Foreground = Brush(UiTheme.Muted), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock jobStatus = new() { FontSize = 12, Foreground = Brush(UiTheme.Muted), TextWrapping = TextWrapping.Wrap };
    private readonly Image previewImage = new() { MaxHeight = 165, Stretch = Stretch.Uniform };

    private readonly Button prevButton = new() { Name = "PrevRecord", Content = "◀ Prev" };
    private readonly Button nextButton = new() { Name = "NextRecord", Content = "Next ▶" };
    private readonly Button exportButton = new() { Name = "ExportBatchPngs", Content = "Export PNGs…" };
    private readonly Button printButton = new() { Name = "PrintBatchButton", Content = "Print batch", Background = Brush(UiTheme.Accent), Foreground = Brushes.White, Padding = new Thickness(16, 8) };
    private readonly Button cancelPrintButton = new() { Name = "CancelBatchButton", Content = "Cancel print", IsVisible = false };
    private readonly Button closeButton = new() { Content = "Close" };

    private IReadOnlyList<string> csvHeaders = [];
    private IReadOnlyList<BatchRecord> csvRecords = [];
    private IReadOnlyList<BatchRecord> records = [];
    private BatchValidationResult validation = new([], []);
    private int recordIndex;
    private Bitmap? previewBitmap;
    private CancellationTokenSource? printCts;
    private bool printing;

    public BatchValidationResult CurrentValidation => validation;
    public int CurrentRecordIndex => recordIndex;

    public BatchDialog(LabelDocument templateSnapshot, string targetAddress, string transport, int channel, int defaultCopies, Action<string> reportStatus)
    {
        template = templateSnapshot;
        this.targetAddress = targetAddress;
        this.transport = transport;
        this.channel = channel;
        this.reportStatus = reportStatus;
        copiesNum.Value = Math.Clamp(defaultCopies, 1, 20);

        Title = "Batch & Serial Print";
        Width = 840;
        Height = 650;
        MinWidth = 720;
        MinHeight = 560;
        Background = Brush(UiTheme.ChromeBg);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var usedFields = BatchEngine.FindPlaceholders(template);
        var placeholderHint = usedFields.Count > 0
            ? "Detected placeholders: " + string.Join(", ", usedFields.Select(f => "{{" + f + "}}"))
            : "Tip: use {{n}} or {{n:000}} (or {{column}} for CSV) inside text or barcode values.";

        var counterGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*,*,*"),
            ColumnSpacing = 8
        };
        Control[] counterFields =
        [
            Field("Start", startNum),
            Field("Step", stepNum),
            Field("Count", countNum),
            Field("Zero-pad", padNum)
        ];
        for (int i = 0; i < counterFields.Length; i++)
        {
            Grid.SetColumn(counterFields[i], i);
            counterGrid.Children.Add(counterFields[i]);
        }

        counterSection.Children.Add(counterGrid);
        counterSection.Children.Add(new TextBlock
        {
            Text = "Use {{n}} or {{n:000}} in text or barcode values.",
            FontSize = 11,
            Foreground = Brush(UiTheme.Subtle)
        });

        var loadCsvButton = new Button { Content = "Open CSV / TSV…" };
        loadCsvButton.Click += async (_, _) => await OpenCsvAsync();
        csvSection.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { loadCsvButton, csvSummary }
        });

        var sourcePanel = new Border
        {
            Background = Brushes.White,
            BorderBrush = Brush(UiTheme.Border),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16),
            Child = new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new TextBlock { Text = "DATA SOURCE", FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Brush(UiTheme.Subtle) },
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 16,
                        Children = { counterRadio, csvRadio }
                    },
                    new TextBlock { Text = placeholderHint, FontSize = 11, Foreground = Brush(UiTheme.Subtle), TextWrapping = TextWrapping.Wrap },
                    counterSection,
                    csvSection,
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 12,
                        Children = { Field("Copies per record", copiesNum) }
                    }
                }
            }
        };

        var previewFrame = new Border
        {
            Background = Brush(UiTheme.CanvasBg),
            BorderBrush = Brush(UiTheme.Border),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(16),
            MinHeight = 185,
            Child = previewImage
        };

        var previewNav = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            Children = { prevButton, recordCounter, nextButton }
        };

        var previewPanel = new Border
        {
            Background = Brushes.White,
            BorderBrush = Brush(UiTheme.Border),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16),
            Child = new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new TextBlock { Text = "VALIDATION & PREVIEW", FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Brush(UiTheme.Subtle) },
                    validationSummary,
                    previewNav,
                    previewFrame,
                    previewMeta
                }
            }
        };

        var footer = new DockPanel();
        var rightActions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { cancelPrintButton, closeButton, exportButton, printButton }
        };
        DockPanel.SetDock(rightActions, Dock.Right);
        footer.Children.Add(rightActions);
        footer.Children.Add(jobStatus);

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            RowSpacing = 12,
            Margin = new Thickness(20)
        };
        root.Children.Add(sourcePanel);
        Grid.SetRow(previewPanel, 1);
        root.Children.Add(previewPanel);
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);
        Content = root;

        counterRadio.IsCheckedChanged += (_, _) => SwitchSource();
        csvRadio.IsCheckedChanged += (_, _) => SwitchSource();
        startNum.ValueChanged += (_, _) => Rebuild();
        stepNum.ValueChanged += (_, _) => Rebuild();
        countNum.ValueChanged += (_, _) => Rebuild();
        padNum.ValueChanged += (_, _) => Rebuild();
        prevButton.Click += (_, _) => StepPreview(-1);
        nextButton.Click += (_, _) => StepPreview(1);
        exportButton.Click += async (_, _) => await ExportPngsAsync();
        printButton.Click += async (_, _) => await PrintBatchAsync();
        cancelPrintButton.Click += (_, _) =>
        {
            printCts?.Cancel();
            jobStatus.Text = "Cancelling after current label…";
        };
        closeButton.Click += (_, _) => Close();
        Closing += (_, e) =>
        {
            if (printing)
            {
                e.Cancel = true;
                jobStatus.Text = "Wait for the batch print to stop or cancel first.";
                return;
            }

            previewBitmap?.Dispose();
        };

        Rebuild();
    }

    public void LoadCsvContentForTest(string content, bool preferTab = false, string label = "test.csv")
    {
        var (headers, parsed) = BatchCsv.Parse(content, preferTab);
        csvHeaders = headers;
        csvRecords = parsed;
        csvSummary.Text = $"{label} · {parsed.Count} rows · columns: {string.Join(", ", headers.Select(h => "{{" + h + "}}"))}";
        csvRadio.IsChecked = true;
        Rebuild();
    }

    private void SwitchSource()
    {
        bool useCounter = counterRadio.IsChecked == true;
        counterSection.IsVisible = useCounter;
        csvSection.IsVisible = !useCounter;
        recordIndex = 0;
        Rebuild();
    }

    private void Rebuild()
    {
        try
        {
            records = counterRadio.IsChecked == true
                ? BatchEngine.BuildCounterRecords(new BatchCounterConfig(
                    (long)(startNum.Value ?? 1),
                    (long)(stepNum.Value ?? 1),
                    (int)(countNum.Value ?? 10),
                    (int)(padNum.Value ?? 3)))
                : csvRecords;

            if (records.Count == 0)
            {
                validation = new([], []);
                validationSummary.Text = "Open a CSV/TSV file to preview and validate records.";
                validationSummary.Foreground = Brush(UiTheme.Subtle);
                UpdatePreview();
                UpdateActionButtons();
                return;
            }

            validation = BatchEngine.ValidateAll(template, records);
            if (validation.IsValid)
            {
                validationSummary.Text = $"All {validation.Documents.Count} labels valid and ready.";
                validationSummary.Foreground = Brush(UiTheme.Success);
            }
            else
            {
                var lines = validation.Errors.Take(5).Select(e => $"Row {e.RowNumber}: {e.Message}");
                var extra = validation.Errors.Count > 5 ? $"\n… and {validation.Errors.Count - 5} more error(s)." : "";
                validationSummary.Text = $"{validation.Errors.Count} of {records.Count} row(s) have errors:\n" + string.Join("\n", lines) + extra;
                validationSummary.Foreground = Brush(UiTheme.Danger);
            }

            recordIndex = Math.Clamp(recordIndex, 0, Math.Max(0, records.Count - 1));
            UpdatePreview();
            UpdateActionButtons();
        }
        catch (Exception ex)
        {
            records = [];
            validation = new([], []);
            validationSummary.Text = ex.Message;
            validationSummary.Foreground = Brush(UiTheme.Danger);
            UpdatePreview();
            UpdateActionButtons();
        }
    }

    private void StepPreview(int delta)
    {
        if (records.Count == 0)
            return;
        recordIndex = Math.Clamp(recordIndex + delta, 0, records.Count - 1);
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        if (records.Count == 0)
        {
            recordCounter.Text = "0 of 0";
            prevButton.IsEnabled = nextButton.IsEnabled = false;
            previewImage.Source = null;
            previewMeta.Text = "";
            return;
        }

        recordCounter.Text = $"Record {recordIndex + 1} of {records.Count}";
        prevButton.IsEnabled = recordIndex > 0;
        nextButton.IsEnabled = recordIndex < records.Count - 1;

        var rowError = validation.Errors.FirstOrDefault(e => e.RowNumber == recordIndex + 1);
        if (rowError != null)
        {
            previewImage.Source = null;
            previewMeta.Text = $"Row {rowError.RowNumber} error: {rowError.Message}";
            previewMeta.Foreground = Brush(UiTheme.Danger);
            return;
        }

        try
        {
            var expanded = BatchEngine.ExpandDocument(template, records[recordIndex], out _);
            var raster = Rasterizer.Render(expanded);
            var next = new Bitmap(new MemoryStream(raster.PreviewPng()));
            previewBitmap?.Dispose();
            previewBitmap = next;
            previewImage.Source = previewBitmap;
            previewMeta.Text = $"{expanded.LengthMm:g} × {expanded.HeightMm:g} mm · {raster.Width} × {raster.Height} dots";
            previewMeta.Foreground = Brush(UiTheme.Muted);
        }
        catch (Exception ex)
        {
            previewImage.Source = null;
            previewMeta.Text = ex.Message;
            previewMeta.Foreground = Brush(UiTheme.Danger);
        }
    }

    private void UpdateActionButtons()
    {
        exportButton.IsEnabled = !printing && validation.IsValid;
        printButton.IsEnabled = !printing && validation.IsValid && !string.IsNullOrWhiteSpace(targetAddress);
        closeButton.IsEnabled = !printing;
        cancelPrintButton.IsVisible = printing;
        if (!printing && validation.IsValid && string.IsNullOrWhiteSpace(targetAddress))
            jobStatus.Text = "Choose a printer in the main window to enable batch printing (or export PNGs).";
    }

    private async Task OpenCsvAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new()
        {
            Title = "Open CSV / TSV data source",
            AllowMultiple = false,
            FileTypeFilter = [new("Tabular data") { Patterns = ["*.csv", "*.tsv", "*.txt"] }]
        });
        var file = files.FirstOrDefault()?.TryGetLocalPath();
        if (file == null)
            return;

        try
        {
            var content = File.ReadAllText(file);
            bool preferTab = file.EndsWith(".tsv", StringComparison.OrdinalIgnoreCase);
            LoadCsvContentForTest(content, preferTab, Path.GetFileName(file));
        }
        catch (Exception ex)
        {
            csvSummary.Text = ex.Message;
            csvSummary.Foreground = Brush(UiTheme.Danger);
        }
    }

    private async Task ExportPngsAsync()
    {
        if (!validation.IsValid || printing)
            return;
        var folders = await StorageProvider.OpenFolderPickerAsync(new()
        {
            Title = "Choose folder for batch PNG export",
            AllowMultiple = false
        });
        var folder = folders.FirstOrDefault()?.TryGetLocalPath();
        if (folder == null)
            return;

        try
        {
            var rasters = validation.Documents.Select(Rasterizer.Render).ToList();
            var exported = BatchEngine.ExportPngs(rasters, folder);
            jobStatus.Text = $"Exported {exported.Count} PNGs to {folder}.";
            jobStatus.Foreground = Brush(UiTheme.Muted);
            reportStatus(jobStatus.Text);
        }
        catch (Exception ex)
        {
            jobStatus.Text = ex.Message;
            jobStatus.Foreground = Brush(UiTheme.Danger);
        }
    }

    private async Task PrintBatchAsync()
    {
        if (!validation.IsValid || printing || string.IsNullOrWhiteSpace(targetAddress))
            return;

        printing = true;
        printCts = new CancellationTokenSource();
        UpdateActionButtons();
        jobStatus.Foreground = Brush(UiTheme.Muted);
        jobStatus.Text = "Rendering batch labels…";

        try
        {
            // Render all rasters on the UI thread because TextGeometry.Draw uses Avalonia TextLayout.
            var jobs = validation.Documents.Select(doc => (doc, Rasterizer.Render(doc))).ToList();
            int copies = (int)(copiesNum.Value ?? 1);
            var ct = printCts.Token;
            var result = await Task.Run(() => BatchEngine.PrintBatch(
                jobs,
                targetAddress,
                transport,
                channel,
                copies,
                msg => Dispatcher.UIThread.Post(() => jobStatus.Text = msg),
                ct));
            jobStatus.Text = result;
            jobStatus.Foreground = Brush(UiTheme.Muted);
            reportStatus(result);
        }
        catch (Exception ex)
        {
            jobStatus.Text = ex.Message;
            jobStatus.Foreground = Brush(UiTheme.Danger);
            reportStatus(ex.Message);
        }
        finally
        {
            printing = false;
            printCts?.Dispose();
            printCts = null;
            UpdateActionButtons();
        }
    }

    private static NumericUpDown Number(decimal min, decimal max, decimal value, decimal step) => new()
    {
        Minimum = min,
        Maximum = max,
        Value = value,
        Increment = step,
        FormatString = "0",
        HorizontalAlignment = HorizontalAlignment.Stretch,
        MinWidth = 75
    };

    private static Control Field(string label, Control control) => new StackPanel
    {
        Spacing = 4,
        Children =
        {
            new TextBlock { Text = label, FontSize = 12, Foreground = Brush(UiTheme.Muted) },
            control
        }
    };

    private static IBrush Brush(string value) => new SolidColorBrush(Color.Parse(value));
}
