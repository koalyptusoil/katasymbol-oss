using Avalonia.Controls;
using Avalonia.Layout;

namespace LabelStudio;

public sealed partial class MainWindow
{
    void RefreshInspector()
    {
        refreshSizeFields = null;
        RefreshLayers();
        inspector.IsEnabled = true;
        inspector.Children.Clear();
        if (canvas.Selected < 0 || canvas.Selected >= document.Objects.Count)
        {
            selectionNote.Text = "Click an object on the label.";
            return;
        }

        var o = document.Objects[canvas.Selected];
        selectionNote.Text = o.Locked ? "Locked · unlock in Layers to edit" : $"{o.Kind.ToUpperInvariant()} · {LayerName(o)}";
        inspector.IsEnabled = !o.Locked;
        NumericUpDown PropertyNumber(string name, double value, double min, double max, Action<double> set, double step = .25)
        {
            var n = Number((decimal)min, (decimal)Math.Max(min, max), (decimal)value, (decimal)step);
            n.ValueChanged += (_, _) =>
            {
                if (loading)
                    return;
                PushUndo();
                set((double)(n.Value ?? (decimal)value));
                Changed();
            };
            return n;
        }

        var x = PropertyNumber("X", o.X, 0, (document.AutoLength ? document.MaxEditableLengthMm : document.EditableLengthMm) - o.Width, v => o.X = v);
        var y = PropertyNumber("Y", o.Y, 0, document.HeightMm - o.Height, v => o.Y = v);
        var w = PropertyNumber("Width", o.Width, .25, document.EditableLengthMm - o.X, v =>
        {
            o.Width = v;
            x.Maximum = (decimal)(document.EditableLengthMm - v);
        });
        var h = PropertyNumber("Height", o.Height, .25, document.HeightMm - o.Y, v =>
        {
            o.Height = v;
            y.Maximum = (decimal)(document.HeightMm - v);
        });
        w.IsEnabled = !(document.AutoLength && o.Kind == "text" && o.Visible);
        refreshSizeFields = () =>
        {
            if (canvas.Selected < 0 || canvas.Selected >= document.Objects.Count || document.Objects[canvas.Selected] != o)
                return;
            w.Maximum = (decimal)(document.EditableLengthMm - o.X);
            w.Value = (decimal)o.Width;
            x.Maximum = (decimal)((document.AutoLength ? document.MaxEditableLengthMm : document.EditableLengthMm) - o.Width);
            x.Value = (decimal)o.X;
        };
        x.ValueChanged += (_, _) => w.Maximum = (decimal)(document.EditableLengthMm - o.X);
        y.ValueChanged += (_, _) => h.Maximum = (decimal)(document.HeightMm - o.Y);
        inspector.Children.Add(TwoFields("X · mm", x, "Y · mm", y));
        inspector.Children.Add(TwoFields("Width · mm", w, "Height · mm", h));
        if (o.Kind == "text")
        {
            inspector.Children.Add(Button("Edit text on label", () => canvas.BeginTextEdit(selectAll: true)));
            var font = new AutoCompleteBox
            {
                Text = o.Font,
                ItemsSource = LabelFonts.Installed.Value,
                FilterMode = AutoCompleteFilterMode.Contains,
                MinimumPrefixLength = 0,
                Watermark = "Search installed fonts and styles…"
            };
            font.TextChanged += (_, _) =>
            {
                if (string.IsNullOrWhiteSpace(font.Text) || font.Text == o.Font)
                    return;
                PushUndo();
                o.Font = font.Text;
                Changed();
            };
            inspector.Children.Add(Field("Font and style", font));
            inspector.Children.Add(Field("Text size · mm", PropertyNumber("Font", o.FontMm, .25, 100, v => o.FontMm = v)));
            var align = new ComboBox
            {
                ItemsSource = new[]
                {
                    "left",
                    "center",
                    "right"
                },
                SelectedItem = o.Align,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            align.SelectionChanged += (_, _) =>
            {
                if (align.SelectedItem is not string s)
                    return;
                PushUndo();
                o.Align = s;
                Changed();
            };
            inspector.Children.Add(Field("Alignment", align));
            inspector.Children.Add(Text(document.AutoLength ? "The longest line sets the text width. Artwork and locked or hidden layers keep their bounds and can set the minimum label length." : "Text wraps inside its box. Oversized text is clipped, as shown on the label. Resize the box or reduce text size to fit.", 11, UiTheme.Subtle));
        }
        else if (o.Kind == "border")
            inspector.Children.Add(Field("Line width · mm", PropertyNumber("Stroke", o.StrokeMm, .05, 5, v => o.StrokeMm = v, .05)));
        else if (o.Kind == "barcode")
        {
            var currentSpec = BarcodeSymbologies.Get(o.Symbology);
            var symbologyBox = new ComboBox
            {
                Name = "BarcodeSymbology",
                ItemsSource = BarcodeSymbologies.All,
                SelectedItem = currentSpec,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            var payloadBox = new TextBox
            {
                Name = "BarcodePayload",
                Text = o.Text,
                MaxLength = 2000,
                Watermark = currentSpec.Hint
            };
            var barcodeFeedback = Text("", 11, UiTheme.Subtle);

            void UpdateBarcodeFeedback()
            {
                if (BarcodeRenderer.TryLayout(o, document.Profile.DotsPerMm, out var info, out var err))
                {
                    barcodeFeedback.Text = info.Summary;
                    barcodeFeedback.Foreground = Brush(UiTheme.Muted);
                }
                else
                {
                    barcodeFeedback.Text = err ?? "Invalid barcode.";
                    barcodeFeedback.Foreground = Brush(UiTheme.Danger);
                }
            }

            symbologyBox.SelectionChanged += (_, _) =>
            {
                if (loading || symbologyBox.SelectedItem is not BarcodeSpec next || next.Id == o.Symbology)
                    return;
                var oldSpec = BarcodeSymbologies.Get(o.Symbology);
                PushUndo();
                o.Symbology = next.Id;
                if (o.Text == oldSpec.DefaultPayload)
                    o.Text = next.DefaultPayload;
                if (!next.Is2D && o.Width < o.Height * 2)
                    o.Width = Math.Min(document.EditableLengthMm - o.X, Math.Max(o.Width, Math.Min(document.EditableLengthMm - o.X, 24)));
                Changed();
                RefreshInspector();
            };

            payloadBox.TextChanged += (_, _) =>
            {
                var value = payloadBox.Text ?? "";
                if (loading || value == o.Text)
                    return;
                PushUndo();
                o.Text = value;
                Changed();
                UpdateBarcodeFeedback();
            };

            var previousRefresh = refreshSizeFields;
            refreshSizeFields = () =>
            {
                previousRefresh?.Invoke();
                UpdateBarcodeFeedback();
            };

            UpdateBarcodeFeedback();
            inspector.Children.Add(Field("Symbology", symbologyBox));
            inspector.Children.Add(Field("Value", payloadBox));
            inspector.Children.Add(barcodeFeedback);
        }
        else
            inspector.Children.Add(Text("Artwork keeps its proportions inside this box.", 12, UiTheme.Subtle));
        inspector.Children.Add(Row(Button("Center X", () =>
        {
            PushUndo();
            o.X = (document.EditableLengthMm - o.Width) / 2;
            Changed();
            RefreshInspector();
        }), Button("Center Y", () =>
        {
            PushUndo();
            o.Y = (document.HeightMm - o.Height) / 2;
            Changed();
            RefreshInspector();
        })));
        inspector.Children.Add(Row(Button("Send back", () => Layer(-1)), Button("Bring forward", () => Layer(1))));
    }
}
