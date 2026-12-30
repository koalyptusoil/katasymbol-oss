using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace LabelStudio;

public sealed partial class MainWindow
{
    static IBrush Brush(string value) => UiTheme.Brush(value);

    static NumericUpDown Number(decimal min, decimal max, decimal value, decimal step) => new()
    {
        Minimum = min,
        Maximum = max,
        Value = value,
        Increment = step,
        FormatString = "0.##",
        HorizontalAlignment = HorizontalAlignment.Stretch,
        MinWidth = 80
    };

    static TextBlock Text(string text, double size = 13, string color = UiTheme.Ink) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = Brush(color),
        TextWrapping = TextWrapping.Wrap
    };

    static StackPanel Column(params Control[] children)
    {
        var p = new StackPanel
        {
            Spacing = 8
        };
        foreach (var c in children)
            p.Children.Add(c);
        return p;
    }

    static StackPanel Row(params Control[] children)
    {
        var p = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8
        };
        foreach (var c in children)
            p.Children.Add(c);
        return p;
    }

    Button Button(string text, Action action)
    {
        var b = new Button
        {
            Content = text
        };
        b.Click += (_, _) =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Error(ex);
            }
        };
        return b;
    }

    Button AsyncButton(string text, Func<Task> action)
    {
        var b = new Button
        {
            Content = text
        };
        b.Click += async (_, _) =>
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                Error(ex);
            }
        };
        return b;
    }

    Button RailButton(string text, Action action) => StyleRailButton(Button(text, action));

    Button RailAsyncButton(string text, Func<Task> action) => StyleRailButton(AsyncButton(text, action));

    static Button StyleRailButton(Button b)
    {
        b.HorizontalAlignment = HorizontalAlignment.Stretch;
        b.HorizontalContentAlignment = HorizontalAlignment.Left;
        b.Background = Brush(UiTheme.PanelBg);
        b.BorderBrush = Brush(UiTheme.Border);
        b.BorderThickness = new Thickness(1);
        b.CornerRadius = new CornerRadius(6);
        b.Padding = new Thickness(10, 7);
        b.FontSize = 12.5;
        return b;
    }

    static Control Field(string label, Control control) => Column(Text(label, 12, UiTheme.Muted), control);

    static Control SectionHeader(string title)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("3,*")
        };
        var stripe = new Border { Background = Brush(UiTheme.Accent) };
        var label = new TextBlock
        {
            Text = title,
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brush(UiTheme.AccentText),
            Margin = new Thickness(11, 6)
        };
        Grid.SetColumn(label, 1);
        grid.Children.Add(stripe);
        grid.Children.Add(label);
        return new Border
        {
            Background = Brush(UiTheme.SectionBg),
            BorderBrush = Brush(UiTheme.Border),
            BorderThickness = new Thickness(0, 1),
            Child = grid
        };
    }

    static Control SectionBody(params Control[] children) => new Border
    {
        Padding = new Thickness(12, 9),
        Child = new StackPanel
        {
            Spacing = 6,
            Children = { }
        }.Also(p =>
        {
            foreach (var c in children)
                p.Children.Add(c);
        })
    };

    void BuildLayout()
    {
        // Top command bar (Brother P-touch Editor style)
        var divider = new Border
        {
            Width = 1,
            Height = 20,
            Background = Brush(UiTheme.Border),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0)
        };
        var actions = Row(
            AsyncButton("New", NewAsync),
            AsyncButton("Templates…", OpenTemplatesAsync),
            AsyncButton("Open…", OpenAsync),
            AsyncButton("Save", () => SaveAsync(false)),
            AsyncButton("Save as…", () => SaveAsync(true)),
            divider,
            AsyncButton("Export PNG…", ExportAsync),
            AsyncButton("Batch…", OpenBatchAsync));
        actions.VerticalAlignment = VerticalAlignment.Center;

        var badge = new Border
        {
            Background = Brush(UiTheme.Accent),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 4),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = "LS",
                Foreground = Brushes.White,
                FontWeight = FontWeight.Bold,
                FontSize = 13
            }
        };
        var brandTitle = new TextBlock
        {
            Text = "Label Studio",
            FontSize = 17,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brush(UiTheme.Ink)
        };
        var brandSub = new TextBlock
        {
            Text = "Katasymbol, Supvan & Phomemo",
            FontSize = 11,
            Foreground = Brush(UiTheme.Subtle)
        };
        var brand = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { badge, new StackPanel { Spacing = 0, Children = { brandTitle, brandSub } } }
        };

        var headerDock = new DockPanel();
        DockPanel.SetDock(actions, Dock.Right);
        headerDock.Children.Add(actions);
        headerDock.Children.Add(brand);
        var header = new Border
        {
            Background = Brush(UiTheme.PanelBg),
            BorderBrush = Brush(UiTheme.Border),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(16, 9),
            Child = headerDock
        };

        // Left vertical Insert / Edit tool rail
        var toolRail = new Border
        {
            Background = Brush(UiTheme.RailBg),
            BorderBrush = Brush(UiTheme.Border),
            BorderThickness = new Thickness(0, 0, 1, 0),
            Padding = new Thickness(10, 12),
            Child = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new TextBlock { Text = "INSERT", FontSize = 10, FontWeight = FontWeight.SemiBold, Foreground = Brush(UiTheme.Subtle), Margin = new Thickness(2, 0, 0, 2) },
                    RailButton("+ Text", AddText),
                    RailAsyncButton("+ Artwork…", AddImage),
                    RailButton("+ Border", AddBorder),
                    RailButton("+ Barcode", AddBarcode),
                    new Separator { Background = Brush(UiTheme.Border), Margin = new Thickness(0, 6) },
                    new TextBlock { Text = "EDIT", FontSize = 10, FontWeight = FontWeight.SemiBold, Foreground = Brush(UiTheme.Subtle), Margin = new Thickness(2, 0, 0, 2) },
                    RailButton("Duplicate", Duplicate),
                    RailButton("Delete", Delete),
                    RailButton("Undo", Undo),
                    RailButton("Redo", Redo)
                }
            }
        };

        // Center drafting canvas + slim toolbar + bottom printer dock
        var viewOptions = new DockPanel();
        var dots = new CheckBox
        {
            Content = "Show printer dots"
        };
        dots.IsCheckedChanged += (_, _) =>
        {
            canvas.ShowDots = dots.IsChecked == true;
            canvas.InvalidateVisual();
        };
        var zoom = new ComboBox
        {
            ItemsSource = new[]
            {
                "Fit",
                "150%",
                "200%",
                "300%"
            },
            SelectedIndex = 0,
            Width = 90
        };
        zoom.SelectionChanged += (_, _) =>
        {
            canvas.Zoom = new[]
            {
                1d,
                1.5,
                2,
                3
            }[Math.Max(0, zoom.SelectedIndex)];
            canvas.InvalidateVisual();
        };
        var view = Row(dots, zoom);
        DockPanel.SetDock(view, Dock.Right);
        viewOptions.Children.Add(view);
        var canvasHint = Text("Drag to move · corner to resize · double-click text to edit", 12, UiTheme.Subtle);
        canvasHint.VerticalAlignment = VerticalAlignment.Center;
        viewOptions.Children.Add(canvasHint);
        var canvasBar = new Border
        {
            Background = Brush("#F8FAFC"),
            BorderBrush = Brush(UiTheme.Border),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(14, 6),
            Child = viewOptions
        };

        canvas.MinHeight = 120;
        canvas.Document = document;
        canvas.Selected = 0;
        canvas.SelectionChanged = RefreshInspector;
        canvas.BeforeEdit = PushUndo;
        canvas.Edited = Changed;
        canvas.FinishedEdit = RefreshInspector;

        var workspace = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto")
        };
        workspace.Children.Add(canvasBar);
        Grid.SetRow(canvas, 1);
        workspace.Children.Add(canvas);
        var printerDock = PrinterCard();
        Grid.SetRow(printerDock, 2);
        workspace.Children.Add(printerDock);

        // Right Properties / Paper / Layers inspector
        cableOptions = Column(Field("Cable diameter · mm", cableDiameter), cableMirror, cableCenterLine, cableNote);
        cableOptions.IsVisible = document.CableFlag;
        var lengthField = Column(lengthLabel, length);
        var heightField = Field("Height · mm", height);
        var dimsGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
            ColumnSpacing = 8
        };
        dimsGrid.Children.Add(lengthField);
        Grid.SetColumn(heightField, 1);
        dimsGrid.Children.Add(heightField);

        var rightContent = new StackPanel
        {
            Spacing = 0,
            Children =
            {
                SectionHeader("PAPER & TAPE"),
                SectionBody(Field("Printer model", models), modelNote, dimsGrid, autoLength, lengthNote, cableFlag, cableOptions),
                SectionHeader("LAYERS"),
                SectionBody(LayersPanel()),
                SectionHeader("OBJECT PROPERTIES"),
                SectionBody(selectionNote, inspector)
            }
        };
        var rightInspector = new Border
        {
            Background = Brush(UiTheme.PanelBg),
            BorderBrush = Brush(UiTheme.Border),
            BorderThickness = new Thickness(1, 0, 0, 0),
            Child = new ScrollViewer
            {
                Content = rightContent,
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
            }
        };

        var body = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("122,*,316")
        };
        body.Children.Add(toolRail);
        Grid.SetColumn(workspace, 1);
        body.Children.Add(workspace);
        Grid.SetColumn(rightInspector, 2);
        body.Children.Add(rightInspector);

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*")
        };
        root.Children.Add(header);
        Grid.SetRow(body, 1);
        root.Children.Add(body);
        Content = root;
    }

    static Control TwoFields(string a, Control x, string b, Control y)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
            ColumnSpacing = 8
        };
        grid.Children.Add(Field(a, x));
        var right = Field(b, y);
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        return grid;
    }

    Control PrinterCard()
    {
        var find = AsyncButton("Find printer", async () => await Work(async () =>
        {
            var found = await Task.Run(() => Printers.Discover(Progress));
            devices.ItemsSource = found;
            if (found.Count == 1)
                devices.SelectedIndex = 0;
            status.Text = found.Count == 0 ? "No printers found. Turn yours on and try again." : $"Found {found.Count} printer(s). Choose yours above.";
        }));
        var pair = AsyncButton("Pair", async () => await Work(async () =>
        {
            var address = target.Text?.Trim() ?? "";
            status.Text = await Task.Run(() => Printers.Pair(address));
            SaveSettings();
        }));
        var check = AsyncButton("Check status", CheckAsync);
        connectionButtons.AddRange([find, pair, check]);
        pair.IsVisible = OperatingSystem.IsLinux();
        channel.IsEnabled = OperatingSystem.IsLinux();
        var options = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*,*,*"),
            ColumnSpacing = 10
        };
        var fields = new[]
        {
            Field("Density", density),
            Field("Copies", copies),
            Field("Bluetooth channel", channel),
            Field("Gap · mm", gap)
        };
        for (int i = 0; i < fields.Length; i++)
        {
            Grid.SetColumn(fields[i], i);
            options.Children.Add(fields[i]);
        }

        var settings = new Expander
        {
            Header = "Print settings",
            Content = Column(options, dieCut),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(8, 4)
        };
        var printerRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("155,*,Auto"),
            ColumnSpacing = 8
        };
        printerRow.Children.Add(connections);
        Grid.SetColumn(devices, 1);
        printerRow.Children.Add(devices);
        Grid.SetColumn(find, 2);
        printerRow.Children.Add(find);

        var addressRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"),
            ColumnSpacing = 8
        };
        addressRow.Children.Add(target);
        Grid.SetColumn(pair, 1);
        addressRow.Children.Add(pair);
        Grid.SetColumn(check, 2);
        addressRow.Children.Add(check);

        var bottom = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 12
        };
        status.VerticalAlignment = VerticalAlignment.Center;
        bottom.Children.Add(status);
        Grid.SetColumn(print, 1);
        bottom.Children.Add(print);

        return new Border
        {
            Background = Brush(UiTheme.PanelBg),
            BorderBrush = Brush(UiTheme.Border),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(14, 10),
            Child = new StackPanel
            {
                Spacing = 7,
                Children = { printerRow, addressRow, settings, bottom }
            }
        };
    }
}

internal static class ControlLayoutExtensions
{
    public static T Also<T>(this T value, Action<T> action)
    {
        action(value);
        return value;
    }
}
